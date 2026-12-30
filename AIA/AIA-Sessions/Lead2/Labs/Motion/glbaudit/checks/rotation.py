"""D. Sudden rotations: the angle between the local rotations of neighbouring frames.

A step is a jump when it is larger than ``max_step_deg``, or when it stands out:
at least ``min_spike_deg`` and more than ``spike_ratio`` times the median of the
steps around it. The second rule finds a single popped key in slow motion; a
fast but steady spin has equally large neighbours and passes. So does a quick bite
or blink: it stands out against the rest that surrounds it, but it speeds up and
slows down.

Small steps of a chain add up. Twelve joints of a tail that pop by 9 degrees each
throw its tip by 108. So every node is also looked at together with all nodes that
carry it. A joint that bites or blinks throws the chain as well. That is its own
quick movement and no jump, and where the chain turns no farther than one of its
joints nothing adds up. What hangs on the chain and turns hardly any farther is only
carried along: a spine that pops takes the head and all fingers with it, and that is
one jump, of the spine.
"""
from __future__ import annotations

from typing import Any, NamedTuple

import numpy as np

from ..config import RotationContinuitySpec
from ..engine import AuditContext
from ..interfaces import PoseTrack
from ..mathx import quat_angle_deg, quat_conjugate, quat_multiply, quat_rotvec
from ..records import MODEL_SCOPE
from .common import (at, by_component, clips_to_run, exceeds, finite, first_peak, fmt, ignored_nodes, interval_around,
                     listing, names, require_local, shown, told_ignored, told_not_shown, without_ignored)

CHECK = "rotation_continuity"
#: Steps on each side that define what is ordinary. A popped key makes two large steps, so the median stays small.
NEIGHBOURS = 5
#: A step belongs to a quick but smooth movement if it is one of at least three in a row that go the same way and have at least this
#: share of its size. Wherever between two samples it begins, a movement of three frames that is eased by a cosine has three steps of at
#: least 0.155 times the largest one. A single wrong key never has, up to 1.5 frames between two keys (20 fps sampled at 30).
SMOOTH_SHARE = 1 / 7
#: The steps of a chain add up only where it turns this many times farther than each of its joints.
ADDED_UP = 1.05
#: What turns at least this share as far as something that hangs on it is the cause of its jump.
AS_FAR = 0.95


class Steps(NamedTuple):
    """The frame-to-frame rotation of one node. ``angle[k]`` leads from frame k to frame k + 1."""

    node: int
    angle: np.ndarray              # 0 where the node is hidden
    seen: np.ndarray               # bool: it is there at the beginning and at the end of the step
    ordinary: np.ndarray           # median of the neighbouring steps, only filled in where a spike is possible
    jump: np.ndarray               # bool
    quick: np.ndarray              # bool: it stands out like a jump, but belongs to a quick movement


def run(ctx: AuditContext) -> None:
    spec = ctx.config.checks.rotation_continuity
    if not spec.enabled:
        return
    ignored = ignored_nodes(ctx, spec.ignore, CHECK)
    for clip in clips_to_run(ctx, spec.clips):
        with ctx.attempt(check=CHECK, item=CHECK, clip=clip, component=MODEL_SCOPE):
            _run_clip(ctx, spec, clip, ignored)


def find_jumps(node: int, q: np.ndarray, spec: RotationContinuitySpec, there: np.ndarray | None = None, chain: bool = False) -> Steps:
    """Apply both rules to the rotations (F,4) of one node. ``there`` tells in which frames it can be seen: how a part turns while it
    is hidden is nobody's business. A whole ``chain`` may be fast, like a whip, so for it only the second rule holds."""
    seen = np.ones(len(q) - 1, dtype=bool) if there is None else there[:-1] & there[1:]
    angle = np.where(seen, finite(quat_angle_deg(q[:-1], q[1:]), "a rotation step"), 0.0)
    ordinary, spike, quick = np.zeros(len(angle)), np.zeros(len(angle), dtype=bool), np.zeros(len(angle), dtype=bool)
    way = quat_rotvec(quat_multiply(quat_conjugate(q[:-1]), q[1:]))
    for k in np.flatnonzero(angle >= spec.min_spike_deg):
        beside = np.r_[max(0, k - NEIGHBOURS):k, k + 1:min(len(angle), k + 1 + NEIGHBOURS)]
        around = angle[beside[seen[beside]]]           # a step that nobody sees is not one of 0 degrees
        ordinary[k] = np.median(around) if len(around) else angle[k]
        if angle[k] > spec.spike_ratio * ordinary[k]:
            (quick if smooth(angle, way, int(k)) else spike)[k] = True
    fast = np.array([exceeds(a, spec.max_step_deg) for a in angle], dtype=bool)
    return Steps(node, angle, seen, ordinary, spike if chain else spike | fast, quick)


