"""E. Clipping: do two parts run through each other?

For every configured pair of components the meshes are compared triangle by
triangle at the examined frames. The answer is about geometry only. Nothing in
here knows cameras, materials or what a player looks at, so every record says
that visibility was not verified.

The work is arranged so that the usual case, parts that stay away from each
other, costs next to nothing: bounding boxes over all frames decide first, then
the box hierarchies of ``geom.tree`` find the few triangles that come close. Two
rigid parts whose relative pose repeats are compared only once.

What is scaled to nothing is nowhere: a whole mesh, or a piece of a skinned one
whose joints are. ``common.shown`` tells when, as for all other checks.

An overlap that is declared as intentional is meant for a joint: meshes that overlap
without any animation and in at least one of the clips. If a clip does not show such
a joint itself, its report waits until the others have been examined.
"""
from __future__ import annotations

from dataclasses import dataclass, field, replace
from functools import cached_property
from typing import Any, Collection, Iterable, Iterator, NamedTuple, Sequence

import numpy as np

from ..config import ClippingItem
from ..engine import AuditContext, Blocked, clipping_pairs
from ..geom.solid import Inside, Solid, inside
from ..geom.tree import Body, Budget, Tree, crossings, smallest_gap
from .common import HIDDEN, at, clips_to_run, finite, first_peak, fmt, full_size, interval_around, listing, rotation_part, rounding, shown

CHECK = "clipping"
#: Surfaces that sink into each other by less than this share of the smaller part's size are only touching. Far from the origin the last
#: digits of a file are larger than that, see ``rounding``.
TOUCH = 1e-4
#: Relative poses that differ by less than this share are the same pose, so one test answers for both.
SAME = 1e-5
#: Parts that shift against each other by more than this share move against each other.
MOVING = 1e-3
#: Gaps are worked out exactly up to this share of the smaller part's size. Beyond that a proven lower bound will do.
NEAR = 0.25
#: Vertices (or triangles) times poses that are held in memory at once for a mesh that changes its shape, and boxes times poses.
BLOCK = 300_000
#: Triangles per shell that are probed when two touching meshes might overlap without a crossing.
PROBES = 64
#: What an overlap without crossing triangles rests on.
SOLID = "Inside means inside a closed surface. A hollow part that was modelled without an inner wall counts as solid."


def run(ctx: AuditContext) -> None:
    meshes: dict[int, Mesh] = {}
    rests: dict[tuple[str, str, int], Rest] = {}
    for item in ctx.config.checks.clipping:
        clips = clips_to_run(ctx, item.clips)
        examined: dict[tuple[str, str], dict[str, Findings]] = {}                      # parts -> clip -> what was found
        waiting: list[tuple[str, str, str]] = []
        for clip in clips:
            stage: Stage | None = None
            for a, b in clipping_pairs(item):
                with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=a, related=(b,)):
                    stage = stage or Stage(ctx, clip, item.frame_step, meshes, rests)
                    found = examine(ctx, item, stage, a, b)
                    examined.setdefault((a, b), {})[clip] = found
                    if len(clips) > 1 and _needs_other_clips(item, stage, a, b, found):
                        waiting.append((clip, a, b))
                    else:
                        _report(ctx, item, stage, a, b, found, found.pairs)
        stage = None
        for clip, a, b in waiting:
            with ctx.attempt(check=CHECK, item=item.name, clip=clip, component=a, related=(b,)):
                stage = stage if stage and stage.clip == clip else Stage(ctx, clip, item.frame_step, meshes, rests)
                known = examined[a, b]
                _report(ctx, item, stage, a, b, known[clip], sorted({pair for found in known.values() for pair in found.pairs}),
                        [c for c in clips if c not in known or not known[c].finished])


# ================================================================ meshes and poses
#: Two nodes with a mesh, in the order of the parts they belong to.
Pair = tuple[int, int]


class Mesh:
    """What stays the same about the mesh of a node: triangles, box hierarchy, shells, and the rest pose."""

    def __init__(self, ctx: AuditContext, node: int):
        geometry, info = ctx.geometry(node), ctx.scene.nodes[node]
        used, triangles = np.unique(geometry.triangles, return_inverse=True)
        self.ctx, self.node, self.name = ctx, node, ctx.label(node)
        self.skinned, self.vertices, self.triangles = geometry.joints is not None, used, triangles.reshape(-1, 3)
        self.positions = finite(geometry.positions[used], f"a vertex position of {self.name}")
        self.deltas = finite(geometry.morph_deltas[:, used], f"a morph target of {self.name}")
        self.default_weights = geometry.default_weights
        if self.skinned:
            self.joints, self.pulled = geometry.joints[used], geometry.weights[used] > 0
            self.joint_nodes = ctx.scene.joints[info.skin]

    @cached_property
    def rest(self) -> Placed | str | None:
        """The pose of the file without any animation. None if the mesh is scaled or pressed to nothing there, which is nowhere, or a text that
        says why nobody knows its pose. The bind pose of a skinned mesh is not known here. (A flat mesh is gone as soon as it has no size in
        its own plane, whatever its scale is across it.)"""
        if self.skinned:
            return "A skinned mesh is involved"
        world, scene = np.eye(4), self.ctx.scene
        for n in (self.node, *scene.ancestors(self.node)):
            world = scene.nodes[n].rest_local @ world
        shape = self.positions + np.einsum("k,kvc->vc", self.default_weights, self.deltas)
        if not (np.isfinite(world).all() and np.isfinite(shape).all()):
            return f"The rest pose of {self.name} is damaged"
        placed, scale = Placed(shape[None], world[None, :3, :3], world[None, :3, 3]), np.linalg.norm(world[:3, :3])
        full = np.linalg.norm([np.ptp(self.positions, axis=0), *np.ptp(self.deltas, axis=1)], axis=1).max()        # with one target or without
        gone = scale <= HIDDEN * (1.0 + 1e-6) * full_size(self.ctx, [self.node]) or _size(placed)[0] <= HIDDEN * full * scale / 3 ** 0.5
        return None if gone else placed

    @cached_property
    def tree(self) -> Tree:
        return Tree(self.positions, self.triangles)

    @cached_property
    def solid(self) -> Solid:
        return Solid.of(self.positions, self.triangles)

    @property
    def closed(self) -> bool:
        return bool(self.solid.closed.all())

    @cached_property
    def piece(self) -> np.ndarray:
        """(V,) the shell each vertex belongs to. One more number stands for vertices that only triangles without area use."""
        out, real = np.full(len(self.vertices), len(self.solid.closed)), self.solid.shell >= 0
        out[self.triangles[real]] = self.solid.shell[real, None]
        return out

    @cached_property
    def held(self) -> list[tuple[np.ndarray, np.ndarray, list[int]]]:
        """The pieces of a skinned mesh, sorted by the joints that hold them: numbers of the pieces, vertices of one of them, joints."""
        rows, columns = np.nonzero(self.pulled)
        table = np.zeros((len(self.solid.closed) + 1, int(self.joints.max()) + 1), dtype=bool)
        table[self.piece[rows], self.joints[rows, columns]] = True
        sets, first, same = np.unique(table, axis=0, return_index=True, return_inverse=True)
        return [(np.flatnonzero(same.reshape(-1) == k), self.vertices[self.piece == first[k]], [self.joint_nodes[j] for j in np.flatnonzero(s)])
                for k, s in enumerate(sets) if s.any()]


