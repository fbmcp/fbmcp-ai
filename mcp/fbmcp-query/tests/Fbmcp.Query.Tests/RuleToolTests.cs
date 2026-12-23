// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using Fbmcp.Query.Api;
using Fbmcp.Query.Tools;
using ModelContextProtocol;

namespace Fbmcp.Query.Tests;

public class RuleToolTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 3, 14, 30, 0, TimeSpan.Zero));

    private static (RuleTools, FakeHandler) Create(string body)
    {
        var handler = new FakeHandler(_ => (HttpStatusCode.OK, body));
        var api = new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c:5080") });
        var links = Portal.Of("atm");
        return (new RuleTools(api, links, Clock), handler);
    }

    private static Dictionary<string, string> Query(HttpRequestMessage r) =>
        r.RequestUri!.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]), StringComparer.Ordinal);

    [Fact]
    public async Task List_rules_shows_step_modes()
    {
        (RuleTools tools, FakeHandler h) = Create("""
            [{"workflow":"atm","name":"payment","kind":"sequence","description":"A payment","within":"5m",
              "steps":[{"name":"start","mode":"required"},{"name":"error","mode":"forbidden"}],"inConfig":true,"hasResults":true,
              "display":{"question":"Do payments go through?","caseOne":"payment","caseMany":"payments","caseIsProblem":false,
                         "outcomes":{"completed":{"label":"Paid","tone":"good","hide":false},"timeout":{"label":"Late","tone":"bad","hide":true}}}}]
            """);

        RulesOut result = await tools.ListRules("atm", CancellationToken.None);

        Assert.Equal("atm", Query(Assert.Single(h.Requests))["workflow"]);
        RuleOut rule = Assert.Single(result.Rules);
        Assert.Equal(["start", "error (forbidden)"], rule.Steps);
        Assert.Equal("Do payments go through?", rule.Question);
        Assert.Equal("Paid (good)", Assert.Single(rule.Outcomes).Value);
        Assert.Null(rule.Watches);
    }

    private const string Quiet = """
        [{"workflow":"daily","name":"quiet","kind":"condition","description":null,"within":null,"steps":[],"inConfig":true,"hasResults":true,
          "condition":{"field":"occupancy","agg":"avg","by":"property_id","bucket":"day","start":{"op":"below","value":0.4,"compareTo":"fixed"},
                       "end":{"op":"above","value":0.9,"compareTo":"usual"},"minBuckets":3},
          "display":{"question":"When were we quiet?","caseOne":"quiet period","caseMany":"quiet periods","caseIsProblem":true,
                     "impact":{"label":"Room revenue","kind":"sum","lastYear":true,"unit":"EUR"},
                     "outcomes":{"completed":{"label":"Quiet","tone":"bad","hide":false},"open":{"label":"Quiet","tone":"bad","hide":false}}}}]
        """;

    private const string QuietAnswer = """
        {"from":"2017-01-01T00:00:00Z","to":"2017-02-01T00:00:00Z","groupCount":1,"trendBucket":"day","trend":[],
         "total":{"key":null,"cases":2,"outcomes":{"completed":1,"open":1},"totalMs":864000000,"badMs":864000000,"medianMs":432000000,"maxMs":"518400000",
                  "watchedMs":null,"caseBuckets":10,"watchedBuckets":31,"impact":{"count":2,"sum":900.5,"median":450,"medianPct":null,"below":0,"before":1200}},
         "groups":[{"key":"CITY","cases":2,"outcomes":{"completed":2},"totalMs":1,"badMs":1,"medianMs":1,"maxMs":1,"caseBuckets":10,"watchedBuckets":31,"impact":null}],
         "items":[{"start":"2017-01-26T00:00:00Z","end":null,"durationMs":null,"outcome":"open","group":"CITY","terminal":null,"rowId":null,
                   "impact":300,"impactFrom":500,"buckets":6,"missing":2,"worst":0.1,"values":{}}]}
        """;

    [Fact]
    public async Task Rule_results_read_everything_stored_in_the_rules_own_words()
    {
        var handler = new FakeHandler(r => (HttpStatusCode.OK, r.RequestUri!.AbsolutePath.EndsWith("/results", StringComparison.Ordinal) ? QuietAnswer : Quiet));
        var api = new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c:5080") });
        var tools = new RuleTools(api, Portal.Off, Clock);

        RuleOut rule = Assert.Single((await tools.ListRules("daily", CancellationToken.None)).Rules);
        Assert.Equal("avg occupancy per day, by property_id, below 0.4 until above 0.9 times its usual, at least 3 days", rule.Watches);

        RuleResultsOut a = await tools.RuleResults("daily", "quiet", ct: CancellationToken.None);

        Dictionary<string, string> q = Query(handler.Requests[^1]);
        Assert.False(q.ContainsKey("from") || q.ContainsKey("to"));
        Assert.Equal(("quiet", "10", "10"), (q["rule"], q["items"], q["groups"]));
        Assert.Equal(("When were we quiet?", "day", "EUR"), (a.Question, a.Bucket, a.ImpactUnit));
        Assert.Equal((2, 240, 144d), (a.Total.Cases, a.Total.TotalHours, a.Total.LongestHours));
        // Two outcomes with the same words stay apart.
        Assert.Equal(["Quiet (completed)", "Quiet (open)"], a.Total.Outcomes.Keys);
        RuleCaseOut open = Assert.Single(a.Cases);
        Assert.Equal(((string?)null, (double?)null, 2), (open.End, open.Hours, open.MissingBuckets));
        Assert.Contains("quiet periods", a.Note, StringComparison.Ordinal);

        await tools.RuleResults("daily", "quiet", range: "today", ct: CancellationToken.None);
        Assert.Equal("2026-12-03T00:00:00Z", Query(handler.Requests[^1])["from"]);
        await Assert.ThrowsAsync<McpException>(() => tools.RuleResults("daily", "other", ct: CancellationToken.None));
    }

    [Fact]
    public async Task Rule_totals_per_terminal_rank_by_instances_with_whole_milliseconds()
    {
        (RuleTools tools, FakeHandler h) = Create("""
            [{"rule":"payment","terminal":"T1","count":3,"runs":1,"durations":{"count":3,"min":100,"avg":250.4,"max":400,"p50":240,"p95":390,"p99":400}},
             {"rule":"payment","terminal":"T2","count":9,"runs":2,"durations":{"count":0,"min":null,"avg":null,"max":null,"p50":null,"p95":null,"p99":null}}]
            """);

        RuleTotalsOut result = await tools.RuleTotals("atm", "payment", by: "terminal", outcome: "Failed", ct: CancellationToken.None);

        Dictionary<string, string> q = Query(Assert.Single(h.Requests));
        Assert.Equal("/api/v1/rules/totals", h.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal("terminal", q["by"]);
        Assert.Equal("failed", q["outcome"]);
        Assert.Equal("2026-11-27T00:00:00Z", q["from"]);
        Assert.Equal(12, result.Instances);
        Assert.Equal(["T2", "T1"], result.Rows.Select(r => r.Terminal));
        Assert.Equal(250, result.Rows[1].Durations.AvgMs);
        Assert.Null(result.Rows[0].Durations.P95Ms);
        Assert.Equal("http://portal:4200/w/atm?from=2026-11-27T00%3A00%3A00Z&to=2026-12-03T14%3A30%3A00Z&wf=atm", result.Link);
    }

    [Fact]
    public async Task Rule_totals_in_total_send_no_grouping()
    {
        (RuleTools tools, FakeHandler h) = Create("[]");

        RuleTotalsOut result = await tools.RuleTotals("atm", ct: CancellationToken.None);

        Assert.False(Query(Assert.Single(h.Requests)).ContainsKey("by"));
        Assert.Equal("total", result.By);
        Assert.Contains("No rule found anything", result.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("week", null)]
    [InlineData("terminal,day,outcome", null)]
    [InlineData("total", "broken")]
    public async Task Rule_totals_refuse_bad_arguments_before_calling_fbmcp_c(string by, string? outcome)
    {
        (RuleTools tools, FakeHandler h) = Create("[]");
        await Assert.ThrowsAsync<McpException>(() => tools.RuleTotals("atm", by: by, outcome: outcome, ct: CancellationToken.None));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task Rule_durations_list_timed_buckets_and_the_slowest()
    {
        (RuleTools tools, FakeHandler h) = Create("""
            {"start":"2026-12-03T00:00:00Z","bucketSeconds":3600,"buckets":3,"points":[
              {"count":5,"min":10,"avg":20,"max":90,"p50":20,"p95":80,"p99":90},
              {"count":0,"min":null,"avg":null,"max":null,"p50":null,"p95":null,"p99":null},
              {"count":2,"min":10,"avg":200,"max":900,"p50":150,"p95":850,"p99":900}]}
            """);

        RuleDurationsOut result = await tools.RuleDurations("atm", "payment", range: "today", buckets: 24, ct: CancellationToken.None);

        Assert.Equal("24", Query(Assert.Single(h.Requests))["buckets"]);
        Assert.Equal(["2026-12-03T00:00:00Z", "2026-12-03T02:00:00Z"], result.Points.Select(p => p.Start));
        Assert.Equal("2026-12-03T02:00:00Z", result.Slowest!.Start);
        Assert.Equal(850, result.Slowest.P95Ms);
    }

    [Fact]
    public async Task Rule_outcomes_read_the_rule_histogram_split_by_outcome()
    {
        (RuleTools tools, FakeHandler h) = Create("""
            {"start":"2026-12-03T00:00:00Z","bucketSeconds":3600,"buckets":3,"total":9,"series":[
              {"key":"completed","total":6,"counts":[2,4,0]},
              {"key":"failed","total":3,"counts":[0,0,3]}]}
            """);

        RuleOutcomesOut result = await tools.RuleOutcomes("atm", "payment", range: "today", buckets: 24, ct: CancellationToken.None);

        HttpRequestMessage req = Assert.Single(h.Requests);
        Assert.Equal("/api/v1/rules/histogram", req.RequestUri!.AbsolutePath);
        Dictionary<string, string> q = Query(req);
        Assert.Equal("outcome", q["by"]);
        Assert.Equal("payment", q["rule"]);
        Assert.Equal("24", q["buckets"]);
        Assert.Equal(9, result.Total);
        Assert.Equal("2026-12-03T02:00:00Z", result.Series[1].Peak!.At);
        Assert.Equal(4, result.Series[0].Peak!.Count);
    }

    [Theory]
    [InlineData("workflow", null)]
    [InlineData("outcome", "lost")]
    public async Task Rule_outcomes_refuse_bad_arguments_before_calling_fbmcp_c(string splitBy, string? outcome)
    {
        (RuleTools tools, FakeHandler h) = Create("{}");
        await Assert.ThrowsAsync<McpException>(() => tools.RuleOutcomes("atm", "payment", splitBy: splitBy, outcome: outcome, ct: CancellationToken.None));
        Assert.Empty(h.Requests);
    }
}
