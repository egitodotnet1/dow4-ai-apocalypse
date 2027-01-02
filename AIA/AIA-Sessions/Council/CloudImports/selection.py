# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Pin entities to exact animators. Display aliases are never donor searches."""
from __future__ import annotations

from dataclasses import dataclass
from pathlib import PurePosixPath
import re

from sources import (Problem, animator, fingerprint, identifier, key, load_json,
                     require, sha, virtual)


def alias(value):
    require(isinstance(value, str) and re.fullmatch(r"[A-Za-z0-9 _-]+", value),
            f"invalid unit selector {value!r}")
    return re.sub(r"[-_ ]+", "_", value.strip().casefold())


def profile(path, targets=()):
    config = load_json(path)
    require(set(config) == {"source", "units"} and isinstance(config["source"], str)
            and config["source"] and isinstance(config["units"], list) and config["units"],
            "expected a source description and a nonempty list of units")
    names = {}
    ids = set()
    for unit in config["units"]:
        required = {"id", "aliases", "entity", "animator", "pairs"}
        require(required <= unit.keys() <= required | {"shared_animator", "clips", "require_clips"},
                f"unexpected unit fields: {list(unit)}")
        ident = identifier(unit["id"])
        require(ident not in ids and ident not in {"notices", "source"}, f"duplicate/reserved id {ident}")
        ids.add(ident)
        require(isinstance(unit["aliases"], list), "aliases must be a list")
        for name in [ident, *unit["aliases"]]:
            token = alias(name)
            require(token and token not in names, f"unit alias collision: {name!r}")
            names[token] = ident
        entity = virtual(unit["entity"])
        model = animator(unit["animator"])
        require(re.fullmatch(r"attrib/ebps/races/[^/]+/(?:[^/]+/)+" + re.escape(ident) + r"\.lua", entity)
                and re.fullmatch(r"art/ebps/races/[^/]+/(?:[^/]+/)+[^/]+", model)
                and entity.split("/")[3] == model.split("/")[3], f"bad entity/animator mapping for {ident}")
        unit["entity"] = entity
        unit["animator"] = model
        require(isinstance(unit["pairs"], list) and unit["pairs"], f"{ident}: missing pair fingerprints")
        mods = set()
        for pair in unit["pairs"]:
            require(set(pair) == {"mod", "whm", "whe"} and isinstance(pair["mod"], str)
                    and pair["mod"] and pair["mod"] not in mods, f"invalid mod pair for {ident}")
            mods.add(pair["mod"])
            for ext in ("whm", "whe"):
                size, crc = pair[ext]
                require(type(size) is int and size > 0 and re.fullmatch("[0-9a-fA-F]{8}", crc),
                        f"invalid {ext} fingerprint for {ident}")
                pair[ext] = [size, crc.upper()]
        clips = unit.get("clips", {})
        require(isinstance(clips, dict) and len({k.casefold() for k in clips}) == len(clips),
                f"invalid clip mappings for {ident}")
        for name, src in clips.items():
            require(name and set(src) == {"model", "clip"} and src["clip"]
                    and isinstance(src["clip"], str) and key(src["model"]).endswith(".whm"),
                    f"invalid external clip {name!r}")
        wanted = unit.get("require_clips", [])
        require(isinstance(wanted, list) and all(isinstance(v, str) and v for v in wanted),
                f"invalid list of required clips for {ident}")
    selected = set()
    for target in targets:
        name = alias(target.casefold().removesuffix(".lua"))
        require(name in names, f"unknown unit {target!r}. Choices: {', '.join(sorted(ids))}")
        selected.add(names[name])
    units = [u for u in config["units"] if not selected or u["id"] in selected]
    return config["source"], units


def validate_entity(data, unit):
    """Only inspect direct literal assignments via the existing non-executing Lua parser."""
    try:
        from ua_attrib import parse_text
    except ImportError as exc:
        raise Problem("entity Lua validation needs AIA ua_attrib.py. Use --tools.") from exc
    try:
        text = data.decode("utf-8-sig")
    except UnicodeDecodeError:
        text = data.decode("latin-1")
    assignment = None
    for stmt in parse_text(text):
        if stmt[0] == "assign" and stmt[1] == ("GameData", [("lit", "entity_blueprint_ext"),
                                                            ("lit", "animator")]):
            assignment = stmt[2]
    if assignment is None:
        return "no direct assignment (inheritance not evaluated)"
    require(assignment[0] == "lit" and isinstance(assignment[1], str),
            "unsupported nonliteral animator assignment")
    found = animator(assignment[1])
    require(found == unit["animator"], f"entity animator {found!r} disagrees with source record")
    return "direct Lua assignment matched"


