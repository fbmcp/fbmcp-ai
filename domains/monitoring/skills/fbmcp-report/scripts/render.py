#!/usr/bin/env python3
"""Renders a report: report.json (build_report's answer, or build_model.py's) plus narrative.json (the writer's prose)
into Markdown, Word or PDF, with charts.

    python3 render.py report.json narrative.json --format md|docx|pdf --out november-report.md

Every number in the narrative is checked against the report first; numbers not found are listed as warnings, and with
--strict they stop the render. Needs matplotlib for charts, python-docx for .docx and reportlab for .pdf
(requirements.txt).
"""

from __future__ import annotations

import argparse
import json
import math
import os
import re
import sys

# The reference categorical palette (light), in fixed order; the comparison range is neutral gray.
SERIES = ["#257de0", "#f47230", "#00b894", "#f2a600", "#ee7fac", "#008a17", "#6a4ce2", "#ec4647"]
NEUTRAL = "#9c9c9c"
TEXT, TEXT_2, GRID = "#191919", "#666666", "#e6e6e6"
# Rule outcomes keep their color in every chart.
OUTCOME = {
    "completed": SERIES[0],
    "failed": SERIES[7],
    "timeout": SERIES[3],
    "abandoned": SERIES[6],
}

SECTIONS = [
    "summary",
    "periods",
    "drillDown",
    "issues",
    "categories",
    "terminals",
    "rules",
    "coverage",
]


# --- Loading ---------------------------------------------------------------------------------------------------------


class Nullable(dict):
    """fbmcp-c leaves null fields out of its JSON: a missing key reads as None."""

    def __missing__(self, key):
        return None


def nullable(node):
    if isinstance(node, dict):
        return Nullable({k: nullable(v) for k, v in node.items()})
    if isinstance(node, list):
        return [nullable(v) for v in node]
    return node


def load_report(path: str) -> tuple[dict, dict]:
    """build_report wraps fbmcp-c's report with range, subDay and links; build_model.py writes the report alone."""
    with open(path, encoding="utf-8") as f:
        data = nullable(json.load(f))
    if "report" in data and isinstance(data["report"], dict):
        return data["report"], {"subDay": data.get("subDay"), "links": data.get("links") or {}}
    return data, {"subDay": None, "links": {}}


# --- Number check ----------------------------------------------------------------------------------------------------

DATE = re.compile(r"\b\d{4}-\d{2}(-\d{2})?\b")
NUMBER = re.compile(r"(?<![\w.])-?\d[\d,]*(\.\d+)?")


def numbers_in(node, out: set) -> None:
    if isinstance(node, bool) or node is None:
        return
    if isinstance(node, (int, float)):
        out.add(float(node))
    elif isinstance(node, str):
        for m in NUMBER.finditer(DATE.sub(" ", node)):
            out.add(float(m.group(0).replace(",", "")))
    elif isinstance(node, dict):
        for v in node.values():
            numbers_in(v, out)
    elif isinstance(node, list):
        for v in node:
            numbers_in(v, out)


def check_numbers(narrative: dict, report: dict, extra: dict) -> list[str]:
    """Numbers in the prose that no report value gives, at 0-2 decimals, as a share in percent, or as its absolute value."""
    known: set[float] = set()
    numbers_in(report, known)
    numbers_in(extra, known)
    forms: set[float] = set()
    for v in known:
        for w in (v, abs(v), v * 100, abs(v) * 100):
            for k in (0, 1, 2):
                forms.add(round(w, k))
    problems = []
    for key, text in prose(narrative):
        for m in NUMBER.finditer(DATE.sub(" ", text)):
            n = float(m.group(0).replace(",", ""))
            if n in forms or (n.is_integer() and 0 <= n <= 10):
                continue  # small counts ("two days", "top 5") are wording, not data
            problems.append(f"{key}: {m.group(0)} is not in the report")
    return problems


def prose(narrative: dict):
    for key in ["title"] + SECTIONS:
        if isinstance(narrative.get(key), str):
            yield key, narrative[key]
    for cid, text in (narrative.get("charts") or {}).items():
        if isinstance(text, str):
            yield f"charts.{cid}", text


