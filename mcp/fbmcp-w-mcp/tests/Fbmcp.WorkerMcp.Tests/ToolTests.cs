// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using Fbmcp.WorkerMcp.Tools;
using ModelContextProtocol;

namespace Fbmcp.WorkerMcp.Tests;

public sealed class ToolTests : IDisposable
{
    private const string Log =
        "2024-05-01T12:00:00Z [INFO] t1 main: started\n" +
        "2024-05-01T12:00:01Z [ERROR] t1 disk: write timeout\n" +
        "2024-05-01T12:00:02Z [WARN] t2 net: slow answer\n" +
        "2024-05-02T08:00:00Z [ERROR] t2 net: connect timeout\n";

    private readonly TestServer _s = new(output: true);

    public void Dispose() => _s.Dispose();

    /// <summary>A workflow: ERROR lines from logs/*.log in a ZIP, the terminal from the archive name.</summary>
    private static string Workflow(string reporters = """[{"type":"sqlite","path":"out/report.db","mode":"append"}]""", string id = "driver-logs") => $$"""
        {
          "schemaVersion": 10,
          "id": "{{id}}",
          "extract": { "kind": "zip", "folder": "logs", "match": { "extensions": [".log"], "recursive": true } },
          "parse": {
            "parser": "pattern",
            "settings": { "pattern": "%{ts:iso8601} [%{level}] %{thread} %{logger}: %{msg}" },
            "filter": { "attribute": "level", "equals": "ERROR" }
          },
          "report": { "attributes": ["level", "logger", "msg"], "reporters": {{reporters}} },
          "terminal": { "source": "archiveName", "pattern": "^T(?<terminal>\\d+)_", "onMissing": { "action": "fail" } },
          "summary": { "groupBy": ["terminal", "day"], "reporters": [{ "type": "csv", "path": "out/summary.csv" }] }
        }
        """;

    private string Archive(string name = "T0042_setup.zip") =>
        _s.Zip(name, new Dictionary<string, string> { ["logs/app.log"] = Log, ["readme.txt"] = "not a log" });

