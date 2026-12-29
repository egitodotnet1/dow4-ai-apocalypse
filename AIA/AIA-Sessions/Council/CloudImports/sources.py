# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Read-only, case-insensitive data layers. No archive is extracted wholesale."""
from __future__ import annotations

import csv
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import struct
import unicodedata
import zipfile
import zlib
from collections import Counter, defaultdict
from contextlib import ExitStack
from dataclasses import dataclass

MIB = 1024 * 1024
MEMBER_LIMIT = 128 * MIB
UNIT_LIMIT = 512 * MIB
UA = "UltimateApocalypse_18955a_hotfix2"
TYR = "Tyranids_Art"
MODS = {UA.casefold(): UA, TYR.casefold(): TYR}
PRIORITY = {UA: 0, TYR: 1, None: 2}
RESERVED = re.compile(r"(?:con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³]|conin\$|conout\$)(?:\..*)?$", re.I)
SUFFIXES = (".whm", ".whe", ".rsh", ".wtp", ".dds", ".tga", ".png", ".lua")
NOTICE = re.compile(r"(?:licen[cs]e|credits?|copying|copyright|third-party-notices|game-sources|notice)s?(?:[._-].*)?", re.I)


class Problem(ValueError):
    """A selection, input, or verification failure that must stay visible in the report."""


def require(condition, reason):
    if not condition:
        raise Problem(reason)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def fingerprint(data):
    return [len(data), f"{zlib.crc32(data):08X}"]


def dump(path, value):
    path.write_text(json.dumps(value, indent=2, sort_keys=True, ensure_ascii=False,
                               allow_nan=False) + "\n", encoding="utf-8", newline="\n")


def unique_dict(items):
    result = {}
    for key, value in items:
        require(key not in result, f"duplicate JSON key {key!r}")
        result[key] = value
    return result


def load_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_dict)


def identifier(name):
    require(isinstance(name, str) and re.fullmatch(r"[a-z0-9][a-z0-9_-]{0,79}", name)
            and not RESERVED.fullmatch(name), f"unsafe identifier {name!r}")
    return name


def safe(name):
    """Validate BOTH separator conventions before doing any root stripping or joining."""
    require(isinstance(name, str) and 0 < len(name) <= 2048, "missing or oversized member name")
    parts = name.replace("\\", "/").split("/")
    for part in parts:
        require(part and part not in (".", "..") and part[-1] not in " ."
                and not RESERVED.fullmatch(part) and len(part.encode("utf-8")) <= 255
                and not re.search(r'[\x00-\x1f\x7f<>:"|?*]', part),
                f"unsafe member path {name!r}")
    return "/".join(parts)


def key(name):
    return unicodedata.normalize("NFC", safe(name)).casefold()


