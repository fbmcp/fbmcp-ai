#!/usr/bin/env python3
"""Profiles a client's exports and logs, read-only, without showing anyone's data.

    python3 profile_data.py <files or folders...> --out profile.json [--samples samples/]
        [--time COLUMN] [--key COL[,COL]] [--sum COL[,COL]] [--personal COL[,COL]] [--one-dataset NAME]
        [--date-order dmy|mdy] [--encoding NAME] [--delimiter CHAR] [--header yes|no] [--record-path /A/B] [--only TEXT]

The profile holds headers, counts, ranges and sums. A column's values are listed only when they are few, each is seen at
least 5 times, and the column does not look personal. Samples are made-up rows: every column is shuffled on its own, and
names, ids and texts are replaced. Standard library only; nothing is written next to the client's files or sent anywhere.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import random
import re
import secrets
import sys
import tempfile
import unicodedata
from collections import Counter
from datetime import date, datetime, timedelta, timezone
from decimal import Decimal

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import readers  # noqa: E402

CHUNK = 20000
MIN_SEEN = 5  # A value or a log line is shown only when it is seen this often.
MAX_VALUES = 40  # A column with more different values lists none.
DISTINCT_CAP = 2_000_000
EMPTY = {"", "null", "none", "n/a", "#n/a", "nan", "-"}

# --- Numbers: the same rule as the suite --------------------------------------------------------------------------------

_CUR = r"(?:\$|€|£|¥|EUR|USD|GBP|CHF|JPY)"
_SHAPE = r"\s*[-+]?\s?(?:%s\s?)?[-+]?(?P<n>%s)(?:[eE][-+]?\d+)?\s?(?:%s|%%)?\s*"
NUMBER = {
    ".": re.compile(_SHAPE % (_CUR, r"(?:0|[1-9]\d*|[1-9]\d{0,2}(?:,\d{3})+)(?:\.\d+)?", _CUR)),
    ",": re.compile(
        _SHAPE
        % (
            _CUR,
            r"(?:0|[1-9]\d*|[1-9]\d{0,2}(?:(?:\.\d{3})+|(?:[ \u00a0\u202f]\d{3})+))(?:,\d+)?",
            _CUR,
        )
    ),
}
ODD_NUMBER = re.compile(r"\s*(?:\(\s*[\d.,]+\s*\)|[\d.,]+-)\s*")
CODE = re.compile(r"0\d+")


def number(text, mark):
    m = NUMBER[mark].fullmatch(text)
    if not m:
        return None
    digits = re.sub(r"[\s\u00a0\u202f]", "", m.group("n"))
    digits = digits.replace(",", "") if mark == "." else digits.replace(".", "").replace(",", ".")
    exponent = re.search(r"\d([eE][-+]?\d+)", text)
    value = Decimal(digits + (exponent.group(1) if exponent else ""))
    return -value if "-" in text[: m.start("n")] else value


# --- Dates -----------------------------------------------------------------------------------------------------------

TIME = r"(?:[T ,]+(?P<h>\d{1,2}):(?P<mi>\d{2})(?::(?P<s>\d{2})(?:[.,]\d+)?)?\s*(?P<ap>[AaPp]\.?[Mm]\.?)?\s*(?:Z|UTC|GMT|[+-]\d{2}:?\d{2})?)?"
YMD = re.compile(r"(?P<y>\d{4})(?P<sep>[-/.])(?P<m>\d{1,2})(?P=sep)(?P<d>\d{1,2})" + TIME)
XY = re.compile(r"(?P<a>\d{1,2})(?P<sep>[-/.])(?P<b>\d{1,2})(?P=sep)(?P<y>\d{4}|\d{2})" + TIME)
MONTH = re.compile(r"(?P<y>\d{4})-(?P<m>\d{2})")
MONTHS = {m: i + 1 for i, m in enumerate("jan feb mar apr may jun jul aug sep oct nov dec".split())}
NAMED = re.compile(r"(?P<d>\d{1,2})[- ](?P<m>[A-Za-z]{3})[a-z]*[- ,]+(?P<y>\d{4})" + TIME)


def moment(text):
    """(format, year, first number, second number, seconds in the day), or None. Which number is the day is settled later."""
    text = text.strip()
    if len(text) < 6 or not (text[0].isdigit()):
        return None
    for name, rx in (("ymd", YMD), ("xy", XY), ("named", NAMED), ("month", MONTH)):
        m = rx.fullmatch(text)
        if not m:
            continue
        g = m.groupdict()
        sec = 0
        if g.get("h"):
            hour = int(g["h"])
            if g.get("ap"):
                hour = hour % 12 + (12 if g["ap"][0] in "pP" else 0)
            sec = hour * 3600 + int(g["mi"]) * 60 + int(g["s"] or 0)
        year = int(g["y"]) + ((2000 if int(g["y"]) < 70 else 1900) if len(g["y"]) == 2 else 0)
        if name == "xy":
            a, b = int(g["a"]), int(g["b"])
            return (
                (f"x{g['sep']}y", year, a, b, sec)
                if 1 <= a <= 31 and 1 <= b <= 31 and (a <= 12 or b <= 12)
                else None
            )
        month = MONTHS.get(g["m"].lower()) if name == "named" else int(g["m"])
        day = int(g["d"]) if g.get("d") else 1
        if not month or not 1 <= month <= 12 or not 1 <= day <= 31:
            return None
        return (name, year, month, day, sec)
    if text.isdigit():
        if (
            len(text) == 8
            and "1900" <= text[:4] <= "2100"
            and "01" <= text[4:6] <= "12"
            and "01" <= text[6:] <= "31"
        ):
            return ("yyyymmdd", int(text[:4]), int(text[4:6]), int(text[6:]), 0)
        if len(text) in (10, 13):
            when = datetime(1970, 1, 1) + timedelta(
                seconds=int(text) / (1 if len(text) == 10 else 1000)
            )
            if 2000 <= when.year <= 2040:
                return (
                    "epoch" if len(text) == 10 else "epoch_ms",
                    when.year,
                    when.month,
                    when.day,
                    when.hour * 3600 + when.minute * 60 + when.second,
                )
    return None


def day_of(m, order):
    fmt, y, a, b, _ = m
    if fmt.startswith("x"):
        a, b = (b, a) if order != "mdy" else (a, b)
    try:
        return date(y, a, b)
    except ValueError:
        return None


# --- Personal data ---------------------------------------------------------------------------------------------------

PERSON_WORDS = set(
    """surname lastname firstname forename fullname nickname email mail phone telephone mobile tel fax passport iban
