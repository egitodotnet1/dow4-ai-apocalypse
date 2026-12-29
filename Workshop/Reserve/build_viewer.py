# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Build the self-contained WebGL review from audited, local converted data. Python 3.10+."""
from pathlib import Path
import argparse
import base64
import hashlib
import json
import sys

ROOT=Path(__file__).resolve().parent
sys.path.insert(0,str(ROOT))
from check import run,read,require

STATES={
    "eldar_vypers":[("Bright lance","bright_lance"),("Shuriken cannon","shuriken_cannon"),
                    ("Scatter laser","scatter_laser"),("Starcannon","star_cannon"),("Missile launcher","missile_launcher")],
    "eldar_fire_prism":[("Twin shuriken","standard weapon_hull_twinlink_shuriken"),
                        ("Shuriken cannon","standard weapon_hull_shuriken_cannon")],
    "tyranids_carnifex_tervigon":[("Scything claws","body_1 lower_scything_claws"),("Crushing claws","body_1 crashing_claws"),
                   ("Venom cannon","body_1 venom_cannon"),("Barbed strangler","body_1 barbed_strangler"),
                   ("Devourer","body_1 devourer")],
}


def looks(item,model):
    sets={}
    for name,key in STATES.get(item["id"],[]):
        allow=set()
        for state in key.split():
            vis=model["clips"]["vis_"+state]["visibility"]
            for row in model["slices"]:
                if vis.get(row["name"],[[0,0]])[0][1]>0.5:
                    allow.add(row["slice"])
        require(allow,name)
        sets[name]=sorted(allow)
    base=[s["slice"] for s in model["slices"] if s["visible_at_default"]]
    full=[s["slice"] for s in model["slices"]]
    if base!=full and base not in sets.values():
        sets["GLB default"]=base
    sets["All exported parts" if sets else "Complete body"]=full
    return sets


def safe_info(data):
    return json.dumps(data,ensure_ascii=True,separators=(",",":")).replace("<",r"\u003c").replace(">",r"\u003e")


def build():
    rows=run()
    blobs={}
    def block(data):
        key="b"+hashlib.sha256(data).hexdigest()
        if key not in blobs:
            blobs[key]=base64.encodebytes(data).decode("ascii")
        return key
    for r in rows:
        folder=ROOT/r["id"]
        model=read(folder/"model.json")
        r["file"]=block((folder/(r["id"]+".glb")).read_bytes())
        r["looks"]=looks(r,model)
        r["masks"]={}
        for f in sorted((folder/"textures").glob("*_layer_*.png")):
            slot,_,layer=f.stem.split("_")
            if int(layer)<5:
                r["masks"].setdefault(str(int(slot)),{})[layer]=block(f.read_bytes())
        r["external"]=[k for k,v in model["clips"].items() if "bind_transfer" in v]
    body=(ROOT/"studio.html").read_text(encoding="utf8")
    code=(ROOT/"studio.js").read_text(encoding="utf8")
    require("</script" not in code.lower(),"Unexpected script terminator")
    fingerprint=base64.b64encode(hashlib.sha256(code.encode("utf8")).digest()).decode("ascii")
    data='<script id="catalog" type="application/json">'+safe_info(rows)+'</script>\n'
    data+="\n".join(f'<script id="{k}" type="application/octet-stream">\n{b}</script>' for k,b in blobs.items())
    require(all(body.count(key)==1 for key in ("@HASH@","@CODE@","@DATA@")),"Unexpected template")
    return body.replace("@HASH@",fingerprint).replace("@CODE@",code).replace("@DATA@",data).encode("utf8")


if __name__=="__main__":
    command=argparse.ArgumentParser(description=__doc__)
    command.add_argument("page",type=Path,nargs="?",default=ROOT/"Review.html",help="new HTML file")
    args=command.parse_args()
    if args.page.exists() or args.page.suffix.lower()!=".html":
        command.error("Choose a new HTML path.")
    data=build()
    with args.page.open("xb") as file:
        file.write(data)
    print(f"Review ready in {args.page.name} ({len(data):,} bytes)")
