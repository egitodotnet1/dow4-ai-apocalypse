# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Build the standalone offline livery review with Python 3.10 or newer."""
from pathlib import Path
import base64
import hashlib
import json
import zlib

ROOT=Path(__file__).resolve().parent
SOURCE=ROOT.parents[1]/"Thunderhawk"/"Samples"


def verified(path,sha):
    data=path.read_bytes()
    if hashlib.sha256(data).hexdigest()!=sha:
        raise ValueError(f"Source changed in {path.name}")
    return data


def make():
    meta=json.loads((ROOT/"Details.json").read_text(encoding="utf8"))
    data=[]
    for i,build in enumerate(["104","105"]):
        p,=(SOURCE/build).rglob("*.png")
        geom=verified(ROOT/f"Mesh{i}.bin",meta["mesh"]["variants"][i]["surface"])
        png=verified(p,meta["source"][build])
        for k,v in [(f"mesh{i}",zlib.compress(geom,6)),(f"map{i}",png)]:
            data.append('<script type="application/octet-stream" id="'+k+'">\n'+base64.encodebytes(v).decode("ascii")+'</script>')
    code=(ROOT/"gunship.js").read_text(encoding="utf8")
    layout=(ROOT/"gunship.html").read_text(encoding="utf8")
    csp=base64.b64encode(hashlib.sha256(code.encode("utf8")).digest()).decode("ascii")
    page=layout.replace("@HASH@",csp).replace("@META@",json.dumps(meta,ensure_ascii=True)).replace("@DATA@","\n".join(data)).replace("@CODE@",code)
    return page.encode("utf8")


if __name__=="__main__":
    result=make()
    print("Writing",len(result),"bytes",hashlib.sha256(result).hexdigest())
    (ROOT/"Review.html").write_bytes(result)
