"""Quick flat-shaded render of several .obj files, one panel each (front view, then side view below), one PNG.
Usage: python -I obj_sheet.py OUT.png FILE.obj[:label] ..."""
import sys

import numpy as np
from PIL import Image, ImageDraw

out, items = sys.argv[1], sys.argv[2:]
S = 360
img = Image.new("RGB", (S * len(items), 2 * S + 20), (235, 235, 235))
dr = ImageDraw.Draw(img)
light = np.array([0.4, 0.7, 0.6]) / np.linalg.norm([0.4, 0.7, 0.6])
for k, it in enumerate(items):
    path, _, label = it.partition("|")
    V, F = [], []
    for line in open(path, encoding="utf-8", errors="replace"):
        if line.startswith("v "):
            V.append([float(x) for x in line.split()[1:4]])
        elif line.startswith("f "):
            F.append([int(p.split("/")[0]) - 1 for p in line.split()[1:4]])
    V, F = np.array(V), np.array(F)
    T = V[F]
    if len(T) > 60000:
        T = T[np.random.default_rng(0).choice(len(T), 60000, replace=False)]
    lo, hi = T.reshape(-1, 3).min(0), T.reshape(-1, 3).max(0)
    size = (hi - lo).max() or 1
    nrm = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
    nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-12
    shade = np.abs(nrm @ light) * 170 + 50
    for row, (ax, dax, sg) in enumerate(((0, 2, -1), (2, 0, 1))):
        for t in np.argsort(T[:, :, dax].mean(1) * sg):
            pts = [(k * S + 10 + (v[ax] - lo[ax]) / size * (S - 20), row * S + 20 + S - 10 - (v[1] - lo[1]) / size * (S - 20)) for v in T[t]]
            c = int(shade[t])
            dr.polygon(pts, fill=(c, c, c))
    dr.text((k * S + 6, 4), f"{label or path.split(chr(92))[-1][:40]}  tris {len(F)}  {hi[0]-lo[0]:.1f} x {hi[1]-lo[1]:.1f} x {hi[2]-lo[2]:.1f}", fill=(0, 0, 0))
img.save(out)
print(out)
