// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.FbmpMcp.Tools;
using ModelContextProtocol;

namespace Fbmcp.FbmpMcp.Tests;

public sealed class ToolTests : IDisposable
{
    private const string Pattern = """{ "parser": "pattern", "settings": { "pattern": "%{ts:iso8601} [%{level}] %{logger}: %{msg}" } }""";

    private const string Log = """
        2024-05-01T12:00:00Z [INFO] app.Web: started
        2024-05-01T12:00:01Z [ERROR] app.Db: query timeout after 30s
        2024-05-02T08:15:00Z [WARN] app.Db: slow query
        2024-05-02T09:00:00Z [ERROR] app.Web: request timeout

        """;

    private readonly TestServer _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Try_parser_shows_time_and_attributes()
    {
        TryOut r = _s.Parse.TryParser(Json.Of(Pattern), text: Log);

        Assert.Equal(4UL, r.Counts.Seen);
        Assert.Equal(4UL, r.Counts.Kept);
        Assert.Equal(0, r.Counts.KeptWithoutTime);
        RecordOut second = r.Records[1];
        Assert.Equal("2024-05-01T12:00:01Z", second.Time);
        Assert.Equal("ERROR", second.Attributes["level"]);
        Assert.Equal("app.Db", second.Attributes["logger"]);
        Assert.Equal("query timeout after 30s", second.Attributes["msg"]);
        Assert.Equal(2UL, second.Line);
    }

    [Fact]
    public void Try_parser_applies_the_filter()
    {
        const string parse = """
            { "parser": "pattern", "settings": { "pattern": "%{ts:iso8601} [%{level}] %{logger}: %{msg}" },
              "filter": { "and": [ { "attribute": "level", "equals": "ERROR" }, { "contains": "TIMEOUT", "caseInsensitive": true } ] } }
            """;
        TryOut r = _s.Parse.TryParser(Json.Of(parse), text: Log);

        // fbmp skips lines that cannot match without parsing them, so fewer than 4 are seen.
        Assert.Equal(2UL, r.Counts.Kept);
        Assert.All(r.Records, x => Assert.Equal("ERROR", x.Attributes["level"]));
    }

    [Fact]
    public void Try_parser_shows_lines_it_could_not_read()
    {
        const string parse = """{ "parser": "pattern", "settings": { "pattern": "%{ts:iso8601} [%{level}] %{msg}" }, "options": { "multiline": false } }""";
        TryOut r = _s.Parse.TryParser(Json.Of(parse), text: "2024-05-01T12:00:00Z [INFO] ok\nnot a log line\n");

        Assert.Equal(1UL, r.Counts.Kept);
        Assert.Equal(1UL, r.Counts.Malformed);
        RecordOut bad = Assert.Single(r.MalformedSamples);
        Assert.Equal("not a log line", bad.Raw);
        Assert.True(bad.Malformed);
    }

    [Fact]
    public void Try_parser_reads_the_start_of_a_file_and_cuts_at_a_line()
    {
        _s.Write("logs/app.log", Log);
        TryOut r = _s.Parse.TryParser(Json.Of(Pattern), file: "logs/app.log", maxBytes: 60);

        Assert.True(r.Source.Cut);
        Assert.Equal("logs/app.log", r.Source.Name);
        Assert.Single(r.Records);
        Assert.Contains(r.Warnings, w => w.Contains("cut", StringComparison.Ordinal));
    }

    [Fact]
    public void Try_parser_warns_about_settings_fbmp_ignores_and_missing_times()
    {
        TryOut r = _s.Parse.TryParser(Json.Of("""{ "parser": "pattern", "settings": { "pattern": "[%{level}] %{msg}", "patern": "x" } }"""),
            text: "[INFO] hello\n");

        Assert.Contains(r.Warnings, w => w.Contains("'patern'", StringComparison.Ordinal));
        Assert.Contains(r.Warnings, w => w.Contains("No record has a time", StringComparison.Ordinal));
    }

