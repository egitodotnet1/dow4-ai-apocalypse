"""Read-only: list IL2CPP string literals from global-metadata.dat, filtered by a regex.

python -I dow4map_literals.py <global-metadata.dat> <regex> [--sort]
Header: u32 sanity 0xFAB11BAF, i32 version, then (offset,size) pairs; pair 0 = string literal
index table ({u32 length, i32 dataIndex} per literal), pair 1 = literal data blob.
"""
import re
import struct
import sys


def literals(path):
    with open(path, "rb") as f:
        b = f.read()
    sanity, ver = struct.unpack_from("<Ii", b, 0)
    if sanity != 0xFAB11BAF:
        raise ValueError("not il2cpp metadata")
    out = []
    if ver >= 38:
        # v38+/v39: (offset, size, count) triples; literal index = count u32 offsets (n+1 sentinels)
        lit_off, lit_size, lit_count, data_off, data_size, data_count = struct.unpack_from("<6i", b, 8)
        offs = struct.unpack_from("<%dI" % lit_count, b, lit_off)
        for i in range(lit_count - 1):
            a, e = offs[i], offs[i + 1]
            if 0 <= a <= e <= data_size:
                out.append(b[data_off + a:data_off + e].decode("utf-8", "replace"))
        return ver, out
    lit_off, lit_size, data_off, data_size = struct.unpack_from("<iiii", b, 8)
    for i in range(lit_size // 8):
        ln, di = struct.unpack_from("<Ii", b, lit_off + 8 * i)
        if 0 <= di and di + ln <= data_size:
            out.append(b[data_off + di:data_off + di + ln].decode("utf-8", "replace"))
    return ver, out


if __name__ == "__main__":
    ver, lits = literals(sys.argv[1])
    rx = re.compile(sys.argv[2])
    sel = [s for s in lits if rx.search(s)]
    if "--sort" in sys.argv:
        sel = sorted(set(sel), key=str.lower)
    print("metadata version", ver, "literals", len(lits), "matches", len(sel))
    for s in sel:
        print(s)
