"""Parser for Dawn of War 1 model files (.whm, Relic Chunky).

Parsed pieces:
  DATASSHR  (v2)  material/shader name (chunk name) -> texture path (payload)
  DATASKEL  (v5)  bones: name, parent, local pos (float3), local rot quat (x,y,z,w)
  FOLDMSGR  (v1)  mesh group:
      FOLDMSLC (v1) per mesh slice (chunk name = slice name)
          DATADATA (v2)  vertices / skin / normals / uv / per-material triangle lists
          DATABVOL (v2)  bounding volume
      DATADATA (v1)  slice table: name, int32, int32 bone (-1 = none)
  DATAMARK  (v1)  markers: name, parent bone name, 3x3 rot + pos
  FOLDANIM  (v3)  animations (only names are listed; keys are not decoded)

Usage: python -I whm_read.py <file.whm>     (prints a summary)
"""
import struct
import sys
sys.dont_write_bytecode = True  # keep tools/ free of __pycache__

import numpy as np

try:
    from whm_chunks import read_chunky, walk
except ImportError:  # when imported by path
    import importlib.util, os
    _spec = importlib.util.spec_from_file_location('whm_chunks', os.path.join(os.path.dirname(os.path.abspath(__file__)), 'whm_chunks.py'))
    _m = importlib.util.module_from_spec(_spec); _spec.loader.exec_module(_m)
    read_chunky, walk = _m.read_chunky, _m.walk


class Reader:
    def __init__(self, b, o, end):
        self.b, self.o, self.end = b, o, end

    def i32(self):
        (v,) = struct.unpack_from('<i', self.b, self.o); self.o += 4; return v

    def u16(self):
        (v,) = struct.unpack_from('<H', self.b, self.o); self.o += 2; return v

    def u8(self):
        v = self.b[self.o]; self.o += 1; return v

    def f32(self, n):
        v = np.frombuffer(self.b, '<f4', n, self.o).astype(np.float64); self.o += 4 * n; return v

    def str(self):
        n = self.i32()
        if n < 0 or n > 4096:
            raise ValueError('bad string length %d at %d' % (n, self.o - 4))
        s = self.b[self.o:self.o + n].split(b'\0')[0].decode('latin-1'); self.o += n
        return s

    def left(self):
        return self.end - self.o


def quat_to_mat(q):
    x, y, z, w = q
    n = x * x + y * y + z * z + w * w
    if n < 1e-12:
        return np.eye(3)
    s = 2.0 / n
    return np.array([
        [1 - s * (y * y + z * z), s * (x * y - z * w), s * (x * z + y * w)],
        [s * (x * y + z * w), 1 - s * (x * x + z * z), s * (y * z - x * w)],
        [s * (x * z - y * w), s * (y * z + x * w), 1 - s * (x * x + y * y)]])


class Bone:
    def __init__(self, idx, name, parent, pos, quat):
        self.idx, self.name, self.parent = idx, name, parent
        self.pos = np.array(pos, float); self.quat = np.array(quat, float)
        self.world = None  # 4x4, column-vector convention: p_world = world @ [p_local, 1]


class Slice:
    pass


