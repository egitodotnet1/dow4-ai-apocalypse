"""Read-only parser for Dawn of War II (Retribution / Elite mod) `.model` files (Relic Chunky v3).

Format notes live in notes\\dow2_model_format_2026-12-09.md. Field layouts were found by reading the
files (hex dumps + whole-archive surveys of all 2,946 Elite models); chunk names and the vertex-element
type table (0 pos, 1 bone indices, 2 bone weights, 3 normal, 4 binormal, 5 tangent, 6 colour, 8/9 UV)
agree with atmalto/dow2-blender (GitHub, model/importer_meshes.py), which was read for cross-checking.

File header (36 bytes): "Relic Chunky\\r\\n\\x1a\\0", int32 version (3), int32 platform (1),
int32 header size (36), int32 chunk-header size (28), int32 (1).
Chunk header (28 bytes): char[4] type (DATA/FOLD), char[4] id, int32 version, int32 payload size,
int32 name length, int32 unk1 (-1 DATA / 0 FOLD, sometimes 1 or 2), int32 unk2 (0); then the name.

Tree (what this parser reads):
  FOLDMODL v1 (name = model name)
    FOLDMTRL v1 (name = material)  DATAINFO v1 (shader name str)  + DATA VAR v1 * n (material variables)
    FOLDMESH v3 > FOLDMGRP v3 > FOLDMESH v3 (name = mesh variant, e.g. 'healthy')
        > FOLDIMDG v1 > FOLDMESH v3 (name 'variant:lodN') > FOLDIMOD v4  [DATADATA v9 (int32)]
            > FOLDMESH v3 (name = submesh) > FOLDTRIM v7 > DATADATA v7 (geometry) + DATABVOL v2 * n
      DATANODE v3 (in MGRP: two strings)
    DATAMRKS v1 (markers)   FOLDSKEL v3: DATAINFO v1 (bone count) + DATABONE v7 * n
    FOLDMSBP v1: DATAMSD v1/v2, DATACNBP v3     DATADTBP v3 (state variables, e.g. damage_state)

Coordinates are returned exactly as stored (left-handed, Y up, +Z = model front, +X = model right;
measured from bone names rig_l_* at -X, rig_r_* at +X and the gun barrels pointing +Z).
Matrices are returned as 4x4 numpy arrays in column-vector convention (p' = M @ [p,1]).

Usage:  python -I dow2_model.py FILE.model [--verbose]       (prints a summary + byte-coverage check)
        python -I dow2_model.py --survey GLOB                 (parse many files, report failures)
"""
import glob
import struct
import sys

sys.dont_write_bytecode = True

import numpy as np

# ----------------------------------------------------------------------------------- chunky


class Chunk:
    __slots__ = ('type', 'id', 'ver', 'size', 'name', 'off', 'end', 'hdr', 'u1', 'u2', 'kids', 'parent')

    @property
    def key(self):
        return self.type + self.id

    def find(self, key):
        return [k for k in self.kids if k.key == key]

    def first(self, key):
        for k in self.kids:
            if k.key == key:
                return k
        return None

    def __repr__(self):
        return '<%s v%d %r size=%d @%d>' % (self.key, self.ver, self.name, self.size, self.off)


def _parse_chunks(b, o, end, parent, problems):
    out = []
    while o < end:
        if o + 28 > end or b[o:o + 4] not in (b'DATA', b'FOLD'):
            problems.append('junk/unparsed bytes %d..%d inside %r' % (o, end, parent))
            break
        c = Chunk()
        c.hdr = o
        c.type = b[o:o + 4].decode()
        c.id = b[o + 4:o + 8].decode('latin-1')
        c.ver, c.size, nl, c.u1, c.u2 = struct.unpack_from('<5i', b, o + 8)
        c.name = b[o + 28:o + 28 + nl].split(b'\0')[0].decode('latin-1')
        c.off = o + 28 + nl
        c.end = c.off + c.size
        c.parent = parent
        c.kids = []
        if c.end > end:
            problems.append('chunk %r overruns its parent (%d > %d)' % (c, c.end, end))
            break
        if c.type == 'FOLD':
            c.kids = _parse_chunks(b, c.off, c.end, c, problems)
        out.append(c)
        o = c.end
    return out


