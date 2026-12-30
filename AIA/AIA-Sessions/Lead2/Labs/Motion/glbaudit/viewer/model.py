"""Turns one audited model into the data the page needs: parts, reduced meshes, poses and curves.

Poses are the audited ones
--------------------------
The page never evaluates an animation. It gets the world matrices the checks saw
(``ctx.track(clip).world``), so a picture and a measured value cannot disagree.
Most nodes are rigidly attached to another node, so only *movers* are stored for
every sample; all others get one constant matrix relative to the mover that
carries them, and only after it was verified that this reproduces their pose.
After packing, :meth:`ModelData.clip_block` reads the data back and measures the
largest position error, which the page states.
"""
from __future__ import annotations

import math
from dataclasses import dataclass, field
from typing import Any, Iterable

import numpy as np

from ..config import Landmark
from ..engine import AuditResult, Blocked
from ..interfaces import MeshGeometry, PoseTrack, ViewerOptions
from ..mathx import transform_points
from .pack import Block, read
from .wire import Wire, build_wire

PROBLEMS = ("FAIL", "UNSUPPORTED", "UNKNOWN", "WARN")
#: Beyond this size a position, or its product with a scale, does not fit into the 32 bits in which the page stores it.
LARGEST = 1e18


@dataclass(frozen=True)
class Plan:
    """What is left out to respect the size limit. Every deviation from the defaults is stated on the page."""

    rounded: bool = False         # positions as 16 bit steps instead of 32 bit numbers
    between: bool = True          # samples between two frames (keyframes) that no finding refers to
    evidence: bool = True         # evidence of passed checks
    share: float = 1.0            # of the allowed points and lines per mesh
    step: int = 1                 # every n-th frame
    clips: int | None = None      # poses of only this many clips


@dataclass
class ClipSurvey:
    """What is known about a clip before anything is packed."""

    index: int
    name: str
    missing: str = ""                                   # why there are no poses
    count: int = 0                                      # samples the audit used
    frames: np.ndarray = field(default_factory=lambda: np.zeros(0, dtype=int))
    moments: np.ndarray = field(default_factory=lambda: np.zeros(0, dtype=int))      # samples a result or event refers to
    trouble: np.ndarray = field(default_factory=lambda: np.zeros(0, dtype=int))      # those of problems alone
    movers: list[int] = field(default_factory=list)
    base: np.ndarray = field(default_factory=lambda: np.zeros(0, dtype=int))         # (N,) index into movers or -1
    offset: np.ndarray = field(default_factory=lambda: np.zeros((0, 4, 4)))          # (N,4,4) pose relative to the mover
    bounds: list[list[float]] | None = None
    problems: int = 0

    def samples(self, plan: Plan) -> np.ndarray:
        """The samples that are stored. First, last and all moments of problems are always among them.

        Passed checks and events refer to nearly every frame of a large model, so with their moments
        nothing could be thinned out. The page says so where it shows a neighbouring sample."""
        if plan.between and plan.step == 1:
            return np.arange(self.count)
        ends = np.array([0, self.count - 1] if self.count else [], dtype=int)
        return np.unique(np.concatenate([self.frames[:: plan.step], self.moments if plan.step == 1 else self.trouble, ends]))


@dataclass
class _Mesh:
    geometry: MeshGeometry
    corners: np.ndarray                                 # (8,3) of the box around all morph states
    keep: set[int] = field(default_factory=set)         # vertices the configuration refers to
    wire: Wire | None = None


