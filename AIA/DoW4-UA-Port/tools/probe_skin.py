"""Probe skin: one small box per bone of a dumped DoW4 rig, each box weighted 100 % to its bone (12-10 evening).

Answers "does ModKit put a body on this host at all?" before anyone fits a real donor to it (the AdMech Dunecrawler may
count as a vehicle). Writes the same layout the binder writes, so tools\\chaos_pack.py picks it up from staging\\sm2_bind:
  <out>\\<name>_ops.json + <out>\\infantry\\<name>\\<name>.mkskin + a 4x4 albedo.
Boxes are double-sided, so winding never hides them. Remove the folder after the test.

usage: probe_skin.py <dump.json or .mkskin> <out_dir> <name> --unit <unit_id> --avatar <avatar> [--size 0.25]
"""
import argparse
import json
import os
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mkskin_io  # noqa: E402
import sm2_retarget  # noqa: E402


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('ref'); ap.add_argument('out'); ap.add_argument('name')
    ap.add_argument('--unit', required=True); ap.add_argument('--avatar', required=True)
    ap.add_argument('--size', type=float, default=0.25)
    a = ap.parse_args()
    ref = sm2_retarget.read_ref(a.ref)
    names = list(ref['names']); binds = [np.asarray(b, np.float64) for b in ref['binds']]
    h = a.size / 2.0
    corners = np.array([[x, y, z] for x in (-h, h) for y in (-h, h) for z in (-h, h)])
    quads = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    P, N, UV, BI, BW, IDX = [], [], [], [], [], []
    for k, B in enumerate(binds):
        c = np.linalg.inv(B)[:3, 3]
        base = len(P)                                  # T71: was len(P) * 8 -> "Vertex index outside mesh"
        for q in corners:
            P.append(c + q); N.append(q / np.linalg.norm(q)); UV.append((0.5, 0.5)); BI.append((k, 0, 0, 0)); BW.append((1.0, 0, 0, 0))
        for (i0, i1, i2, i3) in quads:
            for t in ((i0, i1, i2), (i0, i2, i3)):
                IDX.append([base + t[0], base + t[1], base + t[2]])
                IDX.append([base + t[0], base + t[2], base + t[1]])      # both windings: never culled
    P = np.array(P, np.float32); N = np.array(N, np.float32); UV = np.array(UV, np.float32)
    BI = np.array(BI, np.uint16); BW = np.array(BW, np.float32); IDX = np.array(IDX, np.uint32).reshape(-1)
    rel = f'infantry/{a.name}'
    os.makedirs(os.path.join(a.out, rel), exist_ok=True)
    mkskin_io.write(os.path.join(a.out, rel, a.name + '.mkskin'), names, [b.astype(np.float32) for b in binds],
                    P, N, UV, BI, BW, IDX, [(0, len(IDX))])
    Image.new('RGB', (4, 4), (240, 40, 200)).save(os.path.join(a.out, rel, a.name + '.png'))   # loud magenta: easy to spot
    ops = [{'op': 'setUnitMesh', 'unit': a.unit, 'avatar': a.avatar, 'bodyPath': 'main',
            'bodyMeshes': [f'main_LOD{k}' for k in range(6)], 'skin': f'{rel}/{a.name}.mkskin',
            'materials': [{'albedo': f'{rel}/{a.name}.png', 'baseColorScale': 1.0}], 'hideStock': True}]
    json.dump(ops, open(os.path.join(a.out, a.name + '_ops.json'), 'w'), indent=1)
    print(f'probe: {len(names)} bones -> {len(P)} verts, {len(IDX) // 3} tris; unit {a.unit}, avatar {a.avatar}')


if __name__ == '__main__':
    main()
