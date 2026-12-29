# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Opt-in adapters for exact AIA source pairs. Generic imports still require matching rest transforms."""
from __future__ import annotations
import copy
import hashlib
import numpy as np
from whm_read import quat_to_mat
from sources import require

VYPER = "eldar_vypers"
PRISM = "eldar_fire_prism"
TRYGON = "tyranids_trygon"
FALCON = "art/ebps/races/eldar/troops/falcon_grav_tank.whm"
FALCON_HASH = "1d9ba8be7b4c3b9f1d01230aa496ae41ec9be7ba80d3fdc2482b9a5e9d36e2b0"
KNOWN = {
    VYPER: ("art/ebps/races/eldar/troops/vyper_codex",
            "21708a7369de733c1cc8d6403c3925f194f4522ce8509fe249a966b78c3c87c7",
            "3f813c7465a4b001546e64ccdf896f35a8a12cf6d5c60bf8a75e2465024efa8d"),
    PRISM: ("art/ebps/races/eldar/troops/fire_prism_codex",
            "800d26b8861a19f46e359f2a566444990d746169747a0057b03024aafe7c517b",
            "81066378c80f4cb5364657133148cfcecbe544266da079fa78ffe621ca6243a8"),
    TRYGON: ("art/ebps/races/tyranids/troops/trygon",
             "8941dc16b308f4326a54e973bf154da1461c63a83b58c05219884e3901b480ae",
             "a471d2c8e8b4c1f37cde2a3d306bf456198da030291d43906187b11b95f00063")}
EXPECTED = {
    VYPER: {"death_1","idle_1_hull"},
    PRISM: {"aim_horizontal_left","aim_horizontal_main","aim_vertical_main","aim_vertical_right",
            "death_1","fire_twin","idle_1_hull","idle_1_twin","idle_2_twin","idle_3_twin"}}
TWIN = {"twin_linked_shur_cats_l", "twin_linked_shur_cats_r"}
UNBOUND = {PRISM:TWIN, VYPER:TWIN | {"grav_tank_jet_r", "grav_tank_jet_l", "grav_tank_turrett"}}


def identify(unit, paths):
    ident=unit["id"]
    if ident not in KNOWN:
        return None
    expected=KNOWN[ident]
    require(unit["animator"]==expected[0], "unexpected animator for recorded AIA pair")
    for kind,sha in zip(("whm","whe"),expected[1:]):
        require(hashlib.sha256(paths[kind].read_bytes()).hexdigest()==sha,"unknown "+kind+" for AIA adapter")
    return ident


def control(model, stage, meshes, bindings):
    """Omit one non-rendering control cuboid only after verifying all original source evidence."""
    found=[(i,s) for i,s in enumerate(model.slices) if s.name=="trygon_head-ctrl"]
    require(len(found)==1,"missing or duplicate head control")
    i,part=found[0]
    require(i==9 and (i,0) in meshes and sum(j==i for j,l in meshes)==1 and bindings[i,0] is not None,
            "changed control slice or binding")
    joints,weights=bindings[i,0]
    require(model.bones[7].name=="trygon_neck" and model.slice_bone(part)==7
            and np.all(joints[:,0]==7) and np.all(weights[:,0]==1)
            and not np.any(weights[:,1:]),"changed rigid neck link")
    require(part.vtype==37 and part.rsv2==0 and part.bidx is None and part.weights is None and not part.skin_bones,
            "control gained a skin")
    require(part.pos.shape==(36,3) and len(np.unique(part.pos,axis=0))==8 and part.uv.shape==(36,2)
            and np.isfinite(part.uv).all() and np.unique(part.uv,axis=0).shape==(1,2),"changed head controller")
    require(len(part.groups)==1 and part.groups[0]["idx"].shape==(12,3)
            and part.groups[0]["texture"]=="08 - default","unexpected control geometry")
    hidden={k for k,e in model.anim_data.items() if e["vis"][part.name].tolist()==[[0,0]]}
    require(hidden=={"synckill_4_1","synckill_4_2","synckill_4_3","synckill_4_5"}
            and len(model.anim_data)==33 and sum(e["vis"][part.name].tolist()==[[0,1]]
            for e in model.anim_data.values())==29,"unexpected control visibility")
    from collections import Counter
    _,index=np.unique(part.pos,axis=0,return_inverse=True)
    triangles=index.reshape(-1)[part.groups[0]["idx"]]
    counts=Counter(tuple(sorted((int(tri[n]),int(tri[(n+1)%3]))))
                   for tri in triangles for n in range(3))
    require(len(counts)==18 and set(counts.values())=={2},"control surface is not closed")
    ref="08 - default"
    shaders={k.lower():v.lower() for k,v in model.textures.items()}
    require(shaders.get(ref,ref)==ref and not any(
        shaders.get(g["texture"].lower(),g["texture"].lower())==ref
        for other in model.slices if other is not part for g in other.groups),"shared or replaced material")
    require(not stage.catalog.choices([ref+x for x in (".dds",".tga",".png",".rsh",".wtp","_default.wtp")]),
            "controller has an explicit material. Review it before excluding the surface.")
    return {"slice":i,"name":part.name,"triangles":12,"vertices":36,"unique_positions":8,
            "shader":ref,"reason":"rigid neck control with a single UV, no texture and no vertex skin stream",
            "joint":7,"parent":"trygon_neck","positions":part.pos.tolist(),"normals":part.nrm.tolist(),
            "uv":part.uv.tolist(),"indices":part.groups[0]["idx"].tolist(),"hidden_in":sorted(hidden),
            "scope":"GLB render surfaces only. The WHM, WHE and their visibility data remain intact."}


