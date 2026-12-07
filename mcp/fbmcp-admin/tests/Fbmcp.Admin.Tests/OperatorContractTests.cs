// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fbmcp.Admin.Api;
using Xunit.Abstractions;

namespace Fbmcp.Admin.Tests;

/// <summary>
/// Every call <see cref="OperatorClient"/> makes must exist in fbmcp-c's operator API document
/// (fbmcp-c/docs/api/operator.openapi.json, a sibling repository): the method, the path and each query parameter.
/// So a change in fbmcp-c that would break this server fails here first.
/// </summary>
public class OperatorContractTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Every_call_matches_fbmcp_c_operator_api()
    {
        string? doc = FindOpenApi();
        if (doc is null)
        {
            output.WriteLine("fbmcp-c/docs/api/operator.openapi.json not found next to fbmcp-ai (or in FBMCP_SRC): contract not checked.");
            return;
        }
        Dictionary<(string Method, string Path), HashSet<string>> api = ReadOperations(doc);

        (OperatorClient client, FakeHandler h) = Fake.Operator(_ => (HttpStatusCode.OK, """{"items":[],"total":0}"""));
        var ct = CancellationToken.None;
        await client.ListWorkflowsAsync(ct);
        await client.GetWorkflowAsync("w", ct);
        await client.RevisionsAsync("w", ct);
        await client.RevisionAsync("w", 1, ct);
        await client.DiffAsync("w", 1, 2, ct);
        await client.StoreConfigAsync("w", new JsonObject(), "\"r1\"", ct);
        await client.StoreThresholdsAsync("w", new JsonObject(), ct);
        await client.SandboxStatusAsync(ct);
        await client.SandboxRunAsync("{}", "line", "app.log", "T1", ct);
        await client.RulesAsync("w", ct);
        await client.AgentsAsync(ct);
        await client.AgentAsync("a", ct);
        await client.CreateAgentAsync("a", null, ct);
        await client.SetAgentEnabledAsync("a", true, ct);
        await client.SetAgentEnabledAsync("a", false, ct);
        await client.CredentialsAsync("a", ct);
        await client.CreateCredentialAsync("a", "n", null, ct);
        await client.RevokeCredentialAsync("c", ct);
        await client.LicensesAsync(ct);
        await client.PutLicenseAsync("daph", "t", ct);
        await client.MeAsync(ct);

        Assert.Equal(21, h.Requests.Count);
        foreach (HttpRequestMessage r in h.Requests)
        {
            string method = r.Method.Method.ToLowerInvariant();
            string path = r.RequestUri!.AbsolutePath;
            KeyValuePair<(string Method, string Path), HashSet<string>> op = api.FirstOrDefault(o =>
                o.Key.Method == method && TemplateRegex(o.Key.Path).IsMatch(path));
            Assert.True(op.Value is not null, $"{method.ToUpperInvariant()} {path} is not in fbmcp-c's operator API.");
            foreach (string name in QueryNames(r.RequestUri))
            {
                Assert.True(op.Value.Contains(name), $"{method.ToUpperInvariant()} {op.Key.Path} has no query parameter '{name}'.");
            }
        }
    }

    private static IEnumerable<string> QueryNames(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')[0]);

    private static Regex TemplateRegex(string template) =>
        new("^" + Regex.Replace(Regex.Escape(template), @"\\\{[^}]+}", "[^/]+") + "$", RegexOptions.CultureInvariant);

    /// <summary>Operations of the document, each with its query parameter names (case-insensitive, as ASP.NET Core binds them).</summary>
    private static Dictionary<(string, string), HashSet<string>> ReadOperations(string file)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
        var result = new Dictionary<(string, string), HashSet<string>>();
        foreach (JsonProperty path in doc.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (JsonProperty op in path.Value.EnumerateObject())
            {
                if (op.Name is not ("get" or "put" or "post" or "delete"))
                {
                    continue;
                }
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (op.Value.TryGetProperty("parameters", out JsonElement parameters))
                {
                    foreach (JsonElement p in parameters.EnumerateArray())
                    {
                        if (p.TryGetProperty("in", out JsonElement where) && where.GetString() == "query")
                        {
                            names.Add(p.GetProperty("name").GetString()!);
                        }
                    }
                }
                result[(op.Name, path.Name)] = names;
            }
        }
        return result;
    }

    private static string? FindOpenApi()
    {
        const string relative = "fbmcp-c/docs/api/operator.openapi.json";
        if (Environment.GetEnvironmentVariable("FBMCP_SRC") is { Length: > 0 } src && File.Exists(Path.Combine(src, relative)))
        {
            return Path.Combine(src, relative);
        }
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }
}
