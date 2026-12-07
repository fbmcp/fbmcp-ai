// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Fbmcp.Query.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Query.Tools.ToolSupport;

namespace Fbmcp.Query.Tools;

/// <summary>Why a workflow looks unusual. <c>Score</c> sorts them: how many times the usual value it is.</summary>
internal sealed record SignalOut(string Kind, string Text, double Score, string? Terminal = null, string? Rule = null);

internal sealed record RuleNowOut(
    string Rule, string? Kind, long Last24h, long Failures24h, double? FailShare24h, double? UsualFailShare, long? P95Ms24h, long? UsualP95Ms);

internal sealed record WorkflowNowOut(
    string Workflow, string? Description, long Last24h, double UsualDay, double? TimesUsual, string? NewestData,
    IReadOnlyList<SignalOut> Signals, IReadOnlyList<RuleNowOut> Rules, JsonObject? Thresholds);

internal sealed record OverviewOut(
    string At, bool CountedBackFromNewestData, int BaselineDays, int Workflows, IReadOnlyList<WorkflowNowOut> Unusual,
    IReadOnlyList<WorkflowNowOut> AsUsual, string? Link, string Note);

/// <summary>
/// The portal's Overview as one answer: which workflows look unusual in the last 24 hours against their usual day, and
/// why. fbmcp-c gathers the numbers (<c>GET /overview</c>); the signals follow daph's <c>overview/attention.ts</c>, with
/// each workflow's threshold overrides.
/// </summary>
[McpServerToolType]
internal sealed class OverviewTools(OperatorClient api, PortalLinks links, TimeProvider clock)
{
    /// <summary>Newer data than this counts as live: the 24 hours end now. Older data moves them to its end (daph's LIVE_SLACK).</summary>
    private static readonly TimeSpan LiveSlack = TimeSpan.FromHours(1);

    /// <summary>The share of a workflow's extra events one terminal must hold to be named (daph's TERMINAL_SHARE).</summary>
    private const double TerminalShare = 0.5;

    [McpServerTool(Name = "workflow_overview", Title = "Which workflows look unusual", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Compares the last 24 hours of every workflow (or one) with its usual day (the average of the days before) and " +
        "lists the ones that look unusual, worst first, with the reasons: far more events than usual, one terminal far " +
        "above its own usual day, rule flows failing more often, or rule flows slower (p95). Use it first for 'is " +
        "anything wrong', 'what needs attention' or 'anything unusual today'. Fast: one request.")]
    public Task<OverviewOut> WorkflowOverview(
        [Description("Only this workflow id. Empty: every workflow.")] string? workflow = null,
        [Description(
            "The end of the 24 hours, ISO 8601. Empty: now, or the newest data when it is more than an hour old (a feed " +
            "that stopped, or old archives), like the portal.")] string? at = null,
        CancellationToken ct = default) => Run(async () =>
    {
        string? wf = Blank(workflow);
        DateTimeOffset? end = Blank(at) is { } a ? TimeRange.Resolve(null, null, a, clock).To : null;
        OverviewDto o = await api.OverviewAsync(end, wf, ct).ConfigureAwait(false);
        bool moved = false;
        if (end is null && Newest(o) is { } newest && newest < clock.GetUtcNow() - LiveSlack)
        {
            // Old data: count back from it, so "the last 24 hours" are not empty days after the feed stopped.
            o = await api.OverviewAsync(newest.AddSeconds(1), wf, ct).ConfigureAwait(false);
            moved = true;
        }

        List<WorkflowNowOut> all = [.. o.Workflows.Select(Numbers)];
        List<WorkflowNowOut> unusual = [.. all.Where(w => w.Signals.Count > 0).OrderByDescending(w => w.Signals[0].Score)];
        List<WorkflowNowOut> usual = [.. all.Where(w => w.Signals.Count == 0).OrderByDescending(w => w.Last24h)];
        string when = moved
            ? $"The newest data is older than an hour, so the 24 hours end at it ({TimeRange.Iso(o.At)}), not now. "
            : "";
        return new OverviewOut(TimeRange.Iso(o.At), moved, o.BaselineDays, all.Count, unusual, usual, links.Overview(),
            when + "usualDay is the average of the baseline days before the 24 hours. A workflow is unusual when a signal " +
            "passes its thresholds (the portal's defaults, or the workflow's own in thresholds): events at least 2x the " +
            "usual day and 100 more; a terminal at least 4x its usual day and 200 more; failed and timed-out flows at " +
            "least 2x their usual share and 20 or more; p95 at least 1.5x the usual p95 over 20 or more timed flows. " +
            "Agents offline and failed runs are not here: see list_agents and list_runs.");
    });

    private static DateTimeOffset? Newest(OverviewDto o) =>
        o.Workflows.Select(w => w.LastTs).Where(t => t is not null).Max();

