"""Dawn of War 1 / Ultimate Apocalypse .whm -> skinned glTF 2.0 .glb (bind pose + skin weights + textures).

    python -I whm2glb.py IN.whm OUT_DIR NAME [--vis anims] [--include globs] [--exclude globs]
                         [--tex-root DIR ...] [--scale 1.0]

Same slice picking and texture lookup as whm2mkm.py (visibility tracks / .whe default, drop placeholders,
first copy of duplicate names). Output matches the SM2 exports (tools\\sm2\\export_glb.py) so
tools\\sm2_retarget.py can bind it:
  OUT_DIR/NAME.glb, NAME_bones.txt (joint, whm bone idx, name, parent, world xyz), NAME_info.json,
  NAME_textures/<mat>__albedo.png (+ __mask.png team-colour layers where the .wtp exists).

Axes (MEASURED 2026-12-10 on daemon_bloodletters.whm: 'bip01 l hand' at x = -0.92, model faces +Z):
DoW1 model space is left-handed. glTF wants right-handed with the model facing +Z and its left hand at +X,
so X is mirrored on every position, normal and bone matrix (M' = S M S, S = diag(-1,1,1)) and triangle
winding is reversed. Units: DoW1 units copied as-is (x --scale).
Skinning: vtype 39 slices carry 3 float weights + implied 4th, 4 global bone indices (255 = none);
rigid (vtype 37) slices bind 100 % to their slice-table bone. Bind pose = the skeleton pose (the space the
.whm vertices are stored in).
"""
import argparse
import fnmatch
import json
import os
import re
import sys

sys.dont_write_bytecode = True
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "sm2"))
from whm_read import WhmModel  # noqa: E402
import whm2mkm as W2  # noqa: E402
from export_glb import GLB, decompose  # noqa: E402

