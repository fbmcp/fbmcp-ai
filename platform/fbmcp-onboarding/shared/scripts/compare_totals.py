#!/usr/bin/env python3
"""Compares what the portal counts with what the X-Ray counted, and writes the result into setup.json.

    python3 compare_totals.py <client folder> portal.json

portal.json holds the portal's answers, one entry per workflow:
    {"hotel-bookings": {"dataset": "bookings", "rows": 119390, "first": "2015-07-01", "last": "2017-08-31",
                        "sums": {"total_revenue": 40783877.9}}}
Rows and days must be equal; a sum may differ by rounding (one part in a million, or 0.01). An explanation already in
setup.json stays only while its numbers are the same. Exit 1 when something differs. Standard library only.
"""

from __future__ import annotations

import json
import os
import sys
from decimal import Decimal, InvalidOperation


def close(expected, found):
    try:
        a, b = Decimal(str(expected)), Decimal(str(found))
    except InvalidOperation:
        return False
    return abs(a - b) <= max(Decimal("0.01"), abs(a) / 1_000_000)


def compare(xray, portal):
    datasets = {d["id"]: d for d in xray["datasets"]}
    out = []
    for workflow, got in portal.items():
        if got.get("dataset") not in datasets:
            sys.exit(f"{workflow}: xray.json has no dataset {got.get('dataset')}")
        d = datasets[got["dataset"]]
        want = d["controlTotals"]

        def line(what, expected, found, match):
            out.append(
                {
                    "dataset": d["id"],
                    "workflow": workflow,
                    "what": what,
                    "expected": str(expected),
                    "found": None if found is None else str(found),
                    "match": bool(match),
                }
            )

        line("rows", want["rows"], got.get("rows"), got.get("rows") == want["rows"])
        for name, expected in want["sums"].items():
            found = got.get("sums", {}).get(name)
            line(f"sum of {name}", expected, found, found is not None and close(expected, found))
        for end in ("first", "last"):
            if d["time"] and end in got:
                line(
                    f"{end} day",
                    d["time"][end],
                    str(got[end])[:10],
                    str(got[end])[:10] == d["time"][end],
                )
    return out


def main(argv):
    if len(argv) != 2:
        print(__doc__)
        return 2
    folder, portal_path = argv
    path = os.path.join(folder, "setup.json")
    with open(os.path.join(folder, "xray.json"), encoding="utf-8") as f:
        xray = json.load(f)
    with open(portal_path, encoding="utf-8") as f:
        # Numbers stay as written: a float would lose cents in a large sum.
        portal = json.load(f, parse_float=Decimal)
    with open(path, encoding="utf-8") as f:
        setup = json.load(f)
    lines = compare(xray, portal)
    same = lambda t: (t["dataset"], t["workflow"], t["what"], t["expected"], t["found"])  # noqa: E731
    explained = {same(t): t["explanation"] for t in setup.get("totals", []) if t.get("explanation")}
    for t in lines:
        if not t["match"] and same(t) in explained:
            t["explanation"] = explained[same(t)]
    redone = {t["workflow"] for t in lines}
    setup["totals"] = [t for t in setup.get("totals", []) if t["workflow"] not in redone] + lines
    with open(path, "w", encoding="utf-8") as f:
        json.dump(setup, f, ensure_ascii=False, indent=2)
    for t in lines:
        word = "same" if t["match"] else "explained" if t.get("explanation") else "DIFFERENT"
        print(
            f"{word:10}{t['workflow']}: {t['what']}: expected {t['expected']}, portal {t['found']}"
        )
    return 0 if all(t["match"] or t.get("explanation") for t in lines) else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
