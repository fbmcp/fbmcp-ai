// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Query.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Query.Tools.ToolSupport;

namespace Fbmcp.Query.Tools;

internal sealed record WorkflowOut(
    string Id, string? Description, long LatestRevision, string UpdatedAt,
    IReadOnlyList<string> Categories, IReadOnlyList<string> SummaryGroupBy, JsonObject? Thresholds);

internal sealed record WorkflowsOut(IReadOnlyList<WorkflowOut> Workflows, string Note);

internal sealed record GroupOut(string? Workflow, string? Terminal, string? Day, long Matched, int Runs, string? FirstTs, string? LastTs);

internal sealed record DataPeriodOut(string FirstDay, string LastDay, long TotalMatched);

internal sealed record CountOut(
    string Workflow, RangeOut Range, string By, long TotalMatched, int Groups, int Shown,
    IReadOnlyList<GroupOut> Rows, string? Link, string Note, DataPeriodOut? StoredData = null);

internal sealed record CategoryOut(string Value, long Matched, int Runs, string? FirstTs, string? LastTs);

internal sealed record TopCategoriesOut(
    string Workflow, string? Category, RangeOut Range, IReadOnlyList<CategoryOut> Values, string? Link, string Note,
    DataPeriodOut? StoredData = null);

internal sealed record TrendSeriesOut(string Value, long Total, IReadOnlyDictionary<string, long> PerDay);

internal sealed record CategoryTrendOut(
    string Workflow, string? Category, RangeOut Range, IReadOnlyList<string> Days, IReadOnlyList<TrendSeriesOut> Series, string Note,
    DataPeriodOut? StoredData = null);

/// <summary>
/// Questions answered from summaries and category counts: small, pre-counted tables in fbmcp-c. These are the fast,
/// cheap tools, so the model should reach for them first ("errors per terminal last week").
/// </summary>
[McpServerToolType]
internal sealed class SummaryTools(OperatorClient api, PortalLinks links, TimeProvider clock)
{
    private const string MatchesNote =
        "matched counts come from per-run summaries (one per terminal and UTC day). A summary counts when its events " +
        "overlap the range. matched 0 means the terminal was checked and nothing matched.";

