"""Runs an audit: resolves names, runs the checks, and makes sure nothing is skipped.

Three rules live here because no single check can enforce them:

* A check that cannot run says so. ``AuditContext.attempt`` turns ``Blocked`` and
  any unexpected exception into UNKNOWN / UNSUPPORTED records.
* Every configured check owes results. :func:`obligations` derives from the
  configuration alone which (check, item, clip, component) results must exist;
  a missing one becomes a RESULT_MISSING record.
* What was not examined is listed. ``coverage`` names the check families that are
  not configured, the clips nobody asked about, the animated nodes that belong to
  no component and every animation channel that was not evaluated, harmless or not.
"""
from __future__ import annotations

import contextlib
import hashlib
import platform
import re
import sys
import traceback
from collections import Counter, OrderedDict
from dataclasses import dataclass, field, replace
from functools import cached_property
from pathlib import Path
from typing import Any, Callable, Iterable, Iterator, Mapping, NamedTuple, Sequence

import numpy as np

from . import __version__
from .config import AuditConfig, ClipSelection, ClipSpec, Count, Landmark, NodeSelector, SurfaceItem, to_json
from .interfaces import ChannelInfo, ClipInfo, GlbError, Issue, MeshGeometry, PoseTrack, SceneModel, TooLarge
from .mathx import quat_angle_deg
from .records import CODES, MODEL_SCOPE, Recorder, Verdict, json_safe

REPORT_SCHEMA = "glb-motion-audit/report@1"
FAMILIES = ("independent_motion", "surfaces", "contacts", "locomotion", "loops", "rotation_continuity", "clipping")
ROOT_ITEM = "root_motion"            # item name of root travel / facing records


class Blocked(Exception):
    """A check cannot be decided. Becomes an UNSUPPORTED or UNKNOWN record."""

    def __init__(self, message: str, *, unsupported: bool = False, evidence: Mapping[str, Any] | None = None,
                 limitation: str = "Nothing is known about this component in this clip."):
        super().__init__(message)
        self.unsupported = unsupported
        self.evidence = dict(evidence or {})
        self.limitation = limitation   # what is not known because of it


class Absent(Blocked):
    """Something belongs to an optional part that is not in the file, or not shown. That is allowed, so what needs it is left out and not
    unknown, see ``AuditContext.attempt``."""

    def __init__(self, message: str, part: str, evidence: Mapping[str, Any] | None = None):
        super().__init__(message, evidence=evidence)
        self.part = part                               # name of the optional component


class LeftOut(NamedTuple):
    """What nobody examined because an optional part is absent."""

    check: str
    item: str
    clip: str
    about: frozenset[str]                              # the parts a result would have named
    what: str                                          # what a reader has to know besides the item, may be empty


def clip_length(clip: ClipInfo) -> float | None:
    """Seconds, or None if a clip has channels, but no key of them can be read. Nobody knows then how long it lasts; it is no pose of 0 s."""
    return None if clip.channels and not any(len(c.key_times) for c in clip.channels) else clip.duration


@dataclass(frozen=True)
class ResolvedComponent:
    """A configured component, matched against the nodes of the file."""

    name: str
    role: str
    own: tuple[int, ...]               # explicitly selected nodes, in configuration order
    nodes: tuple[int, ...]             # own + claimed descendants, parents before children
    mesh_nodes: tuple[int, ...]        # those that carry a mesh
    anchor: int | None                 # nearest ancestor outside the component; None = scene root


@dataclass(frozen=True)
class Surface:
    """One member of a surface group."""

    name: str                          # node name, or "node/target" for unit = target
    node: int
    targets: tuple[int, ...] | None    # morph targets that belong to it; None = all


class SurfaceGroup(NamedTuple):
    members: list[Surface]
    without_mesh: list[str]            # nodes that match but have no mesh
    absent: list[tuple[str, str]]      # selector and why there is no surface for it


def _picks(selector: NodeSelector, index: int, target: str) -> bool:
    return selector.index == index or selector.name == target or selector.regex is not None and re.search(selector.regex, target) is not None


def belongs_to(node: NodeSelector, own: NodeSelector) -> bool:
    """Whether a node that is not in the file is the one that a component names with ``own``, or hangs below it. Only a path tells where a
    node hangs, and two paths have to agree from the root on: the eye of one head is not that of the other one."""
    if node == own:
        return True
    plain = lambda step: re.sub(r"\[\d+\]$", "", step)                      # without the number that tells brothers apart
    steps = node.path.split("/") if node.path is not None else [node.name] if node.name is not None else []
    if own.path is None:
        named = lambda name: own.name == name or own.regex is not None and re.search(own.regex, name) is not None
        return any(named(step) or named(plain(step)) for step in steps)
    theirs = own.path.split("/")
    if node.path is None:
        return node.name == plain(theirs[-1])
    return len(steps) >= len(theirs) and all(their in (step, plain(step)) for step, their in zip(steps, theirs))


class Head(NamedTuple):
    """A node whose morph targets are surfaces."""

    label: str
    by_name: bool                      # named literally, not found by a pattern
    targets: tuple[str, ...]
    lacking: list[NodeSelector]        # selectors that none of its targets fits


def _missing_targets(heads: list[Head], wanted: Sequence[NodeSelector]) -> list[tuple[str, str]]:
    """Morph targets that are named but not there, and why. A node that is named literally has to have each of them: a head that lost an eye is
    not excused by the other heads. Of the nodes that a pattern finds one is enough."""
    nowhere = [s for s in wanted if heads and all(s in h.lacking for h in heads)]
    out = []
    for h in heads:
        named = [s.name or f"target#{s.index}" for s in h.lacking if s.regex is None] if h.by_name else []
        out += [(f"{h.label}/{name}", f"the mesh of {h.label} has no such morph target") for name in named]
        if h.by_name and not named and (not h.targets or len(h.lacking) == len(wanted) > len(nowhere)):
            out.append((h.label, "none of the morph targets of its mesh belongs to the group" if h.targets else "its mesh has no morph targets"))
    by_name, somewhere = any(h.by_name for h in heads), any(h.targets for h in heads)
    return out + [(str(s), "no matched node has such a morph target") for s in nowhere if not by_name or s.regex is not None and somewhere]


