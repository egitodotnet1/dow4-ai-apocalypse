"""Verdicts, finding codes and the one record type every check produces.

Rules enforced here rather than left to convention:

* A record that lacks evidence, units, an expectation or limitations cannot be
  created. ``Recorder.add`` raises instead of accepting a half-filled finding.
* UNKNOWN and UNSUPPORTED are never PASS. They outrank WARN and PASS in the
  overall verdict, and configuration policy cannot turn them into anything else.
* An audit that recorded nothing is UNKNOWN, not PASS.
"""
from __future__ import annotations

import enum
import math
import numbers
import re
from dataclasses import dataclass, field
from typing import Any, Iterable, Mapping, Sequence


class Verdict(str, enum.Enum):
    PASS = "PASS"
    FAIL = "FAIL"
    WARN = "WARN"
    UNKNOWN = "UNKNOWN"
    UNSUPPORTED = "UNSUPPORTED"

    def __str__(self) -> str:
        return self.value


#: Highest priority first. The overall verdict is the first of these that occurs.
PRECEDENCE = (Verdict.FAIL, Verdict.UNSUPPORTED, Verdict.UNKNOWN, Verdict.WARN, Verdict.PASS)

#: Process exit code per overall verdict. Only a clean PASS is 0.
EXIT_CODES = {
    Verdict.PASS: 0,
    Verdict.FAIL: 1,
    Verdict.WARN: 2,
    Verdict.UNKNOWN: 3,
    Verdict.UNSUPPORTED: 4,
}
EXIT_USAGE = 64          # bad command line or bad configuration file
EXIT_INTERNAL = 70       # the tool itself failed

SEVERITIES = ("info", "minor", "major", "critical")
CONFIDENCES = ("low", "medium", "high")

#: Used for ``clip`` / ``component`` when a record is about the file as a whole.
MODEL_SCOPE = "(model)"


@dataclass(frozen=True)
class CodeInfo:
    family: str
    verdict: Verdict
    severity: str
    summary: str


#: Codes that answer the same question about the same part. A code that is not listed is a question of its own.
QUESTIONS: dict[str, tuple[str, ...]] = {
    "own motion": ("MOTION_FROZEN", "MOTION_PARENT_DRIVEN", "MOTION_UNEXPECTED", "MOTION_ONLY_DEFORMATION"),
    "shared motion": ("MOTION_DUPLICATED", "MOTION_MIRRORED", "MOTION_SYNCHRONIZED", "MOTION_PHASE_SHIFTED_COPY"),
    "displacement": ("SURFACE_FROZEN", "SURFACE_MORPH_INEFFECTIVE", "SURFACE_DISPLACEMENT_OUT_OF_RANGE"),
    "unison": ("SURFACE_SYNCHRONIZED_CLUSTER", "SURFACE_NOT_SYNCHRONIZED"),
    "slide": ("FOOT_SLIDING", "FOOT_HEEL_DRIFT", "FOOT_NEVER_PLANTED"),
    "distance": ("ROOT_DISTANCE_MISMATCH",),
    "path": ("ROOT_UNEXPECTED_DISPLACEMENT", "LOCOMOTION_MODE_MISMATCH"),
    "clipping": ("GEOMETRY_INTERSECTION_CONFIRMED", "GEOMETRY_INTERSECTION_LIKELY", "GEOMETRY_NOT_VERIFIED"),
}
_QUESTION_OF = {code: question for question, codes in QUESTIONS.items() for code in codes}


def question_of(code: str) -> str:
    """What a check wanted to know when it raised this code. The evidence may narrow it down, see ``narrowed``."""
    return _QUESTION_OF.get(code, code)


#: What a finding about a whole chain is called among the questions: "LOOP_BROKEN of a chain".
OF_A_CHAIN = " of a chain"
#: Evidence that only a finding about a whole chain has.
_CHAIN_EVIDENCE = frozenset(("steps_of_single_joints_deg", "rotation_mismatch_of_the_chain_deg", "largest_allowed_per_node_deg"))


