# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Inspect one trusted AIA model in its rest pose. Values are estimates for planning, never GPU measurements."""
import argparse
import io
import json
import math
from pathlib import Path
import struct
import sys

import numpy as np

HEIGHTS=(32,64,128,256,512,1024)
VIEW=np.array([1.,1.,1.])/math.sqrt(3)
UP=np.array([-1.,2.,-1.])/math.sqrt(6)
AREA_LIMIT=1e-12
BATCH=75000

def check(test,detail):
    if not test:
        raise ValueError(detail)

def mip_bytes(w,h):
    """The second column assumes 16 bytes per 4x4 block including the smallest mips."""
    rgba=bc=0
    check(isinstance(w,int) and isinstance(h,int) and min(w,h)>0,'texture dimensions')
    while True:
        rgba+=w*h*4
        bc+=((w+3)//4)*((h+3)//4)*16
        if w==h==1:
            return rgba,bc
        w,h=max(1,w//2),max(1,h//2)

def parse_mk(data):
    at=0
    def take(n):
        nonlocal at
        check(0<=n<=len(data)-at,'truncated block')
        at+=n
        return memoryview(data)[at-n:at]
    def fields(fmt):
        return struct.unpack('<'+fmt,take(struct.calcsize('<'+fmt)))
    parts=[]
    if data[:4]==b'MKM1':
        take(4)
        nm,=fields('I')
        for _ in range(nm):
            for _ in range(3):
                take(fields('H')[0])
            take(1)
        for _ in range(fields('I')[0]):
            slot,nv,ni=fields('III')
            check(slot<nm and nv>0 and ni>0,'static mesh dimensions')
            pos=np.frombuffer(take(nv*12),'<f4').reshape(nv,3)
            take(nv*20)
            idx=np.frombuffer(take(ni*4),'<u4')
            parts.append((pos,idx))
    else:
        check(bytes(take(8))==b'MKSKIN01','expected MKM1 or MKSKIN01')
        nv,ni,nb,ns=fields('IIII')
        check(0<nb<=512 and 0<ns<=256 and ni>0 and nv>0,'skin dimensions')
        for _ in range(nb):
            take(fields('H')[0]+64)
        pos=np.ndarray((nv,3),dtype='<f4',buffer=take(nv*56),strides=(56,4))
        idx=np.frombuffer(take(ni*4),'<u4')
        start=0
        for _ in range(ns):
            first,n=fields('II')
            check(start==first and n%3==0 and n>0,'slot interval')
            start+=n
        check(start==ni,'skin extent')
        parts.append((pos,idx))
    check(parts and at==len(data),'geometry extent')
    return parts

def parse_glb(raw):
    """Packed glTF 2.0 triangle primitives with one binary buffer and no morphs."""
    path=Path(__file__).resolve().parents[1]/'AIA/DoW4-UA-Port/tools'
    if str(path) not in sys.path:
        sys.path.insert(0,str(path))
    from glb2mkm import local_matrix,accessor
    magic,ver,size,length,typ=struct.unpack_from('<4s4I',raw)
    check(magic==b'glTF' and ver==2 and size==len(raw) and typ==0x4e4f534a,'GLB header')
    g=json.loads(raw[20:20+length])
    n,typ=struct.unpack_from('<II',raw,20+length)
    check(typ==0x004e4942 and length+n+28==size and len(g['buffers'])==1,'GLB buffer')
    b=memoryview(raw)[28+length:]
    check(not any('sparse' in x for x in g['accessors']),'sparse accessors require a separate adapter')
    nodes=g['nodes']
    world={}
    roots=g['scenes'][g.get('scene',0)]['nodes']
    pending=[(i,np.eye(4))for i in roots]
    while pending:
        i,parent=pending.pop()
        check(i not in world,'duplicate node')
        world[i]=parent@local_matrix(nodes[i])
        pending.extend((child,world[i])for child in nodes[i].get('children',[]))
    parts=[]
    for i,m in world.items():
        node=nodes[i]
        if 'mesh' not in node:
            continue
        skin=g['skins'][node['skin']] if 'skin' in node else None
        if skin:
            count=len(skin['joints'])
            bind=accessor(g,b,skin['inverseBindMatrices']).reshape(count,4,4).transpose(0,2,1) if 'inverseBindMatrices' in skin else np.tile(np.eye(4),(count,1,1))
            bones=np.stack([world[j]@bind[h] for h,j in enumerate(skin['joints'])])
        for p in g['meshes'][node['mesh']]['primitives']:
            a=p['attributes']
            check(p.get('mode',4)==4 and not p.get('targets') and 'JOINTS_1' not in a,'unsupported primitive')
            v=accessor(g,b,a['POSITION'])
            ix=accessor(g,b,p['indices']).ravel() if 'indices'in p else np.arange(len(v))
            if skin:
                j=accessor(g,b,a['JOINTS_0']).astype(np.int64)
                w=accessor(g,b,a['WEIGHTS_0']).astype(np.float64)
                total=w.sum(1)
                check(np.all(total>0) and j.min()>=0 and j.max()<len(bones),'skin influences')
                w/=total[:,None]
                out=np.zeros_like(v,dtype=np.float64)
                for k in range(j.shape[1]):
                    q=bones[j[:,k]]
                    out+=w[:,k,None]*(np.einsum('vij,vj->vi',q[:,:3,:3],v)+q[:,:3,3])
            else:
                out=v@m[:3,:3].T+m[:3,3]
            parts.append((out,ix))
    return parts,g,b

def inspect(parts):
    check(parts,'empty model')
    verts=faces=zero=near=repeated=0
    limits=CounterHeights()
    lower=np.full(3,np.inf)
    upper=-lower
    ymin,ymax=np.inf,-np.inf
    for pos,ix in parts:
        check(pos.shape[1]==3 and len(pos)>0 and np.isfinite(pos).all(),'invalid positions')
        check(np.issubdtype(ix.dtype,np.integer) and ix.size>0 and ix.size%3==0 and ix.min()>=0 and ix.max()<len(pos),'invalid triangles')
        verts+=len(pos)
        faces+=ix.size//3
        lower=np.minimum(lower,np.min(pos,axis=0))
        upper=np.maximum(upper,np.max(pos,axis=0))
        y=np.einsum('ij,j->i',pos,UP)
        ymin,ymax=min(ymin,np.min(y)),max(ymax,np.max(y))
    h=max(float(ymax-ymin),1e-12)
    span=max(upper-lower)
    threshold=span*span*AREA_LIMIT
    for pos,ix in parts:
        idx=ix.reshape(-1,3)
        # An unordered index triple identifies a face only within this primitive or mesh buffer.
        triples=np.ascontiguousarray(np.sort(idx,axis=1),dtype='<u4').view('V12').ravel()
        repeated+=len(idx)-len(np.unique(triples))
        for j in range(0,len(idx),BATCH):
            p=pos[idx[j:j+BATCH]].astype('f8')
            v=np.cross(p[:,1]-p[:,0],p[:,2]-p[:,0])
            a=np.linalg.norm(v,axis=1)*.5
            nz=a>0
            zero+=int((~nz).sum())
            near+=int(((a<=threshold)&nz).sum())
            projection=np.abs(np.einsum('ij,j->i',v[nz],VIEW))*.5/(h*h)
            limits.count(projection)
    return dict(vertices=verts,triangles=faces,zero=zero,near=near,repeated=repeated,
                tiny=limits.values,span=round(float(span),7),height=round(h,7))

class CounterHeights:
    def __init__(self):
        self.values=[0 for _ in HEIGHTS]
    def count(self,area):
        for i,h in enumerate(HEIGHTS):
            self.values[i]+=int(np.count_nonzero(area<1.0/(h*h)))

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('file',type=Path,help='One GLB, MKM1 static mesh or MKSKIN01 rig')
    ap.add_argument('--copies',type=int,default=1,help='Fully visible instances at the same level')
    ap.add_argument('--texture',type=Path,action='append',default=[],help='Texture file to include once. Repeat as needed.')
    args=ap.parse_args()
    check(0<args.copies<=1000000,'invalid instance count')
    raw=args.file.read_bytes()
    parts=parse_glb(raw)[0] if raw[:4]==b'glTF' else parse_mk(raw)
    out=inspect(parts)
    out['tinyAtHeightsPx']=list(HEIGHTS)
    out['copies']=args.copies
    out['trianglesForCopies']=args.copies*out['triangles']
    out['note']='Subpixel estimates use a fixed isometric projection. This command includes only explicitly named textures.'
    if args.texture:
        from PIL import Image
        sizes=[]
        for path in sorted({x.resolve() for x in args.texture}):
            with Image.open(path)as image:
                sizes.append(mip_bytes(*image.size))
        out['textureBytesRGBA8Mips'],out['textureBytesBC7Mips']=map(sum,zip(*sizes))
    print(json.dumps(out,indent=2))

if __name__=='__main__':
    main()