# ===================================================================== context
@dataclass
class AuditContext:
    """Everything a check may use."""

    scene: SceneModel
    config: AuditConfig
    recorder: Recorder
    components: dict[str, ResolvedComponent] = field(default_factory=dict)
    unresolved: dict[str, str] = field(default_factory=dict)          # component name -> why
    remains: dict[str, tuple[int, ...]] = field(default_factory=dict)     # damaged component -> its nodes that are there
    absent: set[str] = field(default_factory=set)                     # optional components of which nothing is in the file, or nothing is shown
    left_out: list[LeftOut] = field(default_factory=list)             # what went with them
    fewer: dict[str, tuple[Count, Count]] = field(default_factory=dict)   # group of surfaces -> number configured, number asked for without them
    _claims: dict[int, str] = field(default_factory=dict)             # node -> component that names it
    _covers: dict[int, str] = field(default_factory=dict)             # node -> component that contains it
    _tracks: "OrderedDict[int, PoseTrack]" = field(default_factory=OrderedDict)
    track_budget_mb: float = 256.0
    full_sizes: dict[tuple[int, ...], float] = field(default_factory=dict)      # how large nodes are when they are not hidden
    clip_sizes: dict[int, np.ndarray] = field(default_factory=dict)             # clip -> (N,) the largest size of every node in it

    @cached_property
    def examined(self) -> frozenset[int]:
        """The nodes that are examined: those that are shown, and the joints of shown skinned meshes with all that carries them. These move the
        mesh wherever they hang."""
        inside = [n for n in self.scene.nodes if n.in_scene]
        joints = {j for n in inside if n.skin is not None and n.mesh is not None for j in self.scene.joints.get(n.skin, ())}
        return frozenset([*(n.index for n in inside), *(n for j in joints for n in (j, *self.scene.ancestors(j)))])

    # -- names -----------------------------------------------------------------
    def in_file(self, selector: NodeSelector) -> list[int]:
        """Nodes that match a selector, whether they are shown or not."""
        nodes = self.scene.nodes
        if selector.regex is not None:
            found = [n.index for n in nodes if re.search(selector.regex, n.name)]
        elif selector.index is not None:
            found = [selector.index] if selector.index < len(nodes) else []
        elif selector.path is not None:
            found = [n.index for n in nodes if n.path == selector.path] or [n.index for n in nodes if self._goes_by(n.index, selector.path)]
        else:
            found = self.scene.find_by_name(selector.name or "")
        return found

    def select(self, selector: NodeSelector) -> list[int]:
        """Nodes that are shown and match a selector. Raises Blocked when nothing or too much matches."""
        nodes, everywhere = self.scene.nodes, self.in_file(selector)
        found = [n for n in everywhere if n in self.examined]
        if not found:
            text, evidence = f"no node matches {selector}", {"selector": to_json(selector), "matches": 0}
            if everywhere:
                text = f"{selector} is in the file, but not shown: it is not in the scene that is shown, or KHR_node_visibility switches it off"
                evidence["not_shown"] = [nodes[i].path for i in everywhere[:20]]
            part = self._absent_part(selector, everywhere)
            raise Blocked(text, evidence=evidence) if part is None else Absent(text, part, evidence)
        if len(found) > 1 and selector.regex is None:
            paths = [nodes[i].path for i in found[:20]]
            raise Blocked(f"{selector} is ambiguous: {len(found)} nodes match, {', '.join(paths[:4])}{' ...' if len(found) > 4 else ''}",
                          evidence={"selector": to_json(selector), "ambiguous": True, "matches": paths})
        return found

    def _goes_by(self, node: int | None, path: str) -> bool:
        """Whether a path spells the way from the root to this node with the names as they are in the file. ``NodeInfo.path`` numbers brothers of
        the same name and cuts very long names, which nobody knows who only sees the names. A level may also be written with its number."""
        while node is not None:
            info = self.scene.nodes[node]
            own = next((name for name in (info.name, info.path.rpartition("/")[2]) if path == name or path.endswith(f"/{name}")), None)
            if own is None:
                return False
            if path == own:
                return info.parent is None
            path, node = path[:-len(own) - 1], info.parent
        return False

    def _absent_part(self, selector: NodeSelector, nodes: Sequence[int]) -> str | None:
        """The absent optional component to which the nodes belong that somebody asks for. Nobody has to miss them then. ``nodes``: where they
        are, if the file has them but does not show them. Otherwise only the names can tell."""
        for spec in self.config.components:
            if spec.name not in self.absent:
                continue
            if nodes:
                theirs = {n for own in spec.nodes for n in self.in_file(own)}
                found = all(theirs & {n, *self.scene.ancestors(n)} for n in nodes)
            else:
                found = any(belongs_to(selector, own) for own in spec.nodes)
            if found:
                return spec.name
        return None

    def select_one(self, selector: NodeSelector) -> int:
        found = self.select(selector)
        if len(found) != 1:
            raise Blocked(f"{selector} matches {len(found)} nodes, exactly one is needed", evidence={
                "selector": to_json(selector), "ambiguous": True,
                "matches": [self.scene.nodes[i].path for i in found[:20]]})
        return found[0]

    def component(self, name: str) -> ResolvedComponent:
        if name not in self.components:
            why = self.unresolved.get(name, "not resolved")
            text, evidence = f"component {name!r} is not available: {why}", {"component": name, "reason": why}
            raise Absent(text, name, evidence) if name in self.absent else Blocked(text, evidence=evidence)
        return self.components[name]

    def component_of(self, node: int) -> str:
        """Component a node belongs to, or "node:<name>" when no component contains it."""
        return self._claims.get(node) or self._covers.get(node) or f"node:{self.scene.nodes[node].name}"

    def label(self, node: int) -> str:
        """The name of a node, or its path if others are called the same."""
        return self.scene.nodes[node].name if self._names[self.scene.nodes[node].name] == 1 else self.scene.nodes[node].path

    @cached_property
    def _names(self) -> Counter[str]:
        return Counter(n.name for n in self.scene.nodes)

    def surfaces(self, item: SurfaceItem) -> SurfaceGroup:
        """Members of a surface group, and what stands in the configuration but is no surface of the model."""
        nodes: dict[int, bool] = {}                    # node -> whether it is named literally: only then somebody misses what it lacks
        absent: list[tuple[str, str]] = []
        optional: Absent | None = None
        for selector in item.nodes:
            try:
                found = self.select(selector)
            except Absent as exc:
                optional = exc
                continue
            except Blocked as exc:
                if exc.evidence.get("ambiguous"):
                    raise
                absent.append((str(selector), str(exc)))
                continue
            nodes.update({n: nodes.get(n, False) or selector.regex is None for n in found})
            if selector.regex is None and self.scene.nodes[found[0]].mesh is None:
                absent.append((str(selector), "the node exists, but it has no mesh"))
        if optional and not nodes and not absent:
            raise Absent(f"everything that {item.name!r} names belongs to optional parts that are not in the file or not shown", optional.part)
        out: list[Surface] = []
        skipped: list[str] = []
        heads: list[Head] = []
        wanted = item.targets or []
        for node, by_name in sorted(nodes.items()):
            label = self.label(node)
            if self.scene.nodes[node].mesh is None:
                skipped.append(label)
            elif item.unit == "node":
                out.append(Surface(label, node, None))
            else:
                targets = self.geometry(node).target_names
                fitting = [[s for s in wanted if _picks(s, k, target)] for k, target in enumerate(targets)]
                out += [Surface(f"{label}/{target}", node, (k,)) for k, target in enumerate(targets) if fitting[k] or item.targets is None]
                heads.append(Head(label, by_name, targets, [s for s in wanted if not any(s in some for some in fitting)]))
        absent += _missing_targets(heads, wanted)
        return SurfaceGroup(out, skipped, absent)

    # -- clips -----------------------------------------------------------------
    def clip_index(self, name: str) -> int | None:
        found = [c.index for c in self.scene.clips if c.name == name]
        return found[0] if len(found) == 1 else None

    def clip_names(self, selection: ClipSelection) -> list[str]:
        """Configured clips a selection covers, whether or not they exist in the file."""
        return [c.name for c in self.config.clips] if selection.names is None else list(selection.names)

    def clip_spec(self, name: str) -> ClipSpec:
        spec = self.config.clip(name)
        assert spec is not None  # guaranteed by config validation
        return spec

    def track(self, clip_name: str) -> PoseTrack:
        """The evaluated clip. Raises Blocked if the file does not contain it exactly once or it is too large to evaluate."""
        index = self.clip_index(clip_name)
        if index is None:
            count = sum(c.name == clip_name for c in self.scene.clips)
            raise Blocked(f"clip {clip_name!r} occurs {count} times in the file, exactly one is needed",
                          evidence={"clip": clip_name, "matches": count})
        if index in self._tracks:
            self._tracks.move_to_end(index)
            return self._tracks[index]
        sampling = self.config.sampling
        try:
            grid = self.scene.time_grid(index, sampling.fps, sampling.include_keyframes, sampling.subframes)
            track = self.scene.evaluate(index, grid)
        except TooLarge as exc:
            raise Blocked(f"{exc}; a lower sampling rate may help", unsupported=True,
                          evidence={"clip": clip_name, "duration_s": self.scene.clips[index].duration,
                                    "sampling": to_json(sampling), "nodes": len(self.scene.nodes)}) from exc
        self._tracks[index] = track
        while len(self._tracks) > 1 and self._track_mb() > self.track_budget_mb:
            self._tracks.popitem(last=False)
        return track

    def _track_mb(self) -> float:
        return sum(t.local.nbytes + t.world.nbytes + t.rotation.nbytes + t.translation.nbytes + t.scale.nbytes
                   for t in self._tracks.values()) / 1048576

    # -- guards ----------------------------------------------------------------
    def require_pose(self, track: PoseTrack, nodes: Iterable[int], weights: bool = True) -> None:
        """Raise Blocked if the pose of any of these nodes could not be evaluated.

        ``weights=False``: only the node transforms matter, a defective morph weight channel is no obstacle.
        """
        issues: dict[Issue, list[str]] = {}
        for node in nodes:
            for issue in track.poison.get(node, ()):
                if weights or issue.path != "weights":
                    issues.setdefault(issue, []).append(self.scene.nodes[node].name)
        if issues:
            unsupported = any(i.kind == "unsupported" for i in issues)
            raise Blocked("the animation of " + ", ".join(sorted({n for v in issues.values() for n in v})[:6])
                          + " could not be evaluated: " + "; ".join(i.message for i in list(issues)[:3]),
                          unsupported=unsupported, evidence={"issues": [
                              {"code": i.code, "message": i.message, "pointer": i.pointer, "affects": v[:20]}
                              for i, v in issues.items()]})

    def geometry(self, node: int) -> MeshGeometry:
        """The mesh of a node. Raises Blocked when it cannot be decoded."""
        geometry = self.scene.geometry(node)
        if geometry is None:
            issues = self.scene.geometry_issues(node)
            raise Blocked(f"no usable geometry on node {self.scene.nodes[node].name!r}"
                          + (": " + "; ".join(i.message for i in issues[:3]) if issues else ": it has no mesh"),
                          unsupported=any(i.kind == "unsupported" for i in issues),
                          evidence={"node": self.scene.nodes[node].path, "issues": [i.code for i in issues]})
        return geometry

    def landmark(self, track: PoseTrack, mark: Landmark) -> np.ndarray:
        """(T,3) world positions of a landmark."""
        node = self.select_one(mark.node)
        rigid = mark.vertex is None and mark.vertices is None
        self.require_pose(track, [node], weights=not rigid)
        if rigid:
            return track.world_points(node, np.asarray([mark.point or (0.0, 0.0, 0.0)], dtype=float))[:, 0]
        indices = [mark.vertex] if mark.vertex is not None else list(mark.vertices or [])
        count = len(self.geometry(node).positions)
        if max(indices) >= count:
            raise Blocked(f"vertex {max(indices)} does not exist, node {self.scene.nodes[node].name!r} has {count}",
                          evidence={"vertex": max(indices), "vertices_available": count})
        return track.surface_points(node, indices).mean(axis=1)

    @contextlib.contextmanager
    def attempt(self, *, check: str, item: str, clip: str, component: str, related: Iterable[str] = ()
                ) -> Iterator[None]:
        """Run one piece of a check; whatever stops it becomes a visible record. Only what needs an absent optional part is left out: results
        about the part itself, and contacts, surfaces and expected channels. A foot, or the root, of which only a landmark sits on such a
        part is still there, so it is unknown what it does."""
        channel, about, text = (check, item) == ("inventory", "channels"), frozenset((component, *related)), ""
        try:
            yield
        except Blocked as exc:
            if isinstance(exc, Absent):
                if channel or check in ("contacts", "surfaces") or about & self.absent:
                    what = f"{exc.evidence['selector']} {exc.evidence['path']}" if channel else "" if check in ("contacts", "surfaces") else \
                        " + ".join((component, *related))
                    self.left_out.append(LeftOut(check, item, clip, about, what))
                    return
                text = f". It belongs to {exc.part}, an optional part that is not in the file or not shown"
            self.recorder.add(
                check=check, item=item, code="BLOCKED_BY_UNSUPPORTED" if exc.unsupported else "BLOCKED_BY_BAD_DATA",
                clip=clip, component=component, related=related, measured="not measured",
                expected="an evaluable input", units="n/a", message=str(exc) + text,
                evidence=exc.evidence or {"reason": str(exc)}, confidence="high",
                time_note="the check did not run", limitations=[exc.limitation])
        except Exception as exc:  # noqa: BLE001 - a crash must become a visible UNKNOWN, never a silent gap
            self.recorder.add(
                check=check, item=item, code="CHECK_CRASHED", clip=clip, component=component, related=related,
                measured=type(exc).__name__, expected="no exception", units="n/a",
                message=f"internal error: {type(exc).__name__}: {exc}",
                evidence={"traceback": traceback.format_exc().splitlines()[-12:]}, confidence="high",
                time_note="the check did not finish", limitations=["This is a defect of the tool, not a statement "
                                                                   "about the model. The result is unknown."])


