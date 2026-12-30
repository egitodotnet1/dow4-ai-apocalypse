"""A. Independent motion: does every part move by itself, and not like another part?

Own motion is read from the **local** curves of a component, so a part that is
merely carried around has none. Two components are compared through the mean-free
curves of their nodes. Every property of a node (rotation, translation, scale,
each morph target) is a separate block, and a fixed rotation or reflection may
be applied inside a block but never across blocks:

    similarity = sum over blocks of ||A' B||_* / sum over nodes of ||a|| ||b||      (nuclear norm)

It is 1 if and only if every node of B repeats its counterpart in A, each with an
amplitude factor of its own and a fixed axis change per block. Only nodes that
have a counterpart count, provided that they hold at least half of the motion on
both sides: one more finger that wiggles does not make a copied arm independent.
Neither do two fingers that wiggle each in its own rhythm, as long as they are
next to nothing beside the rest.
Mixing blocks would be wrong: hip = sin(wt), knee = cos(wt)
could then be rotated into the same pair with any other phase. For the same
reason corresponding nodes are found by name and order, never by their curves:
pairing hip with knee would explain a quarter period as well.

Decisions that are not obvious
------------------------------
* **Copy or mirror image** is decided by what both parts do on the model, seen from the
  nearest node above both, because rigs orient the joints of left and right limbs as they
  like. Only if that view shows neither, their own curves are asked. A mirror image needs
  one plane for all nodes: a reflection keeps one component of a rotation and reverses two.
* **Circular motion with a phase offset.** A tentacle that swirls on a cone and a
  second one that swirls a quarter turn later are related by a fixed rotation, so
  the similarity is 1 although they never point the same way at the same time.
  An axis change that merely stands in for a time shift is no shared timing: if
  the unrotated curves agree after a shift of more than a frame, the pair counts
  as phase shifted, not as synchronized.
* **A pure sine and its negative** are at the same time a reversed hinge and a copy
  half a period later. The contract calls the reversed hinge mirrored, so do we.
* **Spinning parts.** Beyond half a turn from the mean pose the rotation vector is
  ambiguous, so the turned angle is accumulated from frame to frame. All steady
  spins are straight lines and therefore proportional, and a saw that turns all the
  time holds a hundred times the motion of the arm that carries it. So the steady part
  of a spin is taken out as long as anything else moves. Where nothing else does,
  two wheels share their motion only if they are equally fast.
* **A copy that is late** by one frame, or by one key of the file, has the same timing for
  every eye that watches it. It is called synchronized, not phase shifted. That must not
  depend on the rate of the audit, so delays between two frames are tried as well.
* **Files without a hierarchy.** Where parts do not hang below the root, their curves contain
  its movement. They are looked at from the root as well, and only what moves both in the
  scene and against the root moves by itself: a part that is carried does not, and neither
  does a stone that the model walks past.
* **Parts that are switched off** by scaling them to nothing keep the pose in which they
  were last seen. Switching is no motion, and being away is no standstill.
* **An eye on an arm is not the arm.** Its pulse belongs to the checks of surfaces. That it
  turns or moves counts for the arm like the motion of any other node.
* **Units.** Curves are divided by the configured ``min_*`` values. That makes
  degrees and metres comparable by what the user calls the smallest real motion.
"""
from __future__ import annotations

import contextlib
import re
from collections import Counter
from dataclasses import dataclass, replace
from functools import cached_property
from itertools import combinations
from typing import Any, Callable, Iterable, NamedTuple

import numpy as np

from ..config import IndependentMotionItem
from ..engine import AuditContext, Blocked, ResolvedComponent
from ..mathx import matrix_to_quat, quat_conjugate, quat_multiply, quat_rotvec, quat_to_matrix
from .common import (ROUNDING_ABS, Extent, around, as_last_seen, clips_to_run, exceeds, finite, first_peak, fmt, is_loop, judge,
                     largest_range, linear_at_largest_scale, listing, mesh_lengths, most_mobile_vertex, names, ratio,
                     rotation_part, rotation_range, runs, shown)

CHECK = "independent_motion"
KINDS = ("rotation", "translation", "scale", "deformation")
#: What a node does as a whole. Its deformation moves only its own surface.
POSE = KINDS[:3]
FINDINGS = {"duplicated": "MOTION_DUPLICATED", "mirrored": "MOTION_MIRRORED", "synchronized": "MOTION_SYNCHRONIZED",
            "phase_shifted": "MOTION_PHASE_SHIFTED_COPY"}
#: A part that has turned this far at the end of the clip goes round and round. Nearly a full turn, because the last frame may lie before the end.
SPIN_DEG = 340.0
#: Nodes that stay below this share of every minimum are noise and take no part in the comparison.
NOISE_SHARE = 0.05
#: With fewer frames nearly any two motions look alike (two frames always correlate perfectly).
MIN_FRAMES = 5
#: Share of the motion of both components that nodes with a counterpart must hold, or there is nothing to compare.
COMMON_SHARE = 0.5
#: Counterparts with a timing of their own are left out if together they hold no more than this share of the motion of both components.
OWN_TIMING = 0.05
#: A copy may be late by one key of the file, but nobody calls a longer delay than this, in seconds, the same time.
LONGEST_KEY_STEP = 0.05
#: Below this similarity no delay of a frame or a key explains the difference: at two cycles per second it still leaves 0.8.
MAYBE_LATE = 0.25
#: Steps from frame to frame below this share of the largest one are no movement.
STILL_SHARE = 1e-3


class Watched(NamedTuple):
    """What one item of ``surfaces`` examines on a node: the whole node, or only some of its morph targets."""

    item: str
    clips: tuple[str, ...]
    targets: frozenset[int] | None


def run(ctx: AuditContext) -> None:
    watched = _surfaces(ctx)
    for item in ctx.config.checks.independent_motion:
        for clip in clips_to_run(ctx, item.clips):
            _run_clip(ctx, item, clip, watched)


def _surfaces(ctx: AuditContext) -> dict[int, list[Watched]]:
    """Nodes that have a check of their own because they pulsate. An eye that sits on an arm must not count as motion of the arm."""
    out: dict[int, list[Watched]] = {}
    for item in ctx.config.checks.surfaces:
        with contextlib.suppress(Blocked):             # the check itself reports what is wrong with its selectors
            targets: dict[int, set[int] | None] = {}
            for surface in ctx.surfaces(item).members:
                targets[surface.node] = None if surface.targets is None else {*(targets.get(surface.node) or ()), *surface.targets}
            for node, some in targets.items():
                out.setdefault(node, []).append(Watched(item.name, tuple(ctx.clip_names(item.clips)), None if some is None else frozenset(some)))
    return out


# =================================================================== own motion
@dataclass(frozen=True)
class OwnMotion:
    """Ranges of the local curves of one node. Lengths are world lengths."""

    node: int
    rotation: Extent
    translation: Extent
    scale: Extent
    deformation: Extent


class Leading(NamedTuple):
    """The own-motion quantity of a component that comes closest to, or exceeds, its minimum most."""

    kind: str
    value: float
    ratio: float
    node: int
    extent: Extent