def read_chunky(path_or_bytes):
    b = open(path_or_bytes, 'rb').read() if isinstance(path_or_bytes, str) else path_or_bytes
    if not b.startswith(b'Relic Chunky\r\n\x1a\0'):
        raise ValueError('not a Relic Chunky file')
    ver, plat, hsize, chsize, unk = struct.unpack_from('<5i', b, 16)
    if ver != 3 or chsize != 28:
        raise ValueError('unsupported chunky version %d / chunk header %d (DoW2 = 3 / 28)' % (ver, chsize))
    problems = []
    roots = _parse_chunks(b, hsize, len(b), None, problems)
    return b, dict(version=ver, platform=plat, header_size=hsize), roots, problems


def walk(chunks):
    for c in chunks:
        yield c
        yield from walk(c.kids)


class Reader:
    def __init__(self, b, chunk):
        self.b, self.o, self.end, self.chunk = b, chunk.off, chunk.end, chunk

    def need(self, n):
        if self.o + n > self.end:
            raise ValueError('read past end of %r (+%d at %d)' % (self.chunk, n, self.o))

    def i32(self):
        self.need(4); (v,) = struct.unpack_from('<i', self.b, self.o); self.o += 4; return v

    def u32(self):
        self.need(4); (v,) = struct.unpack_from('<I', self.b, self.o); self.o += 4; return v

    def f32(self, n=1):
        self.need(4 * n)
        v = np.frombuffer(self.b, '<f4', n, self.o).astype(np.float64); self.o += 4 * n
        return v if n > 1 else float(v[0])

    def raw(self, n):
        self.need(n); v = self.b[self.o:self.o + n]; self.o += n; return v

    def str(self):
        n = self.i32()
        if n < 0 or n > 65536:
            raise ValueError('bad string length %d at %d in %r' % (n, self.o - 4, self.chunk))
        return self.raw(n).split(b'\0')[0].decode('latin-1')

    def left(self):
        return self.end - self.o


# ----------------------------------------------------------------------------------- data classes

VAR_TYPES = {1: 'float', 5: 'float4', 8: 'matrix4x4', 9: 'texture', 10: 'bool'}   # measured; others kept raw
TEX_ROLES = {'diffuseTex': 'dif', 'normalMap': 'nrm', 'occlusionTex': 'ocl', 'specularTex': 'spc',
             'teamTex': 'tem', 'glossTex': 'gls', 'emissiveTex': 'emi', 'dirtTex': 'drt',
             'badge1Tex': 'badge1', 'badge2Tex': 'badge2'}


class Material:
    def __init__(self, name):
        self.name, self.shader, self.vars = name, '', {}

    def textures(self):
        return {k: v for k, (t, v) in self.vars.items() if t == 9 and v}


class Bone:
    def __init__(self, idx, name, parent, rot, pos, extra):
        self.idx, self.name, self.parent = idx, name, parent
        self.rot = rot          # 3x3, column-vector convention (local -> parent)
        self.pos = pos          # translation in parent space
        self.extra = extra      # raw trailing values (int after parent, 2 floats at the end)
        self.local = np.eye(4); self.local[:3, :3] = rot; self.local[:3, 3] = pos
        self.world = None


class SubMesh:
    pass


ELEM_NAMES = {0: 'position', 1: 'bone_index', 2: 'bone_weight', 3: 'normal', 4: 'binormal', 5: 'tangent',
              6: 'color', 8: 'uv0', 9: 'uv1'}
DTYPE_SIZE = {2: 4, 3: 8, 4: 12, 14: 4}   # 2 = 4 packed bytes (D3DCOLOR), 3 = float2, 4 = float3, 14 = UBYTE4


def d3dcolor(raw4):
    """N x 4 uint8 in memory order B,G,R,A -> N x 4 float (R,G,B,A) in 0..1 (D3DDECLTYPE_D3DCOLOR)."""
    a = raw4.astype(np.float64) / 255.0
    return a[:, [2, 1, 0, 3]]


def mat43_to_44(f12):
    """D3D row-vector 4x3 (rows: X axis, Y axis, Z axis, translation) -> 4x4 column-vector matrix."""
    m = np.asarray(f12, np.float64).reshape(4, 3)
    M = np.eye(4)
    M[:3, :3] = m[:3].T
    M[:3, 3] = m[3]
    return M


