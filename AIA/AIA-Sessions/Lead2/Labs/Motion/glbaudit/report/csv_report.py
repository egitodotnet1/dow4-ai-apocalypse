"""The event list: every finding that is not a PASS, and every observation, one per line."""
from __future__ import annotations

import csv
import io
import json
from typing import Any

COLUMNS = ("type", "id", "verdict", "severity", "check", "item", "event", "clip", "component", "related", "time_s",
           "frame", "frame_exact", "time_note", "interval_start_s", "interval_end_s", "measured", "expected", "units", "confidence",
           "message", "evidence", "limitations")

#: A cell starting with one of these is a formula for spreadsheet programs. Node
#: names come from untrusted files, so such text is defused with an apostrophe.
_FORMULA = ("=", "+", "-", "@", "\t", "\r")
#: The evidence is there to be looked at. Programs refuse or cut much longer cells; report.json has all of it.
MAX_EVIDENCE = 2000


def _cell(value: Any) -> Any:
    if value is None:
        return ""
    if isinstance(value, str):
        # Where the comma is the decimal sign, spreadsheets split at semicolons. Then a cell could begin in the middle of a name.
        value = value.replace("\r", " ").replace("\n", " ").replace(";", ",")
        return "'" + value if value.startswith(_FORMULA) else value
    if isinstance(value, float):
        return repr(value)
    return value


def _evidence(evidence: dict[str, Any]) -> str:
    text = json.dumps(evidence, ensure_ascii=False)
    return text if len(text) <= MAX_EVIDENCE else text[:MAX_EVIDENCE] + " ... see report.json"


def csv_text(report: dict[str, Any]) -> str:
    rows: list[dict[str, Any]] = []
    for r in report["records"]:
        if r["verdict"] == "PASS":
            continue
        start, end = r["interval_s"] or (None, None)
        rows.append({
            "type": "finding", "id": r["id"], "verdict": r["verdict"], "severity": r["severity"], "check": r["check"],
            "item": r["item"], "event": r["code"], "clip": r["clip"], "component": r["component"],
            "related": " | ".join(r["related"]), "time_s": r["time_s"] if r["time_s"] is not None else "n/a",
            "frame": r["frame"] if r["frame"] is not None else "n/a", "frame_exact": r["frame_exact"],
            "time_note": r["time_note"], "evidence": _evidence(r["evidence"]),
            "interval_start_s": start, "interval_end_s": end, "measured": r["measured"], "expected": r["expected"],
            "units": r["units"], "confidence": r["confidence"], "message": r["message"],
            "limitations": " ".join(r["limitations"])})
    for o in report["observations"]:
        rows.append({"type": "observation", "event": o["kind"], "clip": o["clip"], "component": o["component"],
                     "time_s": o["time_s"], "frame": o["frame"], "frame_exact": o["frame_exact"],
                     "measured": o["value"], "units": o["units"], "message": o["detail"]})
    out = io.StringIO()
    writer = csv.DictWriter(out, COLUMNS, lineterminator="\n")
    writer.writeheader()
    for row in rows:
        writer.writerow({c: _cell(row.get(c)) for c in COLUMNS})
    return out.getvalue()
