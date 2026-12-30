"""mkm_info.py - read a DoW4 ModKit .mkmesh (MKM1) and print materials, submeshes and bounds; optional pivot estimate.
Layout (from ModKit's MkMesh.Load): "MKM1", int32 nMat, per mat: Str name, Str albedo, Str mask, byte flags;
int32 nSub, per sub: int32 mat, int32 nVert, int32 nIdx, nVert*float3 pos, nVert*float3 normal, nVert*float2 uv, nIdx*uint32.
Str = uint16 length + UTF-8.   Usage: python -I mkm_info.py <file.mkmesh> [--base-pivot]"""
import struct, sys


def read_mkm(path):
    b = open(path, "rb").read()
    o = 0
    def take(n):
        nonlocal o
        r = b[o:o + n]; o += n; return r
    def i32():
        return struct.unpack("<i", take(4))[0]
    def s():
        n = struct.unpack("<H", take(2))[0]; return take(n).decode("utf-8")
    assert take(4) == b"MKM1", "not MKM1"
    mats = []
    for _ in range(i32()):
        mats.append({"name": s(), "albedo": s(), "mask": s(), "flags": take(1)[0]})
    subs = []
    for _ in range(i32()):
        m, nv, ni = i32(), i32(), i32()
        pos = struct.unpack("<%df" % (nv * 3), take(nv * 12))
        nrm = struct.unpack("<%df" % (nv * 3), take(nv * 12))
        uv = struct.unpack("<%df" % (nv * 2), take(nv * 8))
        idx = struct.unpack("<%dI" % ni, take(ni * 4))
        subs.append({"mat": m, "pos": [pos[i:i + 3] for i in range(0, len(pos), 3)], "nrm": [nrm[i:i + 3] for i in range(0, len(nrm), 3)],
                     "uv": [uv[i:i + 2] for i in range(0, len(uv), 2)], "idx": list(idx)})
    assert o == len(b), f"trailing bytes {len(b) - o}"
    return mats, subs


def write_mkm(path, mats, subs):
    out = bytearray(b"MKM1")
    def s(t):
        e = t.encode("utf-8"); out.extend(struct.pack("<H", len(e))); out.extend(e)
    out.extend(struct.pack("<i", len(mats)))
    for m in mats:
        s(m["name"]); s(m["albedo"]); s(m["mask"]); out.append(m["flags"] & 0xFF)
    out.extend(struct.pack("<i", len(subs)))
    for sb in subs:
        nv, ni = len(sb["pos"]), len(sb["idx"])
        out.extend(struct.pack("<iii", sb["mat"], nv, ni))
        for p in sb["pos"]: out.extend(struct.pack("<3f", *p))
        for n in sb["nrm"]: out.extend(struct.pack("<3f", *n))
        for u in sb["uv"]: out.extend(struct.pack("<2f", *u))
        out.extend(struct.pack("<%dI" % ni, *sb["idx"]))
    open(path, "wb").write(bytes(out))


def bounds(pts):
    xs, ys, zs = zip(*pts)
    return (min(xs), min(ys), min(zs)), (max(xs), max(ys), max(zs))


if __name__ == "__main__":
    mats, subs = read_mkm(sys.argv[1])
    print("materials:")
    for i, m in enumerate(mats):
        print(f"  [{i}] {m['name']!r} albedo={m['albedo']!r} mask={m['mask']!r} flags={m['flags']}")
    allp = []
    for i, sb in enumerate(subs):
        used = sorted(set(sb["idx"]))
        pts = [sb["pos"][k] for k in used] if used else sb["pos"]
        lo, hi = bounds(pts)
        allp += pts
        print(f"  sub {i}: mat {sb['mat']} ({mats[sb['mat']]['name']}), {len(sb['pos'])} verts ({len(used)} used), {len(sb['idx'])//3} tris, "
              f"x {lo[0]:.3f}..{hi[0]:.3f} y {lo[1]:.3f}..{hi[1]:.3f} z {lo[2]:.3f}..{hi[2]:.3f}")
    lo, hi = bounds(allp)
    print(f"ALL: x {lo[0]:.3f}..{hi[0]:.3f} y {lo[1]:.3f}..{hi[1]:.3f} z {lo[2]:.3f}..{hi[2]:.3f}")
    if "--base-pivot" in sys.argv:
        # the vertices in the lowest 10% of the part's height: their x/z centre, at that height = where the part sits on its mount
        h = hi[1] - lo[1]
        base = [p for p in allp if p[1] <= lo[1] + 0.10 * h]
        cx = sum(p[0] for p in base) / len(base); cz = sum(p[2] for p in base) / len(base)
        print(f"BASE PIVOT estimate: [{cx:.5f}, {lo[1]:.5f}, {cz:.5f}] from {len(base)} low vertices; bbox centre x/z [{(lo[0]+hi[0])/2:.5f}, {(lo[2]+hi[2])/2:.5f}]")
