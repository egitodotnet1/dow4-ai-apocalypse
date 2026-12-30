"""Poses a GLB: node transforms, morph targets and skinning at any time of any clip.

``load_scene`` reads and checks the file once. Animation data stays in memory,
geometry too as long as it is small; otherwise it is read again when needed.
``Scene.evaluate`` computes the pose of all nodes for all samples of a clip at
once; vertices are only computed when somebody asks for them.

Everything is float64. Arrays handed out are read-only, because every check gets
the same ones and a check that changed them would falsify all later results.
"""
from __future__ import annotations

from collections import OrderedDict
from dataclasses import replace
from pathlib import Path
from typing import Any, Mapping, Sequence

import numpy as np

from .accessors import AccessorReader, DataError, IssueLog
from .animation import VISIBLE, AnimationReader, Clip, Location, locate, make_grid
from .document import (INSTANCING, Skin, check_asset, check_extensions, count_targets, label, mesh_users, read_mesh,
                       read_nodes, read_skin, rest_weights, skin_joints)
from .glb import GlbFile
from .interfaces import Issue, MeshGeometry, PoseTrack, SceneModel, TimeGrid, TooLarge
from .mathx import compose_trs, quat_to_matrix, transform_points

GEOMETRY_CACHE_BYTES = 300 * 2**20
#: samples x nodes of one clip; each takes 336 bytes, so this is 1.3 GB
MAX_POSES = 4_000_000
#: What is stored for each of them: translation, rotation, scale, local and world matrix.
NUMBERS_PER_POSE = 42

TRANSFORMS = ("translation", "rotation", "scale")


def load_scene(path: str | Path) -> "Scene":
    """Read a GLB. Raises GlbError if the container is damaged; every other defect ends up in ``scene.issues``."""
    return Scene(path)


