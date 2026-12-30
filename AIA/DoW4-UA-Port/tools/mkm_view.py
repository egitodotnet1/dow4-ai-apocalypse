"""mkm_view.py - quick orthographic preview of one or more .mkmesh files (flat-shaded triangles, z-buffered).
Usage: python -I mkm_view.py out.png view [--size 900] [--mark x,y,z ...] mesh1[:#rrggbb[:dx,dy,dz]] [mesh2...]
view = side (looking along -x: horizontal = z, vertical = y), top (horizontal = x... looking down: horizontal = x, vertical = z),
       front (looking along -z: horizontal = x, vertical = y).  --mark draws a cross at a point (in mesh coordinates)."""
import sys, os
import numpy as np
from PIL import Image, ImageDraw
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mkm_info import read_mkm


def axes(view):
    # returns (h index, v index, depth index, depth sign) ; depth: bigger = nearer the viewer
    if view == "side": return 2, 1, 0, -1     # viewer on +x looking toward -x? we show z to the right, y up
    if view == "top": return 0, 2, 1, 1       # viewer above (+y): x right, z up
    if view == "front": return 0, 1, 2, 1     # viewer at +z looking back: x right, y up
    raise SystemExit("view must be side|top|front")


def main():
    a = sys.argv[1:]
    out, view = a[0], a[1]
    size = 900; marks = []; meshes = []
    i = 2
    while i < len(a):
        if a[i] == "--size": size = int(a[i + 1]); i += 2; continue
        if a[i] == "--mark": marks.append([float(t) for t in a[i + 1].split(",")]); i += 2; continue
        meshes.append(a[i]); i += 1
    hi_, vi_, di_, ds = axes(view)
    tris = []  # (pts3 (3x3), color)
    palette = ["#9aa3ad", "#e0503a", "#3a8ee0", "#e0c03a", "#5ac85a"]
    for k, spec in enumerate(meshes):
        parts = spec.split(":")
        path = parts[0]
        if len(parts) > 1 and len(parts[0]) == 1:  # windows drive letter
            path = parts[0] + ":" + parts[1]; parts = [path] + parts[2:]
        col = parts[1] if len(parts) > 1 and parts[1] else palette[k % len(palette)]
        off = np.array([float(t) for t in parts[2].split(",")]) if len(parts) > 2 else np.zeros(3)
        mats, subs = read_mkm(path)
        rgb = np.array([int(col[1:3], 16), int(col[3:5], 16), int(col[5:7], 16)], float)
        for sb in subs:
            P = np.array(sb["pos"], float) + off
            I = np.array(sb["idx"], int).reshape(-1, 3)
            for t in I:
                tris.append((P[t], rgb))
    allp = np.concatenate([t[0] for t in tris] + [np.array(marks).reshape(-1, 3)] if marks else [t[0] for t in tris])
    lo = allp.min(0); hi = allp.max(0)
    span = max(hi[hi_] - lo[hi_], hi[vi_] - lo[vi_]) * 1.08
    cx = (hi[hi_] + lo[hi_]) / 2; cy = (hi[vi_] + lo[vi_]) / 2
    def to_px(p):
        x = (p[..., hi_] - cx) / span * size + size / 2
        y = size / 2 - (p[..., vi_] - cy) / span * size
        return x, y
    img = np.full((size, size, 3), 250, np.uint8)
    zb = np.full((size, size), -1e9)
    light = np.array([0.4, 0.8, 0.45]); light /= np.linalg.norm(light)
    for P, rgb in tris:
        n = np.cross(P[1] - P[0], P[2] - P[0]); ln = np.linalg.norm(n)
        if ln < 1e-12: continue
        n /= ln
        shade = 0.35 + 0.65 * abs(float(n @ light))
        c = np.clip(rgb * shade, 0, 255).astype(np.uint8)
        x, y = to_px(P); d = P[:, di_] * ds
        x0, x1 = int(max(0, np.floor(x.min()))), int(min(size - 1, np.ceil(x.max())))
        y0, y1 = int(max(0, np.floor(y.min()))), int(min(size - 1, np.ceil(y.max())))
        if x1 < x0 or y1 < y0: continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        den = (y[1] - y[2]) * (x[0] - x[2]) + (x[2] - x[1]) * (y[0] - y[2])
        if abs(den) < 1e-9: continue
        w0 = ((y[1] - y[2]) * (gx - x[2]) + (x[2] - x[1]) * (gy - y[2])) / den
        w1 = ((y[2] - y[0]) * (gx - x[2]) + (x[0] - x[2]) * (gy - y[2])) / den
        w2 = 1 - w0 - w1
        m = (w0 >= -1e-6) & (w1 >= -1e-6) & (w2 >= -1e-6)
        if not m.any(): continue
        dep = w0 * d[0] + w1 * d[1] + w2 * d[2]
        sub = zb[y0:y1 + 1, x0:x1 + 1]
        win = m & (dep > sub)
        sub[win] = dep[win]
        img[y0:y1 + 1, x0:x1 + 1][win] = c
    im = Image.fromarray(img); dr = ImageDraw.Draw(im)
    for mk in marks:
        x, y = to_px(np.array(mk, float))
        dr.line([x - 14, y, x + 14, y], fill=(0, 140, 0), width=3); dr.line([x, y - 14, x, y + 14], fill=(0, 140, 0), width=3)
    # scale bar: 1 m
    px1 = size / span
    dr.line([20, size - 20, 20 + px1, size - 20], fill=(0, 0, 0), width=3); dr.text((24, size - 38), "1 unit", fill=(0, 0, 0))
    hn = "xyz"[hi_]; vn = "xyz"[vi_]
    dr.text((10, 8), f"{view}: right = +{hn}, up = +{vn}", fill=(0, 0, 0))
    im.save(out); print("wrote", out)


if __name__ == "__main__":
    main()
