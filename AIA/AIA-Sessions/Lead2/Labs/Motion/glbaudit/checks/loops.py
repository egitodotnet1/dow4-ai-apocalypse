"""D. Loop seams: does a looping clip end where it began, and at the same speed?

The pose is compared between the first sample and the clip end, node by node in
local coordinates. ``q`` and ``-q`` are the same rotation, and a wheel that made
whole turns is back where it started. Travel that the configuration declares is
left out for the root: the component along the direction of travel in a forward
clip, the yaw in a turning clip. In a file without a hierarchy the curves of every
part contain that travel. Such a part closes if it is back at its place, or where the
travel takes it.

Small errors of a chain add up, and far from a joint a small error is large. So the
places in the world are compared as well, for all nodes that close within their own
limits: with where they began, or with where the declared travel takes that place.

The speed is compared across the seam. The yardstick is the largest speed change
between two frames inside the clip, so linear interpolation between sparse keys,
which changes speed at every key, is no finding.

What is scaled to nothing at the seam cannot be seen there, and has no speed. A lamp
that is off when the clip ends and on when it starts again is switched there. That is as
sharp as a switch in the middle of the clip, and as little of a fault.
"""
from __future__ import annotations

import contextlib
from typing import Any, NamedTuple

import numpy as np

from ..config import ClipSelection, LoopSpec
from ..engine import AuditContext, Blocked
from ..interfaces import PoseTrack
from ..mathx import (angle_between_deg, quat_angle_deg, quat_conjugate, quat_multiply, quat_rotvec, quat_to_matrix,
                     transform_points)
from ..records import MODEL_SCOPE
from .common import (SWITCHED, by_component, clips_to_run, exceeds, finite, fmt, ignored_nodes, is_loop, listing, ratio, require_local,
                     rotation_part, rounding, shown, told_ignored, told_not_shown, without_ignored)
from .locomotion import heading, movement, travel_direction

CHECK = "loops"
KINDS = ("rotation", "translation", "scale", "weights")
#: A speed jump is worth a word when it exceeds this share of the top speed of the node ...
AUDIBLE_SHARE = 0.1
#: ... and when, within one frame, it displaces the node by this share of the allowed pose mismatch.
AUDIBLE_STEP = 0.05
#: With fewer sampled poses there is no speed change inside the clip that the one at the seam could be compared with.
MIN_POSES = 5
#: What is told instead of a ratio where the speed was looked at and stays nearly the same.
NO_CHANGE = "no change worth a word"


class Mismatch(NamedTuple):
    node: int
    kind: str
    value: float
    limit: float
    units: str
    first: Any
    last: Any
    slack: float = 0.0                 # how exactly a length is known, see ``rounding``
    travels: bool = False              # the declared travel is left out of the value

    @property
    def share(self) -> float:
        return ratio(self.value, self.limit)

    @property
    def broken(self) -> bool:
        return exceeds(self.value, self.limit, self.slack)


class Travel(NamedTuple):
    """The travel of the root that the configuration declares, as far as it really went from the first sample to the last."""

    root: int
    mode: str
    lap: np.ndarray | None             # matrix (4,4) that takes every place of the scene along, None if the pose of the root is unknown


class Place(NamedTuple):
    """The point that is farthest from where it belongs when the clip starts again."""

    node: int
    value: float
    slack: float
    last: np.ndarray                   # where it is at the clip end
    expected: np.ndarray
    belongs: str                       # words for ``expected``
    chain: tuple[int, ...]             # the examined nodes that move it, from the point upwards


class SeamSpeed(NamedTuple):
    node: int
    kind: str
    ratio: float
    at_seam: float
    inside: float
    before: np.ndarray
    after: np.ndarray


def run(ctx: AuditContext) -> None:
    spec = ctx.config.checks.loops
    if not spec.enabled:
        return
    ignored = ignored_nodes(ctx, spec.ignore, CHECK)
    for clip in clips_to_run(ctx, ClipSelection()):
        if is_loop(ctx, clip):
            with ctx.attempt(check=CHECK, item=CHECK, clip=clip, component=MODEL_SCOPE):
                _run_clip(ctx, spec, clip, ignored)


