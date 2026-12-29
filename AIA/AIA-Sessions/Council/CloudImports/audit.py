# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Read the written GLB back. Compare original triangles, bind, markers and matched frames."""
from __future__ import annotations

from io import BytesIO
import json
import struct

import numpy as np
from PIL import Image
from whm_read import quat_to_mat

from relic_data import decode_albedo
from sources import require

MIRROR = np.diag([-1., 1., 1., 1.])


class Glb:
    """Reader for the packed accessors produced here, intentionally not a general glTF loader."""
    def __init__(self, path):
        data = path.read_bytes()
        magic, version, length, js_size, chunk = struct.unpack_from("<4sIII4s", data)
        require((magic, version, length, chunk) == (b"glTF", 2, len(data), b"JSON"), "invalid GLB header")
        end = 20 + js_size
        self.g = json.loads(data[20:end])
        bin_size, tag = struct.unpack_from("<I4s", data, end)
        self.bin = memoryview(data)[end + 8:]
        require(tag == b"BIN\0" and len(self.bin) == bin_size and
                0 <= bin_size - self.g["buffers"][0]["byteLength"] <= 3, "invalid GLB binary chunk")
        self.parents = {}
        for i, node in enumerate(self.g["nodes"]):
            for child in node.get("children", ()):
                require(0 <= child < len(self.g["nodes"]) and child not in self.parents, "bad node hierarchy")
                self.parents[child] = i

    def view(self, i):
        require(0 <= i < len(self.g["bufferViews"]), "invalid GLB view")
        bv = self.g["bufferViews"][i]
        off, size = bv.get("byteOffset", 0), bv["byteLength"]
        require(bv["buffer"] == 0 and 0 <= off and 0 < size <= len(self.bin) - off, "GLB view out of bounds")
        return self.bin[off:off + size]

    def array(self, i):
        require(0 <= i < len(self.g["accessors"]), "invalid accessor")
        a = self.g["accessors"][i]
        dtype = {5126: "<f4", 5125: "<u4", 5123: "<u2"}[a["componentType"]]
        columns = {"VEC4": 4, "VEC3": 3, "VEC2": 2, "SCALAR": 1, "MAT4": 16}[a["type"]]
        arr = np.frombuffer(self.view(a["bufferView"]), dtype).reshape(a["count"], columns)
        require(np.isfinite(arr).all(), "nonfinite GLB accessor")
        return arr

    def world(self, model, channels, frame):
        worlds = [None] * len(model.bones)

        def compute(i):
            if worlds[i] is None:
                node = self.g["nodes"][i]
                t, q = node["translation"], node["rotation"]
                if (i, "translation") in channels:
                    t = channels[i, "translation"][frame]
                if (i, "rotation") in channels:
                    q = channels[i, "rotation"][frame]
                require(abs(np.linalg.norm(q) - 1.) < 2e-5, "non-unit rotation")
                local = np.eye(4)
                local[:3, :3] = quat_to_mat(np.asarray(q, dtype=float))
                local[:3, 3] = t
                worlds[i] = compute(self.parents[i]) @ local if i in self.parents else local
            return worlds[i]

        return np.stack([compute(i) for i in range(len(worlds))])


def max_diff(a, b, label, limit=0.0005):
    require(a.shape == b.shape, f"shape mismatch in {label}")
    value = float(np.abs(a - b).max(initial=0))
    require(np.isfinite(value) and value <= limit, f"{label}: maximum absolute error {value} > {limit}")
    return value


def deform(pos, binding, transforms):
    if binding is None:
        return pos
    j, w = binding
    points = np.c_[pos, np.ones(len(pos))]
    out = np.zeros_like(pos, dtype=float)
    for k in range(4):
        nz = w[:, k] > 0
        if nz.any():
            out[nz] += w[nz, k, None] * np.einsum("nij,nj->ni", transforms[j[nz, k], :3], points[nz])
    return out


