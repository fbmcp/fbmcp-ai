// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Config.Loading;
using Fbmcp.Config.Model;
using Fbmcp.Config.Schema;
using Fbmcp.Config.Store;
using Fbmcp.Config.Validation;
using Fbmcp.Native;
using Fbmcp.Pipeline;
using ModelContextProtocol.Server;
using static Fbmcp.WorkerMcp.Tools.ToolSupport;

namespace Fbmcp.WorkerMcp.Tools;

internal sealed record IssueOut(string Severity, string Path, string Message);

internal sealed record ValidateOut(
    bool Ok, string WorkflowId, string? Hash, IReadOnlyList<IssueOut> Issues, IReadOnlyList<string> RunWorkflowProblems, string Note);

internal sealed record WorkflowItemOut(string Id, string? Description, long? Revision, string? Hash, int Errors, int Warnings);

internal sealed record WorkflowListOut(string Folder, IReadOnlyList<WorkflowItemOut> Workflows);

internal sealed record WorkflowOut(
    string Id, string File, long? Revision, string? Hash, JsonElement Workflow, JsonElement? Effective, IReadOnlyList<IssueOut> Issues);

internal sealed record ArchiveOut(string Path, string? Terminal, string? TerminalSource, string? TerminalError, string Status, int Files);

internal sealed record FileOut(
    string Archive, string? InnerArchive, string Path, string Route, string ExtractStatus, string? ParseStatus,
    ulong RecordsSeen, ulong RecordsMatched, ulong RecordsMalformed, string? Error);

internal sealed record CountsOut(int Files, int FilesFailed, ulong RecordsSeen, ulong RecordsMatched, ulong RowsOut, ulong RowsRejected);

internal sealed record SummaryOut(IReadOnlyDictionary<string, string> Group, long Matched, string? FirstTs, string? LastTs);

internal sealed record CategoryOut(string Name, string Value, string Day, long Matched);

internal sealed record PreviewOut(
    string Status, string? Error, IReadOnlyList<string> Warnings, IReadOnlyList<ArchiveOut> Archives, IReadOnlyList<FileOut> Files,
    CountsOut Counts, IReadOnlyList<string> Columns, int Shown, IReadOnlyList<JsonElement> Rows, IReadOnlyList<SummaryOut> Summary,
    IReadOnlyList<CategoryOut> Categories, IReadOnlyList<IssueOut> Issues, string Note);

internal sealed record WrittenOut(string Reporter, string Path, long Bytes);

internal sealed record RunOut(
    string Status, string RunId, string? Error, IReadOnlyList<string> Warnings, IReadOnlyList<ArchiveOut> Archives,
    IReadOnlyList<FileOut> Files, CountsOut Counts, IReadOnlyList<SummaryOut> Summary, IReadOnlyList<CategoryOut> Categories,
    string OutputFolder, IReadOnlyList<WrittenOut> Written, string RunRecord, IReadOnlyList<IssueOut> Issues);

internal sealed record HelpOut(string Guide, IReadOnlyDictionary<string, IReadOnlyList<string>> Parsers, string Filters, JsonElement Schema);

internal sealed record ServerInfoOut(
    string ServerVersion, string FbmcpWVersion, string FbmeVersion, string FbmpVersion, string FbmdrVersion, string FbmdrFeatures,
    IReadOnlyList<string> Roots, string? Workflows, string? Output, bool WritingAllowed, bool AllowHttp, bool AllowEnv,
    string InstanceId, IReadOnlyList<LicenseOut> Licenses);

/// <summary>Reads, checks, previews and runs fbmcp-w workflows on archives inside the allowed folders.</summary>
[McpServerToolType]
internal sealed class WorkflowTools(WorkerEngine engine, PathGuard guard)
{
    private const int MaxArchives = 100;
    private const int MaxFilesShown = 50;
    private const int MaxGroupsShown = 100;
    private const int MaxText = 500;

    private const string WorkflowDescription =
        "An fbmcp-w workflow object: {\"schemaVersion\":10, \"id\":\"my-logs\", \"extract\":{...}, \"parse\":{...}, " +
        "\"report\":{\"attributes\":[...], \"reporters\":[...]}, \"terminal\":{...}, \"summary\":{...}}. See workflow_help. " +
        "Use this or 'workflowId'.";