class ModelData:
    """One model of the page: the audited one or its baseline."""

    def __init__(self, result: AuditResult, options: ViewerOptions) -> None:
        assert result.context is not None
        self.ctx, self.scene, self.options = result.context, result.context.scene, options
        self.records = result.report["records"]
        self.observations = result.report["observations"]
        roots = [n.index for n in self.scene.nodes if n.parent is None]
        self.order = [n for r in roots for n in self.scene.descendants(r) if self.scene.nodes[n].in_scene]
        self.meshes: dict[int, _Mesh] = {}
        self.instances: list[int] = []                  # nodes with a drawable mesh
        self.undrawable: list[dict[str, Any]] = []      # nodes whose mesh cannot be drawn, and why
        self._collect_meshes()
        self.tracked: list[Landmark] = []               # landmarks made of vertices; they need a path per clip
        self.gauges = self._gauges()
        self.clips = [self._survey(i) for i in range(len(self.scene.clips))]
        self.error = 0.0                                # largest distance between a stored and an audited position

    # ------------------------------------------------------------------ meshes
    def _collect_meshes(self) -> None:
        for node in self.order:
            info = self.scene.nodes[node]
            if info.mesh is None:
                continue
            geometry = self.scene.geometry(node)
            if geometry is None or not np.isfinite(geometry.positions).all(axis=1).any():
                reasons = [i.message for i in self.scene.geometry_issues(node)]
                self.undrawable.append({"node": node, "why": "; ".join(reasons[:3]) or "the mesh has no usable vertex"})
                continue
            self.instances.append(node)
            if geometry.mesh not in self.meshes:
                self.meshes[geometry.mesh] = _Mesh(geometry, _box_corners(geometry))
        for item in self.ctx.config.checks.surfaces:
            if item.probe and item.probe.vertices:
                try:
                    nodes = [s.node for s in self.ctx.surfaces(item).members]
                except Blocked:
                    continue
                for node in nodes:
                    self._keep(node, item.probe.vertices)

    def _keep(self, node: int, vertices: Iterable[int]) -> None:
        mesh = self.meshes.get(self.scene.nodes[node].mesh)
        if mesh is not None:
            mesh.keep.update(vertices)

    def mesh_table(self, plan: Plan, block: Block) -> list[dict[str, Any]]:
        table = []
        for key in self.meshes:
            mesh = self.meshes[key]
            wire = mesh.wire = build_wire(mesh.geometry, max(8, int(self.options.max_points_per_mesh * plan.share)),
                                          max(12, int(self.options.max_edges_per_mesh * plan.share)), sorted(mesh.keep))
            table.append({
                "name": mesh.geometry.name, "count": len(wire.vertices),
                "points": block.put(mesh.geometry.positions[wire.vertices], "f4"),
                "edges": block.put(wire.edges, "u4"), "outlines": wire.outlines, "dots": block.put(wire.dots, "u4"),
                "target_names": list(mesh.geometry.target_names),
                "deltas": block.put(mesh.geometry.morph_deltas[:, wire.vertices], "f4"),
                "all_points": wire.total_vertices, "all_edges": wire.total_edges, "reduced": wire.reduced,
            })
        return table

    # ------------------------------------------------------------------- parts
    def parts(self) -> list[dict[str, Any]]:
        """Everything that can be selected: components, surfaces, and whatever belongs to neither."""
        nodes, out = self.scene.nodes, []
        for spec in self.ctx.config.components:
            found, left = self.ctx.components.get(spec.name), self.ctx.remains.get(spec.name, ())             # what is there of a damaged one
            out.append({"name": spec.name, "role": spec.role, "group": "", "targets": None, "why": self.ctx.unresolved.get(spec.name, ""),
                        "kind": "component" if found or left else "absent" if spec.name in self.ctx.absent else "missing",
                        "nodes": list(found.nodes if found else left), "own": list(found.own if found else left[:1])})
        by_name = {p["name"]: p for p in out}
        covered = {n for p in out for n in p["nodes"]}
        for item in self.ctx.config.checks.surfaces:
            try:
                members = self.ctx.surfaces(item).members
            except Blocked:
                continue                            # the inventory or the surface check reports why
            for surface in members:
                covered.add(surface.node)
                twin = by_name.get(surface.name)
                if twin and surface.node in twin["nodes"]:
                    twin["group"] = twin["group"] or item.name       # the same thing is configured as component and surface
                    continue
                part = {"name": surface.name, "role": item.name, "kind": "surface", "group": item.name,
                        "nodes": [surface.node], "own": [surface.node],
                        "targets": list(surface.targets) if surface.targets is not None else None, "why": ""}
                by_name.setdefault(surface.name, part)
                out.append(part)
        animated = {n for clip in self.scene.clips for n in clip.animated_nodes()}
        others: dict[str, list[int]] = {}
        for node in self.order:
            if node not in covered and (node in animated or nodes[node].mesh is not None):
                others.setdefault(self.ctx.component_of(node), []).append(node)
        out += [{"name": name, "role": "", "kind": "other", "group": "", "nodes": members, "own": members[:1],
                 "targets": None, "why": ""} for name, members in others.items()]
        for part in out:                                # who holds the joints of a skinned mesh moves it
            joints = {j for n in part["nodes"] if nodes[n].skin is not None for j in self.scene.joints.get(nodes[n].skin, ())}
            part["moved_by"] = sorted({self.ctx.component_of(j) for j in joints} - {part["name"]})
        return out

    # ------------------------------------------------------------------ gauges
    def _gauges(self) -> list[dict[str, Any]]:
        """The points and lines the contact and foot checks measure between, so that the page can show them."""
        out: list[dict[str, Any]] = []

        def add(check: str, item: str, component: str, related: list[str], points: list[tuple[str, Any, Any]],
                lines: list[list[int]], drop: list[int] | None = None) -> None:
            """``points`` are (label, node selector, local point) or (label, None, landmark). ``drop`` = [point, start,
            end] asks for the shortest line from a point to a segment."""
            try:
                placed = [self._point(*p) for p in points]
            except Blocked:
                return                              # the check itself reports that its input is not available
            out.append({"check": check, "item": item, "component": component, "related": related, "points": placed,
                        "lines": lines, "drop": drop})

        for c in self.ctx.config.checks.contacts:
            other = [c.other] if c.other else []
            if c.type == "joint":
                add("contacts", c.name, c.component, other, [("a", None, c.a), ("b", None, c.b)], [[0, 1]])
            elif c.type == "grip":
                add("contacts", c.name, c.component, other,
                    [("hand", None, c.hand), ("shaft start", c.shaft.node, c.shaft.start),
                     ("shaft end", c.shaft.node, c.shaft.end)], [[1, 2]], [0, 1, 2])
            elif c.type == "slider":
                add("contacts", c.name, c.component, other,
                    [("rod", c.rod.node, c.rod.start), ("rod tip", c.rod.node, c.rod.end),
                     ("socket bottom", c.socket.node, c.socket.start), ("socket mouth", c.socket.node, c.socket.end)],
                    [[0, 1], [2, 3]], [1, 2, 3])
            else:
                add("contacts", c.name, c.component, other,
                    [("carrier", c.carrier, (0.0, 0.0, 0.0)), ("part", c.part, (0.0, 0.0, 0.0))], [[0, 1]])
        for gait in self.ctx.config.checks.locomotion:
            for foot in gait.feet:
                add("locomotion", gait.name, foot.component, [],
                    [("heel", None, foot.heel), ("toe", None, foot.toe),
                     *((f"contact {i}", None, mark) for i, mark in enumerate(foot.extra, 1))], [])
        return out

    def _point(self, label: str, selector: Any, place: Any) -> dict[str, Any]:
        if isinstance(place, Landmark):
            selector = place.node
            vertices = [place.vertex] if place.vertex is not None else place.vertices
            if vertices is not None:
                self._keep(self.ctx.select_one(selector), vertices)
                self.tracked.append(place)
                return {"label": label, "tracked": len(self.tracked) - 1}
            place = place.point or (0.0, 0.0, 0.0)
        return {"label": label, "node": self.ctx.select_one(selector), "at": list(place)}

    # ------------------------------------------------------------------- clips
    def track(self, index: int) -> PoseTrack:
        clip = self.scene.clips[index]
        if self.ctx.clip_index(clip.name) == index:
            return self.ctx.track(clip.name)
        # Two animations share a name. The audit refuses to guess which one is meant; the viewer shows both.
        sampling = self.ctx.config.sampling
        return self.scene.evaluate(index, self.scene.time_grid(index, sampling.fps, sampling.include_keyframes,
                                                               sampling.subframes))

    def _survey(self, index: int) -> ClipSurvey:
        name = self.scene.clips[index].name
        out = ClipSurvey(index, name)
        own = [r for r in self.records if r["clip"] == name]
        out.problems = sum(r["verdict"] in PROBLEMS for r in own)
        try:
            track = self.track(index)
        except Exception as exc:  # noqa: BLE001 - one bad clip must not cost the user the whole page
            out.missing = f"{type(exc).__name__}: {exc}"
            return out
        far = float(max(np.fmax.reduce(track.world, axis=None, initial=0.0), -np.fmin.reduce(track.world, axis=None, initial=0.0)))
        if far > LARGEST:                              # the page stores 32-bit numbers and multiplies them
            out.missing = f"the positions are too large to be drawn, up to {far:.3g} {self.ctx.config.model.length_unit}"
            return out
        times = track.grid.times
        out.count, out.frames = len(times), track.grid.uniform
        nearest = lambda moments: np.unique([int(np.abs(times - t).argmin()) for t in moments if t is not None]).astype(int)
        moments = lambda records: [t for r in records for t in (r["time_s"], *(r["interval_s"] or ()))]
        out.trouble = nearest(moments(r for r in own if r["verdict"] in PROBLEMS))
        out.moments = nearest(moments(own) + [o["time_s"] for o in self.observations if o["clip"] == name])
        self._split(track, out)
        out.bounds = self._bounds(track)
        return out

    def _split(self, track: PoseTrack, out: ClipSurvey) -> None:
        """Find the movers and the constant pose of every other node relative to its mover."""
        count = len(self.scene.nodes)
        out.base, out.offset = np.full(count, -1), np.full((count, 4, 4), np.nan)
        size = float(np.nanmax(np.abs(track.world[:, self.order, :3, 3]), initial=1.0)) if self.order else 1.0
        limit = 1e-9 * max(1.0, size)
        for node in self.order:
            parent = self.scene.nodes[node].parent
            first = track.local[0, node]
            base, offset = (out.base[parent], out.offset[parent] @ first) if parent is not None else (-1, first)
            world = track.world[:, node, :3]
            carried = (track.world[:, out.movers[base]] @ offset)[:, :3] if base >= 0 else offset[None, :3]
            if ((np.abs(carried - world) <= limit) | (np.isnan(carried) & np.isnan(world))).all():
                out.base[node], out.offset[node] = base, offset
            else:
                out.base[node], out.offset[node] = len(out.movers), np.eye(4)
                out.movers.append(node)

    def _bounds(self, track: PoseTrack) -> list[list[float]] | None:
        """Box around everything that is drawn in any sample of the clip."""
        clouds = []
        for node in self.instances:
            mesh = self.meshes[self.scene.nodes[node].mesh]
            if self._skinned(node):
                count = len(mesh.geometry.positions)
                clouds.append(track.surface_points(node, np.arange(0, count, max(1, count // 60)),
                                                   np.arange(0, len(track.grid), max(1, len(track.grid) // 40))))
            else:
                clouds.append(track.world_points(node, mesh.corners))
        if not clouds:
            clouds = [track.world[:, self.order, :3, 3]]
        low, high = np.full(3, np.inf), np.full(3, -np.inf)
        for cloud in clouds:
            points = cloud.reshape(-1, 3)
            points = points[np.isfinite(points).all(axis=1)]
            if len(points):
                low, high = np.minimum(low, points.min(axis=0)), np.maximum(high, points.max(axis=0))
        return [low.tolist(), high.tolist()] if np.isfinite(low).all() else None

    def _skinned(self, node: int) -> bool:
        return self.scene.nodes[node].skin is not None and self.meshes[self.scene.nodes[node].mesh].geometry.joints is not None

    # ------------------------------------------------------------------- sizes
    def clip_bytes(self, survey: ClipSurvey, plan: Plan) -> int:
        """Upper estimate of the packed poses of a clip."""
        if survey.missing:
            return 0
        samples = len(survey.samples(plan))
        points = int(self.options.max_points_per_mesh * plan.share) + 40
        skinned = sum(min(points, len(self.meshes[self.scene.nodes[n].mesh].geometry.positions))
                      for n in self.instances if self._skinned(n))
        weights = sum(len(self.meshes[self.scene.nodes[n].mesh].geometry.morph_deltas) for n in self.instances)
        numbers = samples * (12 * len(survey.movers) + 3 * skinned) * (2 if plan.rounded else 4)
        return numbers + samples * (4 * weights + 9 + 12 * len(self.tracked)) + 52 * len(self.scene.nodes) \
            + (200 * len(survey.movers) if plan.rounded else 0)

    # ----------------------------------------------------------------- packing
    def clip_block(self, survey: ClipSurvey, plan: Plan, poses: bool) -> tuple[dict[str, Any], Block]:
        """The description of a clip and its arrays: poses (unless left out) and the curves of the checks."""
        clip = self.scene.clips[survey.index]
        spec = self.ctx.config.clip(clip.name)
        block = Block()
        info: dict[str, Any] = {
            "name": clip.name, "duration": clip.duration, "configured": spec is not None, "loop": bool(spec and spec.loop),
            "mode": spec.locomotion.mode if spec and spec.locomotion else "", "missing": survey.missing, "samples": 0,
            "audited_samples": survey.count, "bounds": survey.bounds, "poison": [], "series": self._series(clip.name, block),
        }
        if survey.missing:
            return info, block
        if not poses:
            info["missing"] = "left out to keep the page within its size limit"
            return info, block
        track = self.track(survey.index)
        samples = survey.samples(plan)
        matrices = track.world[np.ix_(samples, survey.movers)][:, :, :3].reshape(len(samples), -1)
        info.update(
            samples=len(samples), times=block.put(track.grid.times[samples], "f8"),
            on_frame=block.put(track.grid.is_uniform[samples], "u1"), movers=survey.movers,
            matrices=block.put_positions(matrices, plan.rounded), base=block.put(survey.base, "i4"),
            offset=block.put(survey.offset[:, :3], "f4"), tracked=self._tracked(track, samples, block),
            weights=[{"node": n, "targets": w.shape[1], "values": block.put(w[samples], "f4")}
                     for n, w in sorted(track.weights.items()) if self.scene.nodes[n].in_scene],
            poison=[{"node": n, "why": "; ".join(i.message for i in issues[:3])}
                    for n, issues in sorted(track.poison.items()) if self.scene.nodes[n].in_scene], skins=[])
        skinned = {n: track.surface_points(n, self.meshes[self.scene.nodes[n].mesh].wire.vertices, samples)
                   for n in self.instances if self._skinned(n)}
        for node, points in skinned.items():
            ref = block.put_positions(points.reshape(len(samples), -1), plan.rounded)
            info["skins"].append({"node": node, "points": ref})
        data = block.tobytes()
        for skin in info["skins"]:
            points = skinned[skin["node"]]
            self._measure(points, read(data, skin["points"]).reshape(points.shape))
        self._verify(track, samples, info, data)
        return info, block

    def _tracked(self, track: PoseTrack, samples: np.ndarray, block: Block) -> dict[str, Any] | None:
        """Paths of the landmarks that are mesh vertices, evaluated by the same function the checks use."""
        if not self.tracked:
            return None
        paths = np.full((len(samples), len(self.tracked), 3), np.nan)
        for i, mark in enumerate(self.tracked):
            try:
                paths[:, i] = self.ctx.landmark(track, mark)[samples]
            except Blocked:
                pass                                # stays NaN: shown as not evaluated
        return block.put(paths, "f4")

    def _verify(self, track: PoseTrack, samples: np.ndarray, info: dict[str, Any], data: bytes) -> None:
        """Rebuild the poses from the packed bytes and note the largest position error."""
        shape = (len(samples), len(info["movers"]), 3, 4)
        matrices = np.zeros(shape[:2] + (4, 4))
        matrices[:, :, :3] = read(data, info["matrices"]).reshape(shape)
        base, offset = read(data, info["base"]), read(data, info["offset"]).reshape(-1, 3, 4)
        for node in self.order:
            full = np.vstack([offset[node], [0.0, 0.0, 0.0, 1.0]])
            pose = matrices[:, base[node]] @ full if base[node] >= 0 else np.broadcast_to(full, (len(samples), 4, 4))
            mesh = self.meshes.get(self.scene.nodes[node].mesh) if self.scene.nodes[node].mesh is not None else None
            points = mesh.corners if mesh else np.zeros((1, 3))
            self._measure(transform_points(track.world[samples, node], points), transform_points(pose, points))

    def _measure(self, audited: np.ndarray, stored: np.ndarray) -> None:
        lost = np.isnan(audited).any(axis=-1) != np.isnan(stored).any(axis=-1)
        if lost.any():
            raise RuntimeError("the packed poses do not mark the same samples as not evaluated")
        distance = np.linalg.norm(audited - stored, axis=-1)
        self.error = max(self.error, float(np.nanmax(distance, initial=0.0)))

    # ------------------------------------------------------------------ curves
    def _series(self, clip: str, block: Block) -> list[dict[str, Any]]:
        """The curves the checks recorded. They are evidence and are never thinned out."""
        out, shared = [], {}
        for s in self.ctx.recorder.series:
            if s.clip == clip:
                times = np.asarray(s.times, dtype=float)
                key = times.tobytes()
                if key not in shared:
                    shared[key] = block.put(times, "f8")
                out.append({"check": s.family, "item": s.item, "component": s.component, "name": s.name, "units": s.units,
                            "low": _finite(s.limit_low), "high": _finite(s.limit_high), "times": shared[key],
                            "values": block.put(s.values, "f4")})
        return out

    # ----------------------------------------------------------------- summary
    def describe(self) -> dict[str, Any]:
        """The parts of the model that do not depend on a clip."""
        nodes = self.scene.nodes
        root = None
        if self.ctx.config.model.root is not None:
            try:
                root = self.ctx.select_one(self.ctx.config.model.root)
            except Blocked:
                pass                                # reported by the root checks
        return {
            "nodes": [n.name for n in nodes], "paths": [n.path for n in nodes],
            "parents": [-1 if n.parent is None else n.parent for n in nodes],
            "outside": [n.index for n in nodes if not n.in_scene], "root": root, "parts": self.parts(),
            "instances": [{"node": n, "mesh": list(self.meshes).index(self.scene.nodes[n].mesh)} for n in self.instances],
            "undrawable": self.undrawable, "gauges": self.gauges,
        }


def _box_corners(geometry: MeshGeometry) -> np.ndarray:
    """Corners of the box around the base shape and every morph target at full weight."""
    low, high = np.nanmin(geometry.positions, axis=0), np.nanmax(geometry.positions, axis=0)
    for delta in geometry.morph_deltas:
        shape = geometry.positions + delta
        low, high = np.fmin(low, np.nanmin(shape, axis=0)), np.fmax(high, np.nanmax(shape, axis=0))
    return np.array([[(low, high)[corner >> axis & 1][axis] for axis in range(3)] for corner in range(8)])


def _finite(value: float | None) -> float | None:
    return float(value) if value is not None and math.isfinite(value) else None
