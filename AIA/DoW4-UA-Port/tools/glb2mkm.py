"""glb2mkm.py - a posed, static ModKit mesh (.mkmesh) from a glTF 2.0 .glb (Dominus Titan prefabs, Gladius units). 2026-12-09.

Usage:
  python -I glb2mkm.py IN.glb OUT_DIR NAME [--pick "MOUNT=WEAPON" ...] [--exclude TEXT ...] [--max-tex 2048] [--list]

What it does
- Poses every mesh with the file's own node transforms. Skinned meshes go through their joints (standard glTF skinning:
  joint world matrix x inverse bind matrix, weighted), so the result is the prefab's saved pose.
- Leaves out nodes marked extras.inactive_in_prefab (with everything under them) unless a --pick switches them on, plus any node
  whose path contains an --exclude text (defaults below) and any primitive whose material name contains "Holographic".
- --pick "LOOK AT LEFT ARM=Volcano Cannon" switches on the inactive option named exactly WEAPON under a path containing MOUNT.
- glTF is right-handed, Unity left-handed: x flips and triangle winding reverses; v flips (glTF UV origin is the image's top left).
- Writes OUT_DIR/NAME.mkmesh (one submesh per material) and OUT_DIR/<material>__albedo.png base-colour textures.
- --list prints every mesh node with its path and active state, and writes nothing.
"""
import argparse, json, os, re, struct, sys
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mkm_info import write_mkm

# whole-word patterns (12-09 fix: plain "Blast" also threw out every "Laser Blaster")
DEFAULT_EXCLUDE = [r"Minimap Hologram", r"\bEffect\b", r"\bHalo\b", r"\bBlast\b", r"Shield", r"support_weapons", r"Top Component", r"Hologram"]


def parse_anim(path):
    """Unity .anim (YAML, Generic): {bone path: {'r': [(t, xyzw)], 'p': [(t, xyz)], 's': [(t, xyz)]}} in Unity space."""
    out, sec, keys, t = {}, None, [], None
    num = r"(-?[0-9.]+(?:[eE][-+]?[0-9]+)?)"
    vre = re.compile(r"value: \{x: " + num + r", y: " + num + r", z: " + num + r"(?:, w: " + num + r")?\}")
    for line in open(path, encoding="utf-8", errors="replace"):
        if line.startswith("  m_"):
            sec = {"  m_RotationCurves:": "r", "  m_PositionCurves:": "p", "  m_ScaleCurves:": "s"}.get(line.rstrip(), None)
            keys = []; continue
        if sec is None: continue
        s = line.strip()
        if s.startswith("time:"): t = float(s[5:])
        elif s.startswith("value: {"):
            m = vre.search(s)
            if m and t is not None:
                v = tuple(float(x) for x in m.groups() if x is not None); keys.append((t, v)); t = None
        elif line.startswith("    path: "):
            out.setdefault(line[10:].rstrip("\r\n"), {})[sec] = keys; keys = []
    return out


def sample(keys, T):
    if not keys: return None
    if T <= keys[0][0]: return keys[0][1]
    for (t0, v0), (t1, v1) in zip(keys, keys[1:]):
        if t0 <= T <= t1:
            a = 0.0 if t1 == t0 else (T - t0) / (t1 - t0)
            v = tuple(x0 + (x1 - x0) * a for x0, x1 in zip(v0, v1))
            if len(v) == 4:
                if sum(x0 * x1 for x0, x1 in zip(v0, v1)) < 0: v = tuple(x0 - (x1 + x0) * a for x0, x1 in zip(v0, v1))   # shortest arc
                n = sum(x * x for x in v) ** 0.5 or 1.0; v = tuple(x / n for x in v)
            return v
    return keys[-1][1]
CT = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
NC = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}


def load_glb(path):
    d = open(path, "rb").read()
    assert d[:4] == b"glTF", "not a .glb"
    off, j, binc = 12, None, b""
    while off < len(d):
        ln, kind = struct.unpack_from("<II", d, off)
        chunk = d[off + 8: off + 8 + ln]
        if kind == 0x4E4F534A: j = json.loads(chunk)
        elif kind == 0x004E4942: binc = chunk
        off += 8 + ln
    return j, binc