class ClipMotion:
    """Everything about one clip that several components or pairs need."""

    def __init__(self, ctx: AuditContext, item: IndependentMotionItem, clip: str, watched: dict[int, list[Watched]]):
        self.ctx, self.item, self.clip, self.watched = ctx, item, clip, watched
        self.track = ctx.track(clip)
        self.times = self.track.grid.times
        self.frames = self.track.grid.uniform
        self.minimum = {"rotation": item.min_rotation_deg, "translation": item.min_translation,
                        "scale": item.min_scale, "deformation": item.min_deformation}
        unit = ctx.config.model.length_unit
        self.units = {"rotation": "deg", "translation": unit, "scale": "scale factor", "deformation": unit}
        self.named = {n for component in ctx.components.values() for n in component.own}
        self._pose: dict[int, OwnMotion] = {}
        self._counted: dict[int, OwnMotion] = {}
        self._world: dict[tuple[int, ...], tuple[float, int]] = {}
        self._seen: dict[int, np.ndarray] = {}
        self._flat: dict[int, bool] = {}
        self.root: int | None = None
        if ctx.config.model.root is not None:
            with contextlib.suppress(Blocked):         # the check of the root reports that
                root = ctx.select_one(ctx.config.model.root)
                self.root = None if self.track.poison.get(root) else root

    def seen(self, node: int) -> np.ndarray:
        """(T,) for every sample the one whose pose counts: itself, or the last one in which the node was there. Empty if it never is."""
        if node not in self._seen:
            there = shown(self.ctx, self.track, node)
            self._seen[node] = as_last_seen(there) if there.any() else np.zeros(0, dtype=int)
        return self._seen[node]

    # ---- whose motion is it?
    def elsewhere(self, node: int) -> list[Watched]:
        """Items of ``surfaces`` that examine the pulse of a node, which therefore is no motion of the component here. A component that
        names the node itself is about that node, but never about morph targets that are surfaces of their own. Where nothing may move,
        only what is examined in this very clip is excused."""
        return [w for w in self.watched.get(node, ()) if (w.targets is not None or node not in self.named)
                and (self.item.expect != "frozen" or self.clip in w.clips)]

    def targets_elsewhere(self, node: int) -> frozenset[int]:
        return frozenset().union(*(w.targets for w in self.elsewhere(node) if w.targets is not None))

    def pulse_elsewhere(self, node: int) -> bool:
        """Whether the whole pulse of a node, its scale and all its morph targets, is examined there."""
        return any(w.targets is None for w in self.elsewhere(node))

    def with_the_root(self, node: int) -> bool:
        """Whether the curves of a node may contain the movement of the root, as in a file without a hierarchy: neither of them hangs
        below the other one, and nothing above the node moves."""
        if node not in self._flat:
            above, scene = self.ctx.scene.ancestors(node), self.ctx.scene
            apart = self.root is not None and node != self.root and self.root not in above and node not in scene.ancestors(self.root)
            self._flat[node] = bool(apart and len(self.seen(node)) and np.ptp(self.track.world[:, self.root], axis=0).any()
                                    and not (above and self._moves_about(above[0], node)))
        return self._flat[node]

    def _moves_about(self, carrier: int, node: int) -> bool:
        """Whether a carrier moves while the node below it can be seen. The last digits of its baked keys are no movement."""
        world = finite(self.track.world[self.seen(node), carrier], "a world matrix")
        return (ratio(largest_range(world[:, None, :3, 3]).value, self.minimum["translation"]) >= 1.0
                or ratio(rotation_range(_turns(world[:, :3, :3])).value, self.minimum["rotation"]) >= 1.0)

    def above(self, node: int) -> list[int]:
        """The nodes above a node, beginning with the one against which its curves are read."""
        return [self.root, *self.ctx.scene.ancestors(self.root)] if self.with_the_root(node) else self.ctx.scene.ancestors(node)

    # ---- how much is it?
    def curves(self, node: int) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
        """Rotation and translation of a node against its parent, or against the root if they contain its movement, and the matrix (3,3)
        that turns the translation into world lengths."""
        track, seen = self.track, self.seen(node)
        if not self.with_the_root(node):
            return track.rotation[seen, node], track.translation[seen, node], linear_at_largest_scale(track, self.ctx.scene.nodes[node].parent)
        root, world = finite(track.world[seen, self.root], "the pose of the root"), finite(track.world[seen, node], "a world matrix")
        back = np.swapaxes(rotation_part(root[:, :3, :3]), 1, 2)
        return _turns(back @ world[:, :3, :3]), np.einsum("tij,tj->ti", back, world[:, :3, 3] - root[:, :3, 3]), np.eye(3)

    def pose(self, node: int) -> OwnMotion:
        """Own rotation, translation and scale of a node. What its mesh does by itself comes on top, see ``counted``."""
        if node not in self._pose:
            track, seen, still = self.track, self.seen(node), Extent(0.0, 0, 0)
            if not len(seen):                                    # it is hidden during the whole clip
                self._pose[node] = OwnMotion(node, still, still, still, still)
                return self._pose[node]
            q, t, s = track.rotation[seen, node], track.translation[seen, node], finite(track.scale[seen, node], "a scale")
            lengths = linear_at_largest_scale(track, self.ctx.scene.nodes[node].parent)
            axis = int(np.argmax(np.ptp(s, axis=0)))
            low, high = int(np.argmin(s[:, axis])), int(np.argmax(s[:, axis]))
            rotation = rotation_range(q) if np.ptp(q, axis=0).any() else still
            translation = largest_range((t @ lengths.T)[:, None]) if np.ptp(t, axis=0).any() else still
            if self.with_the_root(node):                         # what only moves with the root, or only past it, does not move by itself
                q, t, lengths = self.curves(node)
                rotation = min(rotation, rotation_range(q), key=lambda e: e.value)
                translation = min(translation, largest_range((t @ lengths.T)[:, None]), key=lambda e: e.value)
            at = lambda e: e._replace(first=int(seen[e.first]), second=int(seen[e.second]))
            self._pose[node] = OwnMotion(node, rotation=at(rotation), translation=at(translation), deformation=still,
                                         scale=at(Extent(float(np.ptp(s[:, axis])), min(low, high), max(low, high))))
        return self._pose[node]

    def counted(self, node: int) -> OwnMotion:
        """What a node does by itself and what counts for the component it belongs to."""
        if node not in self._counted:
            pose = self.pose(node)
            if self.pulse_elsewhere(node):
                pose = replace(pose, scale=Extent(0.0, 0, 0))
            elif len(self.seen(node)):
                pose = replace(pose, deformation=self._deformation(node, self.targets_elsewhere(node)))
            self._counted[node] = pose
        return self._counted[node]

    def _deformation(self, node: int, without: frozenset[int]) -> Extent:
        """Largest range of any vertex caused by the morph weights alone."""
        weights = self.track.weights.get(node)
        if weights is None:
            if self.ctx.scene.clips[self.track.clip.index].channel(node, "weights") is not None:
                self.ctx.geometry(node)     # explains why the animated weights have no known effect
            return Extent(0.0, 0, 0)
        seen = self.seen(node)
        change = np.ptp(finite(weights, "a morph weight")[seen], axis=0)
        change[sorted(without)] = 0.0
        active = np.flatnonzero(change)
        if not len(active):
            return Extent(0.0, 0, 0)
        deltas = self.ctx.geometry(node).morph_deltas[active]
        moved = np.flatnonzero(np.any(deltas != 0, axis=(0, 2)))
        lengths = mesh_lengths(self.ctx, self.track, node, around(self.ctx, node, moved))
        reach = np.linalg.norm(deltas @ lengths.T, axis=2)
        extent = most_mobile_vertex(change[active] @ reach, lambda v: np.einsum(
            "tk,kvc->tvc", weights[np.ix_(seen, active)], deltas[:, v]) @ lengths.T)
        return extent._replace(first=int(seen[extent.first]), second=int(seen[extent.second]))

    def _leading(self, motions: list[OwnMotion], kinds: tuple[str, ...]) -> Leading:
        best: Leading | None = None
        for kind in kinds:                                       # rotation first: it wins ties
            motion = max(motions, key=lambda m: getattr(m, kind).value)
            extent: Extent = getattr(motion, kind)
            share = ratio(extent.value, self.minimum[kind])
            if best is None or share > best.ratio:
                best = Leading(kind, extent.value, share, motion.node, extent)
        assert best is not None
        return best

    def leading(self, nodes: tuple[int, ...], kinds: tuple[str, ...] = KINDS) -> Leading:
        return self._leading([self.counted(n) for n in nodes], kinds)

    def moves(self, nodes: tuple[int, ...], kinds: tuple[str, ...] = KINDS) -> bool:
        return self.leading(nodes, kinds).ratio >= 1.0 - ROUNDING_ABS

    def standstill(self, nodes: tuple[int, ...]) -> tuple[float, float]:
        """Longest time in which nothing of a component moves although it can be seen, and when it begins. In a loop it may go on across
        the seam."""
        curves = [block[BODY] for node in portrait(self, nodes, 1.0).blocks for block in node.values()]
        steps = np.linalg.norm(np.diff(np.concatenate(curves, axis=1), axis=0), axis=1) if curves else np.zeros(0)
        times, scene = self.times[self.frames], self.ctx.scene
        joints = {j for of_skin in scene.joints.values() for j in of_skin}
        there = np.zeros(len(self.times), dtype=bool)            # an empty node can be seen only through what hangs on it
        for node in [n for n in nodes if scene.nodes[n].mesh is not None or n in joints] or nodes:
            there |= np.isin(np.arange(len(self.times)), self.seen(node))
        there = there[self.frames]
        still = (steps <= STILL_SHARE * steps.max(initial=0.0)) & (there[1:] & there[:-1])[:len(steps)]
        spans = [(float(times[a]), float(times[b + 1])) for a, b in runs(still)]
        if is_loop(self.ctx, self.clip) and len(spans) > 1 and spans[0][0] == times[0] and spans[-1][1] == times[-1]:
            spans.append((spans.pop()[0], float(times[-1]) + spans[0][1]))
        start, end = max(spans, key=lambda s: s[1] - s[0], default=(0.0, 0.0))
        return end - start, start

    def world_motion(self, nodes: tuple[int, ...]) -> tuple[float, int]:
        """Largest world range of any node origin or mesh box corner, and the node it was found on."""
        if nodes in self._world:
            return self._world[nodes]
        track, paths, owners, known = self.track, [], [], 0
        for node in nodes:
            seen = self.seen(node)
            if not len(seen):
                continue
            paths.append(track.world[seen, node, None, :3, 3])
            geometry = self.ctx.scene.geometry(node)
            if geometry is not None and len(geometry.positions):
                p = geometry.positions
                if geometry.joints is not None:
                    paths.append(track.surface_points(node, np.unique(np.concatenate([p.argmin(0), p.argmax(0)])))[seen])
                else:
                    bounds = np.stack([p.min(axis=0), p.max(axis=0)])
                    corners = np.array([[bounds[i, 0], bounds[j, 1], bounds[k, 2]]
                                        for i in (0, 1) for j in (0, 1) for k in (0, 1)])
                    paths.append(track.world_points(node, corners)[seen])
            owners += [node] * sum(p.shape[1] for p in paths[known:])
            known = len(paths)
        if not paths:
            raise Blocked(f"{self.ctx.scene.nodes[nodes[0]].name} is scaled to nothing during the whole clip, so nobody knows whether it moves",
                          evidence={"nodes": names(self.ctx, nodes)})
        extent = largest_range(np.concatenate(paths, axis=1))
        self._world[nodes] = extent.value, owners[extent.point]
        return self._world[nodes]

    def driver(self, component: ResolvedComponent, node: int) -> dict[str, Any] | None:
        """The nearest carrier outside the component that moves on its own."""
        carriers = [a for a in self.ctx.scene.ancestors(node) if a not in component.nodes]
        skin = self.ctx.scene.nodes[node].skin
        if skin is not None:                                     # a skinned mesh follows its joints, not its parents
            carriers = [j for j in self.ctx.scene.joints.get(skin, ()) if j not in component.nodes]
        if self.with_the_root(node):
            carriers.append(self.root)
        for carrier in carriers:
            if self.track.poison.get(carrier):
                continue
            lead = self._leading([self.pose(carrier)], POSE)     # a carrier whose surface deforms carries nothing with that
            if lead.ratio >= 1.0 - ROUNDING_ABS:
                return {"node": self.ctx.scene.nodes[carrier].path, "component": self.ctx.component_of(carrier),
                        f"own_{lead.kind}": lead.value, "units": self.units[lead.kind]}
        return None

    # ---- how do two of them compare?
    def longest_delay(self, nodes: Iterable[int]) -> float:
        """By how many frames a copy may be late and still be in step: one frame of the audit or one key of the file, whichever is longer."""
        inside = set(nodes)
        steps = [float(np.median(np.diff(c.key_times))) for c in self.track.clip.channels if c.node in inside and len(c.key_times) > 2]
        return max(1.0, min(max(steps, default=0.0), LONGEST_KEY_STEP) * self.track.grid.fps)

    def mount(self, node: int, common: int | None) -> np.ndarray:
        """How the axes in which the curves of a node are read stand in those of the node ``common`` (None: the scene): on average, so that
        something else that moves above one of two arms does not turn a copy into another motion."""
        above, rows = self.above(node), self.seen(node)[self.frames]
        own, base = (rotation_part(self.track.world[rows, n, :3, :3]) if n is not None else np.tile(np.eye(3), (len(rows), 1, 1))
                     for n in (above[0] if above else None, common))
        turned = np.swapaxes(base, 1, 2) @ own
        mean = turned.mean(axis=0)                               # below a wheel that goes round there is no average
        return rotation_part(mean if np.linalg.svd(mean, compute_uv=False)[-1] > 0.1 else turned[0])


