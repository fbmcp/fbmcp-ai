#!/usr/bin/env python3
"""Opens a client's files read-only and gives their rows as text: CSV, Excel (.xlsx), XML, JSON and logs, also inside
.zip and .gz. Standard library only, so it runs on the client's machine as it is. Used by profile_data.py.
"""

from __future__ import annotations

import csv
import gzip
import io
import json
import os
import re
import shutil
import tempfile
import xml.etree.ElementTree as ET
import zipfile
from collections import Counter
from datetime import datetime, timedelta

csv.field_size_limit(1 << 30)

EXECUTABLE = {
    ".exe",
    ".dll",
    ".so",
    ".dylib",
    ".msi",
    ".bat",
    ".cmd",
    ".ps1",
    ".sh",
    ".app",
    ".com",
    ".scr",
    ".vbs",
    ".jar",
}
LOG_EXTENSIONS = {".log", ".trc", ".trace", ".jrn"}
JSON_LIMIT = 500 * 1024 * 1024


class Unreadable(Exception):
    """A file this script cannot read, with what to do about it."""


class Table:
    """One table of one file. rows() gives lists of text; fmt says how the file is written."""

    def __init__(self, name, kind, fmt, columns, rows):
        self.name, self.kind, self.fmt, self.columns, self.rows = name, kind, fmt, columns, rows


class Log:
    def __init__(self, name, fmt, path):
        self.name, self.kind, self.fmt, self.path = name, "log", fmt, path

    def lines(self):
        with open(self.path, encoding=self.fmt["encoding"], errors="replace", newline=None) as f:
            for line in f:
                yield line.rstrip("\n").lstrip("\ufeff")


# --- Files and archives ----------------------------------------------------------------------------------------------


def find(paths):
    """Every file under the paths, by name (numbers in order). Leftovers and programs are left out."""
    out = []
    for p in paths:
        if os.path.isdir(p):
            for folder, dirs, names in os.walk(p):
                dirs[:] = [d for d in dirs if not d.startswith(".")]
                out += [os.path.join(folder, n) for n in names]
        elif os.path.exists(p):
            out.append(p)
        else:
            raise Unreadable(f"{p}: no such file or folder")
    keep = [
        p
        for p in out
        if not os.path.basename(p).startswith((".", "~$"))
        and os.path.splitext(p)[1].lower() not in EXECUTABLE
    ]
    return sorted(set(keep), key=natural)


def natural(path):
    return [int(t) if t.isdigit() else t.lower() for t in re.split(r"(\d+)", path)]


def open_file(path, tmp, options, name=None, depth=0):
    """Gives the tables and logs of one file. Archives are unpacked into tmp, one member at a time."""
    name = name or os.path.basename(path)
    with open(path, "rb") as f:
        head = f.read(65536)
    if not head:
        raise Unreadable(f"{name}: the file is empty")
    if head[:4] == b"MSCF":
        raise Unreadable(
            f"{name}: a .cab archive. Unpack it first: `tar -xf` on Windows 10+ and macOS, `cabextract` on Linux"
        )
    if head[:8] == b"\xd0\xcf\x11\xe0\xa1\xb1\x1a\xe1":
        raise Unreadable(
            f"{name}: an old Excel (.xls) or password-protected workbook. The suite reads .xlsx, CSV and XML"
        )
    if head[:5] == b"%PDF-":
        raise Unreadable(
            f"{name}: a PDF. It is a report for people, not an export the suite can read"
        )
    if head[:2] == b"\x1f\x8b":
        inner = os.path.join(tempfile.mkdtemp(dir=tmp), "data")
        with gzip.open(path) as src, open(inner, "wb") as dst:
            shutil.copyfileobj(src, dst)
        yield from open_file(inner, tmp, options, re.sub(r"\.gz$", "", name, flags=re.I), depth + 1)
        os.remove(inner)
        return
    if head[:2] == b"PK":
        with zipfile.ZipFile(path) as z:
            names = z.namelist()
            if "xl/workbook.xml" in names:
                yield from read_xlsx(z, name, options)
                return
            if depth >= 3:
                raise Unreadable(f"{name}: archives nested more than 3 deep")
            for info in sorted(
                (i for i in z.infolist() if not i.is_dir()), key=lambda i: natural(i.filename)
            ):
                base = os.path.basename(info.filename)
                if (
                    base.startswith((".", "~$"))
                    or "__MACOSX" in info.filename
                    or os.path.splitext(base)[1].lower() in EXECUTABLE
                ):
                    continue
                inner = os.path.join(tempfile.mkdtemp(dir=tmp), "data")
                with z.open(info) as src, open(inner, "wb") as dst:
                    shutil.copyfileobj(src, dst)
                yield from open_file(inner, tmp, options, f"{name}!{info.filename}", depth + 1)
                os.remove(inner)
        return
    yield read_text(path, name, head, options)


