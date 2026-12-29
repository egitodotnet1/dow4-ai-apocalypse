"""Export picked SM2 template parts to a skinned GLB (mesh + UV + normals + skeleton + weights + textures).
Read-only on the game. Usage (python -I):
  export_glb.py WORKDIR NAME OUTDIR [--parts parts.txt | --all-lod0] [--paint R,G,B] [--trim R,G,B]
Writes OUTDIR/NAME.glb, NAME_bones.txt, NAME_info.json, NAME_textures/ (albedo, cc mask, painted)."""
import argparse
import io
import json
import re
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).parent))
from tpl_reader import Model  # noqa: E402
import pct  # noqa: E402


def decompose(m):
    """m: 4x4 column-vector matrix -> (t, q xyzw, s)."""
    t = m[:3, 3].copy()
    a = m[:3, :3].copy()
    s = np.linalg.norm(a, axis=0)
    s[s == 0] = 1
    r = a / s
    if np.linalg.det(r) < 0:
        s[0] = -s[0]; r[:, 0] = -r[:, 0]
    # quaternion from rotation matrix
    tr = np.trace(r)
    if tr > 0:
        S = np.sqrt(tr + 1.0) * 2; w = 0.25 * S
        x = (r[2, 1] - r[1, 2]) / S; y = (r[0, 2] - r[2, 0]) / S; z = (r[1, 0] - r[0, 1]) / S
    elif r[0, 0] > r[1, 1] and r[0, 0] > r[2, 2]:
        S = np.sqrt(1.0 + r[0, 0] - r[1, 1] - r[2, 2]) * 2; w = (r[2, 1] - r[1, 2]) / S
        x = 0.25 * S; y = (r[0, 1] + r[1, 0]) / S; z = (r[0, 2] + r[2, 0]) / S
    elif r[1, 1] > r[2, 2]:
        S = np.sqrt(1.0 + r[1, 1] - r[0, 0] - r[2, 2]) * 2; w = (r[0, 2] - r[2, 0]) / S
        x = (r[0, 1] + r[1, 0]) / S; y = 0.25 * S; z = (r[1, 2] + r[2, 1]) / S
    else:
        S = np.sqrt(1.0 + r[2, 2] - r[0, 0] - r[1, 1]) * 2; w = (r[1, 0] - r[0, 1]) / S
        x = (r[0, 2] + r[2, 0]) / S; y = (r[1, 2] + r[2, 1]) / S; z = 0.25 * S
    q = np.array([x, y, z, w]); q /= np.linalg.norm(q)
    return t, q, s


def orthonormal_world(Mrow):
    """SM2 matLT is row-vector world matrix. Return column-vector 4x4 with rotation re-orthonormalised."""
    m = Mrow.T.copy()
    u, _, vt = np.linalg.svd(m[:3, :3])
    r = u @ vt
    if np.linalg.det(r) < 0:
        u[:, -1] *= -1; r = u @ vt
    m[:3, :3] = r
    m[3] = [0, 0, 0, 1]
    return m


def weights_fix(w, j):
    """4 u8 weights; SM2 uses the first three, fourth = remainder (byte 4 is unreliable, LibSaber/Index skip it)."""
    w = w.copy()
    if w.shape[1] == 8:
        # WEIGHT8 streams (12-10, cc_sorcerer_exalted_disc cloth): 7 stored + remainder, then keep the 4 strongest
        w[:, 7] = np.clip(1.0 - w[:, :7].sum(1), 0, 1)
        top = np.argsort(-w, axis=1)[:, :4]
        w = np.take_along_axis(w, top, 1); j = np.take_along_axis(j, top, 1)
        tot = w.sum(1, keepdims=True); tot[tot == 0] = 1
        w = w / tot; j = j.copy()
        j[w == 0] = j[:, :1].repeat(4, 1)[w == 0]
        return w, j
    s3 = w[:, :3].sum(1)
    w[:, 3] = np.clip(1.0 - s3, 0, 1)
    tot = w.sum(1, keepdims=True); tot[tot == 0] = 1
    w = w / tot
    j = j.copy()
    j[w == 0] = j[:, :1].repeat(4, 1)[w == 0]
    return w, j


