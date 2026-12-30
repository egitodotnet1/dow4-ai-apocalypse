"""The audit configuration: strict loading, defaults, cross-reference checks.

A misspelled key, a duplicate key, a wrong type or a reference to a component
that is not defined is an error. Silently ignoring any of these would switch a
check off while the report still looks complete.

Keys starting with an underscore (``_comment``, ``_todo``) are free-form notes.

All lengths are in model units (metres in a conforming glTF), all angles in
degrees, all times in seconds. Nothing is scaled behind your back.
"""
from __future__ import annotations

import dataclasses
import json
import math
import re
import types
import typing
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Literal, Optional, Union

from .records import CODES, Verdict

SCHEMA_ID = "glb-motion-audit/config@1"

Vec3 = tuple[float, float, float]


class ConfigError(ValueError):
    """The configuration file is wrong. ``pointer`` says where."""

    def __init__(self, pointer: str, message: str):
        super().__init__(f"{pointer or '/'}: {message}")
        self.pointer = pointer
        self.reason = message


def opt(default: Any, doc: str) -> Any:
    if isinstance(default, (list, dict)) or dataclasses.is_dataclass(default):
        return field(default_factory=lambda: type(default)() if not default else default, metadata={"doc": doc})
    return field(default=default, metadata={"doc": doc})


def req(doc: str) -> Any:
    return field(metadata={"doc": doc})


# ============================================================ small value types
@dataclass(frozen=True)
class NodeSelector:
    """Picks nodes. A plain string means an exact node name. A regular expression is searched anywhere in the name, so begin
    it with ^ and end it with $ to match whole names: "Arm_1" as an expression also finds Arm_10. A path names all nodes from the
    root down, with / between them. Brothers of the same name, also roots of several scenes, are numbered in the order of the file:
    Root/Eye[1], Root/Eye[2]. Without the numbers a path is enough as long as only one node of the shown scene fits it, otherwise
    the report lists the numbered ones; so does "inspect --json"."""

    name: Optional[str] = None
    regex: Optional[str] = None
    index: Optional[int] = None
    path: Optional[str] = None

    @classmethod
    def from_json(cls, data: Any, ptr: str) -> "NodeSelector":
        if isinstance(data, str):
            if not data:
                raise ConfigError(ptr, "empty node name")
            return cls(name=data)
        if not isinstance(data, dict):
            raise ConfigError(ptr, "a node selector is a name or an object with one of name, regex, index, path")
        keys = [k for k in data if not k.startswith("_")]
        if len(keys) != 1 or keys[0] not in ("name", "regex", "index", "path"):
            raise ConfigError(ptr, f"exactly one of name, regex, index, path is required, got {sorted(keys)}")
        key, value = keys[0], data[keys[0]]
        if key == "index":
            if isinstance(value, bool) or not isinstance(value, int) or value < 0:
                raise ConfigError(f"{ptr}/index", "must be a non-negative integer")
        elif not isinstance(value, str) or not value:
            raise ConfigError(f"{ptr}/{key}", "must be a non-empty string")
        if key == "regex":
            try:
                re.compile(value)
            except (re.error, OverflowError, RecursionError) as exc:
                raise ConfigError(f"{ptr}/regex", f"invalid regular expression: {exc}") from exc
        return cls(**{key: value})

    def to_json(self) -> Any:
        if self.name is not None:
            return self.name
        return {k: v for k, v in dataclasses.asdict(self).items() if v is not None}

    def __str__(self) -> str:
        if self.name is not None:
            return self.name
        if self.regex is not None:
            return f"/{self.regex}/"
        return f"node#{self.index}" if self.index is not None else str(self.path)


@dataclass(frozen=True)
class ClipSelection:
    """``"*"`` (every clip listed under "clips" that exists) or a list of clip names."""

    names: Optional[tuple[str, ...]] = None

    @classmethod
    def from_json(cls, data: Any, ptr: str) -> "ClipSelection":
        if data == "*":
            return cls(None)
        if isinstance(data, list) and data and all(isinstance(x, str) and x for x in data):
            if len(set(data)) != len(data):
                raise ConfigError(ptr, "duplicate clip name")
            return cls(tuple(data))
        raise ConfigError(ptr, 'must be "*" or a non-empty list of clip names')

    def to_json(self) -> Any:
        return "*" if self.names is None else list(self.names)


@dataclass(frozen=True)
class Range:
    """A closed interval. Either end may be left out, not both."""

    min: Optional[float] = None
    max: Optional[float] = None

    def check(self, ptr: str) -> None:
        if self.min is None and self.max is None:
            raise ConfigError(ptr, "needs min, max or both")
        if self.min is not None and self.max is not None and self.min > self.max:
            raise ConfigError(ptr, "min is larger than max")

    def contains(self, value: float) -> bool:
        """Limits are inclusive. Files store 32-bit numbers, so 1.2 s may arrive as 1.20000005."""
        slack = 1e-6 * (1.0 + abs(value))
        return (self.min is None or value >= self.min - slack) and (self.max is None or value <= self.max + slack)

    def __str__(self) -> str:
        if self.min is None:
            return f"<= {self.max:g}"
        if self.max is None:
            return f">= {self.min:g}"
        return f"{self.min:g} .. {self.max:g}"


