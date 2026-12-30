"""Generic flat-bone GLB (Gladius) -> 3ds Max Biped-named copy with a real hierarchy, by preset.

    python -I tools/glb_biped_rename.py PRESET IN.glb OUT.glb

Like gladius_biped.py (Daemon Prince): joints renamed by role, re-parented, each local TRS recomputed from the
unchanged world matrix (bind pose, IBMs, weights, textures untouched), weightless 'bip01' root at the pelvis,
optional weightless toe joints at the ground-contact centroid of each foot's vertices. Animations dropped.
Roles MEASURED 12-10 from joint positions + top-weight vertex boxes + shared weights (notes/aia_hq_donor_map).
"""
import json
import os
import struct
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gladius_biped import trs, set_trs  # noqa: E402
from keeper_biped import glb_read, acc  # noqa: E402

PRESETS = {
    # Gladius ChaosSpaceMarines/ChaosTerminator: descriptive names; +X = left (Bicep_L at x +16)
    "gladius_chaos_terminator": {
        "pelvis": "Hips",
        "role": {
            "Hips": ("bip01 pelvis", "bip01"), "Chest": ("bip01 spine", "bip01 pelvis"),
            "Head": ("bip01 head", "bip01 spine"),
            "Shoulderpad_L": ("Shoulderpad_L", "bip01 spine"), "Shoulderpad_R": ("Shoulderpad_R", "bip01 spine"),
            "Bicep_L": ("bip01 l upperarm", "bip01 spine"), "Forearm_L": ("bip01 l forearm", "bip01 l upperarm"),
            "Hand_L": ("bip01 l hand", "bip01 l forearm"), "Thumb_L": ("bip01 l finger0", "bip01 l hand"),
            "Fingers1_L": ("bip01 l finger1", "bip01 l hand"), "Fingers2_L": ("bip01 l finger11", "bip01 l finger1"),
            "Bicep_R": ("bip01 r upperarm", "bip01 spine"), "Forearm_R": ("bip01 r forearm", "bip01 r upperarm"),
            "Hand_R": ("bip01 r hand", "bip01 r forearm"), "Thumb_R": ("bip01 r finger0", "bip01 r hand"),
            "Fingers1_R": ("bip01 r finger1", "bip01 r hand"), "Fingers2_R": ("bip01 r finger11", "bip01 r finger1"),
            "Thigh_L": ("bip01 l thigh", "bip01 pelvis"), "Shin_L": ("bip01 l calf", "bip01 l thigh"),
            "Foot_L": ("bip01 l foot", "bip01 l calf"),
            "Thigh_R": ("bip01 r thigh", "bip01 pelvis"), "Shin_R": ("bip01 r calf", "bip01 r thigh"),
            "Foot_R": ("bip01 r foot", "bip01 r calf"),
            # weapons: Gun (combi-bolter, +X) rides the left hand, Sword (-X) the right; the retarget maps 'weapon' to the hand
            "Gun": ("bip01 l weapon", "bip01 l hand"), "Bullets": ("Bullets", "bip01 l weapon"),
            "Muzzle0": ("Muzzle0", "bip01 l weapon"), "Muzzle1": ("Muzzle1", "bip01 l weapon"),
            "Sword": ("bip01 r weapon", "bip01 r hand"), "Effect": ("Effect", "bip01 r weapon"),
            "Buttplate": ("Buttplate", "bip01 pelvis"), "Skull": ("Skull", "bip01 pelvis"),
            "Tassle1": ("Tassle1", "bip01 pelvis"), "Tassle2": ("Tassle2", "Tassle1"),
            "Loin1": ("Loin1", "bip01 pelvis"), "Loin2": ("Loin2", "Loin1"),
        },
        "toes": {"bip01 l toe0": "bip01 l foot", "bip01 r toe0": "bip01 r foot"},
    },
    # 12-12 plan step 3.3 (OPUS): Gladius ChaosSpaceMarines/ChaosLord, MEASURED from joint positions + top-weight vertex boxes (+X = left):
    # Bone001 hips (y 55, 3621 verts), Bone002 chest + head (up to y 122), Bone005/006/007 shoulder 84 -> elbow 66 -> hand 52 (the right hand
    # holds the weapon: 914 verts), Bone008/009/010 thigh 46 -> knee 23 -> foot 7; Bone003/004 cape behind, Bone011-013 backpack spike, Bone014 tabard
    "gladius_chaos_lord": {
        "pelvis": "Bone001",
        "role": {
            "Bone001": ("bip01 pelvis", "bip01"), "Bone002": ("bip01 spine", "bip01 pelvis"),
            "Bone005": ("bip01 r upperarm", "bip01 spine"), "Bone006": ("bip01 r forearm", "bip01 r upperarm"), "Bone007": ("bip01 r hand", "bip01 r forearm"),
            "Bone005(mirrored)": ("bip01 l upperarm", "bip01 spine"), "Bone006(mirrored)": ("bip01 l forearm", "bip01 l upperarm"),
            "Bone007(mirrored)": ("bip01 l hand", "bip01 l forearm"),
            "Bone008": ("bip01 r thigh", "bip01 pelvis"), "Bone009": ("bip01 r calf", "bip01 r thigh"), "Bone010": ("bip01 r foot", "bip01 r calf"),
            "Bone008(mirrored)": ("bip01 l thigh", "bip01 pelvis"), "Bone009(mirrored)": ("bip01 l calf", "bip01 l thigh"),
            "Bone010(mirrored)": ("bip01 l foot", "bip01 l calf"),
            "Bone003": ("Cape1", "bip01 spine"), "Bone004": ("Cape2", "Cape1"), "Bone014": ("Loin1", "bip01 pelvis"),
            "Bone011": ("Spike1", "bip01 spine"), "Bone012": ("Spike2", "Spike1"), "Bone013": ("Spike3", "Spike2"),
            "Bone015": ("Bone015", "bip01 spine"), "Bone015(mirrored)": ("Bone015(mirrored)", "bip01 spine"),
            "Bone017": ("Bone017", "bip01 spine"), "Bone017(mirrored)": ("Bone017(mirrored)", "bip01 spine"),
        },
        "toes": {"bip01 l toe0": "bip01 l foot", "bip01 r toe0": "bip01 r foot"},
    },
    # Gladius ChaosSpaceMarines/WarpTalon: Bone004 at x +13 = left; BloodBone = chest + jump pack
    "gladius_warp_talon": {
        "pelvis": "Bone003",
        "role": {
            "Bone003": ("bip01 pelvis", "bip01"), "BloodBone": ("bip01 spine", "bip01 pelvis"),
            "Bone002": ("bip01 head", "bip01 spine"),
            ".Thruster0": (".Thruster0", "bip01 spine"), ".Thruster1": (".Thruster1", "bip01 spine"),
            "Bone004": ("bip01 l upperarm", "bip01 spine"), "Bone005": ("bip01 l forearm", "bip01 l upperarm"),
            "Bone006": ("bip01 l hand", "bip01 l forearm"),                       # lightning claw
            "Bone004(mirrored)": ("bip01 r upperarm", "bip01 spine"),
            "Bone005(mirrored)": ("bip01 r forearm", "bip01 r upperarm"),
            "Bone006(mirrored)": ("bip01 r hand", "bip01 r forearm"),
            "Bone007": ("bip01 l thigh", "bip01 pelvis"), "Bone008": ("bip01 l calf", "bip01 l thigh"),
            "Bone009": ("bip01 l foot", "bip01 l calf"),
            "Bone007(mirrored)": ("bip01 r thigh", "bip01 pelvis"), "Bone008(mirrored)": ("bip01 r calf", "bip01 r thigh"),
            "Bone009(mirrored)": ("bip01 r foot", "bip01 r calf"),
        },
        "toes": {"bip01 l toe0": "bip01 l foot", "bip01 r toe0": "bip01 r foot"},
    },
    # Gladius ChaosSpaceMarines/Obliterator: generic names; Bone007 at x -20 = right, '(mirrored)' = left
    "gladius_obliterator": {
        "pelvis": "Bone003",
        "role": {
            "Bone003": ("bip01 pelvis", "bip01"), "Bone001": ("bip01 spine", "bip01 pelvis"),
            "Bone011": ("bip01 head", "bip01 spine"),
            "Bone012": ("Bone012", "bip01 spine"),                     # shoulder-mounted cannon
            ".Muzzle0": (".Muzzle0", "Bone012"),
            "Bone007": ("bip01 r upperarm", "bip01 spine"), "Bone008": ("bip01 r forearm", "bip01 r upperarm"),
            "Bone009": ("bip01 r hand", "bip01 r forearm"),            # gun fist
            ".Muzzle1": (".Muzzle1", "bip01 r hand"), ".Muzzle2": (".Muzzle2", "bip01 r hand"),
            "Bone007(mirrored)": ("bip01 l upperarm", "bip01 spine"),
            "Bone008(mirrored)": ("bip01 l forearm", "bip01 l upperarm"),
            "Bone009(mirrored)": ("bip01 l hand", "bip01 l forearm"),
            "Bone004": ("bip01 r thigh", "bip01 pelvis"), "Bone005": ("bip01 r calf", "bip01 r thigh"),
            "RightFoot": ("bip01 r foot", "bip01 r calf"),
            "Bone004(mirrored)": ("bip01 l thigh", "bip01 pelvis"), "Bone005(mirrored)": ("bip01 l calf", "bip01 l thigh"),
            "LeftFoot": ("bip01 l foot", "bip01 l calf"),
        },
        "toes": {"bip01 l toe0": "bip01 l foot", "bip01 r toe0": "bip01 r foot"},
    },
}


