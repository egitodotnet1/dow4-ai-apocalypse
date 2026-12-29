# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Use the repository GLB writer and axis convention, retaining every source slice and bone."""
from __future__ import annotations

import numpy as np
from PIL import Image

import whm2glb
import whm_tex

from relic_data import decode_albedo
from sources import require

FLIP = np.array([-1., 1., 1.])
QFLIP = np.array([1., -1., -1., 1.])


def sample(keys, t, rotation=False):
    """Vectorized equivalent of the project's posed_world at source frame times."""
    if len(keys) == 1:
        values = np.broadcast_to(keys[0, 1:], (len(t), keys.shape[1] - 1)).copy()
    else:
        i = np.clip(np.searchsorted(keys[:, 0], t, side="left"), 1, len(keys) - 1)
        a, b = keys[i - 1, 1:], keys[i, 1:].copy()
        if rotation:
            b[np.sum(a * b, axis=1) < 0] *= -1
        delta = keys[i, 0] - keys[i - 1, 0]
        ratio = np.divide(t - keys[i - 1, 0], delta, out=np.zeros_like(t), where=delta > 0)
        ratio = np.clip(ratio, 0, 1)[:, None]
        values = a * (1 - ratio) + b * ratio
        values[t > keys[-1, 0]] = keys[-1, 1:]
        values[t <= keys[0, 0]] = keys[0, 1:]
    if rotation:
        lengths = np.linalg.norm(values, axis=1, keepdims=True)
        require((lengths > 1e-8).all(), "zero-length sampled quaternion")
        values /= lengths
        # q and -q describe the same rotation. Keep signs continuous for glTF viewers.
        negative = np.sum(values[1:] * values[:-1], axis=1) < 0
        values[1:] *= np.cumprod(np.where(negative, -1., 1.))[:, None]
    return values


def add_materials(glb, asset):
    directory = asset.stage.root / "textures"
    directory.mkdir()
    slots = {}
    for k, desc in asset.materials.items():
        index = len(slots)
        slots[k] = index
        name = desc["shader"]
        with decode_albedo(asset.stage.root / desc["albedo"]) as image:
            image.save(directory / f"{index:03d}_albedo.png")
            pbr = {"metallicFactor": 0.1, "roughnessFactor": 0.7,
                   "baseColorTexture": {"index": glb.image(image, name)}}
            mat = {"name": name, "pbrMetallicRoughness": pbr,
                   "extras": {"source": desc["albedo"], "teamColour": desc["wtp"]}}
            if (np.asarray(image)[..., 3] < 128).mean() > 0.001:
                mat["alphaMode"] = "BLEND"
            glb.g["materials"].append(mat)
        if desc["wtp"]:
            pattern = whm_tex.read_wtp(str(asset.stage.root / desc["wtp"]))
            for layer, mask in sorted(pattern["layers"].items()):
                Image.fromarray(mask).save(directory / f"{index:03d}_layer_{layer}.png")
            if pattern["dirt"] is not None:
                pattern["dirt"].save(directory / f"{index:03d}_dirt.png")
    return slots


def add_rig(glb, asset):
    g, model = glb.g, asset.model
    parents = []
    inverse_bind = []
    for bone in model.bones:
        local = whm2glb.S @ bone.local @ whm2glb.S
        t, q, _ = whm2glb.decompose(local)
        g["nodes"].append({"name": bone.name, "translation": t.tolist(), "rotation": q.tolist(),
                           "extras": {"whmBone": bone.idx}})
        inverse_bind.append(np.linalg.inv(whm2glb.S @ bone.world @ whm2glb.S).T)
    for b in model.bones:
        if b.parent < 0:
            parents.append(b.idx)
        else:
            g["nodes"][b.parent].setdefault("children", []).append(b.idx)
    require(parents, "no root bone")
    if any(v is not None for v in asset.bindings.values()):
        skin = {"name": asset.unit["id"], "joints": list(range(len(model.bones))),
                "inverseBindMatrices": glb.acc(np.asarray(inverse_bind, "<f4").reshape(-1, 16), 5126, "MAT4")}
        if len(parents) == 1:
            skin["skeleton"] = parents[0]
        g["skins"].append(skin)
    for i, marker in enumerate(model.markers):
        node = len(g["nodes"])
        mat = np.eye(4)
        mat[:3, :3], mat[:3, 3] = marker["rot"], marker["pos"]
        mirrored = whm2glb.S @ mat @ whm2glb.S
        g["nodes"].append({"name": marker["name"], "matrix": mirrored.T.flatten().tolist(),
                           "extras": {"whmMarker": i, "rotationConvention": "raw rows"}})
        if marker["parent"]:
            p = model.bone_by_name(marker["parent"]).idx
            g["nodes"][p].setdefault("children", []).append(node)
        else:
            parents.append(node)
    return parents


