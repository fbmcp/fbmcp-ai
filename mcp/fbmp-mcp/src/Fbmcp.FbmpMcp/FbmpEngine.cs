// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using Fbmp;

namespace Fbmcp.FbmpMcp;

/// <summary>One record as the tools return it.</summary>
internal sealed record RecordOut(
    string? File, ulong Line, string? Time, IReadOnlyDictionary<string, string> Attributes, string Raw,
    bool? Malformed = null, bool? Truncated = null);

/// <summary>A parse section read from a tool call, and what was noticed while reading it.</summary>
internal sealed record ParseSpec(ParseConfig Config, IReadOnlyList<string> Warnings);

/// <summary>
/// The fbmp side of the server: one shared context (threads, memory budget, license), the plugins loaded at
/// start, and sessions built from the <c>parse</c> object, which has the same keys as a workflow config's <c>parse</c>
/// section (ParseSection.cs).
/// </summary>
internal sealed class FbmpEngine : IDisposable
{
    public const int MaxRawChars = 500;
    public const int MaxValueChars = 300;

    private readonly Lazy<FbmpContext> _context;
    private readonly List<FbmpPluginRegistry.Use> _plugins = [];

    public FbmpEngine(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _context = new Lazy<FbmpContext>(
            () => new FbmpContext(licensePath: options.LicenseFile, licenseText: options.LicenseText),
            LazyThreadSafetyMode.ExecutionAndPublication);
        foreach (string plugin in options.Plugins)
        {
            _plugins.Add(FbmpPluginRegistry.Acquire(Path.GetFullPath(plugin)));
        }
    }

    public FbmpContext Context => _context.Value;

    /// <summary>The parser names the plugins added, in load order.</summary>
    public IReadOnlyList<string> PluginParsers => _plugins.SelectMany(p => p.ParserNames).ToList();

    public static string Version => FbmpContext.Version;

    /// <summary>
    /// Reads a <c>parse</c> section, with the same JSON rules as a workflow file: unknown keys are errors.
    /// Throws <see cref="ArgumentException"/> with a message for the model when it cannot be used.
    /// </summary>
    public ParseSpec ReadSpec(JsonElement parse)
    {
        if (parse.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("'parse' must be a JSON object, the same as a workflow config's \"parse\" section, " +
                                        "for example {\"parser\":\"pattern\",\"settings\":{\"pattern\":\"%{ts} %{level} %{msg}\"}}.");
        }
        ParseConfig config;
        try
        {
            config = parse.Deserialize(ParseJsonContext.Default.ParseConfig)
                     ?? throw new ArgumentException("'parse' is empty.");
        }
        catch (JsonException e)
        {
            throw new ArgumentException($"'parse' is not a valid parse section: {e.Message}", e);
        }

        if (config.Plugins.Count > 0)
        {
            throw new ArgumentException(
                "'parse.plugins' is not allowed here: plugins run native code, so only the person who starts the server " +
                "can load them (--plugin). Remove 'plugins' and use the parser name.");
        }

        var warnings = new List<string>();
        if (config.Context != new ParseContextConfig())
        {
            warnings.Add("'parse.context' is ignored here: the server uses one shared fbmp context. It still applies in a workflow run.");
        }
        if (ParserCatalog.Keys.TryGetValue(config.Parser, out IReadOnlyList<string>? known))
        {
            foreach (string key in config.Settings.Keys.Where(k => !known.Contains(k)))
            {
                warnings.Add(known.Count == 0
                    ? $"The '{config.Parser}' parser has no settings; fbmp ignores '{key}'."
                    : $"The '{config.Parser}' parser does not read '{key}'; fbmp ignores it. Its settings: {string.Join(", ", known)}.");
            }
            foreach ((string key, string value) in config.Settings)
            {
                if (ParserCatalog.BooleanKeys.Contains(key) && !ParserCatalog.BooleanValues.Contains(value))
                {
                    warnings.Add($"'{key}' is read as a boolean (true or false), not '{value}'.");
                }
            }
        }
        else if (!FbmpSession.ParserExists(config.Parser))
        {
            IEnumerable<string> names = ParserCatalog.Keys.Keys.Concat(PluginParsers);
            throw new ArgumentException($"Unknown parser '{config.Parser}'. Available: {string.Join(", ", names)}.");
        }
        return new ParseSpec(config, warnings);
    }

