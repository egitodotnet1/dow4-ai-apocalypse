"""Assembles the self-contained viewer page and keeps it within its size limit.

Safety
------
Names in a GLB are chosen by whoever made the file. They only reach the page
inside a JSON data block in which ``<``, ``>`` and ``&`` are written as escapes, so
no name can end the block or start a tag, and the scripts insert them as text. The
content security policy names the hash of the one script and the one style sheet
of the page: nothing else can run, and nothing can be loaded from anywhere.
"""
from __future__ import annotations

import base64
import dataclasses
import hashlib
import html
import json
import re
from pathlib import Path
from typing import Any, Iterator

from ..engine import FAMILIES, AuditResult
from ..interfaces import ViewerOptions
from ..records import CODES, PRECEDENCE
from ..report import compare_reports
from .compare import compare_motion
from .model import ModelData, Plan
from .pack import Block

SCRIPTS = ("core.js", "raster.js", "dom.js", "charts.js", "views.js", "stage.js", "panels.js", "dock.js", "selftest.js",
           "main.js")                        # main.js starts the page and comes last

_ORDER = [v.value for v in PRECEDENCE]
#: What the page has in its own list of parts.
PARTS_OF_THE_MODEL = ("components", "damaged_components", "parts_in_no_component")

#: Tried in this order until the page fits. The first steps cost practically nothing, the last ones hurt.
_PLANS = (
    Plan(),
    Plan(rounded=True),
    Plan(rounded=True, between=False),
    Plan(rounded=True, between=False, evidence=False),
    Plan(rounded=True, between=False, evidence=False, share=0.5),
    Plan(rounded=True, between=False, evidence=False, share=0.5, step=2),
    Plan(rounded=True, between=False, evidence=False, share=0.25, step=2),
    Plan(rounded=True, between=False, evidence=False, share=0.25, step=4),
)


