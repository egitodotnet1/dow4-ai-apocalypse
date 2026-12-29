"""DoW1 texture readers: .rsh (Relic Chunky SHRF/TXTR/IMAG, DXT1/DXT3/DXT5 or raw BGRA),
.wtp (team-colour pattern: TPAT with PTLD layer masks, dirt image, badge/banner rects),
plain .dds/.tga via Pillow.

Usage: python -I whm_tex.py <file.rsh|.wtp|.dds> <out_prefix>   (writes PNGs for inspection)
"""
import io
import os
import struct
import sys
sys.dont_write_bytecode = True  # keep tools/ free of __pycache__

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from whm_chunks import read_chunky, walk  # noqa: E402

# DATAATTR image format codes seen in DoW1 files
FMT_RAW_BGRA = 0
FMT_DXT1 = 8
FMT_DXT3 = 10
FMT_DXT5 = 11


def _dds_bytes(fourcc, w, h, data):
    """Wrap one DXT mip level in a minimal DDS header so Pillow can decode it."""
    DDSD_CAPS, DDSD_HEIGHT, DDSD_WIDTH, DDSD_PIXELFORMAT, DDSD_LINEARSIZE = 0x1, 0x2, 0x4, 0x1000, 0x80000
    hdr = struct.pack('<4sIIIIIII44x', b'DDS ', 124,
                      DDSD_CAPS | DDSD_HEIGHT | DDSD_WIDTH | DDSD_PIXELFORMAT | DDSD_LINEARSIZE,
                      h, w, len(data), 0, 1)
    pf = struct.pack('<II4sIIIII', 32, 0x4, fourcc, 0, 0, 0, 0, 0)
    caps = struct.pack('<IIII4x', 0x1000, 0, 0, 0)
    return hdr + pf + caps + data


def decode_image(fmt, w, h, data):
    """Return an RGBA PIL image for the top mip level."""
    if fmt in (FMT_DXT1, FMT_DXT3, FMT_DXT5):
        bs = 8 if fmt == FMT_DXT1 else 16
        size = max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * bs
        fourcc = {FMT_DXT1: b'DXT1', FMT_DXT3: b'DXT3', FMT_DXT5: b'DXT5'}[fmt]
        im = Image.open(io.BytesIO(_dds_bytes(fourcc, w, h, bytes(data[:size]))))
        im.load()
        return im.convert('RGBA')
    if fmt == FMT_RAW_BGRA:
        a = np.frombuffer(bytes(data[:w * h * 4]), np.uint8).reshape(h, w, 4)
        return Image.fromarray(a[:, :, [2, 1, 0, 3]].copy(), 'RGBA')
    raise ValueError('unsupported rsh image format %d' % fmt)


def read_rsh(path):
    """Return dict(name -> RGBA image) for every TXTR in the file and the diffuse image."""
    b, tree = read_chunky(path)
    images = {}
    order = []
    diffuse_name = None
    for n in walk(tree):
        key = n['type'] + n['id']
        if key == 'FOLDTXTR':
            attr = data = None
            for k in walk(n['kids']):
                kk = k['type'] + k['id']
                if kk == 'DATAATTR':
                    attr = struct.unpack_from('<iiii', b, k['off'])
                elif kk == 'DATADATA' and attr is not None and data is None:
                    data = b[k['off']:k['end']]
            if attr is not None and data is not None:
                fmt, w, h, _mips = attr
                images[n['name'].lower()] = decode_image(fmt, w, h, data)
                order.append(n['name'].lower())
        elif key == 'DATACHAN':
            cid, mode = struct.unpack_from('<ii', b, n['off'])
            (nl,) = struct.unpack_from('<i', b, n['off'] + 12)
            tex = b[n['off'] + 16:n['off'] + 16 + nl].split(b'\0')[0].decode('latin-1').lower()
            if cid == 0 and tex:
                diffuse_name = tex
    if not images:
        raise ValueError('%s: no images' % path)
    diffuse = images.get(diffuse_name) if diffuse_name else None
    if diffuse is None:
        diffuse = images[order[0]]
    return diffuse, images


def read_wtp(path):
    """Team colour pattern. Returns dict(size=(w,h), layers={idx: uint8 HxW}, dirt=RGBA image|None,
    badge=(x,y,w,h)|None, banner=(x,y,w,h)|None). Layer ids: 0 primary, 1 secondary, 2 trim,
    3 weapon, 4 eyes, 5 dirt."""
    b, tree = read_chunky(path)
    out = dict(size=None, layers={}, dirt=None, badge=None, banner=None)
    for n in walk(tree):
        key = n['type'] + n['id']
        if key == 'DATAINFO' and out['size'] is None:
            out['size'] = struct.unpack_from('<ii', b, n['off'])
        elif key == 'DATAPTLD':
            layer, sz = struct.unpack_from('<ii', b, n['off'])
            w, h = out['size']
            out['layers'][layer] = np.frombuffer(b, np.uint8, sz, n['off'] + 8)[:w * h].reshape(h, w)
        elif key == 'FOLDIMAG':
            attr = data = None
            for k in walk(n['kids']):
                kk = k['type'] + k['id']
                if kk == 'DATAATTR':
                    attr = struct.unpack_from('<iiii', b, k['off'])
                elif kk == 'DATADATA':
                    data = b[k['off']:k['end']]
            if attr and data is not None:
                out['dirt'] = decode_image(attr[0], attr[1], attr[2], data)
        elif key == 'DATAPTBD':
            out['badge'] = struct.unpack_from('<4f', b, n['off'])
        elif key == 'DATAPTBN':
            out['banner'] = struct.unpack_from('<4f', b, n['off'])
    return out


def load_texture(path):
    """Diffuse RGBA image from .rsh/.dds/.tga/.png."""
    low = path.lower()
    if low.endswith('.rsh'):
        return read_rsh(path)[0]
    im = Image.open(path)
    im.load()
    return im.convert('RGBA')


if __name__ == '__main__':
    src, prefix = sys.argv[1], sys.argv[2]
    if src.lower().endswith('.wtp'):
        t = read_wtp(src)
        print('size', t['size'], 'layers', sorted(t['layers']), 'badge', t['badge'], 'banner', t['banner'])
        for k, v in t['layers'].items():
            Image.fromarray(v).save('%s_layer%d.png' % (prefix, k))
        if t['dirt'] is not None:
            t['dirt'].save(prefix + '_dirt.png')
    else:
        d, ims = (read_rsh(src) if src.lower().endswith('.rsh') else (load_texture(src), {}))
        print('diffuse', d.size, 'images', {k: v.size for k, v in ims.items()})
        d.save(prefix + '_diffuse.png')
