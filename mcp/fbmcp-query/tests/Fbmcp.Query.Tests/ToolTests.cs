// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using Fbmcp.Auth;
using Fbmcp.Query.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Fbmcp.Query.Tools;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace Fbmcp.Query.Tests;

public class ToolTests
{
    // Wednesday 3 December 2026, 14:30 UTC: last_7d starts 2026-11-27T00:00:00Z.
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 3, 14, 30, 0, TimeSpan.Zero));

    private static (OperatorClient, PortalLinks, FakeHandler) Create(Func<string, (HttpStatusCode, string)> answer)
    {
        var handler = new FakeHandler(r => answer(r.RequestUri!.AbsolutePath));
        var api = new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c:5080") });
        var links = Portal.Of("always-on-errors", "w", "atm");
        return (api, links, handler);
    }

    private sealed class TestAuth() : AuthApiClient(new HttpClient(), new MemoryCache(new MemoryCacheOptions()), Options.Create(new AuthOptions()))
    {
        public override Task<AuthUser> MeAsync(string token, CancellationToken ct) =>
            Task.FromResult(new AuthUser("user-alice", "alice", ["viewer"]));
    }

    private static Dictionary<string, string> Query(HttpRequestMessage r) =>
        r.RequestUri!.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]), StringComparer.Ordinal);

    [Fact]
    public async Task Count_matches_asks_for_totals_per_terminal_over_the_last_7_days()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, """
            [{"terminal":"T1","day":null,"matched":3,"runs":1},
             {"terminal":"T2","day":null,"matched":40,"runs":2},
             {"terminal":"T3","day":null,"matched":0,"runs":1}]
            """));
        var tools = new SummaryTools(api, links, Clock);

        CountOut result = await tools.CountMatches("always-on-errors", range: "last_week", ct: CancellationToken.None);

        HttpRequestMessage req = Assert.Single(h.Requests);
        Assert.Equal("/api/v1/summaries/totals", req.RequestUri!.AbsolutePath);
        Dictionary<string, string> q = Query(req);
        Assert.Equal("always-on-errors", q["workflow"]);
        Assert.Equal("terminal", q["by"]);
        Assert.Equal("2026-11-27T00:00:00Z", q["from"]);
        Assert.Equal("2026-12-03T14:30:00Z", q["to"]);

        Assert.Equal(43, result.TotalMatched);
        Assert.Equal(["T2", "T1", "T3"], result.Rows.Select(r => r.Terminal));
        Assert.Equal("2026-11-27T00:00:00Z", result.Range.From);
        Assert.Equal("http://portal:4200/w/always-on-errors?from=2026-11-27T00%3A00%3A00Z&to=2026-12-03T14%3A30%3A00Z&wf=always-on-errors", result.Link);
    }

    [Fact]
    public async Task Count_matches_by_day_is_in_day_order_and_respects_the_limit()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, """
            [{"terminal":null,"day":"2026-12-02","matched":5,"runs":1},
             {"terminal":null,"day":"2026-11-30","matched":9,"runs":1},
             {"terminal":null,"day":"2026-12-01","matched":1,"runs":1}]
            """));
        var tools = new SummaryTools(api, links, Clock);

        CountOut result = await tools.CountMatches("w", by: "day", limit: 2, ct: CancellationToken.None);

        Assert.Equal("day", Query(h.Requests[0])["by"]);
        Assert.Equal(["2026-11-30", "2026-12-01"], result.Rows.Select(r => r.Day));
        Assert.Equal(3, result.Groups);
        Assert.Equal(15, result.TotalMatched);
        Assert.Contains("Showing 2 of 3", result.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_count_names_the_period_the_stored_data_covers()
    {
        // The ranged call finds nothing; the all-time call per day finds the stored period.
        var links = Portal.Off;
        var handler = new FakeHandler(r => r.RequestUri!.Query.Contains("from=", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, "[]")
            : (HttpStatusCode.OK, """
                [{"terminal":null,"day":"2025-05-15","matched":7,"runs":1},{"terminal":null,"day":"2025-04-29","matched":3,"runs":1}]
                """));
        var tools = new SummaryTools(new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c") }), links, Clock);

        CountOut result = await tools.CountMatches("always-on-errors", ct: CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("day", Query(handler.Requests[1])["by"]);
        Assert.False(Query(handler.Requests[1]).ContainsKey("from"));
        Assert.Equal(new DataPeriodOut("2025-04-29", "2025-05-15", 10), result.StoredData);
        Assert.Contains("2025-04-29 to 2025-05-15", result.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Empty_category_answers_name_the_period_the_stored_data_covers()
    {
        // Categories find nothing in the range; the all-time summaries per day give the stored period.
        var links = Portal.Off;
        var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath == "/api/v1/categories"
            ? (HttpStatusCode.OK, """{"items":[],"page":1,"pageSize":20,"total":0}""")
            : r.RequestUri!.AbsolutePath == "/api/v1/categories/totals"
            ? (HttpStatusCode.OK, "[]")
            : (HttpStatusCode.OK, """
                [{"terminal":null,"day":"2025-05-15","matched":7,"runs":1},{"terminal":null,"day":"2025-04-29","matched":3,"runs":1}]
                """));
        var tools = new SummaryTools(new OperatorClient(new HttpClient(handler) { BaseAddress = new Uri("http://fbmcp-c") }), links, Clock);

        TopCategoriesOut top = await tools.TopCategories("always-on-other-exceptions", range: "last_7d", ct: CancellationToken.None);
        CategoryTrendOut trend = await tools.CategoryTrend("always-on-other-exceptions", range: "last_30d", ct: CancellationToken.None);

        var period = new DataPeriodOut("2025-04-29", "2025-05-15", 10);
        Assert.Equal(period, top.StoredData);
        Assert.Equal(period, trend.StoredData);
        Assert.Contains("covers 2025-04-29 to 2025-05-15", top.Note, StringComparison.Ordinal);
        Assert.Contains("from=2025-04-29T00:00:00Z", trend.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_made_up_workflow_id_is_an_error_that_names_the_real_ones()
    {
        (OperatorClient api, PortalLinks links, _) = Create(path => path == "/api/v1/workflows"
            ? (HttpStatusCode.OK, """
                {"items":[{"id":"always-on-ueh-exceptions","latestRevision":1,"updatedAt":"2026-11-19T00:00:00Z"},
                          {"id":"always-on-other-exceptions","latestRevision":1,"updatedAt":"2026-11-19T00:00:00Z"}],
                 "page":1,"pageSize":500,"total":2}
                """)
            : path == "/api/v1/categories" ? (HttpStatusCode.OK, """{"items":[],"page":1,"pageSize":20,"total":0}""")
            : (HttpStatusCode.OK, "[]"));
        var tools = new SummaryTools(api, links, Clock);

        McpException e = await Assert.ThrowsAsync<McpException>(() => tools.TopCategories("always-on-exceptions", ct: CancellationToken.None));

        Assert.Contains("There is no workflow 'always-on-exceptions'. Use one of: always-on-other-exceptions, always-on-ueh-exceptions.", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Count_matches_rejects_a_bad_grouping_before_calling_fbmcp_c()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, "[]"));
        var tools = new SummaryTools(api, links, Clock);

        McpException e = await Assert.ThrowsAsync<McpException>(() => tools.CountMatches("w", by: "week", ct: CancellationToken.None));

        Assert.Contains("'by' must be", e.Message, StringComparison.Ordinal);
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task A_missing_permission_becomes_a_readable_tool_error()
    {
        (OperatorClient api, PortalLinks links, _) = Create(_ => (HttpStatusCode.Forbidden, ""));
        var tools = new SummaryTools(api, links, Clock);

        McpException e = await Assert.ThrowsAsync<McpException>(() => tools.CountMatches("w", ct: CancellationToken.None));

        Assert.Contains("lacks the permission", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_validation_problem_from_fbmcp_c_is_passed_on()
    {
        (OperatorClient api, PortalLinks links, _) = Create(_ => (HttpStatusCode.BadRequest,
            """{"title":"One or more validation errors occurred.","errors":{"maxSeries":["1-20"]}}"""));
        var tools = new SummaryTools(api, links, Clock);

        McpException e = await Assert.ThrowsAsync<McpException>(() => tools.CategoryTrend("w", ct: CancellationToken.None));

        Assert.Contains("maxSeries: 1-20", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_workflows_adds_category_names_from_each_config()
    {
        (OperatorClient api, PortalLinks links, _) = Create(path => path switch
        {
            "/api/v1/workflows" => (HttpStatusCode.OK, """
                {"items":[{"id":"b-warnings","latestRevision":2,"description":"All warnings","updatedAt":"2026-12-01T00:00:00Z"},
                          {"id":"a-errors","latestRevision":5,"description":"All errors","updatedAt":"2026-12-02T00:00:00Z","thresholds":{"eventsRatio":3}}],
                 "page":1,"pageSize":500,"total":2}
                """),
            "/api/v1/workflows/a-errors" => (HttpStatusCode.OK, """
                {"workflowId":"a-errors","revision":5,"updatedAt":"2026-12-02T00:00:00Z",
                 "config":{"summary":{"groupBy":["terminal","day"]},"categories":{"entries":[{"name":"symptom"},{"name":"module"}]}}}
                """),
            _ => (HttpStatusCode.OK, """{"workflowId":"b-warnings","revision":2,"updatedAt":"2026-12-01T00:00:00Z","config":{}}"""),
        });
        var tools = new SummaryTools(api, links, Clock);

        WorkflowsOut result = await tools.ListWorkflows(CancellationToken.None);

        Assert.Equal(["a-errors", "b-warnings"], result.Workflows.Select(w => w.Id));
        Assert.Equal(["symptom", "module"], result.Workflows[0].Categories);
        Assert.Equal(["terminal", "day"], result.Workflows[0].SummaryGroupBy);
        Assert.Empty(result.Workflows[1].Categories);
        Assert.Equal(3, (int)result.Workflows[0].Thresholds!["eventsRatio"]!);
        Assert.Null(result.Workflows[1].Thresholds);
    }

    [Fact]
    public async Task Count_matches_over_a_set_of_workflows_can_group_per_workflow()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, """
            [{"workflow":"a","matched":3,"runs":1},{"workflow":"b","matched":9,"runs":2}]
            """));
        var tools = new SummaryTools(api, links, Clock);

        CountOut result = await tools.CountMatches(" a , b,a ", by: "workflow", ct: CancellationToken.None);

        Dictionary<string, string> q = Query(Assert.Single(h.Requests));
        Assert.Equal("a,b", q["workflow"]);
        Assert.Equal("workflow", q["by"]);
        Assert.Equal(["b", "a"], result.Rows.Select(r => r.Workflow));
        Assert.Equal(12, result.TotalMatched);
        // Two workflows of two workspaces: no one dashboard shows both.
        Assert.Equal("http://portal:4200/workspaces", result.Link);
    }

    [Fact]
    public async Task Row_tools_read_a_rules_flows_and_link_to_the_dashboard()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, """{"items":[],"page":1,"pageSize":20,"total":0}"""));
        var tools = new RowTools(api, links, Clock);

        RowsOut result = await tools.SearchRows("atm", attrs: """{"outcome":"failed"}""", rule: "payment", ct: CancellationToken.None);

        Dictionary<string, string> q = Query(Assert.Single(h.Requests));
        Assert.Equal("payment", q["rule"]);
        Assert.Equal("""{"outcome":"failed"}""", q["attrs"]);
        // A case's outcome is no filter of the rows.
        Assert.EndsWith("Z&wf=atm", result.Link, StringComparison.Ordinal);
        Assert.StartsWith("http://portal:4200/w/atm?from=", result.Link, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a,b")]
    public async Task A_rule_filter_needs_exactly_one_workflow(string? workflow)
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, "{}"));
        var tools = new RowTools(api, links, Clock);

        await Assert.ThrowsAsync<McpException>(() => tools.MatchTimeline(workflow, rule: "payment", ct: CancellationToken.None));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task Top_categories_pages_and_searches_every_value()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, """
            {"items":[{"name":"student","value":"STU-0003","matched":4,"runs":1,"firstTs":null,"lastTs":null}],
             "page":3,"pageSize":1,"total":686}
            """));
        var tools = new SummaryTools(api, links, Clock);

        TopCategoriesOut result = await tools.TopCategories("w", "student", max: 1, page: 3, search: "stu", ct: CancellationToken.None);

        Dictionary<string, string> q = Query(h.Requests[0]);
        Assert.Equal(("3", "1", "stu"), (q["page"], q["pageSize"], q["search"]));
        Assert.Equal(686, result.TotalValues);
        Assert.Contains("Values 3-3 of 686; ask page=4", result.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Measures_as_of_asks_for_a_time_and_days()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, """
            {"asOf":"2026-11-01T00:00:00Z","items":[{"day":"2026-12-24","value":"","n":41,"sum":0,"mean":null}]}
            """));
        var tools = new SummaryTools(api, links, Clock);

        MeasuresAsOfOut result = await tools.MeasuresAsOf("hotel-bookings", "2026-11-01T00:00:00Z", "2026-12-24", "2026-12-26", ct: CancellationToken.None);

        Dictionary<string, string> q = Query(h.Requests[0]);
        Assert.Equal(("hotel-bookings", "2026-12-24", "2026-12-26", ""), (q["workflow"], q["from"], q["to"], q.GetValueOrDefault("measure", "")));
        Assert.StartsWith("2026-11-01T00:00:00", q["asOf"], StringComparison.Ordinal);
        Assert.Equal(41, Assert.Single(result.Items).N);
        await Assert.ThrowsAsync<McpException>(() => tools.MeasuresAsOf("hotel-bookings", "soon", "2026-12-24", "2026-12-26", ct: CancellationToken.None));
    }

    [Fact]
    public async Task Measure_stats_asks_for_one_dimension_and_every_row_without_a_range()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, """
            {"items":[{"value":"Math","n":4,"invalid":1,"sum":28,"mean":7,"min":4,"max":10,"p50":6,"p90":10,"runs":1}],
             "page":1,"pageSize":20,"total":3}
            """));
        var tools = new SummaryTools(api, links, Clock);

        MeasureStatsOut result = await tools.MeasureStats("school-grades", "grade", "subject", sort: "mean", ct: CancellationToken.None);

        Dictionary<string, string> q = Query(h.Requests[0]);
        Assert.Equal(("school-grades", "subject", "grade", "mean", "true"), (q["workflow"], q["dimension"], q["measure"], q["sort"], q["desc"]));
        Assert.False(q.ContainsKey("from"));
        Assert.Null(result.Range);
        Assert.Equal((7.0, 6.0, 1L), (result.Values[0].Mean!.Value, result.Values[0].Median!.Value, result.Values[0].Invalid));
        Assert.Contains("Every row counts", result.Note, StringComparison.Ordinal);

        await tools.MeasureStats("school-grades", range: "last_7d", ct: CancellationToken.None);
        Dictionary<string, string> days = Query(h.Requests[1]);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", days["from"]);
        Assert.Equal("", days.GetValueOrDefault("measure", ""));
        await Assert.ThrowsAsync<McpException>(() => tools.MeasureStats("a,b", ct: CancellationToken.None));
    }

    [Fact]
    public async Task Compare_subjects_posts_the_columns_and_returns_the_groups()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, """
            {"subjectField":"student_id","columns":[{"name":"grade","workflow":"school-grades","kind":"mean","field":"grade"},
              {"name":"school","workflow":"school-students","kind":"dimension","field":"school"}],
             "items":[{"subject":"STU-0001","values":{"grade":6.5,"school":"GP"}}],"page":1,"pageSize":10,"total":1,"matched":1,
             "workflows":[{"workflow":"school-grades","subjects":686,"missing":0}],
             "groups":[{"value":"GP","subjects":452,"stats":{"grade":{"n":452,"mean":11.1,"median":11.4,"min":2,"max":18}}}],
             "overall":{"value":null,"subjects":686,"stats":{"grade":{"n":686,"mean":11.3,"median":11.5,"min":2,"max":18}}}}
            """));
        var tools = new SummaryTools(api, links, Clock);
        const string columns = """[{"name":"grade","workflow":"school-grades","kind":"mean","field":"grade"},{"name":"school","workflow":"school-students","kind":"dimension","field":"school"}]""";

        CompareOut result = await tools.CompareSubjects(columns, groupBy: "school", subject: "STU-0001", ct: CancellationToken.None);

        Assert.Equal(HttpMethod.Post, h.Requests[0].Method);
        Assert.Equal("/api/v1/measures/join", h.Requests[0].RequestUri!.AbsolutePath);
        System.Text.Json.Nodes.JsonObject sent = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(h.Bodies[0])!;
        Assert.Equal(("school", "STU-0001", 10), (sent["groupBy"]!.GetValue<string>(), sent["subject"]!.GetValue<string>(), sent["pageSize"]!.GetValue<int>()));
        Assert.Equal(2, sent["columns"]!.AsArray().Count);
        Assert.False(sent["desc"]!.GetValue<bool>());
        Assert.False(sent.ContainsKey("from"));
        Assert.Equal(6.5, result.Items[0].Values["grade"]!.GetValue<double>());
        Assert.Equal(11.1, result.Groups![0].Stats["grade"]!.Mean);
        Assert.Equal(686, result.Overall!.Subjects);
        Assert.Null(result.Range);

        await Assert.ThrowsAsync<McpException>(() => tools.CompareSubjects("not json", ct: CancellationToken.None));
        await Assert.ThrowsAsync<McpException>(() => tools.CompareSubjects("[]", ct: CancellationToken.None));
    }

    [Fact]
    public async Task Category_trend_turns_rows_into_one_series_per_value()
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, """
            [{"day":"2026-12-01","name":"symptom","value":"Timeout","matched":4,"runs":1},
             {"day":"2026-12-02","name":"symptom","value":"Timeout","matched":6,"runs":1},
             {"day":"2026-12-02","name":"symptom","value":"Jam","matched":2,"runs":1}]
            """));
        var tools = new SummaryTools(api, links, Clock);

        CategoryTrendOut result = await tools.CategoryTrend("w", "symptom", ct: CancellationToken.None);

        Assert.Equal("day", Query(h.Requests[0])["by"]);
        Assert.Equal(["2026-12-01", "2026-12-02"], result.Days);
        TrendSeriesOut timeout = result.Series[0];
        Assert.Equal("Timeout", timeout.Value);
        Assert.Equal(10, timeout.Total);
        Assert.Equal(6, timeout.PerDay["2026-12-02"]);
        Assert.Equal("Jam", result.Series[1].Value);
        Assert.DoesNotContain(result.Series, s => s.Value == "other");
    }

    [Fact]
    public async Task Search_rows_shortens_long_lines_and_attributes()
    {
        string longText = new('x', 1000);
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, $$$"""
            {"items":[{"id":7,"runId":"r1","workflow":"w","terminal":"T1","archive":"a.cab","innerArchive":"","file":"GenTrace.xml",
              "line":12,"raw":"{{{longText}}}","ts":"2026-12-02T10:00:00Z","attrs":{"level":"12","detail":"{{{longText}}}"}}],
             "page":1,"pageSize":5,"total":1}
            """));
        var tools = new RowTools(api, links, Clock);

        RowsOut result = await tools.SearchRows(workflow: "w", attrs: """{"level":"12"}""", limit: 5, ct: CancellationToken.None);

        Dictionary<string, string> q = Query(h.Requests[0]);
        Assert.Equal("5", q["pageSize"]);
        Assert.Equal("""{"level":"12"}""", q["attrs"]);
        RowOut row = Assert.Single(result.Rows);
        Assert.True(row.Raw.Length < 500);
        Assert.Contains("more characters", row.Raw, StringComparison.Ordinal);
        Assert.True(row.Attrs!["detail"]!.GetValue<string>().Length < 500);
        Assert.Equal("12", row.Attrs!["level"]!.GetValue<string>());
        Assert.EndsWith("&wf=w&look=w&m=-&flt=" + Uri.EscapeDataString("""[{"field":"level","op":"eq","value":"12"}]"""), result.Link, StringComparison.Ordinal);

        RowsOut every = await tools.SearchRows(workflow: "w", anyTime: true, ct: CancellationToken.None);
        Assert.Equal("http://portal:4200/w/w?range=all&wf=w&look=w&m=-", every.Link);
    }

    [Theory]
    [InlineData("level=12")]
    [InlineData("[\"a\"]")]
    [InlineData("{\"level\":12}")]
    public async Task Search_rows_checks_attrs_before_calling_fbmcp_c(string attrs)
    {
        (OperatorClient api, PortalLinks links, FakeHandler h) = Create(_ => (HttpStatusCode.OK, "{}"));
        var tools = new RowTools(api, links, Clock);

        await Assert.ThrowsAsync<McpException>(() => tools.SearchRows(attrs: attrs, ct: CancellationToken.None));

        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task Match_timeline_reports_each_series_peak()
    {
        (OperatorClient api, PortalLinks links, _) = Create(_ => (HttpStatusCode.OK, """
            {"start":"2026-12-03T00:00:00Z","bucketSeconds":3600,"buckets":4,"total":9,
             "series":[{"key":"T1","total":9,"counts":[1,0,7,1]}]}
            """));
        var tools = new RowTools(api, links, Clock);

        TimelineOut result = await tools.MatchTimeline("w", terminal: "T1", range: "today", splitBy: "terminal", ct: CancellationToken.None);

        Assert.Equal(new PeakOut("2026-12-03T02:00:00Z", 7), result.Series[0].Peak);
        Assert.Contains("&wf=w&entity=T1&look=w&m=-&dim=%40time&dim2=%40source&flt=", result.Link, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_run_leaves_out_a_huge_result()
    {
        string big = string.Join(",", Enumerable.Repeat("""{"group":{"terminal":"T"},"matched":1}""", 2000));
        (OperatorClient api, PortalLinks links, _) = Create(_ => (HttpStatusCode.OK, $$$"""
            {"run":{"runId":"r1","origin":"work","workId":"w1","agentId":"a","workflowId":"w","status":"succeeded","rowCount":1,
                    "createdAt":"2026-12-02T00:00:00Z"},
             "result":{"summary":[{{{big}}}]}}
            """));
        var tools = new SystemTools(api, links, new TestAuth(), new HttpContextAccessor());

        RunDetailOut result = await tools.GetRun("r1", CancellationToken.None);

        Assert.Null(result.Result);
        Assert.NotNull(result.Note);
        Assert.Equal("http://portal:4200/runs/w1", result.Run.Link);
    }
}
