"""Readers for Proxy Studios' Gladius - Relics of War binary .msh / .anm files.

Read-only. Layout notes: notes/gladius_formats_2026-12-09.md
Cross-checked against the game's own exporter scripts
(Resources/Blender/ProxyStudios/*.py) and amorgun/blender_gladius (importer.py).
"""
import struct
import numpy as np


class Reader:
    def __init__(self, data):
        self.d = data
        self.o = 0

    def u8(self):
        v = self.d[self.o]
        self.o += 1
        return v

    def u32(self):
        v = struct.unpack_from('<I', self.d, self.o)[0]
        self.o += 4
        return v

    def f32(self, n):
        v = np.frombuffer(self.d, '<f4', n, self.o).astype(np.float64)
        self.o += 4 * n
        return v

    def cstr(self):
        e = self.d.index(b'\0', self.o)
        s = self.d[self.o:e].decode('latin-1')
        self.o = e + 1
        return s

    def left(self):
        return len(self.d) - self.o


class Mesh:
    pass


def read_msh(path):
    d = open(path, 'rb').read()
    r = Reader(d)
    magic = r.cstr()
    if magic != 'MSH1.0':
        raise ValueError('bad magic %r' % magic)
    m = Mesh()
    m.path = path
    nb = r.u8()
    m.bone_names = []
    m.bone_mats = []
    for _ in range(nb):
        m.bone_names.append(r.cstr())
        # 16 floats, column-major 4x4 (translation in floats 12..14)
        m.bone_mats.append(r.f32(16).reshape(4, 4).T)
    m.bone_mats = np.array(m.bone_mats).reshape(-1, 4, 4)
    # bounding block A: type + 9 floats (float0, min xyzw, max xyzw)
    m.blockA_type = r.u8()
    m.blockA = r.f32(9)
    # bounding block B: type + 12 floats (+ optional oriented boxes when type == 2)
    m.blockB_type = r.u8()
    m.blockB = r.f32(12)
    m.obbs = []
    if m.blockB_type == 2:
        name = r.cstr()
        pos = r.f32(3)
        one = r.f32(1)
        rot = r.f32(4)
        scl = r.f32(3)
        m.obbs.append(dict(name=name, pos=pos.tolist(), w=float(one[0]), rot_xyzw=rot.tolist(), size=scl.tolist()))
    elif m.blockB_type not in (0, 1):
        raise ValueError('unknown blockB type %d' % m.blockB_type)
    m.blockC_type = r.u8()
    m.blockC = r.f32(6)
    na = r.u8()
    m.layout = []
    for _ in range(na):
        m.layout.append((r.cstr(), r.u8()))
    stride = sum(c for _, c in m.layout)
    nf = r.u32()
    if (stride == 0 and nf) or (stride and nf % stride):
        raise ValueError('float count %d not divisible by stride %d' % (nf, stride))
    nv = nf // stride if stride else 0
    vb = r.f32(nf).reshape(nv, stride)
    m.attrs = {}
    o = 0
    for name, c in m.layout:
        m.attrs[name] = vb[:, o:o + c]
        o += c
    # index buffer: u32 count + u32 indices. Count 0 (all unit meshes) means a
    # plain triangle list, one triangle per 3 consecutive vertices.
    ni = r.u32()
    if ni:
        m.indices = np.frombuffer(d, '<u4', ni, r.o).astype(np.int64)
        r.o += 4 * ni
        m.indexed = True
    else:
        if nv % 3:
            raise ValueError('vertex count %d not divisible by 3' % nv)
        m.indices = np.arange(nv, dtype=np.int64)
        m.indexed = False
    if len(m.indices) and m.indices.max() >= nv:
        raise ValueError('index out of range')
    m.trailing = d[r.o:]
    return m


class Anim:
    pass


def read_anm(path):
    d = open(path, 'rb').read()
    r = Reader(d)
    magic = r.cstr()
    if magic != 'ANM1.0':
        raise ValueError('bad magic %r' % magic)
    a = Anim()
    a.path = path
    nb = r.u8()
    a.frames = r.u32()
    a.fps = r.u32()
    a.bones = {}
    a.order = []
    for _ in range(nb):
        name = r.cstr()
        k = r.f32(10 * a.frames).reshape(a.frames, 10)
        # per frame: dpos xyz (model space, added to bind pos),
        #            drot quat xyzw (model space, left-multiplied onto bind rot),
        #            scale xyz (ratio to bind scale)
        a.bones[name] = k
        a.order.append(name)
    a.trailing = d[r.o:]
    return a
