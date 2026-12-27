"""Report arithmetic shared by the scripts. It follows fbmcp-c's src/Fbmcp.Api.Core/Reports/ReportMath.cs, so a report
built from fbmcp-query's plain tools matches one from build_report."""

from __future__ import annotations

import math
from datetime import date, timedelta
from decimal import ROUND_HALF_UP, Decimal

MAX_DAYS = 366


def round2(v: float) -> float:
    """Two decimals, halves away from zero (C#'s MidpointRounding.AwayFromZero)."""
    return float(Decimal(repr(v)).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP))


def share(failures: int, instances: int) -> float:
    """A failure share, 0-1, to 4 decimals (fbmcp-c's ReportMath.Share)."""
    return float(
        Decimal(repr(failures / instances)).quantize(Decimal("0.0001"), rounding=ROUND_HALF_UP)
    )


def num(v) -> str:
    """A number as C# writes it in fbmcp-c's texts: 905 rather than 905.0."""
    if isinstance(v, float) and v.is_integer():
        return str(int(v))
    return str(v)


def parse_day(s: str | None) -> date | None:
    if not s or len(s) < 10:
        return None
    try:
        return date.fromisoformat(s[:10])
    except ValueError:
        return None


def iso(d: date) -> str:
    return d.isoformat()


def each_day(first: date, last: date):
    d = first
    while d <= last:
        yield d
        d += timedelta(days=1)


def days_between(first: date, last: date) -> int:
    return (last - first).days + 1


def auto_granularity(days: int) -> str:
    return "day" if days <= 31 else "week" if days <= 180 else "month"


def truncate(d: date, unit: str) -> date:
    if unit == "day":
        return d
    if unit == "week":
        return d - timedelta(days=d.weekday())
    return d.replace(day=1)


def _next(key: date, unit: str) -> date:
    if unit == "day":
        return key + timedelta(days=1)
    if unit == "week":
        return key + timedelta(days=7)
    return date(key.year + (key.month == 12), key.month % 12 + 1, 1)


def periods(first: date, last: date, unit: str) -> list[dict]:
    """The periods covering the range, each clipped to it: key (the period's first day), start, end, label."""
    out = []
    key = truncate(first, unit)
    while key <= last:
        nxt = _next(key, unit)
        start, end = max(key, first), min(nxt - timedelta(days=1), last)
        if unit == "day":
            label = iso(start)
        elif unit == "week":
            label = iso(start) if start == end else f"{iso(start)} to {iso(end)}"
        else:
            label = key.strftime("%Y-%m")
        out.append({"key": key, "start": start, "end": end, "label": label})
        key = nxt
    return out


def rate(matched: float, days: int) -> float | None:
    return matched / days if days > 0 else None


def per_day(matched: float, days: int) -> float | None:
    r = rate(matched, days)
    return round2(r) if r is not None else None


def change_pct(current: float | None, previous: float | None) -> float | None:
    if current is None or previous is None or previous <= 0:
        return None
    return round2((current - previous) / previous * 100)


def ratio(current: float, previous: float) -> float | None:
    return round2(current / previous) if previous > 0 else None


def grew(
    current: float, previous: float, ratio_: float, min_extra: float, from_zero: bool = False
) -> bool:
    """fbmcp-c's ReportMath.Grew: as on the portal's Overview, terminals may grow from zero, events may not."""
    if current - previous < min_extra or current <= 0:
        return False
    return current >= ratio_ * previous if previous > 0 else from_zero