class Placed(NamedTuple):
    """A mesh at some poses: ``world = linear @ shape + offset``. One shape, or one per pose if the mesh deforms."""

    shape: np.ndarray                  # (1 or S,V,3), NaN where a piece is not there
    linear: np.ndarray                 # (S,3,3)
    offset: np.ndarray                 # (S,3)


class Stage:
    """The meshes of one clip at the examined frames. A ``pose`` is the number of such a frame."""

    def __init__(self, ctx: AuditContext, clip: str, step: int, meshes: dict[int, Mesh], rests: dict[tuple[str, str, int], Rest]):
        self.ctx, self.clip, self.track, self.meshes, self.rests = ctx, clip, ctx.track(clip), meshes, rests
        self.samples = self.track.grid.uniform[::step]
        self.times = self.track.grid.times[self.samples]
        self._there: dict[int, np.ndarray] = {}
        self._boxes: dict[int, tuple[np.ndarray, np.ndarray, float]] = {}

    def mesh(self, node: int) -> Mesh:
        if node not in self.meshes:
            self.meshes[node] = Mesh(self.ctx, node)
        return self.meshes[node]

    def deforms(self, node: int) -> bool:
        mesh = self.mesh(node)
        return mesh.skinned or bool(len(mesh.deltas)) and bool(np.ptp(self.track.weights[node], axis=0).max() > 0)

    def there(self, node: int) -> np.ndarray:
        """(S, pieces) whether they are there. A rigid mesh is one piece, it is switched off as a whole. Those of a skinned mesh are
        numbered as in ``Mesh.piece``, because each may hang on joints of its own."""
        if node not in self._there:
            mesh = self.mesh(node)
            groups = mesh.held if mesh.skinned else [(np.zeros(1, dtype=int), None, [])]
            out = np.zeros((len(self.samples), len(mesh.solid.closed) + 1 if mesh.skinned else 1), dtype=bool)
            for pieces, vertices, _ in groups:
                out[:, pieces] = shown(self.ctx, self.track, node, vertices)[self.samples, None]
            self._there[node] = out
        return self._there[node]

    def place(self, node: int, poses: np.ndarray) -> Placed:
        mesh, samples = self.mesh(node), self.samples[poses]
        if mesh.skinned:
            points = finite(self.track.surface_points(node, mesh.vertices, samples), f"a skinned vertex of {mesh.name}")
            points[~self.there(node)[poses][:, mesh.piece]] = np.nan                  # nowhere, see geom.tree
            return Placed(points, np.tile(np.eye(3), (len(poses), 1, 1)), np.zeros((len(poses), 3)))
        shape = mesh.positions[None]
        if len(mesh.deltas):
            weights = finite(self.track.weights[node][samples if self.deforms(node) else samples[:1]], "a morph weight")
            shape = shape + np.einsum("tk,kvc->tvc", weights, mesh.deltas)
        world = finite(self.track.world[samples, node], f"the pose of {mesh.name}")
        return Placed(shape, world[:, :3, :3], world[:, :3, 3])

    def rest(self, a: str, b: str, found: Findings) -> Rest:
        """How two parts lie without any animation. All clips share the answer."""
        key = a, b, found.budget.limit
        if key not in self.rests:
            self.rests[key] = Rest([[self.mesh(n) for n in group] for group in found.nodes], found.budget.limit)
        return self.rests[key]

    def blocks(self, node: int, poses: np.ndarray) -> list[np.ndarray]:
        """Poses in portions that fit into memory."""
        mesh = self.mesh(node)
        step = BLOCK // max(len(mesh.vertices), len(mesh.triangles)) if self.deforms(node) else len(poses)
        return [poses[i:i + max(1, step)] for i in range(0, len(poses), max(1, step))]

    def boxes(self, node: int) -> tuple[np.ndarray, np.ndarray, float]:
        """World bounding box of a mesh in every pose, (S,3) lowest and highest corner, and its full size (a diagonal).

        A mesh that is switched off is nowhere at that moment: its box is empty (inf .. -inf). So is one that a morph target presses
        together to practically nothing."""
        if node not in self._boxes:
            low, high = np.empty((len(self.samples), 3)), np.empty((len(self.samples), 3))
            size, rest = np.empty(len(self.samples)), self.mesh(node).rest
            for poses in self.blocks(node, np.arange(len(self.samples))):
                placed = self.place(node, poses)
                low[poses], high[poses] = _box(placed, tight=self.deforms(node))
                size[poses] = _size(placed)
            size[~self.there(node).any(axis=1)] = 0.0
            hidden = size <= HIDDEN * max(size.max(), _size(rest).max() if isinstance(rest, Placed) else 0.0)
            low[hidden], high[hidden] = np.inf, -np.inf
            self._boxes[node] = low, high, float(size.max())
        return self._boxes[node]

    def apart(self, a: int, b: int) -> np.ndarray:
        """(S,) distance between the boxes of two meshes in every pose. The meshes are at least this far apart."""
        return _between(*self.boxes(a)[:2], *self.boxes(b)[:2])

    def views(self, a: int, b: int, poses: np.ndarray, size: float) -> Iterator[View]:
        for part in self.blocks(a, poses):
            for block in self.blocks(b, part):
                yield View(self.mesh(a), self.mesh(b), self.place(a, block), self.place(b, block), block, size)

    def moves(self, a: int, b: int, size: float) -> bool:
        """Whether two meshes shift against each other, or change their shape, while both of them are there."""
        there = np.flatnonzero(np.isfinite(self.boxes(a)[0][:, 0]) & np.isfinite(self.boxes(b)[0][:, 0]))
        return self.deforms(a) or self.deforms(b) or any(view.moving for view in self.views(a, b, there, size))


