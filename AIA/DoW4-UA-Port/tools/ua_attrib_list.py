"""ua_attrib_list.py - read 7-Zip's technical listing (7z l -slt) of the UA archive
and answer questions about the attrib folder without extracting anything.

usage:
  python -I ua_attrib_list.py <ua_list.txt> stats
  python -I ua_attrib_list.py <ua_list.txt> grep <regex>        (archive paths, '/' separators)
  python -I ua_attrib_list.py <ua_list.txt> sizes <regex>       (count + total bytes)
"""
import re
import sys
import collections

PREFIX = "ultimateapocalypse_18955a_hotfix2/data/attrib/"


def load(path):
    recs, cur = [], {}
    with open(path, encoding="utf-8", errors="replace") as fh:
        for line in fh:
            line = line.rstrip("\r\n")
            if not line.strip():
                if "Path" in cur:
                    recs.append(cur)
                cur = {}
                continue
            if " = " in line:
                k, v = line.split(" = ", 1)
                cur[k] = v
    if "Path" in cur:
        recs.append(cur)
    files = []
    for r in recs:
        if r.get("Folder") == "+" or r.get("Attributes", "").startswith("D"):
            continue
        if "Size" not in r:
            continue
        p = r["Path"].replace("\\", "/")
        files.append({"path": p, "low": p.lower(), "size": int(r.get("Size") or 0),
                      "block": r.get("Block", "")})
    return files


def main():
    files = load(sys.argv[1])
    cmd = sys.argv[2]
    if cmd == "stats":
        att = [f for f in files if f["low"].startswith(PREFIX)]
        print("attrib files:", len(att), "bytes:", sum(f["size"] for f in att))
        ext = collections.Counter(f["low"].rsplit(".", 1)[-1] for f in att)
        print("extensions:", ext.most_common())
        sz = collections.Counter()
        for f in att:
            sz[f["low"].rsplit(".", 1)[-1]] += f["size"]
        print("bytes by ext:", sz.most_common())
        blk = collections.Counter(f["block"] for f in att)
        print("solid blocks holding attrib:", blk.most_common())
        top = collections.Counter()
        for f in att:
            rest = f["low"][len(PREFIX):]
            top[(rest.split("/")[0], rest.rsplit(".", 1)[-1])] += 1
        for (d, e), n in sorted(top.items()):
            print(f"  {d:34s} {e:5s} {n}")
        allblk = collections.Counter(f["block"] for f in files)
        print("all files per block:", allblk.most_common())
    elif cmd in ("grep", "sizes"):
        rx = re.compile(sys.argv[3], re.I)
        sel = [f for f in files if rx.search(f["path"])]
        if cmd == "grep":
            for f in sel:
                print(f["size"], f["block"], f["path"])
        print("#", len(sel), "files", sum(f["size"] for f in sel), "bytes", file=sys.stderr)


if __name__ == "__main__":
    main()
