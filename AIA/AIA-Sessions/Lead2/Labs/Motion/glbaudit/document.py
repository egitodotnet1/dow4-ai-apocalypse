"""The static structure of a glTF file: version, extensions, node tree, meshes, skins.

Two kinds of defects are kept apart:

* A value that is **undefined** (a rotation of zero length, a node with two parents)
  has no correct result. It is reported and becomes NaN.
* A value that is **illegal but unambiguous** (a rotation of length 1.2, a sheared
  matrix) is reported and evaluated as it stands.
"""
from __future__ import annotations

import re
from collections import Counter
from dataclasses import dataclass
from typing import Any, Iterable, Mapping, Sequence

import numpy as np

from .accessors import (COMPRESSED_VIEW, FLOAT, SMALL_INTEGERS, UNSIGNED, Accessor, AccessorReader, DataError, IssueLog,
                        brief, finite_numbers, index_in)
from .interfaces import Issue, MeshGeometry, NodeInfo
from .mathx import compose_trs, decompose_matrix, quat_normalize

DRACO = "KHR_draco_mesh_compression"
INSTANCING = "EXT_mesh_gpu_instancing"
POINTER = "KHR_animation_pointer"
VISIBILITY = "KHR_node_visibility"

IMPLEMENTED = frozenset({"KHR_mesh_quantization", VISIBILITY})
#: These get an issue at each clip, node or mesh they affect, not one for the whole file.
REPORTED_ON_USE = frozenset({DRACO, INSTANCING, POINTER, *COMPRESSED_VIEW})

#: Extensions known to change appearance, sound or metadata only. Everything else is not assumed to be harmless. Whether a part can be seen
#: at all is no matter of appearance.
_VISUAL = re.compile(
    r"(KHR|EXT|MSFT|ADOBE|NV|VRMC)_(materials|texture|lights|packing)_.+|KHR_xmp|KHR_xmp_json_ld|KHR_environment_map|"
    r"KHR_node_(selectability|hoverability)|KHR_audio|KHR_audio_emitter|MSFT_audio_emitter|"
    r"EXT_(mesh_features|instance_features|structural_metadata|mesh_manifold)|FB_(ngon_encoding|geometry_metadata)|"
    r"AGI_stk_metadata|CESIUM_primitive_outline")

#: Quaternions and joint weights further from 1 than this are reported. Rounding to 8 bits stays below 0.008.
UNIT_TOLERANCE = 0.01
WEIGHT_TOLERANCE = 0.001
#: Morph targets are stored dense, 24 bytes per vertex and target. A mesh above this limit is refused.
MAX_MORPH_BYTES = 2**30
#: Sets of four joints per vertex. Hardly any file has more than two; each costs 64 bytes per vertex, and all may share their data.
MAX_INFLUENCE_SETS = 16
_MAX_PATH_DEPTH, _MAX_PATH_NAME, _MAX_PATH_LENGTH = 100, 60, 1000


def label(kind: str, index: int, data: Mapping[str, Any]) -> str:
    """``node 5 'arm'`` for messages."""
    name = data.get("name")
    return f"{kind} {index} {brief(name)}" if isinstance(name, str) and name.strip() else f"{kind} {index}"


def is_visual(extension: str) -> bool:
    return _VISUAL.fullmatch(extension) is not None and "displac" not in extension.lower()


def pointer_of(target: Mapping[str, Any]) -> Any:
    """What stands where a channel should have the text of its KHR_animation_pointer. None if there is nothing."""
    extensions = target.get("extensions")
    entry = extensions.get(POINTER) if isinstance(extensions, dict) else None
    return entry.get("pointer") if isinstance(entry, dict) else None


def switched_node(pointer: Any) -> int | None:
    """The node that an animation pointer shows and hides. None if it names anything else, or no particular node."""
    found = re.fullmatch(rf"/nodes/([0-9]{{1,9}})/extensions/{VISIBILITY}(/.*)?", pointer) if isinstance(pointer, str) else None
    return int(found[1]) if found else None


# ===================================================== version and extensions
def check_asset(gltf: Mapping[str, Any], log: IssueLog) -> None:
    asset = gltf.get("asset")
    asset = asset if isinstance(asset, dict) else {}
    for key in ("version", "minVersion"):
        value = asset.get(key)
        if key == "minVersion" and key not in asset:
            continue
        if not isinstance(value, str) or not re.fullmatch(r"2\.\d+", value):
            log.add("asset.version_unsupported", f"asset.{key} is {brief(value)}, only glTF 2.x is supported",
                    f"/asset/{key}")


