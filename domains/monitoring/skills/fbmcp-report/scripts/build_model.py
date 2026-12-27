#!/usr/bin/env python3
"""Builds report.json from fbmcp-query's plain tools, for servers without build_report.

The answers are saved, unchanged, as JSON files in one folder (names in SKILL.md). The result has the same shape as
fbmcp-c's GET /api/v1/reports, with "source": "standalone"; fields the plain tools cannot give are null and a note says
so. Standard library only.

    python3 build_model.py --raw raw --workflow atm,printers --from 2026-11-01 --to 2026-11-30 --out report.json
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import sys
from datetime import date, timedelta

from reportlib import (
    MAX_DAYS,
    auto_granularity,
    change_pct,
    days_between,
    each_day,
    grew,
    iso,
    mark_worst_and_best,
    num,
    parse_day,
    per_day,
    periods,
    rank_terminals,
    rate,
    ratio,
    round2,
    series,
    share,
    sort_issues,
    spans,
    thresholds,
)

FAILURES = ("failed", "timeout")


def load(raw: str, name: str) -> dict | None:
    path = os.path.join(raw, name)
    if not os.path.exists(path):
        return None
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def rows(answer: dict | None) -> list[dict]:
    return (answer or {}).get("rows") or []


def truncated(answer: dict | None) -> bool:
    return bool(answer) and answer.get("groups", 0) > answer.get("shown", 0)


def counts(matched: int, days: int) -> dict:
    # The plain tools do not count terminals per period, so those stay null.
    return {
        "matched": matched,
        "daysWithData": days,
        "perDay": per_day(matched, days),
        "terminalsChecked": None,
        "terminalsWithMatches": None,
        "runs": None,
    }


def rule_counts(outcome_rows: list[dict], plain: dict | None = None) -> dict:
    instances = sum(r["instances"] for r in outcome_rows)
    failures = sum(r["instances"] for r in outcome_rows if r.get("outcome") in FAILURES)
    if instances == 0 and plain is None:
        return {"instances": 0, "failures": 0, "failureShare": None, "timed": 0, "p95Ms": None}
    d = (plain or {}).get("durations") or {}
    return {
        "instances": instances,
        "failures": failures,
        "failureShare": share(failures, instances) if instances else None,
        "timed": d.get("timed", 0),
        "p95Ms": d.get("p95Ms"),
    }


def add_rules(items: list[dict]) -> dict:
    instances = sum(c["instances"] for c in items)
    failures = sum(c["failures"] for c in items)
    timed = sum(c["timed"] for c in items)
    if instances == 0:
        return {"instances": 0, "failures": 0, "failureShare": None, "timed": 0, "p95Ms": None}
    return {
        "instances": instances,
        "failures": failures,
        "failureShare": share(failures, instances),
        "timed": timed,
        "p95Ms": None,
    }


def build(a: argparse.Namespace) -> dict:
    wfs = [w.strip() for w in a.workflow.split(",") if w.strip()]
    first, last = date.fromisoformat(a.from_), date.fromisoformat(a.to)
    n_days = days_between(first, last)
    if not wfs or last < first or n_days > MAX_DAYS:
        sys.exit("need --workflow, and --from no later than --to, at most 366 days")
    c_last = date.fromisoformat(a.compare_to) if a.compare_to else first - timedelta(days=1)
    c_first = (
        date.fromisoformat(a.compare_from) if a.compare_from else first - timedelta(days=n_days)
    )
    unit = a.granularity if a.granularity in ("day", "week", "month") else auto_granularity(n_days)
    top = a.top
    notes = [
        "Built from fbmcp-query's plain tools (no build_report): terminals checked per period, a terminal's active "
        "days and the worst period's top terminals and categories are only there when their answers were saved."
    ]

    meta = {w["id"]: w for w in (load(a.raw, "workflows.json") or {}).get("workflows", [])}

    # Days per workflow, then the set.
    wf_days: dict[str, dict[date, int]] = {}
    wf_prev: dict[str, dict[date, int]] = {}
    undated = 0
    for w in wfs:
        cur, prev = load(a.raw, f"days.{w}.json"), load(a.raw, f"prev-days.{w}.json")
        if cur is None:
            sys.exit(f"missing {a.raw}/days.{w}.json (count_matches workflow={w} by=day)")
        wf_days[w] = {
            d: r["matched"]
            for r in rows(cur)
            if (d := parse_day(r.get("day"))) and first <= d <= last
        }
        undated += sum(r["matched"] for r in rows(cur) if parse_day(r.get("day")) is None)
        wf_prev[w] = {
            d: r["matched"]
            for r in rows(prev)
            if (d := parse_day(r.get("day"))) and c_first <= d <= c_last
        }
    set_days: dict[date, int] = {}
    set_prev: dict[date, int] = {}
    for w in wfs:
        for d, m in wf_days[w].items():
            set_days[d] = set_days.get(d, 0) + m
        for d, m in wf_prev[w].items():
            set_prev[d] = set_prev.get(d, 0) + m
    if undated:
        notes.append(
            f"{undated} matches come from summaries without a day group. They are in the totals, not in the days and periods."
        )

    data_days, prev_data_days = len(set_days), len(set_prev)
    matched, prev_matched = sum(set_days.values()), sum(set_prev.values())
    if not set_prev:
        notes.append(
            "The comparison range has no data, so there are no changes. Only rule failures can still be issues: "
            "as on the Overview, a rule without failures before counts as new."
        )
    notes.append(
        "A terminal checked with nothing found can have no summary for that day. Terminal PerDay therefore divides "
        "by the days with data of the whole range, not by the terminal's own days."
    )

    # Rules, per workflow.
    rule_sets = []
    for w in wfs:
        out, prev_out = load(a.raw, f"rules.{w}.json"), load(a.raw, f"prev-rules.{w}.json")
        if out is None and prev_out is None:
            continue
        plain = {r["rule"]: r for r in rows(load(a.raw, f"rule-p95.{w}.json"))}
        prev_plain = {r["rule"]: r for r in rows(load(a.raw, f"prev-rule-p95.{w}.json"))}
        names = sorted(
            {r["rule"] for r in rows(out)}
            | {r["rule"] for r in rows(prev_out)}
            | set(plain)
            | set(prev_plain)
        )
        summaries = [
            {
                "workflow": w,
                "rule": name,
                "kind": None,
                "current": rule_counts(
                    [r for r in rows(out) if r["rule"] == name], plain.get(name)
                ),
                "previous": rule_counts(
                    [r for r in rows(prev_out) if r["rule"] == name], prev_plain.get(name)
                ),
            }
            for name in names
        ]
        rule_sets.append(
            {
                "workflow": w,
                "rules": summaries,
                "dayOutcome": [
                    r for r in rows(load(a.raw, f"rule-days.{w}.json")) if parse_day(r.get("day"))
                ],
                "dayPlain": [
                    r
                    for r in rows(load(a.raw, f"rule-p95-days.{w}.json"))
                    if parse_day(r.get("day"))
                ],
                "terminalOutcome": rows(load(a.raw, f"rule-terminals.{w}.json")),
            }
        )

    rules_per_day: dict[date, list[dict]] = {}
    for s in rule_sets:
        for r in s["dayOutcome"]:
            rules_per_day.setdefault(parse_day(r["day"]), []).append(r)

    def rules_in(start: date, end: date) -> dict:
        return add_rules([rule_counts(v) for d, v in rules_per_day.items() if start <= d <= end])

    # Periods.
    slots = periods(first, last, unit)

    def period_row(sl: dict) -> dict:
        ds = [d for d in each_day(sl["start"], sl["end"]) if d in set_days]
        return {
            "start": iso(sl["start"]),
            "end": iso(sl["end"]),
            "label": sl["label"],
            "counts": counts(sum(set_days[d] for d in ds), len(ds)),
            "rules": rules_in(sl["start"], sl["end"]),
            "worst": False,
            "best": False,
        }

    period_rows = mark_worst_and_best([period_row(sl) for sl in slots])

    # Terminals (the set together).
    term_answer, prev_term_answer = (
        load(a.raw, "terminals.json"),
        load(a.raw, "prev-terminals.json"),
    )
    if truncated(term_answer):
        notes.append(
            "The terminal list was cut at the count_matches limit, so the best terminals may be missing some."
        )
    prev_terms = {r["terminal"]: r for r in rows(prev_term_answer) if r.get("terminal")}
    rule_term: dict[str, list[int]] = {}
    for s in rule_sets:
        for r in s["terminalOutcome"]:
            if r.get("terminal"):
                acc = rule_term.setdefault(r["terminal"], [0, 0])
                acc[0] += r["instances"]
                acc[1] += r["instances"] if r.get("outcome") in FAILURES else 0

    def terminal_row(r: dict, divisor: int) -> dict:
        rt = rate(r["matched"], max(divisor, 1)) or 0
        p = prev_terms.get(r["terminal"])
        prev_rate = rate(p["matched"], prev_data_days) if p else None
        ri, rf = rule_term.get(r["terminal"], [0, 0])
        return {
            "terminal": r["terminal"],
            "matched": r["matched"],
            "perDay": round2(rt),
            "activeDays": None,
            "runs": r.get("runs", 0),
            "previousPerDay": round2(prev_rate) if prev_rate is not None else None,
            "changePct": change_pct(rt, prev_rate),
            "ruleInstances": ri,
            "ruleFailures": rf,
            "failureShare": share(rf, ri) if ri else None,
        }

    term_rows = [terminal_row(r, data_days) for r in rows(term_answer) if r.get("terminal")]
    terminals = rank_terminals(term_rows, top)
    now_names = {r["terminal"] for r in term_rows}
    without = sorted(t for t in prev_terms if t not in now_names)

    # Categories: one top_categories answer per category name.
    def categories_of(pattern: str) -> list[dict]:
        out = []
        for path in sorted(glob.glob(os.path.join(a.raw, pattern))):
            name = os.path.basename(path).split(".", 1)[1].rsplit(".json", 1)[0]
            for v in json.load(open(path, encoding="utf-8")).get("values") or []:
                out.append({"name": name, "value": v["value"], "matched": v["matched"]})
        return out

    def ranked_categories(cur: list[dict], days: int) -> list[dict]:
        prev = {
            (c["name"], c["value"]): c["matched"] for c in categories_of("prev-categories.*.json")
        }
        result = []
        for c in sorted(cur, key=lambda c: (-c["matched"], c["name"], c["value"]))[:top]:
            before = prev.get((c["name"], c["value"]), 0)
            result.append(
                {
                    "name": c["name"],
                    "value": c["value"],
                    "matched": c["matched"],
                    "previousMatched": before,
                    "changePct": change_pct(rate(c["matched"], days), rate(before, prev_data_days)),
                }
            )
        return result

    top_categories = ranked_categories(categories_of("categories.*.json"), data_days)

    # Issues.
    issues = []
    for w in wfs:
        th = thresholds((meta.get(w) or {}).get("thresholds"))
        now_d, prev_d = wf_days[w], wf_prev[w]
        if not now_d:
            issues.append(
                {
                    "kind": "no_data",
                    "workflow": w,
                    "subject": w,
                    "current": 0,
                    "previous": per_day(sum(prev_d.values()), len(prev_d)) or 0,
                    "ratio": None,
                    "detail": f"No summaries of {w} in the range.",
                }
            )
            continue
        now_rate, prev_rate = (
            rate(sum(now_d.values()), len(now_d)),
            rate(sum(prev_d.values()), len(prev_d)),
        )
        if prev_rate is not None and grew(
            now_rate, prev_rate, th["eventsRatio"], th["eventsMinExtra"]
        ):
            issues.append(
                {
                    "kind": "workflow_events",
                    "workflow": w,
                    "subject": w,
                    "current": round2(now_rate),
                    "previous": round2(prev_rate),
                    "ratio": ratio(now_rate, prev_rate),
                    "detail": f"{w}: {num(round2(now_rate))} matches per day with data, against {num(round2(prev_rate))} in the comparison range.",
                }
            )
        missing = n_days - len(now_d)
        if missing > 0:
            issues.append(
                {
                    "kind": "missing_days",
                    "workflow": w,
                    "subject": w,
                    "current": missing,
                    "previous": 0,
                    "ratio": None,
                    "detail": f"{w} has no data on {missing} of the {n_days} days.",
                }
            )
        if len(wfs) == 1 and prev_d:
            # Terminal answers cover the whole set, so spikes per workflow need a single workflow.
            spikes = []
            for r in term_rows:
                p = prev_terms.get(r["terminal"])
                now_t = r["matched"] / len(now_d)
                prev_t = p["matched"] / len(prev_d) if p else 0
                if grew(now_t, prev_t, th["terminalRatio"], th["terminalMinExtra"], from_zero=True):
                    spikes.append((now_t - prev_t, r["terminal"], now_t, prev_t))
            for _, t, now_t, prev_t in sorted(spikes, reverse=True)[:20]:
                issues.append(
                    {
                        "kind": "terminal_spike",
                        "workflow": w,
                        "subject": t,
                        "current": round2(now_t),
                        "previous": round2(prev_t),
                        "ratio": ratio(now_t, prev_t),
                        "detail": f"Terminal {t} in {w}: {num(round2(now_t))} matches per day, against {num(round2(prev_t))} in the comparison range.",
                    }
                )
        for s in (s for s in rule_sets if s["workflow"] == w):
            for rule in s["rules"]:
                now_c, prev_c = rule["current"], rule["previous"]
                now_share, prev_share = now_c["failureShare"] or 0, prev_c["failureShare"] or 0
                if (
                    now_c["failures"] >= th["failMin"]
                    and now_c["failures"] > 0
                    and (prev_share <= 0 or now_share >= th["failRatio"] * prev_share)
                ):
                    issues.append(
                        {
                            "kind": "rule_failures",
                            "workflow": w,
                            "subject": rule["rule"],
                            "current": now_share,
                            "previous": prev_share,
                            "ratio": ratio(now_share, prev_share),
                            "detail": f"Rule {rule['rule']} in {w}: {now_c['failures']} of {now_c['instances']} failed or timed out "
                            f"({num(round2(now_share * 100))}%), against {num(round2(prev_share * 100))}% in the comparison range.",
                        }
                    )
                p95, prev_p95 = now_c["p95Ms"], prev_c["p95Ms"]
                if (
                    now_c["timed"] >= th["slowMin"]
                    and p95 is not None
                    and prev_p95
                    and p95 >= th["slowRatio"] * prev_p95
                ):
                    issues.append(
                        {
                            "kind": "rule_slow",
                            "workflow": w,
                            "subject": rule["rule"],
                            "current": p95,
                            "previous": prev_p95,
                            "ratio": ratio(p95, prev_p95),
                            "detail": f"Rule {rule['rule']} in {w}: p95 {num(p95)} ms over {now_c['timed']} timed flows, against {num(prev_p95)} ms in the comparison range.",
                        }
                    )
    if not wfs[1:] and not prev_terms and set_prev:
        notes.append("No prev-terminals.json was saved, so terminal spikes were not looked for.")
    if wfs[1:]:
        notes.append(
            "Terminal spikes are looked for only in a report of one workflow on this path."
        )
    set_th = (
        thresholds((meta.get(wfs[0]) or {}).get("thresholds"))
        if len(wfs) == 1
        else thresholds(None)
    )
    for c in top_categories:
        now_r = c["matched"] / data_days if data_days else 0
        prev_r = c["previousMatched"] / prev_data_days if prev_data_days else 0
        if prev_data_days and grew(now_r, prev_r, set_th["eventsRatio"], set_th["eventsMinExtra"]):
            issues.append(
                {
                    "kind": "category_growth",
                    "workflow": None,
                    "subject": f"{c['name']}: {c['value']}",
                    "current": round2(now_r),
                    "previous": round2(prev_r),
                    "ratio": ratio(now_r, prev_r),
                    "detail": f"{c['name']} {c['value']}: {num(round2(now_r))} matches per day, against {num(round2(prev_r))} in the comparison range.",
                }
            )
    issues = sort_issues(issues)

    # Drill-down: the worst period one level finer, its busiest day, and (when saved) its top terminals and categories.
    drill = None
    worst = next((p for p in period_rows if p["worst"]), None)
    if worst:
        ws, we = date.fromisoformat(worst["start"]), date.fromisoformat(worst["end"])
        finer = {"month": "week", "week": "day"}.get(unit)
        parts = (
            mark_worst_and_best([period_row(sl) for sl in periods(ws, we, finer)]) if finer else []
        )
        busiest = sorted(
            (d for d in each_day(ws, we) if d in set_days), key=lambda d: (-set_days[d], d)
        )
        wt = load(a.raw, "worst-terminals.json")
        divisor = max(worst["counts"]["daysWithData"], 1)
        drill = {
            "period": worst,
            "reason": f"Highest matches per day with data: {num(worst['counts']['perDay'])} in {worst['label']}, against {num(per_day(matched, data_days))} over the whole range.",
            "partsGranularity": finer,
            "parts": parts,
            "worstDay": iso(busiest[0]) if busiest else None,
            "topTerminals": [
                terminal_row(r, divisor)
                for r in sorted(
                    (r for r in rows(wt) if r.get("terminal") and r["matched"] > 0),
                    key=lambda r: (-r["matched"], r["terminal"]),
                )[:top]
            ],
            "topCategories": ranked_categories(
                [c for c in categories_of("worst-categories.*.json")], divisor
            ),
            "finerNeedsRows": ws == we,
        }

    # Charts: one point per day in a daily report, per period otherwise.
    x = [sl["label"] for sl in slots]

    def over_time(value, highest=False) -> list:
        out = []
        for sl in slots:
            known = [v for d in each_day(sl["start"], sl["end"]) if (v := value(d)) is not None]
            out.append(None if not known else max(known) if highest else sum(known))
        return out

    charts = [
        {
            "id": "matches-over-time",
            "kind": "line",
            "title": f"Matches per {unit}",
            "unit": "matches",
            "workflow": None,
            "x": x,
            "series": [series(w, x, over_time(lambda d, w=w: wf_days[w].get(d))) for w in wfs]
            + ([series("all workflows", x, over_time(set_days.get))] if len(wfs) > 1 else []),
        }
    ]
    px = [p["label"] for p in period_rows]
    charts.append(
        {
            "id": "matches-per-period",
            "kind": "bar",
            "title": f"Matches per {unit}",
            "unit": "matches",
            "workflow": None,
            "x": px,
            "series": [
                series(
                    "matches",
                    px,
                    [
                        p["counts"]["matched"] if p["counts"]["daysWithData"] else None
                        for p in period_rows
                    ],
                ),
                series(
                    "matches per day with data", px, [p["counts"]["perDay"] for p in period_rows]
                ),
            ],
        }
    )
    trend = load(a.raw, "category-trend.json")
    if trend and trend.get("series"):
        # As fbmcp-c, the chart holds one category name: the one of the top value (category_trend category=<name>).
        cat = trend.get("category")
        if not cat:
            notes.append(
                "category-trend.json was saved without category=<name>, so its chart stacks several "
                "category names and counts a match once per name."
            )

        def key(s: dict) -> str:
            v = s.get("value")
            return f"{cat}: {v}" if cat else v

        # As fbmcp-c: the biggest first, then by name. A category keeps every value, so there is no "other" series.
        ordered = sorted(trend["series"], key=lambda s: (-(s.get("total") or 0), key(s)))
        charts.append(
            {
                "id": "categories-over-time",
                "kind": "stacked",
                "title": f"Top {cat or 'category'} values per {unit}",
                "unit": "matches",
                "workflow": None,
                "x": x,
                "series": [
                    series(
                        key(s),
                        x,
                        over_time(
                            lambda d, s=s: s["perDay"].get(iso(d), 0 if d in set_days else None)
                        ),
                    )
                    for s in ordered
                ],
            }
        )
    if terminals["worst"]:
        tx = [t["terminal"] for t in terminals["worst"]]
        charts.append(
            {
                "id": "terminals-worst",
                "kind": "ranking",
                "title": "Worst terminals, matches per day with data",
                "unit": "matches per day",
                "workflow": None,
                "x": tx,
                "series": [
                    series("range", tx, [t["perDay"] for t in terminals["worst"]]),
                    series(
                        "comparison range", tx, [t["previousPerDay"] for t in terminals["worst"]]
                    ),
                ],
            }
        )
    for s in rule_sets:
        for rule in sorted({r["rule"] for r in s["dayOutcome"]}):
            mine = [r for r in s["dayOutcome"] if r["rule"] == rule]
            rule_days = {parse_day(r["day"]) for r in mine}
            outcomes = sorted({r.get("outcome") or "" for r in mine})
            charts.append(
                {
                    "id": f"rule-outcomes:{s['workflow']}:{rule}",
                    "kind": "stacked",
                    "title": f"{rule} outcomes per {unit}",
                    "unit": "instances",
                    "workflow": s["workflow"],
                    "x": x,
                    "series": [
                        series(
                            o,
                            x,
                            over_time(
                                lambda d, o=o: next(
                                    (
                                        r["instances"]
                                        for r in mine
                                        if parse_day(r["day"]) == d
                                        and (r.get("outcome") or "") == o
                                    ),
                                    0 if d in rule_days else None,
                                )
                            ),
                        )
                        for o in outcomes
                    ],
                }
            )
        timed = [r for r in s["dayPlain"] if (r.get("durations") or {}).get("p95Ms") is not None]
        if timed:
            title = (
                "Rule p95 duration per day"
                if unit == "day"
                else f"Rule p95 duration, highest day per {unit}"
            )
            charts.append(
                {
                    "id": f"rule-p95:{s['workflow']}",
                    "kind": "line",
                    "title": title,
                    "unit": "ms",
                    "workflow": s["workflow"],
                    "x": x,
                    "series": [
                        series(
                            rule,
                            x,
                            over_time(
                                lambda d, rule=rule: next(
                                    (
                                        r["durations"]["p95Ms"]
                                        for r in timed
                                        if r["rule"] == rule and parse_day(r["day"]) == d
                                    ),
                                    None,
                                ),
                                highest=True,
                            ),
                        )
                        for rule in sorted({r["rule"] for r in timed})
                    ],
                }
            )

    set_rules = add_rules([r["current"] for s in rule_sets for r in s["rules"]])
    prev_rules = add_rules([r["previous"] for s in rule_sets for r in s["rules"]])
    missing_days = [d for d in each_day(first, last) if d not in set_days]
    wf_summaries = []
    for w in wfs:
        cur_c = counts(sum(wf_days[w].values()), len(wf_days[w]))
        prev_c = counts(sum(wf_prev[w].values()), len(wf_prev[w]))
        wf_summaries.append(
            {
                "workflow": w,
                "description": (meta.get(w) or {}).get("description"),
                "current": cur_c,
                "previous": prev_c,
                "changePct": change_pct(
                    rate(cur_c["matched"], cur_c["daysWithData"]),
                    rate(prev_c["matched"], prev_c["daysWithData"]),
                ),
                "rules": next((s["rules"] for s in rule_sets if s["workflow"] == w), []),
            }
        )

    return {
        "source": "standalone",
        "range": {
            "workflows": wfs,
            "from": iso(first),
            "to": iso(last),
            "days": n_days,
            "granularity": unit,
            "compareFrom": iso(c_first),
            "compareTo": iso(c_last),
            "compareDays": days_between(c_first, c_last),
        },
        "coverage": {
            "daysWithData": data_days,
            "firstDay": iso(min(set_days)) if set_days else None,
            "lastDay": iso(max(set_days)) if set_days else None,
            "missingDayCount": len(missing_days),
            "missingDays": spans(missing_days),
            "terminalsChecked": len(term_rows),
            "terminalsWithoutSummariesCount": len(without),
            "terminalsWithoutSummaries": without[:50],
            "undatedMatched": undated,
        },
        "summary": {
            "current": counts(matched, data_days),
            "previous": counts(prev_matched, prev_data_days),
            "changePct": change_pct(rate(matched, data_days), rate(prev_matched, prev_data_days)),
            "rules": set_rules,
            "previousRules": prev_rules,
            "workflows": wf_summaries,
            "issues": len(issues),
        },
        "periods": period_rows,
        "drillDown": drill,
        "issues": issues,
        "topCategories": top_categories,
        "terminals": terminals,
        "charts": charts,
        "notes": notes,
    }


def main() -> None:
    p = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    p.add_argument("--raw", required=True, help="folder with the saved tool answers")
    p.add_argument("--workflow", required=True, help="workflow ids, comma-separated")
    p.add_argument("--from", dest="from_", required=True, help="first day, yyyy-mm-dd")
    p.add_argument("--to", required=True, help="last day, included")
    p.add_argument("--compare-from")
    p.add_argument("--compare-to")
    p.add_argument("--granularity", default="auto")
    p.add_argument("--top", type=int, default=10)
    p.add_argument("--out", default="report.json")
    a = p.parse_args()
    report = build(a)
    with open(a.out, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=1)
    worst = (report["drillDown"] or {}).get("period")
    print(
        f"wrote {a.out}: {len(report['issues'])} issues, worst period {worst['label'] if worst else 'none'}"
    )
    if worst and not os.path.exists(os.path.join(a.raw, "worst-terminals.json")):
        print(
            f"for its top terminals and categories, save count_matches by=terminal and top_categories for "
            f"{worst['start']} to {worst['end']} as worst-terminals.json and worst-categories.<name>.json, then run again"
        )


if __name__ == "__main__":
    main()