@dataclass(frozen=True)
class Count:
    """An exact count, or a minimum and/or maximum."""

    exact: Optional[int] = None
    min: Optional[int] = None
    max: Optional[int] = None

    def check(self, ptr: str) -> None:
        if self.exact is None and self.min is None and self.max is None:
            raise ConfigError(ptr, "needs exact, min or max")
        if self.exact is not None and (self.min is not None or self.max is not None):
            raise ConfigError(ptr, "exact excludes min and max")
        if any(v is not None and v < 0 for v in (self.exact, self.min, self.max)):
            raise ConfigError(ptr, "counts cannot be negative")
        if self.min is not None and self.max is not None and self.min > self.max:
            raise ConfigError(ptr, "min is larger than max")

    def less(self, missing: int) -> "Count":
        """What is left to ask for when so many are known to be absent."""
        fewer = lambda number: None if number is None else max(0, number - missing)
        return Count(fewer(self.exact), fewer(self.min), fewer(self.max))

    def contains(self, value: int) -> bool:
        if self.exact is not None:
            return value == self.exact
        return (self.min is None or value >= self.min) and (self.max is None or value <= self.max)

    def __str__(self) -> str:
        if self.exact is not None:
            return f"== {self.exact}"
        return str(Range(self.min, self.max))


@dataclass(frozen=True)
class Landmark:
    """A point that moves with the model: a node-local point, or mesh vertices.

    Give at most one of point, vertex, vertices. With none of them the landmark
    is the node origin. ``vertex``/``vertices`` follow morphing and skinning
    (several vertices: their centroid); ``point`` follows the node rigidly.
    """

    node: NodeSelector = req("the node the landmark belongs to")
    point: Optional[Vec3] = opt(None, "node-local coordinates")
    vertex: Optional[int] = opt(None, "index into the node's mesh vertices, primitives concatenated")
    vertices: Optional[list[int]] = opt(None, "several vertex indices, the landmark is their centroid")

    def check(self, ptr: str) -> None:
        given = [n for n in ("point", "vertex", "vertices") if getattr(self, n) is not None]
        if len(given) > 1:
            raise ConfigError(ptr, f"give only one of point, vertex, vertices (got {given})")
        for index in ([self.vertex] if self.vertex is not None else self.vertices or []):
            if index < 0:
                raise ConfigError(ptr, "vertex indices cannot be negative")
        if self.vertices is not None and not self.vertices:
            raise ConfigError(ptr, "vertices is empty")


@dataclass(frozen=True)
class Axis:
    """A line segment fixed to a node, from ``start`` to ``end`` in node-local coordinates."""

    node: NodeSelector = req("the node the segment belongs to")
    start: Vec3 = req("node-local start point")
    end: Vec3 = req("node-local end point")

    def check(self, ptr: str) -> None:
        if math.dist(self.start, self.end) < 1e-9:
            raise ConfigError(ptr, "start and end coincide, so there is no axis")


# ================================================================= model, clips
@dataclass(frozen=True)
class ModelSpec:
    length_unit: str = opt("m", "label used in reports, no conversion is applied; any word will do if the unit is not known")
    up: Vec3 = opt((0.0, 1.0, 0.0), "world up direction")
    forward: Vec3 = opt((0.0, 0.0, 1.0), "world direction the model faces")
    root: Optional[NodeSelector] = opt(None, "locomotion root; needed for root travel and facing checks")
    ground_height: float = opt(0.0, "height of the ground plane along up")

    def check(self, ptr: str) -> None:
        up, fwd = self.up, self.forward
        if not self.length_unit.strip():               # no record may do without a unit
            raise ConfigError(f"{ptr}/length_unit", 'is empty; write any word, such as "units", if the unit is not known')
        for name, vec in (("up", up), ("forward", fwd)):
            if abs(math.hypot(*vec) - 1.0) > 1e-6:
                raise ConfigError(f"{ptr}/{name}", "must be a unit vector")
        if abs(sum(a * b for a, b in zip(up, fwd))) > 1e-6:
            raise ConfigError(ptr, "up and forward must be perpendicular")


@dataclass(frozen=True)
class SamplingSpec:
    fps: float = opt(30.0, "uniform sampling rate; also defines frame numbers (frame = round(time * fps))")
    include_keyframes: bool = opt(True, "also sample every keyframe time exactly")
    subframes: int = opt(0, "extra samples between two neighbouring frames")

    def check(self, ptr: str) -> None:
        if not 0 < self.fps <= 1000:
            raise ConfigError(f"{ptr}/fps", "must be in (0, 1000]")
        if not 0 <= self.subframes <= 16:
            raise ConfigError(f"{ptr}/subframes", "must be 0 .. 16")


@dataclass(frozen=True)
class ComponentSpec:
    name: str = req("unique name used in every report")
    nodes: list[NodeSelector] = req("the nodes of the component, from its base to its tip")
    role: str = opt("", "free label such as arm, leg, jaw, weapon; shown in reports and the viewer")
    required: bool = opt(True, "a missing component is a FAIL. false: it may be missing, or not be shown. Then all that was asked about it is left "
                               "out, with the contacts, surfaces and expected channels that need a node of it. To it belong the nodes listed "
                               "here and those below them that a check calls by a path; one that a check calls by its plain name has to be "
                               "listed here as well. A component of which only some nodes are missing is damaged, which is always a FAIL")
    include_descendants: bool = opt(True, "also claim all nodes below, up to nodes another component names")
    may_overlap: bool = opt(False, "its nodes may be named by another component as well, such as a bolt that belongs to two parts")

    def check(self, ptr: str) -> None:
        if not self.nodes:
            raise ConfigError(f"{ptr}/nodes", "a component needs at least one node")


