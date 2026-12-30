"""Writes the results of an audit: JSON for machines, CSV of events, Markdown for people."""
from __future__ import annotations

import json
from itertools import count
from pathlib import Path
from typing import Any

from .compare import compare_reports
from .csv_report import csv_text
from .markdown_report import markdown_text

__all__ = ["write_reports", "compare_reports", "csv_text", "free_name", "is_result", "json_text", "markdown_text"]


def json_text(report: dict[str, Any]) -> str:
    # allow_nan=False: a NaN that slipped through json_safe must fail loudly, not produce invalid JSON.
    return json.dumps(report, indent=1, ensure_ascii=False, allow_nan=False) + "\n"


#: Everything an audit writes into its output folder, and how each of these files begins. The page has its mark further down, in its header.
OUTPUTS = {"report.json": '{\n "schema": "glb-motion-audit/report@', "events.csv": "type,id,verdict,severity,", "report.md": "# Motion audit: ",
           "viewer.html": '<div id="overall" title="Overall verdict of the audit">'}


def is_result(path: Path) -> bool:
    """Whether a file was written by an audit. Somebody may keep a report.md of his own in the same folder, and nobody may replace that."""
    if not path.is_file():
        return False
    with open(path, encoding="utf-8-sig", errors="replace") as file:
        start = file.read(100_000)
    return OUTPUTS[path.name] in start if path.name == "viewer.html" else start.startswith(OUTPUTS[path.name])


def free_name(path: Path, ending: str) -> Path:
    """A name beside a file that nothing has yet. What somebody keeps there as report.json.old is his."""
    return next(name for k in count() if not (name := path.with_name(f"{path.name}.{k}.{ending}")).exists())


def write_reports(report: dict[str, Any], out_dir: Path) -> dict[str, Path]:
    """Write report.json, events.csv and report.md. Returns the paths."""
    out_dir.mkdir(parents=True, exist_ok=True)
    files = {"json": (out_dir / "report.json", json_text(report), "utf-8"),
             # The byte order mark makes spreadsheet programs read UTF-8 names correctly.
             "csv": (out_dir / "events.csv", csv_text(report), "utf-8-sig"),
             "markdown": (out_dir / "report.md", markdown_text(report), "utf-8")}
    for path, text, encoding in files.values():
        temporary = free_name(path, "part")
        try:
            # Half a surrogate pair in a name cannot be written in UTF-8. Its escape is valid JSON and can be read by people.
            temporary.write_text(text, encoding=encoding, newline="\n", errors="backslashreplace")
            temporary.replace(path)   # a reader never sees a half-written report
        finally:
            temporary.unlink(missing_ok=True)
    return {kind: path for kind, (path, _, _) in files.items()}