def multiply(a,b):
    a=np.asarray(a,dtype=np.float64)
    b=np.asarray(b,dtype=np.float64)
    return np.r_[a[3]*b[:3]+b[3]*a[:3]+np.cross(a[:3],b[:3]),a[3]*b[3]-a[:3]@b[:3]]


def normalized(q):
    norm=np.linalg.norm(q)
    require(np.isfinite(norm) and norm>1e-8,"invalid rotation")
    return np.asarray(q,dtype=np.float64)/norm


def compare_chain(target,source,name):
    t=target.bone_by_name(name)
    s=source.bone_by_name(name)
    require(t is not None and s is not None,"missing joint "+name)
    for _ in range(32):
        require(t.name.lower()==s.name.lower() and (t.parent<0)==(s.parent<0),"hierarchy mismatch "+name)
        require(np.linalg.norm(t.pos-s.pos)<0.0008 and
                np.max(np.abs(t.local[:3,:3]-s.local[:3,:3]))<0.000005,"unexpected bind change "+name)
        if t.parent<0:
            return
        t=target.bones[t.parent]
        s=source.bones[s.parent]
    raise ValueError("excessive joint depth")


def transfer_tracks(t,s,streams):
    """Apply B_target inverse(B_provider) to each keyed local transform."""
    mat=t.local[:3,:3]@s.local[:3,:3].T
    diff=normalized(multiply(normalized(t.quat),normalized(s.quat)*np.array([-1,-1,-1,1])))
    require(np.max(np.abs(quat_to_mat(diff)-mat))<1e-8,"rotation basis mismatch")
    output=[]
    for rot,keys in enumerate(streams):
        result=np.array(keys,dtype=np.float64,copy=True)
        if len(keys):
            if rot:
                for i,row in enumerate(keys):
                    result[i,1:]=normalized(multiply(diff,normalized(row[1:])))
            else:
                result[:,1:]=(keys[:,1:]-s.pos)@mat.T+t.pos
            require(np.array_equal(result[:,0],keys[:,0]) and np.isfinite(result).all(),"invalid adapted keys")
        output.append(result)
    return tuple(output)


def adapt(ident,source_path,sha,target,source,literal,data,alias):
    """Keep provider-only channels in the receipt. Never transfer a channel onto a guessed joint."""
    name=literal.lower()
    require(ident in EXPECTED and name in EXPECTED[ident] and alias.lower()==name and source_path==FALCON
            and sha==FALCON_HASH,"unapproved external reference")
    output=copy.deepcopy(data)
    note={"provider":source_path,"sha256":sha,"source_clip":literal,"rebased":[],"unbound":{},
          "mapping":"same joint and ancestor names, transfer local motion relative to rest"}
    wanted=UNBOUND[ident] if name=="death_1" else set()
    for k,streams in data["bones"].items():
        if not any(len(s) for s in streams):continue
        t=target.bone_by_name(k)
        if t is None:
            require(k in wanted and source.bone_by_name(k) is not None,"unexpected provider-only bone "+k)
            note["unbound"][k]={"position":streams[0].tolist(),"rotation":streams[1].tolist()}
            del output["bones"][k]
            continue
        compare_chain(target,source,k)
        s=source.bone_by_name(k)
        output["bones"][k]=transfer_tracks(t,s,streams)
        note["rebased"].append({"joint":k,"offset":float(np.linalg.norm(t.pos-s.pos)),
                                "pos_keys":len(streams[0]),"rot_keys":len(streams[1])})
    require(set(note["unbound"])==wanted,"unexpected missing track set")
    return output,note
