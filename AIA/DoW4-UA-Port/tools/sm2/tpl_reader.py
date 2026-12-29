"""Space Marine 2 .tpl / .tpl_data reader (read-only).

Layout ported from LibSaber (github.com/Wildenhaus/LibSaber, master branch, src/LibSaber.SpaceMarine2),
read 2026-12-10 as a reference; their code is not run. Checked against our own files.

Gives: objects (id, name, parent, matrixLT, matrixModel), buffers (fvf flags, stride, offset),
meshes (buffer list, flags), submeshes (vertex/face ranges, node id, position/scale box, bone palette,
material dict). Use Model.submesh_geometry(i) for numpy arrays.
"""
import struct
import numpy as np

# FVF bit positions in the file's bitset (from LibSaber FVFFlagsSerializer)
FVF_BITS = {0: "VERT", 1: "VERT_4D", 2: "VERT_2D", 3: "VERT_COMPR", 7: "WEIGHT4", 9: "INDICES", 10: "NORM",
            11: "NORM_COMPR", 12: "TANG0", 13: "TANG1", 14: "TANG2", 15: "TANG3", 16: "TANG4", 17: "TANG_COMPR",
            22: "COLOR0", 23: "COLOR1", 24: "COLOR2", 25: "TEX0", 26: "TEX1", 27: "TEX2", 28: "TEX3", 29: "TEX4",
            30: "TEX0_COMPR", 31: "TEX1_COMPR", 32: "TEX2_COMPR", 33: "TEX3_COMPR", 34: "TEX4_COMPR",
            35: "TEX0_4D", 36: "TEX1_4D", 37: "TEX2_4D", 38: "TEX3_4D", 39: "TEX4_4D",
            40: "TEX0_4D_BYTE", 41: "TEX1_4D_BYTE", 42: "TEX2_4D_BYTE", 43: "TEX3_4D_BYTE", 44: "TEX4_4D_BYTE",
            45: "NORM_IN_VERT4", 46: "COLOR3", 47: "COLOR4", 59: "TEX5", 60: "TEX5_COMPR", 61: "TEX5_4D",
            62: "TEX5_4D_BYTE", 63: "COLOR5", 67: "MASKING_FLAGS", 68: "BS_INFO", 69: "WEIGHT8", 70: "INDICES16"}


