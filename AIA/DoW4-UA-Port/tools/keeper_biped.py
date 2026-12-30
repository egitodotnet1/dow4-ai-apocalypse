"""UA Keeper of Secrets GLB (3ds Max CAT rig names) -> 3ds Max Biped-named copy for sm2_retarget --rig biped.

    python -I tools/keeper_biped.py IN.glb OUT.glb

The CAT rig already has a full hierarchy, so this renames joints by role (MEASURED 12-10 from positions + which
vertices each joint moves, see notes/daemon_bodies_2026-12-10.md) and adds three weightless joints:
  'bip01' root at the pelvis (parent of the old root catrighub01),
  'bip01 l/r toe0' under each ankle (= digitigrade hock) at the hoof's ground-contact centroid.
Bind world matrices, inverse bind matrices of existing joints, weights and textures are untouched.
Main arm pair = the UPPER pair (on catrighub03: five-finger left hand, right hand holds the weapon);
the lower clawed pair keeps its own chain as '... upperarm2/forearm2/hand2' and rides the chest (catrighub02).
"""
import json
import struct
import sys

import numpy as np

sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from gladius_biped import trs, set_trs  # noqa: E402

RENAME = {
    "catrighub01": "bip01 pelvis",
    "catrigspinecatrigspine1": "bip01 spine",
    "catrighub02": "bip01 spine1",          # lower chest, carries the clawed lower arms
    "catrighub03": "bip01 spine2",          # upper chest, carries the main arms
    "catrigspinecatrigspine1(2)": "bip01 neck",
    "catrighub04": "bip01 head",
    # main (upper) arms
    "catriglarmcollarbone(2)": "bip01 l clavicle", "catriglarm1(2)": "bip01 l upperarm",
    "catriglarm2(2)": "bip01 l forearm", "catriglarmpalm(2)": "bip01 l hand",
    "catrigrarmcollarbone(2)": "bip01 r clavicle", "catrigrarm1(2)": "bip01 r upperarm",
    "catrigrarm2(2)": "bip01 r forearm", "catrigrarmpalm(2)": "bip01 r hand",
    # second (lower, clawed) arms
    "catriglarmcollarbone": "bip01 l clavicle2", "catriglarm1": "bip01 l upperarm2",
    "catriglarm2": "bip01 l forearm2", "catriglarmpalm": "bip01 l hand2",
    "catrigrarmcollarbone": "bip01 r clavicle2", "catrigrarm1": "bip01 r upperarm2",
    "catrigrarm2": "bip01 r forearm2", "catrigrarmpalm": "bip01 r hand2",
    # legs (glTF +X = left); the CAT 'ankle' is the hock
    "catriglleg1": "bip01 l thigh", "catriglleg2": "bip01 l calf", "catrigllegankle": "bip01 l foot",
    "catrigrleg1": "bip01 r thigh", "catrigrleg2": "bip01 r calf", "catrigrlegankle": "bip01 r foot",
}
TOES = {"bip01 l toe0": "bip01 l foot", "bip01 r toe0": "bip01 r foot"}


def glb_read(path):
    b = open(path, "rb").read()
    jl = struct.unpack("<I", b[12:16])[0]
    G = json.loads(b[20:20 + jl])
    bl = struct.unpack("<I", b[20 + jl:24 + jl])[0]
    return G, bytearray(b[28 + jl:28 + jl + bl])


def acc(G, BIN, i):
    a = G["accessors"][i]; v = G["bufferViews"][a["bufferView"]]
    dt = {5126: "<f4", 5123: "<u2", 5121: "u1", 5125: "<u4"}[a["componentType"]]
    n = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}[a["type"]]
    return np.frombuffer(bytes(BIN), dt, a["count"] * n, v.get("byteOffset", 0) + a.get("byteOffset", 0)).reshape(a["count"], n)