    [Fact]
    public void Unknown_keys_and_plugins_in_parse_are_refused()
    {
        McpException unknown = Assert.Throws<McpException>(() => _s.Parse.TryParser(Json.Of("""{ "parser": "lines", "setings": {} }"""), text: "x"));
        Assert.Contains("setings", unknown.Message, StringComparison.Ordinal);

        McpException plugins = Assert.Throws<McpException>(() => _s.Parse.TryParser(Json.Of("""{ "parser": "lines", "plugins": ["x.dylib"] }"""), text: "x"));
        Assert.Contains("--plugin", plugins.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_parse_reports_ok_and_errors()
    {
        Assert.True(_s.Parsers.CheckParse(Json.Of(Pattern)).Ok);

        CheckOut bad = _s.Parsers.CheckParse(Json.Of("""{ "parser": "pattern", "settings": { "pattern": "%{a}%{b}" } }"""));
        Assert.False(bad.Ok);
        Assert.Contains("pattern", bad.Error, StringComparison.Ordinal);

        CheckOut unknown = _s.Parsers.CheckParse(Json.Of("""{ "parser": "nope" }"""));
        Assert.False(unknown.Ok);
        Assert.Contains("Unknown parser", unknown.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_files_reads_a_folder_with_a_glob_and_stops_early()
    {
        _s.Write("logs/a.log", Log);
        _s.Write("logs/b.log", Log);
        _s.Write("logs/skip.txt", "ignored\n");

        ParseFilesOut all = _s.Parse.ParseFiles(Json.Of(Pattern), ["logs"], glob: "*.log");
        Assert.Equal(2, all.Files);
        Assert.Equal(8UL, all.Kept);
        Assert.False(all.StoppedEarly);
        Assert.Equal(["logs/a.log", "logs/b.log"], all.PerFile.Select(f => f.File));
        Assert.Equal("logs/a.log", all.Records[0].File);

        ParseFilesOut some = _s.Parse.ParseFiles(Json.Of(Pattern), ["logs/*.log"], maxRecords: 3);
        Assert.True(some.StoppedEarly);
        Assert.Equal(3, some.Shown);
    }

    [Fact]
    public void Count_matches_groups_by_attribute_and_day()
    {
        _s.Write("logs/a.log", Log);
        CountMatchesOut c = _s.Parse.CountMatches(Json.Of(Pattern), ["logs/a.log"], groupBy: "level", perDay: true);

        Assert.Equal(4UL, c.Kept);
        Assert.Equal("2024-05-01T12:00:00Z", c.FirstTime);
        Assert.Equal("2024-05-02T09:00:00Z", c.LastTime);
        Assert.Equal(new ValueCountOut("ERROR", 2), c.TopValues![0]);
        Assert.Equal([new DayCountOut("2024-05-01", 2), new DayCountOut("2024-05-02", 2)], c.PerDay!);
    }

    [Fact]
    public void Paths_outside_the_roots_are_refused()
    {
        McpException e = Assert.Throws<McpException>(() => _s.Parse.TryParser(Json.Of(Pattern), file: "/etc/hosts"));
        Assert.Contains("outside the folders", e.Message, StringComparison.Ordinal);

        Assert.Throws<McpException>(() => _s.Parse.ParseFiles(Json.Of(Pattern), ["../"]));
    }

    [Fact]
    public void A_link_that_leads_outside_the_roots_is_refused()
    {
        string link = Path.Combine(_s.Root, "hosts");
        File.CreateSymbolicLink(link, "/etc/hosts");

        Assert.Throws<McpException>(() => _s.Parse.TryParser(Json.Of(Pattern), file: "hosts"));
        _s.Write("logs/a.log", Log);
        Directory.CreateSymbolicLink(Path.Combine(_s.Root, "logs", "etc"), "/etc");
        ParseFilesOut r = _s.Parse.ParseFiles(Json.Of(Pattern), ["logs"]);
        Assert.Equal(["logs/a.log"], r.PerFile.Select(f => f.File));
    }

    [Fact]
    public void Server_info_reports_a_usable_license_and_the_roots()
    {
        ServerInfoOut info = _s.Parsers.ServerInfo();
        Assert.True(info.License.Usable);
        Assert.Equal(_s.Guard.Roots, info.Roots);
        Assert.Matches(@"^\d+\.\d+\.\d+", info.FbmpVersion);
    }

    [Fact]
    public void List_parsers_lists_the_built_in_parsers()
    {
        ParsersOut p = _s.Parsers.ListParsers();
        Assert.Equal(["lines", "pattern", "jsonl", "syslog", "logfmt", "csv", "xml"], p.Parsers.Select(x => x.Name));
    }
}
