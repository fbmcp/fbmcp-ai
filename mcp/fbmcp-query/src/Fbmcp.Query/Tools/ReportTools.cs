// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Fbmcp.Query.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Query.Tools.ToolSupport;

namespace Fbmcp.Query.Tools;

internal sealed record SubDaySeriesOut(string? Key, long Total, PeakOut? Peak, IReadOnlyList<long> Counts);

/// <summary>One hourly chart of the worst day: matched lines per terminal, or one rule's flows per outcome.</summary>
internal sealed record SubDayChartOut(
    string Id, string Title, string? Workflow, string? Rule, string Start, int BucketSeconds, IReadOnlyList<SubDaySeriesOut> Series);

internal sealed record SubDayOut(string Day, string Why, IReadOnlyList<SubDayChartOut> Charts);

internal sealed record ReportLinksOut(string? Range, string? WorstPeriod, string? WorstDay);

internal sealed record ReportOut(RangeOut Range, JsonObject Report, SubDayOut? SubDay, ReportLinksOut Links, string Note);

/// <summary>
/// A date-range report: fbmcp-c builds it from pre-counted tables (<c>GET /api/v1/reports</c>); this tool resolves the
/// range into whole UTC days, adds portal links and, when asked, the worst day hour by hour from the row store.
/// </summary>
[McpServerToolType]
internal sealed class ReportTools(OperatorClient api, PortalLinks links, TimeProvider clock)
{
    private const int MaxRuleCharts = 5;

    private const string WriterNote =
        "Write the report top-down: 1) summary and coverage, 2) periods with the matches-per-period chart, 3) the worst " +
        "period (drillDown, and subDay when present), 4) issues, 5) topCategories, 6) worst against best terminals, " +
        "7) notes and coverage gaps. Quote the numbers and each chart's facts (peak, low, mean, outliers, total) as " +
        "given; do not compute new ones. perDay is matches per day with data, and changePct compares those rates. A null " +
        "in a chart is a day without data, not zero. Repeat report.notes as caveats. terminalsWithoutSummaries may be " +
        "clean or unchecked: say so, never call them failures.";

