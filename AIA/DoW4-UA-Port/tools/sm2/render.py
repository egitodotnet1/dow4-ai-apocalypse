"""Solid-shaded software renderer for previews (numpy z-buffer, no Blender).
render_views(V, F, path, views=("front","side","back","34"), size=700, colors=None)
V: (n,3) float, Y up. F: (m,3) int. colors: optional (m,3) per-face RGB 0..1."""
import math
import numpy as np
from PIL import Image, ImageDraw

VIEWS = {"front": 0.0, "side": 90.0, "back": 180.0, "34": 35.0, "left": -90.0}


def _rot(yaw_deg, pitch_deg=8.0):
    y, p = math.radians(yaw_deg), math.radians(pitch_deg)
    ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    rx = np.array([[1, 0, 0], [0, math.cos(p), -math.sin(p)], [0, math.sin(p), math.cos(p)]])
    return rx @ ry


def render_one(V, F, yaw, size=700, colors=None, center=None, scale=None):
    R = _rot(yaw)
    P = V @ R.T
    if center is None:
        lo, hi = V.min(0), V.max(0)
        center = (lo + hi) / 2
    c = center @ R.T
    P = P - c
    if scale is None:
        ext = np.abs(V - center).max() * 1.05
        scale = size / 2 / ext
    sx = P[:, 0] * scale + size / 2
    sy = -P[:, 1] * scale + size / 2
    sz = P[:, 2]
    zbuf = np.full((size, size), -1e30)
    img = np.full((size, size, 3), 0.93)
    tri = F
    a, b, cc = V[tri[:, 0]] @ R.T, V[tri[:, 1]] @ R.T, V[tri[:, 2]] @ R.T
    n = np.cross(b - a, cc - a)
    ln = np.linalg.norm(n, axis=1) + 1e-12
    n = n / ln[:, None]
    light = np.array([0.35, 0.55, 0.75])
    light /= np.linalg.norm(light)
    shade = 0.25 + 0.75 * np.abs(n @ light)
    base = colors if colors is not None else np.tile([0.72, 0.70, 0.66], (len(F), 1))
    for i in range(len(F)):
        i0, i1, i2 = tri[i]
        xs = np.array([sx[i0], sx[i1], sx[i2]])
        ys = np.array([sy[i0], sy[i1], sy[i2]])
        zs = np.array([sz[i0], sz[i1], sz[i2]])
        x0, x1 = int(max(0, math.floor(xs.min()))), int(min(size - 1, math.ceil(xs.max())))
        y0, y1 = int(max(0, math.floor(ys.min()))), int(min(size - 1, math.ceil(ys.max())))
        if x1 < x0 or y1 < y0:
            continue
        det = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2])
        if abs(det) < 1e-9:
            continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        l0 = ((ys[1] - ys[2]) * (gx - xs[2]) + (xs[2] - xs[1]) * (gy - ys[2])) / det
        l1 = ((ys[2] - ys[0]) * (gx - xs[2]) + (xs[0] - xs[2]) * (gy - ys[2])) / det
        l2 = 1 - l0 - l1
        m = (l0 >= 0) & (l1 >= 0) & (l2 >= 0)
        if not m.any():
            continue
        z = l0 * zs[0] + l1 * zs[1] + l2 * zs[2]
        sub = zbuf[y0:y1 + 1, x0:x1 + 1]
        w = m & (z > sub)
        sub[w] = z[w]
        img[y0:y1 + 1, x0:x1 + 1][w] = base[i] * shade[i]
    return Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8))


def render_views(V, F, path, views=("front", "side", "back", "34"), size=700, colors=None, label=""):
    V = np.asarray(V, float)
    F = np.asarray(F, int)
    lo, hi = V.min(0), V.max(0)
    center = (lo + hi) / 2
    ext = np.abs(V - center).max() * 1.05
    scale = size / 2 / ext
    tiles = [render_one(V, F, VIEWS[v], size, colors, center, scale) for v in views]
    W = Image.new("RGB", (size * len(tiles), size + 30), "white")
    d = ImageDraw.Draw(W)
    for k, t in enumerate(tiles):
        W.paste(t, (k * size, 30))
        d.text((k * size + 8, 8), f"{views[k]}  {label}", fill="black")
    W.save(path)
    return path
