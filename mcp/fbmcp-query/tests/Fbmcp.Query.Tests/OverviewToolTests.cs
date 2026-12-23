// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using Fbmcp.Query.Api;
using Fbmcp.Query.Tools;

namespace Fbmcp.Query.Tests;

public class OverviewToolTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 3, 14, 30, 0, TimeSpan.Zero));

    private static (OverviewTools, FakeHandler) Create(Func<HttpRequestMessage, string> answer)
    {
        var handler = new FakeHandler(r => (HttpStatusCode.OK, answer(r)));
        var api = new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c:5080") });
        var links = Portal.Of();
        return (new OverviewTools(api, links, Clock), handler);
    }

    private const string Window0 = """{"count":0,"completed":0,"failures":0,"badMs":0,"timed":0,"p95":null}""";

    private const string Outage = """
        {"question":"When were terminals out of service?","caseOne":"outage","caseMany":"outages","caseIsProblem":true,
         "outcomes":{"completed":{"label":"Out of service","tone":"bad","hide":false}}}
        """;

    // printers: 4x the usual events, mostly T-031. atm: payments fail at 30% (usually 5%) and take 3x longer, and one
    // outage of 6 h where 2 h a day are usual.
    // quiet: as usual.
    private const string Live = $$$"""
        {"at":"2026-12-03T14:30:00Z","baselineDays":2,"workflows":[
          {"workflow":"quiet","description":null,"days":[{"day":"2026-12-01","matched":100},{"day":"2026-12-02","matched":100}],
           "lastTs":"2026-12-03T14:20:00Z","last24h":110,"terminals24h":[],"terminalBaseline":[],"rules":[],"thresholds":null},
          {"workflow":"printers","description":"Printer faults","days":[{"day":"2026-12-01","matched":100},{"day":"2026-12-02","matched":100}],
           "lastTs":"2026-12-03T14:25:00Z","last24h":400,
           "terminals24h":[{"terminal":"T-031","count":320},{"terminal":"T-002","count":80}],
           "terminalBaseline":[{"terminal":"T-031","count":20},{"terminal":"T-002","count":160}],"rules":[],"thresholds":null},
          {"workflow":"atm","description":null,"days":[{"day":"2026-12-01","matched":50},{"day":"2026-12-02","matched":50}],
           "lastTs":"2026-12-03T14:29:00Z","last24h":50,"terminals24h":[],"terminalBaseline":[],
           "rules":[{"rule":"payment","kind":"sequence",
             "last24h":{"count":100,"completed":70,"failures":30,"badMs":9000,"timed":100,"p95":3000},
             "baseline":{"count":200,"completed":190,"failures":10,"badMs":9000,"timed":200,"p95":1000},
             "display":{"question":"Do payments go through?","caseOne":"payment","caseMany":"payments","caseIsProblem":false,
              "outcomes":{"completed":{"label":"Paid","tone":"good","hide":false},"failed":{"label":"Refused","tone":"bad","hide":false} } } },
            {"rule":"idle","kind":"duration","last24h":{{{Window0}}},"baseline":{{{Window0}}},"display":{{{Outage}}} },
            {"rule":"down","kind":"duration","last24h":{"count":1,"completed":1,"failures":1,"badMs":21600000,"timed":1,"p95":null},
             "baseline":{"count":4,"completed":4,"failures":4,"badMs":14400000,"timed":4,"p95":null},"display":{{{Outage}}} }],
           "thresholds":{"slowRatio":4}}]}
        """;

    [Fact]
    public async Task Unusual_workflows_come_first_with_their_reasons()
    {
        (OverviewTools tools, FakeHandler h) = Create(_ => Live);

        OverviewOut result = await tools.WorkflowOverview(ct: CancellationToken.None);

        Assert.Equal("/api/v1/overview", Assert.Single(h.Requests).RequestUri!.AbsolutePath);
        Assert.False(result.CountedBackFromNewestData);
        Assert.Equal(["atm", "printers"], result.Unusual.Select(w => w.Workflow));
        Assert.Equal(["quiet"], result.AsUsual.Select(w => w.Workflow));

        WorkflowNowOut printers = result.Unusual[1];
        SignalOut events = Assert.Single(printers.Signals);
        Assert.Equal("events", events.Kind);
        Assert.Equal("T-031", events.Terminal);
        Assert.Equal(4, events.Score);
        Assert.Equal(100, printers.UsualDay);

        // The workflow's slowRatio 4 hides the 3x slower payments; the failures stay.
        Assert.Equal(
            [("payment", 6d, "Do payments go through? 30% of payments: Refused (30 of 100), usually 5%"),
             ("down", 3d, "When were terminals out of service? 1 outage, 6 h in 24 hours, usually 2 h a day")],
            result.Unusual[0].Signals.Select(s => (s.Rule!, s.Score, s.Text)));
        Assert.Equal("http://portal:4200/workspaces", result.Link);
    }

    [Fact]
    public async Task Old_data_moves_the_24_hours_to_its_end()
    {
        (OverviewTools tools, FakeHandler h) = Create(r => r.RequestUri!.Query.Contains("at=", StringComparison.Ordinal)
            ? """{"at":"2025-12-31T23:00:01Z","baselineDays":14,"workflows":[]}"""
            : """
              {"at":"2026-12-03T14:30:00Z","baselineDays":14,"workflows":[
                {"workflow":"w","days":[],"lastTs":"2025-12-31T23:00:00Z","last24h":0,"terminals24h":[],"terminalBaseline":[],"rules":[]}]}
              """);

        OverviewOut result = await tools.WorkflowOverview(ct: CancellationToken.None);

        Assert.Equal(2, h.Requests.Count);
        Assert.Equal("?at=2025-12-31T23%3A00%3A01Z", h.Requests[1].RequestUri!.Query);
        Assert.True(result.CountedBackFromNewestData);
        Assert.Equal("2025-12-31T23:00:01Z", result.At);
    }
}
