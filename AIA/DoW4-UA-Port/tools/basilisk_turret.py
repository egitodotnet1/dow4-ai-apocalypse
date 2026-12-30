"""basilisk_turret.py - make the pack's Basilisk gun traverse like a turret (ModKit setUnitVisual turretMesh).

Measured facts this relies on (see notes/basilisk/README.md):
  * every turreted vehicle in the pack is cloned from unit_imp_rogaldorntank_oppressor_default and all of them satisfy
    turretPivot * scale + offset = J = the stock turret_JNT position = [0, 3.7781, 0.0723]; ModKit parents the turret mesh to that
    joint at local position 0 (so the turret mesh's origin must be its yaw axis) with the hull's rotation and scale.
  * a muzzle's barrelMesh is drawn in its part's coordinates and only recoils 0.13 units along the muzzle direction.
  * w25-basilisk-gun1.mkmesh = the gun's triangles, sharing the hull's vertex list (hull coordinates).
What it writes (out_dir): basilisk_hull_t.mkmesh (hull without the gun frame), basilisk_turret_t.mkmesh (carriage + frame + shield,
re-centred on the yaw axis), basilisk_barrel_t.mkmesh (the recoiling tube, same frame as the turret), and op.json with the new
setUnitVisual numbers.   Usage: python -I basilisk_turret.py <pack_basilisk_dir> <out_dir> [pivot_z]"""
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mkm_info import read_mkm, write_mkm

J = (0.0, 2.311853556016614 * 1.6342370359780907, 0.6798925475358218 * 1.6342370359780907 - 1.0388255916685347)  # from the Chimera op
SCALE = 1.63
OFF_Y = 0.04669302530404525          # the Basilisk's current hull height offset (kept: the tracks stay on the ground)


def components(sb):
    """triangle-start indices grouped by connectivity (vertices joined by rounded position)."""
    I = sb["idx"]; parent = {}
    def f(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]; a = parent[a]
        return a
    pk = lambda k: tuple(round(c, 4) for c in sb["pos"][k])
    for t in range(0, len(I), 3):
        ks = [pk(I[t + j]) for j in range(3)]
        for k in ks: parent.setdefault(k, k)
        for a, b in ((ks[0], ks[1]), (ks[1], ks[2])):
            ra, rb = f(a), f(b)
            if ra != rb: parent[ra] = rb
    g = {}
    for t in range(0, len(I), 3):
        g.setdefault(f(pk(I[t])), []).append(t)
    return list(g.values())


def bbox(sb, ts):
    pts = [sb["pos"][sb["idx"][t + j]] for t in ts for j in range(3)]
    xs, ys, zs = zip(*pts)
    return min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)


def compact(mats, subs_tris, shift):
    """subs_tris: list of (sub, [triangle starts]) -> new submeshes with only the used vertices, positions shifted."""
    out = []
    for sb, ts in subs_tris:
        if not ts: continue
        remap = {}; pos = []; nrm = []; uv = []; idx = []
        for t in ts:
            for j in range(3):
                k = sb["idx"][t + j]
                if k not in remap:
                    remap[k] = len(pos)
                    p = sb["pos"][k]
                    pos.append((p[0] - shift[0], p[1] - shift[1], p[2] - shift[2])); nrm.append(sb["nrm"][k]); uv.append(sb["uv"][k])
                idx.append(remap[k])
        out.append({"mat": sb["mat"], "pos": pos, "nrm": nrm, "uv": uv, "idx": idx})
    return out


