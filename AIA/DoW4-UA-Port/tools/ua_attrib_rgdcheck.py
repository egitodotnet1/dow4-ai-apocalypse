"""ua_attrib_rgdcheck.py - cheap lua-vs-rgd consistency spot check (NOT an RGD decoder).

The game loads the compiled .rgd; the .lua is the editable source.  For every staged
.rgd that has a .lua twin this compares
  * the attrib paths (x\\y.lua / .nil) that appear as plain bytes in the .rgd with the
    path strings written in the .lua, and
  * every numeric value assigned in the .lua (packed as float32 little-endian) with
    the bytes of the .rgd (an absent number means the rgd holds something else).
Inherited/Reference'd template values are only in the rgd, so 'only in rgd' paths are
expected for templates; 'only in lua' items are the interesting ones.

usage:  python -I ua_attrib_rgdcheck.py <attrib_root> [out.json]
"""
import os
import re
import sys
import json
import struct

PATH_RX_B = re.compile(rb"[A-Za-z0-9_\\/ !\-]{3,}\.(?:lua|nil)")
LUA_PATH_RX = re.compile(r"\[\[([^\]]+\.(?:lua|nil))\]\]")
LUA_NUM_RX = re.compile(r'^GameData(\[[^=]+\])\s*=\s*(-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?)\s*(?:--.*)?$', re.M)


def check(lua_path, rgd_path):
    rgd = open(rgd_path, "rb").read()
    lua = open(lua_path, "rb").read().decode("utf-8", "replace")
    rs = {m.decode("ascii", "replace").lower().replace("/", "\\") for m in PATH_RX_B.findall(rgd)}
    ls = {m.lower().replace("/", "\\") for m in LUA_PATH_RX.findall(lua)}
    low = rgd.lower()
    # substring test: a printable byte just before a string in the rgd would glue onto
    # the regex match, so set equality alone under-reports matches
    only_lua = {p for p in ls if p.encode("ascii", "replace") not in low}
    rs_clean = {r for r in rs if not any(r.endswith(p) for p in ls)}
    nums_missing, nums_total = [], 0
    for key, num in LUA_NUM_RX.findall(lua):
        v = float(num)
        nums_total += 1
        cands = {struct.pack("<f", v)}
        if v == int(v) and abs(v) < 2 ** 31:
            cands.add(struct.pack("<i", int(v)))
        if not any(c in rgd for c in cands):
            nums_missing.append(f"{key} = {num}")
    return {
        "rgd_bytes": len(rgd), "rgd_is_chunky": rgd.startswith(b"Relic Chunky"),
        "lua_paths": len(ls), "rgd_paths": len(rs),
        "paths_only_in_lua": sorted(only_lua),
        "paths_only_in_rgd": sorted(rs_clean),
        "numbers_checked": nums_total, "numbers_not_found_in_rgd": nums_missing[:20],
        "n_numbers_not_found": len(nums_missing),
    }


def main():
    root = sys.argv[1]
    out = {}
    for dp, dn, fn in os.walk(root):
        for f in fn:
            if f.lower().endswith(".rgd"):
                rgd = os.path.join(dp, f)
                lua = rgd[:-4] + ".lua"
                rel = os.path.relpath(rgd, root).replace("\\", "/")
                if os.path.exists(lua):
                    out[rel] = check(lua, rgd)
                else:
                    out[rel] = {"note": "no .lua twin staged"}
    for rel, r in sorted(out.items()):
        if "note" in r:
            print(rel, r["note"])
            continue
        print(f"{rel}: paths lua={r['lua_paths']} rgd={r['rgd_paths']} only-in-lua={len(r['paths_only_in_lua'])}"
              f" | numbers {r['numbers_checked']} not-in-rgd={r['n_numbers_not_found']}")
        for p in r["paths_only_in_lua"][:6]:
            print("    only in lua:", p)
        for n in r["numbers_not_found_in_rgd"][:4]:
            print("    number not in rgd:", n)
    if len(sys.argv) > 2:
        with open(sys.argv[2], "w", encoding="utf-8") as fh:
            json.dump(out, fh, indent=1)


if __name__ == "__main__":
    main()
