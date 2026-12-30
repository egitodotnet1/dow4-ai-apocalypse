"""Pose an exported SM2 skinned GLB (donors\\sm2\\out\\cc_*.glb) with a decoded .sani clip and render frames - numpy
linear-blend skinning + a depth-sorted PIL painter (no Blender). Read-only on every input.

Usage (python -I):
  sm2_sani_pose.py GLB CLIP.sani OUTDIR [--frames 0,60,120 | --every N] [--views side,front,top,34] [--size 700]
                   [--bind] [--root-fixed] [--tag NAME]
Writes OUTDIR/TAG_fNNNN_VIEW.png (one panel per picture, fixed camera for the whole clip) and TAG_sheet_VIEW.png.
--fit-each centres every frame on itself (same scale). --bind renders the GLB's own bind pose with the same camera (reference). --root-fixed pins CENTRE to its frame-0
translation (shows the body motion without the clip's root drift)."""
import argparse
import io
import json
import math
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, str(Path(__file__).parent))
import sm2_sani_decode as S  # noqa: E402


def q2m(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


class Glb:
    def __init__(self, path):
        b = Path(path).read_bytes()
        jl = struct.unpack_from("<I", b, 12)[0]
        self.G = G = json.loads(b[20:20 + jl])
        self.BIN = b[20 + jl + 8:]
        self.nodes = G["nodes"]
        self.parent = {}
        for i, n in enumerate(self.nodes):
            for c in n.get("children", []):
                self.parent[c] = i
        sk = G["skins"][0]
        self.joints = sk["joints"]
        self.ibm = self.acc(sk["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1).astype(np.float64)
        order, seen = [], set()

        def visit(i):
            if i in seen:
                return
            if i in self.parent:
                visit(self.parent[i])
            seen.add(i); order.append(i)
        for i in range(len(self.nodes)):
            visit(i)
        self.order = order
        P, J, W, F, C = [], [], [], [], []
        off = 0
        imgs = {}
        for pr in G["meshes"][0]["primitives"]:
            p = self.acc(pr["attributes"]["POSITION"]).astype(np.float64)
            idx = self.acc(pr["indices"]).reshape(-1, 3).astype(np.int64)
            P.append(p); J.append(self.acc(pr["attributes"]["JOINTS_0"]).astype(np.int64))
            W.append(self.acc(pr["attributes"]["WEIGHTS_0"]).astype(np.float64))
            F.append(idx + off); off += len(p)
            col = np.tile([0.62, 0.6, 0.56], (len(idx), 1))
            try:
                mat = G["materials"][pr["material"]]
                t = mat["pbrMetallicRoughness"].get("baseColorTexture", {}).get("index")
                if t is not None:
                    if t not in imgs:
                        v = G["bufferViews"][G["images"][G["textures"][t]["source"]]["bufferView"]]
                        imgs[t] = np.asarray(Image.open(io.BytesIO(self.BIN[v["byteOffset"]:v["byteOffset"] + v["byteLength"]]))
                                             .convert("RGB"), np.float32) / 255
                    im = imgs[t]; h, w, _ = im.shape
                    uv = self.acc(pr["attributes"]["TEXCOORD_0"])[idx].mean(1)
                    col = im[(np.mod(uv[:, 1], 1) * (h - 1)).astype(int), (np.mod(uv[:, 0], 1) * (w - 1)).astype(int)] * 1.3
            except (KeyError, IndexError):
                pass
            C.append(col)
        self.P, self.J, self.W, self.F, self.C = map(np.vstack, (P, J, W, F, C))

    def acc(self, i):
        a = self.G["accessors"][i]; v = self.G["bufferViews"][a["bufferView"]]
        dt = {5126: "<f4", 5123: "<u2", 5125: "<u4", 5121: "u1"}[a["componentType"]]
        n = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}[a["type"]]
        return np.frombuffer(self.BIN, dt, a["count"] * n, v.get("byteOffset", 0) + a.get("byteOffset", 0)).reshape(a["count"], n)

    def world(self, local_of):
        """local_of(node_index) -> 4x4 parent-relative matrix; returns {node: world 4x4}."""
        Wm = {}
        for i in self.order:
            m = local_of(i)
            Wm[i] = Wm[self.parent[i]] @ m if i in self.parent else m
        return Wm

    def bind_local(self, i):
        n = self.nodes[i]; m = np.eye(4)
        m[:3, :3] = q2m(n.get("rotation", [0, 0, 0, 1])) * np.array(n.get("scale", [1, 1, 1]))
        m[:3, 3] = n.get("translation", [0, 0, 0])
        return m

    def skin(self, Wm):
        M = np.stack([Wm[j] @ self.ibm[k] for k, j in enumerate(self.joints)])  # (nj,4,4)
        out = np.zeros_like(self.P)
        ph = np.c_[self.P, np.ones(len(self.P))]
        for c in range(self.J.shape[1]):
            Mc = M[self.J[:, c]]
            out += self.W[:, c:c + 1] * np.einsum("nij,nj->ni", Mc, ph)[:, :3]
        return out


def view_matrix(view):
    yaw, pitch = {"front": (0, 8), "side": (90, 8), "left": (-90, 8), "back": (180, 8), "34": (35, 15),
                  "top": (0, 89.9), "under": (0, -89.9)}[view]
    y, p = math.radians(yaw), math.radians(pitch)
    ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    rx = np.array([[1, 0, 0], [0, math.cos(p), -math.sin(p)], [0, math.sin(p), math.cos(p)]])
    return rx @ ry


def paint(V, F, C, R, center, scale, size, label):
    P = (V - center) @ R.T
    sx = P[:, 0] * scale + size / 2
    sy = -P[:, 1] * scale + size / 2
    a, b, c = P[F[:, 0]], P[F[:, 1]], P[F[:, 2]]
    n = np.cross(b - a, c - a); n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-12
    light = np.array([0.35, 0.55, 0.75]); light /= np.linalg.norm(light)
    shade = 0.3 + 0.7 * np.abs(n @ light)
    col = np.clip(C * shade[:, None], 0, 1)
    depth = (a[:, 2] + b[:, 2] + c[:, 2]) / 3
    img = Image.new("RGB", (size, size), (238, 238, 236))
    dr = ImageDraw.Draw(img)
    xy = np.stack([sx[F], sy[F]], -1)
    for i in np.argsort(depth):  # far (low z after rotation: camera looks down -z) first
        dr.polygon([tuple(p) for p in xy[i]], fill=tuple((col[i] * 255).astype(int)))
    dr.text((8, 8), label, fill=(0, 0, 0))
    return img


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("glb"); ap.add_argument("clip"); ap.add_argument("outdir")
    ap.add_argument("--frames"); ap.add_argument("--every", type=int, default=0)
    ap.add_argument("--views", default="side,front,top")
    ap.add_argument("--size", type=int, default=700)
    ap.add_argument("--bind", action="store_true")
    ap.add_argument("--root-fixed", action="store_true")
    ap.add_argument("--tag")
    ap.add_argument("--gif", action="store_true", help="also write TAG_VIEW.gif at clip speed (frames only)")
    ap.add_argument("--fit-each", action="store_true", help="centre each frame on itself (same scale for all)")
    a = ap.parse_args()
    out = Path(a.outdir); out.mkdir(parents=True, exist_ok=True)
    g = Glb(a.glb)
    clip = S.decode(a.clip)
    tag = a.tag or Path(a.clip).stem
    names = clip["names"]; idx = {n: i for i, n in enumerate(names)}
    node_names = [n.get("name") for n in g.nodes]
    mapped = [nm for nm in node_names if nm in idx]
    print(f"{tag}: {len(mapped)} of {len(g.joints)} skin joints driven by the clip; "
          f"unmatched clip tracks: {[n for n in names if n not in set(node_names)]}")
    if a.frames:
        frames = [int(x) for x in a.frames.split(",")]
    else:
        step = a.every or max(1, clip["frames"] // 8)
        frames = list(range(0, clip["frames"], step))
    ci = idx.get("CENTRE")

    def local_of_frame(f):
        def lf(i):
            nm = node_names[i]
            if nm not in idx:
                return g.bind_local(i)
            k = idx[nm]
            m = g.bind_local(i)
            if clip["r_has"][k]:
                m[:3, :3] = q2m(clip["r"][f, k])
            if clip["t_has"][k]:
                m[:3, 3] = clip["t"][0 if (a.root_fixed and k == ci) else f, k]
            return m
        return lf

    bindV = g.skin(g.world(g.bind_local))
    posed = {f: g.skin(g.world(local_of_frame(f))) for f in frames}
    allV = np.vstack([bindV] + list(posed.values()))
    center = (allV.min(0) + allV.max(0)) / 2
    for view in a.views.split(","):
        R = view_matrix(view)
        if a.fit_each:
            ext = max(np.abs((V - (V.min(0) + V.max(0)) / 2) @ R.T)[:, :2].max() for V in [bindV] + list(posed.values())) * 1.04
        else:
            ext = np.abs((allV - center) @ R.T)[:, :2].max() * 1.04
        scale = a.size / 2 / ext
        cen = (lambda V: (V.min(0) + V.max(0)) / 2) if a.fit_each else (lambda V: center)
        tiles = []
        if a.bind:
            im = paint(bindV, g.F, g.C, R, cen(bindV), scale, a.size, f"BIND (GLB rest)  {view}")
            im.save(out / f"{tag}_bind_{view}.png"); tiles.append(im)
        for f in frames:
            im = paint(posed[f], g.F, g.C, R, cen(posed[f]), scale, a.size,
                       f"{tag}  frame {f}/{clip['frames'] - 1}  t={f / clip['fps']:.2f}s  {view}")
            im.save(out / f"{tag}_f{f:04d}_{view}.png"); tiles.append(im)
        if a.gif:
            fr_tiles = tiles[1:] if a.bind else tiles
            ms = int(1000 * (frames[1] - frames[0]) / clip["fps"]) if len(frames) > 1 else 100
            fr_tiles[0].save(out / f"{tag}_{view}.gif", save_all=True, append_images=fr_tiles[1:], duration=ms, loop=0)
            if len(fr_tiles) > 12:
                continue  # no contact sheet for long runs
        cols = min(4, len(tiles)); rows = -(-len(tiles) // cols); s = a.size // 2
        sheet = Image.new("RGB", (cols * s, rows * s), "white")
        for k, t in enumerate(tiles):
            sheet.paste(t.resize((s, s)), ((k % cols) * s, (k // cols) * s))
        sheet.save(out / f"{tag}_sheet_{view}.png")
    # numeric sanity: per-frame max vertex displacement vs frame 0 and bone-length preservation
    f0 = frames[0]
    for f in frames:
        dv = np.linalg.norm(posed[f] - posed[f0], axis=1)
        print(f"frame {f:4d}: max move vs f{f0} {dv.max():6.2f} m, median {np.median(dv):5.2f} m, "
              f"bbox {np.round(posed[f].max(0) - posed[f].min(0), 1).tolist()}")


if __name__ == "__main__":
    main()
