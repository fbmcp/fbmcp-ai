// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fbmcp.Config.Json;
using Fbmcp.Config.Loading;
using Fbmcp.Config.Model;
using Fbmcp.Config.Store;
using Fbmcp.Config.Validation;
using Fbmcp.Native;
using Fbmcp.Pipeline;

namespace Fbmcp.WorkerMcp;

/// <summary>
/// The fbmcp-w side of the server: loading the native libraries, reading workflows (inline or from --workflows),
/// checking them against what this server allows, validating them as `fbmcp validate` does, and running them with
/// fbmcp-w's own <see cref="WorkflowRunner"/>. Runs go one at a time.
/// </summary>
internal sealed partial class WorkerEngine : IDisposable
{
    /// <summary>Reporters that only write files. http needs --allow-http; anything else is refused.</summary>
    public static readonly IReadOnlySet<string> FileReporters = new HashSet<string>(StringComparer.Ordinal)
    {
        "csv", "json", "xlsx", "sqlite", "duckdb", "null",
    };

    /// <summary>The workflow sections that hold fbmdr reporters.</summary>
    public static readonly IReadOnlyList<string> ReporterSections = ["report", "summary", "categories"];

    private readonly ServerOptions _options;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lazy<NativeVersions> _native;

    private readonly PathGuard _guard;

