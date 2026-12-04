// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using Fbmcp.FbmdrMcp.Tools;

namespace Fbmcp.FbmdrMcp.Tests;

/// <summary>A temp folder as the server's only root, an optional output folder, the tools, and a real fbmdr license.</summary>
internal sealed class TestServer : IDisposable
{
    private readonly string _temp;

    public TestServer(bool output = false, bool allowHttp = false, bool allowEnv = false, bool licensed = true)
    {
        _temp = Path.Combine(Path.GetTempPath(), "fbmdr-mcp-tests-" + Guid.NewGuid().ToString("N"));
        Root = Path.Combine(_temp, "root");
        Directory.CreateDirectory(Root);
        Options = new ServerOptions
        {
            Roots = [Root],
            Output = output ? Path.Combine(_temp, "out") : null,
            AllowHttp = allowHttp,
            AllowEnv = allowEnv,
            LicenseText = licensed ? TestLicense.Token : null,
            LicenseFile = licensed ? null : Path.Combine(_temp, "no-such.lic"),
        };
        Guard = new PathGuard(Options);
        Engine = new FbmdrEngine(Options);
        Tools = new ReportTools(Engine, Guard);
    }

    public string Temp => _temp;
    public string Root { get; }
    public ServerOptions Options { get; }
    public PathGuard Guard { get; }
    public FbmdrEngine Engine { get; }
    public ReportTools Tools { get; }

    public string Write(string relative, string text)
    {
        string path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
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
    /// <summary>A real fbmdr license.</summary>
    public static string Token { get; } = Load("fbmdr", "FBMDR_LICENSE");

    /// <summary>
    /// A real license: FBMDR_LICENSE (CI: a GitHub secret), else fbmcp-l's issued CI license next to this checkout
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
