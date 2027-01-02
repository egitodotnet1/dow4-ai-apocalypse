# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Read a selective restore, corroborate copies and trace all requested asset dependencies."""
from __future__ import annotations

import copy
import csv
from pathlib import Path
import re
import tempfile

from selection import Picked, profile, record_matches, validate_entity
from sources import (Catalog, Problem, Staging, animator, check_path, file_bytes, fingerprint, key,
                     load_json, require, safe, sha, virtual)

WAVE_SHA = "c4e1d461443e5ce929d340699d98683ea4b935ed03032cb3c32354e66382dd20"
FALCON = "art/ebps/races/eldar/troops/falcon_grav_tank.whm"
FALCON_SHA = "1d9ba8be7b4c3b9f1d01230aa496ae41ec9be7ba80d3fdc2482b9a5e9d36e2b0"
FACTIONS = {"eldar": "Eldar", "tyranids": "Tyranids"}
EXTS = ("whm", "whe")
BRANCHES = ("Models", "Animations", "Materials", "UI")
LAYERS = {f"{f}_{branch.lower()}": f"AIA/Factions/{title}/{branch}"
          for f, title in FACTIONS.items() for branch in BRANCHES}


def rows(path):
    """Only paths are keys. No basename matches, no manifest values are opened as files."""
    path = check_path(path)
    require(path.is_file() and path.stat().st_size <= 128 * 1024 * 1024, "missing or oversized hash manifest")
    if path.suffix.lower() == ".json":
        data = load_json(path)
        if isinstance(data, dict) and "files" in data:
            data = data["files"]
        if isinstance(data, dict):
            yield from data.items()
        else:
            require(isinstance(data, list), "expected JSON path map or list")
            for row in data:
                row = fields(row)
                yield row["path"], row
    else:
        with path.open(encoding="utf-8-sig", newline="") as handle:
            if path.suffix.lower() == ".tsv":
                reader = csv.DictReader(handle, delimiter="\t")
                names = [n.lower() for n in reader.fieldnames or []]
                require(names.count("path") == names.count("sha256") == 1, "TSV needs Path and SHA256")
                for row in reader:
                    row = fields(row)
                    yield row["path"], row
            else:
                for num, line in enumerate(handle, 1):
                    if line.strip() and not line.startswith("#"):
                        match = re.fullmatch(r"([a-fA-F0-9]{64}) [ *](.+)", line.rstrip("\r\n"))
                        require(match, f"bad SHA256SUMS line {num}")
                        yield match[2], match[1]


def fields(row):
    require(isinstance(row, dict) and all(isinstance(k, str) for k in row), "invalid manifest record")
    lowered = {k.lower(): v for k, v in row.items()}
    require(len(lowered) == len(row), "ambiguous manifest columns")
    return lowered


def pins(files):
    result = {}
    for file in files:
        for path, raw in rows(file):
            name = key(path)
            if name.startswith(("factions/", "shared/")):
                name = "aia/" + name
            record = {"sha256": raw} if isinstance(raw, str) else fields(raw)
            digest = record.get("sha256")
            require(isinstance(digest, str) and re.fullmatch("[a-fA-F0-9]{64}", digest),
                    f"invalid SHA-256 for {name}")
            values = {"sha256": digest.lower()}
            if "bytes" in record:
                require(re.fullmatch("[0-9]+", str(record["bytes"])), f"invalid byte count for {name}")
                values["bytes"] = int(record["bytes"])
            if "crc32" in record:
                crc = record["crc32"]
                require(isinstance(crc, str) and re.fullmatch("[a-fA-F0-9]{8}", crc),
                        f"invalid CRC32 for {name}")
                values["crc32"] = crc.upper()
            current = result.setdefault(name, {})
            for k, value in values.items():
                require(current.setdefault(k, value) == value, f"conflicting {k} records for {name}")
    return result


def subdir(path, *parts):
    for part in parts:
        if path is None:
            return None
        candidates = [p for p in path.iterdir() if p.name.casefold() == part.casefold()]
        require(len(candidates) <= 1, f"ambiguous directory {part}")
        if not candidates:
            return None
        path = check_path(candidates[0])
        require(path.is_dir(), f"{part} is not a directory")
    return path


def relative(layer, member):
    if layer in LAYERS:
        return LAYERS[layer] + "/" + member
    if layer == "shared":
        return "AIA/Shared/" + member
    return f"{layer}/{member}"


def location(entry):
    return relative(entry.layer, entry.member)


def describe(blob):
    size, crc = fingerprint(blob)
    return {"bytes": size, "crc32": crc, "sha256": sha(blob)}


