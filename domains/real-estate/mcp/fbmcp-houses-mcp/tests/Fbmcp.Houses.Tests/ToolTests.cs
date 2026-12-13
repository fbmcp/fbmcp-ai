// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;
using Fbmcp.Houses.Api;
using Fbmcp.Houses.Tools;
using ModelContextProtocol;

namespace Fbmcp.Houses.Tests;

public class ToolTests
{
    private const string House = "3f2b8c1e-5d4a-4e7b-9c2d-1a2b3c4d5e6f";

    private static (HouseTools Tools, FakeHandler Handler) Create(HttpStatusCode status = HttpStatusCode.OK, string body = "[]")
    {
        var handler = new FakeHandler(_ => (status, body));
        return (new HouseTools(new CrudClient(new HttpClient(handler) { BaseAddress = new Uri("http://crud:5130") })), handler);
    }

    [Fact]
    public async Task List_houses_passes_the_api_s_answer_on()
    {
        (HouseTools tools, FakeHandler h) = Create(body: """[{"id":"3f2b8c1e-5d4a-4e7b-9c2d-1a2b3c4d5e6f","name":"Sea view"}]""");

        JsonNode result = await tools.ListHouses();

        Assert.Equal("Sea view", result[0]!["name"]!.GetValue<string>());
        Assert.Equal("/api/v1/houses", Assert.Single(h.Requests).RequestUri!.PathAndQuery);
    }

    [Fact]
    public async Task Archived_and_days_go_into_the_query()
    {
        (HouseTools tools, FakeHandler h) = Create();

        await tools.ListHouses(archived: true);
        await tools.ListLedger(House, from: "2026-01-01", to: "2026-03-31");
        await tools.ListMaintenance(House, openOnly: true);

        Assert.Equal("/api/v1/houses?archived=true", h.Requests[0].RequestUri!.PathAndQuery);
        Assert.Equal($"/api/v1/houses/{House}/ledger?from=2026-01-01&to=2026-03-31", h.Requests[1].RequestUri!.PathAndQuery);
        Assert.Equal($"/api/v1/houses/{House}/maintenance?open=true", h.Requests[2].RequestUri!.PathAndQuery);
    }

    [Fact]
    public async Task Bad_arguments_never_reach_the_api()
    {
        (HouseTools tools, FakeHandler h) = Create();

        McpException id = await Assert.ThrowsAsync<McpException>(() => tools.GetHouse("house-1"));
        McpException day = await Assert.ThrowsAsync<McpException>(() => tools.ListBookings(House, from: "1/2/2026"));

        Assert.Contains("UUID", id.Message, StringComparison.Ordinal);
        Assert.Contains("yyyy-MM-dd", day.Message, StringComparison.Ordinal);
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task Another_user_s_house_reads_as_not_found()
    {
        (HouseTools tools, _) = Create(HttpStatusCode.NotFound, "");

        McpException e = await Assert.ThrowsAsync<McpException>(() => tools.HouseSummary(House));

        Assert.Contains("not yours", e.Message, StringComparison.Ordinal);
    }
}
