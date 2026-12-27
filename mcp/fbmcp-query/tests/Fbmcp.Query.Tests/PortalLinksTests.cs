// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using Fbmcp.Query.Api;
using Fbmcp.Query.Tools;
using static Fbmcp.Query.Tests.Portal;

namespace Fbmcp.Query.Tests;

/// <summary>Links open daph's workspaces as its workspace-resolver.ts, drill-context.ts and look.ts read them.</summary>
public class PortalLinksTests
{
    private static readonly TimeRange Day = new(
        new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero), "a day");

    private const string Dates = "from=2026-12-01T00%3A00%3A00Z&to=2026-12-02T00%3A00%3A00Z";
    private static CancellationToken Ct => CancellationToken.None;

    private static string Titled(string id, string title, string preset = "monitoring", string more = "") =>
        Workflow(id, $$$"""{"dashboard":{"preset":"{{{preset}}}","title":"{{{title}}}"{{{more}}}}}""", preset);

    private const string Rules = ",\"role\":\"rules\"";

    [Theory]
    [InlineData("ATM Fleet", "atm-fleet")]
    [InlineData("  --Hotels & Spa (EU)  ", "hotels-spa-eu")]
    [InlineData("Café_1", "caf-1")]
    [InlineData("Σχολεία", "workspace")]
    public void Slugs_are_daphs(string title, string slug) => Assert.Equal(slug, PortalWorkspaces.Slug(title));

    [Fact]
    public async Task Workflows_with_one_title_share_a_dashboard()
    {
        PortalLinks links = With($"{Titled("a", "ATM Fleet")},{Titled("b", " ATM Fleet ")},{Workflow("c")}");

        Assert.Equal($"http://portal:4200/w/atm-fleet?{Dates}&wf=b%2Ca&entity=T1", await links.Dashboard("b,a", Day, "T1", Ct));
        Assert.Equal($"http://portal:4200/w/c?{Dates}&wf=c", await links.Dashboard("c", Day, null, Ct));
        // No one dashboard shows these.
        Assert.Equal("http://portal:4200/workspaces", await links.Dashboard("a,c", Day, null, Ct));
        Assert.Equal("http://portal:4200/workspaces", await links.Dashboard("a,gone", Day, null, Ct));
        Assert.Equal("http://portal:4200/workspaces", await links.Dashboard(null, Day, null, Ct));
    }

    [Fact]
    public async Task A_title_without_a_known_preset_does_not_count()
    {
        PortalLinks links = With(Workflow("My_Flow", """{"dashboard":{"preset":"other","title":"Shared"}}"""));
        Assert.StartsWith("http://portal:4200/w/my-flow?", await links.Dashboard("My_Flow", Day, null, Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Same_slugs_are_numbered_over_every_domain()
    {
        // Rules alone make no workspace, so "r" takes no number.
        string list = $"{Titled("a", "City!")},{Titled("r", "City?", more: Rules)},{Titled("h", "City", "hotels")}";

        Assert.StartsWith("http://portal:4200/w/city-2?", await With(list, "hotels").Dashboard("h", Day, null, Ct), StringComparison.Ordinal);
        // Every workflow of the domain is in one workspace: no wf, the dashboard shows all of them.
        Assert.Equal($"http://portal:4200/w/city-2?{Dates}", await With(list, "hotels").Dashboard(null, Day, null, Ct));
        Assert.Equal("http://portal:4200/workspaces", await With(list).Dashboard("r", Day, null, Ct));
    }

    [Fact]
    public async Task A_rules_only_workflow_opens_its_workspace_without_narrowing_it()
    {
        PortalLinks links = With($"{Titled("a", "Fleet")},{Titled("r", "Fleet", more: Rules)}");

        Assert.Equal($"http://portal:4200/w/fleet?{Dates}", await links.Dashboard("r", Day, null, Ct));
        Assert.Equal($"http://portal:4200/w/fleet?{Dates}&wf=a", await links.Dashboard("a,r", Day, null, Ct));
        Assert.Equal($"http://portal:4200/w/fleet?{Dates}", await links.Look("r", Day, Ct));
    }

    [Fact]
    public async Task A_terminal_is_the_entity_only_where_the_entity_is_the_source()
    {
        PortalLinks links = With(
            $"{Titled("h", "Hotels", "hotels")},{Titled("k", "Coins", "financial", ",\"slots\":{\"symbol\":\"@source\"}")},{Titled("s", "Stocks", "financial")}");

        // daph's router undoes the outer escaping, decodeDrillFilters the inner one.
        Assert.Equal($"http://portal:4200/w/hotels?{Dates}&wf=h&f=%2540source%3DA%253BB%257CC%253D1", await links.Dashboard("h", Day, "A;B|C=1", Ct));
        Assert.EndsWith("&entity=BTC", await links.Dashboard("k", Day, "BTC", Ct), StringComparison.Ordinal);
        Assert.EndsWith("&f=%2540source%3DBTC", await links.Dashboard("s", Day, "BTC", Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Look_closer_gets_the_question_and_its_own_filters()
    {
        PortalLinks links = With(Workflow("g", """{"fields":{"school":"dimension","grade":{"role":"measure"},"id":{"role":"id"}},"dashboard":{"preset":"schools"}}""", "schools"));

        string? link = await links.Look("g", null, Ct, "file.xlsx", "x y", """{"class":"1"}""", "grade", "sum", "school", contains: "GP");

        Dictionary<string, string> q = new Uri(link!).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Assert.Equal(("all", "g", "g", "grade", "sum", "school", "x y"), (q["range"], q["wf"], q["look"], q["m"], q["agg"], q["dim"], q["lq"]));
        Assert.False(q.ContainsKey("from") || q.ContainsKey("to") || q.ContainsKey("dim2"));
        Assert.Equal("""[{"field":"@source","op":"eq","value":"file.xlsx"},{"field":"class","op":"eq","value":"1"},{"field":"school","op":"contains","value":"GP"}]""", q["flt"]);

        Assert.EndsWith("&look=g&m=-&dim=-", await links.Look("g", Day, Ct, dim: ""), StringComparison.Ordinal);
        Assert.EndsWith("&dim=id", await links.Look("g", Day, Ct, dim: "id"), StringComparison.Ordinal);
        // Not a field to group by (a category may be named anything): the dashboard.
        Assert.Equal($"http://portal:4200/w/g?{Dates}&wf=g", await links.Look("g", Day, Ct, dim: "symptom"));
    }

    [Fact]
    public async Task Measures_and_categories_open_the_same_question()
    {
        PortalLinks links = With(Workflow("g", """{"fields":{"school":"dimension","grade":"measure"}}"""));
        var api = new OperatorClient(new HttpClient(new FakeHandler(r => (HttpStatusCode.OK, r.RequestUri!.AbsolutePath.EndsWith("/totals", StringComparison.Ordinal)
            ? """[{"day":"2025-05-15","matched":7,"runs":1}]""" : """{"items":[],"page":1,"pageSize":20,"total":0}""")))
        { BaseAddress = new Uri("http://fbmcp-c:5080") });
        var tools = new SummaryTools(api, links, new FixedClock(Day.To));

        MeasureStatsOut stats = await tools.MeasureStats("g", "grade", "school", from: "2026-12-01", to: "2026-12-01", sort: "max", ct: Ct);
        TopCategoriesOut top = await tools.TopCategories("g", "school", from: "2026-12-01", to: "2026-12-01", search: "GP", ct: Ct);
        TopCategoriesOut all = await tools.TopCategories("g", from: "2026-12-01", to: "2026-12-01", ct: Ct);

        Assert.Equal($"http://portal:4200/w/g?{Dates}&wf=g&look=g&m=grade&agg=max&dim=school", stats.Link);
        Assert.StartsWith($"http://portal:4200/w/g?{Dates}&wf=g&look=g&m=-&dim=school&flt=", top.Link, StringComparison.Ordinal);
        Assert.Equal($"http://portal:4200/w/g?{Dates}&wf=g", all.Link);
    }

    [Fact]
    public async Task A_failed_workflow_list_costs_only_the_exact_link()
    {
        PortalLinks links = Over(_ => (HttpStatusCode.InternalServerError, ""));
        Assert.Equal("http://portal:4200/workspaces", await links.Dashboard("a", Day, null, Ct));
        Assert.Null(await Off.Dashboard("a", Day, null, Ct));
    }
}
