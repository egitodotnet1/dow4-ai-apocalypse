"""titan_maps.py - native-look texture sets for the AIA Titans (2026-12-09).

For every material of a converted Titan (.mkmesh from glb2mkm), find its original Dominus maps (dominus_mat_maps) and write,
next to the mesh (all 2048 px unless the source is smaller):
  <mat>__albedo.png   colour (from the original _MainTex, higher resolution than the glb copy)
  <mat>__normal.png   tangent-space normal, alpha = 255 (HDRP reads x = R * A)
  <mat>__maskmap.png  HDRP mask map: R metal (from the spec/metal mask), G occlusion, B 0, A smoothness
  <mat>__mask.png     ModKit team-colour mask: R primary, G secondary, B trim (cut from the Legion colours)
and rewrites the .mkmesh so each painted material names its mask and carries SourcePaint (flags bit 1).

Paint regions are found by colour (HSV) per livery; --preview writes a sheet to check the cut.
Usage: python -I titan_maps.py GLB MKMESH LIVERY [--preview OUT.png] [--only MAT] [--no-write]
LIVERY: gryphonicus (yellow primary, navy secondary, red trim) | banelord (red primary, black-steel secondary, bone trim)
"""
import argparse, json, os, re, struct, sys
import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mkm_info import read_mkm, write_mkm
import dominus_mat_maps as dmm

SIZE = 2048


def safe(name):
    return re.sub(r"[^A-Za-z0-9_.-]+", "_", name).strip("_") or "mat"


def glb_material_names(path):
    d = open(path, "rb").read()
    n = struct.unpack_from("<I", d, 12)[0]
    j = json.loads(d[20:20 + n])
    return [m.get("name", f"mat{i}") for i, m in enumerate(j.get("materials", []))]


def load(path, mode="RGBA", size=SIZE):
    im = Image.open(path).convert(mode)
    if max(im.size) > size:
        im = im.resize((size, size), Image.LANCZOS)
    return np.asarray(im).astype(np.float32) / 255.0


def hsv(rgb):
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    mx = rgb.max(-1); mn = rgb.min(-1); d = mx - mn + 1e-6
    h = np.where(mx == r, ((g - b) / d) % 6, np.where(mx == g, (b - r) / d + 2, (r - g) / d + 4)) * 60.0
    s = np.where(mx > 1e-4, (mx - mn) / (mx + 1e-6), 0)
    return h, s, mx


def smooth(m, k=2):
    """small box blur so the cut has soft edges (k pixels)."""
    from PIL import ImageFilter
    im = Image.fromarray((np.clip(m, 0, 1) * 255).astype(np.uint8)).filter(ImageFilter.BoxBlur(k))
    return np.asarray(im).astype(np.float32) / 255.0


def despeckle(m, k=5):
    """median filter: drops speckle (brass texels that pass the colour test) and keeps solid painted plates."""
    from PIL import ImageFilter
    im = Image.fromarray((m.astype(np.uint8) * 255)).filter(ImageFilter.MedianFilter(k))
    return (np.asarray(im) > 127).astype(np.float32)


def paint_masks(rgb, livery, metal):
    h, s, v = hsv(rgb)
    painted = metal < 0.5                              # bare metal (bronze, steel) is never painted
    if livery == "gryphonicus":
        prim = (h > 40) & (h < 62) & (s > 0.55) & (v > 0.45)          # Legio yellow: bright and saturated (brass is darker, browner)
        sec = (h > 195) & (h < 250) & (s > 0.18) & (v > 0.06) & (v < 0.70)   # navy blue
        trim = ((h < 14) | (h > 340)) & (s > 0.45) & (v > 0.18)       # red details
    elif livery == "banelord":
        prim = ((h < 16) | (h > 335)) & (s > 0.40) & (v > 0.12)       # blood-red armour plates
        sec = np.zeros_like(prim)                                     # 12-09: dark steel stays steel (the grey rule speckled everything)
        trim = np.zeros_like(prim)                                    # bone horns and flesh keep their own colours
    else:
        raise SystemExit("unknown livery " + livery)
    out = [smooth(despeckle(m & painted)) for m in (prim, sec, trim)]
    return np.stack(out, -1)


SKIP = {"banelord": {"Head_and_Flesh", "No_Name", "Banelord_Banners"}}   # daemon flesh, ground plate, banners: never army-painted