class Restore(Catalog):
    """Corroborate each selected logical file across layers before staging a private copy."""
    def __init__(self, trusted, fixture=False):
        super().__init__()
        self.pins, self.fixture = trusted, fixture

    def mount_restore(self, args, faction):
        root = check_path(args.root)
        require(root.is_dir(), "missing restore root")
        aia = root if root.name.lower() == "aia" else subdir(root, "AIA")
        require(aia, "expected a restore root with an AIA directory")
        for branch in BRANCHES:
            folder = subdir(aia, "Factions", FACTIONS[faction], branch)
            if folder:
                self.mount(f"{faction}_{branch.lower()}", folder)
        shared = subdir(aia, "Shared")
        if shared:
            self.mount("shared", shared)
        for i, path in enumerate(args.extra):
            self.mount(f"extra{i}", path)

    def proof(self, entry, meta):
        names = [key(location(entry))]
        if entry.mod:
            names.append(key(entry.mod + "/data/" + entry.path))
        expected = [self.pins[k] for k in names if k in self.pins]
        if entry.path == FALCON and not self.fixture:
            expected.append({"sha256": FALCON_SHA})
        for record in expected:
            for k, value in record.items():
                label = "SHA-256" if k == "sha256" else k
                require(meta[k] == value, f"{label} mismatch: {location(entry)}")
        return bool(expected)

    def compare(self, first, data, copies):
        meta = describe(data)
        pinned = self.proof(first, meta)
        for other in copies:
            if first is other:
                continue
            require(other.size == len(data) and sha(other.read()) == meta["sha256"],
                    f"duplicate disagreement: {location(first)} vs {location(other)}")
            self.proof(other, meta)
        return pinned

    def pick(self, paths, *, optional=False):
        candidates = self.choices(paths)
        if not candidates:
            if optional:
                return None, []
            raise Problem(f"missing dependency: {' or '.join(paths)}")
        chosen = candidates[0]
        copies = [e for e in candidates if e.path == chosen.path]
        if len(copies) > 1 or self.pins or chosen.path == FALCON:
            data = chosen.read()
            self.compare(chosen, data, copies)
            # Staging reads again. Bind that read to the very bytes we compared.
            chosen.expected_sha = sha(data)
        return chosen, [e.location() for e in candidates[1:]]


def active_pair(cat, unit, faction, report, colocated=False):
    """Only a correct faction, module, virtual folder and paired revision can satisfy a restore."""
    expected, *fallbacks = unit["pairs"]
    report["files"] = {}
    selected, actual = {}, {}
    alternatives = {pair["mod"]: {} for pair in fallbacks}
    for ext in EXTS:
        virtual_path = unit["animator"] + "." + ext
        member = expected["mod"] + "/data/" + virtual_path
        layer = faction + ("_models" if ext == "whm" else "_animations")
        rec = report["files"][ext] = {"path": relative(layer, member)}
        candidates = cat.choices([virtual_path])
        winners = [e for e in candidates if e.layer == layer and key(e.member) == key(member)]
        if not winners and colocated and ext == "whe":
            winners = [e for e in candidates if e.layer == faction + "_models" and key(e.member) == key(member)]
        for e in candidates:
            if e.mod in alternatives:
                alternatives[e.mod].setdefault(ext, []).append(e)
        if not winners:
            report["issues"].append(f"missing_active_{ext}")
            if candidates:
                rec["other_locations"] = [location(e) for e in candidates]
            continue
        winner = winners[0]
        rec["path"] = location(winner)
        try:
            data = winner.read()
            rec.update(describe(data))
            actual[ext] = fingerprint(data)
            copies = [e for e in candidates if e.mod not in alternatives]
            if len(copies) > 1:
                rec["copies"] = [location(e) for e in copies if e is not winner]
            rec["pinned"] = cat.compare(winner, data, copies)
            selected[ext] = Picked(winner, data, [])
        except Exception as exc:
            report["issues"].append(str(exc))

    # This documented other module is a different revision, never a source of one half.
    for lower in fallbacks:
        sets = alternatives[lower["mod"]]
        if not sets:
            continue
        report["excluded_variant"] = lower["mod"]
        for ext in EXTS:
            copies = sets.get(ext)
            if not copies:
                report["issues"].append(f"incomplete excluded revision: missing {ext}")
                continue
            try:
                data = copies[0].read()
                require(fingerprint(data) == lower[ext], f"unrecognized excluded revision: {ext}")
                cat.compare(copies[0], data, copies)
            except Exception as exc:
                report["issues"].append(str(exc))

    if len(actual) == 2:
        try:
            record_matches(unit, actual, require_active=True)
        except Problem as exc:
            report["issues"].append(str(exc))
    if len(selected) != 2 or report["issues"]:
        report["pair"] = "rejected"
        return None
    unpinned = [ext for ext in EXTS if not report["files"][ext]["pinned"]]
    report["pair"] = "observed" if unpinned else "verified"
    if unpinned:
        report["issues"].append("trusted SHA-256 needed: " + ", ".join(unpinned))
    return selected


