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
    public async Task Tenants_platforms_and_the_calendar_are_read()
    {
        (HouseTools tools, FakeHandler h) = Create();

        await tools.ListTenancies(House);
        await tools.PlatformStatus(House);
        await tools.HousesCalendar("2026-12-01", "2026-12-31");
        await Assert.ThrowsAsync<McpException>(() => tools.HousesCalendar("", "2026-12-31"));

        // The API leaves the last day out, so the day after is asked for.
        Assert.Equal(
            [$"/api/v1/houses/{House}/tenancies", $"/api/v1/houses/{House}/channel", "/api/v1/calendar?from=2026-12-01&to=2027-01-01"],
            h.Requests.Select(r => r.RequestUri!.PathAndQuery));
    }

    [Fact]
    public async Task A_refusal_names_the_field_that_is_wrong()
    {
        (HouseTools tools, _) = Create(HttpStatusCode.BadRequest, """{"title":"Bad","errors":{"to":["Ask for 1 to 100 days."]}}""");

        McpException e = await Assert.ThrowsAsync<McpException>(() => tools.HousesCalendar("2026-01-01", "2026-12-31"));

        Assert.Contains("1 to 100 days", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_user_s_house_reads_as_not_found()
    {
        (HouseTools tools, _) = Create(HttpStatusCode.NotFound, "");

        McpException e = await Assert.ThrowsAsync<McpException>(() => tools.HouseSummary(House));

        Assert.Contains("not yours", e.Message, StringComparison.Ordinal);
    }

    /// <summary>Tools over an API that has one house and the given answer to everything else.</summary>
    private static (HouseTools Tools, FakeHandler Handler) WithHouse(string body)
    {
        var handler = new FakeHandler(r => (HttpStatusCode.OK, r.RequestUri!.AbsolutePath == "/api/v1/houses"
            ? $$"""[{"id":"{{House}}","name":"Sea view","currency":"AED"}]""" : body));
        return (new HouseTools(new CrudClient(new HttpClient(handler) { BaseAddress = new Uri("http://crud:5130") })), handler);
    }

    [Fact]
    public async Task Without_a_house_the_tenants_of_all_come_with_their_house_and_only_the_unpaid_rents()
    {
        (HouseTools tools, FakeHandler h) = WithHouse($$"""
            [{"id":"t1","houseId":"{{House}}","tenantName":"Omar","createdAt":"2026-01-01T00:00:00Z","rents":[
              {"dueOn":"2026-10-01","amount":9000,"paidOn":"2026-10-02","overdue":false},
              {"dueOn":"2026-11-01","amount":9000,"overdue":true},
              {"dueOn":"2027-01-01","amount":9000,"paidOn":null,"overdue":false}]}]
            """);

        JsonNode row = (await tools.ListTenancies())[0]!;

        Assert.Equal("Sea view", row["house"]!.GetValue<string>());
        Assert.Equal("AED", row["currency"]!.GetValue<string>());
        Assert.Equal("2026-11-01", Assert.Single(row["lateRents"]!.AsArray())!["dueOn"]!.GetValue<string>());
        Assert.Equal("2027-01-01", row["nextRent"]!["dueOn"]!.GetValue<string>());
        Assert.Equal("October 2026", row["paidUpTo"]!.GetValue<string>());
        Assert.Null(row["rents"]);
        Assert.Null(row["createdAt"]);
        Assert.Equal(["/api/v1/tenancies", "/api/v1/houses"], h.Requests.Select(r => r.RequestUri!.PathAndQuery));
    }

    [Fact]
    public async Task The_rows_of_one_house_carry_its_currency_too_also_when_it_is_archived()
    {
        (HouseTools tools, FakeHandler h) = WithHouse($$"""
            [{"id":"t1","houseId":"{{House}}","tenantName":"Omar","rents":[
              {"dueOn":"2026-11-01","amount":9000,"paidOn":"2026-11-02","overdue":false},
              {"dueOn":"2026-12-01","amount":9000,"paidOn":"2026-12-02","overdue":false},
              {"dueOn":"2027-01-01","amount":9000,"overdue":false}]}]
            """);

        JsonNode tenancy = (await tools.ListTenancies(House))[0]!;

        Assert.Equal("AED", tenancy["currency"]!.GetValue<string>());
        Assert.Empty(tenancy["lateRents"]!.AsArray());
        Assert.Equal("December 2026", tenancy["paidUpTo"]!.GetValue<string>());
        Assert.Equal("2027-01-01", tenancy["nextRent"]!["dueOn"]!.GetValue<string>());
        Assert.Equal(3, tenancy["rents"]!.AsArray().Count);
        Assert.Equal("AED", (await tools.ListMaintenance(House))[0]!["currency"]!.GetValue<string>());
        Assert.Equal("AED", (await tools.ListLedger(House))[0]!["currency"]!.GetValue<string>());
        Assert.Contains(h.Requests, r => r.RequestUri!.PathAndQuery == "/api/v1/houses?archived=true");
    }

    /// <summary>Tools over an API with these answers for the three calls of <c>needs_me</c>.</summary>
    private static HouseTools ForNeeds(string house, string rents, string tasks)
    {
        var handler = new FakeHandler(r => (HttpStatusCode.OK, r.RequestUri!.AbsolutePath switch
        {
            "/api/v1/summary" => $$"""{"asOf":"2026-12-25","houses":[{"id":"{{House}}","name":"Sea view","currency":"AED",{{house}}}]}""",
            "/api/v1/tenancies" => $$"""[{"houseId":"{{House}}","tenantName":"Omar","rents":[{{rents}}]}]""",
            _ => $"[{tasks}]",
        }));
        return new HouseTools(new CrudClient(new HttpClient(handler) { BaseAddress = new Uri("http://crud:5130") }));
    }

    [Fact]
    public async Task What_needs_the_user_is_one_counted_list_with_the_most_pressing_first()
    {
        HouseTools tools = ForNeeds(
            "\"requests\":2,\"doubleBookings\":1,\"channelProblem\":true",
            """{"dueOn":"2026-12-01","amount":9000,"overdue":true},{"dueOn":"2027-01-01","amount":9000,"overdue":false}""",
            $$"""{"houseId":"{{House}}","title":"Paint","dueDate":"2026-12-09","overdue":true},{"houseId":"{{House}}","title":"Later","dueDate":"2027-02-01","overdue":false}""");

        JsonNode found = await tools.NeedsMe();

        Assert.Equal(5, found["count"]!.GetValue<int>());
        Assert.Equal(
            ["guests wait for an answer", "double booked", "Airbnb or Booking.com has a problem", "late rent", "overdue task"],
            found["needs"]!.AsArray().Select(n => n!["what"]!.GetValue<string>()));
        Assert.All(found["needs"]!.AsArray(), n => Assert.Equal("Sea view", n!["house"]!.GetValue<string>()));
        Assert.Equal("AED", found["needs"]![3]!["currency"]!.GetValue<string>());
        Assert.Equal("Paint", found["needs"]![4]!["task"]!.GetValue<string>());
        Assert.Equal(1, found["counts"]!["overdue task"]!.GetValue<int>());
    }

    [Fact]
    public async Task Nothing_needs_the_user_when_all_is_in_order()
    {
        JsonNode found = await ForNeeds("\"requests\":0,\"doubleBookings\":0,\"channelProblem\":false", "", "").NeedsMe();

        Assert.Equal(0, found["count"]!.GetValue<int>());
        Assert.Empty(found["needs"]!.AsArray());
    }

    [Fact]
    public async Task Tasks_entries_and_money_are_read_for_all_houses()
    {
        (HouseTools tools, FakeHandler h) = Create();

        await tools.ListMaintenance();
        await tools.ListLedger(from: "2026-11-01", to: "2026-11-30");
        await tools.HousesMoney("2026-11-01", "2026-11-30");
        await Assert.ThrowsAsync<McpException>(() => tools.ListLedger(from: "2026-11-01"));

        // The last day is included, so the API, which leaves it out, is asked for the day after.
        Assert.Equal(
            ["/api/v1/maintenance", "/api/v1/ledger?from=2026-11-01&to=2026-12-01", "/api/v1/money?from=2026-11-01&to=2026-12-01"],
            h.Requests.Select(r => r.RequestUri!.PathAndQuery));
    }

    [Fact]
    public async Task A_person_is_found_without_accents_and_the_name_stays_out_of_the_address()
    {
        (HouseTools tools, FakeHandler h) = WithHouse($$"""
            [{"id":"b1","houseId":"{{House}}","name":"Zoë Müller","from":"2026-12-01","to":"2026-12-05"},
             {"id":"b2","houseId":"{{House}}","name":"Omar Said","from":"2026-11-01","to":"2026-11-05"}]
            """);

        JsonNode found = await tools.FindPerson("muller");

        Assert.Equal("Zoë Müller", Assert.Single(found.AsArray())!["name"]!.GetValue<string>());
        Assert.Equal("Sea view", found[0]!["house"]!.GetValue<string>());
        Assert.DoesNotContain(h.Requests, r => r.RequestUri!.PathAndQuery.Contains("muller", StringComparison.OrdinalIgnoreCase));
        await Assert.ThrowsAsync<McpException>(() => tools.FindPerson("m"));
        Assert.Empty((await tools.FindPerson("nobody")).AsArray());
    }
}