def accessor(j, binc, i):
    a = j["accessors"][i]
    n, dt = NC[a["type"]], CT[a["componentType"]]
    cnt = a["count"]
    if "bufferView" not in a: return np.zeros((cnt, n), dtype=np.float32)
    bv = j["bufferViews"][a["bufferView"]]
    start = bv.get("byteOffset", 0) + a.get("byteOffset", 0)
    item = np.dtype(dt).itemsize * n
    stride = bv.get("byteStride", item)
    if stride == item:
        arr = np.frombuffer(binc, dtype=dt, count=cnt * n, offset=start).reshape(cnt, n)
    else:
        raw = np.frombuffer(binc, dtype=np.uint8, count=stride * (cnt - 1) + item, offset=start)
        arr = np.lib.stride_tricks.as_strided(raw, shape=(cnt, item), strides=(stride, 1)).copy().view(dt).reshape(cnt, n)
    arr = arr.astype(np.float64) if dt == np.float32 else arr
    if a.get("normalized") and dt != np.float32:
        arr = arr.astype(np.float64) / float(np.iinfo(dt).max)
    return arr


def local_matrix(nd):
    if "matrix" in nd: return np.array(nd["matrix"], dtype=np.float64).reshape(4, 4).T
    t = nd.get("translation", [0, 0, 0]); r = nd.get("rotation", [0, 0, 0, 1]); s = nd.get("scale", [1, 1, 1])
    x, y, z, w = r
    R = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                  [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                  [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    M = np.eye(4); M[:3, :3] = R * np.array(s)[None, :]; M[:3, 3] = t
    return M


def safe(name):
    return re.sub(r"[^A-Za-z0-9_.-]+", "_", name).strip("_") or "mat"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("glb"); ap.add_argument("out_dir"); ap.add_argument("name")
    ap.add_argument("--pick", action="append", default=[]); ap.add_argument("--exclude", action="append", default=[])
    ap.add_argument("--max-tex", type=int, default=2048); ap.add_argument("--list", action="store_true")
    ap.add_argument("--anim", help="Unity .anim clip (AssetRipper export) whose pose at --time replaces the prefab's saved pose")
    ap.add_argument("--time", type=float, default=0.0)
    ap.add_argument("--report", action="store_true", help="print every included mesh node with its posed bounds (Unity space)")
    ap.add_argument("--scene", default="all", help="all roots (legacy), default scene, or a zero-based scene index")
    a = ap.parse_args()
    anim = parse_anim(a.anim) if a.anim else {}
    if a.anim: print(f"clip {os.path.basename(a.anim)}: {len(anim)} animated bones, pose at t={a.time}")
    j, binc = load_glb(a.glb)
    nodes = j["nodes"]
    parent = {}
    for i, nd in enumerate(nodes):
        for c in nd.get("children", []): parent[c] = i
    roots = [i for i in range(len(nodes)) if i not in parent]
    selected = None
    if a.scene != "all":
        scenes = j.get("scenes", [])
        if a.scene != "default" and not a.scene.isdecimal():
            ap.error("--scene must be all, default or a zero-based scene index")
        h = j.get("scene", 0) if a.scene == "default" else int(a.scene)
        if h < 0 or h >= len(scenes):
            ap.error("scene index out of range")
        selected = set()
        visits = list(scenes[h].get("nodes", []))
        while visits:
            i = visits.pop()
            if i in selected or i < 0 or i >= len(nodes):
                ap.error("invalid scene graph")
            selected.add(i)
            visits.extend(nodes[i].get("children", []))
    picks = []
    for p in a.pick:
        m, w = p.split("=", 1); picks.append((m.strip(), w.strip()))
    excl = DEFAULT_EXCLUDE + a.exclude

    world = [None] * len(nodes); enabled = [False] * len(nodes); paths = [""] * len(nodes); picked_used = set()
    # pass 1: paths, and the picked options (each option often hangs under its own inactive holder node, e.g. 'Weapon 1')
    stack = [(r, "") for r in roots]
    while stack:
        i, ppath = stack.pop()
        name = nodes[i].get("name", ""); paths[i] = (ppath + "/" + name) if ppath else name
        for c in nodes[i].get("children", []): stack.append((c, paths[i]))
    forced = set()
    excl_re0 = [re.compile(x) for x in excl]
    for i, nd in enumerate(nodes):
        name = nd.get("name", ""); ppath = paths[i][: -len(name)] if name else paths[i]
        # 12-09 fix: never pick inside an excluded branch (the Minimap Hologram copy floated twice-size above the Warlord)
        if any(rx.search(seg) for seg in paths[i].split("/") for rx in excl_re0): continue
        segs = ppath.rstrip("/").split("/")
        for k, (m, w) in enumerate(picks):
            if name == w and m in segs:   # exact mount segment ('LOOK AT RIGHT ARM' must not match 'LOOK AT RIGHT ARM001')
                picked_used.add(k); x = i
                while x is not None: forced.add(x); x = parent.get(x)   # the pick and every holder above it
    # pass 2: poses and the on/off state
    excl_re = [re.compile(x) for x in excl]
    posed = 0
    stack = [(r, np.eye(4), True) for r in roots]
    while stack:
        i, pm, pen = stack.pop()
        nd = nodes[i]; name = nd.get("name", "")
        loc = nd
        if anim:
            rel = paths[i].split("/", 1)[1] if "/" in paths[i] else ""
            ak = anim.get(rel)
            if ak:
                # Unity (left-handed) -> glTF (right-handed): position x flips, quaternion y and z flip
                loc = {k: v for k, v in nd.items() if k != "matrix"}
                if "matrix" in nd:
                    M = local_matrix(nd); loc["translation"] = list(M[:3, 3])
                    sx = np.linalg.norm(M[:3, 0]); sy = np.linalg.norm(M[:3, 1]); sz = np.linalg.norm(M[:3, 2]); loc["scale"] = [sx, sy, sz]
                r = sample(ak.get("r"), a.time); p = sample(ak.get("p"), a.time); s = sample(ak.get("s"), a.time)
                if r: loc["rotation"] = [r[0], -r[1], -r[2], r[3]]
                if p: loc["translation"] = [-p[0], p[1], p[2]]
                if s: loc["scale"] = list(s)
                posed += 1
        world[i] = pm @ local_matrix(loc)
        inactive = bool(nd.get("extras", {}).get("inactive_in_prefab"))
        f = i in forced
        en = (pen or f) and (not inactive or f) and not any(x.search(name) for x in excl_re)
        enabled[i] = en and (selected is None or i in selected)
        for c in nd.get("children", []): stack.append((c, world[i], en))
    if anim: print(f"posed {posed} nodes from the clip")

    if a.list:
        for i, nd in enumerate(nodes):
            if "mesh" in nd: print(("ON  " if enabled[i] else "off ") + paths[i])
        return
    for k, (m, w) in enumerate(picks):
        if k not in picked_used: print(f"WARNING: pick '{m}={w}' matched nothing")

    mats_json = j.get("materials", [])
    groups = {}   # material index -> lists
    used_nodes = 0
    for i, nd in enumerate(nodes):
        if "mesh" not in nd or not enabled[i]: continue
        mesh = j["meshes"][nd["mesh"]]
        # the aim helpers ('LOOK AT ...') carry a tiny box mesh; their children (the guns) stay
        if nd.get("name", "").startswith("LOOK AT") and sum(j["accessors"][p["attributes"]["POSITION"]]["count"] for p in mesh["primitives"]) <= 64: continue
        skin = j["skins"][nd["skin"]] if "skin" in nd else None
        if skin is not None:
            ibm = accessor(j, binc, skin["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1) if "inverseBindMatrices" in skin else np.tile(np.eye(4), (len(skin["joints"]), 1, 1))
            jm = np.stack([world[jn] @ ibm[k] for k, jn in enumerate(skin["joints"])])
        used_nodes += 1
        for pr in mesh["primitives"]:
            if pr.get("mode", 4) != 4: continue
            mi = pr.get("material", -1)
            mname = mats_json[mi].get("name", f"mat{mi}") if mi >= 0 else "default"
            if "holographic" in mname.lower(): continue
            at = pr["attributes"]
            P = accessor(j, binc, at["POSITION"])[:, :3]
            N = accessor(j, binc, at["NORMAL"])[:, :3] if "NORMAL" in at else np.tile([0.0, 1.0, 0.0], (len(P), 1))
            UV = accessor(j, binc, at["TEXCOORD_0"])[:, :2] if "TEXCOORD_0" in at else np.zeros((len(P), 2))
            if "indices" in pr: I = accessor(j, binc, pr["indices"]).reshape(-1).astype(np.int64)
            else: I = np.arange(len(P), dtype=np.int64)
            Ph = np.hstack([P, np.ones((len(P), 1))])
            if skin is not None and "JOINTS_0" in at and "WEIGHTS_0" in at:
                J = accessor(j, binc, at["JOINTS_0"]).astype(np.int64); W = accessor(j, binc, at["WEIGHTS_0"]).astype(np.float64)
                ws = W.sum(axis=1, keepdims=True); ws[ws == 0] = 1; W = W / ws
                M = np.einsum("vk,vkab->vab", W, jm[J])          # per-vertex skin matrix
                Pw = np.einsum("vab,vb->va", M, Ph)[:, :3]
                Nw = np.einsum("vab,vb->va", M[:, :3, :3], N)
            else:
                M = world[i]
                Pw = (Ph @ M.T)[:, :3]
                Nw = N @ np.linalg.inv(M[:3, :3])                # inverse-transpose, applied as row vectors
            nl = np.linalg.norm(Nw, axis=1, keepdims=True); nl[nl == 0] = 1; Nw = Nw / nl
            g = groups.setdefault(mi, {"name": mname, "pos": [], "nrm": [], "uv": [], "idx": [], "n": 0})
            base = g["n"]
            Pu = Pw.copy(); Pu[:, 0] *= -1; Nu = Nw.copy(); Nu[:, 0] *= -1
            if a.report:
                lo, hi = Pu.min(axis=0), Pu.max(axis=0)
                print(f"  part {'/'.join(paths[i].split('/')[-3:])}: {len(P)} v, x {lo[0]:.1f}..{hi[0]:.1f} y {lo[1]:.1f}..{hi[1]:.1f} z {lo[2]:.1f}..{hi[2]:.1f} [{mname}]")
            Uu = UV.copy(); Uu[:, 1] = 1.0 - Uu[:, 1]
            g["pos"].append(Pu); g["nrm"].append(Nu); g["uv"].append(Uu)
            T = I.reshape(-1, 3)[:, [0, 2, 1]] + base             # winding reversed for the x flip
            g["idx"].append(T.reshape(-1)); g["n"] += len(P)

    if not groups: ap.error("no visible triangle primitives in this selection")
    os.makedirs(a.out_dir, exist_ok=True)
    mats, subs, allp = [], [], []
    for mi, g in sorted(groups.items()):
        albedo = ""
        if mi >= 0:
            pbr = mats_json[mi].get("pbrMetallicRoughness", {})
            bt = pbr.get("baseColorTexture")
            if bt is not None:
                img = j["images"][j["textures"][bt["index"]]["source"]]
                from PIL import Image
                import io
                bv = j["bufferViews"][img["bufferView"]]
                data = binc[bv.get("byteOffset", 0): bv.get("byteOffset", 0) + bv["byteLength"]]
                im = Image.open(io.BytesIO(data))
                im = im.convert("RGBA") if im.mode in ("RGBA", "LA", "P") else im.convert("RGB")
                if max(im.size) > a.max_tex:
                    k = a.max_tex / max(im.size); im = im.resize((max(1, int(im.size[0] * k)), max(1, int(im.size[1] * k))), Image.LANCZOS)
                albedo = safe(g["name"]) + "__albedo.png"
                im.save(os.path.join(a.out_dir, albedo))
        mats.append({"name": safe(g["name"]), "albedo": albedo, "mask": "", "flags": 0})
        P = np.vstack(g["pos"]); N = np.vstack(g["nrm"]); U = np.vstack(g["uv"]); I = np.concatenate(g["idx"])
        subs.append({"mat": len(mats) - 1, "pos": [tuple(map(float, p)) for p in P], "nrm": [tuple(map(float, n)) for n in N],
                     "uv": [tuple(map(float, u)) for u in U], "idx": [int(x) for x in I]})
        allp.append(P)
        print(f"  material {safe(g['name'])}: {len(P)} verts, {len(I) // 3} tris, texture {albedo or '-'}")
    if not subs: print("nothing to write"); return
    write_mkm(os.path.join(a.out_dir, a.name + ".mkmesh"), mats, subs)
    A = np.vstack(allp); lo, hi = A.min(axis=0), A.max(axis=0)
    print(f"{a.name}.mkmesh: {len(A)} verts from {used_nodes} mesh nodes; bbox x {lo[0]:.2f}..{hi[0]:.2f} y {lo[1]:.2f}..{hi[1]:.2f} z {lo[2]:.2f}..{hi[2]:.2f}"
          f" (size {hi[0]-lo[0]:.2f} x {hi[1]-lo[1]:.2f} x {hi[2]-lo[2]:.2f})")


if __name__ == "__main__":
    main()