def helper_proof(rd, model, unit, report, stage):
    """Exclude one dependency in the audit only. Never drop a source mesh or edit a material."""
    if (unit["id"] != "tyranids_trygon" or report["pair"] != "verified"
            or unit["animator"] != "art/ebps/races/tyranids/troops/trygon"):
        return None
    matches = [(i, s) for i, s in enumerate(model.slices) if s.name.lower() == "trygon_head-ctrl"]
    if len(matches) != 1:
        return None
    i, s = matches[0]
    if (s.vtype != 37 or s.weights is not None or s.bidx is not None or s.skin_bones
            or s.rsv2 != 0 or len(s.pos) != 36 or s.uv.shape != (36, 2)
            or not rd.finite(s.uv) or not (s.uv == s.uv[0]).all()
            or len(s.groups) != 1):
        return None
    binding = rd.binding(model, s)
    if binding is not None:
        from target_profiles import KNOWN, TRYGON, control
        if tuple(report["files"][k]["sha256"] for k in EXTS) != KNOWN[TRYGON][1:]:
            return None
        if stage.catalog.choices(["08 - default" + e for e in (*rd.FORMATS, ".wtp", "_default.wtp")]):
            return None
        evidence = control(model, stage, rd.meshes(model), {(i, 0): binding})
        return {k: evidence[k] for k in ("slice", "name", "joint", "parent", "vertices", "shader")} | {
            "scope": "material-check-only", "whm_sha256": report["files"]["whm"]["sha256"],
            "vtype": s.vtype, "constant_uv": s.uv[0].tolist()}
    shader = s.groups[0]["texture"].lower()
    shaders = {k.lower(): v for k, v in model.textures.items()}
    if (shader != "08 - default" or shaders.get(shader, shader).lower() != shader
            or any(shaders.get(g["texture"].lower(), g["texture"]).lower() == shader
                   for other in model.slices if other is not s for g in other.groups)):
        return None
    return {"slice": i, "name": s.name, "vertices": len(s.pos), "vtype": s.vtype,
            "constant_uv": s.uv[0].tolist(), "shader": shader, "scope": "material-check-only",
            "whm_sha256": report["files"]["whm"]["sha256"]}


def material_checks(rd, model, stage, unit, report, args):
    dep = report["dependencies"]
    shaders = rd.checked_names(model.texture_order, "shader")
    control = helper_proof(rd, model, unit, report, stage)
    seen = set()
    for i, slc in enumerate(model.slices):
        for group in slc.groups:
            shader = group["texture"]
            name = shader.lower()
            if name in seen or not (len(group["idx"]) or group["extra"]):
                continue
            seen.add(name)
            try:
                ref = model.textures[shaders[name]] if name in shaders else shader
                path = virtual(ref)
                ext = next((e for e in rd.FORMATS if path.endswith(e)), "")
                stem = path.removesuffix(ext)
                colors = [path] if ext else [stem + e for e in rd.FORMATS]
                masks = [stem + "_default.wtp", stem + ".wtp"]
                albedo = stage.catalog.choices(colors)
                mask = stage.catalog.choices(masks)
                if not albedo and not mask and control and i == control["slice"]:
                    dep["excluded_helper"] = control
                    continue
                dep["materials"] += 1
                for kind, files, found, required in (("albedo", colors, albedo, True),
                                                      ("team_mask", masks, mask, args.require_masks)):
                    if not found:
                        dep["missing"].append({"kind": kind, "shader": shader, "any_of": files,
                                               "required": required})
                if not albedo:
                    if mask:
                        # A missing albedo must not hide a broken or conflicting mask.
                        p = stage.get(masks, "team_colour")
                        rd.chunky(p)
                        rd.whm_tex.read_wtp(str(p))
                    continue
                # Give the importer a view containing just this group. This preserves
                # its decoding rules and lets us continue reporting the other groups.
                view, part = copy.copy(model), copy.copy(slc)
                part.groups = [group]
                view.slices = [part]
                rd.textures(view, stage)
            except Exception as exc:
                report["issues"].append(f"material {shader!r}: {exc}")
    require(dep["materials"] > 0, "no renderable materials to verify")