# ============================================================ name resolution
def resolve_components(ctx: AuditContext) -> None:
    """Match configured components to nodes. Problems become inventory records.

    An optional component may be missing, but not in part: if one of its nodes is there, somebody lost the others. What is left of a
    damaged component still belongs to it, otherwise the body would take it over and pass with its motion."""
    found: dict[str, list[int]] = {}
    for spec in ctx.config.components:
        nodes: list[int] = []
        problems: list[Blocked] = []
        for selector in spec.nodes:
            try:
                nodes.extend(n for n in ctx.select(selector) if n not in nodes)
            except Blocked as exc:
                problems.append(exc)
        found[spec.name] = nodes
        for node in nodes:
            ctx._claims.setdefault(node, spec.name)
        if not problems:
            continue
        ctx.unresolved[spec.name] = "; ".join(map(str, problems))
        ambiguous = any(p.evidence.get("ambiguous") for p in problems)
        if ambiguous or spec.required or nodes:
            names = [ctx.scene.nodes[n].name for n in nodes]
            others = f". Its other nodes are there: {', '.join(names[:4])}{' ...' if len(names) > 4 else ''}" if names else ""
            ctx.recorder.add(
                check="inventory", item="components",
                code="SELECTOR_AMBIGUOUS" if ambiguous else "COMPONENT_MISSING", clip=MODEL_SCOPE,
                component=spec.name, measured=len(nodes), expected=f"a node for {'its' if len(spec.nodes) == 1 else 'each of its'} "
                                                                   f"{f'{len(spec.nodes)} selectors' if len(spec.nodes) > 1 else 'selector'}",
                threshold=len(spec.nodes), units="nodes", message=ctx.unresolved[spec.name] + others,
                evidence={"problems": [p.evidence for p in problems], "nodes_found": [ctx.scene.nodes[n].path for n in nodes[:40]]},
                time_note="not time-dependent", limitations=["Matched by name only. A renamed component looks like a missing one."])
        else:
            ctx.absent.add(spec.name)
            ctx.recorder.observe(kind="optional_component_missing", clip=MODEL_SCOPE, component=spec.name,
                                 detail=ctx.unresolved[spec.name])
    _report_overlaps(ctx, found)
    claimed = set(ctx._claims)
    for spec in ctx.config.components:
        own = found[spec.name]
        if not own:
            continue
        members: list[int] = []
        for start in own:
            stack = [start]
            while stack:
                node = stack.pop()
                if node in members:
                    continue
                members.append(node)
                if spec.include_descendants:
                    stack.extend(c for c in reversed(ctx.scene.nodes[node].children) if c not in claimed and c in ctx.examined)
        order = {n: i for i, n in enumerate(_topological(ctx.scene))}
        members.sort(key=lambda n: order.get(n, n))
        for node in members:
            ctx._covers.setdefault(node, spec.name)
        if spec.name in ctx.unresolved:
            ctx.remains[spec.name] = tuple(members)
            continue
        inside = set(members)
        anchor = next((a for a in ctx.scene.ancestors(own[0]) if a not in inside), None)
        ctx.components[spec.name] = ResolvedComponent(
            name=spec.name, role=spec.role, own=tuple(own), nodes=tuple(members),
            mesh_nodes=tuple(n for n in members if ctx.scene.nodes[n].mesh is not None), anchor=anchor)
    _leave_out_surfaces(ctx)


