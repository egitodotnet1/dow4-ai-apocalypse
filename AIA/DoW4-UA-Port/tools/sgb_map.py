"""Dawn of War 1 (Definitive Edition / UA) .sgb map reader + exporter.

Read-only on the input. Writes JSON, machine-readable layers and preview PNGs.

Usage:
  python -I sgb_map.py <map.sgb> <out_maps_dir> [--mm <map_mm.tga>] [--icon <map_icon.tga>]

Format facts (verified on 8p_ultimate_apocalypse + ZZZ_Testing_Range_8p, see checks in JSON):
  DATAWMHD  u32 ver, u32 hmap_size, str mod ("DoWDE"), wstr name, wstr description, u32 ?
  DATAVDAT  u32 vw, u32 vh, f32 cell(2.0), u32 ?, f32 height_scale(0.25), u32 ?(30),
            u32 playable_w_m, u32 playable_h_m, ...
            -> playable area = (vw-1)*cell metres, centred on the origin
  DATAHMAP  u32 w, u32 h, u8[h][w]  heights = byte * height_scale (m)
            spacing = cell (2 m); covers 2x the playable width (decorative border)
            row index -> +z, column index -> +x, origin at grid centre
  DATATTYP  u32 ver, u32 w, u32 h, u8[2][h][w] (two class layers, playable vertex grid)
  DATAIMAP  u32 w, u32 h, u8[h][w]  designer impass paint (0 none, 1 impassable, 2 ?)
  DATAIMPA  u32 w, u32 h, f32 cell, u8[h][w]  "Passability Map" (playable, 2 m cells)
            observed classes: 2 walkable, 3 slope/cliff blocked, 7 painted impassable,
            1 flat but cut off (void / pits)  [class meaning inferred, see checks]
  DATAPRMP  u32 w, u32 h, f32 cell, u32, u32, u8[h][w]  clearance (0..7)
  DATAPASM  u32 w, u32 h, f32 cell, u16[h][w] sector ids + sector table
  FOLDENTL/FOLDENTY/DATAENTI  u32 id, u32 blueprint index, f32[9] rotation, f32[3] pos (x,y,z)
  DATAEBPT  u32 n, n * str  blueprint paths
  FOLDPLLS/FOLDPLYR  DATAINFO u32 player id; DATAEGRP u32 n, n * entity id
  FOLDSMKR/DATASMKD  u32 id, str name, str type, f32 x,y,z, f32[5] (index 3 = proximity radius)
  World frame: x = east (right on minimap), z = north (up on minimap), y = up, metres,
  origin = map centre.
"""
import hashlib
import json
import math
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sgb_chunky import read_chunky  # noqa: E402

import numpy as np  # noqa: E402

# --------------------------------------------------------------------------------------
# parsing helpers


def _str(b, o):
    n = struct.unpack_from("<I", b, o)[0]
    if n > len(b) - o - 4:
        raise ValueError("string overrun")
    return b[o + 4:o + 4 + n].decode("latin-1"), o + 4 + n


def _wstr(b, o):
    n = struct.unpack_from("<I", b, o)[0]
    if 2 * n > len(b) - o - 4:
        raise ValueError("wstring overrun")
    return b[o + 4:o + 4 + 2 * n].decode("utf-16-le"), o + 4 + 2 * n


def _grid_u8(b, off, w, h):
    if off + w * h > len(b):
        raise ValueError("grid overrun")
    return np.frombuffer(b, np.uint8, w * h, off).reshape(h, w).copy()