# --- Text ------------------------------------------------------------------------------------------------------------


def encoding_of(path, head):
    """(encoding, sure). Only a guess when the file is not UTF-8 or UTF-16."""
    if head[:3] == b"\xef\xbb\xbf":
        return "utf-8-sig", True
    if head[:2] in (b"\xff\xfe", b"\xfe\xff"):
        return "utf-16", True
    sample = head[:4096]
    if len(sample) > 20:
        if sample[1::2].count(0) > len(sample) * 0.3:
            return "utf-16-le", True
        if sample[0::2].count(0) > len(sample) * 0.3:
            return "utf-16-be", True
    declared = re.match(rb"<\?xml[^>]*encoding=[\"']([\w.-]+)", head)
    if declared:
        try:
            "".encode(declared.group(1).decode())
            return declared.group(1).decode().lower(), True
        except LookupError:
            pass
    try:
        with open(path, encoding="utf-8") as f:
            while f.read(1 << 20):
                pass
        return "utf-8", True
    except UnicodeDecodeError:
        return "windows-1252", False


def read_text(path, name, head, options):
    if options.get("encoding"):
        encoding, sure = options["encoding"], True
    else:
        encoding, sure = encoding_of(path, head)
    fmt = {"encoding": encoding, "encodingSure": sure}
    with open(path, encoding=encoding, errors="replace") as f:
        text = f.read(65536).lstrip("\ufeff")
    start = text.lstrip()
    extension = os.path.splitext(name)[1].lower()
    if start.startswith("<") and extension not in LOG_EXTENSIONS:
        try:
            return read_xml(path, name, fmt, options)
        except ET.ParseError:
            pass  # A log written as XML pieces, without one root element.
    if start[:1] in "{[" and start and extension not in LOG_EXTENSIONS:
        table = read_json(path, name, fmt)
        if table:
            return table
    if extension not in LOG_EXTENSIONS:
        delimiter = options.get("delimiter") or delimiter_of(text)
        if delimiter or extension == ".csv":
            return read_csv(path, name, fmt, delimiter or ",", text, options)
    return Log(name, fmt, path)


def delimiter_of(text):
    """The mark that cuts the first lines into the same number of cells, or None."""
    best, best_score = None, 0
    for d in ",;\t|":
        try:
            widths = [
                len(r)
                for r in csv.reader(io.StringIO(text[: text.rfind("\n") + 1] or text), delimiter=d)
                if r
            ][:200]
        except csv.Error:
            continue
        if not widths:
            continue
        width, n = Counter(widths).most_common(1)[0]
        share = n / len(widths)
        if width > 1 and share >= 0.6 and share * width > best_score:
            best, best_score = d, share * width
    return best


def looks_like_data(cell):
    return bool(re.fullmatch(r"[-+€$£]?\s?\d[\d.,:/ T-]*Z?\s?[€$£%]?", cell.strip()) or "@" in cell)


def header_at(rows, options):
    """(rows above the header, the header or None) from the first rows of a table."""
    filled = [sum(1 for c in r if c.strip()) for r in rows]
    if not filled:
        return 0, None
    wide = max(filled)
    skip = next(i for i, n in enumerate(filled) if n >= max(1, wide * 0.6))
    if options.get("header") == "no":
        return skip, None
    first = [c.strip() for c in rows[skip]]
    if options.get("header") == "yes":
        return skip, first
    named = [c for c in first if c]
    below = rows[skip + 1 :]
    repeats = any(
        c and any(i < len(r) and r[i].strip() == c for r in below) for i, c in enumerate(first)
    )
    if any(looks_like_data(c) for c in named) or len(set(named)) < len(named) or repeats:
        return skip, None
    return skip, first


def name_columns(header, width):
    names, seen = [], Counter()
    for i in range(max(width, len(header or []))):
        n = header[i] if header and i < len(header) and header[i] else f"c{i}"
        seen[n] += 1
        names.append(n if seen[n] == 1 else f"{n}#{seen[n]}")
    return names


def table_of(name, kind, fmt, source, options):
    """A table from a function that gives rows: finds the title rows and the header in the first rows."""
    first = []
    for r in source():
        first.append(r)
        if len(first) == 50:
            break
    skip, header = header_at(first, options)
    width = max((len(r) for r in first[skip:]), default=0)
    fmt.update(header=header is not None, skipRows=skip)

    def rows():
        for i, r in enumerate(source()):
            if i >= skip + (1 if header is not None else 0):
                yield r

    return Table(name, kind, fmt, name_columns(header, width), rows)


