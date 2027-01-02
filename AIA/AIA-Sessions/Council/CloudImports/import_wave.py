# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Private, offline AIA batch importer. No installers, game calls, uploads or automatic downloads."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import sys
import tempfile

sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent
AIA = HERE.parent.parent.parent
DEFAULT_TOOLS = AIA / "DoW4-UA-Port/tools"
DEFAULT_NOTICES = HERE / "Notices"
sys.path.insert(0, str(HERE))

from selection import detect_aliases, profile, select
from sources import (Catalog, MIB, Staging, TYR, UA, check_path, dump, file_bytes,
                     identifier, load_json, require, safe, sha, walk_files)

NOTICES = ("LICENSE", "MITNC-1.0.upstream.txt", "THIRD-PARTY-NOTICES.md", "GAME-SOURCES.md")
REVIEW = "Offline review approach credited to 星辰StarrySky as described by the project owner."
SCHEMA = "aia-cloudimports-v1"


def arguments(argv):
    ap = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    group = ap.add_subparsers(dest="command", required=True)
    for name, help_text in (
        ("scan", "identify and fingerprint source pairs, without writing files"),
        ("stage", "validate dependencies and copy just the selected originals to a fresh directory"),
        ("convert", "stage, export GLB and compare the result to source frames"),
        ("verify", "reopen a batch, check its file hashes and repeat source comparisons"),
    ):
        p = group.add_parser(name, help=help_text, description=help_text, allow_abbrev=False)
        p.add_argument("--tools", type=Path, default=DEFAULT_TOOLS,
                       help="trusted directory containing the original AIA converter scripts")
        if name in ("convert", "verify"):
            p.add_argument("--all-frames", action="store_true", help="compare every skeletal source frame")
        if name == "verify":
            p.add_argument("directory", type=Path)
            continue
        p.add_argument("--profile", type=Path, default=HERE / "wave.json",
                       help="entity, animator and paired fingerprint records")
        p.add_argument("--only", action="append", default=[], metavar="UNIT", help="ID or alias, repeatable")
        p.add_argument("--ua", type=Path, help="active UA root, Data folder, ZIP or SGA")
        p.add_argument("--tyranids", type=Path, help="Tyranids_Art root, Data folder, ZIP or SGA")
        p.add_argument("--layer", action="append", default=[], metavar="ID=PATH",
                       help="additional loose root, ZIP or SGA, highest priority first")
        p.add_argument("--prefix", action="append", default=[], metavar="ID=FOLDER",
                       help="restrict a layer to an exact internal subtree, such as a mod/Data folder")
        p.add_argument("--index", action="append", default=[], type=Path, metavar="TSV",
                       help="optional Contents.tsv or updated-files.tsv for ZIP verification and discovery")
        p.add_argument("--require-active", action="store_true", help="reject the documented Tervigon fallback")
        p.add_argument("--credit", action="append", default=[], metavar="ID=TEXT", help="credit for a layer")
        if name != "scan":
            p.add_argument("--aia-adapt", action="store_true",
                           help="apply only the three SHA-256 pinned AIA workshop adaptations")
            p.add_argument("--out", type=Path, required=True, help="new directory outside the source trees")
            p.add_argument("--notices", type=Path, default=DEFAULT_NOTICES, help="project Notices folder")
            p.add_argument("--notice", action="append", default=[], metavar="ID=FILE",
                           help="additional licence or credit file for a layer, repeatable")
    return ap.parse_args(argv)


def records(items):
    for item in items:
        label, sep, value = item.partition("=")
        require(sep and value.strip(), "expected ID=VALUE")
        yield identifier(label), value


def pairs(items):
    result = {}
    for name, value in records(items):
        require(name not in result, f"duplicate setting: {name}")
        result[name] = value
    return result


def mount(args, catalog):
    layers = []
    if args.ua:
        layers.append(("ua", args.ua, UA))
    if args.tyranids:
        layers.append(("tyranids", args.tyranids, TYR))
    for label, path in records(args.layer):
        layers.append((label, Path(path), {"ua": UA, "tyranids": TYR}.get(label)))
    require(layers or args.index and args.command == "scan", "supply at least one source layer")
    for path in args.index:
        catalog.add_index(path)
    prefixes, credits = pairs(args.prefix), pairs(args.credit)
    for label, path, mod in layers:
        catalog.mount(label, path, prefixes.pop(label, ""), mod, credits.pop(label, None))
    require(not prefixes and not credits, f"unknown layer settings {list(prefixes) + list(credits)}")