def _box_corners(shape: np.ndarray) -> np.ndarray:
    """(G,8,3) corners of the boxes around G shapes; the first and the last one are opposite."""
    low, high = shape.min(axis=1), shape.max(axis=1)
    return np.stack([np.where([k & 1, k & 2, k & 4], high, low) for k in range(8)], axis=1)


def _box(placed: Placed, tight: bool) -> tuple[np.ndarray, np.ndarray]:
    """Lowest and highest corner (S,3) of the world bounding box in each pose, from all vertices if ``tight``, otherwise only
    from the corners of the mesh's own box: much quicker for many poses, and at most a little too large."""
    points = (placed.shape if tight else _box_corners(placed.shape)) @ np.swapaxes(placed.linear, 1, 2)
    return np.fmin.reduce(points, axis=1) + placed.offset, np.fmax.reduce(points, axis=1) + placed.offset          # NaN is not there


def _between(low_a: np.ndarray, high_a: np.ndarray, low_b: np.ndarray, high_b: np.ndarray) -> np.ndarray:
    """Distance between boxes that are given by their lowest and highest corners (..., 3). Infinite if one of them is empty."""
    return np.linalg.norm(np.maximum(np.maximum(low_a - high_b, low_b - high_a), 0.0), axis=-1)


def _size(placed: Placed) -> np.ndarray:
    """(S,) diagonal of the mesh's own box in world length, which does not depend on how the mesh is turned."""
    extent = np.fmax.reduce(placed.shape, axis=1) - np.fmin.reduce(placed.shape, axis=1)
    return np.linalg.norm(placed.linear @ extent[..., None], axis=(1, 2))


class View:
    """Two placed meshes in common coordinates: those of the first one, but unscaled, so that lengths stay true.

    There the boxes of the first mesh fit tightly, and two rigid parts that repeat
    a relative pose do so visibly. The bodies ``a`` and ``b`` hold every such pose
    once: ``same[k]`` is the body pose that stands for ``poses[k]``, and ``first[p]``
    is the first k for which body pose p stands."""

    def __init__(self, a: Mesh, b: Mesh, at_a: Placed, at_b: Placed, poses: np.ndarray, size: float):
        self.poses, self.turn, self.origin = poses, rotation_part(at_a.linear), at_a.offset
        back = np.swapaxes(self.turn, 1, 2)
        linear = back @ at_a.linear, back @ at_b.linear
        offset = np.zeros((len(poses), 3)), np.einsum("tij,tj->ti", back, at_b.offset - at_a.offset)
        self.first = self.same = np.arange(len(poses))
        self.moving = True
        if len(at_a.shape) == 1 and len(at_b.shape) == 1:
            corners = np.concatenate([_box_corners(p.shape) @ np.swapaxes(m, 1, 2) + o[:, None]
                                      for p, m, o in zip((at_a, at_b), linear, offset)], axis=1)
            corners -= corners[:1]
            self.moving = bool(np.abs(corners).max() > MOVING * size)
            rounded = np.round(corners / (SAME * size)).reshape(len(poses), -1) + 0.0        # + 0.0 removes negative zeros
            _, found, same = np.unique(rounded, axis=0, return_index=True, return_inverse=True)
            self.first = np.sort(found)                # in the order of time, not of the coordinates
            self.same = np.searchsorted(self.first, found[same.reshape(-1)])
        self.a, self.b = (Body(mesh.tree, p.shape[self.first] if len(p.shape) > 1 else p.shape, m[self.first], o[self.first])
                          for mesh, p, m, o in zip((a, b), (at_a, at_b), linear, offset))

    def world(self, k: Any, points: np.ndarray) -> np.ndarray:
        """Common coordinates back to the world as it is in ``poses[k]``."""
        return np.einsum("...ij,...j->...i", self.turn[k], points) + self.origin[k]


# ==================================================================== measurement
class Cut(NamedTuple):
    """Two meshes that cross, in the poses in which they do. (Large machines have too many pairs of meshes to store a number for every pose.)"""

    poses: np.ndarray                  # (K,)
    counts: np.ndarray                 # (K,) crossing triangle pairs
    compared: np.ndarray               # (K,) the pose that was compared in place of each of them


class Enclosed(NamedTuple):
    """A mesh that shares space with another one although no triangles cross, in the poses in which it does."""

    own: int
    other: int
    poses: np.ndarray                  # (K,)
    shells: np.ndarray                 # (K,) how many of its shells do so
    place: np.ndarray                  # (K,3) a point inside both


@dataclass
class Findings:
    """Everything that was found out about one pair of components in one clip."""

    nodes: tuple[list[int], list[int]]                                     # the meshes of either part
    size: float                        # of the smaller part
    tolerance: float                   # by this much they may sink into each other and still only touch
    counts: np.ndarray                 # (S,) crossing triangle pairs of all meshes together
    shells: np.ndarray                 # (S,) shells that share space with the other part although no triangles cross
    budget: Budget
    hidden: int                        # frames in which one of the parts is switched off
    left_out: list[tuple[str, str, int]]                                   # what is switched off while the rest of its part is compared
    crossing: dict[Pair, Cut] = field(default_factory=dict)
    enclosed: list[Enclosed] = field(default_factory=list)
    gap: float | None = None
    gap_is: str = "not measured"       # or "exact", "at least", "at most", "surfaces cross"
    closest: Pair | None = None        # the two nodes with the smallest gap
    closest_points: dict[str, Any] = field(default_factory=dict)
    open_meshes: list[str] = field(default_factory=list)                   # cannot contain anything
    pose: int = 0                      # where the worst value, or the smallest gap, occurs

    @property
    def touching(self) -> bool:
        return self.gap is not None and self.gap <= self.tolerance

    @property
    def finished(self) -> bool:
        return not self.budget.exhausted

    @property
    def single(self) -> bool:
        """Whether each part is a single mesh, so that nobody has to ask which ones a sentence is about."""
        return len(self.nodes[0]) == len(self.nodes[1]) == 1

    def pair(self, one: int, two: int) -> Pair:
        """Two meshes in the order of their parts."""
        return (one, two) if one in self.nodes[0] else (two, one)

    @property
    def pairs(self) -> list[Pair]:
        """All pairs of meshes that overlap at some time, whether they cross or one lies inside the other."""
        return list(dict.fromkeys([*self.crossing, *(self.pair(e.own, e.other) for e in self.enclosed)]))

    def only(self, pairs: Collection[Pair]) -> Findings:
        """The same without the overlaps of all other meshes."""
        wanted = set(pairs)
        return replace(self, crossing={pair: cut for pair, cut in self.crossing.items() if pair in wanted},
                       enclosed=[e for e in self.enclosed if self.pair(e.own, e.other) in wanted]).added_up()

    def added_up(self) -> Findings:
        """With the totals of all meshes, and the pose in which they are largest."""
        self.counts, self.shells = np.zeros_like(self.counts), np.zeros_like(self.counts)
        for cut in self.crossing.values():
            self.counts[cut.poses] += cut.counts
        for e in self.enclosed:
            self.shells[e.poses] += e.shells
        if self.crossing or self.enclosed:
            self.pose = first_peak(self.counts if self.crossing else self.shells)
        return self