class WhmModel:
    def __init__(self, path):
        self.path = path
        self.b, self.tree = read_chunky(path)
        self.textures = {}        # shader name -> texture path
        self.texture_order = []
        self.bones = []
        self.slices = []
        self.slice_table = []     # (name, a, bone)
        self.markers = []         # dict(name, parent, mat3, pos)
        self.anims = []
        self.anim_data = {}       # name -> dict(frames, duration, bones{lname: (poskeys, rotkeys)}, vis{slice: [(t, v)]})
        self.problems = []
        self._parse()

    # ---------------------------------------------------------------- parse
    def _parse(self):
        for n in walk(self.tree):
            key = n['type'] + n['id']
            if key == 'DATASSHR':
                r = Reader(self.b, n['off'], n['end'])
                tex = r.str()
                self.textures[n['name']] = tex
                self.texture_order.append(n['name'])
            elif key == 'DATASKEL':
                self._parse_skel(n)
            elif key == 'FOLDMSLC':
                for k in n['kids']:
                    if k['type'] + k['id'] == 'DATADATA':
                        try:
                            s = self._parse_slice(k, n['name'])
                            self.slices.append(s)
                        except Exception as e:  # keep going, report later
                            self.problems.append('slice %s: %s' % (n['name'], e))
            elif key == 'FOLDMSGR':
                for k in n['kids']:
                    if k['type'] + k['id'] == 'DATADATA':
                        self._parse_msgr_table(k)
            elif key == 'DATAMARK':
                self._parse_markers(n)
            elif key == 'FOLDANIM':
                self.anims.append(n['name'])
                for k in n['kids']:
                    if k['type'] + k['id'] == 'DATADATA':
                        try:
                            self.anim_data[n['name']] = self._parse_anim(k)
                        except Exception as e:
                            self.problems.append('anim %s: %s' % (n['name'], e))
        self._compute_world()

    def _parse_skel(self, n):
        r = Reader(self.b, n['off'], n['end'])
        nb = r.i32()
        for i in range(nb):
            name = r.str(); parent = r.i32()
            pos = r.f32(3); quat = r.f32(4)
            self.bones.append(Bone(i, name, parent, pos, quat))

    def _parse_msgr_table(self, n):
        r = Reader(self.b, n['off'], n['end'])
        try:
            cnt = r.i32()
            for _ in range(cnt):
                name = r.str(); a = r.i32(); bone = r.i32()
                self.slice_table.append((name, a, bone))
        except Exception as e:
            self.problems.append('msgr table: %s' % e)

    def _parse_markers(self, n):
        r = Reader(self.b, n['off'], n['end'])
        try:
            cnt = r.i32()
            for _ in range(cnt):
                name = r.str(); parent = r.str()
                m = r.f32(12)
                self.markers.append(dict(name=name, parent=parent, rot=m[:9].reshape(3, 3), pos=m[9:12]))
        except Exception as e:
            self.problems.append('markers: %s' % e)

    def _parse_anim(self, n):
        """ANIM DATADATA v2: int32 frames, float duration, int32 nbones,
        per bone: str name, int32 npos, npos*(t,x,y,z), int32 nrot, nrot*(t,x,y,z,w), byte flag;
        int32 nmesh, per mesh: str name, int32 mode, int32, int32, int32 nkeys, nkeys*(t, visibility).
        Key times are normalised 0..1."""
        r = Reader(self.b, n['off'], n['end'])
        frames = r.i32(); (dur,) = struct.unpack_from('<f', self.b, r.o); r.o += 4
        nb = r.i32()
        bones = {}
        for _ in range(nb):
            name = r.str()
            npk = r.i32(); pk = r.f32(npk * 4).reshape(npk, 4)
            nrk = r.i32(); rk = r.f32(nrk * 5).reshape(nrk, 5)
            r.u8()
            bones[name.lower()] = (pk, rk)
        vis = {}
        nm = r.i32()
        for _ in range(nm):
            name = r.str()
            r.i32(); r.i32(); r.i32()
            nk = r.i32(); ks = r.f32(nk * 2).reshape(nk, 2)
            vis[name.lower()] = ks
        return dict(frames=frames, duration=dur, bones=bones, vis=vis)

    def find_anim(self, name):
        for a in self.anims:
            if a.lower() == name.lower():
                return a
        return None

    def visible_slices(self, anim_name, t=0.0):
        """Slice-name -> bool from an animation's visibility tracks (slices without a track: None)."""
        a = self.anim_data[anim_name]
        out = {}
        for s in self.slices:
            ks = a['vis'].get(s.name.lower())
            if ks is None or len(ks) == 0:
                out[s.name] = None
            else:
                v = ks[0, 1]
                for kt, kv in ks:
                    if kt <= t + 1e-6:
                        v = kv
                out[s.name] = bool(v > 0.5)
        return out

    def posed_world(self, anim_name=None, t=0.0):
        """World matrices for every bone with the given animation applied at normalised time t
        (keys are sampled with step/linear+slerp interpolation). anim_name None = skeleton pose."""
        a = self.anim_data.get(anim_name) if anim_name else None
        W = [None] * len(self.bones)

        def sample_pos(keys):
            if len(keys) == 1 or t <= keys[0, 0]:
                return keys[0, 1:4]
            for i in range(1, len(keys)):
                if t <= keys[i, 0]:
                    t0, t1 = keys[i - 1, 0], keys[i, 0]
                    f = 0.0 if t1 <= t0 else (t - t0) / (t1 - t0)
                    return keys[i - 1, 1:4] * (1 - f) + keys[i, 1:4] * f
            return keys[-1, 1:4]

        def sample_rot(keys):
            if len(keys) == 1 or t <= keys[0, 0]:
                return keys[0, 1:5]
            for i in range(1, len(keys)):
                if t <= keys[i, 0]:
                    t0, t1 = keys[i - 1, 0], keys[i, 0]
                    f = 0.0 if t1 <= t0 else (t - t0) / (t1 - t0)
                    q0, q1 = keys[i - 1, 1:5], keys[i, 1:5].copy()
                    if np.dot(q0, q1) < 0:
                        q1 = -q1
                    q = q0 * (1 - f) + q1 * f
                    return q / np.linalg.norm(q)
            return keys[-1, 1:5]

        order = sorted(range(len(self.bones)), key=lambda i: self._depth(i))
        for i in order:
            bn = self.bones[i]
            pos, q = bn.pos, bn.quat
            if a is not None and bn.name.lower() in a['bones']:
                pk, rk = a['bones'][bn.name.lower()]
                if len(pk):
                    pos = sample_pos(pk)
                if len(rk):
                    q = sample_rot(rk)
            L = np.eye(4); L[:3, :3] = quat_to_mat(q); L[:3, 3] = pos
            W[i] = (W[bn.parent] @ L) if 0 <= bn.parent < len(self.bones) else L
        return W

    def _depth(self, i):
        d = 0
        while 0 <= self.bones[i].parent < len(self.bones) and d < 1000:
            i = self.bones[i].parent; d += 1
        return d

    def slice_bone(self, s):
        """Dominant skeleton bone of a slice: the table bone for rigid slices, else the bone with the
        largest total skin weight (None if unbound)."""
        tbl = {t[0]: t for t in self.slice_table}
        if s.vtype == 39 and s.bidx is not None:
            ws = np.c_[s.weights, 1.0 - s.weights.sum(1)]
            tot = {}
            for k in range(4):
                for u in np.unique(s.bidx[:, k]):
                    if u == 255:
                        continue
                    tot[int(u)] = tot.get(int(u), 0.0) + float(ws[s.bidx[:, k] == u, k].sum())
            if tot:
                return max(tot.items(), key=lambda kv: kv[1])[0]
        t = tbl.get(s.name)
        if t and 0 <= t[2] < len(self.bones):
            return t[2]
        return None

    def skin_slice(self, s, W):
        """Vertex positions/normals of slice s under bone world matrices W (bind = skeleton pose)."""
        bind_inv = getattr(self, '_bind_inv', None)
        if bind_inv is None:
            bind_inv = self._bind_inv = [np.linalg.inv(bn.world) for bn in self.bones]
        P = np.c_[s.pos, np.ones(len(s.pos))]
        if s.vtype == 39 and s.bidx is not None:
            pos = np.zeros_like(s.pos); nrm = np.zeros_like(s.nrm)
            ws = np.c_[s.weights, 1.0 - s.weights.sum(1)]
            for k in range(4):
                bi = s.bidx[:, k]
                for u in np.unique(bi):
                    if u == 255 or u >= len(self.bones):
                        continue
                    M = W[u] @ bind_inv[u]
                    sel = bi == u
                    wk = ws[sel, k:k + 1]
                    pos[sel] += wk * (P[sel] @ M.T)[:, :3]
                    nrm[sel] += wk * (s.nrm[sel] @ M[:3, :3].T)
        else:
            tbl = {t[0]: t for t in self.slice_table}
            t = tbl.get(s.name)
            if t and 0 <= t[2] < len(self.bones):
                M = W[t[2]] @ bind_inv[t[2]]
                pos = (P @ M.T)[:, :3]; nrm = s.nrm @ M[:3, :3].T
            else:
                pos = s.pos.copy(); nrm = s.nrm.copy()
        ln = np.linalg.norm(nrm, axis=1, keepdims=True)
        nrm = np.where(ln > 1e-12, nrm / np.maximum(ln, 1e-12), s.nrm)
        return pos, nrm

    def _parse_slice(self, n, name):
        r = Reader(self.b, n['off'], n['end'])
        s = Slice()
        s.name = name
        s.rsv0 = r.i32(); s.flag = r.u8(); s.num_polys = r.i32(); s.rsv1 = r.i32()
        nsb = r.i32()
        s.skin_bones = []
        for _ in range(nsb):
            bn = r.str(); bi = r.i32()
            s.skin_bones.append((bn, bi))
        nv = r.i32(); s.vtype = r.i32()
        s.pos = r.f32(nv * 3).reshape(nv, 3)
        s.weights = None; s.bidx = None
        if s.vtype == 39:
            raw = np.frombuffer(self.b, np.uint8, nv * 16, r.o).reshape(nv, 16)
            s.weights = raw[:, :12].copy().view('<f4').reshape(nv, 3).astype(np.float64)
            s.bidx = raw[:, 12:16].copy()
            r.o += nv * 16
        elif s.vtype != 37:
            raise ValueError('unknown vertex type %d' % s.vtype)
        s.nrm = r.f32(nv * 3).reshape(nv, 3)
        s.uv = r.f32(nv * 2).reshape(nv, 2)
        s.rsv2 = r.i32()      # vertex count of a second, coarser mesh in the same slice (UA's Marauder Vigilant, 12-15); 0 in most files
        if s.rsv2 > 0:
            vt2 = r.i32(); r.f32(s.rsv2 * (12 if vt2 == 39 else 8))      # its vertex type, positions, normals, uvs: skipped, the fine mesh is what we want
        nm = r.i32()
        s.groups = []  # (texture/shader name, idx array (M,3))
        for _ in range(nm):
            tex = r.str(); ni = r.i32()
            if ni % 3:
                raise ValueError('group %r has %d indices (not a multiple of 3)' % (tex, ni))
            idx = np.frombuffer(self.b, '<u2', ni, r.o).astype(np.int64); r.o += 2 * ni
            # 8-byte group trailer: u16 first vertex, u16 vertex count, int32 (0)
            mn = r.u16(); mx = r.u16(); extra = r.i32()
            if s.rsv2 > 0 and extra > 0:
                r.o += 2 * extra; r.u16(); r.u16()      # the coarse mesh's triangles of this material
            s.groups.append(dict(texture=tex, idx=idx.reshape(-1, 3), range=(mn, mx), extra=extra))
        s.tail_bytes = r.left()
        return s

    def _compute_world(self):
        for bn in self.bones:
            m = np.eye(4)
            m[:3, :3] = quat_to_mat(bn.quat)
            m[:3, 3] = bn.pos
            bn.local = m
        done = [False] * len(self.bones)

        def get(i):
            if done[i]:
                return self.bones[i].world
            bn = self.bones[i]
            if 0 <= bn.parent < len(self.bones) and bn.parent != i:
                bn.world = get(bn.parent) @ bn.local
            else:
                bn.world = bn.local.copy()
            done[i] = True
            return bn.world
        for i in range(len(self.bones)):
            get(i)

    # --------------------------------------------------------------- helpers
    def bone_by_name(self, name):
        for bn in self.bones:
            if bn.name.lower() == name.lower():
                return bn
        return None

    def summary(self):
        out = ['file %s' % self.path,
               'textures %d, bones %d, slices %d, markers %d, anims %d' % (
                   len(self.textures), len(self.bones), len(self.slices), len(self.markers), len(self.anims))]
        for k in self.texture_order:
            out.append('  SSHR %s -> %s' % (k, self.textures[k]))
        tbl = {t[0]: t for t in self.slice_table}
        for s in self.slices:
            lo, hi = s.pos.min(0), s.pos.max(0)
            t = tbl.get(s.name)
            out.append('  MSLC %-28s v=%5d vt=%d polys=%5d skin=%s tbl=%s tail=%d  bb=%s..%s groups=%s' % (
                s.name, len(s.pos), s.vtype, s.num_polys,
                [(a, b) for a, b in s.skin_bones][:6] + (['...'] if len(s.skin_bones) > 6 else []),
                t[1:] if t else None, s.tail_bytes,
                np.round(lo, 2).tolist(), np.round(hi, 2).tolist(),
                [(g['texture'].rsplit('/', 1)[-1], len(g['idx'])) for g in s.groups]))
        for p in self.problems:
            out.append('  PROBLEM ' + p)
        return '\n'.join(out)


if __name__ == '__main__':
    m = WhmModel(sys.argv[1])
    print(m.summary())
    if '--bones' in sys.argv:
        for bn in m.bones:
            wp = bn.world[:3, 3]
            print('  BONE %3d %-32s parent=%3d local=%s q=%s world=%s' % (
                bn.idx, bn.name, bn.parent, np.round(bn.pos, 3).tolist(), np.round(bn.quat, 3).tolist(), np.round(wp, 3).tolist()))
    if '--markers' in sys.argv:
        for mk in m.markers:
            print('  MARK %-32s parent=%-24s pos=%s' % (mk['name'], mk['parent'], np.round(mk['pos'], 3).tolist()))
    if '--anims' in sys.argv:
        print('  ANIMS', m.anims)
