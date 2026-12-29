# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Resolve just the selected WHM's references. All calls into the old tools use private copies."""
from __future__ import annotations

import copy
import re
import struct

import numpy as np
from PIL import Image

from whm_chunks import walk
from whm_read import Reader, WhmModel
from whm_whe import WheFile
import whm_tex
import whm2glb

from sources import animator, require, virtual

IMAGE_LIMIT = 16777216
FORMATS = (".rsh", ".dds", ".tga", ".png")


def chunky(path):
    """Check the framing before handing bytes to the permissive project readers."""
    data = path.read_bytes()
    require(data.startswith(b"Relic Chunky\r\n\x1a\0") and len(data) >= 24,
            f"{path.name}: invalid Relic Chunky header")
    version, = struct.unpack_from("<I", data, 16)
    require(version in (1, 3), f"unsupported Relic Chunky version {version}")
    count = 0

    def check(start, end, depth):
        nonlocal count
        require(depth <= 48 and start <= end, "invalid chunk depth or bounds")
        while start < end:
            count += 1
            require(count <= 150000 and end - start >= 20, "invalid or truncated chunk header")
            typ, cid, _, size, nlen = struct.unpack_from("<4s4siii", data, start)
            offset = start + 20 + nlen
            require(typ in (b"FOLD", b"DATA") and 0 <= nlen <= 4096 and 0 <= size <= end - offset,
                    f"invalid {typ!r}{cid!r} chunk bounds at {start}")
            if typ == b"FOLD":
                check(offset, offset + size, depth + 1)
            if path.suffix in (".rsh", ".wtp") and typ + cid in (b"DATAATTR", b"DATAINFO"):
                if cid == b"ATTR" or path.suffix == ".wtp":
                    w, h = struct.unpack_from("<ii", data, offset + (4 if cid == b"ATTR" else 0))
                    require(0 < w and 0 < h and w * h <= IMAGE_LIMIT, f"invalid image size {w}x{h}")
            start = offset + size

    check(36 if version == 3 else 24, len(data), 0)
    require(count, "empty Relic Chunky file")


def checked_names(values, kind):
    out = {}
    for name in values:
        require(name and name.lower() not in out, f"empty or duplicate {kind} name: {name!r}")
        out[name.lower()] = name
    return out


def finite(*arrays):
    return all(np.isfinite(arr).all() for arr in arrays)


def validate_model(model, *, primary=False):
    require(not model.problems, f"WHM parse errors: {model.problems[:6]}")
    checked_names((b.name for b in model.bones), "bone")
    checked_names(model.anims, "clip")
    require(len(model.bones) <= 4096, "skeleton too large")
    for bone in model.bones:
        require(-1 <= bone.parent < len(model.bones) and bone.parent != bone.idx,
                f"invalid parent on {bone.name}")
        require(finite(bone.world) and np.linalg.norm(bone.quat) > 1e-8,
                f"invalid bind on {bone.name}")
    if not primary:
        return
    require(model.bones and model.slices, "missing source skeleton or mesh")
    require(not any(n["type"] + n["id"] == "DATAMSHR" for n in walk(model.tree)),
            "external mesh reference present, cannot claim complete geometry")
    for marker in model.markers:
        require(finite(marker["rot"], marker["pos"]), "nonfinite marker")
        require(not marker["parent"] or model.bone_by_name(marker["parent"]) is not None,
                f"unknown marker parent {marker['parent']!r}")
    require(len(model.slices) == sum(n["type"] + n["id"] == "FOLDMSLC" for n in walk(model.tree)),
            "missing or ambiguous mesh slice payload")


def get_model(path, primary=False):
    chunky(path)
    model = WhmModel(str(path))
    validate_model(model, primary=primary)
    return model