@dataclass(frozen=True)
class LocomotionSpec:
    mode: Literal["stationary", "in_place", "forward", "turning", "unspecified"] = req(
        "stationary: root and feet stay. in_place: feet step, root stays, planted feet slide back with the treadmill. "
        "forward: the root travels along a straight line. turning: the root yaws on its place. unspecified: measured, not judged; a walk on a "
        "curve whose root travels and turns fits none of the others and needs this")
    direction: Optional[Vec3] = opt(None, "horizontal unit vector of travel; default is model.forward")
    distance: Optional[float] = opt(None, "forward: expected net root travel along direction over the clip; negative for walking backwards")
    distance_tolerance: float = opt(0.05, "allowed deviation from distance")
    treadmill_speed: Optional[float] = opt(None, "in_place: speed at which planted feet move against direction; "
                                                 "default is to estimate it from the feet")
    treadmill_yaw_deg_per_s: Optional[float] = opt(None, "in_place: how fast the game turns the model while its root stays, "
                                                         "counter-clockwise seen from above is positive. Needs treadmill_speed: 0 for a "
                                                         "turn on the spot, otherwise it walks on a circle")
    yaw_change_deg: Optional[float] = opt(None, "turning: expected net yaw, counter-clockwise seen from above is positive")
    max_yaw_deviation_deg: float = opt(5.0, "largest allowed change of the facing, or for turning deviation from the expected one")
    max_tilt_deg: Optional[float] = opt(None, "largest allowed change of the lean, that is of the up direction of the root as seen from its "
                                              "heading; default is max_yaw_deviation_deg")
    max_root_deviation: float = opt(0.05, "largest horizontal distance between two positions of the root; for forward only sideways, "
                                          "that is across direction")
    max_height_change: Optional[float] = opt(None, "largest difference between two heights of the root; without it the height "
                                                   "is measured but not judged, because many models bob up and down")

    def check(self, ptr: str) -> None:
        if self.mode == "forward" and self.distance is None:
            raise ConfigError(ptr, "mode forward needs the expected distance")
        if self.distance == 0:
            raise ConfigError(f"{ptr}/distance", "0 is no travel; use in_place or stationary")
        if self.mode != "forward" and self.distance is not None:
            raise ConfigError(f"{ptr}/distance", "only meaningful for mode forward")
        if self.mode != "in_place" and self.treadmill_speed is not None:
            raise ConfigError(f"{ptr}/treadmill_speed", "only meaningful for mode in_place")
        if self.mode != "in_place" and self.treadmill_yaw_deg_per_s is not None:
            raise ConfigError(f"{ptr}/treadmill_yaw_deg_per_s", "only meaningful for mode in_place; if the root itself turns, use turning")
        if self.treadmill_yaw_deg_per_s is not None and self.treadmill_speed is None:
            raise ConfigError(ptr, "treadmill_yaw_deg_per_s needs treadmill_speed, because on a curve the speed cannot be estimated from the feet; "
                                   "for a turn on the spot it is 0")
        if self.mode == "turning" and self.yaw_change_deg is None:
            raise ConfigError(ptr, "mode turning needs the expected yaw_change_deg")
        if self.yaw_change_deg == 0:
            raise ConfigError(f"{ptr}/yaw_change_deg", "0 is no turn; use in_place or stationary")
        if self.mode != "turning" and self.yaw_change_deg is not None:
            raise ConfigError(f"{ptr}/yaw_change_deg", "only meaningful for mode turning")
        if self.direction is not None and abs(math.hypot(*self.direction) - 1.0) > 1e-6:
            raise ConfigError(f"{ptr}/direction", "must be a unit vector")


@dataclass(frozen=True)
class ExpectedChannel:
    node: NodeSelector = req("animated node")
    path: Literal["translation", "rotation", "scale", "weights"] = req("animated property")


@dataclass(frozen=True)
class ClipSpec:
    name: str = req("animation name as stored in the GLB")
    required: bool = opt(True, "a missing clip is a FAIL. false: it may be missing, then all that was asked about it is left out")
    loop: bool = opt(False, "the clip must loop: last pose equals first pose, apart from declared root travel")
    duration_s: Optional[Range] = opt(None, "allowed clip duration. A clip of 0 s fails, also with only a max, unless one of the limits is "
                                            "exactly 0: {\"min\": 0, \"max\": 0} asks for a pose")
    locomotion: Optional[LocomotionSpec] = opt(None, "what the root should do in this clip")
    expected_channels: list[ExpectedChannel] = opt([], "channels that must exist in this clip")


