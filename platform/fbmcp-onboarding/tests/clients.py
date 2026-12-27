"""Made-up clients for the tests: one per sector, built from the messy export of tests/messy/<sector>."""

import glob
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(ROOT, "shared", "scripts"))
import check  # noqa: E402
import profile_data  # noqa: E402

SECTORS = ["monitoring", "hotels", "schools", "financial", "real-estate"]

# sector: role, time column, key, {column: (name, role)}, the control sum, derived fields, one answer (kind, fields, limits)
SHAPES = {
    "hotels": (
        "transactions",
        "Arrival",
        ["booking_id"],
        {
            "Αρ. Κράτησης": ("booking_id", "id"),
            "Property": ("property_id", "dimension"),
            "Guest Name": ("guest_name", "personal"),
            "E-mail": ("guest_email", "personal"),
            "Arrival": ("arrival_date", "time"),
            "Status": ("reservation_status", "dimension"),
            "Channel": ("distribution_channel", "dimension"),
            "Room Revenue": ("room_revenue", "measure"),
        },
        [{"name": "is_canceled", "from": ["reservation_status"], "how": "1 when Cancelled"}],
        ("chart", ["is_canceled", "distribution_channel"], None),
    ),
    "monitoring": (
        "rules",
        "time",
        [],
        {"archive name": ("terminal", "dimension"), "message": ("message", "text")},
        [{"name": "state", "from": ["message"], "how": "OUT_OF_SERVICE and IN_SERVICE"}],
        ("duration", ["terminal", "state"], "over 1 hour"),
    ),
    "schools": (
        "assessments",
        "Given on",
        ["student_id", "subject"],
        {
            "Student No": ("student_id", "id"),
            "Pupil Name": ("student_name", "personal"),
            "Subject": ("subject", "dimension"),
            "Term": ("period", "dimension"),
            "Mark": ("grade", "measure"),
            "Absences": ("absences", "measure"),
        },
        [],
        ("chart", ["grade", "subject"], None),
    ),
    "financial": (
        "ohlcv",
        "c0",
        ["symbol", "@time"],
        {
            "file name": ("symbol", "dimension"),
            "c0": ("ts", "time"),
            "c1": ("open", "measure"),
            "c2": ("high", "measure"),
            "c3": ("low", "measure"),
            "c4": ("close", "measure"),
            "c5": ("volume", "measure"),
        },
        [],
        ("condition", ["volume", "symbol"], "over 3 times the usual"),
    ),
    "real-estate": (
        "sales",
        "Signed",
        ["tx_id"],
        {
            "no": ("tx_id", "id"),
            "Signed": ("sold_on", "time"),
            "Price": ("price", "measure"),
            "Type": ("property_type_name", "dimension"),
            "Town": ("town", "dimension"),
            "Buyer.Name": ("buyer", "personal"),
            "Street": ("street", "personal"),
        },
        [],
        ("chart", ["price", "town"], None),
    ),
}


def planted(sector):
    with open(os.path.join(HERE, "messy", sector, "planted.json"), encoding="utf-8") as f:
        return json.load(f)


def exports(sector):
    return sorted(
        f
        for f in glob.glob(os.path.join(HERE, "messy", sector, "*"))
        if not f.endswith("planted.json")
    )


def profile(sector, folder):
    """Runs the profiler as the operator would. Gives the profile."""
    out = os.path.join(folder, "profile.json")
    code = profile_data.run(
        [
            *exports(sector),
            *planted(sector)["args"],
            "--out",
            out,
            "--samples",
            os.path.join(folder, "samples"),
        ]
    )
    if code:
        raise AssertionError(f"the profiler ended with {code}")
    with open(out, encoding="utf-8") as f:
        return json.load(f)


def save(folder, name, value):
    with open(os.path.join(folder, name), "w", encoding="utf-8") as f:
        json.dump(value, f, ensure_ascii=False, indent=2)