def base_name_skip(name, livery):
    return name in SKIP.get(livery, set())


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("glb"); ap.add_argument("mkmesh"); ap.add_argument("livery")
    ap.add_argument("--preview"); ap.add_argument("--only"); ap.add_argument("--no-write", action="store_true")
    a = ap.parse_args()
    out_dir = os.path.dirname(os.path.abspath(a.mkmesh))
    names = {safe(n): n for n in glb_material_names(a.glb)}
    mats, subs = read_mkm(a.mkmesh)
    idx = dmm.guid_index()
    sheet = []
    for m in mats:
        if a.only and m["name"] != a.only: continue
        src = names.get(m["name"])
        info = dmm.material_maps(src, idx) if src else {"error": "no glb name"}
        if "error" in info or "_MainTex" not in info:
            print(f"{m['name']}: no source maps ({info.get('error', 'no _MainTex')})"); continue
        alb = load(info["_MainTex"])
        rgb = alb[..., :3]
        H, W = rgb.shape[:2]
        def fit(path, mode="RGBA"):
            if not path or not os.path.exists(path): return None
            x = load(path, mode)
            if x.shape[:2] != (H, W):
                x = np.asarray(Image.fromarray((x * 255).astype(np.uint8)).resize((W, H), Image.LANCZOS)).astype(np.float32) / 255.0
            return x
        nrm = fit(info.get("_BumpMap"))
        spec = fit(info.get("_SpecGlossMap")) if info.get("_SpecGlossMap") else fit(info.get("_MetallicGlossMap"))
        occ = fit(info.get("_OcclusionMap"))
        # metal: the metallic workflow (_MetallicGlossMap) stores it in R; the specular workflow's spec mask reads brighter on bare metal
        metal = np.zeros((H, W), np.float32)
        metallic_flow = bool(info.get("_MetallicGlossMap")) and not info.get("_SpecGlossMap")
        if spec is not None:
            if metallic_flow:
                metal = spec[..., 0]
            else:
                sl = spec[..., :3].max(-1)
                metal = np.clip((sl - 0.22) / 0.20, 0, 1)
        ao = occ[..., 0] if occ is not None else (alb[..., 3] if "_OCCLUSION_FROM_ALBEDO_ALPHA" in info.get("keywords", "") and alb[..., 3].min() < 0.99 else np.ones((H, W), np.float32))
        ao = 0.6 + 0.4 * ao                                  # 12-09b: softened occlusion (the baked maps are strong; HDRP adds its own)
        # painted metal (Warhound hull, Banelord plates) is still paint: in the metallic workflow only the colour cut decides
        pm = paint_masks(rgb, a.livery, np.zeros_like(metal) if metallic_flow else metal)
        if base_name_skip(m["name"], a.livery): pm[:] = 0
        paint_any = pm.max(-1)
        metal = metal * (1.0 - paint_any)                   # paint is not metal: painted areas render as satin paint
        smooth_ = 0.38 + 0.32 * metal                       # 12-09b: satin paint, polished metal (was 0.32 / 0.62, too matte)
        base = m["name"]
        if not a.no_write:
            # 12-09: ModKit tints the colour map under a WTP mask like DoW1 did, so painted areas must be greyscale shading;
            # each paint layer's brightness is normalised (navy is far darker than yellow), the rest keeps its own colours
            lum = (0.299 * rgb[..., 0] + 0.587 * rgb[..., 1] + 0.114 * rgb[..., 2])
            out_rgb = rgb.copy(); cover = np.clip(pm.sum(-1), 0, 1)
            shade = np.zeros_like(lum)
            for k in range(3):
                mk = pm[..., k]
                if mk.max() <= 0.05: continue
                med = float(np.median(lum[mk > 0.5])) if (mk > 0.5).any() else 0.5
                # 12-09b: ModKit multiplies the army colour by this shade; lifted to 0.6-1.0 so the colour shows near full value
                shade += mk * np.clip(0.6 + 0.4 * (lum / max(med, 0.02)), 0, 1)
            shade = np.where(cover > 0, shade / np.maximum(cover, 1e-6), 0)
            out_rgb = out_rgb * (1 - cover[..., None]) + shade[..., None] * cover[..., None]
            Image.fromarray((np.clip(out_rgb, 0, 1) * 255).astype(np.uint8), "RGB").save(os.path.join(out_dir, base + "__albedo.png"))
            if nrm is not None:
                n4 = np.concatenate([nrm[..., :3], np.ones((H, W, 1), np.float32)], -1)
                Image.fromarray((n4 * 255).astype(np.uint8), "RGBA").save(os.path.join(out_dir, base + "__normal.png"))
            mm = np.stack([metal, ao, np.zeros((H, W), np.float32), smooth_], -1)
            Image.fromarray((np.clip(mm, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(out_dir, base + "__hdrpmask.png"))
            Image.fromarray((np.clip(pm, 0, 1) * 255).astype(np.uint8), "RGB").save(os.path.join(out_dir, base + "__mask.png"))
            Image.new("RGB", (W, H), (0, 0, 0)).save(os.path.join(out_dir, base + "__wtp_aux.png"), optimize=True)   # WTP layers 3-5 (weapon, eyes, dirt): none; ModKit requires the file with a WTP mask
            m["albedo"] = base + "__albedo.png"
            if pm.max() > 0.05:
                m["mask"] = base + "__mask.png"; m["flags"] = 1   # bit0 = WTP team-colour mask (needs __wtp_aux.png); NOT bit1 SourcePaint (12-09: it rendered painted areas white, the rest black)
        cover = pm.max(-1).mean() * 100
        print(f"{base}: {W}px, normal {'yes' if nrm is not None else 'no'}, metal {metal.mean()*100:4.1f}%, painted primary {pm[...,0].mean()*100:4.1f}% secondary {pm[...,1].mean()*100:4.1f}% trim {pm[...,2].mean()*100:4.1f}% (any {cover:4.1f}%)")
        if a.preview:
            t = 384
            def tile(x): return Image.fromarray((np.clip(x, 0, 1) * 255).astype(np.uint8)).convert("RGB").resize((t, t), Image.LANCZOS)
            sheet.append([tile(rgb), tile(pm), tile(np.stack([metal] * 3, -1)), tile(nrm[..., :3] if nrm is not None else np.zeros((H, W, 3)))])
    if not a.no_write and not a.only:
        write_mkm(a.mkmesh, mats, subs)
        print("rewrote", a.mkmesh)
    if a.preview and sheet:
        from PIL import ImageDraw
        t = 384
        can = Image.new("RGB", (4 * t, len(sheet) * t + 16), (20, 20, 20))
        for r, row in enumerate(sheet):
            for c, im in enumerate(row): can.paste(im, (c * t, 16 + r * t))
        ImageDraw.Draw(can).text((4, 2), "colour | paint mask (R primary, G secondary, B trim) | metal | normal", fill=(255, 255, 0))
        can.save(a.preview); print("preview", a.preview)


if __name__ == "__main__":
    main()
