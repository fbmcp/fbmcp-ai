# Tools

All tools are read-only and idempotent. Every tool that takes a time range accepts `range`, `from` and `to` (see the README) and repeats the resolved range in its answer.

For "is anything wrong" or "what needs attention", start with `workflow_overview`. Otherwise start with `list_workflows`, then prefer the pre-counted tools (`count_matches`, `top_categories`, `category_trend`, `measure_stats`). They read small tables. The row tools read the segment store and are slower.

**Sets of workflows.** `workflow` may list several ids separated by commas (`xfs-dispense,xfs-deposit`): fbmcp-c counts rows of any of them. This works in `count_matches`, `top_categories`, `category_trend` and the row tools. The rule tools take one workflow, because rule names are unique per workflow only.

## Links to daph

With `Mcp:PortalUrl` set, answers carry a `link` to the same view in daph, so a person can check them. Code: `src/Fbmcp.Query/Tools/PortalLinks.cs`.

- **Which dashboard.** `/w/{slug}`, the workspace of the workflows asked. Workflows with the same `dataset.dashboard.title` share a workspace; a workflow without a title is its own. The slug comes from that title or id, as in daph's `workspace-resolver.ts`. This reads the workflow list once more per answer.
- **What it shows.** The same dates (`from`, `to`, or `range=all` for `anyTime`), workflows (`wf`) and terminal. The terminal is `entity` in monitoring workspaces and in financial ones whose symbol is the source (slot `symbol` is `@source`). Elsewhere it is a filter on `@source` (`f`), which some dashboard charts leave out: other financial dashboards ignore it and hotel dashboards use it in part. Look closer always applies it.
- **Charts and rows.** `match_timeline`, `search_rows`, `measure_stats` and `top_categories` also open Look closer with the same question (`look`, `m`, `agg`, `dim`, `dim2`, `flt`, `lq`). A category that is not also a dataset field with role `dimension` or `id` opens only the dashboard. With `text`, Look closer searches its list of records; its chart still counts all of them.
- **Not in a link.** The rule and outcome of the rule tools, and the `archive` and `file` filters: daph has no parameter for them.
- **Otherwise `/workspaces`.** `workflow_overview` links there. So does every answer whose workflows are not all in one workspace, or when the workflow list cannot be read.

## Overview

### `workflow_overview`

The portal's Overview in one answer (`GET /api/v1/overview`). Each workflow's last 24 hours are compared with its usual day (the average of the baseline days before them). `unusual` lists the workflows with at least one signal, worst first; `asUsual` lists the rest.

| Signal | When |
|---|---|
| `events` | The 24 hours have at least `eventsRatio` (2) times the usual day and `eventsMinExtra` (100) more. Names the terminal (`terminal`) that holds more than half of the extra |
| `terminal` | A terminal has at least `terminalRatio` (4) times its own usual day and `terminalMinExtra` (200) more |
| `failures` | The share of cases a rule calls a problem is at least `failRatio` (2) times its usual share, with at least `failMin` (20) of them. When every case is a problem (an outage), the time they lasted is at least `failRatio` times the usual time a day |
| `slow` | A rule's p95 is at least `slowRatio` (1.5) times its usual p95, over at least `slowMin` (20) cases with a length |

The numbers in brackets are the defaults; a workflow's own `thresholds` override them. These are the rules of daph's `overview/attention.ts`. Agents offline and failed runs are not signals here: use `list_agents` and `list_runs`.

| Argument | Meaning |
|---|---|
| `workflow` | Only this workflow. Empty: every workflow |
| `at` | The end of the 24 hours. Empty: now, or, when the newest data is more than an hour old, the second after it (`countedBackFromNewestData` is then true), like the portal |

## Reports

### `build_report`

A top-down report of whole UTC days, built by fbmcp-c from pre-counted tables (`GET /api/v1/reports`, see fbmcp-c's
`docs/features/reports.md`). Use it for "a report of last month", "weekly report", "how did November go". Code:
`src/Fbmcp.Query/Tools/ReportTools.cs`.

| Argument | Meaning |
|---|---|
| `workflow` | Required. One id, or several separated by commas |
| `range`, `from`, `to` | As in the other tools, then widened to whole UTC days. A date alone in `to` includes that day. A relative `range` ends yesterday, because today is not over (unless it is only `today`) |
| `compareFrom`, `compareTo` | Days to compare with (`yyyy-MM-dd`, both included), both or neither. Default: as many days right before the range |
| `granularity` | `auto` (default), `day`, `week` or `month` |
| `top` | Terminals and category values per list, 1-50, default 10 |
| `drill` | Also chart the worst day hour by hour. Default false |

The answer has these fields:

- `range`: the whole days used.
- `report`: fbmcp-c's report, passed through unchanged. It holds the summary, coverage, periods, drill-down, issues, top categories, terminals, charts with facts, and notes.
- `links`: the workspace dashboard in daph for the range, the worst period and the worst day.
- `note`: how to write the report top-down without working out numbers of its own. It also says when the range was ended at yesterday, or when its last day is today and not over yet.

With `drill`:

