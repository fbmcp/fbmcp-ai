#!/usr/bin/env python3
"""Makes the client's report from xray.json and pains.json: Word, PDF or Markdown.

    python3 render_report.py <client folder> --format docx|pdf|md [--out FILE] [--brand NAME] [--font FILE.ttf --bold FILE.ttf]
    python3 render_report.py --words        the headings and fixed words, to translate into pains.json report.headings

It stops when check.py finds errors. Markdown needs nothing; Word needs python-docx and PDF reportlab (requirements.txt).
"""

from __future__ import annotations

import argparse
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from check import check_folder  # noqa: E402

WORDS = {
    "for": "Prepared for",
    "summary": "Summary",
    "data": "Your data today",
    "source": "Source",
    "how": "How it arrives",
    "dataset": "Data",
    "rows": "Rows",
    "period": "Period",
    "personalFields": "Personal fields",
    "none": "none",
    "problemsFound": "What we found in the data",
    "found": "Found",
    "whatWeDo": "What we do about it",
    "infrastructure": "Your infrastructure",
    "item": "Item",
    "today": "Today",
    "action": "To do",
    "unknown": "not known yet",
    "pains": "Your problems and what answers them",
    "who": "Who",
    "often": "How often",
    "cost": "Cost",
    "perYear": "a year",
    "estimate": "our estimate",
    "clientFigure": "your figure",
    "handled": "Handled today",
    "youGet": "You get",
    "verdict": "Result",
    "solved": "Solved",
    "partly": "Partly solved",
    "not": "Not solved with today's data",
    "missing": "Missing",
    "figures": "What your dashboards can show",
    "figure": "Figure",
    "answer": "From your data",
    "yes": "Yes",
    "partlyFit": "Partly",
    "no": "No",
    "toKnow": "Missing, or good to know",
    "notGet": "What you do not get",
    "everything": "Every problem we discussed is answered.",
    "needs": "What we need from you",
    "steps": "Setup steps",
    "step": "Step",
    "whoDoes": "Who",
    "when": "When",
    "open": "Open questions",
    "condition": "Rule: a value outside its limits",
    "duration": "Rule: the time between two events",
    "sequence": "Rule: events in the right order",
    "chart": "Dashboard chart",
    "report": "Report",
    "alert": "Alert",
    "assistant": "Question to the assistant (needs AI mode)",
    "houses": "My houses",
    "privacy": "Data protection",
    "privacyText": "This report was made from headers, counts, sums and made-up samples. It holds no personal data.",
    "privacyConsent": "Real rows were read with your written consent of {date}.",
}
ITEMS = {
    "host": "Server",
    "docker": "Docker",
    "cpu_memory": "Processor and memory",
    "disk": "Disk",
    "network": "Network",
    "proxy": "Proxy",
    "export_folder": "Where exports land",
    "export_schedule": "Who exports, and when",
    "database_access": "Database access",
    "sign_in": "Sign-in",
    "backups": "Backups",
    "retention": "How long data is kept",
    "data_protection": "Data protection",
    "contact": "Technical contact",
}
WORDS.update({"item." + k: v for k, v in ITEMS.items()})