def add_meshes(glb, asset, roots, slots):
    g = glb.g
    visible, fine, coarse = [], [], []
    for (i, lod), slc in asset.meshes.items():
        attrs = {
            "POSITION": glb.acc((slc.pos * FLIP).astype("<f4"), 5126, "VEC3", 34962, minmax=True),
            "NORMAL": glb.acc((slc.nrm * FLIP).astype("<f4"), 5126, "VEC3", 34962),
            "TEXCOORD_0": glb.acc(slc.uv.astype("<f4"), 5126, "VEC2", 34962)
        }
        binding = asset.bindings[i, lod]
        node = {"name": slc.name, "mesh": len(g["meshes"]), "extras": {"whmSlice": i, "lod": lod}}
        if binding is not None:
            j, w = binding
            attrs["JOINTS_0"] = glb.acc(j.astype("<u2"), 5123, "VEC4", 34962)
            attrs["WEIGHTS_0"] = glb.acc(w.astype("<f4"), 5126, "VEC4", 34962)
            node["skin"] = 0
        prims = []
        for group in slc.groups:
            if not len(group["idx"]):
                continue
            indices = group["idx"][:, ::-1].reshape(-1).astype("<u4")
            prims.append({"attributes": attrs, "indices": glb.acc(indices, 5125, "SCALAR", 34963),
                          "material": slots[group["texture"].lower()]})
        g["meshes"].append({"name": slc.name, "primitives": prims})
        node_index = len(g["nodes"])
        (coarse if lod else fine).append(node_index)
        if not lod and slc.name in asset.visible:
            visible.append(node_index)
        g["nodes"].append(node)
    g["scenes"] = [{"name": "Default visibility", "nodes": roots + visible}]
    if fine != visible:
        g["scenes"].append({"name": "All source slices", "nodes": roots + fine})
    if coarse:
        g["scenes"].append({"name": "Embedded coarse slices only", "nodes": roots + coarse})


def add_animations(glb, asset):
    for name, clip in asset.bank.data.items():
        frames, duration = clip["frames"], clip["duration"]
        grid = np.arange(frames, dtype=float) / max(frames - 1, 1)
        times = (grid * duration).astype("<f4")
        require(np.all(np.diff(times) > 0), f"collapsed times in {name}")
        anim = {"name": name, "channels": [], "samplers": [],
                "extras": {"frames": frames, "duration": duration, "source": asset.bank.info[name]["source"]}}
        input_idx = None
        for bone in asset.model.bones:
            tracks = clip["bones"].get(bone.name.lower())
            if tracks is None:
                continue
            for rot, keys in enumerate(tracks):
                if not len(keys):
                    continue
                if input_idx is None:
                    input_idx = glb.acc(times[:, None], 5126, "SCALAR", minmax=True)
                values = sample(keys, grid, bool(rot)) * (QFLIP if rot else FLIP)
                channel = "rotation" if rot else "translation"
                anim["channels"].append({"sampler": len(anim["samplers"]),
                                         "target": {"node": bone.idx, "path": channel}})
                anim["samplers"].append({"input": input_idx, "interpolation": "LINEAR",
                                         "output": glb.acc(values.astype("<f4"), 5126,
                                                           "VEC4" if rot else "VEC3")})
        # Visibility-only clips are retained in the sidecar, never replaced with invented poses.
        if anim["channels"]:
            glb.g.setdefault("animations", []).append(anim)


def export_glb(asset, path):
    glb = whm2glb.GLB()
    glb.g["asset"].update(generator="AIA CloudImports / DoW4-UA-Port whm2glb",
                          extras={"entity": asset.unit["id"], "animator": asset.unit["animator"],
                                  "receipt": "manifest.json", "sourceDetails": "model.json",
                                  "notices": "../Notices/"})
    slots = add_materials(glb, asset)
    roots = add_rig(glb, asset)
    add_meshes(glb, asset, roots, slots)
    add_animations(glb, asset)
    glb.save(path)
