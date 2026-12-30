"""Two triangles: do they cross, and how far are they apart? Answered for many pairs at once.

Every function takes two arrays (M,3,3): M triangles with three corners each in
one common coordinate system. The first triangle of one array is compared with
the first of the other, and so on.

Inside, coordinates come first: (xyz, corner, M). NumPy then works on long rows
instead of millions of tiny vectors, which is several times faster.
"""
from __future__ import annotations

from typing import NamedTuple

import numpy as np

NEXT = np.array([1, 2, 0])             # edge i of a triangle runs from corner i to corner NEXT[i]
CHUNK = 1000                           # pairs handled at once; larger arrays leave the processor cache and are slower


class Crossing(NamedTuple):
    pairs: np.ndarray                  # (K,) which of the M pairs cross
    start: np.ndarray                  # (K,3) ends of the segment they share
    end: np.ndarray

    @property
    def length(self) -> np.ndarray:
        return np.linalg.norm(self.end - self.start, axis=1)


def _coordinates_first(t: np.ndarray) -> np.ndarray:
    return np.ascontiguousarray(np.asarray(t, dtype=float).transpose(2, 1, 0))


def _dot(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _cross(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    return np.stack([a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]])


def _heights(t: np.ndarray, plane: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Heights (corner, M) of the triangles t above the planes of other triangles, their unit normals, and whether these
    exist: a triangle without area has no normal."""
    u, v = plane[:, 1] - plane[:, 0], plane[:, 2] - plane[:, 0]
    normal = _cross(u, v)
    size = np.sqrt(_dot(normal, normal))
    valid = size > 1e-12 * np.maximum(_dot(u, u), _dot(v, v))
    normal /= np.where(valid, size, 1.0)
    return _dot(t - plane[:, :1], normal[:, None]), normal, valid


# ===================================================================== crossing
def cross(a: np.ndarray, b: np.ndarray, tolerance: float) -> Crossing:
    """Pairs that properly cross: each has corners on both sides of the other, and they share a real segment.

    A corner closer to the plane of the other triangle than ``tolerance`` lies on
    that plane, and a segment that is not longer than ``tolerance`` is a point. So
    triangles that touch, share an edge, lie in one plane or have no area never
    cross, and neither do surfaces that sink into each other by less than that.
    """
    index, a, b = np.arange(len(a)), _coordinates_first(a), _coordinates_first(b)
    sides: list[tuple[np.ndarray, np.ndarray]] = []
    for a_above_b in (True, False):                    # most pairs already fail the first of the two tests
        height, normal, valid = _heights(a, b) if a_above_b else _heights(b, a)
        height[np.abs(height) <= tolerance] = 0.0
        keep = np.flatnonzero(valid & (height.max(axis=0) > 0) & (height.min(axis=0) < 0))
        index, a, b = index[keep], a[..., keep], b[..., keep]
        sides = [(h[:, keep], n[:, keep]) for h, n in [*sides, (height, normal)]]
    (height_a, normal_b), (height_b, normal_a) = sides
    along = _cross(normal_a, normal_b)
    size = np.sqrt(_dot(along, along))
    along /= np.where(size > 1e-12, size, 1.0)
    (a1, a2), (b1, b2) = _cut(a, height_a), _cut(b, height_b)
    # All four points lie on the line in which the planes meet. The shared segment is where both intervals overlap.
    at_a2, at_b1, at_b2 = _dot(a2 - a1, along), _dot(b1 - a1, along), _dot(b2 - a1, along)
    low = np.maximum(np.minimum(0.0, at_a2), np.minimum(at_b1, at_b2))
    high = np.minimum(np.maximum(0.0, at_a2), np.maximum(at_b1, at_b2))
    found = (size > 1e-12) & (high - low > tolerance)
    return Crossing(index[found], (a1 + low * along)[:, found].T, (a1 + high * along)[:, found].T)


def _cut(t: np.ndarray, height: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """The two points in which the outline of a triangle meets a plane, from the heights of its corners above it."""
    each = np.arange(t.shape[2])
    single = np.where(np.count_nonzero(height > 0, axis=0) == 1, np.argmax(height, axis=0), np.argmin(height, axis=0))
    tip, h = t[:, single, each], height[single, each]
    first, second = ((single + step) % 3 for step in (1, 2))
    return (tip + h / (h - height[first, each]) * (t[:, first, each] - tip),
            tip + h / (h - height[second, each]) * (t[:, second, each] - tip))


# ===================================================================== distance
def distance(a: np.ndarray, b: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Smallest distance of each pair, and the point on either triangle where it occurs. Zero where they cross.

    The closest points lie on two edges, or on a corner of one triangle and inside
    the other, unless an edge of one goes through the other. All these cases are
    tried, so triangles without area, which are lines or points, work as well.
    """
    parts = [_distance(a[i:i + CHUNK], b[i:i + CHUNK]) for i in range(0, max(1, len(a)), CHUNK)]
    value, p, q = (np.concatenate(column) for column in zip(*parts))
    return value, p, q


def _distance(a: np.ndarray, b: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    a, b = _coordinates_first(a), _coordinates_first(b)
    origin = b[:, :1].copy()                           # small numbers keep their precision in products
    a, b, each = a - origin, b - origin, np.arange(a.shape[2])
    s, t, square = _edges(a, b)
    i, j = np.divmod(np.argmin(square, axis=0), 3)
    p = a[:, i, each] + s[i, j, each] * (a[:, NEXT[i], each] - a[:, i, each])
    q = b[:, j, each] + t[i, j, each] * (b[:, NEXT[j], each] - b[:, j, each])
    best = square.min(axis=0)
    for own, other, swapped in ((a, b, False), (b, a, True)):
        square, point, onto = _faces(own, other)
        closer = square < best
        point, onto = (onto, point) if swapped else (point, onto)
        best, p, q = np.where(closer, square, best), np.where(closer, point, p), np.where(closer, onto, q)
    return np.sqrt(best), (p + origin[:, 0]).T, (q + origin[:, 0]).T


def _edges(a: np.ndarray, b: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """For each edge p + s u of a and each edge q + t v of b: s and t of the closest points (3,3,M), both in 0..1, and
    their squared distance (9,M). Edges may be parallel or have no length."""
    u, v = a[:, NEXT] - a, b[:, NEXT] - b
    uu, vv = _dot(u, u)[:, None], _dot(v, v)[None]
    uv = _dot(u[:, :, None], v[:, None])
    ur = _dot(u, a)[:, None] - _dot(u[:, :, None], b[:, None])       # r = p - q
    vr = _dot(v[:, None], a[:, :, None]) - _dot(v, b)[None]
    has_u, has_v, crossed = uu > 0, vv > 0, uu * vv - uv * uv
    safe_u, safe_v, skew = np.where(has_u, uu, 1.0), np.where(has_v, vv, 1.0), crossed > 1e-14 * uu * vv
    s = _share((uv * vr - ur * vv) / np.where(skew, crossed, 1.0), skew)
    t = _share((uv * s + vr) / safe_v, has_v)
    s = _share((uv * t - ur) / safe_u, has_u)
    gap = (a[:, :, None] + s * u[:, :, None]) - (b[:, None] + t * v[:, None])
    return s, t, _dot(gap, gap).reshape(9, -1)


def _share(x: np.ndarray, valid: np.ndarray) -> np.ndarray:
    return np.where(valid, np.minimum(np.maximum(x, 0.0), 1.0), 0.0)


def _faces(a: np.ndarray, b: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """The corners and edges of a against the inside of b: smallest squared distance and the point on a and on b.

    Infinite when no corner is above or below b and no edge goes through it."""
    height, normal, valid = _heights(a, b)
    u, v, r = b[:, 1] - b[:, 0], b[:, 2] - b[:, 0], a - b[:, :1]
    uu, uv, vv, ru, rv = _dot(u, u), _dot(u, v), _dot(v, v), _dot(r, u[:, None]), _dot(r, v[:, None])
    size = uu * vv - uv * uv
    valid &= size > 0
    size = np.where(valid, size, 1.0)
    # Place of every corner, seen along the normal: b0 + x u + y v. The point where an edge meets the plane lies between two.
    x, y = (vv * ru - uv * rv) / size, (uu * rv - uv * ru) / size
    meets = height * height[NEXT] < 0
    along = np.where(meets, height, 0.0) / np.where(meets, height - height[NEXT], 1.0)
    x = np.concatenate([x, x + along * (x[NEXT] - x)])
    y = np.concatenate([y, y + along * (y[NEXT] - y)])
    square = np.concatenate([height * height, np.where(meets, 0.0, np.inf)])
    square = np.where(valid & (x >= 0) & (y >= 0) & (x + y <= 1), square, np.inf)
    best, each = np.argmin(square, axis=0), np.arange(a.shape[2])
    onto = b[:, 0] + x[best, each] * u + y[best, each] * v
    lifted = np.where(best < 3, height[best % 3, each], 0.0)
    return square[best, each], onto + lifted * normal, onto