ssn nif dni afm amka vat birth birthday birthdate birthplace dob street address addr paon saon signature username login
password pin cvv pan cardholder receptionist cashier waiter housekeeper salesperson salesman author teacher doctor nurse
broker landlord religion ethnicity diagnosis medication allergy allergies
nome apelido telefone telemovel morada nascimento contribuinte nombre apellido apellidos telefono direccion nacimiento
nom prenom adresse naissance vorname nachname geburtsdatum strasse telefon
ονομα επωνυμο ονοματεπωνυμο τηλεφωνο κινητο διευθυνση αφμ αμκα γεννηση γεννησης ημερομηνιαγεννησης""".split()
)
PEOPLE = set(
    """first last full given family middle maiden guest customer client student pupil guardian parent mother father teacher owner tenant
buyer seller user contact employee staff person holder patient visitor booker traveller""".split()
)
EMAIL = re.compile(r"[\w.+-]+@[\w-]+(?:\.[\w-]+)+")
PHONE = re.compile(r"(?:\+|00)\d[\d ()./-]{7,18}\d|\(?\d{2,4}\)?[ -]\d{3,4}[ -]\d{3,4}")
IBAN = re.compile(r"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){3,7}(?: ?[A-Z0-9]{1,3})?\b")
CARD = re.compile(r"\b(?:\d[ -]?){13,19}\b")


def words(name):
    name = re.sub(r"(?<=[a-zα-ω0-9])(?=[A-ZΑ-Ω])", " ", name)
    name = "".join(
        c for c in unicodedata.normalize("NFD", name.lower()) if not unicodedata.combining(c)
    ).replace("ς", "σ")
    return [w for w in re.split(r"[^a-zα-ω0-9]+", name) if w]


PERSON_WORDS = {"".join(words(w)) for w in PERSON_WORDS}


def personal_name(name):
    w = words(name)
    if any(x in PERSON_WORDS for x in w):
        return "its name"
    if ("name" in w or "names" in w) and (len(w) == 1 or PEOPLE & set(w)):
        return "its name"
    if w and w[-1] == "by" and len(w) > 1:
        return "its name (who did it)"
    return None


def luhn(text):
    d = [int(c) for c in text if c.isdigit()]
    if not 13 <= len(d) <= 19 or len(set(d)) < 2:
        return False
    return (
        sum(x if i % 2 == 0 else (x * 2 - 9 if x > 4 else x * 2) for i, x in enumerate(reversed(d)))
        % 10
        == 0
    )


def has_card(text):
    return any(luhn(m.group()) for m in CARD.finditer(text))


# --- One column ------------------------------------------------------------------------------------------------------


class Column:
    def __init__(self, name):
        self.name = name
        self.filled = self.empty = 0
        self.number = {".": 0, ",": 0}
        self.sum = {".": Decimal(0), ",": Decimal(0)}
        self.low, self.high = {}, {}
        self.only = {".": 0, ",": 0}
        self.codes = self.odd = self.long = self.dates = 0
        self.formats, self.days = Counter(), Counter()
        self.day_first = self.month_first = 0
        self.distinct, self.capped = set(), False
        self.values = Counter()
        self.many = False
        self.hits = Counter()
        self.widest = 0

    def add(self, counts):
        for v, n in counts.items():
            text = v.strip()
            if text.lower() in EMPTY:
                self.empty += n
                continue
            self.filled += n
            self.widest = max(self.widest, len(text))
            if not self.capped:
                self.distinct.add(hash(text))
                self.capped = len(self.distinct) >= DISTINCT_CAP
            if not self.many:
                self.values[text] += n
                self.many = len(self.values) > MAX_VALUES * 5
            self.read(text, n)

    def read(self, text, n):
        got = {m: number(text, m) for m in NUMBER} if len(text) < 40 else {".": None, ",": None}
        for m, value in got.items():
            if value is not None:
                self.number[m] += n
                self.sum[m] += value * n
                self.low[m] = min(self.low.get(m, value), value)
                self.high[m] = max(self.high.get(m, value), value)
        if (got["."] is None) != (got[","] is None):
            self.only["." if got["."] is not None else ","] += n
        if got["."] is None and got[","] is None:
            if CODE.fullmatch(text):
                self.codes += n
            elif ODD_NUMBER.fullmatch(text):
                self.odd += n
        when = moment(text)
        if when:
            self.dates += n
            self.formats[when[0]] += n
            if len(self.days) < 200_000:
                self.days[when[:4]] += n
            if when[0].startswith("x"):
                self.day_first += n * (when[2] > 12)
                self.month_first += n * (when[3] > 12)
        elif got["."] is None and got[","] is None:
            if len(text.split()) >= 4:
                self.long += n
            if "@" in text and EMAIL.search(text):
                self.hits["email"] += n
            elif PHONE.fullmatch(text):
                self.hits["phone"] += n
            elif IBAN.search(text):
                self.hits["iban"] += n
        if len(text) >= 13 and has_card(text) and not (when and when[0] == "epoch_ms"):
            self.hits["card"] += n

    def mark(self):
        return "," if self.only[","] > self.only["."] else "."

    def kind(self):
        if not self.filled:
            return "empty"
        epoch = self.formats["epoch"]
        if self.dates >= self.filled * 0.95 and not (
            epoch and not {"time", "date", "ts", "timestamp", "at", "epoch"} & set(words(self.name))
        ):
            return "date"
        if self.codes and self.codes + max(self.number.values()) >= self.filled * 0.95:
            return "code"
        if max(self.number.values()) + self.odd >= self.filled * 0.5:
            return "number"
        if self.dates >= self.filled * 0.5:
            return "date"
        if self.long >= self.filled * 0.3 and (self.many or len(self.values) > MAX_VALUES):
            return "free text"
        return "text"

    def order(self):
        if self.day_first and self.month_first:
            return "mixed"
        if self.day_first or self.month_first:
            return "dmy" if self.day_first else "mdy"
        return "unknown" if any(f.startswith("x") for f in self.formats) else None

    def personal(self, forced):
        if self.name in forced:
            return "named with --personal"
        by_name = personal_name(self.name)
        if by_name:
            return by_name
        if self.hits["email"] or self.hits["iban"]:
            return "its values (e-mail or IBAN)"
        if self.hits["card"] >= max(1, self.filled * 0.2):
            return "its values (card numbers)"
        if self.hits["phone"] >= max(1, self.filled * 0.2):
            return "its values (phone numbers)"
        if self.kind() == "free text":
            return "free text, which may name people"
        return None


# --- One dataset: the same export over all its files -----------------------------------------------------------------

TIME_WORDS = [
    "timestamp",
    "ts",
    "datetime",
    "time",
    "date",
    "day",
    "arrival",
    "month",
    "period",
    "created",
]


class Dataset:
    def __init__(self, name, args):
        self.name, self.args = name, args
        self.columns, self.order = {}, []
        self.files, self.formats, self.drift = [], [], []
        self.rows = self.ragged = 0
        self.first = []
        self.time = args.time
        self.last_time, self.back, self.untimed = None, 0, 0
        self.seen, self.repeats, self.repeats_other = {}, 0, 0
        self.kept = {}
        self.no_key = 0
        self.kept_sums = {}

    def add(self, table):
        file_index = len(self.files)
        if self.order and (set(table.columns) != set(self.order)):
            self.drift.append(
                {
                    "file": table.name,
                    "added": [c for c in table.columns if c not in self.columns],
                    "missing": [c for c in self.order if c not in table.columns],
                }
            )
        for c in table.columns:
            if c not in self.columns:
                self.columns[c] = Column(c)
                self.columns[c].empty = self.rows
                self.order.append(c)
        width = len(table.columns)
        at = {c: i for i, c in enumerate(table.columns)}
        key = (
            [at[k] for k in self.args.key if k in at] if all(k in at for k in self.args.key) else []
        )
        sums = [c for c in self.args.sum if c in at]
        before = self.rows
        self.last_time = None
        chunk = []
        for r in table.rows():
            if len(r) != width:
                self.ragged += 1
                r = (r + [""] * width)[:width]
            chunk.append(r)
            if len(chunk) == CHUNK:
                self.take(chunk, table.columns, at, key, sums, file_index)
                chunk = []
        if chunk:
            self.take(chunk, table.columns, at, key, sums, file_index)
        for c in self.order:
            if c not in at:
                self.columns[c].empty += self.rows - before
        self.files.append({"name": table.name, "rows": self.rows - before})
        self.formats.append({"kind": table.kind, **table.fmt})

    def take(self, chunk, columns, at, key, sums, file_index):
        if self.time is None and not self.rows:
            self.time = self.guess_time(chunk, columns)
        for i, c in enumerate(columns):
            self.columns[c].add(Counter(r[i] for r in chunk))
        if len(self.first) < 200:
            self.first += [dict(zip(columns, r)) for r in chunk[: 200 - len(self.first)]]
        t = at.get(self.time)
        cache = {}
        # Rows are compared by column name: a new or moved column must not make every old row look new.
        base = self.base = getattr(self, "base", None) or list(columns)
        plain_order = columns == base
        places = [at.get(c) for c in base]
        extra = [c for c in self.order if c not in base]
        for r in chunk:
            if t is not None:
                text = r[t]
                if text not in cache:
                    m = moment(text)
                    d = day_of(m, self.args.date_order or "dmy") if m else None
                    cache[text] = (d, m[4]) if d else None
                when = cache[text]
                if when is None:
                    self.untimed += 1
                else:
                    if self.last_time and when < self.last_time:
                        self.back += 1
                    self.last_time = when
            if plain_order:
                h = known = hash(tuple(r))
            else:
                known = hash(tuple("" if i is None else r[i] for i in places))
                more = tuple((c, r[at[c]]) for c in extra if c in at and r[at[c]])
                h = hash((known, more)) if more else known
            if h in self.seen:
                if self.seen[h] == file_index:
                    self.repeats += 1
                else:
                    self.repeats_other += 1
                same_read = self.seen[h] == file_index
                self.seen[h] = file_index
                if not key or same_read:
                    continue
            else:
                self.seen[h] = file_index
            values = tuple(r[at[c]] for c in sums)
            if not key:
                for c, v in zip(sums, values):
                    self.keep_sum(c, v, 1)
                continue
            k = tuple(r[i].strip() for i in key)
            if any(x.lower() in EMPTY for x in k):
                self.no_key += 1
            old = self.kept.get(k)
            if old is None:
                self.kept[k] = [file_index, [values], False, {known}, None]
            elif old[0] != file_index:
                self.kept[k] = [
                    file_index,
                    [values],
                    old[2] or known not in old[3],
                    {known},
                    old[3],
                ]
            else:
                old[1].append(values)
                old[2] = old[2] or (old[4] is not None and known not in old[4])
                old[3].add(known)
        self.rows += len(chunk)

    def keep_sum(self, column, text, n):
        both = self.kept_sums.setdefault(column, {".": Decimal(0), ",": Decimal(0)})
        for m in NUMBER:
            value = number(text, m)
            if value is not None:
                both[m] += value * n

    def guess_time(self, chunk, columns):
        good = []
        for i, c in enumerate(columns):
            texts = [r[i] for r in chunk[:1000] if r[i].strip().lower() not in EMPTY]
            if not texts or personal_name(c):
                continue
            found = [moment(t) for t in texts]
            share = sum(1 for f in found if f and f[0] != "epoch") / len(texts)
            named = [n for n, w in enumerate(TIME_WORDS) if w in words(c)]
            if share >= 0.9 or (named and sum(1 for f in found if f) / len(texts) >= 0.9):
                good.append((named[0] if named else 99, i, c))
        return min(good)[2] if good else None

    # --- The result ---

    def result(self, tokens):
        columns = [self.columns[c] for c in self.order]
        issues = []

        def issue(code, text, column=None, count=None):
            issues.append(
                {
                    k: v
                    for k, v in (
                        ("code", code),
                        ("column", column),
                        ("count", count),
                        ("text", text),
                    )
                    if v is not None
                }
            )

        numeric = [c for c in columns if c.kind() == "number"]
        comma, point = sum(c.only[","] for c in numeric), sum(c.only["."] for c in numeric)
        decimal = "," if comma > point else "."
        if comma and point:
            issue(
                "mixed_decimals",
                f"{point} numbers can only be read with a point and {comma} only with a comma. A workflow has one setting",
                count=min(comma, point),
            )
        described, sums = [], {}
        for c in columns:
            d = self.describe(c, decimal, issue)
            described.append(d)
            if "sum" in d:
                sums[c.name] = d["sum"]
        fmt = dict(self.formats[0])
        for f in self.formats[1:]:
            for k in ("kind", "encoding", "delimiter", "skipRows", "header", "recordPath"):
                if f.get(k) != fmt.get(k):
                    issue(
                        "format_changes",
                        f"{k} is not the same in every file: {fmt.get(k)} and {f.get(k)}",
                    )
        if not fmt.get("encodingSure", True):
            issue(
                "encoding_guess",
                "Not UTF-8. windows-1252 is a guess: ask, and run again with --encoding",
            )
        if fmt.get("skipRows"):
            issue(
                "title_rows",
                "Title rows above the header: the workflow skips them (extract.skipRows)",
                count=fmt["skipRows"],
            )
        if not fmt.get("header", True):
            issue(
                "no_header",
                "There is no header row: columns are named by position (c0, c1, ...). Ask what each one is",
            )
        if fmt.get("hidden"):
            issue("hidden_sheet", "The sheet is hidden in the workbook")
        for d in self.drift:
            issue(
                "columns_changed",
                f"{d['file']}: added {d['added'] or 'none'}, missing {d['missing'] or 'none'}",
            )
        if self.ragged:
            issue("ragged_rows", "Rows with more or fewer cells than the header", count=self.ragged)
        if self.repeats:
            issue("repeated_rows", "The same row more than once in one file", count=self.repeats)
        if self.repeats_other:
            issue(
                "rows_read_again",
                "The same row in an earlier file too: the workflow needs dedupe",
                count=self.repeats_other,
            )
        out = {
            "id": slug(self.name),
            "name": self.name,
            "files": self.files,
            "format": {**fmt, "decimal": decimal},
            "rows": self.rows,
            "columns": described,
            "time": self.time_result(issue),
            "issues": issues,
        }
        unique = [
            c.name
            for c in columns
            if not c.empty
            and not c.capped
            and len(c.distinct) == self.rows
            and c.kind() != "number"
        ]
        out["key"] = {"uniqueColumns": unique}
        stored = {"rows": len(self.seen), "how": "each different row once"}
        if self.args.key:
            missing = [k for k in self.args.key if k not in self.columns]
            if missing:
                issue("key_missing", f"No column {', '.join(missing)}")
            else:
                changed = sum(1 for k in self.kept.values() if k[2])
                several = sum(1 for k in self.kept.values() if len(k[1]) > 1)
                out["key"].update(
                    columns=self.args.key,
                    keys=len(self.kept),
                    changedLater=changed,
                    severalRowsInOneFile=several,
                )
                if self.no_key:
                    issue("empty_key", "Rows without a value in the key", count=self.no_key)
                if several:
                    issue(
                        "key_not_unique",
                        "Keys with several different rows in one file. All of them are kept as one version: right for order lines, wrong for a real duplicate",
                        count=several,
                    )
                stored = {
                    "rows": sum(len(k[1]) for k in self.kept.values()),
                    "how": "the newest version of each key, when each file is one run, in the order listed",
                }
                for _, versions, *_ in self.kept.values():
                    for values in versions:
                        for c, v in zip(self.args.sum, values):
                            self.keep_sum(c, v, 1)
        if self.args.sum:
            stored["sums"] = {
                c: plain(self.kept_sums.get(c, {}).get(decimal, Decimal(0)))
                for c in self.args.sum
                if c in self.columns
            }
        out["controlTotals"] = {"read": {"rows": self.rows, "sums": sums}, "stored": stored}
        if self.args.samples:
            out["sample"] = self.sample(columns, tokens, decimal)
        return out

    def describe(self, c, decimal, issue):
        kind, why = c.kind(), c.personal(self.args.personal)
        distinct = len(c.distinct)
        d = {
            "name": c.name,
            "type": kind,
            "filled": c.filled,
            "empty": c.empty,
            "distinct": distinct,
        }
        if c.capped:
            d["distinctAtLeast"] = True
        if why:
            d["personal"] = why
        if kind == "empty":
            issue("empty_column", "The column has no values", c.name)
        if kind == "number":
            bad = c.filled - c.number[decimal]
            if bad:
                issue(
                    "not_numbers",
                    "Values the suite does not read as numbers with this decimal mark",
                    c.name,
                    bad,
                )
            if c.odd:
                issue(
                    "odd_numbers",
                    "Negatives written as (100) or 100-, which the suite reads as text",
                    c.name,
                    c.odd,
                )
            if not why and c.number[decimal]:
                d.update(
                    min=plain(c.low[decimal]), max=plain(c.high[decimal]), sum=plain(c.sum[decimal])
                )
        if kind == "code":
            d["note"] = "Has leading zeros: a code, not a number"
        if kind == "date":
            order = self.args.date_order or c.order()
            d["formats"] = dict(c.formats)
            if order:
                d["dateOrder"] = order
            if len(c.formats) > 1:
                issue(
                    "mixed_dates",
                    "Dates written in more than one way",
                    c.name,
                    c.filled - c.formats.most_common(1)[0][1],
                )
            if order == "mixed":
                issue(
                    "mixed_date_order",
                    "Some dates are day first and some month first",
                    c.name,
                    min(c.day_first, c.month_first),
                )
            elif order == "unknown":
                issue(
                    "date_order_unknown",
                    "Day or month first cannot be seen from the values: ask",
                    c.name,
                )
            if c.filled > c.dates:
                issue("not_dates", "Values that are not dates", c.name, c.filled - c.dates)
            days = [x for x in (day_of((*k, 0), order) for k in c.days) if x]
            if days and not why:
                d.update(first=min(days).isoformat(), last=max(days).isoformat())
        if kind in ("text", "code") and not why and not c.many and len(c.values) <= MAX_VALUES:
            shown = {v: n for v, n in c.values.most_common() if n >= MIN_SEEN and not private(v)}
            if shown:
                d["values"] = shown
            if len(shown) < len(c.values):
                d["valuesHidden"] = len(c.values) - len(shown)
            spelled = {}
            for v in shown:
                spelled.setdefault("".join(words(v)), []).append(v)
            for same in spelled.values():
                if len(same) > 1 and same[0]:
                    issue(
                        "spelled_differently",
                        "Probably the same value: " + " / ".join(same),
                        c.name,
                    )
        return d

    def time_result(self, issue):
        c = self.columns.get(self.time)
        if not c or not c.filled:
            if self.args.time:
                issue("time_missing", f"No column {self.args.time}")
            return None
        order = self.args.date_order or c.order()
        days = Counter()
        for k, n in c.days.items():
            d = day_of((*k, 0), order)
            if d:
                days[d] += n
        if not days:
            return None
        first, last = min(days), max(days)
        monthly = set(c.formats) == {"month"}
        if monthly:
            have = {(d.year, d.month) for d in days}
            every = {
                (first.year + m // 12, m % 12 + 1)
                for m in range(first.month - 1, (last.year - first.year) * 12 + last.month)
            }
            gaps = [f"{y}-{m:02}" for y, m in sorted(every - have)]
        else:
            gaps = [
                (first + timedelta(i)).isoformat()
                for i in range((last - first).days + 1)
                if first + timedelta(i) not in days
            ]
        out = {
            "column": self.time,
            "first": first.isoformat(),
            "last": last.isoformat(),
            "bucket": "month" if monthly else "day",
            "withData": len(days),
            "missing": len(gaps),
            "missingFirst": gaps[:20],
            "rowsPerBucket": round(sum(days.values()) / len(days), 1),
            "busiest": max(days.values()),
            "sorted": self.back == 0,
        }
        if self.back:
            issue(
                "not_sorted",
                "Rows that are earlier than the row before. Sort by time, or segments get tiny and rules can go wrong",
                self.time,
                self.back,
            )
        if self.untimed:
            issue("no_time", "Rows without a time the suite can read", self.time, self.untimed)
        if gaps:
            issue(
                "missing_periods",
                f"Nothing for {len(gaps)} {'month(s)' if monthly else 'day(s)'} between the first and the last",
                self.time,
                len(gaps),
            )
        return out

    def sample(self, columns, tokens, decimal):
        """Made-up rows in the client's format: every column shuffled on its own, so no real row is left."""
        picked = self.first
        made = {}
        for c in columns:
            texts = [r.get(c.name, "") for r in picked]
            kind = c.kind()
            shown = (
                kind == "number"
                or kind == "date"
                or (not c.many and kind == "text" and len(c.values) <= MAX_VALUES)
            )
            if c.personal(self.args.personal):
                texts = ["" if not t.strip() else tokens.of("person", t) for t in texts]
            elif kind == "number":
                texts = [t if NUMBER[decimal].fullmatch(t) or not t.strip() else "" for t in texts]
            elif kind == "date":
                texts = [t if moment(t) else "" for t in texts]
            else:
                texts = [
                    t
                    if not t.strip()
                    or (shown and c.values[t.strip()] >= MIN_SEEN and not private(t))
                    else tokens.of(slug(c.name)[:12], t)
                    for t in texts
                ]
            if c.name != self.time:
                random.SystemRandom().shuffle(texts)
            made[c.name] = texts
        os.makedirs(self.args.samples, exist_ok=True)
        fmt = self.formats[0]
        names = [c.name for c in columns]
        rows = [[made[n][i] for n in names] for i in range(len(picked))]
        path = os.path.join(
            self.args.samples,
            slug(self.name)
            + (
                ".xml"
                if fmt["kind"] == "xml"
                else ".jsonl"
                if fmt["kind"] in ("json", "jsonl")
                else ".csv"
            ),
        )
        write_sample(path, fmt, names, rows)
        return os.path.basename(path)