def blocks(x, p, brand=None):
    r = p["report"]
    w = {**WORDS, **r.get("headings", {})}
    out = [
        ("title", r["title"]),
        ("small", f"{w['for']} {x['client']} · {p['date']}" + (f" · {brand}" if brand else "")),
    ]
    out += [("h1", w["summary"])] + [("p", t) for t in r["summary"]]

    order = {"solved": 0, "partly": 1, "not": 2}
    pains = sorted(p["pains"], key=lambda q: (-q["cost"].get("perYear", 0), order[q["verdict"]]))
    out.append(("h1", w["pains"]))
    for i, q in enumerate(pains, 1):
        cost = q["cost"]["text"]
        if "perYear" in q["cost"]:
            whose = w["clientFigure"] if q["cost"]["from"] == "client" else w["estimate"]
            cost += f" ({q['cost']['perYear']:,.0f} {q['cost']['currency']} {w['perYear']}, {whose}: {q['cost']['how']})"
        out.append(("h2", f"{i}. {q['problem']}"))
        rows = [
            [w["who"], q["who"]],
            [w["often"], q["often"]],
            [w["cost"], cost],
            [w["handled"], q["today"]],
        ]
        if q["answers"]:
            rows.append(
                [
                    w["youGet"],
                    "\n".join(
                        f"{w[a['kind']]}: {a['what']}"
                        + (f" ({a['limits']})" if a.get("limits") else "")
                        for a in q["answers"]
                    ),
                ]
            )
        rows.append([w["verdict"], w[q["verdict"]]])
        if q.get("missing"):
            rows.append([w["missing"], q["missing"]])
        out.append(("facts", rows))

    out.append(("h1", w["figures"]))
    say = lambda t: w.get(t, t)  # noqa: E731  (figures, notes and fields can be translated in report.headings too)
    fit = {"yes": w["yes"], "partly": w["partlyFit"], "no": w["no"]}
    out.append(
        (
            "table",
            [w["figure"], w["answer"], w["toKnow"]],
            [
                [
                    say(f["figure"]),
                    fit[f["answer"]],
                    "\n".join(
                        (
                            [
                                ", ".join(
                                    say(m.replace("@time", "time").replace("_", " "))
                                    for m in f["missing"]
                                )
                            ]
                            if f.get("missing")
                            else []
                        )
                        + ([say(f["note"])] if f.get("note") else [])
                    )
                    or "-",
                ]
                for f in x["fit"]
            ],
            [0.4, 0.2, 0.4],
        )
    )

    out.append(("h1", w["notGet"]))
    without = [f"{q['problem']}: {q['missing']}" for q in pains if q["verdict"] != "solved"]
    out += [("bullet", t) for t in without] or [("p", w["everything"])]

    out.append(("h1", w["data"]))
    out.append(
        (
            "table",
            [w["source"], w["how"]],
            [[s["system"], s["delivery"]] for s in x["sources"]],
            [0.4, 0.6],
        )
    )
    rows = []
    for d in x["datasets"]:
        personal = [f["column"] for f in d["fields"] if f["role"] == "personal"]
        period = f"{d['time']['first']} – {d['time']['last']}" if d["time"] else "-"
        rows.append(
            [
                d["about"],
                f"{d['controlTotals']['rows']:,}",
                period,
                ", ".join(personal) or w["none"],
            ]
        )
    out.append(
        (
            "table",
            [w["dataset"], w["rows"], w["period"], w["personalFields"]],
            rows,
            [0.35, 0.15, 0.25, 0.25],
        )
    )
    problems = [[d["about"], q["text"], q["action"]] for d in x["datasets"] for q in d["problems"]]
    if problems:
        out += [
            ("h2", w["problemsFound"]),
            ("table", [w["dataset"], w["found"], w["whatWeDo"]], problems, [0.25, 0.4, 0.35]),
        ]

    out.append(("h1", w["infrastructure"]))
    out.append(
        (
            "table",
            [w["item"], w["today"], w["action"]],
            [
                [
                    w.get("item." + i["item"], i["item"]),
                    w["unknown"] if i["status"] == "unknown" else i["answer"],
                    i.get("action") or "-",
                ]
                for i in x["infrastructure"]
            ],
            [0.25, 0.4, 0.35],
        )
    )
    for key, items in (("needs", r["needs"]), ("open", x["open"])):
        if items:
            out += [("h1", w[key])] + [("bullet", t) for t in items]
    out.append(("h1", w["steps"]))
    out.append(
        (
            "table",
            ["#", w["step"], w["whoDoes"], w["when"]],
            [
                [str(i), s["step"], s["who"], s.get("when", "-")]
                for i, s in enumerate(r["steps"], 1)
            ],
            [0.06, 0.54, 0.2, 0.2],
        )
    )
    consent = x["realRowsConsent"]
    out += [
        ("h1", w["privacy"]),
        ("p", w["privacyConsent"].format(date=consent["date"]) if consent else w["privacyText"]),
    ]
    return out


def write_md(bl, out):
    cell = lambda v: str(v).replace("|", "\\|").replace("\n", "<br>")  # noqa: E731
    lines = []
    for b in bl:
        if b[0] in ("title", "h1", "h2"):
            lines += [{"title": "# ", "h1": "## ", "h2": "### "}[b[0]] + b[1], ""]
        elif b[0] == "small":
            lines += [f"*{b[1]}*", ""]
        elif b[0] == "p":
            lines += [b[1], ""]
        elif b[0] == "bullet":
            lines += ["- " + b[1], ""]
        elif b[0] == "facts":
            lines += [f"- **{k}:** {cell(v)}" for k, v in b[1]] + [""]
        else:
            lines += ["| " + " | ".join(map(cell, b[1])) + " |", "|" + "---|" * len(b[1])]
            lines += ["| " + " | ".join(map(cell, r)) + " |" for r in b[2]] + [""]
    with open(out, "w", encoding="utf-8") as f:
        f.write("\n".join(lines))


