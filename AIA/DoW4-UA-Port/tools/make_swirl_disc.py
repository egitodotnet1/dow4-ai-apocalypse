"""Build a flat, textured swirl-disc .mkmesh from a DoW1 FX swirl (e.g. UA's Infernal Rift).

UA's infernal_rift.whm is only a 3 cm placeholder; the rift you see in game is the FX
art\\fx\\chaos\\ability_fx\\infernal_portal.lua. Its swirl emitter (read 2026-12-10): texture CHAOS_PORTAL.TGA,
Billboard 0 (flat on the ground), Blending 2 (additive), Radius ~5 (pulses 4.9-5), Offset y 0.31,
SpinY 4, colour ramp (37,13,90) -> (87,35,178) -> (33,9,22).
This bakes the tint into an RGBA texture (alpha = brightness, so it reads like the additive original)
and writes a disc in DoW1 model space (Y up, metres-as-DoW1-units, uv = (u, 1-v) like whm2mkm).

    python -I make_swirl_disc.py TEXTURE.tga OUT_DIR NAME [--radius 5] [--height 0.31] [--segments 48]
                                 [--tint 87,35,178] [--gain 1.6]
"""
import argparse
import json
import os
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mkm_read import write_mkmesh  # noqa: E402


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("texture"); ap.add_argument("out_dir"); ap.add_argument("name")
    ap.add_argument("--radius", type=float, default=5.0)
    ap.add_argument("--height", type=float, default=0.31)
    ap.add_argument("--segments", type=int, default=48)
    ap.add_argument("--tint", default="87,35,178")
    ap.add_argument("--gain", type=float, default=1.6)
    # 12-10 (build session, T50): DoW4's ModKit structure material draws the transparent texels as dark, so the full disc reads
    # as a black plate. --ring keeps only the band where the swirl is opaque (radii from the texture's own radial alpha profile)
    # and lifts that band's darkest texels toward the tint, so it reads as a glowing ring on the ground.
    ap.add_argument("--ring", action="store_true")
    ap.add_argument("--ring-threshold", type=float, default=0.30, help="fraction of the peak radial alpha that counts as ring")
    ap.add_argument("--floor", type=float, default=0.45, help="ring mode: darkest texels lifted to this fraction of the tint")
    a = ap.parse_args()
    os.makedirs(a.out_dir, exist_ok=True)

    src = np.asarray(Image.open(a.texture).convert("RGB"), np.float32) / 255
    lum = src.mean(2, keepdims=True)
    tint = np.array([int(x) for x in a.tint.split(",")], np.float32)[None, None] / 255
    rgb = np.clip(lum * tint * a.gain + lum ** 3 * 0.35, 0, 1)        # purple, with hot white-ish centre streaks
    alpha = np.clip(lum * a.gain, 0, 1)
    r_in = r_out = None
    if a.ring:
        H, W = alpha.shape[:2]
        yy, xx = np.mgrid[0:H, 0:W]
        rr = np.hypot((xx + 0.5) / W - 0.5, (yy + 0.5) / H - 0.5) * 2          # 0 at the centre, 1 at the disc edge
        bins = np.clip((rr * 64).astype(int), 0, 63)
        prof = np.array([alpha[..., 0][bins == k].mean() if (bins == k).any() else 0 for k in range(64)])
        prof[np.arange(64) / 64 > 1.0] = 0
        on = np.where(prof >= prof.max() * a.ring_threshold)[0]
        r_in, r_out = max(0.0, on.min() / 64 - 0.02), min(1.0, (on.max() + 1) / 64 + 0.02)
        lift = tint * a.floor
        rgb = np.maximum(rgb, lift * (1 - alpha) + rgb * alpha)
        print(f"ring: radial alpha peak {prof.max():.2f}; band {r_in:.2f}-{r_out:.2f} of the radius")
    tex = np.concatenate([rgb, alpha], 2)
    mat = f"{a.name}_swirl"
    Image.fromarray((tex * 255).astype(np.uint8), "RGBA").save(os.path.join(a.out_dir, f"{mat}__albedo.png"))

    n = a.segments
    ang = np.linspace(0, 2 * np.pi, n, endpoint=False)
    if a.ring:
        radii = np.linspace(r_in, r_out, 4)                                    # 3 bands across the ring
        pos = np.vstack([np.c_[np.cos(ang) * a.radius * f, np.full(n, a.height), np.sin(ang) * a.radius * f] for f in radii])
        uv = np.vstack([np.c_[0.5 + 0.5 * f * np.cos(ang), 0.5 + 0.5 * f * np.sin(ang)] for f in radii])
        uv[:, 1] = 1.0 - uv[:, 1]
        tri = []
        for b in range(len(radii) - 1):
            for k in range(n):
                i0, i1 = b * n + k, b * n + (k + 1) % n
                j0, j1 = (b + 1) * n + k, (b + 1) * n + (k + 1) % n
                tri += [[i0, i1, j0], [i1, j1, j0]]
        tri = np.array(tri, np.uint32)
        # wind to face +Y like the disc
        e1 = pos[tri[:, 1]] - pos[tri[:, 0]]; e2 = pos[tri[:, 2]] - pos[tri[:, 0]]
        flip = np.cross(e1, e2)[:, 1] < 0
        tri[flip] = tri[flip][:, ::-1]
    else:
        ring = np.c_[np.cos(ang) * a.radius, np.full(n, a.height), np.sin(ang) * a.radius]
        pos = np.vstack([[0, a.height, 0], ring])
        uv = np.vstack([[0.5, 0.5], np.c_[0.5 + 0.5 * np.cos(ang), 0.5 + 0.5 * np.sin(ang)]])
        uv[:, 1] = 1.0 - uv[:, 1]
        tri = np.array([[0, 1 + (k + 1) % n, 1 + k] for k in range(n)], np.uint32)  # wound to face +Y
    up = np.tile([0.0, 1.0, 0.0], (len(pos), 1))
    # two-sided: add a down-facing copy so the camera never sees it vanish edge-on from below
    pos2 = np.vstack([pos, pos]); uv2 = np.vstack([uv, uv]); nrm2 = np.vstack([up, -up])
    tri2 = np.vstack([tri, tri[:, ::-1] + len(pos)])
    subs = [dict(material=0, pos=pos2, nrm=nrm2, uv=uv2, idx=tri2.ravel().astype(np.uint32))]
    mats = [dict(name=mat, albedo=f"{mat}__albedo.png", mask="", flags=1)]  # bit0 = AlphaBlend
    path = os.path.join(a.out_dir, f"{a.name}.mkmesh")
    write_mkmesh(path, mats, subs)
    rec = {"source_fx": "art\\fx\\chaos\\ability_fx\\infernal_portal.lua (UA hotfix2)", "texture": a.texture,
           "radius": a.radius, "height": a.height, "segments": n, "tint": a.tint, "flags": "AlphaBlend",
           "spin_in_ua": "SpinY 4 (about the vertical axis); this mesh is static: spin it in the game",
           "note": "UA infernal_rift.whm itself is a 3 cm placeholder (one 'plasma_gun_bolt' slice); the visual is FX"}
    json.dump(rec, open(os.path.join(a.out_dir, f"{a.name}.convert.json"), "w"), indent=1)
    print("wrote", path, "verts", len(pos2), "tris", len(tri2))


if __name__ == "__main__":
    main()
