"""How far the parts of two versions of a model are apart at the same time.

Findings are compared by ``glbaudit.report.compare_reports``. This module adds
what findings cannot tell: where two versions move differently at all.
"""
from __future__ import annotations

from typing import Any

import numpy as np

from ..engine import clip_length
from .model import ModelData

_PROBES = 24                 # vertices per mesh whose distance is measured
_SAME_TIME = 1e-6            # seconds


def compare_motion(after: ModelData, before: ModelData) -> dict[str, Any]:
    """Largest distance between matching points of every part, per clip that both files have.

    Points are compared at the frames both clips have. Nodes are matched by their
    path, otherwise by a name that is unique within the part. A node without a name
    is called by its number, which is another node if one of the files has more.
    """
    drawn = {model: [p for p in model.parts() if p["nodes"]] for model in (before, after)}
    called = lambda model: [p for p in drawn[model] if _alike(after, before) or any(model.scene.nodes[n].named for n in p["nodes"])]
    old_parts, new_parts = ({p["name"]: p for p in called(model)} for model in (before, after))
    shared = [name for name in new_parts if name in old_parts]
    out: dict[str, Any] = {
        "nameless": len(drawn[after]) - len(called(after)),
        "rows": [], "clips": [], "added": [n for n in new_parts if n not in old_parts],
        "removed": [n for n in old_parts if n not in new_parts],
        "added_clips": [c.name for c in after.clips if before.ctx.clip_index(c.name) is None],
        "removed_clips": [c.name for c in before.clips if after.ctx.clip_index(c.name) is None],
    }
    pairs = {name: _match(after, before, new_parts[name], old_parts[name]) for name in shared}
    for survey in after.clips:
        other = before.ctx.clip_index(survey.name)
        if other is None or survey.missing or before.clips[other].missing:
            continue
        new, old = after.track(survey.index), before.track(other)
        frames, partners = _common_frames(new, old)
        clip = {"name": survey.name, "duration": clip_length(new.clip), "duration_before": clip_length(old.clip),
                "frames": len(frames), "same": 0}
        out["clips"].append(clip)
        limit = 1e-5 * _size(after, survey.index)
        for name in shared if len(frames) else []:
            row = _difference(after, before, new, old, frames, partners, pairs[name])
            if row["difference"] is not None and row["difference"] <= limit and not row["notes"]:
                clip["same"] += 1
                continue
            out["rows"].append({"clip": survey.name, "part": name, **row})
        clip["same_below"] = limit
    return out


def _alike(after: ModelData, before: ModelData) -> bool:
    """Whether the number of a node means the same node in both files, as far as anybody can tell."""
    return len(after.scene.nodes) == len(before.scene.nodes)


def _size(model: ModelData, clip: int) -> float:
    bounds = model.clips[clip].bounds
    return float(np.linalg.norm(np.subtract(bounds[1], bounds[0]))) if bounds else 1.0


def _common_frames(new: Any, old: Any) -> tuple[np.ndarray, np.ndarray]:
    frames = new.grid.uniform
    times, others = new.grid.times[frames], old.grid.times
    nearest = np.array([int(np.abs(others - t).argmin()) for t in times], dtype=int)
    same = np.abs(others[nearest] - times) <= _SAME_TIME
    return frames[same], nearest[same]


def _match(after: ModelData, before: ModelData, new: dict[str, Any], old: dict[str, Any]) -> dict[str, Any]:
    paths = {before.scene.nodes[n].path: n for n in old["nodes"]}
    names: dict[str, list[int]] = {}
    for n in old["nodes"]:
        names.setdefault(before.scene.nodes[n].name, []).append(n)
    pairs, lonely = [], []
    for n in new["nodes"]:
        info = after.scene.nodes[n]
        partner = paths.get(info.path, names[info.name][0] if len(names.get(info.name, [])) == 1 else None)
        if partner is None or not info.named and not _alike(after, before):
            lonely.append(info.name)
        else:
            pairs.append((n, partner))
    return {"pairs": pairs, "unmatched": len(lonely) + len(set(old["nodes"]) - {b for _, b in pairs})}


def _difference(after: ModelData, before: ModelData, new: Any, old: Any, frames: np.ndarray, partners: np.ndarray,
                match: dict[str, Any]) -> dict[str, Any]:
    notes = [f"{match['unmatched']} nodes have no counterpart"] if match["unmatched"] else []
    largest = np.zeros(len(frames))
    for a, b in match["pairs"]:
        mesh_a, mesh_b = after.scene.geometry(a), before.scene.geometry(b)
        if mesh_a is not None and mesh_b is not None and len(mesh_a.positions) == len(mesh_b.positions) > 0:
            pick = np.unique(np.linspace(0, len(mesh_a.positions) - 1, _PROBES).astype(int))
            if len(mesh_a.morph_deltas):       # the vertex that moves most must be among the compared ones
                pick = np.union1d(pick, np.linalg.norm(mesh_a.morph_deltas, axis=2).argmax(axis=1))
            points_a, points_b = new.surface_points(a, pick, frames), old.surface_points(b, pick, partners)
        else:
            if (mesh_a is None) != (mesh_b is None) or mesh_a is not None:
                notes.append(f"the mesh of {after.scene.nodes[a].name} differs, only its origin is compared")
            origin = np.zeros((1, 3))
            points_a, points_b = new.world_points(a, origin, frames), old.world_points(b, origin, partners)
        largest = np.maximum(largest, np.linalg.norm(points_a - points_b, axis=2).max(axis=1))    # keeps NaN
    if np.isnan(largest).any():
        return {"difference": None, "time_s": None, "frame": None,
                "notes": [*notes, "not comparable: in one of the files the pose could not be evaluated"]}
    worst = int(largest.argmax())
    return {"difference": float(largest[worst]), "time_s": float(new.grid.times[frames[worst]]),
            "frame": int(np.floor(new.grid.times[frames[worst]] * new.grid.fps + 0.5)), "notes": notes}