def write_docx(bl, out):
    try:
        from docx import Document
        from docx.oxml import OxmlElement
        from docx.oxml.ns import qn
        from docx.shared import Cm, Pt, RGBColor
    except ImportError:
        sys.exit("python-docx is not installed (requirements.txt)")
    doc = Document()
    section = doc.sections[0]
    section.page_width, section.page_height = Cm(21), Cm(29.7)
    section.left_margin = section.right_margin = Cm(2)
    doc.styles["Normal"].font.name, doc.styles["Normal"].font.size = "Arial", Pt(10)
    for name in ("Title", "Heading 1", "Heading 2"):
        # The template's headings name a theme font, which wins over a plain one.
        fonts = doc.styles[name].element.get_or_add_rPr().get_or_add_rFonts()
        fonts.attrib.clear()
        for letters in ("ascii", "hAnsi", "cs", "eastAsia"):
            fonts.set(qn("w:" + letters), "Arial")

    def table(head, rows, widths):
        t = doc.add_table(rows=0, cols=len(widths))
        t.style, t.autofit = "Light Grid Accent 1" if head else "Table Grid", False
        for i, n in enumerate(widths):
            t.columns[i].width = Cm(17 * n)
        for n, row in enumerate(([head] if head else []) + rows):
            line = t.add_row()
            line._tr.get_or_add_trPr().append(OxmlElement("w:cantSplit"))
            if head and n == 0:
                line._tr.get_or_add_trPr().append(OxmlElement("w:tblHeader"))
            for i, v in enumerate(row):
                line.cells[i].width = Cm(17 * widths[i])
                line.cells[i].text = str(v)
                for par in line.cells[i].paragraphs:
                    par.paragraph_format.space_after = Pt(2)
                    for run in par.runs:
                        run.font.size, run.bold = Pt(9), (n == 0 if head else i == 0)
        doc.add_paragraph()

    for b in bl:
        if b[0] in ("title", "h1", "h2"):
            doc.add_heading(b[1], level={"title": 0, "h1": 1, "h2": 2}[b[0]])
        elif b[0] == "small":
            run = doc.add_paragraph().add_run(b[1])
            run.font.size, run.font.color.rgb = Pt(9), RGBColor(0x66, 0x66, 0x66)
        elif b[0] == "p":
            doc.add_paragraph(b[1])
        elif b[0] == "bullet":
            doc.add_paragraph(b[1], style="List Bullet")
        elif b[0] == "facts":
            table(None, b[1], [0.25, 0.75])
        else:
            table(b[1], b[2], b[3])
    doc.save(out)


FONTS = [
    (
        "/System/Library/Fonts/Supplemental/Arial.ttf",
        "/System/Library/Fonts/Supplemental/Arial Bold.ttf",
    ),
    ("C:/Windows/Fonts/arial.ttf", "C:/Windows/Fonts/arialbd.ttf"),
    (
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
    ),
    (
        "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf",
    ),
]


