"""From any skinned .glb: <name>_bones.txt (joint, name, parent, world xyz), <name>_sheet.json (height, bbox, tris),
and a solid-shaded 4-view preview <name>_preview.png (bind pose; body sheet rule: real mesh, not sticks).

    python -I glb_sheet.py MODEL.glb [--size 600]
"""
import json, os, struct, sys
import numpy as np
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "sm2"))
from render import render_views  # noqa: E402


def load(p):
    b = open(p, "rb").read(); jl = struct.unpack_from("<I", b, 12)[0]
    G = json.loads(b[20:20 + jl]); BIN = b[20 + jl + 8:]
    def acc(i):
        a = G["accessors"][i]; v = G["bufferViews"][a["bufferView"]]
        dt = {5126: "<f4", 5123: "<u2", 5125: "<u4", 5121: "u1"}[a["componentType"]]
        n = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}[a["type"]]
        st = v.get("byteStride")
        if st and st != n * np.dtype(dt).itemsize:
            raw = np.frombuffer(BIN, np.uint8, a["count"] * st, v["byteOffset"] + a.get("byteOffset", 0)).reshape(a["count"], st)
            return raw[:, :n * np.dtype(dt).itemsize].copy().view(dt).reshape(a["count"], n)
        return np.frombuffer(BIN, dt, a["count"] * n, v["byteOffset"] + a.get("byteOffset", 0)).reshape(a["count"], n)
    return G, acc


def q2m(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def main():
    p = sys.argv[1]; size = int(sys.argv[sys.argv.index("--size") + 1]) if "--size" in sys.argv else 600
    G, acc = load(p); N = G["nodes"]; par = {}
    for i, n in enumerate(N):
        for c in n.get("children", []): par[c] = i
    def local(i):
        n = N[i]
        if "matrix" in n: return np.array(n["matrix"], float).reshape(4, 4).T
        m = np.eye(4); m[:3, :3] = q2m(n.get("rotation", [0, 0, 0, 1])) * np.array(n.get("scale", [1, 1, 1]))
        m[:3, 3] = n.get("translation", [0, 0, 0]); return m
    def world(i): return world(par[i]) @ local(i) if i in par else local(i)
    base = os.path.splitext(p)[0]
    sk = G["skins"][0]; joints = sk["joints"]
    with open(base + "_bones.txt", "w", encoding="utf-8") as f:
        f.write("# joint_index\tname\tparent_name\tworld_xyz\n")
        for k, j in enumerate(joints):
            pj = par.get(j); pn = N[pj].get("name", f"node{pj}") if pj in joints else "-"
            f.write(f"{k}\t{N[j].get('name', f'node{j}')}\t{pn}\t" + " ".join(f"{x:.4f}" for x in world(j)[:3, 3]) + "\n")
    V, F, off = [], [], 0
    mesh_nodes = [i for i, n in enumerate(N) if "mesh" in n]
    for mi in mesh_nodes:
        M = world(mi) if "skin" not in N[mi] else np.eye(4)
        for pr in G["meshes"][N[mi]["mesh"]]["primitives"]:
            P = acc(pr["attributes"]["POSITION"]).astype(float)
            P = (np.c_[P, np.ones(len(P))] @ M.T)[:, :3]
            I = acc(pr["indices"]).reshape(-1, 3) if "indices" in pr else np.arange(len(P)).reshape(-1, 3)
            V.append(P); F.append(I.astype(np.int64) + off); off += len(P)
    V = np.vstack(V); F = np.vstack(F)
    info = {"glb": os.path.abspath(p), "joints": len(joints), "vertices": int(len(V)), "triangles": int(len(F)),
            "bbox_min": V.min(0).round(4).tolist(), "bbox_max": V.max(0).round(4).tolist(),
            "height": round(float(V[:, 1].max() - V[:, 1].min()), 4)}
    json.dump(info, open(base + "_sheet.json", "w"), indent=1)
    render_views(V, F, base + "_preview.png", size=size, label=f"{os.path.basename(base)}  h={info['height']}")
    print(json.dumps(info))


if __name__ == "__main__":
    main()
