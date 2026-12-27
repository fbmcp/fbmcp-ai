#!/usr/bin/env python3
"""Checks a client folder, and works out which dashboard figures the client's data can fill.

    python3 check.py folder <client folder>              every file against its schema and the others; exit 1 on errors
    python3 check.py fit <xray.json> <fit.json>          fills the fit table of xray.json from its fields
    python3 check.py ready pains|setup <client folder>   may the next stage start?

Standard library only.
"""

from __future__ import annotations

import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from profile_data import EMAIL, IBAN, has_card  # noqa: E402

INFRASTRUCTURE = [
    "host",
    "docker",
    "cpu_memory",
    "disk",
    "network",
    "proxy",
    "export_folder",
    "export_schedule",
    "sign_in",
    "backups",
    "retention",
    "data_protection",
    "contact",
]
TYPES = {"object": dict, "array": list, "string": str, "boolean": bool, "null": type(None)}


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


# --- Schema: the few keywords our schemas use -------------------------------------------------------------------------


def is_type(value, name):
    if name == "integer":
        return isinstance(value, int) and not isinstance(value, bool)
    if name == "number":
        return isinstance(value, (int, float)) and not isinstance(value, bool)
    return isinstance(value, TYPES[name])


def validate(value, schema, at=""):
    where = at or "/"
    kinds = schema.get("type")
    if kinds:
        kinds = [kinds] if isinstance(kinds, str) else kinds
        if not any(is_type(value, k) for k in kinds):
            return [f"{where}: must be {' or '.join(kinds)}"]
    if "enum" in schema and value not in schema["enum"]:
        return [f"{where}: must be one of {', '.join(map(str, schema['enum']))}"]
    out = []
    if isinstance(value, str):
        if len(value.strip()) < schema.get("minLength", 0):
            out.append(f"{where}: is empty")
        elif "pattern" in schema and not re.search(schema["pattern"], value):
            out.append(f"{where}: does not match {schema['pattern']}")
    elif isinstance(value, list):
        if len(value) < schema.get("minItems", 0):
            out.append(f"{where}: needs at least {schema['minItems']}")
        for i, v in enumerate(value):
            out += validate(v, schema.get("items", {}), f"{at}/{i}")
    elif isinstance(value, dict):
        out += [f"{where}: {k} is missing" for k in schema.get("required", []) if k not in value]
        known, extra = schema.get("properties", {}), schema.get("additionalProperties", True)
        for k, v in value.items():
            if k in known:
                out += validate(v, known[k], f"{at}/{k}")
            elif extra is False:
                out.append(f"{where}: {k} is not a known key")
            elif isinstance(extra, dict):
                out += validate(v, extra, f"{at}/{k}")
    elif "minimum" in schema and is_type(value, "number") and value < schema["minimum"]:
        out.append(f"{where}: is below {schema['minimum']}")
    return out


# --- The files against each other ------------------------------------------------------------------------------------


def names_of(dataset):
    return {f["name"] for f in dataset["fields"]} | {d["name"] for d in dataset.get("derived", [])}


def check_xray(x):
    errors, warnings = [], []
    sources = {s["id"] for s in x["sources"]}
    ids = [d["id"] for d in x["datasets"]]
    errors += [f"datasets: {i} is there twice" for i in set(ids) if ids.count(i) > 1]
    for d in x["datasets"]:
        me, names = f"dataset {d['id']}", names_of(d)
        roles = {f["name"]: f["role"] for f in d["fields"]}
        if len(roles) < len(d["fields"]):
            errors.append(f"{me}: two fields have the same name")
        if d["source"] not in sources:
            errors.append(f"{me}: no source {d['source']}")
        for k in d["key"]:
            if k not in names and k not in ("@source", "@time"):
                errors.append(f"{me}: the key {k} is not a field")
            elif roles.get(k) in ("personal", "measure"):
                errors.append(f"{me}: the key {k} is {roles[k]}; a key may not be")
        for s in d["controlTotals"]["sums"]:
            if roles.get(s, "measure" if s in names else None) != "measure":
                errors.append(f"{me}: the control sum {s} is not a measure")
        for v in d.get("derived", []):
            for f in v["from"]:
                if f not in names:
                    errors.append(f"{me}: {v['name']} is worked out from {f}, which is not a field")
                elif roles.get(f) == "personal":
                    errors.append(f"{me}: {v['name']} would show the personal field {f}")
        if d["dedupe"] and not d["key"]:
            warnings.append(
                f"{me}: rows come again but there is no key: a changed row counts twice"
            )
        if not d["controlTotals"]["sums"] and "measure" in roles.values():
            warnings.append(f"{me}: no control sum, only a row count")
        unsure = [f["name"] for f in d["fields"] if not f.get("confirmed")]
        if unsure:
            warnings.append(f"{me}: meaning not confirmed by the client: {', '.join(unsure)}")
    done = {i["item"] for i in x["infrastructure"]}
    errors += [
        f"infrastructure: {i} is missing (write it as unknown if nobody knows)"
        for i in INFRASTRUCTURE
        if i not in done
    ]
    errors += [
        f"infrastructure: {i['item']} needs an action"
        for i in x["infrastructure"]
        if i["status"] == "action" and not i.get("action")
    ]
    unknown = [i["item"] for i in x["infrastructure"] if i["status"] == "unknown"]
    if unknown:
        warnings.append(f"infrastructure: unknown: {', '.join(unknown)}")
    table = os.path.join(HERE, "..", "..", "skills", "xray-" + x["sector"], "fit.json")
    if not x.get("fit"):
        errors.append("fit: run check.py fit first")
    elif x["fit"] != fit(x, load(table)):
        errors.append("fit: the datasets changed since: run check.py fit again")
    return errors, warnings