@dataclass
class Picked:
    entry: object
    data: bytes
    shadowed: list

    def info(self):
        return {**self.entry.location(), "virtual_path": self.entry.path,
                "crc32": fingerprint(self.data)[1], "sha256": sha(self.data),
                "shadowed": self.shadowed}


def record_matches(unit, actual, require_active=False):
    """Match the tuple atomically. A valid WHM never excuses an unrelated WHE."""
    matches = [i for i, pair in enumerate(unit["pairs"])
               if all(pair[ext] == actual[ext] for ext in ("whm", "whe"))]
    require(len(matches) == 1, f"wrong, mixed or ambiguous pair: got {actual}, expected {unit['pairs']}")
    rank = matches[0]
    require(not require_active or rank == 0, "only the fallback pair was supplied")
    return rank


def select(catalog, unit, report, require_active=False):
    model = unit["animator"]
    report.update(id=unit["id"], entity=unit["entity"], animator=model,
                  expected_pairs=unit["pairs"], files={}, entity_check="source record only (Lua absent)")
    if "shared_animator" in unit:
        report["shared_animator"] = unit["shared_animator"]
    paths = [model + "." + ext for ext in ("whm", "whe")]
    listed = [x for p in paths for x in catalog.listed.get(p, ())]
    if listed:
        report["inventory_records"] = listed
    flat = [PurePosixPath(p).name for p in paths]
    full_hit = any(p in catalog.entries for p in paths)
    flat_hit = any(p in catalog.entries for p in flat)
    require(not (full_hit and flat_hit), f"both flat and rooted candidates exist for {model}")
    wanted = flat if flat_hit else paths
    missing = [p for p in wanted if p not in catalog.entries]
    if missing:
        stem = PurePosixPath(model).name
        similar = [p for p in sorted(catalog.entries) if p.endswith((".whm", ".whe"))
                   and stem in PurePosixPath(p).name and p not in wanted]
        if similar:
            report["other_paths_not_selected"] = similar[:12]
        for p in wanted:
            if p in catalog.entries:
                report["files"][p[-3:]] = {"candidates": [e.location() for e in catalog.choices([p])]}
        raise Problem(f"missing {' and '.join(missing)}" + (" (inventory is not payload)" if listed else ""))
    selected = {}
    for p in wanted:
        entry, shadowed = catalog.pick([p])
        choice = Picked(entry, entry.read(), shadowed)
        selected[p[-3:]] = choice
        report["files"][p[-3:]] = choice.info()
    actual = {ext: fingerprint(choice.data) for ext, choice in selected.items()}
    rank = record_matches(unit, actual, require_active)
    pair = unit["pairs"][rank]
    for item in selected.values():
        require(not item.entry.mod or item.entry.mod == pair["mod"],
                f"{item.entry.member} is in the wrong mod root for {pair['mod']}")
    # An arbitrary label cannot silently opt a verified lower-priority pair into first place.
    if rank:
        for ext, item in selected.items():
            for candidate in item.shadowed:
                require(not any(p[ext][0] == candidate["bytes"] for p in unit["pairs"][:rank]),
                        "possible active pair hidden by a generic layer. Identify it with --ua")
    report.update(variant=pair["mod"], fallback=bool(rank))
    entity, others = catalog.pick([unit["entity"]], optional=True)
    if entity:
        data = entity.read()
        selected["entity"] = Picked(entity, data, others)
        report["files"]["entity"] = selected["entity"].info()
        report["entity_check"] = validate_entity(data, unit)
    return selected


def detect_aliases(rows):
    """Preserve entity identity, even when two authoritative records share one animator."""
    by_digest = {}
    for row in rows:
        model = row.get("files", {}).get("whm", {})
        if row["status"] != "failed" and "sha256" in model:
            by_digest.setdefault(model["sha256"], []).append(row)
    for matches in by_digest.values():
        if len(matches) < 2:
            continue
        shared = len({r["animator"] for r in matches}) == 1 and any(r.get("shared_animator") for r in matches)
        for row in matches:
            row["same_mesh_as"] = [r["id"] for r in matches if r is not row]
            if not shared:
                row.update(status="failed", error="undeclared identical WHM across entities")
