// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

// The "parse" object the tools take, and how it becomes an fbmp session. It has the same keys as the "parse" section
// of an fbmcp workflow config, so a section written here works there too, but this server does not depend on
// fbmcp-w: the model and its mapping live here.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fbmp;

namespace Fbmcp.FbmpMcp;

[JsonConverter(typeof(JsonStringEnumConverter<TextEncoding>))]
internal enum TextEncoding
{
    [JsonStringEnumMemberName("auto")] Auto,
    [JsonStringEnumMemberName("utf8")] Utf8,
    [JsonStringEnumMemberName("utf16le")] Utf16Le,
    [JsonStringEnumMemberName("utf16be")] Utf16Be,
    [JsonStringEnumMemberName("windows1250")] Windows1250,
    [JsonStringEnumMemberName("windows1251")] Windows1251,
    [JsonStringEnumMemberName("windows1252")] Windows1252,
    [JsonStringEnumMemberName("windows1253")] Windows1253,
    [JsonStringEnumMemberName("windows1254")] Windows1254,
    [JsonStringEnumMemberName("windows1255")] Windows1255,
    [JsonStringEnumMemberName("windows1256")] Windows1256,
    [JsonStringEnumMemberName("windows1257")] Windows1257,
    [JsonStringEnumMemberName("windows1258")] Windows1258,
    [JsonStringEnumMemberName("iso88591")] Iso88591,
    [JsonStringEnumMemberName("iso88592")] Iso88592,
    [JsonStringEnumMemberName("iso88597")] Iso88597,
    [JsonStringEnumMemberName("iso885915")] Iso885915,
}

internal sealed record ParseConfig
{
    public ParseContextConfig Context { get; set; } = new();

    public string Parser { get; set; } = "lines";

    [JsonConverter(typeof(ParserSettingsConverter))]
    public Dictionary<string, string> Settings { get; set; } = [];

    public ParseOptionsConfig Options { get; set; } = new();

    public FilterNode? Filter { get; set; }

    /// <summary>Read only to refuse it: plugins run native code.</summary>
    public IReadOnlyList<string> Plugins { get; set; } = [];
}

/// <summary>Accepted so a workflow section can be pasted in; the server uses one shared fbmp context.</summary>
internal sealed record ParseContextConfig
{
    public int Threads { get; set; }
    public ulong MemoryBudgetMb { get; set; }
    public int MemoryBudgetPercent { get; set; }
    public ulong MaxMemoryBudgetMb { get; set; }
    public int MaxCpuPercent { get; set; }
}

internal sealed record ParseOptionsConfig
{
    public bool CopyStrings { get; set; }
    public bool LineNumbers { get; set; } = true;
    public bool Multiline { get; set; } = true;
    public bool KeepMalformed { get; set; }
    public bool AssumeSorted { get; set; }
    public int DefaultYear { get; set; }
    public ulong MaxRecords { get; set; }
    public TextEncoding Encoding { get; set; } = TextEncoding.Auto;
}

/// <summary>
/// One fbmp filter. Exactly one operator per node: all, none, timeRange, contains, equals, prefix, exists, regex,
/// and, or, not. Text operators test the raw record, or the attribute named in <c>attribute</c>.
/// </summary>
internal sealed record FilterNode
{
    public bool? All { get; set; }
    public bool? None { get; set; }
    public TimeRangeConfig? TimeRange { get; set; }
    public string? Contains { get; set; }

    [JsonPropertyName("equals")]
    public string? EqualTo { get; set; }

    public string? Prefix { get; set; }
    public bool? Exists { get; set; }
    public string? Regex { get; set; }
    public IReadOnlyList<FilterNode>? And { get; set; }
    public IReadOnlyList<FilterNode>? Or { get; set; }
    public FilterNode? Not { get; set; }
    public string? Attribute { get; set; }
    public bool CaseInsensitive { get; set; }

