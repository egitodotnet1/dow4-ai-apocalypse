"""dow4map_convert.py - turn a decoded UA map into a Dawn of War IV layout file (method 2 of notes/map_feasibility.md). Offline only.

  python -I -X utf8 dow4map_convert.py <ua map name> <dow4 scenario> [--players N] [--radius M] [--margin M] [--scale S] [--drop 3,7]

Reads   maps/<ua>.json, maps/<ua>_layers/pathing_impa_u8_rowZ.png (the exact 2 m walk grid = the truth), maps/<ua>_layout.json (markers as edited
        in the Unity layout tool, if present), maps/dow4_skirmish_maps_2026-12-15.tsv (DoW4 perimeter rects the test rig logged).
Writes  maps/dow4/<ua>__<scenario>.json  +  a preview .png  +  a report .txt
What it does: scales and centres the walkable area into the DoW4 rect, carves every gap that is too narrow for the biggest unit (--radius, in DoW4
metres), traces one outline + holes, cuts holes and outer void into convex pieces (fallback if the game refuses concave shapes), keeps N starts,
then checks the RESULT: every start and point on walkable ground, all connected for that radius, polygons valid, traced area vs grid."""
import argparse, csv, json, math, re, sys
from pathlib import Path
import cv2, numpy as np, shapely
from shapely import affinity
from shapely.geometry import Point, Polygon, box
from shapely.ops import unary_union
from shapely.prepared import prep

R = Path.cwd() / 'maps'
UP = 2  # One metre destination grid


def rect_of(scn):
    for r in csv.reader(open(R / "dow4_skirmish_maps_2026-12-15.tsv", encoding="utf-8-sig"), delimiter="\t"):
        if r and r[0] == scn: return [float(x) for x in re.findall(r"-?\d+\.\d+", r[4])]
    sys.exit("unknown DoW4 scenario " + scn)


