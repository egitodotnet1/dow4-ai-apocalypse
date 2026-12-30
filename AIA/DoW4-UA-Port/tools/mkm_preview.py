"""Orthographic previews of .mkmesh files with a small numpy z-buffer rasterizer.

    python -I mkm_preview.py <out.png> ROW [ROW ...] [--size 360] [--flat] [--title TEXT]

ROW  = one or more meshes joined with '+', rendered together in one row:
       path.mkmesh[@x,y,z][#RRGGBB][:label]
       @x,y,z  translate the mesh (e.g. a pivot-relative turret part placed at its pivot)
       #RRGGBB draw this mesh untextured in that colour (part colouring)
       :label  row label (taken from the first mesh of the row)
Views per row: front (camera on +Z looking at the model's face), side (camera on +X, model front
to the right), top (camera above, model front up). DoW1/DoW4 data is left-handed (Unity
style), so these are the views the game camera would give. All rows share one scale.
"""
import argparse
import os
import re
import sys
sys.dont_write_bytecode = True  # keep tools/ free of __pycache__

import numpy as np
from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mkm_read import read_mkmesh  # noqa: E402

VIEWS = [  # name, screen-x axis, screen-y axis (up), depth axis (towards camera)
    ('front', np.array([-1, 0, 0.]), np.array([0, 1, 0.]), np.array([0, 0, 1.])),
    ('side', np.array([0, 0, 1.]), np.array([0, 1, 0.]), np.array([1, 0, 0.])),
    ('top', np.array([1, 0, 0.]), np.array([0, 0, 1.]), np.array([0, 1, 0.])),
]


class MeshItem:
    def __init__(self, spec):
        m = re.match(r'^(.*?\.mkmesh)(?:@([-\d.eE]+),([-\d.eE]+),([-\d.eE]+))?(?:#([0-9a-fA-F]{6}))?(?::(.*))?$', spec)
        if not m:
            raise SystemExit('bad mesh spec %r' % spec)
        self.path = m.group(1)
        self.offset = np.array([float(m.group(i)) for i in (2, 3, 4)]) if m.group(2) else np.zeros(3)
        self.color = tuple(int(m.group(5)[i:i + 2], 16) for i in (0, 2, 4)) if m.group(5) else None
        self.label = m.group(6)
        self.mesh = read_mkmesh(self.path)
        self.dir = os.path.dirname(os.path.abspath(self.path))
        self.tex = {}
        for i, mt in enumerate(self.mesh.materials):
            p = os.path.join(self.dir, mt['albedo']) if mt['albedo'] else None
            if p and os.path.exists(p):
                self.tex[i] = np.asarray(Image.open(p).convert('RGB')).astype(np.float32) / 255.0

    def tris(self):
        """Yield (pos (N,3), nrm (N,3), uv (N,2), idx (M,3), material index)."""
        for s in self.mesh.submeshes:
            if len(s['idx']) == 0:
                continue
            yield (s['pos'].astype(np.float64) + self.offset, s['nrm'].astype(np.float64), s['uv'].astype(np.float64),
                   s['idx'].astype(np.int64).reshape(-1, 3), s['material'])