def private(text):
    return bool(EMAIL.search(text) or PHONE.fullmatch(text) or IBAN.search(text) or has_card(text))


class Tokens:
    """The same value gives the same made-up name in every sample of one run, so samples still join."""

    def __init__(self):
        self.salt = secrets.token_bytes(16)

    def of(self, prefix, text):
        return f"{prefix}-{hashlib.sha256(self.salt + text.strip().encode()).hexdigest()[:8]}"


def write_sample(path, fmt, names, rows):
    encoding = fmt["encoding"] if fmt["kind"] == "csv" else "utf-8"
    with open(path, "w", encoding=encoding, errors="replace", newline="") as f:
        if fmt["kind"] == "xml":
            write_xml(f, fmt["recordPath"].strip("/").split("/"), names, rows)
        elif fmt["kind"] in ("json", "jsonl"):
            for r in rows:
                f.write(json.dumps(dict(zip(names, r)), ensure_ascii=False) + "\n")
        else:
            w = readers.csv.writer(f, delimiter=fmt.get("delimiter", ","))
            if fmt.get("header", True):
                w.writerow(names)
            w.writerows(rows)


def write_xml(f, path, names, rows):
    from xml.sax.saxutils import escape

    f.write(
        '<?xml version="1.0" encoding="utf-8"?>\n' + "".join(f"<{p}>" for p in path[:-1]) + "\n"
    )
    for r in rows:
        tree = {}
        for n, v in zip(names, r):
            node = tree
            *above, leaf = n.split(".")
            for p in above:
                node = node.setdefault(p, {})
                if not isinstance(node, dict):
                    break
            if isinstance(node, dict) and not isinstance(node.get(leaf), dict):
                node[leaf] = v

        def show(node):
            return "".join(
                f"<{k}>{show(v) if isinstance(v, dict) else escape(v)}</{k}>"
                for k, v in node.items()
            )

        f.write(f"<{path[-1]}>{show(tree)}</{path[-1]}>\n")
    f.write("".join(f"</{p}>" for p in reversed(path[:-1])) + "\n")