def main(preset, src, dst):
    spec = PRESETS[preset]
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
    miss = sorted(set(by_old) - set(spec["role"]))
    if miss:
        raise SystemExit(f"unmapped joints: {miss}")
    P, T = [], []
    for me in G["meshes"]:
        for p in me["primitives"]:
            Pp = acc(G, BIN, p["attributes"]["POSITION"]); J = acc(G, BIN, p["attributes"]["JOINTS_0"]).astype(int)
            Wt = acc(G, BIN, p["attributes"]["WEIGHTS_0"])
            P.append(Pp); T.append(J[np.arange(len(J)), Wt.argmax(1)])
    P = np.vstack(P); T = np.concatenate(T)
    holder = parent_of.get(skin["joints"][0])           # Armature node (identity) holding the flat joints
    Whold = world(holder) if holder is not None else np.eye(4)
    pel_old = by_old[spec["pelvis"]]
    root = len(nodes); Wr = np.eye(4); Wr[:3, 3] = W[pel_old][:3, 3]
    nodes.append({"name": "bip01"}); W[root] = Wr
    for old, (new, _) in spec["role"].items():
        nodes[by_old[old]]["name"] = new
    by_new = {nodes[j]["name"]: j for j in skin["joints"]}; by_new["bip01"] = root
    for j in skin["joints"]:
        nodes[j].pop("children", None)
    if holder is not None:
        nodes[holder]["children"] = [c for c in nodes[holder].get("children", []) if c not in skin["joints"]] + [root]
    set_trs(nodes[root], np.linalg.inv(Whold) @ Wr)
    for old, (new, par) in spec["role"].items():
        j, p = by_old[old], by_new[par]
        nodes[p].setdefault("children", []).append(j)
        set_trs(nodes[j], np.linalg.inv(W[p]) @ W[j])
    new_j, new_ibm, report = [root], [np.linalg.inv(Wr)], {}
    for toe, foot in spec.get("toes", {}).items():
        f = by_new[foot]
        Q = P[T == skin["joints"].index(f)]
        lo = Q[:, 1].min() + 0.15 * (Q[:, 1].max() - Q[:, 1].min())
        c = Q[Q[:, 1] <= lo].mean(0); c[1] = Q[:, 1].min()
        Wt_ = W[f].copy(); Wt_[:3, 3] = c
        k = len(nodes); nodes.append({"name": toe})
        set_trs(nodes[k], np.linalg.inv(W[f]) @ Wt_)
        nodes[f].setdefault("children", []).append(k)
        new_j.append(k); new_ibm.append(np.linalg.inv(Wt_)); W[k] = Wt_
        report[toe] = [round(float(v), 3) for v in c]
        report[foot + " y"] = round(float(W[f][1, 3]), 3)
    report["bip01 pelvis y"] = round(float(W[pel_old][1, 3]), 3)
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
    for n in nodes:
        if n.get("children") == []:
            n.pop("children")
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
    main(*sys.argv[1:4])