    /// <summary>
    /// A session for the spec. <paramref name="maxRecords"/> above 0 stops the parse after that many kept records
    /// (when the spec has no smaller limit). <paramref name="keepMalformed"/> and <paramref name="noFilter"/> are for
    /// showing why lines did not parse.
    /// </summary>
    public FbmpSession Session(ParseConfig config, ulong maxRecords = 0, bool keepMalformed = false, bool noFilter = false)
    {
        ArgumentNullException.ThrowIfNull(config);
        FbmpSessionOptions options = ParseMapping.ToFbmpSessionOptions(config.Options);
        if (maxRecords > 0 && (options.MaxRecords == 0 || options.MaxRecords > maxRecords))
        {
            options = options with { MaxRecords = maxRecords };
        }
        if (keepMalformed)
        {
            options = options with { KeepMalformed = true };
        }
        FbmpFilter? filter;
        try
        {
            filter = noFilter ? null : ParseMapping.CompileFilter(config.Filter);
        }
        catch (FbmpException e)
        {
            throw new ArgumentException(
                $"fbmp refused the filter ({e.Status}). Check each node has one operator, and that a regex is valid PCRE2.", e);
        }
        using (filter)
        {
            try
            {
                return new FbmpSession(Context, config.Parser, config.Settings, filter, options);
            }
            catch (FbmpException e) when (e.Status is FbmpStatus.LicenseMissing or FbmpStatus.LicenseInvalid or FbmpStatus.LicenseExpired)
            {
                throw new InvalidOperationException(LicenseMessage(e.Status), e);
            }
            catch (FbmpException e)
            {
                throw new ArgumentException(
                    $"fbmp refused the '{config.Parser}' parser with these settings ({e.Status}). " +
                    "For pattern: two fields in a row need a literal between them, and %{...} must be closed.", e);
            }
        }
    }

    /// <summary>
    /// A session that keeps only the records one of <paramref name="tags"/> passes (a rule's step filters), each with
    /// a tag mask saying which: bit k is tag k - 1. The spec's own filter is not used.
    /// </summary>
    public FbmpSession TaggedSession(ParseConfig config, IReadOnlyList<FilterNode> tags)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(tags);
        FbmpSessionOptions options = ParseMapping.ToFbmpSessionOptions(config.Options);
        var compiled = new List<FbmpFilter>(tags.Count);
        try
        {
            for (int i = 0; i < tags.Count; i++)
            {
                try
                {
                    compiled.Add(ParseMapping.CompileFilter(tags[i])!);
                }
                catch (Exception e) when (e is FbmpException or ArgumentException)
                {
                    throw new ArgumentException(
                        $"fbmp refused the filter of step {i + 1}: {e.Message} Check it has one operator, and that a regex is valid PCRE2.", e);
                }
            }
            using FbmpFilter none = FbmpFilter.None();
            try
            {
                return new FbmpSession(Context, config.Parser, config.Settings, none, options, compiled);
            }
            catch (FbmpException e) when (e.Status is FbmpStatus.LicenseMissing or FbmpStatus.LicenseInvalid or FbmpStatus.LicenseExpired)
            {
                throw new InvalidOperationException(LicenseMessage(e.Status), e);
            }
            catch (FbmpException e)
            {
                throw new ArgumentException($"fbmp refused the '{config.Parser}' parser with these settings ({e.Status}).", e);
            }
        }
        finally
        {
            foreach (FbmpFilter f in compiled)
            {
                f.Dispose();
            }
        }
    }

    public static string LicenseMessage(FbmpStatus status) =>
        $"fbmp has no usable license ({status}). Set FBMP_LICENSE or FBMP_LICENSE_FILE in the MCP client's settings for " +
        "this server, or start it with --license-file. Ask the user for the license; do not make one up.";

    /// <summary>A record as the tools return it: text shortened, attributes as a map (a repeated key gets #2, #3, ...).</summary>
    public static RecordOut ToOut(FbmpRecord r, string? file, int maxRawChars = MaxRawChars, int maxValueChars = MaxValueChars)
    {
        var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < r.AttributeCount; i++)
        {
            FbmpKeyValue kv = r.GetAttribute(i);
            string key = kv.KeyString;
            string name = key;
            for (int n = 2; attrs.ContainsKey(name); n++)
            {
                name = $"{key}#{n}";
            }
            attrs[name] = Truncate(kv.ValueString, maxValueChars);
        }
        bool malformed = (r.Flags & 1) != 0;
        bool truncated = (r.Flags & 2) != 0;
        return new RecordOut(
            file, r.LineNumber, r.HasTime ? Iso(r.TimestampNs) : null, attrs, Truncate(r.RawString.TrimEnd('\r', '\n'), maxRawChars),
            malformed ? true : null, truncated ? true : null);
    }

    /// <summary>Nanoseconds since 1970 as ISO 8601 UTC, without trailing zeros.</summary>
    public static string Iso(long ns)
    {
        try
        {
            return DateTimeOffset.UnixEpoch.AddTicks(ns / 100).UtcDateTime
                .ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return ns.ToString(CultureInfo.InvariantCulture) + "ns";
        }
    }

    public static string Truncate(string s, int max) =>
        s.Length <= max ? s : string.Concat(s.AsSpan(0, max), $"… [{s.Length - max} more characters]");

    public void Dispose()
    {
        if (_context.IsValueCreated)
        {
            _context.Value.Dispose();
        }
        foreach (FbmpPluginRegistry.Use p in _plugins)
        {
            p.Dispose();
        }
    }
}