    private const string WorkflowIdDescription = "The id of a workflow in the server's workflows folder (list_workflows). Use this or 'workflow'.";

    private const string ArchivesDescription =
        "The archives (ZIP or CAB) to run on: files, folders (every archive in them, see 'glob') or globs such as " +
        "\"inbox/*.cab\". Relative to the first allowed folder, or absolute. At most 100.";

    private const string Guide = """
        A workflow is one JSON file, workflows/<id>.json; the file name equals "id". Sections, in the order a run uses them:
        - extract (fbme): kind (zip, cab, zipWithCab, cabWithZip, cabWithCab), folder (only files below it), match
          {extensions [".log"], globs, pathGlobs, recursive, caseSensitive}, nested {innerDetect: extension|magic, innerFolder},
          strategy (auto, locations, callback, folder). The fbme-mcp server lists archives and writes this section.
        - parse (fbmp): parser (see 'parsers': each built-in parser with its setting keys), settings (the parser's own, for example {"pattern": "%{ts:iso8601} [%{level}] %{msg}"}),
          options {encoding, multiline, lineNumbers, defaultYear, maxRecords, keepMalformed}, filter (see 'filters').
          The fbmp-mcp server tries parsers and filters on log files.
        - report (fbmdr): attributes (the parsed attributes to keep as columns), runtime {on_row_error, ...} and reporters
          [{"type":"sqlite","path":"out/report.db","mode":"append"}, ...]. It is an fbmdr config without "input": fbmcp-w
          fills that in. Every row also gets the standard columns (instance, cycle_id, backup_dir, workflow, workflow_revision,
          config_hash, run_id, terminal, archive, file, line, ts, raw). The fbmdr-mcp server checks reporters.
        - bridge: duplicateAttributes (first, last, array).
        - terminal: source (none, machineName, archiveName with a regex "pattern" with a (?<terminal>...) group, archiveFile),
          onMissing {action: fail|value, value}.
        - summary: groupBy (terminal, archive, file, day, attrs.<name>; default terminal and day) and its own reporters.
        - source (in place of extract and parse.parser): read an API, a database or a plug instead of archives.
          {"kind":"api"|"db"|"plug", "terminal":"shop-eu", "schedule":{"intervalSec":300} or {"dayOfMonth":1}, "api":{...}, "db":{...} or "plug":{...}}.
          api: url, headers, query, records (JSON pointer to the list), paging {kind: none|pageNumber|offset|nextToken|nextUrl|linkHeader, ...},
          fields {name: pointer}, timeField, cursorField and idField (read only newer records next time).
          db: driver (postgres, mysql, sqlserver, sqlite, duckdb), connection, table and columns, or query; timeColumn, cursorColumn.
          plug: name (a program that the agent's operator installed and listed in runtime.plugs; it fetches one website's data as
          CSV) and settings {name: "text"}. parse.parser is csv, and parse.settings is used, for example time_keys.
          Passwords and tokens are written as ${env:NAME}, never as values. For SQL Server use a read-only login.
          parse.filter, rules, report, summary and categories work as for files. With dataset.dedupe, fbmcp-c stores a row read again once.
          This server checks such a workflow and does not run it.
        - categories: entries [{name, attr, regex or rules, fallback}] and their own reporters.
        - rules: entries [{name, kind: duration|sequence, by, within, reportOpen, steps [{name, filter, mode}], capture, display}]
          find things between lines while files are read; conditions [{name, field, agg, by, bucket: hour|day|month,
          start {op: below|above, value, compareTo: fixed|usual|lastYear}, end, minBuckets, display}] find when a stored value was
          outside its limits (fbmcp-c evaluates them, over past data too). display {question, caseOne, caseMany,
          outcomes {completed {label, tone: good|bad|neutral}}, splitBy, impact, layout, show} is how it reads on the dashboard.
        - Exports: extract.skipRows skips a title block; parse.options.encoding reads windows1250-1258 and
          iso88591/2/7/15 exports; the xml parser reads XML exports (parse.settings.record_path). parse.decimal "," reads
          amounts written 1.234,50 or 1 234,50 (default ".": 1,234.50); a currency may come before or after.
        Order: write the workflow, validate_workflow until ok, preview_workflow on a few archives until the rows look right,
        then run_workflow (when the server has an output folder) or save the file in the instance's workflows folder.
        """;

