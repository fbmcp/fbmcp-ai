// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json;
using Fbmp;
using ModelContextProtocol.Server;
using static Fbmcp.FbmpMcp.Tools.ToolSupport;

namespace Fbmcp.FbmpMcp.Tools;

internal sealed record SettingOut(string Name, string Meaning);

internal sealed record ParserOut(string Name, string Use, IReadOnlyList<SettingOut> Settings, string Attributes, string? Example = null);

internal sealed record ParsersOut(
    IReadOnlyList<ParserOut> Parsers, IReadOnlyList<string> PluginParsers, string ParseSection, string Filter, string Options);

internal sealed record CheckOut(bool Ok, string Parser, IReadOnlyDictionary<string, string> Settings, bool HasFilter, IReadOnlyList<string> Warnings, string? Error = null);

internal sealed record LicenseOut(string State, bool Usable, bool InGrace, bool ExpiringSoon, string? Customer, string? ExpiresAt);

internal sealed record ServerInfoOut(
    string ServerVersion, string FbmpVersion, LicenseOut License, int Threads, ulong MemoryBudgetBytes,
    IReadOnlyList<string> Roots, IReadOnlyList<string> PluginParsers);

/// <summary>What fbmp can parse, whether a parse section is accepted, and the server's own state.</summary>
[McpServerToolType]
internal sealed class ParserTools(FbmpEngine engine, PathGuard guard)
{
    private static readonly ParserOut[] BuiltIn =
    [
        new("lines", "Any text log: every line is one record, with no time.", [], "msg (the line)"),
        new("pattern", "Logs with a fixed layout. Fields are %{name}; the time is %{ts} with an optional type.",
            [
                new("pattern", "The template. Required. %{ts:iso8601|rfc3164|clf|epoch|epoch_ms|epoch_us|epoch_ns|auto} is the time, " +
                               "%{_} is dropped, any other %{name} becomes an attribute. A field ends at the literal after it; the last " +
                               "field takes the rest. A space matches one or more spaces or tabs. Two fields in a row are refused."),
                new("multiline", "true (default): a line that does not match continues the record before it (stack traces)."),
            ],
            "one per %{name}, in template order",
            "\"%{ts:iso8601} [%{level}] %{thread} %{logger}: %{msg}\" reads \"2024-05-01T12:30:46.001Z [ERROR] worker-3 app.Db: query timeout\""),
        new("jsonl", "One JSON object per line.",
            [new("time_keys", "Comma list of keys holding the time. Default time,ts,timestamp,@timestamp,@t,t.")],
            "every top-level key except the time key; strings unquoted, other values as JSON text"),
        new("syslog", "RFC 5424 and RFC 3164 (BSD) syslog, detected per line.",
            [new("year", "Year for RFC 3164 times, which have none. Default: options.defaultYear (the current year).")],
            "pri, hostname, app_name, procid, msgid, sd_id and structured-data parameters, msg"),
        new("logfmt", "key=value pairs separated by spaces.",
            [new("time_keys", "As for jsonl.")],
            "every key except the time key; quoted values unquoted"),
        new("csv", "Delimited records (CSV, TSV, ...).",
            [
                new("delimiter", ", (default), tab, ;, |, ..."),
                new("quote", "Default \"."),
                new("header", "true (default): the first line names the columns."),
                new("columns", "Explicit mapping, comma list of name=column (header name or 0-based index). ts=... makes it the time."),
                new("quoted_newlines", "true: newlines may be inside quoted fields (parsed on one thread)."),
                new("time_keys", "Header names that hold the time when columns is not given."),
            ],
            "one per column, named by the header, c0, c1, ... without one, or by columns"),
        new("xml", "One record per element at a path; the whole document is read at once. No DOCTYPE.",
            [
                new("record_path", "The path of the record elements from the root, e.g. /Reservations/Reservation. Required. Namespace prefixes are ignored."),
                new("inherit", "Comma list of ancestors of the records whose fields every record gets, keyed under the ancestor's name (Reservation.id)."),
                new("max_depth", "Deepest element read, 1-1024. Default 64."),
                new("time_keys", "Field names that hold the time, e.g. date or Arrival."),
            ],
            "the record's attributes and text by name; descendants by their path below it (Guest.Country, Guest.type); a repeated child gives its key twice",
            "record_path /Stats/Day reads <Stats><Day date=\"2024-05-01\"><Rooms>40</Rooms></Day></Stats> as date=2024-05-01, Rooms=40"),
    ];