# ==================================================================== A. motion
@dataclass(frozen=True)
class AllowedRelation:
    components: list[str] = req("two or more components; the permission applies to each pair of them")
    relations: list[Literal["duplicated", "mirrored", "synchronized", "phase_shifted"]] = req(
        "relations that are intended for these components; duplicated also covers equal curves on mirrored mounts")
    clips: ClipSelection = opt(ClipSelection(), "clips in which the relation is intended")


@dataclass(frozen=True)
class IndependentMotionItem:
    name: str = req("name of this check")
    components: list[str] = req("components to compare")
    clips: ClipSelection = opt(ClipSelection(), "clips to analyse")
    expect: Literal["independent", "moving", "frozen"] = opt(
        "independent", "independent: every component moves on its own and no pair shares its motion. moving: every "
                       "component moves on its own, shared motion is only observed. frozen: none moves on its own, nor does a surface on it "
                       "deform unless it is examined under surfaces")
    min_rotation_deg: float = opt(1.0, "own rotation range that counts as motion")
    min_translation: float = opt(0.002, "own translation range that counts as motion")
    min_scale: float = opt(0.01, "own scale range that counts as motion")
    min_deformation: float = opt(0.001, "vertex displacement range by morphing that counts as motion")
    similarity: float = opt(0.995, "shape similarity (0..1) of two motions from which they count as shared")
    amplitude_tolerance: float = opt(0.05, "relative amplitude difference up to which shared motion counts as equal")
    allowed_relations: list[AllowedRelation] = opt([], "shared motion that is intended")
    flag_phase_shifted: bool = opt(False, "also report copies that run with a time offset of more than one frame or key step. With a smaller "
                                          "one they count as synchronized anyway")

    def check(self, ptr: str) -> None:
        if not self.components:
            raise ConfigError(f"{ptr}/components", "needs at least one component")
        if not 0.5 <= self.similarity <= 1.0:
            raise ConfigError(f"{ptr}/similarity", "must be 0.5 .. 1")


# ================================================================== B. surfaces
@dataclass(frozen=True)
class Probe:
    """Which vertices must move. Default: whichever vertex of the surface moves most."""

    vertices: Optional[list[int]] = opt(None, "vertex indices of the mesh, primitives concatenated")
    nearest_to: Optional[Vec3] = opt(None, "mesh-local point; the closest base vertex is watched")

    def check(self, ptr: str) -> None:
        if (self.vertices is None) == (self.nearest_to is None):
            raise ConfigError(ptr, "give either vertices or nearest_to")
        if self.vertices is not None and (not self.vertices or min(self.vertices) < 0):
            raise ConfigError(f"{ptr}/vertices", "needs non-negative vertex indices")


@dataclass(frozen=True)
class SyncSpec:
    mode: Literal["forbid", "allow", "require"] = opt(
        "forbid", "forbid: surfaces pulsating in unison are a FAIL. allow: only observed. require: all must be in unison")
    max_cluster_size: Optional[int] = opt(None, "forbid: largest group in unison that is tolerated. Default: as many as chance explains. "
                                                "With 24 random phases several pairs meet, so a pair is only reported if it is closer "
                                                "than that, like a copy. If all pulses begin on whole frames or key steps, equal beginnings "
                                                "are chance as well. 1 forbids every pair")
    phase_tolerance_deg: float = opt(8.0, "phase difference up to which two pulses of equal period are in unison")

    def check(self, ptr: str) -> None:
        if self.max_cluster_size is not None and self.max_cluster_size < 1:
            raise ConfigError(f"{ptr}/max_cluster_size", "must be at least 1")
        if not 0 < self.phase_tolerance_deg < 90:
            raise ConfigError(f"{ptr}/phase_tolerance_deg", "must be between 0 and 90")


@dataclass(frozen=True)
class SurfaceItem:
    name: str = req("name of the group, for example eyes")
    nodes: list[NodeSelector] = req("selectors whose matches form the group; matches without a mesh do not count. One that is named, not "
                                    "found by a regex, has to be there")
    unit: Literal["node", "target"] = opt(
        "node", "node: every matched node is one surface. target: every morph target of the matched nodes is one "
                "surface (for example one mesh with a shape key per eye)")
    targets: Optional[list[NodeSelector]] = opt(None, "unit target: the morph targets that are surfaces, by name, regex or index; default "
                                                      "is every target of the matched nodes. Each node that is named under nodes has to have "
                                                      "each target that is named here. The report lists animated targets that are left over")
    count: Optional[Count] = opt(None, "expected number of surfaces. Those that are named under nodes and belong to an optional component that "
                                       "is absent are not asked for, so they are taken off")
    clips: ClipSelection = opt(ClipSelection(), "clips to analyse")
    probe: Optional[Probe] = opt(None, "vertices that must move; default is the most mobile vertex")
    displacement: Range = opt(Range(min=0.001), "allowed peak-to-peak displacement of the watched vertices")
    min_weight_change: float = opt(0.01, "weight range from which a morph weight counts as animated")
    require_pulse: bool = opt(True, "the displacement must rise and fall repeatedly")
    min_peaks: int = opt(1, "fewest peaks per clip")
    period_s: Optional[Range] = opt(None, "allowed pulse period; two peaks in a row may not be farther apart than max either")
    sync: SyncSpec = opt(SyncSpec(), "how pulsating in unison is judged")

    def check(self, ptr: str) -> None:
        if not self.nodes:
            raise ConfigError(f"{ptr}/nodes", "needs at least one selector")
        if self.min_peaks < 1:
            raise ConfigError(f"{ptr}/min_peaks", "must be at least 1")
        if self.targets is not None:
            if self.unit != "target":
                raise ConfigError(f"{ptr}/targets", "only meaningful for unit target")
            if not self.targets or any(t.path is not None for t in self.targets):
                raise ConfigError(f"{ptr}/targets", "needs at least one name, regex or index")


