"""Relic Chunky reader (Dawn of War 1 .sgb / .rgd / .whm style files).

Read-only. Treats the input as untrusted data: every length is bounds-checked.

Layout (DoW1, chunky version 1/1):
  16 bytes  "Relic Chunky\r\n\x1a\0"
  u32 version, u32 platform
  chunks:  4s type ("DATA"/"FOLD"), 4s id, u32 version, u32 size,
           u32 name_len, name bytes (name_len), then `size` bytes of payload.
  FOLD payloads are themselves a sequence of chunks.

CLI:  python -I sgb_chunky.py <file.sgb> [--hex N]
"""
import struct
import sys

MAGIC = b"Relic Chunky\r\n\x1a\x00"


class Chunk:
    __slots__ = ("ctype", "cid", "version", "size", "name", "offset", "data_offset", "children", "data")

    def __init__(self, ctype, cid, version, size, name, offset, data_offset):
        self.ctype = ctype
        self.cid = cid
        self.version = version
        self.size = size
        self.name = name
        self.offset = offset
        self.data_offset = data_offset
        self.children = []
        self.data = b""

    @property
    def tag(self):
        return self.ctype + self.cid

    def find(self, tag):
        """First descendant (depth-first) whose type+id == tag, e.g. 'DATAHMAP'."""
        for c in self.children:
            if c.tag == tag:
                return c
            r = c.find(tag)
            if r is not None:
                return r
        return None

    def find_all(self, tag, out=None):
        if out is None:
            out = []
        for c in self.children:
            if c.tag == tag:
                out.append(c)
            c.find_all(tag, out)
        return out

    def path_iter(self, prefix=""):
        for c in self.children:
            p = prefix + "/" + c.tag
            yield p, c
            yield from c.path_iter(p)


def _parse_chunks(buf, start, end, depth, parent):
    pos = start
    while pos + 20 <= end:
        ctype = buf[pos:pos + 4].decode("latin-1")
        cid = buf[pos + 4:pos + 8].decode("latin-1")
        if ctype not in ("DATA", "FOLD"):
            raise ValueError("bad chunk type %r at 0x%x" % (ctype, pos))
        version, size, name_len = struct.unpack_from("<III", buf, pos + 8)
        if name_len > 4096:
            raise ValueError("name too long at 0x%x" % pos)
        name = buf[pos + 20:pos + 20 + name_len].split(b"\x00")[0].decode("latin-1")
        data_off = pos + 20 + name_len
        if data_off + size > end:
            raise ValueError("chunk %s%s at 0x%x overruns parent (%d > %d)" % (ctype, cid, pos, data_off + size, end))
        ch = Chunk(ctype, cid, version, size, name, pos, data_off)
        if ctype == "FOLD":
            if depth > 32:
                raise ValueError("nesting too deep")
            _parse_chunks(buf, data_off, data_off + size, depth + 1, ch)
        else:
            ch.data = bytes(buf[data_off:data_off + size])
        parent.children.append(ch)
        pos = data_off + size
    return parent


def read_chunky(path):
    with open(path, "rb") as f:
        buf = f.read()
    if not buf.startswith(MAGIC):
        raise ValueError("not a Relic Chunky file")
    ver, plat = struct.unpack_from("<II", buf, 16)
    root = Chunk("ROOT", "ROOT", ver, len(buf), "", 0, 24)
    _parse_chunks(buf, 24, len(buf), 0, root)
    return root


def dump(node, depth=0, hexn=0, out=sys.stdout):
    for c in node.children:
        out.write("%s%s%s v%d size=%d @0x%x name=%r\n" % ("  " * depth, c.ctype, c.cid, c.version, c.size, c.offset, c.name))
        if c.ctype == "DATA" and hexn:
            out.write("%s   %s\n" % ("  " * depth, c.data[:hexn].hex(" ")))
        if c.ctype == "FOLD":
            dump(c, depth + 1, hexn, out)


if __name__ == "__main__":
    args = sys.argv[1:]
    hexn = 0
    if "--hex" in args:
        i = args.index("--hex")
        hexn = int(args[i + 1])
        del args[i:i + 2]
    root = read_chunky(args[0])
    print("chunky version %d platform? size=%d" % (root.version, root.size))
    dump(root, 0, hexn)