_ph = {}


def is_placeholder(tex):
    """Runtime-filled decal slots (e.g. ch_rpd) ship as a tiny flat grey texture: skip those parts."""
    if tex not in _ph:
        if tex.startswith("sc_"):  # sc_* = deliberate solid-colour swatches (Rubric), real materials
            _ph[tex] = False; return False
        im = pct.load(tex)
        _ph[tex] = im is not None and im.size[0] <= 64 and all(lo == hi for lo, hi in im.getextrema()[:3])
    return _ph[tex]


def paint(albedo, cc, prim, trim):
    a = np.asarray(albedo.convert("RGB"), np.float32) / 255
    c = np.asarray(cc.convert("RGB").resize(albedo.size), np.float32) / 255
    lum = a.mean(2, keepdims=True)
    p = np.array(prim, np.float32)[None, None] / 255
    t = np.array(trim, np.float32)[None, None] / 255
    mr, mg = c[..., :1], c[..., 1:2]
    out = a * (1 - mr - mg) + (lum * 1.6 * p) * mr + (lum * 1.6 * t) * mg
    return Image.fromarray((np.clip(out, 0, 1) * 255).astype(np.uint8))


class GLB:
    def __init__(self):
        self.bin = bytearray(); self.g = {"asset": {"version": "2.0", "generator": "DoW4-UA-Port sm2 export_glb"},
                                          "buffers": [], "bufferViews": [], "accessors": [], "meshes": [], "nodes": [],
                                          "skins": [], "materials": [], "textures": [], "images": [], "samplers": [{}],
                                          "scenes": [{"nodes": []}], "scene": 0}

    def view(self, data, target=None):
        while len(self.bin) % 4: self.bin.append(0)
        off = len(self.bin); self.bin += data
        v = {"buffer": 0, "byteOffset": off, "byteLength": len(data)}
        if target: v["target"] = target
        self.g["bufferViews"].append(v); return len(self.g["bufferViews"]) - 1

    def acc(self, arr, ctype, typ, target=None, minmax=False, normalized=False):
        arr = np.ascontiguousarray(arr)
        bv = self.view(arr.tobytes(), target)
        a = {"bufferView": bv, "componentType": ctype, "count": int(arr.shape[0]), "type": typ}
        if normalized: a["normalized"] = True
        if minmax:
            a["min"] = arr.min(0).tolist(); a["max"] = arr.max(0).tolist()
        self.g["accessors"].append(a); return len(self.g["accessors"]) - 1

    def image(self, img, name):
        b = io.BytesIO(); img.save(b, "PNG"); bv = self.view(b.getvalue())
        self.g["images"].append({"bufferView": bv, "mimeType": "image/png", "name": name})
        self.g["textures"].append({"source": len(self.g["images"]) - 1, "sampler": 0})
        return len(self.g["textures"]) - 1

    def save(self, path):
        self.g["buffers"] = [{"byteLength": len(self.bin)}]
        for k in ("skins", "materials", "textures", "images"):
            if not self.g[k]: del self.g[k]
        js = json.dumps(self.g, separators=(",", ":")).encode()
        while len(js) % 4: js += b" "
        while len(self.bin) % 4: self.bin.append(0)
        total = 12 + 8 + len(js) + 8 + len(self.bin)
        with open(path, "wb") as f:
            f.write(struct.pack("<III", 0x46546C67, 2, total))
            f.write(struct.pack("<II", len(js), 0x4E4F534A)); f.write(js)
            f.write(struct.pack("<II", len(self.bin), 0x004E4942)); f.write(self.bin)