# ================================================================== C. contacts
@dataclass(frozen=True)
class JointContact:
    """Two landmarks that must coincide: hinges, ball joints, necks, ankles."""

    type: Literal["joint"] = req('"joint"')
    name: str = req("name of this check")
    component: str = req("component to blame when the joint opens")
    a: Landmark = req("landmark on the supporting part")
    b: Landmark = req("landmark on the attached part")
    max_gap: float = req("largest allowed distance")
    other: Optional[str] = opt(None, "the component on the other side")
    clips: ClipSelection = opt(ClipSelection(), "clips to analyse")


@dataclass(frozen=True)
class GripContact:
    """A hand that holds a shaft. Sideways separation and sliding along the shaft are judged separately."""

    type: Literal["grip"] = req('"grip"')
    name: str = req("name of this check")
    component: str = req("the held object")
    hand: Landmark = req("centre of the grip")
    shaft: Axis = req("centre line of the held object")
    max_gap: float = req("largest allowed distance between the grip centre and the shaft line")
    max_slip: float = req("largest allowed movement of the grip centre along the shaft, or distance from grip_at")
    grip_at: Optional[float] = opt(None, "expected position of the grip along the shaft, measured from start as a length in the world, "
                                         "not in the units of start and end; without it only changes "
                                         "of the position are judged, not where the object is held")
    max_swivel_deg: Optional[float] = opt(None, "largest allowed angle between two directions of the shaft as seen from the hand; without "
                                                "it the turn is told but not judged")
    other: Optional[str] = opt(None, "the component that holds the object")
    clips: ClipSelection = opt(ClipSelection(), "clips to analyse")


@dataclass(frozen=True)
class SliderContact:
    """A rod in a sleeve: a piston, a telescope, a shock absorber."""

    type: Literal["slider"] = req('"slider"')
    name: str = req("name of this check")
    component: str = req("component to blame, usually the rod")
    rod: Axis = req("start = outer end, end = the tip that must stay inside")
    socket: Axis = req("start = closed bottom, end = open mouth")
    min_insertion: float = req("the rod tip must stay at least this deep behind the mouth")
    max_lateral: float = req("largest distance of the rod tip from the socket axis")
    max_insertion: Optional[float] = opt(None, "deepest allowed position of the tip; default is the socket length")
    max_angle_deg: float = opt(3.0, "largest angle between rod and socket axis")
    other: Optional[str] = opt(None, "the component that contains the socket")
    clips: ClipSelection = opt(ClipSelection(), "clips to analyse")


@dataclass(frozen=True)
class RigidContact:
    """A part that must not move against its carrier at all."""

    type: Literal["rigid"] = req('"rigid"')
    name: str = req("name of this check")
    component: str = req("the attached component")
    carrier: NodeSelector = req("node that carries the part")
    part: NodeSelector = req("node of the part")
    max_translation: float = req("largest change of the relative position")
    max_rotation_deg: float = req("largest change of the relative orientation")
    other: Optional[str] = opt(None, "the component on the other side")
    clips: ClipSelection = opt(ClipSelection(), "clips to analyse")


Contact = Union[JointContact, GripContact, SliderContact, RigidContact]


# ================================================================ D. locomotion
@dataclass(frozen=True)
class FootSpec:
    component: str = req("the foot component")
    heel: Landmark = req("ground contact point at the heel")
    toe: Landmark = req("ground contact point at the toe")
    extra: list[Landmark] = opt([], "more ground contact points")


@dataclass(frozen=True)
class GaitItem:
    name: str = req("name of this check")
    feet: list[FootSpec] = req("the feet; for stride symmetry list left and right as neighbours")
    clips: ClipSelection = opt(ClipSelection(), "clips to analyse")
    contact_height: float = opt(0.015, "a landmark at or below this height above ground counts as touching")
    max_slide: float = opt(0.02, "largest horizontal movement of a planted foot relative to the ground")
    max_heel_drift: float = opt(0.02, "largest horizontal movement of a grounded heel while the toe stays put")
    max_penetration: float = opt(0.01, "largest depth below the ground")
    max_float: float = opt(0.02, "largest clearance of a foot that should be planted. A foot that never rises above it, or above "
                                 "contact_height if that is more, between two contacts was not lifted")
    planted: dict[str, dict[str, list[tuple[float, float]]]] = opt(
        {}, "clip name -> foot component -> list of [start, end] seconds in which the foot must be planted; "
            "without it planted phases are detected from the motion. An empty list says that the foot is not meant to stand in this clip")
    require_support: bool = opt(True, "at least one foot must touch the ground at any time")
    max_asymmetry: float = opt(0.15, "largest relative difference of stride length or stance time between feet")

    def check(self, ptr: str) -> None:
        if not self.feet:
            raise ConfigError(f"{ptr}/feet", "needs at least one foot")
        for clip, feet in self.planted.items():
            for foot, spans in feet.items():
                for i, (t0, t1) in enumerate(spans):
                    if not 0 <= t0 < t1:
                        raise ConfigError(f"{ptr}/planted/{clip}/{foot}/{i}", "needs 0 <= start < end")