def coarse_slice(model, fine, node):
    """Decode the embedded second stream that whm_read intentionally skips."""
    if not fine.rsv2:
        return None
    require(fine.rsv2 > 0, "negative coarse vertex count")
    r = Reader(model.b, node["off"] + 13, node["end"])
    for _ in range(r.i32()):
        r.str()
        r.i32()
    nv, fmt = r.i32(), r.i32()
    require(nv == len(fine.pos) and fmt == fine.vtype, "fine stream disagreement")
    r.o += nv * (48 if fmt == 39 else 32)
    num, vtype = r.i32(), r.i32()
    require(num == fine.rsv2 and vtype in (37, 39), "invalid embedded coarse stream")
    lod = copy.copy(fine)
    lod.vtype, lod.rsv2, lod.groups = vtype, 0, []
    lod.pos = r.f32(num * 3).reshape(num, 3)
    lod.bidx = lod.weights = None
    if vtype == 39:
        raw = np.frombuffer(model.b, np.uint8, num * 16, r.o).reshape(num, 16)
        lod.weights = raw[:, :12].copy().view("<f4").astype(float)
        lod.bidx = raw[:, 12:].copy()
        r.o += num * 16
    lod.nrm = r.f32(num * 3).reshape(num, 3)
    lod.uv = r.f32(num * 2).reshape(num, 2)
    require(r.i32() == len(fine.groups), "LOD material count mismatch")
    for group in fine.groups:
        name, size = r.str(), r.i32()
        require(name == group["texture"] and size == group["idx"].size, "LOD material mismatch")
        r.o += size * 2 + 4
        extra = r.i32()
        require(extra == group["extra"] and extra >= 0 and extra % 3 == 0,
                f"bad LOD index count on {fine.name}")
        indices = np.frombuffer(model.b, "<u2", extra, r.o).astype(np.int64)
        r.o += extra * 2 + (4 if extra else 0)
        lod.groups.append({"texture": name, "idx": indices.reshape(-1, 3)})
    require(r.left() == fine.tail_bytes and r.left() >= 0, "LOD stream ran outside its chunk")
    return lod


def meshes(model):
    nodes = [child for node in walk(model.tree) if node["type"] + node["id"] == "FOLDMSLC"
             for child in node["kids"] if child["type"] + child["id"] == "DATADATA"]
    out = {}
    for index, (fine, node) in enumerate(zip(model.slices, nodes, strict=True)):
        for level, slc in enumerate((fine, coarse_slice(model, fine, node))):
            if slc is None:
                continue
            require(slc.tail_bytes >= 0 and len(slc.pos) and finite(slc.pos, slc.nrm, slc.uv),
                    f"bad vertex stream for {slc.name}")
            for group in slc.groups:
                idx = group["idx"]
                require(not idx.size or 0 <= idx.min() <= idx.max() < len(slc.pos),
                        f"out of range triangle on {slc.name}, LOD {level}")
            require(any(len(g["idx"]) for g in slc.groups), f"no triangles for {slc.name}, LOD {level}")
            out[index, level] = slc
    return out


def binding(model, slc):
    """Match whm2glb's per-slice bone numbers by name. No fallback to an invented root."""
    count = len(slc.pos)
    if slc.vtype == 37:
        values = {b for name, _, b in model.slice_table if name.lower() == slc.name.lower()}
        require(len(values) <= 1, f"ambiguous rigid bone for {slc.name}")
        bone = next(iter(values), -1)
        if bone == -1:
            return None
        require(0 <= bone < len(model.bones), f"invalid rigid link {slc.name}")
        j = np.zeros((count, 4), dtype=np.uint16)
        w = np.zeros((count, 4), dtype=np.float32)
        j[:, 0], w[:, 0] = bone, 1
        return j, w
    weights = np.c_[slc.weights, 1.0 - slc.weights.sum(axis=1)]
    require(finite(weights) and weights.min() >= -1e-4 and weights.max() <= 1.0001,
            f"invalid weights on {slc.name}")
    weights = np.clip(weights, 0, 1)
    lut = np.arange(256, dtype=np.int64)
    if slc.skin_bones:
        lut.fill(-1)
        for name, idx in slc.skin_bones:
            bone = model.bone_by_name(name)
            require(0 <= idx < 255 and bone is not None and lut[idx] in (-1, bone.idx),
                    f"unmapped or duplicate skin index {idx} ({name})")
            lut[idx] = bone.idx
    lut[255] = -1
    joints = lut[slc.bidx]
    invalid = (joints < 0) | (joints >= len(model.bones))
    require(not np.any(invalid & (weights > 1e-4)), f"unmapped weighted joint on {slc.name}")
    joints[invalid] = 0
    weights[invalid] = 0
    totals = weights.sum(axis=1, keepdims=True)
    require((totals > 0).all(), f"zero weight vertex on {slc.name}")
    return joints.astype(np.uint16), (weights / totals).astype(np.float32)


