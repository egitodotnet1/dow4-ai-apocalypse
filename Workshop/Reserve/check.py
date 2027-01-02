# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Read the four delivered GLBs and match the decoded materials, motions and receipts offline."""
from pathlib import Path
import hashlib
import json
import struct

ROOT=Path(__file__).resolve().parent
UNITS=("eldar_vypers","eldar_fire_prism","tyranids_trygon","tyranids_carnifex_tervigon")


def require(ok,message):
    if not ok:
        raise ValueError(message)


def read(path):
    return json.loads(path.read_text(encoding="utf8"))


def sha(data):
    return hashlib.sha256(data).hexdigest()


def checked(root,name):
    p=root/name
    require(name and p.resolve().is_relative_to(root.resolve()) and not p.is_symlink() and
            p.is_file() and p.relative_to(root).as_posix()==name,name)
    return p.read_bytes()


def unpack(data):
    tag,version,size,amount,kind=struct.unpack_from("<4sIII4s",data)
    require((tag,version,size,kind)==(b"glTF",2,len(data),b"JSON"),"Unexpected GLB header")
    g=json.loads(data[20:20+amount])
    content,kind=struct.unpack_from("<I4s",data,20+amount)
    block=data[28+amount:]
    require(kind==b"BIN\x00" and len(block)==content and len(g["buffers"])==1,"GLB block")
    require(all("uri" not in t for t in g["buffers"]+g["images"]),"Unexpected external resource")
    for v in g["bufferViews"]:
        require(v["buffer"]==0 and 0<=v.get("byteOffset",0)<len(block) and v["byteLength"]>0 and
                v.get("byteOffset",0)+v["byteLength"]<=len(block),"Buffer bounds")
    widths={"SCALAR":1,"VEC2":2,"VEC3":3,"VEC4":4,"MAT4":16}
    for a in g["accessors"]:
        view=g["bufferViews"][a["bufferView"]]
        n=a["count"]*widths[a["type"]]*{5123:2,5125:4,5126:4}[a["componentType"]]
        require(n>0 and "byteStride" not in view and 0<=a.get("byteOffset",0)<=view["byteLength"]-n,
                "Accessor bounds")
    return g,block


def inspect(folder):
    name=folder.name
    ledger=read(folder/"manifest.json")
    require(ledger["entity"]==name and ledger["schema"]=="aia.converted.1",name)
    actual={p.relative_to(folder).as_posix() for p in folder.rglob("*") if p.is_file() and
            p!=folder/"manifest.json" and p.suffix in (".glb",".png",".json")}
    require(actual==set(ledger["files"]),f"Inventory mismatch in {name}")
    for path,fingerprint in ledger["files"].items():
        require(sha(checked(folder,path))==fingerprint,"Digest mismatch for "+path)
    model=read(folder/"model.json")
    audit=read(folder/"audit.json")
    data=checked(folder,name+".glb")
    glb,block=unpack(data)
    extras=glb["asset"]["extras"]
    require(name==extras["entity"] and extras["animator"]==ledger["animator"] and
            extras["receipt"]=="manifest.json" and extras["sourceDetails"]=="model.json" and
            extras["notices"]=="../Notices/" and (folder.parent/"Notices/LICENSE").is_file(),"Identity")
    require(len(glb["skins"][0]["joints"])==len(model["bones"])==audit["bones"],"Rig size")
    require(len(model["markers"])==audit["markers"],"Marker count")
    require(len(glb["materials"])==len(glb["images"])==len(model["materials"]),"Material count")
    for i,m in enumerate(glb["materials"]):
        ref=m["pbrMetallicRoughness"]["baseColorTexture"]["index"]
        image=glb["images"][glb["textures"][ref]["source"]]
        v=glb["bufferViews"][image["bufferView"]]
        start=v.get("byteOffset",0)
        png=block[start:start+v["byteLength"]]
        require(png.startswith(b"\x89PNG\r\n\x1a\n") and image["mimeType"]=="image/png" and
                png==checked(folder,f"textures/{i:03d}_albedo.png"),"Albedo mismatch")
        mat=model["materials"][m["name"].lower()]
        for layer in mat.get("layers") or []:
            require(f"textures/{i:03d}_layer_{layer}.png" in actual,"Missing material layer")
    anim={x["name"]:x for x in glb["animations"]}
    require(len(anim)==len(glb["animations"]) and set(anim)==set(audit["matched"]),"Motion set")
    remaining=set(audit["visibility_only"])
    require(set(model["clips"])==set(anim)|remaining and not (remaining & set(anim)),"Sidecar motion set")
    require(audit["mode"]=="all" and audit["live_check"]=="not run","Review status")
    count=0
    for key,clip in anim.items():
        frames=clip["extras"]["frames"]
        require(audit["matched"][key]["frames"]==list(range(frames)) and frames==model["clips"][key]["frames"],
                f"Frame coverage in {key}")
        require(clip["channels"] and len(clip["channels"])==len(clip["samplers"]),"Empty animation")
        for sampler in clip["samplers"]:
            require(all(glb["accessors"][sampler[f]]["count"]==frames for f in ("input","output")),"Key count")
        count+=frames
    triangles=0
    for mesh in glb["meshes"]:
        for p in mesh["primitives"]:
            n=glb["accessors"][p["indices"]]["count"]
            require(n%3==0 and 0<=p["material"]<len(glb["materials"]),"Invalid primitive")
            triangles+=n//3
    require(sum(x["triangles"] for x in audit["lod"].values())==triangles,"Triangle count")
    level=audit["lod"]["0"]
    require(0<=level["max_vertex_error"]<=audit["frame_tolerance"]<=5e-4,"Vertex tolerance")
    return [len(anim),len(remaining),count,count*level["vertices"],sum(x.endswith(".png") for x in actual)]


def run(root=ROOT):
    records=read(root/"units.json")
    require(tuple(row["id"] for row in records)==UNITS,"Unit order")
    totals=[0]*5
    for row in records:
        unit=row["id"]
        folder=root/unit
        require(sha(checked(folder,"manifest.json"))==row["receipt"],"Changed receipt for "+unit)
        counts=inspect(folder)
        require(counts==row["counts"],unit)
        totals=[a+b for a,b in zip(totals,counts)]
        print(f'{row["name"]:12} {counts[0]:2} skeletal clips   {counts[2]:5,} frames   {counts[4]:2} PNGs')
    require(totals==[122,23,10615,100638568,123],"Unexpected coverage")
    print("Passed. 122 skeletal and 23 visibility-only clips. The original export audits cover 10,615 frames.")
    return records


if __name__=="__main__":
    run()