# --- Formatting ------------------------------------------------------------------------------------------------------


def fmt(v, pct: bool = False) -> str:
    if v is None:
        return "–"
    if isinstance(v, bool):
        return "yes" if v else ""
    if pct:
        return f"{v * 100:.1f}%"
    if isinstance(v, float):
        return f"{v:,.0f}" if v.is_integer() else f"{v:,.2f}"
    if isinstance(v, int):
        return f"{v:,}"
    return str(v)


def change(v) -> str:
    return "–" if v is None else f"{v:+.1f}%"


# --- Charts ----------------------------------------------------------------------------------------------------------


def draw(chart: dict, path: str) -> bool:
    try:
        import matplotlib

        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
    except ImportError:
        return False
    x, series, kind = chart["x"], chart["series"], chart["kind"]
    # A series without a single point (a comparison range with no data) would only add an empty legend entry.
    series = (
        [s for s in series if any(v is not None for v in s["values"])]
        if len(series) > 1
        else series
    )
    if not x or not series:
        return False
    plt.rcParams.update(
        {
            "font.size": 9,
            "axes.edgecolor": GRID,
            "axes.labelcolor": TEXT_2,
            "xtick.color": TEXT_2,
            "ytick.color": TEXT_2,
            "text.color": TEXT,
            "axes.spines.top": False,
            "axes.spines.right": False,
        }
    )
    fig, ax = plt.subplots(
        figsize=(8, 3.6 if kind != "ranking" else max(2.5, 0.35 * len(x) + 1)), dpi=200
    )
    ax.grid(axis="x" if kind == "ranking" else "y", color=GRID, linewidth=0.8)
    ax.set_axisbelow(True)

    def color(i: int, name: str) -> str:
        if name in OUTCOME:
            return OUTCOME[name]
        if name == "comparison range":
            return NEUTRAL
        return SERIES[i % len(SERIES)] if i < len(SERIES) else NEUTRAL

    idx = range(len(x))
    if kind == "line":
        for i, s in enumerate(series):
            ys = [math.nan if v is None else v for v in s["values"]]
            ax.plot(
                list(idx),
                ys,
                color=color(i, s["name"]),
                linewidth=2,
                label=s["name"],
                marker="o" if len(x) <= 14 else None,
                markersize=4,
            )
            peak = s["facts"].get("peak")
            if peak and len(series) <= 4:
                j = x.index(peak["x"])
                ax.annotate(
                    fmt(peak["value"]),
                    (j, peak["value"]),
                    textcoords="offset points",
                    xytext=(0, 6),
                    ha="center",
                    color=TEXT_2,
                    fontsize=8,
                )
    elif kind == "bar":
        s = series[
            0
        ]  # one measure per chart: the per-day rate stays in the table, never on a second axis
        vals = [0 if v is None else v for v in s["values"]]
        worst = (chart.get("_highlight") or {}).get("worst")
        colors = [SERIES[1] if worst is not None and j == worst else SERIES[0] for j in idx]
        ax.bar(list(idx), vals, color=colors, edgecolor="white", linewidth=1, width=0.8)
        no_data(ax, [v is None for v in s["values"]])
    elif kind == "stacked":
        bottom = [0.0] * len(x)
        for i, s in enumerate(series):
            vals = [0 if v is None else v for v in s["values"]]
            ax.bar(
                list(idx),
                vals,
                bottom=bottom,
                color=color(i, s["name"]),
                edgecolor="white",
                linewidth=1,
                label=s["name"],
                width=0.85,
            )
            bottom = [b + v for b, v in zip(bottom, vals)]
        no_data(ax, [all(s["values"][j] is None for s in series) for j in idx])
    elif kind == "ranking":
        h = 0.8 / len(series)
        for i, s in enumerate(series):
            vals = [0 if v is None else v for v in s["values"]]
            ax.barh(
                [j + i * h for j in idx],
                vals,
                height=h,
                color=color(i, s["name"]),
                edgecolor="white",
                linewidth=1,
                label=s["name"],
            )
        ax.set_yticks([j + h * (len(series) - 1) / 2 for j in idx], x)
        ax.invert_yaxis()
    if kind != "ranking":
        step = max(1, math.ceil(len(x) / 10))
        ax.set_xticks(
            list(idx)[::step], [lab.split(" to ")[0] for lab in x][::step], rotation=30, ha="right"
        )
    ax.set_ylabel("" if kind == "ranking" else chart.get("unit", ""))
    if kind == "ranking":
        ax.set_xlabel(chart.get("unit", ""))
    from matplotlib.ticker import FuncFormatter

    (ax.xaxis if kind == "ranking" else ax.yaxis).set_major_formatter(
        FuncFormatter(lambda v, _: f"{v:,.0f}")
    )
    if len(series) >= 2 and kind != "bar":
        # Long category values would squeeze the plot: the legend shows at most 40 characters.
        handles, labels = ax.get_legend_handles_labels()
        ax.legend(
            handles,
            [lab if len(lab) <= 40 else lab[:39] + "…" for lab in labels],
            frameon=False,
            fontsize=8,
            loc="upper left",
            bbox_to_anchor=(1, 1),
        )
    ax.set_title(chart["title"], loc="left", fontsize=10, color=TEXT)
    fig.tight_layout()
    fig.savefig(path)
    plt.close(fig)
    return True


