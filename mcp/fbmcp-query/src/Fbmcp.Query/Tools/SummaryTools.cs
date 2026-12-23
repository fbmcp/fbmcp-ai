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
    IReadOnlyList<string> Categories, IReadOnlyList<string> SummaryGroupBy, JsonObject? Thresholds, JsonObject? Dataset, DedupeOut? Dedupe,
    string? Domain = null);

internal sealed record DedupeOut(string RunId, string At, long Rows);

internal sealed record WorkflowsOut(IReadOnlyList<WorkflowOut> Workflows, string Note);

internal sealed record GroupOut(string? Workflow, string? Terminal, string? Day, long Matched, int Runs, string? FirstTs, string? LastTs);

internal sealed record DataPeriodOut(string FirstDay, string LastDay, long TotalMatched);

internal sealed record CountOut(
    string Workflow, RangeOut Range, string By, long TotalMatched, int Groups, int Shown,
    IReadOnlyList<GroupOut> Rows, string? Link, string Note, DataPeriodOut? StoredData = null);

internal sealed record CategoryOut(string Value, long Matched, int Runs, string? FirstTs, string? LastTs);

internal sealed record TopCategoriesOut(
    string Workflow, string? Category, RangeOut Range, IReadOnlyList<CategoryOut> Values, string? Link, string Note,
    DataPeriodOut? StoredData = null, int Page = 1, int TotalValues = 0);

internal sealed record TrendSeriesOut(string Value, long Total, IReadOnlyDictionary<string, long> PerDay);

internal sealed record MeasureOut(
    string Value, long N, long Invalid, double? Mean, double? Min, double? Median, double? P90, double? Max, double Sum);

internal sealed record MeasureStatsOut(
    string Workflow, string Measure, string Dimension, RangeOut? Range, IReadOnlyList<MeasureOut> Values, int Page, int TotalValues,
    string? Link, string Note);

internal sealed record AsOfOut(string Day, string Value, long N, double Sum, double? Mean);

internal sealed record MeasuresAsOfOut(
    string Workflow, string AsOf, string Measure, string Dimension, string From, string To, IReadOnlyList<AsOfOut> Items, string Note);

