"""Small vectorised helpers for rotations and transforms.

Quaternions are (x, y, z, w). Matrices act on column vectors. All functions
broadcast over leading axes.
"""
from __future__ import annotations

import numpy as np


def quat_normalize(q: np.ndarray) -> np.ndarray:
    """Unit quaternions. A zero or non-finite quaternion becomes NaN, not identity."""
    q = np.asarray(q, dtype=float)
    norm = np.linalg.norm(q, axis=-1, keepdims=True)
    with np.errstate(invalid="ignore", divide="ignore"):
        return np.where((norm > 1e-12) & np.isfinite(norm), q / norm, np.nan)


def quat_conjugate(q: np.ndarray) -> np.ndarray:
    return np.asarray(q, dtype=float) * np.array([-1.0, -1.0, -1.0, 1.0])


def quat_multiply(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    """Hamilton product: rotate by ``b`` first, then by ``a``."""
    ax, ay, az, aw = np.moveaxis(np.asarray(a, dtype=float), -1, 0)
    bx, by, bz, bw = np.moveaxis(np.asarray(b, dtype=float), -1, 0)
    return np.stack([
        aw * bx + ax * bw + ay * bz - az * by,
        aw * by - ax * bz + ay * bw + az * bx,
        aw * bz + ax * by - ay * bx + az * bw,
        aw * bw - ax * bx - ay * by - az * bz,
    ], axis=-1)


def quat_slerp(a: np.ndarray, b: np.ndarray, u: np.ndarray) -> np.ndarray:
    """Rotate at constant speed from unit quaternion ``a`` (u = 0) to ``b`` (u = 1), the shorter way round.

    ``b`` and ``-b`` are the same rotation, so the one closer to ``a`` is used. The
    angle comes from atan2 because arccos(dot) is noise for nearly equal keys. Where
    the two keys coincide, slerp turns into plain linear interpolation.
    """
    a, b, u = np.asarray(a, dtype=float), np.asarray(b, dtype=float), np.asarray(u, dtype=float)[..., None]
    b = np.where(np.sum(a * b, axis=-1, keepdims=True) < 0, -b, b)
    angle = 2.0 * np.arctan2(np.linalg.norm(a - b, axis=-1, keepdims=True),
                             np.linalg.norm(a + b, axis=-1, keepdims=True))
    sine = np.sin(angle)
    divisor = np.where(sine > 1e-9, sine, 1.0)
    weight_a = np.where(sine > 1e-9, np.sin((1.0 - u) * angle) / divisor, 1.0 - u)
    weight_b = np.where(sine > 1e-9, np.sin(u * angle) / divisor, u)
    return quat_normalize(weight_a * a + weight_b * b)


def quat_angle_deg(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    """Angle of the rotation from ``a`` to ``b`` in degrees, 0 .. 180.

    ``q`` and ``-q`` are the same rotation, so the sign must not matter. atan2
    is used because acos loses all precision near zero angles.
    """
    d = quat_multiply(quat_conjugate(a), b)
    return np.degrees(2.0 * np.arctan2(np.linalg.norm(d[..., :3], axis=-1), np.abs(d[..., 3])))


def quat_to_matrix(q: np.ndarray) -> np.ndarray:
    x, y, z, w = np.moveaxis(np.asarray(q, dtype=float), -1, 0)
    row0 = np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], axis=-1)
    row1 = np.stack([2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], axis=-1)
    row2 = np.stack([2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], axis=-1)
    return np.stack([row0, row1, row2], axis=-2)