def _leave_out_surfaces(ctx: AuditContext) -> None:
    """A surface that is named and belongs to an absent part need not be there. So the checks are given a smaller number to ask for. How many
    a pattern would have found there nobody knows."""
    items = []
    for item in ctx.config.checks.surfaces:
        missing = 0
        for selector in item.nodes:
            try:
                ctx.select(selector)
            except Absent:
                ctx.left_out.append(LeftOut("surfaces", item.name, MODEL_SCOPE, frozenset((str(selector),)), str(selector)))
                if selector.regex is None:
                    missing += 1 if item.unit == "node" else sum(t.regex is None for t in item.targets or ())
            except Blocked:                            # the check itself reports it
                continue
        if missing and item.count is not None:
            ctx.fewer[item.name] = item.count, item.count.less(missing)
            item = replace(item, count=item.count.less(missing))
        items.append(item)
    if ctx.fewer:
        ctx.config = replace(ctx.config, checks=replace(ctx.config.checks, surfaces=items))


def _report_overlaps(ctx: AuditContext, picked: Mapping[str, list[int]]) -> None:
    """A node that two components name moves for both of them. So a frozen part could pass with the motion of another."""
    shared: dict[tuple[str, ...], list[int]] = {}
    wanted = {spec.name for spec in ctx.config.components if spec.may_overlap}
    for node in dict.fromkeys(n for nodes in picked.values() for n in nodes):
        owners = tuple(name for name, nodes in picked.items() if node in nodes)
        if len(owners) > 1 and not wanted & set(owners):
            shared.setdefault(owners, []).append(node)
    for owners, nodes in shared.items():
        paths = [ctx.scene.nodes[n].path for n in nodes]
        ctx.recorder.add(
            check="inventory", item="components", code="COMPONENTS_OVERLAP", clip=MODEL_SCOPE, component=owners[0],
            related=owners[1:], measured=len(nodes), expected="== 0", threshold=0, units="nodes",
            message=f"{', '.join(owners)} all name {', '.join(paths[:4])}{' ...' if len(paths) > 4 else ''}. What this node "
                    "does counts for each of them, so one of them can pass with the motion of another",
            evidence={"nodes": paths[:40]}, time_note="not time-dependent",
            limitations=["If a selector matched too much, make it stricter. If one part contains the other, name each node in one "
                         "component only: the nodes below belong to it unless another component names them. If it is meant, set "
                         "may_overlap."])


def _topological(scene: SceneModel) -> list[int]:
    out: list[int] = []
    for node in scene.nodes:
        if node.parent is None:
            out.extend(scene.descendants(node.index))
    return out


# =============================================================== own checks
#: So many defects of one clip, and of a whole file, are listed one by one. A damaged file of a few kilobytes can have thousands, and
#: each record repeats the names of clip and part, which may be long as well.
LISTED_PER_CLIP, LISTED_IN_ALL = 100, 1000


def check_integrity(ctx: AuditContext) -> None:
    """Turn everything the reader complained about into records. What spoils a result comes before what is only odd, so that no harmless
    warning takes its place in the list. A defect of the whole file belongs to no clip."""
    codes = {"malformed": "DATA_MALFORMED", "unsupported": "FEATURE_UNSUPPORTED", "warning": "DATA_WARNING"}
    listed: Counter[str] = Counter()
    rest: dict[tuple[str, str], list[Issue]] = {}
    for issue in sorted(ctx.scene.issues, key=lambda i: i.kind not in ("malformed", "unsupported")):
        clip = ctx.scene.clips[issue.clip].name if issue.clip is not None else MODEL_SCOPE
        component = ctx.component_of(issue.node) if issue.node is not None else MODEL_SCOPE
        if issue.kind == "note":
            ctx.recorder.observe(kind="file_note", clip=clip, component=component, detail=issue.message)
            continue
        full = clip != MODEL_SCOPE and listed[clip] >= LISTED_PER_CLIP
        if full or listed.total() >= LISTED_IN_ALL:
            rest.setdefault((clip if full else MODEL_SCOPE, issue.kind), []).append(issue)
            continue
        listed[clip] += 1
        ctx.recorder.add(
            check="integrity", item="file", code=codes[issue.kind], clip=clip, component=component,
            measured=issue.code, expected="valid, supported glTF 2.0 data", units="n/a", message=issue.message,
            evidence={"code": issue.code, "pointer": issue.pointer or "(container)", "node": issue.node,
                      "node_path": None if issue.node is None else ctx.scene.nodes[issue.node].path,
                      "path": issue.path, "mesh": issue.mesh, **_shown_by(ctx.scene, issue)},
            time_note="property of the file, not of a moment",
            limitations=["The data was used as the message says. Other programs may read it differently." if issue.kind == "warning" else
                         "The affected data is not replaced by a guess; checks that need it report UNKNOWN or UNSUPPORTED."])
    for (clip, kind), issues in rest.items():          # one for each kind, so that the verdict is the same as with all of them
        kinds = Counter(issue.code for issue in issues)
        ctx.recorder.add(
            check="integrity", item="file", code=codes[kind], clip=clip, component=MODEL_SCOPE, measured=len(issues), expected="== 0",
            threshold=0, units="defects", message=f"{len(issues)} more defects of {'the file' if clip == MODEL_SCOPE else 'this clip'} are not "
                                                  f"listed one by one: {', '.join(f'{count} x {code}' for code, count in kinds.most_common(8))}",
            evidence={"not_listed": len(issues), "codes": dict(kinds), "pointers": [i.pointer or "(container)" for i in issues[:20]]},
            time_note="property of the file, not of a moment",
            limitations=[f"At most {LISTED_PER_CLIP} defects of a clip and {LISTED_IN_ALL} of a file are listed. Repair these and audit again to "
                         "see the others."])
    if not any(i.kind in codes for i in ctx.scene.issues):
        ctx.recorder.ok(check="integrity", item="file", clip=MODEL_SCOPE, component=MODEL_SCOPE, measured=0,
                        expected="== 0", units="defects", message="everything this tool reads is sound: container, nodes, animations, "
                                                                  "positions, morph targets and skins",
                        evidence={"stats": dict(ctx.scene.stats)}, time_note="property of the file",
                        limitations=["Normals, tangents, texture coordinates, materials, textures, cameras and meshes that no node uses "
                                     "are not read, so a defect in them is not noticed."])


def _shown_by(scene: SceneModel, issue: Issue) -> dict[str, list[str]]:
    """The nodes that show a damaged mesh, if there are several. The number of a mesh changes with every export, these do not."""
    if issue.mesh is None or issue.node is not None:
        return {}
    return {"shown_by": [n.path for n in scene.nodes if n.mesh == issue.mesh][:20]}


def check_inventory(ctx: AuditContext) -> None:
    rec, scene = ctx.recorder, ctx.scene
    for name, comp in ctx.components.items():
        rec.ok(check="inventory", item="components", clip=MODEL_SCOPE, component=name, measured=len(comp.own),
               expected=">= 1", units="nodes", message=f"found ({len(comp.nodes)} nodes, {len(comp.mesh_nodes)} meshes)",
               evidence={"nodes": [scene.nodes[n].path for n in comp.nodes[:40]]}, time_note="not time-dependent",
               limitations=["Matched by name. The name does not prove what the part looks like."])
    if ctx.config.model.root is not None:
        _check_root(ctx, ctx.config.model.root)
    if not any(n.in_scene for n in scene.nodes):
        rec.add(check="inventory", item="components", code="NOTHING_EXAMINED", clip=MODEL_SCOPE, component=MODEL_SCOPE, measured=0,
                expected=">= 1", threshold=1, units="results", time_note="not time-dependent",
                message="the scene that is shown contains no node, so there is nothing to examine",
                evidence={"nodes_in_file": len(scene.nodes), "nodes_shown": 0},
                limitations=["Other scenes of the file are not examined."])
    for spec in ctx.config.clips:
        matches = [c for c in scene.clips if c.name == spec.name]
        if len(matches) == 1:
            _check_clip(ctx, spec, matches[0])
        elif not matches and not spec.required:
            rec.observe(kind="optional_clip_missing", clip=spec.name, component=MODEL_SCOPE, detail="not in the file")
        else:
            rec.add(check="inventory", item="clips", code="CLIP_MISSING" if not matches else "SELECTOR_AMBIGUOUS",
                    clip=spec.name, component=MODEL_SCOPE, measured=len(matches), expected="== 1", threshold=1,
                    units="clips", message=f"{len(matches)} animations are named {spec.name!r}",
                    evidence={"clips_in_file": [c.name for c in scene.clips]}, time_note="the clip is not available",
                    limitations=["Matched by exact name."])