def _run_clip(ctx: AuditContext, spec: LoopSpec, clip: str, ignored: set[int]) -> None:
    track = ctx.track(clip)
    end = float(track.grid.times[-1])
    everywhere = set(track.clip.animated_nodes())
    animated = everywhere & ctx.examined
    nodes, travel = without_ignored(ctx, animated, ignored), declared_travel(ctx, clip, track)
    rows = seam_frames(track)
    compared: list[Mismatch] = []
    fastest: SeamSpeed | None = None
    out_of_place: set[int] = set()                     # nodes that are reported themselves
    blocked = broken = hidden = switches = 0
    for component, members in by_component(ctx, nodes).items():
        mismatches: list[Mismatch] = []
        speeds: list[SeamSpeed] = []
        switched: list[int] = []
        for node in members:
            before = len(ctx.recorder.records)
            with ctx.attempt(check=CHECK, item=CHECK, clip=clip, component=component):
                there = shown(ctx, track, node)[[0, -1]]
                found, carried = pose_mismatch(ctx, spec, track, node, travel, there)
                mismatches += found
                hidden += not there.any()
                if there.any() and not found:
                    switched.append(node)
                if there.all():
                    speeds += seam_speeds(ctx, track, spec, node, rows, travel.lap[:3, :3] if carried and travel.lap is not None else None)
            blocked += len(ctx.recorder.records) > before
        if switched:
            switches += len(switched)
            ctx.recorder.observe(kind="switched_at_the_seam", clip=clip, component=component, time_s=end, value=len(switched), units="nodes", detail=(
                f"{listing([ctx.scene.nodes[n].name for n in switched])}: hidden (scaled to nothing) at one end of the clip and in full size at "
                "the other. So it is switched on or off where the loop starts again, which is no broken loop"))
        if not mismatches:
            continue
        with ctx.attempt(check=CHECK, item=CHECK, clip=clip, component=component):
            compared += mismatches
            worst = max(mismatches, key=lambda m: m.share)
            jump, snaps = max(speeds, key=lambda s: s.ratio, default=None), any(m.broken for m in mismatches)
            ctx.recorder.measure("loops", {
                "clip": clip, "component": component, "node": ctx.scene.nodes[worst.node].name, "property": worst.kind,
                "mismatch": worst.value, "limit": worst.limit, "units": worst.units,
                "speed_ratio_at_seam": jump.ratio if jump else None if snaps or len(rows) < MIN_POSES else NO_CHANGE})
            if snaps:
                broken += 1
                out_of_place.update(m.node for m in mismatches if m.broken)
                _report_pose(ctx, clip, component, mismatches, end)
                continue                       # a pose that snaps back makes the speed at the seam meaningless
            if jump and (fastest is None or jump.ratio > fastest.ratio):
                fastest = jump
            if jump and exceeds(jump.ratio, spec.max_velocity_ratio):
                _report_speed(ctx, spec, clip, component, jump, end)
    place = added_up(ctx, track, nodes, ignored | out_of_place, travel)
    shift = place.value if place else 0.0
    if place and exceeds(shift, spec.max_world_shift, place.slack):
        broken += 1
        _report_shift(ctx, spec, clip, place, compared, end)
    if broken or (blocked and not compared):
        return
    worst = max(compared, key=lambda m: m.share, default=Mismatch(-1, "rotation", 0.0, spec.max_rotation_deg, "deg", 0, 0))
    count, left_out = len(nodes) - blocked - hidden - switches, hidden + switches
    how = " or ".join(["hidden (scaled to nothing)"] * bool(hidden) + ["switched on or off"] * bool(switches))
    if compared:
        text = (f"the last pose matches the first on {count} animated nodes; the largest mismatch is {fmt(worst.value)} {worst.units} "
                f"({worst.kind} of {ctx.scene.nodes[worst.node].name})")
        if left_out:
            text += f". {left_out} more {'are' if left_out > 1 else 'is'} {how} where the clip starts again and not compared"
    elif left_out:
        text = (f"all {left_out} animated nodes are" if left_out > 1 else "the only animated node is") + \
            f" {how} where the clip starts again, so {'nobody sees a jump' if hidden else 'nothing snaps'}"
    else:
        text = "no node is animated in this clip, so it loops trivially" if not everywhere else \
            "no node of the shown scene is animated in this clip, so it loops trivially"
    speed = fastest.ratio if fastest else NO_CHANGE if len(rows) >= MIN_POSES else "not measurable"
    unread = [info.name for info in ctx.scene.nodes if info.mesh is not None and info.skin is None and ctx.scene.geometry(info.index) is None
              and nodes & {info.index, *ctx.scene.ancestors(info.index)}]
    ctx.recorder.ok(
        check=CHECK, item=CHECK, clip=clip, component=MODEL_SCOPE, measured=worst.value, expected=f"<= {worst.limit:g}",
        threshold=worst.limit, units=worst.units, time_s=end, message=text + told_ignored(animated, nodes),
        evidence={"nodes_compared": count, "nodes_not_evaluated": blocked, **({"nodes_hidden_at_the_seam": hidden} if hidden else {}),
                  **({"nodes_switched_at_the_seam": switches} if switches else {}),
                  "ignored_nodes": [ctx.scene.nodes[n].name for n in sorted(ignored)],
                  "largest_shift_in_the_world": shift, "allowed_shift_in_the_world": spec.max_world_shift,
                  "largest_speed_ratio_at_seam": speed},
        answers=("LOOP_BROKEN", *(("LOOP_VELOCITY_JUMP",) if len(rows) >= MIN_POSES else ())),
        limitations=["Compares the first sample with the clip end, node by node and for places in the world. Travel of the root that the "
                     "configuration declares is left out.", *told_not_shown(everywhere, animated),
                     *([f"The mesh of {listing(unread)} cannot be read, so of it only the origin of its node is compared."] if unread else [])])


