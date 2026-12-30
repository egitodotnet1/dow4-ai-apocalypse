"""The report for people: verdict first, then what to look at, then what was not examined."""
from __future__ import annotations

import re
from collections import Counter
from typing import Any, Iterable

from ..records import limit_text, printable, unit_text

SEVERITY_ORDER = {"critical": 0, "major": 1, "minor": 2, "info": 3}
VERDICT_ORDER = {"FAIL": 0, "UNSUPPORTED": 1, "UNKNOWN": 2, "WARN": 3, "PASS": 4}
MAX_DETAILS = 150
MAX_ROWS = 400

MEANING = {
    "PASS": "Every check that applies to this file ran and stayed within its limits.",
    "FAIL": "At least one check found something outside its limit, missing or damaged.",
    "WARN": "No finding counts as a failure, but something deserves a look.",
    "UNKNOWN": "At least one check could not be decided. This is not a pass.",
    "UNSUPPORTED": "The file uses something this tool cannot evaluate. This is not a pass.",
}

SECTION_TITLES = {
    "motion": "Motion per component: what each clip demonstrates and what the rig would permit",
    "motion_pairs": "Similarity of component motions", "surfaces": "Pulsating surfaces",
    "surface_phases": "Phase differences of pulses with the same period", "contacts": "Mechanical contacts",
    "root": "Root motion", "feet": "Feet", "loops": "Loop seams", "rotation": "Rotation steps", "clipping": "Clipping",
}


def text(value: Any) -> str:
    """Escape anything from the file: names must not become markup, links or table cells.

    Underscores within a word and comparison signs mean nothing to Markdown. They stay as they are, because people search a report for
    the names of parts and codes."""
    s = printable(" ".join(str(value).split()))
    s = re.sub(r"([\\`*\[\]|~])", r"\\\1", s)
    s = re.sub(r"(?<![^\W_])_|_(?![^\W_])", r"\\_", s)
    s = re.sub(r"&(?=#|[A-Za-z][A-Za-z0-9]*;)", "&amp;", s)
    s = s.replace("<", "&lt;").replace("://", "&#58;//")
    s = re.sub(r"(?i)\bwww\.", lambda m: m[0][:-1] + "&#46;", s)
    # A sentence that begins with a name must not become a heading, a quotation or a list, and one name alone no line or heading either.
    s = re.sub(r"^(?=>|#{1,6}(\s|$)|[+-](\s|$)|-+$|=+$)", r"\\", s)
    return re.sub(r"^(\d{1,9})([.)])(?=\s|$)", r"\1\\\2", s)


def limit(record: dict[str, Any]) -> str:
    """The expectation in words: "at most 0.02 m". Signs like "<=" would have to be escaped, and nobody could search for them."""
    words = {"<=": "at most", ">=": "at least", "<": "below", ">": "above", "==": "exactly"}
    sign, _, rest = limit_text(record).partition(" ")
    return text(f"{words[sign]} {rest}" if sign in words else limit_text(record))


class Marked(str):
    """Text that is escaped already."""


def number(value: Any) -> str:
    if isinstance(value, Marked):
        return value
    if isinstance(value, bool):
        return "yes" if value else "no"
    if isinstance(value, float):
        return f"{value:.4g}" if abs(value) < 1e6 else f"{value:.6g}"
    if value is None:
        return "–"
    if isinstance(value, (list, tuple)):
        shown = ", ".join(number(v) for v in value[:8])
        return shown + (f" … ({len(value)})" if len(value) > 8 else "") if value else "–"
    if isinstance(value, dict):
        return "; ".join(f"{text(k)}: {number(v)}" for k, v in value.items()) or "–"
    return text(value)


def amount(value: Any, units: str) -> str:
    """A value with its unit, if it has one."""
    return number(value) if units == "n/a" else f"{number(value)} {text(units)}"


def table(header: Iterable[str], rows: Iterable[Iterable[Any]]) -> list[str]:
    header = list(header)
    out = ["| " + " | ".join(header) + " |", "|" + "---|" * len(header)]
    return out + ["| " + " | ".join(number(c) for c in row) + " |" for row in rows] + [""]


def when(record: dict[str, Any]) -> str:
    if record["time_s"] is None:
        return text(record["time_note"])
    exact = record["frame_exact"]
    off_grid = "" if abs(exact - record["frame"]) < 1e-3 else f", exactly {exact:.3f}"
    return f"{record['time_s']:.4f} s (frame {record['frame']}{off_grid})"


def interval_text(interval: Iterable[float]) -> str:
    """The stretch around the moment of a finding. ``intervalText`` of the viewer does the same."""
    first, last = interval
    return f"{first:.4f} s to {last:.4f} s" if last > first else f"{first:.4f} s, a single sample"


