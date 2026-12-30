"""dominus_mat_maps.py - find the original texture maps of Dominus materials in the AssetRipper project (2026-12-09).

The donor .glb files kept only the colour texture. The Unity materials (Assets\\Material\\*.mat) also name a normal map
(_BumpMap), a specular/gloss map (_SpecGlossMap, alpha = gloss) and, with _OCCLUSION_FROM_ALBEDO_ALPHA, occlusion in the
colour map's alpha. This resolves a material name to those files.

Usage:
  python -I dominus_mat_maps.py MATERIAL_NAME [MATERIAL_NAME ...]      (names as in the glb, e.g. "Legio Gryphonicus Warlord Body")
  python -I dominus_mat_maps.py --json OUT.json MATERIAL_NAME ...
The GUID index is cached in tools\\dominus_texture_guids.json (built on first run, ~16k .meta files).
"""
import glob, json, os, re, sys

PROJ = os.path.join(os.getcwd(), 'ExportedProject', 'Assets')
CACHE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "dominus_texture_guids.json")
SLOTS = ["_MainTex", "_BumpMap", "_SpecGlossMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap"]


def guid_index():
    if os.path.exists(CACHE):
        return json.load(open(CACHE, encoding="utf-8"))
    idx = {}
    for meta in glob.glob(os.path.join(PROJ, "Texture2D", "*.meta")):
        try:
            head = open(meta, encoding="utf-8", errors="replace").read(300)
        except OSError:
            continue
        m = re.search(r"guid: ([0-9a-f]{32})", head)
        if m:
            idx[m.group(1)] = os.path.join("Texture2D", os.path.basename(meta)[:-5])
    json.dump(idx, open(CACHE, "w", encoding="utf-8"))
    return idx


def material_maps(name, idx):
    path = os.path.join(PROJ, "Material", name + ".mat")
    if not os.path.exists(path):
        return {"material": name, "error": "no .mat with this name"}
    txt = open(path, encoding="utf-8", errors="replace").read()
    out = {"material": name, "mat": path}
    m = re.search(r"m_ShaderKeywords: ([^\n]*)", txt)
    out["keywords"] = m.group(1).strip() if m else ""
    for slot, fid, guid in re.findall(r"^\s+(_\w+):\s*\r?\n\s+m_Texture: \{fileID: (\d+)(?:, guid: ([0-9a-f]{32}))?", txt, re.M):
        if slot in SLOTS and guid:
            rel = idx.get(guid)
            out[slot] = os.path.join(PROJ, rel) if rel else "missing guid " + guid
    for k in ("_Glossiness", "_GlossMapScale", "_BumpScale", "_OcclusionStrength", "_Metallic"):
        m = re.search(r"- " + k + r": ([-0-9.eE]+)", txt)
        if m: out[k] = float(m.group(1))
    m = re.search(r"- _SpecColor: \{r: ([-0-9.eE]+), g: ([-0-9.eE]+), b: ([-0-9.eE]+)", txt)
    if m: out["_SpecColor"] = [float(x) for x in m.groups()]
    return out


def main():
    args = sys.argv[1:]
    jout = None
    if args[:1] == ["--json"]:
        jout, args = args[1], args[2:]
    idx = guid_index()
    res = [material_maps(n, idx) for n in args]
    for r in res:
        print(r["material"])
        for k, v in r.items():
            if k != "material": print(f"   {k}: {v}")
    if jout:
        json.dump(res, open(jout, "w", encoding="utf-8"), indent=1)


if __name__ == "__main__":
    main()