    public WorkerEngine(ServerOptions options, Licenses licenses, PathGuard guard)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(licenses);
        ArgumentNullException.ThrowIfNull(guard);
        _options = options;
        _guard = guard;
        Licenses = licenses;
        if (options.Workflows is { } dir)
        {
            string full = Path.GetFullPath(dir);
            if (!Directory.Exists(full))
            {
                throw new ArgumentException($"--workflows '{dir}' is not a folder.");
            }
            Store = new WorkflowStore(full);
        }
        _native = new Lazy<NativeVersions>(LoadNative, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public ServerOptions Options => _options;

    public Licenses Licenses { get; }

    /// <summary>The --workflows folder. Null: only inline workflows.</summary>
    public WorkflowStore? Store { get; }

    /// <summary>The version of fbmcp-w this server runs (its Fbmcp.Pipeline assembly).</summary>
    public static string WorkerVersion { get; } =
        typeof(WorkflowRunner).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>The versions of fbme, fbmp and fbmdr. Loads the libraries first.</summary>
    public NativeVersions Versions => _native.Value;

    /// <summary>
    /// A workflow as JSON: <paramref name="workflow"/> given inline, or the file <paramref name="workflowId"/> in the
    /// --workflows folder. Exactly one must be given. The copy is the caller's to change.
    /// </summary>
    public JsonObject Read(JsonElement? workflow, string? workflowId)
    {
        bool inline = workflow is { ValueKind: not (JsonValueKind.Undefined or JsonValueKind.Null) };
        if (inline == !string.IsNullOrWhiteSpace(workflowId))
        {
            throw new ArgumentException("Give exactly one of 'workflow' (a workflow object) or 'workflowId' (a workflow in the workflows folder).");
        }
        JsonObject obj;
        if (inline)
        {
            if (workflow!.Value.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException(
                    "'workflow' must be an fbmcp-w workflow object: {\"schemaVersion\":10, \"id\":\"...\", \"extract\":{...}, " +
                    "\"parse\":{...}, \"report\":{...}}. See workflow_help.");
            }
            obj = (JsonObject)JsonNode.Parse(workflow.Value.GetRawText(), ConfigJson.NodeOptions, ConfigJson.DocumentOptions)!;
        }
        else
        {
            WorkflowStore store = RequireStore();
            string file = store.PathOf(workflowId!.Trim());
            if (!File.Exists(file))
            {
                throw new ArgumentException($"There is no workflow '{workflowId}' in {store.Directory}. See list_workflows.");
            }
            obj = JsonNode.Parse(File.ReadAllText(file), ConfigJson.NodeOptions, ConfigJson.DocumentOptions) as JsonObject
                  ?? throw new ArgumentException($"{file} does not hold a JSON object.");
        }
        if (obj["id"] is not JsonValue idValue || !idValue.TryGetValue(out string? id) || !WorkflowStore.IdPattern().IsMatch(id))
        {
            throw new ArgumentException(
                "The workflow needs an 'id': lower-case letters, digits, '-' and '_', at most 64, starting with a letter or digit.");
        }
        CheckAllowed(obj);
        return obj;
    }

    /// <summary>
    /// A workflow with a <c>source</c> reads an API or a database, which no allowed folder limits: this server checks
    /// such a workflow and never runs it.
    /// </summary>
    public static bool ReadsSource(JsonObject workflow) => workflow["source"] is not null;

    public const string SourceNotRun =
        "The workflow has a 'source': it reads an API or a database. This server only reads files in its allowed folders, " +
        "so it checks such a workflow (validate_workflow) but does not run it. Ask the user to run it with `fbmcp run`.";

    public static void RefuseSource(JsonObject workflow)
    {
        if (ReadsSource(workflow)) throw new ArgumentException(SourceNotRun);
    }

    public WorkflowStore RequireStore() => Store ?? throw new InvalidOperationException(
        "This server has no workflows folder: give the workflow inline as 'workflow', or ask the user to start the " +
        "server with --workflows <folder>.");

    public static string IdOf(JsonObject workflow) => (string)workflow["id"]!;

    /// <summary>
    /// Loads a workflow as if it were the file <c>&lt;fileId&gt;.json</c> in <paramref name="folder"/>: relative paths in
    /// it start there, and its id must equal the file name. <paramref name="fileId"/> is the id a workflow was read by,
    /// or null for an inline workflow (its own id). ${env:...} is resolved only with --allow-env.
    /// </summary>
    public LoadedConfig<WorkflowConfig> Load(JsonObject workflow, string folder, string? fileId = null) =>
        ConfigLoader.LoadWorkflow(
            Path.Combine(folder, (string.IsNullOrWhiteSpace(fileId) ? IdOf(workflow) : fileId.Trim()) + ".json"),
            new LoadOptions { Environment = _options.AllowEnv ? LoadOptions.ProcessEnvironment() : SourceNames(workflow) },
            workflow);

    /// <summary>
    /// The checks of `fbmcp validate`: loading, fbmcp-w's own rules, then (without errors so far) the native checks,
    /// which load the parser and filter in fbmp and the context in fbme.
    /// </summary>
    public List<ConfigIssue> Validate(LoadedConfig<WorkflowConfig> loaded)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        var issues = loaded.Issues.Concat(ConfigValidator.ValidateWorkflow(loaded)).ToList();
        if (!issues.Any(i => i.Severity == IssueSeverity.Error))
        {
            _ = Versions;
            issues.AddRange(NativeValidator.ValidateWorkflow(loaded, Licenses.FbmePath, Licenses.FbmpPath));
        }
        return issues;
    }