class R:
    def __init__(self, b, pos=0):
        self.b, self.p = b, pos

    def u8(self):
        v = self.b[self.p]; self.p += 1; return v

    def _f(self, fmt):
        v = struct.unpack_from("<" + fmt, self.b, self.p); self.p += struct.calcsize(fmt); return v

    def i16(self): return self._f("h")[0]
    def u16(self): return self._f("H")[0]
    def i32(self): return self._f("i")[0]
    def u32(self): return self._f("I")[0]
    def f32(self): return self._f("f")[0]
    def vec3(self): return self._f("3f")
    def mat(self): return np.array(self._f("16f"), dtype=np.float64).reshape(4, 4)

    def s32(self):
        n = self.i32(); s = self.b[self.p:self.p + n].decode("latin-1"); self.p += n; return s

    def s16(self):
        n = self.i16(); s = self.b[self.p:self.p + n].decode("latin-1"); self.p += n; return s

    def bits(self, count):
        nb = (count + 7) // 8
        raw = self.b[self.p:self.p + nb]; self.p += nb
        return [(raw[i // 8] >> (i % 8)) & 1 for i in range(count)]

    def bitset16(self):
        return self.bits(self.i16())


class Model:
    def __init__(self, tpl_path, data_path=None):
        self.b = open(tpl_path, "rb").read()
        self.data = open(data_path, "rb").read() if data_path else None
        self.objects = []
        self._parse()

    # ---------------- objects (OGM1 block) ----------------
    def _parse(self):
        b = self.b
        o = b.find(b"OGM1")
        assert o > 0, "no OGM1"
        r = R(b, o + 4)
        unk = r.u32(); varsCount = unk & 0xFFFF
        r.u16()  # version
        flags = r.u8() if varsCount <= 8 else r.i16()
        self.mng_flags = flags
        if flags & 1:
            self._read_objects(r)
        if flags & 2:  # object props
            n = r.i32()
            if r.u8():
                for _ in range(n):
                    r.i16(); r._f("q"); r.i32(); r.i16()
        if flags & 4:  # object ps
            n = r.i32()
            if r.u8():
                for _ in range(n):
                    oid = r.i32(); self.objects[oid]["ps"] = r.s32()
        if flags & 8:
            self._read_lod_roots(r)
        if flags & 16:
            self._read_vbuf_mapping(r)
        self.named = {}
        if flags & 32:
            n = r.i32()
            names = [r.s32() for _ in range(n)] if r.u8() else []
            self._named_names = names
        if flags & 64:
            n = r.i32()
            ids = [r.u16() for _ in range(n)]
            for k, i in enumerate(ids):
                if k < len(getattr(self, "_named_names", [])):
                    self.named[i] = self._named_names[k]
                    if not self.objects[i].get("name"):
                        self.objects[i]["name"] = self._named_names[k]
        if flags & 128:
            n = r.i32()
            for i in range(n):
                self.objects[i]["matLT"] = r.mat()
        if flags & 256:
            n = r.i32()
            for i in range(n):
                self.objects[i]["matModel"] = r.mat()
        if flags & 512:
            n = r.i32(); pc = r.i32()
            self.splits = [{} for _ in range(n)]
            if pc > 0 and r.u8():
                for s in self.splits: s["start"] = r.i16()
            if pc > 1 and r.u8():
                for s in self.splits: s["num"] = r.i16()
        self.data_section_at = r.p
        self._read_data(r)

    def _read_objects(self, r):
        n = r.i16(); r.u16(); pc = r.u16(); r.u16()
        objs = [dict(id=i) for i in range(n)]
        self.objects = objs

        def prop(fn):
            if r.u8():
                for ob in objs:
                    fn(ob)

        steps = [
            lambda ob: ob.__setitem__("id", r.i16()),
            lambda ob: ob.__setitem__("name", r.s32()),
            lambda ob: (r.u32(), r.u32()),
            lambda ob: ob.__setitem__("parent", r.i16()),
            lambda ob: ob.__setitem__("next", r.i16()),
            lambda ob: ob.__setitem__("prev", r.i16()),
            lambda ob: ob.__setitem__("child", r.i16()),
            lambda ob: ob.__setitem__("anim", r.i16()),
            lambda ob: ob.__setitem__("affixes", r.s32()),
            lambda ob: ob.__setitem__("matLT", r.mat()),
            lambda ob: ob.__setitem__("matModel", r.mat()),
        ]
        for k in range(min(pc, 11)):
            prop(steps[k])
        if pc > 11:  # geom data (unshared)
            if r.u8():
                fl = r.bits(n)
                for i, ob in enumerate(objs):
                    if not fl[i]:
                        continue
                    r.i32(); pf = r.u8(); g = {}
                    if pf & 1: g["split"] = r.u32()
                    if pf & 2: g["nsplit"] = r.u32()
                    if pf & 4: g["bbox"] = (r.vec3(), r.vec3())
                    if pf & 8: r.p += 60
                    ob["geom"] = g
        if pc > 12:
            prop(lambda ob: ob.__setitem__("source", r.s32()))
        if pc > 13:
            prop(lambda ob: setattr(r, "p", r.p + 60))
        if pc > 14:
            prop(lambda ob: ob.__setitem__("roname", r.s16()))
        if pc > 15:
            if r.u8():
                raise NotImplementedError("readOnlyAffixes")
        if pc > 16:
            prop(lambda ob: ob.__setitem__("roobjname", r.s32()))
        if pc > 17:
            prop(lambda ob: ob.__setitem__("affixes2", r.s32()))

    def _read_lod_roots(self, r):
        n = r.u32(); pc = r.u32()
        roots = [dict() for _ in range(n)]
        if pc > 0 and r.u8():
            for x in roots: x["objIds"] = [r.u32() for _ in range(r.i32())]
        if pc > 1 and r.u8():
            for x in roots: x["maxLod"] = [r.u32() for _ in range(r.i32())]
        if pc > 2 and r.u8():
            for x in roots:
                cnt = r.i32(); pcd = r.i32(); d = [dict() for _ in range(cnt)]
                if pcd > 0 and r.u8():
                    for e in d: e["dist"] = r.f32()
                if pcd > 1 and r.u8():
                    for e in d: e["idx"] = r.u8()
                x["dists"] = d
        if pc > 3 and r.u8():
            for x in roots: x["bbox"] = (r.vec3(), r.vec3())
        if pc > 4 and r.u8():
            for x in roots: r.f32()
        if pc > 5 and r.u8():
            for x in roots: r.u8()
        self.lod_roots = roots

    def _read_vbuf_mapping(self, r):
        r.i32(); pf = r.u8(); self.vmap = {}
        if pf & 1:
            n = r.i32(); pc = r.i32(); s = [dict() for _ in range(n)]
            if pc > 0 and r.u8():
                for e in s: e["idx"] = r.i32()
            if pc > 1 and r.u8():
                for e in s: e["off"] = r.i32()
            self.vmap["streams"] = s
            n = r.i32(); pc = r.i32(); s = [dict() for _ in range(n)]
            if pc > 0 and r.u8():
                for e in s: e["size"] = r.i32()
            if pc > 1 and r.u8():
                for e in s: r.i32()
            if pc > 2 and r.u8():
                raise NotImplementedError("old vbuf flags")
            if pc > 3 and r.u8():
                for e in s:
                    if r.u8(): r.u16()
            self.vmap["infos"] = s

    # ---------------- geometry data (sentinel blocks) ----------------
    def _read_data(self, r):
        while True:
            s = r.u16()
            if s == 0:
                end = r.u32(); self.root = r.i16(); self.n_nodes = r.i32(); self.n_buf = r.i32()
                self.n_mesh = r.i32(); self.n_sub = r.i32(); r.u32(); r.u32()
                assert r.p == end, (r.p, end)
            elif s == 5:
                r.p = r.u32()
            elif s == 2:
                self._read_buffers(r)
            elif s == 3:
                self._read_meshes(r)
            elif s == 4:
                self._read_submeshes(r)
            elif s == 0xFFFF:
                end = r.u32(); self.data_end = r.p; return
            else:
                raise ValueError(f"unknown data sentinel {s:#x} at {r.p - 2}")

    def _read_buffers(self, r):
        end = r.i32()
        bufs = [dict() for _ in range(self.n_buf)]
        while r.p < end:
            sid = r.i16(); send = r.i32()
            if sid == 0:
                for x in bufs:
                    bits = r.bitset16()
                    x["fvf"] = {FVF_BITS[i] for i, v in enumerate(bits) if v and i in FVF_BITS}
                    x["fvf_raw"] = [i for i, v in enumerate(bits) if v]
            elif sid == 1:
                for x in bufs: x["stride"] = r.u16()
            elif sid == 2:
                off = 0
                for x in bufs:
                    x["len"] = r.u32(); x["start"] = off; off += x["len"]
            elif sid == 3:
                for x in bufs:
                    x["start"] = r.p; x["inline"] = True; r.p += x["len"]
            r.p = send
        self.buffers = bufs
        # vbuffer mapping offsets (as LibSaber)
        if getattr(self, "vmap", None) and "streams" in self.vmap:
            for i, x in enumerate(bufs):
                no = self.vmap["streams"][i].get("off", 0)
                if no:
                    x["start"] = no

    def _read_meshes(self, r):
        end = r.i32()
        meshes = [dict() for _ in range(self.n_mesh)]
        while r.p < end:
            sid = r.i16(); send = r.i32()
            if sid == 0:
                for m in meshes:
                    bits = r.bitset16(); m["flags"] = {i for i, v in enumerate(bits) if v}
            elif sid == 2:
                for m in meshes:
                    m["bufs"] = [(r.i32(), r.i32()) for _ in range(r.u8())]
            r.p = send
        self.meshes = meshes

    def _read_submeshes(self, r):
        end = r.i32()
        subs = [dict() for _ in range(self.n_sub)]
        while r.p < end:
            sid = r.i16(); send = r.i32()
            if sid == 0:
                size = (send - r.p) // max(1, len(subs))
                for s in subs:
                    s["vo"], s["vc"], s["fo"], s["fc"] = r.u16(), r.u16(), r.u16(), r.u16()
                    s["node"], s["skc"] = r.i16(), r.i16()
                    if size > 12:
                        fl = r.u32()
                        for _ in range(32):
                            if fl & 1: r.f32(); r.f32()
                            fl = ((fl << 1) | (fl >> 31)) & 0xFFFFFFFF
            elif sid == 1:
                for s in subs: s["mesh"] = r.i32()
            elif sid == 3:
                for s in subs:
                    if 9 in self.meshes[s["mesh"]]["flags"]:
                        s["bones"] = [r.i16() for _ in range(r.u8())]
            elif sid == 4:
                for s in subs:
                    if 30 in self.meshes[s["mesh"]]["flags"]:
                        s["uvscale"] = {r.u8(): r.i16() for _ in range(r.u8())}
            elif sid == 5:
                for s in subs:
                    if 3 in self.meshes[s["mesh"]]["flags"]:
                        s["pos"] = r._f("3h"); s["scale"] = r._f("3h")
            elif sid == 8:
                for s in subs:
                    s["mnode"] = r.u16(); s["mat"] = read_dyn(r)
            r.p = send
        self.submeshes = subs

    # ---------------- geometry arrays ----------------
    def buf_kind(self, buf):
        f = buf["fvf"]
        if "VERT" in f: return "vertex"
        if any(t in f for t in ("TEX0", "TANG0", "COLOR0")): return "inter"
        return "face"

    def submesh_geometry(self, si):
        s = self.submeshes[si]
        m = self.meshes[s["mesh"]]
        d = self.data
        out = {}
        for bid, suboff in m["bufs"]:
            buf = self.buffers[bid]; st = buf["stride"]; kind = self.buf_kind(buf); f = buf["fvf"]
            if kind == "face":
                if st != 6: continue
                start = buf["start"] + suboff + s["fo"] * 6
                idx = np.frombuffer(d, dtype="<u2", count=s["fc"] * 3, offset=start).reshape(-1, 3).astype(np.int64)
                out["faces"] = idx - s["vo"]
            elif kind == "vertex":
                start = buf["start"] + suboff + s["vo"] * st
                raw = np.frombuffer(d, dtype=np.uint8, count=s["vc"] * st, offset=start).reshape(-1, st)
                o = 0
                if "VERT_COMPR" in f:
                    p = raw[:, 0:6].copy().view("<i2").astype(np.float64) / 32767.0
                    o = 8
                else:
                    p = raw[:, 0:12].copy().view("<f4").astype(np.float64)
                    o = 16 if "VERT_4D" in f or "NORM_IN_VERT4" in f else 12
                sc = np.array(s.get("scale", (1, 1, 1)), float); ps = np.array(s.get("pos", (0, 0, 0)), float)
                out["pos"] = p * sc + ps
                if "VERT_COMPR" in f and "NORM_IN_VERT4" in f:
                    out["nrm"] = decode_norm16(raw[:, 6:8].copy().view("<i2")[:, 0])
                if "WEIGHT4" in f or "WEIGHT8" in f:
                    nw = 8 if "WEIGHT8" in f else 4
                    out["w"] = raw[:, o:o + nw].astype(np.float64) / 255.0; o += nw
                if "INDICES" in f or "INDICES16" in f:
                    nw = 8 if "WEIGHT8" in f else 4
                    if "INDICES16" in f:
                        out["j"] = raw[:, o:o + 2 * nw].copy().view("<i2").astype(np.int64); o += 2 * nw
                    else:
                        out["j"] = raw[:, o:o + nw].astype(np.int64); o += nw
                if "MASKING_FLAGS" in f:
                    out["mask"] = raw[:, o:o + 4].copy().view("<u4")[:, 0]; o += 4
            else:
                start = buf["start"] + suboff + s["vo"] * st
                raw = np.frombuffer(d, dtype=np.uint8, count=s["vc"] * st, offset=start).reshape(-1, st)
                o = 0
                ntan = sum(1 for t in ("TANG0", "TANG1", "TANG2", "TANG3", "TANG4") if t in f)
                o += ntan * (4 if "TANG_COMPR" in f else 16)
                ncol = sum(1 for t in ("COLOR0", "COLOR1", "COLOR2", "COLOR3", "COLOR4", "COLOR5") if t in f)
                o += ncol * 4
                if "BS_INFO" in f: o += 2
                if "TEX0" in f:
                    if "TEX0_COMPR" in f:
                        uv = raw[:, o:o + 4].copy().view("<i2").astype(np.float64) / 32767.0
                    else:
                        uv = raw[:, o:o + 8].copy().view("<f4").astype(np.float64)
                    k = s.get("uvscale", {}).get(0, 1)
                    uv = uv * k
                    out["uv"] = uv  # (u, v) as stored; glTF wants top-left origin -> keep stored v
        return out


def decode_norm16(w):
    w = w.astype(np.float64)
    w[w == -32768] = 0
    a = np.abs(w)
    x = (-1 + 2 * np.mod(a / 181.0, 1.0)) * (181.0 / 179.0)
    z = (-1 + 2 * np.mod(a / 181.0 / 181.0, 1.0)) * (181.0 / 180.0)
    y = np.sign(w) * np.sqrt(np.clip(1 - x * x - z * z, 0, 1))
    n = np.stack([x, y, z], 1)
    return n / (np.linalg.norm(n, axis=1, keepdims=True) + 1e-12)


# --- dynamic binary scripting (materials): u32 count, then [name s32][type u32][value] ---
def read_dyn(r):
    n = r.u32(); d = {}
    for _ in range(n):
        name = r.s32(); t = r.u32(); d[name] = _dyn_value(r, t)
    return d


def _dyn_value(r, t):
    if t == 1: return r.i32()
    if t == 2: return r.f32()
    if t == 3: return bool(r.u8())
    if t == 4: return r.s32()
    if t == 6: return [_dyn_value(r, r.u32()) for _ in range(r.u32())]
    if t == 7: return read_dyn(r)
    raise ValueError(f"unknown scripting type {t} at {r.p}")
