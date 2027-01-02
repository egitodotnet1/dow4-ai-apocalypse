# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Read the tool registry. Round-trip four included GLBs and optionally a Sunreach asset directory."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

ROOT=Path(__file__).resolve().parents[1]
TOOLS=ROOT/'AIA/DoW4-UA-Port/tools'
RESERVE=ROOT/'Workshop/Reserve'

def need(ok,detail):
    if not ok:
        raise SystemExit(detail)

def sha(p):
    with p.open('rb') as stream:
        return hashlib.file_digest(stream,'sha256').hexdigest()

def sources():
    seen=set()
    with (ROOT/'manifests/tools.tsv').open(encoding='utf-8',newline='') as f:
        for row in csv.DictReader(f,delimiter='\t'):
            path=(TOOLS/row['Tool']).resolve()
            need(path.is_relative_to(TOOLS) and path not in seen and path.is_file(),path)
            need(path.suffix=='.py' and sha(path)==row['SHA256'] and path.stat().st_size==int(row['Bytes']),path)
            compile(path.read_bytes(),str(path),'exec')
            seen.add(path)
    need(seen,'No tools')
    return len(seen)

def counts(path,scene):
    with path.open('rb') as f:
        magic,version,n,size,kind=struct.unpack('<4s4I',f.read(20))
        need(magic==b'glTF' and version==2 and n==path.stat().st_size and kind==0x4e4f534a,path)
        gltf=json.loads(f.read(size))
    select=set()
    if scene=='all':
        select=set(range(len(gltf['nodes'])))
    else:
        index=gltf.get('scene',0) if scene=='default' else int(scene)
        todo=list(gltf['scenes'][index]['nodes'])
        while todo:
            i=todo.pop()
            need(i not in select,path)
            select.add(i)
            todo.extend(gltf['nodes'][i].get('children',[]))
    verts=indices=0
    for i in select:
        node=gltf['nodes'][i]
        if 'mesh' in node:
            for prim in gltf['meshes'][node['mesh']]['primitives']:
                need(prim.get('mode',4)==4,path)
                v=gltf['accessors'][prim['attributes']['POSITION']]['count']
                verts+=v
                indices+=gltf['accessors'][prim['indices']]['count'] if 'indices' in prim else v
    need(indices>0 and indices%3==0,path)
    return verts,indices//3

def check_static(root,source,scene='default'):
    import mkm_info
    import numpy as np
    from PIL import Image
    n=source.stem
    dest=root/(n+'-'+scene)
    process=subprocess.run([sys.executable,'-I','-B',str(TOOLS/'glb2mkm.py'),str(source),str(dest),n,
                            '--max-tex','32768','--scene',scene],cwd=root,capture_output=True,text=True,timeout=180)
    need(process.returncode==0,process.stderr[-1200:])
    mesh=dest/(n+'.mkmesh')
    mats,subs=mkm_info.read_mkm(str(mesh))
    nv,ni=0,0
    textures=set()
    for s in subs:
        v=len(s['pos'])
        need(v>0 and len(s['idx'])%3==0 and min(s['idx'])>=0 and max(s['idx'])<v,n)
        need(all(len(s[k])==v and np.isfinite(s[k]).all() for k in ('pos','uv','nrm')),n)
        nv+=v
        ni+=len(s['idx'])
        a=mats[s['mat']]['albedo']
        path=(dest/a).resolve()
        need(a and path.is_relative_to(dest) and path.is_file(),(n,a))
        with Image.open(path) as image:
            image.verify()
        textures.add(a)
    need((nv,ni//3)==counts(source,scene),(n,nv,ni//3,counts(source,scene)))
    copy=dest/'copy.mkmesh'
    mkm_info.write_mkm(str(copy),mats,subs)
    need(sha(copy)==sha(mesh),n)
    return dict(vertices=nv,triangles=ni//3,textures=len(textures),materials=len(mats))

def check_skins(root,assets):
    import mkskin_io
    import numpy as np
    stats=dict(files=0,vertices=0,triangles=0)
    with (ROOT/'AIA/AIA-Sessions/SunreachConquest/Runtime-assets.tsv').open(encoding='utf8',newline='') as f:
        for row in csv.DictReader(f,delimiter='\t'):
            p=(assets/row['Path']).resolve()
            if p.suffix!='.mkskin':
                continue
            need(p.is_relative_to(assets) and p.is_file() and sha(p)==row['SHA256'],p)
            model=mkskin_io.read(str(p))
            v=model['verts']
            ni=model['idx']
            need(len(ni)>0 and len(ni)%3==0 and max(ni)<len(v),p)
            need(all(np.isfinite(v[k]).all() for k in ('p','n','uv','bw')) and
                 np.isfinite(model['binds']).all() and v['bi'].max()<len(model['names']),p)
            out=root/('sample'+str(stats['files'])+'.mkskin')
            mkskin_io.write(str(out),model['names'],model['binds'],v['p'],v['n'],v['uv'],v['bi'],v['bw'],ni,model['slots'])
            need(sha(out)==row['SHA256'],p)
            stats['files']+=1
            stats['vertices']+=len(v)
            stats['triangles']+=len(ni)//3
    need(stats['files']==17,'Sunreach skin count')
    return stats

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--assets',type=Path,help='Optional extracted AIA.Sunreach asset directory')
    ap.add_argument('--source-only',action='store_true',help='Validate scripts without NumPy or Pillow')
    args=ap.parse_args()
    need(not (args.source_only and args.assets),'Choose either --assets or --source-only')
    checks={'tools':sources()}
    sys.path.insert(0,str(TOOLS))
    if not args.source_only:
        with tempfile.TemporaryDirectory(prefix='aia-model-check-') as folder:
            d=Path(folder).resolve()
            checks['static']={p.stem:check_static(d,p) for p in sorted(RESERVE.glob('*/*.glb'))}
            need(len(checks['static'])==4,'Supply the four Reserve GLBs')
            example=RESERVE/'tyranids_carnifex_tervigon/tyranids_carnifex_tervigon.glb'
            tests={k:check_static(d,example,k) for k in ['all','0','1']}
            need(tests['0']==checks['static'][example.stem] and tests['all']['triangles']>tests['0']['triangles'],'Tervigon scene selection')
            for bad in ('-1','2','unknown'):
                output=d/'rejected'
                trial=subprocess.run([sys.executable,'-I','-B',str(TOOLS/'glb2mkm.py'),str(example),str(output),'invalid',
                                      '--scene',bad],cwd=d,capture_output=True,text=True,timeout=45)
                need(trial.returncode==2 and 'scene' in trial.stderr and not output.exists(),bad)
            checks['tervigonScenes']=tests
            if args.assets:
                checks['skins']=check_skins(d,args.assets.resolve())
    print(json.dumps(checks,indent=2))

if __name__=='__main__':
    main()
