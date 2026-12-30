# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Verify or build one named AIA source set in an isolated directory. Python 3.11+."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile

ROOT=Path(__file__).resolve().parents[1]
SOURCES=ROOT/'AIA'
FILES=ROOT/'manifests/builds.json'
CORE=('BepInEx.Core','BepInEx.Unity.IL2CPP','0Harmony','Il2CppInterop.Runtime','Il2CppInterop.Common')

def check(ok,detail):
    if not ok:
        raise SystemExit(detail)

def sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream,'sha256').hexdigest()

def quote(p):
    value=str(p.resolve())
    check(not any(x in value for x in '"\n\r,'),'Use paths without quotes, newlines or commas')
    return '"'+value+'"'

def locate(path,pin):
    p=(ROOT/path).resolve()
    check(p.is_relative_to(ROOT) and p.is_file() and p.relative_to(ROOT).as_posix()==path,path)
    check(sha(p)==pin,'Changed input '+path)
    return p

def verify(spec):
    inputs=[locate(k,v) for k,v in spec['sources'].items()]
    check(inputs and all(p.suffix=='.cs' and p.is_relative_to(SOURCES) for p in inputs),'Expected C# sources')
    check(spec['assembly'].replace('.','').isidentifier(),'Invalid assembly name')
    resources={}
    for name,(rel,pin) in spec['resources'].items():
        check(name in ('AIA.NorthVandea.Plinths','NorthVandea.Sections','AIA.Demeisen.LICENSE'),name)
        resources[name]=locate(rel,pin)
    check(resources.get('AIA.Demeisen.LICENSE')==ROOT/'LICENSE','Missing project license')
    return inputs,resources

def build(opt,spec,inputs,resources):
    check(opt.csc and opt.bepinex and opt.ref and opt.csc.is_file(),'Pass --csc, --ref and --bepinex to build')
    bep=opt.bepinex.resolve()
    dest=opt.out.resolve()
    check(not dest.is_relative_to(bep) and not dest.is_relative_to(SOURCES),'Use a separate output directory')
    refs=sorted(opt.ref.resolve().glob('*.dll'))
    interop=sorted((bep/'interop').glob('*.dll'))
    core=[bep/'core'/(name+'.dll') for name in CORE]
    check(len(refs)>100 and interop and all(p.is_file() for p in core),'Missing .NET, IL2CPP or BepInEx references')
    dest.mkdir(exist_ok=False,parents=True)
    dll=dest/(spec['assembly']+'.dll')
    lines=['/nostdlib+','/parallel-','/deterministic+','/unsafe+','/optimize+','/langversion:latest',
           '/utf8output','/target:library','/out:'+quote(dll),'/pathmap:'+quote(SOURCES)+'=/aia',
           *['/r:'+quote(p) for p in refs+interop+core],
           *['/resource:'+quote(p)+','+name for name,p in resources.items()],
           *[quote(p) for p in inputs]]
    with tempfile.TemporaryDirectory(dir=dest) as tmp:
        rsp=Path(tmp)/'build.rsp'
        rsp.write_text('\n'.join(lines)+'\n',encoding='utf8')
        subprocess.run(['dotnet',str(opt.csc.resolve()),'/nologo','/noconfig','@'+str(rsp)],
                       cwd=dest,check=True)
    pin=sha(dll)
    print(pin,dll.name)
    if spec.get('reference') and pin==spec['reference']:
        print('Identical to the recorded reference build.')
    elif spec.get('reference'):
        print('Build differs from the recorded reference. Check the toolchain and local references.')

def main():
    specs=json.loads(FILES.read_text(encoding='utf8'))['projects']
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('project',nargs='?',choices=sorted(specs))
    ap.add_argument('--csc',type=Path,help='Roslyn csc.dll')
    ap.add_argument('--ref',type=Path,help='.NET 6 reference directory')
    ap.add_argument('--bepinex',type=Path,help='Local core and interop reference tree')
    ap.add_argument('--out',type=Path,help='New standalone directory. Omit to verify sources only.')
    opt=ap.parse_args()
    if not opt.out:
        check(not any((opt.csc,opt.ref,opt.bepinex)),'Pass --out for a build.')
    else:
        check(opt.project,'Select one project to build.')
    for name in [opt.project] if opt.project else sorted(specs):
        spec=specs[name]
        inputs,resources=verify(spec)
        print(name,len(inputs),'sources',len(resources),'resources',spec['assembly']+'.dll',flush=True)
        if opt.out:
            build(opt,spec,inputs,resources)

if __name__=='__main__':
    main()