def _extension_uses(gltf: Mapping[str, Any]) -> dict[str, str]:
    """Extension name -> pointer of its first use on an object that matters for motion or geometry."""
    found: dict[str, str] = {}

    def look(data: Any, pointer: str) -> None:
        extensions = data.get("extensions") if isinstance(data, dict) else None
        if isinstance(extensions, dict):
            for name in extensions:
                found.setdefault(name, f"{pointer}/extensions/{name}")

    def look_all(items: Any, pointer: str) -> None:
        for i, item in enumerate(items if isinstance(items, list) else []):
            look(item, f"{pointer}/{i}")

    look(gltf, "")
    for key in ("scenes", "nodes", "meshes", "skins", "animations", "accessors", "bufferViews", "buffers"):
        look_all(gltf.get(key), f"/{key}")
    for i, mesh in enumerate(gltf.get("meshes", [])):
        look_all(mesh.get("primitives"), f"/meshes/{i}/primitives")
    for i, animation in enumerate(gltf.get("animations", [])):
        look_all(animation.get("samplers"), f"/animations/{i}/samplers")
        look_all(animation.get("channels"), f"/animations/{i}/channels")
        for k, channel in enumerate(animation["channels"] if isinstance(animation.get("channels"), list) else []):
            if isinstance(channel, dict):
                look(channel.get("target"), f"/animations/{i}/channels/{k}/target")
    return found


def check_extensions(gltf: Mapping[str, Any], log: IssueLog) -> None:
    """Sort the extensions of the file into implemented, harmless and not evaluable.

    ``extension.optional_unsupported`` is not in the contract table. An optional extension this tool
    has never heard of may move things (physics, constraints), so calling it harmless would be a guess.
    """
    required, used = gltf.get("extensionsRequired", []), gltf.get("extensionsUsed", [])
    found = _extension_uses(gltf)
    for name in dict.fromkeys([*required, *used, *found]):
        if name in IMPLEMENTED or name in REPORTED_ON_USE and (name in found or name not in required):
            continue
        key = "extensionsRequired" if name in required else "extensionsUsed"
        pointer = f"/{key}/{gltf[key].index(name)}" if name in gltf.get(key, []) else found[name]
        if is_visual(name):
            log.add("extension.optional_ignored", f"the extension {brief(name)} affects appearance or metadata, not "
                                                  "motion; it is ignored", pointer)
        elif name in required:
            log.add("extension.required_unsupported", f"the file requires the extension {brief(name)}, which this tool "
                                                      "does not implement", pointer)
        else:
            log.add("extension.optional_unsupported", f"the extension {brief(name)} is unknown to this tool; it may "
                                                      "change motion or geometry, which would not be noticed", pointer)


# ================================================================ node tree
@dataclass(frozen=True)
class NodeTree:
    """The nodes as a forest. Links that would break the tree are cut and explained in ``misplaced``."""

    nodes: tuple[NodeInfo, ...]
    levels: tuple[tuple[np.ndarray, np.ndarray], ...]       # per depth: node indices, their parents (-1 for roots)
    undefined: Mapping[tuple[int, str], Issue]              # (node, path) whose rest value cannot be used
    misplaced: Mapping[int, Issue]                          # nodes without a definite place in the tree
    dangling: Mapping[int, tuple[Issue, ...]]               # nodes whose mesh or skin does not exist
    scene: int | None                                       # the evaluated scene

    def handed_down(self, own: Mapping[int, Issue]) -> dict[int, Issue]:
        """What is said of these nodes, said of everything below them as well. Where several could be named it is the nearest one."""
        out: dict[int, Issue] = {}
        for level, parents in self.levels if own else ():
            for node, parent in zip(level.tolist(), parents.tolist()):
                if node in own or parent in out:
                    out[node] = own[node] if node in own else out[parent]
        return out


