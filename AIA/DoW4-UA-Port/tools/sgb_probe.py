"""Exploration helper for DoW1 .sgb maps (read-only; prints only).

python -I sgb_probe.py <file.sgb> <section>
sections: head | ebpt | ents | heights | grids | markers | decals | groups
"""
import os
import struct
import sys
from collections import Counter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sgb_chunky import read_chunky  # noqa: E402

import numpy as np  # noqa: E402


def rstr(b, o):
    n = struct.unpack_from("<I", b, o)[0]
    return b[o + 4:o + 4 + n].decode("latin-1"), o + 4 + n


def rwstr(b, o):
    n = struct.unpack_from("<I", b, o)[0]
    return b[o + 4:o + 4 + 2 * n].decode("utf-16-le"), o + 4 + 2 * n


def main():
    path, section = sys.argv[1], sys.argv[2]
    root = read_chunky(path)
    if section == "head":
        w = root.find("DATAWMHD").data
        print("WMHD len", len(w), w.hex(" "))
        v = root.find("DATAVDAT").data
        print("VDAT", len(v), struct.unpack_from("<IIfIfIIIIIII", v, 0), v[48:].hex(" "))
        e = root.find("DATAEFFC").data
        print("EFFC", e.hex(" "))
        d = root.find("DATADSHD").data
        print("DSHD", d)
        dt = root.find("DATADETT").data
        print("DETT", struct.unpack_from("<I", dt, 0), Counter(struct.unpack_from("<%dI" % ((len(dt) - 4) // 4), dt, 4)).most_common(10))
        hz = root.find("DATAHRZN").data
        print("HRZN", hz)
    elif section == "ebpt":
        b = root.find("DATAEBPT").data
        n = struct.unpack_from("<I", b, 0)[0]
        o = 4
        for i in range(n):
            s, o = rstr(b, o)
            print(i, s)
        print("left", len(b) - o)
    elif section == "ents":
        b = root.find("DATAEBPT").data
        n = struct.unpack_from("<I", b, 0)[0]
        o = 4
        names = []
        for i in range(n):
            s, o = rstr(b, o)
            names.append(s)
        ents = root.find_all("FOLDENTY")
        cnt = Counter()
        for f in ents:
            ei = f.find("DATAENTI").data
            eid, bpi = struct.unpack_from("<II", ei, 0)
            m = struct.unpack_from("<9f", ei, 8)
            p = struct.unpack_from("<3f", ei, 44)
            ebed = f.find("DATAEBED").data
            sebd = f.find("DATASEBD").data
            cnt[names[bpi]] += 1
            if len(sys.argv) > 3:
                print(eid, bpi, names[bpi].split("\\")[-1], ["%.3f" % x for x in m], ["%.2f" % x for x in p], ebed.hex(), sebd.hex(), len(ei))
        for k, v in cnt.most_common():
            print(v, k)
        print("total", len(ents))
    elif section == "heights":
        h = root.find("DATAHMAP").data
        w, hh = struct.unpack_from("<II", h, 0)
        a = np.frombuffer(h, dtype=np.uint8, count=w * hh, offset=8).reshape(hh, w)
        print("HMAP", w, hh, "min", a.min(), "max", a.max(), "mean", a.mean(), "extra", len(h) - 8 - w * hh)
        print(Counter(a.flatten().tolist()).most_common(12))
        # sample entities: compare y with height samples
        b = root.find("DATAEBPT").data
        n = struct.unpack_from("<I", b, 0)[0]
        o = 4
        names = []
        for i in range(n):
            s, o = rstr(b, o)
            names.append(s)
        v = root.find("DATAVDAT").data
        vw, vh, cell = struct.unpack_from("<IIf", v, 0)
        size_x = (vw - 1) * cell
        size_z = (vh - 1) * cell
        sx = size_x / (w - 1)
        print("map metres", size_x, size_z, "hmap spacing", sx)
        rows = []
        for f in root.find_all("FOLDENTY")[:4000]:
            ei = f.find("DATAENTI").data
            eid, bpi = struct.unpack_from("<II", ei, 0)
            x, y, z = struct.unpack_from("<3f", ei, 44)
            c = (x + size_x / 2) / sx
            r1 = (z + size_z / 2) / sx
            ci = int(round(c))
            ri = int(round(r1))
            if 0 <= ci < w and 0 <= ri < hh:
                rows.append((y, int(a[ri, ci]), int(a[hh - 1 - ri, ci]), names[bpi].split("\\")[-1]))
        ys = np.array([r[0] for r in rows])
        h1 = np.array([r[1] for r in rows], dtype=float)
        h2 = np.array([r[2] for r in rows], dtype=float)
        for lab, hv in (("row=z", h1), ("row=flipz", h2)):
            A = np.vstack([hv, np.ones_like(hv)]).T
            sol, res, *_ = np.linalg.lstsq(A, ys, rcond=None)
            pred = A @ sol
            print(lab, "fit y = %.4f*h + %.3f" % tuple(sol), "rms", float(np.sqrt(np.mean((pred - ys) ** 2))), "corr", float(np.corrcoef(hv, ys)[0, 1]) if hv.std() > 0 else None)
        for r in rows[:25]:
            print(r)
    elif section == "orient":
        h = root.find("DATAHMAP").data
        w, hh = struct.unpack_from("<II", h, 0)
        a = np.frombuffer(h, dtype=np.uint8, count=w * hh, offset=8).reshape(hh, w).astype(float)
        v = root.find("DATAVDAT").data
        vw, vh, cell, _u, hscale = struct.unpack_from("<IIfIf", v, 0)
        sp = float(sys.argv[3]) if len(sys.argv) > 3 else cell
        size = (w - 1) * sp
        print("assumed spacing", sp, "extent", size)
        pts = []
        for f in root.find_all("FOLDENTY"):
            ei = f.find("DATAENTI").data
            x, y, z = struct.unpack_from("<3f", ei, 44)
            pts.append((x, y, z))
        pts = np.array(pts)
        for tr in range(2):
            for fx in range(2):
                for fz in range(2):
                    g = a.T if tr else a
                    if fz:
                        g = g[::-1, :]
                    if fx:
                        g = g[:, ::-1]
                    c = np.clip(np.round((pts[:, 0] + size / 2) / sp).astype(int), 0, w - 1)
                    r = np.clip(np.round((pts[:, 2] + size / 2) / sp).astype(int), 0, hh - 1)
                    hv = g[r, c] * hscale
                    err = np.abs(hv - pts[:, 1])
                    print("transpose=%d flipx=%d flipz=%d  median|err|=%.2f  within1m=%d/%d" % (tr, fx, fz, np.median(err), int((err < 1.0).sum()), len(err)))
    elif section == "debugimg":
        from PIL import Image
        outdir = sys.argv[3]
        os.makedirs(outdir, exist_ok=True)
        stem = os.path.splitext(os.path.basename(path))[0]
        h = root.find("DATAHMAP").data
        w, hh = struct.unpack_from("<II", h, 0)
        a = np.frombuffer(h, dtype=np.uint8, count=w * hh, offset=8).reshape(hh, w)
        Image.fromarray(a).save(os.path.join(outdir, stem + "_hmap_raw.png"))
        b = root.find("DATAIMPA").data
        iw, ih = struct.unpack_from("<II", b, 0)
        g = np.frombuffer(b, np.uint8, iw * ih, 12).reshape(ih, iw)
        pal = np.zeros((256, 3), np.uint8)
        pal[0] = (0, 0, 0); pal[1] = (60, 160, 60); pal[2] = (200, 200, 60); pal[3] = (220, 120, 40); pal[7] = (200, 30, 30)
        pal[4] = (40, 40, 200); pal[5] = (160, 40, 200); pal[6] = (40, 200, 200)
        Image.fromarray(pal[g]).save(os.path.join(outdir, stem + "_impa.png"))
        b = root.find("DATAIMAP").data
        iw, ih = struct.unpack_from("<II", b, 0)
        g = np.frombuffer(b, np.uint8, iw * ih, 8).reshape(ih, iw)
        Image.fromarray(pal[g]).save(os.path.join(outdir, stem + "_imap.png"))
        b = root.find("DATAPRMP").data
        iw, ih = struct.unpack_from("<II", b, 0)
        g = np.frombuffer(b, np.uint8, iw * ih, 20).reshape(ih, iw)
        Image.fromarray(pal[g]).save(os.path.join(outdir, stem + "_prmp.png"))
        b = root.find("DATATTYP").data
        ver, tw, th = struct.unpack_from("<III", b, 0)
        for L in range(2):
            g = np.frombuffer(b, np.uint8, tw * th, 12 + L * tw * th).reshape(th, tw)
            Image.fromarray(pal[g]).save(os.path.join(outdir, stem + "_ttyp%d.png" % L))
        b = root.find("DATAWCLR").data
        n = len(b) // 4
        side = int(round(n ** 0.5))
        if side * side == n:
            g = np.frombuffer(b, np.uint8, n * 4, 0).reshape(side, side, 4)
            Image.fromarray(g[:, :, :3].copy()).save(os.path.join(outdir, stem + "_wclr_rgb.png"))
            Image.fromarray(g[:, :, 3].copy()).save(os.path.join(outdir, stem + "_wclr_a.png"))
        else:
            print("WCLR not square", n, len(b) % 4)
        print("ok", outdir)
    elif section == "grids":
        for tag in ("DATAIMAP", "DATAIMPA", "DATAPRMP", "DATATTYP", "DATAPASM", "DATAWCLR"):
            c = root.find(tag)
            b = c.data
            print(tag, "len", len(b), "head", b[:24].hex(" "))
            if tag == "DATAIMAP":
                w, hh = struct.unpack_from("<II", b, 0)
                a = np.frombuffer(b, np.uint8, w * hh, 8)
                print("  ", w, hh, Counter(a.tolist()).most_common(10), "extra", len(b) - 8 - w * hh)
            elif tag in ("DATAIMPA",):
                w, hh, cs = struct.unpack_from("<IIf", b, 0)
                a = np.frombuffer(b, np.uint8, w * hh, 12)
                print("  ", w, hh, cs, Counter(a.tolist()).most_common(12), "extra", len(b) - 12 - w * hh)
            elif tag == "DATAPRMP":
                w, hh, cs, u1, u2 = struct.unpack_from("<IIfII", b, 0)
                a = np.frombuffer(b, np.uint8, w * hh, 20)
                print("  ", w, hh, cs, u1, u2, Counter(a.tolist()).most_common(12), "extra", len(b) - 20 - w * hh)
            elif tag == "DATATTYP":
                ver, w, hh = struct.unpack_from("<III", b, 0)
                rest = len(b) - 12
                print("  ", ver, w, hh, "rest", rest, "w*h", w * hh, rest / (w * hh))
                a = np.frombuffer(b, np.uint8, w * hh, 12)
                print("  layer0", Counter(a.tolist()).most_common(12))
                a2 = np.frombuffer(b, np.uint8, w * hh, 12 + w * hh)
                print("  layer1", Counter(a2.tolist()).most_common(12), "tail", b[12 + 2 * w * hh:].hex(" "))
            elif tag == "DATAPASM":
                w, hh, cs = struct.unpack_from("<IIf", b, 0)
                a = np.frombuffer(b, np.uint16, w * hh, 12)
                print("  ", w, hh, cs, "sectors", len(set(a.tolist())), "max", a.max(), "extra", len(b) - 12 - 2 * w * hh, b[12 + 2 * w * hh:12 + 2 * w * hh + 64].hex(" "))
            elif tag == "DATAWCLR":
                print("  ", len(b), Counter([b[i:i + 4] for i in range(0, min(len(b), 400000), 4)]).most_common(6))
    elif section == "markers":
        for f in root.find_all("DATASMKD"):
            b = f.data
            mid = struct.unpack_from("<I", b, 0)[0]
            name, o = rstr(b, 4)
            typ, o = rstr(b, o)
            rest = b[o:]
            vals = struct.unpack_from("<%df" % (len(rest) // 4), rest, 0)
            print(mid, name, typ, ["%.2f" % x for x in vals], rest[len(rest) // 4 * 4:].hex())
    elif section == "decals":
        s = root.find("DATASMAP").data
        n = struct.unpack_from("<I", s, 0)[0]
        o = 4
        for i in range(n):
            t, o = rstr(s, o)
            k = struct.unpack_from("<I", s, o)[0]
            o += 4
            print("decal tex", i, t, k)
        print("left", len(s) - o)
        e = root.find("DATAENTY").data
        n = struct.unpack_from("<I", e, 0)[0]
        print("decal entities", n, "bytes", len(e), (len(e) - 4) / max(n, 1))
        for i in range(min(n, 5)):
            print(e[4 + i * 24:4 + (i + 1) * 24].hex(" "))
    elif section == "groups":
        for f in root.find_all("FOLDESGP"):
            gi = f.find("DATAEGPI").data
            gid = struct.unpack_from("<I", gi, 0)[0]
            nm, o = rstr(gi, 4)
            eg = f.find("DATAEGRP").data
            n = struct.unpack_from("<I", eg, 0)[0]
            ids = struct.unpack_from("<%dI" % n, eg, 4)
            print("egroup", gid, nm, ids)
        for f in root.find_all("FOLDPLYR"):
            inf = f.find("DATAINFO").data
            eg = f.find("DATAEGRP").data
            n = struct.unpack_from("<I", eg, 0)[0]
            ids = struct.unpack_from("<%dI" % n, eg, 4)
            print("player", struct.unpack_from("<II", inf, 0), ids)
        z = root.find("DATAZNMI")
        print("ZNMI", z.data.hex(" ") if z else None)
        zn = root.find("FOLDZNES")
        print("ZNES children", [(c.tag, c.size) for c in zn.children][:20] if zn else None)
        mi = root.find("DATAEINF")
        print("EINF", len(mi.data) if mi else None)


if __name__ == "__main__":
    main()
