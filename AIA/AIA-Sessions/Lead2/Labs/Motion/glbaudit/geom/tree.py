"""Crossing triangles and the smallest gap of two meshes in many poses at once.

A mesh is wrapped into a hierarchy of boxes (:class:`Tree`). It is a perfect
binary tree: level ``l`` has ``2**l`` nodes, the children of node ``i`` are
``2 i`` and ``2 i + 1``. A level therefore is an array, a deformed mesh gets new
boxes without a new tree, and a search handles thousands of box pairs from many
frames in every step instead of walking the tree in Python.

Searches keep at most a few chunks of box pairs per level in memory, never all
pairs of triangles, and stop when their :class:`Budget` is used up.

A corner that is NaN means that its triangle is not there in that pose. It is in
no box, crosses nothing and is close to nothing.
"""
from __future__ import annotations

from typing import Callable, Iterator, NamedTuple

import numpy as np

from .triangles import cross, distance

# Sizes were chosen by measurement on tubes of 264 to 4896 triangles in 150 poses.
LEAF = 2                               # most triangles in one leaf
FRONT = 40_000                         # box pairs handled in one step
BATCH = 2_000                          # leaf pairs whose triangles are compared in one step
ACCURACY = 1e-4                        # the smallest gap is exact up to this share of itself
NOWHERE = -1e100                       # half size of a box around nothing: far from every other, and its square is still a number


class Budget:
    """Allows ``limit`` triangle pairs to be compared, in all searches that share it.

    ``used`` is how many really were compared, never more than the limit.
    ``exhausted`` means that more would have been needed, so the result is incomplete.
    A pair is compared once it is known whether, or how closely, its two triangles
    meet. For most pairs their bounding boxes tell."""

    def __init__(self, limit: int):
        self.limit, self.used, self.exhausted = limit, 0, False

    def grant(self, pairs: int) -> int:
        """How many of the next ``pairs`` may still be compared. The caller has to compare exactly that many."""
        granted = min(pairs, self.limit - self.used)
        self.used += granted
        self.exhausted = self.exhausted or granted < pairs
        return granted