class Scene(SceneModel):
    """A parsed GLB. The file itself is only open while this object reads from it."""

    def __init__(self, path: str | Path):
        file = GlbFile(path)
        self.source = file.path.name
        self._gltf, self._log = file.json, IssueLog()
        self._reader = AccessorReader(file, self._log)
        check_asset(self._gltf, self._log)
        check_extensions(self._gltf, self._log)
        self._tree = read_nodes(self._gltf, self._log)
        self.nodes = self._tree.nodes
        self.joints = {i: skin_joints(skin, len(self.nodes)) for i, skin in enumerate(self._gltf.get("skins", []))}
        self._users = mesh_users(self.nodes)
        self._rest = {"translation": np.array([n.rest_translation for n in self.nodes]).reshape(-1, 3),
                      "rotation": np.array([n.rest_rotation for n in self.nodes]).reshape(-1, 4),
                      "scale": np.array([n.rest_scale for n in self.nodes]).reshape(-1, 3),
                      "local": np.array([n.rest_local for n in self.nodes]).reshape(-1, 4, 4)}

        self._meshes: OrderedDict[int, MeshGeometry] = OrderedDict()
        self._problems: dict[int, list[Issue]] = {n: list(i) for n, i in self._tree.dangling.items()}
        self._skins: dict[int, Skin | Issue] = {}
        self._pulled_by: dict[int, tuple[int, ...]] = {}         # skinned node -> joints that move its vertices
        self._rest_weights: dict[int, tuple[np.ndarray, Issue | None]] = {}
        self._size = {"vertices": 0, "triangles": 0, "morph_targets": 0, "unreadable_meshes": 0}
        with self._reader.open():
            targets = self._load_weights()
            self._load_meshes()
            animations = AnimationReader(self._gltf, self.nodes, targets, self._reader, self._log)
            self._clips = tuple(animations.read(i) for i in range(len(self._gltf.get("animations", []))))
        self._veiled = self._find_veiled()             # node -> why nobody knows when it can be seen
        self.clips = tuple(c.info for c in self._clips)
        self.stats = self._describe()

    @property
    def issues(self) -> Sequence[Issue]:
        return self._log.all()

    def _describe(self) -> Mapping[str, object]:
        gltf, asset = self._gltf, self._gltf.get("asset")
        generator = asset.get("generator") if isinstance(asset, dict) else None
        return {
            "nodes": len(self.nodes), "nodes_outside_scene": sum(not n.in_scene for n in self.nodes),
            "animated_nodes": len({n for clip in self.clips for n in clip.animated_nodes()}),
            "scenes": len(gltf.get("scenes", [])), "evaluated_scene": self._tree.scene,
            "meshes": len(gltf.get("meshes", [])), **self._size,
            "skins": len(self.joints), "joints": len({j for joints in self.joints.values() for j in joints}),
            "clips": len(self.clips),
            "extensions_used": sorted({*gltf.get("extensionsUsed", []), *gltf.get("extensionsRequired", [])}),
            "generator": generator if isinstance(generator, str) else "",
        }

    def _find_veiled(self) -> dict[int, Issue]:
        """Nodes that a channel shows and hides, in whichever clip, and all that hangs below them. A program may play that clip before any
        other one, so nobody knows in any clip whether they are there."""
        switches: dict[int, Issue] = {}
        for clip in self._clips:
            for places, issue in clip.defects:
                if len(places) == 1 and places[0][1] == VISIBLE:
                    switches.setdefault(places[0][0], issue)
        return {n: issue for n, issue in self._tree.handed_down(switches).items() if self.nodes[n].in_scene}

    # -- loading ---------------------------------------------------------------
    def _load_weights(self) -> list[int | None]:
        """Rest weights of every node with morph targets. Returns the number of targets per node."""
        targets: list[int | None] = [0] * len(self.nodes)
        for mesh, users in self._users.items():
            data = self._gltf["meshes"][mesh]
            count = count_targets(data)
            for node in users:
                targets[node] = count
            if count is None:                          # reported with the geometry
                continue
            common = rest_weights(data, count, label("mesh", mesh, data), f"/meshes/{mesh}", self._log,
                                  path="weights", **self._only_user(mesh))
            for node in users:
                own = rest_weights(self._gltf["nodes"][node], count, label("node", node, self._gltf["nodes"][node]),
                                   f"/nodes/{node}", self._log, mesh=mesh, node=node, path="weights")
                if count:
                    self._rest_weights[node] = own or common or (np.zeros(count), None)
        return targets

    def _load_meshes(self) -> None:
        """Decode every mesh that is used, so that all defects are known before the first check runs."""
        for mesh, users in self._users.items():
            geometry = None
            try:
                geometry = self._decode(mesh)
            except (DataError, MemoryError) as exc:
                if isinstance(exc, MemoryError):
                    exc = DataError("mesh.too_large", "there is not enough memory for its geometry", f"/meshes/{mesh}")
                issue = self._log.report(exc, f"{label('mesh', mesh, self._gltf['meshes'][mesh])}: ",
                                         **self._only_user(mesh))
                self._size["unreadable_meshes"] += 1
                for node in users:
                    self._problems.setdefault(node, []).append(issue)
            else:
                self._size["vertices"] += len(geometry.positions)
                self._size["triangles"] += len(geometry.triangles)
                self._size["morph_targets"] += len(geometry.morph_deltas)
                self._remember(geometry)
            for node in users:
                self._check_instancing(node)
                if self.nodes[node].skin is not None:
                    self._bind(node, geometry)

    def _check_instancing(self, node: int) -> None:
        extensions = self._gltf["nodes"][node].get("extensions")
        if isinstance(extensions, dict) and INSTANCING in extensions:
            self._problems.setdefault(node, []).append(self._log.add(
                "extension.instancing", f"{label('node', node, self._gltf['nodes'][node])} draws its mesh several "
                                        f"times through {INSTANCING}; where the copies are is not evaluated",
                f"/nodes/{node}/extensions/{INSTANCING}", node=node, mesh=self.nodes[node].mesh))

    def _bind(self, node: int, geometry: MeshGeometry | None) -> None:
        """Find the joints that move the vertices of a skinned node."""
        info = self.nodes[node]
        assert info.skin is not None
        if info.skin not in self._skins:
            users = [n.index for n in self.nodes if n.skin == info.skin and n.mesh is not None]
            try:
                self._skins[info.skin] = read_skin(self._gltf, info.skin, self._reader)
            except DataError as exc:
                self._skins[info.skin] = self._log.report(
                    exc, f"{label('skin', info.skin, self._gltf['skins'][info.skin])}: ",
                    node=node if len(users) == 1 else None)
        skin = self._skins[info.skin]
        if isinstance(skin, Issue):
            self._problems.setdefault(node, []).append(skin)
            self._pulled_by[node] = self.joints[info.skin]
        elif geometry is None:                         # unknown weights: any joint may matter
            self._pulled_by[node] = skin.joints
        else:
            used = np.unique(geometry.joints[geometry.weights != 0])
            if len(used) and used[-1] >= len(skin.joints):
                data = self._gltf["nodes"][node]
                self._problems.setdefault(node, []).append(self._log.add(
                    "skin.influence_out_of_range", f"{label('node', node, data)}: its mesh refers to joint {used[-1]}, "
                                                   f"skin {info.skin} has {len(skin.joints)} joints",
                    f"/meshes/{info.mesh}/primitives", node=node, mesh=info.mesh))
            self._pulled_by[node] = tuple(skin.joints[j] for j in used if j < len(skin.joints))

    # -- geometry --------------------------------------------------------------
    def _only_user(self, mesh: int) -> dict[str, int | None]:
        """Issue fields for a defect of a mesh. The node is only named if there is no other that shows the mesh."""
        users = self._users[mesh]
        return {"mesh": mesh, "node": users[0] if len(users) == 1 else None}

    def _decode(self, mesh: int) -> MeshGeometry:
        skinned = any(self.nodes[n].skin is not None for n in self._users[mesh])
        return read_mesh(self._gltf, mesh, skinned, self._reader, self._log, **self._only_user(mesh))

    def _remember(self, geometry: MeshGeometry) -> None:
        self._meshes[geometry.mesh] = geometry
        self._meshes.move_to_end(geometry.mesh)
        while len(self._meshes) > 1 and sum(map(_bytes, self._meshes.values())) > GEOMETRY_CACHE_BYTES:
            self._meshes.popitem(last=False)

    def geometry(self, node: int) -> MeshGeometry | None:
        info = self.nodes[node]
        if info.mesh is None or self._problems.get(node):
            return None
        if info.mesh not in self._meshes:
            with self._reader.open():
                self._remember(self._decode(info.mesh))
        self._meshes.move_to_end(info.mesh)
        geometry = self._meshes[info.mesh]
        if node in self._rest_weights:
            geometry = replace(geometry, default_weights=self._rest_weights[node][0])
        if info.skin is None and geometry.joints is not None:    # another node uses the same mesh with a skin
            geometry = replace(geometry, joints=None, weights=None)
        return geometry

    def geometry_issues(self, node: int) -> tuple[Issue, ...]:
        weights = self._rest_weights.get(node, (None, None))[1]
        return (*self._problems.get(node, ()), *([weights] if weights else []))

    # -- evaluation ------------------------------------------------------------
    def time_grid(self, clip: int, fps: float, include_keyframes: bool = True, subframes: int = 0) -> TimeGrid:
        info = self.clips[clip]
        return make_grid(fps, info.duration, [c.key_times for c in info.channels], include_keyframes, subframes)

    def evaluate(self, clip: int, grid: TimeGrid) -> "Track":
        return Track(self, self._clips[clip], grid)


