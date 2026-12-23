// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using Fbmcp.Query.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Query.Tools.ToolSupport;

namespace Fbmcp.Query.Tools;

internal sealed record RuleOut(
    string Workflow, string Name, string Question, string? Kind, string? Description, string? Watches, string? Within,
    IReadOnlyList<string> Steps, IReadOnlyDictionary<string, string> Outcomes, bool InConfig, bool HasResults);

internal sealed record RulesOut(IReadOnlyList<RuleOut> Rules, string Note);

/// <summary>Duration statistics in whole milliseconds; null without a timed instance.</summary>
internal sealed record DurationsOut(long Timed, long? MinMs, long? AvgMs, long? MaxMs, long? P50Ms, long? P95Ms, long? P99Ms)
{
    public static DurationsOut Of(RuleDurationsDto d) =>
        new(d.Count, Ms(d.Min), Ms(d.Avg), Ms(d.Max), Ms(d.P50), Ms(d.P95), Ms(d.P99));

    private static long? Ms(double? v) => v is { } x ? (long)Math.Round(x) : null;
}

internal sealed record RuleRowOut(
    string Rule, string? Day, string? Terminal, string? Outcome, long Instances, int Runs, DurationsOut Durations);

internal sealed record RuleTotalsOut(
    string Workflow, string? Rule, RangeOut Range, string By, long Instances, int Groups, int Shown,
    IReadOnlyList<RuleRowOut> Rows, string? Link, string Note);

internal sealed record DurationPointOut(string Start, long Timed, long? P50Ms, long? P95Ms, long? P99Ms, long? MaxMs);

internal sealed record RuleDurationsOut(
    string Workflow, string Rule, RangeOut Range, int BucketSeconds, IReadOnlyList<DurationPointOut> Points,
    DurationPointOut? Slowest, string? Link, string Note);

internal sealed record OutcomeSeriesOut(string? Key, long Total, PeakOut? Peak, IReadOnlyList<long> Counts);

internal sealed record RuleOutcomesOut(
    string Workflow, string Rule, RangeOut Range, string Start, int BucketSeconds, int Buckets, long Total, string SplitBy,
    IReadOnlyList<OutcomeSeriesOut> Series, string? Link, string Note);

/// <summary>
/// A rule's numbers in total or for one group. Hours, not milliseconds: they are read out to people.
/// <c>CaseBuckets</c> of <c>WatchedBuckets</c>: how many of the days (hours, months) with data were inside a case.
/// </summary>
internal sealed record RuleGroupOut(
    string? Group, long Cases, IReadOnlyDictionary<string, long> Outcomes, double TotalHours, double ProblemHours, double? MedianHours,
    double? LongestHours, long? CaseBuckets, long? WatchedBuckets, RuleImpactStatsDto? Impact);

internal sealed record RuleCaseOut(
    string Start, string? End, double? Hours, string Outcome, string? Group, string? Terminal, long? RowId, double? Impact,
    double? ImpactFrom, int MissingBuckets, IReadOnlyDictionary<string, string> Values);

internal sealed record RuleResultsOut(
    string Workflow, string Rule, string Question, string? From, string? To, string? Bucket, string? ImpactLabel, string? ImpactUnit,
    RuleGroupOut Total, int GroupCount, IReadOnlyList<RuleGroupOut> Groups, IReadOnlyList<RuleCaseOut> Cases, string? Link, string Note);

/// <summary>
/// Rules of workflows (fbmcp-c docs/features/rules.md): the time between two events (duration), lines in order for one
/// transaction (sequence), or a value outside its limits (condition).
/// </summary>
[McpServerToolType]
internal sealed class RuleTools(OperatorClient api, PortalLinks links, TimeProvider clock)
{
    private const string OutcomesNote =
        "Every case ends completed, failed (a forbidden step was seen or an expected one was missing), timeout (the last " +
        "step did not come in time), abandoned (it started again, or the run ended first) or open (still going when the " +
        "data ends). completed is not always good: list_rules gives each outcome's own words and whether it is a problem. " +
        "Use those words in the answer. Durations are in milliseconds, from " +
        "the first step to the last, of completed and failed cases; percentiles are merged across runs, not averaged.";