def check_path(path):
    """Reject redirects including Windows junctions. Caller paths may be absolute."""
    path = Path(os.path.abspath(path))
    for p in (path, *path.parents):
        try:
            st = p.lstat()
        except FileNotFoundError:
            continue
        require(not stat.S_ISLNK(st.st_mode)
                and not getattr(st, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT,
                f"symlink or junction rejected: {p.name}")
    return path


def file_bytes(path, limit=MEMBER_LIMIT):
    path = check_path(path)
    require(path.is_file(), f"missing file: {path.name}")
    size = path.stat().st_size
    require(size <= limit, f"oversized file: {path.name}")
    with path.open("rb") as stream:
        data = stream.read(size + 1)
    require(len(data) == size, f"file changed while reading: {path.name}")
    return data


def virtual(member):
    """Accept roots at the mod, Data, or Art level, including handoff wrapper folders."""
    parts = key(member).split("/")
    for i, component in enumerate(parts[:-1]):
        if component == "data" and parts[i + 1] in ("art", "attrib"):
            return "/".join(parts[i + 1:])
    if parts[0] == "data":
        parts.pop(0)
    return "/".join(parts)


def animator(name):
    name = virtual(name)
    if name.startswith("races/"):
        name = "art/ebps/" + name
    elif name.startswith("ebps/"):
        name = "art/" + name
    return name.removesuffix(".whm").removesuffix(".whe")


def inferred_mod(parts):
    mods = {MODS[p.casefold()] for p in parts if p.casefold() in MODS}
    require(len(mods) < 2, "ambiguous mod prefix")
    return next(iter(mods), None)


def loose_prefix(root):
    if root.name.casefold() == "data":
        return ""
    parts = [p.casefold() for p in root.parts]
    for i in reversed(range(len(parts))):
        if parts[i] in ("art", "attrib") and (i == len(parts) - 1 or
                                             i > 0 and parts[i - 1] == "data" or
                                             parts[i + 1] in ("ebps", "fx", "environment", "textures")):
            return "/".join(parts[i:]) + "/"
    return ""


def walk_files(root):
    def fail(err):
        raise err
    for folder, subdirs, filenames in os.walk(root, onerror=fail):
        subdirs.sort()
        for name in subdirs:
            check_path(Path(folder) / name)
        for name in sorted(filenames):
            absolute = Path(folder) / name
            require(not absolute.is_symlink() and absolute.is_file(),
                    f"non-regular file in source: {name}")
            relative = absolute.relative_to(root).as_posix()
            require("\\" not in relative, f"ambiguous loose file {relative!r}")
            yield relative, absolute


def sga_payload(sga, entry):
    """Use the project's SGA index/CRC with a hard output bound for zlib members."""
    pos = sga.data_offset + entry.offset
    end = sga.file_size if sga.major == 2 else sga.dh_offset
    require(entry.offset >= sga.pre and pos + entry.stored <= end
            and entry.stored <= MEMBER_LIMIT + MIB, "invalid SGA data range")
    require(sga.major != 2 or entry.flags in (0, 0x10, 0x20), "unsupported SGA flags")
    packed = bool(entry.flags) if sga.major == 2 else entry.stored != entry.size
    if not packed:
        require(entry.stored == entry.size, "bad stored SGA length")
        return sga.read(entry, check=True)
    sga.f.seek(pos)
    raw = sga.f.read(entry.stored)
    decoder = zlib.decompressobj()
    data = decoder.decompress(raw, entry.size + 1)
    require(len(raw) == entry.stored and len(data) == entry.size
            and decoder.eof and not decoder.unused_data and not decoder.unconsumed_tail,
            "invalid or oversized SGA zlib payload")
    require(zlib.crc32(data) == sga.crc_stored(entry), "SGA CRC-32 mismatch")
    return data


@dataclass
class Entry:
    layer: str
    rank: int
    mod: str | None
    path: str
    member: str
    size: int
    reader: object
    expected_sha: str | None = None

    def location(self):
        return {"layer": self.layer, "member": self.member, "bytes": self.size, "mod_root": self.mod}

    def read(self):
        require(0 < self.size <= MEMBER_LIMIT, f"empty or oversized member: {self.member}")
        try:
            data = self.reader()
        except Exception as exc:
            raise Problem(f"cannot read {self.layer}/{self.member}: {exc}") from exc
        require(len(data) == self.size, f"size mismatch: {self.member}")
        if self.expected_sha is not None:
            require(sha(data) == self.expected_sha, f"inventory SHA-256 mismatch: {self.member}")
        return data


class Catalog(ExitStack):
    """Only directory entries, ZIP central directories and SGA tables are read at mount."""
    def __init__(self):
        super().__init__()
        self.layers = {}
        self.entries = defaultdict(list)
        self.index = {}
        self.listed = defaultdict(list)
        self.inventories = []
        self.notices = defaultdict(list)
        self.roots = []

    def add_index(self, path):
        path = check_path(path)
        require(path.is_file(), f"missing inventory: {path.name}")
        counts = Counter()
        with path.open(encoding="utf-8-sig", newline="") as f:
            rows = csv.DictReader(f, delimiter="\t")
            require(rows.fieldnames == ["Archive", "Path", "Bytes", "SHA256"],
                    "index must be a handoff TSV with Archive, Path, Bytes, SHA256")
            for row in rows:
                archive = key(row["Archive"])
                require("/" not in archive and archive.endswith(".zip"), "invalid inventory archive")
                name = safe(row["Path"])
                size = int(row["Bytes"])
                digest = row["SHA256"].lower()
                require(size >= 0 and re.fullmatch("[0-9a-f]{64}", digest), "invalid inventory row")
                records = self.index.setdefault(archive, {})
                require(name not in records, f"duplicate inventory member {archive}/{name}")
                records[name] = (size, digest)
                counts["rows"] += 1
                if name.lower().endswith((".whm", ".whe", ".sga")):
                    counts[name[-3:].lower()] += 1
                    self.listed[virtual(name)].append({"archive": archive, "member": name,
                                                       "bytes": size, "sha256": digest})
        self.inventories.append({"file": path.name, **counts})

    def mount(self, label, path, prefix="", mod=None, credit=None):
        identifier(label)
        require(label not in self.layers, f"duplicate layer {label}")
        path = check_path(path)
        require(path.exists(), f"missing layer {label}: {path.name}")
        prefix = key(prefix) + "/" if prefix else ""
        detected = inferred_mod(path.parts)
        require(not (mod and detected and detected != mod), f"{label} points into {detected}")
        mod = mod or detected
        rank = len(self.layers)
        kind = "loose" if path.is_dir() else path.suffix.lower()[1:]
        require(kind in ("loose", "zip", "sga"), f"{label}: use a loose folder, ZIP or SGA")
        summary = {"id": label, "root": path.name, "kind": kind, "mod_root": mod,
                   "prefix": prefix, "credit": credit, "members": 0, "indexed": 0}
        self.layers[label] = summary
        self.roots.append(path)
        manifest = self.index.get(key(path.name)) if kind == "zip" else None
        base = loose_prefix(path) if kind == "loose" and not prefix else ""

        def add(member, size, reader, drive=""):
            member = safe(member)
            if prefix and not key(member).startswith(prefix):
                return
            summary["members"] += 1
            rel = member.split("/", prefix.count("/"))[-1] if prefix else member
            is_notice = bool(NOTICE.fullmatch(rel.split("/")[-1]))
            if not is_notice and not rel.lower().endswith(SUFFIXES):
                return
            if rel.lower().endswith(".lua") and "ebps" not in rel.lower() and "/" in rel:
                return
            inferred = inferred_mod(member.split("/")[:-1])
            require(not (mod and inferred and inferred != mod), f"conflicting mod root in {member}")
            expected = None
            if manifest is not None and not is_notice:
                require(member in manifest, f"{label}: unlisted member {member}")
                expected_size, expected = manifest[member]
                require(size == expected_size, f"{label}: inventory size mismatch: {member}")
            path_key = virtual(base + rel)
            shown = f"{drive}/{member}" if drive else member
            entry = Entry(label, rank, mod or inferred, path_key, shown, size, reader, expected)
            if is_notice:
                self.notices[label].append(entry)
            else:
                self.entries[path_key].append(entry)
                summary["indexed"] += 1

        if kind == "loose":
            for member, file in walk_files(path):
                add(member, file.stat().st_size, lambda file=file: file_bytes(file))
        elif kind == "zip":
            zf = self.enter_context(zipfile.ZipFile(path))
            summary["has_inventory"] = manifest is not None
            def read_zip(zi):
                require(zi.compress_type in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED),
                        "only stored and deflated ZIP members are supported")
                require(zi.compress_size <= MEMBER_LIMIT + MIB, "oversized compressed ZIP member")
                with zf.open(zi, "r") as handle:
                    return handle.read(zi.file_size + 1)

            for zi in zf.infolist():
                require(zi.orig_filename == zi.filename or os.name == "nt" and
                        zi.orig_filename.replace("\\", "/") == zi.filename, "truncated ZIP member name")
                mode = stat.S_IFMT(zi.external_attr >> 16)
                require(mode in (0, stat.S_IFREG, stat.S_IFDIR), f"unsafe ZIP member {zi.filename}")
                if zi.is_dir():
                    safe(zi.filename[:-1])
                    continue
                require(not zi.flag_bits & 1, "encrypted ZIP is unsupported")
                add(zi.filename, zi.file_size, lambda zi=zi: read_zip(zi))
        else:
            try:
                import sga_read
            except ImportError as exc:
                raise Problem("SGA sources need the AIA sga_read.py reader. Use --tools.") from exc
            with path.open("rb") as f:
                header = f.read(0xBC)
            require(len(header) >= 0xB4 and header[:8] == b"_ARCHIVE"
                    and 24 <= struct.unpack_from("<I", header, 0xAC)[0] <= 32 * MIB,
                    f"{label}: invalid or oversized SGA header")
            archive = self.enter_context(sga_read.Sga(str(path)))
            require(not archive.problems, f"{label}: inconsistent SGA index {archive.problems[:3]}")
            require(archive.major != 2 or archive.data_offset >= archive.dh_offset + archive.dh_size,
                    "SGA data overlaps its header")
            summary["version"] = f"{archive.major}.{archive.minor}"
            for e in archive.entries:
                drive = safe(e.alias or "data")
                require("/" not in drive, "invalid SGA drive")
                safe(e.path)
                if drive.casefold() == "data":
                    add(e.path, e.size, lambda e=e: sga_payload(archive, e), drive)
        require(not prefix or summary["members"], f"{label}: prefix did not match any members")
        self.notices[label].sort(key=lambda e: e.member)

    def choices(self, paths):
        """Mod priority, declared layer order, then suffix preference. Never list order."""
        result = [(e, i) for i, p in enumerate(paths) for e in self.entries.get(key(p), ())]
        result.sort(key=lambda item: (PRIORITY[item[0].mod], item[0].rank, item[1], item[0].member))
        return [e for e, _ in result]

    def pick(self, paths, *, optional=False):
        matches = self.choices(paths)
        if not matches:
            if optional:
                return None, []
            raise Problem(f"missing source: {' or '.join(paths)}")
        best = matches[0]
        duplicates = [e for e in matches if (e.mod, e.layer, e.path) == (best.mod, best.layer, best.path)]
        require(len(duplicates) == 1, f"collision at {best.path}: {[e.member for e in duplicates]}")
        return best, [m.location() for m in matches[1:]]


class Staging:
    """One immutable selection per virtual path, always written below a fresh private unit."""
    def __init__(self, catalog, root):
        self.catalog, self.root = catalog, root
        self.files = {}
        self.total = 0

    def put(self, entry, role, shadowed=(), data=None):
        filename = key(entry.path)
        output = self.root / "source" / filename
        if filename in self.files:
            record = self.files[filename]
            require((record["layer"], record["member"]) == (entry.layer, entry.member),
                    f"conflicting selections: {filename}")
            if role not in record["roles"]:
                record["roles"].append(role)
            return output
        self.total += entry.size
        require(self.total <= UNIT_LIMIT, "unit exceeds expanded byte budget")
        data = entry.read() if data is None else data
        output.parent.mkdir(parents=True, exist_ok=True)
        with output.open("xb") as f:
            f.write(data)
        self.files[filename] = {**entry.location(), "sha256": sha(data), "crc32": fingerprint(data)[1],
                                "roles": [role], "shadowed": list(shadowed),
                                "inventory_verified": entry.expected_sha is not None}
        return output

    def get(self, paths, role, *, optional=False):
        entry, others = self.catalog.pick(paths, optional=optional)
        if entry is None:
            return None
        return self.put(entry, role, others)
