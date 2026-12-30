"""MKSKIN01 reader/writer (format read from ModKit 0.5.0's SkinFile constructor IL, 12-10):
  'MKSKIN01', u32 vertices (<=1e6), u32 indices (<=6e6), u32 bones (<=512), u32 slots (<=256)
  bones: u16 name length (1..256), ASCII name, 16 x f32 matrix (row-major, m[r][c])
  vertices: 3f position, 3f normal, 2f uv, 4 x u16 bone index (< bones), 4 x f32 weight (0..1)
  indices: u32 each (< vertices); slots: u32 start, u32 count (count % 3 == 0, slots cover every index)"""
import struct, sys
import numpy as np

def read(path):
    b = open(path, 'rb').read()
    assert b[:8] == b'MKSKIN01', b[:8]
    nv, ni, nb, ns = struct.unpack_from('<4I', b, 8)
    o = 24; names, binds = [], []
    for _ in range(nb):
        (ln,) = struct.unpack_from('<H', b, o); o += 2
        names.append(b[o:o + ln].decode('ascii')); o += ln
        binds.append(np.array(struct.unpack_from('<16f', b, o), dtype=np.float32).reshape(4, 4)); o += 64
    vt = np.dtype([('p', '<f4', 3), ('n', '<f4', 3), ('uv', '<f4', 2), ('bi', '<u2', 4), ('bw', '<f4', 4)])
    verts = np.frombuffer(b, vt, nv, o); o += nv * vt.itemsize
    idx = np.frombuffer(b, '<u4', ni, o); o += ni * 4
    slots = [struct.unpack_from('<2I', b, o + 8 * k) for k in range(ns)]; o += ns * 8
    assert o == len(b), (o, len(b))
    return dict(names=names, binds=binds, verts=verts, idx=idx, slots=slots)

def write(path, names, binds, pos, nrm, uv, bi, bw, idx, slots):
    out = [b'MKSKIN01', struct.pack('<4I', len(pos), len(idx), len(names), len(slots))]
    for n, m in zip(names, binds):
        e = n.encode('ascii'); out += [struct.pack('<H', len(e)), e, np.asarray(m, '<f4').reshape(16).tobytes()]
    vt = np.dtype([('p', '<f4', 3), ('n', '<f4', 3), ('uv', '<f4', 2), ('bi', '<u2', 4), ('bw', '<f4', 4)])
    v = np.zeros(len(pos), vt); v['p'], v['n'], v['uv'], v['bi'], v['bw'] = pos, nrm, uv, bi, bw
    out += [v.tobytes(), np.asarray(idx, '<u4').tobytes()] + [struct.pack('<2I', s, c) for s, c in slots]
    open(path, 'wb').write(b''.join(out))

if __name__ == '__main__':
    s = read(sys.argv[1])
    v = s['verts']
    print(f"{len(v)} verts, {len(s['idx'])//3} tris, {len(s['names'])} bones, slots {s['slots']}")
    print('bbox', v['p'].min(0).round(3), v['p'].max(0).round(3), '| weight sums', np.round(v['bw'].sum(1).min(), 3), np.round(v['bw'].sum(1).max(), 3))
    print('bones:', ', '.join(s['names'][:200]))
    print('bind[0]:', s['binds'][0].round(3).tolist())