#: A clip whose first key lies later than this, in seconds, does not start at 0. Files store times in 32 bits, so a microsecond is granted.
LATE_START, CLOCK_ERROR = 1e-3, 1e-6


def _check_clip(ctx: AuditContext, spec: ClipSpec, clip: ClipInfo) -> None:
    """Length, beginning and expected channels of a clip that is there."""
    if clip_length(clip) is None:
        _report_unknown_length(ctx, spec, clip)
    else:
        _check_length(ctx, spec, clip)
    for channel in spec.expected_channels:
        _check_channel(ctx, spec, clip.index, channel)


def _report_unknown_length(ctx: AuditContext, spec: ClipSpec, clip: ClipInfo) -> None:
    reasons = list(dict.fromkeys(c.reason for c in clip.channels))
    with ctx.attempt(check="inventory", item="clips", clip=spec.name, component=MODEL_SCOPE):
        raise Blocked(f"nobody knows how long the clip lasts, because not one of its keys can be read: {reasons[0]}",
                      unsupported=any(c.status == "unsupported" for c in clip.channels),
                      evidence={"channels": len(clip.channels), "reasons": reasons[:5]},
                      limitation="How long the clip lasts, when it begins and what moves in it is not known.")


def _check_length(ctx: AuditContext, spec: ClipSpec, clip: ClipInfo) -> None:
    first, allowed = _first_change(ctx, clip), spec.duration_s
    late = first is None or first > LATE_START + CLOCK_ERROR
    fits = allowed is None or allowed.contains(clip.duration)
    # Whoever allows at most 2 s means a clip that moves. Only a limit of exactly 0 asks for a pose.
    empty = clip.duration <= 0 and fits and (allowed is None or 0 not in (allowed.min, allowed.max))
    common = dict(
        check="inventory", item="clips", clip=spec.name, component=MODEL_SCOPE, measured=clip.duration, units="s", time_s=clip.duration,
        evidence={"duration_s": clip.duration, "channels": len(clip.channels)},
        limitations=["The duration is the last keyframe time of any readable channel."],
        # Whatever is wrong with its length, the clip is there. When it begins is only asked if it loops.
        answers=("CLIP_MISSING", "CLIP_DURATION_MISMATCH", *(("CLIP_STARTS_LATE",) if spec.loop and not late else ())))
    if empty:
        ctx.recorder.add(
            code="CLIP_DURATION_MISMATCH", expected="more than 0 s" + (f", at most {allowed.max:g} s" if allowed and allowed.max else ""),
            message="the clip lasts 0 s, so it shows one pose and no motion. If it is meant to be a pose, set duration_s to min 0 and max 0",
            **common)
    elif fits:
        ctx.recorder.ok(expected=str(allowed or "> 0"), message=f"found, {clip.duration:g} s, {len(clip.channels)} channels", **common)
    else:
        ctx.recorder.add(code="CLIP_DURATION_MISMATCH", expected=str(allowed), message=f"the clip lasts {clip.duration:g} s", **common)
    if first is not None and late:
        _report_late_start(ctx, spec, clip, first)


def _first_change(ctx: AuditContext, clip: ClipInfo) -> float | None:
    """When the first key of a channel lies whose values change, 0 if there is none, None if nobody knows. A channel that holds one value may
    begin whenever it likes: it neither moves anything nor keeps the rest from standing still."""
    if all(c.key_times[0] <= LATE_START + CLOCK_ERROR for c in clip.channels if len(c.key_times)):
        return 0.0
    try:
        track = ctx.track(clip.name)
    except Blocked:                                    # the clip is too large; all its checks say so
        return None
    return min((float(c.key_times[0]) for c in clip.channels if len(c.key_times) and c.node in ctx.examined and _changes(track, c)), default=0.0)


def _changes(track: PoseTrack, channel: ChannelInfo) -> bool:
    """Whether the evaluated property ever leaves its first value by more than rounding. What cannot be evaluated has no known change."""
    node = channel.node
    if channel.path == "rotation":
        return bool(quat_angle_deg(track.rotation[:, node], track.rotation[:1, node]).max() > 1e-3)
    if channel.path == "weights":
        values = track.weights.get(node, np.zeros((1, 0)))
    elif channel.path in ("translation", "scale"):
        values = getattr(track, channel.path)[:, node]
    else:
        return False
    return bool((np.ptp(values, axis=0) > 1e-6 * (1.0 + np.abs(values).max(axis=0, initial=0.0))).any())


def _report_late_start(ctx: AuditContext, spec: ClipSpec, clip: ClipInfo, first: float) -> None:
    """glTF time starts at 0. Many exporters write the first key at frame 1; until then the clip holds its first pose."""
    text = (f"no channel that moves anything has a key before {first:.4g} s ({first * ctx.config.sampling.fps:.3g} frames). Until then the "
            "clip holds its first pose, as glTF demands")
    if not spec.loop:
        ctx.recorder.observe(kind="clip_starts_late", clip=spec.name, component=MODEL_SCOPE, time_s=first, value=first, units="s",
                             detail=text)
        return
    earliest = min(float(c.key_times[0]) for c in clip.channels if len(c.key_times))
    ctx.recorder.add(
        check="inventory", item="clips", code="CLIP_STARTS_LATE", clip=spec.name, component=MODEL_SCOPE, measured=first,
        expected=f"<= {LATE_START:g}", threshold=LATE_START, units="s", time_s=first, interval_s=(0.0, first),
        message=f"{text}. A loop stands still for that long in every round, a foot on a treadmill seems to slide, and the speed "
                "jumps. Export the animation so that it starts at 0",
        evidence={"first_key_s": first, "first_key_of_any_channel_s": earliest, "duration_s": clip.duration},
        limitations=["Some engines cut the time before the first key off. Then nobody sees this pause.",
                     *(["Channels that hold one value have earlier keys. They move nothing, so they do not count."] if earliest < first else [])],
        answers=("CLIP_MISSING",))


def _check_root(ctx: AuditContext, selector: NodeSelector) -> None:
    common: dict[str, Any] = dict(check="inventory", item="root", clip=MODEL_SCOPE, expected="== 1", threshold=1, units="nodes",
                                  time_note="not time-dependent", limitations=["Matched by name only."])
    try:
        node = ctx.scene.nodes[ctx.select_one(selector)]
    except Blocked as exc:
        many = bool(exc.evidence.get("ambiguous"))
        ctx.recorder.add(code="SELECTOR_AMBIGUOUS" if many else "COMPONENT_MISSING", component=str(selector),
                         measured=len(exc.evidence["matches"]) if many else 0, message=f"the root of the model: {exc}",
                         evidence=exc.evidence, **common)
    else:
        ctx.recorder.ok(component=ctx.component_of(node.index), measured=1, message=f"the root is {node.path}",
                        evidence={"node": node.path}, **common)


def _check_channel(ctx: AuditContext, spec: ClipSpec, clip: int, expected: Any) -> None:
    label = str(expected.node)
    asked = {"selector": label, "path": expected.path}                   # by this an expected channel is found again in another version
    with ctx.attempt(check="inventory", item="channels", clip=spec.name, component=label):
        try:
            node = ctx.select_one(expected.node)
        except Blocked as exc:
            exc.evidence.update(asked)
            raise
        found = ctx.scene.clips[clip].channel(node, expected.path)
        if found is not None and found.status != "ok":
            with ctx.attempt(check="inventory", item="channels", clip=spec.name, component=ctx.component_of(node)):
                raise Blocked(f"the {expected.path} channel of node {ctx.scene.nodes[node].name} exists, but it cannot be evaluated: "
                              f"{found.reason}", unsupported=found.status == "unsupported",
                              evidence={**asked, "node": ctx.scene.nodes[node].path})
            return
        info = dict(check="inventory", item="channels", clip=spec.name, component=ctx.component_of(node),
                    expected="== 1", threshold=1, units="channels", time_note="property of the clip",
                    evidence={**asked, "node": ctx.scene.nodes[node].path,
                              "animated_paths_of_node": [c.path for c in ctx.scene.clips[clip].channels
                                                         if c.node == node]},
                    limitations=["Presence only. Whether the channel moves anything is judged by the motion checks."])
        if found is None:
            ctx.recorder.add(code="CHANNEL_MISSING", measured=0,
                             message=f"no {expected.path} channel for node {ctx.scene.nodes[node].name}", **info)
        else:
            ctx.recorder.ok(measured=1, message=f"{expected.path} channel of {ctx.scene.nodes[node].name} exists "
                                                f"({len(found.key_times)} keys, {found.interpolation})", **info)


