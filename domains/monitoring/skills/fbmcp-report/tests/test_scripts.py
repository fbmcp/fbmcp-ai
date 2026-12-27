"""Checks the scripts with the standard library only: python3 -m unittest discover -s tests (from fbmcp-report).

report-day.json is a real answer of fbmcp-c's GET /api/v1/reports (its ReportTests seed, workflow wf-rep, 2026-11-23 to
2026-11-29). raw/ holds the plain fbmcp-query answers for the same data. Both paths must give the same numbers.
"""

import json
import os
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
SCRIPTS = os.path.join(HERE, "..", "scripts")
sys.path.insert(0, SCRIPTS)

from datetime import date  # noqa: E402

import render  # noqa: E402
from reportlib import periods, spans  # noqa: E402


def standalone(tmp: str) -> dict:
    out = os.path.join(tmp, "report.json")
    subprocess.run(
        [
            sys.executable,
            os.path.join(SCRIPTS, "build_model.py"),
            "--raw",
            os.path.join(HERE, "raw"),
            "--workflow",
            "wf-rep",
            "--from",
            "2026-11-23",
            "--to",
            "2026-11-29",
            "--out",
            out,
        ],
        check=True,
        capture_output=True,
    )
    with open(out, encoding="utf-8") as f:
        return json.load(f)


class Parity(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = render.load_report(os.path.join(HERE, "report-day.json"))[0]
        cls.tmp = tempfile.mkdtemp()
        cls.local = render.nullable(standalone(cls.tmp))

    def same(self, pick):
        self.assertEqual(pick(self.server), pick(self.local))

    def test_summary(self):
        for key in ("matched", "daysWithData", "perDay"):
            self.same(lambda r: r["summary"]["current"][key])
            self.same(lambda r: r["summary"]["previous"][key])
        self.same(lambda r: r["summary"]["changePct"])
        self.same(
            lambda r: (
                r["summary"]["rules"]["instances"],
                r["summary"]["rules"]["failures"],
                r["summary"]["rules"]["failureShare"],
            )
        )
        self.same(lambda r: r["summary"]["issues"])

    def test_coverage(self):
        self.same(
            lambda r: (
                r["coverage"]["daysWithData"],
                r["coverage"]["missingDayCount"],
                r["coverage"]["missingDays"],
            )
        )
        self.same(lambda r: r["coverage"]["terminalsWithoutSummaries"])

    def test_periods(self):
        self.same(
            lambda r: [
                (
                    p["label"],
                    p["counts"]["matched"],
                    p["counts"]["perDay"],
                    p["worst"],
                    p["best"],
                    p["rules"]["failures"],
                )
                for p in r["periods"]
            ]
        )

    def test_issues(self):
        self.same(
            lambda r: [
                (i["kind"], i["subject"], i["current"], i["previous"], i["ratio"], i["detail"])
                for i in r["issues"]
            ]
        )

    def test_categories_and_terminals(self):
        self.same(
            lambda r: [
                (c["value"], c["matched"], c["previousMatched"], c["changePct"])
                for c in r["topCategories"]
            ]
        )
        for side in ("worst", "best"):
            self.same(
                lambda r: [
                    (
                        t["terminal"],
                        t["matched"],
                        t["perDay"],
                        t["previousPerDay"],
                        t["changePct"],
                        t["ruleFailures"],
                    )
                    for t in r["terminals"][side]
                ]
            )
        self.same(lambda r: r["terminals"]["minRunsForBest"])

    def test_drill_down(self):
        self.same(
            lambda r: (
                r["drillDown"]["worstDay"],
                r["drillDown"]["partsGranularity"],
                r["drillDown"]["finerNeedsRows"],
                r["drillDown"]["reason"],
            )
        )
        self.same(lambda r: [(t["terminal"], t["matched"]) for t in r["drillDown"]["topTerminals"]])
        self.same(lambda r: [(c["value"], c["matched"]) for c in r["drillDown"]["topCategories"]])

    def test_charts(self):
        self.same(
            lambda r: {
                c["id"]: [(s["name"], s["values"], s["facts"]) for s in c["series"]]
                for c in r["charts"]
            }
        )


class Render(unittest.TestCase):
    def test_markdown_without_matplotlib_still_has_every_section(self):
        with tempfile.TemporaryDirectory() as tmp:
            report, extra = render.load_report(os.path.join(HERE, "report-day.json"))
            out = os.path.join(tmp, "r.md")
            render.write_md(
                render.blocks(
                    report, extra, {"summary": "Matches rose to 926."}, os.path.join(tmp, "c")
                ),
                out,
            )
            with open(out, encoding="utf-8") as f:
                text = f.read()
        for heading in (
            "## Summary",
            "## Periods",
            "## The worst period: 2026-11-25",
            "## Issues",
            "## Top categories",
            "## Worst and best terminals",
            "## Business rules",
            "## Data coverage and notes",
        ):
            self.assertIn(heading, text)
        self.assertIn("| 2026-11-25 | 905 |", text)

    def test_numbers_not_in_the_report_are_found(self):
        report, extra = render.load_report(os.path.join(HERE, "report-day.json"))
        ok = {
            "summary": "926 matches, 308.67 a day, up 2,793.75%; 75% of pay failed on 2026-11-25.",
            "charts": {},
        }
        self.assertEqual([], render.check_numbers(ok, report, extra))
        bad = {
            "summary": "About 1,200 matches.",
            "charts": {"matches-over-time": "It peaked at 950."},
        }
        self.assertEqual(
            [
                "summary: 1,200 is not in the report",
                "charts.matches-over-time: 950 is not in the report",
            ],
            render.check_numbers(bad, report, extra),
        )


class Library(unittest.TestCase):
    def test_weeks_start_on_monday_and_are_clipped(self):
        labels = [p["label"] for p in periods(date(2026, 11, 4), date(2026, 11, 17), "week")]
        self.assertEqual(
            ["2026-11-04 to 2026-11-08", "2026-11-09 to 2026-11-15", "2026-11-16 to 2026-11-17"],
            labels,
        )

    def test_spans(self):
        self.assertEqual(
            [
                {"from": "2026-11-01", "to": "2026-11-02"},
                {"from": "2026-11-04", "to": "2026-11-04"},
            ],
            spans([date(2026, 11, 1), date(2026, 11, 2), date(2026, 11, 4)]),
        )


if __name__ == "__main__":
    unittest.main()
