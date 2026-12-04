// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.IO.Compression;
using System.Text.Json;
using Fbmcp.WorkerMcp.Tools;

namespace Fbmcp.WorkerMcp.Tests;

/// <summary>
/// A temp folder as the server's only root, a license folder with real licenses (<see cref="TestLicense"/>), an
/// optional workflows folder and output folder, and the tools.
/// </summary>
internal sealed class TestServer : IDisposable
{
    private readonly string _temp;

    public TestServer(bool output = false, bool workflows = false, bool licenses = true, bool allowHttp = false)
    {
        _temp = Path.Combine(Path.GetTempPath(), "fbmcp-w-mcp-tests-" + Guid.NewGuid().ToString("N"));
        Root = Path.Combine(_temp, "root");
        Directory.CreateDirectory(Root);
        string licenseDir = Path.Combine(_temp, "licenses");
        Directory.CreateDirectory(licenseDir);
        if (licenses)
        {
            foreach (string product in (string[])["fbmcp-w", "fbme", "fbmp", "fbmdr"])
            {
                File.WriteAllText(Path.Combine(licenseDir, $"{product}.lic"), TestLicense.Token(product));
            }
        }
        WorkflowsDir = Path.Combine(_temp, "workflows");
        if (workflows)
        {
            Directory.CreateDirectory(WorkflowsDir);
        }
        Options = new ServerOptions
        {
            Roots = [Root],
            Workflows = workflows ? WorkflowsDir : null,
            Output = output ? Path.Combine(_temp, "out") : null,
            LicenseDir = licenseDir,
            AllowHttp = allowHttp,
        };
        Guard = new PathGuard(Options);
        Engine = new WorkerEngine(Options, new Licenses(Options), Guard);
        Tools = new WorkflowTools(Engine, Guard);
    }

    public string Temp => _temp;
    public string Root { get; }
    public string WorkflowsDir { get; }
    public ServerOptions Options { get; }
    public PathGuard Guard { get; }
    public WorkerEngine Engine { get; }
    public WorkflowTools Tools { get; }

    /// <summary>A ZIP in the root with the given entries.</summary>
    public string Zip(string relative, IReadOnlyDictionary<string, string> entries)
    {
        string path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach ((string name, string text) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        return path;
    }

    public void Dispose()
    {
        Engine.Dispose();
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // Leftover temp files are harmless.
        }
    }
}

internal static class TestLicense
{
    /// <summary>A real license of fbmcp-w, fbme, fbmp or fbmdr.</summary>
    public static string Token(string product) => Load(product, product switch
    {
        "fbme" => "FBME_LICENSE",
        "fbmp" => "FBMP_LICENSE",
        "fbmdr" => "FBMDR_LICENSE",
        "fbmcp-w" => "FBMCP_W_LICENSE",
        _ => throw new ArgumentOutOfRangeException(nameof(product), product, "Unknown product."),
    });

    /// <summary>
    /// A real license: FBME_LICENSE, FBMP_LICENSE, FBMDR_LICENSE or FBMCP_W_LICENSE (CI: a GitHub secret), else fbmcp-l's issued CI license next to this checkout
    /// (fbmcp-l/{product}/issued/fbmcp-ci.lic). No build trusts fbmcp-l's test keys.
    /// </summary>
    private static string Load(string product, string env)
    {
        if (Environment.GetEnvironmentVariable(env) is { Length: > 0 } token)
        {
            return token.Trim();
        }
        for (string? dir = AppContext.BaseDirectory; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            string file = Path.Combine(dir, "fbmcp-l", product, "issued", "fbmcp-ci.lic");
            if (File.Exists(file))
            {
                return File.ReadAllText(file).Trim();
            }
        }
        throw new InvalidOperationException($"No real {product} license: set {env} or issue fbmcp-l/{product}/issued/fbmcp-ci.lic.");
    }
}

internal static class Json
{
    public static JsonElement Of(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