def read_nodes(gltf: Mapping[str, Any], log: IssueLog) -> NodeTree:
    entries = gltf.get("nodes", [])
    parents, children, misplaced = _link(entries, log)

    levels: list[tuple[np.ndarray, np.ndarray]] = []
    paths = [""] * len(entries)
    current = [i for i in range(len(entries)) if parents[i] is None]
    while current:
        titles = [(parents[i], _name(entries[i], i)[0]) for i in current]
        shared, seen = Counter(titles), Counter()
        for i, title in zip(current, titles):
            seen[title] += 1                           # brothers with one name are numbered, so that a path means one node
            paths[i] = _path(paths, parents[i], title[1] + (f"[{seen[title]}]" if shared[title] > 1 else ""), len(levels), i)
        levels.append((np.array(current), np.array([-1 if parents[i] is None else parents[i] for i in current])))
        current = [c for i in current for c in children[i]]

    scene, shown = _scene_nodes(gltf, parents, children, log)
    undefined: dict[tuple[int, str], Issue] = {}
    dangling: dict[int, tuple[Issue, ...]] = {}
    nodes = []
    for i, data in enumerate(entries):
        name, named = _name(data, i)
        translation, rotation, scale, local = _rest_transform(data, i, log, undefined)
        for array in (translation, rotation, scale, local):
            array.flags.writeable = False
        nodes.append(NodeInfo(
            index=i, name=name, named=named, parent=parents[i], children=tuple(children[i]), path=paths[i],
            mesh=_reference(gltf, data, i, "mesh", "meshes", log, dangling),
            skin=_reference(gltf, data, i, "skin", "skins", log, dangling),
            in_scene=i in shown, has_matrix="matrix" in data, rest_translation=translation, rest_rotation=rotation,
            rest_scale=scale, rest_local=local))
    return NodeTree(tuple(nodes), tuple(levels), undefined, misplaced, dangling, scene)


def _name(data: Mapping[str, Any], index: int) -> tuple[str, bool]:
    """A name of blanks only is no name: nobody could see or type it."""
    name = data.get("name")
    return (name, True) if isinstance(name, str) and name.strip() else (f"node#{index}", False)


def _path(paths: Sequence[str], parent: int | None, name: str, depth: int, index: int) -> str:
    """Names from the root to the node. Very long names and very deep chains are abbreviated: every node below repeats them, so a small
    file could fill the memory."""
    short = name if len(name) <= _MAX_PATH_NAME else f"{name[:_MAX_PATH_NAME]}...#{index}"
    if parent is None:
        return short
    whole = f"{paths[parent]}/{short}"
    if depth <= _MAX_PATH_DEPTH and len(whole) <= _MAX_PATH_LENGTH:
        return whole
    return f"{paths[parent].partition('/.../')[0]}/.../{name[:_MAX_PATH_NAME]}#{index}"


def _reference(gltf: Mapping[str, Any], data: Mapping[str, Any], node: int, key: str, array: str, log: IssueLog,
               dangling: dict[int, tuple[Issue, ...]]) -> int | None:
    if key not in data:
        return None
    count = len(gltf.get(array, []))
    if index_in(data[key], count):
        return data[key]
    issue = log.add(f"{key}.index_out_of_range", f"{label('node', node, data)} refers to {key} {brief(data[key])}, the "
                                                 f"file has {count}", f"/nodes/{node}/{key}", node=node)
    dangling[node] = (*dangling.get(node, ()), issue)
    return None


def _link(entries: Sequence[Mapping[str, Any]], log: IssueLog
          ) -> tuple[list[int | None], list[list[int]], dict[int, Issue]]:
    """Parents and children, keeping only links that form a forest.

    ``top`` finds the root of a node's tree (union-find with path halving). A node
    without a parent is the root of its own tree, so linking it below ``p`` closes a
    cycle exactly when it is also the root above ``p``.
    """
    count = len(entries)
    parents: list[int | None] = [None] * count
    children: list[list[int]] = [[] for _ in range(count)]
    above = list(range(count))
    misplaced: dict[int, Issue] = {}
    repeated: set[int] = set()

    def top(x: int) -> int:
        while above[x] != x:
            above[x] = x = above[above[x]]
        return x

    for p, data in enumerate(entries):
        listed = data.get("children", [])
        if not isinstance(listed, list):
            log.add("node.index_out_of_range", f"{label('node', p, data)}: children must be an array of node indices",
                    f"/nodes/{p}/children", node=p)
            continue
        missing = [k for k, c in enumerate(listed) if not index_in(c, count)]
        if missing:                                    # one issue, however many there are
            log.add("node.index_out_of_range", f"{label('node', p, data)} has the child {brief(listed[missing[0]])}, the file has {count} nodes"
                    + (f". {len(missing)} of its {len(listed)} children do not exist, this is the first" if len(missing) > 1 else ""),
                    f"/nodes/{p}/children/{missing[0]}", node=p)
        for k, c in enumerate(listed):
            where = f"/nodes/{p}/children/{k}"
            if not index_in(c, count):
                continue
            if parents[c] is None and top(p) != c:
                parents[c] = above[c] = p
                children[p].append(c)
                continue
            if c in misplaced or c in repeated:        # one report per node is enough
                continue
            child = label("node", c, entries[c])
            if parents[c] == p:
                repeated.add(c)
                log.add("node.multiple_parents", f"{child} is listed twice as child of {label('node', p, data)}", where,
                        node=c)
            elif _is_above(c, p, parents):
                misplaced[c] = log.add("node.cycle", f"{child} is an ancestor of {label('node', p, data)} and also its "
                                                     "child; the nodes of this cycle have no defined position", where,
                                       node=c)
            else:
                misplaced[c] = log.add("node.multiple_parents",
                                       f"{child} is a child of {label('node', parents[c], entries[parents[c]])} and of "
                                       f"{label('node', p, data)}; its position is ambiguous", where, node=c)
    return parents, children, misplaced