    private const string Filters =
        "A filter node has exactly one operator: all, none, timeRange {from,to}, contains, equals, prefix, exists, regex, " +
        "and [...], or [...], not {...}. Text operators test the raw record, or the attribute named in \"attribute\"; " +
        "\"caseInsensitive\": true for text. Example: {\"and\":[{\"attribute\":\"level\",\"equals\":\"ERROR\"}," +
        "{\"contains\":\"timeout\",\"caseInsensitive\":true}]}";

    [McpServerTool(Name = "workflow_help", Title = "How to write an fbmcp-w workflow", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "How an fbmcp-w workflow is built: its sections, the parsers, the filter operators, and the full JSON Schema of " +
        "the workflow file. Call it before writing a workflow.")]
    public static HelpOut WorkflowHelp() => Run(() =>
    {
        using JsonDocument schema = JsonDocument.Parse(ConfigSchema.Workflow());
        return new HelpOut(Guide, ParserCatalog.Keys, Filters, schema.RootElement.Clone());
    });

    [McpServerTool(Name = "list_workflows", Title = "List the workflows", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "The workflows in the server's workflows folder (an fbmcp-w instance's workflowsDir): id, description, latest " +
        "saved revision, config hash, and how many errors and warnings fbmcp-w's own checks find. The native checks are " +
        "left out here: validate_workflow does them.")]
    public WorkflowListOut ListWorkflows() => Run(() =>
    {
        WorkflowStore store = engine.RequireStore();
        var items = new List<WorkflowItemOut>();
        foreach (string id in store.ListIds())
        {
            LoadedConfig<WorkflowConfig> wf;
            try
            {
                wf = engine.Load(engine.Read(null, id), store.Directory, id);
            }
            catch (ArgumentException e)
            {
                items.Add(new WorkflowItemOut(id, e.Message, null, null, 1, 0));
                continue;
            }
            var issues = wf.Issues.Concat(ConfigValidator.ValidateWorkflow(wf)).ToList();
            items.Add(new WorkflowItemOut(
                id, wf.Config?.Description, Latest(store, id), wf.Hash,
                issues.Count(i => i.Severity == IssueSeverity.Error), issues.Count(i => i.Severity == IssueSeverity.Warning)));
        }
        return new WorkflowListOut(store.Directory, items);
    });

    [McpServerTool(Name = "get_workflow", Title = "Read a workflow", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "One workflow from the server's workflows folder: the file as written, the effective config (defaults filled in, " +
        "${env:...} not expanded), its hash and latest saved revision, and what fbmcp-w's own checks find.")]
    public WorkflowOut GetWorkflow([Description("The workflow id, as list_workflows shows it.")] string workflowId) => Run(() =>
    {
        WorkflowStore store = engine.RequireStore();
        JsonObject obj = engine.Read(null, workflowId);
        LoadedConfig<WorkflowConfig> wf = engine.Load(obj, store.Directory, workflowId);
        var issues = wf.Issues.Concat(ConfigValidator.ValidateWorkflow(wf)).ToList();
        JsonElement? effective = null;
        if (wf.Canonical is { } canonical)
        {
            using JsonDocument doc = JsonDocument.Parse(canonical);
            effective = doc.RootElement.Clone();
        }
        return new WorkflowOut(
            WorkerEngine.IdOf(obj), store.PathOf(WorkerEngine.IdOf(obj)), Latest(store, WorkerEngine.IdOf(obj)), wf.Hash,
            Element(obj), effective, Issues(issues));
    });