    [McpServerTool(Name = "list_rules", Title = "List rules", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the rules of a workflow (or of every workflow), each with the question it answers: duration rules (the time " +
        "between two events, such as an outage), sequence rules (lines in order for one transaction, such as a payment) and " +
        "condition rules (when a value was outside its limits, such as occupancy under 40%). Use it when the user asks when " +
        "something was down, low or unusual, how long it takes, or whether transactions complete.")]
    public Task<RulesOut> ListRules(
        [Description("Workflow id from list_workflows. Empty: the rules of every workflow.")] string? workflow = null,
        CancellationToken ct = default) => Run(async () =>
    {
        IReadOnlyList<RuleDto> rules = await api.RulesAsync(Blank(workflow), ct).ConfigureAwait(false);
        List<RuleOut> list = [.. rules.Select(r => new RuleOut(
            r.Workflow, r.Name, r.Display.Question, r.Kind, Truncate(r.Description, 300), Watches(r.Condition), r.Within,
            [.. (r.Steps ?? []).Select(s => s.Mode == "required" ? s.Name : $"{s.Name} ({s.Mode})")],
            r.Display.Outcomes.Where(o => !o.Value.Hide).ToDictionary(o => o.Key, o => $"{o.Value.Label} ({o.Value.Tone})"),
            r.InConfig, r.HasResults))];
        return new RulesOut(list, list.Count == 0
            ? "No rules. Rules are written in a workflow's config (rules section); without them, only events are counted."
            : "Rule names are unique per workflow only: always pass the workflow with the rule. question is the title people " +
              "see: name rules by it. hasResults false means no case has been found yet. rule_results reads one rule's answer.");
    });

    [McpServerTool(Name = "rule_results", Title = "One rule's answer", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "One rule's answer: how many cases, how long they lasted, per group (such as a hotel or a terminal), what they cost " +
        "or changed (impact), and the newest cases with their dates. Use it first for any question a rule from list_rules " +
        "answers: 'when were we quiet', 'which terminal was down longest', 'do incidents repeat'. Works for every kind of rule.")]
    public Task<RuleResultsOut> RuleResults(
        [Description("Workflow id from list_workflows.")] string workflow,
        [Description("Rule name from list_rules.")] string rule,
        [Description(TimeRange.RangeHelp + " Empty here: everything stored.")] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Only this terminal id.")] string? terminal = null,
        [Description("Most groups, 1-50 (default 10), the most affected first.")] int groups = 10,
        [Description("Most cases to list, 1-50 (default 10), the newest first. The totals always count every case.")] int cases = 10,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Blank(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        string name = Blank(rule) ?? throw new ArgumentException("'rule' is required. Call list_rules to find it.");
        int g = Clamp(groups, 1, 50, "groups");
        int c = Clamp(cases, 1, 50, "cases");
        TimeRange? r = Blank(range) is null && Blank(from) is null && Blank(to) is null ? null : TimeRange.Resolve(range, from, to, clock);
        RuleDto about = (await api.RulesAsync(wf, ct).ConfigureAwait(false)).FirstOrDefault(x => x.Name == name)
            ?? throw new ArgumentException($"'{name}' is not a rule of '{wf}'. Call list_rules to find it.");
        RuleResultDto a = await api.RuleResultsAsync(wf, name, Blank(terminal), null, r?.From, r?.To, c, g, ct).ConfigureAwait(false);

        RuleDisplayDto d = about.Display;
        string Words(string outcome) => d.Outcomes.TryGetValue(outcome, out RuleOutcomeDto? o) ? o.Label : outcome;
        RuleGroupOut Group(RuleGroupDto x) => new(
            x.Key, x.Cases, x.Outcomes.ToDictionary(o => Words(o.Key) is var w && d.Outcomes.Values.Count(v => v.Label == w) > 1 ? $"{w} ({o.Key})" : w, o => o.Value),
            Hours(x.TotalMs) ?? 0, Hours(x.BadMs) ?? 0, Hours(x.MedianMs), Hours(x.MaxMs), x.CaseBuckets, x.WatchedBuckets, x.Impact);
        List<RuleCaseOut> list = [.. a.Items.Select(x => new RuleCaseOut(
            TimeRange.Iso(x.Start), x.End is { } e ? TimeRange.Iso(e) : null, Hours(x.DurationMs), Words(x.Outcome), x.Group, x.Terminal,
            x.RowId, x.Impact, x.ImpactFrom, x.Missing, x.Values))];
        string note = a.Total.Cases == 0
            ? $"No {d.CaseMany} in this range. " + (about.HasResults ? "" : "Nothing has been found by this rule yet.")
            : $"Call the cases {d.CaseMany}. " +
              "A case with no end was still going when the data ends, so its length is a minimum. " +
              "missingBuckets are days (hours, months) without data inside a case: say so, never count them as zero. " +
              "Give counts, not only percentages, when a group has few cases. A rule shows what happened together, never why.";
        return new RuleResultsOut(wf, name, d.Question, a.From is { } f0 ? TimeRange.Iso(f0) : null, a.To is { } t0 ? TimeRange.Iso(t0) : null,
            about.Condition?.Bucket, d.Impact?.Label, d.Impact?.Unit, Group(a.Total), a.GroupCount, [.. a.Groups.Select(Group)], list,
            r is null ? null : await links.Dashboard(wf, r, Blank(terminal), ct).ConfigureAwait(false), note.Trim());
    });

    [McpServerTool(Name = "rule_totals", Title = "Rule cases, outcomes and durations", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Counts what a workflow's rules found over a time range, with duration percentiles (p50, p95, p99): in " +
        "total, or per outcome, terminal or UTC day. Use it for 'how many payments failed', 'how long does a card read " +
        "take', 'which terminals are slowest'. Fast: reads pre-counted summaries.")]
    public Task<RuleTotalsOut> RuleTotals(
        [Description("Workflow id from list_workflows.")] string workflow,
        [Description("Rule name from list_rules. Empty: every rule of the workflow, one row per rule.")] string? rule = null,
        [Description("How to group: total (default), outcome, terminal, day, or two joined by a comma (terminal,outcome).")] string by = "total",
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Only this terminal id.")] string? terminal = null,
        [Description("Only this outcome: completed, failed, timeout, abandoned or open.")] string? outcome = null,
        [Description("Most rows to return, 1-500 (default 50). Highest counts first, days in order.")] int limit = 50,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Blank(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        int max = Clamp(limit, 1, 500, "limit");
        string[] parts = [.. (Blank(by)?.ToLowerInvariant() ?? "total")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => p is not ("total" or "none"))];
        if (parts.Any(p => p is not ("outcome" or "terminal" or "day")) || parts.Length > 2)
        {
            throw new ArgumentException("'by' must be total, outcome, terminal, day, or two of them joined by a comma.");
        }
        string? o = Outcome(outcome);
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        IReadOnlyList<RuleTotalDto> totals = await api.RuleTotalsAsync(
            wf, Blank(rule), Blank(terminal), o, r.From, r.To, string.Join(',', parts), ct).ConfigureAwait(false);

        IEnumerable<RuleTotalDto> ordered = parts.Contains("day")
            ? totals.OrderBy(t => t.Day ?? "", StringComparer.Ordinal).ThenByDescending(t => t.Count)
            : totals.OrderByDescending(t => t.Count).ThenBy(t => t.Rule, StringComparer.Ordinal).ThenBy(t => t.Terminal ?? "", StringComparer.Ordinal);
        List<RuleRowOut> rows = [.. ordered.Take(max).Select(t => new RuleRowOut(
            t.Rule, t.Day, t.Terminal, t.Outcome, t.Count, t.Runs, DurationsOut.Of(t.Durations)))];
        string label = parts.Length == 0 ? "total" : string.Join(',', parts);
        string note = totals.Count == 0
            ? "No rule found anything in this range. Check list_rules (hasResults) and try a longer range."
            : rows.Count < totals.Count
                ? $"{OutcomesNote} Showing {rows.Count} of {totals.Count} rows; raise limit to see more."
                : OutcomesNote;
        return new RuleTotalsOut(wf, Blank(rule), RangeOut.Of(r), label, totals.Sum(t => t.Count), totals.Count, rows.Count, rows,
            await links.Dashboard(wf, r, Blank(terminal), ct).ConfigureAwait(false), note);
    });