@dataclass(frozen=True)
class LoopSpec:
    """Applied to every clip whose ``loop`` is true."""

    enabled: bool = opt(True, "compare first and last pose of looping clips")
    max_rotation_deg: float = opt(1.0, "largest rotation mismatch of any node")
    max_translation: float = opt(0.005, "largest translation mismatch of any node; declared root travel is excluded")
    max_scale: float = opt(0.01, "largest scale mismatch of any node")
    max_weight: float = opt(0.02, "largest morph weight mismatch")
    max_velocity_ratio: float = opt(6.0, "speed change at the seam relative to the largest one inside the clip")
    max_world_shift: float = opt(0.05, "largest distance by which any point of the model misses its place at the seam although every single "
                                       "node stays within its limit: the small errors of a long chain add up; declared root travel is excluded")
    ignore: list[NodeSelector] = opt([], "nodes that need not loop, for example a freely spinning wheel")


@dataclass(frozen=True)
class RotationContinuitySpec:
    enabled: bool = opt(True, "look for sudden rotation jumps on every animated node")
    clips: ClipSelection = opt(ClipSelection(), "clips to analyse")
    max_step_deg: float = opt(40.0, "largest rotation between two neighbouring frames")
    min_spike_deg: float = opt(10.0, "smaller steps are never called a spike")
    spike_ratio: float = opt(8.0, "a step this many times larger than the median of the ten steps around it is a spike")
    ignore: list[NodeSelector] = opt([], "nodes that jump on purpose, for example a stepping gear")


# ================================================================== E. clipping
@dataclass(frozen=True)
class ClippingItem:
    name: str = req("name of this check")
    components: list[str] = opt([], "every pair of these components is examined")
    pairs: list[tuple[str, str]] = opt([], "additional pairs")
    clips: ClipSelection = opt(ClipSelection(), "clips to analyse")
    intentional_overlap: list[tuple[str, str]] = opt([], "pairs that overlap by design, such as a rod in its sleeve. If some of their nodes "
                                                         "overlap in the rest pose already and also in one of the examined clips, as at "
                                                         "a shoulder, only these are meant, in every clip: a hand that goes through the "
                                                         "body is still reported")
    proximity: float = opt(0.01, "a gap below this is reported as ordinary proximity")
    frame_step: int = opt(1, "examine every n-th frame")
    max_triangle_pairs: int = opt(20_000_000, "most triangle pairs compared per pair of components and clip; if more would be "
                                              "needed the result is UNKNOWN")

    def check(self, ptr: str) -> None:
        if len(self.components) < 2 and not self.pairs:
            raise ConfigError(ptr, "needs two components or at least one pair")
        if len(set(self.components)) < len(self.components):
            raise ConfigError(f"{ptr}/components", "duplicate component")
        if self.frame_step < 1:
            raise ConfigError(f"{ptr}/frame_step", "must be at least 1")


# ======================================================================= whole
@dataclass(frozen=True)
class ChecksSpec:
    independent_motion: list[IndependentMotionItem] = opt([], "A. independent motion")
    surfaces: list[SurfaceItem] = opt([], "B. living and pulsating surfaces")
    contacts: list[Contact] = opt([], "C. mechanical contact")
    locomotion: list[GaitItem] = opt([], "D. feet and ground")
    loops: LoopSpec = opt(LoopSpec(), "D. loop seams")
    rotation_continuity: RotationContinuitySpec = opt(RotationContinuitySpec(), "D. sudden rotations")
    clipping: list[ClippingItem] = opt([], "E. geometry and clipping")


@dataclass(frozen=True)
class AuditConfig:
    schema: Literal["glb-motion-audit/config@1"] = req("format version of this file")
    clips: list[ClipSpec] = req("the animation clips and what is expected of them")
    components: list[ComponentSpec] = opt([], "the named parts of the model")
    title: str = opt("", "shown in reports")
    model: ModelSpec = opt(ModelSpec(), "orientation, root node and ground")
    sampling: SamplingSpec = opt(SamplingSpec(), "time sampling")
    checks: ChecksSpec = opt(ChecksSpec(), "what to verify")
    policy: dict[str, Literal["FAIL", "WARN"]] = opt(
        {}, "finding code -> verdict, to escalate or relax FAIL/WARN codes; UNKNOWN and UNSUPPORTED cannot be changed")

    def check(self, ptr: str) -> None:
        _check_references(self, ptr)

    def component(self, name: str) -> ComponentSpec:
        return next(c for c in self.components if c.name == name)

    def clip(self, name: str) -> ClipSpec | None:
        return next((c for c in self.clips if c.name == name), None)


# ============================================================ cross references
def _unique(names: list[str], ptr: str, what: str) -> None:
    seen: set[str] = set()
    for i, name in enumerate(names):
        if not name.strip():
            raise ConfigError(f"{ptr}/{i}/name", "empty name")
        if name in seen:
            raise ConfigError(f"{ptr}/{i}/name", f"duplicate {what} {name!r}")
        seen.add(name)