- The tool picks the worst single day. That is the worst period when it is one day, or else the worst day inside it.
- It reads that day hour by hour from the row store:
  - matched lines per terminal (`/rows/histogram`, 24 buckets, top 8 terminals);
  - the outcomes per hour of each rule the report flagged (`/rules/histogram`, at most 5 rules).
- These calls are slower than the report itself.

## Pre-counted (summaries and categories)

### `list_workflows`

All workflows with `id`, `description`, `latestRevision`, `categories` (category names, for `top_categories`), `summaryGroupBy`, `thresholds` (the attention thresholds the workflow overrides; null: the defaults) and `dataset` (the config's `dataset` section: `shape` `events`, `records` or `measurements`, the `key`, each field's role, `source.label` and `views`, the charts the workflow's owners chose as tile specs without workflow and range; null when the config has none). The model prefers the views when the user asks what to look at, and proposes them as tiles with this workflow. A `records` workflow has no time: list it with `search_rows` and `anyTime`. With `dataset.dedupe`, fbmcp-c stores a row read again once and, with `dataset.key`, a newer version of the same thing replaces the old one; `dedupe` gives the last deduped run, when (`at`) and the `rows` stored now. Measures as they stood at an earlier time come from `measures_as_of`. The model maps the user's words ("errors", "reboots") to a workflow id from the descriptions.

### `count_matches`

| Argument | Meaning |
|---|---|
| `workflow` | Required. A workflow id, or several separated by commas |
| `by` | `terminal` (default), `day`, `terminal_day`, `workflow`, `workflow_day`, `total` |
| `terminal` | Only this terminal |
| `limit` | 1-500, default 50 |

- With `terminal` or `workflow` grouping, the highest counts come first. With `day`, days are in order.
- `matched` 0 means the terminal was checked and nothing matched.
- A summary counts when its events overlap the range. Summaries are per terminal and UTC day, so day-aligned ranges (like `last_7d`) count whole days.
- When nothing is in range, `storedData` gives the first and last day the workflow has data for.

### `top_categories`

The most frequent values of a category (`symptom`, `exception`, ...) over a range, one page at a time. `max` 1-100, default 20, is the page size; `page` picks the page and `search` keeps the values that contain a text, case ignored. A category keeps every value, so there is no `other` value; `totalValues` says how many there are in all. When nothing is in range, `storedData` gives the days the workflow has data for, like `count_matches`.

### `category_trend`

The top `maxSeries` (1-20, default 8) values per UTC day. The other values are left out, not added up into an `other` series. `perDay` lists only days with counts. When nothing is in range, `storedData` gives the days the workflow has data for.

### `measure_stats`

A dataset's numbers per value of one field, as fbmcp-w added them up: for example the average grade per subject, or how many students each school has (fbmcp-c `GET /api/v1/measures`, docs/features/measures.md). It takes one `workflow`, plus these parameters:

- `measure`: a field with role `measure`. Empty counts rows instead, and `n` is the number of rows.
- `dimension`: a field with role `dimension`, `@source` for each row's source, or empty for every row together.

Each value has `n`, `invalid` (values that are not numbers), `mean`, `min`, `median`, `p90`, `max` and `sum`. Medians are exact up to 64 distinct values, else within 1%.

- **Range.** Without `range`, `from` or `to`, every row counts, including rows without a time, which is what `records` need. With a range, the whole UTC days it touches count.
- **Every value.** Every value is kept: page with `page` and `max`, sort with `sort` (`n`, `mean`, `min`, `max`, `sum`, `value`) and `ascending`, or `search`.
- **Personal fields** are refused.

### `measures_as_of`

A dedupe workflow's numbers per UTC day and value of one field as they stood at an earlier time (fbmcp-c `GET /api/v1/measures/asof`, docs/features/measures.md): what the data said then, before later reads added or corrected rows. This is pace, for example the bookings held for each stay day as of 30 days before. It takes one `workflow` whose dataset has `dedupe` true, `asOf` (ISO 8601), `from` and `to` (UTC days of the rows, at most 400), and `measure` and `dimension` as in `measure_stats`. Each item has `day`, `value`, `n`, `sum` and `mean`. Personal fields are refused.

### `compare_subjects`

Workflows that share a subject field (`dataset.subject.field`, for example `student_id`) side by side, one row per subject (fbmcp-c `POST /api/v1/measures/join`, docs/features/measures.md). `columns` is a JSON array of 1-8 columns, each `{"name","workflow","kind","field"}`: `kind` is `mean`, `sum`, `min` or `max` of a measure, `count` (rows, no `field`) or `dimension` (the value the subject has most often).

- **Compare with a group.** `groupBy` names a dimension column (for example `school`). The answer then has `groups`, one per value, and `overall` for every subject; each holds `subjects` and, per numeric column, `n`, `mean`, `median`, `min` and `max` of the subjects' values. "How does student X compare with their school, their classroom and all schools?" is one call with `subject=X` for X's own row, then `groupBy=school` and again `groupBy=classroom`. Groups always cover every subject. `top` (1-100, with `groupBy` and a numeric `sort`) adds `cohort`: how many of the first `top` subjects of the sort have each `groupBy` value, to set against `groups`. `groupBy2` names a second dimension column: the answer then also has `cells`, one per pair of values (`value`, `value2`), each with `subjects` and the same stats, for "average grade by study time and by mother's education".
- **One subject.** `subject` keeps the subjects whose id contains the text (case ignored); `total` counts them.
- **Range, sort, paging.** `range`, `from` and `to` work as in `measure_stats` (none: every row). `sort` is `subject` or a column name; `max` 1-100 (default 10) and `page`.
- **Personal fields** are refused.

## From rows

Every row tool takes `rule` (with exactly one `workflow`): it then reads that rule's cases instead of matched lines. A case has `outcome`, `duration_ms` and the steps' attributes, so `search_rows` with `rule=payment` and `attrs={"outcome":"failed"}` lists the failed payments, and `attribute_series` with `attr=duration_ms` charts their durations at any bucket width.

### `match_timeline`

Matched lines per bucket. `buckets` 1-500 (default 48); fbmcp-c picks the width from a fixed ladder (1 s to 7 days). `splitBy` is `terminal`, `workflow`, `archive` or `file`. Each series reports its `peak` bucket. A series without a key adds up everything outside the top `maxSeries`.

### `search_rows`

Matched lines, newest first. Filters: `workflow`, `terminal`, `archive`, `file`, `text` (contains, any case), `attrs` (exact values as a JSON object, for example `{"level":"12"}`). `limit` 1-50, default 20. Raw lines and long attribute values are shortened to 400 characters. With `text` or `attrs`, `total` is counted up to 10,000. `anyTime: true` lists every row, with or without a time, and ignores the range. Personal fields come back as `•••` for users who are not admins, and `masked` names them; an `attrs` filter on a personal field is refused (fbmcp-c `docs/features/datasets.md`).

### `get_row`

One line by id, up to 8,000 characters.

### `numeric_attributes` and `attribute_series`

The attributes that hold numbers, then one of them per bucket (count, min, max, average).

## Rules

A rule answers one question. A `duration` rule measures the time between two events, a `sequence` rule checks lines in order for one transaction, and a `condition` rule finds when a value was outside its limits, over all stored data. What it finds are cases. A case ends `completed`, `failed`, `timeout`, `abandoned` or `open` (still going when the data ends); each rule says what it calls them and which are a problem. See fbmcp-c's `docs/features/rules.md`. Code: `src/Fbmcp.Query/Tools/RuleTools.cs`.

### `list_rules`

The rules of one workflow (or all): `workflow`, `name`, `question`, `kind`, `description`, `watches` (a condition rule's value and limits in words), `within`, `outcomes` (the rule's words, with good, bad or neutral), the steps (with their mode when it is not `required`), `inConfig` and `hasResults`. Rule names are unique per workflow only, so the other rule tools always take the workflow too.

### `rule_results`

One rule's whole answer (`GET /api/v1/rules/results`), for every kind of rule: the cases and hours in total and per group, the impact number, and the newest cases with their dates. Without `range`, `from` or `to` it reads everything stored, because a rule about a value usually covers months. `groups` and `cases` are 1-50 (default 10); the totals always count every case. Lengths are in hours.

### `rule_totals`

| Argument | Meaning |
|---|---|
| `workflow` | Required |
| `rule` | One rule. Empty: one row per rule |
| `by` | `total` (default), `outcome`, `terminal`, `day`, or two joined by a comma |
| `terminal`, `outcome` | Only this terminal, only this outcome |
| `limit` | 1-500, default 50. Highest counts first; with `day`, days in order |

Each row has `instances` (cases), `runs` and `durations` (`timed`, `minMs`, `avgMs`, `maxMs`, `p50Ms`, `p95Ms`, `p99Ms`, whole milliseconds, null without a case that has a length). Reads pre-counted rule summaries. The `link` opens the dashboard that shows the rule, for the same dates and terminal; daph has no address for one rule or outcome.

### `rule_outcomes`

A rule's cases per time bucket of their start (`GET /api/v1/rules/histogram`), split by `outcome` (default) or `terminal`. Filters: `terminal`, `outcome`. `buckets` 1-500 (default 48), at least a minute each; `maxSeries` 1-20 (default 8). Each series reports its `peak` bucket.

### `rule_durations`

One rule's p50, p95, p99 and maximum per time bucket. `buckets` 1-500 (default 48); buckets are at least a minute. Only buckets with a case that has a length are listed, and `slowest` is the bucket with the highest p95.

## System

| Tool | Returns |
|---|---|
| `list_runs` | The latest runs (`workflow`, `agent` filters, `limit` 1-100), with status and row counts, and a link to the run in daph (Settings > Runs) |
| `get_run` | One run and its result. A result over 20,000 characters is left out |
| `list_agents` | Agents, online or not, version, workflows |
| `whoami` | The signed-in user's name and fbmcp-c roles |

## Errors

Errors come back as tool errors with a plain message, for example:

- `Unknown range 'last_month'. Use last_Nd (e.g. last_7d), ...`
- `the signed-in user lacks the role fbmcp-c needs for this (viewer) (403).`
- `fbmcp-c refused the query (400): maxSeries: 1-20`