def decode_albedo(path):
    if path.suffix == ".rsh":
        chunky(path)
        return whm_tex.read_rsh(str(path))[0]
    with Image.open(path) as image:
        require(image.width * image.height <= IMAGE_LIMIT and image.format in ("PNG", "DDS", "TGA"),
                f"invalid texture {path.name}")
        return image.convert("RGBA")


def textures(model, stage, excluded=None):
    """Resolve active layer before file type, never guess by another directory's basename."""
    shaders = checked_names(model.texture_order, "shader")
    materials = {}
    for ordinal,slc in enumerate(model.slices):
        if ordinal == excluded:continue
        for group in slc.groups:
            name = group["texture"]
            if not len(group["idx"]) and not group["extra"]:
                continue
            if name.lower() in materials:
                continue
            shader = shaders.get(name.lower())
            ref = model.textures[shader] if shader else name
            logical = virtual(ref)
            suffix = next((ext for ext in FORMATS if logical.endswith(ext)), "")
            stem = logical.removesuffix(suffix)
            candidates = [logical] if suffix else [stem + ext for ext in FORMATS]
            albedo = stage.get(candidates, "albedo")
            mask = stage.get([stem + "_default.wtp", stem + ".wtp"], "team_colour", optional=True)
            result = {"shader": name, "reference": ref,
                      "albedo": albedo.relative_to(stage.root).as_posix(), "wtp": None}
            with decode_albedo(albedo) as image:
                result["size"] = list(image.size)
            if mask is not None:
                chunky(mask)
                t = whm_tex.read_wtp(str(mask))
                require(t["size"] and all(x > 0 for x in t["size"]), f"invalid pattern {mask.name}")
                result.update(wtp=mask.relative_to(stage.root).as_posix(), wtp_size=list(t["size"]),
                              layers=sorted(t["layers"]), badge=t["badge"], banner=t["banner"])
            materials[name.lower()] = result
    require(materials, "no textured material groups")
    return materials


def read_string(buf, offset):
    size, = struct.unpack_from("<i", buf, offset)
    stop = offset + 4 + size
    require(0 < size <= 4096 and stop <= len(buf), "bad clip reference length")
    value = buf[offset + 4:stop].rstrip(b"\0")
    require(value and all(c >= 32 for c in value), "bad clip name")
    return value.decode("latin-1"), stop


def external_ref(value, alias=None):
    """Only qualified references are paths. Do not search all WHMs for a common clip name."""
    ref = value.replace("\\", "/")
    match = re.fullmatch(r"(.+?\.whm)(?:[#:/](.+))?", ref, re.I)
    if match:
        target, clip = match.groups()
    elif "#" in ref:
        target, clip = ref.rsplit("#", 1)
    elif ref.lower().startswith(("data/art/ebps/", "art/ebps/", "ebps/races/", "races/")):
        if alias:
            target, clip = ref, alias
        else:
            target, clip = ref.rsplit("/", 1)
    else:
        return None
    require(clip or alias, f"missing external clip name in {value!r}")
    return animator(target) + ".whm", clip or alias


def reference_chunks(model):
    """Recognize bounded length-prefixed model [+ clip] records, reject unknown layouts."""
    result = {}
    owners = {id(child): folder["name"] for folder in walk(model.tree)
              if folder["type"] + folder["id"] == "FOLDANIM" for child in folder["kids"]}
    for node in walk(model.tree):
        tag = node["type"] + node["id"]
        if tag not in ("DATAANIM", "DATAXREF", "DATARANM", "DATAANMR"):
            continue
        name = node["name"] or owners.get(id(node))
        body = model.b[node["off"]:node["end"]]
        first, end = read_string(body, 0)
        clip = None
        if end < len(body):
            clip, end = read_string(body, end)
        require(end == len(body), f"unsupported reference payload on {name!r}")
        target = external_ref(first, clip or name)
        require(target and name and name.lower() not in result, f"ambiguous external reference {name!r}")
        result[name.lower()] = (name, target)
    return result