    [McpServerTool(Name = "rule_durations", Title = "Rule durations over time", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "How long a rule's cases took over time: p50, p95, p99 and the slowest per time bucket (at least a " +
        "minute). Use it for 'is the card read getting slower', 'when were payments slow'.")]
    public Task<RuleDurationsOut> RuleDurations(
        [Description("Workflow id from list_workflows.")] string workflow,
        [Description("Rule name from list_rules.")] string rule,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Only this terminal id.")] string? terminal = null,
        [Description("At most this many buckets, 1-500 (default 48); fbmcp-c picks a round width of at least a minute.")] int buckets = 48,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Blank(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        string name = Blank(rule) ?? throw new ArgumentException("'rule' is required. Call list_rules to find it.");
        int n = Clamp(buckets, 1, 500, "buckets");
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        RuleDurationSeriesDto d = await api.RuleDurationsAsync(wf, name, Blank(terminal), null, r.From, r.To, n, ct).ConfigureAwait(false);

        var points = new List<DurationPointOut>();
        for (int i = 0; i < d.Points.Count; i++)
        {
            RuleDurationsDto p = d.Points[i];
            if (p.Count == 0)
            {
                continue;
            }
            DurationsOut s = DurationsOut.Of(p);
            points.Add(new DurationPointOut(TimeRange.Iso(d.Start.AddSeconds(i * d.BucketSeconds)), s.Timed, s.P50Ms, s.P95Ms, s.P99Ms, s.MaxMs));
        }
        DurationPointOut? slowest = points.OrderByDescending(p => p.P95Ms ?? 0).FirstOrDefault();
        string note = points.Count == 0
            ? "No case with a length in this range."
            : "Only buckets with a case that has a length are listed. slowest is the bucket with the highest p95. Durations in milliseconds.";
        return new RuleDurationsOut(wf, name, RangeOut.Of(r), (int)d.BucketSeconds, points, slowest, await links.Dashboard(wf, r, Blank(terminal), ct).ConfigureAwait(false), note);
    });