class Tree:
    """Groups the triangles of a mesh by place, always halving a group along its longest side."""

    def __init__(self, points: np.ndarray, triangles: np.ndarray):
        count = len(triangles)
        if not count:
            raise ValueError("a tree needs at least one triangle")
        self.triangles, self.depth = triangles, max(0, int(np.ceil(np.log2(count / LEAF))))
        centres = points[triangles].mean(axis=1)
        order = np.arange(count)
        for level in range(self.depth):
            start = self._start(level)
            group = np.repeat(np.arange(2 ** level), np.diff(start))
            c = centres[order]
            side = np.maximum.reduceat(c, start[:-1]) - np.minimum.reduceat(c, start[:-1])
            order = order[np.lexsort((c[np.arange(count), np.argmax(side, axis=1)[group]], group))]
        self.order, self.start = order, self._start(self.depth)

    def _start(self, level: int) -> np.ndarray:
        """First position in ``order`` of every node of a level, and the end. Children split their parent exactly."""
        return np.arange(2 ** level + 1) * len(self.triangles) // 2 ** level

    def boxes(self, shape: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        """Centre and half size (G,2**(depth+1)-1,3) of all nodes, for G shapes of the mesh (G,V,3)."""
        corners = shape[:, self.triangles[self.order]]
        # fmin and fmax pass over NaN, and corners.min() is NaN if one of the three is.
        low = [np.fmin.reduceat(corners.min(axis=2), self.start[:-1], axis=1)]
        high = [np.fmax.reduceat(corners.max(axis=2), self.start[:-1], axis=1)]
        for _ in range(self.depth):
            low.insert(0, np.fmin(low[0][:, ::2], low[0][:, 1::2]))
            high.insert(0, np.fmax(high[0][:, ::2], high[0][:, 1::2]))
        lowest, highest = np.concatenate(low, axis=1), np.concatenate(high, axis=1)
        empty = np.isnan(lowest)
        return np.where(empty, 0.0, (lowest + highest) / 2.0), np.where(empty, NOWHERE, (highest - lowest) / 2.0)


class Body:
    """A mesh in S poses: its shape, given once or once per pose, placed by ``x -> linear x + offset``."""

    def __init__(self, tree: Tree, shape: np.ndarray, linear: np.ndarray, offset: np.ndarray):
        self.poses, self.tree = len(linear), tree
        volume = np.linalg.det(linear)
        self.mirrored, self.flat = volume < 0, np.abs(volume) <= 1e-12 * np.abs(linear).max(axis=(1, 2)) ** 3
        self.turns, self.shifts = (np.ptp(m, axis=0).max() > 1e-12 * np.abs(m).max() for m in (linear, offset))
        # Whatever stays the same in all poses is done here once instead of again and again in the searches.
        if not self.turns:
            shape, linear = shape @ linear[0].T, np.broadcast_to(np.eye(3), linear.shape)
            if not self.shifts:
                shape, offset = shape + offset[0], np.zeros_like(offset)
        self.shape, self.linear, self.offset, self.size = shape, linear, offset, np.abs(linear)
        self.centre, self.half = tree.boxes(shape)

    def box(self, level: int, pose: np.ndarray, node: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        """Centre and half size of boxes around the placed nodes, parallel to the common axes."""
        index, shape = 2 ** level - 1 + node, pose if len(self.shape) > 1 else 0
        centre, half = self.centre[shape, index], self.half[shape, index]
        if self.turns:
            centre, half = (np.einsum("mij,mj->mi", m[pose], x) for m, x in ((self.linear, centre), (self.size, half)))
        return centre + self.offset[pose] if self.turns or self.shifts else centre, half

    def corners(self, pose: np.ndarray, triangle: np.ndarray) -> np.ndarray:
        """Placed corners (M,3,3) of single triangles."""
        points = self.shape[pose[:, None] if len(self.shape) > 1 else 0, self.tree.triangles[triangle]]
        if self.turns:
            points = np.einsum("mij,mkj->mki", self.linear[pose], points)
        return points + self.offset[pose, None] if self.turns or self.shifts else points


def _gap(a: Body, b: Body, levels: tuple[int, int], pose: np.ndarray, i: np.ndarray, j: np.ndarray) -> np.ndarray:
    """Distance between the boxes of two nodes. No triangle pair below them can be closer."""
    (centre_a, half_a), (centre_b, half_b) = a.box(levels[0], pose, i), b.box(levels[1], pose, j)
    apart = np.maximum(np.abs(centre_a - centre_b) - half_a - half_b, 0.0)
    return np.sqrt(np.einsum("mi,mi->m", apart, apart))


def _children(a: Body, b: Body, levels: tuple[int, int], *columns: np.ndarray
              ) -> tuple[tuple[int, int], list[np.ndarray], int]:
    """Replace every pair of nodes by the pairs of their children, 4 or, where one side already is a leaf, 2 of them."""
    pose, i, j = columns
    down_a, down_b = levels[0] < a.tree.depth, levels[1] < b.tree.depth
    width = (1 + down_a) * (1 + down_b)
    pose, i, j = (np.repeat(c, width) for c in (pose, i, j))
    side = np.tile(np.arange(width), len(columns[0]))
    if down_a:
        i = 2 * i + side % 2
    if down_b:
        j = 2 * j + (side // 2 if down_a else side)
    return (levels[0] + down_a, levels[1] + down_b), [pose, i, j], width


def _close_leaves(a: Body, b: Body, poses: np.ndarray, close: Callable[[np.ndarray], np.ndarray], nearest_first: bool
                  ) -> Iterator[tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]]:
    """Leaf pairs that pass ``close(gap of their boxes)``, in batches of (pose, leaf of a, leaf of b, gap).

    ``close`` is asked again before every step, because a search for the smallest
    gap gets stricter while it runs."""
    root = np.zeros(len(poses), dtype=int)
    stack = [((0, 0), [poses, root, root], _gap(a, b, (0, 0), poses, root, root))]
    while stack:
        levels, columns, gap = stack.pop()
        keep = np.flatnonzero(close(gap))
        if nearest_first:
            keep = keep[np.argsort(gap[keep], kind="stable")]
        at_leaves = levels == (a.tree.depth, b.tree.depth)
        step = BATCH if at_leaves else FRONT // 4
        if len(keep) > step:                           # the rest waits until the nearest part is finished
            stack.append((levels, [c[keep[step:]] for c in columns], gap[keep[step:]]))
            keep = keep[:step]
        if not len(keep):
            continue
        columns = [c[keep] for c in columns]
        if at_leaves:
            yield columns[0], columns[1], columns[2], gap[keep]
        else:
            deeper, columns, _ = _children(a, b, levels, *columns)
            stack.append((deeper, columns, _gap(a, b, deeper, *columns)))


def _apart(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    """Distance between the boxes of single triangles (M,3,3)."""
    low_a, high_a = np.minimum(np.minimum(a[:, 0], a[:, 1]), a[:, 2]), np.maximum(np.maximum(a[:, 0], a[:, 1]), a[:, 2])
    low_b, high_b = np.minimum(np.minimum(b[:, 0], b[:, 1]), b[:, 2]), np.maximum(np.maximum(b[:, 0], b[:, 1]), b[:, 2])
    gap = np.maximum(np.maximum(low_a - high_b, low_b - high_a), 0.0)
    return np.sqrt(np.einsum("mi,mi->m", gap, gap))


def _triangle_pairs(a: Body, b: Body, pose: np.ndarray, i: np.ndarray, j: np.ndarray
                    ) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Every triangle of leaf i with every triangle of leaf j."""
    first_a, first_b = a.tree.start[i], b.tree.start[j]
    many_b = b.tree.start[j + 1] - first_b
    count = (a.tree.start[i + 1] - first_a) * many_b
    pair = np.repeat(np.arange(len(pose)), count)
    k = np.arange(len(pair)) - np.repeat(np.cumsum(count) - count, count)
    return (pose[pair], a.tree.order[first_a[pair] + k // many_b[pair]], b.tree.order[first_b[pair] + k % many_b[pair]])


def _granted(budget: Budget, *columns: np.ndarray) -> tuple[np.ndarray, ...]:
    """The rows for which the budget still allows a comparison."""
    count = budget.grant(len(columns[0]))
    return tuple(c[:count] for c in columns)


class Crossings(NamedTuple):
    pose: np.ndarray                   # (K,) one row per crossing triangle pair
    triangle_a: np.ndarray
    triangle_b: np.ndarray
    start: np.ndarray                  # (K,3) the segment both triangles share
    end: np.ndarray


def crossings(a: Body, b: Body, tolerance: float, budget: Budget, poses: np.ndarray | None = None) -> Iterator[Crossings]:
    """All properly crossing triangle pairs, in batches. If the budget is exhausted afterwards, those among the compared ones."""
    poses = np.arange(a.poses) if poses is None else poses
    for pose, i, j, _ in _close_leaves(a, b, poses, lambda gap: gap == 0, nearest_first=False):
        pose, ta, tb = _granted(budget, *_triangle_pairs(a, b, pose, i, j))
        ca, cb = a.corners(pose, ta), b.corners(pose, tb)
        near = np.flatnonzero(_apart(ca, cb) == 0)
        found = cross(ca[near], cb[near], tolerance)
        if len(found.pairs):
            rows = near[found.pairs]
            yield Crossings(pose[rows], ta[rows], tb[rows], found.start, found.end)
        if budget.exhausted:
            return


class Gap(NamedTuple):
    value: float
    pose: int
    triangle_a: int
    triangle_b: int
    point_a: np.ndarray                # (3,) where the two meshes are closest, common coordinates
    point_b: np.ndarray


def smallest_gap(a: Body, b: Body, budget: Budget, below: float = np.inf, enough: float = 0.0) -> Gap | None:
    """Smallest distance between the surfaces over all poses, exact up to ``ACCURACY``. None if it is not ``below``.

    Meshes are treated as surfaces: a small mesh inside a large hollow one has a
    gap. The search ends as soon as a gap of at most ``enough`` is found: surfaces
    that touch do so in many places, and comparing them all tells nothing more.
    Then, and if the budget is exhausted, the result is only an upper bound."""
    best: Gap | None = None
    limit = below

    def compare(pose: np.ndarray, i: np.ndarray, j: np.ndarray) -> bool:
        nonlocal best, limit
        pose, ta, tb = _granted(budget, *_triangle_pairs(a, b, pose, i, j))
        ca, cb = a.corners(pose, ta), b.corners(pose, tb)
        near = np.flatnonzero(_apart(ca, cb) < limit * (1.0 - ACCURACY))
        if len(near):
            value, p, q = distance(ca[near], cb[near])
            k = int(np.argmin(value))
            if value[k] < limit:
                row = near[k]
                limit = float(value[k])
                best = Gap(limit, int(pose[row]), int(ta[row]), int(tb[row]), p[k], q[k])
        return limit > enough and not budget.exhausted

    # A quick descent into the closest boxes of every pose gives a good first value, which then rules out most of the rest.
    poses = np.arange(a.poses)
    levels, columns = (0, 0), [poses, np.zeros(len(poses), dtype=int), np.zeros(len(poses), dtype=int)]
    while levels != (a.tree.depth, b.tree.depth):
        levels, columns, width = _children(a, b, levels, *columns)
        nearest = np.argmin(_gap(a, b, levels, *columns).reshape(-1, width), axis=1) + width * poses
        columns = [c[nearest] for c in columns]
    if not compare(*columns):
        return best
    for pose, i, j, _ in _close_leaves(a, b, poses, lambda gap: gap < limit * (1.0 - ACCURACY), nearest_first=True):
        if not compare(pose, i, j):
            break
    return best