def _is_above(candidate: int, node: int | None, parents: Sequence[int | None]) -> bool:
    while node is not None:
        if node == candidate:
            return True
        node = parents[node]
    return False


def _scene_nodes(gltf: Mapping[str, Any], parents: Sequence[int | None], children: Sequence[Sequence[int]],
                 log: IssueLog) -> tuple[int | None, set[int]]:
    """The evaluated scene and the nodes it shows. Without any scene, all nodes count as shown.

    A node that is switched off through KHR_node_visibility, and everything below it, is not shown. It is evaluated all the same: a joint
    may move a mesh that is. A node that a clip switches counts as shown, whatever the file says, because nobody knows when it is."""
    scenes, count = gltf.get("scenes", []), len(parents)
    channels = (c for clip in gltf.get("animations", []) if isinstance(clip.get("channels"), list) for c in clip["channels"] if isinstance(c, dict))
    animated = {switched_node(pointer_of(c["target"])) for c in channels if isinstance(c.get("target"), dict)}
    hidden = _with_all_below((i for i, node in enumerate(gltf.get("nodes", [])) if _switched_off(node) and i not in animated), children)
    if not scenes:
        return None, set(range(count)) - hidden
    active = gltf.get("scene", 0)
    if not index_in(active, len(scenes)):
        log.add("node.index_out_of_range", f"the default scene {brief(active)} does not exist, the file has "
                                           f"{len(scenes)}; scene 0 is used", "/scene")
        active = 0
    listed = [scene.get("nodes", []) for scene in scenes]
    listed = [roots if isinstance(roots, list) else [None] for roots in listed]
    # A small file may repeat these defects thousands of times. One issue for each kind says how often.
    missing = [(s, k) for s, roots in enumerate(listed) for k, root in enumerate(roots) if not index_in(root, count)]
    if missing:
        s, k = missing[0]
        log.add("node.index_out_of_range", f"{label('scene', s, scenes[s])} lists node {brief(listed[s][k])}, the file has {count}"
                + (f". {len(missing)} such entries exist, this is the first" if len(missing) > 1 else ""), f"/scenes/{s}/nodes/{k}")
    nested = [(s, k) for s, roots in enumerate(listed) for k, root in enumerate(roots) if index_in(root, count) and parents[root] is not None]
    if nested:
        (s, k), others, only = nested[0], len({s for s, _ in nested}) - 1, len({listed[s][k] for s, k in nested}) == 1
        log.add("node.multiple_parents", f"{label('scene', s, scenes[s])}{f' and {others} more list' if others else ' lists'} {len(nested)} nodes as "
                                         f"roots that are children of other nodes, the first is node {listed[s][k]}; they are evaluated below "
                                         "their parents", f"/scenes/{s}/nodes/{k}", node=listed[s][k] if only else None)
    return active, _with_all_below((root for root in listed[active] if index_in(root, count)), children) - hidden


def _with_all_below(nodes: Iterable[int], children: Sequence[Sequence[int]]) -> set[int]:
    found, stack = set(), list(nodes)
    while stack:
        node = stack.pop()
        if node not in found:
            found.add(node)
            stack.extend(children[node])
    return found


def _switched_off(node: Mapping[str, Any]) -> bool:
    extensions = node.get("extensions")
    entry = extensions.get(VISIBILITY) if isinstance(extensions, dict) else None
    return isinstance(entry, dict) and entry.get("visible") is False


