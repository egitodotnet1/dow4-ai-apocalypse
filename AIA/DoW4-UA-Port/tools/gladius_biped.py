"""Gladius Daemon Prince GLB (flat bones, generic names) -> 3ds Max Biped-named copy with a real hierarchy.

    python -I tools/gladius_biped.py IN.glb OUT.glb

Gladius .msh files store every bone as a world matrix with no parent, so the source GLB has 34 sibling joints.
This writes a copy where the joints are renamed by role (MEASURED 12-10 from bone positions + which vertices each
bone moves, see notes/daemon_bodies_2026-12-10.md), parented into a Biped tree, and each node's local TRS is
recomputed from its unchanged world matrix -> the bind pose, inverse bind matrices, weights and embedded textures
are untouched. A weightless 'bip01' root is added at the pelvis. Gladius animations are dropped (they were
authored for the flat skeleton). Units stay Gladius raw units (~144 tall).
"""
import json
import struct
import sys

import numpy as np

# gladius name -> (new name, parent new name)
ROLE = {
    "Bone001": ("bip01 pelvis", "bip01"),
    "Bone012": ("bip01 spine", "bip01 pelvis"),
    "Bone013": ("bip01 neck", "bip01 spine"),
    "Bone014": ("bip01 head", "bip01 neck"),
    ".Mouth": (".Mouth", "bip01 head"),
    # right arm (glTF -X)
    "Bone015": ("bip01 r upperarm", "bip01 neck"),
    "Bone016": ("bip01 r forearm", "bip01 r upperarm"),
    "Bone017": ("bip01 r hand", "bip01 r forearm"),
    "Bone018": ("bip01 r finger1", "bip01 r hand"),      # claw blades
    "Bone019": ("bip01 r finger0", "bip01 r hand"),      # inner-wrist digit
    "Bone020": ("bip01 r finger01", "bip01 r finger0"),
    # left arm (glTF +X)
    "Bone025": ("bip01 l upperarm", "bip01 neck"),
    "Bone026": ("bip01 l forearm", "bip01 l upperarm"),
    "Bone027": ("bip01 l hand", "bip01 l forearm"),
    "Bone028": ("bip01 l finger1", "bip01 l hand"),
    "Bone029": ("bip01 l finger0", "bip01 l hand"),
    "Bone030": ("bip01 l finger01", "bip01 l finger0"),
    # legs: Bone021 sits at +X = left; '(mirrored)' = right. Digitigrade: foot = hock, toe0 = toes on the ground
    "Bone021": ("bip01 l thigh", "bip01 pelvis"),
    "Bone022": ("bip01 l calf", "bip01 l thigh"),
    "Bone023": ("bip01 l foot", "bip01 l calf"),
    "Bone024": ("bip01 l toe0", "bip01 l foot"),
    "Bone021(mirrored)": ("bip01 r thigh", "bip01 pelvis"),
    "Bone022(mirrored)": ("bip01 r calf", "bip01 r thigh"),
    "Bone023(mirrored)": ("bip01 r foot", "bip01 r calf"),
    "Bone024(mirrored)": ("bip01 r toe0", "bip01 r foot"),
    # loincloth flap (front), names kept
    "Bone010": ("Bone010", "bip01 pelvis"),
    "Bone011": ("Bone011", "Bone010"),
    # tail chain, names kept
    "Bone002": ("Bone002", "bip01 pelvis"),
    **{f"Bone00{i}": (f"Bone00{i}", f"Bone00{i - 1}") for i in range(3, 9)},
}