def plain(value):
    text = format(Decimal(value), "f")
    return text.rstrip("0").rstrip(".") if "." in text else text


def slug(text):
    return re.sub(r"[^\w]+", "-", text.lower()).strip("-_") or "data"


# --- Logs ------------------------------------------------------------------------------------------------------------

STAMP = re.compile(
    r"\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}(?::\d{2}(?:[.,]\d+)?)?(?:Z|[+-]\d{2}:?\d{2})?|\d{1,2}[/.]\d{1,2}[/.]\d{2,4}[ ,]+\d{1,2}:\d{2}(?::\d{2}(?:[.,]\d+)?)?"
    r"|[A-Z][a-z]{2} [ \d]\d \d{2}:\d{2}:\d{2}"
)
SYSLOG = re.compile(r"([A-Z][a-z]{2}) ([ \d]\d) (\d{2}):(\d{2}):(\d{2})")
LEVEL = re.compile(r"\b(FATAL|CRITICAL|ERROR|ERR|WARN(?:ING)?|INFO|DEBUG|TRACE)\b", re.I)
PERSON_AFTER = re.compile(
    r"(?i)\b((?:user(?:name)?|name|operator|customer|guest|student|cardholder|patient|employee|login|owner|by)\b\s*[:=]?\s*)(\"[^\"]*\"|'[^']*'|[^\s,;<>|\]]+(?: [^\W\d_a-z][^\s,;<>|\]]*){0,3})"
)