def smooth(angle: np.ndarray, way: np.ndarray, k: int) -> bool:
    """Whether step k is one of at least three similar steps in a row, ``way`` being their rotation vectors."""
    alike = (way @ way[k] > 0) & (angle >= SMOOTH_SHARE * angle[k])
    first = last = k
    while first > 0 and alike[first - 1]:
        first -= 1
    while last < len(angle) - 1 and alike[last + 1]:
        last += 1
    return last - first >= 2


def largest_jump(steps: list[Steps]) -> tuple[int, int]:
    """Which of these nodes makes the largest jump, and in which step. Of equally large ones the first is told."""
    jumps = np.array([np.where(s.jump, s.angle, -1.0) for s in steps])
    k = first_peak(jumps.max(axis=0))
    return first_peak(jumps[:, k]), k


def added_up(ctx: AuditContext, track: PoseTrack, frames: np.ndarray, local: dict[int, Steps], ignored: set[int],
             spec: RotationContinuitySpec) -> list[tuple[Steps, list[Steps], int]]:
    """Chains that jump as a whole although none of their joints does: the steps of the last node, taken together with all nodes that
    carry it, those of every joint alone, and the step in question. One entry per chain, found where the steps add up to most, for the node
    nearest to the root that turns as far there."""
    turned: dict[int, tuple[np.ndarray, list[Steps]]] = {}      # orientation and joints
    start: tuple[np.ndarray, list[Steps]] = np.tile([0.0, 0.0, 0.0, 1.0], (len(frames), 1)), []
    for node in sorted(local):
        for n in [*reversed(ctx.scene.ancestors(node)), node]:
            if n not in turned:
                parent, own = ctx.scene.nodes[n].parent, track.rotation[frames, n]
                carried, joints = turned[parent] if parent is not None else start
                if n in ignored or not np.isfinite(own).all():
                    turned[n] = start                  # what hangs below is looked at from here on
                    continue
                turned[n] = quat_multiply(carried, own), joints + ([local[n]] if n in local else [])
    candidates = []
    for node in local:
        orientation, joints = turned[node]
        if len(joints) > 1:
            steps = find_jumps(node, orientation, spec, shown(ctx, track, node)[frames], chain=True)
            explained = np.any([j.jump | j.quick for j in joints], axis=0)      # by what a single joint does
            farther = steps.angle > ADDED_UP * np.max([j.angle for j in joints], axis=0)
            candidates.append((steps._replace(jump=steps.jump & ~explained & farther), joints))
    total = {node: quat_angle_deg(turned[node][0][:-1], turned[node][0][1:]) for node in local}
    out = []
    while candidates := [c for c in candidates if c[0].jump.any()]:
        best, k = largest_jump([s for s, _ in candidates])
        farthest, chain = candidates[best]
        told, own = min(((s, joints) for s, joints in candidates if s.node in {j.node for j in chain} and s.jump[k]
                         and s.angle[k] >= AS_FAR * farthest.angle[k]), key=lambda c: len(c[1]))
        out.append((told, own, k))
        # Whatever turns hardly any farther than the joints it shares with this chain jumps for the same reason.
        for i, (s, joints) in enumerate(candidates):
            shared = [j.node for j, other in zip(joints, own) if j.node == other.node]
            if shared:
                candidates[i] = s._replace(jump=s.jump & ~(told.jump & (total[shared[-1]] >= AS_FAR * s.angle))), joints
    return out