def main():
    src, out = sys.argv[1], sys.argv[2]
    pz = float(sys.argv[3]) if len(sys.argv) > 3 else -0.35
    os.makedirs(out, exist_ok=True)
    hmats, hsubs = read_mkm(os.path.join(src, "w25-basilisk-hull.mkmesh"))
    gmats, gsubs = read_mkm(os.path.join(src, "w25-basilisk-gun1.mkmesh"))
    assert [m["name"] for m in hmats] == [m["name"] for m in gmats], "hull and gun materials differ"
    # 1) hull pieces that belong to the gun: the cradle rails/plates (inside the gun's footprint, above the deck) and the shield
    hull_keep, hull_move, moved = [], [], []
    for sb in hsubs:
        keep, move = [], []
        for ts in components(sb):
            x0, x1, y0, y1, z0, z1 = bbox(sb, ts)
            cradle = (x0 > -0.76 and x1 < 0.76 and z0 > -1.9 and z1 < 0.2 and y0 > 1.85) or                      (x0 > -0.9 and x1 < 0.9 and z0 > -2.0 and z1 < 0.4 and y1 > 1.95 and y0 > 1.1)   # + the elevation rams
            shield = x0 > -1.55 and x1 < 1.55 and z0 > 0.0 and z1 < 0.7 and y1 > 3.5 and (x1 - x0) > 2.5
            if cradle or shield:
                move += ts; moved.append((hmats[sb["mat"]]["name"], len(ts), "shield" if shield else "cradle", [round(v, 2) for v in (x0, x1, y0, y1, z0, z1)]))
            else:
                keep += ts
        hull_keep.append((sb, keep)); hull_move.append((sb, move))
    # 2) the gun: barrel tube components (thin, in front of the carriage) vs the rest
    gun_turret, gun_barrel, gcomp = [], [], []
    for sb in gsubs:
        tur, bar = [], []
        for ts in components(sb):
            x0, x1, y0, y1, z0, z1 = bbox(sb, ts)
            tube = z0 > 0.5 and x0 > -0.33 and x1 < 0.33 and y0 > 1.95 and y1 < 2.75
            (bar if tube else tur).extend(ts)
            gcomp.append((gmats[sb["mat"]]["name"], len(ts), "barrel" if tube else "turret", [round(v, 2) for v in (x0, x1, y0, y1, z0, z1)]))
        gun_turret.append((sb, tur)); gun_barrel.append((sb, bar))
    # 3) frame: the yaw axis at x 0, z pz (hull coordinates); its height is free (vertical axis), chosen so the joint height matches
    cy = (J[1] - OFF_Y) / SCALE
    C = (0.0, cy, pz)
    off = [J[0] - SCALE * C[0], OFF_Y, J[2] - SCALE * C[2]]
    hull = compact(hmats, hull_keep, (0, 0, 0))
    turret = compact(hmats, [(sb, ts) for sb, ts in hull_move] + [(sb, ts) for sb, ts in gun_turret], C)
    barrel = compact(gmats, gun_barrel, C)
    write_mkm(os.path.join(out, "basilisk_hull_t.mkmesh"), hmats, hull)
    write_mkm(os.path.join(out, "basilisk_turret_t.mkmesh"), hmats, turret)
    write_mkm(os.path.join(out, "basilisk_barrel_t.mkmesh"), gmats, barrel)
    tip_h = (0.0068757, 2.3129761, 5.2578661)
    tip_t = [round(tip_h[i] - C[i], 7) for i in range(3)]
    op = {"turretMesh": "vehicles/basilisk/basilisk_turret_t.mkmesh", "turretTransform": "turret_JNT", "turretPivot": [C[0], round(C[1], 7), C[2]],
          "mesh": "vehicles/basilisk/basilisk_hull_t.mkmesh", "offset": [round(v, 7) for v in off], "scale": SCALE,
          "muzzle0": {"part": "turret", "tips": [tip_t], "barrelMesh": "vehicles/basilisk/basilisk_barrel_t.mkmesh"}}
    json.dump({"moved_hull_pieces": moved, "gun_pieces": gcomp, "op": op, "J": J}, open(os.path.join(out, "op.json"), "w"), indent=1)
    print("moved from hull:", len(moved), "pieces,", sum(m[1] for m in moved), "tris  (", sum(1 for m in moved if m[2] == "shield"), "shield )")
    print("gun pieces:", sum(1 for g in gcomp if g[2] == "barrel"), "barrel /", sum(1 for g in gcomp if g[2] == "turret"), "turret")
    print("tris: hull", sum(len(s["idx"]) for s in hull) // 3, "turret", sum(len(s["idx"]) for s in turret) // 3, "barrel", sum(len(s["idx"]) for s in barrel) // 3)
    print("C (turretPivot, hull coords):", [round(v, 5) for v in C], " offset:", [round(v, 5) for v in off], " muzzle tip (turret coords):", tip_t)
    print("check C*scale+offset =", [round(C[i] * SCALE + off[i], 5) for i in range(3)], "vs J", [round(v, 5) for v in J])


if __name__ == "__main__":
    main()
