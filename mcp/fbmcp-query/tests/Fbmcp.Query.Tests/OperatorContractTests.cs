// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fbmcp.Query.Api;
using Xunit.Abstractions;

namespace Fbmcp.Query.Tests;

/// <summary>
/// Every call <see cref="OperatorClient"/> makes must exist in fbmcp-c's operator API document
/// (fbmcp-c/docs/api/operator.openapi.json, a sibling repository): the path, the GET method and each query parameter.
/// So a change in fbmcp-c that would break this server fails here first.
/// </summary>
public class OperatorContractTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset From = new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Every_call_matches_fbmcp_c_operator_api()
    {
        string? doc = FindOpenApi();
        if (doc is null)
        {
            output.WriteLine("fbmcp-c/docs/api/operator.openapi.json not found next to fbmcp-ai (or in FBMCP_SRC): contract not checked.");
            return;
        }
        Dictionary<string, HashSet<string>> api = ReadGetOperations(doc);

        var handler = new FakeHandler(r => (HttpStatusCode.OK, Answer(r.RequestUri!.AbsolutePath)));
        var client = new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c") });
        var f = new RowFilter("w,v", "T1", "a.cab", "f.xml", "text", """{"level":"12"}""", From, To, "run1", "payment");
        var ct = CancellationToken.None;

        await client.ListWorkflowsAsync(ct);
        await client.EveryWorkflowAsync(ct);
        await client.GetWorkflowAsync("w", ct);
        await client.SummaryTotalsAsync("w", "T1", From, To, "terminal,day", ct);
        await client.CategoriesAsync("w", "symptom", "time", From, To, 2, 20, ct);
        await client.CategoryTotalsAsync("w", "symptom", From, To, 8, ct);
        await client.RowsAsync(f, 20, ct);
        await client.RowAsync(7, ct);
        await client.HistogramAsync(f, 48, "terminal", 8, ct);
        await client.SeriesAsync(f, "duration_ms", 48, ct);
        await client.AttrsAsync(f, ct);
        await client.RunsAsync("w", "agent", 20, ct);
        await client.RunAsync("run1", ct);
        await client.AgentsAsync(ct);
        await client.RulesAsync("w", ct);
        await client.RuleTotalsAsync("w", "payment", "T1", "failed", From, To, "terminal,outcome", ct);
        await client.RuleDurationsAsync("w", "payment", "T1", "completed", From, To, 48, ct);
        await client.RuleHistogramAsync("w", "payment", "T1", "failed", From, To, 48, "outcome", 8, ct);
        await client.RuleResultsAsync("w", "payment", "T1", "[]", From, To, 10, 10, ct);
        await client.OverviewAsync(To, "w", ct);
        await client.ReportAsync("w,v", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), "week", 10, ct);

        Assert.Equal(21, handler.Requests.Count);
        foreach (HttpRequestMessage request in handler.Requests)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            string path = request.RequestUri!.AbsolutePath;
            string? template = api.Keys.FirstOrDefault(t => TemplateRegex(t).IsMatch(path));
            Assert.True(template is not null, $"GET {path} is not in fbmcp-c's operator API.");
            foreach (string name in QueryNames(request.RequestUri))
            {
                Assert.True(api[template!].Contains(name), $"GET {template} has no query parameter '{name}'.");
            }
        }
    }

    private static string Answer(string path) => path switch
    {
        "/api/v1/workflows" => """{"items":[{"id":"w","latestRevision":1,"updatedAt":"2026-12-01T00:00:00Z"}],"page":1,"pageSize":500,"total":1}""",
        "/api/v1/rows" or "/api/v1/runs" or "/api/v1/categories" => """{"items":[],"page":1,"pageSize":20,"total":0}""",
        "/api/v1/rows/histogram" or "/api/v1/rules/histogram" => """{"start":"2026-12-01T00:00:00Z","bucketSeconds":60,"buckets":0,"total":0,"series":[]}""",
        "/api/v1/rows/series" => """{"start":"2026-12-01T00:00:00Z","bucketSeconds":60,"buckets":0,"total":0,"counts":[],"min":[],"max":[],"avg":[]}""",
        "/api/v1/rows/attrs" => "[]",
        "/api/v1/rules/durations" => """{"start":"2026-12-01T00:00:00Z","bucketSeconds":60,"buckets":0,"points":[]}""",
        "/api/v1/rules/results" => """{"from":null,"to":null,"total":{"key":null,"cases":0,"outcomes":{},"totalMs":0,"badMs":0},"groups":[],"groupCount":0,"items":[]}""",
        "/api/v1/overview" => """{"at":"2026-12-01T00:00:00Z","baselineDays":14,"workflows":[]}""",
        "/api/v1/reports" => "{}",
        "/api/v1/me" => """{"id":"u","name":"viewer","roles":["viewer"]}""",
        _ when path.StartsWith("/api/v1/workflows/", StringComparison.Ordinal) => """{"workflowId":"w","revision":1,"updatedAt":"2026-12-01T00:00:00Z","config":{}}""",
        _ when path.StartsWith("/api/v1/rows/", StringComparison.Ordinal) =>
            """{"id":7,"runId":"r","workflow":"w","terminal":"T","archive":"a","file":"f","line":1,"raw":"x"}""",
        _ when path.StartsWith("/api/v1/runs/", StringComparison.Ordinal) =>
            """{"run":{"runId":"r","origin":"work","agentId":"a","workflowId":"w","status":"succeeded","rowCount":0,"createdAt":"2026-12-01T00:00:00Z"}}""",
        _ => "[]",
    };

    private static IEnumerable<string> QueryNames(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')[0]);

    private static Regex TemplateRegex(string template) =>
        new("^" + Regex.Replace(Regex.Escape(template), @"\\\{[^}]+}", "[^/]+") + "$", RegexOptions.CultureInvariant);

    /// <summary>GET paths of the document, each with its query parameter names (case-insensitive, as ASP.NET Core binds them).</summary>
    private static Dictionary<string, HashSet<string>> ReadGetOperations(string file)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (JsonProperty path in doc.RootElement.GetProperty("paths").EnumerateObject())
        {
            if (!path.Value.TryGetProperty("get", out JsonElement get))
            {
                continue;
            }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (get.TryGetProperty("parameters", out JsonElement parameters))
            {
                foreach (JsonElement p in parameters.EnumerateArray())
                {
                    if (p.TryGetProperty("in", out JsonElement where) && where.GetString() == "query")
                    {
                        names.Add(p.GetProperty("name").GetString()!);
                    }
                }
            }
            result[path.Name] = names;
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
