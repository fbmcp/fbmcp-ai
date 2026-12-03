// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using Fbme;

namespace Fbmcp.FbmeMcp;

/// <summary>An extract section read from a tool call, and what was noticed while reading it.</summary>
internal sealed record ExtractSpec(ExtractConfig Config, IReadOnlyList<string> Warnings, bool Default);

/// <summary>
/// The fbme side of the server: one shared context (threads, memory budget, license) and requests built from a
/// <c>extract</c> object, which has the same keys as a workflow config's <c>extract</c> section (ExtractSection.cs).
/// </summary>
internal sealed class FbmeEngine : IDisposable
{
    private readonly Lazy<FbmeContext> _context;

    public FbmeEngine(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _context = new Lazy<FbmeContext>(
            () => new FbmeContext(licensePath: options.LicenseFile, licenseText: options.LicenseText),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public FbmeContext Context => _context.Value;

    public static string Version => FbmeContext.Version;

    /// <summary>
    /// Reads an <c>extract</c> section with the same JSON rules as a workflow file: unknown keys are errors.
    /// Without one, every file of the archives is matched, and the kind comes from the first archive's extension.
    /// </summary>
    public static ExtractSpec ReadSpec(JsonElement? extract, IReadOnlyList<string> archives)
    {
        ArgumentNullException.ThrowIfNull(archives);
        if (extract is not { } e || e.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            bool cab = archives.Count > 0 && archives[0].EndsWith(".cab", StringComparison.OrdinalIgnoreCase);
            var config = new ExtractConfig
            {
                Kind = cab ? ArchiveKind.Cab : ArchiveKind.Zip,
                Match = new MatchConfig { Recursive = true },
            };
            return new ExtractSpec(config, [], Default: true);
        }
        if (e.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException(
                "'extract' must be a JSON object, the same as a workflow config's \"extract\" section, for example " +
                "{\"kind\":\"zip\",\"folder\":\"logs\",\"match\":{\"extensions\":[\".log\"],\"recursive\":true}}.");
        }

        ExtractConfig parsed;
        try
        {
            parsed = e.Deserialize(ExtractJsonContext.Default.ExtractConfig) ?? throw new ArgumentException("'extract' is empty.");
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"'extract' is not a valid extract section: {ex.Message}", ex);
        }

        var warnings = new List<string>();
        if (parsed.Context != new ExtractContextConfig())
        {
            warnings.Add("'extract.context' is ignored here: the server uses one shared fbme context. It still applies in a workflow run.");
        }
        if (parsed.Strategy != ExtractStrategy.Auto || parsed.Callback != (new CallbackConfig() with { SkipCrcCheck = parsed.Callback.SkipCrcCheck }))
        {
            warnings.Add("'extract.strategy' and 'extract.callback' (except skipCrcCheck) are ignored here: each tool picks its own output mode.");
        }
        return new ExtractSpec(parsed, warnings, Default: false);
    }

    /// <summary>Runs one request in the given mode. License and request errors become messages the model can act on.</summary>
    public FbmeManifest Run(
        ExtractConfig config, IReadOnlyList<string> archives, FbmeOutputMode mode, string? outputDir = null,
        FbmeChunkHandler? onChunk = null, Func<FbmeRequest, FbmeRequest>? adjust = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        FbmeRequest request = ExtractMapping.ToFbmeRequest(config, archives, mode, outputDir);
        if (mode == FbmeOutputMode.Callback)
        {
            request = request with { CallbackSerial = true, CallbackChunked = true };
        }
        if (adjust is not null)
        {
            request = adjust(request);
        }
        try
        {
            return Context.Extract(request, onChunk);
        }
        catch (FbmeException ex) when (ex.Status is FbmeStatus.LicenseMissing or FbmeStatus.LicenseInvalid or FbmeStatus.LicenseExpired)
        {
            throw new InvalidOperationException(LicenseMessage(ex.Status), ex);
        }
        catch (FbmeException ex) when (ex.Status == FbmeStatus.InvalidArgument)
        {
            throw new ArgumentException(
                "fbme refused the request (InvalidArgument). Check 'kind' or 'format', the globs, and that nested " +
                "kinds (zipWithCab, ...) are used only for archives that hold other archives.", ex);
        }
    }

    public static string LicenseMessage(FbmeStatus status) =>
        $"fbme has no usable license ({status}). Set FBME_LICENSE or FBME_LICENSE_FILE in the MCP client's settings for " +
        "this server, or start it with --license-file. Ask the user for the license; do not make one up.";

    /// <summary>A short hint for an archive or file status, so the model knows what to change.</summary>
    public static string? Hint(FbmeStatus status) => status switch
    {
        FbmeStatus.Ok => null,
        FbmeStatus.SkippedKindMismatch => "The archive is another kind than 'kind' says. Set extract.kind to zip or cab.",
        FbmeStatus.NoInnerArchive => "No inner archive was found. Check nested.innerFolder, or use a plain kind (zip, cab).",
        FbmeStatus.Encrypted => "The file is encrypted; fbme cannot decode it.",
        FbmeStatus.Unsupported => "A compression method or archive layout fbme does not decode.",
        FbmeStatus.MissingCabinet => "The file continues in another cabinet of a set.",
        FbmeStatus.PathRejected => "The name is unsafe or too long, so fbme refused it.",
        FbmeStatus.AlreadyExists => "A file of that name is already in the output folder (overwrite: error).",
        FbmeStatus.Cancelled => "Not done: an earlier error stopped the request (overwrite: error stops at the first existing file).",
        FbmeStatus.CrcMismatch or FbmeStatus.CabChecksumMismatch or FbmeStatus.CorruptData or FbmeStatus.Truncated
            or FbmeStatus.BadSignature or FbmeStatus.BadHuffmanTable => "The archive is damaged.",
        _ => null,
    };

    /// <summary>Seconds since 1970 as ISO 8601. DOS times have no zone, so they get no Z.</summary>
    public static string? Time(long seconds, bool utc)
    {
        if (seconds <= 0)
        {
            return null;
        }
        try
        {
            DateTime t = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
            return t.ToString(utc ? "yyyy-MM-dd'T'HH:mm:ss'Z'" : "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_context.IsValueCreated)
        {
            _context.Value.Dispose();
        }
    }
}