S = np.diag([-1.0, 1.0, 1.0, 1.0])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("whm"); ap.add_argument("out_dir"); ap.add_argument("name")
    ap.add_argument("--vis"); ap.add_argument("--include", default=""); ap.add_argument("--exclude", default="")
    ap.add_argument("--tex-root", action="append", default=[])
    ap.add_argument("--scale", type=float, default=1.0)
    a = ap.parse_args()
    os.makedirs(a.out_dir, exist_ok=True)
    texdir = os.path.join(a.out_dir, f"{a.name}_textures"); os.makedirs(texdir, exist_ok=True)

    m = WhmModel(a.whm)
    whe = None
    wp = W2.find_ci(os.path.splitext(a.whm)[0] + ".whe")
    if wp and getattr(W2, "WheFile", None) is not None:
        try:
            whe = W2.WheFile(wp)
        except Exception as e:
            print("note: whe unreadable:", e)
    visible, vis_how = W2.pick_visibility(m, whe, [v.strip() for v in a.vis.split(",")] if a.vis else None)
    inc = [p.strip().lower() for p in a.include.split(",") if p.strip()]
    exc = [p.strip().lower() for p in a.exclude.split(",") if p.strip()]
    chosen, seen, dropped = [], set(), []
    for s in m.slices:
        nm = s.name.lower(); why = None
        if s.name in seen:
            why = "duplicate"
        elif any(fnmatch.fnmatch(nm, p) for p in inc):
            why = None
        elif s.name not in visible:
            why = "hidden"
        elif any(fnmatch.fnmatch(nm, p) for p in exc):
            why = "excluded"
        elif nm.startswith("placeholder") or any(re.search(r"scaffold|construction", g["texture"], re.I) for g in s.groups):
            why = "placeholder"
        seen.add(s.name)
        (dropped.append((s.name, why)) if why else chosen.append(s))
    if not chosen:
        raise SystemExit("no slices selected")

    bank = W2.TextureBank([W2.data_root_of(a.whm)] + a.tex_root, [], texdir, "auto", False)
    tex_to_mat, used_names = {}, set()

    def mat_of(tex):
        k = tex.lower()
        if k not in tex_to_mat:
            tp = m.textures.get(tex, tex)
            base = W2.sanitize(os.path.basename(tp.replace("\\", "/")) or "material"); nm, i = base, 2
            while nm.lower() in used_names:
                nm = f"{base}_{i}"; i += 1
            used_names.add(nm.lower()); tex_to_mat[k] = (nm, tp)
        return tex_to_mat[k][0]

    tbl = {t[0]: t for t in m.slice_table}
    prims = {}  # material -> lists
    used_bones = set()
    for s in chosen:
        nv = len(s.pos)
        if s.vtype == 39 and s.bidx is not None:
            w = np.c_[s.weights, np.clip(1.0 - s.weights.sum(1), 0, 1)]
            j = s.bidx.astype(np.int64)
            # vertex bone numbers are the per-slice skin list's numbers, which can differ from the DATASKEL
            # order (MEASURED 12-10 daemon_prince_undivided: legs listed 22-29, skeleton 24-31): map by name
            bname = {b.name.lower(): i for i, b in enumerate(m.bones)}
            lut = {bi: bname[n.lower()] for n, bi in getattr(s, "skin_bones", []) if n.lower() in bname}
            if lut:
                table = np.full(256, 255, np.int64)
                for k, v in lut.items():
                    if 0 <= k < 255:
                        table[k] = v
                j = table[np.clip(j, 0, 255)]  # numbers missing from the slice's list -> none
            bad = (j == 255) | (j >= len(m.bones))
            w[bad] = 0; j[bad] = 0
        else:
            t = tbl.get(s.name); b = t[2] if t and 0 <= t[2] < len(m.bones) else 0
            j = np.zeros((nv, 4), np.int64); j[:, 0] = b; w = np.zeros((nv, 4)); w[:, 0] = 1
        tot = w.sum(1, keepdims=True); tot[tot == 0] = 1; w = w / tot
        top = j[np.arange(nv), w.argmax(1)]
        j = np.where(w > 0, j, top[:, None])  # zero-weight slots -> the vertex's main bone (keeps joints in range)
        used_bones |= set(np.unique(j[w > 0]).tolist())
        pos = s.pos * np.array([-1, 1, 1]) * a.scale
        nrm = s.nrm * np.array([-1, 1, 1])
        uv = s.uv.copy()  # glTF uv origin top-left = DoW1 convention (whm2mkm writes 1-v for ModKit)
        for g in s.groups:
            if len(g["idx"]) == 0:
                continue
            mt = mat_of(g["texture"])
            used = np.unique(g["idx"]); remap = np.full(nv, -1); remap[used] = np.arange(len(used))
            tri = remap[g["idx"]][:, ::-1]  # mirrored X -> reverse winding
            d = prims.setdefault(mt, dict(P=[], N=[], U=[], J=[], Wt=[], F=[], n=0))
            d["F"].append(tri + d["n"]); d["n"] += len(used)
            d["P"].append(pos[used]); d["N"].append(nrm[used]); d["U"].append(uv[used])
            d["J"].append(j[used]); d["Wt"].append(w[used])

    # skeleton: used bones + ancestors
    joints = set()
    for b in used_bones:
        x = b
        while 0 <= x < len(m.bones) and x not in joints:
            joints.add(x); x = m.bones[x].parent
    joints = sorted(joints); jidx = {b: k for k, b in enumerate(joints)}
    world = {}
    for b in joints:
        M = S @ m.bones[b].world @ S
        M[:3, 3] *= a.scale
        world[b] = M

    glb = GLB(); G = glb.g; node_of = {}
    for b in joints:
        G["nodes"].append({"name": m.bones[b].name}); node_of[b] = len(G["nodes"]) - 1
    roots = []
    for b in joints:
        p = m.bones[b].parent
        if p in jidx:
            local = np.linalg.inv(world[p]) @ world[b]; G["nodes"][node_of[p]].setdefault("children", []).append(node_of[b])
        else:
            local = world[b]; roots.append(node_of[b])
        t, q, sc = decompose(local)
        nd = G["nodes"][node_of[b]]; nd["translation"] = t.tolist(); nd["rotation"] = q.tolist()
        if np.abs(sc - 1).max() > 1e-4: nd["scale"] = sc.tolist()
    ibm = np.stack([np.linalg.inv(world[b]).T.astype(np.float32) for b in joints])
    G["skins"].append({"joints": [node_of[b] for b in joints], "inverseBindMatrices": glb.acc(ibm.reshape(-1, 16), 5126, "MAT4"),
                       "skeleton": roots[0], "name": a.name + "_skin"})

    mesh = {"name": a.name, "primitives": []}; texinfo = {}; allP = []; allF = []; off = 0
    for mt, d in prims.items():
        nm, tp = next(v for v in tex_to_mat.values() if v[0] == mt)
        mi = bank.material(mt, tp)
        mat = {"name": mt, "pbrMetallicRoughness": {"metallicFactor": 0.1, "roughnessFactor": 0.7}}
        if mi.get("albedo"):
            im = Image.open(os.path.join(texdir, mi["albedo"])).convert("RGBA")
            mat["pbrMetallicRoughness"]["baseColorTexture"] = {"index": glb.image(im, mt)}
            if mi.get("flags", 0) & 1:
                mat["alphaMode"] = "BLEND"
        else:
            mat["pbrMetallicRoughness"]["baseColorFactor"] = [0.5, 0.5, 0.5, 1]
        texinfo[mt] = {"albedo": bool(mi.get("albedo")), "mask": bool(mi.get("mask")), "src": mi.get("src", "")}
        G["materials"].append(mat)
        P = np.vstack(d["P"]).astype(np.float32); F = np.vstack(d["F"])
        attrs = {"POSITION": glb.acc(P, 5126, "VEC3", 34962, minmax=True),
                 "NORMAL": glb.acc(np.vstack(d["N"]).astype(np.float32), 5126, "VEC3", 34962),
                 "TEXCOORD_0": glb.acc(np.vstack(d["U"]).astype(np.float32), 5126, "VEC2", 34962),
                 "JOINTS_0": glb.acc(np.vectorize(jidx.get)(np.vstack(d["J"])).astype(np.uint16), 5123, "VEC4", 34962),
                 "WEIGHTS_0": glb.acc(np.vstack(d["Wt"]).astype(np.float32), 5126, "VEC4", 34962)}
        mesh["primitives"].append({"attributes": attrs, "indices": glb.acc(F.reshape(-1).astype(np.uint32), 5125, "SCALAR", 34963),
                                   "material": len(G["materials"]) - 1})
        allP.append(P); allF.append(F + off); off += len(P)
    G["meshes"].append(mesh)
    G["nodes"].append({"name": a.name + "_mesh", "mesh": 0, "skin": 0})
    G["scenes"][0]["nodes"] = roots + [len(G["nodes"]) - 1]
    glb.save(os.path.join(a.out_dir, f"{a.name}.glb"))

    PP = np.vstack(allP)
    with open(os.path.join(a.out_dir, f"{a.name}_bones.txt"), "w", encoding="utf-8") as f:
        f.write("# joint_index\twhm_bone_idx\tname\tparent_name\tworld_xyz (glTF axes, units x scale)\n")
        for b in joints:
            p = m.bones[b].parent
            f.write(f"{jidx[b]}\t{b}\t{m.bones[b].name}\t{m.bones[p].name if p in jidx else '-'}\t"
                    + " ".join(f"{x:.4f}" for x in world[b][:3, 3]) + "\n")
    info = {"source": os.path.abspath(a.whm), "visibility": vis_how, "slices": [s.name for s in chosen], "dropped": dropped,
            "vertices": int(len(PP)), "triangles": int(sum(len(x) for x in allF)), "joints": len(joints),
            "units": f"DoW1 units x {a.scale}, Y up, faces +Z, left hand at +X (glTF; X mirrored from DoW1)",
            "bbox_min": PP.min(0).round(4).tolist(), "bbox_max": PP.max(0).round(4).tolist(),
            "height": round(float(PP[:, 1].max() - PP[:, 1].min()), 4), "textures": texinfo}
    json.dump(info, open(os.path.join(a.out_dir, f"{a.name}_info.json"), "w"), indent=1)
    np.savez_compressed(os.path.join(a.out_dir, f"{a.name}_preview_data.npz"), P=PP, F=np.vstack(allF))
    print(json.dumps({k: info[k] for k in ("slices", "vertices", "triangles", "joints", "height")}), "dropped", dropped)


if __name__ == "__main__":
    main()
