"""Decode Warhammer 40,000: Space Marine 2 animation clips (.sani + .sani_data, Saber Swarm engine, 'ETNA' v2 layout).
Read-only: reads the donor copies in donors\\sm2\\anim, never the game install. Layout: notes\\sm2_anim\\SANI_FORMAT_NOTES.md.

Usage (python -I):
  sm2_sani_decode.py CLIP.sani [--out OUT.npz] [--json OUT.json] [--info]
  sm2_sani_decode.py --scan DIR [--light]  (decode every .sani under DIR, one line each, no output files;
                                           --light = size checks only, the key data is not read)

Output (NPZ): names[nt], fps, frames, duration, events (json string),
  t[frames, nt, 3]  parent-relative translation in metres (constant tracks repeated on every frame)
  r[frames, nt, 4]  parent-relative rotation quaternion, xyzw
  add_*             additive clips (*_add_*) only: the ADDITIVE DELTA (identity-based: frame-0 rotations = identity, root T = 0;
                    class block 0xF7 + data block 0xF3). t / r of such a clip are the full pose (bind-based) of the same motion.
  curve_names[nc], curves[frames, nc]  scalar float curves (e.g. 'Time'), quantised u16 like the rest
  t_anim[nt], r_anim[nt]  True where the track is keyed per frame (else constant for the clip)
  t_has[nt], r_has[nt]    True where the clip stores the channel at all (v1 clips leave some out -> use the bind pose)
Same local space as the exported GLB skeleton (donors\\sm2\\out\\cc_*.glb): bones point along local +X.

Python API: clip = decode(path) -> dict with the arrays above.
"""
import argparse
import json
import struct
import sys
from pathlib import Path

import numpy as np

TAG_CLASSES = 0xF6   # track-class block in the .sani
TAG_DATA = 0xF2      # .sani_data header
TAG_EVENTS = 0xF5    # event block at the end of the .sani


class SaniError(Exception):
    pass


def mrp_to_quat(p):
    """Modified Rodrigues parameters p = q.xyz / (1 + q.w) -> unit quaternion xyzw."""
    p = np.asarray(p, dtype=np.float64)
    s = (p * p).sum(-1, keepdims=True)
    q = np.concatenate([2.0 * p, 1.0 - s], -1) / (1.0 + s)
    return q


def unpack_t32(words):
    """One u32 per translation key: x = bits 21-31 (11), y = bits 10-20 (11), z = bits 0-9 (10)."""
    w = words.astype(np.uint32)
    return np.stack([(w >> 21) & 0x7FF, (w >> 10) & 0x7FF, w & 0x3FF], -1).astype(np.float64)


def _names(d, nt):
    o = 32
    names = []
    for _ in range(nt):
        (ln,) = struct.unpack_from("<I", d, o)
        names.append(d[o + 4:o + 4 + ln].decode("ascii", "replace"))
        o += 4 + ln
    return names, o


def _events(d):
    """Event block: u16 0xF5, u32 end-of-file offset, u32 count, then per event: u32 len + name + raw record.
    Only the names are interpreted (Footsteps, Start_attack ...); the per-event payload is kept as hex."""
    n = len(d)
    for o in range(len(d) - 6, 0, -1):
        if d[o] == TAG_EVENTS and d[o + 1] == 0 and struct.unpack_from("<I", d, o + 2)[0] == n:
            break
    else:
        return []
    out = []
    try:
        (cnt,) = struct.unpack_from("<I", d, o + 6)
        p = o + 10
        for _ in range(cnt):
            (ln,) = struct.unpack_from("<I", d, p)
            if not 0 < ln < 128:
                break
            name = d[p + 4:p + 4 + ln].decode("ascii", "replace")
            p += 4 + ln
            # find the next name (u32 len + printable) to bound the payload
            q = p
            while q < n - 4:
                (l2,) = struct.unpack_from("<I", d, q)
                if 0 < l2 < 64 and q + 4 + l2 <= n and all(32 < c < 127 for c in d[q + 4:q + 4 + l2]):
                    break
                q += 1
            out.append({"name": name, "payload_hex": d[p:q].hex()})
            p = q
    except struct.error:
        pass
    return out