def inspect_meshes(glb, asset):
    g = glb.g
    records = {}
    totals = {}
    axis = np.array([-1., 1., 1.])
    for ni, node in enumerate(g["nodes"]):
        if "mesh" not in node:
            continue
        i, lod = node["extras"]["whmSlice"], node["extras"]["lod"]
        slc = asset.meshes[i, lod]
        require((i, lod) not in records and node["name"] == slc.name and ni not in glb.parents,
                "incorrect slice or parent")
        require(not {"matrix", "translation", "rotation", "scale"}.intersection(node), "unexpected mesh transform")
        groups = [x for x in slc.groups if len(x["idx"])]
        prims = g["meshes"][node["mesh"]]["primitives"]
        require(len(prims) == len(groups), "lost material groups")
        attrs = prims[0]["attributes"]
        for group, pr in zip(groups, prims):
            require(pr["attributes"] == attrs and pr.get("mode", 4) == 4, "wrong mesh topology")
            indices = glb.array(pr["indices"]).reshape(-1, 3)
            require(np.array_equal(group["idx"], indices[:, ::-1]), "triangle indices or winding changed")
            require(g["materials"][pr["material"]]["name"].lower() == group["texture"].lower(),
                    "material slot changed")
        pos = glb.array(attrs["POSITION"])
        require(np.array_equal(pos, slc.pos * axis) and
                np.array_equal(glb.array(attrs["NORMAL"]), slc.nrm * axis) and
                np.array_equal(glb.array(attrs["TEXCOORD_0"]), slc.uv), "vertex stream changed")
        source_binding = asset.bindings[i, lod]
        actual = None
        if source_binding is not None:
            j, w = glb.array(attrs["JOINTS_0"]), glb.array(attrs["WEIGHTS_0"])
            require(node.get("skin") == 0 and np.array_equal(j, source_binding[0])
                    and np.array_equal(w, source_binding[1]) and np.allclose(w.sum(1), 1., atol=2e-6),
                    "skin weights or joint indices changed")
            actual = (j, w)
        else:
            require("skin" not in node, "unexpected rigid binding")
        records[i, lod] = slc, source_binding, pos, actual
        stats = totals.setdefault(str(lod), {"slices": 0, "vertices": 0, "triangles": 0, "max_vertex_error": 0.})
        stats["slices"] += 1
        stats["vertices"] += len(pos)
        stats["triangles"] += sum(len(x["idx"]) for x in groups)
        require(any(ni in s["nodes"] for s in g["scenes"]), "unreachable slice")
        require((ni in g["scenes"][g["scene"]]["nodes"]) == (lod == 0 and slc.name in asset.visible),
                "wrong default visibility")
    require(set(records) == set(asset.meshes), "missing slices or LODs")
    return records, totals


def inspect_rig(glb, asset):
    g, model = glb.g, asset.model
    for b in model.bones:
        node = g["nodes"][b.idx]
        require(node["name"] == b.name and glb.parents.get(b.idx, -1) == b.parent,
                f"lost bone or wrong parent: {b.name}")
    world = glb.world(model, {}, 0)
    expected = np.stack([b.world for b in model.bones])
    bind_error = max_diff(world, MIRROR @ expected @ MIRROR, "bind", 1e-5)
    source_inverse = np.linalg.inv(expected)
    if "skins" in g:
        skin = g["skins"][0]
        require(skin["joints"] == list(range(len(model.bones))), "wrong joint order")
        inverse = glb.array(skin["inverseBindMatrices"]).astype(float).reshape(-1, 4, 4).transpose(0, 2, 1)
        bind_error = max(bind_error, max_diff(world @ inverse, np.broadcast_to(np.eye(4), world.shape),
                                              "bind × inverse bind", 1e-4))
    else:
        inverse = np.linalg.inv(world)
    markers = [(i, nd) for i, nd in enumerate(g["nodes"]) if "whmMarker" in nd.get("extras", {})]
    require(len(markers) == len(model.markers), "lost markers")
    local_markers = []
    for (i, nd), marker in zip(markers, model.markers):
        parent = model.bone_by_name(marker["parent"]) if marker["parent"] else None
        require(nd["name"] == marker["name"] and glb.parents.get(i) == (parent.idx if parent else None),
                "marker name or parent changed")
        source = np.eye(4)
        source[:3, :3], source[:3, 3] = marker["rot"], marker["pos"]
        actual = np.asarray(nd["matrix"]).reshape(4, 4).T
        max_diff(actual, MIRROR @ source @ MIRROR, "marker", 1e-6)
        if parent is not None:
            local_markers.append((parent.idx, source, actual))
    return bind_error, source_inverse, inverse, local_markers


