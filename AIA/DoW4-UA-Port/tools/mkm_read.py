"""Reader / dumper for DoW4 ModKit static meshes (.mkmesh, magic "MKM1").

Layout (little-endian), as measured from ModKit's loader:
  "MKM1"
  int32 materialCount
    per material: Str name, Str albedo, Str mask, byte flags
      (bit 1 = AlphaBlend, bit 2 = SourcePaint)   Str = uint16 len + UTF-8
  int32 submeshCount
    per submesh: int32 materialIndex, int32 vertexCount, int32 indexCount,
                 vertexCount*float3 pos, vertexCount*float3 nrm,
                 vertexCount*float2 uv, indexCount*uint32 idx (local)

Usage:  python -I mkm_read.py <file.mkmesh> [more files...] [--uv] [--json]
"""
import struct
import sys
sys.dont_write_bytecode = True  # keep tools/ free of __pycache__
import json

import numpy as np


class MkMesh:
    def __init__(self):
        self.materials = []   # dicts: name, albedo, mask, flags
        self.submeshes = []   # dicts: material, pos (N,3), nrm (N,3), uv (N,2), idx (M,)


def _rstr(b, o):
    (n,) = struct.unpack_from('<H', b, o)
    o += 2
    return b[o:o + n].decode('utf-8', 'replace'), o + n


def read_mkmesh(path):
    b = open(path, 'rb').read()
    if b[:4] != b'MKM1':
        raise ValueError('%s: bad magic %r' % (path, b[:4]))
    o = 4
    m = MkMesh()
    (nm,) = struct.unpack_from('<i', b, o); o += 4
    for _ in range(nm):
        name, o = _rstr(b, o)
        alb, o = _rstr(b, o)
        mask, o = _rstr(b, o)
        flags = b[o]; o += 1
        m.materials.append(dict(name=name, albedo=alb, mask=mask, flags=flags))
    (ns,) = struct.unpack_from('<i', b, o); o += 4
    for _ in range(ns):
        mi, nv, ni = struct.unpack_from('<iii', b, o); o += 12
        pos = np.frombuffer(b, '<f4', nv * 3, o).reshape(nv, 3); o += nv * 12
        nrm = np.frombuffer(b, '<f4', nv * 3, o).reshape(nv, 3); o += nv * 12
        uv = np.frombuffer(b, '<f4', nv * 2, o).reshape(nv, 2); o += nv * 8
        idx = np.frombuffer(b, '<u4', ni, o); o += ni * 4
        m.submeshes.append(dict(material=mi, pos=pos, nrm=nrm, uv=uv, idx=idx))
    m.trailing = len(b) - o
    return m


def write_mkmesh(path, materials, submeshes):
    """materials: list of dict(name, albedo, mask, flags);
    submeshes: list of dict(material, pos, nrm, uv, idx)."""
    out = bytearray(b'MKM1')

    def wstr(s):
        e = s.encode('utf-8')
        out.extend(struct.pack('<H', len(e)))
        out.extend(e)

    out.extend(struct.pack('<i', len(materials)))
    for mt in materials:
        wstr(mt['name']); wstr(mt.get('albedo', '')); wstr(mt.get('mask', ''))
        out.append(int(mt.get('flags', 0)) & 0xFF)
    out.extend(struct.pack('<i', len(submeshes)))
    for sm in submeshes:
        pos = np.ascontiguousarray(sm['pos'], '<f4')
        nrm = np.ascontiguousarray(sm['nrm'], '<f4')
        uv = np.ascontiguousarray(sm['uv'], '<f4')
        idx = np.ascontiguousarray(sm['idx'], '<u4')
        out.extend(struct.pack('<iii', int(sm['material']), len(pos), len(idx)))
        out.extend(pos.tobytes()); out.extend(nrm.tobytes())
        out.extend(uv.tobytes()); out.extend(idx.tobytes())
    with open(path, 'wb') as f:
        f.write(out)


def bbox(m):
    allp = np.concatenate([s['pos'] for s in m.submeshes]) if m.submeshes else np.zeros((1, 3))
    return allp.min(0), allp.max(0)


def describe(path, show_uv=False):
    m = read_mkmesh(path)
    lo, hi = bbox(m)
    lines = ['== %s' % path]
    lines.append('materials %d, submeshes %d, trailing bytes %d' % (len(m.materials), len(m.submeshes), m.trailing))
    for i, mt in enumerate(m.materials):
        lines.append('  mat[%d] name=%r albedo=%r mask=%r flags=%d' % (i, mt['name'], mt['albedo'], mt['mask'], mt['flags']))
    for i, s in enumerate(m.submeshes):
        p = s['pos']
        nl = np.linalg.norm(s['nrm'], axis=1) if len(s['nrm']) else np.zeros(1)
        ln = '  sub[%d] mat=%d verts=%d idx=%d  min=%s max=%s  |n| %.3f..%.3f' % (
            i, s['material'], len(p), len(s['idx']),
            np.round(p.min(0), 4).tolist() if len(p) else '-', np.round(p.max(0), 4).tolist() if len(p) else '-',
            nl.min(), nl.max())
        if show_uv and len(s['uv']):
            ln += '  uv min=%s max=%s' % (np.round(s['uv'].min(0), 3).tolist(), np.round(s['uv'].max(0), 3).tolist())
        if len(s['idx']) and s['idx'].max() >= len(p):
            ln += '  !! index out of range'
        lines.append(ln)
    lines.append('  BBOX min=%s max=%s size=%s' % (np.round(lo, 4).tolist(), np.round(hi, 4).tolist(), np.round(hi - lo, 4).tolist()))
    return '\n'.join(lines), m


def winding_vs_normals(m):
    """Fraction of triangles whose geometric normal (CCW, right-handed cross) agrees with vertex normals."""
    agree = 0; total = 0
    for s in m.submeshes:
        if len(s['idx']) < 3:
            continue
        t = s['idx'].reshape(-1, 3)
        p = s['pos']
        fn = np.cross(p[t[:, 1]] - p[t[:, 0]], p[t[:, 2]] - p[t[:, 0]])
        vn = s['nrm'][t].sum(1)
        d = (fn * vn).sum(1)
        ok = np.abs(d) > 1e-12
        agree += int((d[ok] > 0).sum()); total += int(ok.sum())
    return agree, total


if __name__ == '__main__':
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    show_uv = '--uv' in sys.argv
    for a in args:
        txt, m = describe(a, show_uv)
        print(txt)
        ag, tot = winding_vs_normals(m)
        if tot:
            print('  winding: %d/%d tris have cross(b-a,c-a) along vertex normals (%.1f%%)' % (ag, tot, 100.0 * ag / tot))