class Page:
    """The viewer page of one audit, optionally with the audit of an earlier version."""

    def __init__(self, result: AuditResult, options: ViewerOptions, baseline: AuditResult | None) -> None:
        self.result, self.options, self.baseline = result, options, baseline
        self.current = ModelData(result, options) if result.context else None
        self.earlier = ModelData(baseline, options) if baseline and baseline.context else None
        self.models = [m for m in (self.current, self.earlier) if m]
        self.comparison: dict[str, Any] | None = None
        if baseline:
            self.comparison = dict(result.report.get("comparison") or compare_reports(baseline.report, result.report))
            if self.current and self.earlier:
                self.comparison["motion"] = compare_motion(self.current, self.earlier)

    # ---------------------------------------------------------------- size limit
    def render(self) -> tuple[list[str], dict[str, Any]]:
        """The page as a list of text pieces, and its statistics."""
        limit = self.options.max_total_megabytes * 1e6
        plans = list(self._plans())
        for plan in plans:
            if plan is not plans[-1] and self._estimate(plan) > limit:
                continue
            pieces, stats = self._compose(plan, fits=True)
            if sum(map(len, pieces)) <= limit:
                return pieces, stats
        return self._compose(plans[-1], fits=False)

    def _plans(self) -> Iterator[Plan]:
        yield from _PLANS
        for count in reversed(range(len(self._clip_ranking()))):
            yield dataclasses.replace(_PLANS[-1], clips=count)

    def _clip_ranking(self) -> list[str]:
        """Clip names, those whose poses are needed most first."""
        found = [(not m.ctx.config.clip(c.name), -c.problems, c.index, c.name) for m in self.models for c in m.clips
                 if not c.missing]
        return list(dict.fromkeys(name for *_, name in sorted(found)))

    def _posed(self, plan: Plan) -> set[str]:
        ranking = self._clip_ranking()
        return set(ranking if plan.clips is None else ranking[: plan.clips])

    def _estimate(self, plan: Plan) -> float:
        posed = self._posed(plan)
        raw = sum(m.clip_bytes(c, plan) for m in self.models for c in m.clips if c.name in posed)
        raw += sum(4 * len(s.values) for m in self.models for s in m.ctx.recorder.series)
        return raw * 4 / 3

    # ------------------------------------------------------------------ content
    def _compose(self, plan: Plan, fits: bool) -> tuple[list[str], dict[str, Any]]:
        blocks: list[str] = []
        sides = {"current": self._side("current", self.current, plan, blocks),
                 "baseline": self._side("baseline", self.earlier, plan, blocks)}
        reductions = self._reductions(plan, sides, fits)
        report = self.result.report
        model = report["effective_config"]["model"]
        data = {
            "schema": "glb-motion-audit/viewer@1", "title": self.options.title, "unit": model["length_unit"],
            "up": model["up"], "forward": model["forward"], "ground": model["ground_height"],
            "fps": report["effective_config"]["sampling"]["fps"], "tool": report["tool"], "input": report["input"],
            "overall": report["overall"], "model": {k: v for k, v in report["model"].items() if k not in PARTS_OF_THE_MODEL},
            "coverage": report["coverage"], "limitations": report["general_limitations"],
            "notes": self.options.notes, "reductions": reductions, "families": FAMILIES,
            "codes": {code: info.summary for code, info in CODES.items()},
            "audited_clips": [c["name"] for c in report["effective_config"]["clips"]],
            "surface_checks": {i["name"]: i["sync"] for i in report["effective_config"]["checks"]["surfaces"]},
            "records": [self._record(r, plan) for r in report["records"]],
            "observations": report["observations"], "measurements": report["measurements"], **sides,
            "comparison": self._comparison(plan),
        }
        pieces = _page(self.options.title, data, blocks)
        return pieces, self._statistics(pieces, sides, reductions)

    def _side(self, key: str, model: ModelData | None, plan: Plan, blocks: list[str]) -> dict[str, Any] | None:
        if model is None:
            return None
        model.error = 0.0
        shapes = Block()
        side = {**model.describe(), "meshes": model.mesh_table(plan, shapes), "block": f"{key}-shapes", "clips": []}
        blocks.append(_data_block(side["block"], shapes))
        posed = self._posed(plan)
        for survey in model.clips:
            info, block = model.clip_block(survey, plan, poses=survey.name in posed)
            info["block"] = f"{key}-clip-{survey.index}"
            side["clips"].append(info)
            blocks.append(_data_block(info["block"], block))
        side["error"] = model.error
        return side

    @staticmethod
    def _record(record: dict[str, Any], plan: Plan) -> dict[str, Any]:
        return record if plan.evidence or record["verdict"] != "PASS" else {**record, "evidence": None}

    def _comparison(self, plan: Plan) -> dict[str, Any] | None:
        if self.comparison is None or self.baseline is None:
            return None
        before = self.baseline.report
        problems = [self._record(r, plan) for r in before["records"] if r["verdict"] != "PASS"]
        verdicts: dict[str, dict[str, str]] = {}           # clip -> name -> worst verdict, as StatusIndex in core.js has it
        for r in before["records"]:
            if r["check"] == "inventory" and r["verdict"] == "PASS":
                continue
            of_clip = verdicts.setdefault(r["clip"], {})
            for name in (r["component"], *r["related"]):
                of_clip[name] = min(of_clip.get(name, r["verdict"]), r["verdict"], key=_ORDER.index)
        return {**self.comparison, "records": problems, "verdicts": verdicts, "overall": before["overall"],
                "input": before["input"], "readable": before["model"]["readable"]}

    # --------------------------------------------------------------- statements
    def _reductions(self, plan: Plan, sides: dict[str, Any], fits: bool) -> list[str]:
        """Everything the page leaves out or rounds, in plain words."""
        out = []
        present = [s for s in sides.values() if s]
        meshes = [m for s in present for m in s["meshes"]]
        thinned = [m for m in meshes if m["reduced"]]
        if thinned:
            out.append(f"{len(thinned)} of {len(meshes)} meshes are drawn with fewer points than they have: "
                       f"{sum(m['count'] for m in thinned)} of {sum(m['all_points'] for m in thinned)} vertices.")
        if not self.models:
            return out
        limit = f"{self.options.max_total_megabytes:g} MB"
        unit = self.result.report["effective_config"]["model"]["length_unit"]
        if plan.share < 1:
            out.append(f"To stay below {limit}, meshes have at most {plan.share:.0%} of the usual points and lines.")
        if plan.rounded:
            out.append(f"Positions are rounded to stay below {limit}. The largest deviation from an audited position is "
                       f"{max(m.error for m in self.models):.2g} {unit}.")
        clips = [c for s in present for c in s["clips"] if c["samples"]]
        left_out = sum(c["audited_samples"] - c["samples"] for c in clips)
        if plan.step > 1:
            nth = {2: "second", 4: "fourth"}[plan.step]
            out.append(f"To stay below {limit}, only every {nth} frame is stored, plus every moment of a problem. "
                       f"{left_out} audited samples are not shown.")
        elif left_out:
            out.append(f"{left_out} audited samples that lie between two frames are not stored. Those that a result refers to are.")
        if not plan.evidence:
            out.append("The evidence of passed checks is left out. It is in report.json.")
        dropped = sorted({c.name for m in self.models for c in m.clips if not c.missing} - self._posed(plan))
        if dropped:
            out.append(f"To stay below {limit}, there are no poses of: {', '.join(dropped)}. Their findings are listed.")
        if not fits:
            out.append(f"The page could not be made smaller than the limit of {limit}: the findings alone need more.")
        return out

    def _statistics(self, pieces: list[str], sides: dict[str, Any], reductions: list[str]) -> dict[str, Any]:
        side = sides["current"] or {"clips": [], "parts": [], "meshes": []}
        return {
            "bytes": sum(map(len, pieces)), "limit_bytes": int(self.options.max_total_megabytes * 1e6),
            "clips": len(side["clips"]), "clips_with_poses": sum(c["samples"] > 0 for c in side["clips"]),
            "components": sum(p["kind"] == "component" for p in side["parts"]), "parts": len(side["parts"]),
            "frames": sum(len(c.frames) for c in self.current.clips) if self.current else 0,
            "samples": sum(c["samples"] for c in side["clips"]),
            "points": sum(m["count"] for m in side["meshes"]), "points_in_file": sum(m["all_points"] for m in side["meshes"]),
            "records": len(self.result.report["records"]), "position_error": max((m.error for m in self.models), default=0.0),
            "baseline": self.baseline is not None, "reductions": reductions,
        }