# ================================================================ obligations
@dataclass(frozen=True)
class Obligation:
    """A result the configuration asks for. ``components`` must all appear in one record."""

    check: str
    item: str
    clip: str
    components: tuple[str, ...] = ()

    def met_by(self, record: Any) -> bool:
        if (record.check, record.item, record.clip) != (self.check, self.item, self.clip):
            return False
        return set(self.components) <= {record.component, *record.related}


def clipping_pairs(item: Any) -> list[tuple[str, str]]:
    """The unordered component pairs a clipping item examines, in a stable order."""
    pairs = [(a, b) for i, a in enumerate(item.components) for b in item.components[i + 1:]]
    out: list[tuple[str, str]] = []
    for a, b in pairs + [tuple(p) for p in item.pairs]:
        if (a, b) not in out and (b, a) not in out:
            out.append((a, b))
    return out


def obligations(config: AuditConfig) -> list[Obligation]:
    """Every result the configuration promises. Derived without looking at any check code."""
    clips = [c.name for c in config.clips]
    names: Callable[[ClipSelection], Sequence[str]] = lambda s: clips if s.names is None else s.names
    checks, out = config.checks, []
    for item in checks.independent_motion:
        out += [Obligation("independent_motion", item.name, clip, (comp,))
                for clip in names(item.clips) for comp in item.components]
    out += [Obligation("surfaces", i.name, clip) for i in checks.surfaces for clip in names(i.clips)]
    out += [Obligation("contacts", i.name, clip, (i.component,)) for i in checks.contacts for clip in names(i.clips)]
    out += [Obligation("locomotion", ROOT_ITEM, c.name) for c in config.clips
            if c.locomotion and c.locomotion.mode != "unspecified"]
    out += [Obligation("locomotion", i.name, clip, (f.component,))
            for i in checks.locomotion for clip in names(i.clips) for f in i.feet]
    if checks.loops.enabled:
        out += [Obligation("loops", "loops", c.name) for c in config.clips if c.loop]
    if checks.rotation_continuity.enabled:
        out += [Obligation("rotation_continuity", "rotation_continuity", clip)
                for clip in names(checks.rotation_continuity.clips)]
    out += [Obligation("clipping", i.name, clip, pair)
            for i in checks.clipping for clip in names(i.clips) for pair in clipping_pairs(i)]
    return out


def owed(ctx: AuditContext) -> list[Obligation]:
    """What the configuration promises about this file: all but what went with optional clips and parts that are absent."""
    gone: dict[tuple[str, str, str], list[frozenset[str]]] = {}
    for left in ctx.left_out:
        gone.setdefault((left.check, left.item, left.clip), []).append(left.about)
    absent_clips = {c.name for c in ctx.config.clips if not c.required and not any(k.name == c.name for k in ctx.scene.clips)}
    return [duty for duty in obligations(ctx.config) if duty.clip not in absent_clips and not ctx.absent & set(duty.components)
            and not any(set(duty.components) <= about for about in gone.get((duty.check, duty.item, duty.clip), ()))]


def verify_obligations(ctx: AuditContext) -> int:
    """Add a RESULT_MISSING record for every promised result nobody delivered."""
    by_key: dict[tuple[str, str, str], list[Any]] = {}
    for record in ctx.recorder.records:
        by_key.setdefault((record.check, record.item, record.clip), []).append(record)
    missing = 0
    for duty in owed(ctx):
        if any(duty.met_by(r) for r in by_key.get((duty.check, duty.item, duty.clip), [])):
            continue
        missing += 1
        ctx.recorder.add(
            check=duty.check, item=duty.item, code="RESULT_MISSING", clip=duty.clip,
            component=duty.components[0] if duty.components else MODEL_SCOPE, related=duty.components[1:],
            measured=0, expected=">= 1", threshold=1, units="results",
            message="the configuration asks for this check but it reported nothing",
            evidence={"check": duty.check, "item": duty.item}, time_note="there is no result",
            limitations=["The check may have been skipped by a defect of the tool. Treat it as not done."])
    return missing


def verify_something_was_examined(ctx: AuditContext) -> None:
    """That the file can be read, and contains the parts and the right number of eyes, is no statement about its motion, so it must not end
    as a PASS."""
    if any(r.check in FAMILIES and r.clip != MODEL_SCOPE for r in ctx.recorder.records):
        return
    present = [c.name for c in ctx.config.clips if any(k.name == c.name for k in ctx.scene.clips)]
    ctx.recorder.add(
        check="inventory", item="clips", code="NOTHING_EXAMINED", clip=MODEL_SCOPE, component=MODEL_SCOPE, measured=0,
        expected=">= 1", threshold=1, units="results", time_note="nothing was examined",
        message="no motion was examined: " + ("the configuration asks for no check that applies to this file" if present else
                                              "none of the configured clips is in the file"),
        evidence={"configured_clips": [c.name for c in ctx.config.clips], "clips_in_file": [c.name for c in ctx.scene.clips]},
        limitations=["Clips are matched by exact name."])