def xray(sector, prof):
    role, _, key, fields, derived, _ = SHAPES[sector]
    d = prof["datasets"][0]
    stored = d["controlTotals"]["stored"]
    names = {column: name for column, (name, _) in fields.items()}
    return {
        "version": 1,
        "client": f"Test {sector}",
        "sector": sector,
        "date": "2026-12-01",
        "realRowsConsent": None,
        "sources": [
            {
                "id": "main",
                "kind": "files",
                "system": "Test system",
                "delivery": "a file every night",
            }
        ],
        "datasets": [
            {
                "id": "main-data",
                "source": "main",
                "role": role,
                "about": "one row of the messy export",
                "profile": "profile.json",
                "format": d["format"],
                "time": {
                    "field": SHAPES[sector][1],
                    "first": d["time"]["first"][:10],
                    "last": d["time"]["last"][:10],
                },
                "key": key,
                "dedupe": bool(key),
                "fields": [
                    {"column": c, "name": n, "role": r, "meaning": f"the {n}", "confirmed": True}
                    for c, (n, r) in fields.items()
                ],
                "derived": derived,
                "problems": [
                    {"code": i["code"], "text": i["text"], "action": "see the method"}
                    for i in d["issues"]
                ],
                "controlTotals": {
                    "rows": stored["rows"],
                    "sums": {names[c]: v for c, v in stored.get("sums", {}).items()},
                },
            }
        ],
        "infrastructure": [
            {"item": i, "answer": "known", "status": "ok"} for i in check.INFRASTRUCTURE
        ],
        "open": [],
    }


def pains(sector):
    kind, fields, limits = SHAPES[sector][5]
    answer = {
        "kind": kind,
        "what": "shows it",
        "dataset": "main-data",
        "fields": fields,
        **({"limits": limits} if limits else {}),
    }
    return {
        "version": 1,
        "client": f"Test {sector}",
        "sector": sector,
        "date": "2026-12-02",
        "roles": ["manager"],
        "pains": [
            {
                "id": "late",
                "who": "manager",
                "problem": "We see it too late",
                "today": "by hand",
                "often": "every week",
                "cost": {
                    "text": "two hours a week",
                    "perYear": 3120,
                    "currency": "EUR",
                    "from": "client",
                    "how": "2 h x 52 x 30",
                },
                "wants": "see it the next day",
                "answers": [answer],
                "verdict": "solved",
            },
            {
                "id": "future",
                "who": "manager",
                "problem": "What will happen next year?",
                "today": "a guess",
                "often": "once a year",
                "cost": {"text": "not known"},
                "wants": "a forecast",
                "answers": [],
                "verdict": "not",
                "missing": "The suite does not forecast",
            },
        ],
        "report": {
            "title": "X-Ray and plan – Αναφορά",
            "summary": ["Your data can answer one of two problems."],
            "needs": ["A folder for the exports"],
            "steps": [{"step": "Install", "who": "us"}],
            "approved": {"by": "the manager", "date": "2026-12-03"},
        },
    }


def setup(sector):
    return {
        "version": 1,
        "client": f"Test {sector}",
        "sector": sector,
        "date": "2026-12-10",
        "installation": {
            "suiteVersion": "4.0.0",
            "portal": "https://portal.test",
            "agent": "agent-1",
            "licenses": [{"product": "fbmcp-w", "expires": "2027-12-31"}],
            "checks": [{"check": "a viewer sees no personal data", "ok": True}],
        },
        "workflows": [
            {
                "id": "main-flow",
                "dataset": "main-data",
                "file": "workflows/main-flow.json",
                "test": {"how": "preview_workflow", "ok": True},
                "revision": 1,
            }
        ],
        "totals": [],
        "pains": [{"id": "late", "shown": "Home", "ok": True}],
        "open": [],
        "accepted": None,
    }


def with_fit(x):
    with open(
        os.path.join(ROOT, "skills", "xray-" + x["sector"], "fit.json"), encoding="utf-8"
    ) as f:
        x["fit"] = check.fit(x, json.load(f))
    return x


def client(sector, folder):
    """A client folder up to the approved report. Gives its three files."""
    files = with_fit(xray(sector, profile(sector, folder))), pains(sector), setup(sector)
    for name, value in zip(("xray.json", "pains.json", "setup.json"), files):
        save(folder, name, value)
    return files


def portal_answer(x):
    """What a portal with every row would say."""
    d = x["datasets"][0]
    return {
        "main-flow": {
            "dataset": d["id"],
            "rows": d["controlTotals"]["rows"],
            "first": d["time"]["first"],
            "last": d["time"]["last"],
            "sums": dict(d["controlTotals"]["sums"]),
        }
    }