# ======================================================================== text
def script_json(data: Any) -> str:
    """JSON that is safe inside a script element: pure ASCII, and no character that HTML looks at."""
    text = json.dumps(data, ensure_ascii=True, allow_nan=False, separators=(",", ":"))
    return text.replace("&", "\\u0026").replace("<", "\\u003c").replace(">", "\\u003e")


def _data_block(name: str, block: Block) -> str:
    return f'<script type="text/plain" id="{name}">{base64.b64encode(block.tobytes()).decode("ascii")}</script>\n'


def _source(name: str) -> str:
    """A source file of the page. ASCII only, so that the length of the text is the size of the file."""
    return Path(__file__).with_name(name).read_text(encoding="ascii").replace("\r\n", "\n")


def _policy_hash(text: str) -> str:
    return "sha256-" + base64.b64encode(hashlib.sha256(text.encode("ascii")).digest()).decode("ascii")


def _page(title: str, data: dict[str, Any], blocks: list[str]) -> list[str]:
    script = '"use strict";\n(() => {\n' + "\n".join(map(_source, SCRIPTS)) + "\n})();\n"
    style = _source("viewer.css")
    values = {"TITLE": html.escape(title).encode("ascii", "xmlcharrefreplace").decode("ascii"), "STYLE": style,
              "SCRIPT": script, "STYLE_HASH": _policy_hash(style), "SCRIPT_HASH": _policy_hash(script),
              "DATA": script_json(data), "BLOCKS": "".join(blocks)}
    pieces = re.split(r"@@([A-Z_]+)@@", _source("template.html"))
    pieces[1::2] = [values[name] for name in pieces[1::2]]        # one pass: inserted text is never searched again
    return pieces