def markdown_text(report: dict[str, Any]) -> str:
    overall, records = report["overall"], report["records"]
    # Within a verdict the defects of the file come first: they are the reason for what could not be examined.
    problems = sorted((r for r in records if r["verdict"] != "PASS"), key=lambda r: (
        VERDICT_ORDER[r["verdict"]], r["check"] != "integrity", SEVERITY_ORDER[r["severity"]], r["clip"], r["id"]))
    counts = overall["counts"]
    meaning = MEANING[overall["verdict"]] if report["model"]["readable"] else "The file could not be read, so nothing was examined."
    lines = [f"# Motion audit: {text(report['title'])}", "", f"**Verdict: {overall['verdict']}** — {meaning}", "",
             f"{counts['PASS']} of {overall['records']} results passed.", ""]
    if report["coverage"].get("summary"):
        lines += [f"**{text(report['coverage']['summary'])}.** The section \"Not examined\" says which.", ""]
    if overall.get("changed_by_policy"):
        lines += [f"The policy of the configuration changes verdicts: {text('; '.join(overall['changed_by_policy']))}.", ""]
    lines += table(["Verdict", "Results"], ([v, counts[v]] for v in VERDICT_ORDER))
    if "comparison" in report:
        lines += _comparison(report["comparison"])
    lines += _findings(problems)
    lines += _examined(report, records)
    lines += _measurements(report["measurements"])
    lines += _model(report)
    lines += ["## Limits of this audit", ""] + [f"- {text(s)}" for s in report["general_limitations"]] + [""]
    return "\n".join(lines)


def _findings(problems: list[dict[str, Any]]) -> list[str]:
    if not problems:
        return ["## Findings", "", "No findings.", ""]
    lines = ["## Findings", ""]
    lines += table(["#", "Verdict", "Finding", "Check", "Component", "Clip", "Time", "Measured", "Expected"], (
        [i, r["verdict"], r["code"], r["check"], r["component"] + (f" + {len(r['related'])} more" if len(r["related"]) > 1 else
                                                       f" / {r['related'][0]}" if r["related"] else ""),
         r["clip"], f"{r['time_s']:.3f} s" if r["time_s"] is not None else "–",
         f"{r['measured'] if isinstance(r['measured'], str) else number(r['measured'])}{unit_text(r['units'])}", Marked(limit(r))]
        for i, r in enumerate(problems, 1)))
    if any(r["interval_s"] for r in problems[:MAX_DETAILS]):      # outside its limit, a rest, a pause, a jump: only this is true of all of them
        lines += ["The interval of a finding tells how long it goes on around the given time, within one round of the clip.", ""]
    for i, r in enumerate(problems[:MAX_DETAILS], 1):
        lines += [f"### {i}. {r['verdict']}: {text(r['component'])}, {text(r['clip'])} ({text(r['code'])})", "",
                  text(r["message"]), ""]
        rows = [("Time", when(r))]
        if r["interval_s"]:
            rows.append(("Interval", interval_text(r["interval_s"])))
        rows += [("Measured", amount(r["measured"], r["units"])), ("Expected", limit(r)),
                 ("Severity", r["severity"]), ("Confidence", r["confidence"]),
                 ("Check", f"{text(r['check'])} / {text(r['item'])}, record {r['id']}")]
        if r["related"]:
            rows.append(("Also involved", ", ".join(map(text, r["related"]))))
        lines += [f"- **{k}:** {v}" for k, v in rows]
        lines += ["- **Evidence:** " + "; ".join(f"{text(k)} = {number(v)}" for k, v in r["evidence"].items()),
                  "- **Limitations:** " + " ".join(map(text, r["limitations"])), ""]
    if len(problems) > MAX_DETAILS:
        lines += [f"Details of the remaining {len(problems) - MAX_DETAILS} findings are in report.json and events.csv.", ""]
    return lines


def _examined(report: dict[str, Any], records: list[dict[str, Any]]) -> list[str]:
    by_family = Counter((r["check"], r["verdict"]) for r in records)
    families = list(dict.fromkeys(r["check"] for r in records))
    lines = ["## What was examined", ""]
    lines += table(["Check", *VERDICT_ORDER], ([f, *(by_family[f, v] for v in VERDICT_ORDER)] for f in families))
    coverage = report["coverage"]
    gaps = [f"Check family {text(f)}: {text(state)}" for f, state in coverage["families"].items() if state != "examined"]
    gaps += map(text, coverage.get("left_out", []))
    return lines + ["### Not examined", ""] + ([f"- {g}" for g in gaps] or ["- Nothing was left out of the configured "
                                                                            "scope."]) + [""]