class Rest:
    """How the meshes of two parts lie in the pose of the file. Every two are compared once, for all clips. So nothing in here comes from a
    clip: neither sizes nor coordinates nor what is left of a work limit. Otherwise it would matter which clip asks first."""

    def __init__(self, parts: list[list[Mesh]], limit: int):
        self.meshes, self.limit = {m.node: m for part in parts for m in part}, limit
        self.boxes = {n: _box(m.rest, tight=True) for n, m in self.meshes.items() if isinstance(m.rest, Placed)}
        self.size = min(max((float(_size(m.rest)[0]) for m in part if isinstance(m.rest, Placed)), default=0.0) for part in parts)
        self._overlaps: dict[Pair, tuple[int, int] | None] = {}

    def overlap(self, a: int, b: int) -> tuple[int, int] | None:
        """Crossing triangle pairs of two meshes and, if there are none, enclosed shells. None if that is not known, see ``doubt``."""
        if (a, b) not in self._overlaps:
            self._overlaps[a, b] = self._compare(a, b)
        return self._overlaps[a, b]

    def _compare(self, a: int, b: int) -> tuple[int, int] | None:
        if self.gone(a, b):
            return 0, 0
        if a not in self.boxes or b not in self.boxes:
            return None
        corners, own, other = (*self.boxes[a], *self.boxes[b]), self.meshes[a], self.meshes[b]
        if _between(*corners)[0] > 0:
            return 0, 0
        tolerance, budget = max(TOUCH * self.size, rounding(*corners)), Budget(self.limit)
        there, back = (View(x, y, x.rest, y.rest, np.zeros(1, dtype=int), self.size) for x, y in ((own, other), (other, own)))
        crossing = sum(len(c.pose) for c in crossings(there.a, there.b, tolerance, budget))
        if budget.exhausted:
            return None
        return crossing, 0 if crossing else len(_probe(there, own, other, tolerance).pose) + len(_probe(back, other, own, tolerance).pose)

    def overlaps(self, a: int, b: int) -> bool:
        """Whether two meshes are known to overlap without any animation, like a shoulder that sinks into the body."""
        return bool(sum(self.overlap(a, b) or ()))

    def gone(self, a: int, b: int) -> list[str]:
        """Which of two meshes are scaled to nothing in the rest pose."""
        return [self.meshes[n].name for n in (a, b) if self.meshes[n].rest is None]

    def open_around(self, a: int, b: int) -> list[str]:
        """Which of two meshes that do not cross may hold the other one without anybody noticing: it is not closed, and its box is larger."""
        return [self.meshes[outer].name for inner, outer in ((a, b), (b, a)) if not self.gone(a, b) and not self.meshes[outer].closed
                and (self.boxes[outer][0] <= self.boxes[inner][0]).all() and (self.boxes[inner][1] <= self.boxes[outer][1]).all()]

    def doubt(self, a: int, b: int) -> str:
        """Why nobody knows whether two meshes overlap in the rest pose. Empty if it is known."""
        if self.overlap(a, b) is None:
            return next((p for p in (self.meshes[a].rest, self.meshes[b].rest) if isinstance(p, str)),
                        "The comparison of the rest pose was stopped at the work limit")
        around = [] if self.overlaps(a, b) else self.open_around(a, b)
        return f"{' and '.join(around)} may hold the other one, but {'are' if len(around) > 1 else 'is'} not closed" if around else ""

    def is_new(self, a: int, b: int) -> bool:
        """Whether it is certain that two meshes do not overlap in the rest pose."""
        return not self.overlaps(a, b) and not self.doubt(a, b)


def _mesh_nodes(ctx: AuditContext, stage: Stage, name: str, other: str) -> list[int]:
    """Nodes of a component that carry triangles. Nodes that belong to both components, or that nothing draws, are left out."""
    shared = set(ctx.component(other).nodes)
    nodes = [n for n in ctx.component(name).mesh_nodes if n not in shared and ctx.scene.nodes[n].in_scene]
    if not nodes:
        raise Blocked(f"{name} has no mesh of its own to compare with {other}", evidence={
            "component": name, "nodes": [ctx.scene.nodes[n].path for n in ctx.component(name).nodes[:20]]})
    ctx.require_pose(stage.track, nodes)
    nodes = [n for n in nodes if len(ctx.geometry(n).triangles)]
    if not nodes:
        raise Blocked(f"the meshes of {name} have no triangles, only points or lines", evidence={"component": name})
    if not any(np.isfinite(stage.boxes(n)[0]).any() for n in nodes):
        raise Blocked(f"{name} is scaled to nothing during the whole clip", evidence={"component": name})
    return nodes


def _left_out(ctx: AuditContext, stage: Stage, nodes: tuple[list[int], list[int]], compared: np.ndarray) -> list[tuple[str, str, int]]:
    """Meshes, and pieces of skinned ones, that are switched off although their part is there: name, path, in how many of these frames."""
    out = []
    for node in (*nodes[0], *nodes[1]):
        path, mesh, there = ctx.scene.nodes[node].path, stage.mesh(node), stage.there(node)
        gone = compared & ~np.isfinite(stage.boxes(node)[0][:, 0])
        out.append((mesh.name, path, int(np.count_nonzero(gone))))
        for pieces, _, joints in mesh.held if mesh.skinned else ():
            what, by = f"{len(pieces)} piece{'s' * (len(pieces) > 1)} of", f"held by {listing([ctx.label(j) for j in joints], 3)}"
            out.append((f"{what} {mesh.name} ({by})", f"{what} {path}, {by}", int(np.count_nonzero(compared & ~gone & ~there[:, pieces[0]]))))
    return [entry for entry in out if entry[2]]


