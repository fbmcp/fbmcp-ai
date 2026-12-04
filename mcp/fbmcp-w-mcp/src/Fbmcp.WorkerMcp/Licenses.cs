// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Config.Licensing;
using Fbmcp.Config.Loading;
using Fbmcp.Config.Model;
using Fbmdr;
using Fbme;
using Fbmp;

namespace Fbmcp.WorkerMcp;

/// <summary>One product's license state, as the tools report it.</summary>
internal sealed record LicenseOut(
    string Product, string State, bool Usable, string? ExpiresAt, string? Customer, string? Source, string? Reason);

/// <summary>
/// The four licenses a run needs: fbmcp-w's own, checked here in C# as fbmcp-w does, and fbme's, fbmp's and fbmdr's,
/// checked by the libraries. With --license-dir they are fbmcp-w.lic, fbme.lic, fbmp.lic and fbmdr.lic in that folder;
/// without it, fbmcp-w's
/// own search from the current folder (docs/features/licensing.md in fbmcp-w).
/// </summary>
internal sealed class Licenses
{
    private readonly ServerOptions _options;
    private readonly LoadedConfig<InstanceConfig> _defaults;

    public Licenses(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        if (options.LicenseDir is { } dir)
        {
            string full = Path.GetFullPath(dir);
            if (!Directory.Exists(full))
            {
                throw new ArgumentException($"--license-dir '{dir}' is not a folder.");
            }
            Dir = full;
            FbmePath = Existing(Path.Combine(full, "fbme.lic"));
            FbmpPath = Existing(Path.Combine(full, "fbmp.lic"));
            FbmdrPath = Existing(Path.Combine(full, "fbmdr.lic"));
        }

        // No instance file: fbmcp-w's defaults (license.dir is ./licenses), relative to the current folder.
        _defaults = ConfigLoader.LoadInstance(
            Path.Combine(Directory.GetCurrentDirectory(), $".fbmcp-w-mcp-{Guid.NewGuid():N}.json"),
            new LoadOptions { Environment = LoadOptions.ProcessEnvironment() });
        if (Dir is null)
        {
            FbmePath = LicenseResolver.ResolveFbmeLicensePath(_defaults);
            FbmpPath = LicenseResolver.ResolveFbmpLicensePath(_defaults);
            FbmdrPath = LicenseResolver.ResolveFbmdrLicensePath(_defaults);
        }
    }

    /// <summary>--license-dir, resolved. Null: fbmcp-w's own search.</summary>
    public string? Dir { get; }

    /// <summary>fbme's license file, or null to let fbme search (FBME_LICENSE, FBME_LICENSE_FILE).</summary>
    public string? FbmePath { get; }

    /// <summary>fbmp's license file, or null to let fbmp search (FBMP_LICENSE, FBMP_LICENSE_FILE).</summary>
    public string? FbmpPath { get; }

    /// <summary>fbmdr's license file, or null to let fbmdr search (FBMDR_LICENSE, FBMDR_LICENSE_FILE).</summary>
    public string? FbmdrPath { get; }

    /// <summary>fbmcp-w's own license. Checked on each call, because its state depends on the time.</summary>
    public LicenseVerificationResult Worker()
    {
        if (Dir is null)
        {
            return LicenseResolver.VerifyWorkerLicense(_defaults);
        }
        string file = Path.Combine(Dir, "fbmcp-w.lic");
        return LicenseResolver.VerifyWorkerToken(File.Exists(file) ? File.ReadAllText(file) : null, source: file);
    }

    /// <summary>Throws with the fix when fbmcp-w's license cannot be used: runs need it, as `fbmcp run` does.</summary>
    public void RequireWorker()
    {
        LicenseVerificationResult r = Worker();
        if (!r.IsUsable)
        {
            throw new InvalidOperationException(
                $"fbmcp-w has no usable license ({r.State}: {r.Reason}). Running a workflow needs one. Put fbmcp-w.lic in the " +
                "folder given with --license-dir, or set FBMCP_W_LICENSE_FILE in the MCP client's settings for this server. " +
                "Ask the user for the license; do not make one up.");
        }
    }

    /// <summary>The state of all four, for server_info and --check. fbme, fbmp and fbmdr need their libraries loaded.</summary>
    public IReadOnlyList<LicenseOut> All()
    {
        LicenseVerificationResult w = Worker();
        var list = new List<LicenseOut>
        {
            new("fbmcp-w", w.State.ToString(), w.IsUsable, w.IsUsable ? Date(w.Payload?.Exp) : null, Empty(w.Payload?.Customer), w.Source, w.IsUsable ? null : w.Reason),
        };
        try
        {
            using var fbme = new FbmeContext(null, FbmePath);
            FbmeLicenseInfo i = fbme.GetLicenseInfo();
            list.Add(new("fbme", i.State.ToString(), i.Usable, i.Usable ? Date(i.ExpiresAt) : null, Empty(i.Customer), FbmePath ?? "fbme's own search", null));
        }
        catch (FbmeException e)
        {
            list.Add(new("fbme", "Error", false, null, null, FbmePath ?? "fbme's own search", e.Message));
        }
        try
        {
            using var fbmp = new FbmpContext(null, FbmpPath);
            FbmpLicenseInfo i = fbmp.GetLicenseInfo();
            list.Add(new("fbmp", i.State.ToString(), i.Usable, i.Usable ? Date(i.ExpiresAt) : null, Empty(i.Customer), FbmpPath ?? "fbmp's own search", null));
        }
        catch (FbmpException e)
        {
            list.Add(new("fbmp", "Error", false, null, null, FbmpPath ?? "fbmp's own search", e.Message));
        }
        try
        {
            // fbmdr's license does not depend on a report config; the smallest valid config is enough.
            using var fbmdr = FbmdrContext.FromConfig("""{"input":{"fields":[{"name":"x"}]},"reporters":[{"type":"null"}]}""");
            FbmdrLicenseInfo i = FbmdrPath is null ? fbmdr.GetLicenseInfo() : fbmdr.SetLicense(FbmdrPath);
            list.Add(new("fbmdr", i.State.ToString(), i.Usable, i.Usable ? Date(i.ExpiresAt) : null, Empty(i.Customer), FbmdrPath ?? "fbmdr's own search", null));
        }
        catch (FbmdrException e)
        {
            list.Add(new("fbmdr", "Error", false, null, null, FbmdrPath ?? "fbmdr's own search", e.Message));
        }
        return list;
    }

    private static string? Existing(string path) => File.Exists(path) ? path : null;

    private static string? Empty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    private static string? Date(long? unix) => unix switch
    {
        null => null,
        0 => "perpetual",
        long u => DateTimeOffset.FromUnixTimeSeconds(u).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
    };
}
