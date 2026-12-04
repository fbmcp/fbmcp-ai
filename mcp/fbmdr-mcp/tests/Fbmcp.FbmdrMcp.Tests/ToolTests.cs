// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.FbmdrMcp.Tools;
using ModelContextProtocol;

namespace Fbmcp.FbmdrMcp.Tests;

public sealed class ToolTests : IDisposable
{
    private const string Fields =
        """[{"name":"id","type":"int64"},{"name":"level"},{"name":"at","type":"timestamp","path":"$.time"}]""";

    private const string Input =
        """
        {"id":1,"level":"INFO","time":"2024-05-01T12:00:00Z"}
        {"id":2,"level":"ERROR","time":"2024-05-01T12:00:01Z"}
        {"id":"oops","level":"WARN","time":"2024-05-01T12:00:02Z"}
        """;

    private readonly TestServer _s = new(output: true);

    public void Dispose() => _s.Dispose();

    private static string Config(string reporters = "[]") => $$"""{"input":{"format":"ndjson","fields":{{Fields}}},"reporters":{{reporters}}}""";

    [Fact]
    public void List_reporters_names_the_built_in_types_and_hides_the_preview_reporter()
    {
        ReportersOut r = _s.Tools.ListReporters();

        Assert.Contains(r.Reporters, x => x.Type == "csv" && x.RunReportAllows);
        Assert.Contains(r.Reporters, x => x.Type == "http" && !x.RunReportAllows);
        Assert.DoesNotContain(r.Reporters, x => x.Type == PreviewReporter.TypeName);
    }

