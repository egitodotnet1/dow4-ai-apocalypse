"""Quick look at a folder of STL parts: total triangles, and one flat-shaded front + side render of all parts together
(randomly sampled, so huge print files stay fast). Usage: python -I stl_sheet.py FOLDER OUT.png [sample=250000]"""
import glob
import os
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw

folder, out = sys.argv[1], sys.argv[2]
SAMPLE = int(sys.argv[3]) if len(sys.argv) > 3 else 250000
files = sorted(glob.glob(os.path.join(folder, "**", "*.stl"), recursive=True))
parts, total = [], 0
for p in files:
    with open(p, "rb") as f:
        b = f.read()
    n = struct.unpack_from("<I", b, 80)[0]
    if 84 + n * 50 == len(b):
        rec = np.frombuffer(b, dtype=np.dtype([("n", "<f4", 3), ("v", "<f4", (3, 3)), ("a", "<u2")]), count=n, offset=84)
        tri = rec["v"]
    else:                                           # ASCII STL
        vs = [list(map(float, l.split()[1:4])) for l in b.decode("latin-1").splitlines() if l.strip().startswith("vertex")]
        tri = np.array(vs, np.float32).reshape(-1, 3, 3)
    total += len(tri)
    parts.append(tri)
rng = np.random.default_rng(0)
weights = np.array([len(t) for t in parts], float)
take = [t[rng.choice(len(t), min(len(t), max(1, int(SAMPLE * len(t) / weights.sum()))), replace=False)] if len(t) > 0 else t for t in parts]
T = np.concatenate(take).astype(np.float64)
lo, hi = T.reshape(-1, 3).min(0), T.reshape(-1, 3).max(0)
size = (hi - lo).max() or 1
S = 640
img = Image.new("RGB", (2 * S, S + 24), (235, 235, 235))
dr = ImageDraw.Draw(img)
light = np.array([0.4, 0.5, 0.75]) / np.linalg.norm([0.4, 0.5, 0.75])
nrm = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-12
shade = np.abs(nrm @ light) * 170 + 50
up = 2                                              # STL for printing: Z is up
for k, (ax, dax) in enumerate(((0, 1), (1, 0))):
    for t in np.argsort(T[:, :, dax].mean(1)):
        pts = [(k * S + 12 + (v[ax] - lo[ax]) / size * (S - 24), 24 + S - 12 - (v[up] - lo[up]) / size * (S - 24)) for v in T[t]]
        c = int(shade[t])
        dr.polygon(pts, fill=(c, c, c))
dr.text((6, 4), f"{os.path.basename(folder.rstrip(chr(92)))}: {len(files)} parts, {total:,} tris (render samples {len(T):,}); size {hi[0]-lo[0]:.0f} x {hi[1]-lo[1]:.0f} x {hi[2]-lo[2]:.0f} mm  | front (X-Z) | side (Y-Z)", fill=(0, 0, 0))
img.save(out)
print(out, len(files), total)