    [McpServerTool(Name = "validate_workflow", Title = "Check a workflow", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Checks a workflow as `fbmcp validate` does, without reading any archive: the JSON and its keys, fbmcp-w's rules " +
        "(ids, regexes, attributes, reporters, terminal, summary, categories), then fbme's context and fbmp's parser, " +
        "settings and filter. Also says whether run_workflow would accept it on this server. Returns ok, or the issues to fix.")]
    public ValidateOut ValidateWorkflow(
        [Description(WorkflowDescription)] JsonElement? workflow = null,
        [Description(WorkflowIdDescription)] string? workflowId = null) => Run(() =>
    {
        JsonObject obj;
        try
        {
            obj = engine.Read(workflow, workflowId);
        }
        catch (ArgumentException e)
        {
            return new ValidateOut(false, workflowId ?? "", null, [new IssueOut("error", "", e.Message)], [], "Fix the workflow and check it again.");
        }
        LoadedConfig<WorkflowConfig> wf = engine.Load(obj, engine.Store?.Directory ?? guard.Roots[0], workflowId);
        List<ConfigIssue> issues = engine.Validate(wf);
        bool ok = !issues.Any(i => i.Severity == IssueSeverity.Error);
        List<string> problems = RunProblems(obj);
        string note = !ok ? "Fix the errors and check it again."
            : WorkerEngine.ReadsSource(obj) ? "The workflow is valid. " + WorkerEngine.SourceNotRun
            : problems.Count > 0 ? "The workflow is valid, but run_workflow would refuse it on this server: see runWorkflowProblems. preview_workflow works."
            : "The workflow is valid. Next: preview_workflow on a few archives.";
        return new ValidateOut(ok, WorkerEngine.IdOf(obj), wf.Hash, Issues(issues), problems, note);
    });

    [McpServerTool(Name = "preview_workflow", Title = "Preview a workflow on archives", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Runs a workflow on archives with fbmcp-w's own runner (fbme extracts, fbmp parses and filters, the rows are built " +
        "as for fbmdr) and shows the first rows, each file's counts, each archive's terminal, the summary and the " +
        "categories. The workflow's reporters are not run: the rows go to a temporary file that is removed, so nothing is " +
        "written or sent. Needs fbmcp-w's license. Use it to get extract, parse, filter and attributes right.")]
    public PreviewOut PreviewWorkflow(
        [Description(ArchivesDescription)] string[] archives,
        [Description(WorkflowDescription)] JsonElement? workflow = null,
        [Description(WorkflowIdDescription)] string? workflowId = null,
        [Description("For folders in 'archives': which files to take, such as \"**/*.cab\". Default: every file.")] string? glob = null,
        [Description("How many rows to show, 1 to 200.")] int maxRows = 20,
        [Description("Stop parsing each file after this many records (fbmp's parse.options.maxRecords), for large archives. 0: no limit.")] long maxRecords = 0,
        CancellationToken cancellationToken = default) => Run(() =>
    {
        Clamp(maxRows, 1, 200, nameof(maxRows));
        if (maxRecords < 0)
        {
            throw new ArgumentException("'maxRecords' must not be negative.");
        }
        // Before the checks: without fbme's and fbmp's licenses the native checks fail, and the license is the fix.
        engine.Licenses.RequireWorker();
        JsonObject obj = engine.Read(workflow, workflowId);
        WorkerEngine.RefuseSource(obj);
        IReadOnlyList<string> inputs = Archives(archives, glob);

        string temp = Path.Combine(Path.GetTempPath(), $"fbmcp-w-mcp-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            string rowsFile = Path.Combine(temp, "rows.ndjson");
            // The rows go to one NDJSON file; the summary and category rows are in the result, so their reporters are dropped.
            if (obj["report"] is not JsonObject report)
            {
                report = new JsonObject();
                obj["report"] = report;
            }
            report["reporters"] = new JsonArray(new JsonObject { ["type"] = "json", ["layout"] = "ndjson", ["path"] = rowsFile });
            foreach (string section in (string[])["summary", "categories"])
            {
                if (obj[section] is JsonObject s)
                {
                    s["reporters"] = new JsonArray();
                }
            }
            if (maxRecords > 0)
            {
                Section(Section(obj, "parse"), "options")["maxRecords"] = maxRecords;
            }

            LoadedConfig<WorkflowConfig> wf = engine.Load(obj, engine.Store?.Directory ?? guard.Roots[0], workflowId);
            List<ConfigIssue> issues = engine.Validate(wf);
            if (issues.Any(i => i.Severity == IssueSeverity.Error))
            {
                return new PreviewOut(
                    "invalid", "The workflow has errors: see issues.", [], [], [], new CountsOut(0, 0, 0, 0, 0, 0), [], 0, [], [], [],
                    Issues(issues), "Fix the errors (validate_workflow) and preview again.");
            }

            RunResult r = engine.Run(wf, inputs, Path.Combine(temp, "work"), cancellationToken);
            List<JsonElement> rows = ReadRows(rowsFile, maxRows);
            IReadOnlyList<string> columns = rows.Count > 0
                ? [.. rows[0].EnumerateObject().Select(p => p.Name)]
                : [];
            CountsOut counts = Counts(r);
            return new PreviewOut(
                Name(r.Status), r.Error, r.Warnings, ArchivesOut(r), FilesOut(r), counts, columns, rows.Count, rows,
                SummaryOutOf(r), CategoriesOut(r), Issues(issues), PreviewNote(r, counts));
        }
        finally
        {
            TryDelete(temp);
        }
    });