def coverage(ctx: AuditContext) -> dict[str, Any]:
    """What was examined and, above all, what was not. ``left_out`` says the latter in sentences for people, ``summary`` in one line."""
    config, checks, scene = ctx.config, ctx.config.checks, ctx.scene
    configured = {
        "independent_motion": bool(checks.independent_motion), "surfaces": bool(checks.surfaces),
        "contacts": bool(checks.contacts),
        "locomotion": bool(checks.locomotion) or any(c.locomotion and c.locomotion.mode != "unspecified"
                                                     for c in config.clips),
        "loops": checks.loops.enabled and any(c.loop for c in config.clips),
        "rotation_continuity": checks.rotation_continuity.enabled, "clipping": bool(checks.clipping),
    }
    asked = {r.check for r in ctx.recorder.records}
    decided = {r.check for r in ctx.recorder.records if r.clip != MODEL_SCOPE and r.verdict not in (Verdict.UNKNOWN, Verdict.UNSUPPORTED)}
    groups = _surface_groups(ctx)
    known = {*ctx._covers, *(s.node for _, members in groups for s in members)}
    if config.model.root is not None:
        with contextlib.suppress(Blocked):
            known.update(ctx.select(config.model.root))
    shown = [n for n in scene.nodes if n.index in ctx.examined]
    animated = {n for c in scene.clips for n in c.animated_nodes()}
    paths: Callable[[Iterable[int]], list[str]] = lambda nodes: [scene.nodes[n].path for n in sorted(nodes)]
    loose = paths(n.index for n in shown if n.index in animated - known)
    # A skinned mesh goes where its joints go, whatever its own node does.
    still = paths(n.index for n in shown if n.mesh is not None and n.index not in animated | known
                  and (n.skin is None or not animated & set(scene.joints.get(n.skin, ()))))
    outside = paths(n.index for n in scene.nodes if n.index not in ctx.examined)
    # Loop seams and sudden rotations look at every node, but they do not make a statement about a part. A result about a surface is one
    # about the component that names the same node.
    named = {name for r in ctx.recorder.records if r.check in FAMILIES and r.check not in ("loops", "rotation_continuity")
             for name in (r.component, *r.related)}
    named |= {ctx._claims[s.node] for _, members in groups for s in members if s.name in named and s.node in ctx._claims}
    idle = [c for c in ctx.components if c not in named]
    targets = _unexamined_targets(ctx, groups)
    present = [c for c in config.clips if ctx.clip_index(c.name) is not None]
    limited = [(item.name, [c.name for c in present if c.name not in item.clips.names])
               for family in (checks.independent_motion, checks.surfaces, checks.contacts, checks.locomotion, checks.clipping)
               for item in family if item.clips.names is not None]
    if checks.rotation_continuity.enabled and checks.rotation_continuity.clips.names is not None:
        limited.append(("rotation_continuity", [c.name for c in present if c.name not in checks.rotation_continuity.clips.names]))
    limited = [(name, clips) for name, clips in limited if clips]
    unknown = [c.name for c in scene.clips if c.name not in {k.name for k in config.clips}]
    absent = [c.name for c in config.clips if not c.required and c.name not in {k.name for k in scene.clips}]
    open_ends = [c.name for c in present if not c.loop] if checks.loops.enabled else []
    free = [c.name for c in present if c.locomotion is None or c.locomotion.mode == "unspecified"]
    lost = [(c.name, {"channel": ch.index, "target": scene.nodes[ch.node].path if ch.node is not None else None, "path": ch.path,
                      "reason": ch.reason}) for c in scene.clips for ch in c.channels if ch.status != "ok"]
    lost_in: dict[str, list[dict[str, Any]]] = {}      # by clip, because thousands of channels would repeat its name thousands of times
    lost_by: dict[tuple[str, str], list[str]] = {}     # and by reason, because one defect may spoil all of them
    for clip, channel in lost:
        lost_in.setdefault(clip, []).append(channel)
        lost_by.setdefault((clip, channel["reason"]), []).append(f"{channel['target'] or 'no node'} {channel['path']}")
    went = _went_with_absent_parts(ctx)
    ignored = {check: _ignored(ctx, spec.ignore) for check, spec in (("loops", checks.loops), ("rotation_continuity", checks.rotation_continuity))
               if spec.enabled}
    spared = [f"{name} ({what})" for check, what in (("loops", "loop seams"), ("rotation_continuity", "sudden rotations"))
              for name in ignored.get(check, ())]

    def some(items: Sequence[str], limit: int = 20) -> str:
        return ", ".join(items[:limit]) + (f" and {len(items) - limit} more" if len(items) > limit else "")

    def many(items: Sequence[Any], one: str, more: str) -> str:
        return f"1 {one}" if len(items) == 1 else f"{len(items)} {more}"

    def told(row: Mapping[str, Any]) -> str:
        name = "expected channels" if row["check"] == "inventory" else f"{row['check'].replace('_', ' ')} {row['item']}"
        details = some(row["what"], 8) + (f"; {row['asked_for']} are asked for" if "asked_for" in row else "")
        return f"{name} ({details})" if details else name

    families = [f for f in FAMILIES if not configured[f] or f not in decided]
    # What is missing, in a few words for whoever only reads the beginning, and in a sentence that names it.
    gaps: list[tuple[Any, str, str]] = [
        (families, many(families, "kind of check", "kinds of checks"), ""),
        (absent, many(absent, "optional clip", "optional clips"),
         f"Optional clips that are not in the file. Nothing that was asked about them could be examined: {some(absent)}"),
        (ctx.absent, many(sorted(ctx.absent), "optional part", "optional parts"),
         f"Optional parts that are not in the file or not shown: {some(sorted(ctx.absent))}"
         + (f". Left out with them: {some([told(row) for row in went])}" if went else "")),
        (spared, many(spared, "ignored node", "ignored nodes"), f"Nodes the configuration ignores: {some(spared)}"),
        (unknown, many(unknown, "clip that is not configured", "clips that are not configured"),
         f"Clips in the file that the configuration does not mention: {some(unknown)}"),
        (loose, many(loose, "animated node", "animated nodes"),
         f"{many(loose, 'animated node belongs', 'animated nodes belong')} to no configured component: {some(loose)}"),
        (still, many(still, "mesh without motion of its own", "meshes without motion of their own"),
         f"{many(still, 'node with a mesh is', 'nodes with a mesh are')} neither animated nor part of a component. "
         f"A part that is frozen by mistake would look like that: {some(still)}"),
        (idle, many(idle, "component", "components"),
         f"Components about which no check says anything, apart from loop seams and sudden rotations: {some(idle)}"),
        (targets, many(targets, "animated morph target", "animated morph targets"),
         f"Animated morph targets of meshes of which a surface check only looks at some targets: {some(targets)}"),
        (limited, many(limited, "check in some of the clips", "checks in some of the clips"),
         f"The configuration limits checks to some clips: {some([f'{name} leaves out ' + ', '.join(clips) for name, clips in limited])}"),
        (open_ends, many(open_ends, "loop seam", "loop seams"), f"Loop seams of clips that are not configured as loops: {some(open_ends)}"),
        (free, f"root motion in {many(free, 'clip', 'clips')}", f"Root motion of clips without a locomotion mode: {some(free)}"),
        (configured["locomotion"] and not checks.locomotion, "feet",
         "Feet: none are configured, so nothing is known about feet that slide, hover or sink in"),
        (outside, many(outside, "node that is not shown", "nodes that are not shown"),
         f"{many(outside, 'node is', 'nodes are')} in the file but not shown (not in the scene that is shown, or switched off by KHR_node_visibility): "
         f"{some(outside)}"),
        (lost, many(lost, "animation channel", "animation channels"),
         f"{many(lost, 'animation channel was', 'animation channels were')} not evaluated: " + "; ".join(
             f"{clip}, {some(what, 6)} ({why})" for (clip, why), what in list(lost_by.items())[:20])
         + (f"; and {len(lost_by) - 20} more reasons" if len(lost_by) > 20 else "")),
    ]
    short = [words for found, words, _ in gaps if found]
    return {
        "summary": ("Not examined: " + ", ".join(short)) if short else "",
        "families": {f: "NOT CONFIGURED - nothing is known about it" if not configured[f] else "examined" if f in decided else
                     "NOT EXAMINED - it is configured, but nothing could be decided about any clip" if f in asked else
                     "NOT EXAMINED - it is configured, but all it asks about is optional and absent" for f in FAMILIES},
        "left_out": [sentence for found, _, sentence in gaps if found and sentence],
        "clips_not_configured": unknown, "optional_clips_missing": absent, "optional_parts_missing": sorted(ctx.absent),
        "left_out_with_optional_parts": went,
        "animated_nodes_in_no_component": loose, "still_meshes_in_no_component": still,
        "components_in_no_check": idle, "clips_left_out_by_checks": [{"check": n, "clips": c} for n, c in limited],
        "clips_without_loop_check": open_ends, "clips_without_root_check": free, "nodes_outside_the_scene": outside,
        "morph_targets_in_no_check": targets, "ignored_nodes": ignored,
        "channels_not_evaluated": [{"clip": clip, "channels": channels} for clip, channels in lost_in.items()],
        "promised_results": len(owed(ctx)),
    }


def _went_with_absent_parts(ctx: AuditContext) -> list[dict[str, Any]]:
    """What was left out because of absent optional parts, every item of the configuration once. ``what`` names the part, the pair, the
    surface or the channel, if the item is about more than one."""
    items: dict[tuple[str, str], dict[str, None]] = {}
    for left in ctx.left_out:
        items.setdefault((left.check, left.item), {}).update({left.what: None} if left.what else {})
    rows: list[dict[str, Any]] = [{"check": check, "item": item, "what": list(what)} for (check, item), what in items.items()]
    for row in rows:
        if row["check"] == "surfaces" and row["item"] in ctx.fewer:
            before, now = (count if count.exact is None else count.exact for count in ctx.fewer[row["item"]])
            row["asked_for"] = f"{now} instead of {before}"
    return rows


def _surface_groups(ctx: AuditContext) -> list[tuple[SurfaceItem, list[Surface]]]:
    """Every configured group of surfaces that could be resolved, with its members."""
    out = []
    for item in ctx.config.checks.surfaces:
        with contextlib.suppress(Blocked):             # the check itself reports what is wrong with its selectors
            out.append((item, ctx.surfaces(item).members))
    return out


