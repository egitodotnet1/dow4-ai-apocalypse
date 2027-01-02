# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Independently compare all referenced Falcon local-pose deltas with the actual GLB channels."""
from pathlib import Path
import json
import sys
import struct
import numpy as np

import argparse
import hashlib
ROOT=Path(__file__).resolve().parent
CODE=ROOT.parents[1]/"AIA/AIA-Sessions/Council/CloudImports"
TOOLS=ROOT.parents[1]/"AIA/DoW4-UA-Port/tools"
sys.path[:0]=[str(CODE),str(TOOLS)]
from whm_read import WhmModel,quat_to_mat
from sources import Problem,require
import target_profiles as adapt
import relic_data as rd
from whm_whe import WheFile

FILES={}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def read(path):
    return json.loads(path.read_text(encoding="utf8"))


def select(folder):
    for unit,(stem,pin,other) in adapt.KNOWN.items():
        source=folder/unit/"source"
        whm=source/(stem+".whm")
        whe=source/(stem+".whe")
        require(digest(whm)==pin and digest(whe)==other,"Unexpected "+unit+" pair")
        FILES[whm.stem]=whm
        if unit in adapt.EXPECTED:
            provider=source/adapt.FALCON
            require(digest(provider)==adapt.FALCON_HASH,"Unexpected Falcon provider")
            FILES[provider.stem]=provider


X=np.diag([-1,1,1,1])


def channels(path):
    data=path.read_bytes()
    m,v,n,b,t=struct.unpack_from("<4sIII4s",data)
    require((m,v,n,t)==(b"glTF",2,len(data),b"JSON"),"GLB")
    model=json.loads(data[20:20+b])
    require(all("uri"not in x for x in model.get("images",[])+model["buffers"]),"non-embedded texture")
    def arr(index):
        a=model["accessors"][index]
        view=model["bufferViews"][a["bufferView"]]
        start=28+b+view.get("byteOffset",0)+a.get("byteOffset",0)
        width={"SCALAR":1,"VEC3":3,"VEC4":4}[a["type"]]
        require(a["componentType"]==5126 and "byteStride"not in view,"unexpected animation data")
        x=np.frombuffer(data,"<f4",a["count"]*width,start).reshape(-1,width)
        require(np.isfinite(x).all(),"NaN")
        return x
    takes={}
    for a in model["animations"]:
        parts={}
        for c in a["channels"]:
            s=a["samplers"][c["sampler"]]
            target=c["target"]
            joint=model["nodes"][target["node"]]["name"]
            k=joint.lower(),target["path"]
            require(k not in parts,"duplicate channel")
            parts[k]=(arr(s["input"]).ravel(),arr(s["output"]))
        require(a["name"]not in takes,"repeated take")
        takes[a["name"]]=parts
    return model,takes


def trial(unit,actor,donor,folder):
    model,takes=channels(folder/(unit+".glb"))
    d=read(folder/"model.json")
    extern={k:v for k,v in d["clips"].items()if "bind_transfer"in v}
    require(set(extern)==adapt.EXPECTED[unit],"reference coverage")
    whe=WheFile(str(FILES[Path(adapt.KNOWN[unit][0]).name].with_suffix(".whe")))
    declared=rd.whe_references(whe)
    require(set(declared)==set(extern),"WHE aliases")
    total=0
    proof={}
    for name,ref in extern.items():
        _,(p,clip)=declared[name]
        require(p==adapt.FALCON and clip.lower()==name.lower(),"WHE provider")
        original=donor.anim_data[donor.find_anim(clip)]
        n=original["frames"]
        grid=np.linspace(0.,1.,n)
        animation=takes.get(name,{})
        transferred={}
        absent=set()
        for bone,(pos,rot) in original["bones"].items():
            if not (len(pos) or len(rot)):continue
            dst=actor.bone_by_name(bone)
            if dst is None:
                unbound=ref["bind_transfer"]["unbound"][bone]
                require(unbound=={"position":pos.tolist(),"rotation":rot.tolist()},"unbound keys changed")
                absent.add(bone)
            else:
                src=donor.bone_by_name(bone)
                transferred[bone]=(src,dst)
                for key,values in (("translation",pos),("rotation",rot)):
                    require(((bone,key)in animation)==bool(len(values)),"missing or extra GLB channel")
                    if len(values):
                        times,arr=animation[bone,key]
                        require(len(arr)==n and np.allclose(times,grid*original["duration"],atol=1e-6),
                                "time grid changed")
        require(absent==set(ref["bind_transfer"]["unbound"]),"unexpected unbound data")
        require(set(k[0]for k in animation)==set(transferred),"a joint gained a channel")
        worst=0.
        if transferred:
            for frame,t in enumerate(grid):
                donor_pose=donor.posed_world(donor.find_anim(clip),t)
                for bone,(src,dst)in transferred.items():
                    played=donor_pose[src.idx]
                    if src.parent>=0:played=np.linalg.solve(donor_pose[src.parent],played)
                    original_delta=np.linalg.solve(src.local,played)
                    node=model["nodes"][dst.idx]
                    require(node["name"].lower()==bone,"wrong target node")
                    tkey,rkey=(bone,"translation"),(bone,"rotation")
                    actual=np.eye(4)
                    q=animation[rkey][1][frame] if rkey in animation else node["rotation"]
                    actual[:3,:3]=quat_to_mat(np.array(q,dtype=float))
                    actual[:3,3]=animation[tkey][1][frame] if tkey in animation else node["translation"]
                    replayed=np.linalg.solve(dst.local,X@actual@X)
                    worst=max(worst,float(np.max(np.abs(original_delta-replayed))))
                    total+=1
        require(worst<3e-5,(name,worst))
        proof[name]={"frames":n,"mapped":list(transferred),"unbound":sorted(absent),
                     "visibilityOnly":not bool(transferred),"maxLocalError":worst}
    return {"jointFrames":total,"clips":proof}


