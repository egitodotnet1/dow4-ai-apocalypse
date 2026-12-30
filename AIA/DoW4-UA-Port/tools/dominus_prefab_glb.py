"""Read-only: assemble each Dominus Titan prefab (MP_Warhound, MP_Reaver, MP_Warlord, MP_Banelord ...) into one .glb:
the full Transform hierarchy (every joint / mount / anchor as a glTF node with its local transform) and every MeshFilter or
SkinnedMeshRenderer mesh placed on its node (rigid, bind pose), with base-colour textures. Unity left-handed -> glTF:
positions (-x, y, z), rotations (x, -y, -z, w), triangle winding flipped. No animation (Unity 5.6 muscle clips: use AssetRipper).
Usage: python -I dominus_prefab_glb.py [OUTDIR]"""
import io
import json
import re
import struct
import sys
from pathlib import Path

import numpy as np
import UnityPy

GAME = Path.cwd() / 'Dominus_Data'
OUT = Path(sys.argv[1]) if len(sys.argv)>1 else Path.cwd()/'prefabs'
ROOTS = ("MP_Warhound", "MP_Warhound 2", "MP_Reaver", "MP_Reaver2", "MP_Warlord", "MP_Warlord2", "GEN_WARLORD", "MP_Banelord")
OUT.mkdir(parents=True, exist_ok=True)
safe = lambda s: re.sub(r"[^A-Za-z0-9_.-]+", "_", s).strip("_") or "unnamed"

env = UnityPy.load(*[str(p) for p in sorted(GAME.iterdir()) if p.is_file() and (p.suffix == ".assets" or re.fullmatch(r"level\d+", p.name))])
SKIP_MAT = re.compile(r"(?i)void shield|holographic|shield bubble")
S3 = np.diag([-1.0, 1.0, 1.0])
S4 = np.diag([-1.0, 1.0, 1.0, 1.0])


def m44(m):
    return np.array([[getattr(m, f"e{r}{c}") for c in range(4)] for r in range(4)], np.float64)


def skinned_arrays(mesh):
    """(P, N, T, subs, joints[n,4], weights[n,4], bindposes[k,4,4]) in glTF space, or None."""
    from UnityPy.helpers.MeshHelper import MeshHandler
    h = MeshHandler(mesh)
    h.process()
    P = np.array(h.m_Vertices, np.float32).reshape(-1, 3) @ S3.astype(np.float32)
    N = np.array(h.m_Normals, np.float32).reshape(-1, 3) @ S3.astype(np.float32) if h.m_Normals else None
    T = np.array(h.m_UV0, np.float32).reshape(-1, 2) if h.m_UV0 else None
    if T is not None:
        T[:, 1] = 1.0 - T[:, 1]
    subs = [np.array([[a, c, b] for a, b, c in tri], np.uint32).reshape(-1) for tri in h.get_triangles()]
    J = W = None
    if h.m_BoneIndices and h.m_BoneWeights:
        J = np.array(h.m_BoneIndices, np.float32).reshape(-1, 4)
        W = np.array(h.m_BoneWeights, np.float32).reshape(-1, 4)
        s = W.sum(1, keepdims=True)
        W = np.where(s > 0, W / np.maximum(s, 1e-9), np.array([1, 0, 0, 0], np.float32))
    B = np.array([S4 @ m44(b) @ S4 for b in mesh.m_BindPose], np.float32)
    return P, N, T, subs, J, W, B
roots = {}
for o in env.objects:
    if o.type.name == "Transform":
        t = o.read()
        if (not t.m_Father or t.m_Father.path_id == 0):
            go = t.m_GameObject.read()
            if go.m_Name in ROOTS:
                roots.setdefault(go.m_Name, t)


def obj_mesh(mesh):
    """(positions, normals, uvs, [index arrays per submesh]) from UnityPy's OBJ export (already converted to right-handed)."""
    v, vt, vn, groups = [], [], [], []
    cur = None
    for line in mesh.export().splitlines():
        if line.startswith("v "):
            v.append([float(x) for x in line.split()[1:4]])
        elif line.startswith("vt "):
            vt.append([float(x) for x in line.split()[1:3]])
        elif line.startswith("vn "):
            vn.append([float(x) for x in line.split()[1:4]])
        elif line.startswith(("g ", "usemtl")):
            cur = []
            groups.append(cur)
        elif line.startswith("f "):
            if cur is None:
                cur = []
                groups.append(cur)
            cur.append([int(p.split("/")[0]) - 1 for p in line.split()[1:4]])
    P = np.array(v, np.float32)
    N = np.array(vn, np.float32) if len(vn) == len(v) else None
    T = np.array(vt, np.float32) if len(vt) == len(v) else None
    if T is not None:
        T[:, 1] = 1.0 - T[:, 1]                         # glTF UV origin is top-left
    subs = [np.array(g, np.uint32).reshape(-1) for g in groups if g]
    return P, N, T, subs