def write_pdf(bl, out, font=None, bold=None):
    try:
        from reportlab.lib import colors
        from reportlab.lib.pagesizes import A4
        from reportlab.lib.styles import ParagraphStyle
        from reportlab.lib.units import cm
        from reportlab.pdfbase import pdfmetrics
        from reportlab.pdfbase.ttfonts import TTFont
        from reportlab.platypus import (
            CondPageBreak,
            KeepTogether,
            Paragraph,
            SimpleDocTemplate,
            Spacer,
            Table,
            TableStyle,
        )
    except ImportError:
        sys.exit("reportlab is not installed (requirements.txt)")
    from xml.sax.saxutils import escape

    pair = next(
        (
            (f, b)
            for f, b in ([(font, bold or font)] if font else []) + FONTS
            if os.path.exists(f) and os.path.exists(b)
        ),
        None,
    )
    normal, strong = "Helvetica", "Helvetica-Bold"
    if pair:  # The built-in fonts have no Greek or Cyrillic letters.
        pdfmetrics.registerFont(TTFont("Body", pair[0]))
        pdfmetrics.registerFont(TTFont("BodyBold", pair[1]))
        normal, strong = "Body", "BodyBold"
    else:
        try:
            json.dumps(bl, ensure_ascii=False).encode("cp1252")
        except UnicodeEncodeError:
            sys.exit("no font with these letters was found: give one with --font and --bold")

    def style(name, size, f=normal, **k):
        return ParagraphStyle(name, fontName=f, fontSize=size, leading=size * 1.35, **k)

    title, h1 = (
        style("title", 20, strong, spaceAfter=4),
        style("h1", 14, strong, spaceBefore=12, spaceAfter=4),
    )
    h2, body = (
        style("h2", 11, strong, spaceBefore=6, spaceAfter=3),
        style("body", 9.5, spaceAfter=4),
    )
    small, cell, first = (
        style("small", 8.5, textColor=colors.HexColor("#666666")),
        style("cell", 8.5),
        style("first", 8.5, strong),
    )
    width, story = A4[0] - 4 * cm, []
    text = lambda v, s: Paragraph(escape(str(v)).replace("\n", "<br/>"), s)  # noqa: E731
    for b in bl:
        if b[0] in ("h1", "h2"):
            story.append(CondPageBreak(3 * cm if b[0] == "h1" else 4 * cm))
        if b[0] in ("title", "h1", "h2", "p", "small"):
            story.append(
                text(b[1], {"title": title, "h1": h1, "h2": h2, "p": body, "small": small}[b[0]])
            )
        elif b[0] == "bullet":
            story.append(
                Paragraph(
                    escape(b[1]),
                    ParagraphStyle("bullet", parent=body, leftIndent=12),
                    bulletText="•",
                )
            )
        else:
            if b[0] == "facts":
                data, widths, head = (
                    [[text(k, first), text(v, cell)] for k, v in b[1]],
                    [0.25, 0.75],
                    [],
                )
            else:
                data, widths = (
                    [[text(c, first) for c in b[1]]] + [[text(c, cell) for c in r] for r in b[2]],
                    b[3],
                )
                head = [("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#f2f2f2"))]
            t = Table(
                data,
                colWidths=[width * n for n in widths],
                repeatRows=1 if head else 0,
                hAlign="LEFT",
            )
            t.setStyle(
                TableStyle(
                    head
                    + [
                        ("LINEBELOW", (0, 0), (-1, -1), 0.25, colors.HexColor("#d0d0d0")),
                        ("VALIGN", (0, 0), (-1, -1), "TOP"),
                    ]
                )
            )
            # A problem stays on one page with its heading.
            whole = [story.pop()] if b[0] == "facts" else []
            story += [KeepTogether(whole + [t]) if whole else t, Spacer(1, 6)]

    def foot(canvas, doc):
        canvas.setFont(normal, 8)
        canvas.drawRightString(A4[0] - 2 * cm, 1.2 * cm, str(doc.page))

    SimpleDocTemplate(
        out,
        pagesize=A4,
        leftMargin=2 * cm,
        rightMargin=2 * cm,
        topMargin=2 * cm,
        bottomMargin=2 * cm,
        title=bl[0][1],
    ).build(story, onFirstPage=foot, onLaterPages=foot)


def main(argv=None):
    p = argparse.ArgumentParser(
        description="Makes the client's report from xray.json and pains.json."
    )
    p.add_argument("folder", nargs="?")
    p.add_argument("--format", choices=["docx", "pdf", "md"], default="docx")
    p.add_argument("--out")
    p.add_argument("--brand", help="who made the report")
    p.add_argument("--font")
    p.add_argument("--bold")
    p.add_argument("--words", action="store_true")
    a = p.parse_args(argv)
    if a.words:
        print(json.dumps(WORDS, indent=1))
        return 0
    if not a.folder:
        p.error("give the client folder")
    errors, _, files = check_folder(a.folder)
    if "xray" not in files or "pains" not in files:
        errors.append("xray.json and pains.json must both be there and valid")
    if errors:
        print("\n".join("error: " + e for e in errors), file=sys.stderr)
        return 1
    out = a.out or os.path.join(a.folder, "report." + a.format)
    bl = blocks(files["xray"], files["pains"], a.brand)
    if a.format == "pdf":
        write_pdf(bl, out, a.font, a.bold)
    else:
        {"md": write_md, "docx": write_docx}[a.format](bl, out)
    print("wrote " + out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