def q2m(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def m2q(m):
    t = np.trace(m)
    if t > 0:
        s = np.sqrt(t + 1) * 2; return np.array([(m[2, 1] - m[1, 2]) / s, (m[0, 2] - m[2, 0]) / s, (m[1, 0] - m[0, 1]) / s, s / 4])
    i = int(np.argmax(np.diag(m)))
    if i == 0:
        s = np.sqrt(1 + m[0, 0] - m[1, 1] - m[2, 2]) * 2; return np.array([s / 4, (m[0, 1] + m[1, 0]) / s, (m[0, 2] + m[2, 0]) / s, (m[2, 1] - m[1, 2]) / s])
    if i == 1:
        s = np.sqrt(1 + m[1, 1] - m[0, 0] - m[2, 2]) * 2; return np.array([(m[0, 1] + m[1, 0]) / s, s / 4, (m[1, 2] + m[2, 1]) / s, (m[0, 2] - m[2, 0]) / s])
    s = np.sqrt(1 + m[2, 2] - m[0, 0] - m[1, 1]) * 2; return np.array([(m[0, 2] + m[2, 0]) / s, (m[1, 2] + m[2, 1]) / s, s / 4, (m[1, 0] - m[0, 1]) / s])


def trs(n):
    M = np.eye(4)
    if "matrix" in n:
        return np.array(n["matrix"]).reshape(4, 4).T
    S = np.diag(n.get("scale", [1, 1, 1]))
    M[:3, :3] = q2m(n.get("rotation", [0, 0, 0, 1])) @ S
    M[:3, 3] = n.get("translation", [0, 0, 0])
    return M


def set_trs(n, M):
    for k in ("matrix", "translation", "rotation", "scale"):
        n.pop(k, None)
    t = M[:3, 3]; A = M[:3, :3]
    sc = np.linalg.norm(A, axis=0); R = A / sc
    if np.linalg.det(R) < 0:
        sc[0] *= -1; R[:, 0] *= -1
    q = m2q(R); q /= np.linalg.norm(q)
    n["translation"] = [float(v) for v in t]; n["rotation"] = [float(v) for v in q]
    if np.abs(sc - 1).max() > 1e-6:
        n["scale"] = [float(v) for v in sc]


def main(src, dst):
    b = open(src, "rb").read()
    jl = struct.unpack("<I", b[12:16])[0]
    G = json.loads(b[20:20 + jl])
    bl = struct.unpack("<I", b[20 + jl:24 + jl])[0]
    BIN = bytearray(b[28 + jl:28 + jl + bl])
    nodes = G["nodes"]; skin = G["skins"][0]
    arm = skin["skeleton"]
    # world matrices of the joints (parents are DaemonPrince -> Armature, both identity; checked below)
    parent_of = {c: i for i, n in enumerate(nodes) for c in n.get("children", [])}

    def world(i):
        M = trs(nodes[i])
        while i in parent_of:
            i = parent_of[i]; M = trs(nodes[i]) @ M
        return M

    W = {j: world(j) for j in skin["joints"]}
    by_old = {nodes[j]["name"]: j for j in skin["joints"]}
    missing = set(by_old) - set(ROLE)
    if missing:
        raise SystemExit(f"unmapped joints: {sorted(missing)}")
    # new root joint 'bip01' at the pelvis position, axis-aligned
    root = len(nodes)
    Wr = np.eye(4); Wr[:3, 3] = W[by_old["Bone001"]][:3, 3]
    nodes.append({"name": "bip01"})
    W[root] = Wr
    by_new = {"bip01": root}
    for old, (new, _) in ROLE.items():
        nodes[by_old[old]]["name"] = new; by_new[new] = by_old[old]
    for j in list(W):
        nodes[j]["children"] = []
    nodes[arm]["children"] = [root]
    Warm = world(arm)
    set_trs(nodes[root], np.linalg.inv(Warm) @ Wr)
    for old, (new, par) in ROLE.items():
        j, p = by_old[old], by_new[par]
        nodes[p]["children"].append(j)
        set_trs(nodes[j], np.linalg.inv(W[p]) @ W[j])
    for n in nodes:
        if n.get("children") == []:
            n.pop("children")
    # skin: append root joint + its inverse bind matrix
    ibm_acc = G["accessors"][skin["inverseBindMatrices"]]
    bv = G["bufferViews"][ibm_acc["bufferView"]]
    off = bv.get("byteOffset", 0) + ibm_acc.get("byteOffset", 0)
    ibm = np.frombuffer(bytes(BIN[off:off + 64 * ibm_acc["count"]]), "<f4").reshape(-1, 16)
    ibm = np.vstack([ibm, np.linalg.inv(Wr).T.reshape(1, 16).astype(np.float32)])
    while len(BIN) % 4:
        BIN.append(0)
    G["bufferViews"].append({"buffer": 0, "byteOffset": len(BIN), "byteLength": ibm.nbytes})
    BIN += ibm.astype("<f4").tobytes()
    G["accessors"].append({"bufferView": len(G["bufferViews"]) - 1, "componentType": 5126, "count": len(ibm), "type": "MAT4"})
    skin["inverseBindMatrices"] = len(G["accessors"]) - 1
    skin["joints"] = skin["joints"] + [root]
    skin["skeleton"] = root
    G.pop("animations", None)
    G["buffers"][0]["byteLength"] = len(BIN)
    # verify: new world matrices == old world matrices
    parent_of = {c: i for i, n in enumerate(nodes) for c in n.get("children", [])}
    err = max(np.abs(world(j) - W[j]).max() for j in W)
    js = json.dumps(G, separators=(",", ":")).encode()
    js += b" " * (-len(js) % 4)
    while len(BIN) % 4:
        BIN.append(0)
    out = struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(js) + 8 + len(BIN))
    out += struct.pack("<II", len(js), 0x4E4F534A) + js + struct.pack("<II", len(BIN), 0x004E4942) + bytes(BIN)
    open(dst, "wb").write(out)
    print(json.dumps({"out": dst, "joints": len(skin["joints"]), "max_world_change": float(err)}))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