    [Fact]
    public void Preview_shows_typed_rows_and_counts_rejected_records()
    {
        PreviewOut r = _s.Tools.PreviewReport(Json.Of(Config()), text: Input);

        Assert.Equal(["id", "level", "at"], r.Columns.Select(c => c.Name));
        Assert.Equal("int64", r.Columns[0].Type);
        Assert.Equal(2, r.Shown);
        Assert.Equal(2, r.Rows[1].GetProperty("id").GetInt64());
        Assert.Equal("2024-05-01T12:00:01Z", r.Rows[1].GetProperty("at").GetString());
        Assert.Equal(3UL, r.Stats.RecordsIn);
        Assert.Equal(1UL, r.Stats.RowsRejected);
        Assert.Contains("rejected", r.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void Preview_reads_a_file_and_stops_showing_at_max_rows()
    {
        _s.Write("data/events.ndjson", string.Concat(Enumerable.Range(0, 100).Select(i => $"{{\"id\":{i},\"level\":\"INFO\"}}\n")));
        PreviewOut r = _s.Tools.PreviewReport(Json.Of(Config()), file: "data/events.ndjson", maxRows: 5);

        Assert.Equal("data/events.ndjson", r.Source);
        Assert.Equal(5, r.Shown);
        Assert.Equal(100UL, r.Stats.RowsOut);
    }

    [Fact]
    public void Preview_with_records_path_takes_the_nested_array()
    {
        const string config = """{"input":{"records":"$.data.items[*]","fields":[{"name":"n","type":"int32"}]}}""";
        PreviewOut r = _s.Tools.PreviewReport(Json.Of(config), text: """{"data":{"items":[{"n":1},{"n":2},{"n":3}]}}""");

        Assert.Equal([1, 2, 3], r.Rows.Select(x => x.GetProperty("n").GetInt32()));
    }

    [Fact]
    public void Preview_never_runs_the_configs_reporters()
    {
        string target = Path.Combine(_s.Temp, "should-not-exist.csv");
        string config = Config($$"""[{"type":"csv","path":"{{target.Replace("\\", "\\\\", StringComparison.Ordinal)}}"}]""");
        _ = _s.Tools.PreviewReport(Json.Of(config), text: Input);

        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Check_config_opens_file_reporters_in_a_temp_folder()
    {
        CheckOut r = _s.Tools.CheckConfig(Json.Of(Config("""[{"type":"csv","path":"out.csv"},{"type":"sqlite","path":"x.db","mode":"replace"}]""")));

        Assert.True(r.Ok, r.Error);
        Assert.Equal(3, r.Fields.Count);
        Assert.Equal("$.time", r.Fields[2].Path);
        Assert.All(r.Reporters, x => Assert.True(x.Checked));
        Assert.Empty(r.RunReportProblems);
        Assert.False(File.Exists(Path.Combine(_s.Root, "out.csv")));
    }

    [Fact]
    public void Check_config_reports_wrong_options_and_unknown_types()
    {
        CheckOut bad = _s.Tools.CheckConfig(Json.Of(Config("""[{"type":"csv","path":"out.csv","delimiter":"too long"}]""")));
        Assert.False(bad.Ok);
        Assert.False(string.IsNullOrEmpty(bad.Error));

        CheckOut unknown = _s.Tools.CheckConfig(Json.Of(Config("""[{"type":"parquet","path":"x"}]""")));
        Assert.False(unknown.Ok);
        Assert.Contains("parquet", unknown.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_config_marks_http_unchecked_and_names_what_run_report_would_refuse()
    {
        CheckOut r = _s.Tools.CheckConfig(Json.Of(Config("""[{"type":"http","url":"https://example.invalid/x"},{"type":"csv","path":"-"}]""")));

        Assert.True(r.Ok, r.Error);
        Assert.False(r.Reporters[0].Checked);
        Assert.Equal(2, r.RunReportProblems.Count);
    }

    [Fact]
    public void Env_and_plugins_are_refused_unless_allowed()
    {
        string withEnv = Config("""[{"type":"csv","path":"${env:HOME}/x.csv"}]""");
        CheckOut r = _s.Tools.CheckConfig(Json.Of(withEnv));
        Assert.False(r.Ok);
        Assert.Contains("--allow-env", r.Error, StringComparison.Ordinal);

        Assert.Throws<McpException>(() => _s.Tools.PreviewReport(
            Json.Of("""{"runtime":{"plugin_dirs":["/tmp"]},"input":{"fields":[{"name":"x"}]}}"""), text: "{}"));
        Assert.Throws<McpException>(() => _s.Tools.PreviewReport(
            Json.Of("""{"input":{"fields":[{"name":"x"}]},"reporters":[{"type":"csv","plugin":"/tmp/x.so"}]}"""), text: "{}"));
    }

    [Fact]
    public void Run_report_writes_files_below_the_output_folder()
    {
        _s.Write("events.ndjson", Input);
        RunOut r = _s.Tools.RunReport(
            Json.Of(Config("""[{"type":"csv","path":"csv/report.csv"},{"type":"json","path":"report.json","layout":"array"},{"type":"xlsx","path":"report.xlsx"}]""")),
            "events.ndjson", folder: "run1");

        Assert.Equal(2UL, r.Stats.RowsOut);
        Assert.Equal(3, r.Stats.Reporters.Count);
        Assert.Equal(
            [Path.Combine("run1", "csv", "report.csv"), Path.Combine("run1", "report.json"), Path.Combine("run1", "report.xlsx")],
            r.Files.Select(f => f.Path));
        string csv = File.ReadAllText(Path.Combine(_s.Guard.Output!, "run1", "csv", "report.csv"));
        Assert.StartsWith("id,level,at\n1,INFO,2024-05-01T12:00:00Z\n", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_report_does_not_replace_files_unless_told_to()
    {
        _s.Write("events.ndjson", Input);
        var config = Json.Of(Config("""[{"type":"csv","path":"report.csv"}]"""));
        _ = _s.Tools.RunReport(config, "events.ndjson");

        McpException e = Assert.Throws<McpException>(() => _s.Tools.RunReport(config, "events.ndjson"));
        Assert.Contains("overwrite", e.Message, StringComparison.Ordinal);
        Assert.Equal(2UL, _s.Tools.RunReport(config, "events.ndjson", overwrite: true).Stats.RowsOut);
    }

    [Theory]
    [InlineData("""[{"type":"csv","path":"../escape.csv"}]""", "outside")]
    [InlineData("""[{"type":"csv","path":"/tmp/abs.csv"}]""", "relative")]
    [InlineData("""[{"type":"csv","path":"-"}]""", "stdout")]
    [InlineData("""[{"type":"http","url":"https://example.invalid"}]""", "--allow-http")]
    [InlineData("""[]""", "empty")]
    public void Run_report_refuses_paths_and_reporters_it_does_not_allow(string reporters, string expected)
    {
        _s.Write("events.ndjson", Input);
        McpException e = Assert.Throws<McpException>(() => _s.Tools.RunReport(Json.Of(Config(reporters)), "events.ndjson"));
        Assert.Contains(expected, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_report_is_off_without_an_output_folder_and_input_must_be_in_a_root()
    {
        using var readOnly = new TestServer();
        readOnly.Write("events.ndjson", Input);
        McpException off = Assert.Throws<McpException>(() =>
            readOnly.Tools.RunReport(Json.Of(Config("""[{"type":"null"}]""")), "events.ndjson"));
        Assert.Contains("--output", off.Message, StringComparison.Ordinal);

        Assert.Throws<McpException>(() => _s.Tools.RunReport(Json.Of(Config("""[{"type":"null"}]""")), "/etc/hosts"));
    }

    [Fact]
    public void Server_info_says_what_is_allowed()
    {
        ServerInfoOut r = _s.Tools.ServerInfo();

        Assert.True(r.WritingAllowed);
        Assert.False(r.AllowHttp);
        Assert.False(r.AllowEnv);
        Assert.Equal([_s.Guard.Roots[0]], r.Roots);
        Assert.False(string.IsNullOrEmpty(r.FbmdrVersion));
        Assert.True(r.License.Usable);
        Assert.False(string.IsNullOrEmpty(r.License.Customer));
    }

    [Fact]
    public void Without_a_license_reports_say_how_to_get_one()
    {
        using var unlicensed = new TestServer(licensed: false);

        Assert.Equal("Missing", unlicensed.Tools.ServerInfo().License.State);
        McpException e = Assert.Throws<McpException>(() => unlicensed.Tools.PreviewReport(Json.Of(Config()), text: Input));
        Assert.Contains("FBMDR_LICENSE", e.Message, StringComparison.Ordinal);
        // Listing reporters runs no report, so it works without a license.
        Assert.NotEmpty(unlicensed.Tools.ListReporters().Reporters);
    }
}
