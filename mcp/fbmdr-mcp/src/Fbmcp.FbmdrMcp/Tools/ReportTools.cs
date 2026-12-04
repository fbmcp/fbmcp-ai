// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmdr;
using ModelContextProtocol.Server;
using static Fbmcp.FbmdrMcp.Tools.ToolSupport;

namespace Fbmcp.FbmdrMcp.Tools;

internal sealed record ColumnOut(string Name, string Type);

internal sealed record FieldOut(string Name, string Type, string Path, bool Required, bool HasDefault);

internal sealed record ReporterOut(string Name, string Type, bool Checked, bool RunReportAllows, string? Note = null);

internal sealed record CheckOut(
    bool Ok, string? Error, IReadOnlyList<FieldOut> Fields, IReadOnlyList<ReporterOut> Reporters,
    IReadOnlyList<string> RunReportProblems, IReadOnlyList<LogOut> Logs, string Note);

internal sealed record ReporterStatsOut(string Name, ulong RowsWritten, ulong BytesWritten, ulong Requests, ulong Failures);

internal sealed record StatsOut(
    ulong BytesIn, ulong RecordsIn, ulong RowsOut, ulong RowsRejected, double ElapsedMs, IReadOnlyList<ReporterStatsOut> Reporters);

internal sealed record PreviewOut(
    string Source, IReadOnlyList<ColumnOut> Columns, int Shown, IReadOnlyList<JsonElement> Rows, StatsOut Stats,
    IReadOnlyList<LogOut> Logs, string Note);

internal sealed record WrittenOut(string Reporter, string Path, long Bytes);

internal sealed record RunOut(
    string Input, string OutputFolder, StatsOut Stats, IReadOnlyList<WrittenOut> Files, IReadOnlyList<LogOut> Logs);

internal sealed record ReporterHelpOut(string Type, bool RunReportAllows, string Options);

internal sealed record ReportersOut(IReadOnlyList<ReporterHelpOut> Reporters, string Features, string Config, string Fields);

internal sealed record LicenseOut(string State, bool Usable, bool InGrace, bool ExpiringSoon, string? Customer, string? ExpiresAt);

internal sealed record ServerInfoOut(
    string ServerVersion, string FbmdrVersion, string Features, LicenseOut License, IReadOnlyList<string> Roots, string? Output,
    bool WritingAllowed, bool AllowHttp, bool AllowEnv);

/// <summary>Checks, previews and runs fbmdr reports on JSON and NDJSON inside the allowed folders.</summary>
[McpServerToolType]
internal sealed class ReportTools(FbmdrEngine engine, PathGuard guard)
{
    private const int MaxTextBytes = 4 * 1024 * 1024;

    private const string ConfigDescription =
        "An fbmdr config: {\"runtime\":{...}, \"input\":{\"format\":\"auto|json|ndjson\", \"records\":\"auto|$|$.path[*]\", " +
        "\"fields\":[{\"name\":\"id\",\"type\":\"int64\",\"path\":\"$.id\"}, ...]}, \"reporters\":[{\"type\":\"csv\",\"path\":\"out.csv\"}, ...]}. " +
        "See list_reporters. A workflow's report section is this config without 'input', which the workflow fills in.";

    private static readonly Dictionary<string, string> Help = new(StringComparer.Ordinal)
    {
        ["csv"] = "path (required), delimiter (\",\"; \"tab\" for TSV), quote, header (true), null (\"\"), newline (lf|crlf), quote_all, bool_as_int, append",
        ["json"] = "path (required), layout (ndjson|array)",
        ["xlsx"] = "path (required), sheet (\"Report\"), header (true), freeze_header (true), compression (1-9), max_rows_per_sheet",
        ["sqlite"] = "path (required; \":memory:\" for tests), table (\"report\"), mode (append|replace|truncate), create (true), timestamp (text|integer), rows_per_statement, pragmas {}",
        ["duckdb"] = "path (required; \":memory:\" for tests), table (\"report\"), mode (append|replace|truncate), create (true)",
        ["null"] = "no options: counts rows and drops them",
        ["http"] = "url (required, {{field}} placeholders), method (POST), headers {}, query {}, auth {type: bearer|basic|api_key}, " +
                   "body {mode: batch|per_row, format, template, wrap_rows_as}, batch {max_rows, max_bytes}, compression (none|gzip), " +
                   "concurrency, rate_limit, retry {max, backoff_ms, on_status}, success_status, timeout_ms, " +
                   "on_failure (fail|skip|dead_letter), dead_letter_path, verify_tls, ca_file, proxy, http2",
    };

