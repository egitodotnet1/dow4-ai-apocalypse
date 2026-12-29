"""Dump the Relic Chunky tree of a DoW1 file (.whm/.whe/.rsh/.wtp...).

Usage: python -I whm_chunks.py <file> [--hex N]   (N = bytes of DATA payload to hex-dump)
"""
import struct
import sys
sys.dont_write_bytecode = True  # keep tools/ free of __pycache__


def parse_chunks(b, o, end, depth=0):
    out = []
    while o + 20 <= end:
        typ = b[o:o + 4]
        cid = b[o + 4:o + 8]
        if typ not in (b'DATA', b'FOLD'):
            break
        ver, size, nlen = struct.unpack_from('<iii', b, o + 8)
        name = b[o + 20:o + 20 + nlen].split(b'\0')[0].decode('latin-1')
        p0 = o + 20 + nlen
        node = dict(type=typ.decode(), id=cid.decode('latin-1'), ver=ver, size=size, name=name,
                    off=p0, end=p0 + size, depth=depth, kids=[])
        if typ == b'FOLD':
            node['kids'] = parse_chunks(b, p0, p0 + size, depth + 1)
        out.append(node)
        o = p0 + size
    return out


def read_chunky(path):
    b = open(path, 'rb').read()
    if not b.startswith(b'Relic Chunky'):
        raise ValueError('not a Relic Chunky file')
    # header: "Relic Chunky\r\n\x1a\0" (16) + int32 version + int32 platform
    ver, plat = struct.unpack_from('<ii', b, 16)
    o = 24
    if ver == 3:  # DoW2-style header has extra fields
        o = 36
    return b, parse_chunks(b, o, len(b))


def walk(nodes):
    for n in nodes:
        yield n
        yield from walk(n['kids'])


def dump(nodes, b, hexn=0):
    for n in walk(nodes):
        print('%s%s%s v%d size=%d name=%r @%d' % ('  ' * n['depth'], n['type'], n['id'], n['ver'], n['size'], n['name'], n['off']))
        if hexn and n['type'] == 'DATA':
            seg = b[n['off']:n['off'] + min(hexn, n['size'])]
            for i in range(0, len(seg), 16):
                row = seg[i:i + 16]
                print('%s    %06x  %-48s %s' % ('  ' * n['depth'], i, ' '.join('%02x' % c for c in row),
                                             ''.join(chr(c) if 32 <= c < 127 else '.' for c in row)))


if __name__ == '__main__':
    hexn = 0
    if '--hex' in sys.argv:
        hexn = int(sys.argv[sys.argv.index('--hex') + 1])
    b, nodes = read_chunky(sys.argv[1])
    dump(nodes, b, hexn)
