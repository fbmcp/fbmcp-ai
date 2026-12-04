// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.IO.Compression;
using System.Text.Json;
using Fbmcp.FbmeMcp.Tools;

namespace Fbmcp.FbmeMcp.Tests;

/// <summary>A temp folder as the server's only root, an optional output folder, and the tools with a test license.</summary>
internal sealed class TestServer : IDisposable
{
    private readonly string _temp;

    public TestServer(bool output = false)
    {
        _temp = Path.Combine(Path.GetTempPath(), "fbme-mcp-tests-" + Guid.NewGuid().ToString("N"));
        Root = Path.Combine(_temp, "root");
        Directory.CreateDirectory(Root);
        Options = new ServerOptions
        {
            Roots = [Root],
            Output = output ? Path.Combine(_temp, "out") : null,
            LicenseText = TestLicense.Token,
        };
        Guard = new PathGuard(Options);
        Engine = new FbmeEngine(Options);
        Tools = new ArchiveTools(Engine, Guard);
    }

    public string Root { get; }
    public ServerOptions Options { get; }
    public PathGuard Guard { get; }
    public FbmeEngine Engine { get; }
    public ArchiveTools Tools { get; }

    /// <summary>Writes a ZIP into the root. Values are text, or byte arrays for binary entries.</summary>
    public string Zip(string relative, IReadOnlyDictionary<string, object> entries)
    {
        string path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach ((string name, object content) in entries)
        {
            using Stream s = zip.CreateEntry(name).Open();
            byte[] bytes = content as byte[] ?? System.Text.Encoding.UTF8.GetBytes((string)content);
            s.Write(bytes);
        }
        return path;
    }

    /// <summary>Copies one of fbme's test archives into the root.</summary>
    public string Copy(string testArchive, string relative)
    {
        string path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestArchives", testArchive), path);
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
    /// <summary>A real fbme license.</summary>
    public static string Token { get; } = Load("fbme", "FBME_LICENSE");

    /// <summary>
    /// A real license: FBME_LICENSE (CI: a GitHub secret), else fbmcp-l's issued CI license next to this checkout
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