def no_data(ax, missing: list[bool]) -> None:
    """A period without data is not a zero: say so on the baseline."""
    for j, m in enumerate(missing):
        if m:
            ax.annotate(
                "no data",
                (j, 0),
                textcoords="offset points",
                xytext=(0, 4),
                ha="center",
                va="bottom",
                rotation=90,
                color=NEUTRAL,
                fontsize=7,
            )


def same_as_line(report: dict) -> bool:
    """In a daily report the bar chart repeats the line chart's points, so only the line is drawn."""
    charts = {c["id"]: c for c in report.get("charts") or []}
    line, bar = charts.get("matches-over-time"), charts.get("matches-per-period")
    return bool(line and bar and line["x"] == bar["x"])


def facts_line(chart: dict) -> str:
    parts = []
    for s in chart["series"][:4]:
        f = s["facts"]
        if not f.get("points"):
            continue
        bits = [
            f"peak {fmt(f['peak']['value'])} ({f['peak']['x']})",
            f"low {fmt(f['low']['value'])} ({f['low']['x']})",
            f"mean {fmt(f['mean'])}",
        ]
        if f.get("outliers"):
            bits.append("outliers " + ", ".join(o["x"] for o in f["outliers"][:5]))
        parts.append(f"{s['name']}: " + ", ".join(bits))
    return "; ".join(parts)


# --- Document blocks -------------------------------------------------------------------------------------------------