internal sealed record CompareOut(
    string SubjectField, IReadOnlyList<JoinColumnDto> Columns, IReadOnlyList<JoinRowDto> Items, int Page, int Total, long Matched,
    IReadOnlyList<JoinGroupDto>? Groups, JoinGroupDto? Overall, IReadOnlyList<JoinWorkflowDto> Workflows, RangeOut? Range, string Note,
    IReadOnlyList<JoinCellDto>? Cells = null, JoinCohortDto? Cohort = null);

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
        "user's words, then pass it to the other tools. Also lists each workflow's category names (for top_categories), " +
        "its attention thresholds and its dataset: shape, field roles, labels (what a row is called) and subject (who the " +
        "rows are about, e.g. {field: student_id, label: Student}). Workflows with the same subject field are linked: " +
        "to compare one student with a group (their school, classroom, everyone) use compare_subjects; to read one student's rows, " +
        "read each linked workflow with search_rows attrs field=value and anyTime=true.")]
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
                CategoryNames(config), GroupBy(config), w.Thresholds, w.Dataset,
                w.Dedupe is { } s ? new DedupeOut(s.RunId, TimeRange.Iso(s.At), s.Rows) : null, w.Preset));
        }
        result.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return new WorkflowsOut(result,
            "Pick the workflow whose description matches the question. domain is the dashboard the workflow belongs to " +
            "(monitoring, schools, hotels, financial or real-estate). 'errors' usually means a workflow whose " +
            "description says errors; ask the user when several fit. updatedAt is when the workflow's config last " +
            "changed, not when its data was found: it says nothing about which days have data. thresholds are the " +
            "attention thresholds the workflow overrides for workflow_overview (null: the defaults). dataset says " +
            "what the rows are: shape 'events' (things that happen), 'records' (one row per thing, no time: use " +
            "search_rows without a range, not counts over time) or 'measurements' (values read at a time); fields " +
            "give each attribute's role, and 'personal' fields are shown as ••• and cannot be filtered on; " +
            "source.label is what a terminal is called in this workflow (null dataset: ATM-style events). " +
            "dataset.dedupe true means a row read again is stored once and, with dataset.key, a newer version of the " +
            "same thing replaces the old one: counts describe each thing once, as of the last read (dedupe.at, " +
            "dedupe.rows); measures as they stood at an earlier time come from measures_as_of. dataset.views are the charts the " +
            "workflow's owners chose (tile specs without workflow and range): prefer them when the user asks what to " +
            "look at, and propose them as tiles with this workflow.");
    });

    [McpServerTool(Name = "count_matches", Title = "Count matches per terminal or day", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Counts how many log lines a workflow (or several) matched, per terminal, per UTC day, per workflow, or a mix, " +
        "over a time range. Use it for questions like 'errors per terminal last week', 'which terminals had the most " +
        "reboots' or 'which of these workflows found most'. Fast: reads pre-counted summaries, not rows.")]
    public Task<CountOut> CountMatches(
        [Description("Workflow id from list_workflows (for example errors), or several separated by commas: their matches are added up.")] string workflow,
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
            return new CountOut(wf, RangeOut.Of(r), label, 0, 0, 0, [], await links.Dashboard(wf, r, Blank(terminal), ct).ConfigureAwait(false), empty, period);
        }
        string note = rows.Count < totals.Count
            ? $"{MatchesNote} Showing {rows.Count} of {totals.Count} groups; raise limit to see more."
            : MatchesNote;
        return new CountOut(wf, RangeOut.Of(r), label, totals.Sum(t => t.Matched), totals.Count, rows.Count, rows,
            await links.Dashboard(wf, r, Blank(terminal), ct).ConfigureAwait(false), note);
    });

    [McpServerTool(Name = "top_categories", Title = "Top category values", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "The most frequent values of a workflow's category over a time range, for example the most common error " +
        "symptoms or exception types. Category names come from list_workflows. Use it for 'what are the top causes'. " +
        "A category keeps every value: page through them, or search for one.")]
    public Task<TopCategoriesOut> TopCategories(
        [Description(WorkflowsHelp + " Their counts are added up.")] string workflow,
        [Description("Category name from list_workflows (for example symptom). Empty: all categories of the workflow.")] string? category = null,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Most values to return, 1-100 (default 20).")] int max = 20,
        [Description("Page of the ranking, from 1 (default 1).")] int page = 1,
        [Description("Only values that contain this text, case ignored. Empty: every value.")] string? search = null,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Workflows(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        int n = Clamp(max, 1, 100, "max");
        int p = Clamp(page, 1, 100_000, "page");
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        PageOf<CategoryTotalDto> result = await api.CategoriesAsync(wf, Blank(category), Blank(search), r.From, r.To, p, n, ct).ConfigureAwait(false);
        IReadOnlyList<CategoryTotalDto> values = result.Items;
        string? link = Blank(category) is { } c
            ? await links.Look(wf, r, ct, dim: c, contains: Blank(search)).ConfigureAwait(false)
            : await links.Dashboard(wf, r, null, ct).ConfigureAwait(false);
        List<CategoryOut> outValues = [.. values.Select(v => new CategoryOut(
            Truncate(v.Value, 300), v.Matched, v.Runs, v.FirstTs is { } f ? TimeRange.Iso(f) : null, v.LastTs is { } l ? TimeRange.Iso(l) : null))];
        if (values.Count == 0 && p == 1 && Blank(search) is null)
        {
            // Nothing in range: name the days that have data, so the model asks about them instead of guessing.
            DataPeriodOut? period = await StoredPeriodAsync(wf, null, ct).ConfigureAwait(false);
            return new TopCategoriesOut(wf, Blank(category), RangeOut.Of(r), [], link,
                EmptyNote("No category counts in this range (the workflow may also define no categories; see list_workflows).", period), period);
        }
        int shownTo = (p - 1) * n + values.Count;
        string note = values.Count == 0
            ? $"No values on page {p}{(Blank(search) is { } s ? $" containing '{s}'" : "")}; there are {result.Total} in all."
            : $"Most matches first. Every value is counted on its own (no 'other'). Values {(p - 1) * n + 1}-{shownTo} of {result.Total}" +
              (shownTo < result.Total ? $"; ask page={p + 1} for more." : ".");
        return new TopCategoriesOut(wf, Blank(category), RangeOut.Of(r), outValues, link, note, null, p, result.Total);
    });

    [McpServerTool(Name = "measure_stats", Title = "Measure per value", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "A dataset's numbers per value of one field, pre-counted by fbmcp-w: for example the average grade per subject, " +
        "or how many students each school has. Measures and dimensions are the dataset fields list_workflows shows " +
        "(role measure or dimension); the dataset's subject field counts as a dimension, to rank subjects (students by " +
        "average grade, sort=mean). Every value is kept: page through them, sort, or search for one. Personal fields are refused.")]
    public Task<MeasureStatsOut> MeasureStats(
        [Description("One workflow id from list_workflows.")] string workflow,
        [Description("A field with role measure. Empty: count rows instead (n is the number of rows).")] string? measure = null,
        [Description("A field with role dimension, the dataset's subject field, @source for each row's source (terminal), or empty for every row together.")] string? dimension = null,
        [Description(TimeRange.RangeHelp + " Empty (with from and to empty): every row, including rows without a time.")] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("n (default), mean, min, max, sum or value.")] string? sort = null,
        [Description("Smallest first instead of largest first (value sorts A-Z unless this is false).")] bool? ascending = null,
        [Description("Most values to return, 1-100 (default 20).")] int max = 20,
        [Description("Page, from 1 (default 1).")] int page = 1,
        [Description("Only values that contain this text, case ignored.")] string? search = null,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Blank(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        if (wf.Contains(',', StringComparison.Ordinal)) throw new ArgumentException("measure_stats takes one workflow id.");
        string s = Blank(sort) ?? "n";
        if (s is not ("n" or "mean" or "min" or "max" or "sum" or "value")) throw new ArgumentException("'sort' must be n, mean, min, max, sum or value.");
        int n = Clamp(max, 1, 100, "max");
        int p = Clamp(page, 1, 100_000, "page");
        bool timed = Blank(range) is not null || Blank(from) is not null || Blank(to) is not null;
        TimeRange? r = timed ? TimeRange.Resolve(range, from, to, clock) : null;
        DateOnly? fromDay = r is { } a ? DateOnly.FromDateTime(a.From.UtcDateTime) : null;
        DateOnly? toDay = r is { } b ? DateOnly.FromDateTime(b.To.AddTicks(-1).UtcDateTime).AddDays(1) : null;
        bool desc = ascending is { } asc ? !asc : s != "value";
        PageOf<MeasureTotalDto> result = await api.MeasuresAsync(wf, Blank(dimension) ?? "", Blank(measure) ?? "", fromDay, toDay,
            Blank(search), s, desc, p, n, ct).ConfigureAwait(false);
        List<MeasureOut> values = [.. result.Items.Select(v => new MeasureOut(
            Truncate(v.Value, 300), v.N, v.Invalid, v.Mean, v.Min, v.P50, v.P90, v.Max, v.Sum))];
        int shownTo = (p - 1) * n + values.Count;
        string what = Blank(measure) is null ? "n is the number of rows." : "n counts the numbers; invalid counts rows whose value is not a number. " +
            "median and p90 are exact up to 64 distinct values, else within 1%.";
        string note = values.Count == 0
            ? $"No values{(p > 1 ? $" on page {p}" : "")}{(Blank(search) is { } q ? $" containing '{q}'" : "")}; there are {result.Total} in all."
            : $"{what} Values {(p - 1) * n + 1}-{shownTo} of {result.Total}" + (shownTo < result.Total ? $"; ask page={p + 1} for more." : ".") +
              (r is null ? " Every row counts, with or without a time." : " Whole UTC days that the range touches.");
        return new MeasureStatsOut(wf, Blank(measure) ?? "", Blank(dimension) ?? "", r is { } x ? RangeOut.Of(x) : null, values, p, result.Total,
            r is null ? null : await links.Look(wf, r, ct, metric: Blank(measure), agg: s is "min" or "max" or "sum" ? s : "avg",
                dim: Blank(dimension) ?? "", contains: Blank(search)).ConfigureAwait(false), note);
    });

    [McpServerTool(Name = "measures_as_of", Title = "Measures as they stood at a time", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "A dedupe workflow's numbers per UTC day and value of one field as they stood at an earlier time: what the data " +
        "said then, before later reads added or corrected rows. This is pace: for example the bookings held for each " +
        "stay day as of 30 days before (call it once per asOf and compare). Only for workflows whose dataset has dedupe " +
        "true (list_workflows). Days are the rows' own UTC days, from..to at most 400. Personal fields are refused.")]
    public Task<MeasuresAsOfOut> MeasuresAsOf(
        [Description("One workflow id from list_workflows, with dataset.dedupe true.")] string workflow,
        [Description("The time to look back to, ISO 8601 (for example 2026-11-01T00:00:00Z).")] string asOf,
        [Description("The first UTC day of the rows, yyyy-MM-dd.")] string from,
        [Description("The last UTC day of the rows, yyyy-MM-dd.")] string to,
        [Description("A field with role measure. Empty: count rows instead (n is the number of rows).")] string? measure = null,
        [Description("A field with role dimension, @source, or empty for every row together.")] string? dimension = null,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Blank(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        if (wf.Contains(',', StringComparison.Ordinal)) throw new ArgumentException("measures_as_of takes one workflow id.");
        if (!DateTimeOffset.TryParse(asOf, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out DateTimeOffset at))
            throw new ArgumentException("'asOf' must be an ISO 8601 time.");
        if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", out DateOnly f) || !DateOnly.TryParseExact(to, "yyyy-MM-dd", out DateOnly t))
            throw new ArgumentException("'from' and 'to' must be UTC days, yyyy-MM-dd.");
        MeasuresAsOfDto result = await api.MeasuresAsOfAsync(wf, at, Blank(dimension) ?? "", Blank(measure) ?? "", f, t, ct).ConfigureAwait(false);
        string note = result.Items.Count == 0
            ? "Nothing was stored for those days at that time."
            : (Blank(measure) is null ? "n is the number of rows" : "n counts the numbers, mean is sum / n") +
              " per UTC day of the rows, as the data stood at asOf.";
        return new MeasuresAsOfOut(wf, TimeRange.Iso(result.AsOf), Blank(measure) ?? "", Blank(dimension) ?? "", from, to,
            [.. result.Items.Select(i => new AsOfOut(i.Day, Truncate(i.Value, 300), i.N, i.Sum, i.Mean))], note);
    });

    [McpServerTool(Name = "compare_subjects", Title = "Compare subjects across workflows", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Puts linked workflows (the same dataset.subject.field, e.g. student_id) side by side: one row per subject, one value " +
        "per column, and the stats of every numeric column per value of a dimension column. This answers 'how does student X " +
        "compare to the students of their school / classroom / all schools': give the numeric columns, a dimension column to " +
        "group by (school, classroom, ...), and subject=X to get X's own values; groups holds each group's mean, median, min " +
        "and max, and overall holds all subjects. Read X's group from the row's dimension value and compare. A subject's " +
        "mean/sum/min/max of a column covers all its rows (a student's average grade), so group stats are means of those. " +
        "Personal fields are refused.")]
    public Task<CompareOut> CompareSubjects(
        [Description("A JSON array of 1-8 columns, each {\"name\":\"grade\",\"workflow\":\"school-grades\",\"kind\":\"mean\",\"field\":\"grade\"}. " +
            "kind: mean, sum, min, max (of a measure field), count (rows; no field) or dimension (the value the subject has most often; field is the dimension, " +
            "for example {\"name\":\"school\",\"workflow\":\"school-students\",\"kind\":\"dimension\",\"field\":\"school\"}). Names are unique. All workflows share one subject field.")] string columns,
        [Description("The name of a dimension column to group by. Empty: no groups.")] string? groupBy = null,
        [Description("A second dimension column (needs groupBy, a different column): the answer then also has cells, the stats per pair of values of groupBy and groupBy2 (average grade by study time and by mother's education).")] string? groupBy2 = null,
        [Description("1-100, with groupBy and a numeric sort column: the answer then has cohort, how the first this-many subjects of the sort (highest first, or lowest first with ascending) spread over the groupBy values, to compare with groups (everyone). \"What do the top 10 students have in common?\" is sort=grade, top=10, once per factor as groupBy.")] int? top = null,
        [Description("Only subjects whose id contains this text, case ignored (for example STU-0001). Groups still cover every subject. If nothing matches, try a shorter text or look at the ids with max=5.")] string? subject = null,
        [Description(TimeRange.RangeHelp + " Empty (with from and to empty): every row, including rows without a time.")] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("subject (default) or a column name.")] string? sort = null,
        [Description("Smallest first instead of largest first (subject sorts A-Z unless this is false).")] bool? ascending = null,
        [Description("Most subjects to list, 1-100 (default 10).")] int max = 10,
        [Description("Page, from 1 (default 1).")] int page = 1,
        CancellationToken ct = default) => Run(async () =>
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(Blank(columns) ?? throw new ArgumentException("'columns' is required: a JSON array of columns."));
        }
        catch (System.Text.Json.JsonException)
        {
            throw new ArgumentException("'columns' must be a JSON array of objects with name, workflow, kind and field.");
        }
        if (parsed is not JsonArray list || list.Count == 0 || list.Any(x => x is not JsonObject)) throw new ArgumentException("'columns' must be a JSON array of objects with name, workflow, kind and field.");
        int n = Clamp(max, 1, 100, "max");
        int p = Clamp(page, 1, 100_000, "page");
        bool timed = Blank(range) is not null || Blank(from) is not null || Blank(to) is not null;
        TimeRange? r = timed ? TimeRange.Resolve(range, from, to, clock) : null;
        var request = new JsonObject
        {
            ["columns"] = list.DeepClone(),
            ["groupBy"] = Blank(groupBy),
            ["groupBy2"] = Blank(groupBy2),
            ["top"] = top,
            ["subject"] = Blank(subject),
            ["sort"] = Blank(sort),
            ["page"] = p,
            ["pageSize"] = n,
        };
        if (r is { } x)
        {
            request["from"] = DateOnly.FromDateTime(x.From.UtcDateTime).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            request["to"] = DateOnly.FromDateTime(x.To.AddTicks(-1).UtcDateTime).AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }
        request["desc"] = Blank(sort) is null or "subject" ? ascending is false : ascending is { } asc ? !asc : true;
        JoinDto result = await api.JoinAsync(request, ct).ConfigureAwait(false);
        string note = $"Each group's stats cover its subjects' per-subject values (n counts subjects with a number). {result.Total} subjects " +
            (Blank(subject) is null ? "in all" : $"contain '{subject}'") + $"; {result.Matched} are in every workflow of the columns." +
            (Blank(subject) is not null && result.Total == 0 ? " No subject matches: try a shorter text." : "") +
            (r is null ? " Every row counts, with or without a time." : " Whole UTC days that the range touches.");
        return new CompareOut(result.SubjectField, result.Columns, result.Items, result.Page, result.Total, result.Matched,
            result.Groups, result.Overall, result.Workflows, r is { } y ? RangeOut.Of(y) : null, note, result.Cells, result.Cohort);
    });

    [McpServerTool(Name = "category_trend", Title = "Category values per day", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "How the top values of a workflow's category changed per UTC day, for example whether one exception type is " +
        "rising. Only the top maxSeries values are listed; the others are left out, not added up.")]
    public Task<CategoryTrendOut> CategoryTrend(
        [Description(WorkflowsHelp + " Their counts are added up.")] string workflow,
        [Description("Category name from list_workflows (for example symptom). Empty: all categories.")] string? category = null,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Most values to list, 1-20 (default 8).")] int maxSeries = 8,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Workflows(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        int n = Clamp(maxSeries, 1, 20, "maxSeries");
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        IReadOnlyList<CategorySeriesDto> rows = await api.CategoryTotalsAsync(wf, Blank(category), r.From, r.To, n, ct).ConfigureAwait(false);

        List<string> days = [.. rows.Select(x => x.Day ?? "(no day)").Distinct().Order(StringComparer.Ordinal)];
        List<TrendSeriesOut> series = [.. rows
            .GroupBy(x => Truncate(x.Value, 300))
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