    /// <summary>The names of the operators set on this node.</summary>
    public IReadOnlyList<string> Operators()
    {
        var ops = new List<string>();
        if (All is not null) ops.Add("all");
        if (None is not null) ops.Add("none");
        if (TimeRange is not null) ops.Add("timeRange");
        if (Contains is not null) ops.Add("contains");
        if (EqualTo is not null) ops.Add("equals");
        if (Prefix is not null) ops.Add("prefix");
        if (Exists is not null) ops.Add("exists");
        if (Regex is not null) ops.Add("regex");
        if (And is not null) ops.Add("and");
        if (Or is not null) ops.Add("or");
        if (Not is not null) ops.Add("not");
        return ops;
    }
}

internal sealed record TimeRangeConfig
{
    [JsonConverter(typeof(TimestampNsConverter))]
    public long From { get; set; } = long.MinValue;

    [JsonConverter(typeof(TimestampNsConverter))]
    public long To { get; set; } = long.MaxValue;
}

/// <summary>
/// fbmp takes every parser setting as a string. Numbers, booleans and lists of strings (joined with commas, as fbmp
/// expects for time_keys and columns) are accepted too.
/// </summary>
internal sealed class ParserSettingsConverter : JsonConverter<Dictionary<string, string>>
{
    public override Dictionary<string, string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("parser settings must be an object");
        }
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string key = reader.GetString()!;
            reader.Read();
            result[key] = reader.TokenType switch
            {
                JsonTokenType.String => reader.GetString()!,
                JsonTokenType.Number => System.Text.Encoding.UTF8.GetString(reader.ValueSpan),
                JsonTokenType.True => "true",
                JsonTokenType.False => "false",
                JsonTokenType.StartArray => ReadList(ref reader, key),
                _ => throw new JsonException($"parser setting '{key}' must be a string, number, boolean or list of strings"),
            };
        }
        return result;
    }

    private static string ReadList(ref Utf8JsonReader reader, string key)
    {
        var items = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException($"parser setting '{key}': list items must be strings");
            }
            string item = reader.GetString()!;
            if (item.Contains(',', StringComparison.Ordinal))
            {
                throw new JsonException($"parser setting '{key}': a list item cannot contain a comma");
            }
            items.Add(item);
        }
        return string.Join(',', items);
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, string> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        foreach ((string k, string v) in value)
        {
            writer.WriteString(k, v);
        }
        writer.WriteEndObject();
    }
}

/// <summary>A point in time as nanoseconds since 1970: an ISO 8601 string or an integer.</summary>
internal sealed class TimestampNsConverter : JsonConverter<long>
{
    public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            return reader.GetInt64();
        }
        if (reader.TokenType == JsonTokenType.String
            && DateTimeOffset.TryParse(reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset t))
        {
            return (t.UtcTicks - DateTimeOffset.UnixEpoch.Ticks) * 100;
        }
        throw new JsonException("a time must be an ISO 8601 string or nanoseconds since 1970");
    }

    public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value);
    }
}

/// <summary>Reads the parse object: camelCase keys, comments and trailing commas allowed, unknown keys are errors.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ParseConfig))]
internal sealed partial class ParseJsonContext : JsonSerializerContext;

/// <summary>
/// The setting keys each built-in fbmp parser reads (fbmp src/parsers/*.cc). fbmp ignores unknown keys silently, so
/// the server warns about them. Plugin parsers are not checked.
/// </summary>
internal static class ParserCatalog
{
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Keys { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["lines"] = [],
            ["pattern"] = ["pattern", "multiline"],
            ["jsonl"] = ["time_keys"],
            ["logfmt"] = ["time_keys"],
            ["syslog"] = ["year"],
            ["csv"] = ["delimiter", "quote", "header", "quoted_newlines", "columns", "time_keys"],
            ["xml"] = ["record_path", "inherit", "max_depth", "time_keys"],
        };

    /// <summary>Keys whose value fbmp reads as a boolean.</summary>
    public static IReadOnlySet<string> BooleanKeys { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "multiline", "header", "quoted_newlines",
    };

    public static IReadOnlySet<string> BooleanValues { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "true", "false", "1", "0", "yes", "no", "on", "off",
    };
}