def blocks(report: dict, extra: dict, narrative: dict, assets: str) -> list[tuple]:
    out: list[tuple] = []
    r, s, cov = report["range"], report["summary"], report["coverage"]
    charts = {c["id"]: c for c in report.get("charts") or []}
    said = narrative.get("charts") or {}
    os.makedirs(assets, exist_ok=True)

    def text(key: str) -> None:
        if narrative.get(key):
            for para in str(narrative[key]).split("\n\n"):
                out.append(("p", para.strip()))

    def chart(cid: str, highlight: dict | None = None) -> None:
        c = charts.get(cid)
        if c is None:
            return
        if highlight:
            c = dict(c, _highlight=highlight)
        path = os.path.join(assets, re.sub(r"[^A-Za-z0-9_-]", "_", cid) + ".png")
        if draw(c, path):
            out.append(("img", path, c["title"]))
        else:
            out.append(("p", f"[Chart {c['title']}: matplotlib is not installed]"))
        if said.get(cid):
            out.append(("p", said[cid]))
        if facts_line(c):
            out.append(("small", facts_line(c)))

    wfs = ", ".join(r["workflows"])
    out.append(("title", narrative.get("title") or f"Report: {wfs}"))
    out.append(
        (
            "small",
            f"{r['from']} to {r['to']} ({r['days']} UTC days, by {r['granularity']}); compared with "
            f"{r['compareFrom']} to {r['compareTo']}. Workflows: {wfs}."
            + (
                " Built from fbmcp-query's plain tools."
                if report.get("source") == "standalone"
                else ""
            ),
        )
    )

    out.append(("h1", "Summary"))
    text("summary")
    cur, prev = s["current"], s["previous"]
    out.append(
        (
            "table",
            ["", "Range", "Comparison", "Change"],
            [
                ["Matches", fmt(cur["matched"]), fmt(prev["matched"]), ""],
                [
                    "Matches per day with data",
                    fmt(cur["perDay"]),
                    fmt(prev["perDay"]),
                    change(s["changePct"]),
                ],
                ["Days with data", fmt(cur["daysWithData"]), fmt(prev["daysWithData"]), ""],
                [
                    "Terminals checked",
                    fmt(cur.get("terminalsChecked")),
                    fmt(prev.get("terminalsChecked")),
                    "",
                ],
                [
                    "Rule failures",
                    fmt(s["rules"]["failures"]),
                    fmt(s["previousRules"]["failures"]),
                    "",
                ],
                [
                    "Rule failure share",
                    fmt(s["rules"]["failureShare"], pct=True),
                    fmt(s["previousRules"]["failureShare"], pct=True),
                    "",
                ],
                ["Issues", fmt(s["issues"]), "", ""],
            ],
        )
    )
    if len(s["workflows"]) > 1:
        out.append(
            (
                "table",
                ["Workflow", "Matches", "Per day", "Comparison per day", "Change"],
                [
                    [
                        w["workflow"],
                        fmt(w["current"]["matched"]),
                        fmt(w["current"]["perDay"]),
                        fmt(w["previous"]["perDay"]),
                        change(w["changePct"]),
                    ]
                    for w in s["workflows"]
                ],
            )
        )

    out.append(("h1", "Periods"))
    text("periods")
    chart("matches-over-time")
    periods = report.get("periods") or []
    worst_i = next((i for i, p in enumerate(periods) if p["worst"]), None)
    if not same_as_line(report):
        chart("matches-per-period", {"worst": worst_i})
    out.append(
        (
            "table",
            ["Period", "Matches", "Per day with data", "Days with data", "Rule failure share", ""],
            [
                [
                    p["label"],
                    fmt(p["counts"]["matched"]),
                    fmt(p["counts"]["perDay"]),
                    fmt(p["counts"]["daysWithData"]),
                    fmt(p["rules"]["failureShare"], pct=True),
                    "worst" if p["worst"] else "best" if p["best"] else "",
                ]
                for p in periods
            ],
        )
    )

    d = report.get("drillDown")
    if d:
        out.append(("h1", f"The worst period: {d['period']['label']}"))
        out.append(("small", d["reason"]))
        text("drillDown")
        if d.get("parts"):
            out.append(
                (
                    "table",
                    [d.get("partsGranularity") or "Part", "Matches", "Per day with data", ""],
                    [
                        [
                            p["label"],
                            fmt(p["counts"]["matched"]),
                            fmt(p["counts"]["perDay"]),
                            "worst" if p["worst"] else "best" if p["best"] else "",
                        ]
                        for p in d["parts"]
                    ],
                )
            )
        if d.get("topTerminals"):
            out.append(("h2", "Top terminals in this period"))
            out.append(
                (
                    "table",
                    ["Terminal", "Matches", "Per day", "Comparison per day", "Rule failures"],
                    [
                        [
                            t["terminal"],
                            fmt(t["matched"]),
                            fmt(t["perDay"]),
                            fmt(t["previousPerDay"]),
                            fmt(t["ruleFailures"]),
                        ]
                        for t in d["topTerminals"]
                    ],
                )
            )
        if d.get("topCategories"):
            out.append(("h2", "Top categories in this period"))
            out.append(
                (
                    "table",
                    ["Category", "Value", "Matches", "Change"],
                    [
                        [c["name"], c["value"], fmt(c["matched"]), change(c["changePct"])]
                        for c in d["topCategories"]
                    ],
                )
            )
        sub = extra.get("subDay")
        if sub:
            out.append(("h2", f"{sub['day']} hour by hour"))
            for c in sub["charts"]:
                hours = (
                    [f"{h:02d}:00" for h in range(len(c["series"][0]["counts"]))]
                    if c["series"]
                    else []
                )
                fake = {
                    "id": c["id"],
                    "kind": "stacked",
                    "title": c["title"],
                    "unit": "per hour",
                    "x": hours,
                    "series": [
                        {"name": s_["key"] or "other", "values": s_["counts"], "facts": {}}
                        for s_ in c["series"]
                    ],
                }
                path = os.path.join(assets, re.sub(r"[^A-Za-z0-9_-]", "_", c["id"]) + ".png")
                if draw(fake, path):
                    out.append(("img", path, c["title"]))
                if said.get(c["id"]):
                    out.append(("p", said[c["id"]]))

    out.append(("h1", "Issues"))
    text("issues")
    issues = report.get("issues") or []
    if issues:
        out.append(
            (
                "table",
                ["Kind", "Subject", "Now", "Before", "Ratio", "Detail"],
                [
                    [
                        i["kind"].replace("_", " "),
                        i["subject"],
                        fmt(i["current"]),
                        fmt(i["previous"]),
                        "new"
                        if i["ratio"] is None and i["kind"] not in ("missing_days", "no_data")
                        else fmt(i["ratio"]),
                        i["detail"],
                    ]
                    for i in issues
                ],
            )
        )
    else:
        out.append(("p", "No issue passed the attention thresholds."))

    out.append(("h1", "Top categories"))
    text("categories")
    chart("categories-over-time")
    if report.get("topCategories"):
        out.append(
            (
                "table",
                ["Category", "Value", "Matches", "Comparison", "Change per day"],
                [
                    [
                        c["name"],
                        c["value"],
                        fmt(c["matched"]),
                        fmt(c["previousMatched"]),
                        change(c["changePct"]),
                    ]
                    for c in report["topCategories"]
                ],
            )
        )

    t = report["terminals"]
    out.append(("h1", "Worst and best terminals"))
    text("terminals")
    chart("terminals-worst")
    for title, rows_ in (("Worst", t["worst"]), ("Best", t["best"])):
        if rows_:
            out.append(("h2", f"{title} terminals"))
            out.append(
                (
                    "table",
                    [
                        "Terminal",
                        "Matches",
                        "Per day",
                        "Comparison per day",
                        "Change",
                        "Runs",
                        "Rule failure share",
                    ],
                    [
                        [
                            x["terminal"],
                            fmt(x["matched"]),
                            fmt(x["perDay"]),
                            fmt(x["previousPerDay"]),
                            change(x["changePct"]),
                            fmt(x["runs"]),
                            fmt(x["failureShare"], pct=True),
                        ]
                        for x in rows_
                    ],
                )
            )
    out.append(
        (
            "small",
            f"Best terminals were reported by at least {t['minRunsForBest']} runs (half the median), "
            f"out of {t['ranked']} terminals ranked.",
        )
    )

    rule_charts = [cid for cid in charts if cid.startswith("rule-")]
    rule_rows = [ru for w in s["workflows"] for ru in w.get("rules") or []]
    if rule_charts or rule_rows:
        out.append(("h1", "Business rules"))
        text("rules")
        if rule_rows:
            out.append(
                (
                    "table",
                    [
                        "Workflow",
                        "Rule",
                        "Instances",
                        "Failure share",
                        "Comparison",
                        "p95 ms",
                        "Comparison p95",
                    ],
                    [
                        [
                            ru["workflow"],
                            ru["rule"],
                            fmt(ru["current"]["instances"]),
                            fmt(ru["current"]["failureShare"], pct=True),
                            fmt(ru["previous"]["failureShare"], pct=True),
                            fmt(ru["current"]["p95Ms"]),
                            fmt(ru["previous"]["p95Ms"]),
                        ]
                        for ru in rule_rows
                    ],
                )
            )
        for cid in rule_charts:
            chart(cid)

    out.append(("h1", "Data coverage and notes"))
    text("coverage")
    lines = [f"Days with data: {cov['daysWithData']} of {r['days']}."]
    if cov.get("missingDays"):
        spans = ", ".join(
            m["from"] if m["from"] == m["to"] else f"{m['from']} to {m['to']}"
            for m in cov["missingDays"][:20]
        )
        lines.append(f"No data on {cov['missingDayCount']} days: {spans}.")
    if cov.get("terminalsWithoutSummariesCount"):
        lines.append(
            f"{cov['terminalsWithoutSummariesCount']} terminals had summaries in the comparison range but none in the "
            "range: they were either not checked, or checked and clean."
        )
    lines += report.get("notes") or []
    for line in lines:
        out.append(("bullet", line))
    links = extra.get("links") or {}
    for label, key in (
        ("The range in the portal", "range"),
        ("The worst period", "worstPeriod"),
        ("The worst day", "worstDay"),
    ):
        if links.get(key):
            out.append(("bullet", f"{label}: {links[key]}"))
    return out


