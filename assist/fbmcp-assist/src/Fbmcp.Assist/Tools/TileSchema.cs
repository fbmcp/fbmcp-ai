// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;

namespace Fbmcp.Assist.Tools;

/// <summary>
/// The <c>propose_tile</c> parameters: fbmcp-c's <c>TileSpec</c> (docs/api/operator.openapi.json in fbmcp-c) plus
/// <c>width</c> (a word; <see cref="Widths"/> turns it into grid columns), with descriptions for the model. A contract test checks the fields and values against fbmcp-c's copy.
/// </summary>
internal static class TileSchema
{
    public static readonly string[] Kinds = ["total", "timeline", "terminals", "categories", "categoryTrend", "attribute", "ruleOutcomes", "ruleDurations", "workflows", "attention", "runs", "agents", "note", "measures", "measureSpread"];
    public static readonly string[] Splits = ["terminal", "workflow", "archive", "file"];
    public static readonly string[] Compares = ["previousPeriod"];
    public static readonly string[] Aggs = ["avg", "min", "max", "last", "n", "sum", "median", "p90"];
    public static readonly string[] Charts = ["number", "bar", "line", "area", "pie", "donut", "spread", "histogram", "heatmap", "table"];

    /// <summary>The model's widths, in columns of fbmcp-c's 12-column dashboard grid.</summary>
    public static readonly IReadOnlyDictionary<string, int> Widths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["third"] = 4,
        ["half"] = 6,
        ["twoThirds"] = 8,
        ["full"] = 12,
    };

    public static JsonElement Parameters { get; } = JsonElement.Parse("""
    {
      "type": "object",
      "properties": {
        "kind": {
          "type": "string",
          "enum": ["total", "timeline", "terminals", "categories", "categoryTrend", "attribute", "ruleOutcomes", "ruleDurations", "workflows", "attention", "runs", "agents", "note", "measures", "measureSpread"],
          "description": "total: one number, the matches in the range, with a daily sparkline (how many, more or less than before). timeline: matches over time (trend, when, per day). terminals: the terminals with the most matches (which, worst). categories: the most frequent values of one category (what kind, most common cause). categoryTrend: the values of one category per day. attribute: a numeric attribute of the matched lines over time (latency, temperature). ruleOutcomes: a business rule's instances over time, one color per outcome (completed, failed, timeout, abandoned). ruleDurations: how long a rule's instances took over time (p50, p95, p99). workflows: every workflow (or the set in workflows) as one row of cells over time, each against its own usual, the most unusual first (which workflows look odd). Status tiles, with no range, terminal or chart: attention: what needs attention now, the last 24 hours against the usual day, worst first; runs: the newest runs and their state; agents: every agent, online or not; note: a text note for the team (the note field), reads no data. Dataset tiles, one workflow required, range optional (none: every row, also rows without a time): measures: a dataset value per value of one dimension field, highest first (average grade per subject, students per school); measureSpread: how one measure's values spread (grade bands, ages)."
        },
        "title": { "type": "string", "description": "1-80 characters, at most 6 words: what is counted and for what, without dates (the tile shows its range). For example 'ATM errors per terminal' or 'Printer faults by kind'." },
        "note": { "type": "string", "description": "Optional, at most 200 characters: one line on what to look at. No numbers: the tile refreshes and they would go stale. Required for kind note: the text, 1-2000 characters." },
        "range": { "type": "string", "description": "today, yesterday, last_week, last_Nd (last_7d, last_30d) or last_Nh (last_24h). UTC. Required, except for attention, runs, agents and note, which take no range, and measures and measureSpread, where it is optional: leave it out to count every row (always for records workflows, which have no time)." },
        "from": { "type": "string", "description": "A fixed start, ISO 8601, only with to and without range." },
        "to": { "type": "string", "description": "A fixed end, exclusive, ISO 8601, only with from." },
        "workflow": { "type": "string", "description": "One workflow id from list_workflows. Leave out for every workflow. Required for ruleOutcomes, ruleDurations, measures and measureSpread. Not for agents or note, and not with workflows." },
        "workflows": { "type": "array", "items": { "type": "string" }, "minItems": 2, "maxItems": 20, "description": "Several workflow ids from list_workflows (2-20, no repeats), to compare or add up those workflows on one tile. Only total, timeline, terminals, workflows, attention and runs. Not with workflow: use workflow for one, and leave both out for every workflow." },
        "rule": { "type": "string", "description": "Required for ruleOutcomes and ruleDurations, and only for them: the rule name from list_rules, with its workflow." },
        "terminal": { "type": "string", "description": "Only this terminal. Not for categories, categoryTrend, measures, measureSpread, attention, runs, agents or note." },
        "compare": { "type": "string", "enum": ["previousPeriod"], "description": "Only total and terminals: compare with the period just before." },
        "by": { "type": "string", "enum": ["terminal", "workflow", "archive", "file"], "description": "Only timeline: one series per terminal, workflow, archive or file." },
        "limit": { "type": "integer", "minimum": 1, "maximum": 20, "description": "Only terminals, categories, workflows, measures (how many, default 10), timeline (most series), attention and runs (how many rows, default 8)." },
        "category": { "type": "string", "description": "Required for categories and categoryTrend: the category name from the workflow." },
        "attr": { "type": "string", "description": "Required for attribute: the numeric attribute name." },
        "agg": { "type": "string", "enum": ["avg", "min", "max", "last", "n", "sum", "median", "p90"], "description": "attribute: the value per time bucket, avg (default), min, max or last. measures: the value per dimension value, avg (default), n (rows), sum, min, max, median or p90; without measure leave it out (the row count)." },
        "measure": { "type": "string", "description": "measures and measureSpread: a field with role measure in the workflow's dataset (list_workflows). Required for measureSpread. Left out of measures: the tile counts rows." },
        "dimension": { "type": "string", "description": "measures and measureSpread: a field with role dimension in the workflow's dataset, or @source. Left out: every row together. Never a personal field." },
        "value": { "type": "string", "description": "Only measureSpread, required with dimension: the dimension value whose spread is drawn (for example Math)." },
        "text": { "type": "string", "description": "Only timeline and attribute: text the log line contains." },
        "chart": {
          "type": "string",
          "enum": ["number", "bar", "line", "area", "pie", "donut", "spread", "histogram", "heatmap", "table"],
          "description": "How to draw the data. Leave out for the kind's usual chart. total: number. timeline, categoryTrend: bar (stacked columns, usual), line, area, pie, donut, histogram, heatmap, table. attribute: line (usual), area, bar, histogram, heatmap, table. ruleOutcomes: bar (usual), line, area, pie, donut, heatmap, table. ruleDurations: line (usual), area, bar, table. terminals, categories: bar (ranked list, usual), pie, donut, histogram, table. workflows: heatmap only. measures: bar (ranked list, usual), spread (each value's average or agg as a dot on a bar from its p10 to its p90; needs measure, and agg not n or sum), table, and pie or donut only for the row count, n or sum. measureSpread: histogram (usual), table. attention, runs, agents, note: leave chart out. pie/donut: each series' or row's share of the sum. histogram: how many days (or terminals) fall in each band of values. heatmap: series by time as shaded cells (best with by=terminal)."
        },
        "width": { "type": "string", "enum": ["third", "half", "twoThirds", "full"], "description": "How much of the dashboard row the tile takes. Default third for total, half for the rest (two half tiles sit side by side); full for a timeline split into many series." }
      },
      "required": ["kind", "title"],
      "additionalProperties": false
    }
    """);
}
