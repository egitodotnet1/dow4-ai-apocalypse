"""Embed base-colour (and optional normal) textures into named materials of a GLB.

    python -I tools/glb_set_textures.py IN.glb OUT.glb MAT=albedo.dds[,normal.dds] [MAT2=...] [--max 2048]

DDS/PNG/TGA are read with Pillow, resized to --max, stored as PNG inside the GLB. Geometry, skin and every other
material are untouched. MAT may be '*' to apply to all materials that have no texture yet.
"""
import io
import json
import struct
import sys

from PIL import Image


def main(argv):
    src, dst = argv[0], argv[1]
    mx = 2048
    pairs = []
    rest = argv[2:]
    if "--max" in rest:
        i = rest.index("--max"); mx = int(rest[i + 1]); rest = rest[:i] + rest[i + 2:]
    for a in rest:
        k, v = a.split("=", 1); pairs.append((k, v.split(",")))
    b = open(src, "rb").read()
    jl = struct.unpack("<I", b[12:16])[0]
    G = json.loads(b[20:20 + jl])
    bl = struct.unpack("<I", b[20 + jl:24 + jl])[0]
    BIN = bytearray(b[28 + jl:28 + jl + bl])
    G.setdefault("images", []); G.setdefault("textures", []); G.setdefault("samplers", [{}])
    cache = {}

    def tex(path, keep_alpha=False):
        if (path, keep_alpha) in cache:
            return cache[(path, keep_alpha)]
        im = Image.open(path); im.load()
        # Darktide *_bcm keeps a material mask in alpha (12-10: read as holes) -> colour maps are stored RGB
        im = im.convert("RGBA" if keep_alpha and im.mode in ("RGBA", "LA", "P") else "RGB")
        if max(im.size) > mx:
            im.thumbnail((mx, mx))
        buf = io.BytesIO(); im.save(buf, "PNG"); data = buf.getvalue()
        while len(BIN) % 4:
            BIN.append(0)
        G["bufferViews"].append({"buffer": 0, "byteOffset": len(BIN), "byteLength": len(data)})
        BIN.extend(data)
        G["images"].append({"bufferView": len(G["bufferViews"]) - 1, "mimeType": "image/png"})
        G["textures"].append({"source": len(G["images"]) - 1, "sampler": 0})
        cache[(path, keep_alpha)] = len(G["textures"]) - 1
        return cache[(path, keep_alpha)]

    done = []
    for k, files in pairs:
        for m in G.get("materials", []):
            pbr = m.setdefault("pbrMetallicRoughness", {})
            if k != m.get("name") and not (k == "*" and "baseColorTexture" not in pbr):
                continue
            pbr["baseColorTexture"] = {"index": tex(files[0])}
            pbr.pop("baseColorFactor", None)
            if len(files) > 1 and files[1]:
                m["normalTexture"] = {"index": tex(files[1])}
            done.append(m.get("name"))
    while len(BIN) % 4:
        BIN.append(0)
    G["buffers"][0]["byteLength"] = len(BIN)
    js = json.dumps(G, separators=(",", ":")).encode(); js += b" " * (-len(js) % 4)
    out = struct.pack("<III", 0x46546C67, 2, 28 + len(js) + len(BIN))
    out += struct.pack("<II", len(js), 0x4E4F534A) + js + struct.pack("<II", len(BIN), 0x004E4942) + bytes(BIN)
    open(dst, "wb").write(out)
    print(json.dumps({"out": dst, "textured_materials": done}))


if __name__ == "__main__":
    main(sys.argv[1:])
