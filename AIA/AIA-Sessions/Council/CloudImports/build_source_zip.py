# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Build a deterministic source ZIP using an explicit text-only file list."""
from pathlib import Path
import argparse
import hashlib
import io
import sys
import zipfile

sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))

from sources import MIB, check_path, file_bytes, require

PUBLIC = (
    ".gitignore", "README.md", "CREDITS.md", "wave.json", "import_wave.py", "selection.py", "sources.py", "target_profiles.py",
    "relic_data.py", "glb_export.py", "audit.py", "build_source_zip.py",
    "examples/make_demo.py", "tests/fixtures.py", "tests/run.py", "tests/test_import.py",
    "tests/test_whe_xref.py", "WHE-XREF.md",
    "tests/test_sources.py", "Notices/LICENSE", "Notices/MITNC-1.0.upstream.txt",
    "Notices/THIRD-PARTY-NOTICES.md", "Notices/GAME-SOURCES.md",
)


def bundle():
    result = io.BytesIO()
    with zipfile.ZipFile(result, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for name in sorted(PUBLIC):
            data = file_bytes(HERE / name, MIB)
            text = data.decode("utf-8")
            require("\0" not in text, f"unexpected binary content in {name}")
            if not name.startswith("Notices/"):
                data = text.replace("\r\n", "\n").encode("utf-8")
            info = zipfile.ZipInfo("CloudImports/" + name, (1980, 1, 1, 0, 0, 0))
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            archive.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    with zipfile.ZipFile(result) as check:
        require(check.testzip() is None and len(check.infolist()) == len(PUBLIC), "ZIP verification failed")
    return result.getvalue()


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("output", type=Path, help="new .zip file")
    args = p.parse_args()
    path = check_path(args.output)
    if path.suffix.lower() != ".zip" or path.exists():
        p.error("choose a new .zip file")
    data = bundle()
    with path.open("xb") as stream:
        stream.write(data)
    print(f"{hashlib.sha256(data).hexdigest()}  {path.name}  ({len(data)} bytes)")


if __name__ == "__main__":
    main()