def collect(model, part_names=None, lod0=False, lod=0):
    names = [o.get("name") for o in model.objects]
    present = set(names)
    if lod:
        if part_names is None:  # all parts: take LODn copies, keep base where no LODn exists
            base = {re.sub(r"_LOD\d$", "", n or "") for n in names if n}
            part_names = {(b + f"_LOD{lod}") if (b + f"_LOD{lod}") in present else b for b in base
                          if not (b.endswith("_cdt") or "SIM" in b or b.endswith("_sim"))}
        else:
            part_names = {(p + f"_LOD{lod}") if (p + f"_LOD{lod}") in present else p for p in part_names}
    sel = []
    for i, s in enumerate(model.submeshes):
        n = names[s.get("mnode", s["node"])] or ""
        if part_names is not None:
            if n in part_names: sel.append(i)
        elif lod0:
            if re.search(r"_LOD\d$", n) or n.endswith("_cdt") or "SIM" in n or n.endswith("_sim") or n.endswith("_cdt_mesh"):
                continue
            sel.append(i)
    return sel


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("workdir"); ap.add_argument("name"); ap.add_argument("outdir")
    ap.add_argument("--parts"); ap.add_argument("--all-lod0", action="store_true")
    ap.add_argument("--paint", default="120,14,18"); ap.add_argument("--trim", default="176,141,62")
    ap.add_argument("--tag", default=None, help="output base name (default = name)")
    ap.add_argument("--lod", type=int, default=0)
    ap.add_argument("--static", action="store_true", help="no skin; keep named helper nodes (weapons/props)")
    a = ap.parse_args()
    wd = Path(a.workdir); out = Path(a.outdir); out.mkdir(parents=True, exist_ok=True)
    tag = a.tag or a.name
    m = Model(wd / f"{a.name}.tpl", wd / f"{a.name}.tpl_data")
    names = [o.get("name") for o in m.objects]
    parts = None
    if a.parts:
        parts = {l.strip() for l in open(a.parts, encoding="utf-8") if l.strip() and not l.startswith("#")}
    sel = collect(m, parts, a.all_lod0 or parts is None, a.lod)
    if parts and not a.lod:
        found = {names[m.submeshes[i].get("mnode", m.submeshes[i]["node"])] for i in sel}
        miss = parts - found
        if miss: print("MISSING parts:", sorted(miss))

    prims = []  # (pos, nrm, uv, j_obj, w, faces, tex)
    used = set()
    for si in sel:
        s = m.submeshes[si]
        g = m.submesh_geometry(si)
        if "faces" not in g or "pos" not in g or len(g["faces"]) == 0:
            continue
        F = g["faces"]
        if F.min() < 0 or F.max() >= len(g["pos"]):
            print("skip bad faces", si, names[s.get("mnode", 0)]); continue
        nv = len(g["pos"])
        if "j" in g:
            j = g["j"]
            if s.get("bones"):
                pal = np.array(s["bones"]); j = pal[np.clip(j, 0, len(pal) - 1)]
            w, j = weights_fix(g["w"], j)
        else:  # rigid part: vertices are local to their geometry node -> apply its world matrix (row-vector matLT)
            node = s.get("mnode", s["node"])
            M = m.objects[node].get("matLT")
            if M is not None:
                P = np.c_[g["pos"], np.ones(nv)] @ M
                g["pos"] = P[:, :3]
                if g.get("nrm") is not None:
                    nn = g["nrm"] @ M[:3, :3]
                    g["nrm"] = nn / (np.linalg.norm(nn, axis=1, keepdims=True) + 1e-12)
            j = np.full((nv, 4), node); w = np.zeros((nv, 4)); w[:, 0] = 1
        used |= set(np.unique(j[w > 0]).tolist())
        tex = (s.get("mat") or {}).get("shadingMtl_Tex") or ""
        if tex and is_placeholder(tex):
            print("skip runtime-decal placeholder", tex, names[s.get("mnode", s["node"])]); continue
        uv = g.get("uv", np.zeros((nv, 2)))
        nrm = g.get("nrm", None)
        prims.append(dict(pos=g["pos"], nrm=nrm, uv=uv, j=j, w=w, f=F, tex=tex, part=names[s.get("mnode", s["node"])]))

    if a.static:
        used = set()
    # skeleton: used bones + ancestors
    joints = set()
    for b in used:
        x = b
        while x is not None and x >= 0 and x not in joints:
            joints.add(x); x = m.objects[x].get("parent", -1)
            if x == -1: break
    joints = sorted(joints)
    jidx = {b: k for k, b in enumerate(joints)}
    world = {b: orthonormal_world(m.objects[b]["matLT"]) for b in joints}

    glb = GLB(); G = glb.g
    node_of = {}
    for b in joints:
        G["nodes"].append({"name": names[b] or f"node{b}"}); node_of[b] = len(G["nodes"]) - 1
    roots = []
    for b in joints:
        p = m.objects[b].get("parent", -1)
        if p in jidx:
            local = np.linalg.inv(world[p]) @ world[b]
            G["nodes"][node_of[p]].setdefault("children", []).append(node_of[b])
        else:
            local = world[b]; roots.append(node_of[b])
        t, q, s = decompose(local)
        nd = G["nodes"][node_of[b]]
        nd["translation"] = t.tolist(); nd["rotation"] = q.tolist()
        if np.abs(s - 1).max() > 1e-4: nd["scale"] = s.tolist()
    helpers = []
    if a.static:
        geo_nodes = {s2.get("mnode", s2["node"]) for s2 in m.submeshes}
        for oi, ob in enumerate(m.objects):
            nm = ob.get("name")
            if not nm or oi in geo_nodes or "matLT" not in ob:
                continue
            wm = orthonormal_world(ob["matLT"])
            t, q, sc = decompose(wm)
            G["nodes"].append({"name": nm, "translation": t.tolist(), "rotation": q.tolist()})
            roots.append(len(G["nodes"]) - 1)
            par = ob.get("parent", -1)
            helpers.append({"name": nm, "pos_m": [round(float(x), 4) for x in t],
                            "forward_+Z_axis": [round(float(x), 4) for x in wm[:3, 2]],
                            "up_+Y_axis": [round(float(x), 4) for x in wm[:3, 1]],
                            "parent": m.objects[par].get("name") if par is not None and 0 <= par < len(m.objects) else None})
    else:
        ibm = np.stack([np.linalg.inv(world[b]).T.astype(np.float32) for b in joints])  # column-major storage
        ibm_acc = glb.acc(ibm.reshape(len(joints), 16), 5126, "MAT4")
        G["skins"].append({"joints": [node_of[b] for b in joints], "inverseBindMatrices": ibm_acc,
                           "skeleton": roots[0], "name": tag + "_skin"})

    if a.static:
        # weapons carry an untextured collision/occlusion hull around the real mesh (12-10, wpn_tzaangor_enl_spear_01:
        # 32 verts / 60 tris boxing the 7.3k-tri glaive, seen in game as a grey slab) -> drop untextured parts
        dropped_hulls = sum(1 for p in prims if not p["tex"])
        prims = [p for p in prims if p["tex"]] or prims
        if dropped_hulls:
            print(f"dropped {dropped_hulls} untextured hull part(s)", file=sys.stderr)
    # materials / textures
    texdir = out / f"{tag}_textures"; texdir.mkdir(exist_ok=True)
    matidx = {}
    prim_c = [int(x) for x in a.paint.split(",")]; trim_c = [int(x) for x in a.trim.split(",")]
    texinfo = {}
    for p in prims:
        t = p["tex"]
        if t in matidx: continue
        mat = {"name": t or "untextured", "pbrMetallicRoughness": {"metallicFactor": 0.3, "roughnessFactor": 0.6},
               "doubleSided": False}
        alb = pct.load(t) if t else None
        if alb is not None:
            cc = pct.load(t + "_cc")
            alb.convert("RGB").save(texdir / f"{t}_albedo.png")
            if cc is not None:
                cc.convert("RGB").save(texdir / f"{t}_cc_mask.png")
                painted = paint(alb, cc, prim_c, trim_c)
            else:
                painted = alb.convert("RGB")
            painted.save(texdir / f"{t}_painted.png")
            ti = glb.image(painted.resize((1024, 1024)) if painted.size[0] > 1024 else painted, t)
            mat["pbrMetallicRoughness"]["baseColorTexture"] = {"index": ti}
            nm = pct.load(t + "_nm")
            if nm is not None:
                n = np.asarray(nm.convert("RGB"), np.float32) / 255 * 2 - 1
                z = np.sqrt(np.clip(1 - n[..., 0] ** 2 - n[..., 1] ** 2, 0, 1))
                n[..., 2] = z
                nim = Image.fromarray(((n * 0.5 + 0.5) * 255).astype(np.uint8))
                nim.save(texdir / f"{t}_normal.png")
                mat["normalTexture"] = {"index": glb.image(nim, t + "_nm")}
            texinfo[t] = {"albedo": True, "cc": cc is not None, "normal": nm is not None}
        else:
            mat["pbrMetallicRoughness"]["baseColorFactor"] = [0.5, 0.5, 0.5, 1]
            texinfo[t] = {"albedo": False}
        G["materials"].append(mat); matidx[t] = len(G["materials"]) - 1

    # one mesh, primitive per submesh
    mesh = {"name": tag, "primitives": []}
    allpos = []
    for p in prims:
        pos = p["pos"].astype(np.float32); allpos.append(pos)
        attrs = {"POSITION": glb.acc(pos, 5126, "VEC3", 34962, minmax=True)}
        if p["nrm"] is not None:
            attrs["NORMAL"] = glb.acc(p["nrm"].astype(np.float32), 5126, "VEC3", 34962)
        attrs["TEXCOORD_0"] = glb.acc(p["uv"].astype(np.float32), 5126, "VEC2", 34962)
        if not a.static:
            attrs["JOINTS_0"] = glb.acc(np.vectorize(jidx.get)(p["j"]).astype(np.uint16), 5123, "VEC4", 34962)
            attrs["WEIGHTS_0"] = glb.acc(p["w"].astype(np.float32), 5126, "VEC4", 34962)
        idx = glb.acc(p["f"].reshape(-1).astype(np.uint32), 5125, "SCALAR", 34963)
        mesh["primitives"].append({"attributes": attrs, "indices": idx, "material": matidx[p["tex"]]})
    G["meshes"].append(mesh)
    G["nodes"].append({"name": tag + "_mesh", "mesh": 0} if a.static else {"name": tag + "_mesh", "mesh": 0, "skin": 0})
    G["scenes"][0]["nodes"] = roots + [len(G["nodes"]) - 1]
    glb.save(out / f"{tag}.glb")

    P = np.vstack(allpos)
    with open(out / f"{tag}_bones.txt", "w", encoding="utf-8") as f:
        f.write("# joint_index\tsm2_object_id\tname\tparent_name\tworld_xyz_m\n")
        for b in joints:
            par = m.objects[b].get("parent", -1)
            f.write(f"{jidx[b]}\t{b}\t{names[b]}\t{names[par] if par in jidx else '-'}\t"
                    + " ".join(f"{x:.4f}" for x in world[b][:3, 3]) + "\n")
    info = {"source": f"Space Marine 2 tpl {a.name} (PRIVATE rip, his own install)", "parts": sorted({p['part'] for p in prims}),
            "primitives": len(prims), "vertices": int(len(P)), "triangles": int(sum(len(p['f']) for p in prims)),
            "joints": len(joints), "units": "metres (SM2 native), Y up, faces +Z, left hand at +X (glTF convention)",
            "bbox_min": P.min(0).round(4).tolist(), "bbox_max": P.max(0).round(4).tolist(),
            "height_m": round(float(P[:, 1].max() - P[:, 1].min()), 4), "textures": texinfo,
            "paint_primary": prim_c, "paint_trim": trim_c}
    if a.static:
        info["static"] = True; info["helpers"] = helpers
    json.dump(info, open(out / f"{tag}_info.json", "w"), indent=1)
    np.savez_compressed(out / f"{tag}_preview_data.npz", P=P,
                        F=np.vstack([p["f"] + off for p, off in zip(prims, np.cumsum([0] + [len(q["pos"]) for q in prims])[:-1])]))
    print(json.dumps({k: v for k, v in info.items() if k not in ("parts", "textures")}))


if __name__ == "__main__":
    main()