def read_csv(path, name, fmt, delimiter, text, options):
    fmt["delimiter"] = delimiter

    def source():
        with open(path, encoding=fmt["encoding"], errors="replace", newline="") as f:
            for r in csv.reader(f, delimiter=delimiter):
                if r and any(c.strip() for c in r):
                    yield r

    return table_of(name, "csv", fmt, source, options)


# --- JSON and XML ----------------------------------------------------------------------------------------------------


def flatten(node, prefix=""):
    out = {}
    for k, v in node.items():
        if isinstance(v, dict):
            out.update(flatten(v, f"{prefix}{k}."))
        elif isinstance(v, list):
            out[prefix + k] = json.dumps(v, ensure_ascii=False)
        else:
            out[prefix + k] = (
                "" if v is None else ("true" if v is True else "false" if v is False else str(v))
            )
    return out


def from_records(name, kind, fmt, records):
    """A table from a function that gives dicts. Reads them once for the columns."""
    columns = {}
    for r in records():
        for k in r:
            columns.setdefault(k)
    columns = list(columns)
    fmt.update(header=True, skipRows=0)
    return Table(
        name, kind, fmt, columns, lambda: ([r.get(c, "") for c in columns] for r in records())
    )


def read_json(path, name, fmt):
    def lines():
        with open(path, encoding=fmt["encoding"], errors="replace") as f:
            for line in f:
                if line.strip():
                    node = json.loads(line)
                    if not isinstance(node, dict):
                        raise ValueError("not an object per line")
                    yield flatten(node)

    try:
        return from_records(name, "jsonl", fmt, lines)
    except ValueError:
        pass
    if os.path.getsize(path) > JSON_LIMIT:
        raise Unreadable(f"{name}: one JSON document over 500 MB")
    try:
        with open(path, encoding=fmt["encoding"]) as f:
            node = json.load(f)
    except ValueError:
        return None
    where = ""
    while isinstance(node, dict):
        lists = [
            (k, v) for k, v in node.items() if isinstance(v, list) and v and isinstance(v[0], dict)
        ]
        inner = [(k, v) for k, v in node.items() if isinstance(v, dict)]
        if lists:
            key, node = max(lists, key=lambda kv: len(kv[1]))
        elif len(inner) == 1:
            key, node = inner[0]
        else:
            return None
        where += "/" + key
    records = [flatten(r) for r in node if isinstance(r, dict)]
    if not records:
        return None
    fmt["recordsAt"] = where or "/"
    return from_records(name, "json", fmt, lambda: iter(records))


def local(tag):
    return tag.rsplit("}", 1)[-1]


def read_xml(path, name, fmt, options):
    with open(path, encoding=fmt["encoding"], errors="replace") as f:
        if "<!DOCTYPE" in f.read(1 << 20).upper():
            raise Unreadable(f"{name}: the XML has a DOCTYPE, which the suite refuses")
    record_path = options.get("record_path") or record_path_of(path)
    depth_of_record = record_path.count("/")

    def records():
        stack, fields = [], None
        for event, el in ET.iterparse(path, events=("start", "end")):
            if event == "start":
                stack.append(local(el.tag))
                if "/" + "/".join(stack) == record_path:
                    fields = {}
            else:
                if fields is not None:
                    below = ".".join(stack[depth_of_record:])
                    for k, v in el.attrib.items():
                        fields.setdefault(f"{below}.{local(k)}" if below else local(k), v.strip())
                    text = (el.text or "").strip()
                    if text or (not len(el) and not el.attrib):
                        fields.setdefault(below or stack[-1], text)
                    if len(stack) == depth_of_record:
                        yield fields
                        fields = None
                stack.pop()
                if fields is None:
                    el.clear()

    fmt["recordPath"] = record_path
    return from_records(name, "xml", fmt, records)


def record_path_of(path):
    """The element that repeats most and holds others, or attributes."""
    stack, count, holds = [], Counter(), set()
    for event, el in ET.iterparse(path, events=("start", "end")):
        if event == "start":
            if stack:
                holds.add("/" + "/".join(stack))
            stack.append(local(el.tag))
            here = "/" + "/".join(stack)
            count[here] += 1
            if el.attrib:
                holds.add(here)
        else:
            stack.pop()
            el.clear()
    options = [(n, -p.count("/"), p) for p, n in count.items() if p in holds and p.count("/") > 1]
    if not options:
        raise Unreadable(f"{os.path.basename(path)}: the XML has no repeated records")
    return max(options)[2]