    /// <summary>
    /// Runs a valid workflow on archives with fbmcp-w's own runner. Needs fbmcp-w's license, as `fbmcp run` does.
    /// The run is not recorded in an audit trail and sends nothing to fbmcp-c unless the workflow's reporters do.
    /// </summary>
    public RunResult Run(
        LoadedConfig<WorkflowConfig> workflow, IReadOnlyList<string> archives, string workDir, CancellationToken token,
        IReadOnlyList<string>? roots = null)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        if (workflow.Config?.Source is not null) throw new ArgumentException(SourceNotRun);
        Licenses.RequireWorker();
        _ = Versions;
        _gate.Wait(token);
        try
        {
            var request = new RunRequest
            {
                Workflow = workflow,
                Archives = archives,
                WorkDir = workDir,
                // The runner checks every archive (also a holding archive for terminals) against the roots.
                AllowedInputRoots = roots ?? _guard.Roots,
                InstanceId = _options.InstanceId,
                FbmeLicensePath = Licenses.FbmePath,
                FbmpLicensePath = Licenses.FbmpPath,
                FbmdrLicensePath = Licenses.FbmdrPath,
            };
            return WorkflowRunner.Run(request, token);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Every reporter of the workflow, with the section and the index it is at.</summary>
    public static IEnumerable<(string Where, JsonObject Reporter)> Reporters(JsonObject workflow)
    {
        foreach (string section in ReporterSections)
        {
            if (workflow[section]?["reporters"] is JsonArray list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is JsonObject r)
                    {
                        yield return ($"{section}.reporters[{i}]", r);
                    }
                }
            }
        }
    }

    public static string TypeOf(JsonObject reporter) =>
        reporter["type"] is JsonValue v && v.TryGetValue(out string? t) ? t : "";

    /// <summary>Plugins run native code, and ${env:...} would put environment variables into the run: both are refused.</summary>
    private void CheckAllowed(JsonObject workflow)
    {
        if (workflow["parse"]?["plugins"] is JsonArray { Count: > 0 })
        {
            throw new ArgumentException("'parse.plugins' is not allowed here: plugins run native code. Remove it.");
        }
        foreach (string section in ReporterSections)
        {
            if (workflow[section]?["runtime"]?["plugin_dirs"] is JsonArray { Count: > 0 })
            {
                throw new ArgumentException($"'{section}.runtime.plugin_dirs' is not allowed here: plugins run native code. Remove it.");
            }
        }
        foreach ((string where, JsonObject r) in Reporters(workflow))
        {
            if (r.ContainsKey("plugin"))
            {
                throw new ArgumentException($"'{where}.plugin' is not allowed here: plugins run native code. Remove it.");
            }
        }
        if (!_options.AllowEnv && FindEnv(workflow, "") is { } path)
        {
            throw new ArgumentException(
                $"'{path}' uses ${{env:...}}, which would put an environment variable into the run. This server was started " +
                "without --allow-env. Write the value itself, or ask the user to allow it.");
        }
    }

    /// <summary>
    /// The variables a source names, with a stand-in value: such a workflow is only checked here, never run, so its
    /// passwords can stay ${env:NAME} and no real value is read.
    /// </summary>
    private static Dictionary<string, string> SourceNames(JsonObject workflow)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (workflow["source"] is { } source)
        {
            foreach (Match m in EnvName().Matches(source.ToJsonString()))
            {
                names[m.Groups[1].Value] = "not-read";
            }
        }
        return names;
    }

    [GeneratedRegex(@"\$\{env:([A-Za-z_][A-Za-z0-9_]*)\}")]
    private static partial Regex EnvName();

    private static string? FindEnv(JsonNode? node, string path)
    {
        switch (node)
        {
            case JsonObject o:
                foreach ((string key, JsonNode? value) in o)
                {
                    if (path.Length == 0 && key == "source") continue; // See SourceNames.
                    if (FindEnv(value, path.Length == 0 ? key : $"{path}.{key}") is { } found) return found;
                }
                return null;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++)
                {
                    if (FindEnv(a[i], $"{path}[{i}]") is { } found) return found;
                }
                return null;
            case JsonValue v when v.TryGetValue(out string? s) && s.Contains("${env:", StringComparison.Ordinal):
                return path;
            default:
                return null;
        }
    }

    /// <summary>
    /// Loads fbme, fbmp and fbmdr from runtimes/&lt;rid&gt;/native/ next to the server, where the build put the copies
    /// scripts/build-native.sh made. They are built from the same checkouts as the bindings, so fbmcp-w's version
    /// check (against the versions its own native build recorded) is off.
    /// </summary>
    private static NativeVersions LoadNative()
    {
        NativeLibraries.Initialize(new NativeLibraryPaths(CheckVersions: false));
        return NativeLibraries.GetVersions();
    }

    public void Dispose() => _gate.Dispose();
}
