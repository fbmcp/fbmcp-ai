# Tools

All tools are read-only and idempotent. Every tool that takes a time range accepts `range`, `from` and `to` (see the README) and repeats the resolved range in its answer.

Start with `list_workflows`, then prefer the pre-counted tools (`count_matches`, `top_categories`, `category_trend`). They read small tables. The row tools read the segment store and are slower.

## Pre-counted (summaries and categories)

### `list_workflows`

All workflows with `id`, `description`, `latestRevision`, `categories` (category names, for `top_categories`) and `summaryGroupBy`. The model maps the user's words ("errors", "reboots") to a workflow id from the descriptions.

### `count_matches`

| Argument | Meaning |
|---|---|
| `workflow` | Required. A workflow id |
| `by` | `terminal` (default), `day`, `terminal_day`, `total` |
| `terminal` | Only this terminal |
| `limit` | 1-500, default 50 |

- With `terminal` grouping, the highest counts come first. With `day`, days are in order.
- `matched` 0 means the terminal was checked and nothing matched.
- A summary counts when its events overlap the range. Summaries are per terminal and UTC day, so day-aligned ranges (like `last_7d`) count whole days.
- When nothing is in range, `storedData` gives the first and last day the workflow has data for.

### `top_categories`

The most frequent values of a category (`symptom`, `exception`, ...) over a range. `max` 1-100, default 20. Values past the workflow's `maxValues` are counted as one `other` value. When nothing is in range, `storedData` gives the days the workflow has data for, like `count_matches`.

### `category_trend`

The top `maxSeries` (1-20, default 8) values per UTC day. Everything else is one `other` series. `perDay` lists only days with counts. When nothing is in range, `storedData` gives the days the workflow has data for.

## From rows

### `match_timeline`

Matched lines per bucket. `buckets` 1-500 (default 48); fbmcp-c picks the width from a fixed ladder (1 s to 7 days). `splitBy` is `terminal`, `workflow`, `archive` or `file`. Each series reports its `peak` bucket. A series without a key adds up everything outside the top `maxSeries`.

### `search_rows`

Matched lines, newest first. Filters: `workflow`, `terminal`, `archive`, `file`, `text` (contains, any case), `attrs` (exact values as a JSON object, for example `{"level":"12"}`). `limit` 1-50, default 20. Raw lines and long attribute values are shortened to 400 characters. With `text` or `attrs`, `total` is counted up to 10,000.

### `get_row`

One line by id, up to 8,000 characters.

### `numeric_attributes` and `attribute_series`

The attributes that hold numbers, then one of them per bucket (count, min, max, average).

## System

| Tool | Returns |
|---|---|
| `list_runs` | The latest runs (`workflow`, `agent` filters, `limit` 1-100), with status and row counts, and a link to the run in daph |
| `get_run` | One run and its result. A result over 20,000 characters is left out |
| `list_agents` | Agents, online or not, version, workflows |
| `whoami` | The signed-in user's name and fbmcp-c roles |

## Errors

Errors come back as tool errors with a plain message, for example:

- `Unknown range 'last_month'. Use last_Nd (e.g. last_7d), ...`
- `the signed-in user lacks the role fbmcp-c needs for this (viewer) (403).`
- `fbmcp-c refused the query (400): maxSeries: 1-20`