# --- Writers ---------------------------------------------------------------------------------------------------------


def md_cell(v: str) -> str:
    return str(v).replace("|", "\\|").replace("\n", " ")


def write_md(bl: list[tuple], out: str) -> None:
    base = os.path.dirname(os.path.abspath(out))
    lines = []
    for b in bl:
        kind = b[0]
        if kind == "title":
            lines += [f"# {b[1]}", ""]
        elif kind == "h1":
            lines += [f"## {b[1]}", ""]
        elif kind == "h2":
            lines += [f"### {b[1]}", ""]
        elif kind == "p":
            lines += [b[1], ""]
        elif kind == "small":
            lines += [f"*{b[1]}*", ""]
        elif kind == "bullet":
            lines.append(f"- {b[1]}")
        elif kind == "img":
            lines += [f"![{b[2]}]({os.path.relpath(b[1], base)})", ""]
        elif kind == "table":
            head, rows_ = b[1], b[2]
            lines += ["| " + " | ".join(md_cell(h) for h in head) + " |", "|" + "---|" * len(head)]
            lines += ["| " + " | ".join(md_cell(c) for c in row) + " |" for row in rows_]
            lines.append("")
    with open(out, "w", encoding="utf-8") as f:
        f.write("\n".join(lines).rstrip() + "\n")


