# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Generated geometry only. No model, clip, texture or checksum impersonates a game asset."""
from collections import defaultdict
import csv
import hashlib
import json
import struct
import zipfile
import zlib

from sources import UA, TYR, fingerprint

MODEL = "art/ebps/races/lab/troops/card"
PROVIDER = "art/ebps/races/lab/troops/motions.whm"
ENTITY = "attrib/ebps/races/lab/troops/test_card.lua"
ALBEDO = "art/textures/lab/swatch.rsh"
WTP = "art/textures/lab/swatch_default.wtp"


def pack(fmt, *items):
    return struct.pack("<" + fmt, *items)


def num(n):
    return pack("i", n)


def string(text):
    raw = text.encode("latin-1")
    return num(len(raw)) + raw


def chunk(tag, body, name="", version=1):
    raw = name.encode("latin-1") + b"\0"
    return pack("8siii", tag.encode("ascii"), version, len(body), len(raw)) + raw + body


def document(*chunks):
    return b"Relic Chunky\r\n\x1a\0" + pack("ii", 1, 1) + b"".join(chunks)


def skeleton(offset=1.0):
    return chunk("DATASKEL", num(2) +
                 string("root") + pack("i7f", -1, .05, 0, 0, 0, 0, 0, 1) +
                 string("hinge") + pack("i7f", 0, offset, .1, 0, 0, 0, 0, 1), version=5)


def stream(nv, skinned, bad_bone=False):
    coords = [(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)][:nv]
    payload = pack("ii", nv, 39 if skinned else 37)
    payload += b"".join(pack("3f", *v) for v in coords)
    if skinned:
        # Non-skeleton-order numbers exercise per-slice remapping and the implied fourth weight.
        payload += b"".join(pack("3f4B", 1 - k / 4., 0, 0, 17 if bad_bone else 9, 255, 255, 4)
                            for k in range(nv))
    payload += pack("3f", 0, 0, 1) * nv
    payload += b"".join(pack("2f", *p[:2]) for p in coords)
    return payload


def mesh(name, skinned, coarse, bad_index=False, bad_bone=False):
    data = pack("iBiii", 0, 0, 2, 0, 2 if skinned else 0)
    if skinned:
        data += string("hinge") + num(4) + string("root") + num(9)
    data += stream(4, skinned, bad_bone)
    data += stream(3, skinned) if coarse else num(0)
    data += num(1) + string("paper") + num(6)
    data += pack("6H", 0, 1, 2, 2, 3, 4 if bad_index else 0) + pack("HHi", 0, 4, 3 if coarse else 0)
    if coarse:
        data += pack("5H", 0, 1, 2, 0, 3)
    return chunk("FOLDMSLC", chunk("DATADATA", data, version=2), name)


def clip(name, visibility=False, bone="hinge"):
    data = pack("ifi", 7, 1.25, 0 if visibility else 1)
    if not visibility:
        data += string(bone) + num(3) + pack("12f", 0, 1, .1, 0, .35, 1, .5, .1, 1, 1, .1, 0)
        data += num(3) + pack("15f", 0, 0, 0, 0, 1, .6, 0, 0, -.6, -.8, 1, 0, 0, 0, 1)
        data += b"\0" + num(0)
    else:
        data += num(1) + string("back") + pack("4i4f", 0, 0, 0, 2, 0, 0, 1, 1)
    return chunk("FOLDANIM", chunk("DATADATA", data, version=2), name, version=3)


def model_bytes(ref=True, texture=r"Art\Textures\Lab\Swatch", coarse=True, bad_index=False,
                bad_bone=False, revision="fixture"):
    table = num(2) + string("front") + pack("ii", 0, -1) + string("back") + pack("ii", 0, 1)
    slices = mesh("front", True, coarse, bad_index, bad_bone) + mesh("back", False, False)
    marker = num(1) + string("pin") + string("hinge") + pack("12f", 1, 0, 0, 0, 1, 0, 0, 0, 1, .2, .3, .4)
    body = (skeleton() + chunk("DATASSHR", string(texture), "paper", 2) +
            chunk("FOLDMSGR", slices + chunk("DATADATA", table)) +
            chunk("DATAMARK", marker) + clip("idle") + clip("vis_base", True))
    if ref:
        body += chunk("DATAANIM", string(PROVIDER) + string("turn"), "external")
    return document(chunk("FOLDRSGM", body, revision))


def provider(offset=1., bone="hinge"):
    return document(skeleton(offset) + clip("turn", bone=bone))


def whe_bytes(external="external", event="test_event", cycle=False):
    def entry(name):
        return string(name) + num(3)
    actions = num(3) + string("default") + num(0) + num(2) + entry("idle") + entry("visibility")
    actions += string("idle") + num(1) + entry("m_idle") + num(0)
    actions += string("visibility") + num(1) + entry("m_vis") + (num(1) + entry("default") if cycle else num(0))
    motions = [("m_idle", "idle"), ("m_vis", "vis_base")]
    if external:
        motions.append(("m_turn", external))
    return document(chunk("DATAACTS", actions) + b"".join(
        chunk("DATAMTON", num(1) + string(a) + b"\0" * 5 + num(1) + string(event) + pack("f", .25), n, 4)
        for n, a in motions))


