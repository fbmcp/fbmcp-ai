// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fbmcp.Houses.Api;
using Xunit.Abstractions;

namespace Fbmcp.Houses.Tests;

/// <summary>
/// Every call <see cref="CrudClient"/> makes must exist in fbmcp-crud's real-estate API document
/// (fbmcp-crud/real-estate/docs/api/real-estate.openapi.json, a sibling repository): path, GET and query parameters.
/// </summary>
public class CrudContractTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Every_call_matches_fbmcp_crud_s_api()
    {
        string? doc = FindOpenApi();
        if (doc is null)
        {
            output.WriteLine("fbmcp-crud/real-estate/docs/api/real-estate.openapi.json not found next to fbmcp-ai (or in FBMCP_SRC): contract not checked.");
            return;
        }
        Dictionary<string, HashSet<string>> api = ReadGetOperations(doc);
        var handler = new FakeHandler(_ => (HttpStatusCode.OK, "{}"));
        var client = new CrudClient(new HttpClient(handler) { BaseAddress = new Uri("http://crud") });
        Guid id = Guid.NewGuid();
        var day = new DateOnly(2026, 1, 1);
        CancellationToken ct = CancellationToken.None;

        await client.HousesAsync(true, ct);
        await client.HouseAsync(id, ct);
        await client.HouseSummaryAsync(id, ct);
        await client.PortfolioSummaryAsync("AED", ct);
        await client.BookingsAsync(id, day, day, 2, ct);
        await client.TenanciesAsync(id, ct);
        await client.PlatformsAsync(id, ct);
        await client.CalendarAsync(day, day, ct);
        await client.MaintenanceAsync(id, true, 2, ct);
        await client.LedgerAsync(id, day, day, 2, ct);
        await client.AllTenanciesAsync(ct);
        await client.AllMaintenanceAsync(ct);
        await client.AllLedgerAsync(day, day, ct);
        await client.MoneyAsync(day, day, ct);
        await client.PeopleAsync(ct);
        await client.ReviewsAsync(id, "wifi", false, true, true, 2, ct);
        await client.ReviewSummaryAsync(id, ct);
        await client.FactsAsync(id, ct);

        Assert.Equal(18, handler.Requests.Count);
        foreach (HttpRequestMessage request in handler.Requests)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            string path = request.RequestUri!.AbsolutePath;
            string? template = api.Keys.FirstOrDefault(t => TemplateRegex(t).IsMatch(path));
            Assert.True(template is not null, $"GET {path} is not in fbmcp-crud's real-estate API.");
            foreach (string name in request.RequestUri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')[0]))
            {
                Assert.True(api[template!].Contains(name), $"GET {template} has no query parameter '{name}'.");
            }
        }
    }

    private static Regex TemplateRegex(string template) =>
        new("^" + Regex.Replace(Regex.Escape(template), @"\\\{[^}]+}", "[^/]+") + "$", RegexOptions.CultureInvariant);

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
        const string relative = "fbmcp-crud/real-estate/docs/api/real-estate.openapi.json";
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
