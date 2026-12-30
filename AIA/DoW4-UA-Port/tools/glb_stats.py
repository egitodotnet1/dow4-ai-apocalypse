"""Read-only: triangles, vertices, skins, clips and the largest texture of .glb files. Usage: python -I glb_stats.py FILE.glb ..."""
import io
import json
import struct
import sys

from PIL import Image

print("file\tverts\ttris\tskins\tclips\tmax_tex")
for p in sys.argv[1:]:
    d = open(p, "rb").read()
    n = struct.unpack_from("<I", d, 12)[0]
    j = json.loads(d[20:20 + n])
    binoff = 20 + n + 8
    acc = j.get("accessors", [])
    v = t = 0
    for m in j.get("meshes", []):
        for pr in m["primitives"]:
            v += acc[pr["attributes"]["POSITION"]]["count"]
            if "indices" in pr:
                t += acc[pr["indices"]]["count"] // 3
    mx = 0
    for im in j.get("images", []):
        try:
            if "bufferView" in im:
                bv = j["bufferViews"][im["bufferView"]]
                with Image.open(io.BytesIO(d[binoff + bv.get("byteOffset", 0): binoff + bv.get("byteOffset", 0) + bv["byteLength"]])) as x:
                    mx = max(mx, max(x.size))
            elif "uri" in im:
                import os
                with Image.open(os.path.join(os.path.dirname(p), im["uri"])) as x:
                    mx = max(mx, max(x.size))
        except Exception:
            pass
    print(f"{p.split(chr(92))[-1]}\t{v}\t{t}\t{len(j.get('skins', []))}\t{len(j.get('animations', []))}\t{mx}")