def _rest_transform(data: Mapping[str, Any], index: int, log: IssueLog, undefined: dict[tuple[int, str], Issue]
                    ) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    who = label("node", index, data)

    def bad(message: str, key: str) -> Issue:
        return log.add("node.bad_transform", f"{who}: {message}", f"/nodes/{index}/{key}", node=index,
                       path=key if key != "matrix" else None)

    if "matrix" in data:
        numbers = finite_numbers(data["matrix"], 16)
        both = [key for key in ("translation", "rotation", "scale") if key in data]
        if numbers is None:
            issue = bad(f"matrix is {brief(data['matrix'])}, it must be 16 finite numbers", "matrix")
        elif both:
            issue = bad(f"has a matrix and also {', '.join(both)}; only one of the two is allowed", "matrix")
        else:
            matrix = numbers.reshape(4, 4).T           # stored column by column
            if np.abs(matrix[3] - (0.0, 0.0, 0.0, 1.0)).max() <= 1e-5:
                matrix = np.vstack([matrix[:3], (0.0, 0.0, 0.0, 1.0)])
                parts = decompose_matrix(matrix)
                size = np.abs(matrix[:3, :3]).max()
                if np.abs(compose_trs(*parts) - matrix)[:3, :3].max() > 1e-3 * size:
                    bad("the matrix is sheared, which translation, rotation and scale cannot express; the matrix "
                        "itself is evaluated, other programs may drop the shear", "matrix")
                return (*parts, matrix)
            issue = bad(f"the last row of the matrix is {brief(matrix[3].tolist())} instead of [0, 0, 0, 1]", "matrix")
        undefined.update({(index, path): issue for path in ("translation", "rotation", "scale")})
        return np.full(3, np.nan), np.full(4, np.nan), np.full(3, np.nan), np.full((4, 4), np.nan)

    values = {}
    defaults = {"translation": (0.0, 0.0, 0.0), "rotation": (0.0, 0.0, 0.0, 1.0), "scale": (1.0, 1.0, 1.0)}
    for key, default in defaults.items():
        value = finite_numbers(data[key], len(default)) if key in data else np.array(default)
        length = float(np.linalg.norm(value)) if key == "rotation" and value is not None else 1.0
        if value is None or length < 1e-6:
            undefined[index, key] = bad(f"{key} is {brief(data[key])}, it must be "
                                        + ("a unit quaternion" if key == "rotation" else "3 finite numbers"), key)
            value = np.full(len(default), np.nan)
        elif abs(length - 1.0) > UNIT_TOLERANCE:
            bad(f"rotation has length {length:.4g} instead of 1; it is normalised here, other programs may distort the "
                "node", key)
        values[key] = quat_normalize(value) if key == "rotation" else value
    local = compose_trs(values["translation"], values["rotation"], values["scale"])
    if np.isnan(local).any():
        local[:] = np.nan
    return values["translation"], values["rotation"], values["scale"], local


# ==================================================================== meshes
def count_targets(mesh: Mapping[str, Any]) -> int | None:
    """Number of morph targets, or None if the primitives disagree. Works for compressed geometry too."""
    primitives = mesh.get("primitives")
    counts = set()
    for primitive in primitives if isinstance(primitives, list) else []:
        targets = primitive.get("targets", []) if isinstance(primitive, dict) else None
        counts.add(len(targets) if isinstance(targets, list) else None)
    return counts.pop() if len(counts) == 1 else None if counts else 0


def rest_weights(data: Mapping[str, Any], count: int, who: str, pointer: str, log: IssueLog, **where: Any
                 ) -> tuple[np.ndarray, Issue | None] | None:
    """The ``weights`` of a mesh or node: None if absent, NaN plus an Issue if they do not fit the targets."""
    if "weights" not in data:
        return None
    values, issue = finite_numbers(data["weights"], count), None
    if values is None:
        issue = log.add("mesh.weights_count_mismatch", f"{who}: weights must be {count} finite numbers, one per morph "
                                                       f"target, found {brief(data['weights'])}", f"{pointer}/weights",
                        **where)
        values = np.full(count, np.nan)
    values.flags.writeable = False
    return values, issue