def whe_references(whe):
    """WHE FOLDANIM v3 -> DATAXREF v1: LP model stem and LP source clip."""
    result = {}
    for folder in walk(whe.tree):
        if folder["type"] + folder["id"] != "FOLDANIM":
            continue
        children = [n for n in folder["kids"] if n["type"] + n["id"] == "DATAXREF"]
        if not children:
            continue
        require(len(children) == 1, f"ambiguous WHE animation {folder['name']!r}")
        node = children[0]
        require((folder["ver"], node["ver"]) == (3, 1), "unsupported WHE FOLDANIM/DATAXREF version")
        body = whe.b[node["off"]:node["end"]]
        require(len(body) >= 8, "truncated WHE DATAXREF")
        stem, pos = read_string(body, 0)
        require(pos + 4 <= len(body), "missing clip in WHE DATAXREF")
        clip, end = read_string(body, pos)
        require(end == len(body), "trailing data in WHE DATAXREF")
        target = animator(stem)
        require(target.startswith("art/ebps/") and not stem.lower().endswith(".whe")
                and "#" not in stem, f"bad WHE animation provider {stem!r}")
        # The containing animation names the local alias. The second field always
        # names the actual animation in the other WHM, even when these names differ.
        name = folder["name"] or node["name"] or clip
        require(name.lower() not in result, f"duplicate WHE animation {name!r}")
        result[name.lower()] = (name, (target + ".whm", clip))
    return result


def read_motions(whe):
    """Read the leading animation name list, excluding the event/condition strings that follow."""
    motions = {}
    folded = set()
    for node in walk(whe.tree):
        if node["type"] + node["id"] != "DATAMTON":
            continue
        name = node["name"]
        require(name and name.lower() not in folded, f"motion collision: {name!r}")
        folded.add(name.lower())
        data = whe.b[node["off"]:node["end"]]
        count, = struct.unpack_from("<i", data, 0)
        require(0 <= count <= 1024, f"unsupported motion layout: {name}")
        refs, pos = [], 4
        for _ in range(count):
            value, pos = read_string(data, pos)
            refs.append(value)
        motions[name] = refs
    require(motions, "no decodable WHE motions")
    return motions


def validate_clip(model, clip, name):
    require(1 <= clip["frames"] <= 12000 and np.isfinite(clip["duration"])
            and (clip["duration"] > 0 or clip["frames"] == 1 and clip["duration"] == 0),
            f"invalid original frame count or duration: {name!r}")
    known = {b.name.lower() for b in model.bones}
    tracks = 0
    for bone, pair in clip["bones"].items():
        for i, keys in enumerate(pair):
            if len(keys):
                tracks += 1
                require(bone in known, f"{name}: unknown animated bone {bone!r}")
                require(finite(keys) and 0 <= keys[0, 0] <= keys[-1, 0] <= 1
                        and np.all(np.diff(keys[:, 0]) >= 0), f"{name}: invalid bone key times")
                if i:
                    require(np.all(np.linalg.norm(keys[:, 1:], axis=1) > 1e-8), f"{name}: zero quaternion")
    for keys in clip["vis"].values():
        if len(keys):
            tracks += 1
            require(finite(keys) and 0 <= keys[0, 0] <= keys[-1, 0] <= 1
                    and np.all(np.diff(keys[:, 0]) >= 0), f"{name}: invalid visibility keys")
    require(tracks, f"{name!r} has no usable keys")