def parse_sgb(path):
    root = read_chunky(path)
    m = {"path": path}
    with open(path, "rb") as f:
        m["sha256"] = hashlib.sha256(f.read()).hexdigest()

    w = root.find("DATAWMHD").data
    ver, hsize = struct.unpack_from("<II", w, 0)
    mod, o = _str(w, 8)
    name, o = _wstr(w, o)
    desc, o = _wstr(w, o)
    tail = w[o:]
    m["header"] = {"version": ver, "hmap_size": hsize, "mod": mod, "name": name, "description": desc,
                   "tail_u32": list(struct.unpack_from("<%dI" % (len(tail) // 4), tail, 0))}

    v = root.find("DATAVDAT").data
    vw, vh, cell, vu1, hscale, vu2, pw, ph = struct.unpack_from("<IIfIfIII", v, 0)
    m["vdat"] = {"vw": vw, "vh": vh, "cell": cell, "u1": vu1, "height_scale": hscale, "u2": vu2,
                 "playable_w": pw, "playable_h": ph,
                 "rest_u32": list(struct.unpack_from("<%dI" % ((len(v) - 32) // 4), v, 32))}

    hm = root.find("DATAHMAP").data
    hw, hh = struct.unpack_from("<II", hm, 0)
    m["hmap"] = _grid_u8(hm, 8, hw, hh)

    tt = root.find("DATATTYP").data
    tver, tw, th = struct.unpack_from("<III", tt, 0)
    m["ttyp"] = np.stack([_grid_u8(tt, 12, tw, th), _grid_u8(tt, 12 + tw * th, tw, th)])
    m["ttyp_version"] = tver

    im = root.find("DATAIMAP").data
    iw, ih = struct.unpack_from("<II", im, 0)
    m["imap"] = _grid_u8(im, 8, iw, ih)

    ip = root.find("DATAIMPA").data
    pw_, ph_, pcell = struct.unpack_from("<IIf", ip, 0)
    m["impa"] = _grid_u8(ip, 12, pw_, ph_)
    m["impa_cell"] = pcell

    pr = root.find("DATAPRMP").data
    rw, rh, rcell, ru1, ru2 = struct.unpack_from("<IIfII", pr, 0)
    m["prmp"] = _grid_u8(pr, 20, rw, rh)
    m["prmp_hdr"] = [ru1, ru2]

    ps = root.find("DATAPASM").data
    sw, sh, scell = struct.unpack_from("<IIf", ps, 0)
    m["pasm"] = np.frombuffer(ps, np.uint16, sw * sh, 12).reshape(sh, sw).copy()

    # detail textures
    ds = root.find("DATADSHD")
    det = []
    if ds is not None:
        b = ds.data
        n = struct.unpack_from("<I", b, 0)[0]
        o = 4
        for _ in range(n):
            s, o = _str(b, o)
            tid = struct.unpack_from("<I", b, o)[0]
            o += 4
            det.append({"texture": s, "id": tid})
    m["detail_textures"] = det
    dt = root.find("DATADETT")
    if dt is not None:
        n = struct.unpack_from("<I", dt.data, 0)[0]
        side = int(round(math.sqrt(n)))
        m["dett"] = np.frombuffer(dt.data, np.uint32, n, 4).reshape(side, side).copy()
    hz = root.find("DATAHRZN")
    m["sky"] = _str(hz.data, 0)[0] if hz is not None else None

    # blueprints + entities
    eb = root.find("DATAEBPT").data
    n = struct.unpack_from("<I", eb, 0)[0]
    o = 4
    bps = []
    for _ in range(n):
        s, o = _str(eb, o)
        bps.append(s)
    m["blueprints"] = bps
    ents = []
    for f in root.find_all("FOLDENTY"):
        ei = f.find("DATAENTI").data
        eid, bpi = struct.unpack_from("<II", ei, 0)
        rot = struct.unpack_from("<9f", ei, 8)
        x, y, z = struct.unpack_from("<3f", ei, 44)
        sebd = f.find("DATASEBD")
        ents.append({"id": eid, "bp": bpi, "rot": rot, "pos": (x, y, z),
                     "sebd": sebd.data[0] if sebd is not None and sebd.data else None})
    m["entities"] = ents

    players = []
    for f in root.find_all("FOLDPLYR"):
        pid = struct.unpack_from("<I", f.find("DATAINFO").data, 0)[0]
        eg = f.find("DATAEGRP").data
        k = struct.unpack_from("<I", eg, 0)[0]
        players.append({"player_id": pid, "entities": list(struct.unpack_from("<%dI" % k, eg, 4))})
    m["players"] = players

    groups = []
    for f in root.find_all("FOLDESGP"):
        gi = f.find("DATAEGPI").data
        nm, _ = _str(gi, 4)
        eg = f.find("DATAEGRP").data
        k = struct.unpack_from("<I", eg, 0)[0]
        groups.append({"name": nm, "entities": list(struct.unpack_from("<%dI" % k, eg, 4))})
    m["egroups"] = groups

    markers = []
    for f in root.find_all("DATASMKD"):
        b = f.data
        mid = struct.unpack_from("<I", b, 0)[0]
        nm, o = _str(b, 4)
        typ, o = _str(b, o)
        vals = struct.unpack_from("<%df" % ((len(b) - o) // 4), b, o)
        markers.append({"id": mid, "name": nm, "type": typ, "pos": vals[0:3],
                        "radius": vals[6] if len(vals) > 6 else None, "raw_tail": [round(x, 3) for x in vals[3:]]})
    m["markers"] = markers

    # decals
    dec = []
    dtex = {}
    sm = root.find("DATASMAP")
    if sm is not None:
        b = sm.data
        n = struct.unpack_from("<I", b, 0)[0]
        o = 4
        for _ in range(n):
            s, o = _str(b, o)
            tid = struct.unpack_from("<I", b, o)[0]
            o += 4
            dtex[tid] = s
    de = root.find("DATAENTY")
    if de is not None:
        b = de.data
        n = struct.unpack_from("<I", b, 0)[0]
        for i in range(n):
            did, tid, a, c, s, r = struct.unpack_from("<IIffff", b, 4 + 24 * i)
            dec.append({"id": did, "tex": dtex.get(tid, str(tid)), "x": a, "z": c, "scale": s, "rot": r})
    m["decals"] = dec
    return m


# --------------------------------------------------------------------------------------
# geometry helpers

def frame(m):
    """Return dict with grid/world transforms."""
    vd = m["vdat"]
    cell = vd["cell"]
    play = (vd["vw"] - 1) * cell                 # playable width (m)
    play_h = (vd["vh"] - 1) * cell
    hh, hw = m["hmap"].shape
    ext = (hw - 1) * cell                          # full height-grid extent (m)
    return {"cell": cell, "play_w": play, "play_h": play_h, "ext": ext, "hw": hw, "hh": hh,
            "hscale": vd["height_scale"]}


def height_at(m, x, z):
    fr = frame(m)
    c = (x + fr["ext"] / 2) / fr["cell"]
    r = (z + fr["ext"] / 2) / fr["cell"]
    c0 = int(np.clip(math.floor(c), 0, fr["hw"] - 2))
    r0 = int(np.clip(math.floor(r), 0, fr["hh"] - 2))
    fc, frr = c - c0, r - r0
    a = m["hmap"].astype(float)
    h = (a[r0, c0] * (1 - fc) * (1 - frr) + a[r0, c0 + 1] * fc * (1 - frr)
         + a[r0 + 1, c0] * (1 - fc) * frr + a[r0 + 1, c0 + 1] * fc * frr)
    return h * fr["hscale"]


def playable_heights(m):
    """Height samples (m) covering the playable area, row = +z."""
    fr = frame(m)
    n = int(round(fr["play_w"] / fr["cell"])) + 1
    off = (fr["hw"] - n) // 2
    return m["hmap"][off:off + n, off:off + n].astype(np.float32) * fr["hscale"], off


def impa_cell_slope(m):
    """Max height difference (m) across each pathing cell's 4 corners, identity mapping."""
    fr = frame(m)
    ph, pw = m["impa"].shape
    n = pw + 1
    off = (fr["hw"] - n) // 2
    a = m["hmap"][off:off + n, off:off + n].astype(np.float32) * fr["hscale"]
    c = np.stack([a[:-1, :-1], a[:-1, 1:], a[1:, :-1], a[1:, 1:]])
    return c.max(0) - c.min(0)


def dilate(mask, r):
    out = mask.copy()
    for _ in range(r):
        o = out.copy()
        o[1:, :] |= out[:-1, :]
        o[:-1, :] |= out[1:, :]
        o[:, 1:] |= out[:, :-1]
        o[:, :-1] |= out[:, 1:]
        out = o
    return out


def components(mask):
    """4-connected components (labels, sizes) without scipy."""
    h, w = mask.shape
    lab = np.zeros((h, w), np.int32)
    sizes = []
    cur = 0
    for i in range(h):
        row = mask[i]
        for j in range(w):
            if row[j] and lab[i, j] == 0:
                cur += 1
                stack = [(i, j)]
                lab[i, j] = cur
                cnt = 0
                while stack:
                    y, x = stack.pop()
                    cnt += 1
                    if y > 0 and mask[y - 1, x] and lab[y - 1, x] == 0:
                        lab[y - 1, x] = cur; stack.append((y - 1, x))
                    if y < h - 1 and mask[y + 1, x] and lab[y + 1, x] == 0:
                        lab[y + 1, x] = cur; stack.append((y + 1, x))
                    if x > 0 and mask[y, x - 1] and lab[y, x - 1] == 0:
                        lab[y, x - 1] = cur; stack.append((y, x - 1))
                    if x < w - 1 and mask[y, x + 1] and lab[y, x + 1] == 0:
                        lab[y, x + 1] = cur; stack.append((y, x + 1))
                sizes.append(cnt)
    return lab, sizes


def rects_from_mask(mask):
    """Greedy cover of True cells by axis-aligned rectangles: list of (r0, c0, r1, c1) inclusive."""
    rem = mask.copy()
    h, w = rem.shape
    out = []
    for i in range(h):
        j = 0
        row = rem[i]
        while j < w:
            if row[j]:
                j2 = j
                while j2 + 1 < w and row[j2 + 1]:
                    j2 += 1
                i2 = i
                while i2 + 1 < h and rem[i2 + 1, j:j2 + 1].all():
                    i2 += 1
                rem[i:i2 + 1, j:j2 + 1] = False
                out.append((i, j, i2, j2))
                j = j2 + 1
            else:
                j += 1
    return out


def trace_loops(mask):
    """Closed boundary loops of True cells on the cell-corner grid (x = column, y = row).
    Walkable cells stay on the same side of every loop; returns list of [(x, y), ...]."""
    h, w = mask.shape
    m = np.zeros((h + 2, w + 2), bool)
    m[1:-1, 1:-1] = mask
    nxt = {}
    ys, xs = np.nonzero(m)
    for i, j in zip(ys.tolist(), xs.tolist()):
        x, y = j - 1, i - 1
        if not m[i - 1, j]:
            nxt.setdefault((x + 1, y), []).append((x, y))
        if not m[i + 1, j]:
            nxt.setdefault((x, y + 1), []).append((x + 1, y + 1))
        if not m[i, j - 1]:
            nxt.setdefault((x, y), []).append((x, y + 1))
        if not m[i, j + 1]:
            nxt.setdefault((x + 1, y + 1), []).append((x + 1, y))
    loops = []
    while nxt:
        start = next(iter(nxt))
        loop = [start]
        cur = start
        while True:
            outs = nxt.get(cur)
            if not outs:
                break
            n = outs.pop()
            if not outs:
                del nxt[cur]
            if n == start:
                break
            loop.append(n)
            cur = n
        if len(loop) >= 4:
            loops.append(loop)
    return loops


def simplify_closed(pts, tol):
    """Douglas-Peucker on a closed loop (keeps the two farthest-apart anchor points)."""
    if len(pts) < 5:
        return pts
    P = np.array(pts, float)
    i0 = 0
    d = ((P - P[i0]) ** 2).sum(1)
    i1 = int(np.argmax(d))

    def dp(a, b):
        idx = list(range(a, b + 1)) if b >= a else list(range(a, len(P))) + list(range(0, b + 1))
        seg = P[idx]
        out = [idx[0]]
        stack = [(0, len(idx) - 1)]
        keep = {0, len(idx) - 1}
        while stack:
            s, e = stack.pop()
            if e <= s + 1:
                continue
            A, B = seg[s], seg[e]
            AB = B - A
            L = np.hypot(*AB)
            mid = seg[s + 1:e]
            if L < 1e-9:
                dist = np.hypot(*(mid - A).T)
            else:
                dist = np.abs(AB[0] * (mid[:, 1] - A[1]) - AB[1] * (mid[:, 0] - A[0])) / L
            k = int(np.argmax(dist))
            if dist[k] > tol:
                keep.add(s + 1 + k)
                stack.append((s, s + 1 + k))
                stack.append((s + 1 + k, e))
        return [idx[t] for t in sorted(keep)]

    first = dp(i0, i1)
    second = dp(i1, i0)
    order = first + second[1:-1]
    return [tuple(P[k]) for k in order]


def polygon_area(pts):
    a = 0.0
    for (x0, y0), (x1, y1) in zip(pts, pts[1:] + pts[:1]):
        a += x0 * y1 - x1 * y0
    return a / 2.0


# --------------------------------------------------------------------------------------
# classification

KIND = [
    ("starting_position", "start_position"),
    ("strategic_point_flag", "strategic_point"),
    ("strategic_objective_struct", "critical_location"),
    ("relic_struct", "relic"),
    ("slag_deposit", "slag_deposit"),
]


def kind_of(bp):
    b = bp.lower()
    for key, k in KIND:
        if key in b:
            return k
    if "ambient_fx" in b or "\\fx\\" in b:
        return "fx"
    if "tree" in b or "plant" in b or "bush" in b:
        return "tree"
    if "rock" in b or "stone" in b or "boulder" in b:
        return "rock"
    return "structure"


def yaw_deg(rot):
    # rotation about +y from the 3x3 matrix (row-major as stored); sign convention unverified
    return round(math.degrees(math.atan2(rot[2], rot[0])), 2)


# --------------------------------------------------------------------------------------
# export


def build(m):
    fr = frame(m)
    bps = m["blueprints"]
    by_id = {e["id"]: e for e in m["entities"]}

    # start positions numbered by player order (matches the map's own _icon numbering)
    start_num = {}
    for idx, p in enumerate(m["players"]):
        for eid in p["entities"]:
            e = by_id.get(eid)
            if e is not None and kind_of(bps[e["bp"]]) == "start_position":
                start_num[eid] = idx + 1
    owner = {}
    for idx, p in enumerate(m["players"]):
        for eid in p["entities"]:
            owner[eid] = idx

    def ent_rec(e):
        x, y, z = e["pos"]
        g = height_at(m, x, z)
        rec = {"id": e["id"], "blueprint": bps[e["bp"]].split("\\")[-1].replace(".rgd", ""),
               "x": round(x, 2), "z": round(z, 2), "y": round(y, 2), "ground_y": round(g, 2),
               "yaw_deg": yaw_deg(e["rot"])}
        if e["id"] in owner:
            rec["owner_player"] = owner[e["id"]]
        return rec

    groups = {k: [] for _, k in KIND}
    objects = []
    for e in m["entities"]:
        k = kind_of(bps[e["bp"]])
        r = ent_rec(e)
        if k in groups:
            if k == "start_position":
                r["number"] = start_num.get(e["id"])
            groups[k].append(r)
        else:
            r["kind"] = k
            objects.append(r)
    groups["start_position"].sort(key=lambda r: (r.get("number") or 99))
    for k in ("strategic_point", "critical_location", "relic", "slag_deposit"):
        for i, r in enumerate(sorted(groups[k], key=lambda r: (-r["z"], r["x"]))):
            r["number"] = i + 1
        groups[k].sort(key=lambda r: r["number"])

    eg_named = {}
    for g in m["egroups"]:
        for eid in g["entities"]:
            eg_named.setdefault(eid, []).append(g["name"])
    for lst in list(groups.values()) + [objects]:
        for r in lst:
            if r["id"] in eg_named:
                r["scar_egroups"] = eg_named[r["id"]]

    # ---- heights
    ph, off = playable_heights(m)
    full = m["hmap"].astype(np.float32) * fr["hscale"]
    impa = m["impa"]
    walk = impa == 2
    pc = m["impa_cell"]
    # height per pathing cell (centre = mean of 4 corners)
    n = impa.shape[0] + 1
    o2 = (fr["hw"] - n) // 2
    a = m["hmap"][o2:o2 + n, o2:o2 + n].astype(np.float32) * fr["hscale"]
    cellh = (a[:-1, :-1] + a[:-1, 1:] + a[1:, :-1] + a[1:, 1:]) / 4
    lv, cnt = np.unique(np.round(cellh[walk] * 4) / 4, return_counts=True)
    order = np.argsort(-cnt)[:8]
    levels = [{"height_m": float(lv[i]), "share_of_walkable": round(float(cnt[i]) / max(1, walk.sum()), 4)} for i in order]

    # ---- checks
    errs = []
    for e in m["entities"]:
        x, y, z = e["pos"]
        errs.append(abs(height_at(m, x, z) - y))
    errs = np.array(errs) if errs else np.zeros(1)
    slope = impa_cell_slope(m)
    sl_flip = slope[::-1, :]
    checks = {
        "entity_y_vs_heightgrid": {"median_abs_err_m": round(float(np.median(errs)), 3),
                                   "within_1m": int((errs < 1).sum()), "of": int(len(errs))},
        "impa_orientation": {
            "mean_cell_relief_m_identity": {str(c): round(float(slope[impa == c].mean()), 3) for c in np.unique(impa)},
            "mean_cell_relief_m_flipped_rows": {str(c): round(float(sl_flip[impa == c].mean()), 3) for c in np.unique(impa)},
        },
    }
    ccount = {}
    for k in ("start_position", "strategic_point", "critical_location", "relic", "slag_deposit"):
        okc = 0
        for r in groups[k]:
            j = int((r["x"] + fr["play_w"] / 2) / pc)
            i = int((r["z"] + fr["play_h"] / 2) / pc)
            if 0 <= i < impa.shape[0] and 0 <= j < impa.shape[1]:
                # walkable within 1 cell (structures themselves may be painted impassable)
                if walk[max(0, i - 2):i + 3, max(0, j - 2):j + 3].any():
                    okc += 1
        ccount[k] = "%d/%d next to walkable cells" % (okc, len(groups[k]))
    checks["markers_on_walkable"] = ccount
    lab, sizes = components(walk)
    sizes_sorted = sorted(sizes, reverse=True)
    sp_labels = set()
    for r in groups["start_position"]:
        j = int((r["x"] + fr["play_w"] / 2) / pc)
        i = int((r["z"] + fr["play_h"] / 2) / pc)
        win = lab[max(0, i - 2):i + 3, max(0, j - 2):j + 3]
        sp_labels.update(int(v) for v in np.unique(win) if v)
    checks["walkable_components"] = {"count": len(sizes), "largest_cells": sizes_sorted[:5],
                                     "start_positions_in_components": sorted(sp_labels),
                                     "largest_component_label": int(np.argmax(sizes) + 1) if sizes else None}
    # imap vs impa cross-tab
    xt = {}
    for a_ in np.unique(m["imap"]):
        sel = m["imap"] == a_
        u, c = np.unique(impa[sel], return_counts=True)
        xt["imap=%d" % a_] = {("impa=%d" % uu): int(cc) for uu, cc in zip(u, c)}
    checks["imap_vs_impa"] = xt
    # decal frame check: cliff decals should sit on steep ground (centred frame)
    cl = [d for d in m["decals"] if "cliff" in d["tex"]]
    if cl:
        def relief_at(x, z):
            j = int((x + fr["play_w"] / 2) / pc)
            i = int((z + fr["play_h"] / 2) / pc)
            if 0 <= i < slope.shape[0] and 0 <= j < slope.shape[1]:
                return float(slope[max(0, i - 2):i + 3, max(0, j - 2):j + 3].max())
            return float("nan")
        r1 = np.array([relief_at(d["x"], d["z"]) for d in cl])
        r2 = np.array([relief_at(d["x"] - fr["play_w"] / 2, d["z"] - fr["play_h"] / 2) for d in cl])
        rnd = np.array([float(slope[i, j]) for i, j in zip(np.random.default_rng(1).integers(0, slope.shape[0], 2000), np.random.default_rng(2).integers(0, slope.shape[1], 2000))])
        checks["cliff_decals_relief"] = {"n": len(cl), "median_relief_centred_frame_m": round(float(np.nanmedian(r1)), 2),
                                         "median_relief_corner_frame_m": round(float(np.nanmedian(r2)), 2),
                                         "median_relief_random_cells_m": round(float(np.median(rnd)), 2)}

    # ---- blockers (for a DoW4 plugin): blocked = not walkable
    blocked = ~walk
    edge = blocked & dilate(walk, 3)
    rects_all = rects_from_mask(blocked)
    rects_edge = rects_from_mask(edge)

    def rect_world(rc):
        r0, c0, r1, c1 = rc
        x0 = -fr["play_w"] / 2 + c0 * pc
        x1 = -fr["play_w"] / 2 + (c1 + 1) * pc
        z0 = -fr["play_h"] / 2 + r0 * pc
        z1 = -fr["play_h"] / 2 + (r1 + 1) * pc
        return [round(x0, 2), round(z0, 2), round(x1, 2), round(z1, 2)]

    # outline + holes of the main walkable region (for PlayableArea + obstacle polygons)
    main = lab == (int(np.argmax(sizes)) + 1) if sizes else walk
    loops = trace_loops(main)

    def to_world(p):
        return [round(-fr["play_w"] / 2 + p[0] * pc, 2), round(-fr["play_h"] / 2 + p[1] * pc, 2)]

    poly_sets = {}
    for tol_cells in (1.0, 2.0):
        simp = [simplify_closed(lp, tol_cells) for lp in loops]
        simp = [s for s in simp if len(s) >= 3]
        areas = [abs(polygon_area(s)) for s in simp]
        if not simp:
            continue
        k_out = int(np.argmax(areas))
        outline = simp[k_out]
        holes = [s for i, s in enumerate(simp) if i != k_out]
        poly_sets[tol_cells] = (outline, holes)
    tol_rep = {}
    for tol_cells, (outline, holes) in poly_sets.items():
        tol_rep["%.0fm" % (tol_cells * pc)] = {"outline_vertices": len(outline), "holes": len(holes),
                                               "hole_vertices_total": int(sum(len(hh) for hh in holes)),
                                               "hole_vertices_max": int(max([len(hh) for hh in holes] or [0]))}
    outline2, holes2 = poly_sets.get(1.0, ([], []))

    impa_counts = {str(int(c)): int((impa == c).sum()) for c in np.unique(impa)}
    tt_counts = [{str(int(c)): int((m["ttyp"][L] == c).sum()) for c in np.unique(m["ttyp"][L])} for L in range(2)]

    sw = m["vdat"]
    out = {
        "source": {"file": os.path.basename(m["path"]), "sha256": m["sha256"], "format": "Relic Chunky .sgb (%s)" % m["header"]["mod"]},
        "name": m["header"]["name"],
        "description": m["header"]["description"],
        "coordinate_frame": {
            "units": "metres (DoW1 world units)",
            "origin": "map centre",
            "x": "east = right on the map's minimap/_icon",
            "z": "north = up on the map's minimap/_icon",
            "y": "up (height)",
            "verified_by": "start positions numbered by player order match the numbers printed on the map's own _icon.tga; entity y matches the height grid",
        },
        "size": {
            "playable_m": [fr["play_w"], fr["play_h"]],
            "height_grid": {"samples": [fr["hw"], fr["hh"]], "spacing_m": fr["cell"], "extent_m": fr["ext"],
                            "note": "height grid covers %.0f m: the playable square plus a %.0f m decorative border on each side" % (fr["ext"], (fr["ext"] - fr["play_w"]) / 2),
                            "height_scale_m_per_unit": fr["hscale"]},
            "pathing_grid": {"cells": list(impa.shape[::-1]), "cell_m": pc, "covers": "playable area"},
            "vdat_raw": sw,
        },
        "heights": {
            "playable": {"min_m": float(ph.min()), "max_m": float(ph.max()), "mean_m": round(float(ph.mean()), 2),
                         "p05_m": float(np.percentile(ph, 5)), "p50_m": float(np.percentile(ph, 50)), "p95_m": float(np.percentile(ph, 95))},
            "full_extent": {"min_m": float(full.min()), "max_m": float(full.max()), "mean_m": round(float(full.mean()), 2)},
            "walkable_levels": levels,
        },
        "pathing": {
            "impa_class_counts": impa_counts,
            "impa_class_meaning_inferred": {"2": "walkable", "3": "blocked by slope (cliff band)", "7": "blocked by painted impass (IMAP=1)", "1": "flat but cut off by cliffs (void, pits); not reachable"},
            "imap_counts": {str(int(c)): int((m["imap"] == c).sum()) for c in np.unique(m["imap"])},
            "walkable_share": round(float(walk.mean()), 4),
            "blocked_share": round(float(blocked.mean()), 4),
            "blocker_rectangles_2m": {"all_blocked_cells": len(rects_all), "edge_band_6m": len(rects_edge)},
            "outline_and_hole_polygons": tol_rep,
            "outline_note": "outer contour of the main walkable region (use as PlayableArea) + inner contours (holes = obstacle polygons); simplified with Douglas-Peucker at the given tolerance",
        },
        "terrain_types": {"layers": tt_counts, "note": "two painted class layers on the playable 2 m vertex grid; layer1 1/2/3 look like cover (craters / bunker / rubble fields), meaning unverified"},
        "textures": {"detail_textures": m["detail_textures"],
                     "detail_tile_counts": ({str(int(k)): int(v) for k, v in zip(*np.unique(m["dett"], return_counts=True))} if "dett" in m else None),
                     "sky": m["sky"]},
        "markers": {
            "start_positions": groups["start_position"],
            "strategic_points": groups["strategic_point"],
            "critical_locations": groups["critical_location"],
            "relics": groups["relic"],
            "slag_deposits": groups["slag_deposit"],
        },
        "counts": {
            "start_positions": len(groups["start_position"]),
            "strategic_points": len(groups["strategic_point"]),
            "critical_locations": len(groups["critical_location"]),
            "relics": len(groups["relic"]),
            "slag_deposits": len(groups["slag_deposit"]),
            "world_objects": len(objects),
            "scar_markers": len(m["markers"]),
            "decals": len(m["decals"]),
        },
        "world_objects_by_blueprint": {},
        "world_objects": objects,
        "scar_egroups": m["egroups"],
        "scar_markers": [{"name": k["name"], "type": k["type"], "x": round(k["pos"][0], 2), "z": round(k["pos"][2], 2),
                          "y": round(k["pos"][1], 2), "radius": k["radius"]} for k in m["markers"]],
        "players": [{"index": i, "player_id": p["player_id"], "entities": p["entities"]} for i, p in enumerate(m["players"])],
        "decal_textures": sorted({d["tex"] for d in m["decals"]}),
        "checks": checks,
    }
    for r in objects:
        out["world_objects_by_blueprint"][r["blueprint"]] = out["world_objects_by_blueprint"].get(r["blueprint"], 0) + 1
    blockers = {"map": out["name"], "cell_m": pc, "frame": "x east, z north, metres, origin map centre",
                "playable_outline_2m": [to_world(p) for p in outline2],
                "hole_polygons_2m": [[to_world(p) for p in hh] for hh in holes2],
                "rects_all_blocked": [rect_world(r) for r in rects_all],
                "rects_edge_band_6m": [rect_world(r) for r in rects_edge]}
    return out, blockers


# --------------------------------------------------------------------------------------
# previews

def _font(size):
    from PIL import ImageFont
    for fn in ("arialbd.ttf", "arial.ttf", "DejaVuSans.ttf"):
        try:
            return ImageFont.truetype(fn, size)
        except OSError:
            pass
    return ImageFont.load_default()


def shade(h, spacing, zf=2.0):
    """Lambert hillshade; h rows = north->south (display order)."""
    gy, gx = np.gradient(h * zf, spacing)       # gy: d/d(row) (southward), gx: d/d(col) (east)
    nx, ny, nz = -gx, -gy, np.ones_like(h)
    L = np.array([-1.0, -1.0, 1.2])              # light from upper-left (north-west)
    L /= np.linalg.norm(L)
    nn = np.sqrt(nx * nx + ny * ny + nz * nz)
    s = (nx * L[0] + ny * L[1] + nz * L[2]) / nn
    return np.clip(s, 0, 1)


def colour_ramp(h, hmax):
    stops = np.array([0.0, 0.12, 0.3, 0.47, 0.7, 1.0]) * max(hmax, 1e-3)
    cols = np.array([[35, 38, 55], [80, 95, 85], [140, 135, 100], [185, 165, 125], [215, 205, 185], [255, 255, 255]], float)
    out = np.zeros(h.shape + (3,))
    for c in range(3):
        out[..., c] = np.interp(h, stops, cols[:, c])
    return out


def hillshade_rgb(h_disp, spacing, hmax):
    s = shade(h_disp, spacing)
    rgb = colour_ramp(h_disp, hmax) * (0.35 + 0.75 * s)[..., None]
    return np.clip(rgb, 0, 255).astype(np.uint8)


PATH_COL = {1: (25, 25, 35), 2: (200, 200, 190), 3: (235, 140, 40), 7: (215, 35, 35)}


def make_previews(m, out, prev_dir, stem, mm_path=None, icon_path=None, px=1024, blockers=None):
    from PIL import Image, ImageDraw
    os.makedirs(prev_dir, exist_ok=True)
    fr = frame(m)
    hmax = max(float(m["hmap"].max()) * fr["hscale"], 1.0)
    files = {}

    # full extent hillshade (+z up => flip rows)
    full = m["hmap"].astype(np.float32)[::-1, :] * fr["hscale"]
    img = Image.fromarray(hillshade_rgb(full, fr["cell"], hmax))
    d = ImageDraw.Draw(img)
    k = (fr["hw"] - 1) / fr["ext"]
    x0 = (fr["ext"] - fr["play_w"]) / 2 * k
    d.rectangle([x0, x0, x0 + fr["play_w"] * k, x0 + fr["play_h"] * k], outline=(0, 220, 255), width=2)
    d.text((x0 + 4, x0 + 4), "playable %dx%d m" % (fr["play_w"], fr["play_h"]), fill=(0, 220, 255), font=_font(16))
    d.text((6, 6), "%s  height grid %dx%d @ %.0f m (%.0f m)  N up" % (out["name"], fr["hw"], fr["hh"], fr["cell"], fr["ext"]), fill=(255, 255, 255), font=_font(16))
    p = os.path.join(prev_dir, stem + "_height_full.png")
    img.save(p)
    files["height_full"] = p

    # playable hillshade at px x px
    ph, _ = playable_heights(m)
    ph_disp = ph[::-1, :]
    hs = hillshade_rgb(ph_disp, fr["cell"], hmax)
    base = Image.fromarray(hs).resize((px, px), Image.BILINEAR)
    b2 = base.copy()
    d = ImageDraw.Draw(b2)
    _legend(d, [("height %.0f m" % 0, tuple(int(v) for v in colour_ramp(np.array([0.0]), hmax)[0])),
                ("height %.0f m" % (hmax / 2), tuple(int(v) for v in colour_ramp(np.array([hmax / 2]), hmax)[0])),
                ("height %.0f m" % hmax, tuple(int(v) for v in colour_ramp(np.array([hmax]), hmax)[0]))],
            title="%s - hillshade, playable %d m, N up" % (out["name"], fr["play_w"]))
    p = os.path.join(prev_dir, stem + "_height.png")
    b2.save(p)
    files["height"] = p

    # pathing mask
    impa = m["impa"][::-1, :]
    rgb = np.zeros(impa.shape + (3,), np.uint8)
    rgb[:] = (255, 0, 255)
    for c, col in PATH_COL.items():
        rgb[impa == c] = col
    pm = Image.fromarray(rgb).resize((px, px), Image.NEAREST)
    d = ImageDraw.Draw(pm)
    _legend(d, [("walkable (2)", PATH_COL[2]), ("cliff / slope blocked (3)", PATH_COL[3]),
                ("painted impassable (7)", PATH_COL[7]), ("cut-off flat ground (1)", PATH_COL[1])],
            title="%s - pathing %dx%d @ %.0f m, N up" % (out["name"], m["impa"].shape[1], m["impa"].shape[0], m["impa_cell"]))
    p = os.path.join(prev_dir, stem + "_impassable.png")
    pm.save(p)
    files["impassable"] = p

    # blocker polygons (outline = playable area, holes = obstacles) over the pathing mask
    if blockers and blockers.get("playable_outline_2m"):
        bp = Image.fromarray(rgb).resize((px, px), Image.NEAREST)
        bp = Image.blend(bp, Image.new("RGB", bp.size, (0, 0, 0)), 0.45)
        d = ImageDraw.Draw(bp)
        s = px / fr["play_w"]

        def W2P(q):
            return ((q[0] + fr["play_w"] / 2) * s, (fr["play_h"] / 2 - q[1]) * s)

        ol = [W2P(q) for q in blockers["playable_outline_2m"]]
        d.line(ol + ol[:1], fill=(0, 230, 255), width=3)
        for hpoly in blockers["hole_polygons_2m"]:
            hp = [W2P(q) for q in hpoly]
            d.line(hp + hp[:1], fill=(255, 60, 220), width=2)
        rep = out["pathing"]["outline_and_hole_polygons"].get("2m", {})
        _legend(d, [("playable outline: %d vertices" % rep.get("outline_vertices", 0), (0, 230, 255)),
                    ("obstacle polygons: %d (%d vertices)" % (rep.get("holes", 0), rep.get("hole_vertices_total", 0)), (255, 60, 220))],
                title="%s - blockers from pathing (2 m tolerance), N up" % out["name"])
        p = os.path.join(prev_dir, stem + "_blockers.png")
        bp.save(p)
        files["blockers"] = p

    # markers over hillshade + translucent blocked overlay
    ov = np.zeros(impa.shape + (4,), np.uint8)
    ov[impa == 3] = (235, 140, 40, 110)
    ov[impa == 7] = (215, 35, 35, 150)
    ov[impa == 1] = (0, 0, 0, 90)
    ovl = Image.fromarray(ov, "RGBA").resize((px, px), Image.NEAREST)
    mk = base.convert("RGBA")
    mk.alpha_composite(ovl)
    mk = mk.convert("RGB")
    _draw_markers(mk, out, fr, px)
    d = ImageDraw.Draw(mk)
    _legend(d, MARKER_LEGEND, title="%s - markers, N up (%d m)" % (out["name"], fr["play_w"]))
    p = os.path.join(prev_dir, stem + "_markers.png")
    mk.save(p)
    files["markers"] = p

    # numeric orientation check: lit minimap pixels vs "not cut-off" pathing cells (central 80% band)
    if mm_path and os.path.exists(mm_path):
        mmg = np.asarray(Image.open(mm_path).convert("L").resize(m["impa"].shape[::-1], Image.BILINEAR)).astype(float)
        lit = mmg > 50
        g = m["impa"] != 1                     # ground that is not void/pit, row 0 = south
        h_ = g.shape[0]
        band = slice(int(0.1 * h_), int(0.9 * h_))
        res = {}
        for lab, gg in (("identity_zup", g[::-1, :]), ("rows_as_stored", g), ("mirror_x_zup", g[::-1, ::-1]), ("transpose_zup", g.T[::-1, :])):
            a_, b_ = lit[band], gg[band]
            res[lab] = round(float((a_ & b_).sum()) / max(1, float((a_ | b_).sum())), 3)
        out["checks"]["minimap_iou_central_band"] = res
        top = int(np.argmax(mmg.mean(1) > 40))
        bot = int(np.argmax(mmg.mean(1)[::-1] > 40))
        out["checks"]["minimap_black_margin_rows"] = {"top": top, "bottom": bot, "of": int(mmg.shape[0]),
                                                      "note": "minimap is black in these edge bands although pathing/entities extend there"}

    # markers over the map's own minimap (orientation check)
    for tag, src in (("minimap", mm_path), ("icon", icon_path)):
        if src and os.path.exists(src):
            mm = Image.open(src).convert("RGB").resize((px, px), Image.BILINEAR)
            _draw_markers(mm, out, fr, px, props=False)
            d = ImageDraw.Draw(mm)
            _legend(d, MARKER_LEGEND[:5], title="my markers over the map's own %s (%s)" % (tag, os.path.basename(src)))
            p = os.path.join(prev_dir, stem + "_markers_on_%s.png" % tag)
            mm.save(p)
            files["markers_on_" + tag] = p

    # machine-readable layers for the port (+z up display order is NOT used here: row 0 = south/-z, like the .sgb)
    lay = os.path.join(os.path.dirname(prev_dir), stem + "_layers")
    os.makedirs(lay, exist_ok=True)
    Image.fromarray(m["hmap"]).save(os.path.join(lay, "height_u8_rowZ.png"))
    Image.fromarray(m["impa"]).save(os.path.join(lay, "pathing_impa_u8_rowZ.png"))
    Image.fromarray(m["ttyp"][0]).save(os.path.join(lay, "ttyp0_u8_rowZ.png"))
    Image.fromarray(m["ttyp"][1]).save(os.path.join(lay, "ttyp1_u8_rowZ.png"))
    with open(os.path.join(lay, "README.txt"), "w", encoding="utf-8") as f:
        f.write("Raw layers from %s (sha256 %s)\n" % (os.path.basename(m["path"]), m["sha256"]))
        f.write("Row 0 = south (-z), column 0 = west (-x); images look upside-down vs the minimap on purpose.\n")
        f.write("height_u8_rowZ.png: %dx%d samples, %.1f m spacing, covers %.0f m centred; metres = value * %.2f\n"
                % (fr["hw"], fr["hh"], fr["cell"], fr["ext"], fr["hscale"]))
        f.write("pathing_impa_u8_rowZ.png: %dx%d cells of %.1f m over the playable %.0f m; 2 walkable, 3 cliff, 7 painted, 1 cut-off\n"
                % (m["impa"].shape[1], m["impa"].shape[0], m["impa_cell"], fr["play_w"]))
        f.write("ttyp*_u8_rowZ.png: %dx%d playable vertex grid, painted terrain classes (meaning unverified)\n" % (m["ttyp"].shape[2], m["ttyp"].shape[1]))
    files["layers_dir"] = lay
    return files


MARKER_LEGEND = [
    ("start position (number = player slot)", (255, 255, 255)),
    ("strategic point", (255, 220, 0)),
    ("critical location", (255, 60, 60)),
    ("relic", (190, 90, 255)),
    ("slag deposit", (60, 230, 90)),
    ("structure / wall / tower", (80, 200, 255)),
    ("rock", (150, 150, 150)),
]


def _legend(d, items, title=None):
    f = _font(15)
    y = 8
    w = 12 + max([d.textlength(t, font=f) for t, _ in items] + [d.textlength(title or "", font=f)]) + 28
    hgt = 10 + 20 * (len(items) + (1 if title else 0))
    d.rectangle([4, 4, 4 + w, 4 + hgt], fill=(0, 0, 0))
    if title:
        d.text((10, y), title, fill=(255, 255, 255), font=f)
        y += 20
    for t, col in items:
        d.rectangle([10, y + 2, 24, y + 14], fill=col, outline=(0, 0, 0))
        d.text((30, y), t, fill=(255, 255, 255), font=f)
        y += 20


def _draw_markers(img, out, fr, px, props=True):
    from PIL import ImageDraw
    d = ImageDraw.Draw(img)
    s = px / fr["play_w"]

    def P(r):
        return ((r["x"] + fr["play_w"] / 2) * s, (fr["play_h"] / 2 - r["z"]) * s)

    if props:
        for r in out["world_objects"]:
            x, y = P(r)
            if r["kind"] == "structure":
                d.rectangle([x - 3, y - 3, x + 3, y + 3], fill=(80, 200, 255), outline=(0, 0, 0))
            elif r["kind"] == "rock":
                d.ellipse([x - 2, y - 2, x + 2, y + 2], fill=(150, 150, 150))
    mk = out["markers"]
    fsmall = _font(13)
    for r in mk["strategic_points"]:
        x, y = P(r)
        d.ellipse([x - 6, y - 6, x + 6, y + 6], fill=(255, 220, 0), outline=(0, 0, 0), width=2)
    for r in mk["slag_deposits"]:
        x, y = P(r)
        d.rectangle([x - 6, y - 6, x + 6, y + 6], fill=(60, 230, 90), outline=(0, 0, 0), width=2)
    for r in mk["relics"]:
        x, y = P(r)
        d.polygon([(x, y - 9), (x + 8, y + 6), (x - 8, y + 6)], fill=(190, 90, 255), outline=(0, 0, 0))
    for r in mk["critical_locations"]:
        x, y = P(r)
        d.polygon([(x, y - 10), (x + 10, y), (x, y + 10), (x - 10, y)], fill=(255, 60, 60), outline=(0, 0, 0))
        d.text((x + 11, y - 8), "C%d" % r["number"], fill=(255, 90, 90), font=fsmall, stroke_width=2, stroke_fill=(0, 0, 0))
    fbig = _font(30)
    for r in mk["start_positions"]:
        x, y = P(r)
        d.ellipse([x - 16, y - 16, x + 16, y + 16], outline=(255, 255, 255), width=3)
        t = str(r.get("number"))
        tw = d.textlength(t, font=fbig)
        d.text((x - tw / 2, y - 17), t, fill=(255, 255, 255), font=fbig, stroke_width=3, stroke_fill=(0, 0, 0))


# --------------------------------------------------------------------------------------

def main(argv):
    args = list(argv)
    mm = icon = None
    if "--mm" in args:
        i = args.index("--mm"); mm = args[i + 1]; del args[i:i + 2]
    if "--icon" in args:
        i = args.index("--icon"); icon = args[i + 1]; del args[i:i + 2]
    sgb, out_dir = args[0], args[1]
    stem = os.path.splitext(os.path.basename(sgb))[0]
    m = parse_sgb(sgb)
    out, blockers = build(m)
    files = make_previews(m, out, os.path.join(out_dir, "previews"), stem, mm, icon, blockers=blockers)
    out["outputs"] = {k: os.path.relpath(v, out_dir) for k, v in files.items()}
    out["outputs"]["blockers"] = stem + "_blockers.json"
    with open(os.path.join(out_dir, stem + ".json"), "w", encoding="utf-8") as f:
        json.dump(out, f, indent=1, ensure_ascii=False)
    with open(os.path.join(out_dir, stem + "_blockers.json"), "w", encoding="utf-8") as f:
        json.dump(blockers, f)
    c = out["counts"]
    print("%s: playable %s m, height grid %s, starts %d, points %d, crit %d, relics %d, slag %d, objects %d, markers %d"
          % (out["name"], out["size"]["playable_m"], out["size"]["height_grid"]["samples"], c["start_positions"],
             c["strategic_points"], c["critical_locations"], c["relics"], c["slag_deposits"], c["world_objects"], c["scar_markers"]))
    print(json.dumps(out["checks"], indent=1))
    print(json.dumps(out["pathing"], indent=1))
    print(json.dumps(out["heights"], indent=1))


if __name__ == "__main__":
    main(sys.argv[1:])