def _unexamined_targets(ctx: AuditContext, groups: list[tuple[SurfaceItem, list[Surface]]]) -> list[str]:
    """Animated morph targets of meshes of which the surface checks only look at some. If one of them is dead or far too strong, no result
    says so. A mesh that is a surface as a whole has none."""
    whole = {s.node for _, members in groups for s in members if s.targets is None}
    chosen: dict[int, set[int]] = {}
    least: dict[int, float] = {}                       # node -> change of a weight from which it counts as animated
    for item, members in groups:
        for s in members:
            if s.node not in whole:
                chosen.setdefault(s.node, set()).update(s.targets or ())
                least[s.node] = min(item.min_weight_change, least.get(s.node, item.min_weight_change))
    found: dict[tuple[int, int], None] = {}
    for spec in ctx.config.clips:
        index = ctx.clip_index(spec.name)
        nodes = [] if index is None else [c.node for c in ctx.scene.clips[index].channels if c.path == "weights" and c.node in chosen]
        with contextlib.suppress(Blocked):             # a clip that is too large says so in all its checks
            for node in nodes:
                change = np.ptp(ctx.track(spec.name).weights[node], axis=0)
                found.update({(node, int(k)): None for k in np.flatnonzero(change >= least[node]) if k not in chosen[node]})
    return [f"{ctx.label(node)}/{ctx.geometry(node).target_names[k]}" for node, k in sorted(found)]


def _ignored(ctx: AuditContext, selectors: Sequence[NodeSelector]) -> list[str]:
    """Names of the nodes that a check of all nodes has to leave out."""
    out: list[str] = []
    for selector in selectors:
        with contextlib.suppress(Blocked):
            out += [ctx.scene.nodes[n].name for n in ctx.select(selector)]
    return out


# ====================================================================== audit
@dataclass
class AuditResult:
    report: dict[str, Any]
    verdict: Verdict
    context: AuditContext | None       # None when the file could not be read


def file_digest(path: Path) -> dict[str, Any]:
    digest = hashlib.sha256()
    size = 0
    with open(path, "rb") as handle:
        while chunk := handle.read(1 << 20):
            digest.update(chunk)
            size += len(chunk)
    return {"file": path.name, "bytes": size, "sha256": digest.hexdigest()}


def run_audit(glb: str | Path, config: AuditConfig, config_path: str | Path | None = None) -> AuditResult:
    """Audit one GLB. Never raises for a bad model: that is a finding, not an error."""
    from .checks import RUNNERS
    from .evaluator import load_scene

    missing = [f for f in FAMILIES if f not in RUNNERS]
    if missing:
        raise RuntimeError(f"check families without an implementation: {missing}")
    glb = Path(glb)
    recorder = Recorder(fps=config.sampling.fps, policy=config.policy)
    inputs = {"glb": file_digest(glb), "config": file_digest(Path(config_path)) if config_path else None}
    try:
        scene = load_scene(glb)
    except GlbError as exc:
        unsupported = exc.issue.kind == "unsupported"
        recorder.add(
            check="integrity", item="file", code="FEATURE_UNSUPPORTED" if unsupported else "DATA_MALFORMED",
            clip=MODEL_SCOPE, component=MODEL_SCOPE, measured=exc.issue.code, expected="a readable glTF 2.0 binary",
            units="n/a", message=exc.issue.message,
            evidence={"code": exc.issue.code, "pointer": exc.issue.pointer or "(container)"},
            time_note="the file could not be opened",
            limitations=["No other check could run. The model is not known to be good in any respect."])
        return _finish(recorder, config, inputs, None)

    ctx = AuditContext(scene=scene, config=config, recorder=recorder)
    resolve_components(ctx)
    check_inventory(ctx)
    for family in FAMILIES:
        with ctx.attempt(check=family, item="(family)", clip=MODEL_SCOPE, component=MODEL_SCOPE):
            RUNNERS[family](ctx)
    # Last, because evaluating clips and meshes may reveal defects that parsing alone could not see.
    check_integrity(ctx)
    verify_obligations(ctx)
    verify_something_was_examined(ctx)
    return _finish(recorder, config, inputs, ctx)


def _finish(recorder: Recorder, config: AuditConfig, inputs: dict[str, Any], ctx: AuditContext | None) -> AuditResult:
    verdict = recorder.overall()
    changed = [f"{code} counts as {to} instead of {CODES[code].verdict.value}" for code, to in sorted(config.policy.items())
               if to != CODES[code].verdict.value]
    report: dict[str, Any] = {
        "schema": REPORT_SCHEMA,
        "tool": {"name": "glbaudit", "version": __version__, "python": platform.python_version(),
                 "numpy": np.__version__, "platform": sys.platform},
        "title": config.title or inputs["glb"]["file"],
        "input": inputs,
        "overall": {"verdict": verdict.value, "counts": recorder.counts(), "records": len(recorder.records),
                    "rule": "FAIL > UNSUPPORTED > UNKNOWN > WARN > PASS. UNKNOWN and UNSUPPORTED are never PASS.",
                    "changed_by_policy": changed},
        "model": _describe(ctx) if ctx else {"readable": False},
        "coverage": coverage(ctx) if ctx else {"families": {f: "NOT EXAMINED - the file could not be read"
                                                            for f in FAMILIES}},
        "records": [r.to_dict() for r in recorder.records],
        "observations": [o.to_dict() for o in recorder.observations],
        "measurements": recorder.measurements,
        "effective_config": to_json(config),
        "general_limitations": [
            "Geometry is analysed, not rendered. Whether a problem is visible to a player is never verified.",
            "Results hold at the sampled times. Between samples nothing is claimed.",
            "Component roles come from the configuration. The tool cannot see what a part is meant to be.",
        ],
    }
    return AuditResult(report=json_safe(report), verdict=verdict, context=ctx)


def _describe(ctx: AuditContext) -> dict[str, Any]:
    scene = ctx.scene
    paths = [c.path for clip in scene.clips for c in clip.channels]
    node_channels = sum(p in ("translation", "rotation", "scale") for p in paths)
    skins = int(scene.stats.get("skins", 0) or 0)
    some: Callable[[int, str], str] = lambda count, what: f"{count} {what}{'' if count == 1 else 's'}"
    others: dict[str, list[int]] = {}
    for node in sorted(ctx.examined - set(ctx._covers)):
        others.setdefault(ctx.component_of(node), []).append(node)
    animated: dict[int, set[int]] = {}
    for i, clip in enumerate(scene.clips):
        for node in clip.animated_nodes():
            animated.setdefault(node, set()).add(i)
    # A comparison with another version has to know which parts there are at all, and in which clips (by number) they are animated.
    part = lambda name, nodes: {"name": name, "nodes": [scene.nodes[n].path for n in nodes],
                                "animated_in_clips": sorted(set().union(*(animated.get(n, ()) for n in nodes)))}
    return {
        "readable": True,
        "stats": dict(scene.stats),
        "animation_basis": {
            "node_channels": node_channels, "morph_channels": paths.count("weights"), "skins": skins,
            "statement": (f"{some(skins, 'skin') if skins else 'No skeletal skin'}; motion comes from "
                          f"{some(node_channels, 'node channel')} and {some(paths.count('weights'), 'morph weight channel')}."),
        },
        "clips": [{"name": c.name, "duration_s": clip_length(c), "channels": len(c.channels),
                   "unreadable_channels": sum(ch.status != "ok" for ch in c.channels),
                   "interpolations": sorted({ch.interpolation for ch in c.channels})} for c in scene.clips],
        "components": [{**part(c.name, c.nodes), "role": c.role,
                        "carried_by": scene.nodes[c.anchor].path if c.anchor is not None else "(scene)"}
                       for c in ctx.components.values()],
        "damaged_components": [part(name, nodes) for name, nodes in ctx.remains.items()],
        "parts_in_no_component": [part(name, nodes) for name, nodes in others.items()],
        "components_not_available": ctx.unresolved,
    }
