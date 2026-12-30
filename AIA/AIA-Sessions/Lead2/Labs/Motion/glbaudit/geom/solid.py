"""Shells of a mesh, whether they are closed, and what lies inside them.

Two meshes can overlap without a single crossing triangle: one is completely
inside the other, or both end flush at the same planes. The winding number finds
that. It tells how often a surface wraps around a point, is a whole number for
every closed surface, however bumpy, and needs no ray that could hit an edge.
"""
from __future__ import annotations

import math
from typing import NamedTuple

import numpy as np

from .tree import Body

WORK = 20_000_000                      # point-triangle pairs in one call of ``inside``; beyond that it probes fewer places


class Solid(NamedTuple):
    """The connected pieces (shells) of a mesh, numbered by their first triangle. Vertices at the same place count as one."""

    shell: np.ndarray                  # (F,) shell of each triangle, -1 for a triangle without area
    closed: np.ndarray                 # (S,) the shell has no border and all its triangles face the same side
    outward: np.ndarray                # (S,) +1 if the triangles of a closed shell face outwards, otherwise -1

    @classmethod
    def of(cls, points: np.ndarray, triangles: np.ndarray) -> "Solid":
        _, same = np.unique(points + 0.0, axis=0, return_inverse=True)
        corners = same.reshape(-1)[triangles]
        real = np.flatnonzero((corners[:, 0] != corners[:, 1]) & (corners[:, 1] != corners[:, 2])
                              & (corners[:, 2] != corners[:, 0]))
        corners = corners[real]
        shell = np.full(len(triangles), -1)
        if not len(real):
            return cls(shell, np.zeros(0, dtype=bool), np.zeros(0))
        _, first, piece = np.unique(_connected(corners, len(points))[corners[:, 0]], return_index=True, return_inverse=True)
        count = len(first)
        piece = np.argsort(np.argsort(first))[piece]
        shell[real] = piece
        # Every edge of a closed shell is walked as often in one direction as in the other.
        tail, head = corners.reshape(-1), corners[:, [1, 2, 0]].reshape(-1)
        edges, edge = np.unique(np.minimum(tail, head) * len(points) + np.maximum(tail, head), return_inverse=True)
        open_edge = np.bincount(edge, weights=np.where(tail < head, 1, -1), minlength=len(edges)) != 0
        closed = np.bincount(np.repeat(piece, 3), weights=open_edge[edge], minlength=count) == 0
        t = points[triangles[real]] - points.mean(axis=0)
        volume = np.bincount(piece, weights=np.einsum("mi,mi->m", t[:, 0], np.cross(t[:, 1], t[:, 2])), minlength=count)
        return cls(shell, closed, np.where(volume < 0, -1.0, 1.0))

    def members(self) -> list[np.ndarray]:
        """The triangles of each shell."""
        order = np.argsort(self.shell, kind="stable")
        return np.split(order, np.searchsorted(self.shell[order], np.arange(len(self.closed))))[1:]


def _connected(corners: np.ndarray, count: int) -> np.ndarray:
    """Smallest vertex of the piece each vertex belongs to."""
    label = np.arange(count)
    while True:
        lowest = label[corners].min(axis=1)
        joined = label.copy()
        np.minimum.at(joined, label[corners].reshape(-1), np.repeat(lowest, 3))
        while not np.array_equal(joined, joined[joined]):
            joined = joined[joined]
        if np.array_equal(joined, label):
            return label
        label = joined