    [McpServerTool(Name = "run_workflow", Title = "Run a workflow and write its reports", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = true)]
    [Description(
        "Runs a workflow on archives as `fbmcp run` does, and writes its reporters' files (report, summary, categories) " +
        "below 'folder' in the server's output folder, with the run record (run.json). Reporter paths must be relative. " +
        "Works only when the server has an output folder (server_info); the http reporter is refused unless the server " +
        "allows it. Needs fbmcp-w's license. The run is not recorded in an fbmcp-w audit trail and is not sent to fbmcp-c. " +
        "Check the workflow with validate_workflow and preview_workflow first.")]
    public RunOut RunWorkflow(
        [Description(ArchivesDescription)] string[] archives,
        [Description(WorkflowDescription)] JsonElement? workflow = null,
        [Description(WorkflowIdDescription)] string? workflowId = null,
        [Description("For folders in 'archives': which files to take, such as \"**/*.cab\". Default: every file.")] string? glob = null,
        [Description("A folder inside the output folder, such as run1. Empty: the output folder itself.")] string? folder = null,
        [Description("Let reporters replace or add to files that already exist (sqlite append, csv append). Default false: stop if one exists.")] bool overwrite = false,
        CancellationToken cancellationToken = default) => Run(() =>
    {
        string outputFolder = guard.OutputFolder(folder);
        engine.Licenses.RequireWorker();
        JsonObject obj = engine.Read(workflow, workflowId);
        WorkerEngine.RefuseSource(obj);
        if (RunProblems(obj).FirstOrDefault() is { } problem)
        {
            throw new ArgumentException(problem);
        }
        IReadOnlyList<string> inputs = Archives(archives, glob);

        var targets = new List<(string Reporter, string Full)>();
        foreach ((string where, JsonObject r) in WorkerEngine.Reporters(obj))
        {
            foreach (string key in (string[])["path", "dead_letter_path"])
            {
                if (r[key] is not JsonValue v || !v.TryGetValue(out string? p) || p == ":memory:")
                {
                    continue;
                }
                string full = Target(outputFolder, p, $"{where}.{key}");
                if (!overwrite && File.Exists(full) && !targets.Any(t => t.Full == full))
                {
                    throw new ArgumentException(
                        $"'{Path.GetRelativePath(guard.Output!, full)}' already exists in the output folder. Pick another folder or " +
                        "path, or set overwrite to true.");
                }
                r[key] = full;
                targets.Add((where, full));
            }
            if (r["ca_file"] is JsonValue ca && ca.TryGetValue(out string? caFile))
            {
                r["ca_file"] = guard.File(caFile);
            }
        }

        LoadedConfig<WorkflowConfig> wf = engine.Load(obj, outputFolder, workflowId);
        List<ConfigIssue> issues = engine.Validate(wf);
        if (issues.FirstOrDefault(i => i.Severity == IssueSeverity.Error) is { } error)
        {
            throw new ArgumentException(
                $"The workflow has errors, for example {error.Path}: {error.Message}. Check it with validate_workflow.");
        }

        RunResult result = engine.Run(wf, inputs, outputFolder, cancellationToken);
        var written = targets
            .DistinctBy(t => t.Full)
            .Where(t => File.Exists(t.Full))
            .Select(t => new WrittenOut(t.Reporter, Path.GetRelativePath(guard.Output!, t.Full), new FileInfo(t.Full).Length))
            .ToList();
        string record = Path.GetRelativePath(guard.Output!, Path.Combine(result.RunDirectory, WorkflowRunner.RunFileName));
        return new RunOut(
            Name(result.Status), result.RunId, result.Error, result.Warnings, ArchivesOut(result), FilesOut(result), Counts(result),
            SummaryOutOf(result), CategoriesOut(result), outputFolder, written, record, Issues(issues));
    });