def create_output(args, catalog):
    root = check_path(args.out)
    require(not root.exists(), "output already exists. Choose a new, empty path.")
    for path in catalog.roots + [check_path(args.tools), check_path(args.notices)]:
        if path.is_dir():
            require(not root.is_relative_to(path), f"refusing output inside {path.name}")
    for parent in root.parents:
        if parent.is_dir():
            require(not any(p.name.lower().endswith(".module") or p.name.lower() in
                            ("soulstorm.exe", "dawnofwar.exe", "dawnofwar4.exe", "bepinex")
                            for p in parent.iterdir()), "refusing an output path under a game install")
    root.mkdir(mode=0o700, parents=True)
    return root


def copy_notices(args, catalog, root):
    out = {}
    total = 0

    def save(name, data, origin, label):
        nonlocal total
        total += len(data)
        require(total <= 32 * MIB and 0 < len(data) <= 8 * MIB, "empty or oversized notice bundle")
        path = root / "Notices" / safe(name)
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open("xb") as f:
            f.write(data)
        out[path.relative_to(root).as_posix()] = {"sha256": sha(data), "source": origin, "layer": label}

    for name in NOTICES:
        save(name, file_bytes(args.notices / name, 8 * MIB), "AIA/Notices/" + name, "project")
    for label, items in catalog.notices.items():
        for i, entry in enumerate(items):
            name = Path(entry.member).name
            if Path(name).suffix.lower() in ("", ".txt", ".md", ".rtf", ".pdf"):
                require(entry.size <= 8 * MIB, f"oversized notice {entry.member}")
                save(f"Sources/{label}/auto-{i:03d}-{name}", entry.read(), entry.member, label)
    for i, (label, name) in enumerate(records(args.notice)):
        require(label in catalog.layers, f"unknown notice layer: {label}")
        src = check_path(name)
        require(src.suffix.lower() in ("", ".txt", ".md", ".rtf", ".pdf"), "use a document for --notice")
        save(f"Sources/{label}/supplied-{i:03d}-{src.name}", file_bytes(src, 8 * MIB), src.name, label)
    return out


def digest(path):
    h = hashlib.sha256()
    with check_path(path).open("rb") as f:
        while block := f.read(MIB):
            h.update(block)
    return h.hexdigest()


def receipt_files(root):
    return {name: digest(p) for name, p in walk_files(root) if name != "manifest.json"}


def produce(args, catalog, root, row, unit, picked, report):
    from relic_data import Asset
    ident = unit["id"]
    with tempfile.TemporaryDirectory(prefix=".working-", dir=root) as td:
        folder = Path(td) / ident
        folder.mkdir()
        stage = Staging(catalog, folder)
        adapted = getattr(args, "aia_adapt", False)
        asset = Asset(stage, unit, picked, adapted=adapted)
        dump(folder / "model.json", asset.describe())
        if args.command == "convert":
            from glb_export import export_glb
            from audit import compare
            glb = folder / (ident + ".glb")
            export_glb(asset, glb)
            audit = compare(asset, glb, args.all_frames)
            dump(folder / "audit.json", audit)
            row["audit"] = {"glb_sha256": digest(glb), "lod": audit["lod"],
                            "skeletal_clips": len(audit["matched"]), "visibility_only": len(audit["visibility_only"]),
                            "bones": audit["bones"], "markers": audit["markers"]}
        layer_ids = {item["layer"] for item in stage.files.values()}
        credits = [layer for layer in report["layers"] if layer["id"] in layer_ids]
        manifest = {
            "schema": SCHEMA, "command": args.command, "profile_source": report["profile_source"],
            "aia_adapt": adapted, "unit": unit, "variant": row["variant"], "fallback": row["fallback"],
            "entity_check": row["entity_check"], "inputs": stage.files,
            "layers": credits, "review_credit": REVIEW,
            "notices": {k: v for k, v in report["notices"].items() if v["layer"] in layer_ids | {"project"}},
            "files": receipt_files(folder), "live_check": "not run"
        }
        for rel, source in stage.files.items():
            require(manifest["files"]["source/" + rel] == source["sha256"], f"staged bytes changed: {rel}")
        dump(folder / "manifest.json", manifest)
        row["manifest_sha256"] = digest(folder / "manifest.json")
        row["input_count"], row["input_bytes"] = len(stage.files), stage.total
        folder.rename(root / ident)
        row["status"] = "converted" if args.command == "convert" else "staged"


def error_message(exc, catalog):
    message = str(exc) or type(exc).__name__
    for root in catalog.roots:
        message = message.replace(str(root), root.name)
    return message


