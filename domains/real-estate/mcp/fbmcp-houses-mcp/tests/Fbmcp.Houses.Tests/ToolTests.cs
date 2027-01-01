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
        await tools.ListMaintenance(House, openOnly: true, page: 2);
        await Assert.ThrowsAsync<McpException>(() => tools.ListBookings(House, page: 0));

        Assert.Equal("/api/v1/houses?archived=true", h.Requests[0].RequestUri!.PathAndQuery);
        Assert.Equal($"/api/v1/houses/{House}/ledger?from=2026-01-01&to=2026-04-01", h.Requests[1].RequestUri!.PathAndQuery);
        Assert.Equal($"/api/v1/houses/{House}/maintenance?open=true&page=2", h.Requests[2].RequestUri!.PathAndQuery);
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
    public async Task What_guests_should_know_is_read_whole_with_who_may_be_told()
    {
        (HouseTools tools, FakeHandler h) = Create(body: """
            {"items":[{"id":"f1","houseId":"h1","text":"One space.","question":"Parking?","caveat":"No vans.","topic":null,"audience":"booked","createdAt":"x","updatedAt":"x"}],"used":26,"limit":5000}
            """);

        JsonNode result = await tools.GoodToKnow(House);

        Assert.Equal("""{"items":[{"text":"One space.","question":"Parking?","caveat":"No vans.","topic":null,"audience":"booked"}]}""", result.ToJsonString());
        Assert.Equal($"/api/v1/houses/{House}/facts", Assert.Single(h.Requests).RequestUri!.PathAndQuery);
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
        Assert.Contains(h.Requests, r => r.RequestUri!.PathAndQuery == "/api/v1/houses?archived=true");
    }

    [Fact]
    public async Task The_long_lists_of_one_house_come_in_pages_and_say_how_many_there_are()
    {
        (HouseTools tools, FakeHandler h) = WithHouse($$"""{"items":[{"id":"x1","houseId":"{{House}}"}],"total":2340}""");

        foreach (JsonNode page in new[] { await tools.ListMaintenance(House, page: 3), await tools.ListLedger(House, page: 3) })
        {
            Assert.Equal(2340, page["total"]!.GetValue<int>());
            Assert.Equal("AED", Assert.Single(page["items"]!.AsArray())!["currency"]!.GetValue<string>());
        }
        Assert.Equal(2340, (await tools.ListBookings(House, page: 3))["total"]!.GetValue<int>());
        Assert.Equal(3, h.Requests.Count(r => r.RequestUri!.Query.Contains("page=3", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task What_comes_up_is_cut_after_fifty_and_says_so()
    {
        string many = string.Join(',', Enumerable.Range(1, 312).Select(i => $$"""{"itemId":"{{i}}"}"""));
        (HouseTools tools, _) = Create(body: $$"""{"upcoming":[{{many}}]}""");
        (HouseTools few, _) = Create(body: """{"upcoming":[{"itemId":"1"}]}""");

        JsonNode summary = await tools.PortfolioSummary();

        Assert.Equal(50, summary["upcoming"]!.AsArray().Count);
        Assert.Equal("50", summary["upcoming"]![49]!["itemId"]!.GetValue<string>());
        Assert.Equal(312, summary["upcomingTotal"]!.GetValue<int>());
        Assert.Null((await few.HouseSummary(House))["upcomingTotal"]);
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
            "\"requests\":2,\"doubleBookings\":1,\"channelProblem\":true,\"urgentReviews\":1,\"reviewProblems\":[\"wifi\"],\"repliesReady\":3",
            """{"dueOn":"2026-12-01","amount":9000,"overdue":true},{"dueOn":"2027-01-01","amount":9000,"overdue":false}""",
            $$"""{"houseId":"{{House}}","title":"Paint","dueDate":"2026-12-09","overdue":true},{"houseId":"{{House}}","title":"Later","dueDate":"2027-02-01","overdue":false}""");

        JsonNode found = await tools.NeedsMe();

        Assert.Equal(8, found["count"]!.GetValue<int>());
        Assert.Equal(
            ["guests wait for an answer", "double booked", "a guest wrote about a danger", "Airbnb or Booking.com has a problem", "late rent", "overdue task", "guests keep complaining", "replies to reviews are ready to read"],
            found["needs"]!.AsArray().Select(n => n!["what"]!.GetValue<string>()));
        Assert.All(found["needs"]!.AsArray(), n => Assert.Equal("Sea view", n!["house"]!.GetValue<string>()));
        Assert.Equal("AED", found["needs"]![4]!["currency"]!.GetValue<string>());
        Assert.Equal("Paint", found["needs"]![5]!["task"]!.GetValue<string>());
        Assert.Equal("wifi", found["needs"]![6]!["about"]!.GetValue<string>());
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
    public async Task Reviews_are_read_by_subject_without_the_replies_text()
    {
        var handler = new FakeHandler(_ => (HttpStatusCode.OK, """{"items":[{"id":"r1","houseName":"Sea view","text":"Slow wifi","reply":{"state":"ready","text":"A draft"}}],"total":1}"""));
        var tools = new HouseTools(new CrudClient(new HttpClient(handler) { BaseAddress = new Uri("http://crud:5130") }));

        JsonNode found = await tools.ListReviews(House.ToString(), "hot water", good: false);

        Assert.Equal($"/api/v1/reviews?houseId={House}&topic=hot%20water&good=false&pageSize=20", handler.Requests[0].RequestUri!.PathAndQuery);
        Assert.Equal("""{"text":"Slow wifi","reply":"ready","house":"Sea view"}""", found["items"]![0]!.ToJsonString());
        await tools.ReviewsSummary();
        Assert.Equal("/api/v1/reviews/summary", handler.Requests[1].RequestUri!.PathAndQuery);
    }

    [Fact]
    public async Task A_person_is_found_without_accents_and_the_name_stays_out_of_the_address()
    {
        (HouseTools tools, FakeHandler h) = WithHouse($$"""
            [{"id":"b1","houseId":"{{House}}","name":"Zoë Müller","from":"2026-12-01","to":"2026-12-05"},
             {"id":"b2","houseId":"{{House}}","name":"Omar Said","from":"2026-11-01","to":"2026-11-05"}]
            """);

        JsonNode found = await tools.FindPerson("muller");

        Assert.Equal("Zoë Müller", Assert.Single(found["items"]!.AsArray())!["name"]!.GetValue<string>());
        Assert.Equal("Sea view", found["items"]![0]!["house"]!.GetValue<string>());
        Assert.DoesNotContain(h.Requests, r => r.RequestUri!.PathAndQuery.Contains("muller", StringComparison.OrdinalIgnoreCase));
        await Assert.ThrowsAsync<McpException>(() => tools.FindPerson("m"));
        Assert.Equal(0, (await tools.FindPerson("nobody"))["total"]!.GetValue<int>());
    }
}