def mask_line(line):
    line = EMAIL.sub("<email>", line)
    line = IBAN.sub("<iban>", line)
    line = PERSON_AFTER.sub(lambda m: m.group(1) + "<person>", line)
    line = re.sub(r"\b\d{1,3}(?:\.\d{1,3}){3}\b", "<ip>", line)
    return re.sub(r"\d(?:[ -]?\d){5,}", lambda m: re.sub(r"\d", "9", m.group()), line)


def template(line):
    line = re.sub(r"\"[^\"]*\"|'[^']*'", "<text>", line)
    line = re.sub(r"\b[0-9a-fA-F]{8,}(?:-[0-9a-fA-F]{4,})*\b", "<id>", line)
    return re.sub(r"\d+", "#", line)[:300]


class Logs:
    def __init__(self, name, args):
        self.name, self.args = name, args
        self.files, self.formats = [], []
        self.lines = self.untimed = self.back = 0
        self.levels, self.stamps, self.templates, self.days = (
            Counter(),
            Counter(),
            Counter(),
            Counter(),
        )
        self.biggest_back = 0
        self.kept = []

    def add(self, log):
        before, last = self.lines, None
        for line in log.lines():
            if not line.strip():
                continue
            self.lines += 1
            m = STAMP.search(line[:200])
            rest = line
            if m:
                rest = line[: m.start()] + "<time>" + line[m.end() :]
                self.stamps[re.sub(r"\d", "9", m.group())] += 1
                when = self.when(m.group())
                if when:
                    self.days[when.date()] += 1
                    if last and when < last:
                        self.back += 1
                        self.biggest_back = max(
                            self.biggest_back, int((last - when).total_seconds())
                        )
                    last = when
            else:
                self.untimed += 1
            level = LEVEL.search(rest[:200])
            if level:
                self.levels[level.group().upper()] += 1
            t = template(mask_line(rest))
            if t in self.templates or len(self.templates) < 100_000:
                self.templates[t] += 1
            if self.args.samples and len(self.kept) < 20_000:
                self.kept.append(
                    (
                        t,
                        line[: m.start()] + m.group() + mask_line(line[m.end() :])
                        if m
                        else mask_line(line),
                    )
                )
        self.files.append({"name": log.name, "rows": self.lines - before})
        self.formats.append({"kind": "log", **log.fmt})

    def when(self, text):
        s = SYSLOG.fullmatch(text)
        if s:
            month = MONTHS.get(s.group(1).lower())
            return (
                datetime(2000, month, int(s.group(2)), *map(int, s.groups()[2:])) if month else None
            )
        m = moment(re.sub(r"[.,]\d+", "", text))
        d = day_of(m, self.args.date_order or "dmy") if m else None
        return datetime(d.year, d.month, d.day) + timedelta(seconds=m[4]) if d else None

    def result(self, tokens):
        issues = []

        def issue(code, text, count=None):
            issues.append(
                {"code": code, "text": text, **({"count": count} if count is not None else {})}
            )

        if self.untimed:
            issue(
                "no_time",
                "Lines without a time. They may belong to the line above (stack traces)",
                self.untimed,
            )
        if self.back:
            issue(
                "clock_steps_back",
                f"The time goes back, by up to {self.biggest_back} s. Check durations against the raw log",
                self.back,
            )
        if len(self.stamps) > 1:
            issue("mixed_dates", f"{len(self.stamps)} ways of writing the time")
        if not self.formats[0]["encodingSure"]:
            issue(
                "encoding_guess",
                "Not UTF-8. windows-1252 is a guess: ask, and run again with --encoding",
            )
        often = [(t, n) for t, n in self.templates.most_common(60) if n >= MIN_SEEN]
        out = {
            "id": slug(self.name),
            "name": self.name,
            "files": self.files,
            "format": self.formats[0],
            "rows": self.lines,
            "timeFormats": dict(self.stamps.most_common(5)),
            "levels": dict(self.levels.most_common()),
            "templates": [{"line": t, "count": n} for t, n in often],
            "templatesHidden": len(self.templates) - len(often),
            "time": {
                "first": min(self.days).isoformat(),
                "last": max(self.days).isoformat(),
                "bucket": "day",
                "withData": len(self.days),
                "sorted": self.back == 0,
            }
            if self.days and not any(s[:1].isalpha() for s in self.stamps)
            else None,
            "issues": issues,
            "controlTotals": {
                "read": {"rows": self.lines, "sums": {}},
                "stored": {"rows": self.lines, "how": "every line, before the workflow's filter"},
            },
        }
        if self.args.samples:
            os.makedirs(self.args.samples, exist_ok=True)
            path = os.path.join(self.args.samples, slug(self.name) + ".log")
            lines = [line for t, line in self.kept if self.templates[t] >= MIN_SEEN][:500]
            with open(path, "w", encoding=self.formats[0]["encoding"], errors="replace") as f:
                f.write("\n".join(lines) + "\n")
            out["sample"] = os.path.basename(path)
        return out


