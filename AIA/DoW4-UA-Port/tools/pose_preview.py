"""Render a ModKit .mkskin in a LIVE pose captured by the rig's dumpskins (12-10 evening, serpent on the Necron Wraith).

The binder's own check shows the host's bind pose. Some hosts (the Wraith) lie flat at bind and only stand up in their
animations, so this skins the mesh with the bone transforms of a dump taken in game (run the rig's 'deopt' first so the
dump has the full skeleton) and draws front + side views, shaded, with the bones as red dots.

usage: pose_preview.py <skin.mkskin> <dump.json> <out.png> [--texture albedo.png]
"""
import argparse
import json
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mkskin_io  # noqa: E402


def live_matrices(dump):
    """root-local 4x4 of every transform under the Animator (the Animator object itself = identity)"""
    tr = dump['transforms']
    loc = {}
    for t in tr:
        loc.setdefault(t['name'], (t['parent'], np.array(t['local'], np.float64).reshape(4, 4)))
    top = tr[0]['name']
    out = {top: np.eye(4)}

    def world(n, depth=0):
        if n in out: return out[n]
        if n not in loc or depth > 200: return np.eye(4)
        par, L = loc[n]
        out[n] = world(par, depth + 1) @ L
        return out[n]
    for n in loc: world(n)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('skin'); ap.add_argument('dump'); ap.add_argument('out')
    a = ap.parse_args()
    sk = mkskin_io.read(a.skin)
    dump = json.load(open(a.dump, encoding='utf-8'))
    A = live_matrices(dump)
    names, binds = sk['names'], [np.asarray(b, np.float64) for b in sk['binds']]
    missing = [n for n in names if n not in A]
    if missing: print('pose_preview: bones not in the dump (left at bind):', missing)
    S = np.stack([(A[n] if n in A else np.linalg.inv(B)) @ B for n, B in zip(names, binds)])
    v = sk['verts']; P = v['p'].astype(np.float64); BI = v['bi'].astype(np.int64); BW = v['bw'].astype(np.float64)
    Ph = np.c_[P, np.ones(len(P))]
    Q = np.zeros_like(P)
    for k in range(4):
        Q += BW[:, k:k + 1] * np.einsum('nij,nj->ni', S[BI[:, k]], Ph)[:, :3]
    tris = sk['idx'].reshape(-1, 3)
    joints = np.array([A[n][:3, 3] for n in names if n in A])
    lo, hi = Q.min(0), Q.max(0)
    print(f'pose_preview: posed mesh spans x {lo[0]:.2f}..{hi[0]:.2f}, y {lo[1]:.2f}..{hi[1]:.2f}, z {lo[2]:.2f}..{hi[2]:.2f} m')
    W_, H_ = 900, 900
    img = Image.new('RGB', (W_ * 2, H_), (235, 235, 235)); dr = ImageDraw.Draw(img)
    span_h = max(1.0, (hi[1] - min(lo[1], 0.0)) * 1.08)
    for view in (0, 1):
        ax = 0 if view == 0 else 2
        span_w = max(1.0, (hi[ax] - lo[ax]) * 1.15)
        sc = min((H_ - 40) / span_h, (W_ - 20) / span_w)
        cx = (hi[ax] + lo[ax]) / 2
        ox = W_ * view + W_ / 2; oy = H_ - 20 + min(lo[1], 0.0) * sc

        def proj(q):
            return ox + (q[..., ax] - cx) * sc * (1 if view == 0 else -1), oy - q[..., 1] * sc
        depth = Q[:, 2] if view == 0 else -Q[:, 0]
        order = np.argsort(depth[tris].mean(1))           # far first (front view looks from +Z)
        for t in order:
            q = Q[tris[t]]; x, y = proj(q)
            n = np.cross(q[1] - q[0], q[2] - q[0]); n /= np.linalg.norm(n) + 1e-12
            c = int(70 + 150 * (0.35 + 0.65 * abs(n @ np.array([0.3, 0.5, 0.8]))))
            dr.polygon(list(zip(x, y)), fill=(c, c, c))
        dr.line([(W_ * view, oy), (W_ * (view + 1), oy)], fill=(150, 110, 70), width=2)   # ground (y = 0)
        for j in joints:
            x, y = proj(j); dr.ellipse([x - 3, y - 3, x + 3, y + 3], fill=(210, 30, 30))
        dr.text((W_ * view + 10, 8), ('front (from +Z)' if view == 0 else 'side (from +X)') + ' - live pose from ' +
                os.path.basename(a.dump), fill=(0, 0, 0))
    img.save(a.out)
    print('pose_preview: wrote', a.out)


if __name__ == '__main__':
    main()