def read_mesh(gltf: Mapping[str, Any], index: int, skinned: bool, reader: AccessorReader, log: IssueLog, **where: Any
              ) -> MeshGeometry:
    """Decode one mesh. Any defect makes the whole mesh unusable, because vertex indices count through all primitives.

    ``default_weights`` are left at zero; the caller fills them in because nodes can override them.
    """
    data, pointer = gltf["meshes"][index], f"/meshes/{index}"
    primitives = data.get("primitives")
    if not isinstance(primitives, list) or not primitives or not all(isinstance(p, dict) for p in primitives):
        raise DataError("mesh.position_missing", "there is no usable list of primitives", f"{pointer}/primitives")
    targets = count_targets(data)
    if targets is None:
        raise DataError("mesh.morph_count_mismatch", "the primitives do not have the same number of morph targets",
                        f"{pointer}/primitives")
    parts = [_Primitive(primitive, reader, log, f"{pointer}/primitives/{i}", targets, skinned, where)
             for i, primitive in enumerate(primitives)]
    first_vertex = np.cumsum([0] + [len(p.positions) for p in parts])
    first_triangle = np.cumsum([0] + [len(p.triangles) for p in parts])
    extras = data.get("extras")
    names = extras.get("targetNames") if isinstance(extras, dict) else None
    names = names if isinstance(names, list) else []
    joints = weights = None
    if skinned:
        width = max(p.joints.shape[1] for p in parts)
        joints, weights = (np.concatenate([np.pad(a, ((0, 0), (0, width - a.shape[1]))) for a in arrays])
                           for arrays in ([p.joints for p in parts], [p.weights for p in parts]))
        weights = _normalized_weights(weights, label("mesh", index, data), f"{pointer}/primitives", log, where)
        joints[weights == 0] = 0                       # an unused influence may name any joint, even a missing one
    result = MeshGeometry(
        mesh=index, name=data["name"] if isinstance(data.get("name"), str) and data["name"] else f"mesh#{index}",
        positions=np.concatenate([p.positions for p in parts]),
        triangles=np.concatenate([p.triangles + v for p, v in zip(parts, first_vertex)]),
        morph_deltas=np.concatenate([p.deltas for p in parts], axis=1),
        target_names=tuple(names[k] if k < len(names) and isinstance(names[k], str) and names[k].strip() else f"target#{k}"
                           for k in range(targets)),
        default_weights=np.zeros(targets), joints=joints, weights=weights,
        primitives=tuple(zip(first_vertex[:-1].tolist(), first_vertex[1:].tolist(),
                             first_triangle[:-1].tolist(), first_triangle[1:].tolist())))
    for array in (result.positions, result.triangles, result.morph_deltas, result.default_weights, joints, weights):
        if array is not None:
            array.flags.writeable = False              # shared by every caller
    return result


def _normalized_weights(weights: np.ndarray, who: str, pointer: str, log: IssueLog, where: Mapping[str, Any]
                        ) -> np.ndarray:
    """Divide by the sum, which is what the homogeneous coordinate of a rendered vertex does as well."""
    total = weights.sum(axis=1)
    empty = np.flatnonzero(total <= 0)
    if len(empty):
        raise DataError("skin.attributes_missing", f"{len(empty)} vertices have no joint weight, the first is vertex "
                                                   f"{empty[0]}", pointer)
    wrong = np.flatnonzero((np.abs(total - 1.0) > WEIGHT_TOLERANCE) | (weights < 0).any(axis=1))
    if len(wrong):
        worst = wrong[np.abs(total[wrong] - 1.0).argmax()]
        log.add("skin.weights_not_normalized", f"{who}: the joint weights of {len(wrong)} vertices are negative or do "
                                               f"not add up to 1 (vertex {worst}: sum {total[worst]:.4g}); they are "
                                               "normalised here", pointer, **where)
    return weights / total[:, None]