def _check_references(cfg: AuditConfig, ptr: str) -> None:
    if not cfg.clips:
        raise ConfigError(f"{ptr}/clips", "list at least one clip, otherwise nothing can be verified")
    _unique([c.name for c in cfg.clips], f"{ptr}/clips", "clip")
    _unique([c.name for c in cfg.components], f"{ptr}/components", "component")
    components = {c.name for c in cfg.components}
    clips = {c.name for c in cfg.clips}
    checks = f"{ptr}/checks"

    def need_components(names: typing.Iterable[str], where: str) -> None:
        for name in names:
            if name not in components:
                raise ConfigError(where, f"unknown component {name!r}")

    def need_clips(selection: ClipSelection, where: str) -> None:
        for name in selection.names or ():
            if name not in clips:
                raise ConfigError(where, f'unknown clip {name!r}; add it to "clips" first')

    lists = {
        "independent_motion": cfg.checks.independent_motion, "surfaces": cfg.checks.surfaces,
        "contacts": cfg.checks.contacts, "locomotion": cfg.checks.locomotion, "clipping": cfg.checks.clipping,
    }
    for family, items in lists.items():
        _unique([i.name for i in items], f"{checks}/{family}", "check name")
        for i, item in enumerate(items):
            need_clips(item.clips, f"{checks}/{family}/{i}/clips")
    for i, item in enumerate(cfg.checks.independent_motion):
        where = f"{checks}/independent_motion/{i}"
        need_components(item.components, f"{where}/components")
        if len(set(item.components)) != len(item.components):
            raise ConfigError(f"{where}/components", "duplicate component")
        for j, rel in enumerate(item.allowed_relations):
            if len(rel.components) < 2 or not rel.relations:
                raise ConfigError(f"{where}/allowed_relations/{j}", "needs two components and at least one relation")
            for name in rel.components:
                if name not in item.components:
                    raise ConfigError(f"{where}/allowed_relations/{j}", f"{name!r} is not part of this check")
            need_clips(rel.clips, f"{where}/allowed_relations/{j}/clips")
    for i, item in enumerate(cfg.checks.contacts):
        need_components([item.component] + ([item.other] if item.other else []), f"{checks}/contacts/{i}")
    for i, item in enumerate(cfg.checks.locomotion):
        where = f"{checks}/locomotion/{i}"
        feet = [f.component for f in item.feet]
        need_components(feet, f"{where}/feet")
        if len(set(feet)) != len(feet):
            raise ConfigError(f"{where}/feet", "duplicate foot")
        for clip, spans in item.planted.items():
            if clip not in clips:
                raise ConfigError(f"{where}/planted", f"unknown clip {clip!r}")
            if item.clips.names is not None and clip not in item.clips.names:
                raise ConfigError(f"{where}/planted/{clip}", "this check leaves the clip out, see its clips")
            for foot in spans:
                if foot not in feet:
                    raise ConfigError(f"{where}/planted/{clip}", f"{foot!r} is not one of the feet")
    for i, item in enumerate(cfg.checks.clipping):
        where = f"{checks}/clipping/{i}"
        need_components(item.components, f"{where}/components")
        for a, b in list(item.pairs) + list(item.intentional_overlap):
            need_components((a, b), where)
            if a == b:
                raise ConfigError(where, f"pair of {a!r} with itself")
    need_clips(cfg.checks.rotation_continuity.clips, f"{checks}/rotation_continuity/clips")
    needs_root = [c.name for c in cfg.clips if c.locomotion and c.locomotion.mode != "unspecified"]
    if needs_root and cfg.model.root is None:
        raise ConfigError(f"{ptr}/model/root", f"clips {needs_root} state a locomotion mode, so the root node is needed")
    for code in cfg.policy:
        if code not in CODES:
            raise ConfigError(f"{ptr}/policy/{code}", "unknown finding code")
        if CODES[code].verdict not in (Verdict.FAIL, Verdict.WARN):
            raise ConfigError(f"{ptr}/policy/{code}", f"{CODES[code].verdict} cannot be overridden")


# ============================================================== generic loader
_HINTS: dict[type, dict[str, Any]] = {}


def type_hints(cls: type) -> dict[str, Any]:
    if cls not in _HINTS:
        _HINTS[cls] = typing.get_type_hints(cls)
    return _HINTS[cls]


def _name(tp: Any) -> str:
    return getattr(tp, "__name__", str(tp))