# --- Excel -----------------------------------------------------------------------------------------------------------

MAIN = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
REL = "{http://schemas.openxmlformats.org/officeDocument/2006/relationships}"
BUILT_IN_DATES = set(range(14, 23)) | set(range(45, 48))


def part(z, name):
    data = z.read(name)
    if b"<!DOCTYPE" in data[:4096]:
        raise Unreadable(f"{name}: a workbook part with a DOCTYPE")
    return ET.fromstring(data)


def text_of(node):
    """The text of a cell or shared string. Phonetic hints (rPh) are not part of it."""
    direct = "".join(t.text or "" for t in node.findall(MAIN + "t"))
    return direct + "".join(
        t.text or "" for r in node.findall(MAIN + "r") for t in r.findall(MAIN + "t")
    )


def read_xlsx(z, name, options):
    names = set(z.namelist())
    book = part(z, "xl/workbook.xml")
    pr = book.find(MAIN + "workbookPr")
    epoch = (
        datetime(1904, 1, 1)
        if pr is not None and pr.get("date1904") in ("1", "true")
        else datetime(1899, 12, 30)
    )
    targets = {r.get("Id"): r.get("Target") for r in part(z, "xl/_rels/workbook.xml.rels")}
    shared = (
        [text_of(s) for s in part(z, "xl/sharedStrings.xml").findall(MAIN + "si")]
        if "xl/sharedStrings.xml" in names
        else []
    )
    dated = date_styles(z) if "xl/styles.xml" in names else set()
    for sheet in book.find(MAIN + "sheets"):
        target = (targets.get(sheet.get(REL + "id")) or "").lstrip("/")
        target = target if target.startswith("xl/") else "xl/" + target
        if "worksheets/" not in target or target not in names:
            continue

        def source(target=target):
            with z.open(target) as f:
                for _, el in ET.iterparse(f):
                    if el.tag == MAIN + "row":
                        row = sheet_row(el, shared, dated, epoch)
                        el.clear()
                        if any(c.strip() for c in row):
                            yield row

        fmt = {
            "encoding": "utf-8",
            "encodingSure": True,
            "sheet": sheet.get("name"),
            "hidden": sheet.get("state", "visible") != "visible",
        }
        table = table_of(f"{name}#{sheet.get('name')}", "xlsx", fmt, source, options)
        if table.columns:
            yield table


def date_styles(z):
    styles = part(z, "xl/styles.xml")
    custom = {}
    for f in styles.iter(MAIN + "numFmt"):
        code = re.sub(r'"[^"]*"|\[[^\]]*\]|\\.', "", f.get("formatCode") or "")
        custom[int(f.get("numFmtId"))] = (
            bool(re.search(r"[ymdhs]", code, re.I)) and "general" not in code.lower()
        )
    cells = styles.find(MAIN + "cellXfs")
    out = set()
    for i, xf in enumerate(cells if cells is not None else []):
        n = int(xf.get("numFmtId") or 0)
        if custom.get(n, n in BUILT_IN_DATES):
            out.add(i)
    return out


def sheet_row(el, shared, dated, epoch):
    row = []
    for c in el.findall(MAIN + "c"):
        letters = re.match(r"[A-Z]+", c.get("r") or "")
        at = len(row)
        if letters:
            at = 0
            for ch in letters.group():
                at = at * 26 + ord(ch) - 64
            at -= 1
        while len(row) < at:
            row.append("")
        kind, v = c.get("t"), c.find(MAIN + "v")
        value = v.text or "" if v is not None else ""
        if kind == "s" and value:
            value = shared[int(value)]
        elif kind == "inlineStr":
            node = c.find(MAIN + "is")
            value = text_of(node) if node is not None else ""
        elif kind == "b":
            value = "TRUE" if value == "1" else "FALSE"
        elif kind in (None, "n") and value and int(c.get("s") or 0) in dated:
            try:
                when = epoch + timedelta(seconds=round(float(value) * 86400))
                value = when.strftime(
                    "%Y-%m-%d" if when.time() == datetime.min.time() else "%Y-%m-%dT%H:%M:%S"
                )
            except (ValueError, OverflowError):
                pass
        elif kind in (None, "n") and re.search(r"\.\d{12,}|[eE]", value):
            try:
                value = format(round(float(value), 10), "f").rstrip("0").rstrip(".") or "0"
            except ValueError:
                pass
        row.append(value)
    return row
