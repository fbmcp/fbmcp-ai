// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Fbmcp.Query.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Query.Tools.ToolSupport;

namespace Fbmcp.Query.Tools;

internal sealed record RuleOut(
    string Workflow, string Name, string? Kind, string? Description, string? Within, IReadOnlyList<string> Steps,
    bool InConfig, bool HasResults);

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
/// Business rules of workflows (fbmcp-c docs/features/rules.md): how long something takes (duration) or whether lines
/// came in order for one transaction (sequence). Answers come from pre-counted rule summaries and per-minute rollups.
/// </summary>
[McpServerToolType]
internal sealed class RuleTools(OperatorClient api, PortalLinks links, TimeProvider clock)
{
    private const string OutcomesNote =
        "Every instance ends completed, failed (a forbidden step was seen or an expected one was missing), timeout " +
        "(the last step did not come in time) or abandoned (the run ended first). Durations are in milliseconds, from " +
        "the first step to the last, of completed and failed instances; percentiles are merged across runs, not averaged.";

    [McpServerTool(Name = "list_rules", Title = "List business rules", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the business rules of a workflow (or of every workflow): duration rules (how long from a start line to " +
        "an end line, for example a card read) and sequence rules (lines in order for one transaction, for example a " +
        "payment). Use it when the user asks how long something takes, whether transactions complete, fail or time out.")]
    public Task<RulesOut> ListRules(
        [Description("Workflow id from list_workflows. Empty: the rules of every workflow.")] string? workflow = null,
        CancellationToken ct = default) => Run(async () =>
    {
        IReadOnlyList<RuleDto> rules = await api.RulesAsync(Blank(workflow), ct).ConfigureAwait(false);
        List<RuleOut> list = [.. rules.Select(r => new RuleOut(
            r.Workflow, r.Name, r.Kind, Truncate(r.Description, 300), r.Within,
            [.. (r.Steps ?? []).Select(s => s.Mode == "required" ? s.Name : $"{s.Name} ({s.Mode})")],
            r.InConfig, r.HasResults))];
        return new RulesOut(list, list.Count == 0
            ? "No rules. Rules are written in a workflow's config (rules section); without them, only matches are counted."
            : "Rule names are unique per workflow only: always pass the workflow with the rule. hasResults false means no " +
              "instance has been reported yet.");
    });

    [McpServerTool(Name = "rule_totals", Title = "Rule instances, outcomes and durations", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Counts a workflow's rule instances over a time range, with their duration percentiles (p50, p95, p99): in " +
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
        [Description("Only this outcome: completed, failed, timeout or abandoned.")] string? outcome = null,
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
            ? "No rule instances in this range. Check list_rules (hasResults) and try a longer range."
            : rows.Count < totals.Count
                ? $"{OutcomesNote} Showing {rows.Count} of {totals.Count} rows; raise limit to see more."
                : OutcomesNote;
        return new RuleTotalsOut(wf, Blank(rule), RangeOut.Of(r), label, totals.Sum(t => t.Count), totals.Count, rows.Count, rows,
            links.Rule(wf, Blank(rule), r, Blank(terminal), o), note);
    });

    [McpServerTool(Name = "rule_durations", Title = "Rule durations over time", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "How long a rule's instances took over time: p50, p95, p99 and the slowest per time bucket (at least a " +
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
            ? "No timed instances in this range."
            : "Only buckets with timed instances are listed. slowest is the bucket with the highest p95. Durations in milliseconds.";
        return new RuleDurationsOut(wf, name, RangeOut.Of(r), (int)d.BucketSeconds, points, slowest, links.Rule(wf, name, r, Blank(terminal)), note);
    });

    [McpServerTool(Name = "rule_outcomes", Title = "Rule outcomes over time", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "How many of a rule's instances started per time bucket (at least a minute), split by outcome (completed, " +
        "failed, timeout, abandoned) or by terminal. Use it for 'when did payments start failing', 'which terminal " +
        "had the failed card reads this morning'. Each series reports its peak bucket.")]
    public Task<RuleOutcomesOut> RuleOutcomes(
        [Description("Workflow id from list_workflows.")] string workflow,
        [Description("Rule name from list_rules.")] string rule,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Split into series by outcome (default) or terminal.")] string splitBy = "outcome",
        [Description("Only this terminal id.")] string? terminal = null,
        [Description("Only this outcome: completed, failed, timeout or abandoned.")] string? outcome = null,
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
            ? "No rule instances in this range. Check list_rules (hasResults) and try a longer range."
            : "Bucket i starts at start + i * bucketSeconds. Counts are instances by the time of their first step. " +
              "A series without a key adds up everything outside the top maxSeries. " + OutcomesNote;
        return new RuleOutcomesOut(wf, name, RangeOut.Of(r), TimeRange.Iso(h.Start), h.BucketSeconds, h.Buckets, h.Total, split,
            series, links.Rule(wf, name, r, Blank(terminal), o), note);
    });

    private static string? Outcome(string? outcome)
    {
        string? o = Blank(outcome)?.ToLowerInvariant();
        return o is null or "completed" or "failed" or "timeout" or "abandoned"
            ? o
            : throw new ArgumentException("'outcome' must be completed, failed, timeout or abandoned.");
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