def narrowed(question: str, evidence: Mapping[str, Any]) -> str:
    """The question of one record. Some codes stand for several, and the evidence tells which one is meant: of the root its path, its
    distance or its height, in loops and rotations a single node or a whole chain. Whoever repairs one of them has not repaired the others."""
    if question == "path":
        return "distance" if "expected_travel" in evidence else "height" if evidence.get("direction") == "vertical" else question
    if question in ("LOOP_BROKEN", "ROTATION_DISCONTINUITY") and _CHAIN_EVIDENCE & set(evidence):
        return question + OF_A_CHAIN
    return question


_F, _W, _N, _S = Verdict.FAIL, Verdict.WARN, Verdict.UNKNOWN, Verdict.UNSUPPORTED

#: Every code a check may raise. Unknown codes are rejected, so a typo cannot
#: create a finding nobody is looking for.
CODES: dict[str, CodeInfo] = {
    # --- integrity: is the file itself trustworthy?
    "DATA_MALFORMED": CodeInfo("integrity", _F, "critical", "The GLB violates the glTF 2.0 format"),
    "DATA_WARNING": CodeInfo("integrity", _W, "minor", "Legal but suspicious data in the GLB"),
    "FEATURE_UNSUPPORTED": CodeInfo("integrity", _S, "major", "The GLB uses a feature this tool cannot evaluate"),
    "BLOCKED_BY_UNSUPPORTED": CodeInfo("integrity", _S, "major",
                                       "A check could not run because its input uses an unsupported feature"),
    "BLOCKED_BY_BAD_DATA": CodeInfo("integrity", _N, "major",
                                    "A check could not run because its input is malformed or missing"),
    "CHECK_CRASHED": CodeInfo("integrity", _N, "major", "A check raised an unexpected error; its result is unknown"),
    "RESULT_MISSING": CodeInfo("integrity", _N, "major", "A configured check ran but reported nothing"),
    # --- inventory: is everything there that should be there?
    "COMPONENT_MISSING": CodeInfo("inventory", _F, "critical", "A configured part, or one of its nodes, does not exist in the GLB"),
    "COMPONENT_COUNT_MISMATCH": CodeInfo("inventory", _F, "critical",
                                         "The number of matching components differs from the expected count"),
    "CLIP_MISSING": CodeInfo("inventory", _F, "critical", "A required animation clip does not exist"),
    "CLIP_DURATION_MISMATCH": CodeInfo("inventory", _F, "major", "A clip is shorter or longer than expected"),
    "CLIP_STARTS_LATE": CodeInfo("inventory", _W, "minor",
                                 "The first key of a looping clip is not at 0, so it stands still in every round"),
    "CHANNEL_MISSING": CodeInfo("inventory", _F, "major", "An expected animation channel does not exist"),
    "SELECTOR_AMBIGUOUS": CodeInfo("inventory", _N, "major", "A name in the configuration matches several nodes"),
    "COMPONENTS_OVERLAP": CodeInfo("inventory", _W, "minor", "Two components name the same node, so one can hide the other"),
    "NOTHING_EXAMINED": CodeInfo("inventory", _N, "major", "No motion was examined"),
    # --- A. independent motion
    "MOTION_FROZEN": CodeInfo("independent_motion", _F, "major", "The component does not move at all"),
    "MOTION_PARENT_DRIVEN": CodeInfo("independent_motion", _F, "major",
                                     "The component only moves because an ancestor carries it"),
    "MOTION_DUPLICATED": CodeInfo("independent_motion", _F, "major", "Two components share identical motion"),
    "MOTION_MIRRORED": CodeInfo("independent_motion", _F, "major", "One component is a mirror image of the other"),
    "MOTION_SYNCHRONIZED": CodeInfo("independent_motion", _F, "major",
                                    "Two components share identical timing with another amplitude or axis"),
    "MOTION_PHASE_SHIFTED_COPY": CodeInfo("independent_motion", _W, "minor",
                                          "One component repeats the other with a time offset"),
    "MOTION_UNEXPECTED": CodeInfo("independent_motion", _F, "major", "A component that should be still moves"),
    "MOTION_ONLY_DEFORMATION": CodeInfo("independent_motion", _W, "major",
                                        "The part itself stands still, only a surface on it deforms"),
    # --- B. living and pulsating surfaces
    "SURFACE_FROZEN": CodeInfo("surfaces", _F, "major", "Neither the weights nor the surface change"),
    "SURFACE_MORPH_INEFFECTIVE": CodeInfo("surfaces", _F, "major",
                                          "The morph weight changes but the watched vertices do not move"),
    "SURFACE_DISPLACEMENT_OUT_OF_RANGE": CodeInfo("surfaces", _F, "major",
                                                  "The surface moves less or more than configured"),
    "SURFACE_NO_PULSE": CodeInfo("surfaces", _F, "major", "The surface moves but shows no repeated peaks"),
    "SURFACE_PERIOD_OUT_OF_RANGE": CodeInfo("surfaces", _F, "major", "The pulse period is outside the allowed range"),
    "SURFACE_SYNCHRONIZED_CLUSTER": CodeInfo("surfaces", _F, "major",
                                             "Several surfaces pulsate in unison although they should not"),
    "SURFACE_NOT_SYNCHRONIZED": CodeInfo("surfaces", _F, "major",
                                         "Surfaces configured to pulsate in unison do not"),
    # --- C. mechanical contact
    "CONTACT_DETACHED": CodeInfo("contacts", _F, "critical", "Two parts that must stay joined separate"),
    "GRIP_SEPARATED": CodeInfo("contacts", _F, "critical", "The held object leaves the grip sideways"),
    "GRIP_SLIDING": CodeInfo("contacts", _F, "major", "The held object slides through the grip along its axis"),
    "GRIP_SWIVELS": CodeInfo("contacts", _F, "major", "The held object turns in the closed hand"),
    "SLIDER_LEFT_SOCKET": CodeInfo("contacts", _F, "critical", "The rod is pulled out of its socket"),
    "SLIDER_BOTTOMED_OUT": CodeInfo("contacts", _F, "major", "The rod goes deeper than the socket allows"),
    "SLIDER_LATERAL_OFFSET": CodeInfo("contacts", _F, "major", "The rod leaves the socket axis sideways"),
    "SLIDER_MISALIGNED": CodeInfo("contacts", _F, "major", "The rod is tilted against the socket axis"),
    "ATTACHMENT_DRIFT": CodeInfo("contacts", _F, "major", "A rigid attachment changes its relative pose"),
    # --- D. walking and turning
    "FOOT_SLIDING": CodeInfo("locomotion", _F, "major", "The foot moves over the ground while planted"),
    "FOOT_HEEL_DRIFT": CodeInfo("locomotion", _F, "major", "The heel drifts while the toe stays planted"),
    "FOOT_FLOATING": CodeInfo("locomotion", _F, "major", "The foot hovers when it should touch the ground"),
    "FOOT_GROUND_PENETRATION": CodeInfo("locomotion", _F, "major", "The foot sinks below the ground"),
    "FOOT_NEVER_PLANTED": CodeInfo("locomotion", _N, "major",
                                   "The foot never stands, so nobody can tell whether it slides"),
    "SUPPORT_LOST": CodeInfo("locomotion", _W, "minor", "No foot touches the ground for a while"),
    "GAIT_CONTRADICTS_MODE": CodeInfo("locomotion", _W, "major", "The feet do something else than the configured mode says"),
    "STRIDE_ASYMMETRY": CodeInfo("locomotion", _W, "minor", "The feet differ in stride length or stance time"),
    "ROOT_UNEXPECTED_DISPLACEMENT": CodeInfo("locomotion", _F, "major", "The root leaves its expected path"),
    "ROOT_DISTANCE_MISMATCH": CodeInfo("locomotion", _F, "major", "The root travels another distance than expected"),
    "ROOT_UNEXPECTED_ROTATION": CodeInfo("locomotion", _F, "major", "The model turns away from its expected facing"),
    "LOCOMOTION_MODE_MISMATCH": CodeInfo("locomotion", _F, "major",
                                         "In-place motion where travel was expected, or the reverse"),
    "LOOP_BROKEN": CodeInfo("loops", _F, "major", "The last pose of a looping clip does not match the first"),
    "LOOP_VELOCITY_JUMP": CodeInfo("loops", _W, "minor", "The speed jumps at the loop seam"),
    "ROTATION_DISCONTINUITY": CodeInfo("rotation_continuity", _F, "major", "A rotation jumps between two frames"),
    # --- E. geometry
    "GEOMETRY_INTERSECTION_CONFIRMED": CodeInfo("clipping", _W, "major",
                                                "Triangles of two components cross (visibility not verified)"),
    "GEOMETRY_INTERSECTION_LIKELY": CodeInfo("clipping", _W, "minor",
                                             "Two components probably overlap (not proven, visibility not verified)"),
    "GEOMETRY_NOT_VERIFIED": CodeInfo("clipping", _N, "minor",
                                      "The clipping test for a pair was not completed"),
}