    [McpServerTool(Name = "server_info", Title = "Versions, folders and licenses", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "The versions of fbmcp-w, fbme, fbmp and fbmdr, the folders this server may read archives from, its workflows " +
        "folder, the output folder run_workflow may write to (null: writing is off), what is allowed, and the state of " +
        "the fbmcp-w, fbme, fbmp and fbmdr licenses. Call it when a tool reports a path or license problem.")]
    public ServerInfoOut ServerInfo() => Run(() =>
    {
        NativeVersions v = engine.Versions;
        return new ServerInfoOut(
            typeof(WorkflowTools).Assembly.GetName().Version?.ToString(3) ?? "", WorkerEngine.WorkerVersion,
            v.Fbme, v.Fbmp, v.Fbmdr, v.FbmdrFeatures, guard.Roots, engine.Store?.Directory, guard.Output, guard.Output is not null,
            engine.Options.AllowHttp, engine.Options.AllowEnv, engine.Options.InstanceId, engine.Licenses.All());
    });

    /// <summary>Why run_workflow would refuse the workflow's reporters on this server. Empty: it would not.</summary>
    private List<string> RunProblems(JsonObject workflow)
    {
        var problems = new List<string>();
        foreach ((string where, JsonObject r) in WorkerEngine.Reporters(workflow))
        {
            string type = WorkerEngine.TypeOf(r);
            if (type == "http" && !engine.Options.AllowHttp)
            {
                problems.Add($"{where} is http, which sends rows to a URL (also to fbmcp-c). This server was started without " +
                             "--allow-http: ask the user to allow it, or use a file reporter.");
            }
            else if (type != "http" && !WorkerEngine.FileReporters.Contains(type))
            {
                problems.Add($"{where} has type '{type}', which run_workflow does not allow. Use csv, json, xlsx, sqlite, duckdb or null.");
            }
            foreach (string key in (string[])["path", "dead_letter_path"])
            {
                if (r[key] is JsonValue p && p.TryGetValue(out string? path))
                {
                    if (path == "-")
                    {
                        problems.Add($"{where}.{key} is \"-\" (stdout), which carries this server's MCP messages. Give a file name.");
                    }
                    else if (path != ":memory:" && Path.IsPathRooted(path))
                    {
                        problems.Add($"{where}.{key} '{path}' is absolute. run_workflow places reporter files in its output " +
                                     "folder: give a relative path such as \"out/report.db\".");
                    }
                }
            }
        }
        return problems;
    }

    private IReadOnlyList<string> Archives(string[] archives, string? glob)
    {
        (IReadOnlyList<string> files, bool cut) = guard.Expand(archives ?? [], glob, MaxArchives);
        return cut
            ? throw new ArgumentException($"More than {MaxArchives} archives match. Give fewer folders, or a narrower 'glob'.")
            : files;
    }

