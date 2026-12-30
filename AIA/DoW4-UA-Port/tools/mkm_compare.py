"""Compare two .mkmesh files (ours vs reference): materials, flags, per-submesh counts and
max differences of positions / normals / uvs, index equality, bounding boxes.

Usage: python -I mkm_compare.py <ours.mkmesh> <reference.mkmesh>
"""
import sys
sys.dont_write_bytecode = True  # keep tools/ free of __pycache__
import os

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mkm_read import read_mkmesh, bbox  # noqa: E402


def compare(a_path, b_path):
    A, B = read_mkmesh(a_path), read_mkmesh(b_path)
    out = []
    la, ha = bbox(A)
    lb, hb = bbox(B)
    out.append('bbox ours min=%s max=%s' % (np.round(la, 4).tolist(), np.round(ha, 4).tolist()))
    out.append('bbox ref  min=%s max=%s' % (np.round(lb, 4).tolist(), np.round(hb, 4).tolist()))
    out.append('bbox max |diff| = %.3g' % max(np.abs(la - lb).max(), np.abs(ha - hb).max()))
    nva = sum(len(s['pos']) for s in A.submeshes); nvb = sum(len(s['pos']) for s in B.submeshes)
    nta = sum(len(s['idx']) // 3 for s in A.submeshes); ntb = sum(len(s['idx']) // 3 for s in B.submeshes)
    out.append('verts ours %d ref %d | tris ours %d ref %d' % (nva, nvb, nta, ntb))
    bm = {m['name']: i for i, m in enumerate(B.materials)}
    for i, ma in enumerate(A.materials):
        mb = B.materials[bm[ma['name']]] if ma['name'] in bm else None
        out.append('material %-34s ours(albedo=%s mask=%s flags=%d) ref(%s)' % (
            ma['name'], ma['albedo'], ma['mask'] or '-', ma['flags'],
            'missing' if mb is None else 'albedo=%s mask=%s flags=%d' % (mb['albedo'], mb['mask'] or '-', mb['flags'])))
    for sa in A.submeshes:
        name = A.materials[sa['material']]['name']
        sbs = [s for s in B.submeshes if B.materials[s['material']]['name'] == name]
        if not sbs:
            out.append('  submesh %-30s no counterpart in ref' % name)
            continue
        sb = sbs[0]
        line = '  submesh %-30s verts %5d/%5d idx %5d/%5d' % (name, len(sa['pos']), len(sb['pos']), len(sa['idx']), len(sb['idx']))
        if len(sa['pos']) == len(sb['pos']):
            line += ' | pos %.2e nrm %.2e uv %.2e' % (np.abs(sa['pos'] - sb['pos']).max(), np.abs(sa['nrm'] - sb['nrm']).max(),
                                                      np.abs(sa['uv'] - sb['uv']).max())
        if len(sa['idx']) == len(sb['idx']):
            line += ' | idx equal: %s' % bool(np.array_equal(sa['idx'], sb['idx']))
        out.append(line)
    return '\n'.join(out)


if __name__ == '__main__':
    print(compare(sys.argv[1], sys.argv[2]))