def attach_whe(rd, bank, whe):
    """Accept both the original CloudImports bundle and its native WHE update."""
    if hasattr(bank, "include_whe"):
        bank.include_whe(whe)
        return bank.whe_refs
    refs = {}
    for group in rd.walk(whe.tree):
        if group["type"] + group["id"] != "FOLDANIM":
            continue
        children = [n for n in group["kids"] if n["type"] + n["id"] == "DATAXREF"]
        if not children:
            continue
        require(len(children) == 1 and group["ver"] == 3 and children[0]["ver"] == 1,
                "ambiguous or unsupported WHE DATAXREF")
        node = children[0]
        data = whe.b[node["off"]:node["end"]]
        stem, offset = rd.read_string(data, 0)
        clip, end = rd.read_string(data, offset)
        alias = group["name"] or node["name"] or clip
        target = animator(stem)
        require(end == len(data) and target.startswith("art/ebps/") and "#" not in stem
                and not stem.lower().endswith(".whe"), f"invalid provider {stem!r}")
        reference = (target + ".whm", clip)
        key_name = alias.lower()
        existing = bank.refs[bank.path].get(key_name)
        require(key_name not in refs and (not existing or existing[1] == reference),
                f"conflicting reference for {alias!r}")
        refs[key_name] = alias, reference
    bank.refs[bank.path].update(refs)
    return refs


def clip_checks(rd, model, whe, stage, unit, report, adapter=None):
    dep = report["dependencies"]

    class Trace(rd.ClipBank):
        def resolve(self, model_path, name, chain=()):
            self.last = model_path, name
            return super().resolve(model_path, name, chain)

    bank = Trace(model, unit["animator"] + ".whm", stage, unit)
    if adapter:
        bank.adapter = adapter
    refs = attach_whe(rd, bank, whe)
    dep["whe_xrefs"] = len(refs)
    motions = {}
    try:
        motions = rd.read_motions(whe)
    except Exception as exc:
        report["issues"].append(f"WHE motions: {exc}")
    names = [*model.anims, *(x[0] for x in bank.refs[bank.path].values()),
             *(x[0] for x in bank.config.values()), *unit.get("require_clips", []),
             *(a for values in motions.values() for a in values)]
    seen = set()
    for alias in names:
        if alias.lower() in seen:
            continue
        seen.add(alias.lower())
        try:
            bank.add(alias)
        except Exception as exc:
            provider, clip = bank.last
            reason = str(exc)
            missing = not stage.catalog.choices([provider])
            if missing or "unresolved clip" in reason:
                dep["missing"].append({"kind": "external_animation" if missing else "animation_clip",
                                       "alias": alias, "model": provider, "clip": clip, "required": True})
            else:
                report["issues"].append(f"animation {alias!r} -> {provider}#{clip}: {reason}")
    if adapter:
        from target_profiles import EXPECTED
        require(set(bank.fit_notes) == EXPECTED[adapter], "incomplete adapted clip set")
        dep["adapted_references"] = sorted(bank.fit_notes)
    dep["clips_resolved"] = len(bank.data)
    dep["providers"] = {path: rec["sha256"] for path, rec in stage.files.items()
                        if "external_clips" in rec["roles"]}
    require(bank.data, "no usable animation tracks")
    require(sum(d["frames"] * len(d["bones"]) for d in bank.data.values()) <= 8000000,
            "animation sample budget exceeded")
    rd.Visibility(whe, motions).default_state(list(bank.data))


def dependencies(cat, unit, selected, report, args):
    import relic_data as rd
    dep = report["dependencies"]
    dep.update(state="blocked", materials=0, missing=[])
    before = len(report["issues"])
    scratch = check_path(args.scratch or tempfile.gettempdir())
    require(scratch.is_dir() and not any(scratch.is_relative_to(p) for p in cat.roots)
            and not scratch.is_relative_to(check_path(args.root)), "scratch must be outside the restore")
    with tempfile.TemporaryDirectory(dir=scratch, prefix="aia-") as folder:
        stage = Staging(cat, Path(folder))
        files = {k: stage.put(v.entry, k, data=v.data) for k, v in selected.items()}
        rd.chunky(files["whm"])
        model = rd.WhmModel(str(files["whm"]))
        try:
            rd.validate_model(model, primary=True)
            for slc in rd.meshes(model).values():
                rd.binding(model, slc)
        except Exception as exc:
            report["issues"].append(f"geometry: {exc}")
        try:
            material_checks(rd, model, stage, unit, report, args)
        except Exception as exc:
            report["issues"].append(f"textures: {exc}")
        try:
            rd.chunky(files["whe"])
            whe = rd.WheFile(str(files["whe"]))
            if whe.problems:
                report["issues"].append(f"WHE: {whe.problems[:3]}")
            adapter = None
            if args.aia_adapt:
                from target_profiles import EXPECTED, identify
                require(report["pair"] == "verified", "adaptation requires a verified pair")
                ident = identify(unit, files)
                if ident in EXPECTED:
                    adapter = ident
            clip_checks(rd, model, whe, stage, unit, report, adapter)
        except Exception as exc:
            report["issues"].append(f"animations: {exc}")
        try:
            entity = stage.get([unit["entity"]], "entity", optional=True)
            if entity:
                report["entity_check"] = validate_entity(file_bytes(entity), unit)
        except Exception as exc:
            report["issues"].append(f"entity: {exc}")
        report["issues"] = [s.replace(folder, "<scratch>") for s in report["issues"]]
        dep["files_checked"] = len(stage.files) - 2
    if len(report["issues"]) == before and not any(x["required"] for x in dep["missing"]):
        dep["state"] = "checked"