def check_pains(p, x):
    errors, warnings = [], []
    if (p["client"], p["sector"]) != (x["client"], x["sector"]):
        errors.append("client or sector is not the X-Ray's")
    datasets = {d["id"]: d for d in x["datasets"]}
    ids = [q["id"] for q in p["pains"]]
    errors += [f"pains: {i} is there twice" for i in set(ids) if ids.count(i) > 1]
    for q in p["pains"]:
        me = f"pain {q['id']}"
        if q["verdict"] != "solved" and not q.get("missing"):
            errors.append(f"{me}: say what is missing")
        if q["verdict"] == "solved" and q.get("missing"):
            errors.append(f"{me}: solved, but something is missing")
        if q["verdict"] != "not" and not q["answers"]:
            errors.append(f"{me}: {q['verdict']}, but nothing answers it")
        if "perYear" in q["cost"] and not (
            q["cost"].get("from") and q["cost"].get("how") and q["cost"].get("currency")
        ):
            errors.append(f"{me}: a yearly amount needs currency, from and how")
        for a in q["answers"]:
            if a["kind"] == "houses":
                if x["sector"] != "real-estate":
                    errors.append(f"{me}: My houses is only in real estate")
                continue
            d = datasets.get(a["dataset"])
            if d is None:
                errors.append(f"{me}: {a['what']}: no dataset {a['dataset']}")
                continue
            if d["role"] == "none":
                warnings.append(
                    f"{me}: {a['what']}: {d['id']} has no dashboard in this sector. Promise it only after trying it on a portal"
                )
            roles = {f["name"]: f["role"] for f in d["fields"]}
            for f in a["fields"]:
                if f not in names_of(d) and f not in ("@source", "@time"):
                    errors.append(f"{me}: {a['what']}: {d['id']} has no field {f}")
                elif roles.get(f) == "personal":
                    errors.append(
                        f"{me}: {a['what']}: {f} is personal and cannot be charted, counted or used in a rule"
                    )
            if a["kind"] in ("condition", "duration", "sequence", "chart") and not a["fields"]:
                errors.append(f"{me}: {a['what']}: name the fields it uses")
            if a["kind"] in ("condition", "duration", "sequence") and d["time"] is None:
                errors.append(f"{me}: {a['what']}: a rule needs a time, and {d['id']} has none")
            if a["kind"] == "condition" and not a.get("limits"):
                warnings.append(f"{me}: {a['what']}: no limits yet: ask the client")
    return errors, warnings


def check_setup(s, p, x):
    errors, warnings = [], []
    if (s["client"], s["sector"]) != (x["client"], x["sector"]):
        errors.append("client or sector is not the X-Ray's")
    datasets = {d["id"]: d for d in x["datasets"]}
    workflows = {w["id"] for w in s["workflows"]}
    for w in s["workflows"]:
        if w["dataset"] not in datasets:
            errors.append(f"workflow {w['id']}: no dataset {w['dataset']}")
    pains = {q["id"]: q for q in p["pains"]}
    errors += [f"pains: no pain {q['id']}" for q in s["pains"] if q["id"] not in pains]
    for t in s["totals"]:
        if t["workflow"] not in workflows:
            errors.append(f"totals: no workflow {t['workflow']}")
    stops = [
        f"totals: {t['dataset']} {t['what']}: expected {t['expected']}, found {t['found']}, not explained"
        for t in s["totals"]
        if not t["match"] and not t.get("explanation")
    ]
    used = {w["dataset"] for w in s["workflows"]}
    compared = {t["dataset"] for t in s["totals"]}
    stops += [f"totals: {d} was never compared" for d in sorted(used - compared)]
    shown = {q["id"] for q in s["pains"] if q["ok"]}
    stops += [
        f"pains: {i} was promised but not shown and confirmed"
        for i, q in pains.items()
        if q["verdict"] != "not" and i not in shown
    ]
    stops += [
        f"workflow {w['id']}: not tested or not saved"
        for w in s["workflows"]
        if not w["test"]["ok"] or w["revision"] is None
    ]
    stops += [
        f"installation: {c['check']} failed" for c in s["installation"]["checks"] if not c["ok"]
    ]
    if s["accepted"]:
        errors += [f"accepted, but {t}" for t in stops]
    else:
        warnings += [f"before acceptance: {t}" for t in stops]
    return errors, warnings