    private const string ParseSectionHelp =
        "Every tool takes 'parse': the same object as a workflow config's \"parse\" section, so a working one can be pasted " +
        "into the workflow. Keys: parser (required), settings (object), options (object), filter (object). Unknown keys are errors. " +
        "context and plugins are not used here.";

    private const string FilterHelp =
        "filter: one operator per node. {\"all\":true}, {\"none\":true}, {\"timeRange\":{\"from\":\"2024-05-01T00:00:00Z\",\"to\":\"...\"}}, " +
        "{\"contains\":\"x\"}, {\"equals\":\"x\"}, {\"prefix\":\"x\"}, {\"regex\":\"PCRE2\"}, {\"exists\":true} (needs attribute), " +
        "{\"and\":[...]}, {\"or\":[...]}, {\"not\":{...}}. Text operators test the raw record, or the attribute named in \"attribute\". " +
        "\"caseInsensitive\":true for contains, equals, prefix, regex. Example: {\"and\":[{\"attribute\":\"level\",\"equals\":\"ERROR\"}," +
        "{\"contains\":\"timeout\",\"caseInsensitive\":true}]}";

    private const string OptionsHelp =
        "options: multiline (true), keepMalformed (false: lines the parser cannot read are dropped and counted), defaultYear (0: this year), " +
        "lineNumbers (true), maxRecords (0: no limit), encoding (auto, utf8, utf16le, utf16be), assumeSorted, copyStrings.";

    [McpServerTool(Name = "list_parsers", Title = "List fbmp parsers", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists fbmp's parsers with their settings and the attributes they write, the parsers added by plugins, and how to " +
        "write the 'parse' object (parser, settings, options, filter) the other tools take. Call it first when you do not " +
        "know which parser fits a log.")]
    public ParsersOut ListParsers() => Run(() =>
        new ParsersOut(BuiltIn, engine.PluginParsers, ParseSectionHelp, FilterHelp, OptionsHelp));

    [McpServerTool(Name = "check_parse", Title = "Check a parse section", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Checks a 'parse' object without reading any file: fbmp builds the parser and the filter exactly as a workflow run " +
        "would. Returns ok, or the error to fix, plus warnings (settings fbmp ignores, values it reads differently). " +
        "Use try_parser to see what the parser makes of real lines.")]
    public CheckOut CheckParse(
        [Description("The parse section: {\"parser\":..., \"settings\":{...}, \"options\":{...}, \"filter\":{...}}. See list_parsers.")]
        JsonElement parse) => Run(() =>
    {
        ParseSpec spec;
        try
        {
            spec = engine.ReadSpec(parse);
        }
        catch (ArgumentException e)
        {
            string parser = parse.ValueKind == JsonValueKind.Object && parse.TryGetProperty("parser", out JsonElement p) && p.ValueKind == JsonValueKind.String
                ? p.GetString()!
                : "";
            return new CheckOut(false, parser, new Dictionary<string, string>(), false, [], e.Message);
        }
        try
        {
            using FbmpSession session = engine.Session(spec.Config);
            return new CheckOut(true, spec.Config.Parser, spec.Config.Settings, spec.Config.Filter is not null, spec.Warnings);
        }
        catch (ArgumentException e)
        {
            return new CheckOut(false, spec.Config.Parser, spec.Config.Settings, spec.Config.Filter is not null, spec.Warnings, e.Message);
        }
    });

    [McpServerTool(Name = "server_info", Title = "fbmp version, license and allowed folders", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "The fbmp version, whether its license lets it parse, its threads and memory budget, the folders this server may " +
        "read, and the plugin parsers. Call it when a tool reports a license or path problem.")]
    public ServerInfoOut ServerInfo() => Run(() =>
    {
        FbmpContext ctx = engine.Context;
        FbmpLicenseInfo l = ctx.GetLicenseInfo();
        var license = new LicenseOut(
            l.State.ToString(), l.Usable, l.InGrace, l.ExpiringSoon,
            string.IsNullOrEmpty(l.Customer) ? null : l.Customer,
            l.ExpiresAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(l.ExpiresAt).UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null);
        return new ServerInfoOut(
            typeof(ParserTools).Assembly.GetName().Version?.ToString(3) ?? "", FbmpEngine.Version, license,
            ctx.Threads, ctx.MemoryBudget, guard.Roots, engine.PluginParsers);
    });
}