def read_units(args):
    source = check_path(args.importer / "wave.json")
    require(sha(file_bytes(source).replace(b"\r\n", b"\n")) == WAVE_SHA, "unexpected wave.json revision")
    _, expected = profile(source)
    if args.fixture_profile:
        _, units = profile(check_path(args.fixture_profile))
        require(len(units) == len(expected), "fixture must preserve four entities")
        for row, ref in zip(units, expected):
            require(all(row.get(k) == ref.get(k) for k in ("id", "animator", "entity", "shared_animator"))
                    and [p["mod"] for p in row["pairs"]] == [p["mod"] for p in ref["pairs"]],
                    "fixture cannot relabel an entity or change the module order")
    else:
        units = expected
    if args.clip_map:
        mappings = load_json(check_path(args.clip_map))
        require(isinstance(mappings, dict) and set(mappings) <= {u["id"] for u in units}, "unknown clip map entity")
        for unit in units:
            refs = mappings.get(unit["id"], {})
            require(isinstance(refs, dict) and len(refs) == len({k.lower() for k in refs}), "bad clip aliases")
            for alias, ref in refs.items():
                require(alias and set(ref) == {"model", "clip"} and ref["clip"]
                        and isinstance(ref["clip"], str) and safe(ref["model"]).lower().endswith(".whm"),
                        f"bad clip map for {alias!r}")
            if refs:
                unit["clips"] = refs
    return units


def check(args, result):
    result["aia_adapt"] = args.aia_adapt
    require(not (args.aia_adapt and (args.fixture_profile or args.pairs_only or args.clip_map)),
            "adaptation requires original data, full checks and the standard clip map")
    units = read_units(args)
    result["units"] = []
    trusted = pins(args.sha256)
    selected = list(FACTIONS) if args.faction == "both" else [args.faction]
    hashes = {}
    for faction in selected:
        with Restore(trusted, fixture=bool(args.fixture_profile)) as cat:
            cat.mount_restore(args, faction)
            for unit in units:
                if unit["animator"].split("/")[3] != faction:
                    continue
                row = {k: unit[k] for k in ("id", "entity", "animator", "shared_animator") if k in unit}
                row.update(pair="rejected", active_module=unit["pairs"][0]["mod"], issues=[],
                           dependencies={"state": "skipped" if args.pairs_only else "unavailable"})
                result["units"].append(row)
                try:
                    pair = active_pair(cat, unit, faction, row, args.allow_colocated_whe)
                    if pair:
                        hashes.setdefault(row["files"]["whm"]["sha256"], []).append(row)
                        if not args.pairs_only:
                            dependencies(cat, unit, pair, row, args)
                except Exception as exc:
                    row["issues"].append(str(exc))
                row["issues"] = [redact(s, cat.roots) for s in row["issues"]]
    for matches in hashes.values():
        if len({r["animator"] for r in matches}) > 1:
            for row in matches:
                row["issues"].append("same WHM content under distinct animators")
    require(len(result["units"]) == 2 * len(selected), "wrong number of selected entities")
    result["pairs_verified"] = sum(r["pair"] == "verified" for r in result["units"])
    wanted = "skipped" if args.pairs_only else "checked"
    result["ok"] = all(not r["issues"] and r["pair"] == "verified"
                       and r["dependencies"]["state"] == wanted for r in result["units"])
    result["accepted"] = result["ok"] and not args.fixture_profile and not args.pairs_only


def redact(message, roots):
    for root in roots:
        message = message.replace(str(root), "<source>")
    return message
