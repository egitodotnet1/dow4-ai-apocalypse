# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Check a selected AIA restore offline. Emit one JSON object, never edit the restored tree."""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import sys

sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent
DEFAULT = HERE.parent if (HERE.parent / "import_wave.py").is_file() else HERE.parent / "CloudImports"


def cli(argv=None):
    p = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    p.add_argument("root", type=Path, help="clean restore folder, or its AIA subdirectory")
    p.add_argument("--faction", type=str.lower, choices=("eldar", "tyranids", "both"), default="both")
    p.add_argument("--importer", type=Path, default=DEFAULT, help="trusted extracted CloudImports directory")
    p.add_argument("--tools", type=Path, help="trusted AIA/DoW4-UA-Port/tools directory")
    p.add_argument("--extra", action="append", default=[], type=Path, help="extra dependency root, SGA or ZIP")
    p.add_argument("--sha256", "--manifest", action="append", default=[], type=Path,
                   help="trusted local SHA256SUMS, TSV or JSON file list, repeatable")
    p.add_argument("--aia-adapt", action="store_true",
                   help="check the exact four workshop pairs using CloudImports target_profiles")
    p.add_argument("--pairs-only", action="store_true", help="skip dependency audit, never mark full acceptance")
    p.add_argument("--allow-colocated-whe", action="store_true", help="also permit WHE in the same Models tree")
    p.add_argument("--require-masks", action="store_true", help="require a WTP for each used shader")
    p.add_argument("--clip-map", type=Path, help="explicit external clip references by entity")
    p.add_argument("--fixture-profile", type=Path, help="test data ONLY, disables original acceptance")
    p.add_argument("--scratch", type=Path, help="existing temp parent outside the selected data trees")
    args = p.parse_args(argv)
    base = args.importer.resolve()
    args.tools = (args.tools or base.parent.parent.parent / "DoW4-UA-Port/tools").resolve()
    result = {"schema": "aia.restore.1", "mode": "fixture" if args.fixture_profile else "original",
              "scope": "pairs" if args.pairs_only else "full", "faction": args.faction,
              "accepted": False, "ok": False}
    try:
        if not all((base / f).is_file() for f in ("selection.py", "sources.py", "relic_data.py", "wave.json")):
            raise ValueError("supply the existing CloudImports directory with --importer")
        sys.path[:0] = [str(HERE), str(base), str(args.tools)]
        from restore_check import check
        check(args, result)
        status = 0 if result["ok"] else 1
    except Exception as exc:
        message = f"{type(exc).__name__}: {exc}"
        for path in [args.root, base, args.tools, *args.extra, *args.sha256, args.scratch]:
            if path:
                message = message.replace(str(path.absolute()), "<local>")
        result.update(error=message, ok=False, accepted=False)
        status = 2
    print(json.dumps(result, ensure_ascii=True, allow_nan=False, separators=(",", ":"), sort_keys=True))
    return status


if __name__ == "__main__":
    raise SystemExit(cli())