def declared_travel(ctx: AuditContext, clip: str, track: PoseTrack) -> Travel | None:
    """What is no mismatch at the seam. If the root cannot be found nothing is excused; the root check of ``locomotion`` reports that the
    configuration names a root that does not exist."""
    spec, up = ctx.clip_spec(clip).locomotion, np.asarray(ctx.config.model.up)
    if ctx.config.model.root is None or spec is None or spec.mode not in ("forward", "turning"):
        return None
    try:
        root = ctx.select_one(ctx.config.model.root)
    except Blocked:
        return None
    lap = None
    with contextlib.suppress(Blocked):                 # a root that cannot be evaluated is reported as a node of its own
        ctx.require_pose(track, [root])
        begin, end = finite(track.world[[0, -1], root, :3, 3], "the root position")
        if spec.mode == "forward":
            along = travel_direction(ctx, clip)
            lap = movement(up, begin, 0.0, along * float((end - begin) @ along))
        else:
            lap = movement(up, begin, float(heading(ctx, track, root).yaw[-1]), np.zeros(3))
    return Travel(root, spec.mode, lap)


def added_up(ctx: AuditContext, track: PoseTrack, nodes: set[int], leave_out: set[int], travel: Travel | None) -> Place | None:
    """The place that is farthest from where it belongs at the seam, among the origins of all nodes that an examined node moves and the
    corners of the boxes around their meshes.

    What hangs below a node that is reported or ignored itself is compared as that node sees it, so its error does not count twice."""
    known = travel is None or travel.lap is not None
    worst: Place | None = None
    for info in ctx.scene.nodes:
        node, chain = info.index, [info.index, *ctx.scene.ancestors(info.index)]
        carrier = next((n for n in chain if n in leave_out), None)
        own = chain if carrier is None else chain[:chain.index(carrier)]
        if not nodes & set(own) or info.skin is not None or carrier is None and not known:         # a skinned mesh is where its joints are
            continue
        first, last = track.world[0, node], track.world[-1, node]
        if not np.isfinite([first, last]).all() or not shown(ctx, track, node)[[0, -1]].all():
            continue
        if carrier is not None:
            before, after = track.world[[0, -1], carrier]
            if not np.isfinite([before, after]).all() or np.linalg.cond(before[:3, :3]) > 1e9:
                continue
            options = [(after @ np.linalg.inv(before) @ first, f"where it belongs on {ctx.scene.nodes[carrier].name}")]
        else:
            options = [(travel.lap @ first, "where the declared travel takes it")] if travel is not None else []
            options.append((first, "where it starts"))
        points, geometry = np.zeros((1, 3)), ctx.scene.geometry(node) if info.mesh is not None else None
        if geometry is not None and len(geometry.positions):
            low, high = geometry.positions.min(axis=0), geometry.positions.max(axis=0)
            points = np.array([np.where([k & 1, k & 2, k & 4], high, low) for k in range(8)] + [np.zeros(3)])
        seen, found = transform_points(last, points), []
        for pose, words in options:
            expected = transform_points(pose, points)
            away = np.linalg.norm(seen - expected, axis=1)
            k = int(np.argmax(away))
            found.append(Place(node, float(away[k]), rounding(seen, expected), seen[k], expected[k], words, tuple(n for n in own if n in nodes)))
        nearest = min(found, key=lambda p: round(p.value, 9))              # on the axis of a turn both are the same place
        if worst is None or nearest.value > worst.value:
            worst = nearest
    return worst


