# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Generate a small test card, its external clip and two texture layers, entirely offline."""
import argparse
from pathlib import Path
import sys

sys.dont_write_bytecode = True
here = Path(__file__).resolve().parent.parent
sys.path[:0] = [str(here / "tests"), str(here)]

import fixtures as demo
from sources import check_path, dump


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, help="a new local directory outside any game installation")
    args = parser.parse_args()
    dest = check_path(args.directory)
    if dest.exists():
        parser.error("choose an unused directory")
    dest.mkdir(parents=True, mode=0o700)
    data = demo.inputs()
    data[demo.MODEL + ".whm"] = demo.model_bytes(ref=False)
    data[demo.MODEL + ".whe"] = demo.whe_bytes(external="swing")
    data.pop(demo.ENTITY)
    profile = demo.specification(data, clips={"swing": {"model": demo.PROVIDER, "clip": "turn"}},
                                 require_clips=["idle", "swing"])
    profile["units"][0]["pairs"][0]["mod"] = "Generated test card"
    dump(dest / "demo.json", profile)
    demo.loose(dest / "Loose" / "DaTa", {k: data[k] for k in (demo.MODEL + ".whm", demo.MODEL + ".whe")})
    demo.sga(dest / "motions.sga", {demo.PROVIDER: data[demo.PROVIDER]})
    demo.archive(dest / "materials.zip", {"Data/" + k: data[k] for k in (demo.ALBEDO, demo.WTP)},
                 dest / "materials.tsv")
    print("Generated test geometry only. Use demo.json with the example commands in README.md.")


if __name__ == "__main__":
    main()