def _measurements(sections: dict[str, list[dict[str, Any]]]) -> list[str]:
    lines: list[str] = []
    for name, rows in sections.items():
        if not rows:
            continue
        # A dictionary has no place in a cell, but some carry a sentence that says it all.
        rows = [{k: v.get("statement", v) if isinstance(v, dict) else v for k, v in row.items()} for row in rows]
        columns = list(dict.fromkeys(k for row in rows for k, v in row.items() if not isinstance(v, dict)))
        lines += [f"### {SECTION_TITLES.get(name, text(name))}", ""]
        lines += table([text(c.replace("_", " ")) for c in columns], ([row.get(c) for c in columns]
                                                                     for row in rows[:MAX_ROWS]))
        if len(rows) > MAX_ROWS:
            lines += [f"{len(rows) - MAX_ROWS} more rows are in report.json.", ""]
    return ["## Measurements", ""] + lines if lines else []


def _comparison(cmp: dict[str, Any]) -> list[str]:
    lines = ["## Compared with the baseline", "",
             f"Baseline {text(cmp['baseline']['file'])}: {cmp['baseline_verdict']}. This file: {cmp['verdict']}.", ""]
    if cmp.get("configurations_differ"):
        lines += ["**The two audits used different configurations.** A finding may be gone or new because a limit changed, not the "
                  "model.", ""]
    for key, title in (("resolved", "Resolved: the same question was asked again and has a good answer now"), ("new", "New"),
                       ("unchanged", "Still there"), ("not_comparable", "Reported before, but this time the check gave no answer about it"),
                       ("not_examined_before", "Reported now, but the baseline gave no answer there, so it may be old")):
        if cmp.get(key):
            lines += [f"**{title}:** {len(cmp[key])}", ""]
            lines += [f"- {_changed(r)}" for r in cmp[key][:60]]
            lines += [f"- {len(cmp[key]) - 60} more are in report.json."] if len(cmp[key]) > 60 else []
            lines += [""]
    return lines


def _changed(r: dict[str, Any]) -> str:
    """One finding of a comparison. What was different before is told as well, each value in its own unit. ``changeText`` of the viewer
    does the same."""
    before, now = amount(r.get("measured_before", r["measured"]), r.get("units_before", r["units"])), amount(r["measured"], r["units"])
    out = f"{r['verdict']} {text(r['code'])}: {_group([r['component'], *r['related']])} in {text(r['clip'])}, "
    out += f"{before} before, now {now}" if before != now else now         # values that only differ by rounding read the same
    if r.get("code_before", r["code"]) != r["code"]:
        out += f" (was {text(r['code_before'])})"
    if sorted(r.get("related_before", r["related"])) != sorted(r["related"]):
        out += f" (before with {_group(r['related_before'])})" if r["related_before"] else ""
    return out


def _group(names: list[str]) -> str:
    return " + ".join(map(text, names[:4])) + (f" and {len(names) - 4} more" if len(names) > 4 else "")


def _model(report: dict[str, Any]) -> list[str]:
    model, tool = report["model"], report["tool"]
    glb, cfg = report["input"]["glb"], report["input"]["config"]
    lines = ["## Model and run", ""]
    lines += [f"- File: {text(glb['file'])}, {glb['bytes']} bytes, SHA-256 `{glb['sha256']}`"]
    if cfg:
        lines += [f"- Configuration: {text(cfg['file'])}, SHA-256 `{cfg['sha256']}`"]
    lines += [f"- Tool: {tool['name']} {tool['version']}, Python {tool['python']}, NumPy {tool['numpy']}"]
    sampling = report.get("effective_config", {}).get("sampling")
    if sampling:
        extra = f", {sampling['subframes']} more samples between two frames" if sampling["subframes"] else ""
        lines += [f"- Sampling: {number(sampling['fps'])} fps{', and every keyframe' if sampling['include_keyframes'] else ''}"
                  f"{extra}. Frame numbers count from 0 at this rate."]
    if model["readable"]:
        stats = model.get("stats", {})
        if stats.get("scenes", 0) > 1:
            lines += [f"- The file has {stats['scenes']} scenes. Scene {stats['evaluated_scene']} is the one that is shown and was examined."]
        lines += [f"- {text(model['animation_basis']['statement'])}", ""]
        lines += table(["Clip", "Duration", "Channels", "Not evaluable", "Interpolation"], (
            [c["name"], "unknown" if c["duration_s"] is None else f"{c['duration_s']:.4g} s", c["channels"], c["unreadable_channels"],
             ", ".join(c["interpolations"])] for c in model["clips"]))
    else:
        lines += ["- The file could not be read, so nothing is known about its content.", ""]
    return lines