def run(args, catalog):
    desc, units = profile(args.profile, args.only)
    mount(args, catalog)
    report = {"schema": SCHEMA, "command": args.command, "profile_source": desc,
              "profile_sha256": digest(args.profile), "review_credit": REVIEW,
              "layers": list(catalog.layers.values()), "inventories": catalog.inventories,
              "live_check": "not run", "units": []}
    if args.command != "scan":
        root = create_output(args, catalog)
        report["notices"] = copy_notices(args, catalog, root)
        labels = {n["layer"] for n in report["notices"].values()}
        report["unconfirmed_layer_credits"] = [k for k, desc in catalog.layers.items()
                                              if not desc["credit"] and k not in labels]
    pending = {}
    for unit in units:
        row = {"status": "pair_verified"}
        report["units"].append(row)
        try:
            pending[unit["id"]] = select(catalog, unit, row, args.require_active)
        except Exception as exc:
            row.update(status="failed", error=error_message(exc, catalog))
    detect_aliases(report["units"])
    if args.command != "scan":
        for unit, row in zip(units, report["units"]):
            if row["status"] == "failed":
                continue
            try:
                produce(args, catalog, root, row, unit, pending.pop(unit["id"]), report)
            except Exception as exc:
                row.update(status="failed", error=error_message(exc, catalog))
    report["failed"] = sum(row["status"] == "failed" for row in report["units"])
    if args.command != "scan":
        dump(root / "report.json", report)
    return report


class Replay(Staging):
    """Reuse the staged originals without allowing a resolver to write during verification."""
    def put(self, entry, role, shadowed=(), data=None):
        recorded = self.files.get(entry.path)
        require(recorded and role in recorded["roles"], f"unrecorded dependency {entry.path}")
        return self.root / "source" / entry.path


def replay(root, row, all_frames):
    from relic_data import Asset
    ident = identifier(row["id"])
    folder = check_path(root / ident)
    receipt = check_path(folder / "manifest.json")
    require(digest(receipt) == row["manifest_sha256"], "manifest hash mismatch")
    manifest = load_json(receipt)
    require(manifest["schema"] == SCHEMA and manifest["unit"]["id"] == ident, "wrong unit manifest")
    require(receipt_files(folder) == manifest["files"], "missing, extra or changed unit files")
    for path, src in manifest["inputs"].items():
        require(manifest["files"]["source/" + safe(path)] == src["sha256"], "source record mismatch")
    with Catalog() as catalog:
        catalog.mount("replay", folder / "source")
        stage = Replay(catalog, folder)
        stage.files = manifest["inputs"]
        unit = manifest["unit"]
        verification = {}
        picked = select(catalog, unit, verification)
        require(verification["variant"] == manifest["variant"], "variant mismatch")
        require(isinstance(manifest.get("aia_adapt", False), bool), "invalid adaptation mode")
        asset = Asset(stage, unit, picked, adapted=manifest.get("aia_adapt", False))
        require(json.loads(json.dumps(asset.describe())) == load_json(folder / "model.json"),
                "model description changed")
        if row["status"] == "converted":
            from audit import compare
            stored = load_json(folder / "audit.json")
            result = compare(asset, folder / (ident + ".glb"), all_frames or stored["mode"] == "all")
            return {"id": ident, "status": "verified", "mode": result["mode"], "lod": result["lod"],
                    "matched_clips": len(result["matched"])}
        require(row["status"] == "staged", "unknown batch status")
        return {"id": ident, "status": "verified_staging_only"}


def verify(args):
    root = check_path(args.directory)
    report = load_json(check_path(root / "report.json"))
    require(report["schema"] == SCHEMA and report["command"] in ("stage", "convert") and report["units"],
            "not a CloudImports batch")
    for name in NOTICES:
        require("Notices/" + name in report["notices"], f"missing notice {name}")
    for name, file in report["notices"].items():
        require(safe(name).startswith("Notices/") and digest(root / name) == file["sha256"],
                f"notice changed: {name}")
    results = []
    for row in report["units"]:
        try:
            require(row["status"] != "failed", row.get("error", "unit previously failed"))
            results.append(replay(root, row, args.all_frames))
        except Exception as exc:
            results.append({"id": row["id"], "status": "failed", "error": str(exc)})
    return {"command": "verify", "units": results, "failed": sum(r["status"] == "failed" for r in results),
            "live_check": "not run"}


def main(argv=None):
    args = arguments(argv)
    try:
        tools = check_path(args.tools)
        if tools.is_dir():
            sys.path.insert(1, str(tools))
        else:
            require(args.command == "scan", "missing AIA converter directory. Use --tools.")
        with Catalog() as catalog:
            result = verify(args) if args.command == "verify" else run(args, catalog)
        print(json.dumps(result, sort_keys=True, indent=2, ensure_ascii=True, allow_nan=False))
        return int(bool(result["failed"]))
    except Exception as exc:
        print(json.dumps({"error": str(exc), "type": type(exc).__name__}), file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
