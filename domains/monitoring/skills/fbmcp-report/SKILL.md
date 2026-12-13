---
name: fbmcp-report
description: Write an end-to-end fbmcp report for a date range (a day, week, month, quarter or year) as Markdown, Word (.docx) or PDF, with charts. It goes top-down - summary, periods, the worst period up close, top issues, top categories, worst against best terminals, business rules, coverage. Use when asked for a report, weekly or monthly report, "how did November go", or a report file of fbmcp data. Works with fbmcp-query's build_report tool, or without it from fbmcp-query's plain tools.
---

# fbmcp reports

In the monitoring plugin, fbmcp-query is the `fbmcp-monitoring` MCP server (its monitoring endpoint): it lists only
monitoring workflows. With fbmcp-query's all-domains endpoint, pick the workflow with `list_workflows` as below.

A report has two parts:

- **report.json** holds every number and chart. It comes from fbmcp-query's `build_report` (path A) or from
  `scripts/build_model.py` over saved plain-tool answers (path B). Both give the same shape and the same numbers.
- **narrative.json** holds your prose. You write it, quoting numbers from report.json only.

`scripts/render.py` joins them into `.md`, `.docx` or `.pdf`. Work in a scratch folder, not in a repository.

## 1. Settle the range

- Use whole UTC days, `yyyy-MM-dd`, both ends included. "Last month" is the previous calendar month.
- A range ending today is not over: end it yesterday unless the user asks for today.
- Default comparison: as many days right before the range. Use another one only if the user asks.
- Ask for the workflow only if `list_workflows` leaves it unclear. Several workflows go comma-separated.
- Format: what the user asked for; Markdown when they did not say.

## 2a. Path A: `build_report` exists

Call `build_report` with `workflow`, `from`, `to` (and `compareFrom`/`compareTo`, `granularity`, `top` when asked).
Add `drill=true` when the user wants the worst day hour by hour. Save the whole answer, unchanged, as `report.json`.
`render.py` reads the `{report, subDay, links}` wrapper itself.

## 2b. Path B: only the plain tools

Call these with `from`/`to` set to the range (and the comparison range for `prev-` files). Save each answer,
unchanged, in one folder `raw/` under the name given. `<wf>` is each workflow id; `<set>` is all of them, comma-separated.

| File | Call |
|---|---|
| `workflows.json` | `list_workflows` |
| `days.<wf>.json`, `prev-days.<wf>.json` | `count_matches workflow=<wf> by=day limit=500` |
| `terminals.json`, `prev-terminals.json` | `count_matches workflow=<set> by=terminal limit=500` |
| `categories.<name>.json`, `prev-categories.<name>.json` | `top_categories workflow=<set> category=<name>`, one per category name from `list_workflows` |
| `category-trend.json` | `category_trend workflow=<set> category=<name>`, where `<name>` is the category of the biggest value in the `categories.*.json` files |
| `rules.<wf>.json`, `prev-rules.<wf>.json` | `rule_totals workflow=<wf> by=outcome limit=500` |
| `rule-p95.<wf>.json`, `prev-rule-p95.<wf>.json` | `rule_totals workflow=<wf> by=total limit=500` |
| `rule-days.<wf>.json` | `rule_totals workflow=<wf> by=day,outcome limit=500` |
| `rule-p95-days.<wf>.json` | `rule_totals workflow=<wf> by=day limit=500` |
| `rule-terminals.<wf>.json` | `rule_totals workflow=<wf> by=terminal,outcome limit=500` |

Skip the `rule*` files for a workflow without rules. Then run:

```bash
python3 scripts/build_model.py --raw raw --workflow <set> --from <first> --to <last> --out report.json
```

Add `--compare-from/--compare-to`, `--granularity` or `--top` as in path A. The script prints the worst period. For
its top terminals and categories, save `count_matches workflow=<set> by=terminal` as `worst-terminals.json` and
`top_categories` as `worst-categories.<name>.json`, both over that period, and run it again. It needs Python 3 only.

## 3. Write narrative.json

Read report.json first. Then write one short paragraph per key, plain and direct, in this order:

```json
{
  "title": "ATM errors, November 2026",
  "summary": "The headline: total, per day with data, change against the comparison range, issue count.",
  "periods": "Which period was worst and best, and the trend.",
  "drillDown": "Why the worst period was worst: its top terminals, categories and parts (drillDown.reason).",
  "issues": "The issues that matter most, in report order.",
  "categories": "What grew and what is new.",
  "terminals": "Worst against best terminals, and what sets them apart.",
  "rules": "Failures and slowness of the business rules.",
  "coverage": "Missing days, terminals without summaries, and report.notes as caveats.",
  "charts": {"matches-over-time": "One or two sentences per chart id: peak, low, mean, outliers from its facts."}
}
```

- Quote numbers as report.json gives them. Do not compute new ones (no sums, shares or differences of your own).
- `perDay` is matches per day with data. `changePct` compares those rates. A null in a chart is a day without data, not 0.
- `terminalsWithoutSummaries` may be clean or not checked. Never call them failures.
- Leave out a key whose section has nothing to say; the section still shows its tables.
- Explain every chart in `charts`; the renderer warns about charts without text.

## 4. Render

The renderer needs matplotlib, python-docx and reportlab (`requirements.txt`). Ask the user before installing
anything. Then use a virtual environment, never the system Python:

```bash
python3 -m venv .venv && .venv/bin/pip install -r <skill>/requirements.txt
```

```bash
.venv/bin/python <skill>/scripts/render.py report.json narrative.json --format pdf --out november-report.pdf --strict
```

- `--strict` stops when the narrative has a number report.json does not give. Fix the narrative, not the check.
- Markdown writes its charts as PNG files in `<name>_charts/` next to the `.md` file; send that folder along.
- Without matplotlib, Markdown still renders, with tables only.

Look at the result before handing it over: open the file or its charts, and check that labels do not overlap.

## Scripts

| Script | Does |
|---|---|
| `scripts/build_model.py` | Path B: the saved plain-tool answers into report.json. Standard library only |
| `scripts/render.py` | report.json and narrative.json into `.md`, `.docx` or `.pdf`, with charts |
| `scripts/reportlib.py` | The report arithmetic, a copy of fbmcp-c's `ReportMath.cs` |

Tests: `python3 -m unittest discover -s tests`. `tests/report-day.json` is a real fbmcp-c answer; `tests/raw/` holds
the plain-tool answers for the same data, and both paths must give the same numbers. When fbmcp-c's report changes,
capture a new `report-day.json` from its `ReportTests` seed (workflow `wf-rep`, 2026-11-23 to 2026-11-29).