class Glb:
    def __init__(self):
        self.bin = bytearray()
        self.j = {"asset": {"version": "2.0", "generator": "dominus_prefab_glb.py"}, "scenes": [{"nodes": [0]}], "scene": 0,
                  "nodes": [], "meshes": [], "accessors": [], "bufferViews": [], "materials": [], "textures": [], "images": [],
                  "samplers": [{"magFilter": 9729, "minFilter": 9987}]}
        self.mat_ids, self.img_ids = {}, {}

    def view(self, data, target=None):
        while len(self.bin) % 4:
            self.bin.append(0)
        off = len(self.bin)
        self.bin += data
        bv = {"buffer": 0, "byteOffset": off, "byteLength": len(data)}
        if target:
            bv["target"] = target
        self.j["bufferViews"].append(bv)
        return len(self.j["bufferViews"]) - 1

    def acc(self, arr, typ, target):
        ctype = 5125 if arr.dtype == np.uint32 else 5126
        a = {"bufferView": self.view(arr.tobytes(), target), "componentType": ctype, "count": int(arr.shape[0]) if arr.ndim > 1 else int(arr.size), "type": typ}
        if typ == "VEC3" and ctype == 5126:
            a["min"], a["max"] = arr.min(0).tolist(), arr.max(0).tolist()
        self.j["accessors"].append(a)
        return len(self.j["accessors"]) - 1

    def acc_joints(self, J):
        arr = J.astype(np.uint16)
        a = {"bufferView": self.view(arr.tobytes(), 34962), "componentType": 5123, "count": int(arr.shape[0]), "type": "VEC4"}
        self.j["accessors"].append(a)
        return len(self.j["accessors"]) - 1

    def material(self, mat):
        if mat is None:
            return None
        key = mat.path_id
        if key in self.mat_ids:
            return self.mat_ids[key]
        m = mat.read()
        entry = {"name": m.m_Name, "pbrMetallicRoughness": {"metallicFactor": 0.0, "roughnessFactor": 0.8}}
        try:
            for name, tex in m.m_SavedProperties.m_TexEnvs:
                if name in ("_MainTex", "_Albedo", "_BaseMap", "_Diffuse") and tex.m_Texture and tex.m_Texture.path_id:
                    tid = (tex.m_Texture.m_FileID, tex.m_Texture.path_id)
                    t = tex.m_Texture.read()
                    if tid not in self.img_ids:
                        buf = io.BytesIO()
                        t.image.save(buf, "PNG")
                        self.j["images"].append({"name": t.m_Name, "mimeType": "image/png", "bufferView": self.view(buf.getvalue())})
                        self.j["textures"].append({"source": len(self.j["images"]) - 1, "sampler": 0})
                        self.img_ids[tid] = len(self.j["textures"]) - 1
                    entry["pbrMetallicRoughness"]["baseColorTexture"] = {"index": self.img_ids[tid]}
                    break
        except Exception as ex:
            entry["extras"] = {"texture_error": str(ex)[:120]}
        self.j["materials"].append(entry)
        self.mat_ids[key] = len(self.j["materials"]) - 1
        return self.mat_ids[key]

    def mesh(self, mesh, mats, skinned=False):
        J = W = None
        if skinned:
            P, N, T, subs, J, W, B = skinned_arrays(mesh)
            self.last_bind = B
        else:
            P, N, T, subs = obj_mesh(mesh)
        if not len(P) or not subs:
            return None
        attrs = {"POSITION": self.acc(P, "VEC3", 34962)}
        if N is not None and len(N) == len(P):
            attrs["NORMAL"] = self.acc(N, "VEC3", 34962)
        if T is not None and len(T) == len(P):
            attrs["TEXCOORD_0"] = self.acc(T, "VEC2", 34962)
        if J is not None and len(J) == len(P):
            attrs["JOINTS_0"] = self.acc_joints(J)
            attrs["WEIGHTS_0"] = self.acc(W.astype(np.float32), "VEC4", 34962)
        prims = []
        for k, idx in enumerate(subs):
            pr = {"attributes": attrs, "indices": self.acc(idx, "SCALAR", 34963)}
            mi = self.material(mats[k] if k < len(mats) else (mats[-1] if mats else None))
            if mi is not None:
                pr["material"] = mi
            prims.append(pr)
        self.j["meshes"].append({"name": mesh.m_Name, "primitives": prims})
        return len(self.j["meshes"]) - 1

    def save(self, path):
        self.j["buffers"] = [{"byteLength": len(self.bin)}]
        for k in ("textures", "images", "materials", "meshes"):
            if not self.j[k]:
                del self.j[k]
        js = json.dumps(self.j, separators=(",", ":")).encode()
        js += b" " * (-len(js) % 4)
        while len(self.bin) % 4:
            self.bin.append(0)
        total = 12 + 8 + len(js) + 8 + len(self.bin)
        with open(path, "wb") as f:
            f.write(struct.pack("<III", 0x46546C67, 2, total))
            f.write(struct.pack("<I4s", len(js), b"JSON") + js)
            f.write(struct.pack("<I4s", len(self.bin), b"BIN\x00") + self.bin)