def _run_clip(ctx: AuditContext, spec: RotationContinuitySpec, clip: str, ignored: set[int]) -> None:
    track = ctx.track(clip)
    times, frames = track.grid.times, track.grid.uniform
    if frames[-1] != len(times) - 1:                    # the clip ends between two frames; do not miss a jump there
        frames = np.append(frames, len(times) - 1)
    everywhere = {c.node for c in track.clip.channels if c.path == "rotation" and c.node is not None}
    turning = everywhere & ctx.examined
    nodes = without_ignored(ctx, turning, ignored)
    worst_ok = Steps(-1, np.zeros(1), *np.zeros((4, 1), dtype=bool))
    local: dict[int, Steps] = {}
    examined = found = hidden = 0
    for component, members in by_component(ctx, nodes).items():
        good = [n for n in members if np.isfinite(track.rotation[:, n]).all()]
        for node in [n for n in members if n not in good][:1]:
            with ctx.attempt(check=CHECK, item=CHECK, clip=clip, component=component):
                require_local(ctx, track, node, track.rotation[:, node])
        if not good:
            continue
        with ctx.attempt(check=CHECK, item=CHECK, clip=clip, component=component):
            there = [shown(ctx, track, n)[frames] for n in good]
            steps = [find_jumps(n, track.rotation[frames, n], spec, seen) for n, seen in zip(good, there)]
            examined, hidden = examined + len(good), hidden + sum(not seen.all() for seen in there)
            local.update({s.node: s for s in steps})
            largest = max(steps, key=lambda s: s.angle.max(initial=0.0))
            bad = [s for s in steps if s.jump.any()]
            peak = first_peak(largest.angle) if len(largest.angle) else 0
            ctx.recorder.measure("rotation", {
                "clip": clip, "component": component, "node": ctx.scene.nodes[largest.node].name,
                "largest_step_deg": largest.angle.max(initial=0.0), "time_s": times[frames[min(peak + 1, len(frames) - 1)]],
                "jumps": sum(int(s.jump.sum()) for s in bad), "nodes_examined": len(good)})
            if bad:
                found += 1
                worst, k = largest_jump(bad)
                _report(ctx, spec, clip, component, [bad[worst], *bad[:worst], *bad[worst + 1:]], k, times[frames])
            elif largest.angle.max(initial=0.0) > worst_ok.angle.max():
                worst_ok = largest
    with ctx.attempt(check=CHECK, item=CHECK, clip=clip, component=MODEL_SCOPE):
        for steps, joints, k in added_up(ctx, track, frames, local, ignored, spec):
            found += 1
            _report(ctx, spec, clip, ctx.component_of(steps.node), [steps], k, times[frames], joints)
    if found or (nodes and not examined):
        return
    step = float(worst_ok.angle.max())
    later = float(times[frames[min(first_peak(worst_ok.angle) + 1, len(frames) - 1)]])
    ctx.recorder.ok(
        check=CHECK, item=CHECK, clip=clip, component=MODEL_SCOPE, measured=step, expected=f"<= {spec.max_step_deg:g}",
        threshold=spec.max_step_deg, units="deg per frame", time_s=later,
        message=(f"no sudden rotation on {examined} rotating nodes; the fastest is "
                 f"{ctx.scene.nodes[worst_ok.node].name} with {fmt(step)} deg per frame" if worst_ok.node >= 0 else
                 f"none of the {examined} nodes with a rotation channel turns{' while it can be seen' if hidden else ''}" if examined else
                 "no node has a rotation channel in this clip" if not everywhere else
                 "no node of the shown scene has a rotation channel in this clip") + told_ignored(turning, nodes),
        evidence={"nodes_examined": examined, "frames": len(frames), "ignored_nodes": names(ctx, sorted(ignored)),
                  "fastest_node": ctx.scene.nodes[worst_ok.node].path if worst_ok.node >= 0 else "none"},
        limitations=["Looks at rotations on whole frames only, of every node by itself and of whole chains. A jump of a position is not "
                     "detected here, nor a key that pops out and back between two frames.",
                     "Where keys lie several frames apart, interpolation turns a wrong key into a quick movement. That is no jump, so "
                     "it passes.",
                     f"Smooth but too fast motion below {spec.max_step_deg:g} deg per frame passes. So does a jump of a chain in a frame in which "
                     "one of its joints makes a quick movement of its own.",
                     *([f"{hidden} nodes are scaled to nothing for a while. How they turn meanwhile is left out."] if hidden else []),
                     *told_not_shown(everywhere, turning)])