def facts(x: list[str], values: list[float | None]) -> dict:
    points = [{"x": x[i], "value": v} for i, v in enumerate(values) if v is not None]
    if not points:
        return {"points": 0, "total": 0, "mean": None, "peak": None, "low": None, "outliers": []}
    total = sum(p["value"] for p in points)
    mean = total / len(points)
    peak = low = points[0]
    for p in points:
        if p["value"] > peak["value"]:
            peak = p
        if p["value"] < low["value"]:
            low = p
    outliers = []
    if len(points) >= 5:
        sd = math.sqrt(sum((p["value"] - mean) ** 2 for p in points) / len(points))
        if sd > 0:
            outliers = [p for p in points if abs(p["value"] - mean) > 2 * sd]
    return {
        "points": len(points),
        "total": round2(total),
        "mean": round2(mean),
        "peak": peak,
        "low": low,
        "outliers": outliers,
    }


def series(name: str, x: list[str], values: list[float | None]) -> dict:
    return {"name": name, "values": values, "facts": facts(x, values)}


def mark_worst_and_best(rows: list[dict]) -> list[dict]:
    """Marks the highest and lowest perDay among periods with data; with one such period it is the worst only."""
    with_data = [p for p in rows if p["counts"]["perDay"] is not None]
    for p in rows:
        p["worst"] = p["best"] = False
    if not with_data:
        return rows
    worst = sorted(with_data, key=lambda p: (-p["counts"]["perDay"], p["start"]))[0]
    best = (
        sorted(with_data, key=lambda p: (p["counts"]["perDay"], p["start"]))[0]
        if len(with_data) > 1
        else None
    )
    if best is not None and best["counts"]["perDay"] == worst["counts"]["perDay"]:
        best = None
    worst["worst"] = True
    if best is not None:
        best["best"] = True
    return rows


def rank_terminals(rows: list[dict], top: int) -> dict:
    """Worst: highest perDay with matches, at most half the terminals. Best: lowest perDay among terminals reported by
    at least half the median runs."""
    if not rows:
        return {"ranked": 0, "minRunsForBest": 0, "worst": [], "best": []}
    runs = sorted(r["runs"] for r in rows)
    n = len(runs)
    median = runs[n // 2] if n % 2 else (runs[n // 2 - 1] + runs[n // 2]) / 2
    min_runs = max(1, math.ceil(median / 2))
    worst = sorted(
        (r for r in rows if r["matched"] > 0),
        key=lambda r: (-r["perDay"], -r["matched"], r["terminal"]),
    )[: min(top, (len(rows) + 1) // 2)]
    in_worst = {r["terminal"] for r in worst}
    best = sorted(
        (r for r in rows if r["runs"] >= min_runs and r["terminal"] not in in_worst),
        key=lambda r: (r["perDay"], -r["runs"], r["terminal"]),
    )[:top]
    return {"ranked": len(rows), "minRunsForBest": min_runs, "worst": worst, "best": best}


def spans(days: list[date]) -> list[dict]:
    out: list[list[date]] = []
    for d in days:
        if out and out[-1][1] + timedelta(days=1) == d:
            out[-1][1] = d
        else:
            out.append([d, d])
    return [{"from": iso(a), "to": iso(b)} for a, b in out]


KIND_ORDER = [
    "no_data",
    "workflow_events",
    "terminal_spike",
    "rule_failures",
    "rule_slow",
    "category_growth",
    "missing_days",
]


def sort_issues(issues: list[dict]) -> list[dict]:
    return sorted(
        issues,
        key=lambda i: (
            KIND_ORDER.index(i["kind"]),
            -(i["ratio"] if i["ratio"] is not None else float("inf")),
            -i["current"],
            i["subject"],
        ),
    )


DEFAULT_THRESHOLDS = {
    "eventsRatio": 2,
    "eventsMinExtra": 100,
    "terminalRatio": 4,
    "terminalMinExtra": 200,
    "failRatio": 2,
    "failMin": 20,
    "slowRatio": 1.5,
    "slowMin": 20,
}


def thresholds(overrides: dict | None) -> dict:
    t = dict(DEFAULT_THRESHOLDS)
    for k, v in (overrides or {}).items():
        if k in t and isinstance(v, (int, float)) and math.isfinite(v):
            t[k] = v
    return t
