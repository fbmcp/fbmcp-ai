// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;
using Fbmcp.Query.Api;

namespace Fbmcp.Query.Tests;

/// <summary>On /mcp/{domain} every call to fbmcp-c stays inside the domain (docs/domains.md).</summary>
public class DomainScopeTests
{
    // fbmcp-c answers the workflow list with both domains, as an old fbmcp-c that ignores ?preset= would: the client
    // must still keep only the domain's own.
    private const string Workflows = """
        {"items":[
          {"id":"hotel-bookings","latestRevision":1,"description":null,"updatedAt":"2026-12-01T00:00:00Z","preset":"hotels"},
          {"id":"hotel-pnl","latestRevision":1,"description":null,"updatedAt":"2026-12-01T00:00:00Z","preset":"hotels"},
          {"id":"always-on-errors","latestRevision":1,"description":null,"updatedAt":"2026-12-01T00:00:00Z","preset":"monitoring"}
        ],"page":1,"pageSize":500,"total":3}
        """;

    private static (OperatorClient Api, FakeHandler Handler) Create(string? domain, Func<HttpRequestMessage, (HttpStatusCode, string)>? other = null)
    {
        var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath == "/api/v1/workflows"
            ? (HttpStatusCode.OK, Workflows)
            : other?.Invoke(r) ?? (HttpStatusCode.OK, "[]"));
        return (new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c:5080") }, new DomainScope(domain)), handler);
    }

    private static string? Param(HttpRequestMessage r, string name) =>
        r.RequestUri!.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Where(p => p[0] == name).Select(p => Uri.UnescapeDataString(p[1])).FirstOrDefault();

    [Fact]
    public async Task List_workflows_asks_for_the_domain_and_keeps_only_its_workflows()
    {
        (OperatorClient api, FakeHandler h) = Create("hotels");

        IReadOnlyList<WorkflowDto> list = await api.ListWorkflowsAsync(CancellationToken.None);

        Assert.Equal(["hotel-bookings", "hotel-pnl"], list.Select(w => w.Id));
        Assert.Equal("hotels", Param(Assert.Single(h.Requests), "preset"));
    }

    [Fact]
    public async Task The_all_domains_endpoint_changes_nothing()
    {
        (OperatorClient api, FakeHandler h) = Create(null);

        Assert.Equal(3, (await api.ListWorkflowsAsync(CancellationToken.None)).Count);
        Assert.Null(Param(Assert.Single(h.Requests), "preset"));

        await api.SummaryTotalsAsync("always-on-errors", null, null, null, "terminal", CancellationToken.None);
        Assert.Equal("always-on-errors", Param(h.Requests[^1], "workflow"));
    }

    [Fact]
    public async Task A_workflow_of_another_domain_is_not_found_and_never_asked_for()
    {
        (OperatorClient api, FakeHandler h) = Create("hotels");

        OperatorApiException e = await Assert.ThrowsAsync<OperatorApiException>(() =>
            api.SummaryTotalsAsync("hotel-bookings,always-on-errors", null, null, null, "terminal", CancellationToken.None));

        Assert.Equal(HttpStatusCode.NotFound, e.Status);
        Assert.Contains("'always-on-errors' is not in the hotels domain", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(h.Requests, r => r.RequestUri!.AbsolutePath == "/api/v1/summaries/totals");
    }

    [Fact]
    public async Task Every_workflow_means_every_workflow_of_the_domain()
    {
        (OperatorClient api, FakeHandler h) = Create("hotels", _ => (HttpStatusCode.OK, """{"items":[],"page":1,"pageSize":10,"total":0}"""));

        await api.RowsAsync(new RowFilter(null, null, null, null, null, null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch), 10, CancellationToken.None);

        Assert.Equal("hotel-bookings,hotel-pnl", Param(h.Requests[^1], "workflow"));
        Assert.Single(h.Requests, r => r.RequestUri!.AbsolutePath == "/api/v1/workflows");
    }

    [Fact]
    public async Task The_overview_keeps_the_domain_s_workflows()
    {
        (OperatorClient api, _) = Create("hotels", _ => (HttpStatusCode.OK, """
            {"at":"2026-12-01T00:00:00Z","baselineDays":14,"workflows":[
              {"workflow":"hotel-bookings","days":[],"last24h":1,"terminals24h":[],"terminalBaseline":[],"rules":[]},
              {"workflow":"always-on-errors","days":[],"last24h":9,"terminals24h":[],"terminalBaseline":[],"rules":[]}]}
            """));

        OverviewDto o = await api.OverviewAsync(null, null, CancellationToken.None);

        Assert.Equal(["hotel-bookings"], o.Workflows.Select(w => w.Workflow));
    }

    [Fact]
    public async Task A_query_body_naming_another_domain_is_refused()
    {
        (OperatorClient api, FakeHandler h) = Create("hotels");
        var body = new JsonObject { ["workflow"] = "hotel-bookings", ["workflows"] = new JsonArray("hotel-bookings", "always-on-errors") };

        await Assert.ThrowsAsync<OperatorApiException>(() => api.QueryAnalyticsAsync(body, CancellationToken.None));
        Assert.DoesNotContain(h.Requests, r => r.RequestUri!.AbsolutePath == "/api/v1/query");
    }

    [Fact]
    public async Task A_row_of_another_domain_is_not_found()
    {
        (OperatorClient api, _) = Create("hotels", _ => (HttpStatusCode.OK, """
            {"id":7,"runId":"r","workflow":"always-on-errors","terminal":"T1","archive":"a","file":"f","line":1,"raw":"x"}
            """));

        OperatorApiException e = await Assert.ThrowsAsync<OperatorApiException>(() => api.RowAsync(7, CancellationToken.None));
        Assert.Equal(HttpStatusCode.NotFound, e.Status);
    }

    [Fact]
    public async Task Agents_show_only_the_domain_s_workflows()
    {
        (OperatorClient api, _) = Create("hotels", _ => (HttpStatusCode.OK, """
            [{"id":"a1","online":true,"disabled":false,"workflows":["hotel-pnl","always-on-errors"]},
             {"id":"a2","online":true,"disabled":false,"workflows":["always-on-errors"]}]
            """));

        AgentDto agent = Assert.Single(await api.AgentsAsync(CancellationToken.None));

        Assert.Equal("a1", agent.Id);
        Assert.Equal(["hotel-pnl"], agent.Workflows!);
    }

    [Fact]
    public void An_unknown_domain_is_refused_rather_than_read_as_every_domain() =>
        Assert.Throws<OperatorApiException>(() => new DomainScope("Hotels").Domain);
}