def rasterize(items, view, scale, origin, W, H, flat=False, light=np.array([-0.45, 0.6, 0.65])):
    _, ax_x, ax_y, ax_z = view
    light = light / np.linalg.norm(light)
    zbuf = np.full(H * W, -np.inf)
    cbuf = np.zeros((H * W, 3), np.float32)
    for it in items:
        for pos, nrm, uv, tri, mi in it.tris():
            sx = (pos @ ax_x - origin[0]) * scale + W / 2.0
            sy = H / 2.0 - (pos @ ax_y - origin[1]) * scale
            sz = pos @ ax_z
            # view-space normals for shading
            nv = np.c_[nrm @ ax_x, nrm @ ax_y, nrm @ ax_z]
            x0, y0, x1, y1, x2, y2 = sx[tri[:, 0]], sy[tri[:, 0]], sx[tri[:, 1]], sy[tri[:, 1]], sx[tri[:, 2]], sy[tri[:, 2]]
            area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
            ok = np.abs(area) > 1e-12
            tri, area = tri[ok], area[ok]
            x0, y0, x1, y1, x2, y2 = x0[ok], y0[ok], x1[ok], y1[ok], x2[ok], y2[ok]
            bx0 = np.clip(np.floor(np.minimum(np.minimum(x0, x1), x2)).astype(np.int64), 0, W - 1)
            bx1 = np.clip(np.ceil(np.maximum(np.maximum(x0, x1), x2)).astype(np.int64), 0, W - 1)
            by0 = np.clip(np.floor(np.minimum(np.minimum(y0, y1), y2)).astype(np.int64), 0, H - 1)
            by1 = np.clip(np.ceil(np.maximum(np.maximum(y0, y1), y2)).astype(np.int64), 0, H - 1)
            bw, bh = bx1 - bx0 + 1, by1 - by0 + 1
            cnt = bw * bh
            # process in chunks to bound memory
            order = np.arange(len(tri))
            start = 0
            while start < len(order):
                csum = np.cumsum(cnt[start:])
                stop = start + max(1, int(np.searchsorted(csum, 4_000_000)))
                sel = order[start:stop]
                start = stop
                c = cnt[sel]
                tid = np.repeat(sel, c)
                local = np.arange(c.sum()) - np.repeat(np.cumsum(c) - c, c)
                px = bx0[tid] + local % bw[tid]
                py = by0[tid] + local // bw[tid]
                cx, cy = px + 0.5, py + 0.5
                w0 = ((x1[tid] - cx) * (y2[tid] - cy) - (x2[tid] - cx) * (y1[tid] - cy)) / area[tid]
                w1 = ((x2[tid] - cx) * (y0[tid] - cy) - (x0[tid] - cx) * (y2[tid] - cy)) / area[tid]
                w2 = 1.0 - w0 - w1
                inside = (w0 >= -1e-6) & (w1 >= -1e-6) & (w2 >= -1e-6)
                if not inside.any():
                    continue
                tid, px, py, w0, w1, w2 = tid[inside], px[inside], py[inside], w0[inside], w1[inside], w2[inside]
                t = tri[tid]
                z = w0 * sz[t[:, 0]] + w1 * sz[t[:, 1]] + w2 * sz[t[:, 2]]
                pix = py * W + px
                # nearest fragment per pixel within this chunk
                o = np.lexsort((-z, pix))
                pix, z, tid, w0, w1, w2, t = pix[o], z[o], tid[o], w0[o], w1[o], w2[o], t[o]
                first = np.r_[True, pix[1:] != pix[:-1]]
                pix, z, w0, w1, w2, t = pix[first], z[first], w0[first], w1[first], w2[first], t[first]
                better = z > zbuf[pix]
                if not better.any():
                    continue
                pix, z, w0, w1, w2, t = pix[better], z[better], w0[better], w1[better], w2[better], t[better]
                n = w0[:, None] * nv[t[:, 0]] + w1[:, None] * nv[t[:, 1]] + w2[:, None] * nv[t[:, 2]]
                n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)
                lam = np.abs(n @ light)  # two-sided
                shade = (0.38 + 0.62 * lam)[:, None]
                if it.color is not None or flat or mi not in it.tex:
                    base = np.array(it.color if it.color is not None else (190, 190, 190), np.float32) / 255.0
                    col = np.broadcast_to(base, (len(pix), 3))
                else:
                    tex = it.tex[mi]
                    th, tw = tex.shape[:2]
                    u = w0 * uv[t[:, 0], 0] + w1 * uv[t[:, 1], 0] + w2 * uv[t[:, 2], 0]
                    v = w0 * uv[t[:, 0], 1] + w1 * uv[t[:, 1], 1] + w2 * uv[t[:, 2], 1]
                    # mesh stores v' = 1 - v_dow1; PNG rows are top-down like the DoW1 texture
                    tx = (np.mod(u, 1.0) * tw).astype(np.int64) % tw
                    ty = (np.mod(1.0 - v, 1.0) * th).astype(np.int64) % th
                    col = tex[ty, tx]
                zbuf[pix] = z
                cbuf[pix] = col * shade
    img = np.zeros((H * W, 3), np.float32)
    bg = np.array([0.93, 0.93, 0.95], np.float32)
    img[:] = bg
    hit = np.isfinite(zbuf)
    img[hit] = cbuf[hit]
    return (np.clip(img.reshape(H, W, 3), 0, 1) * 255).astype(np.uint8), hit.reshape(H, W)


