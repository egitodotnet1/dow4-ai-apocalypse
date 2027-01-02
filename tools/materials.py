# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Rebuild one material project from adjacent ZIPs, with no network access."""
import argparse
import csv
from contextlib import ExitStack
import hashlib
import io
from pathlib import Path, PureWindowsPath
import re
import tempfile
import zipfile

INDEX = {
    "Dies-Irae": [
        [
            "AIA-Materials-Dies-Irae-01.zip",
            "AIA-Materials-Dies-Irae-02.zip",
            "AIA-Materials-Dies-Irae-03.zip"
        ],
        "e6edd838deb0e9e9f4c2dfc6048e5f6d1feec35e55f6652d6b2f7299962b44b8",
        62829
    ],
    "Imperial": [
        [
            "AIA-Materials-Imperial-01.zip"
        ],
        "b821f47fe84bfcd62ff95720b33e87b705f7e8237524ca8def27f6fcdc360228",
        69147
    ],
    "Restoration": [
        [
            "AIA-Materials-Restoration-01.zip"
        ],
        "b33fc1e0bd60532bb0b27b32448c4c239395f8746e0079790f92c850c378c0ee",
        24176
    ],
    "Vandea": [
        [
            "AIA-Materials-Vandea-01.zip"
        ],
        "5bca9ae3159c5301bfaee833b644c53fbbc6a6337b09d9ffd67e36bc3a020a10",
        6373
    ],
    "Bind": [
        [
            "AIA-Materials-Bind-01.zip"
        ],
        "d6219874e22200948ff7ca73a8a85a56edd0f9226c8173bdbf56fa80c57befc2",
        145073
    ],
    "Pilot": [
        [
            "AIA-Materials-Pilot-01.zip"
        ],
        "ce0d3faff193ae1296ffde4adf7350cf7d00e0e927750ab206277eb2eb8734c6",
        198923
    ],
    "Upscales": [
        [
            "AIA-Materials-Upscales-01.zip"
        ],
        "0057d7507a53844d1f0f79ada4b660b9740f19d464d7e38464958aa3a2215f82",
        234504
    ],
    "Castigator": [
        [
            "AIA-Materials-Castigator-01.zip",
            "AIA-Materials-Castigator-02.zip"
        ],
        "fc50785554c0582f11463678ab4838c501909b9df72bbd6318a17b86fc54c51f",
        68755
    ]
}
FIELDS = ["Path","Volume","StoredPath","Bytes","SHA256","Width","Height","Mode"]


def check(condition, reason):
    if not condition:
        raise ValueError(reason)


def safe(name):
    check(name.startswith("AIA/") and len(name) < 226, "Unexpected path")
    for part in name.split("/"):
        check(part not in ("", ".", "..") and re.fullmatch(r"[^\\:\x00-\x1f*?<>\"|]+", part)
              and part[-1] not in " ." and not PureWindowsPath(part).is_reserved(), "Unsafe path")


def project(name, opened):
    names, pin, size = INDEX[name]
    index = "Materials/" + name + "/files.tsv"
    raw = None
    for volume in names:
        z = opened[volume]
        check(len(z.namelist()) == len(set(s.casefold() for s in z.namelist())), "Duplicate entry")
        info = z.getinfo(index)
        check(info.file_size == size and not info.flag_bits & 1, "Unexpected index size")
        raw = z.read(info)
        check(hashlib.sha256(raw).hexdigest() == pin, "Wrong index in " + volume)
    reader = csv.DictReader(io.StringIO(raw.decode("utf8")), delimiter="\t")
    rows = list(reader)
    check(rows and reader.fieldnames == FIELDS, "Wrong index columns")
    seen = {}
    sources = {}
    for r in rows:
        safe(r["Path"])
        safe(r["StoredPath"])
        k = r["Path"].casefold()
        check(k not in seen and r["Volume"] in opened, "Duplicate destination or unknown volume")
        seen[k] = r["Path"]
        key = r["Volume"], r["StoredPath"]
        v = int(r["Bytes"]), r["SHA256"]
        check(0 < v[0] <= 1_900_000_000 and re.fullmatch("[0-9a-f]{64}", v[1]), "Invalid file record")
        check(sources.setdefault(key, v) == v, "Inconsistent alias")
    for (volume, stored), (size, _) in sources.items():
        entry = opened[volume].getinfo(stored)
        check(entry.file_size == size and not entry.flag_bits & 1 and entry.external_attr >> 16 == 0o100644,
              "Unexpected entry type or length for " + stored)
    return rows


def write_one(source, dest, r):
    h = hashlib.sha256()
    total = 0
    with source:
        with dest.open("xb") as out:
            while chunk := source.read(1024 * 1024):
                total += len(chunk)
                check(total <= int(r["Bytes"]), "Oversized entry")
                h.update(chunk)
                out.write(chunk)
    check(total == int(r["Bytes"]) and h.hexdigest() == r["SHA256"], "Damaged " + r["Path"])


def restore(name, folder, out):
    check(out.name and not out.exists() and not out.is_symlink(), "Choose a new output folder")
    out.parent.mkdir(parents=True, exist_ok=True)
    with ExitStack() as stack:
        opened = {v: stack.enter_context(zipfile.ZipFile(folder / v)) for v in INDEX[name][0]}
        rows = project(name, opened)
        with tempfile.TemporaryDirectory(dir=out.parent, prefix=".materials-") as temp:
            root = Path(temp) / "project"
            cache = {}
            for r in rows:
                target = root / r["Path"]
                target.parent.mkdir(parents=True, exist_ok=True)
                pin = r["SHA256"]
                if pin in cache:
                    stream = cache[pin].open("rb")
                else:
                    stream = opened[r["Volume"]].open(r["StoredPath"])
                write_one(stream, target, r)
                cache[pin] = target
            check(not out.exists() and not out.is_symlink(), "Destination already exists")
            root.rename(out)
        return len(rows), len(cache), sum(int(r["Bytes"]) for r in rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("project", nargs="?", choices=sorted(INDEX))
    parser.add_argument("--archives", type=Path, default=Path.cwd())
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    if args.project is None:
        for name, (volumes, _, _) in INDEX.items():
            print(name, *volumes, sep="\t")
        return
    if not args.out:
        parser.error("--out must name a new directory")
    try:
        count, distinct, size = restore(args.project, args.archives, args.out)
    except (OSError, ValueError, KeyError, RuntimeError, EOFError, zipfile.BadZipFile) as e:
        parser.exit(1, "Restore stopped. " + str(e) + "\n")
    print(f"Verified {count} files ({distinct} distinct, {size:,} bytes) in {args.out}")


if __name__ == "__main__":
    main()
