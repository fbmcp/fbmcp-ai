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
        Rules = new RuleTools(Engine, Guard);
    }

    public string Root { get; }
    public ServerOptions Options { get; }
    public PathGuard Guard { get; }
    public FbmpEngine Engine { get; }
    public ParserTools Parsers { get; }
    public ParseTools Parse { get; }
    public RuleTools Rules { get; }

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
    /// <summary>A real fbmp license.</summary>
    public static string Token { get; } = Load("fbmp", "FBMP_LICENSE");

    /// <summary>
    /// A real license: FBMP_LICENSE (CI: a GitHub secret), else fbmcp-l's issued CI license next to this checkout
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
