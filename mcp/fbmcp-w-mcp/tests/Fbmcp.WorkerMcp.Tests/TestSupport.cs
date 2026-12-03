// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.IO.Compression;
using System.Text.Json;
using Fbmcp.WorkerMcp.Tools;

namespace Fbmcp.WorkerMcp.Tests;

/// <summary>
/// A temp folder as the server's only root, a license folder with the test licenses, an optional workflows folder and
/// output folder, and the tools. fbme and fbmp accept the test licenses only when built with
/// FBMCP_TEST_LICENSE_KEYS=1 scripts/build-native.sh.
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
            foreach (string product in (string[])["fbmcp-w", "fbme", "fbmp"])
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
    /// <summary>The perpetual test token of a product, from fbmcp-w's license test vectors.</summary>
    public static string Token(string product)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "TestVectors", $"{product}.vectors.json");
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