    private string Target(string outputFolder, string path, string where)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path))
        {
            throw new ArgumentException($"'{where}' must be a file name relative to the output folder, such as \"out/report.db\", not '{path}'.");
        }
        string relative = Path.GetRelativePath(guard.Output!, outputFolder);
        string full = guard.OutputFolder(Path.Join(relative == "." ? "" : relative, path));
        if (Directory.Exists(full))
        {
            throw new ArgumentException($"'{where}' '{path}' is a folder. Give a file name.");
        }
        return full;
    }

    private static long? Latest(WorkflowStore store, string id)
    {
        try
        {
            return store.Latest(id)?.Revision;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static JsonObject Section(JsonObject parent, string name)
    {
        if (parent[name] is not JsonObject s)
        {
            s = new JsonObject();
            parent[name] = s;
        }
        return s;
    }

    private static JsonElement Element(JsonNode node)
    {
        using JsonDocument doc = JsonDocument.Parse(node.ToJsonString());
        return doc.RootElement.Clone();
    }

    private static List<IssueOut> Issues(IEnumerable<ConfigIssue> issues) =>
        [.. issues.Select(i => new IssueOut(i.Severity == IssueSeverity.Error ? "error" : "warning", i.Path, i.Message))];

    /// <summary>The first rows of the preview file, with long text shortened.</summary>
    private static List<JsonElement> ReadRows(string file, int max)
    {
        var rows = new List<JsonElement>();
        if (!File.Exists(file))
        {
            return rows;
        }
        foreach (string line in File.ReadLines(file))
        {
            if (rows.Count >= max) break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (JsonNode.Parse(line) is JsonObject row)
            {
                foreach ((string key, JsonNode? value) in row.ToList())
                {
                    if (value is JsonValue v && v.TryGetValue(out string? s) && s.Length > MaxText)
                    {
                        row[key] = s[..MaxText] + "…";
                    }
                }
                rows.Add(Element(row));
            }
        }
        return rows;
    }

    private string Show(string path) => guard.Display(path);

    private List<ArchiveOut> ArchivesOut(RunResult r) =>
        [.. r.Archives.Select(a =>
        {
            TerminalResult? t = r.Terminals.FirstOrDefault(x => x.Archive == a.Path);
            return new ArchiveOut(Show(a.Path), a.Terminal, t?.Source, t?.Error, a.Status, a.Files);
        })];

    private List<FileOut> FilesOut(RunResult r) =>
        [.. r.Files.OrderBy(f => f.Ok).Take(MaxFilesShown).Select(f => new FileOut(
            Show(f.Archive), f.InnerArchive.Length == 0 ? null : f.InnerArchive, f.Path, f.Route.ToString().ToLowerInvariant(),
            f.ExtractStatus, f.ParseStatus, f.RecordsSeen, f.RecordsMatched, f.RecordsMalformed, f.Error))];

    private static CountsOut Counts(RunResult r) => new(
        r.Files.Count, r.Files.Count(f => !f.Ok), (ulong)r.Files.Sum(f => (decimal)f.RecordsSeen), (ulong)r.Files.Sum(f => (decimal)f.RecordsMatched),
        r.Report?.RowsOut ?? 0, r.Report?.RowsRejected ?? 0);

    private static List<SummaryOut> SummaryOutOf(RunResult r) =>
        [.. r.Summary.Take(MaxGroupsShown).Select(s => new SummaryOut(s.Group, s.Matched, Time(s.FirstTs), Time(s.LastTs)))];

    private static List<CategoryOut> CategoriesOut(RunResult r) =>
        [.. r.Categories.Take(MaxGroupsShown).Select(c => new CategoryOut(c.Name, c.Value, c.Day, c.Matched))];

    private static string? Time(long? epochNs) => epochNs is { } ns
        ? DateTimeOffset.UnixEpoch.AddTicks(ns / 100).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)
        : null;

    private static string Name(RunStatus s) => s switch
    {
        RunStatus.Succeeded => "succeeded",
        RunStatus.PartiallySucceeded => "partiallySucceeded",
        RunStatus.Cancelled => "cancelled",
        _ => "failed",
    };

    private static string PreviewNote(RunResult r, CountsOut c) =>
        r.Error is not null ? "The run failed: see error and warnings."
        : c.Files == 0 ? "No file in the archives matched extract. Check extract.kind, folder and match (fbme-mcp lists an archive's files)."
        : c.FilesFailed > 0 ? "Some files failed: see files. The others were reported."
        : c.RecordsSeen == 0 ? "The files were read, but fbmp found no records. Check parse.options.encoding and the parser."
        : c.RecordsMatched == 0 ? "Records were found, but the filter matched none. Check parse.filter (fbmp-mcp tries filters)."
        : c.RowsRejected > 0 ? "Some rows were rejected by fbmdr: check report.runtime.on_row_error and the attributes."
        : "The rows look as fbmdr will get them. Next: run_workflow, or save the workflow in the instance's workflows folder.";

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover temp folder is harmless.
        }
    }
}
