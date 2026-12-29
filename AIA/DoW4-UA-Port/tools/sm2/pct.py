"""SM2 texture reader (read-only on the game): .pct.resource (YAML) + top mip .pct_mip -> PIL image.
Formats seen: 51 = BC7, 36 = DXN (BC5), 17 = XT5 (BC3), 12/13 = BC1. Decode via Pillow's DDS reader."""
import csv
import io
import re
import struct
import zipfile
from functools import lru_cache
from pathlib import Path

from PIL import Image

import os

DATA = Path(__file__).resolve().parents[2] / "data/sm2"
ROOT = Path(os.environ.get("AIA_SM2_PAKS", DATA / "paks"))
IDX = Path(os.environ.get("AIA_SM2_INDEX", DATA / "sm2_index.tsv"))
DXGI = {51: 98, 52: 98, 36: 83, 17: 77, 12: 71, 13: 71, 15: 74, 37: 80, 49: 95, 50: 96}  # -> DXGI_FORMAT


@lru_cache(maxsize=1)
def _index():
    d = {}
    with open(IDX, encoding="utf-8") as f:
        for r in csv.DictReader(f, delimiter="\t"):
            p = r["path"]
            if p.startswith("pct/"):
                d[p] = r["pak"]
    return d


def _read(path):
    pak = _index().get(path)
    if pak is None:
        return None
    with zipfile.ZipFile(ROOT / pak) as z:
        return z.read(path)


def _yaml_header(txt):
    g = lambda k: int(re.search(rf"^\s*{k}:\s*(\d+)", txt, re.M).group(1))
    mips = re.findall(r"^-\s+(\S+\.pct_mip)\s*$", txt, re.M)
    return g("sx"), g("sy"), g("format"), mips


def _dds(w, h, dxgi, data):
    hdr = struct.pack("<4sIIIIIII44x", b"DDS ", 124, 0x1 | 0x2 | 0x4 | 0x1000 | 0x80000, h, w, len(data), 0, 1)
    pf = struct.pack("<II4sIIIII", 32, 0x4, b"DX10", 0, 0, 0, 0, 0)
    caps = struct.pack("<IIIII", 0x1000, 0, 0, 0, 0)
    dx10 = struct.pack("<IIIII", dxgi, 3, 0, 1, 0)
    return hdr + pf + caps + dx10 + data


def load(name):
    """name like 'ch_chaos_soldier_torso_01' (no extension). Returns PIL RGBA image or None."""
    res = _read(f"pct/{name}.pct.resource")
    if res is None:
        return None
    w, h, fmt, mips = _yaml_header(res.decode("utf-8", "replace"))
    if fmt not in DXGI:
        raise ValueError(f"{name}: texture format {fmt} not handled")
    top = _read(f"pct/{mips[0]}") if mips else None
    if top is None:
        return None
    img = Image.open(io.BytesIO(_dds(w, h, DXGI[fmt], top)))
    img.load()
    return img.convert("RGBA")


def variants(name):
    pre = f"pct/{name}"
    return sorted({p[4:-len(".pct.resource")] for p in _index() if p.startswith(pre) and p.endswith(".pct.resource")})