def write_docx(bl: list[tuple], out: str) -> None:
    try:
        from docx import Document
        from docx.shared import Inches, Pt, RGBColor
    except ImportError:
        sys.exit("python-docx is not installed (pip install -r requirements.txt)")
    doc = Document()
    doc.styles["Normal"].font.size = Pt(10)
    for b in bl:
        kind = b[0]
        if kind == "title":
            doc.add_heading(b[1], level=0)
        elif kind == "h1":
            doc.add_heading(b[1], level=1)
        elif kind == "h2":
            doc.add_heading(b[1], level=2)
        elif kind == "p":
            doc.add_paragraph(b[1])
        elif kind == "small":
            run = doc.add_paragraph().add_run(b[1])
            run.font.size, run.italic, run.font.color.rgb = (
                Pt(8.5),
                True,
                RGBColor(0x66, 0x66, 0x66),
            )
        elif kind == "bullet":
            doc.add_paragraph(b[1], style="List Bullet")
        elif kind == "img":
            doc.add_picture(b[1], width=Inches(6.3))
        elif kind == "table":
            t = doc.add_table(rows=1, cols=len(b[1]))
            t.style = "Light Grid Accent 1"
            for i, h in enumerate(b[1]):
                t.rows[0].cells[i].text = str(h)
            for row in b[2]:
                cells = t.add_row().cells
                for i, v in enumerate(row):
                    cells[i].text = str(v)
            for row in t.rows:
                for cell in row.cells:
                    for p in cell.paragraphs:
                        for r in p.runs:
                            r.font.size = Pt(8.5)
            doc.add_paragraph()
    doc.save(out)