def pose_mismatch(ctx: AuditContext, spec: LoopSpec, track: PoseTrack, node: int, travel: Travel | None, there: np.ndarray
                  ) -> tuple[list[Mismatch], bool]:
    """All four properties of one node, first sample against clip end, and whether the declared travel carries it. ``there``: whether it can be
    seen at both. Nothing is compared if it is hidden at both, or hidden at one and in full size at the other: then it is switched there."""
    q, t, s = (a[[0, -1], node] for a in (track.rotation, track.translation, track.scale))
    require_local(ctx, track, node, track.rotation[:, node], track.translation[:, node], track.scale[:, node],
                  *([track.weights[node]] if node in track.weights else []))
    full = np.linalg.norm(track.world[:, node, :3, :3], axis=(1, 2))
    if not there.all() and (not there.any() or full[[0, -1]][there].min() >= SWITCHED * full.max()):
        return [], False
    unit = ctx.config.model.length_unit
    size = Mismatch(node, "scale", float(np.abs(s[1] - s[0]).max()), spec.max_scale, "scale factor", s[0], s[1])
    if not there.all():
        return [size], False                           # it appears or vanishes at the seam; nobody sees how it is turned before that
    offset = in_world_length(ctx, track, node, t[1] - t[0])
    slack = rounding(in_world_length(ctx, track, node, t)) if offset.any() else 0.0
    angle = float(quat_angle_deg(q[0], q[1]))
    travels = travel is not None and node == travel.root
    if travels and travel.mode == "forward":
        along = travel_direction(ctx, track.clip.name)
        offset = offset - along * float(offset @ along)
    if travels and travel.mode == "turning":             # a turn about the up direction is its travel, only a tilt is left
        parent, up = ctx.scene.nodes[node].parent, np.asarray(ctx.config.model.up)
        if parent is not None:
            ctx.require_pose(track, [parent])
            up = rotation_part(track.world[0, parent, :3, :3]).T @ up
        angle = float(angle_between_deg(quat_to_matrix(quat_multiply(q[1], quat_conjugate(q[0]))) @ up, up))
    placed = lambda turn, way, carried: [Mismatch(node, "rotation", turn, spec.max_rotation_deg, "deg", q[0], q[1], 0.0, carried),
                                         Mismatch(node, "translation", way, spec.max_translation, unit, t[0], t[1], slack, carried)]
    out = placed(angle, float(np.linalg.norm(offset)), travels)
    if travel is not None and any(m.broken for m in out) and beside_the_root(ctx, spec, track, node, travel.root):
        ctx.require_pose(track, [travel.root, node], weights=False)
        if travel.lap is None:
            raise Blocked(f"nobody knows where the declared travel of {ctx.scene.nodes[travel.root].name} takes {ctx.scene.nodes[node].name}",
                          evidence={"root": ctx.scene.nodes[travel.root].path, "node": ctx.scene.nodes[node].path})
        moved = placed(*apart(travel.lap @ track.world[0, node], track.world[-1, node]), True)
        out = min(out, moved, key=lambda pair: max(m.share for m in pair))
    carried = out[0].travels
    out.append(size)
    if node in track.weights and track.weights[node].shape[1]:
        w = track.weights[node][[0, -1]]
        out.append(Mismatch(node, "weights", float(np.abs(w[1] - w[0]).max()), spec.max_weight, "weight", w[0], w[1]))
    return out, carried


