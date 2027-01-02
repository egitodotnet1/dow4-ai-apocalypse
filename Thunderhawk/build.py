# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Build one Chaos paint helper or verify both artwork versions offline. Never installs anything."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess

ROOT=Path(__file__).resolve().parent
PINS=json.loads((ROOT/"build.json").read_text(encoding="utf8"))


def hash_file(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream,"sha256").hexdigest()


def resolve_sdk():
    lines = subprocess.check_output(["dotnet","--list-sdks"],text=True).splitlines()
    for line in reversed(lines):
        version,_,folder = line.partition(" [")
        if folder:
            p = Path(folder.strip("]"))/version/"Roslyn/bincore/csc.dll"
            if p.is_file():
                return p
    return None


def references(user):
    if user:
        return user.resolve()
    home = Path.home()/".nuget/packages/microsoft.netcore.app.ref/6.0.36/ref/net6.0"
    if home.is_dir():
        return home
    lines = subprocess.check_output(["dotnet","--list-runtimes"],text=True).splitlines()
    for line in reversed(lines):
        before,_,folder = line.partition(" [")
        if before.startswith("Microsoft.NETCore.App ") and folder:
            kits = Path(folder.strip("]")).parents[1]/"packs/Microsoft.NETCore.App.Ref"
            for p in sorted(kits.glob("6.*/ref/net6.0"),reverse=True):
                return p
    raise SystemExit("Point --ref at the .NET 6 reference directory containing System.Runtime.dll.")


def desktop():
    for line in reversed(subprocess.check_output(["dotnet","--list-runtimes"],text=True).splitlines()):
        version,_,where=line.partition(" [")
        if version.startswith("Microsoft.WindowsDesktop.App 6.") and where:
            f=Path(where.strip("]"))/version.split()[1]/"System.Drawing.Common.dll"
            if f.is_file():
                return f
    raise SystemExit("The texture checks need the Windows Desktop 6 runtime.")


def compile_helper(args):
    trial=args.target=="check"
    ref=references(args.ref)
    refs=sorted(ref.glob("*.dll"))
    if len(refs)<100:
        raise SystemExit("Check the .NET 6 targeting pack path")
    compiler=args.csc.resolve() if args.csc else resolve_sdk()
    if not compiler or not compiler.is_file():
        raise SystemExit("Supply --csc PATH/TO/csc.dll or install a recent .NET SDK.")
    out=ROOT/"Build"/args.target
    if trial:
        refs.append(desktop())
    else:
        if not args.bepinex:
            raise SystemExit("Specify --bepinex for the build you use.")
        bep=args.bepinex.resolve()
        if out.resolve().is_relative_to(bep):
            raise SystemExit("Keep the development tree outside the runtime directory.")
        refs.extend(sorted((bep/"interop").glob("*.dll")))
        refs.extend(bep/"core"/(s+".dll") for s in PINS["libraries"])
    sources=[ROOT/name for name in sorted(PINS[args.target]["sources"])]
    for entry in refs+sources:
        if not entry.is_file() or any(c in str(entry) for c in '"\n\r'):
            raise SystemExit("Check the reference or source file "+str(entry))
    for name,sha in PINS[args.target]["sources"].items():
        if hash_file(ROOT/name)!=sha:
            print("Edited source",name)
    out.mkdir(exist_ok=True,parents=True)
    rsp=out/"references.rsp"
    rsp.write_text("".join(f'/r:"{r}"\n' for r in refs),encoding="utf8")
    dll=out/("ColourTests.dll" if trial else "DoW4UAPort.dll")
    env=dict(os.environ,DOTNET_PROCESSOR_COUNT="1",DOTNET_GCServer="0",DOTNET_CLI_TELEMETRY_OPTOUT="1")
    subprocess.run(["dotnet",compiler,"/noconfig","/nologo","/nostdlib+","/optimize+","/deterministic+",
                    "/langversion:latest","/target:"+("exe" if trial else "library"),"/parallel-",
                    "/out:"+str(dll),"@"+str(rsp),*sources],env=env,check=True)
    print(dll.name,hash_file(dll),flush=True)
    if not trial:
        if hash_file(dll)!=PINS[args.target]["sha256"]:
            print("Build differs from the supplied binary. Check the compiler and references if exact identity matters.")
        return
    dll.with_suffix(".runtimeconfig.json").write_text(json.dumps({
        "runtimeOptions":{"tfm":"net6.0","framework":{"name":"Microsoft.WindowsDesktop.App","version":"6.0.0"}}}),encoding="utf8")
    fixtures=[ROOT/"Samples"/ver for ver in ("104","105")]
    report=json.loads(subprocess.check_output(["dotnet",dll,*fixtures],env=env,timeout=90))
    (out/"report.json").write_text(json.dumps(report,indent=2)+"\n",encoding="utf8")
    if report!=json.loads((ROOT/"expected.json").read_text(encoding="utf8")):
        raise SystemExit("Unexpected result. Compare Build/check/report.json with expected.json.")
    print(report["checks"],"checks passed across",report["palettes"],"palettes and both textures.")


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("target",choices=("104","105","check"))
    parser.add_argument("--csc",type=Path,help="Path to the Roslyn compiler DLL")
    parser.add_argument("--ref",type=Path,help="Directory of .NET 6 reference assemblies")
    parser.add_argument("--bepinex",type=Path,help="BepInEx directory with generated interop and core libraries")
    compile_helper(parser.parse_args())


if __name__=="__main__":
    main()
