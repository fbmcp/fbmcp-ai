// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmdr;

namespace Fbmcp.FbmdrMcp;

/// <summary>One fbmdr log line from a tool call.</summary>
internal sealed record LogOut(string Level, string Message);

/// <summary>What one report did.</summary>
internal sealed record RunResult(ReportStats Stats, IReadOnlyList<LogOut> Logs);

/// <summary>
/// The fbmdr side of the server: loading libfbmdr, checking configs against what this server allows, and running
/// reports. fbmdr's logger is process-wide, so reports run one at a time and each one's log lines are captured.
/// </summary>
internal sealed unsafe class FbmdrEngine : IDisposable
{
    /// <summary>Reporters that only write files. Anything else needs a flag or is refused.</summary>
    public static readonly IReadOnlySet<string> FileReporters = new HashSet<string>(StringComparer.Ordinal)
    {
        "csv", "json", "xlsx", "sqlite", "duckdb", "null",
    };

    private const int MaxLogs = 50;

    private static readonly object LogLock = new();
    private static List<LogOut>? _capture;

    private readonly ServerOptions _options;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lazy<bool> _ready;

    public FbmdrEngine(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _ready = new Lazy<bool>(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public ServerOptions Options => _options;

    /// <summary>The fbmdr version. Loads the library first.</summary>
    public string Version
    {
        get
        {
            _ = _ready.Value;
            return FbmdrContext.Version;
        }
    }

    /// <summary>What fbmdr was built with, for example its reporters. Loads the library first.</summary>
    public string Features
    {
        get
        {
            _ = _ready.Value;
            return FbmdrContext.Features;
        }
    }

    /// <summary>
    /// Reads a config and checks it against what this server allows: no plugins, no ${env:...} without --allow-env.
    /// Throws <see cref="ArgumentException"/> with a message for the model.
    /// </summary>
    public JsonObject ReadConfig(JsonElement config)
    {
        if (config.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException(
                "'config' must be an fbmdr config object: {\"input\":{\"records\":...,\"fields\":[...]},\"reporters\":[...]}. " +
                "See list_reporters.");
        }
        var obj = (JsonObject)JsonNode.Parse(config.GetRawText())!;
        if (obj["input"]?["fields"] is not JsonArray { Count: > 0 })
        {
            throw new ArgumentException("'config.input.fields' must be a non-empty list of fields: [{\"name\":\"id\",\"type\":\"int64\"}, ...].");
        }
        if (obj["reporters"] is not JsonArray)
        {
            obj["reporters"] = new JsonArray();
        }
        if (!_options.AllowEnv && FindEnv(obj) is { } where)
        {
            throw new ArgumentException(
                $"'{where}' uses ${{env:...}}, which would put an environment variable into the report. This server was " +
                "started without --allow-env. Write the value itself, or ask the user to allow it.");
        }
        if (obj["runtime"]?["plugin_dirs"] is JsonArray { Count: > 0 })
        {
            throw new ArgumentException("'runtime.plugin_dirs' is not allowed here: plugins run native code. Remove it.");
        }
        foreach (JsonObject r in Reporters(obj))
        {
            if (r.ContainsKey("plugin"))
            {
                throw new ArgumentException("A reporter's 'plugin' is not allowed here: plugins run native code. Remove it.");
            }
        }
        return obj;
    }

    public static IEnumerable<JsonObject> Reporters(JsonObject config) =>
        (config["reporters"] as JsonArray ?? []).OfType<JsonObject>();

    public static string TypeOf(JsonObject reporter) =>
        reporter["type"] is JsonValue v && v.TryGetValue(out string? t) ? t : "";

    /// <summary>
    /// Runs a report from a config text. <paramref name="register"/> runs after the config loads (to add the preview
    /// reporter); <paramref name="report"/> feeds the input.
    /// </summary>
    public RunResult Run(string configJson, Func<FbmdrContext, ReportStats> report, Action<FbmdrContext>? register = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        _ = _ready.Value;
        _gate.Wait();
        var logs = new List<LogOut>();
        lock (LogLock)
        {
            _capture = logs;
        }
        try
        {
            FbmdrContext ctx;
            try
            {
                ctx = FbmdrContext.FromConfig(configJson);
            }
            catch (FbmdrException e)
            {
                throw new ArgumentException($"fbmdr refused the config: {e.Message}", e);
            }
            using (ctx)
            {
                ApplyLicense(ctx);
                register?.Invoke(ctx);
                try
                {
                    return new RunResult(report(ctx), Snapshot(logs));
                }
                catch (FbmdrException e) when (e.Status is Status.LicenseMissing or Status.LicenseInvalid or Status.LicenseExpired)
                {
                    throw new InvalidOperationException(LicenseMessage(e.Status), e);
                }
                catch (FbmdrException e)
                {
                    string detail = string.Join(" ", Snapshot(logs).Where(l => l.Level is "Error" or "Warn").Select(l => l.Message).Take(5));
                    throw new ArgumentException($"The report failed: {e.Message}" + (detail.Length > 0 ? $" fbmdr said: {detail}" : ""), e);
                }
            }
        }
        finally
        {
            lock (LogLock)
            {
                _capture = null;
            }
            _gate.Release();
        }
    }

    /// <summary>The license this server's reports use (--license-file, else fbmdr's own search).</summary>
    public FbmdrLicenseInfo License()
    {
        FbmdrLicenseInfo? info = null;
        const string probe = """{"input":{"fields":[{"name":"x"}]},"reporters":[{"type":"null"}]}""";
        _ = Run(probe, ctx =>
        {
            info = ctx.GetLicenseInfo();
            return new ReportStats(0, 0, 0, 0, 0, TimeSpan.Zero, 0, []);
        });
        return info!;
    }

    public static string LicenseMessage(Status status) =>
        $"fbmdr has no usable license ({status}). Set FBMDR_LICENSE or FBMDR_LICENSE_FILE in the MCP client's settings for " +
        "this server, or start it with --license-file. Ask the user for the license; do not make one up.";

    /// <summary>Uses --license-file (or the test token) when given; otherwise the context keeps what fbmdr found.</summary>
    private void ApplyLicense(FbmdrContext ctx)
    {
        if (_options.LicenseText is not null || _options.LicenseFile is not null)
        {
            _ = ctx.SetLicense(_options.LicenseFile, _options.LicenseText);
        }
    }

    /// <summary>The reporter types this fbmdr knows, built-in and registered.</summary>
    public IReadOnlyList<string> ReporterTypes()
    {
        IReadOnlyList<string> types = [];
        const string probe = """{"input":{"fields":[{"name":"x"}]},"reporters":[{"type":"null"}]}""";
        _ = Run(probe, ctx =>
        {
            types = ctx.ReporterTypes;
            return new ReportStats(0, 0, 0, 0, 0, TimeSpan.Zero, 0, []);
        });
        return types;
    }

    private static List<LogOut> Snapshot(List<LogOut> logs)
    {
        lock (LogLock)
        {
            return [.. logs];
        }
    }

    private static string? FindEnv(JsonNode? node, string path = "config")
    {
        switch (node)
        {
            case JsonObject o:
                foreach ((string key, JsonNode? value) in o)
                {
                    if (FindEnv(value, $"{path}.{key}") is { } found) return found;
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

    /// <summary>Finds libfbmdr and sends its log lines to <see cref="OnLog"/>.</summary>
    private bool Load()
    {
        // --fbmdr-library, else the copy next to the server. The binding loads the same file, so this handle is its handle.
        LibraryLocation.Use(_options.FbmdrLibrary);
        nint handle = NativeLibrary.Load(LibraryLocation.Find());
        var setLog = (delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<int, byte*, nint, void>, nint, void>)
            NativeLibrary.GetExport(handle, "fbmdr_set_log_callback");
        setLog(&OnLog, 0);
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnLog(int level, byte* msg, nint user)
    {
        string text = Marshal.PtrToStringUTF8((nint)msg) ?? "";
        string name = ((LogLevel)level).ToString();
        lock (LogLock)
        {
            if (_capture is { Count: < MaxLogs })
            {
                _capture.Add(new LogOut(name, text));
            }
        }
        if (level >= (int)LogLevel.Warn)
        {
            // stdout carries MCP messages: log lines go to stderr, as fbmdr's default logger does.
            Console.Error.WriteLine($"fbmdr[{name}]: {text}");
        }
    }

    public void Dispose() => _gate.Dispose();
}