def _turns(linear: np.ndarray) -> np.ndarray:
    """Quaternions of matrices (T,3,3) without their scale. What is mirrored is mirrored all the time, so its reflection is left out."""
    turned = rotation_part(linear)
    return matrix_to_quat(turned * (np.array([-1.0, 1.0, 1.0]) if np.linalg.det(turned[0]) < 0 else 1.0))


# ======================================================================= curves
#: One property of a node as seen in the axes of the node itself, in those of its parent and, once two components are compared, in those
#: of the nearest node above both. Each is (F,d).
Block = tuple[np.ndarray, ...]
BODY, PARENT, MODEL = range(3)


@dataclass(frozen=True)
class Portrait:
    """The motion of one component as mean-free blocks, one dictionary per moving node."""

    nodes: tuple[int, ...]
    blocks: tuple[dict[str, Block], ...]
    labels: dict[int, tuple[str, ...]]       # what distinguishes each node by name, also those that stand still, see _labels
    spins: dict[int, float]                  # nodes that go round and round, and how many degrees until the end of the clip

    @cached_property
    def powers(self) -> np.ndarray:
        """Squared norm of all curves together, for every node."""
        return np.array([sum(float(np.sum(block[BODY] ** 2)) for block in node.values()) for node in self.blocks], dtype=float)

    def map(self, function: Callable[[np.ndarray], np.ndarray]) -> "Portrait":
        """Apply a function to every curve and remove the mean again."""
        def centred(x: np.ndarray) -> np.ndarray:
            y = function(x)
            return y - y.mean(axis=0)
        return replace(self, blocks=tuple({k: tuple(map(centred, block)) for k, block in node.items()} for node in self.blocks))

    def only(self, keep: Iterable[int]) -> "Portrait":
        """The same with some of its nodes, given by their positions."""
        keep = list(keep)
        nodes = tuple(self.nodes[k] for k in keep)
        return replace(self, nodes=nodes, blocks=tuple(self.blocks[k] for k in keep), spins={n: s for n, s in self.spins.items() if n in nodes})

    def besides_spinning(self) -> "Portrait":
        """What the parts do apart from going round steadily, or the same portrait if they do nothing else. How far a part has turned at the
        end, spread evenly over the clip, is its steady spin; a wheel that also wobbles keeps its wobble."""
        if not self.spins:
            return self
        blocks, keep, moves = [], [], False
        for k, (node, curves) in enumerate(zip(self.nodes, self.blocks)):
            if node in self.spins:
                ramp = np.linspace(-0.5, 0.5, len(curves["rotation"][BODY]))[:, None]
                curves = {**curves, "rotation": tuple(c - ramp * (c[-1] - c[0]) for c in curves["rotation"])}
            besides = max((float(np.ptp(block[BODY], axis=0).max()) for block in curves.values()), default=0.0) >= 1.0
            if besides or node not in self.spins:
                keep.append(k)
            blocks.append(curves)
            moves |= besides
        return replace(replace(self, blocks=tuple(blocks)).only(keep), spins={}) if moves else self