def examine(ctx: AuditContext, item: ClippingItem, stage: Stage, a: str, b: str) -> Findings:
    """Crossings first. Only if there are none: how close do the surfaces come, and is one part inside the other?"""
    nodes = _mesh_nodes(ctx, stage, a, b), _mesh_nodes(ctx, stage, b, a)
    size = min(max(stage.boxes(n)[2] for n in group) for group in nodes)
    there = [np.any([np.isfinite(stage.boxes(n)[0][:, 0]) for n in group], axis=0) for group in nodes]
    both = there[0] & there[1]
    if not both.any():
        raise Blocked(f"{a} and {b} are never there at the same time, one of them is always scaled to nothing",
                      evidence={"components": [a, b]})
    nearest, farthest_out = _approach(stage, nodes)
    out = Findings(nodes, size, max(TOUCH * size, rounding(farthest_out)), np.zeros(len(both), dtype=int), np.zeros(len(both), dtype=int),
                   Budget(item.max_triangle_pairs), int(np.count_nonzero(~both)), _left_out(ctx, stage, nodes, both))
    meeting = [(nodes[0][i], nodes[1][j]) for i, j in np.argwhere(nearest == 0)]
    for own, other in meeting:
        _cross(stage, own, other, np.flatnonzero(stage.apart(own, other) == 0), out)
        if not out.finished:
            break
    if out.crossing:
        out.gap, out.gap_is = 0.0, "surfaces cross"
    elif out.finished:
        _closest(ctx, stage, nodes, nearest, max(NEAR * size, 2.0 * item.proximity, 2.0 * out.tolerance), out)
    for own, other in meeting if out.finished else []:
        # No triangles of two meshes cross while one is completely inside the other. Each pair is asked for itself: a shoulder that always
        # crosses must not hide a hand that is swallowed.
        silent = np.flatnonzero(stage.apart(own, other) == 0)
        if (own, other) in out.crossing:
            silent = np.setdiff1d(silent, out.crossing[own, other].poses)
        if len(silent):
            _enclose(stage, own, other, silent, out)
            _enclose(stage, other, own, silent, out)
    return out.added_up()