# --- Main ------------------------------------------------------------------------------------------------------------


def dataset_name(table, args):
    if args.one_dataset:
        return args.one_dataset
    base = os.path.basename(table.name.split("!")[-1].split("#")[0])
    base = re.sub(r"\.(csv|txt|tsv|xlsx|xlsm|xml|json|jsonl|log)$", "", base, flags=re.I)
    base = re.sub(r"[-_. ]*\d[-\d_. T]*", " ", base).strip(" -_.") or "data"
    sheet = table.fmt.get("sheet")
    return f"{base} {sheet}" if sheet else base


def run(argv=None):
    p = argparse.ArgumentParser(
        description="Profiles exports and logs, read-only, without showing anyone's data."
    )
    p.add_argument("inputs", nargs="+")
    p.add_argument("--out", required=True)
    p.add_argument("--samples", help="folder for made-up sample files")
    p.add_argument("--time")
    split = lambda s: [x.strip() for x in s.split(",") if x.strip()]  # noqa: E731
    p.add_argument("--key", type=split, default=[])
    p.add_argument("--sum", type=split, default=[])
    p.add_argument("--personal", type=split, default=[])
    p.add_argument("--one-dataset", metavar="NAME", help="treat every input as the same export")
    p.add_argument("--only", help="read only tables whose name holds this text, such as a sheet's")
    p.add_argument("--date-order", choices=["dmy", "mdy"])
    p.add_argument("--encoding")
    p.add_argument("--delimiter")
    p.add_argument("--header", choices=["yes", "no"])
    p.add_argument("--record-path")
    args = p.parse_args(argv)
    options = {
        "encoding": args.encoding,
        "delimiter": args.delimiter,
        "header": args.header,
        "record_path": args.record_path,
    }
    sets, unreadable = {}, []
    with tempfile.TemporaryDirectory() as tmp:
        try:
            paths = list(readers.find(args.inputs))
        except readers.Unreadable as e:
            sys.exit(str(e))
        for path in paths:
            try:
                for table in readers.open_file(path, tmp, options):
                    if args.only and args.only.lower() not in table.name.lower():
                        continue
                    maker = Logs if table.kind == "log" else Dataset
                    name = dataset_name(table, args)
                    sets.setdefault((maker, name), None)
                    if sets[(maker, name)] is None:
                        sets[(maker, name)] = maker(name, args)
                    sets[(maker, name)].add(table)
            except readers.Unreadable as e:
                unreadable.append(str(e))
            except Exception as e:  # noqa: BLE001 - one broken file must not stop the X-Ray. Its text may hold data: name the kind only.
                unreadable.append(
                    f"{os.path.basename(path)}: could not be read ({type(e).__name__})"
                )
    tokens = Tokens()
    done = [s.result(tokens) for s in sets.values() if s.files]
    ids = Counter()
    for d in done:
        ids[d["id"]] += 1
        if ids[d["id"]] > 1:
            d["id"] += f"-{ids[d['id']]}"
    out = {
        "profileVersion": 1,
        "made": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "datasets": done,
        "unreadable": unreadable,
    }
    with open(args.out, "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
    for d in done:
        t = d.get("time")
        print(
            f"{d['id']}: {len(d['files'])} file(s), {d['rows']} rows"
            + (f", {t['first']} to {t['last']}" if t else "")
            + f", {len(d['issues'])} issue(s)"
        )
        for i in d["issues"]:
            print(
                f"  - {i['code']}"
                + (f" [{i['column']}]" if "column" in i else "")
                + (f" x{i['count']}" if "count" in i else "")
                + f": {i['text']}"
            )
        people = [c["name"] for c in d.get("columns", []) if "personal" in c]
        if people:
            print("  personal: " + ", ".join(people))
    for u in unreadable:
        print("not read: " + u)
    return 0 if done and not unreadable else 1


if __name__ == "__main__":
    sys.exit(run())