def _report(ctx: AuditContext, spec: RotationContinuitySpec, clip: str, component: str, bad: list[Steps], k: int,
            times: np.ndarray, joints: list[Steps] | None = None) -> None:
    """One record for all jumps of a component, or for a chain whose ``joints`` only jump together. The first of the nodes and its step ``k``
    are told."""
    track, worst = ctx.track(clip), bad[0]
    node = ctx.scene.nodes[worst.node]
    channel = track.clip.channel(worst.node, "rotation")
    interpolation = channel.interpolation if channel else "none"
    step, before, after = float(worst.angle[k]), float(times[k]), float(times[k + 1])
    rows = [int(np.searchsorted(track.grid.times, t)) for t in (before, after)]
    jumps = sorted(((float(times[i + 1]), ctx.scene.nodes[s.node].name, float(s.angle[i]))
                    for s in bad for i in np.flatnonzero(s.jump)))
    absolute = exceeds(step, spec.max_step_deg) and not joints
    around = float(worst.ordinary[k]) if step >= spec.min_spike_deg else float(np.median(worst.angle[worst.seen]))
    beside = [float(worst.angle[i]) for i in (k - 1, k + 1) if 0 <= i < len(worst.angle) and worst.seen[i]]
    text = f"{node.name} jumps by {fmt(step)} deg between two frames {at(ctx, after)}"
    if joints:
        single = max(float(j.angle[k]) for j in joints)
        text += (f": {len(joints)} joints from {ctx.scene.nodes[joints[0].node].name} to {node.name} add up, none of them turns by more than "
                 f"{fmt(single)} deg")
    elif interpolation == "STEP":
        text += "; its channel uses STEP interpolation, so it holds each key and then jumps"
    elif beside:
        text += f"; the step{'s' if len(beside) > 1 else ''} beside it {'are' if len(beside) > 1 else 'is'} {' and '.join(map(fmt, beside))} deg"
    if len(jumps) > 1:
        text += f" ({len(jumps)} jumps in {component}: {listing(sorted({j[1] for j in jumps}))})"
    evidence: dict[str, Any] = {
        "node": node.path, "interpolation": interpolation, "median_of_neighbouring_steps_deg": around, "steps_beside_it_deg": beside,
        "rule": f"above {spec.max_step_deg:g} deg per frame" if absolute
        else f"at least {spec.min_spike_deg:g} deg and more than {spec.spike_ratio:g} x its neighbours",
        "rotation_vector_before_deg": np.degrees(quat_rotvec(track.rotation[rows[0], worst.node])),
        "rotation_vector_after_deg": np.degrees(quat_rotvec(track.rotation[rows[1], worst.node])),
        "key_at_jump": bool(track.grid.is_keyframe[rows[1]]),
        "jumps": [{"time_s": t, "node": n, "step_deg": a} for t, n, a in jumps[:20]], "jump_count": len(jumps)}
    if joints:
        evidence["steps_of_single_joints_deg"] = {ctx.scene.nodes[j.node].name: float(j.angle[k]) for j in joints[:40]}
    stretch = interval_around(np.arange(len(worst.jump)), worst.jump, k)
    assert stretch is not None                          # k is a jump itself
    ctx.recorder.add(
        check=CHECK, item=CHECK, code="ROTATION_DISCONTINUITY", clip=clip, component=component, measured=step,
        expected=f"<= {spec.max_step_deg:g}" if absolute else f"<= {fmt(max(spec.min_spike_deg, spec.spike_ratio * around))}",
        threshold=spec.max_step_deg if absolute else max(spec.min_spike_deg, spec.spike_ratio * around),
        units="deg per frame", time_s=after, interval_s=(times[int(stretch[0])], times[int(stretch[1]) + 1]), message=text,
        evidence=evidence,
        limitations=[("Measures the rotation of the node together with all nodes above it" if joints else "Measures the local rotation")
                     + " between neighbouring frames. A snap that is wanted (a gear, a cut) looks the same; list such nodes under ignore."])