#: The code carried by every PASS record.
OK = "OK"


def printable(value: Any) -> str:
    """Text from a file for one line of output. A name must not end the line, clear the screen or hide what follows."""
    return "".join(c if c.isprintable() else "\ufffd" for c in str(value))


_ENDS_WITH_A_NUMBER = re.compile(r"(^|\s)[-+]?\d+(\.\d*)?(e[-+]?\d+)?$", re.IGNORECASE)


def limit_text(record: Mapping[str, Any]) -> str:
    """The expectation of a record. Only a bare number still needs its unit; an expectation in words, or one that names the unit itself,
    is complete. ``limitText`` of the viewer does the same."""
    expected, units = str(record["expected"]), str(record["units"])
    return f"{expected} {units}" if units != "n/a" and _ENDS_WITH_A_NUMBER.search(expected) else expected


def unit_text(units: str) -> str:
    """A unit as it follows a measured value. "n/a" is none: there the value is a word."""
    return "" if units == "n/a" else f" {units}"


def is_problem(verdict: Verdict) -> bool:
    return verdict is not Verdict.PASS


# --------------------------------------------------------------------------- JSON
def json_safe(value: Any, digits: int = 9) -> Any:
    """Convert to plain JSON types, deterministically.

    Floats keep ``digits`` significant digits so reports are byte-identical
    between runs. Non-finite floats become strings: a NaN must stay visible in a
    report, not turn into ``null`` or break JSON parsers.
    """
    if value is None or isinstance(value, (bool, str)):
        return str(value) if isinstance(value, enum.Enum) else value
    if isinstance(value, enum.Enum):
        return value.value
    if hasattr(value, "tolist") and hasattr(value, "dtype"):  # numpy array or scalar
        return json_safe(value.tolist(), digits)
    if isinstance(value, int):
        return value
    if isinstance(value, float):
        if math.isnan(value):
            return "NaN"
        if math.isinf(value):
            return "Infinity" if value > 0 else "-Infinity"
        rounded = float(f"{value:.{digits}g}")
        return 0.0 if rounded == 0 else rounded  # no negative zero
    if isinstance(value, Mapping):
        return {str(k): json_safe(v, digits) for k, v in value.items()}
    if isinstance(value, (set, frozenset)):
        return [json_safe(v, digits) for v in sorted(value, key=str)]
    if isinstance(value, Sequence) or hasattr(value, "__iter__"):
        return [json_safe(v, digits) for v in value]
    raise TypeError(f"cannot put {type(value).__name__} into a report")