    [McpServerTool(Name = "list_reporters", Title = "fbmdr reporters and config help", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "The reporter types this fbmdr can use, each with its options, and short help on the config's input and fields. " +
        "Call it before writing a config.")]
    public ReportersOut ListReporters() => Run(() =>
    {
        var list = engine.ReporterTypes()
            .Where(t => t != PreviewReporter.TypeName)
            .Order(StringComparer.Ordinal)
            .Select(t => new ReporterHelpOut(t, RunReportAllows(t), Help.GetValueOrDefault(t, "see the reporter's own documentation")))
            .ToList();
        return new ReportersOut(
            list, engine.Features,
            "runtime: threads, batch_rows, chunk_kb, memory_budget_mb, preserve_order (true), on_row_error (skip|null|fail), " +
            "max_error_logs. input: format (auto|json|ndjson), records (auto: a top-level array gives one record per element; " +
            "\"$\": the whole document or line; \"$.data.items[*]\": each element there). Every string may use ${env:NAME} only " +
            "when the server allows it.",
            "Each field: name (required, unique), type (bool, int32, int64, float32, float64, timestamp, string, json; default " +
            "string), path (default $.<name>; .key, ['a b'], [3], no [*]), default, required (false), format (timestamps: auto, " +
            "iso8601, epoch_s, epoch_ms, epoch_us, epoch_ns). A value that does not fit its type is a row error.");
    });