class _Primitive:
    """The arrays of one primitive. Vertex indices start at 0."""

    def __init__(self, data: Mapping[str, Any], reader: AccessorReader, log: IssueLog, pointer: str, targets: int,
                 skinned: bool, where: Mapping[str, Any]):
        self.reader, self.pointer = reader, pointer
        extensions, attributes = data.get("extensions"), data.get("attributes")
        if isinstance(extensions, dict) and DRACO in extensions:
            raise DataError("extension.geometry_compressed", f"the geometry is compressed with {DRACO}, which this "
                                                             "tool cannot decode", f"{pointer}/extensions/{DRACO}")
        if not isinstance(attributes, dict) or "POSITION" not in attributes:
            raise DataError("mesh.position_missing", "the primitive has no POSITION attribute", f"{pointer}/attributes")
        acc = self._vectors(attributes["POSITION"], f"{pointer}/attributes/POSITION")
        raw = reader.raw(acc)
        self.positions = reader.floats(acc, raw)
        reader.check_minmax(acc, raw, **where)
        if targets * acc.count * 24 > MAX_MORPH_BYTES:
            raise DataError("mesh.too_large", f"{targets} morph targets for {acc.count} vertices need "
                                              f"{targets * acc.count * 24 / 2**30:.1f} GB", f"{pointer}/targets")
        self.deltas = np.zeros((targets, acc.count, 3))
        for k, target in enumerate(data.get("targets", [])):
            where_target = f"{pointer}/targets/{k}"
            if not isinstance(target, dict):
                raise DataError("mesh.morph_count_mismatch", f"morph target {k} is not an object", where_target)
            if "POSITION" in target:                   # a target may change normals only
                delta = self._vectors(target["POSITION"], f"{where_target}/POSITION")
                self._same_count(delta, "mesh.morph_count_mismatch", f"morph target {k}", f"{where_target}/POSITION")
                self.deltas[k] = reader.floats(delta)
        self.triangles = self._triangles(data)
        if skinned:
            self.joints, self.weights = self._influences(attributes)

    def _vectors(self, index: Any, pointer: str) -> Accessor:
        """A VEC3 of float, or of the small integers KHR_mesh_quantization allows."""
        acc = self.reader.accessor(index, pointer)
        if acc.type != "VEC3":
            raise DataError("accessor.bad_type", f"accessor {acc.index} is {acc}, positions must be VEC3",
                            f"{acc.pointer}/type")
        if acc.component != FLOAT and acc.component not in SMALL_INTEGERS:
            raise DataError("accessor.bad_component_type", f"accessor {acc.index} is {acc}, which is not allowed for "
                                                           "positions", f"{acc.pointer}/componentType")
        return acc

    def _same_count(self, acc: Accessor, code: str, what: str, pointer: str) -> None:
        if acc.count != len(self.positions):
            raise DataError(code, f"{what} has {brief(acc.count)} entries for {len(self.positions)} vertices", pointer)

    def _triangles(self, data: Mapping[str, Any]) -> np.ndarray:
        mode, vertices = data.get("mode", 4), len(self.positions)
        if type(mode) is not int or not 0 <= mode <= 6:
            raise DataError("mesh.mode_unknown", f"primitive mode {brief(mode)} does not exist", f"{self.pointer}/mode")
        if "indices" in data:
            where = f"{self.pointer}/indices"
            acc = self.reader.accessor(data["indices"], where)
            if acc.type != "SCALAR" or acc.component not in UNSIGNED or acc.normalized:
                raise DataError("mesh.indices_invalid", f"accessor {acc.index} is {acc}, indices must be SCALAR of "
                                                        "unsigned integers", where)
            raw = self.reader.raw(acc)[:, 0]
            # The largest value of the type means "restart the strip" to a graphics card and is forbidden as an index.
            limit = min(vertices, np.iinfo(raw.dtype).max)
            if len(raw) and int(raw.max()) >= limit:
                raise DataError("mesh.indices_invalid", f"index {int(raw.max())} at position {int(raw.argmax())} is "
                                                        f"not valid for {vertices} vertices", where)
            order = raw.astype(np.int64)
        else:
            order = np.arange(vertices, dtype=np.int64)
        # Leaving out what does not fit would hide a part of the surface, and whatever goes through it.
        if mode == 4 and len(order) % 3 or mode > 4 and len(order) < 3:
            what = "indices" if "indices" in data else "vertices"
            raise DataError("mesh.indices_invalid", f"{len(order)} {what} do not make up whole triangles", self.pointer)
        return expand_triangles(mode, order)

    def _influences(self, attributes: Mapping[str, Any]) -> tuple[np.ndarray, np.ndarray]:
        joints, weights, n = [], [], 0
        while n == 0 or f"JOINTS_{n}" in attributes or f"WEIGHTS_{n}" in attributes:
            if n == MAX_INFLUENCE_SETS:
                raise DataError("mesh.too_large", f"more than {4 * n} joints per vertex are not evaluated", f"{self.pointer}/attributes")
            pair = []
            for name, allowed in ((f"JOINTS_{n}", UNSIGNED[:2]), (f"WEIGHTS_{n}", (FLOAT, *UNSIGNED[:2]))):
                where = f"{self.pointer}/attributes/{name}"
                if name not in attributes:
                    raise DataError("skin.attributes_missing", f"the node has a skin but the primitive has no {name}",
                                    f"{self.pointer}/attributes")
                acc = self.reader.accessor(attributes[name], where)
                if acc.type != "VEC4":
                    raise DataError("accessor.bad_type", f"accessor {acc.index} is {acc}, {name} must be VEC4",
                                    f"{acc.pointer}/type")
                integers = acc.component != FLOAT
                if acc.component not in allowed or integers and acc.normalized != name.startswith("WEIGHTS"):
                    raise DataError("accessor.bad_component_type", f"accessor {acc.index} is {acc}, which is not "
                                                                   f"allowed for {name}",
                                    f"{acc.pointer}/componentType")
                self._same_count(acc, "skin.attributes_missing", name, where)
                pair.append(self.reader.floats(acc))
            joints.append(pair[0].astype(np.int64))
            weights.append(pair[1])
            n += 1
        return np.concatenate(joints, axis=1), np.concatenate(weights, axis=1)