class ClipBank:
    """Follow explicit cross-model references, never retarget or borrow a similar mesh."""
    def __init__(self, model, path, stage, unit):
        self.adapter = None
        self.fit_notes = {}
        self.stage = stage
        self.primary, self.path = model, path
        self.loaded = {path: model}
        self.refs = {path: reference_chunks(model)}
        self.whe_refs = {}
        self.info = {}
        self.data = {}
        self.mapped = {}
        self.config = {}
        for name, desc in unit.get("clips", {}).items():
            self.config[name.lower()] = (name, (animator(desc["model"]) + ".whm", desc["clip"]))

    def include_whe(self, whe):
        """Attach declarations before resolving any local clip or WHE motion."""
        incoming = whe_references(whe)
        refs = self.refs[self.path]
        for key, (name, target) in incoming.items():
            if key in refs:
                require(refs[key][1] == target, f"conflicting WHM/WHE references for {name!r}")
            require(self.primary.find_anim(name) not in self.primary.anim_data,
                    f"WHE reference conflicts with embedded clip {name!r}")
        self.whe_refs = incoming
        refs.update(incoming)

    def resolve(self, model_path, name, chain=()):
        pair = model_path, name.lower()
        require(pair not in chain and len(chain) < 16, f"external clip cycle or excess depth: {pair}")
        if model_path not in self.loaded:
            require(len(self.loaded) < 32, "too many external animation sources")
            source = self.stage.get([model_path], "external_clips")
            self.loaded[model_path] = get_model(source)
            self.refs[model_path] = reference_chunks(self.loaded[model_path])
        provider = self.loaded[model_path]
        ref = self.refs[model_path].get(name.lower())
        override = self.config.get(name.lower()) if model_path == self.path else None
        literal = provider.find_anim(name)
        if literal in provider.anim_data:
            require(not ref and not override, f"external clip conflicts with embedded clip {name!r}")
            data = provider.anim_data[literal]
            if model_path != self.path and provider.bones and self.adapter is not None:
                import target_profiles as tp
                require(chain and len(chain)==1 and chain[0][1] in self.whe_refs,
                        "only direct WHE references can use a fitted profile")
                data,note = tp.adapt(self.adapter,model_path,self.stage.files[model_path]["sha256"],
                                     self.primary,provider,literal,data,chain[0][1])
                self.fit_notes[chain[0][1]]=note
                return data,model_path,literal,(*chain,pair)
            if model_path != self.path and provider.bones:
                for bone, tracks in data["bones"].items():
                    if not any(len(stream) for stream in tracks):
                        continue
                    base = self.primary.bone_by_name(bone)
                    other = provider.bone_by_name(bone)
                    require(base and other, f"{name}: incompatible external bone {bone}")
                    while True:
                        require(base.name.lower() == other.name.lower()
                                and (base.parent < 0) == (other.parent < 0)
                                and np.allclose(base.local, other.local, atol=1e-5, rtol=0),
                                f"{name}: incompatible external bind for {bone}")
                        if base.parent < 0:
                            break
                        base = self.primary.bones[base.parent]
                        other = provider.bones[other.parent]
            return data, model_path, literal, (*chain, pair)
        if ref and override:
            require(ref[1] == override[1], f"clip mapping conflicts with source for {name!r}")
        path_clip = (ref or override or (None, None))[1] or external_ref(name)
        require(path_clip, f"unresolved clip {name!r} in {model_path}. Supply its exact external mapping.")
        return self.resolve(*path_clip, (*chain, pair))

    def add(self, name):
        if name.lower() in self.mapped:
            return self.mapped[name.lower()]
        data, path, literal, chain = self.resolve(self.path, name)
        validate_clip(self.primary, data, name)
        self.data[name] = data
        self.mapped[name.lower()] = name
        self.info[name] = {
            "source": path, "sha256": self.stage.files[path]["sha256"], "source_clip": literal,
            "chain": chain, "frames": data["frames"], "seconds": data["duration"],
            "animated_bones": sorted(k for k, streams in data["bones"].items() if any(map(len, streams))),
            "visibility": {k: v.tolist() for k, v in data["vis"].items() if len(v)}
        }
        if name.lower() in self.fit_notes:
            self.info[name]["bind_transfer"] = self.fit_notes[name.lower()]
        if name.lower() in self.whe_refs:
            _, (provider, source_clip) = self.whe_refs[name.lower()]
            self.info[name]["whe_xref"] = {"model": provider, "clip": source_clip}
        return name

    def collect(self, whe, unit):
        self.include_whe(whe)
        for name in self.primary.anims:
            self.add(name)
        for name, _ in list(self.refs[self.path].values()) + list(self.config.values()):
            self.add(name)
        for name in unit.get("require_clips", []):
            self.add(name)
        motions = {m: [self.add(a) for a in refs] for m, refs in read_motions(whe).items()}
        require(self.data, "no resolved clips")
        require(sum(d["frames"] * len(d["bones"]) for d in self.data.values()) <= 8000000,
                "clip sample budget exceeded")
        return motions