    [McpServerTool(Name = "list_workflows", Title = "List workflows", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the workflows fbmcp runs on log archives. Each workflow is one kind of finding (for example all errors, " +
        "warnings, reboots, or cash-dispenser errors). Read the descriptions to pick the workflow id that matches the " +
        "user's words, then pass it to the other tools. Also lists each workflow's category names (for top_categories) " +
        "and its attention thresholds.")]
    public Task<WorkflowsOut> ListWorkflows(CancellationToken ct) => Run(async () =>
    {
        IReadOnlyList<WorkflowDto> workflows = await api.ListWorkflowsAsync(ct).ConfigureAwait(false);
        RevisionDto?[] configs = new RevisionDto?[workflows.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, workflows.Count),
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct },
            async (i, c) => configs[i] = await api.GetWorkflowAsync(workflows[i].Id, c).ConfigureAwait(false)).ConfigureAwait(false);

        var result = new List<WorkflowOut>(workflows.Count);
        for (int i = 0; i < workflows.Count; i++)
        {
            WorkflowDto w = workflows[i];
            JsonObject? config = configs[i]?.Config;
            result.Add(new WorkflowOut(w.Id, w.Description, w.LatestRevision, TimeRange.Iso(w.UpdatedAt),
                CategoryNames(config), GroupBy(config), w.Thresholds));
        }
        result.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return new WorkflowsOut(result,
            "Pick the workflow whose description matches the question. 'errors' usually means a workflow whose " +
            "description says errors; ask the user when several fit. updatedAt is when the workflow's config last " +
            "changed, not when its data was found: it says nothing about which days have data. thresholds are the " +
            "attention thresholds the workflow overrides for workflow_overview (null: the defaults).");
    });

    [McpServerTool(Name = "count_matches", Title = "Count matches per terminal or day", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Counts how many log lines a workflow (or several) matched, per terminal, per UTC day, per workflow, or a mix, " +
        "over a time range. Use it for questions like 'errors per terminal last week', 'which terminals had the most " +
        "reboots' or 'which of these workflows found most'. Fast: reads pre-counted summaries, not rows.")]
    public Task<CountOut> CountMatches(
        [Description("Workflow id from list_workflows (for example always-on-errors), or several separated by commas: their matches are added up.")] string workflow,
        [Description("How to group: terminal (default), day, terminal_day, workflow, workflow_day, or total.")] string by = "terminal",
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Only this terminal id.")] string? terminal = null,
        [Description("Most groups to return, 1-500 (default 50). With terminal grouping the highest counts come first.")] int limit = 50,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Workflows(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        int max = Clamp(limit, 1, 500, "limit");
        (string apiBy, string label) = (Blank(by)?.ToLowerInvariant() ?? "terminal") switch
        {
            "terminal" => ("terminal", "terminal"),
            "day" => ("day", "day"),
            "terminal_day" or "terminal,day" or "day,terminal" => ("terminal,day", "terminal_day"),
            "workflow" => ("workflow", "workflow"),
            "workflow_day" or "workflow,day" or "day,workflow" => ("workflow,day", "workflow_day"),
            "total" or "none" => ("", "total"),
            _ => throw new ArgumentException("'by' must be terminal, day, terminal_day, workflow, workflow_day or total."),
        };
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        IReadOnlyList<SummaryTotalDto> totals = await api.SummaryTotalsAsync(wf, Blank(terminal), r.From, r.To, apiBy, ct).ConfigureAwait(false);

        IEnumerable<SummaryTotalDto> ordered = label switch
        {
            "day" => totals.OrderBy(t => t.Day ?? "", StringComparer.Ordinal),
            "terminal_day" or "workflow_day" => totals.OrderBy(t => t.Day ?? "", StringComparer.Ordinal).ThenByDescending(t => t.Matched),
            _ => totals.OrderByDescending(t => t.Matched).ThenBy(t => t.Workflow ?? "", StringComparer.Ordinal).ThenBy(t => t.Terminal ?? "", StringComparer.Ordinal),
        };
        List<GroupOut> rows = [.. ordered.Take(max).Select(t => new GroupOut(
            t.Workflow, t.Terminal, t.Day, t.Matched, t.Runs, t.FirstTs is { } f ? TimeRange.Iso(f) : null, t.LastTs is { } l ? TimeRange.Iso(l) : null))];
        if (totals.Count == 0)
        {
            // Nothing in range: say which days the stored data covers, so "none last week" is not mistaken for "no data".
            DataPeriodOut? period = await StoredPeriodAsync(wf, Blank(terminal), ct).ConfigureAwait(false);
            string empty = EmptyNote("No summaries in this range.", period);
            return new CountOut(wf, RangeOut.Of(r), label, 0, 0, 0, [], links.Graphs(wf, r, Blank(terminal)), empty, period);
        }
        string note = rows.Count < totals.Count
            ? $"{MatchesNote} Showing {rows.Count} of {totals.Count} groups; raise limit to see more."
            : MatchesNote;
        return new CountOut(wf, RangeOut.Of(r), label, totals.Sum(t => t.Matched), totals.Count, rows.Count, rows,
            links.Graphs(wf, r, Blank(terminal)), note);
    });

    [McpServerTool(Name = "top_categories", Title = "Top category values", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "The most frequent values of a workflow's category over a time range, for example the most common error " +
        "symptoms or exception types. Category names come from list_workflows. Use it for 'what are the top causes'.")]
    public Task<TopCategoriesOut> TopCategories(
        [Description(WorkflowsHelp + " Their counts are added up.")] string workflow,
        [Description("Category name from list_workflows (for example symptom). Empty: all categories of the workflow.")] string? category = null,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Most values to return, 1-100 (default 20).")] int max = 20,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Workflows(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        int n = Clamp(max, 1, 100, "max");
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        IReadOnlyList<CategoryTotalDto> values = await api.CategoriesAsync(wf, Blank(category), r.From, r.To, n, ct).ConfigureAwait(false);
        List<CategoryOut> outValues = [.. values.Select(v => new CategoryOut(
            Truncate(v.Value, 300), v.Matched, v.Runs, v.FirstTs is { } f ? TimeRange.Iso(f) : null, v.LastTs is { } l ? TimeRange.Iso(l) : null))];
        if (values.Count == 0)
        {
            // Nothing in range: name the days that have data, so the model asks about them instead of guessing.
            DataPeriodOut? period = await StoredPeriodAsync(wf, null, ct).ConfigureAwait(false);
            return new TopCategoriesOut(wf, Blank(category), RangeOut.Of(r), [], links.Graphs(wf, r),
                EmptyNote("No category counts in this range (the workflow may also define no categories; see list_workflows).", period), period);
        }
        return new TopCategoriesOut(wf, Blank(category), RangeOut.Of(r), outValues, links.Graphs(wf, r),
            "Values past the workflow's maxValues are counted in one 'other' value. Most matches first.");
    });

    [McpServerTool(Name = "category_trend", Title = "Category values per day", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "How the top values of a workflow's category changed per UTC day, for example whether one exception type is " +
        "rising. Values outside the top maxSeries are added up as 'other'.")]
    public Task<CategoryTrendOut> CategoryTrend(
        [Description(WorkflowsHelp + " Their counts are added up.")] string workflow,
        [Description("Category name from list_workflows (for example symptom). Empty: all categories.")] string? category = null,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Most values that get their own series, 1-20 (default 8).")] int maxSeries = 8,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Workflows(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        int n = Clamp(maxSeries, 1, 20, "maxSeries");
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        IReadOnlyList<CategorySeriesDto> rows = await api.CategoryTotalsAsync(wf, Blank(category), r.From, r.To, n, ct).ConfigureAwait(false);

        List<string> days = [.. rows.Select(x => x.Day ?? "(no day)").Distinct().Order(StringComparer.Ordinal)];
        List<TrendSeriesOut> series = [.. rows
            .GroupBy(x => x.Value is null ? "other" : Truncate(x.Value, 300))
            .Select(g => new TrendSeriesOut(g.Key, g.Sum(x => x.Matched),
                g.GroupBy(x => x.Day ?? "(no day)").ToDictionary(d => d.Key, d => d.Sum(x => x.Matched), StringComparer.Ordinal)))
            .OrderByDescending(s => s.Total)];
        if (rows.Count == 0)
        {
            DataPeriodOut? period = await StoredPeriodAsync(wf, null, ct).ConfigureAwait(false);
            return new CategoryTrendOut(wf, Blank(category), RangeOut.Of(r), [], [],
                EmptyNote("No category counts in this range (the workflow may also define no categories; see list_workflows).", period), period);
        }
        return new CategoryTrendOut(wf, Blank(category), RangeOut.Of(r), days, series,
            "perDay lists only days with counts; a missing day means 0. Days are the UTC day the events happened.");
    });

    /// <summary>The note of an empty answer: the days the workflow has data for, or that it has none.</summary>
    private static string EmptyNote(string what, DataPeriodOut? period) => period is null
        ? "No summaries for this workflow at all: no agent has reported it yet (check list_runs)."
        : $"{what} Stored data for this workflow covers {period.FirstDay} to {period.LastDay} (UTC event days); " +
          $"ask again with from={period.FirstDay}T00:00:00Z and to the day after {period.LastDay}.";

    private async Task<DataPeriodOut?> StoredPeriodAsync(string workflow, string? terminal, CancellationToken ct)
    {
        IReadOnlyList<SummaryTotalDto> days = await api.SummaryTotalsAsync(workflow, terminal, null, null, "day", ct).ConfigureAwait(false);
        List<string> known = [.. days.Select(d => d.Day).OfType<string>().Order(StringComparer.Ordinal)];
        if (known.Count > 0)
        {
            return new DataPeriodOut(known[0], known[^1], days.Sum(d => d.Matched));
        }
        // No data at all. fbmcp-c answers an unknown workflow id with an empty list too, so a made-up id would read as
        // "no data": name the real ids instead, and the model calls again with one of them.
        IReadOnlyList<WorkflowDto> workflows = await api.ListWorkflowsAsync(ct).ConfigureAwait(false);
        string[] unknown = [.. workflow.Split(',').Where(id => !workflows.Any(w => string.Equals(w.Id, id, StringComparison.Ordinal)))];
        if (unknown.Length > 0)
        {
            throw new ArgumentException(
                $"There is no workflow '{string.Join("', '", unknown)}'. Use one of: {string.Join(", ", workflows.Select(w => w.Id).Order(StringComparer.Ordinal))}.");
        }
        return null;
    }

    private static List<string> CategoryNames(JsonObject? config)
    {
        // Version 2 configs: "categories": { "entries": [ { "name": ... } ] }; older drafts used an array.
        JsonNode? node = config?["categories"];
        JsonArray? entries = node switch
        {
            JsonObject o => o["entries"] as JsonArray,
            JsonArray a => a,
            _ => null,
        };
        return entries is null
            ? []
            : [.. entries.OfType<JsonObject>().Select(e => Str(e["name"])).OfType<string>().Distinct()];
    }

    private static List<string> GroupBy(JsonObject? config) =>
        config?["summary"]?["groupBy"] is JsonArray a ? [.. a.Select(Str).OfType<string>()] : [];

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;
}
