// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using Fbmcp.FbmdrMcp.Tools;

namespace Fbmcp.FbmdrMcp.Tests;

/// <summary>A temp folder as the server's only root, an optional output folder, and the tools. fbmdr needs no license.</summary>
internal sealed class TestServer : IDisposable
{
    private readonly string _temp;

    public TestServer(bool output = false, bool allowHttp = false, bool allowEnv = false)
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

internal static class Json
{
    public static JsonElement Of(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