def leaks(node, at=""):
    """E-mail addresses, IBANs and card numbers. Names cannot be found this way: read the files too."""
    if isinstance(node, dict):
        return [e for k, v in node.items() for e in leaks(k, f"{at}/{k}") + leaks(v, f"{at}/{k}")]
    if isinstance(node, list):
        return [e for i, v in enumerate(node) for e in leaks(v, f"{at}/{i}")]
    if not isinstance(node, str) or re.fullmatch(r"-?\d+\.\d+", node):
        return []
    if EMAIL.search(node) or IBAN.search(node) or has_card(node):
        return ["an e-mail address, IBAN or card number at " + re.sub(EMAIL, "<email>", at)]
    return []


def check_folder(folder):
    errors, warnings, files = [], [], {}
    for name in ("xray", "pains", "setup"):
        path = os.path.join(folder, name + ".json")
        if not os.path.exists(path):
            continue
        try:
            files[name] = load(path)
        except ValueError as e:
            errors.append(f"{name}.json: not JSON: {e}")
            continue
        found = validate(
            files[name], load(os.path.join(HERE, "..", "schemas", name + ".schema.json"))
        )
        errors += [f"{name}.json {e}" for e in found]
        errors += [f"{name}.json has {e}" for e in leaks(files[name])]
        if found:
            del files[name]
    x, p, s = (files.get(n) for n in ("xray", "pains", "setup"))
    for name, needs, run in (
        ("xray", [x], check_xray),
        ("pains", [p, x], check_pains),
        ("setup", [s, p, x], check_setup),
    ):
        if all(needs):
            e, w = run(*needs)
            errors += [f"{name}.json {t}" for t in e]
            warnings += [f"{name}.json {t}" for t in w]
        elif needs[0]:
            errors.append(f"{name}.json: the stage before it is missing or has errors")
    return errors, warnings, files


# --- Fit -------------------------------------------------------------------------------------------------------------


def fit(x, table):
    """For each figure: the dataset of its role that has the most of the fields it needs."""
    out = []
    for f in table["figures"]:
        best = None
        for d in x["datasets"]:
            if d["role"] not in f["roles"]:
                continue
            personal = {g["name"] for g in d["fields"] if g["role"] == "personal"}
            have = (names_of(d) - personal) | ({"@time"} if d["time"] else set())
            for wanted in f["anyOf"]:
                got = [w for w in wanted if w in have]
                rank = (len(got) == len(wanted), len(got) / len(wanted))
                if best is None or rank > best[0]:
                    best = (rank, d["id"], got, [w for w in wanted if w not in have])
        if best is None:
            row = {
                "figure": f["figure"],
                "answer": "no",
                "dataset": None,
                "fields": [],
                "missing": f["anyOf"][0],
                "note": "No data of the kind it needs: " + " or ".join(f["roles"]),
            }
        else:
            (full, _), dataset, got, missing = best
            row = {
                "figure": f["figure"],
                "answer": "yes" if full else "partly" if got else "no",
                "dataset": dataset,
                "fields": got,
                "missing": missing,
            }
            if f.get("note"):
                row["note"] = f["note"]
        out.append(row)
    return out


# --- Main ------------------------------------------------------------------------------------------------------------


def show(errors, warnings):
    for w in warnings:
        print("warning: " + w)
    for e in errors:
        print("error: " + e)


def main(argv):
    if len(argv) == 2 and argv[0] == "folder":
        errors, warnings, files = check_folder(argv[1])
        show(errors, warnings)
        if not files and not errors:
            errors = ["nothing to check"]
        print("ok" if not errors else "not ok")
        return 1 if errors else 0
    if len(argv) == 3 and argv[0] == "fit":
        x, table = load(argv[1]), load(argv[2])
        if x["sector"] != table["sector"]:
            sys.exit(f"xray.json is {x['sector']}, fit.json is {table['sector']}")
        unknown = [
            f"dataset {d['id']}: {d['role']} is not a role of {table['sector']} ({', '.join(table['roles'])}, none)"
            for d in x["datasets"]
            if d["role"] not in table["roles"] and d["role"] != "none"
        ]
        if unknown:
            sys.exit("\n".join(unknown))
        x["fit"] = fit(x, table)
        with open(argv[1], "w", encoding="utf-8") as f:
            json.dump(x, f, ensure_ascii=False, indent=2)
        for r in x["fit"]:
            print(
                f"{r['answer']:7}{r['figure']}"
                + (f"  (missing: {', '.join(r['missing'])})" if r["missing"] else "")
            )
        return 0
    if len(argv) == 3 and argv[0] == "ready" and argv[1] in ("pains", "setup"):
        errors, warnings, files = check_folder(argv[2])
        need = ["xray"] if argv[1] == "pains" else ["xray", "pains"]
        errors += [f"{n}.json is missing or has errors" for n in need if n not in files]
        if argv[1] == "setup" and "pains" in files and not files["pains"]["report"]["approved"]:
            errors.append("the client has not approved the report (pains.json report.approved)")
        show(errors, warnings)
        print("ready" if not errors else "not ready")
        return 1 if errors else 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