def read_channels(glb, model, name, anim):
    clip = model.anim_data[name]
    expected = {(model.bone_by_name(b).idx, channel) for b, tracks in clip["bones"].items()
                for channel, keys in zip(("translation", "rotation"), tracks) if len(keys)}
    grid = np.arange(clip["frames"]) / max(clip["frames"] - 1, 1)
    times = (grid * clip["duration"]).astype("<f4")
    result = {}
    for ch in anim["channels"]:
        key = ch["target"]["node"], ch["target"]["path"]
        sampler = anim["samplers"][ch["sampler"]]
        require(key not in result and sampler["interpolation"] == "LINEAR", "bad animation channel")
        require(np.array_equal(glb.array(sampler["input"]).ravel(), times), f"frame times changed: {name}")
        result[key] = glb.array(sampler["output"])
        require(len(result[key]) == len(times), f"frame count changed: {name}")
    require(expected == result.keys(), f"missing channels: {name}")
    return result


def compare(asset, path, all_frames=False):
    glb = Glb(path)
    g, model = glb.g, asset.model
    require(len(g["materials"]) == len(asset.materials), "material count changed")
    for i, desc in enumerate(asset.materials.values()):
        slot = g["materials"][i]["pbrMetallicRoughness"]["baseColorTexture"]["index"]
        image = g["images"][g["textures"][slot]["source"]]
        with Image.open(BytesIO(glb.view(image["bufferView"]))) as stored, \
                decode_albedo(asset.stage.root / desc["albedo"]) as original:
            require(np.array_equal(np.asarray(stored), np.asarray(original)), "GLB albedo changed")
    records, totals = inspect_meshes(glb, asset)
    bind_error, source_inverse, inverse, local_markers = inspect_rig(glb, asset)
    animations = {a["name"]: a for a in g.get("animations", [])}
    want = {name for name, meta in asset.bank.info.items() if meta["animated_bones"]}
    require(want == animations.keys() and len(animations) == len(g.get("animations", [])),
            "lost or duplicate skeletal animation")
    matched = {}
    for name, animation in animations.items():
        channels = read_channels(glb, model, name, animation)
        n = model.anim_data[name]["frames"]
        frames = list(range(n)) if all_frames else sorted({0, (n - 1) // 2, n - 1})
        joint_error = vertex_error = marker_error = 0.
        for frame in frames:
            label = f"{name}, frame {frame}"
            target = glb.world(model, channels, frame)
            # Independent original implementation, sampled at the very same frame index.
            original = np.stack(model.posed_world(name, frame / max(1, n - 1)))
            joint_error = max(joint_error, max_diff(target, MIRROR @ original @ MIRROR, label))
            for parent, src_marker, dst_marker in local_markers:
                ref = MIRROR @ original[parent] @ src_marker @ MIRROR
                marker_error = max(marker_error, max_diff(target[parent] @ dst_marker, ref, label + " marker"))
            a, b = original @ source_inverse, target @ inverse
            for (_, lod), (slc, src_binding, pos, binding) in records.items():
                src = deform(slc.pos, src_binding, a)
                dst = deform(pos, binding, b)
                src[:, 0] *= -1
                error = max_diff(dst, src, f"{label}, {slc.name}, LOD {lod}")
                stats = totals[str(lod)]
                stats["max_vertex_error"] = max(stats["max_vertex_error"], error)
                vertex_error = max(vertex_error, error)
        matched[name] = {"frames": frames, "max_joint_error": joint_error, "max_vertex_error": vertex_error,
                         "max_marker_error": marker_error if local_markers else None}
    return {"bind_max_error": bind_error, "lod": totals, "matched": matched,
            "visibility_only": sorted(set(model.anims) - want), "markers": len(model.markers),
            "bones": len(model.bones), "mode": "all" if all_frames else "first/middle/last",
            "frame_tolerance": 0.0005, "live_check": "not run"}