def beside_the_root(ctx: AuditContext, spec: LoopSpec, track: PoseTrack, node: int, root: int) -> bool:
    """Whether the curves of a node may contain the movement of the root, as in a file without a hierarchy: neither of them hangs below the
    other, and what carries the node is at the same place when the clip starts again."""
    above = ctx.scene.ancestors(node)
    if root in (node, *above) or node in ctx.scene.ancestors(root):
        return False
    if not above:
        return True
    ctx.require_pose(track, above[:1], weights=False)
    turn, way = apart(*track.world[[0, -1], above[0]])
    return not exceeds(turn, spec.max_rotation_deg) and not exceeds(way, spec.max_translation, rounding(track.world[[0, -1], above[0], :3, 3]))


def apart(a: np.ndarray, b: np.ndarray) -> tuple[float, float]:
    """Angle in degrees and distance between two poses (4,4). It does not matter whether both are mirrored."""
    turn = np.linalg.norm(rotation_part(a[:3, :3]) - rotation_part(b[:3, :3])) / 8.0 ** 0.5             # sine of half the angle
    return float(np.degrees(2.0 * np.arcsin(min(1.0, turn)))), float(np.linalg.norm(a[:3, 3] - b[:3, 3]))


def in_world_length(ctx: AuditContext, track: PoseTrack, node: int, moves: np.ndarray) -> np.ndarray:
    """Local displacements (..., 3) of a node as its parent places them at the clip end. Where nothing is displaced the
    parent need not even be known."""
    parent = ctx.scene.nodes[node].parent
    if parent is None or not moves.any():
        return moves
    ctx.require_pose(track, [parent])
    return moves @ track.world[-1, parent, :3, :3].T


def seam_frames(track: PoseTrack) -> np.ndarray:
    """The samples between which speeds are measured: the frames, with the clip end as the last one."""
    grid = track.grid
    rows = grid.uniform
    if rows[-1] != len(grid) - 1:              # let the last interval end at the clip end, but never make it tiny
        short = grid.times[-1] - grid.times[rows[-1]] < 0.5 / grid.fps
        rows = np.append(rows[:-1] if short else rows, len(grid) - 1)
    return rows


def seam_speeds(ctx: AuditContext, track: PoseTrack, spec: LoopSpec, node: int, rows: np.ndarray, turn: np.ndarray | None) -> list[SeamSpeed]:
    """Speed change across the seam relative to the largest one between frames, for every property that moves. Empty if it is too small
    to be noticed. ``turn``: matrix (3,3) by which the model faces another way when the clip starts again."""
    if len(rows) < MIN_POSES:
        return []
    grid = track.grid
    step = np.diff(grid.times[rows])[:, None]
    q = track.rotation[rows, node]
    speeds = {"rotation": np.degrees(quat_rotvec(quat_multiply(quat_conjugate(q[:-1]), q[1:]))) / step,
              "translation": in_world_length(ctx, track, node, np.diff(track.translation[rows, node], axis=0)) / step,
              "scale": np.diff(track.scale[rows, node], axis=0) / step}
    if node in track.weights:
        speeds["weights"] = np.diff(track.weights[node][rows], axis=0) / step
    limits = dict(zip(KINDS, (spec.max_rotation_deg, spec.max_translation, spec.max_scale, spec.max_weight)))
    out = []
    for kind, v in speeds.items():
        top = np.linalg.norm(v, axis=1).max()
        inside = float(np.linalg.norm(np.diff(v, axis=0), axis=1).max())
        after = v[0] if turn is None or kind != "translation" else turn @ v[0]
        seam = float(np.linalg.norm(after - v[-1]))
        if seam > AUDIBLE_SHARE * top and seam / grid.fps > AUDIBLE_STEP * limits[kind] and inside > 0:
            out.append(SeamSpeed(node, kind, seam / inside, seam, inside, v[-1], after))
    return out