def bounds(items):
    lo, hi = np.full(3, np.inf), np.full(3, -np.inf)
    for it in items:
        for pos, *_ in it.tris():
            lo = np.minimum(lo, pos.min(0)); hi = np.maximum(hi, pos.max(0))
    return lo, hi


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('out')
    ap.add_argument('rows', nargs='+')
    ap.add_argument('--size', type=int, default=360, help='pixels per view (square)')
    ap.add_argument('--flat', action='store_true', help='untextured grey shading')
    ap.add_argument('--title', default='')
    args = ap.parse_args()

    rows = [[MeshItem(s) for s in r.split('+')] for r in args.rows]
    lo, hi = np.full(3, np.inf), np.full(3, -np.inf)
    for r in rows:
        a, b = bounds(r)
        lo, hi = np.minimum(lo, a), np.maximum(hi, b)
    S = args.size
    pad = 16
    font = ImageFont.load_default()
    label_h, head_h = 30, 22 + (16 if args.title else 0)
    out = Image.new('RGB', (pad + 3 * (S + pad), head_h + len(rows) * (S + label_h + pad)), (255, 255, 255))
    dr = ImageDraw.Draw(out)
    if args.title:
        dr.text((pad, 4), args.title, fill=(0, 0, 0), font=font)
    for vi, view in enumerate(VIEWS):
        dr.text((pad + vi * (S + pad) + 4, head_h - 16), view[0] + (' (screen right = %s, up = %s)' % (
            {(-1, 0, 0): '-X', (1, 0, 0): '+X', (0, 0, 1): '+Z'}[tuple(view[1].astype(int))],
            {(0, 1, 0): '+Y', (0, 0, 1): '+Z'}[tuple(view[2].astype(int))])), fill=(60, 60, 60), font=font)
    for ri, items in enumerate(rows):
        y0 = head_h + ri * (S + label_h + pad)
        rlo, rhi = bounds(items)
        for vi, view in enumerate(VIEWS):
            _, ax_x, ax_y, _ = view
            ext_x = abs((hi - lo) @ ax_x); ext_y = abs((hi - lo) @ ax_y)
            # one scale for all views and rows: fit the largest extent of the union box
            ext = max(abs(hi - lo)) * 1.06
            scale = S / ext
            ctr = (lo + hi) / 2.0
            origin = (ctr @ ax_x, ctr @ ax_y)
            img, _ = rasterize(items, view, scale, origin, S, S, args.flat)
            x0 = pad + vi * (S + pad)
            out.paste(Image.fromarray(img), (x0, y0))
            # ground line (y = 0) for front/side
            if vi < 2:
                gy = int(S / 2.0 - (0 - origin[1]) * scale)
                if 0 <= gy < S:
                    dr.line([(x0, y0 + gy), (x0 + S - 1, y0 + gy)], fill=(200, 80, 80), width=1)
            dr.rectangle([x0 - 1, y0 - 1, x0 + S, y0 + S], outline=(160, 160, 160))
        lab = items[0].label or os.path.basename(items[0].path)
        info = '%s   bbox min %s max %s' % (lab, np.round(rlo, 3).tolist(), np.round(rhi, 3).tolist())
        dr.text((pad, y0 + S + 4), info, fill=(0, 0, 0), font=font)
        dr.text((pad, y0 + S + 16), 'scale %.1f px/unit (same for every panel); red line = ground y=0' % (S / (max(abs(hi - lo)) * 1.06)),
                fill=(90, 90, 90), font=font)
    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    out.save(args.out)
    print('wrote', args.out, out.size)


if __name__ == '__main__':
    main()
