"""Quick software render of a .glb (no textures, flat grey shading): front and side views side by side, one PNG.
Usage: python -I glb_preview.py FILE.glb OUT.png [max_triangles]"""
import json
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw

path, out = sys.argv[1], sys.argv[2]
MAXT = int(sys.argv[3]) if len(sys.argv) > 3 else 400000
d = open(path, "rb").read()
jl = struct.unpack_from("<I", d, 12)[0]
j = json.loads(d[20:20 + jl])
binoff = 20 + jl + 8
CT = {5126: np.float32, 5125: np.uint32, 5123: np.uint16, 5121: np.uint8}
NC = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}


def acc(i):
    a = j["accessors"][i]
    bv = j["bufferViews"][a["bufferView"]]
    n = a["count"] * NC[a["type"]]
    arr = np.frombuffer(d, CT[a["componentType"]], n, binoff + bv.get("byteOffset", 0) + a.get("byteOffset", 0))
    return arr.reshape(a["count"], NC[a["type"]]) if NC[a["type"]] > 1 else arr


def mat(node):
    T = np.eye(4)
    if "matrix" in node:
        return np.array(node["matrix"]).reshape(4, 4).T
    x, y, z, w = node.get("rotation", [0, 0, 0, 1])
    R = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                  [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                  [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    T[:3, :3] = R * np.array(node.get("scale", [1, 1, 1]))
    T[:3, 3] = node.get("translation", [0, 0, 0])
    return T


tris = []
world = {}


def worlds(i, M):
    world[i] = M @ mat(j["nodes"][i])
    for c in j["nodes"][i].get("children", []):
        worlds(c, world[i])


for r in j["scenes"][j.get("scene", 0)]["nodes"]:
    worlds(r, np.eye(4))
hidden = set()


def hide(i, h):
    h = h or j["nodes"][i].get("extras", {}).get("inactive_in_prefab", False)
    if h:
        hidden.add(i)
    for c in j["nodes"][i].get("children", []):
        hide(c, h)


for r in j["scenes"][j.get("scene", 0)]["nodes"]:
    hide(r, False)
SHOW_HIDDEN = "--all" in sys.argv
for i, n in enumerate(j["nodes"]):
    if "mesh" not in n or i not in world or (i in hidden and not SHOW_HIDDEN):
        continue
    for p in j["meshes"][n["mesh"]]["primitives"]:
        P = acc(p["attributes"]["POSITION"]).astype(np.float64)
        Ph = np.c_[P, np.ones(len(P))]
        if "skin" in n and "JOINTS_0" in p["attributes"]:
            sk = j["skins"][n["skin"]]
            ibm = acc(sk["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1).astype(np.float64)
            JM = np.array([world[jn] @ ibm[k] for k, jn in enumerate(sk["joints"])])
            Jn = acc(p["attributes"]["JOINTS_0"]).astype(int)
            Wt = acc(p["attributes"]["WEIGHTS_0"]).astype(np.float64)
            out_p = np.zeros((len(P), 3))
            for k in range(4):
                out_p += Wt[:, k:k + 1] * np.einsum("nij,nj->ni", JM[Jn[:, k]], Ph)[:, :3]
            P = out_p
        else:
            P = (Ph @ world[i].T)[:, :3]
        I = acc(p["indices"]).reshape(-1, 3)
        tris.append(P[I])
T = np.concatenate(tris) if tris else np.zeros((0, 3, 3))
if len(T) > MAXT:
    T = T[np.random.default_rng(0).choice(len(T), MAXT, replace=False)]
S = 700
lo, hi = T.reshape(-1, 3).min(0), T.reshape(-1, 3).max(0)
size = (hi - lo).max()
img = Image.new("RGB", (2 * S, S), (235, 235, 235))
dr = ImageDraw.Draw(img)
light = np.array([0.4, 0.7, 0.6])
light /= np.linalg.norm(light)
for k, (ax_x, ax_d, sign) in enumerate(((0, 2, 1), (2, 0, -1))):         # front: x right, looking down -z ; side: z right
    nrm = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
    nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-12
    shade = np.abs(nrm @ light) * 170 + 50
    depth = T[:, :, ax_d].mean(1) * sign
    order = np.argsort(depth)
    for t in order:
        pts = [(k * S + 20 + (v[ax_x] * (1 if k == 0 else -1) - (lo[ax_x] if k == 0 else -hi[ax_x])) / size * (S - 40),
                S - 20 - (v[1] - lo[1]) / size * (S - 40)) for v in T[t]]
        c = int(shade[t])
        dr.polygon(pts, fill=(c, c, c))
dr.text((10, 10), f"{path.split(chr(92))[-1]}  front | side  tris {len(T)}  height {hi[1] - lo[1]:.2f}", fill=(0, 0, 0))
img.save(out)
print(out, "triangles", len(T), "bounds", lo.round(2), hi.round(2))