def main(src, dst):
    G, BIN = glb_read(src)
    nodes = G["nodes"]; skin = G["skins"][0]
    parent_of = {c: i for i, n in enumerate(nodes) for c in n.get("children", [])}

    def world(i):
        M = trs(nodes[i])
        while i in parent_of:
            i = parent_of[i]; M = trs(nodes[i]) @ M
        return M

    W = {j: world(j) for j in skin["joints"]}
    by_old = {nodes[j]["name"]: j for j in skin["joints"]}
    miss = [k for k in RENAME if k not in by_old]
    if miss:
        raise SystemExit(f"missing joints {miss}")
    # hoof ground-contact centroid per ankle (vertices whose top weight is the ankle, y < 0.25)
    names = [nodes[j]["name"] for j in skin["joints"]]
    P, T = [], []
    for me in G["meshes"]:
        for p in me["primitives"]:
            Pp = acc(G, BIN, p["attributes"]["POSITION"]); J = acc(G, BIN, p["attributes"]["JOINTS_0"]).astype(int)
            Wt = acc(G, BIN, p["attributes"]["WEIGHTS_0"])
            P.append(Pp); T.append(J[np.arange(len(J)), Wt.argmax(1)])
    P = np.vstack(P); T = np.concatenate(T)
    for old, new in RENAME.items():
        nodes[by_old[old]]["name"] = new
    by_new = {nodes[j]["name"]: j for j in skin["joints"]}
    pelvis = by_new["bip01 pelvis"]
    new_ibm, new_j, report = [], [], {}
    # root
    root = len(nodes); Wr = np.eye(4); Wr[:3, 3] = W[pelvis][:3, 3]
    nodes.append({"name": "bip01", "children": [pelvis]})
    set_trs(nodes[root], Wr)
    if pelvis in parent_of:
        raise SystemExit("pelvis already has a parent; expected the CAT hub to be the scene root")
    set_trs(nodes[pelvis], np.linalg.inv(Wr) @ W[pelvis])
    for sc in G["scenes"]:
        sc["nodes"] = [root if n == pelvis else n for n in sc["nodes"]]
    new_ibm.append(np.linalg.inv(Wr)); new_j.append(root); W[root] = Wr
    # toes
    for toe, foot in TOES.items():
        f = by_new[foot]
        Q = P[T == skin["joints"].index(f)]
        c = Q[Q[:, 1] < 0.25].mean(0)
        Wt_ = W[f].copy(); Wt_[:3, 3] = c          # same orientation as the hock, at the hoof contact point
        k = len(nodes); nodes.append({"name": toe})
        set_trs(nodes[k], np.linalg.inv(W[f]) @ Wt_)
        nodes[f].setdefault("children", []).append(k)
        new_ibm.append(np.linalg.inv(Wt_)); new_j.append(k); W[k] = Wt_
        report[toe] = [round(float(v), 4) for v in c]
        report[foot + " (hock) y"] = round(float(W[f][1, 3]), 4)
    report["bip01 pelvis y"] = round(float(W[pelvis][1, 3]), 4)
    # append IBMs
    a = G["accessors"][skin["inverseBindMatrices"]]
    old_ibm = acc(G, BIN, skin["inverseBindMatrices"]).copy()
    ibm = np.vstack([old_ibm] + [m.T.reshape(1, 16) for m in new_ibm]).astype("<f4")
    while len(BIN) % 4:
        BIN.append(0)
    G["bufferViews"].append({"buffer": 0, "byteOffset": len(BIN), "byteLength": ibm.nbytes})
    BIN += ibm.tobytes()
    G["accessors"].append({"bufferView": len(G["bufferViews"]) - 1, "componentType": 5126, "count": len(ibm), "type": "MAT4"})
    skin["inverseBindMatrices"] = len(G["accessors"]) - 1
    skin["joints"] = skin["joints"] + new_j
    skin["skeleton"] = root
    G.pop("animations", None)
    G["buffers"][0]["byteLength"] = len(BIN)
    parent_of = {c: i for i, n in enumerate(nodes) for c in n.get("children", [])}
    err = max(np.abs(world(j) - W[j]).max() for j in W)
    js = json.dumps(G, separators=(",", ":")).encode(); js += b" " * (-len(js) % 4)
    out = struct.pack("<III", 0x46546C67, 2, 28 + len(js) + len(BIN))
    out += struct.pack("<II", len(js), 0x4E4F534A) + js + struct.pack("<II", len(BIN), 0x004E4942) + bytes(BIN)
    open(dst, "wb").write(out)
    report.update(out=dst, joints=len(skin["joints"]), max_world_change=float(err))
    print(json.dumps(report))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