def _approach(stage: Stage, nodes: tuple[list[int], list[int]]) -> tuple[np.ndarray, float]:
    """(nodes of a, nodes of b) how close the boxes of every two meshes come, and the largest coordinate of a mesh in a pose in which it meets
    one of the other part.

    That coordinate tells how exactly the places are known at which something can cross. A blade that is parked far away until it is drawn
    says nothing about that. The distances of all meshes in all poses may not fit into memory, so they are worked out in portions."""
    nearest, largest, step = np.empty((len(nodes[0]), len(nodes[1]))), 0.0, max(1, BLOCK // len(stage.samples))
    for k in range(0, len(nodes[1]), step):
        low, high = (np.stack([stage.boxes(n)[side] for n in nodes[1][k:k + step]], axis=1) for side in (0, 1))          # (S, some, 3)
        for i, node in enumerate(nodes[0]):
            own_low, own_high, _ = stage.boxes(node)
            apart = _between(own_low[:, None], own_high[:, None], low, high)
            nearest[i, k:k + step] = apart.min(axis=0)
            if not nearest[i, k:k + step].all():
                pose, other = np.nonzero(apart == 0)
                largest = max(largest, *(float(np.abs(c).max()) for c in (own_low[pose], own_high[pose], low[pose, other], high[pose, other])))
    return nearest, largest


def _cross(stage: Stage, a: int, b: int, poses: np.ndarray, out: Findings) -> None:
    """Count the crossing triangle pairs of two meshes in these poses."""
    counts, compared = np.zeros(len(poses), dtype=int), poses.copy()
    for view in stage.views(a, b, poses, out.size):
        found = np.zeros(view.a.poses, dtype=int)
        for batch in crossings(view.a, view.b, out.tolerance, out.budget):
            found += np.bincount(batch.pose, minlength=len(found))
        rows = np.searchsorted(poses, view.poses)
        counts[rows], compared[rows] = found[view.same], view.poses[view.first[view.same]]
        if not out.finished:
            break
    hit = np.flatnonzero(counts)
    if len(hit):
        out.crossing[a, b] = Cut(poses[hit], counts[hit], compared[hit])


def _closest(ctx: AuditContext, stage: Stage, nodes: tuple[list[int], list[int]], nearest: np.ndarray, reach: float,
             out: Findings) -> None:
    """Smallest gap between two components whose surfaces do not cross, exact if it is below ``reach``, which has to be more than the
    tolerance: below that they touch.

    To prove that parts stay farther apart than that takes only boxes, which is why distant parts cost so little."""
    best = reach
    for flat in np.argsort(nearest, axis=None, kind="stable"):
        i, j = np.unravel_index(int(flat), nearest.shape)
        if nearest[i, j] >= best or best <= out.tolerance or not out.finished:
            break
        a, b = nodes[0][i], nodes[1][j]
        for view in stage.views(a, b, np.flatnonzero(stage.apart(a, b) < best), out.size):
            gap = smallest_gap(view.a, view.b, out.budget, best, out.tolerance)
            if gap is None:
                continue
            k, best, out.closest = view.first[gap.pose], gap.value, (a, b)
            out.gap, out.pose = gap.value, int(view.poses[k])
            out.closest_points = {
                "node_a": ctx.scene.nodes[a].path, "node_b": ctx.scene.nodes[b].path, "triangle_a": gap.triangle_a,
                "triangle_b": gap.triangle_b, "point_a": view.world(k, gap.point_a), "point_b": view.world(k, gap.point_b)}
    if out.closest:
        out.gap_is = "at most" if not out.finished or 0.0 < best <= out.tolerance else "exact"
    else:
        out.gap, out.gap_is = max(float(nearest.min()), reach if out.finished else 0.0), "at least"


def _enclose(stage: Stage, own: int, other: int, poses: np.ndarray, out: Findings) -> None:
    """Look for shells of a mesh that share space with another mesh although nothing crosses."""
    parts = []
    for view in stage.views(own, other, poses, out.size):
        got = _probe(view, stage.mesh(own), stage.mesh(other), out.tolerance if out.touching else 0.0)          # out.gap is known here
        found, first = np.unique(got.pose, return_index=True)
        points = np.zeros((view.a.poses, 3))
        points[found] = got.point[first]
        shells = np.bincount(got.pose, minlength=view.a.poses)[view.same]
        hit = np.flatnonzero(shells)
        parts.append((view.poses[hit], shells[hit], view.world(hit, points[view.same[hit]])))
    if any(len(hit) for hit, _, _ in parts):
        out.enclosed.append(Enclosed(own, other, *map(np.concatenate, zip(*parts))))
    if not stage.mesh(other).closed and stage.mesh(other).name not in out.open_meshes:
        out.open_meshes.append(stage.mesh(other).name)


def _probe(view: View, own: Mesh, other: Mesh, touch: float) -> Inside:
    """Without contact one place per shell tells whether it is inside. With contact many are tried, just below the surface."""
    return inside(view.a, own.solid, view.b, other.solid, 2.0 * touch, PROBES if touch else 1)


# ======================================================================== records
def _declared(item: ClippingItem, a: str, b: str) -> bool:
    return bool({(a, b), (b, a)} & {tuple(pair) for pair in item.intentional_overlap})


def _needs_other_clips(item: ClippingItem, stage: Stage, a: str, b: str, found: Findings) -> bool:
    """Whether one clip does not tell what a declared overlap is about: something overlaps that does not in the rest pose, and nothing does
    that could be the joint. Perhaps this clip has torn it."""
    if not found.pairs or not found.finished or not _declared(item, a, b):
        return False
    rest = stage.rest(a, b, found)
    return any(rest.is_new(*pair) for pair in found.pairs) and not any(rest.overlaps(*pair) for pair in found.pairs)


def _report(ctx: AuditContext, item: ClippingItem, stage: Stage, a: str, b: str, found: Findings, overlapping: list[Pair],
            unsure: Sequence[str] = ()) -> None:
    """One record and one table row.

    A shoulder that sinks into the body is a joint. The declaration was made for it, not for the hand of the same arm, also in a clip that
    pulls the shoulder out. Such a joint overlaps in the rest pose and in a clip: a gun that lies in the body at rest, because nobody put it
    into the hand there, is none. It is looked for among ``overlapping``. If there is none the declaration can only mean what happens during
    the clip, and what nobody knows about cannot be held against anybody. ``unsure``: clips that could not be asked, or not to the end."""
    unit, frames, clip, declared = ctx.config.model.length_unit, len(stage.times), stage.clip, _declared(item, a, b)
    everything, excused = found, declared and found.finished           # a comparison that was stopped is never excused
    joint = [pair for pair in overlapping if stage.rest(a, b, found).overlaps(*pair)] if excused else []
    beyond = [pair for pair in found.pairs if stage.rest(a, b, found).is_new(*pair)] if joint else []
    if beyond:
        found = found.only(beyond)
    describe = (_describe_unfinished if not found.finished else _describe_crossing if found.crossing
                else _describe_enclosed if found.enclosed else _describe_clear)
    code, kind, fields, evidence, limitations = describe(ctx, item, stage, a, b, found)
    if everything.pairs and found.finished:
        doubts, unknown = _doubts(ctx, stage.rest(a, b, found), everything, declared)
        limitations += doubts
        if unknown and declared:
            evidence["covered_because_nobody_knows"] = unknown[:40]
    if declared and not code:
        fields["message"] += ", although their overlap is declared as intentional"
    elif beyond:
        fields["message"] += (f". The declared overlap covers {listing(_pair_names(ctx, joint), 3)}, which overlap in the rest pose, but not "
                              f"{listing(_pair_names(ctx, beyond), 3)}")
        evidence["covered_by_the_declaration"] = _pair_names(ctx, joint)[:20]
        limitations.append("If this overlap is meant as well, give these nodes a component of their own and declare it.")
    elif excused:                                      # the numbers stay, the judgement changes
        code, kind = "", "intentional_overlap"
        fields = {**{k: fields[k] for k in ("measured", "units", "time_s", "confidence")},
                  "expected": "any, the overlap is declared as intentional",
                  "message": fields["message"] + ". This is declared as intentional"}
        if unsure:
            limitations.append(f"{a} and {b} could not be compared completely in {listing(unsure, 3)}. If meshes that overlap in the rest pose do "
                               "so there too, only these are meant, and this overlap is not.")
    evidence = {"visibility": "UNVERIFIED", "class": kind, "frames_examined": frames, "touching_below": found.tolerance,
                **evidence}
    both = sorted(set(ctx.component(a).mesh_nodes) & set(ctx.component(b).mesh_nodes))
    if both:
        evidence["meshes_of_both_parts"] = [ctx.scene.nodes[n].path for n in both[:20]]
        limitations.append(f"{listing([ctx.label(n) for n in both], 4)} belongs to both parts and was left out.")
    if found.hidden:
        evidence["frames_with_a_hidden_part"] = found.hidden
        limitations.append(f"In {found.hidden} of the {frames} frames one of the parts is scaled to practically nothing or being switched "
                           "on or off. They were left out.")
    if found.left_out:
        evidence["frames_with_hidden_meshes"] = {where: count for _, where, count in found.left_out[:20]}
        limitations.append("Left out while scaled to practically nothing or being switched on or off: "
                           + listing([f"{what} in {count}" for what, _, count in found.left_out], 4) + f" of the {frames} frames.")
    common = dict(check=CHECK, item=item.name, clip=clip, component=a, related=(b,), evidence=evidence, limitations=[
        "Compares surfaces, not pictures. Whether anybody can see this is not verified.",
        f"Known only at the {frames} examined frames" + (f" (frame_step {item.frame_step})" if item.frame_step > 1 else "")
        + "; nothing is claimed about the time between them.",
        f"Parts that sink into each other by less than {fmt(found.tolerance)} {unit} count as touching.", *limitations])
    if code:
        ctx.recorder.add(code=code, **fields, **common)
    else:
        ctx.recorder.ok(**fields, **common)
    ctx.recorder.measure("clipping", {
        "item": item.name, "clip": clip, "component": a, "other": b, "class": kind, "visibility": "UNVERIFIED",
        "crossing_pairs": int(found.counts.max()), "frames_with_crossings": int(np.count_nonzero(found.counts)),
        "frames_with_overlap": int(np.count_nonzero(found.counts + found.shells)), "enclosed_shells": int(found.shells.max()),
        "smallest_gap": found.gap, "gap_is": found.gap_is, "units": unit, "worst_at_s": fields.get("time_s"),
        "frames_examined": frames, "triangle_pairs_compared": found.budget.used})


def _pair_names(ctx: AuditContext, pairs: Iterable[Pair]) -> list[str]:
    return [f"{ctx.label(a)} / {ctx.label(b)}" for a, b in pairs]


def _doubts(ctx: AuditContext, rest: Rest, found: Findings, declared: bool) -> tuple[list[str], list[str]]:
    """Why nobody knows of some of the overlapping meshes whether they overlap without any animation, and the names of these pairs."""
    reasons: dict[str, list[Pair]] = {}
    for pair in found.pairs:
        why = rest.doubt(*pair)
        if why and (declared or rest.overlap(*pair) is None):          # of an open mesh the record says what that means, see ``_history``
            reasons.setdefault(why, []).append(pair)
    covered = ", so the declaration covers them as well" if declared else ""
    return [f"{why}. Whether {'the parts' if found.single and not declared else listing(_pair_names(ctx, pairs))} overlap without any "
            f"animation is not known{covered}." for why, pairs in reasons.items()], _pair_names(ctx, [p for ps in reasons.values() for p in ps])


#: Code ("" for PASS), class, fields of the record, evidence, limitations.
Description = tuple[str, str, dict[str, Any], dict[str, Any], list[str]]


def _describe_unfinished(ctx: AuditContext, item: ClippingItem, stage: Stage, a: str, b: str, found: Findings) -> Description:
    """The work limit was hit. That is never a PASS, not even if only the search for the smallest gap was cut short."""
    crossed = int(np.count_nonzero(found.counts))
    if crossed:
        known = f"Until then crossings were found in {crossed} of {len(stage.times)} frames, so the parts do overlap, but how " \
                "much is unknown"
    elif found.gap_is == "not measured":
        known = "Until then no crossing was found, but the rest is unknown"
    else:                                              # all crossings had been looked for before
        near = f" ({fmt(found.gap)} {ctx.config.model.length_unit} or less)" if found.closest else ""
        known = f"No triangles cross, but how close the parts come{near} and whether one lies inside the other is unknown"
    evidence = {"triangle_pairs_compared": found.budget.used, "work_limit": found.budget.limit,
                "crossing_pairs_found_so_far": int(found.counts.max()), "frames_with_crossings_so_far": crossed}
    moment: dict[str, Any] = {"time_note": "the comparison was not finished"}
    if crossed:                                        # what is proven already stays with the record, with place and time
        moment = {"time_s": float(stage.times[found.pose])}
        evidence["nodes_found_crossing_so_far"] = [[ctx.scene.nodes[n].path for n in pair] for pair in found.crossing]
    return "GEOMETRY_NOT_VERIFIED", "not_verified", {
        "measured": found.budget.used, "expected": f"finished within {found.budget.limit}", "threshold": found.budget.limit,
        "units": "triangle pairs", **moment,
        "message": f"the comparison of {a} and {b} was stopped at its work limit of {found.budget.limit} triangle pairs. "
                   + f"{known}. Raise max_triangle_pairs or frame_step",
    }, evidence, []


def _describe_crossing(ctx: AuditContext, item: ClippingItem, stage: Stage, a: str, b: str, found: Findings) -> Description:
    """Which triangles cross at the worst frame, where, and since when."""
    pose, times, mask, unit = found.pose, stage.times, found.counts > 0, ctx.config.model.length_unit
    ends, by_nodes, longest = [], {}, {}
    for (own, other), cut in found.crossing.items():
        k = int(np.searchsorted(cut.poses, pose))
        if k == len(cut.poses) or cut.poses[k] != pose:
            continue
        # The pose that was compared, but placed in the world as at the worst frame. The tolerance is a shade smaller, so that
        # rounding cannot lose what was counted before.
        view, = stage.views(own, other, np.unique([cut.compared[k], pose]), found.size)
        got = list(crossings(view.a, view.b, 0.999 * found.tolerance, Budget(found.budget.limit), np.zeros(1, dtype=int)))
        start, end = (view.world(-1, np.concatenate([getattr(g, side) for g in got])) for side in ("start", "end"))
        length = np.linalg.norm(end - start, axis=1)
        paths = ctx.scene.nodes[own].path, ctx.scene.nodes[other].path
        by_nodes[" / ".join(paths)] = int(cut.counts[k])
        ends.append(np.stack([start, end]))
        k = int(np.argmax(length))
        if length[k] > longest.get("shared_segment_length", 0.0):
            longest = {"node_a": paths[0], "node_b": paths[1],
                       "triangle_a": int(np.concatenate([g.triangle_a for g in got])[k]),
                       "triangle_b": int(np.concatenate([g.triangle_b for g in got])[k]),
                       "segment_start": start[k], "segment_end": end[k], "shared_segment_length": float(length[k])}
    line = np.concatenate(ends, axis=1)                # start and end of every segment
    share = np.linalg.norm(line[1] - line[0], axis=1)
    history, text, limitations = _history(ctx, stage, a, b, found)
    crossed, overlap = int(np.count_nonzero(mask)), mask | (found.shells > 0)
    within = int(np.count_nonzero(overlap)) - crossed
    nested, frames = _inside(stage, found), [len(e.poses) for e in found.enclosed]
    if nested:
        text = f". Completely inside: {listing([f'{n} in {k} frame' + 's' * (k > 1) for n, k in zip(nested, frames)], 3)}{text}"
        limitations.append(SOLID)
        history = {"inside": nested[:20], "frames_inside": frames[:20], "frames_with_overlap": crossed + within,
                   "first_overlap_s": float(times[np.argmax(overlap)]), **history}
    if within:
        story = (f"{a} and {b} overlap in {crossed + within} of {len(times)} examined frames: in {crossed} they cut into each other, in {within} "
                 f"one of them or a piece of it lies completely inside the other. Most crossings {at(ctx, times[pose])}")
    else:
        story = f"{a} and {b} cut into each other in {crossed} of {len(times)} examined frames, most {at(ctx, times[pose])}"
    ctx.recorder.add_series(family=CHECK, item=item.name, clip=stage.track.clip.name, component=f"{a} / {b}",
                            name="crossing triangle pairs", times=times, values=found.counts, units="triangle pairs")
    return "GEOMETRY_INTERSECTION_CONFIRMED", "confirmed_intersection", {
        "measured": int(found.counts[pose]), "expected": "== 0", "threshold": 0, "units": "triangle pairs",
        "confidence": "high", "time_s": times[pose], "interval_s": interval_around(times, overlap, pose),
        "message": f"{story}: {found.counts[pose]} triangle pairs cross along {fmt(share.sum())} {unit}{text}",
    }, {"crossing_pairs_by_nodes": dict(sorted(by_nodes.items(), key=lambda e: -e[1])[:20]), "example": longest,
        "centre_of_the_cut": share @ line.mean(axis=0) / share.sum(), "extent_of_the_cut": np.ptp(line, axis=(0, 1)),
        "length_of_the_cut": float(share.sum()), "frames_with_crossings": crossed,
        "first_crossing_s": float(times[np.argmax(mask)]), **history}, limitations


def _describe_enclosed(ctx: AuditContext, item: ClippingItem, stage: Stage, a: str, b: str, found: Findings) -> Description:
    pose, times, total, nested = found.pose, stage.times, found.shells, _inside(stage, found)
    history, text, limitations = _history(ctx, stage, a, b, found)
    overlapping = int(np.count_nonzero(total))
    return "GEOMETRY_INTERSECTION_LIKELY", "likely_intersection", {
        "measured": int(total[pose]), "expected": "== 0", "threshold": 0, "units": "enclosed shells", "confidence": "medium",
        "time_s": times[pose], "interval_s": interval_around(times, total > 0, pose),
        "message": f"{a} and {b} overlap although no triangles cross: {listing(nested)}, in {overlapping} of {len(times)} examined "
                   f"frames{text}",
    }, {"inside": nested[:20], "crossing_pairs": 0, "frames_with_overlap": overlapping,
        "place_inside_both": next(e.place[e.poses == pose][0] for e in found.enclosed if pose in e.poses), **history}, [*limitations, SOLID]


def _describe_clear(ctx: AuditContext, item: ClippingItem, stage: Stage, a: str, b: str, found: Findings) -> Description:
    time, gap = float(stage.times[found.pose]), f"{fmt(found.gap)} {ctx.config.model.length_unit}"
    evidence, limitations = {"gap_is": found.gap_is, **found.closest_points}, []
    moment: dict[str, Any] = {"time_s": time}
    if found.closest:
        text = ("they touch " if found.touching else f"they come within {gap} ") + at(ctx, time)
        evidence["parts_move_against_each_other"] = stage.moves(*found.closest, found.size)
    else:                                              # a bound, not a measured value: it belongs to no particular moment
        text, moment = f"they stay at least {gap} apart", {"time_note": "holds at every examined frame"}
    if found.touching:
        limitations.append(f"Where parts touch, shared space without crossing triangles was looked for at up to {PROBES} places per "
                           "shell.")
    limitations += _not_closed(found.open_meshes)
    return "", "proximity" if found.gap < item.proximity else "clear", {
        "measured": found.gap, "expected": "no crossing triangles", "units": ctx.config.model.length_unit, **moment,
        "message": f"{a} and {b} do not cross; {text}"}, evidence, limitations


def _inside(stage: Stage, found: Findings) -> list[str]:
    """Which mesh lies inside which, or how many of its pieces do in the frame with most of them."""
    out = []
    for e in found.enclosed:
        mesh, most = stage.mesh(e.own), int(e.shells.max())
        pieces = "" if most == len(mesh.solid.closed) else f"{most} of {len(mesh.solid.closed)} pieces of "
        out.append(f"{pieces}{mesh.name} in {stage.mesh(e.other).name}")
    return out


def _not_closed(open_meshes: list[str]) -> list[str]:
    return [f"Not closed, so a part that lies completely inside is not noticed: {listing(open_meshes, 4)}."] if open_meshes else []


def _history(ctx: AuditContext, stage: Stage, a: str, b: str, found: Findings) -> tuple[dict[str, Any], str, list[str]]:
    """Is it the model or the animation? What the overlapping meshes do in the rest pose, and whether they move at all.

    "They" are the two parts. If one of these has several meshes, others of them may do the opposite, so the meshes are named instead."""
    rest, moving = stage.rest(a, b, found), any(stage.moves(*pair, found.size) for pair in found.pairs)
    known = {pair: rest.overlap(*pair) for pair in found.pairs}
    old, new = ([p for p, overlap in known.items() if overlap and bool(sum(overlap)) == wanted] for wanted in (True, False))
    unknown = [p for p, overlap in known.items() if overlap is None]
    called = lambda pairs: "They" if found.single else listing(_pair_names(ctx, pairs), 3)
    crossing, nested = (sum(overlap[k] for overlap in known.values() if overlap) for k in (0, 1))
    around, gone = ([name for pair in new for name in found_in(*pair)] for found_in in (rest.open_around, rest.gone))
    exact = all(rest.meshes[n].closed for pair in new for n in pair if not rest.gone(*pair))
    evidence: dict[str, Any] = {"parts_move_against_each_other": moving,
                                "already_in_rest_pose": True if old else "unknown" if unknown or around else False}
    if not unknown and found.crossing:
        evidence["crossing_pairs_in_rest_pose"] = crossing
    if not unknown and (nested or not found.crossing):
        evidence["enclosed_shells_in_rest_pose"] = nested
    if not old and not unknown:
        away = f", where {listing(list(dict.fromkeys(gone)), 3)} {'are' if len(set(gone)) > 1 else 'is'} scaled to nothing" if gone else ""
        of = "" if found.single else f" of {called(new)}"
        text = (f". {called(new)} do not overlap in the rest pose{away}" if exact else f". No triangles{of} cross in the rest pose"
                + ("" if found.crossing else " either, and nothing lies inside a closed surface there")) + ", so the animation causes it"
    elif not new and not unknown:
        text = (". In the rest pose one of them or a piece of it lies inside the other already" if found.single and found.crossing and nested
                and not crossing else f". {called(old)} overlap in the rest pose already" + ("" if moving else " and do not move against each other"))
    else:                                              # some do and some do not, so they are named
        verb = "overlap" if exact else "cross"
        text = ". " + ", ".join([f"{called(old)} overlap in the rest pose already"] * bool(old)
                                + [f"{called(new)} do not {verb} {'there' if old else 'in the rest pose'}"] * bool(new))
    return evidence, text if old or new else "", _not_closed(list(dict.fromkeys([*found.open_meshes, *around])))
