// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using Fbmcp.FbmpMcp.Tools;

namespace Fbmcp.FbmpMcp.Tests;

/// <summary>A temp folder as the server's only root, and the tools wired to it with a test license.</summary>
internal sealed class TestServer : IDisposable
{
    public TestServer(ServerOptions? options = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "fbmp-mcp-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Options = (options ?? new ServerOptions()) with { Roots = [Root], LicenseText = TestLicense.Token };
        Guard = new PathGuard(Options);
        Engine = new FbmpEngine(Options);
        Parsers = new ParserTools(Engine, Guard);
        Parse = new ParseTools(Engine, Guard);
    }

    public string Root { get; }
    public ServerOptions Options { get; }
    public PathGuard Guard { get; }
    public FbmpEngine Engine { get; }
    public ParserTools Parsers { get; }
    public ParseTools Parse { get; }

    public string Write(string relative, string content)
    {
        string path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        Engine.Dispose();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Leftover temp files are harmless.
        }
    }
}

internal static class TestLicense
{
    /// <summary>The perpetual fbmp test token from fbmp's own license test vectors (testdata/license).</summary>
    public static string Token { get; } = Load();

    private static string Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "TestVectors", "fbmp.vectors.json");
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