# ------------------------------------------------------------------------ records
@dataclass(frozen=True)
class Record:
    """One verified statement about one component in one clip."""

    id: str
    check: str                     # check family, e.g. "contacts"
    item: str                      # name of the configured item, e.g. "staff_grip"
    code: str                      # key of CODES, or "OK" for PASS
    verdict: Verdict
    severity: str
    clip: str
    component: str
    related: tuple[str, ...]       # other components involved (pairs, clusters)
    time_s: float | None           # exact time of the reported value
    frame: int | None              # nearest frame, 0-based
    frame_exact: float | None      # time_s * fps, may be fractional at keyframes
    time_note: str                 # why there is no time, when time_s is None
    interval_s: tuple[float, float] | None
    measured: float | int | str
    expected: str
    threshold: float | None
    units: str
    message: str
    evidence: Mapping[str, Any]
    confidence: str
    limitations: tuple[str, ...]
    answers: tuple[str, ...]       # questions this result decides, that of the finding itself first; empty: all that were asked about it

    def to_dict(self) -> dict[str, Any]:
        return json_safe({
            "id": self.id, "check": self.check, "item": self.item, "code": self.code,
            "verdict": self.verdict.value, "severity": self.severity, "clip": self.clip,
            "component": self.component, "related": list(self.related), "time_s": self.time_s,
            "frame": self.frame, "frame_exact": self.frame_exact, "time_note": self.time_note,
            "interval_s": list(self.interval_s) if self.interval_s else None, "measured": self.measured,
            "expected": self.expected, "threshold": self.threshold, "units": self.units,
            "message": self.message, "evidence": dict(self.evidence), "confidence": self.confidence,
            "limitations": list(self.limitations), "answers": list(self.answers),
        })