def winding(points: np.ndarray, corners: np.ndarray) -> np.ndarray:
    """How often the surface made of the triangles (F,3,3) wraps around each of the points (P,3).

    For a closed surface 0 means outside, anything else inside, negative if it is
    turned inside out. Sum of the signed solid angles (van Oosterom and Strackee)."""
    out = np.zeros(len(points))
    step = max(1, 100_000 // max(1, len(corners)))
    for start in range(0, len(points), step):
        a, b, c = np.moveaxis(corners[None] - points[start:start + step, None, None], (2, 3), (0, 1))
        la, lb, lc = (np.sqrt(v[0] ** 2 + v[1] ** 2 + v[2] ** 2) for v in (a, b, c))
        volume = (a[0] * (b[1] * c[2] - b[2] * c[1]) + a[1] * (b[2] * c[0] - b[0] * c[2])
                  + a[2] * (b[0] * c[1] - b[1] * c[0]))
        ab, bc, ca = (u[0] * v[0] + u[1] * v[1] + u[2] * v[2] for u, v in ((a, b), (b, c), (c, a)))
        out[start:start + step] = np.arctan2(volume, la * lb * lc + ab * lc + bc * la + ca * lb).sum(axis=1)
    return out / (2.0 * math.pi)


class Inside(NamedTuple):
    pose: np.ndarray                   # (K,) one row per pose and shell of the content that is found inside
    shell: np.ndarray
    point: np.ndarray                  # (K,3) a place that belongs to both, common coordinates


def inside(content: Body, pieces: Solid, container: Body, hull: Solid, depth: float, samples: int) -> Inside:
    """Shells of one mesh that lie in a closed shell of another one, in every pose.

    Up to ``samples`` triangles of each shell are probed at ``depth`` below the
    surface. If the meshes do not touch, one probe decides, because a shell is then
    completely in or completely out. If they touch, a depth above the tolerance
    tells contact from overlap: for a closed shell the probe must be inside both,
    for an open one the places on both sides of the triangle must be inside.
    """
    shells, walls = pieces.members(), [m for m, closed in zip(hull.members(), hull.closed) if closed]
    if not shells or not walls:
        return Inside(np.zeros(0, dtype=int), np.zeros(0, dtype=int), np.zeros((0, 3)))
    samples = max(1, min(samples, WORK // (content.poses * len(shells) * sum(map(len, walls)))))
    chosen = np.concatenate([_spread(m, samples) for m in shells])
    pose, triangle = np.repeat(np.arange(content.poses), len(chosen)), np.tile(chosen, content.poses)
    shell = pieces.shell[triangle]
    corners = content.corners(pose, triangle)
    middle, normal = corners.mean(axis=1), np.cross(corners[:, 1] - corners[:, 0], corners[:, 2] - corners[:, 0])
    size = np.linalg.norm(normal, axis=1)
    down = -normal / np.where(size > 0, size, 1.0)[:, None] * np.where(content.mirrored[pose], -1.0, 1.0)[:, None]
    down *= pieces.outward[shell, None]
    found = _within(container, walls, pose, middle + depth * down)
    if depth > 0:
        closed = pieces.closed[shell]
        both = np.flatnonzero(found & ~closed)
        found[both] = _within(container, walls, pose[both], (middle - depth * down)[both])
        for s in np.unique(shell[found & closed]):     # a thin plate: the probe may have come out on the other side
            rows = np.flatnonzero(found & closed & (shell == s))
            found[rows] = _within(content, [shells[s]], pose[rows], (middle + depth * down)[rows])
    rows = np.flatnonzero(found)
    _, first = np.unique(pose[rows] * len(pieces.closed) + shell[rows], return_index=True)
    rows = rows[first]
    return Inside(pose[rows], shell[rows], (middle + depth * down)[rows])


def _spread(items: np.ndarray, most: int) -> np.ndarray:
    """At most ``most`` of the items, evenly spread over the list."""
    return items if len(items) <= most else items[np.arange(most) * len(items) // most]


def _within(body: Body, walls: list[np.ndarray], pose: np.ndarray, points: np.ndarray) -> np.ndarray:
    """Which of the points, each in its own pose, lie inside the closed shells ``walls`` (lists of triangles).

    The windings of the shells add up: a cavity that has a wall of its own is
    outside. A shell never winds around a point outside its box, so most of the
    work is skipped for meshes made of many pieces."""
    total = np.zeros(len(points))
    thick = np.flatnonzero(~body.flat[pose])           # a body that is pressed flat has no inside
    local = np.linalg.solve(body.linear[pose[thick]], (points[thick] - body.offset[pose[thick]])[..., None])[..., 0]
    for k, shape in enumerate(body.shape):             # one for all poses, or one per pose
        mine = np.arange(len(thick)) if len(body.shape) == 1 else np.flatnonzero(pose[thick] == k)
        for shell in walls if len(mine) else []:
            corners = shape[body.tree.triangles[shell]]
            low, high = corners.min(axis=(0, 1)), corners.max(axis=(0, 1))
            near = mine[np.all((local[mine] >= low) & (local[mine] <= high), axis=1)]
            total[thick[near]] += winding(local[near], corners)
    return np.abs(total) > 0.5