class Visibility(WheFile):
    """Use the WHE reader's branches but bound fan-out and reject bad graph links."""
    def __init__(self, whe, motions):
        self.actions = whe.actions
        self.motions = motions

    def resolve(self, action="default", true_conds=(), _depth=0):
        seen, active = {}, set()

        def visit(name):
            require(name not in active and len(active) < 100, f"WHE subaction cycle near {name}")
            if name in seen:
                return
            require(name in self.actions, f"unknown WHE subaction {name}")
            active.add(name)
            motions, subs = self.actions[name]
            seen[name] = self._choose(motions, set(true_conds))
            for motion in seen[name]:
                require(motion in self.motions, f"unknown WHE motion {motion}")
            for sub in self._choose(subs, set(true_conds)):
                visit(sub)
            active.remove(name)

        if action in self.actions:
            visit(action)
        return seen


class Asset:
    """In-memory view of one resolved pair, shared by staging, export and offline comparisons."""
    def __init__(self, stage, unit, selected, *, adapted=False):
        self.stage, self.unit = stage, unit
        selected_paths = {role: stage.put(item.entry, role, item.shadowed, item.data)
                          for role, item in selected.items()}
        self.model = get_model(selected_paths["whm"], primary=True)
        chunky(selected_paths["whe"])
        whe = WheFile(str(selected_paths["whe"]))
        require(not whe.problems, f"WHE parse errors: {whe.problems[:6]}")
        self.meshes = meshes(self.model)
        self.bindings = {k: binding(self.model, v) for k, v in self.meshes.items()}
        self.bank = ClipBank(self.model, selected["whm"].entry.path, stage, unit)
        self.excluded = None
        if adapted:
            import target_profiles as tp
            identity = tp.identify(unit,selected_paths)
            if identity == tp.TRYGON:
                self.excluded = tp.control(self.model,stage,self.meshes,self.bindings)
                omit = (self.excluded["slice"],0)
                del self.meshes[omit]
                del self.bindings[omit]
            if identity in tp.EXPECTED:
                self.bank.adapter = identity
        self.motions = self.bank.collect(whe, unit)
        if self.bank.adapter is not None:
            require(set(self.bank.fit_notes)==tp.EXPECTED[self.bank.adapter],"expected reference set changed")
        # Only the in-memory animation dictionary changes. Original bytes and tracks stay intact.
        self.model.anims = list(self.bank.data)
        self.model.anim_data = self.bank.data
        self.actions = whe.actions
        view = Visibility(whe, self.motions)
        self.default = view.default_state(self.model.anims)
        self.visible, self.rule = whm2glb.W2.pick_visibility(self.model, view, None)
        self.materials = textures(self.model,stage,self.excluded["slice"] if self.excluded else None)

    def describe(self):
        m = self.model
        meshes_info = []
        for (i, level), slc in self.meshes.items():
            meshes_info.append({"slice": i, "name": slc.name, "lod": level, "vertices": len(slc.pos),
                                "triangles": sum(len(g["idx"]) for g in slc.groups),
                                "materials": [g["texture"] for g in slc.groups if len(g["idx"])],
                                "bound": self.bindings[i, level] is not None,
                                "visible_at_default": slc.name in self.visible})
        return {
            **({"excluded_control":self.excluded} if self.excluded else {}),
            "slices": meshes_info, "visibility_rule": self.rule, "default_state": self.default,
            "actions": self.actions, "motions": self.motions, "clips": self.bank.info,
            "materials": self.materials,
            "bones": [{"name": b.name, "parent": b.parent, "position": b.pos.tolist(),
                       "quaternion_xyzw": b.quat.tolist(), "bind_world": b.world.tolist()} for b in m.bones],
            "markers": [{"name": k["name"], "parent": k["parent"], "position": k["pos"].tolist(),
                         "rotation": k["rot"].tolist()} for k in m.markers],
            "coordinates": "Raw WHM coordinates above. GLB mirrors X, reverses winding and keeps source scale.",
            "review_gaps": [
                "WHE conditions, visibility tracks, FX and gameplay require local review.",
                "Marker axes are stored as read. Confirm orientation in the owner tools.",
                "No surface detail fitted, no collision or live game test."
            ]
        }