    [McpServerTool(Name = "build_report", Title = "Build a date-range report", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Builds a top-down report of whole UTC days for one workflow or a set: an executive summary against a comparison " +
        "range, the range split into days, weeks or months with the worst and best marked, the worst period up close, " +
        "issues (spikes, rule failures and slowness, growing categories, missing days), top categories, worst and best " +
        "terminals, and the data of every chart with its peak, low, mean and outliers. Use it for 'a report of last " +
        "month', 'weekly report', 'how did November go'. Any range up to 366 days; reads only pre-counted tables, no " +
        "rows. With drill=true it also charts the worst day hour by hour (slower: reads rows).")]
    public Task<ReportOut> BuildReport(
        [Description("Required. " + WorkflowsHelp)] string? workflow = null,
        [Description(TimeRange.RangeHelp + " The range is widened to whole UTC days and ends yesterday, since today is not over (unless the range is only today).")] string? range = null,
        [Description("First day, yyyy-MM-dd (UTC).")] string? from = null,
        [Description("Last day, yyyy-MM-dd, included (a date alone includes that whole day).")] string? to = null,
        [Description("First day to compare with, yyyy-MM-dd. Default: as many days as the range, right before it.")] string? compareFrom = null,
        [Description("Last day to compare with, yyyy-MM-dd, included. Give it with compareFrom.")] string? compareTo = null,
        [Description("auto (default: days up to 31 days, weeks up to 180, months above), day, week or month.")] string? granularity = null,
        [Description("How many terminals and category values each list holds, 1-50 (default 10).")] int top = 10,
        [Description("Also chart the worst day hour by hour: matched lines per terminal and the flagged rules' outcomes. Reads rows, so it is slower.")] bool drill = false,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Workflows(workflow) ?? throw new ArgumentException("'workflow' is required: " + WorkflowsHelp);
        int t = Clamp(top, 1, 50, "top");
        string? g = Blank(granularity)?.ToLowerInvariant();
        if (g is not null and not ("auto" or "day" or "week" or "month"))
        {
            throw new ArgumentException("'granularity' must be auto, day, week or month.");
        }
        DateOnly? cFrom = Day(compareFrom, "compareFrom"), cTo = Day(compareTo, "compareTo");
        if ((cFrom is null) != (cTo is null))
        {
            throw new ArgumentException("Give both compareFrom and compareTo, or neither.");
        }

        TimeRange asked = TimeRange.Resolve(range, from, to, clock);
        DateOnly first = DateOnly.FromDateTime(asked.From.UtcDateTime), last = DateOnly.FromDateTime(asked.To.AddTicks(-1).UtcDateTime);
        if (last < first) last = first;
        // A relative range ends at yesterday: today is not over, and a short day would look like the best one.
        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        bool relative = Blank(from) is null && Blank(to) is null;
        bool endedYesterday = relative && last >= today && first < today;
        if (endedYesterday) last = today.AddDays(-1);
        TimeRange days = Whole(first, last);

        JsonObject report = await api.ReportAsync(wf, first, last, cFrom, cTo, g, t, ct).ConfigureAwait(false);

        // The worst period, and its day with the most matches.
        JsonObject? drillDown = report["drillDown"] as JsonObject;
        (DateOnly Start, DateOnly End)? worstPeriod = Period(drillDown?["period"]);
        DateOnly? worstDay = Parse(drillDown?["worstDay"]);

        SubDayOut? subDay = null;
        if (drill && worstDay is { } day)
        {
            subDay = await SubDayAsync(wf, day, report, ct).ConfigureAwait(false);
        }

        string partial = endedYesterday ? " The range ends yesterday: today is not over."
            : last >= today ? " The last day is today, so it is not over yet." : "";
        return new ReportOut(RangeOut.Of(days), report, subDay,
            new ReportLinksOut(await links.Dashboard(wf, days, null, ct).ConfigureAwait(false),
                worstPeriod is { } p ? await links.Dashboard(wf, Whole(p.Start, p.End), null, ct).ConfigureAwait(false) : null,
                worstDay is { } d ? await links.Dashboard(wf, Whole(d, d), null, ct).ConfigureAwait(false) : null),
            WriterNote + partial);
    });

    private async Task<SubDayOut> SubDayAsync(string wf, DateOnly day, JsonObject report, CancellationToken ct)
    {
        TimeRange r = Whole(day, day);
        var charts = new List<SubDayChartOut>();
        RowHistogramDto h = await api.HistogramAsync(new RowFilter(wf, null, null, null, null, null, r.From, r.To), 24, "terminal", 8, ct).ConfigureAwait(false);
        charts.Add(Chart("matches-per-hour", "Matched lines per hour, by terminal", null, null, h));

        // The rules the report flagged, one chart each (rule names are unique per workflow only).
        IEnumerable<(string Workflow, string Rule)> flagged = (report["issues"] as JsonArray ?? [])
            .Select(i => i as JsonObject)
            .Where(i => i?["kind"]?.GetValue<string>() is "rule_failures" or "rule_slow")
            .Select(i => (i!["workflow"]?.GetValue<string>() ?? "", i["subject"]?.GetValue<string>() ?? ""))
            .Where(x => x.Item1.Length > 0 && x.Item2.Length > 0)
            .Distinct().Take(MaxRuleCharts);
        foreach ((string w, string rule) in flagged)
        {
            RowHistogramDto rh = await api.RuleHistogramAsync(w, rule, null, null, r.From, r.To, 24, "outcome", 8, ct).ConfigureAwait(false);
            charts.Add(Chart($"rule-outcomes-per-hour:{w}:{rule}", $"{rule} outcomes per hour", w, rule, rh));
        }
        return new SubDayOut(Iso(day), "The day with the most matches in the worst period, hour by hour, from the row store.", charts);
    }

    private static SubDayChartOut Chart(string id, string title, string? workflow, string? rule, RowHistogramDto h) =>
        new(id, title, workflow, rule, TimeRange.Iso(h.Start), h.BucketSeconds,
            [.. h.Series.Select(s => new SubDaySeriesOut(s.Key, s.Total, RowTools.Peak(h, s.Counts), s.Counts))]);

    private static TimeRange Whole(DateOnly first, DateOnly last) =>
        new(new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            new DateTimeOffset(last.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            first == last ? $"{Iso(first)} (UTC day)" : $"{Iso(first)} to {Iso(last)} (UTC days, both included)");

    private static (DateOnly Start, DateOnly End)? Period(JsonNode? period) =>
        period is JsonObject p && Parse(p["start"]) is { } s && Parse(p["end"]) is { } e ? (s, e) : null;

    private static DateOnly? Parse(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue(out string? s) && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d) ? d : null;

    private static DateOnly? Day(string? value, string name)
    {
        string? s = Blank(value);
        if (s is null) return null;
        return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d)
            ? d : throw new ArgumentException($"'{name}' must be a day, yyyy-MM-dd.");
    }

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
