// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using Fbmcp.Query.Api;
using Fbmcp.Query.Tools;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace Fbmcp.Query.Tests;

public class RuleToolTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 3, 14, 30, 0, TimeSpan.Zero));

    private static (RuleTools, FakeHandler) Create(string body)
    {
        var handler = new FakeHandler(_ => (HttpStatusCode.OK, body));
        var api = new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c:5080") });
        var links = new PortalLinks(Options.Create(new McpOptions { PortalUrl = new Uri("http://portal:4200") }));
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
              "steps":[{"name":"start","mode":"required"},{"name":"error","mode":"forbidden"}],"inConfig":true,"hasResults":true}]
            """);

        RulesOut result = await tools.ListRules("atm", CancellationToken.None);

        Assert.Equal("atm", Query(Assert.Single(h.Requests))["workflow"]);
        RuleOut rule = Assert.Single(result.Rules);
        Assert.Equal(["start", "error (forbidden)"], rule.Steps);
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
        Assert.StartsWith("http://portal:4200/explore?wf=atm&", result.Link, StringComparison.Ordinal);
        Assert.Contains("view=flows&rule=atm%3Apayment&outcome=failed", result.Link, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rule_totals_in_total_send_no_grouping()
    {
        (RuleTools tools, FakeHandler h) = Create("[]");

        RuleTotalsOut result = await tools.RuleTotals("atm", ct: CancellationToken.None);

        Assert.False(Query(Assert.Single(h.Requests)).ContainsKey("by"));
        Assert.Equal("total", result.By);
        Assert.Contains("No rule instances", result.Note, StringComparison.Ordinal);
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