summary = {}
for name in ROOTS:
    t_root = roots.get(name)
    if t_root is None:
        print("not found:", name)
        continue
    g = Glb()
    mesh_cache, nodes_n, parts, joints = {}, 0, [], []

    def add(t, parent_active=True):
        global nodes_n
        go = t.m_GameObject.read()
        active = parent_active and bool(getattr(go, "m_IsActive", True))
        p, r, s = t.m_LocalPosition, t.m_LocalRotation, t.m_LocalScale
        node = {"name": go.m_Name, "translation": [-p.x, p.y, p.z], "rotation": [r.x, -r.y, -r.z, r.w], "scale": [s.x, s.y, s.z]}
        if not active:
            node["extras"] = {"inactive_in_prefab": True}      # hidden in the game unless chosen (weapon options and the like)
        idx = len(g.j["nodes"])
        g.j["nodes"].append(node)
        nodes_n += 1
        tmap[t.object_reader.path_id if hasattr(t, "object_reader") else id(t)] = idx
        mesh_ref, mats, smr = None, [], None
        for comp in go.m_Components:
            c = comp.component if hasattr(comp, "component") else comp
            try:
                tn = c.type.name
            except Exception:
                continue
            if tn == "MeshFilter":
                mesh_ref = c.read().m_Mesh
            elif tn in ("MeshRenderer", "SkinnedMeshRenderer"):
                rr = c.read()
                mats = list(rr.m_Materials)
                if tn == "SkinnedMeshRenderer" and rr.m_Mesh and rr.m_Mesh.path_id:
                    mesh_ref, smr = rr.m_Mesh, rr
        try:
            mat_names = " ".join(m.read().m_Name for m in mats if m and m.path_id)
        except Exception:
            mat_names = ""
        if mesh_ref is not None and mesh_ref.path_id and SKIP_MAT.search(mat_names):
            skipped.append(f"{go.m_Name} ({mat_names})")
        elif mesh_ref is not None and mesh_ref.path_id:
            if smr is not None:
                pending_skins.append((idx, mesh_ref, mats, smr, go.m_Name))
            else:
                key = (mesh_ref.m_FileID, mesh_ref.path_id)
                if key not in mesh_cache:
                    try:
                        mesh_cache[key] = g.mesh(mesh_ref.read(), mats)
                    except Exception as ex:
                        mesh_cache[key] = None
                        print("  mesh failed", go.m_Name, ex)
                if mesh_cache[key] is not None:
                    node["mesh"] = mesh_cache[key]
                    parts.append(go.m_Name + ("" if active else " [inactive option]"))
        else:
            joints.append(go.m_Name)
        kids = [add(c.read(), active) for c in t.m_Children]
        if kids:
            node["children"] = kids
        return idx

    tmap, pending_skins, skipped, skin_info = {}, [], [], []
    add(t_root)
    # skinned parts: joints = the renderer's bones (nodes of this prefab), inverse bind matrices from the mesh
    g.j.setdefault("skins", [])
    for idx, mesh_ref, mats, smr, nm in pending_skins:
        try:
            bones = [tmap.get(b.path_id) for b in smr.m_Bones]
            if any(b is None for b in bones):
                print(f"  skin {nm}: {sum(b is None for b in bones)} of {len(bones)} bones outside the prefab; placed rigid")
            mi = g.mesh(mesh_ref.read(), mats, skinned=True)
            if mi is None:
                continue
            node = g.j["nodes"][idx]
            node["mesh"] = mi
            if all(b is not None for b in bones) and len(g.last_bind) == len(bones):
                ib = np.ascontiguousarray(np.transpose(g.last_bind, (0, 2, 1))).astype(np.float32)   # glTF matrices are column-major
                a = {"bufferView": g.view(ib.tobytes()), "componentType": 5126, "count": len(bones), "type": "MAT4"}
                g.j["accessors"].append(a)
                g.j["skins"].append({"name": nm, "joints": bones, "inverseBindMatrices": len(g.j["accessors"]) - 1})
                node["skin"] = len(g.j["skins"]) - 1
                skin_info.append(f"{nm}: {len(bones)} bones")
            parts.append(nm)
        except Exception as ex:
            print("  skinned mesh failed", nm, type(ex).__name__, str(ex)[:120])
    if not g.j["skins"]:
        del g.j["skins"]
    out = OUT / f"{safe(name)}.glb"
    g.save(out)
    summary[name] = {"nodes": nodes_n, "mesh_nodes": len(parts), "unique_meshes": len(g.j.get("meshes", [])),
                     "materials": len(g.j.get("materials", [])), "textures": len(g.j.get("images", [])),
                     "MB": round(out.stat().st_size / 1e6, 1), "file": out.name, "skins": skin_info, "left_out": skipped}
    (OUT / f"{safe(name)}_nodes.txt").write_text("\n".join(f"{'MESH' if n in parts else 'node'} {n}" for n in parts + joints), encoding="utf-8")
    print(name, summary[name], flush=True)
(OUT / "summary.json").write_text(json.dumps(summary, indent=1), encoding="utf-8")