def matrix_to_quat(m: np.ndarray) -> np.ndarray:
    """Quaternion of proper rotation matrices (..., 3, 3). Picks the best-conditioned of four formulas."""
    m = np.asarray(m, dtype=float)
    t = np.trace(m, axis1=-2, axis2=-1)
    m00, m11, m22 = m[..., 0, 0], m[..., 1, 1], m[..., 2, 2]
    # Rows of the symmetric matrix 4 * q q^T; the row with the largest diagonal is the stable one.
    yz, zx, xy = m[..., 2, 1] - m[..., 1, 2], m[..., 0, 2] - m[..., 2, 0], m[..., 1, 0] - m[..., 0, 1]
    sxy, sxz, syz = m[..., 0, 1] + m[..., 1, 0], m[..., 0, 2] + m[..., 2, 0], m[..., 1, 2] + m[..., 2, 1]
    rows = np.stack([
        np.stack([1 + m00 - m11 - m22, sxy, sxz, yz], axis=-1),
        np.stack([sxy, 1 - m00 + m11 - m22, syz, zx], axis=-1),
        np.stack([sxz, syz, 1 - m00 - m11 + m22, xy], axis=-1),
        np.stack([yz, zx, xy, 1 + t], axis=-1),
    ], axis=-2)
    diagonal = np.stack([rows[..., i, i] for i in range(4)], axis=-1)
    best = np.argmax(np.nan_to_num(diagonal, nan=-np.inf), axis=-1)
    picked = np.take_along_axis(rows, best[..., None, None], axis=-2)[..., 0, :]
    return quat_normalize(picked)


def quat_rotvec(q: np.ndarray) -> np.ndarray:
    """Rotation vector (axis * angle in radians, angle 0 .. pi). Sign-invariant."""
    q = np.asarray(q, dtype=float)
    q = np.where(q[..., 3:4] < 0, -q, q)
    s = np.linalg.norm(q[..., :3], axis=-1, keepdims=True)
    angle = 2.0 * np.arctan2(s, q[..., 3:4])
    with np.errstate(invalid="ignore", divide="ignore"):
        factor = np.where(s > 1e-12, angle / s, 2.0)
    return q[..., :3] * factor


def compose_trs(t: np.ndarray, r: np.ndarray, s: np.ndarray) -> np.ndarray:
    """T * R * S as (..., 4, 4)."""
    t, r, s = np.asarray(t, dtype=float), np.asarray(r, dtype=float), np.asarray(s, dtype=float)
    shape = np.broadcast_shapes(t.shape[:-1], r.shape[:-1], s.shape[:-1])
    out = np.zeros(shape + (4, 4))
    out[..., :3, :3] = quat_to_matrix(r) * s[..., None, :]
    out[..., :3, 3] = t
    out[..., 3, 3] = 1.0
    return out


def decompose_matrix(m: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Translation, rotation quaternion and scale of one affine (4, 4) matrix.

    A mirrored matrix gets a negative x scale. A sheared matrix has no exact answer
    and a zero scale leaves the rotation partly open; both get the proper rotation
    closest to the matrix axes, never NaN. T * R * S then only approximates ``m``.
    """
    linear = np.asarray(m, dtype=float)[:3, :3]
    scale = np.linalg.norm(linear, axis=0)
    axes = linear / np.where(scale > 0, scale, 1.0)
    if np.linalg.det(axes) < 0:
        scale[0], axes[:, 0] = -scale[0], -axes[:, 0]
    left, _, right = np.linalg.svd(axes)
    if np.linalg.det(left @ right) < 0:                # only possible when an axis is missing
        left[:, 2] = -left[:, 2]
    return np.array(m, dtype=float)[:3, 3], matrix_to_quat(left @ right), scale


def transform_points(m: np.ndarray, p: np.ndarray) -> np.ndarray:
    """Apply (..., 4, 4) to points (..., P, 3)."""
    m = np.asarray(m, dtype=float)
    return np.matmul(np.asarray(p, dtype=float), np.swapaxes(m[..., :3, :3], -1, -2)) + m[..., None, :3, 3]


def angle_between_deg(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    """Angle between vectors in degrees, 0 .. 180, accurate at both ends."""
    a, b = np.asarray(a, dtype=float), np.asarray(b, dtype=float)
    a = a / np.linalg.norm(a, axis=-1, keepdims=True)
    b = b / np.linalg.norm(b, axis=-1, keepdims=True)
    return np.degrees(2.0 * np.arctan2(np.linalg.norm(a - b, axis=-1), np.linalg.norm(a + b, axis=-1)))
