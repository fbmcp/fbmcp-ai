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
    public static readonly string[] Kinds = ["total", "timeline", "terminals", "categories", "categoryTrend", "attribute", "ruleOutcomes", "ruleDurations", "workflows", "attention", "runs", "agents", "note", "measures", "measureSpread", "query", "pace"];
    public static readonly string[] Splits = ["terminal", "workflow", "archive", "file"];
    public static readonly string[] Compares = ["previousPeriod", "samePeriodLastYear"];
    public static readonly string[] Aggs = ["avg", "min", "max", "last", "n", "sum", "median", "p90", "ratio"];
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
          "enum": ["total", "timeline", "terminals", "categories", "categoryTrend", "attribute", "ruleOutcomes", "ruleDurations", "workflows", "attention", "runs", "agents", "note", "measures", "measureSpread", "query", "pace"],
          "description": "total: one number, the events in the range, with a daily sparkline. timeline: events over time. terminals: the sources/terminals with the most events. categories: the most frequent values of one category. categoryTrend: the values of one category per day. attribute: a numeric attribute over time (supports agg avg, sum, min, max, last and optional seriesBy). ruleOutcomes: how often a duration or sequence rule found something over time, by result. ruleDurations: how long its cases took over time. workflows: every workflow (or workflows set) over time against its usual. Status tiles: attention, runs, agents, note. Dataset tiles: measures (value per dimension), measureSpread (value bands). query: arbitrary multi-dimensional analytical query (count/sum/avg/min/max/median/p90) with filters and 0-2 groupBy dimensions across any timed or dateless workflow. pace: a measure as it stands now against how it stood lookbackDays ago (booking pace); needs workflow."
        },
        "title": { "type": "string", "description": "1-80 characters, at most 6 words: what is counted and for what, without dates." },
        "note": { "type": "string", "description": "Optional, at most 200 characters: one line on what to look at. No numbers. Required for kind note (1-2000 chars)." },
        "range": { "type": "string", "description": "today, yesterday, last_week, last_Nd (last_7d, last_30d) or last_Nh (last_24h). UTC. Optional on measures, measureSpread and query (leave out for dateless datasets or all rows)." },
        "from": { "type": "string", "description": "A fixed start, ISO 8601, only with to and without range." },
        "to": { "type": "string", "description": "A fixed end, exclusive, ISO 8601, only with from." },
        "workflow": { "type": "string", "description": "One workflow id from list_workflows. Leave out for every workflow. Required for ruleOutcomes, ruleDurations, measures and measureSpread. Allowed on query." },
        "workflows": { "type": "array", "items": { "type": "string" }, "minItems": 2, "maxItems": 20, "description": "Several workflow ids from list_workflows (2-20, no repeats), on total, timeline, terminals, workflows, attention, runs, or query." },
        "rule": { "type": "string", "description": "Required for ruleOutcomes and ruleDurations: the rule name from list_rules, with its workflow. Never a condition rule: it has its own section on the dashboard." },
        "terminal": { "type": "string", "description": "Only this terminal/source. Not for categories, categoryTrend, measures, measureSpread, query (use filters instead), attention, runs, agents or note." },
        "compare": { "type": "string", "enum": ["previousPeriod", "samePeriodLastYear"], "description": "Only total and terminals: compare with the period just before, or with the same dates a year earlier." },
        "by": { "type": "string", "enum": ["terminal", "workflow", "archive", "file"], "description": "Only timeline: one series per terminal, workflow, archive or file." },
        "limit": { "type": "integer", "minimum": 1, "maximum": 20, "description": "Only terminals, categories, workflows, measures, query (how many, default 10), timeline, attention and runs (default 8)." },
        "category": { "type": "string", "description": "Required for categories and categoryTrend: the category name from the workflow." },
        "attr": { "type": "string", "description": "Required for attribute: the numeric attribute name." },
        "agg": { "type": "string", "enum": ["avg", "min", "max", "last", "n", "sum", "median", "p90", "ratio"], "description": "attribute: avg (default), sum, min, max or last. measures/query: n (rows), sum, avg (default), min, max, median or p90. query also: ratio (sum of measure / sum of denominator, for rates such as occupancy)." },
        "lookbackDays": { "type": "integer", "minimum": 1, "maximum": 366, "description": "Only pace: how many days back to compare with (default 30)." },
        "measure": { "type": "string", "description": "measures, measureSpread and query: a numeric measure field of the workflow's dataset. Empty counts rows." },
        "denominator": { "type": "string", "description": "Only query with agg ratio, and then required: the measure field to divide by." },
        "dimension": { "type": "string", "description": "measures, measureSpread and query: a dimension field or @source. Never a personal field." },
        "dimensionWorkflow": { "type": "string", "description": "measures/query: a second workflow sharing dataset.subject.field whose dimension groups workflow's measure." },
        "dimension2": { "type": "string", "description": "measures/query: a second dimension field (never @source) for a two-factor grid." },
        "dimension2Workflow": { "type": "string", "description": "Only with dimension2: the workflow that holds it when not workflow." },
        "top": { "type": "integer", "minimum": 1, "maximum": 100, "description": "measures/query: compare the top N subjects by measure across a dimension against everyone." },
        "value": { "type": "string", "description": "Only measureSpread, required with dimension: the dimension value whose spread is drawn." },
        "text": { "type": "string", "description": "Only timeline and attribute: text the raw line contains." },
        "filters": {
          "type": "array",
          "maxItems": 10,
          "description": "Optional row/dimension filters for timeline, attribute, measures, measureSpread and query. Personal fields are refused.",
          "items": {
            "type": "object",
            "properties": {
              "field": { "type": "string" },
              "op": { "type": "string", "enum": ["eq", "neq", "in", "contains", "range", "isNull", "notNull"] },
              "value": { "type": "string" },
              "values": { "type": "array", "items": { "type": "string" } },
              "min": { "type": "number" },
              "max": { "type": "number" },
              "workflow": { "type": "string" }
            },
            "required": ["field", "op"]
          }
        },
        "seriesBy": { "type": "string", "description": "Only attribute: split the time series by a dimension attribute or @source (top 12 series). Never a personal field." },
        "groupBy": { "type": "array", "items": { "type": "string" }, "maxItems": 2, "description": "Only query: 0-2 dimensions to group by (field names, @source, or @time). Never a personal field." },
        "thresholds": {
          "type": "object",
          "description": "Only attention and workflows, and only when the user asks for other limits: used instead of each workflow's own. A workflows tile takes only eventsRatio and eventsMinExtra.",
          "properties": {
            "eventsRatio": { "type": "number", "minimum": 1 },
            "eventsMinExtra": { "type": "number", "minimum": 0 },
            "terminalRatio": { "type": "number", "minimum": 1 },
            "terminalMinExtra": { "type": "number", "minimum": 0 },
            "failRatio": { "type": "number", "minimum": 1 },
            "failMin": { "type": "number", "minimum": 0 },
            "slowRatio": { "type": "number", "minimum": 1 },
            "slowMin": { "type": "number", "minimum": 0 }
          },
          "additionalProperties": false
        },
        "chart": {
          "type": "string",
          "enum": ["number", "bar", "line", "area", "pie", "donut", "spread", "histogram", "heatmap", "table"],
          "description": "How to draw the data. Leave out for the kind's usual chart."
        },
        "width": { "type": "string", "enum": ["third", "half", "twoThirds", "full"], "description": "How much of the dashboard row the tile takes." }
      },
      "required": ["kind", "title"],
      "additionalProperties": false
    }
    """);
}