def reject(fn):
    try:fn()
    except Problem:return 1
    raise ValueError("unexpected acceptance")


def test_negative():
    n=0
    donor=WhmModel(str(FILES["falcon_grav_tank"]))
    target=WhmModel(str(FILES["vyper_codex"]))
    death=donor.anim_data["DEATH_1"]
    for provider,sha,label in (("other.whm",adapt.FALCON_HASH,"death_1"),(adapt.FALCON,"0"*64,"death_1"),
                                (adapt.FALCON,adapt.FALCON_HASH,"idle_1_hull")):
        n+=reject(lambda:adapt.adapt(adapt.VYPER,provider,sha,target,donor,"DEATH_1",death,label))
    target.bones[2].pos[0]+=0.02
    n+=reject(lambda:adapt.compare_chain(target,donor,"grav_tank_body"))
    for ident in adapt.KNOWN:
        keys=adapt.KNOWN[ident]
        path=FILES[Path(keys[0]).name]
        n+=reject(lambda:adapt.identify(dict(id=ident,animator=keys[0]),dict(whm=path,whe=path)))
    class Empty:
        @staticmethod
        def choices(candidates):return []
    class Dummy:catalog=Empty()
    model=rd.get_model(FILES["trygon"],True)
    mesh=rd.meshes(model)
    bindings={k:rd.binding(model,s)for k,s in mesh.items()}
    def control():return adapt.control(model,Dummy(),mesh,bindings)
    require(control()["joint"]==7,"neck")
    p=model.slices[9]
    p.uv[1,0]=0.7
    n+=reject(control)
    p.uv[1,0]=p.uv[0,0]
    bindings[9,0][0][0,0]=6
    n+=reject(control)
    bindings[9,0][0][0,0]=7
    p.groups[0]["texture"]="changed"
    n+=reject(control)
    p.groups[0]["texture"]="08 - default"
    Dummy.catalog.choices=lambda _:["08 - default.png"]
    n+=reject(control)
    return n


def check(folder):
    require(digest(FILES["falcon_grav_tank"])==adapt.FALCON_HASH,"Reference changed")
    donor=WhmModel(str(FILES["falcon_grav_tank"]))
    result={}
    for unit in [adapt.VYPER,adapt.PRISM]:
        actor=WhmModel(str(FILES[Path(adapt.KNOWN[unit][0]).name]))
        result[unit]=trial(unit,actor,donor,folder/unit)
    audit={"adapter":digest(CODE/"target_profiles.py"),"checked":result,
           "mode":"Local joint deltas compared against independently sampled Falcon transforms",
           "negative":test_negative(),"live":False}
    print(json.dumps(audit,ensure_ascii=True,allow_nan=False,indent=2))


if __name__=="__main__":
    command=argparse.ArgumentParser(description=__doc__)
    command.add_argument("conversion",type=Path,help="complete local --aia-adapt conversion with its original source folders")
    args=command.parse_args()
    select(args.conversion)
    check(args.conversion)