    [McpServerTool(Name = "rule_outcomes", Title = "Rule outcomes over time", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "How many of a rule's cases started per time bucket (at least a minute), split by outcome (completed, " +
        "failed, timeout, abandoned, open) or by terminal. Use it for 'when did payments start failing', 'which terminal " +
        "had the failed card reads this morning'. Each series reports its peak bucket.")]
    public Task<RuleOutcomesOut> RuleOutcomes(
        [Description("Workflow id from list_workflows.")] string workflow,
        [Description("Rule name from list_rules.")] string rule,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Split into series by outcome (default) or terminal.")] string splitBy = "outcome",
        [Description("Only this terminal id.")] string? terminal = null,
        [Description("Only this outcome: completed, failed, timeout, abandoned or open.")] string? outcome = null,
        [Description("At most this many buckets, 1-500 (default 48); fbmcp-c picks a round width of at least a minute.")] int buckets = 48,
        [Description("Most series, 1-20 (default 8). Smaller ones are added up into one series with a null key.")] int maxSeries = 8,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Blank(workflow) ?? throw new ArgumentException("'workflow' is required. Call list_workflows to find it.");
        string name = Blank(rule) ?? throw new ArgumentException("'rule' is required. Call list_rules to find it.");
        int n = Clamp(buckets, 1, 500, "buckets");
        int s = Clamp(maxSeries, 1, 20, "maxSeries");
        string split = Blank(splitBy)?.ToLowerInvariant() ?? "outcome";
        if (split is not ("outcome" or "terminal"))
        {
            throw new ArgumentException("'splitBy' must be outcome or terminal.");
        }
        string? o = Outcome(outcome);
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        RowHistogramDto h = await api.RuleHistogramAsync(wf, name, Blank(terminal), o, r.From, r.To, n, split, s, ct).ConfigureAwait(false);

        List<OutcomeSeriesOut> series = [.. h.Series.Select(x => new OutcomeSeriesOut(x.Key, x.Total, Peak(h, x.Counts), x.Counts))];
        string note = h.Total == 0
            ? "No rule found anything in this range. Check list_rules (hasResults) and try a longer range."
            : "Bucket i starts at start + i * bucketSeconds. Counts are cases by the time they started. " +
              "A series without a key adds up everything outside the top maxSeries. " + OutcomesNote;
        return new RuleOutcomesOut(wf, name, RangeOut.Of(r), TimeRange.Iso(h.Start), h.BucketSeconds, h.Buckets, h.Total, split,
            series, await links.Dashboard(wf, r, Blank(terminal), ct).ConfigureAwait(false), note);
    });

    private static double? Hours(long? ms) => ms is { } v ? Math.Round(v / 3_600_000.0, 2) : null;

    /// <summary>What a condition rule watches, in words: "avg occupancy per day, by property_id, below 0.4 until above 0.7".</summary>
    private static string? Watches(RuleConditionDto? c)
    {
        if (c is null)
        {
            return null;
        }
        string Limit(RuleLimitDto l) => string.Create(CultureInfo.InvariantCulture, $"{l.Op} {l.Value}") + l.CompareTo switch
        {
            "usual" => " times its usual",
            "lastYear" => " times the same dates last year",
            _ => "",
        };
        string what = c.Field is null ? "number of records" : $"{c.Agg} {c.Field}";
        return $"{what} per {c.Bucket}" + (c.By is null ? "" : $", by {c.By}") + $", {Limit(c.Start)}" +
            (c.End is null ? "" : $" until {Limit(c.End)}") + (c.MinBuckets > 1 ? $", at least {c.MinBuckets} {c.Bucket}s" : "");
    }

    private static string? Outcome(string? outcome)
    {
        string? o = Blank(outcome)?.ToLowerInvariant();
        return o is null or "completed" or "failed" or "timeout" or "abandoned" or "open"
            ? o
            : throw new ArgumentException("'outcome' must be completed, failed, timeout, abandoned or open.");
    }

    private static PeakOut? Peak(RowHistogramDto h, IReadOnlyList<long> counts)
    {
        int best = -1;
        for (int i = 0; i < counts.Count; i++)
        {
            if (counts[i] > 0 && (best < 0 || counts[i] > counts[best]))
            {
                best = i;
            }
        }
        return best < 0 ? null : new PeakOut(TimeRange.Iso(h.Start.AddSeconds((double)best * h.BucketSeconds)), counts[best]);
    }
}
