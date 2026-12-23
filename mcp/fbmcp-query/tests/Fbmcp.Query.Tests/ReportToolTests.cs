// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using Fbmcp.Query.Api;
using Fbmcp.Query.Tools;
using ModelContextProtocol;

namespace Fbmcp.Query.Tests;

public class ReportToolTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 3, 14, 30, 0, TimeSpan.Zero));

    private static (ReportTools, FakeHandler) Create(Func<HttpRequestMessage, string> answer)
    {
        var handler = new FakeHandler(r => (HttpStatusCode.OK, answer(r)));
        var api = new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c:5080") });
        const string fleet = """{"dashboard":{"preset":"monitoring","title":"Fleet"}}""";
        PortalLinks links = Portal.With($"{Portal.Workflow("atm", fleet)},{Portal.Workflow("printers", fleet)},{Portal.Workflow("wf-rep-w", fleet)}");
        return (new ReportTools(api, links, Clock), handler);
    }

    private static Dictionary<string, string> Query(HttpRequestMessage r) =>
        r.RequestUri!.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

    /// <summary>
    /// A real answer of fbmcp-c's GET /api/v1/reports (its ReportTests' weekly report of wf-rep-w): the worst week's
    /// busiest day is 2026-11-25, and the rule pay is flagged. Taken again when the report's shape changes.
    /// </summary>
    private static readonly string WeekReport = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "report-week.json"));

    private const string Hourly = """{"start":"2026-11-25T00:00:00Z","bucketSeconds":3600,"buckets":24,"total":5,"series":[{"key":"T1","total":5,"counts":[0,5]}]}""";

    [Fact]
    public async Task A_relative_range_becomes_whole_days_and_the_report_passes_through()
    {
        (ReportTools tools, FakeHandler h) = Create(_ => """{"summary":{"issues":0},"notes":["n"]}""");

        ReportOut result = await tools.BuildReport("atm, printers", range: "last_7d", ct: CancellationToken.None);

        HttpRequestMessage request = Assert.Single(h.Requests);
        Assert.Equal("/api/v1/reports", request.RequestUri!.AbsolutePath);
        Dictionary<string, string> q = Query(request);
        // last_7d starts six days ago; it ends yesterday, since today is not over.
        Assert.Equal(("atm,printers", "2026-11-27", "2026-12-02", "10"), (q["workflow"], q["from"], q["to"], q["top"]));
        Assert.False(q.ContainsKey("compareFrom"));
        Assert.Equal(0, result.Report["summary"]!["issues"]!.GetValue<int>());
        Assert.Equal("2026-11-27T00:00:00Z", result.Range.From);
        Assert.Equal("2026-12-03T00:00:00Z", result.Range.To);
        Assert.Contains("ends yesterday", result.Note, StringComparison.Ordinal);
        Assert.Equal("http://portal:4200/w/fleet?from=2026-11-27T00%3A00%3A00Z&to=2026-12-03T00%3A00%3A00Z&wf=atm%2Cprinters", result.Links.Range);
        Assert.Null(result.SubDay);
        Assert.Null(result.Links.WorstPeriod);
    }

    [Fact]
    public async Task Days_and_a_comparison_range_go_to_fbmcp_c_as_given()
    {
        (ReportTools tools, FakeHandler h) = Create(_ => "{}");

        await tools.BuildReport("atm", from: "2026-11-01", to: "2026-11-30", compareFrom: "2026-10-01", compareTo: "2026-10-31",
            granularity: "Week", top: 5, ct: CancellationToken.None);

        Dictionary<string, string> q = Query(Assert.Single(h.Requests));
        Assert.Equal(("2026-11-01", "2026-11-30", "2026-10-01", "2026-10-31", "week", "5"),
            (q["from"], q["to"], q["compareFrom"], q["compareTo"], q["granularity"], q["top"]));
    }

    [Fact]
    public async Task Today_alone_stays_today()
    {
        (ReportTools tools, FakeHandler h) = Create(_ => "{}");
        ReportOut result = await tools.BuildReport("atm", range: "today", ct: CancellationToken.None);
        Dictionary<string, string> q = Query(Assert.Single(h.Requests));
        Assert.Equal(("2026-12-03", "2026-12-03"), (q["from"], q["to"]));
        Assert.Contains("not over yet", result.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null, null, 10)]
    [InlineData("atm", "2026-10-01", null, 10)]
    [InlineData("atm", "October", "2026-10-31", 10)]
    [InlineData("atm", null, null, 0)]
    public async Task Bad_arguments_are_refused_before_any_call(string? workflow, string? compareFrom, string? compareTo, int top)
    {
        (ReportTools tools, FakeHandler h) = Create(_ => "{}");
        await Assert.ThrowsAsync<McpException>(() =>
            tools.BuildReport(workflow, compareFrom: compareFrom, compareTo: compareTo, top: top, ct: CancellationToken.None));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task Drill_charts_the_worst_day_hour_by_hour_with_the_flagged_rules()
    {
        (ReportTools tools, FakeHandler h) = Create(r => r.RequestUri!.AbsolutePath == "/api/v1/reports" ? WeekReport : Hourly);

        ReportOut result = await tools.BuildReport("wf-rep-w", from: "2026-11-16", to: "2026-11-29", drill: true, ct: CancellationToken.None);

        Assert.Equal(["/api/v1/reports", "/api/v1/rows/histogram", "/api/v1/rules/histogram"], h.Requests.Select(r => r.RequestUri!.AbsolutePath));
        Dictionary<string, string> rows = Query(h.Requests[1]);
        Assert.Equal(("2026-11-25T00:00:00Z", "2026-11-26T00:00:00Z", "terminal", "24"), (rows["from"], rows["to"], rows["by"], rows["buckets"]));
        Dictionary<string, string> rule = Query(h.Requests[2]);
        Assert.Equal(("wf-rep-w", "pay", "outcome"), (rule["workflow"], rule["rule"], rule["by"]));

        SubDayOut sub = Assert.IsType<SubDayOut>(result.SubDay);
        Assert.Equal("2026-11-25", sub.Day);
        Assert.Equal(["matches-per-hour", "rule-outcomes-per-hour:wf-rep-w:pay"], sub.Charts.Select(c => c.Id));
        Assert.Equal("2026-11-25T01:00:00Z", sub.Charts[0].Series[0].Peak!.At);
        Assert.Contains("from=2026-11-23", result.Links.WorstPeriod, StringComparison.Ordinal);
        Assert.Contains("from=2026-11-25", result.Links.WorstDay, StringComparison.Ordinal);
    }
}