def write_pdf(bl: list[tuple], out: str) -> None:
    try:
        from reportlab.lib import colors
        from reportlab.lib.pagesizes import A4
        from reportlab.lib.styles import ParagraphStyle, getSampleStyleSheet
        from reportlab.lib.units import cm
        from reportlab.platypus import (
            CondPageBreak,
            Image,
            ListFlowable,
            Paragraph,
            SimpleDocTemplate,
            Spacer,
            Table,
            TableStyle,
        )
    except ImportError:
        sys.exit("reportlab is not installed (pip install -r requirements.txt)")
    from xml.sax.saxutils import escape

    ss = getSampleStyleSheet()
    small = ParagraphStyle(
        "small", parent=ss["Normal"], fontSize=8, textColor=colors.HexColor(TEXT_2), leading=10
    )
    cell = ParagraphStyle("cell", parent=ss["Normal"], fontSize=7.5, leading=9)
    width = A4[0] - 3 * cm
    story = []
    for b in bl:
        kind = b[0]
        if kind == "title":
            story.append(Paragraph(escape(b[1]), ss["Title"]))
        elif kind in ("h1", "h2"):
            story.append(CondPageBreak(5 * cm))  # no heading alone at the foot of a page
            story.append(Paragraph(escape(b[1]), ss["Heading1" if kind == "h1" else "Heading2"]))
        elif kind == "p":
            story.append(Paragraph(escape(b[1]), ss["BodyText"]))
        elif kind == "small":
            story.append(Paragraph(escape(b[1]), small))
        elif kind == "bullet":
            story.append(
                ListFlowable(
                    [Paragraph(escape(b[1]), ss["BodyText"])], bulletType="bullet", start="•"
                )
            )
        elif kind == "img":
            from reportlab.lib.utils import ImageReader

            w, h = ImageReader(b[1]).getSize()
            story.append(Image(b[1], width=width, height=width * h / w))
        elif kind == "table":
            data = [[Paragraph(escape(str(c)), cell) for c in row] for row in [b[1], *b[2]]]
            n = len(b[1])
            # A Detail column holds sentences: give it 40% of the width.
            cols = (
                ([width * 0.6 / (n - 1)] * (n - 1) + [width * 0.4])
                if n > 1 and b[1][-1] == "Detail"
                else [width / n] * n
            )
            t = Table(data, repeatRows=1, hAlign="LEFT", colWidths=cols)
            t.setStyle(
                TableStyle(
                    [
                        ("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#f2f2f2")),
                        ("LINEBELOW", (0, 0), (-1, -1), 0.25, colors.HexColor(GRID)),
                        ("VALIGN", (0, 0), (-1, -1), "TOP"),
                    ]
                )
            )
            story.append(t)
        story.append(Spacer(1, 6))
    SimpleDocTemplate(
        out,
        pagesize=A4,
        leftMargin=1.5 * cm,
        rightMargin=1.5 * cm,
        topMargin=1.5 * cm,
        bottomMargin=1.5 * cm,
    ).build(story)


def main() -> None:
    p = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    p.add_argument("report")
    p.add_argument("narrative")
    p.add_argument("--format", choices=["md", "docx", "pdf"], default="md")
    p.add_argument("--out", required=True)
    p.add_argument(
        "--strict",
        action="store_true",
        help="stop when the narrative has numbers the report does not give",
    )
    a = p.parse_args()
    report, extra = load_report(a.report)
    with open(a.narrative, encoding="utf-8") as f:
        narrative = json.load(f)
    problems = check_numbers(narrative, report, extra)
    missing = [k for k in SECTIONS if not narrative.get(k)]
    missing += [
        f"charts.{c['id']}"
        for c in report.get("charts") or []
        if not (narrative.get("charts") or {}).get(c["id"])
        and not (c["id"] == "matches-per-period" and same_as_line(report))
    ]
    for m in missing:
        print(f"warning: no narrative for {m}", file=sys.stderr)
    for prob in problems:
        print(f"warning: {prob}", file=sys.stderr)
    if problems and a.strict:
        sys.exit(
            "numbers in the narrative are not in the report: fix them, or quote the report's own numbers"
        )
    assets = os.path.splitext(os.path.abspath(a.out))[0] + "_charts"
    bl = blocks(report, extra, narrative, assets)
    {"md": write_md, "docx": write_docx, "pdf": write_pdf}[a.format](bl, a.out)
    print(f"wrote {a.out}" + (f" (charts in {assets})" if a.format == "md" else ""))


if __name__ == "__main__":
    main()