def _parse_class(d, o, nt, name):
    """Class block: u16 tag, u32 block end, u16 layout, counts, index lists, quantisation, constants, preview copy.
    Tags seen: 0xF6 = main block; 0xF7 = additive-delta block; 0xF2 = inline clip (no .sani_data, frames inside the .sani). 0xF4 is NOT a class
    block (skipped by decode())."""
    tag, end, layout = struct.unpack_from("<HIH", d, o)
    c = {"tag": tag, "start": o, "end": end, "layout": layout}
    o += 8
    ncount = {2: 7, 1: 4}.get(layout)
    if tag == 0xF2 and layout == 2:
        ncount = 6  # inline blocks carry no events count (measured on chaos_spawn_run_v01: a 7th count would eat the lists)
    if ncount is None:
        raise SaniError(f"{name}: unknown layout {layout} in block {tag:#x}")
    counts = struct.unpack_from(f"<{ncount}I", d, o)
    o += 4 * ncount
    if layout == 2:
        n_ta, n_ra, n_sa, n_tc, n_rc, n_sc, n_ev = counts if ncount == 7 else counts + (0,)
    else:
        n_ta, n_ra, n_sa, n_ev = counts
        n_tc = n_rc = n_sc = 0
    if not 0 <= n_ta + n_tc <= nt or not 0 <= n_ra + n_rc <= nt:
        raise SaniError(f"{name}: block {tag:#x} counts {counts} do not fit {nt} tracks")
    lists = []
    for n in (n_ta, n_ra, n_sa, n_tc, n_rc, n_sc):
        lists.append(np.frombuffer(d, "<u2", n, o).astype(int))
        o += 2 * n
    c["ta"], c["ra"], c["sa"], c["tc"], c["rc"], c["sc"] = lists
    # third class = scalar FLOAT CURVES (indices into the curve names that follow the bone names, e.g. 'Time'), not scale
    c["counts"] = {"t_anim": n_ta, "r_anim": n_ra, "c_anim": n_sa, "t_const": n_tc, "r_const": n_rc, "c_const": n_sc,
                   "events": n_ev}
    if layout == 1 and n_sa:
        raise SaniError(f"{name}: layout 1 with animated curves - not decoded yet")
    c["empty"] = n_ta + n_ra + n_tc + n_rc + n_sa + n_sc == 0
    if c["empty"]:
        return c
    if layout == 2:
        glob = np.frombuffer(d, "<f4", 12, o).reshape(2, 2, 3).astype(np.float64)  # [T|R][min|step][xyz]
        o += 48
        cglob = np.frombuffer(d, "<f4", 2, o).astype(np.float64)  # curve constants: min, step (zero without curves)
        o += 8
        c["per"] = np.frombuffer(d, "<f4", 6 * (n_ta + n_ra), o).reshape(-1, 2, 3).astype(np.float64)
        o += 24 * (n_ta + n_ra)
        c["cper"] = np.frombuffer(d, "<f4", 2 * n_sa, o).reshape(-1, 2).astype(np.float64)  # animated curve: min, step
        o += 8 * n_sa
        tq = np.frombuffer(d, "<u2", 3 * n_tc, o).reshape(-1, 3).astype(np.float64); o += 6 * n_tc
        rq = np.frombuffer(d, "<u2", 3 * n_rc, o).reshape(-1, 3).astype(np.float64); o += 6 * n_rc
        cq = np.frombuffer(d, "<u2", n_sc, o).astype(np.float64); o += 2 * n_sc
        c["tconst"] = glob[0, 0] + tq * glob[0, 1]
        c["rconst"] = mrp_to_quat(glob[1, 0] + rq * glob[1, 1])
        c["cconst"] = cglob[0] + cq * cglob[1]
        c["a_stride"], c["b_stride"], c["c_stride"] = 4 * n_ta, 6 * n_ra, 2 * n_sa
    else:
        # v1 = uncompressed: default pose for every track (vec4 T, then quat xyzw R), then raw f32 frames
        c["tdef"] = np.frombuffer(d, "<f4", 4 * nt, o).reshape(nt, 4)[:, :3].astype(np.float64); o += 16 * nt
        c["rdef"] = np.frombuffer(d, "<f4", 4 * nt, o).reshape(nt, 4).astype(np.float64); o += 16 * nt
        c["ca"], c["cb"] = -(-n_ta // 4) * 4, -(-n_ra // 4) * 4   # rows padded to a multiple of 4
        c["a_stride"], c["b_stride"], c["c_stride"] = 16 * c["ca"], 16 * c["cb"], 0
        c["cconst"] = np.zeros(n_sc)  # layout-1 curve constants: location not identified (none seen with values)
    c["preview"] = d[o:end]  # copy of the first frames of the matching data block
    return c


def _decode_block(c, dd, nf, nt, nc=0):
    """dd = one data block (u16 tag, u32 end, section A = T, section B = R, section C = curves) -> t, r, curves, flags."""
    n_ta, n_ra, n_sa = len(c["ta"]), len(c["ra"]), len(c["sa"])
    if c["layout"] == 1:
        tanim = np.frombuffer(dd, "<f4", nf * c["ca"] * 4, 6).reshape(nf, c["ca"], 4)[:, :n_ta, :3].astype(np.float64)
        ranim = np.frombuffer(dd, "<f4", nf * c["cb"] * 4, 6 + nf * c["a_stride"]).reshape(nf, c["cb"], 4)[:, :n_ra].astype(np.float64)
    else:
        per = c["per"]
        A = np.frombuffer(dd, "<u4", nf * n_ta, 6).reshape(nf, n_ta)
        B = np.frombuffer(dd, "<u2", nf * n_ra * 3, 6 + nf * c["a_stride"]).reshape(nf, n_ra, 3).astype(np.float64)
        tanim = per[:n_ta, 0] + unpack_t32(A) * per[:n_ta, 1]
        ranim = mrp_to_quat(per[n_ta:, 0] + B * per[n_ta:, 1])
    a, b, cs = c["a_stride"], c["b_stride"], c["c_stride"]
    curves = np.zeros((nf, nc))
    if n_sa:
        Cq = np.frombuffer(dd, "<u2", nf * n_sa, 6 + nf * (a + b)).reshape(nf, n_sa).astype(np.float64)
        curves[:, c["sa"]] = c["cper"][:, 0] + Cq * c["cper"][:, 1]
    if len(c["sc"]):
        curves[:, c["sc"]] = c["cconst"]
    pv = c["preview"]
    pvf = len(pv) // (a + b + cs) if (a + b + cs) else 0
    pv_ok = (pvf > 0 and pv[:pvf * a] == dd[6:6 + pvf * a]
             and pv[pvf * a:pvf * (a + b)] == dd[6 + nf * a:6 + nf * a + pvf * b]
             and pv[pvf * (a + b):] == dd[6 + nf * (a + b):6 + nf * (a + b) + pvf * cs])
    t = np.zeros((nf, nt, 3)); r = np.zeros((nf, nt, 4)); r[..., 3] = 1
    t_anim = np.zeros(nt, bool); r_anim = np.zeros(nt, bool)
    t_has = np.zeros(nt, bool); r_has = np.zeros(nt, bool)
    t[:, c["ta"]] = tanim; t_anim[c["ta"]] = True; t_has[c["ta"]] = True
    r[:, c["ra"]] = ranim; r_anim[c["ra"]] = True; r_has[c["ra"]] = True
    if c["layout"] == 2:
        t[:, c["tc"]] = c["tconst"]; t_has[c["tc"]] = True
        r[:, c["rc"]] = c["rconst"]; r_has[c["rc"]] = True
    else:
        for i in range(nt):
            if not t_anim[i]:
                t[:, i] = c["tdef"][i]
            if not r_anim[i]:
                r[:, i] = c["rdef"][i]
        t_has[:] = True; r_has[:] = True
    return {"t": t, "r": r, "curves": curves, "t_anim": t_anim, "r_anim": r_anim, "t_has": t_has, "r_has": r_has,
            "counts": c["counts"], "layout": c["layout"], "preview_frames": pvf, "preview_matches_data": bool(pv_ok)}


def decode(path, light=False):
    """Decode CLIP.sani + CLIP.sani_data. Returns the main animation (class block 0xF6 + data block 0xF2) and, for
    additive clips, the additive delta (class block 0xF7 + data block 0xF3) under "additive": identity-based rotations, zero root
    translation at frame 0 - measured on the Heldrake shoot/hit clips, where the main block is the full bind-based pose.
    light=True: parse the .sani and check the .sani_data sizes from a few header reads; no key arrays."""
    path = Path(path)
    d = path.read_bytes()
    if d[:4] != b"ETNA":
        raise SaniError(f"{path.name}: not an ETNA clip")
    ver, sub, names_end = struct.unpack_from("<HHI", d, 4)
    dur, fps, nf, nt, ncurve = struct.unpack_from("<ffIII", d, 12)
    names, o = _names(d, nt + ncurve)   # bone tracks, then float-curve tracks (e.g. 'Time'); 0 curves in the Heldrake
    curve_names = names[nt:]; names = names[:nt]
    if o != names_end:
        raise SaniError(f"{path.name}: name table ends at {o}, header says {names_end}")
    blocks = []
    o = names_end
    opaque = []
    while o + 8 <= len(d) and d[o] in (0xF2, 0xF4, 0xF6, 0xF7) and d[o + 1] == 0:
        if d[o] == 0xF4:  # not a class block: u16 tag, u32 end, u16 2, payload (all zero in the Heldrake; data in
            _t, end4 = struct.unpack_from("<HI", d, o)  # e.g. Chaos Spawn - not interpreted, kept as offsets)
            opaque.append({"tag": 0xF4, "offset": o, "size": end4 - o})
            if end4 <= o:
                break
            o = end4
            continue
        c = _parse_class(d, o, nt, path.name)
        blocks.append(c)
        if c["end"] <= o:
            break
        o = c["end"]
    if not blocks or blocks[0]["tag"] not in (TAG_CLASSES, 0xF2):
        raise SaniError(f"{path.name}: class block tag {d[names_end]:#x}")
    full = [c for c in blocks if not c["empty"]]
    dpath = path.with_suffix(".sani_data")
    inline = blocks[0]["tag"] == 0xF2 and not dpath.exists()
    if blocks[0]["tag"] == 0xF2 and not inline:
        raise SaniError(f"{path.name}: inline class block (0xF2) but a .sani_data exists")
    if inline:  # inline clip, no .sani_data: the frames sit where the preview copy goes (short clips, constant-only clips)
        c = full[0]
        stride = c["a_stride"] + c["b_stride"] + c["c_stride"]
        if len(c["preview"]) != nf * stride:
            raise SaniError(f"{path.name}: inline block holds {len(c['preview'])} B, {nf} frames x {stride} = {nf * stride}")
        base = {"file": path.name, "version": ver, "sub": sub, "names": names, "fps": float(fps), "frames": int(nf),
                "duration": float(dur), "events": _events(d), "inline": True, "curve_names": curve_names,
                "opaque_blocks": opaque,
                "blocks": [{"class_tag": c["tag"], "data_tag": None, "layout": c["layout"], "counts": c["counts"]}]}
        if light:
            base.update(layout=c["layout"], counts=c["counts"], preview_frames=0, preview_matches_data=True)
            return base
        base.update(_decode_block(c, b"\0" * 6 + c["preview"], nf, nt, ncurve))
        base["preview_frames"] = nf; base["preview_matches_data"] = True  # the inline frames ARE the data
        return base
    total = dpath.stat().st_size
    dblocks = []
    with open(dpath, "rb") as fh:
        p = 0
        while p + 6 <= total:  # data blocks: u16 tag (0xF2, then 0xF3 in additive clips), u32 end offset
            fh.seek(p)
            btag, bend = struct.unpack("<HI", fh.read(6))
            if bend <= p or bend > total:
                raise SaniError(f"{dpath.name}: bad data block header at {p}")
            dblocks.append({"tag": btag, "offset": p, "size": bend - p,
                            "bytes": None if light else (fh.seek(p), fh.read(bend - p))[1]})
            p = bend
    if not dblocks or dblocks[0]["tag"] != TAG_DATA:
        raise SaniError(f"{dpath.name}: first data block tag {dblocks[0]['tag'] if dblocks else None}")
    if len(dblocks) != len(full):
        raise SaniError(f"{path.name}: {len(full)} class blocks but {len(dblocks)} data blocks")
    for c, db in zip(full, dblocks):
        need = 6 + nf * (c["a_stride"] + c["b_stride"] + c["c_stride"])
        if need != db["size"]:
            raise SaniError(f"{dpath.name}: block {db['tag']:#x} is {db['size']} B but {nf} frames x "
                            f"({c['a_stride']}+{c['b_stride']}) + 6 = {need}")
    base = {"file": path.name, "version": ver, "sub": sub, "names": names, "fps": float(fps), "frames": int(nf),
            "duration": float(dur), "events": _events(d), "curve_names": curve_names, "opaque_blocks": opaque,
            "blocks": [{"class_tag": c["tag"], "data_tag": db["tag"], "layout": c["layout"], "counts": c["counts"]}
                       for c, db in zip(full, dblocks)]}
    if light:
        base.update(layout=full[0]["layout"], counts=full[0]["counts"], preview_frames=-1, preview_matches_data=True)
        return base
    base.update(_decode_block(full[0], dblocks[0]["bytes"], nf, nt, ncurve))
    if len(full) > 1:
        base["additive"] = _decode_block(full[1], dblocks[1]["bytes"], nf, nt, ncurve)
    return base


def save_npz(clip, out):
    """Main animation as t / r / flags; an additive clip's delta animation as add_t / add_r / add_* (same track order)."""
    extra = {}
    if "additive" in clip:
        L = clip["additive"]
        extra = {"add_t": L["t"].astype(np.float32), "add_r": L["r"].astype(np.float32), "add_t_anim": L["t_anim"],
                 "add_r_anim": L["r_anim"], "add_t_has": L["t_has"], "add_r_has": L["r_has"]}
    np.savez_compressed(out, names=np.array(clip["names"]), fps=clip["fps"], frames=clip["frames"],
                        duration=clip["duration"], t=clip["t"].astype(np.float32), r=clip["r"].astype(np.float32),
                        t_anim=clip["t_anim"], r_anim=clip["r_anim"], t_has=clip["t_has"], r_has=clip["r_has"],
                        events=json.dumps(clip["events"]), curve_names=np.array(clip.get("curve_names", [])),
                        curves=clip["curves"].astype(np.float32), **extra)


def _tracks(c, names):
    tracks = []
    for i, nm in enumerate(names):
        e = {"name": nm}
        if c["t_has"][i]:
            e["t"] = (c["t"][:, i] if c["t_anim"][i] else c["t"][:1, i]).round(6).tolist()
        if c["r_has"][i]:
            e["r_xyzw"] = (c["r"][:, i] if c["r_anim"][i] else c["r"][:1, i]).round(7).tolist()
        tracks.append(e)
    return tracks


def save_json(clip, out):
    js = {k: clip[k] for k in ("file", "fps", "frames", "duration", "counts", "events", "blocks")}
    js["note"] = "t / r_xyzw: one key per frame when animated, one key when constant; parent-relative, metres"
    js["tracks"] = _tracks(clip, clip["names"])
    js["curves"] = {nm: clip["curves"][:, k].round(6).tolist() for k, nm in enumerate(clip.get("curve_names", []))}
    if "additive" in clip:
        js["additive_tracks"] = _tracks(clip["additive"], clip["names"])
    Path(out).write_text(json.dumps(js))


def summary(clip):
    c = clip["counts"]
    return (f"{clip['file']}: v{clip['version']} layout {clip['layout']} {clip['frames']} f @ {clip['fps']:g} fps "
            f"({clip['duration']:.2f} s), {len(clip['names'])} tracks, T anim {c['t_anim']} R anim {c['r_anim']} "
            f"T const {c['t_const']} R const {c['r_const']}, events {[e['name'] for e in clip['events']]}, "
            f"preview {clip['preview_frames']} f {'ok' if clip['preview_matches_data'] else 'MISMATCH'}"
            + (f", additive delta (0xF7/0xF3) T anim {clip['blocks'][1]['counts']['t_anim']} "
               f"R anim {clip['blocks'][1]['counts']['r_anim']}" if len(clip["blocks"]) > 1 else "")
            + ("" if "additive" not in clip else
               f", delta preview {'ok' if clip['additive']['preview_matches_data'] else 'MISMATCH'}"))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("clip", nargs="?")
    ap.add_argument("--out")
    ap.add_argument("--json")
    ap.add_argument("--info", action="store_true")
    ap.add_argument("--scan")
    ap.add_argument("--light", action="store_true", help="with --scan: size checks only, do not read the key data")
    a = ap.parse_args()
    if a.scan:
        ok = bad = 0
        for p in sorted(Path(a.scan).rglob("*.sani")):
            try:
                print(summary(decode(p, light=a.light))); ok += 1
            except Exception as e:  # noqa: BLE001 - report and keep scanning
                print(f"FAIL {p}: {e}"); bad += 1
        print(f"decoded {ok}, failed {bad}")
        return
    if not a.clip:
        ap.error("give a clip or --scan DIR")
    clip = decode(a.clip)
    print(summary(clip))
    if a.out:
        save_npz(clip, a.out)
    if a.json:
        save_json(clip, a.json)


if __name__ == "__main__":
    sys.exit(main())