def expand_triangles(mode: int, order: np.ndarray) -> np.ndarray:
    """Triangles (F, 3) of a vertex sequence, with the winding glTF 2.0 (3.7.2.1) prescribes. Points and lines: none."""
    if mode == 4:
        return order[:len(order) // 3 * 3].reshape(-1, 3)
    if mode < 4 or len(order) < 3:
        return np.zeros((0, 3), dtype=np.int64)
    i = np.arange(len(order) - 2)
    if mode == 5:                                      # every second triangle of a strip is turned round
        return np.stack([order[i], order[i + 1 + i % 2], order[i + 2 - i % 2]], axis=1)
    return np.stack([order[i + 1], order[i + 2], np.full(len(i), order[0])], axis=1)


# ===================================================================== skins
@dataclass(frozen=True)
class Skin:
    joints: tuple[int, ...]
    inverse_bind: np.ndarray                           # (J,4,4)


def skin_joints(data: Mapping[str, Any], nodes: int) -> tuple[int, ...]:
    """The joints of a skin that exist, in order."""
    joints = data.get("joints")
    return tuple(j for j in joints if index_in(j, nodes)) if isinstance(joints, list) else ()


def read_skin(gltf: Mapping[str, Any], index: int, reader: AccessorReader) -> Skin:
    data, pointer, nodes = gltf["skins"][index], f"/skins/{index}", len(gltf.get("nodes", []))
    joints = skin_joints(data, nodes)
    if not joints or len(joints) != len(data["joints"]):
        wrong = [j for j in data["joints"] if not index_in(j, nodes)] if isinstance(data.get("joints"), list) else []
        raise DataError("skin.joint_out_of_range", f"joint {brief(wrong[0])} does not exist, the file has {nodes} nodes"
                        if wrong else "there are no joints", f"{pointer}/joints")
    if "inverseBindMatrices" not in data:
        return Skin(joints, np.broadcast_to(np.eye(4), (len(joints), 4, 4)))
    acc = reader.accessor(data["inverseBindMatrices"], f"{pointer}/inverseBindMatrices")
    if acc.type != "MAT4" or acc.component != FLOAT:
        raise DataError("accessor.bad_type", f"accessor {acc.index} is {acc}, inverse bind matrices must be MAT4 of "
                                             "FLOAT", f"{acc.pointer}/type")
    if acc.count < len(joints):
        raise DataError("skin.ibm_count", f"there are {len(joints)} joints but only {acc.count} inverse bind matrices",
                        f"{pointer}/inverseBindMatrices")
    matrices = reader.floats(acc)[:len(joints)]
    if np.abs(matrices[:, 3] - (0.0, 0.0, 0.0, 1.0)).max() > 1e-5:
        raise DataError("accessor.bad_type", "the last row of an inverse bind matrix is not [0, 0, 0, 1]", acc.pointer)
    return Skin(joints, matrices)


def mesh_users(nodes: Iterable[NodeInfo]) -> dict[int, list[int]]:
    """Mesh index -> nodes that show it."""
    users: dict[int, list[int]] = {}
    for node in nodes:
        if node.mesh is not None:
            users.setdefault(node.mesh, []).append(node.index)
    return dict(sorted(users.items()))