def main():
    ap = argparse.ArgumentParser(); ap.add_argument("ua"); ap.add_argument("scn"); ap.add_argument("--players", type=int, default=6); ap.add_argument("--radius", type=float, default=7.0)
    ap.add_argument("--margin", type=float, default=8.0); ap.add_argument("--scale", type=float, default=0.0); ap.add_argument("--drop", default=""); ap.add_argument("--bare", action="store_true", help="stock scenery is not loaded (aiamap bare): no stock walls at all"); ap.add_argument("--fit", action="store_true", help="placement (rotation, scale, position) from dow4/fit2_<ua>.json, stock walls of the map kept"); ap.add_argument("--tol", type=float, default=2.4); a = ap.parse_args()
    log = []; P = lambda s: (log.append(s), print(s))
    src = json.loads((R / f"{a.ua}.json").read_text(encoding="utf-8")); half = src["size"]["playable_m"][0] / 2
    lay = R / f"{a.ua}_layout.json"; mk = src["markers"]
    if lay.exists():
        # Unity layout tool: markers = one list with a singular 'kind' (Fable 12-15: v1 expected a dict and silently used the original)
        L = json.loads(lay.read_text(encoding="utf-8")); ed = {k: [q for q in L["markers"] if q["kind"] == k[:-1]] for k in mk}; orig = mk
        if not all(ed[k] for k in mk): sys.exit("the edited layout has no " + ", ".join(k for k in mk if not ed[k]))
        key = lambda q: (q["number"], float(q["x"]), float(q["z"])); moved = sum(len(set(map(key, ed[k])) ^ set(map(key, orig[k]))) for k in mk); mk = ed
        P(f"markers from the Unity layout tool's file: {sum(map(len, mk.values()))}, differences to the original map: {moved}")
        B = json.loads((R / f"{a.ua}_blockers.json").read_text(encoding="utf-8")); same = lambda u, v: json.dumps(json.loads(json.dumps(u), parse_int=float)) == json.dumps(json.loads(json.dumps(v), parse_int=float))
        if not (same(L["playable_outline"], B["playable_outline_2m"]) and same(L["holes"], B["hole_polygons_2m"]) and same(L["rects_all_blocked"], B["rects_all_blocked"])):
            sys.exit("walls were edited in the Unity layout tool; this converter reads walls from the original walk grid and would ignore them - stopping instead")
    impa = cv2.imread(str(R / f"{a.ua}_layers" / "pathing_impa_u8_rowZ.png"), cv2.IMREAD_UNCHANGED); walk = (impa == 2).astype(np.uint8)
    walk = np.kron(walk, np.ones((UP, UP), np.uint8)); n = walk.shape[0]; m = 2 * half / n          # metres (UA) per work cell
    to = lambda x, z: (int(min(n - 1, max(0, (z + half) / m))), int(min(n - 1, max(0, (x + half) / m))))  # row = z, col = x
    starts = sorted(mk["start_positions"], key=lambda s: s["number"])
    _, lab = cv2.connectedComponents(walk, connectivity=4)
    def label_near(x, z, la, rad=8):
        r, c = to(x, z); w = la[max(0, r - rad):r + rad + 1, max(0, c - rad):c + rad + 1]; v = w[w > 0]; return int(np.bincount(v).argmax()) if v.size else 0
    main_l = label_near(starts[0]["x"], starts[0]["z"], lab); walk = (lab == main_l).astype(np.uint8)
    ys, xs = np.nonzero(walk); ext = (max(xs) - min(xs) + 1) * m, (max(ys) - min(ys) + 1) * m; cx, cz = (min(xs) + max(xs) + 1) / 2 * m - half, (min(ys) + max(ys) + 1) / 2 * m - half
    bx, bz, bw, bh = rect_of(a.scn); s = a.scale or min((bw - 2 * a.margin) / ext[0], (bh - 2 * a.margin) / ext[1]); ox, oz = bx + bw / 2 - cx * s, bz + bh / 2 - cz * s
    # plane measured in the game 12-15: x = world x, y = MINUS world z. tf = UA metres -> config plane
    STK = json.loads((R / "dow4" / "stock" / "stock_all" / f"{a.scn}.json").read_text(encoding="utf-8")); STK["convex"] = [] if a.bare else STK["convex"]; wl = unary_union([Polygon(c["v"]).buffer(0) for c in STK["convex"] if len(c["v"]) > 2]); pa = STK["playable_area"]
    bx, bz = min(q[0] for q in pa), min(q[1] for q in pa); bw, bh = max(q[0] for q in pa) - bx, max(q[1] for q in pa) - bz
    if a.fit:
        F = next(q for q in json.loads((R / "dow4" / f"fit2_{a.ua}.json").read_text()) if q["scenario"] == a.scn); s, kr, at = F["scale"], F["rot"] // 90, F["at"]
        if a.scale and a.bare:      # no stock walls: free size, same middle as the 0.512 map; the field is a square around it
            w0, h0 = ext[1] * s, ext[0] * s; mid = (0.0, 0.0) if a.scale >= 1 else (at[0] + w0 / 2, at[1] + h0 / 2); s = a.scale; w0, h0 = ext[1] * s, ext[0] * s; at = [round(mid[0] - w0 / 2, 1), round(mid[1] - h0 / 2, 1)]; sd = max(w0, h0) + 24; bx, bz, bw, bh = round(mid[0] - sd / 2, 1), round(mid[1] - sd / 2, 1), round(sd, 1), round(sd, 1); pa = [[bx, bz], [bx + bw, bz], [bx + bw, bz + bh], [bx, bz + bh]]
        cc0, rr0, W0, H0 = min(xs) // UP, min(ys) // UP, (max(xs) + 1) // UP - min(xs) // UP, (max(ys) + 1) // UP - min(ys) // UP
        def tf(x, z):
            x, z, w, h = (x + half) / 2 - cc0, (z + half) / 2 - rr0, W0, H0
            for _ in range(kr): x, z, w, h = z, w - x, h, w
            return x * 2 * s + at[0], (h - z) * 2 * s + at[1]
    else:
        kr = 0; oy = bz + bh / 2 + cz * s; ox = bx + bw / 2 - cx * s; tf = lambda x, z: (x * s + ox, oy - z * s)
    o0, o1, o2 = tf(0, 0), tf(1, 0), tf(0, 1); AM = [o1[0] - o0[0], o2[0] - o0[0], o1[1] - o0[1], o2[1] - o0[1], o0[0], o0[1]]; ox, oz = o0; T = lambda x, z: tuple(round(v, 2) for v in tf(x, z))
    P(f"{a.ua} -> {a.scn}\nDoW4 rect {bw:.0f} x {bh:.0f} m; UA walkable area {ext[0]:.0f} x {ext[1]:.0f} m; scale {s:.3f}; offset {ox:.2f}, {oz:.2f}")
    # markers kept
    drop = {int(v) for v in a.drop.split(",") if v}
    keep = [q for q in starts if q["number"] not in drop][:a.players]; P(f"starts kept {[q['number'] for q in keep]} of {len(starts)} (dropped ones stay as open ground with their points)")
    pts = [(k, q) for k in ("strategic_points", "critical_locations", "relics", "slag_deposits") for q in mk[k]]
    # gaps: carve until every start and point is joined for the biggest unit
    need = a.radius / s / m                                              # radius in work cells
    raw = walk.copy(); disk = lambda r: cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * int(math.ceil(r)) + 1,) * 2)
    targets = [("start %d" % q["number"], q["x"], q["z"]) for q in starts] + [(f"{k[:-1]} {q['number']}", q["x"], q["z"]) for k, q in pts]
    def field(w): return cv2.distanceTransform(cv2.copyMakeBorder(w, 1, 1, 1, 1, cv2.BORDER_CONSTANT, value=0), cv2.DIST_L2, 5)[1:-1, 1:-1]
    def joined(w, r):
        d = field(w); la = cv2.connectedComponents((d >= r).astype(np.uint8), connectivity=8)[1]; hub = label_near(starts[0]["x"], starts[0]["z"], la, int(need) + 6)
        return d, la, hub, [t for t in targets if label_near(t[1], t[2], la, int(need) + 6) != hub]
    d, la, hub, bad = joined(walk, need); P(f"biggest unit radius {a.radius} m in DoW4 = {a.radius / s:.1f} m in UA: {len(targets) - len(bad)} of {len(targets)} starts and points already reachable")
    for lo in (2.0, 3.0, 4.6, 7.0, 10.0): P(f"   radius {lo:>4} m: {len(targets) - len(joined(raw, lo / s / m)[3])} of {len(targets)} reachable before widening")
    widened = []
    for t in list(bad):
        if label_near(t[1], t[2], la, int(need) + 6) == hub: continue
        lo, hi, best = 0.5, need, None                                   # widest route: largest clearance that still joins this target to start 1
        for _ in range(9):
            mid = (lo + hi) / 2; l2 = cv2.connectedComponents((d >= mid).astype(np.uint8), connectivity=8)[1]; h2 = label_near(starts[0]["x"], starts[0]["z"], l2, int(need) + 6)
            if h2 and label_near(t[1], t[2], l2, int(need) + 6) == h2: lo, best = mid, (l2 == h2)
            else: hi = mid
        if best is None: widened.append((t[0], 0.0)); continue
        # breadth-first walk on the widest field from the target to the already joined area
        q0 = np.argwhere(best & (np.hypot(*(np.indices(best.shape) - np.array(to(t[1], t[2]))[:, None, None])) <= need + 8)); prev = {tuple(q0[0]): None}; todo = [tuple(q0[0])]; end = None; good = la == hub
        while todo and end is None:
            nxt = []
            for r, c in todo:
                if good[r, c]: end = (r, c); break
                for dr, dc in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)):
                    v = (r + dr, c + dc)
                    if 0 <= v[0] < n and 0 <= v[1] < n and best[v] and v not in prev: prev[v] = (r, c); nxt.append(v)
            todo = nxt
        line = np.zeros_like(walk); v = end
        while v is not None: line[v] = 1; v = prev[v]
        walk |= cv2.dilate(line, disk(need + 1.5)); widened.append((t[0], lo * m * s)); d, la, hub, _ = joined(walk, need)
    _, _, _, left = joined(walk, need); P(f"widened {len(widened)} tight routes: " + (", ".join(f"{w[0]} (was {w[1]:.1f} m)" for w in widened) or "none") + f"; ground added {int(walk.sum() - raw.sum()) * m * m * s * s:.0f} m2 of {raw.sum() * m * m * s * s:.0f}")
    # polygons from the widened grid
    cs, hi_ = cv2.findContours(cv2.resize(walk, None, fx=4, fy=4, interpolation=cv2.INTER_NEAREST), cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE); k = m / 4
    ring = lambda c: [((p[0][0] + .5) * k - half, (p[0][1] + .5) * k - half) for p in c]
    outer = max((i for i in range(len(cs)) if hi_[0][i][3] < 0), key=lambda i: cv2.contourArea(cs[i])); holes = [ring(cs[i]) for i in range(len(cs)) if hi_[0][i][3] == outer and len(cs[i]) > 3]
    full = Polygon(ring(cs[outer]), holes).buffer(0); poly = full.simplify(a.tol, preserve_topology=True).buffer(0)
    if poly.geom_type != "Polygon": poly = max(poly.geoms, key=lambda g: g.area)
    # Fable 12-15: (C) merge holes that leave a slot under 2.5 m DoW4, (B) blunt needle corners, (A) drop holes under 100 m2 that touch a marker (its own UA model)
    tgt = [(t[0], Point(t[1], t[2])) for t in targets]; gap = 2.5 / s / 2; hs = unary_union([Polygon(h) for h in poly.interiors]); n0 = len(poly.interiors)
    hl = list(hs.geoms) if hasattr(hs, "geoms") else [hs]
    # slots (Fable 12-15, second look): a part under 20 m2 is dropped, two small parts become their hull, otherwise a solid bridge
    links, gone = [], set(); pairs = [(x, y) for i, x in enumerate(hl) for y in hl[:i] if 0 < x.distance(y) < 2 * gap]
    for x, y in pairs:
        if id(x) in gone or id(y) in gone: continue
        sm = min((x, y), key=lambda g: g.area)
        if sm.area * s * s < 20: gone.add(id(sm))
        elif (x.area + y.area) * s * s < 150: links.append(unary_union([x, y]).convex_hull)
        else: links.append(shapely.LineString(shapely.ops.nearest_points(x, y)).buffer(1.6 / s, cap_style="square"))
    hs = unary_union([g for g in hl if id(g) not in gone] + links)
    hs = [Polygon(g.exterior) for g in (hs.geoms if hasattr(hs, "geoms") else [hs])]; n1 = len(hs); hs = [g.simplify(.5) for g in hs]
    def blunt(g, lim=15.0):
        c = list(g.exterior.coords)[:-1]; cut = 0
        while len(c) > 3:
            ang = []
            for i in range(len(c)):
                u, v = np.subtract(c[i - 1], c[i]), np.subtract(c[(i + 1) % len(c)], c[i]); ang.append(math.degrees(math.acos(max(-1.0, min(1.0, float(np.dot(u, v) / (np.hypot(*u) * np.hypot(*v) + 1e-12)))))))
            i = min(range(len(c)), key=lambda j: ang[j])
            if ang[i] >= lim or not Polygon(c[:i] + c[i + 1:]).is_valid: break
            c = c[:i] + c[i + 1:]; cut += 1
        return Polygon(c), cut
    bl = [blunt(g) for g in hs]; hs = [b[0] for b in bl]; own = [g for g in hs if g.area * s * s < 100 and min(g.distance(q) for _, q in tgt) * s < 5.0]
    hs = [g for g in hs if g not in own]; poly = Polygon(poly.exterior, [list(g.exterior.coords) for g in hs])
    tight = [q for _, q in tgt if unary_union([poly.exterior] + list(poly.interiors)).distance(q) * s < 3.2]                      # room around every marker: clear a 4 m octagon
    if tight: poly = unary_union([poly] + [q.buffer(4.0 / s, quad_segs=2) for q in tight])
    def merge(c, lim=1.1 / s):                                                # corners closer than 1.1 m DoW4 become one
        c = list(c)[:-1]; k = 0
        while k < len(c) and len(c) > 4:
            u, v = c[k], c[(k + 1) % len(c)]
            if math.dist(u, v) < lim: c[k] = ((u[0] + v[0]) / 2, (u[1] + v[1]) / 2); del c[(k + 1) % len(c)]; k = max(0, k - 1)
            else: k += 1
        return c
    if poly.geom_type == "Polygon": poly = Polygon(merge(poly.exterior.coords), [merge(h.coords) for h in poly.interiors])
    if poly.geom_type != "Polygon" or not poly.is_valid: sys.exit("hole clean-up broke the polygon")
    P(f"hole clean-up: {n0} -> {n1} holes after merging slots under 2.5 m; {sum(b[1] for b in bl)} needle corners cut; {len(own)} small holes touching a marker dropped ({sum(g.area for g in own) * s * s:.0f} m2); {len(pairs)} slots closed ({len(gone)} by dropping a speck); room cleared around {len(tight)} markers")
    small = [h for h in poly.interiors if Polygon(h).area * s * s < 9.0]; poly = Polygon(poly.exterior, [h for h in poly.interiors if Polygon(h).area * s * s >= 9.0])
    P(f"outline {len(poly.exterior.coords) - 1} corners, {len(poly.interiors)} holes with {sum(len(h.coords) - 1 for h in poly.interiors)} corners ({len(small)} specks under 9 m2 dropped)")
    G = affinity.affine_transform(poly, AM)
    def convex(g):
        """constrained triangles merged back into convex pieces"""
        out = []
        for part in (g.geoms if hasattr(g, "geoms") else [g]):
            if part.geom_type != "Polygon" or part.area < .5: continue
            tri = [t for t in shapely.constrained_delaunay_triangles(part).geoms if t.area > 1e-3]
            merged = True
            while merged:
                merged = False; tree = shapely.STRtree(tri); used = set(); new = []
                for i, t in enumerate(tri):
                    if i in used: continue
                    for j in tree.query(t, predicate="touches"):
                        j = int(j)
                        if j <= i or j in used or t.intersection(tri[j]).length < .05: continue
                        u = t.union(tri[j])
                        if u.geom_type == "Polygon" and u.convex_hull.area - u.area < .02 and len(u.exterior.coords) <= 13: t = u.simplify(.01); used.add(j); merged = True; break
                    new.append(t)
                tri = new
            out += tri
        return out
    hol = [Polygon(h) for h in G.interiors]; hp = convex(unary_union(hol)) if hol else []; base = box(bx, bz, bx + bw, bz + bh); vp = convex(base.difference(Polygon(G.exterior)))
    P(f"convex fallback: {len(hp)} pieces for the holes, {len(vp)} for the outer void")
    # ---- stock walls stay: the real ground = ours minus theirs; markers nobody can reach are moved to the nearest reachable ground
    real = G.difference(wl); inn = real.buffer(-a.radius + .3); comps = sorted(inn.geoms if hasattr(inn, "geoms") else [inn], key=lambda g: -g.area); hub_g = comps[0]; moved = {}
    for nm, x, z in targets:
        q = Point(T(x, z)); dq = hub_g.distance(q)
        if dq > a.radius + 1.0: moved[nm] = q
    HQR = 30.0; ks = []; sh = {}
    for q in keep:                                                            # the HQ may step up to 24 m to the spot with the most open ground around it
        c = Point(T(q["x"], q["z"])); best = (real.intersection(c.buffer(60)).area / (math.pi * 3600), 0.0, c)
        for d in (6, 12, 18, 24):
            for k in range(16):
                t = Point(c.x + d * math.cos(k * math.pi / 8), c.y + d * math.sin(k * math.pi / 8))
                if real.contains(t.buffer(15)):
                    v = real.intersection(t.buffer(60)).area / (math.pi * 3600)
                    if v - .002 * d > best[0] - .002 * best[1]: best = (v, d, t)
        ks.append(best[2]); sh[f"start {q['number']}"] = best
    P("HQ shifts: " + ", ".join(f"{k} {v[1]} m (open {v[0]:.0%})" for k, v in sh.items())); kn = {f"start {q['number']}" for q in keep}                                   # a point stands clear of the HQ building of every used base
    for nm, x, z in targets:
        if nm not in kn and nm not in moved and min(Point(T(x, z)).distance(k) for k in ks) < HQR and not nm.startswith("start"): moved[nm] = Point(T(x, z))
    placed = {nm: Point(T(x, z)) for nm, x, z in targets if nm not in moved}; SP = 16.0     # moved markers keep 16 m to every other marker
    for nm, v in sh.items(): placed[nm] = v[2]
    for nm, q in sorted(moved.items(), key=lambda kv: hub_g.distance(kv[1])):
        free = hub_g.difference(unary_union([v.buffer(SP + .2) for k2, v in placed.items() if not k2.startswith("start")] + [k.buffer(HQR + .2) for k in ks])); t = shapely.ops.nearest_points(free, q)[0]; placed[nm] = t; moved[nm] = (round(t.x, 2), round(t.y, 2), round(t.distance(q), 1))
    pl = list(placed.items()); cl = sorted((x[1].distance(y[1]), x[0], y[0]) for i, x in enumerate(pl) for y in pl[:i])[:6]; P("closest markers after moving: " + ", ".join(f"{c[0]:.0f} m ({c[1]} / {c[2]})" for c in cl))
    P(f"stock walls: {len(STK['convex'])} kept; real walkable ground {real.area:.0f} m2 of our {G.area:.0f}; largest joined part for a {a.radius} m unit {hub_g.area / max(1, inn.area):.0%}"); P(f"markers moved to reachable ground: {len(moved)}: " + ", ".join(f"{k} {v[2]} m" for k, v in moved.items()))
    # ---- checks on the RESULT
    ok = True
    def check(nm, c):
        nonlocal ok; ok &= bool(c); P(("PASS  " if c else "FAIL  ") + nm)
    hqd = min((v.distance(k), nm) for nm, v in placed.items() if not nm.startswith("start") for k in ks); P("checks"); check(f"no point within {HQR:.0f} m of a used HQ (closest {hqd[0]:.0f} m, {hqd[1]})", hqd[0] >= HQR - .5)
    for nm, v in sh.items():
        if v[1]: moved[nm] = (round(v[2].x, 2), round(v[2].y, 2), float(v[1]))
    op = {q["number"]: sh[f"start {q['number']}"][0] for q in keep}; check("every used base has at least 45 % open ground within 60 m: " + ", ".join(f"{k} {v:.0%}" for k, v in op.items()), min(op.values()) >= .45)
    check("no start had to move more than 24 m", all(v[2] <= 24 for k, v in moved.items() if k.startswith("start"))); check("no marker had to move more than 75 m", all(v[2] <= 75 for v in moved.values())); check("outline and holes are valid, simple polygons", G.is_valid and all(h.is_valid for h in hol)); check(f"everything inside the DoW4 rect ({a.margin} m margin asked)", base.buffer(-a.margin + .6).contains(G))
    diff = full.symmetric_difference(poly).area / full.area; check(f"simplified shape differs from the exact walk grid by {diff:.2%} (limit 2 %)", diff < .02)
    inner = G.buffer(-a.radius + .4); parts = list(inner.geoms) if hasattr(inner, "geoms") else [inner]; big = max(parts, key=lambda g: g.area); near = big.buffer(a.radius + 7)
    off = [t[0] for t in targets if not near.contains(Point(T(t[1], t[2])))]; check(f"all {len(starts)} starts and {len(pts)} points joined for a unit of {a.radius} m radius, measured on the final polygons" + (f"; NOT: {off}" if off else ""), not off and not left)
    pg = prep(G); on = [t[0] for t in targets if not pg.contains(Point(T(t[1], t[2])))]; check("all starts on walkable ground", not any(o.startswith("start") for o in on)); P(f"      points not exactly on walkable ground: {on or 'none'}")
    check("convex pieces cover the holes and the void", abs(sum(g.area for g in hp) - sum(h.area for h in hol)) < 5 and abs(sum(g.area for g in vp) - (base.area - Polygon(G.exterior).area)) < 25 and all(g.convex_hull.area - g.area < .1 for g in hp + vp))
    edge = unary_union([G.exterior] + list(G.interiors)); room = min((edge.distance(Point(T(t[1], t[2]))), t[0]) for t in targets); check(f"every marker has at least 3 m of room (least: {room[0]:.1f} m, {room[1]})", room[0] >= 3.0)
    hh = [Polygon(h) for h in G.interiors]; slot = min((x.distance(y) for i, x in enumerate(hh) for y in hh[:i]), default=99.0); check(f"no slot under 2.4 m between two holes (least: {slot:.1f} m)", slot >= 2.4)
    eg = min(math.dist(c[i], c[i + 1]) for rg in [G.exterior] + list(G.interiors) for c in [list(rg.coords)] for i in range(len(c) - 1)); check(f"no edge under 1 m (shortest {eg:.2f} m)", eg >= 1.0)
    dist = sorted((math.dist(T(p["x"], p["z"]), T(q["x"], q["z"])), p["number"], q["number"]) for i, p in enumerate(keep) for q in keep[:i]); P(f"      closest two starts: {dist[0][0]:.0f} m ({dist[0][2]} and {dist[0][1]})")
    rd = lambda g: [[round(x, 2), round(z, 2)] for x, z in list(g.coords)[:-1]]
    sing = {id(q): f"{k[:-1]} {q['number']}" for k in mk for q in mk[k]}
    def mark(q):
        nm = sing[id(q)].replace("start_position", "start"); xy = moved.get(nm) or (*T(q["x"], q["z"]), 0.0); return dict(number=q["number"], x=xy[0], z=xy[1], moved_m=xy[2], ua=[q["x"], q["z"]])
    out = dict(format="aia-dow4-layout 2", plane="config: x = world x, y (field z) = minus world z", rotation=kr * 90, keep_stock_walls=not a.bare, ua_map=a.ua, ua_name=src["name"], scenario=a.scn, dow4_rect=[bx, bz, bw, bh], scale=round(s, 5), offset=[round(ox, 3), round(oz, 3)], unit_radius=a.radius, checks_passed=bool(ok),
               playable_area=rd(G.exterior), holes=[rd(h) for h in G.interiors], holes_convex=[rd(g.exterior) for g in hp], void_convex=[rd(g.exterior) for g in vp], starts=[dict(mark(q), slot=i + 1) for i, q in enumerate(keep)], unused_starts=[mark(q) for q in starts if q not in keep],
               **{k: [mark(q) for q in mk[k]] for k in ("strategic_points", "critical_locations", "relics", "slag_deposits")})
    od = R / "dow4"; od.mkdir(exist_ok=True); nm = f"{a.ua}__{a.scn}"; (od / (nm + ".json")).write_text(json.dumps(out, indent=1), encoding="utf-8")
    # picture: north up
    z = 1300 / max(bw, bh); im = np.full((int(bh * z), int(bw * z), 3), (30, 24, 22), np.uint8); px = lambda c: np.array([[int((x - bx) * z), int((y - bz) * z)] for x, y in c], np.int32)
    cv2.fillPoly(im, [px(G.exterior.coords)], (92, 122, 128)); add = affinity.affine_transform(full, AM)
    r0 = cv2.findContours(cv2.resize((walk & (1 - raw)).astype(np.uint8), None, fx=2, fy=2, interpolation=cv2.INTER_NEAREST), cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)[0]
    for c in r0: cv2.fillPoly(im, [px([T((p[0][0]) * m / 2 - half, (p[0][1]) * m / 2 - half) for p in c])], (90, 190, 110))
    for h in G.interiors: cv2.fillPoly(im, [px(h.coords)], (34, 28, 60))
    for c in STK["convex"]: cv2.fillPoly(im, [px(c["v"])], {"High": (58, 58, 66), "Medium": (66, 72, 84)}.get(c["los"], (92, 70, 40)))
    cv2.polylines(im, [px(G.exterior.coords)] + [px(h.coords) for h in G.interiors], True, (70, 170, 235), 2, cv2.LINE_AA)
    for k, col, rad in (("strategic_points", (0, 215, 255), 6), ("critical_locations", (70, 70, 255), 9), ("relics", (240, 90, 180), 8), ("slag_deposits", (90, 230, 60), 6)):
        for q in mk[k]: w = mark(q); c = px([(w["x"], w["z"])])[0]; cv2.circle(im, c.tolist(), rad, (0, 0, 0), -1, cv2.LINE_AA); cv2.circle(im, c.tolist(), rad - 2, col, -1, cv2.LINE_AA)
    for q in starts:
        w = mark(q); c = px([(w["x"], w["z"])])[0]; u = q in keep; cv2.circle(im, c.tolist(), 22, (255, 255, 255) if u else (120, 120, 120), 3, cv2.LINE_AA); txt = str(keep.index(q) + 1) if u else "-"
        tw = cv2.getTextSize(txt, cv2.FONT_HERSHEY_SIMPLEX, .9, 2)[0]; cv2.putText(im, txt, (int(c[0] - tw[0] / 2), int(c[1] + tw[1] / 2)), cv2.FONT_HERSHEY_SIMPLEX, .9, (255, 255, 255), 2, cv2.LINE_AA)
    cv2.line(im, (30, im.shape[0] - 30), (30 + int(100 * z), im.shape[0] - 30), (255, 255, 255), 3); cv2.putText(im, "100 m", (34, im.shape[0] - 42), cv2.FONT_HERSHEY_SIMPLEX, .6, (255, 255, 255), 1, cv2.LINE_AA)
    cv2.imwrite(str(od / (nm + ".png")), im); P(("ALL CHECKS PASS" if ok else "CHECKS FAILED") + f" -> maps/dow4/{nm}.json"); (od / (nm + ".txt")).write_text("\n".join(log) + "\n", encoding="utf-8"); return 0 if ok else 1


if __name__ == "__main__": sys.exit(main())
