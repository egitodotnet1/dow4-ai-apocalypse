"""Build Sunreach with locally supplied tools. No network, setup or game launch."""
import argparse
import csv
import hashlib
from pathlib import Path
import subprocess
import tempfile

HOME = Path(__file__).resolve().parent
ROOT = HOME.parents[2]
CORE = ('BepInEx.Core', 'BepInEx.Unity.IL2CPP', '0Harmony',
        'Il2CppInterop.Runtime', 'Il2CppInterop.Common')
LICENSE_SHA = '13ea460006efab0d5532174656d767152799e50fbfa9109c57349553ffcab764'


def require(test, message):
    if not test:
        raise SystemExit(message)


def sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def files(manifest, base, edits=False):
    paths = []
    seen = set()
    with (HOME / manifest).open(encoding='utf-8-sig', newline='') as stream:
        for row in csv.DictReader(stream, delimiter='\t'):
            name = row['Path']
            path = (base / name).resolve()
            require(path.is_relative_to(base) and path.is_file() and
                    path not in seen and not any(c in name for c in '"\n\r:'),
                    'Missing, unsafe or repeated input ' + name)
            if not edits:
                require(path.stat().st_size == int(row['Bytes']) and sha(path) == row['SHA256'],
                        'Input changed ' + name)
            paths.append(path)
            seen.add(path)
    require(paths, 'Missing inputs')
    return paths


def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument('--assets', type=Path, help='Verify a player AIA.Sunreach folder')
    args.add_argument('--csc', type=Path, help='Roslyn csc.dll')
    args.add_argument('--ref', type=Path, help='.NET 6 reference directory')
    args.add_argument('--bepinex', type=Path, help='Local loader with core and interop directories')
    args.add_argument('--out', type=Path, help='Build AIA.Sunreach.dll in this scratch directory')
    args.add_argument('--edits', action='store_true', help='Allow intentional edits to listed C# inputs')
    opt = args.parse_args()
    license_file = ROOT / 'LICENSE'
    require(sha(license_file) == LICENSE_SHA, 'Confirm the full AIA license before building')
    sources = files('Sources.tsv', ROOT, opt.edits)
    require(all(s.suffix.lower() == '.cs' for s in sources), 'Sources must be C# files')
    print('Checked', len(sources), 'source files' + (' with edits allowed' if opt.edits else ''))
    if opt.assets:
        print('Checked', len(files('Runtime-assets.tsv', opt.assets.resolve())), 'runtime assets')
    if not opt.out:
        require(not (opt.ref or opt.bepinex or opt.csc), 'Specify --out for a build')
        return
    require(opt.ref and opt.bepinex and opt.csc and opt.csc.is_file(),
            'Building requires --ref, --bepinex and --csc')
    refs = sorted(opt.ref.resolve().glob('*.dll'))
    core = [opt.bepinex.resolve() / 'core' / (name + '.dll') for name in CORE]
    interop = sorted((opt.bepinex.resolve() / 'interop').glob('*.dll'))
    require(refs and interop and all(p.is_file() for p in core), 'Missing local references')
    dest = opt.out.resolve()
    require(not dest.is_relative_to(opt.bepinex.resolve()), 'Use a separate build folder')
    dest.mkdir(parents=True, exist_ok=True)
    target = dest / 'AIA.Sunreach.dll'
    require(not target.exists(), 'Choose a fresh output directory')
    lines = [f'/r:"{p}"' for p in refs + core + interop]
    lines.extend(f'"{p}"' for p in sources)
    with tempfile.TemporaryDirectory(prefix='sunreach-', dir=dest) as scratch:
        response = Path(scratch) / 'sunreach.rsp'
        response.write_text('\n'.join(lines) + '\n', encoding='utf-8')
        subprocess.run(['dotnet', str(opt.csc.resolve()), '/nologo', '/noconfig', '/nostdlib+',
                        '/target:library', '/langversion:10', '/warnaserror+', '/deterministic+',
                        '/parallel-', '/optimize+', '/utf8output', '/pathmap:' + str(ROOT) + '=/src',
                        '/resource:' + str(license_file) + ',AIA.Demeisen.LICENSE',
                        '/out:' + str(target), '@' + str(response)], check=True)
    print(sha(target), target.name)


if __name__ == '__main__':
    main()