# ----------------------------------------------------------------------------------- model


class Dow2Model:
    def __init__(self, path):
        self.path = path
        self.b, self.header, self.roots, self.problems = read_chunky(path)
        self.name = ''
        self.materials = {}
        self.bones = []
        self.submeshes = []
        self.markers = []
        self.mesh_variants = []      # names of MGRP children (e.g. healthy)
        self.lods = []               # (variant, lod name)
        self.state_vars = []         # DTBP: (name, [values], default)
        self.msd = []                # raw MSD info
        self.node_strings = []
        self.bone_count_declared = None
        self.coverage = {}           # chunk key -> unconsumed bytes (DATA chunks this parser understands)
        self.unknown_chunks = {}     # chunk key -> count (not decoded)
        self._parse()

    # ------------------------------------------------------------------ helpers
    def _done(self, r):
        k = r.chunk.key + ' v%d' % r.chunk.ver
        left = r.left()
        if left:
            self.coverage[k] = self.coverage.get(k, 0) + left
            self.problems.append('%d bytes left unread in %r' % (left, r.chunk))
        else:
            self.coverage.setdefault(k, 0)

    # ------------------------------------------------------------------ parse
    def _parse(self):
        modl = [c for c in self.roots if c.key == 'FOLDMODL']
        if not modl:
            self.problems.append('no FOLDMODL root (roots: %s)' % [c.key for c in self.roots])
            top = self.roots
        else:
            self.name = modl[0].name
            top = modl[0].kids
        handled = {'FOLDMTRL', 'FOLDMESH', 'DATAMRKS', 'FOLDSKEL', 'FOLDMSBP', 'DATADTBP'}
        for c in top:
            k = c.key
            try:
                if k == 'FOLDMTRL':
                    self._material(c)
                elif k == 'FOLDMESH':
                    self._mesh_root(c)
                elif k == 'DATAMRKS':
                    self._markers(c)
                elif k == 'FOLDSKEL':
                    self._skeleton(c)
                elif k == 'FOLDMSBP':
                    self._msbp(c)
                elif k == 'DATADTBP':
                    self._dtbp(c)
                else:
                    self.unknown_chunks[k] = self.unknown_chunks.get(k, 0) + 1
            except Exception as e:  # keep going; report
                self.problems.append('%s: %s: %s' % (c, type(e).__name__, e))
        self._compute_world()

    def _material(self, c):
        m = Material(c.name)
        for k in c.kids:
            r = Reader(self.b, k)
            if k.key == 'DATAINFO':
                m.shader = r.str()
            elif k.key == 'DATA\0VAR':
                name = r.str(); typ = r.u32(); n = r.u32(); raw = r.raw(n)
                if typ == 9:
                    val = raw.split(b'\0')[0].decode('latin-1')
                elif typ == 10:
                    val = bool(raw[0]) if n else False
                elif typ in (1, 5, 8) and n % 4 == 0:
                    val = np.frombuffer(raw, '<f4').astype(float).tolist()
                    val = val[0] if typ == 1 and len(val) == 1 else val
                elif typ == 11:
                    val = raw.split(b'\0')[0].decode('latin-1')
                else:
                    val = raw.hex()
                m.vars[name] = (typ, val)
            else:
                self.unknown_chunks[k.key] = self.unknown_chunks.get(k.key, 0) + 1
                continue
            self._done(r)
        self.materials[m.name] = m

    def _mesh_root(self, c):
        for grp in c.find('FOLDMGRP'):
            for k in grp.kids:
                if k.key == 'FOLDMESH':
                    self.mesh_variants.append(k.name)
                    self._mesh_variant(k, k.name)
                elif k.key == 'DATANODE':
                    r = Reader(self.b, k)
                    self.node_strings = self._tokens(r)    # v3: two strings (variant names); v2: other layout
                    self._done(r)
                else:
                    self.unknown_chunks[k.key] = self.unknown_chunks.get(k.key, 0) + 1
        for k in c.kids:
            if k.key != 'FOLDMGRP':
                self.unknown_chunks[k.key] = self.unknown_chunks.get(k.key, 0) + 1

    def _mesh_variant(self, c, variant):
        for imdg in c.kids:
            if imdg.key != 'FOLDIMDG':
                self.unknown_chunks[imdg.key] = self.unknown_chunks.get(imdg.key, 0) + 1
                continue
            for lodm in imdg.kids:
                if lodm.key != 'FOLDMESH':
                    self.unknown_chunks[lodm.key] = self.unknown_chunks.get(lodm.key, 0) + 1
                    continue
                lodname = lodm.name
                self.lods.append((variant, lodname))
                for imod in lodm.find('FOLDIMOD'):
                    flag = None
                    for k in imod.kids:
                        if k.key == 'DATADATA':
                            r = Reader(self.b, k); flag = r.i32(); self._done(r)
                        elif k.key == 'FOLDMESH':
                            for trim in k.find('FOLDTRIM'):
                                s = self._trim(trim)
                                s.variant, s.lod, s.imod_flag = variant, lodname, flag
                                s.lod_index = _lod_number(lodname)
                                self.submeshes.append(s)
                        else:
                            self.unknown_chunks[k.key] = self.unknown_chunks.get(k.key, 0) + 1

    def _trim(self, trim):
        s = SubMesh()
        s.name = trim.name
        s.bvols = []
        d = trim.first('DATADATA')
        if d is None:
            raise ValueError('TRIM without DATADATA')
        r = Reader(self.b, d)
        ne = r.i32()
        elems = [(r.i32(), r.i32(), r.i32()) for _ in range(ne)]   # (type, version, dtype)
        nv = r.i32(); stride = r.i32()
        sizes = []
        for t, v, dt in elems:
            if dt not in DTYPE_SIZE:
                raise ValueError('unknown vertex data type %d' % dt)
            sizes.append(DTYPE_SIZE[dt])
        if sum(sizes) != stride:
            raise ValueError('stride %d != sum of elements %d' % (stride, sum(sizes)))
        r.need(nv * stride)
        vb = np.frombuffer(self.b, np.uint8, nv * stride, r.o).reshape(nv, stride)
        r.o += nv * stride
        s.elements = elems
        s.nverts = nv
        s.attrs = {}
        off = 0
        for (t, v, dt), sz in zip(elems, sizes):
            col = np.ascontiguousarray(vb[:, off:off + sz])
            off += sz
            name = ELEM_NAMES.get(t, 'elem%d' % t)
            if dt == 4:
                val = col.view('<f4').reshape(nv, 3).astype(np.float64)
            elif dt == 3:
                val = col.view('<f4').reshape(nv, 2).astype(np.float64)
            elif dt == 14:
                val = col.copy()                      # 4 x uint8 bone indices (into s.skin_bones)
            elif dt == 2:
                if t == 2:
                    val = d3dcolor(col)               # weights, D3DCOLOR order
                elif t in (3, 4, 5):
                    val = d3dcolor(col)[:, :3] * 2.0 - 1.0
                else:
                    val = d3dcolor(col)
            s.attrs[name] = val
        # index buffer: int32 flag (1 in 7,568 submeshes, 0 in the one 'version 3' submesh; meaning unknown),
        # int32 index count, int32 3 (primitive type? always 3 = triangle list), int32 index count again
        s.index_flag = r.i32(); n = r.i32(); s.index_prim = r.i32(); n2 = r.i32()
        if n2 != n or s.index_prim != 3:
            raise ValueError('index header (%d, %d, %d, %d) not as measured' % (s.index_flag, n, s.index_prim, n2))
        r.need(2 * n)
        s.indices = np.frombuffer(self.b, '<u2', n, r.o).astype(np.int64); r.o += 2 * n
        s.material = r.str()
        nb = r.i32()
        s.skin_bones = []
        for _ in range(nb):
            world = mat43_to_44(r.f32(12)); inv = mat43_to_44(r.f32(12)); name = r.str()
            s.skin_bones.append((name, world, inv))
        s.tail = r.raw(r.left()) if r.left() <= 64 else None
        if s.tail is None:
            raise ValueError('unexpected %d trailing bytes in TRIM data of %s' % (r.left(), s.name))
        r.o = r.end
        self._done(r)
        for k in trim.kids:
            if k.key == 'DATABVOL':
                rb = Reader(self.b, k)
                flag = rb.raw(1)[0]; vals = rb.f32(15)
                s.bvols.append((flag, vals)); self._done(rb)
            elif k.key != 'DATADATA':
                self.unknown_chunks[k.key] = self.unknown_chunks.get(k.key, 0) + 1
        return s

    def _markers(self, c):
        r = Reader(self.b, c)
        n = r.i32()
        for _ in range(n):
            name = r.str(); parent = r.str(); m = r.f32(12)
            M = mat43_to_44(m)
            np_ = r.i32()
            params = {}
            for _ in range(np_):
                pn = r.str(); pt = r.i32(); pl = r.i32(); pv = r.raw(pl)
                params[pn] = pv.split(b'\0')[0].decode('latin-1') if pt == 11 else pv.hex()
            self.markers.append(dict(name=name, parent=parent, local=M, params=params))
        self._done(r)

    def _skeleton(self, c):
        for k in c.kids:
            r = Reader(self.b, k)
            if k.key == 'DATAINFO':
                self.bone_count_declared = r.i32()
            elif k.key == 'DATABONE':
                parent = r.i32(); unk = r.i32(); f = r.f32(14)
                rot = f[:9].reshape(3, 3).T          # stored as D3D rows; transpose to column-vector
                self.bones.append(Bone(len(self.bones), k.name, parent, rot, f[9:12].copy(), (unk, f[12], f[13])))
            else:
                self.unknown_chunks[k.key] = self.unknown_chunks.get(k.key, 0) + 1
                continue
            self._done(r)

    def _tokens(self, r):
        """Generic decode of small blueprint chunks: length-prefixed printable strings, else int32."""
        vals = []
        while r.left() >= 4:
            n = struct.unpack_from('<i', self.b, r.o)[0]
            body = self.b[r.o + 4:r.o + 4 + n] if 0 < n <= r.left() - 4 else b''
            if body and all(32 <= ch < 127 for ch in body.rstrip(b'\0')):
                vals.append(r.str())
            else:
                vals.append(r.i32())
        if r.left():
            vals.append(r.raw(r.left()).hex())
        return vals

    def _msbp(self, c):
        # MSD v1: int32 (count?); MSD v2: str variant, int32, str variant; CNBP v3: int32. Meanings unconfirmed.
        for k in c.kids:
            r = Reader(self.b, k)
            self.msd.append((k.key.strip(), k.ver, self._tokens(r)))
            self._done(r)

    def _dtbp(self, c):
        r = Reader(self.b, c)
        try:
            r.i32(); n = r.i32()          # int32 0 (measured), int32 count
            for _ in range(n):
                name = r.str(); nv = r.i32(); vals = [r.str() for _ in range(nv)]; default = r.str()
                self.state_vars.append((name, vals, default))
            nf = r.i32()                  # numeric state variables: str name + 3 floats (default/min/max?)
            for _ in range(nf):
                name = r.str(); vals = r.f32(3).tolist(); flag = r.raw(1)[0]   # + 1 byte (unknown)
                self.state_vars.append((name, vals, flag))
        except ValueError as e:
            self.problems.append('DTBP: %s' % e)
            r.o = r.end
        self._done(r)

    def _compute_world(self):
        for b in self.bones:
            if 0 <= b.parent < len(self.bones) and b.parent < b.idx:
                b.world = self.bones[b.parent].world @ b.local
            else:
                if b.parent >= 0:
                    self.problems.append('bone %s: parent %d not before it' % (b.name, b.parent))
                b.world = b.local.copy()

    # ------------------------------------------------------------------ queries
    def bone_index(self, name):
        for b in self.bones:
            if b.name == name:
                return b.idx
        return -1

    def check(self):
        """Integrity checks: returns list of problem strings (empty = clean)."""
        out = list(self.problems)
        for s in self.submeshes:
            if len(s.indices) % 3:
                out.append('%s: index count %d not a multiple of 3' % (s.name, len(s.indices)))
            if len(s.indices) and (s.indices.max() >= s.nverts):
                out.append('%s: index %d >= vertex count %d' % (s.name, s.indices.max(), s.nverts))
            if s.material not in self.materials:
                out.append('%s: material %r not defined' % (s.name, s.material))
            if 'bone_index' in s.attrs and len(s.skin_bones):
                if s.attrs['bone_index'].max() >= len(s.skin_bones):
                    w = s.attrs['bone_weight']
                    bad = (s.attrs['bone_index'] >= len(s.skin_bones)) & (w > 0)
                    if bad.any():
                        out.append('%s: weighted bone index beyond skin list (%d)' % (s.name, len(s.skin_bones)))
            for nm, _, _ in s.skin_bones:
                if self.bones and self.bone_index(nm) < 0:
                    out.append('%s: skin bone %r not in skeleton' % (s.name, nm))
            p = s.attrs.get('position')
            if p is not None and not np.isfinite(p).all():
                out.append('%s: non-finite positions' % s.name)
        return out

    def summary(self):
        lines = ['%s  model=%r  bones=%d  materials=%d  submeshes=%d  markers=%d' % (
            self.path, self.name, len(self.bones), len(self.materials), len(self.submeshes), len(self.markers))]
        lines.append('  variants: %s' % self.mesh_variants)
        lines.append('  lods: %s' % self.lods)
        for s in self.submeshes:
            lines.append('  [%s | %s] %s  verts=%d tris=%d mat=%s skin=%d elems=%s' % (
                s.variant, s.lod, s.name, s.nverts, len(s.indices) // 3, s.material, len(s.skin_bones),
                [ELEM_NAMES.get(t, t) for t, _, _ in s.elements]))
        for m in self.materials.values():
            lines.append('  material %s (%s): %s' % (m.name, m.shader, m.textures()))
        if self.state_vars:
            lines.append('  state vars: %s' % self.state_vars)
        return '\n'.join(lines)