def rsh():
    def image(name, pixels):
        data = chunk("DATAATTR", pack("4i", 0, 2, 2, 1)) + chunk("DATADATA", pixels)
        return chunk("FOLDTXTR", chunk("FOLDIMAG", data), name)
    return document(image("unused", b"\0" * 16), image("diffuse", bytes([6, 32, 128, 255]) * 4),
                    chunk("DATACHAN", num(0) * 3 + string("diffuse")))


def wtp():
    return document(chunk("FOLDTPAT", chunk("DATAINFO", pack("ii", 2, 2)) +
                          chunk("DATAPTLD", pack("ii4B", 0, 4, 1, 2, 3, 4)) +
                          chunk("DATAPTLD", pack("ii4B", 3, 4, 5, 6, 7, 8))))


def lua(path=r"Races\Lab\Troops\Card"):
    return ('GameData = Inherit([[]])\nGameData["entity_blueprint_ext"]["animator"] = [[' +
            path + ']]\n').encode("ascii")


def inputs():
    return {MODEL + ".whm": model_bytes(), MODEL + ".whe": whe_bytes(), PROVIDER: provider(),
            ENTITY: lua(), ALBEDO: rsh(), WTP: wtp()}


def signature(data, mod=UA, model=MODEL):
    return {"mod": mod, **{ext: fingerprint(data[model + "." + ext]) for ext in ("whm", "whe")}}


def specification(data, fallback=None, **extra):
    unit = {"id": "test_card", "aliases": ["card"], "entity": ENTITY, "animator": MODEL,
            "pairs": [signature(data)], **extra}
    if fallback:
        unit["pairs"].append(signature(fallback, TYR))
    return {"source": "Generated geometric test fixtures only", "units": [unit]}


def write_profile(path, data, fallback=None, **extra):
    path.write_text(json.dumps(specification(data, fallback, **extra)), encoding="utf-8")
    return path


def loose(root, data):
    root.mkdir(parents=True, exist_ok=True)
    for name, payload in data.items():
        path = root / name
        path.parent.mkdir(exist_ok=True, parents=True)
        path.write_bytes(payload)
    return root


def archive(path, data, inventory=None):
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED) as z:
        for name, blob in data.items():
            z.writestr(name, blob)
    if inventory:
        with inventory.open("w", encoding="utf-8-sig", newline="") as f:
            writer = csv.writer(f, delimiter="\t")
            writer.writerow(["Archive", "Path", "Bytes", "SHA256"])
            for name, payload in data.items():
                writer.writerow([path.name, name, len(payload), hashlib.sha256(payload).hexdigest()])
    return path


def sga(path, entries, version=2, compressed=True, bad_crc=False, drive="data", wrong_size=0):
    """Build tiny actual v2/v5 tables and preambles for the project reader."""
    folders = defaultdict(list)
    for name, payload in sorted(entries.items()):
        directory, _, filename = name.replace("/", "\\").rpartition("\\")
        folders[directory].append((filename, payload))
    strings = bytearray()

    def add(value):
        at = len(strings)
        strings.extend(value.encode("latin-1") + b"\0")
        return at

    files, dirs, body = b"", b"", b""
    count = 0
    for folder in sorted(folders):
        initial = count
        for name, data in folders[folder]:
            stored = zlib.compress(data) if compressed else data
            # v5 indicates compression by unequal lengths only.
            if version == 5 and len(stored) >= len(data):
                stored = data
            body += pack("256s", name.encode()) + (num(0) if version == 2 else b"")
            body += pack("I", zlib.crc32(data) ^ int(bad_crc))
            values = len(body), len(stored), len(data) + wrong_size
            if version == 2:
                files += pack("5I", add(name), 0x10 if compressed else 0, *values)
            else:
                files += pack("5IH", add(name), *values, 0, 0x100)
            body += stored
            count += 1
        dirs += pack("I4H", add(folder), 0, 0, initial, count)
    toc = pack("64s64s5H", drive.encode(), b"fixture", 0, len(folders), 0, count, 0)
    df = 24 + len(toc)
    fi = df + len(dirs)
    table = (pack("IHIHIHIH", 24, 1, df, len(folders), fi, count, fi + len(files), count + len(folders))
             + toc + dirs + files + strings)
    header = bytearray(0xB4 if version == 2 else 0xBC)
    header[:12] = pack("8sHH", b"_ARCHIVE", version, 0)
    header[0xAC:0xB4] = pack("II", len(table), 0xB4 + len(table) if version == 2 else 0xBC)
    if version == 5:
        header[0xB4:] = pack("II", len(header) + len(body), 1)
    path.write_bytes(header + (table + body if version == 2 else body + table))
    return path
