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
    /// <summary>The perpetual fbme test token from fbme's own license test vectors (testdata/license).</summary>
    public static string Token { get; } = Load();

    private static string Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "TestVectors", "fbme.vectors.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            if (c.GetProperty("name").GetString() == "valid_perpetual")
            {
                return c.GetProperty("token").GetString()!;
            }
        }
        throw new InvalidOperationException("valid_perpetual not found in " + path);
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