    private static WorkflowNowOut Numbers(OverviewWorkflowDto w)
    {
        Thresholds t = Thresholds.Of(w.Thresholds);
        double usual = w.Days.Count == 0 ? 0 : w.Days.Average(d => (double)d.Matched);
        int days = Math.Max(1, w.Days.Count);
        var signals = new List<SignalOut>();

        // Events far above the usual day, naming the terminal that holds most of the extra.
        double extra = w.Last24h - usual;
        string? named = null;
        if (usual > 0 && w.Last24h >= t.EventsRatio * usual && extra >= t.EventsMinExtra)
        {
            (string Terminal, double Extra)? top = w.Terminals24h
                .Select(x => (x.Terminal, Extra: x.Count - Baseline(w, x.Terminal) / days))
                .OrderByDescending(x => x.Extra).Cast<(string, double)?>().FirstOrDefault();
            if (top is { } tt && tt.Extra > TerminalShare * extra)
            {
                named = tt.Terminal;
            }
            double ratio = w.Last24h / usual;
            signals.Add(new SignalOut("events",
                $"{Times(ratio)} the usual events: {w.Last24h} in 24 hours, usually {Num(usual)} a day" + (named is null ? "" : $", mostly {named}"),
                ratio, named));
        }

        // Terminals far above their own usual day.
        foreach (OverviewTerminalDto x in w.Terminals24h)
        {
            if (x.Terminal == named)
            {
                continue;
            }
            double tUsual = Baseline(w, x.Terminal) / days;
            if (x.Count - tUsual < t.TerminalMinExtra || (tUsual > 0 && x.Count < t.TerminalRatio * tUsual))
            {
                continue;
            }
            double ratio = tUsual > 0 ? x.Count / tUsual : t.TerminalRatio * 2;
            signals.Add(new SignalOut("terminal",
                tUsual > 0
                    ? $"{x.Terminal}: {Times(ratio)} its usual events ({x.Count} in 24 hours, usually {Num(tUsual)} a day)"
                    : $"{x.Terminal}: {x.Count} events in 24 hours, where there usually are none",
                ratio, x.Terminal));
        }

        // Rule flows that fail more often, or take longer, than usual.
        var rules = new List<RuleNowOut>();
        foreach (OverviewRuleDto r in w.Rules)
        {
            OverviewRuleWindowDto now = r.Last24h;
            OverviewRuleWindowDto b = r.Baseline;
            double? share = now.Count > 0 ? (double)now.Failures / now.Count : null;
            double? usualShare = b.Count > 0 ? (double)b.Failures / b.Count : null;
            rules.Add(new RuleNowOut(r.Rule, r.Kind, now.Count, now.Failures, Round(share), Round(usualShare), now.P95, b.P95));

            if (share is { } s && now.Failures >= t.FailMin && (usualShare is not > 0 || s >= t.FailRatio * usualShare.Value))
            {
                string what = now.Failed == 0 ? "timed out" : now.Failed == now.Failures ? "failed" : "failed or timed out";
                double score = usualShare is > 0 ? s / usualShare.Value : t.FailRatio * 2;
                signals.Add(new SignalOut("failures",
                    $"{r.Rule}: {Pct(s)} {what} ({now.Failures} of {now.Count})" + (usualShare is > 0 ? $", usually {Pct(usualShare.Value)}" : ", usually none"),
                    score, Rule: r.Rule));
            }
            if (now.P95 is { } p95 && b.P95 is > 0 && now.Timed >= t.SlowMin && (double)p95 / b.P95.Value >= t.SlowRatio)
            {
                double ratio = (double)p95 / b.P95.Value;
                signals.Add(new SignalOut("slow",
                    $"{r.Rule}: 95% of flows took up to {p95} ms, usually up to {b.P95} ms ({Times(ratio)})", ratio, Rule: r.Rule));
            }
        }

        signals.Sort((x, y) => y.Score.CompareTo(x.Score));
        return new WorkflowNowOut(w.Workflow, w.Description, w.Last24h, Math.Round(usual, 1),
            usual > 0 ? Math.Round(w.Last24h / usual, 2) : null, w.LastTs is { } l ? TimeRange.Iso(l) : null,
            [.. signals.Select(x => x with { Score = Math.Round(x.Score, 2) })], rules, w.Thresholds);
    }

    private static double Baseline(OverviewWorkflowDto w, string terminal) =>
        w.TerminalBaseline.FirstOrDefault(b => b.Terminal == terminal)?.Count ?? 0;

    private static double? Round(double? v) => v is { } x ? Math.Round(x, 4) : null;

    private static string Times(double ratio) => ratio.ToString("0.#", CultureInfo.InvariantCulture) + "x";

    private static string Num(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Pct(double share) => (share * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";

    /// <summary>The attention thresholds: daph's defaults (overview/attention.ts), each overridable per workflow.</summary>
    private sealed record Thresholds(
        double EventsRatio, double EventsMinExtra, double TerminalRatio, double TerminalMinExtra,
        double FailRatio, double FailMin, double SlowRatio, double SlowMin)
    {
        public static Thresholds Of(JsonObject? o) => new(
            Get(o, "eventsRatio", 2), Get(o, "eventsMinExtra", 100), Get(o, "terminalRatio", 4), Get(o, "terminalMinExtra", 200),
            Get(o, "failRatio", 2), Get(o, "failMin", 20), Get(o, "slowRatio", 1.5), Get(o, "slowMin", 20));

        private static double Get(JsonObject? o, string key, double fallback) =>
            o?[key] is JsonValue v && v.TryGetValue(out double d) && double.IsFinite(d) ? d : fallback;
    }
}