def rotation_curve(q: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Rotation vectors in degrees, in the axes of the node and in those of its parent.

    Relative to the mean pose the rotation vector is unique and free of drift. But where a
    part passes the point opposite to that pose, it jumps to the other side of the circle.
    Then the sum of the small steps is taken instead, which goes on growing through any
    number of full turns.
    """
    _, vectors = np.linalg.eigh(q.T @ q)                         # mean rotation; insensitive to the sign of q
    mean = vectors[:, -1]
    relative = np.degrees(quat_rotvec(quat_multiply(quat_conjugate(mean), q)))
    if np.linalg.norm(np.diff(relative, axis=0), axis=1).max(initial=0.0) <= 180.0:
        return relative, relative @ quat_to_matrix(mean).T
    own = quat_rotvec(quat_multiply(quat_conjugate(q[:-1]), q[1:]))
    outer = quat_rotvec(quat_multiply(q[1:], quat_conjugate(q[:-1])))
    start = np.zeros((1, 3))
    return (np.degrees(np.concatenate([start, np.cumsum(own, axis=0)])),
            np.degrees(np.concatenate([start, np.cumsum(outer, axis=0)])))


def portrait(motion: ClipMotion, nodes: tuple[int, ...], scale: float) -> Portrait:
    """Curves of all nodes that move noticeably. ``scale`` converts local to world lengths, the same for everyone."""
    track, rows, least = motion.track, motion.frames, motion.minimum
    kept, blocks, spins = [], [], {}
    for node in nodes:
        own, seen = motion.counted(node), motion.seen(node)
        if max(ratio(getattr(own, kind).value, least[kind]) for kind in KINDS) < NOISE_SHARE:
            continue
        curves: dict[str, Block] = {}
        q, t, _ = motion.curves(node)
        q = q[rows]
        if own.rotation.value > 0:
            body, parent = rotation_curve(q)
            turned = float(np.linalg.norm(body[-1] - body[0]))
            if turned >= SPIN_DEG:
                spins[node] = turned
            curves["rotation"] = (body / _unit(least["rotation"]), parent / _unit(least["rotation"]))
        if own.translation.value > 0:
            path = t[rows] * (1.0 if motion.with_the_root(node) else scale) / _unit(least["translation"])
            _, vectors = np.linalg.eigh(q.T @ q)
            curves["translation"] = (path @ quat_to_matrix(vectors[:, -1]), path)
        if own.scale.value > 0:
            curves["scale"] = (track.scale[seen[rows], node] / _unit(least["scale"]),) * 2
        if own.deformation.value > 0:
            lengths = mesh_lengths(motion.ctx, track, node)
            weights = track.weights[node][seen[rows]]
            for k in sorted(set(np.flatnonzero(np.ptp(weights, axis=0)).tolist()) - motion.targets_elsewhere(node)):
                size = np.linalg.norm(motion.ctx.geometry(node).morph_deltas[k] @ lengths.T, axis=1).max()
                if size > 0:
                    curves[f"morph {k}"] = (weights[:, k:k + 1] * size / _unit(least["deformation"]),) * 2
        kept.append(node)
        blocks.append(curves)
    labels = dict(zip(nodes, _labels([motion.ctx.scene.nodes[n].name for n in nodes])))
    return Portrait(tuple(kept), tuple(blocks), labels, spins).map(lambda x: x)


def _labels(node_names: list[str]) -> list[tuple[str, ...]]:
    """Name parts that not all nodes share: Arm1_Joint2, Arm1_Joint3 -> 2, 3, just like Arm2_Joint2, Arm2_Joint3. What all names contain
    is dropped as often as all of them do, so the second 1 of Arm1_Joint1 stays."""
    parts = [[w.lower() for w in re.findall(r"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+", name)] for name in node_names]
    shared = Counter(parts[0]) if parts else Counter()
    for words in parts[1:]:
        shared &= Counter(words)
    out = []
    for words in parts:
        spare, label = Counter(shared), []
        for word in words:
            if spare[word]:
                spare[word] -= 1
            else:
                label.append(word)
        out.append(tuple(label))
    return out


def _unit(minimum: float) -> float:
    return minimum if minimum > 0 else 1.0


# =================================================================== comparison
@dataclass(frozen=True)
class Relation:
    """What two components have to do with each other. ``compared`` are the counterparts for which that holds, in the same order."""

    kind: str                                # a key of FINDINGS or "independent"
    similarity: float
    amplitude_ratio: float                   # second component / first component
    compared: tuple[Portrait, Portrait]
    evidence: dict[str, Any]
    how: str = ""                            # the rest of the sentence that says what the second component does
    also: tuple[str, ...] = ()               # another name for it that is just as right
    at_once: float | None = None             # similarity at the same time and about the same axes, if ``similarity`` is another one


def correspondence(a: Portrait, b: Portrait) -> list[tuple[int, int]]:
    """Which moving node of one component plays the part of which moving node of the other, as positions in the two portraits.

    Equal distinguishing names correspond, because exporters may list the fingers of two hands differently. If a namesake stands still,
    a node has no counterpart. All others correspond in the order of the configuration, base to tip.
    """
    known = [Counter(p.labels.values()) for p in (a, b)]
    namesakes = {name for name in known[0] if name and known[0][name] == known[1][name] == 1}
    place = {b.labels[node]: j for j, node in enumerate(b.nodes)}
    named = [(i, place[a.labels[node]]) for i, node in enumerate(a.nodes) if a.labels[node] in namesakes & set(place)]
    others = [[k for k, node in enumerate(p.nodes) if p.labels[node] not in namesakes] for p in (a, b)]
    return sorted(named + list(zip(*others)))


def nuclear(cross: np.ndarray) -> np.ndarray:
    """Sum of singular values of (..., d, d): the best overlap any rotation or reflection can reach."""
    if cross.shape[-1] == 1:
        return np.abs(cross[..., 0, 0])
    return np.linalg.svd(cross, compute_uv=False).sum(axis=-1)


def overlaps(a: Portrait, b: Portrait, view: int | None) -> np.ndarray:
    """How much each two counterparts have in common, at most the product of their norms. ``view`` None: about whatever axes, otherwise about
    the same axes of that view, forwards or backwards."""
    def of(x: np.ndarray, y: np.ndarray) -> float:
        return float(nuclear(x.T @ y) if view is None else np.abs(np.einsum("td,td->d", x, y)).sum())
    return np.array([sum(of(x[kind][view or BODY], y[kind][view or BODY]) for kind in x if kind in y)
                     for x, y in zip(a.blocks, b.blocks)], dtype=float)


def alike(a: Portrait, b: Portrait, shares: np.ndarray, least: float, view: int | None = None, apart: np.ndarray | None = None
          ) -> tuple[float, list[int]]:
    """Similarity of two motions at the same time, and the counterparts for which it holds.

    Those with a timing of their own are left out if they are next to nothing in both motions: a finger that wiggles does not make a
    copied arm independent. ``shares`` (K,2): how much of the motion of each component the counterparts hold. ``apart`` (K,): True for
    those of which it is known that their timing differs."""
    size, common = np.sqrt(a.powers * b.powers), overlaps(a, b, view)
    if apart is not None:
        common[apart] = 0.0
    other = common < least * size
    if other.all() or shares[other].sum(axis=0).max(initial=0.0) > OWN_TIMING:
        other[:] = False
    whole = float(size[~other].sum())
    return float(common[~other].sum()) / whole if whole > 0 else 0.0, np.flatnonzero(~other).tolist()


# ---- along single axes
def along_axes(a: Portrait, b: Portrait, view: int) -> dict[tuple[int, str], np.ndarray]:
    """For every property of two counterparts its share of the similarity along each axis of one view, negative where the axis is reversed."""
    whole = float(np.sqrt(a.powers * b.powers).sum())
    return {(k, kind): np.einsum("td,td->d", x[kind][view], y[kind][view]) / whole
            for k, (x, y) in enumerate(zip(a.blocks, b.blocks)) for kind in x if kind in y}


def straight(shares: dict[tuple[int, str], np.ndarray]) -> float:
    """Similarity without any change of the axes."""
    return float(sum(s.sum() for s in shares.values()))


def either_way(shares: dict[tuple[int, str], np.ndarray]) -> float:
    """Similarity if every axis may be reversed."""
    return float(sum(np.abs(s).sum() for s in shares.values()))


def mirror_planes(shares: dict[tuple[int, str], np.ndarray], least: float) -> list[str]:
    """Coordinate planes in which one motion is the mirror image of the other.

    A reflection keeps the component of a rotation along the normal of the plane and reverses the two others. Of a translation it
    reverses the component along the normal. Sizes and shapes stay as they are."""
    out = []
    for axis in range(3):
        kept = np.where(np.arange(3) == axis, 1.0, -1.0)
        signs = {"rotation": kept, "translation": -kept}
        if sum((s * signs.get(kind, 1.0)).sum() for (_, kind), s in shares.items()) >= least:
            out.append(f"{'xyz'[axis]} = 0")
    return out


def about_one_axis(p: Portrait, view: int, least: float) -> bool:
    """Whether the nodes do nothing but turn about one and the same direction, like a hinge, however slanted it is."""
    if any(kind != "rotation" for node in p.blocks for kind in node):
        return False
    along = np.linalg.svd(np.concatenate([node["rotation"][view] for node in p.blocks]), compute_uv=False) ** 2
    return bool(along[0] >= least * along.sum())


def on_the_model(motion: ClipMotion, a: Portrait, b: Portrait) -> tuple[Portrait, Portrait, str]:
    """The same portraits with a third view, that of the nearest node above both components, and its name.

    What a limb does on the model depends on how it is mounted: below a node that is turned by 180 degrees or mirrored, equal curves
    are mirror images. A rotation vector turned into other axes also changes its sign if these are mirrored."""
    lines = [motion.above(p.nodes[0]) for p in (a, b)]
    common = next((n for n in lines[0] if n in lines[1]), None)

    def seen_from_there(p: Portrait) -> Portrait:
        blocks = []
        for node, curves in zip(p.nodes, p.blocks):
            frame = motion.mount(node, common)
            sign = {"rotation": np.linalg.det(frame), "translation": 1.0}
            blocks.append({k: (*block, sign[k] * block[PARENT] @ frame.T if k in sign else block[PARENT]) for k, block in curves.items()})
        return replace(p, blocks=tuple(blocks))

    return seen_from_there(a), seen_from_there(b), motion.ctx.scene.nodes[common].name if common is not None else "the scene"


# ---- at another time
class Delay(NamedTuple):
    """How alike two motions are if the second one is moved in time. Positive: it runs later."""

    similarity: float
    frames: float
    seconds: float
    kept: tuple[int, ...] = ()               # the counterparts for which that holds

    @property
    def apart(self) -> str:
        return f"{abs(self.seconds):.3f} s apart"

    @property
    def later(self) -> str:
        return f"{abs(self.seconds):.3f} s {'later' if self.seconds > 0 else 'earlier'}"


class Shifting:
    """Two motions of which the second one can be moved in time. In a loop it goes round, otherwise what overlaps is compared.

    Whole frames are tried first. A copy that is late by a key of the file need not be late by a whole number of frames, so the best
    place between two frames follows unless a whole number explains everything."""

    def __init__(self, motion: ClipMotion, a: Portrait, b: Portrait, shares: np.ndarray, view: int | None = None):
        grid, self.loop = motion.track.grid, is_loop(motion.ctx, motion.clip)
        self.shares, self.view, self.least = shares, view, motion.item.similarity
        self.count, self.step = len(motion.frames), 1.0 / grid.fps
        if self.loop:                                            # resample the period so that it closes exactly
            self.count = max(1, int(round(grid.duration * grid.fps)))
            self.step = grid.duration / self.count
            at_frames, wanted = motion.times[motion.frames], np.arange(self.count) * self.step
            a, b = (p.map(lambda x: np.stack([np.interp(wanted, at_frames, c) for c in x.T], axis=1)) for p in (a, b))
        # Evened out in size, equal timing shows even if single joints swing twice as far.
        even = np.sqrt(np.divide(b.powers, a.powers, out=np.ones(len(a.powers)), where=a.powers * b.powers > 0))
        self.a, self.b = (replace(p, blocks=tuple({k: tuple(c * r ** power for c in block) for k, block in curves.items()}
                                                  for curves, r in zip(p.blocks, even))) for p, power in ((a, 0.5), (b, -0.5)))

    def _moved(self, shift: float) -> tuple[Portrait, Portrait]:
        """Both motions while they overlap, the second one ``shift`` frames earlier than it is."""
        at = np.arange(self.count)
        if not self.loop:
            at = at[(at + shift >= 0) & (at + shift <= self.count - 1)]

        def earlier(x: np.ndarray) -> np.ndarray:
            low = np.floor(at + shift).astype(int)
            part = (at + shift - low)[:, None]
            after = (low + 1) % self.count if self.loop else np.minimum(low + 1, self.count - 1)
            return (1.0 - part) * x[low % self.count] + part * x[after]
        return self.a.map(lambda x: x[at]), self.b.map(earlier)

    def _settled(self, whole: int, near: Callable[[int], float], longest: float) -> Delay:
        """The best delay around a whole number of frames. ``near(k)``: similarity at that and the two neighbouring numbers."""
        def at(shift: float) -> Delay:
            similarity, kept = alike(*self._moved(shift), self.shares, self.least, self.view)
            return Delay(similarity, shift, shift * self.step, tuple(kept))
        found = at(whole)
        if found.similarity >= 1.0 - 1e-4:                       # nothing is left to explain
            return found
        before, here, after = (near(whole + k) for k in (-1, 0, 1))
        bend = before - 2.0 * here + after
        part = float(np.clip(0.5 * (before - after) / bend, -0.5, 0.5)) if bend < 0 else 0.0
        return max(found, at(float(np.clip(whole + part, -longest, longest))), key=lambda d: d.similarity)

    def short(self, longest: float) -> Delay:
        """The best delay of up to ``longest`` frames."""
        def near(shift: int) -> float:
            a, b = self._moved(shift)
            size = float(np.sqrt(a.powers * b.powers).sum())
            return float(overlaps(a, b, self.view).sum()) / size if size > 0 else 0.0
        reach = int(longest + 1e-3)
        found = {k: near(k) for k in range(-reach, reach + 1)}
        return self._settled(max(found, key=lambda k: (round(found[k], 9), -abs(k))), near, longest)

    def any_length(self) -> Delay:
        """The best delay of whatever length. Without a loop the overlapping part must be at least half the clip and contain at least half
        the motion of both, or flat remainders would match."""
        a, b, count, loop = self.a, self.b, self.count, self.loop
        shifts = np.arange(count) if loop else np.arange(-(count // 2), count // 2 + 1)
        size = count if loop else 2 * count
        overlap = np.zeros(len(shifts))
        power_a, power_b = np.zeros(len(shifts)), np.zeros(len(shifts))
        first, last = np.maximum(0, -shifts), np.minimum(count, count - shifts)     # window of A when not looping
        view = self.view or BODY
        for side, other, power in ((a, 0, power_a), (b, 1, power_b)):
            for node in side.blocks:
                for curves in node.values():
                    x = curves[view]
                    if loop:
                        power += np.sum(x ** 2)
                        continue
                    total = np.concatenate([np.zeros((1, x.shape[1])), np.cumsum(x, axis=0)])
                    square = np.concatenate([[0.0], np.cumsum(np.sum(x ** 2, axis=1))])
                    lo, hi = first + other * shifts, last + other * shifts
                    power += square[hi] - square[lo] - np.sum((total[hi] - total[lo]) ** 2, axis=1) / (last - first)
        for one, two in zip(a.blocks, b.blocks):
            for kind in one:
                if kind not in two:
                    continue
                x, y = one[kind][view], two[kind][view]
                fx, fy = np.fft.rfft(x, size, axis=0), np.fft.rfft(y, size, axis=0)
                cross = np.fft.irfft(np.conj(fx)[:, :, None] * fy[:, None, :], size, axis=0)[shifts % size]
                if not loop:
                    sx, sy = (np.concatenate([np.zeros((1, z.shape[1])), np.cumsum(z, axis=0)]) for z in (x, y))
                    mean = np.einsum("sd,se->sde", sx[last] - sx[first], sy[last + shifts] - sy[first + shifts])
                    cross = cross - mean / (last - first)[:, None, None]
                overlap += nuclear(cross) if self.view is None else np.abs(np.einsum("sdd->sd", cross)).sum(axis=1)
        enough = (power_a >= 0.5 * a.powers.sum()) & (power_b >= 0.5 * b.powers.sum())
        similarity = np.where(enough, overlap / np.sqrt(np.maximum(power_a * power_b, 1e-300)), 0.0)
        distance = np.minimum(shifts, count - shifts) if loop else np.abs(shifts)
        equal = np.flatnonzero(similarity >= similarity.max() - 1e-9)     # a repeating motion offers several shifts
        best = int(equal[np.argmin(distance[equal])])
        shift = int(shifts[best])
        if loop and shift > count / 2:
            shift -= count
        near = lambda k: float(similarity[(k if loop else np.clip(k + count // 2, 0, len(shifts) - 1)) % len(shifts)])
        return self._settled(shift, near, count / 2.0)


# ---- the verdict
class Size(NamedTuple):
    """How large the second motion is compared with the first one."""

    ratio: float
    equal: bool                              # the same amplitude, and one factor for all nodes
    evidence: dict[str, Any]
    how: str                                 # the difference in words, empty if there is none


def _size(motion: ClipMotion, a: Portrait, b: Portrait) -> Size:
    tolerance = motion.item.amplitude_tolerance
    each = np.sqrt(np.divide(b.powers, a.powers, out=np.ones(len(a.powers)), where=a.powers * b.powers > 0))
    first, second = float(np.sqrt(a.powers.sum())), float(np.sqrt(b.powers.sum()))
    ratio_ = second / first if first > 0 else 0.0
    even = float(np.sqrt(a.powers * b.powers).sum()) >= motion.item.similarity * first * second > 0       # one factor fits all nodes (Cauchy-Schwarz)
    differs = exceeds(abs(first - second), tolerance * max(first, second))
    single = {} if even else {"amplitude_ratio_by_node": {name: float(r) for name, r in zip(names(motion.ctx, b.nodes), each)}}
    how = (f"with {ratio_ * 100:.0f} % of its amplitude" if exceeds(abs(ratio_ - 1), tolerance) else
           "with other amplitudes at single joints" if single else "")
    return Size(ratio_, even and not differs, single, how)


def relate(motion: ClipMotion, a: Portrait, b: Portrait) -> Relation:
    """Classify a pair according to section 3.A of the contract."""
    least, scene = motion.item.similarity, motion.ctx.scene
    whole = a.besides_spinning(), b.besides_spinning()
    spun = {scene.nodes[n].name: turned for p, rest in zip((a, b), whole) if rest is not p for n, turned in p.spins.items()}
    evidence: dict[str, Any] = {"steady_spin_left_out_deg": dict(list(spun.items())[:20])} if spun else {}
    a, b = (p.only(places) for p, places in zip(whole, list(zip(*correspondence(*whole))) or [(), ()]))
    shares = np.stack([part.powers / max(float(p.powers.sum()), 1e-300) for part, p in zip((a, b), whole)], axis=1)
    # Where nothing moves but wheels, one that is faster has a timing of its own, although all steady spins are proportional.
    size = np.sqrt(np.stack([a.powers, b.powers]))
    faster = np.array([n in a.spins or m in b.spins for n, m in zip(a.nodes, b.nodes)], dtype=bool) & (
        np.abs(size[0] - size[1]) > motion.item.amplitude_tolerance * size.max(axis=0))
    similarity, kept = alike(a, b, shares, least, apart=faster)
    finite(similarity, "the similarity of the two motions")
    common = float(shares.sum(axis=0).min())
    if common < COMMON_SHARE:
        return Relation("independent", similarity * common, _size(motion, a, b).ratio, (a, b), {
            **evidence, "note": f"only {100 * common:.0f} % of the motion belongs to nodes that have a counterpart"})
    if similarity >= least:
        return _in_step(motion, a.only(kept), b.only(kept), shares[kept], similarity, evidence)
    if faster.any():
        return Relation("independent", similarity, _size(motion, a, b).ratio, (a, b), {
            **evidence, "note": "steady turning at another speed is not the same timing"})
    return _late(motion, a, b, shares, similarity, evidence)


def _in_step(motion: ClipMotion, a: Portrait, b: Portrait, shares: np.ndarray, similarity: float, evidence: dict[str, Any]) -> Relation:
    """What two motions with the same timing have to do with each other. What both do on the model comes first, seen from the nearest
    node above them, because joints may be oriented in any way. Only if that view shows neither a copy nor a mirror image, the curves
    themselves are asked."""
    least, size = motion.item.similarity, _size(motion, a, b)
    a, b, above = on_the_model(motion, a, b)
    views = [along_axes(a, b, view) for view in (BODY, PARENT, MODEL)]
    evidence = {**evidence, **size.evidence}

    def found(kind: str, how: str, more: dict[str, Any], also: tuple[str, ...] = ()) -> Relation:
        return Relation(kind, similarity, size.ratio, (a, b), {**more, **evidence}, how, also)

    if size.equal:
        equal = max(map(straight, views[:MODEL])) >= least
        if straight(views[MODEL]) >= least:
            if equal:
                return found("duplicated", "same curves, same size, same time", {})
            curves = "reversed" if max(map(either_way, views[:MODEL])) >= least else "about other axes"
            return found("duplicated", f"same size, same time. Its own curves are {curves}, but seen from {above} both do the same",
                         {"curves": curves, "seen_from": above})
        planes = mirror_planes(views[MODEL], least)
        if planes:
            more = {"reversed_axes": _reversed(motion, a, views[MODEL]), "mirror_planes": planes, "seen_from": above}
            if not equal:
                return found("mirrored", "same size and timing with reversed axes", more)
            return found("mirrored", f"same size and timing with equal curves, but one of them is mounted the other way round below {above}",
                         {"curves": "equal", **more}, also=("duplicated",))
        if equal:
            return found("duplicated", "same curves, same size, same time", {})
        for k, view in enumerate(views):
            planes = mirror_planes(view, least)
            if not planes and straight(view) <= -least and about_one_axis(a, k, least):
                planes = ["every plane through its axis"]
            if planes:
                return found("mirrored", "same size and timing with reversed axes", {
                    "reversed_axes": _reversed(motion, a, view), "mirror_planes": planes,
                    "seen_from": above if k == MODEL else "the joints themselves"})
    best = max(views, key=either_way)
    if either_way(best) >= least:
        turned = _reversed(motion, a, best)
        how = "in the opposite direction" if straight(best) <= -least else "with some axes reversed, but not as in a mirror image"
        return found("synchronized", size.how or how, {"reversed_axes": turned} if turned else {})
    # The same motion about other axes. If it goes round, that may only stand in for a delay.
    longest = motion.longest_delay(a.nodes + b.nodes)
    shifting = [Shifting(motion, a, b, shares, view) for view in (BODY, PARENT, MODEL)]
    late = max((s.short(longest) for s in shifting), key=lambda d: d.similarity)
    if late.similarity >= least:
        return found("synchronized", size.how or late.apart, {"time_shift_s": late.seconds})
    late = max((s.any_length() for s in shifting), key=lambda d: d.similarity)
    if late.similarity < least:
        return found("synchronized", size.how or "about another axis", {"axis_change": True})
    return replace(found("phase_shifted", late.later, {
        "time_shift_s": late.seconds, "similarity_without_shift_and_axis_change": either_way(best),
        "note": "circular motion: a fixed rotation would hide the time shift"}), similarity=late.similarity, at_once=either_way(best))


def _late(motion: ClipMotion, a: Portrait, b: Portrait, shares: np.ndarray, similarity: float, evidence: dict[str, Any]) -> Relation:
    """What two motions that are not alike at the same time have in common if one of them comes later."""
    least, asked, late = motion.item.similarity, motion.item.flag_phase_shifted, Delay(0.0, 0.0, 0.0)
    longest = motion.longest_delay(a.nodes + b.nodes)
    if asked or similarity >= MAYBE_LATE:
        shifting = Shifting(motion, a, b, shares)
        late = shifting.short(longest)
        if late.similarity < least and asked:                    # a motion with several cycles offers a short delay plus a cycle as well
            late = shifting.any_length()
    if late.similarity < least:
        return Relation("independent", similarity, _size(motion, a, b).ratio, (a, b), evidence)
    a, b = a.only(late.kept), b.only(late.kept)
    size, in_step = _size(motion, a, b), abs(late.frames) <= longest + 1e-3
    return Relation("synchronized" if in_step else "phase_shifted", late.similarity, size.ratio, (a, b),
                    {"time_shift_s": late.seconds, "similarity_without_shift": similarity, **evidence, **size.evidence},
                    (size.how or late.apart) if in_step else late.later, at_once=similarity)


def _reversed(motion: ClipMotion, a: Portrait, shares: dict[tuple[int, str], np.ndarray]) -> dict[str, Any]:
    """Which axes are reversed, by node and property. An axis with next to no motion says nothing."""
    out: dict[str, Any] = {}
    for (k, kind), share in shares.items():
        axes = np.flatnonzero(share < -1e-3 * np.abs(share).sum())
        if len(axes):
            name = f"{motion.ctx.scene.nodes[a.nodes[k]].name} {kind}"
            out[name] = ["xyz"[d] for d in axes] if kind in POSE else "weight"
    return out


# ====================================================================== records
def _run_clip(ctx: AuditContext, item: IndependentMotionItem, clip: str, watched: dict[int, list[Watched]]) -> None:
    motion: ClipMotion | None = None
    parts: dict[str, ResolvedComponent] = {}
    states: dict[str, str] = {}
    for name in item.components:
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=name):
            component = ctx.component(name)
            motion = motion or ClipMotion(ctx, item, clip, watched)
            pulsating = [n for n in component.nodes if motion.pulse_elsewhere(n)]       # defective weights there are no obstacle here
            ctx.require_pose(motion.track, [n for n in component.nodes if n not in pulsating])
            ctx.require_pose(motion.track, pulsating, weights=False)
            states[name] = _judge_component(motion, name, component)
            parts[name] = component
    if motion is None:
        return
    for name, state in states.items():
        if state != "independent" and len(states) > 1 and item.expect != "frozen":
            why = "has no motion of its own" if state != "only_deforms" else "does not move by itself, only a surface on it deforms"
            ctx.recorder.observe(kind="not_compared", clip=clip, component=name,
                                 detail=f"{why}, so it is not compared with the other {len(item.components) - 1} components of {item.name!r}")
    shared = _judge_pairs(motion, {name: parts[name] for name, state in states.items() if state == "independent"})
    for name, state in states.items():
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=name):
            _measure(motion, name, parts[name], "shared" if name in shared else state, shared.get(name, []))


def _judge_component(motion: ClipMotion, name: str, component: ResolvedComponent) -> str:
    """Record whether a component moves on its own. Returns frozen, parent_driven, only_deforms or independent."""
    ctx, item, times = motion.ctx, motion.item, motion.times
    lead = motion.leading(component.nodes)
    moves = motion.moves(component.nodes)
    surface = lead if moves and item.expect != "frozen" and not motion.moves(component.nodes, POSE) and not motion.moves(
        component.own) else None                       # an eye that pulsates on a frozen arm does not make the arm move
    if surface:
        lead = motion.leading(component.nodes, POSE)
    unit, least = motion.units[lead.kind], motion.minimum[lead.kind]
    travel, travelling = motion.world_motion(component.nodes)
    driver = None if moves else motion.driver(component, travelling)
    length = ctx.config.model.length_unit
    carried = travel > ROUNDING_ABS and not exceeds(motion.minimum["translation"], travel)
    state = "only_deforms" if surface else "independent" if moves else "parent_driven" if carried else "frozen"
    amount = f"{fmt(lead.value)} {unit}"
    wanted = item.expect == "frozen"
    own = {kind: max(getattr(motion.counted(n), kind).value for n in component.nodes) for kind in KINDS}
    evidence: dict[str, Any] = {
        "own_rotation_deg": own["rotation"], "own_translation": own["translation"], "own_scale": own["scale"],
        "own_deformation": own["deformation"], "minimum": motion.minimum, "world_motion": travel,
        "largest_on_node": ctx.scene.nodes[lead.node].path, "between_s": [times[lead.extent.first],
                                                                          times[lead.extent.second]],
        "channels_in_this_clip": _channels(motion, component), "nodes_examined": len(component.nodes)}
    if surface:
        what = ctx.scene.nodes[surface.node]
        evidence.update(deforms_on_it=what.path, deformation=surface.value)
        text = (f"{name} itself stands still, its largest own motion is a {lead.kind} range of {amount}. Only the surface of {what.name} on it "
                f"deforms, by {fmt(surface.value)} {length}")
    elif moves:
        text = f"{name} moves on its own{' although it is expected to stay still' if wanted else ''}: {lead.kind} range " \
               f"{amount} on {ctx.scene.nodes[lead.node].name}"
        if not motion.moves(component.own):            # what hangs below counts for the part, but the reader has to know
            still = listing([ctx.scene.nodes[n].name for n in component.own], 4)
            evidence["named_nodes_stand_still"] = [ctx.scene.nodes[n].path for n in component.own]
            text += f". {still} itself stands still, only what hangs below moves"
            ctx.recorder.observe(kind="only_parts_below_move", clip=motion.clip, component=name, time_s=float(times[lead.extent.second]),
                                 value=lead.value, units=unit, detail=f"{still} itself stands still; the motion is that of "
                                                                      f"{ctx.scene.nodes[lead.node].path}")
        rest, since = motion.standstill(component.nodes)
        if rest > 0:
            evidence.update(longest_standstill_s=rest, standstill_from_s=since)
        if rest > 0.5 * motion.track.grid.duration:
            text += f". It stands still for {fmt(rest)} of {fmt(motion.track.grid.duration)} s, from {since:.3f} s on"
            ctx.recorder.observe(kind="stands_still", clip=motion.clip, component=name, time_s=since, value=rest, units="s",
                                 detail="nothing of the part moves for more than half of the clip; value = how long")
    elif state == "frozen":
        text = (f"{name} does not move at all: its largest own motion is a {lead.kind} range of {amount} and no point of "
                f"it travels more than {fmt(travel)} {length}")
    elif driver:
        evidence["driven_by"] = driver
        text = (f"{name} is only carried along by {driver['node'].rsplit('/', 1)[-1]}: its own {lead.kind} range is "
                f"{amount} (at least {fmt(least)} {unit} expected) while it travels {fmt(travel)} {length} in the world")
    else:
        evidence["driven_by"] = "no carrier moves on its own"
        text = (f"{name} hardly moves: its own {lead.kind} range of {amount} is below the minimum of {fmt(least)} {unit}. "
                f"No carrier moves either, the {fmt(travel)} {length} it travels come from that small motion")
    code = ("MOTION_UNEXPECTED" if wanted else "MOTION_ONLY_DEFORMATION" if surface else "MOTION_FROZEN" if state == "frozen"
            else "MOTION_PARENT_DRIVEN")
    if wanted and not moves:
        text = f"{name} has no motion of its own, as expected (largest: {lead.kind} range {amount})"
    skinned = [n for n in component.mesh_nodes if ctx.scene.nodes[n].skin is not None]
    limits = [f"Read from the local curves at {len(times)} sample times. Motion between samples, or below "
              f"{fmt(motion.minimum['rotation'])} deg / {fmt(motion.minimum['translation'])} {length}, counts as none.",
              "Says that the part moves by itself, not that the motion looks right." if state == "independent" else
              "Says that the part does not move by itself in this clip, not whether it should."]
    if skinned:
        limits.append("Skinned mesh: deformation by joints counts for the component that contains the joints.")
    if surface:
        limits.append("If that surface is what the part is about, name its node in the component, or judge it under surfaces.")
    limits += _pulses_elsewhere(motion, component)
    if not moves and not wanted and any(motion.targets_elsewhere(n) for n in component.own):
        limits.append("If such a pulse is all this part is meant to do, examine it under surfaces only.")
    hidden = [n for n in component.nodes if len(motion.seen(n)) and (motion.seen(n) != np.arange(len(times))).any()]
    if hidden:
        limits.append(f"{listing(names(ctx, hidden), 4)} {'are' if len(hidden) > 1 else 'is'} scaled to nothing for a while. What happens "
                      "meanwhile, and switching itself, is no motion.")
    if any(motion.with_the_root(n) for n in component.nodes):
        limits.append("It does not hang below the root, so its curves contain the movement of the whole model. Only what moves both in the "
                      "scene and against the root counts.")
    elif ctx.config.model.root is None and ctx.scene.nodes[component.nodes[0]].parent is None and len(ctx.scene.nodes) > len(component.nodes):
        limits.append("It hangs below no other node. If its curves contain the movement of the whole model, name the body as model.root; "
                      "then that movement is taken out.")
    judge(ctx, moves == wanted or surface is not None, code, check=CHECK, item=item.name, clip=motion.clip, component=name,
          measured=lead.value, expected=f"{'<' if wanted else '>='} {least:g} {unit}", threshold=least, units=unit,
          # Where nothing moves, the ends of the range are rounding noise. Nobody should look for something there.
          time_s=float(times[lead.extent.second] if lead.ratio > 1e-6 else times[0]), interval_s=(float(times[0]), float(times[-1])), message=text,
          evidence=evidence, limitations=limits,
          confidence="medium" if skinned and not moves or "named_nodes_stand_still" in evidence else "high")
    _add_curve(motion, name, lead, component)
    return state


def _pulses_elsewhere(motion: ClipMotion, component: ResolvedComponent) -> list[str]:
    """What of a component belongs to the checks of surfaces, and whether these look at it in this clip."""
    scene, told, out = motion.ctx.scene, set(), []
    for here in (True, False):
        found = {}
        for node in component.nodes:
            for watch in motion.elsewhere(node):
                what = [scene.nodes[node].name + part for part in ([""] if watch.targets is None else [
                    f"/{motion.ctx.geometry(node).target_names[k]}" for k in sorted(watch.targets)])]
                if (motion.clip in watch.clips) == here:
                    found.update({label: watch.item for label in what if label not in told})
        told |= set(found)
        if found:
            groups = listing(sorted(set(found.values())), 4)
            out.append(f"The pulse of {listing(list(found), 4)} " + (f"is judged under the surfaces of {groups}" if here else
                                                                    f"belongs to the surfaces of {groups}, but these leave this clip out")
                       + ". It does not count here, turning and moving do.")
    return out


def _channels(motion: ClipMotion, component: ResolvedComponent) -> list[str]:
    inside = set(component.nodes)
    return [f"{motion.ctx.scene.nodes[c.node].name} {c.path} ({len(c.key_times)} keys)"
            for c in motion.track.clip.channels if c.node in inside][:20]


def _add_curve(motion: ClipMotion, name: str, lead: Leading, component: ResolvedComponent) -> None:
    """The angle of the most rotating node about its main axis, for the viewer."""
    node = max(component.nodes, key=lambda n: motion.counted(n).rotation.value)
    if not len(motion.seen(node)):
        return
    curve, _ = rotation_curve(motion.curves(node)[0])
    centred = curve - curve.mean(axis=0)
    axis = np.linalg.svd(centred, full_matrices=False)[2][0]
    axis = axis * np.sign(axis[int(np.argmax(np.abs(axis)))])    # a hinge about -x is shown as one about +x
    motion.ctx.recorder.add_series(family=CHECK, item=motion.item.name, clip=motion.clip, component=name,
                                   name=f"own rotation of {motion.ctx.scene.nodes[node].name}", times=motion.times,
                                   values=curve @ axis, units="deg")


def _judge_pairs(motion: ClipMotion, moving: dict[str, ResolvedComponent]) -> dict[str, list[str]]:
    """Compare all moving components pairwise. Returns the partners each one shares its motion with."""
    ctx, item, clip = motion.ctx, motion.item, motion.clip
    if len(moving) < 2:
        return {}
    if len(motion.frames) < MIN_FRAMES:
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=next(iter(moving)), related=list(moving)[1:]):
            raise Blocked(f"the clip has only {len(motion.frames)} frames, at least {MIN_FRAMES} are needed to tell "
                          "whether two motions are alike", evidence={"frames": len(motion.frames)})
        return {}
    parents = [ctx.scene.nodes[c.nodes[0]].parent for c in moving.values()]
    sizes = [np.linalg.norm(linear_at_largest_scale(motion.track, p)) / np.sqrt(3.0) for p in parents]
    scale = float(np.median(sizes))                              # one for all: local curves are compared as authored
    portraits = {}
    for name, component in moving.items():
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=name):
            portraits[name] = portrait(motion, component.nodes, scale)
    shared: dict[str, list[str]] = {}
    closest: tuple[float, str, str] | None = None
    compared, findings = 0, 0
    for a, b in combinations(portraits, 2):
        with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=a, related=(b,)):
            relation = relate(motion, portraits[a], portraits[b])
            reported = relation.kind != "independent" and (relation.kind != "phase_shifted" or item.flag_phase_shifted)
            intended = any({a, b} <= set(r.components) and {relation.kind, *relation.also} & set(r.relations)
                           and clip in ctx.clip_names(r.clips) for r in item.allowed_relations)
            ctx.recorder.measure("motion_pairs", {
                "item": item.name, "clip": clip, "component": a, "related": b, "similarity": relation.similarity,
                "amplitude_ratio": relation.amplitude_ratio, "relation": relation.kind, "intended": intended,
                **{k: v for k, v in relation.evidence.items() if k in ("time_shift_s", "note")}})
            compared += 1
            if relation.kind in ("duplicated", "mirrored", "synchronized"):
                shared.setdefault(a, []).append(b)
                shared.setdefault(b, []).append(a)
            if not reported:
                now = relation.similarity if relation.at_once is None else relation.at_once
                closest = max(closest or (now, a, b), (now, a, b), key=lambda c: c[0])
                continue
            if intended or item.expect != "independent":
                ctx.recorder.observe(kind="shared_motion", clip=clip, component=a, value=relation.similarity,
                                     units="similarity (0..1)",
                                     detail=f"{relation.kind} with {b}" + (" (allowed)" if intended else ""))
                continue
            findings += 1
            _report_pair(motion, a, b, portraits[a], portraits[b], relation)
    if closest and not findings and item.expect == "independent":
        value, a, b = closest
        ctx.recorder.ok(
            check=CHECK, item=item.name, clip=clip, component=a, related=(b,), measured=value, answers=("shared motion",),
            expected=f"< {item.similarity:g}", threshold=item.similarity, units="similarity (0..1)",
            message=f"no two components share their motion; of {compared} pairs {a} and {b} are the most alike",
            evidence={"pairs_compared": compared, "components_compared": len(portraits),
                      "components_not_compared": [n for n in item.components if n not in portraits]},
            time_note="the similarity describes the whole clip",
            limitations=[f"Two motions count as shared only from a similarity of {item.similarity:g} at the same time"
                         + ("." if item.flag_phase_shifted else "; copies that run with a time offset are not reported "
                                                                "(flag_phase_shifted is off).")])
    return shared


def _report_pair(motion: ClipMotion, a: str, b: str, pa: Portrait, pb: Portrait, relation: Relation) -> None:
    ctx, item, (one, two) = motion.ctx, motion.item, relation.compared
    energy = sum(np.sum(c[BODY] ** 2, axis=1) / p.powers.sum() for p in (one, two) for node in p.blocks for c in node.values())
    far = int(motion.frames[first_peak(energy)])
    text = {"duplicated": f"{b} repeats the motion of {a}: {relation.how}", "mirrored": f"{b} is a mirror image of {a}: {relation.how}",
            "synchronized": f"{b} moves in step with {a}, {relation.how}",
            "phase_shifted": f"{b} repeats the motion of {a} {relation.how}"}[relation.kind]
    spun = relation.evidence.get("steady_spin_left_out_deg", {})
    alone = [ctx.scene.nodes[n].name for p, seen in ((pa, one), (pb, two)) for n in p.nodes if n not in seen.nodes]
    alone = [name for name in alone if name not in spun]
    if alone:
        text += f"; {listing(alone, 4)} {'move' if len(alone) > 1 else 'moves'} besides"
    if spun:
        text += f"; the steady spin of {listing(list(spun), 4)} is left out"
    limits = ["Compares the authored local curves. Whether both parts were meant to move together is not known; "
              "if so, list them under allowed_relations."]
    if ctx.config.model.root is None and all(ctx.scene.nodes[p.nodes[0]].parent is None for p in (pa, pb)):
        limits.append("Both parts hang below no other node. If their curves contain the movement of the whole model, that alone makes them "
                      "alike; name the body as model.root, then it is taken out.")
    if relation.kind == "mirrored":
        limits.append("For a pure sine a reversed copy and a copy half a period later are the same curve. Which one was "
                      "meant cannot be told.")
    if len(motion.frames) < 10:
        limits.append(f"Only {len(motion.frames)} frames: short motions resemble each other easily.")
    ctx.recorder.add(
        check=CHECK, item=item.name, code=FINDINGS[relation.kind], clip=motion.clip, component=a, related=(b,),
        measured=relation.similarity, expected=f"< {item.similarity:g}", threshold=item.similarity,
        units="similarity (0..1)", time_s=float(motion.times[far]), message=f"{text} (similarity {relation.similarity:.4f})",
        evidence={"amplitude_ratio": relation.amplitude_ratio, **relation.evidence,
                  "compared_nodes": [[ctx.scene.nodes[n].name, ctx.scene.nodes[m].name] for n, m in zip(one.nodes, two.nodes)][:20],
                  "unmatched_moving_nodes": alone[:20], "samples": _samples(motion, one, two, far)},
        limitations=limits, confidence="medium" if len(motion.frames) < 10 else "high")


def _samples(motion: ClipMotion, one: Portrait, two: Portrait, far: int) -> list[dict[str, Any]]:
    """Local pose of the most important corresponding nodes at a few frames, to compare by hand."""
    _, kind, k = max((float(np.sum(x[kind][BODY] ** 2)), kind, k) for k, (x, y) in enumerate(zip(one.blocks, two.blocks))
                     for kind in x if kind in y)
    frames = motion.frames
    rows = sorted({int(frames[0]), int(frames[len(frames) // 4]), int(frames[len(frames) // 2]),
                   int(frames[3 * len(frames) // 4]), far})
    out = []
    for row in rows:
        entry: dict[str, Any] = {"time_s": float(motion.times[row]), "property": kind}
        for label, node in (("first", one.nodes[k]), ("second", two.nodes[k])):
            track = motion.track
            entry[label] = (np.degrees(quat_rotvec(track.rotation[row, node])) if kind == "rotation"
                            else track.weights[node][row, int(kind.split()[1])] if kind.startswith("morph")
                            else getattr(track, kind)[row, node])
        out.append(entry)
    return out


def _measure(motion: ClipMotion, name: str, component: ResolvedComponent, state: str, partners: list[str]) -> None:
    """One row that keeps apart what this clip shows and what the rig would allow."""
    ctx, scene = motion.ctx, motion.ctx.scene
    lead = motion.leading(component.nodes)
    inside = set(component.nodes)
    targets = sum(len(g.target_names) for n in component.mesh_nodes if (g := scene.geometry(n)) is not None)
    ctx.recorder.measure("motion", {
        "item": motion.item.name, "clip": motion.clip, "component": name, "clip_demonstrates": state,
        "leading_quantity": lead.kind, "leading_value": lead.value, "units": motion.units[lead.kind],
        "own_rotation_deg": max(motion.counted(n).rotation.value for n in component.nodes),
        "own_translation": max(motion.counted(n).translation.value for n in component.nodes),
        "own_scale": max(motion.counted(n).scale.value for n in component.nodes),
        "own_deformation": max(motion.counted(n).deformation.value for n in component.nodes),
        "world_motion": motion.world_motion(component.nodes)[0], "shares_motion_with": partners,
        "rig_permits": {"pivot_nodes": names(ctx, component.own), "morph_targets": targets,
                        "animated_in_clips": [c.name for c in scene.clips if inside & set(c.animated_nodes())],
                        "statement": _permission(ctx, component, targets, state)}})


def _permission(ctx: AuditContext, component: ResolvedComponent, targets: int, state: str) -> str:
    pivots = f"{len(component.own)} own pivot node{'s' if len(component.own) != 1 else ''}"
    morphs = f" and {targets} morph target{'s' if targets != 1 else ''}" if targets else ""
    verb = "is moved independently" if state == "independent" else "could move independently"
    return f"{verb}: {pivots} ({listing(names(ctx, component.own))}){morphs}"