def _report_pose(ctx: AuditContext, clip: str, component: str, mismatches: list[Mismatch], end: float) -> None:
    bad = sorted((m for m in mismatches if m.broken), key=lambda m: -m.share)
    worst = bad[0]
    node = ctx.scene.nodes[worst.node]
    what = {"rotation": "is turned by", "translation": "is displaced by", "scale": "differs in scale by",
            "weights": "differs in a morph weight by"}[worst.kind]
    unit = f" {worst.units}" if worst.kind in ("rotation", "translation") else ""
    others = f"; {len(bad) - 1} more mismatch{'es' if len(bad) > 2 else ''} in {component}" if len(bad) > 1 else ""
    ctx.recorder.add(
        check=CHECK, item=CHECK, code="LOOP_BROKEN", clip=clip, component=component, measured=worst.value,
        expected=f"<= {worst.limit:g}", threshold=worst.limit, units=worst.units, time_s=end,
        message=f"the loop snaps: at the end {node.name} {what} {fmt(worst.value)}{unit} against the start"
                f"{', the declared travel left out' if worst.travels else ''}, allowed are {worst.limit:g}{unit}{others}",
        evidence={"node": node.path, "property": worst.kind, "first": worst.first, "last": worst.last,
                  "mismatches": [{"node": ctx.scene.nodes[m.node].name, "property": m.kind, "value": m.value,
                                  "units": m.units, "limit": m.limit} for m in bad[:20]]},
        limitations=["Compares the first sample with the clip end in local coordinates. If the last key is meant to be one "
                     "frame before the loop point, the clip is reported although a player may blend over it."])


def _report_shift(ctx: AuditContext, spec: LoopSpec, clip: str, place: Place, compared: list[Mismatch], end: float) -> None:
    """The nodes of a chain close within their limits, but its end does not."""
    info, unit = ctx.scene.nodes[place.node], ctx.config.model.length_unit
    turns = {n: next((m.value for m in compared if m.node == n and m.kind == "rotation"), 0.0) for n in place.chain}
    off = {m.node for m in compared if m.kind != "weights" and m.share > 0.01} & set(place.chain) or set(place.chain)
    cause = f"the errors of {len(off)} nodes add up" if len(off) > 1 else \
        f"a small error of {ctx.scene.nodes[min(off)].name} is a large one that far away from it"
    ctx.recorder.add(
        check=CHECK, item=CHECK, code="LOOP_BROKEN", clip=clip, component=ctx.component_of(place.node), measured=place.value,
        expected=f"<= {spec.max_world_shift:g}", threshold=spec.max_world_shift, units=unit, time_s=end,
        message=f"the loop snaps: at the end {info.name} is {fmt(place.value)} {unit} away from {place.belongs}, allowed are "
                f"{spec.max_world_shift:g} {unit}. Every node stays within its own limit, but {cause}",
        evidence={"node": info.path, "property": "place in the world", "place_at_the_end": place.last, "expected_place": place.expected,
                  "rotation_mismatch_of_the_chain_deg": {ctx.scene.nodes[n].name: turns[n] for n in place.chain[:40]},
                  "largest_allowed_per_node_deg": spec.max_rotation_deg},
        limitations=["Compares the first sample with the clip end for node origins and the corners of the boxes around meshes. The end of a "
                     "part without a mesh is not known, nor that of a skinned mesh beyond its joints."])


def _report_speed(ctx: AuditContext, spec: LoopSpec, clip: str, component: str, jump: SeamSpeed, end: float) -> None:
    node = ctx.scene.nodes[jump.node]
    unit = {"rotation": "deg/s", "translation": f"{ctx.config.model.length_unit}/s", "scale": "1/s",
            "weights": "1/s"}[jump.kind]
    ctx.recorder.add(
        check=CHECK, item=CHECK, code="LOOP_VELOCITY_JUMP", clip=clip, component=component, measured=jump.ratio,
        expected=f"<= {spec.max_velocity_ratio:g}", threshold=spec.max_velocity_ratio,
        units="x the largest speed change inside the clip", time_s=end,
        message=f"the pose of {node.name} closes, but its {jump.kind} speed jumps by {fmt(jump.at_seam)} {unit} at the loop "
                f"point; inside the clip it never changes by more than {fmt(jump.inside)} {unit} per frame",
        evidence={"node": node.path, "property": jump.kind, "speed_before_seam": jump.before,
                  "speed_after_seam": jump.after, "speed_change_at_seam": jump.at_seam,
                  "largest_speed_change_inside": jump.inside, "units": unit},
        limitations=["Speeds are averages over one frame. A stop or a bounce that is wanted exactly at the loop point looks "
                     "the same."], answers=("LOOP_BROKEN",))