def _lod_number(name):
    tail = name.rsplit(':', 1)[-1].lower()
    if tail.startswith('lod'):
        try:
            return int(tail[3:])
        except ValueError:
            pass
    return 0


def byte_coverage(path):
    """Every byte of the file must belong to a chunk header/name/payload; returns (ok, message)."""
    b, hdr, roots, problems = read_chunky(path)
    last = max((c.end for c in roots), default=hdr['header_size'])
    if problems:
        return False, '; '.join(problems)
    if last != len(b):
        return False, 'chunks end at %d, file is %d bytes' % (last, len(b))
    return True, 'chunk tree covers all %d bytes' % len(b)


def main(argv):
    if len(argv) >= 2 and argv[0] == '--survey':
        files = sorted(set(sum((glob.glob(g, recursive=True) for g in argv[1:]), [])))
        nfail = 0
        cov = {}
        unk = {}
        tails = {}
        for f in files:
            try:
                m = Dow2Model(f)
                probs = m.check()
                for k, v in m.coverage.items():
                    cov[k] = cov.get(k, 0) + v
                for k, v in m.unknown_chunks.items():
                    unk[k] = unk.get(k, 0) + v
                for s in m.submeshes:
                    tails[s.tail.hex()] = tails.get(s.tail.hex(), 0) + 1
                ok, msg = byte_coverage(f)
                if not ok:
                    probs.append(msg)
                if probs:
                    nfail += 1
                    print('PROBLEMS', f, probs[:4])
            except Exception as e:
                nfail += 1
                print('FAIL', f, type(e).__name__, e)
        print('files %d, with problems %d' % (len(files), nfail))
        print('unread bytes per DATA chunk kind:', cov)
        print('undecoded chunk kinds:', unk)
        print('TRIM tails:', sorted(tails.items(), key=lambda kv: -kv[1])[:10])
        return
    m = Dow2Model(argv[0])
    print(m.summary())
    ok, msg = byte_coverage(argv[0])
    print('coverage:', msg)
    print('checks:', m.check() or 'clean')
    if '--verbose' in argv:
        for b in m.bones:
            print('  bone %2d %-30s parent %2d pos %s extra %s' % (b.idx, b.name, b.parent, np.round(b.pos, 4), b.extra))
        for mk in m.markers:
            print('  marker %-30s on %-24s pos %s %s' % (mk['name'], mk['parent'], np.round(mk['local'][:3, 3], 3), mk['params']))
        print('  msd:', m.msd)


if __name__ == '__main__':
    main(sys.argv[1:])