def _bytes(geometry: MeshGeometry) -> int:
    arrays = (geometry.positions, geometry.triangles, geometry.morph_deltas, geometry.joints, geometry.weights)
    return sum(a.nbytes for a in arrays if a is not None)


# ==================================================================== a pose
class Track(PoseTrack):
    """All node poses of one clip. See the interface for the meaning of the arrays."""

    def __init__(self, scene: Scene, clip: Clip, grid: TimeGrid):
        count, nodes, weights = len(grid), len(scene.nodes), sum(len(w) for w, _ in scene._rest_weights.values())
        if count * (NUMBERS_PER_POSE * nodes + weights) > NUMBERS_PER_POSE * MAX_POSES:
            raise TooLarge(f"clip {clip.info.name!r} needs {count} samples of {nodes} nodes" + (f" and {weights} morph weights" if weights else "")
                           + ", that does not fit into memory")
        self.clip, self.grid, self._scene = clip.info, grid, scene
        self._reasons: dict[int, dict[Issue, None]] = {}         # node -> why its own transform is unknown
        pose = {path: np.repeat(rest[None], count, axis=0) for path, rest in scene._rest.items()}
        # Weights that nothing animates are the same row again and again; storing it once is enough.
        self.weights = {n: np.broadcast_to(w, (count, len(w))) for n, (w, _) in scene._rest_weights.items()}
        unknown_weights = self._apply(clip, pose)
        self.translation, self.rotation, self.scale, self.local = (pose[p] for p in (*TRANSFORMS, "local"))
        self.world, unknown = self._world(scene)
        self.poison = self._explain(scene, unknown, unknown_weights)
        self._bones = self._withhold(scene)
        for array in (self.translation, self.rotation, self.scale, self.local, self.world, *self.weights.values()):
            array.flags.writeable = False

    def _apply(self, clip: Clip, pose: Mapping[str, np.ndarray]) -> dict[int, dict[Issue, None]]:
        """Replace rest values by animated or, where a channel is unreadable, by unknown ones."""
        scene, times = self._scene, self.grid.times
        located: dict[int, Location] = {}              # channels with the same key times share the search
        animated: set[tuple[int, str]] = set()
        unknown_weights: dict[int, dict[Issue, None]] = {}
        poison: dict[tuple[int, str], dict[Issue, None]] = {}
        for places, issue in clip.defects:
            for place in places:
                if place[1] != VISIBLE:                # that is no matter of this clip only, see _withhold()
                    poison.setdefault(place, {})[issue] = None
        for curve in clip.curves:
            if (curve.node, curve.path) in poison:
                continue
            if id(curve.times) not in located:
                located[id(curve.times)] = locate(curve.times, times)
            values = curve.sample(located[id(curve.times)])
            animated.add((curve.node, curve.path))
            if curve.path == "weights":
                self.weights[curve.node] = np.array(np.broadcast_to(values, (len(times), values.shape[-1])))
                continue
            pose[curve.path][:, curve.node] = values
            undefined = np.flatnonzero(np.isnan(values).any(axis=1))
            if len(undefined):                         # only a spline between opposite quaternions gets here
                issue = scene._log.add(
                    "animation.quaternion_zero", f"clip {clip.info.name!r}, node {scene.nodes[curve.node].name!r} "
                                                 "rotation: the spline passes through zero at "
                                                 f"{times[undefined[0]]:g} s",
                    f"/animations/{clip.info.index}/channels/{curve.channel}", clip=clip.info.index, node=curve.node,
                    path="rotation")
                self._reasons.setdefault(curve.node, {})[issue] = None

        for (node, path), issues in poison.items():
            if path == "weights":
                unknown_weights.setdefault(node, {}).update(dict.fromkeys(issues))
                if node in self.weights:
                    self.weights[node] = np.broadcast_to(np.nan, self.weights[node].shape)
            else:
                self._reasons.setdefault(node, {}).update(dict.fromkeys(issues))
                pose[path][:, node] = np.nan
        for (node, path), issue in scene._tree.undefined.items():
            if (node, path) not in animated:           # a valid channel replaces a bad rest value
                self._reasons.setdefault(node, {})[issue] = None
        for node, (_, issue) in scene._rest_weights.items():
            if issue is not None and (node, "weights") not in animated:
                unknown_weights.setdefault(node, {})[issue] = None

        moving = sorted({node for node, path in animated if path != "weights"})
        pose["local"][:, moving] = compose_trs(*(pose[path][:, moving] for path in TRANSFORMS))
        # A transform with one unknown part is unknown. Nodes that keep their matrix are covered by this too.
        unknown = np.any([np.isnan(pose[path]).any(axis=-1) for path in TRANSFORMS], axis=0)
        pose["local"][unknown] = np.nan
        return unknown_weights

    def _world(self, scene: Scene) -> tuple[np.ndarray, np.ndarray]:
        """World matrices, and per node whether any of them is unknown."""
        world = self.local.copy()
        with np.errstate(over="ignore", invalid="ignore"):       # nested absurd scales, explained in _explain()
            for level, parents in scene._tree.levels:
                if parents[0] >= 0:                    # everything below the roots, in portions that need little extra memory
                    for k in range(0, len(level), 64):
                        own, above = level[k:k + 64], parents[k:k + 64]
                        world[:, own] = world[:, above] @ self.local[:, own]
                lost = [n for n in level.tolist() if n in scene._tree.misplaced]
                world[:, lost] = np.nan
        unknown = ~np.isfinite(world).all(axis=(2, 3))
        world[unknown] = np.nan
        return world, unknown.any(axis=0)

    def _explain(self, scene: Scene, unknown: np.ndarray, unknown_weights: Mapping[int, dict[Issue, None]]
                 ) -> dict[int, tuple[Issue, ...]]:
        """Collect the reasons for NaN: a node's own, those of its ancestors, of its joints and of its weights."""
        for node, issue in scene._tree.misplaced.items():
            self._reasons.setdefault(node, {})[issue] = None
        placed: dict[int, tuple[Issue, ...]] = {}
        for level, parents in scene._tree.levels:
            for node, parent in zip(level.tolist(), parents.tolist()):
                own, inherited = self._reasons.get(node), placed.get(parent, ())
                if unknown[node] and not own and not inherited:
                    own = [scene._log.add(
                        "node.bad_transform", f"clip {self.clip.name!r}, node {scene.nodes[node].name!r}: multiplied "
                                              "with those of its ancestors, its scale is larger than any number",
                        f"/nodes/{node}", clip=self.clip.index, node=node)]
                if own:
                    placed[node] = tuple(dict.fromkeys([*own, *inherited]))
                elif inherited:
                    placed[node] = inherited
        poison = dict(placed)
        for node, joints in scene._pulled_by.items():
            pulled = [issue for joint in joints for issue in placed.get(joint, ())]
            if pulled:
                poison[node] = tuple(dict.fromkeys([*poison.get(node, ()), *pulled]))
        for node, issues in unknown_weights.items():
            poison[node] = tuple(dict.fromkeys([*poison.get(node, ()), *issues]))
        return dict(sorted(poison.items()))

    def _withhold(self, scene: Scene) -> dict[int, np.ndarray]:
        """What may be hidden at any moment must not be judged. So every value of such a node becomes unknown, although it could be worked out.

        A joint moves the mesh of another node whether it can be seen itself or not. The world matrices of those joints are returned."""
        veiled = list(scene._veiled)
        if not veiled:
            return {}
        others = {j for node, joints in scene._pulled_by.items() if node not in scene._veiled for j in joints}
        bones = {n: self.world[:, n].copy() for n in veiled if n in others}
        for array in (self.translation, self.rotation, self.scale, self.local, self.world):
            array[:, veiled] = np.nan
        self.weights.update({n: np.broadcast_to(np.nan, self.weights[n].shape) for n in veiled if n in self.weights})
        for node, issue in scene._veiled.items():
            self.poison[node] = tuple(dict.fromkeys([*self.poison.get(node, ()), issue]))
        self.poison = dict(sorted(self.poison.items()))
        return bones

    # -- points ----------------------------------------------------------------
    def world_points(self, node: int, points: np.ndarray, samples: Sequence[int] | np.ndarray | None = None
                     ) -> np.ndarray:
        return transform_points(self.world[_pick(samples, len(self.grid), "sample"), node],
                                np.asarray(points, dtype=float).reshape(-1, 3))

    def morph_offsets(self, node: int, vertices: Sequence[int] | np.ndarray | None = None,
                      samples: Sequence[int] | np.ndarray | None = None) -> np.ndarray:
        geometry = self._geometry(node)
        rows, columns = _pick(samples, len(self.grid), "sample"), _pick(vertices, len(geometry.positions), "vertex")
        deltas = geometry.morph_deltas[:, columns]
        weights = self.weights[node][rows] if node in self.weights else np.zeros((len(self.grid.times[rows]), 0))
        out = (weights @ deltas.reshape(len(deltas), deltas.shape[1] * 3)).reshape(len(weights), deltas.shape[1], 3)
        out[np.isnan(weights).any(axis=1)] = np.nan    # not every BLAS lets NaN win against a delta of zero
        return out

    def surface_points(self, node: int, vertices: Sequence[int] | np.ndarray | None = None,
                       samples: Sequence[int] | np.ndarray | None = None, space: str = "world") -> np.ndarray:
        if space not in ("world", "body", "mesh"):
            raise ValueError(f"unknown space {space!r}")
        geometry, info = self._geometry(node), self._scene.nodes[node]
        if space == "body" and info.skin is not None:
            raise ValueError("body space is not defined for a skinned mesh, its node transform is ignored")
        rows, columns = _pick(samples, len(self.grid), "sample"), _pick(vertices, len(geometry.positions), "vertex")
        points = geometry.positions[columns] + self.morph_offsets(node, vertices, samples)
        if space == "mesh":
            return points
        if space == "world":
            if info.skin is None:
                return transform_points(self.world[rows, node], points)
            return self._skinned(points, geometry, info.skin, rows, columns)
        if info.has_matrix:                            # what is left of the matrix without its rotation, shear included
            return points @ (quat_to_matrix(info.rest_rotation).T @ info.rest_local[:3, :3]).T
        return points * self.scale[rows, node][:, None, :]

    def _skinned(self, points: np.ndarray, geometry: MeshGeometry, skin_index: int, rows: Any, columns: Any
                 ) -> np.ndarray:
        """Sum over the joints: weight * joint world * inverse bind * point.

        Going joint by joint needs no matrix per vertex, and a joint that is unknown
        makes exactly the vertices NaN that follow it.
        """
        skin = self._scene._skins[skin_index]
        assert isinstance(skin, Skin)
        joints, weights = geometry.joints[columns], geometry.weights[columns]
        out = np.zeros_like(points)
        for j in np.unique(joints[weights != 0]):
            share = np.where(joints == j, weights, 0.0).sum(axis=1)       # a vertex may name a joint twice
            members = np.flatnonzero(share)
            pose = self._bones[skin.joints[j]] if skin.joints[j] in self._bones else self.world[:, skin.joints[j]]
            matrix = pose[rows] @ skin.inverse_bind[j]
            out[:, members] += transform_points(matrix, points[:, members]) * share[members, None]
        return out

    def _geometry(self, node: int) -> MeshGeometry:
        geometry = self._scene.geometry(node)
        if geometry is None:
            reasons = "; ".join(i.message for i in self._scene.geometry_issues(node)) or "it has no mesh"
            raise ValueError(f"node {self._scene.nodes[node].name!r} has no usable geometry: {reasons}")
        return geometry


def _pick(values: Any, size: int, what: str) -> Any:
    """An index expression for ``values``; None means everything. Negative indices are errors, not counted backwards."""
    if values is None:
        return slice(None)
    picked = np.atleast_1d(np.asarray(values))
    if picked.dtype == bool and picked.shape == (size,):
        return np.flatnonzero(picked)
    if not picked.size:
        return np.zeros(0, dtype=np.int64)
    if not np.issubdtype(picked.dtype, np.integer):
        raise IndexError(f"{what} indices must be integers")
    lowest, highest = int(picked.min()), int(picked.max())
    if lowest < 0 or highest >= size:
        raise IndexError(f"{what} index {lowest if lowest < 0 else highest} is outside 0 .. {size - 1}")
    return picked