def build(tp: Any, data: Any, ptr: str) -> Any:
    """Convert parsed JSON to the annotated type, or raise ConfigError."""
    if tp is Any:
        return data
    if isinstance(tp, type) and hasattr(tp, "from_json"):
        return tp.from_json(data, ptr)
    if dataclasses.is_dataclass(tp):
        return _build_dataclass(tp, data, ptr)
    origin, args = typing.get_origin(tp), typing.get_args(tp)
    if origin in (Union, types.UnionType):
        if type(None) in args:
            if data is None:
                return None
            args = tuple(a for a in args if a is not type(None))
            if len(args) == 1:
                return build(args[0], data, ptr)
        return _build_tagged(args, data, ptr)
    if origin is Literal:
        if data not in args or isinstance(data, bool):
            raise ConfigError(ptr, f"must be one of {', '.join(map(repr, args))}, got {data!r}")
        return data
    if origin is list:
        if not isinstance(data, list):
            raise ConfigError(ptr, "must be a list")
        return [build(args[0], v, f"{ptr}/{i}") for i, v in enumerate(data)]
    if origin is tuple:
        if not isinstance(data, list) or len(data) != len(args):
            raise ConfigError(ptr, f"must be a list of {len(args)} values")
        return tuple(build(a, v, f"{ptr}/{i}") for i, (a, v) in enumerate(zip(args, data)))
    if origin is dict:
        if not isinstance(data, dict):
            raise ConfigError(ptr, "must be an object")
        # Here the keys are names from the file, and those may start with an underscore too. Only a text is a comment.
        return {k: build(args[1], v, f"{ptr}/{k}") for k, v in data.items() if not (k.startswith("_") and isinstance(v, str))}
    if tp is bool:
        if not isinstance(data, bool):
            raise ConfigError(ptr, "must be true or false")
        return data
    if tp is int:
        if isinstance(data, bool) or not isinstance(data, int):
            raise ConfigError(ptr, "must be an integer")
        if abs(data) > 2 ** 53:
            raise ConfigError(ptr, "is too large")
        return data
    if tp is float:
        try:
            value = math.nan if isinstance(data, bool) or not isinstance(data, (int, float)) else float(data)
        except OverflowError:
            value = math.inf
        if not math.isfinite(value):
            raise ConfigError(ptr, "must be a finite number")
        return value
    if tp is str:
        if not isinstance(data, str):
            raise ConfigError(ptr, "must be a string")
        return data
    raise TypeError(f"config loader does not handle {tp!r}")


def _build_tagged(options: tuple[Any, ...], data: Any, ptr: str) -> Any:
    tags = {typing.get_args(type_hints(o)["type"])[0]: o for o in options}
    if not isinstance(data, dict) or not isinstance(data.get("type"), str) or data["type"] not in tags:
        raise ConfigError(f"{ptr}/type", f"must be one of {', '.join(map(repr, tags))}")
    return _build_dataclass(tags[data["type"]], data, ptr)


#: Fields that cannot sensibly be negative.
_NON_NEGATIVE = re.compile(r"^(max_|min_|proximity|contact_height|distance_tolerance|amplitude_tolerance|spike_ratio)")


def _build_dataclass(cls: type, data: Any, ptr: str) -> Any:
    if not isinstance(data, dict):
        raise ConfigError(ptr, f"must be an object ({_name(cls)})")
    fields = {f.name: f for f in dataclasses.fields(cls)}
    hints = type_hints(cls)
    unknown = [k for k in data if k not in fields and not k.startswith("_")]
    if unknown:
        raise ConfigError(f"{ptr}/{unknown[0]}", f"unknown key; allowed here: {', '.join(fields)}")
    values = {}
    for name, f in fields.items():
        if name in data:
            values[name] = build(hints[name], data[name], f"{ptr}/{name}")
            value = values[name]
            if isinstance(value, (int, float)) and not isinstance(value, bool) and value < 0 and _NON_NEGATIVE.match(name):
                raise ConfigError(f"{ptr}/{name}", "cannot be negative")
        elif f.default is dataclasses.MISSING and f.default_factory is dataclasses.MISSING:
            raise ConfigError(ptr, f"missing required key {name!r}")
    result = cls(**values)
    if hasattr(result, "check"):
        result.check(ptr)
    return result


def _no_duplicates(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
    out: dict[str, Any] = {}
    for key, value in pairs:
        if key in out:
            raise ConfigError("", f"key {key!r} occurs twice in the same object")
        out[key] = value
    return out


def _no_constants(token: str) -> Any:
    raise ConfigError("", f"{token} is not valid JSON")


def parse_config(text: str) -> AuditConfig:
    try:
        data = json.loads(text, object_pairs_hook=_no_duplicates, parse_constant=_no_constants)
    except ConfigError:
        raise
    except (ValueError, RecursionError) as exc:        # also a number with thousands of digits, or brackets nested thousands deep
        raise ConfigError("", f"not valid JSON: {exc}") from exc
    if not isinstance(data, dict):
        raise ConfigError("", "the configuration must be a JSON object")
    if data.get("schema") != SCHEMA_ID:
        raise ConfigError("/schema", f"must be {SCHEMA_ID!r}")
    return build(AuditConfig, data, "")


def load_config(path: str | Path) -> AuditConfig:
    try:
        text = Path(path).read_text(encoding="utf-8-sig")
    except (OSError, UnicodeDecodeError) as exc:
        raise ConfigError("", f"cannot read {path}: {exc}") from exc
    return parse_config(text)


def to_json(value: Any) -> Any:
    """The effective configuration, defaults included, for the report."""
    if hasattr(value, "to_json"):
        return value.to_json()
    if dataclasses.is_dataclass(value):
        return {f.name: to_json(getattr(value, f.name)) for f in dataclasses.fields(value)}
    if isinstance(value, dict):
        return {k: to_json(v) for k, v in value.items()}
    if isinstance(value, (list, tuple)):
        return [to_json(v) for v in value]
    return value