@dataclass(frozen=True)
class Observation:
    """Something worth seeing that is not a verdict: a footfall, a pulse peak ..."""

    kind: str
    clip: str
    component: str
    time_s: float | None
    frame: int | None
    frame_exact: float | None
    value: float | int | str | None
    units: str
    detail: str

    def to_dict(self) -> dict[str, Any]:
        return json_safe(self.__dict__)


@dataclass(frozen=True)
class Series:
    """A measured curve. ``limit_low``/``limit_high`` are drawn as threshold lines."""

    family: str
    item: str
    clip: str
    component: str
    name: str
    times: list[float]
    values: list[float]
    units: str
    limit_low: float | None = None
    limit_high: float | None = None


@dataclass
class Recorder:
    """Collects records, observations and measurement tables of one audit."""

    fps: float = 30.0
    policy: Mapping[str, str] = field(default_factory=dict)
    records: list[Record] = field(default_factory=list)
    observations: list[Observation] = field(default_factory=list)
    measurements: dict[str, list[dict[str, Any]]] = field(default_factory=dict)
    series: list["Series"] = field(default_factory=list)      # graphs for the viewer, not part of the JSON report

    # -- frames
    def frame_of(self, time_s: float | None) -> tuple[int | None, float | None]:
        if time_s is None:
            return None, None
        exact = float(time_s) * self.fps
        return int(math.floor(exact + 0.5)), exact

    # -- problems
    def add(self, *, check: str, item: str, code: str, clip: str, component: str, measured: Any, expected: str,
            units: str, message: str, evidence: Mapping[str, Any], limitations: Iterable[str],
            confidence: str = "high", related: Iterable[str] = (), time_s: float | None = None, time_note: str = "",
            interval_s: tuple[float, float] | None = None, threshold: float | None = None,
            severity: str | None = None, answers: Iterable[str] = ()) -> Record:
        """Record a problem. The verdict follows from ``code`` and the config policy. ``answers`` names further questions that
        were decided on the way and are fine; what the finding itself is about comes first in the record."""
        if code not in CODES:
            raise ValueError(f"unknown finding code {code!r}")
        info = CODES[code]
        verdict = info.verdict
        override = self.policy.get(code)
        if override is not None and verdict in (Verdict.FAIL, Verdict.WARN):
            verdict = Verdict(override)
        return self._append(check=check, item=item, code=code, verdict=verdict,
                            severity=severity or info.severity, clip=clip, component=component, related=related,
                            time_s=time_s, time_note=time_note, interval_s=interval_s, measured=measured,
                            expected=expected, threshold=threshold, units=units, message=message, evidence=evidence,
                            confidence=confidence, limitations=limitations,
                            answers=(narrowed(question_of(code), evidence), *answers))

    # -- passes
    def ok(self, *, check: str, item: str, clip: str, component: str, measured: Any, expected: str, units: str,
           message: str, evidence: Mapping[str, Any], limitations: Iterable[str], confidence: str = "high",
           related: Iterable[str] = (), time_s: float | None = None, time_note: str = "",
           threshold: float | None = None, answers: Iterable[str] = ()) -> Record:
        """Record that something was measured and is within its limit. ``answers``: which questions that decides, none = all that
        were asked."""
        return self._append(check=check, item=item, code=OK, verdict=Verdict.PASS, severity="info", clip=clip,
                            component=component, related=related, time_s=time_s, time_note=time_note,
                            interval_s=None, measured=measured, expected=expected, threshold=threshold, units=units,
                            message=message, evidence=evidence, confidence=confidence, limitations=limitations,
                            answers=[narrowed(question, evidence) for question in answers])

    def _append(self, **kw: Any) -> Record:
        for name in ("check", "item", "clip", "component", "expected", "units", "message"):
            if not isinstance(kw[name], str) or not kw[name].strip():
                raise ValueError(f"record field {name!r} must be a non-empty string (code {kw['code']})")
        if kw["measured"] is None:
            raise ValueError(f"record without a measured value (code {kw['code']})")
        if kw["verdict"] is Verdict.PASS and isinstance(kw["measured"], numbers.Real) and not math.isfinite(kw["measured"]):
            raise ValueError(f"a PASS cannot rest on the measured value {kw['measured']}")
        if not kw["evidence"]:
            raise ValueError(f"record without evidence (code {kw['code']})")
        if isinstance(kw["limitations"], str):
            raise ValueError("limitations must be a sequence of strings, not one string")
        kw["limitations"] = tuple(kw["limitations"])
        if not kw["limitations"]:
            raise ValueError(f"record without limitations (code {kw['code']})")
        if kw["severity"] not in SEVERITIES or kw["confidence"] not in CONFIDENCES:
            raise ValueError(f"bad severity/confidence {kw['severity']!r}/{kw['confidence']!r}")
        if kw["time_s"] is None and not kw["time_note"]:
            raise ValueError(f"record needs time_s, or time_note saying why there is none (code {kw['code']})")
        if kw["time_s"] is not None:
            kw["time_s"] = float(kw["time_s"])
            if not math.isfinite(kw["time_s"]):
                raise ValueError("time_s must be finite")
        kw["related"] = tuple(kw["related"])
        kw["answers"] = tuple(dict.fromkeys(kw["answers"]))
        if kw["interval_s"] is not None:
            kw["interval_s"] = (float(kw["interval_s"][0]), float(kw["interval_s"][1]))
        kw["evidence"] = json_safe(kw["evidence"])
        kw["measured"] = json_safe(kw["measured"])
        frame, exact = self.frame_of(kw["time_s"])
        record = Record(id=f"R{len(self.records) + 1:05d}", frame=frame, frame_exact=exact, **kw)
        self.records.append(record)
        return record

    # -- context
    def observe(self, *, kind: str, clip: str, component: str, detail: str, time_s: float | None = None,
                value: Any = None, units: str = "") -> None:
        frame, exact = self.frame_of(time_s)
        self.observations.append(Observation(kind, clip, component, None if time_s is None else float(time_s), frame,
                                             exact, json_safe(value), units, detail))

    def measure(self, section: str, row: Mapping[str, Any]) -> None:
        self.measurements.setdefault(section, []).append(json_safe(row))

    def add_series(self, *, family: str, item: str, clip: str, component: str, name: str, times: Any, values: Any,
                   units: str, limit_low: float | None = None, limit_high: float | None = None) -> None:
        """Keep a curve over time so the viewer can plot what a check measured."""
        times, values = [float(t) for t in times], [float(v) for v in values]
        if len(times) != len(values):
            raise ValueError(f"series {name!r}: {len(times)} times but {len(values)} values")
        self.series.append(Series(family, item, clip, component, name, times, values, units, limit_low, limit_high))

    # -- summary
    def counts(self) -> dict[str, int]:
        out = {v.value: 0 for v in Verdict}
        for record in self.records:
            out[record.verdict.value] += 1
        return out

    def overall(self) -> Verdict:
        return overall_verdict(r.verdict for r in self.records)


def overall_verdict(verdicts: Iterable[Verdict]) -> Verdict:
    present = set(verdicts)
    if not present:
        return Verdict.UNKNOWN  # nothing was verified
    return next(v for v in PRECEDENCE if v in present)