    [Fact]
    public void Help_has_the_schema_the_parsers_and_the_filters()
    {
        HelpOut r = WorkflowTools.WorkflowHelp();

        Assert.True(r.Schema.GetProperty("properties").TryGetProperty("extract", out _));
        Assert.Contains("pattern", r.Parsers["pattern"]);
        Assert.Contains("timeRange", r.Filters, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_accepts_a_good_workflow()
    {
        ValidateOut r = _s.Tools.ValidateWorkflow(Json.Of(Workflow()));

        Assert.True(r.Ok, string.Join("; ", r.Issues.Select(i => $"{i.Path}: {i.Message}")));
        Assert.Equal("driver-logs", r.WorkflowId);
        Assert.False(string.IsNullOrEmpty(r.Hash));
        Assert.Empty(r.RunWorkflowProblems);
    }

    [Fact]
    public void Validate_reports_config_errors_and_native_errors()
    {
        ValidateOut unknownKey = _s.Tools.ValidateWorkflow(Json.Of(Workflow().Replace("\"schemaVersion\": 10,", "\"schemaVersion\": 10, \"typo\": true,", StringComparison.Ordinal)));
        Assert.False(unknownKey.Ok);

        ValidateOut noReporters = _s.Tools.ValidateWorkflow(Json.Of(Workflow("[]")));
        Assert.False(noReporters.Ok);
        Assert.Contains(noReporters.Issues, i => i.Path == "report.reporters");

        // fbmp itself refuses a parser it does not have.
        ValidateOut badParser = _s.Tools.ValidateWorkflow(Json.Of(Workflow().Replace("\"parser\": \"pattern\"", "\"parser\": \"nope\"", StringComparison.Ordinal)));
        Assert.False(badParser.Ok);
        Assert.Contains(badParser.Issues, i => i.Severity == "error" && i.Path.StartsWith("parse", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_names_what_run_workflow_would_refuse()
    {
        ValidateOut r = _s.Tools.ValidateWorkflow(Json.Of(Workflow("""[{"type":"http","url":"https://example.invalid/x"},{"type":"csv","path":"/tmp/abs.csv"}]""")));

        Assert.True(r.Ok, string.Join("; ", r.Issues.Select(i => i.Message)));
        Assert.Equal(2, r.RunWorkflowProblems.Count);
    }

    [Fact]
    public void Plugins_and_env_are_refused()
    {
        ValidateOut plugin = _s.Tools.ValidateWorkflow(Json.Of(Workflow().Replace("\"parser\": \"pattern\",", "\"parser\": \"pattern\", \"plugins\": [\"x.so\"],", StringComparison.Ordinal)));
        Assert.False(plugin.Ok);
        Assert.Contains("native code", plugin.Issues[0].Message, StringComparison.Ordinal);

        ValidateOut env = _s.Tools.ValidateWorkflow(Json.Of(Workflow("""[{"type":"csv","path":"${env:HOME}/x.csv"}]""")));
        Assert.False(env.Ok);
        Assert.Contains("--allow-env", env.Issues[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_source_workflow_is_checked_but_never_run()
    {
        Archive();
        JsonElement wf = Json.Of("""
            {"schemaVersion": 10, "id": "orders",
             "source": {"kind": "db", "terminal": "shop", "db": {"driver": "mysql",
               "connection": "host=db user=reader password=${env:SHOP_DB_PASSWORD} database=shop", "table": "orders"}},
             "report": {"attributes": ["total"], "reporters": [{"type": "csv", "path": "orders.csv"}]}}
            """);

        ValidateOut v = _s.Tools.ValidateWorkflow(wf);
        Assert.True(v.Ok, string.Join("; ", v.Issues.Select(i => i.Path + ": " + i.Message)));
        Assert.Contains("fbmcp run", v.Note, StringComparison.Ordinal);

        Exception e = Assert.ThrowsAny<Exception>(() => _s.Tools.PreviewWorkflow(["T0042_setup.zip"], wf));
        Assert.Contains("does not run it", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Preview_shows_the_rows_the_terminal_and_the_summary_and_writes_nothing()
    {
        Archive();
        PreviewOut r = _s.Tools.PreviewWorkflow(["T0042_setup.zip"], Json.Of(Workflow()));

        Assert.Equal("succeeded", r.Status);
        Assert.Equal(2, r.Shown);
        Assert.Equal(1, r.Counts.Files);
        Assert.Equal(2UL, r.Counts.RecordsMatched);
        Assert.Equal(2UL, r.Counts.RowsOut);
        Assert.Contains("msg", r.Columns);
        Assert.Contains("terminal", r.Columns);
        Assert.Equal("write timeout", r.Rows[0].GetProperty("msg").GetString());
        Assert.Equal("0042", r.Rows[0].GetProperty("terminal").GetString());
        Assert.Equal("0042", r.Archives.Single().Terminal);
        Assert.Equal("T0042_setup.zip", r.Archives.Single().Path);
        Assert.Equal(2, r.Summary.Count);
        Assert.All(r.Summary, s => Assert.Equal(1, s.Matched));
        Assert.False(Directory.Exists(Path.Combine(_s.Root, "out")));
        Assert.False(Directory.Exists(_s.Guard.Output!) && Directory.EnumerateFileSystemEntries(_s.Guard.Output!).Any());
    }

    [Fact]
    public void Preview_takes_folders_and_stops_showing_at_max_rows()
    {
        Archive("inbox/T0001_a.zip");
        Archive("inbox/T0002_b.zip");
        PreviewOut r = _s.Tools.PreviewWorkflow(["inbox"], Json.Of(Workflow()), glob: "*.zip", maxRows: 3);

        Assert.Equal(2, r.Archives.Count);
        Assert.Equal(3, r.Shown);
        Assert.Equal(4UL, r.Counts.RowsOut);
    }

    [Fact]
    public void Preview_explains_when_no_file_matches()
    {
        _s.Zip("T0042_other.zip", new Dictionary<string, string> { ["other/app.txt"] = Log });
        PreviewOut r = _s.Tools.PreviewWorkflow(["T0042_other.zip"], Json.Of(Workflow()));

        Assert.Equal(0, r.Counts.Files);
        Assert.Contains("extract", r.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void Preview_of_an_invalid_workflow_returns_the_issues()
    {
        Archive();
        // The reporters are replaced in a preview, so an empty list is fine there; an unknown onMissing action is not.
        string bad = Workflow().Replace("\"action\": \"fail\"", "\"action\": \"explode\"", StringComparison.Ordinal);
        PreviewOut r = _s.Tools.PreviewWorkflow(["T0042_setup.zip"], Json.Of(bad));

        Assert.Equal("invalid", r.Status);
        Assert.Contains(r.Issues, i => i.Path.StartsWith("terminal", StringComparison.Ordinal));
    }

    [Fact]
    public void Archives_must_be_in_a_root()
    {
        string outside = Path.Combine(_s.Temp, "outside.zip");
        File.WriteAllText(outside, "x");

        McpException e = Assert.Throws<McpException>(() => _s.Tools.PreviewWorkflow([outside], Json.Of(Workflow())));
        Assert.Contains("outside the folders", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_writes_the_reports_and_the_run_record_below_the_output_folder()
    {
        Archive();
        RunOut r = _s.Tools.RunWorkflow(["T0042_setup.zip"], Json.Of(Workflow()), folder: "run1");

        Assert.Equal("succeeded", r.Status);
        Assert.Equal(2UL, r.Counts.RowsOut);
        Assert.Equal(
            [Path.Combine("run1", "out", "report.db"), Path.Combine("run1", "out", "summary.csv")],
            r.Written.Select(w => w.Path));
        Assert.True(File.Exists(Path.Combine(_s.Guard.Output!, r.RunRecord)));
        string summary = File.ReadAllText(Path.Combine(_s.Guard.Output!, "run1", "out", "summary.csv"));
        Assert.Contains("0042", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_does_not_replace_files_unless_told_to()
    {
        Archive();
        JsonElement wf = Json.Of(Workflow("""[{"type":"csv","path":"report.csv"}]"""));
        _ = _s.Tools.RunWorkflow(["T0042_setup.zip"], wf);

        McpException e = Assert.Throws<McpException>(() => _s.Tools.RunWorkflow(["T0042_setup.zip"], wf));
        Assert.Contains("overwrite", e.Message, StringComparison.Ordinal);
        Assert.Equal("succeeded", _s.Tools.RunWorkflow(["T0042_setup.zip"], wf, overwrite: true).Status);
    }

    [Theory]
    [InlineData("""[{"type":"csv","path":"../escape.csv"}]""", "outside")]
    [InlineData("""[{"type":"csv","path":"/tmp/abs.csv"}]""", "absolute")]
    [InlineData("""[{"type":"csv","path":"-"}]""", "stdout")]
    [InlineData("""[{"type":"http","url":"https://example.invalid"}]""", "--allow-http")]
    public void Run_refuses_paths_and_reporters_it_does_not_allow(string reporters, string expected)
    {
        Archive();
        McpException e = Assert.Throws<McpException>(() => _s.Tools.RunWorkflow(["T0042_setup.zip"], Json.Of(Workflow(reporters))));
        Assert.Contains(expected, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_is_off_without_an_output_folder()
    {
        using var readOnly = new TestServer();
        readOnly.Zip("T0042_setup.zip", new Dictionary<string, string> { ["logs/app.log"] = Log });

        McpException e = Assert.Throws<McpException>(() => readOnly.Tools.RunWorkflow(["T0042_setup.zip"], Json.Of(Workflow())));
        Assert.Contains("--output", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Runs_need_the_fbmcp_w_license()
    {
        using var unlicensed = new TestServer(licenses: false);
        unlicensed.Zip("T0042_setup.zip", new Dictionary<string, string> { ["logs/app.log"] = Log });

        McpException e = Assert.Throws<McpException>(() => unlicensed.Tools.PreviewWorkflow(["T0042_setup.zip"], Json.Of(Workflow())));
        Assert.Contains("license", e.Message, StringComparison.Ordinal);
        Assert.Contains(unlicensed.Tools.ServerInfo().Licenses, l => l.Product == "fbmcp-w" && !l.Usable);
    }

    [Fact]
    public void Workflows_folder_lists_reads_and_checks_by_id()
    {
        using var s = new TestServer(workflows: true);
        File.WriteAllText(Path.Combine(s.WorkflowsDir, "driver-logs.json"), "// comments are allowed\n" + Workflow());
        File.WriteAllText(Path.Combine(s.WorkflowsDir, "broken.json"), Workflow(id: "not-broken"));

        WorkflowListOut list = s.Tools.ListWorkflows();
        Assert.Equal(["broken", "driver-logs"], list.Workflows.Select(w => w.Id));
        Assert.True(list.Workflows[0].Errors > 0);
        Assert.Equal(0, list.Workflows[1].Errors);

        WorkflowOut one = s.Tools.GetWorkflow("driver-logs");
        Assert.Equal("pattern", one.Workflow.GetProperty("parse").GetProperty("parser").GetString());
        Assert.Equal("auto", one.Effective!.Value.GetProperty("extract").GetProperty("strategy").GetString());

        Assert.True(s.Tools.ValidateWorkflow(workflowId: "driver-logs").Ok);
        Assert.Throws<McpException>(() => s.Tools.GetWorkflow("missing"));
        Assert.Throws<McpException>(() => _s.Tools.ListWorkflows());
    }

    [Fact]
    public void Exactly_one_of_workflow_and_workflow_id()
    {
        using var s = new TestServer(workflows: true);
        Assert.False(s.Tools.ValidateWorkflow().Ok);
        Assert.False(s.Tools.ValidateWorkflow(Json.Of(Workflow()), "driver-logs").Ok);
    }

    [Fact]
    public void Server_info_says_what_is_allowed()
    {
        ServerInfoOut r = _s.Tools.ServerInfo();

        Assert.True(r.WritingAllowed);
        Assert.False(r.AllowHttp);
        Assert.Null(r.Workflows);
        Assert.Equal([_s.Guard.Roots[0]], r.Roots);
        Assert.Equal(["fbmcp-w", "fbme", "fbmp", "fbmdr"], r.Licenses.Select(l => l.Product));
        Assert.All(r.Licenses, l => Assert.True(l.Usable, $"{l.Product}: {l.State} {l.Reason}"));
        Assert.False(string.IsNullOrEmpty(r.FbmeVersion));
    }
}