    [McpServerTool(Name = "check_config", Title = "Check an fbmdr config", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Checks an fbmdr config without reading any input: fbmdr loads it, and every file reporter is opened once in a " +
        "temporary folder, so wrong options show up. HTTP reporters are not contacted. Also says whether run_report would " +
        "accept the config on this server. Returns ok, or the error to fix.")]
    public CheckOut CheckConfig([Description(ConfigDescription)] JsonElement config) => Run(() =>
    {
        JsonObject obj;
        try
        {
            obj = engine.ReadConfig(config);
        }
        catch (ArgumentException e)
        {
            return new CheckOut(false, e.Message, [], [], [], [], "Fix the config and check it again.");
        }

        IReadOnlyList<FieldOut> fields = Fields(obj);
        IReadOnlyList<string> known = engine.ReporterTypes();
        var reporters = new List<ReporterOut>();
        var problems = new List<string>(WriteProblems(obj));
        string temp = Path.Combine(Path.GetTempPath(), $"fbmdr-mcp-check-{Guid.NewGuid():N}");
        var dry = (JsonObject)obj.DeepClone();
        var dryReporters = new JsonArray();
        int i = 0;
        foreach (JsonObject r in FbmdrEngine.Reporters(obj))
        {
            string type = FbmdrEngine.TypeOf(r);
            string name = r["name"] is JsonValue n && n.TryGetValue(out string? s) ? s : type;
            i++;
            if (!known.Contains(type))
            {
                return new CheckOut(
                    false, $"Reporter {i} has type '{type}', which this fbmdr does not know. Known: {string.Join(", ", known.Where(k => k != PreviewReporter.TypeName))}.",
                    fields, reporters, problems, [], "Fix the config and check it again.");
            }
            if (type == "http")
            {
                reporters.Add(new ReporterOut(name, type, false, RunReportAllows(type), "Not contacted: check_config never sends rows."));
                continue;
            }
            var copy = (JsonObject)r.DeepClone();
            if (copy["path"] is JsonValue p && p.TryGetValue(out string? path) && path is not (":memory:" or "-"))
            {
                copy["path"] = Path.Combine(temp, $"{i}{Path.GetExtension(path)}");
            }
            dryReporters.Add(copy);
            reporters.Add(new ReporterOut(name, type, true, RunReportAllows(type)));
        }
        if (dryReporters.Count == 0)
        {
            dryReporters.Add(new JsonObject { ["type"] = "null" });
        }
        dry["reporters"] = dryReporters;

        Directory.CreateDirectory(temp);
        try
        {
            RunResult result = engine.Run(dry.ToJsonString(), ctx => ctx.ReportBuffer([]));
            return new CheckOut(
                true, null, fields, reporters, problems, result.Logs,
                problems.Count == 0
                    ? "The config loads and its reporters open. Next: preview_report on sample input."
                    : "The config loads, but run_report would refuse it on this server: see runReportProblems.");
        }
        catch (ArgumentException e)
        {
            return new CheckOut(false, e.Message, fields, reporters, problems, [], "Fix the config and check it again.");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    });

    [McpServerTool(Name = "preview_report", Title = "Preview the rows of a report", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Runs a config's input and fields on sample input and shows the first rows as fbmdr typed them, with counts of " +
        "records read and rows rejected. The config's reporters are not run: nothing is written or sent. Give either " +
        "'text' (JSON or NDJSON pasted in) or 'file' (a file in an allowed folder, read whole). Use it to get the fields right.")]
    public PreviewOut PreviewReport(
        [Description(ConfigDescription + " Its reporters are ignored here.")] JsonElement config,
        [Description("JSON or NDJSON to report on. Use this or 'file'.")] string? text = null,
        [Description("A JSON or NDJSON file, relative to the first allowed folder or absolute. Read whole. Use this or 'text'.")] string? file = null,
        [Description("How many rows to show, 1 to 500.")] int maxRows = 20,
        CancellationToken cancellationToken = default) => Run(() =>
    {
        Clamp(maxRows, 1, 500, nameof(maxRows));
        if (string.IsNullOrEmpty(text) == string.IsNullOrEmpty(file))
        {
            throw new ArgumentException("Give exactly one of 'text' or 'file'.");
        }
        JsonObject obj = engine.ReadConfig(config);
        string id = PreviewReporter.Begin(maxRows);
        obj["reporters"] = new JsonArray(new JsonObject { ["type"] = PreviewReporter.TypeName, ["id"] = id });

        string source;
        RunResult result;
        PreviewCollector collected;
        try
        {
            if (!string.IsNullOrEmpty(text))
            {
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(text);
                if (bytes.Length > MaxTextBytes)
                {
                    throw new ArgumentException($"'text' is longer than {MaxTextBytes} bytes. Put it in a file and use 'file'.");
                }
                source = "text";
                result = engine.Run(obj.ToJsonString(), ctx => Cancellable(ctx, () => ctx.ReportBuffer(bytes), cancellationToken), Register);
            }
            else
            {
                string full = guard.File(file!);
                source = guard.Display(full);
                result = engine.Run(obj.ToJsonString(), ctx => Cancellable(ctx, () => ctx.ReportFile(full), cancellationToken), Register);
            }
        }
        finally
        {
            collected = PreviewReporter.End(id);
        }

        string note = result.Stats.RecordsIn == 0
            ? "No records were found. Check input.format and input.records (a path that is not in the input gives no rows)."
            : result.Stats.RowsRejected > 0
                ? "Some records were rejected: see logs for the first ones. Fix the field types or paths, or set runtime.on_row_error."
                : "Every record became a row. Next: run_report to write it, or put the config in a workflow.";
        return new PreviewOut(
            source,
            [.. collected.Columns.Select(c => new ColumnOut(c.Name, TypeName(c.Type)))],
            collected.Rows.Count, collected.Rows, Stats(result.Stats, includeReporters: false), result.Logs, note);
    });

    [McpServerTool(Name = "run_report", Title = "Run a report and write its files", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = true)]
    [Description(
        "Runs an fbmdr config on one input file and writes its reporters' files below the server's output folder. " +
        "Reporter paths must be relative; they are placed below 'folder' in the output folder, and their folders are made. " +
        "Works only when the server has an output folder (server_info). The http reporter is refused unless the server allows it. " +
        "Check the config with check_config and preview_report first.")]
    public RunOut RunReport(
        [Description(ConfigDescription)] JsonElement config,
        [Description("The JSON or NDJSON input file, relative to the first allowed folder or absolute.")] string input,
        [Description("A folder inside the output folder, such as run1. Empty: the output folder itself.")] string? folder = null,
        [Description("Replace or add to files that already exist (csv append, sqlite append). Default false: stop if one exists.")] bool overwrite = false,
        CancellationToken cancellationToken = default) => Run(() =>
    {
        string outputFolder = guard.OutputFolder(folder);
        JsonObject obj = engine.ReadConfig(config);
        if (FbmdrEngine.Reporters(obj).FirstOrDefault() is null)
        {
            throw new ArgumentException("'reporters' is empty: add at least one, such as {\"type\":\"csv\",\"path\":\"report.csv\"}.");
        }
        if (WriteProblems(obj).FirstOrDefault() is { } problem)
        {
            throw new ArgumentException(problem);
        }
        string inputFile = guard.File(input);

        var targets = new List<(string Reporter, string Full)>();
        foreach (JsonObject r in FbmdrEngine.Reporters(obj))
        {
            string name = r["name"] is JsonValue n && n.TryGetValue(out string? s) ? s : FbmdrEngine.TypeOf(r);
            foreach (string key in (string[])["path", "dead_letter_path"])
            {
                if (r[key] is not JsonValue v || !v.TryGetValue(out string? p) || p == ":memory:")
                {
                    continue;
                }
                string full = Target(outputFolder, p, key);
                if (!overwrite && File.Exists(full))
                {
                    throw new ArgumentException(
                        $"'{guard.Display(full)}' already exists. Pick another folder or path, or set overwrite to true.");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                r[key] = full;
                targets.Add((name, full));
            }
            if (r["ca_file"] is JsonValue ca && ca.TryGetValue(out string? caFile))
            {
                r["ca_file"] = guard.File(caFile);
            }
        }

        RunResult result = engine.Run(obj.ToJsonString(), ctx => Cancellable(ctx, () => ctx.ReportFile(inputFile), cancellationToken));
        var files = targets
            .Where(t => File.Exists(t.Full))
            .Select(t => new WrittenOut(t.Reporter, Path.GetRelativePath(guard.Output!, t.Full), new FileInfo(t.Full).Length))
            .ToList();
        return new RunOut(guard.Display(inputFile), outputFolder, Stats(result.Stats, includeReporters: true), files, result.Logs);
    });

    [McpServerTool(Name = "server_info", Title = "fbmdr version, license and folders", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "The fbmdr version and features, whether its license lets it report, the folders this server may read, the output " +
        "folder run_report may write to (null: writing is off), and whether the http reporter and ${env:...} are allowed. " +
        "Call it when a tool reports a license or path problem.")]
    public ServerInfoOut ServerInfo() => Run(() =>
    {
        FbmdrLicenseInfo l = engine.License();
        var license = new LicenseOut(
            l.State.ToString(), l.Usable, l.InGrace, l.ExpiringSoon,
            string.IsNullOrEmpty(l.Customer) ? null : l.Customer,
            l.ExpiresAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(l.ExpiresAt).UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null);
        return new ServerInfoOut(
            typeof(ReportTools).Assembly.GetName().Version?.ToString(3) ?? "", engine.Version, engine.Features, license,
            guard.Roots, guard.Output, guard.Output is not null, engine.Options.AllowHttp, engine.Options.AllowEnv);
    });

    private bool RunReportAllows(string type) =>
        FbmdrEngine.FileReporters.Contains(type) || (type == "http" && engine.Options.AllowHttp);

    /// <summary>Why run_report would refuse the config's reporters on this server. Empty: it would not.</summary>
    private IEnumerable<string> WriteProblems(JsonObject config)
    {
        int i = 0;
        foreach (JsonObject r in FbmdrEngine.Reporters(config))
        {
            i++;
            string type = FbmdrEngine.TypeOf(r);
            if (type == "http" && !engine.Options.AllowHttp)
            {
                yield return $"Reporter {i} is http, which sends rows to a URL. This server was started without --allow-http: " +
                             "ask the user to allow it, or use a file reporter.";
            }
            else if (!RunReportAllows(type))
            {
                yield return $"Reporter {i} has type '{type}', which run_report does not allow. Use csv, json, xlsx, sqlite, duckdb or null.";
            }
            if (r["path"] is JsonValue p && p.TryGetValue(out string? path) && path == "-")
            {
                yield return $"Reporter {i} writes to stdout (path \"-\"), which carries this server's MCP messages. Give a file name.";
            }
        }
    }

    private string Target(string outputFolder, string path, string key)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path))
        {
            throw new ArgumentException($"'{key}' must be a file name relative to the output folder, such as \"report.csv\", not '{path}'.");
        }
        string relative = Path.GetRelativePath(guard.Output!, outputFolder);
        string full = guard.OutputFolder(Path.Join(relative == "." ? "" : relative, path));
        if (Directory.Exists(full))
        {
            throw new ArgumentException($"'{key}' '{path}' is a folder. Give a file name.");
        }
        return full;
    }

    private static void Register(FbmdrContext ctx) => ctx.RegisterReporter<PreviewReporter>(PreviewReporter.TypeName);

    private static ReportStats Cancellable(FbmdrContext ctx, Func<ReportStats> report, CancellationToken token)
    {
        using CancellationTokenRegistration reg = token.Register(ctx.Cancel);
        return report();
    }

    private static IReadOnlyList<FieldOut> Fields(JsonObject config) =>
        [.. (config["input"]?["fields"] as JsonArray ?? []).OfType<JsonObject>().Select(f => new FieldOut(
            Text(f["name"]) ?? "",
            Text(f["type"]) ?? "string",
            Text(f["path"]) ?? $"$.{Text(f["name"])}",
            f["required"] is JsonValue req && req.TryGetValue(out bool b) && b,
            f.ContainsKey("default")))];

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static string TypeName(ColumnType type) => type.ToString().ToLowerInvariant();

    private static StatsOut Stats(ReportStats s, bool includeReporters) => new(
        s.BytesIn, s.RecordsIn, s.RowsOut, s.RowsRejected, s.Elapsed.TotalMilliseconds,
        includeReporters
            ? [.. s.Reporters.Select(r => new ReporterStatsOut(r.Name, r.Stats.RowsWritten, r.Stats.BytesWritten, r.Stats.Requests, r.Stats.Failures))]
            : []);
}
