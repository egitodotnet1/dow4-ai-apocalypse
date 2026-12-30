"""Compact storage of arrays inside a page.

All arrays of one clip share one little-endian byte block. A small reference
``{"t": type, "at": byte offset, "n": number of values}`` in the JSON part says
where an array lies. ``core.js`` has the matching reader.
"""
from __future__ import annotations

from typing import Any, Mapping

import numpy as np

_LEVELS = 65534              # 16 bit steps between the smallest and the largest value of a column
_NOT_A_NUMBER = -32768       # the one 16 bit value that is not a step


class Block:
    """Collects arrays. Every array starts at a multiple of eight bytes, as typed arrays in a browser need."""

    def __init__(self) -> None:
        self._parts: list[bytes] = []
        self.size = 0

    def put(self, values: Any, kind: str) -> dict[str, Any]:
        """Store an array as f8, f4, i4, i2, u4, u2 or u1."""
        raw = np.asarray(values).astype("<" + kind).tobytes()
        ref = {"t": kind, "at": self.size, "n": int(np.size(values))}
        raw += bytes(-len(raw) % 8)
        self._parts.append(raw)
        self.size += len(raw)
        return ref

    def put_positions(self, values: np.ndarray, rounded: bool) -> dict[str, Any]:
        """Store samples x columns as 32 bit floats, or with half the space as 16 bit steps between the
        extremes of each column. What is not a finite number is stored as NaN in both cases."""
        known = np.isfinite(values)
        if not rounded:
            return self.put(np.where(known, values, np.nan), "f4")
        any_known = known.any(axis=0)
        low = np.where(any_known, np.where(known, values, np.inf).min(axis=0), 0.0)
        high = np.where(any_known, np.where(known, values, -np.inf).max(axis=0), 0.0)
        step = (high - low) / _LEVELS
        with np.errstate(invalid="ignore", divide="ignore"):
            steps = np.where(step > 0, np.round((values - low) / step), 0.0) - 32767
        ref = self.put(np.where(known, steps, _NOT_A_NUMBER), "i2")
        return {**ref, "t": "q2", "low": self.put(low, "f8"), "step": self.put(step, "f8")}

    def tobytes(self) -> bytes:
        return b"".join(self._parts)


def read(block: bytes, ref: Mapping[str, Any]) -> np.ndarray:
    """The array behind a reference, as the page will see it. Used to measure what storing it has changed."""
    rounded = ref["t"] == "q2"
    raw = np.frombuffer(block, dtype="<i2" if rounded else "<" + ref["t"], count=ref["n"], offset=ref["at"])
    if not rounded:
        return raw
    low, step = read(block, ref["low"]), read(block, ref["step"])
    table = raw.reshape(-1, len(low)).astype(float)
    return np.where(table == _NOT_A_NUMBER, np.nan, low + (table + 32767) * step).astype("<f4").reshape(-1)