internal static class ParseMapping
{
    public static FbmpSessionOptions ToFbmpSessionOptions(ParseOptionsConfig o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return new FbmpSessionOptions
        {
            CopyStrings = o.CopyStrings,
            LineNumbers = o.LineNumbers,
            Multiline = o.Multiline,
            KeepMalformed = o.KeepMalformed,
            AssumeSorted = o.AssumeSorted,
            DefaultYear = o.DefaultYear,
            MaxRecords = o.MaxRecords,
            Encoding = o.Encoding switch
            {
                TextEncoding.Utf8 => FbmpEncoding.Utf8,
                TextEncoding.Utf16Le => FbmpEncoding.Utf16Le,
                TextEncoding.Utf16Be => FbmpEncoding.Utf16Be,
                TextEncoding.Windows1250 => FbmpEncoding.Windows1250,
                TextEncoding.Windows1251 => FbmpEncoding.Windows1251,
                TextEncoding.Windows1252 => FbmpEncoding.Windows1252,
                TextEncoding.Windows1253 => FbmpEncoding.Windows1253,
                TextEncoding.Windows1254 => FbmpEncoding.Windows1254,
                TextEncoding.Windows1255 => FbmpEncoding.Windows1255,
                TextEncoding.Windows1256 => FbmpEncoding.Windows1256,
                TextEncoding.Windows1257 => FbmpEncoding.Windows1257,
                TextEncoding.Windows1258 => FbmpEncoding.Windows1258,
                TextEncoding.Iso88591 => FbmpEncoding.Iso8859_1,
                TextEncoding.Iso88592 => FbmpEncoding.Iso8859_2,
                TextEncoding.Iso88597 => FbmpEncoding.Iso8859_7,
                TextEncoding.Iso885915 => FbmpEncoding.Iso8859_15,
                _ => FbmpEncoding.Auto,
            },
        };
    }

    /// <summary>Builds the fbmp filter. Null keeps every record. The caller disposes the result.</summary>
    public static FbmpFilter? CompileFilter(FilterNode? node) => node is null ? null : Compile(node);

    private static FbmpFilter Compile(FilterNode f)
    {
        IReadOnlyList<string> ops = f.Operators();
        if (ops.Count != 1)
        {
            throw new ArgumentException($"A filter node needs exactly one operator, not {ops.Count}.", nameof(f));
        }
        switch (ops[0])
        {
            case "all": return FbmpFilter.All();
            case "none": return FbmpFilter.None();
            case "timeRange": return FbmpFilter.TimeRange(f.TimeRange!.From, f.TimeRange.To);
            case "contains": return Text(f, FbmpTextOp.Contains, f.Contains!);
            case "equals": return Text(f, FbmpTextOp.Equals, f.EqualTo!);
            case "prefix": return Text(f, FbmpTextOp.Prefix, f.Prefix!);
            case "exists": return FbmpFilter.Attribute(f.Attribute!, FbmpTextOp.Exists, "");
            case "regex": return FbmpFilter.Regex(f.Attribute, f.Regex!, f.CaseInsensitive);
            case "not":
                using (FbmpFilter inner = Compile(f.Not!))
                {
                    return FbmpFilter.Not(inner);
                }
            default:
                return Combine(ops[0] == "and" ? f.And! : f.Or!, ops[0] == "and");
        }
    }

    private static FbmpFilter Text(FilterNode f, FbmpTextOp op, string value) =>
        f.Attribute is null
            ? FbmpFilter.Text(op, value, f.CaseInsensitive)
            : FbmpFilter.Attribute(f.Attribute, op, value, f.CaseInsensitive);

    private static FbmpFilter Combine(IReadOnlyList<FilterNode> items, bool and)
    {
        if (items.Count == 0)
        {
            throw new ArgumentException($"'{(and ? "and" : "or")}' needs at least one filter.", nameof(items));
        }
        FbmpFilter acc = Compile(items[0]);
        for (int i = 1; i < items.Count; i++)
        {
            using FbmpFilter next = Compile(items[i]);
            using FbmpFilter previous = acc;
            acc = and ? FbmpFilter.And(previous, next) : FbmpFilter.Or(previous, next);
        }
        return acc;
    }
}
