"""Convert a Dawn of War II (Elite mod / Retribution) `.model` to glTF 2.0 binary (.glb). Read-only on donors.

Uses tools\\dow2_model.py for parsing. Writes one .glb with: the main mesh (one primitive per material),
the skeleton as a node tree + one skin, the model's markers as empty nodes under their bones, materials
with embedded PNG textures (diffuse -> baseColor, normal map -> normalTexture, occlusion -> occlusionTexture).
Team-colour mask, specular and gloss maps are written next to the .glb as PNG (textures\\) and named in
material.extras, because glTF core has no slot for them.

AXES (applied to every position, normal, bone and marker):
  DoW2 stores left-handed, +Y up, +Z = model front, +X = model right (measured: rig_l_* bones at -X,
  rig_r_* at +X, gun barrels and muzzle markers along +Z).  glTF is right-handed, +Y up, +Z = asset
  front, -X = asset right.  So the conversion is a mirror of X only: p' = (-x, y, z).  It flips the
  handedness and keeps up/front, and the model's right side ends up at glTF -X as the spec wants.
  Matrices: M' = S M S with S = diag(-1,1,1).  Because a mirror reverses the triangle winding, every
  triangle (i0,i1,i2) is written as (i0,i2,i1); the test in verify() checks that the written winding is
  counter-clockwise against the stored vertex normals.
UVs: stored V lies in [-1,0].  glTF V = 1 + V_raw (atmalto/dow2-blender negates V for Blender's bottom-left
  origin, which is the same mapping).  Checked visually: with V = -V_raw the Leman Russ side armour shows
  scrambled atlas pieces; with V = 1 + V_raw the panels, rivets and vents line up.
Normal maps: copied unchanged (green = image up, like glTF); see FLIP_GREEN for the evidence.
Units: raw game units (metres according to the .abp comments, e.g. Leman Russ "vehicle_length = 6.75 m").

Usage:
  python -I dow2_to_glb.py MODEL.model OUT.glb [--attach WARGEAR.model ...] [--extra-variants] [--lods]
                           [--no-textures] [--tint RRGGBB[,RRGGBB]] [--flip-green]
  python -I dow2_to_glb.py --batch core [--results R.json]   (the vehicle list in CORE_JOBS)
  python -I dow2_to_glb.py --batch all_ig [--out DIR]         (every race_ig vehicle + structure model with a mesh)
Run with python (numpy + Pillow).
"""
import argparse
import glob
import json
import os
import struct
import sys
import io

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import numpy as np
from PIL import Image

from dow2_model import Dow2Model

ROOT = os.path.dirname(HERE)
DONOR = os.path.join(ROOT, 'donors', 'dow2_elite_extracted')
OUTROOT = os.path.join(ROOT, 'donors', 'dow2_elite_glb')
S = np.diag([-1.0, 1.0, 1.0])
S4 = np.diag([-1.0, 1.0, 1.0, 1.0])
UV_MODE = 'one_plus'   # glTF v = 1 + v_raw: chosen by the textured side-view check (the 'neg' choice scrambles the atlas)
FLIP_GREEN = False     # DoW2 normal maps measured as green = image-up (glTF/OpenGL style): stored binormals point
                       # along -dP/dv_raw (= image up) and the curl test on 4 maps favours green-up. Not shader-confirmed.

# ------------------------------------------------------------------------------------ textures

_tex_index = None


def texture_index():
    """lower-case 'art\\...\\name' (no extension) -> .dds path, over every extracted archive."""
    global _tex_index
    if _tex_index is None:
        _tex_index = {}
        for arch in sorted(os.listdir(DONOR)):
            data = os.path.join(DONOR, arch, 'Data')
            if not os.path.isdir(data):
                continue
            for f in glob.glob(os.path.join(data, 'art', '**', '*.dds'), recursive=True):
                rel = os.path.relpath(f, data)[:-4].lower()
                _tex_index.setdefault(rel, f)
    return _tex_index


def resolve_texture(path):
    if not path:
        return None
    p = path.replace('/', '\\').lower()
    if p.endswith('.dds'):
        p = p[:-4]
    return texture_index().get(p)


def load_dds(path):
    im = Image.open(path)
    im.load()
    return im.convert('RGBA')


def is_default(path):
    return path.lower().replace('/', '\\').startswith('art\\defaults\\')


# ------------------------------------------------------------------------------------ math

def mat_to_quat(m):
    m = np.asarray(m, float)
    t = np.trace(m)
    if t > 0:
        s = np.sqrt(t + 1.0) * 2
        w = 0.25 * s; x = (m[2, 1] - m[1, 2]) / s; y = (m[0, 2] - m[2, 0]) / s; z = (m[1, 0] - m[0, 1]) / s
    elif m[0, 0] > m[1, 1] and m[0, 0] > m[2, 2]:
        s = np.sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2
        w = (m[2, 1] - m[1, 2]) / s; x = 0.25 * s; y = (m[0, 1] + m[1, 0]) / s; z = (m[0, 2] + m[2, 0]) / s
    elif m[1, 1] > m[2, 2]:
        s = np.sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2
        w = (m[0, 2] - m[2, 0]) / s; x = (m[0, 1] + m[1, 0]) / s; y = 0.25 * s; z = (m[1, 2] + m[2, 1]) / s
    else:
        s = np.sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2
        w = (m[1, 0] - m[0, 1]) / s; x = (m[0, 2] + m[2, 0]) / s; y = (m[1, 2] + m[2, 1]) / s; z = 0.25 * s
    q = np.array([x, y, z, w])
    return q / np.linalg.norm(q)


def decompose(M):
    t = M[:3, 3].copy()
    A = M[:3, :3]
    sc = np.linalg.norm(A, axis=0)
    sc[sc == 0] = 1
    R = A / sc
    if np.linalg.det(R) < 0:      # should not happen after S M S; keep a proper rotation
        sc[0] = -sc[0]; R[:, 0] = -R[:, 0]
    return t, mat_to_quat(R), sc


def conv(M):
    return S4 @ M @ S4


# ------------------------------------------------------------------------------------ glb writer

class GltfBuilder:
    def __init__(self):
        self.j = {'asset': {'version': '2.0', 'generator': 'DoW4-UA-Port tools/dow2_to_glb.py'},
                  'scene': 0, 'scenes': [{'nodes': []}], 'nodes': [], 'meshes': [], 'buffers': [],
                  'bufferViews': [], 'accessors': [], 'materials': [], 'textures': [], 'images': [],
                  'samplers': [{'magFilter': 9729, 'minFilter': 9987, 'wrapS': 10497, 'wrapT': 10497}],
                  'skins': []}
        self.bin = bytearray()

    def view(self, data, target=None):
        while len(self.bin) % 4:
            self.bin += b'\0'
        v = {'buffer': 0, 'byteOffset': len(self.bin), 'byteLength': len(data)}
        if target:
            v['target'] = target
        self.bin += data
        self.j['bufferViews'].append(v)
        return len(self.j['bufferViews']) - 1

    def accessor(self, arr, ctype, typ, target=None, minmax=False, normalized=False):
        arr = np.ascontiguousarray(arr)
        bv = self.view(arr.tobytes(), target)
        a = {'bufferView': bv, 'componentType': ctype, 'count': int(arr.shape[0]), 'type': typ}
        if normalized:
            a['normalized'] = True
        if minmax:
            a['min'] = arr.min(0).astype(float).tolist() if arr.ndim > 1 else [float(arr.min())]
            a['max'] = arr.max(0).astype(float).tolist() if arr.ndim > 1 else [float(arr.max())]
        self.j['accessors'].append(a)
        return len(self.j['accessors']) - 1

    def image(self, pil, name):
        buf = io.BytesIO()
        pil.save(buf, 'PNG', optimize=False)
        bv = self.view(buf.getvalue())
        self.j['images'].append({'bufferView': bv, 'mimeType': 'image/png', 'name': name})
        self.j['textures'].append({'source': len(self.j['images']) - 1, 'sampler': 0, 'name': name})
        return len(self.j['textures']) - 1

    def node(self, d):
        self.j['nodes'].append(d)
        return len(self.j['nodes']) - 1

    def write(self, path):
        for k in [k for k, v in self.j.items() if isinstance(v, list) and not v]:
            del self.j[k]
        while len(self.bin) % 4:
            self.bin += b'\0'
        self.j['buffers'] = [{'byteLength': len(self.bin)}]
        js = json.dumps(self.j, separators=(',', ':')).encode()
        while len(js) % 4:
            js += b' '
        total = 12 + 8 + len(js) + 8 + len(self.bin)
        with open(path, 'wb') as f:
            f.write(struct.pack('<III', 0x46546C67, 2, total))
            f.write(struct.pack('<II', len(js), 0x4E4F534A)); f.write(js)
            f.write(struct.pack('<II', len(self.bin), 0x004E4942)); f.write(self.bin)


# ------------------------------------------------------------------------------------ conversion

def pick_variant(m):
    default = None
    for name, vals, d in m.state_vars:
        if name == 'damage_state' and isinstance(vals, list):
            default = d
    if default in m.mesh_variants:
        return default
    if 'healthy' in m.mesh_variants:
        return 'healthy'
    return m.mesh_variants[0] if m.mesh_variants else None


def main_submeshes(m):
    v = pick_variant(m)
    subs = [s for s in m.submeshes if s.variant == v]
    if not subs:
        return [], v, None
    lod = min(s.lod_index for s in subs)
    return [s for s in subs if s.lod_index == lod], v, lod


def tint_image(dif, tem, tints):
    """Guessed team-colour bake: dif * (1-m) + overlay(dif, tint) * m, per mask channel (R primary, G secondary)."""
    a = np.asarray(dif).astype(np.float32) / 255.0
    t = np.asarray(tem.resize(dif.size)).astype(np.float32) / 255.0
    rgb = a[..., :3]
    for ch, col in enumerate(tints[:2]):
        c = np.array([int(col[i:i + 2], 16) for i in (0, 2, 4)], np.float32) / 255.0
        lum = rgb.mean(-1, keepdims=True)
        over = np.clip(2.0 * lum * c, 0, 1)
        mm = t[..., ch:ch + 1]
        rgb = rgb * (1 - mm) + over * mm
    a[..., :3] = rgb
    return Image.fromarray((np.clip(a, 0, 1) * 255).astype(np.uint8), 'RGBA')


class Converter:
    def __init__(self, textures=True, flip_green=FLIP_GREEN, tint=None, side_dir=None):
        self.textures, self.flip_green, self.tint, self.side_dir = textures, flip_green, tint, side_dir
        self.report = dict(textures={}, missing_textures=[], unreadable_textures=[], warnings=[])

    def material(self, g, mat, cache):
        if mat.name in cache:
            return cache[mat.name]
        tx = mat.textures()
        md = {'name': mat.name, 'pbrMetallicRoughness': {'metallicFactor': 0.0, 'roughnessFactor': 0.75},
              'extras': {'dow2_shader': mat.shader, 'dow2_textures': {k: v for k, v in tx.items()}}}
        if mat.vars.get('alphaTest', (0, False))[1]:
            md['alphaMode'] = 'MASK'; md['alphaCutoff'] = 0.5
        if mat.vars.get('twoSided', (0, False))[1]:
            md['doubleSided'] = True
        if self.textures:
            def load(role_var):
                p = tx.get(role_var)
                if not p or is_default(p):
                    return None, p
                f = resolve_texture(p)
                if f is None:
                    self.report['missing_textures'].append(p)
                    return None, p
                try:
                    im = load_dds(f)
                except Exception as e:
                    self.report['unreadable_textures'].append('%s (%s)' % (f, e))
                    return None, p
                self.report['textures'][os.path.basename(f)] = im.size
                return im, p
            dif, _ = load('diffuseTex')
            if dif is not None:
                if self.tint:
                    tem, _ = load('teamTex')
                    if tem is not None:
                        dif = tint_image(dif, tem, self.tint)
                if md.get('alphaMode') != 'MASK':
                    dif = dif.convert('RGB')
                md['pbrMetallicRoughness']['baseColorTexture'] = {'index': g.image(dif, mat.name + '_dif')}
            nrm, _ = load('normalMap')
            if nrm is not None:
                a = np.asarray(nrm.convert('RGB')).copy()
                if self.flip_green:
                    a[..., 1] = 255 - a[..., 1]
                md['normalTexture'] = {'index': g.image(Image.fromarray(a, 'RGB'), mat.name + '_nrm')}
            ocl, _ = load('occlusionTex')
            if ocl is not None:
                md['occlusionTexture'] = {'index': g.image(ocl.convert('RGB'), mat.name + '_ocl')}
            if self.side_dir:
                side = {}
                for var in ('teamTex', 'specularTex', 'glossTex', 'emissiveTex', 'dirtTex'):
                    im, p = load(var)
                    if im is None:
                        continue
                    os.makedirs(self.side_dir, exist_ok=True)
                    fn = os.path.basename(p) + '.png'
                    out = os.path.join(self.side_dir, fn)
                    if not os.path.exists(out):
                        im.save(out)
                    side[var] = 'textures/' + fn
                if side:
                    md['extras']['side_textures'] = side
        g.j['materials'].append(md)
        cache[mat.name] = len(g.j['materials']) - 1
        return cache[mat.name]

    def convert(self, model_path, out_path, attach=(), extra_variants=False, lods=False, anim_list=None):
        base = Dow2Model(model_path)
        parts = [(base, model_path)] + [(Dow2Model(a), a) for a in attach]
        g = GltfBuilder()
        root = g.node({'name': base.name or os.path.splitext(os.path.basename(model_path))[0], 'children': []})
        g.j['scenes'][0]['nodes'].append(root)
        # attached parts must share the base rest pose for bones they skin to (vertices are stored in bind pose)
        for m, path in parts[1:]:
            worst = 0.0
            for s in main_submeshes(m)[0]:
                for nm, W, _ in s.skin_bones:
                    bi = base.bone_index(nm)
                    if bi >= 0:
                        worst = max(worst, float(np.abs(base.bones[bi].world - W).max()))
            self.report.setdefault('attach_bind_max_diff', {})[os.path.basename(path)] = worst
            if worst > 1e-3:
                self.report['warnings'].append('%s: bind pose differs from base by %.4f' % (os.path.basename(path), worst))
        # skeleton: base bones, then bones of attached parts that the base lacks (kept under their parent name)
        bones = []          # (name, parent_index, world 4x4 (DoW2 space))
        bidx = {}
        for m, _ in parts:
            for b in m.bones:
                if b.name in bidx:
                    continue
                pname = m.bones[b.parent].name if b.parent >= 0 else None
                pi = bidx.get(pname, -1) if pname else -1
                if pname and pi < 0:
                    self.report['warnings'].append('bone %s: parent %s missing, attached to root' % (b.name, pname))
                world = b.world if pi < 0 or m is base else bones[pi][2] @ b.local
                bidx[b.name] = len(bones)
                bones.append((b.name, pi, world))
        bone_nodes = []
        for i, (name, pi, W) in enumerate(bones):
            Wc = conv(W)
            L = Wc if pi < 0 else np.linalg.inv(conv(bones[pi][2])) @ Wc
            t, q, sc = decompose(L)
            nd = {'name': name, 'translation': t.tolist(), 'rotation': q.tolist()}
            if np.abs(sc - 1).max() > 1e-4:
                nd['scale'] = sc.tolist()
            bone_nodes.append(g.node(nd))
        for i, (name, pi, W) in enumerate(bones):
            if pi < 0:
                g.j['nodes'][root]['children'].append(bone_nodes[i])
            else:
                g.j['nodes'][bone_nodes[pi]].setdefault('children', []).append(bone_nodes[i])
        skin = None
        if bones:
            ibm = np.array([np.linalg.inv(conv(W)).T for _, _, W in bones], np.float32).reshape(-1, 16)
            g.j['skins'].append({'joints': bone_nodes, 'inverseBindMatrices': g.accessor(ibm, 5126, 'MAT4'),
                                 'skeleton': bone_nodes[0], 'name': 'skeleton'})
            skin = 0
        # markers
        nmark = 0
        seen_markers = set()
        for m, _ in parts:
            for mk in m.markers:
                if mk['name'] in seen_markers:     # attached wargear repeats many of the base markers
                    continue
                seen_markers.add(mk['name'])
                pi = bidx.get(mk['parent'], -1)
                L = conv(mk['local'])
                t, q, sc = decompose(L)
                nd = {'name': mk['name'], 'translation': t.tolist(), 'rotation': q.tolist(),
                      'extras': {'dow2_marker': True, 'parent_bone': mk['parent'], 'params': mk['params']}}
                ni = g.node(nd)
                (g.j['nodes'][bone_nodes[pi]] if pi >= 0 else g.j['nodes'][root]).setdefault('children', []).append(ni)
                nmark += 1
        # meshes
        matcache = {}
        stats = dict(main_tris=0, main_verts=0, main_submeshes=[], extra_meshes=[])
        groups = []      # (node name, submeshes, model, is_main)
        for m, path in parts:
            subs, var, lod = main_submeshes(m)
            groups.append(('%s [%s lod%s]' % (m.name or os.path.basename(path), var, lod), subs, m, True))
            if extra_variants or lods:
                for s in m.submeshes:
                    if s in subs:
                        continue
                    if s.variant != var and not extra_variants:
                        continue
                    if s.variant == var and not lods:
                        continue
                    groups.append(('%s [%s]' % (m.name, s.lod), [s], m, False))
        merged = {}
        for name, subs, m, is_main in groups:
            key = (name, is_main)
            merged.setdefault(key, (subs[:0] if False else [], m, is_main))
            merged[key][0].extend(subs)
        for (name, is_main), (subs, m, _) in merged.items():
            prims = []
            for s in subs:
                prim, nv, nt = self.primitive(g, s, m, bidx, matcache, parts)
                if prim is None:
                    continue
                prims.append(prim)
                if is_main:
                    stats['main_tris'] += nt; stats['main_verts'] += nv
                    pa = g.j['accessors'][prim['attributes']['POSITION']]
                    lo = stats.setdefault('bbox_min', [1e9] * 3); hi = stats.setdefault('bbox_max', [-1e9] * 3)
                    for k in range(3):
                        lo[k] = min(lo[k], pa['min'][k]); hi[k] = max(hi[k], pa['max'][k])
                    stats['main_submeshes'].append('%s (%s, %d tris)' % (s.name, s.lod, nt))
                else:
                    stats['extra_meshes'].append('%s (%s, %d tris)' % (s.name, s.lod, nt))
            if not prims:
                continue
            skinned = [p for p in prims if 'JOINTS_0' in p['attributes']]
            rigid = [p for p in prims if 'JOINTS_0' not in p['attributes']]   # stored in model space
            for plist, suffix in ((skinned, ''), (rigid, ' (unskinned)' if skinned else '')):
                if not plist:
                    continue
                g.j['meshes'].append({'name': name + suffix, 'primitives': plist})
                nd = {'name': name + suffix, 'mesh': len(g.j['meshes']) - 1}
                if skin is not None and plist is skinned:
                    nd['skin'] = skin
                if not is_main:
                    nd['extras'] = {'default_visible': False, 'note': 'damage/LOD variant, not part of the main body'}
                g.j['nodes'][root]['children'].append(g.node(nd))
        g.j['asset']['extras'] = {
            'source': [os.path.relpath(p, ROOT) for _, p in parts],
            'axes': 'DoW2 left-handed Y-up +Z front +X right -> glTF: x negated, winding reversed',
            'units': 'DoW2 game units (metres per the .abp comments)',
            'markers': nmark,
            'animations_not_converted': anim_list or [],
        }
        g.write(out_path)
        stats.update(bones=len(bones), markers=nmark, materials=len(g.j['materials']),
                     images=len(g.j.get('images', [])),
                     max_texture=max([max(v) for v in self.report['textures'].values()] or [0]),
                     glb_bytes=os.path.getsize(out_path))
        return stats

    def primitive(self, g, s, m, bidx, matcache, parts):
        A = s.attrs
        P = A['position'] @ S                     # mirror x
        nv = len(P)
        I = s.indices.reshape(-1, 3)[:, [0, 2, 1]]  # reverse winding (mirror)
        attrs = {'POSITION': g.accessor(P.astype(np.float32), 5126, 'VEC3', 34962, minmax=True)}
        if 'normal' in A:
            N = A['normal'] @ S
            ln = np.linalg.norm(N, axis=1, keepdims=True); ln[ln == 0] = 1
            attrs['NORMAL'] = g.accessor((N / ln).astype(np.float32), 5126, 'VEC3', 34962)
        if 'uv0' in A:
            uv = A['uv0'].copy()
            uv[:, 1] = -uv[:, 1] if UV_MODE == 'neg' else 1.0 + uv[:, 1]
            attrs['TEXCOORD_0'] = g.accessor(uv.astype(np.float32), 5126, 'VEC2', 34962)
        if 'uv1' in A:
            uv = A['uv1'].copy()
            uv[:, 1] = -uv[:, 1] if UV_MODE == 'neg' else 1.0 + uv[:, 1]
            attrs['TEXCOORD_1'] = g.accessor(uv.astype(np.float32), 5126, 'VEC2', 34962)
        if 'color' in A:
            attrs['COLOR_0'] = g.accessor(A['color'].astype(np.float32), 5126, 'VEC4', 34962)
        if bidx and len(s.skin_bones):
            remap = np.array([bidx.get(n, -1) for n, _, _ in s.skin_bones] + [0] * 4)
            if 'bone_index' in A:
                li = A['bone_index'].astype(int)
                w = A['bone_weight'].copy()
            else:                                  # skin list without per-vertex weights: rigid to bone 0
                li = np.zeros((nv, 4), int); w = np.zeros((nv, 4)); w[:, 0] = 1
            J = remap[np.clip(li, 0, len(remap) - 1)]
            missing = (J < 0) & (w > 0)
            if missing.any():
                names = sorted({s.skin_bones[k][0] for k in np.unique(li[missing]) if k < len(s.skin_bones)})
                self.report['warnings'].append('%s: skin bones %s not in skeleton -> root' % (s.name, names))
            J = np.where(J < 0, 0, J)
            w = np.where(J >= 0, w, 0)
            sw = w.sum(1, keepdims=True); sw[sw == 0] = 1
            w = w / sw
            w[np.abs(w.sum(1) - 1) > 1e-3, 0] = 1
            attrs['JOINTS_0'] = g.accessor(J.astype(np.uint16), 5123, 'VEC4', 34962)
            attrs['WEIGHTS_0'] = g.accessor(w.astype(np.float32), 5126, 'VEC4', 34962)
        mat = None
        for mm, _ in parts:
            if s.material in mm.materials:
                mat = mm.materials[s.material]
                break
        idx = I.reshape(-1).astype(np.uint32)
        if nv < 65536:
            ia = g.accessor(idx.astype(np.uint16), 5123, 'SCALAR', 34963)
        else:
            ia = g.accessor(idx, 5125, 'SCALAR', 34963)
        prim = {'attributes': attrs, 'indices': ia, 'mode': 4}
        if mat is not None:
            prim['material'] = self.material(g, mat, matcache)
            # source winding check: share of triangles whose stored winding agrees with the stored normals
            if 'normal' in A and len(I):
                Pr, Nr, Ir = A['position'], A['normal'], s.indices.reshape(-1, 3)
                fn = np.cross(Pr[Ir[:, 1]] - Pr[Ir[:, 0]], Pr[Ir[:, 2]] - Pr[Ir[:, 0]])
                agree = float(((fn * Nr[Ir].sum(1)).sum(1) > 0).mean())
                if agree < 0.95:
                    md = g.j['materials'][prim['material']]
                    md['doubleSided'] = True
                    md['extras']['doubleSided_reason'] = 'source winding agrees with normals on only %.0f%% of triangles' % (100 * agree)
                    self.report['warnings'].append('%s: source winding agrees with normals on %.1f%% of triangles -> material doubleSided' % (s.material, 100 * agree))
        else:
            self.report['warnings'].append('%s: material %s not found' % (s.name, s.material))
        return prim, nv, len(I)


# ------------------------------------------------------------------------------------ verification

def verify_glb(path):
    """Re-read the written .glb and check structure: accessors in range, indices < count, weights sum 1,
    winding vs normals (fraction of triangles whose face normal agrees with the vertex normals)."""
    d = open(path, 'rb').read()
    magic, ver, total = struct.unpack_from('<III', d, 0)
    assert magic == 0x46546C67 and ver == 2 and total == len(d)
    jl = struct.unpack_from('<I', d, 12)[0]
    j = json.loads(d[20:20 + jl])
    bl = struct.unpack_from('<I', d, 20 + jl)[0]
    b = d[28 + jl:28 + jl + bl]
    CT = {5121: np.uint8, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
    NC = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}
    probs = []

    def acc(i):
        a = j['accessors'][i]; v = j['bufferViews'][a['bufferView']]
        n = NC[a['type']]; cnt = a['count']
        nbytes = cnt * n * np.dtype(CT[a['componentType']]).itemsize
        if v['byteOffset'] + nbytes > len(b) or nbytes > v['byteLength']:
            probs.append('accessor %d out of range' % i)
        arr = np.frombuffer(b, CT[a['componentType']], cnt * n, v['byteOffset'])
        return arr.reshape(cnt, n) if n > 1 else arr
    agree = tot = 0
    uv_rng = [np.inf, -np.inf]
    for mesh in j.get('meshes', []):
        for p in mesh['primitives']:
            P = acc(p['attributes']['POSITION']).astype(float)
            I = acc(p['indices']).astype(int)
            if I.max() >= len(P):
                probs.append('%s: index out of range' % mesh['name'])
            if len(I) % 3:
                probs.append('%s: index count not /3' % mesh['name'])
            if 'WEIGHTS_0' in p['attributes']:
                W = acc(p['attributes']['WEIGHTS_0'])
                if np.abs(W.sum(1) - 1).max() > 2e-3:
                    probs.append('%s: weights do not sum to 1' % mesh['name'])
                Jt = acc(p['attributes']['JOINTS_0'])
                if Jt.max() >= len(j['skins'][0]['joints']):
                    probs.append('%s: joint index out of range' % mesh['name'])
            if 'TEXCOORD_0' in p['attributes']:
                uv = acc(p['attributes']['TEXCOORD_0'])
                if not np.isfinite(uv).all():
                    probs.append('%s: non-finite UV' % mesh['name'])
                uv_rng = [min(uv_rng[0], float(uv.min())), max(uv_rng[1], float(uv.max()))]
            if 'NORMAL' in p['attributes']:
                N = acc(p['attributes']['NORMAL']).astype(float)
                T = I.reshape(-1, 3)
                fn = np.cross(P[T[:, 1]] - P[T[:, 0]], P[T[:, 2]] - P[T[:, 0]])
                vn = N[T].sum(1)
                ok = np.linalg.norm(fn, axis=1) > 1e-12
                agree += int(((fn * vn).sum(1)[ok] > 0).sum()); tot += int(ok.sum())
    return dict(problems=probs, ccw_fraction=(agree / tot if tot else None), uv_range=uv_rng)


# ------------------------------------------------------------------------------------ jobs

IG = os.path.join(DONOR, 'Elite_Data_10_IG_Core', 'Data', 'art', 'race_ig')
V = os.path.join(IG, 'vehicles')
VW = os.path.join(IG, 'vehicles_wargear')
ST = os.path.join(IG, 'structures')


def anim_files(model_path):
    d = os.path.dirname(model_path)
    out = sorted(os.path.relpath(f, d).replace('\\', '/') for f in
                 glob.glob(os.path.join(d, '**', '*.hkx'), recursive=True) +
                 glob.glob(os.path.join(d, '*.hkanim')))
    return out


# (output folder, output name, model, [attachments])
CORE_JOBS = [
    ('leman_russ', 'leman_russ', os.path.join(V, 'leman_russ', 'leman_russ.model'), []),
    ('leman_russ', 'leman_russ_battlecannon', os.path.join(V, 'leman_russ', 'leman_russ.model'),
     [os.path.join(VW, 'leman_russ_battlecannon', 'lr_battlecannon.model')]),
    ('leman_russ', 'leman_russ_vanquisher', os.path.join(V, 'leman_russ', 'leman_russ.model'),
     [os.path.join(VW, 'leman_russ_vanquisher', 'leman_russ_vanquisher.model')]),
    ('leman_russ', 'leman_russ_executioner', os.path.join(V, 'leman_russ', 'leman_russ.model'),
     [os.path.join(VW, 'leman_russ_executioner', 'leman_russ_executioner.model')]),
    ('leman_russ', 'leman_russ01', os.path.join(V, 'leman_russ', 'leman_russ01.model'), []),
    ('leman_russ', 'leman_russ_rescaled', os.path.join(V, 'leman_russ', 'leman_russ-rescaled.model'), []),
    ('leman_russ', 'leman_russ_catachan', os.path.join(V, 'leman_russ_catachan', 'leman_russ_catachan.model'), []),
    ('chimera', 'chimera', os.path.join(V, 'chimera', 'chimera_real.model'), []),
    ('chimera', 'chimera_multilaser', os.path.join(V, 'chimera', 'chimera_real.model'),
     [os.path.join(VW, 'chimera_turret_multilaser', 'chimera_turret_multilaser.model')]),
    ('chimera', 'chimera_catachan', os.path.join(V, 'chimera_catachan', 'catachan_chimera.model'), []),
    ('basilisk', 'basilisk', os.path.join(V, 'basilisk', 'basilisk_gun_and_body.model'),
     [os.path.join(V, 'basilisk', 'basilisk_treads_test.model')]),     # gun+body has no tracks; the chimera-hull tracks are in treads_test
    ('baneblade', 'baneblade', os.path.join(V, 'baneblade', 'baneblade.model'), []),
    ('sentinel', 'sentinel', os.path.join(V, 'sentinel', 'sentinel_real.model'), []),
    ('sentinel', 'sentinel_multilaser', os.path.join(V, 'sentinel', 'sentinel_real.model'),
     [os.path.join(VW, 'sentinel_multilaser', 'sentinel_multilaser.model')]),
    ('sentinel', 'sentinel_missiles', os.path.join(V, 'sentinel', 'sentinel_real.model'),
     [os.path.join(VW, 'sentinel_missiles', 'sentinel_missiles.model')]),
    ('sentinel', 'scout_sentinel', os.path.join(V, 'scout_sentinel', 'scout_sentinel.model'), []),
    ('shadowsword', 'shadowsword', None, []),          # filled in by find_models() if a mesh exists
    ('stormblade', 'stormblade', os.path.join(V, 'stormblade', 'stormblade.model'), []),
    ('stormlord', 'stormlord', os.path.join(V, 'stormlord', 'stormlord.model'), []),
    ('valkyrie', 'valkyrie', os.path.join(V, 'valkyrie', 'valkyrie_real.model'), []),
    ('valkyrie', 'valkyrie_gunship', os.path.join(V, 'valkyrie_gunship', 'valkyrie_gunship.model'), []),
    ('valkyrie', 'valkyrie_bombrun', os.path.join(V, 'valkyrie_bombrun', 'valkyrie_bombrun_real.model'), []),
    ('valkyrie', 'valkyrie_parked', os.path.join(V, 'valkyrie_parked', 'valkyrie_parked.model'), []),
]


def all_ig_jobs():
    """Every race_ig vehicle and structure .model that holds a mesh (one glb each, folder = its directory)."""
    jobs = []
    for top in (V, ST):
        for f in sorted(glob.glob(os.path.join(top, '**', '*.model'), recursive=True)):
            try:
                m = Dow2Model(f)
            except Exception:
                continue
            if not m.submeshes:
                continue
            folder = os.path.basename(os.path.dirname(f))
            sub = 'structures' if top == ST else 'vehicles'
            jobs.append((os.path.join('_all_ig', sub, folder), os.path.splitext(os.path.basename(f))[0], f, []))
    return jobs


def run_job(folder, name, model, attach, args, results):
    out_dir = os.path.join(args.out, folder)
    os.makedirs(out_dir, exist_ok=True)
    out = os.path.join(out_dir, name + '.glb')
    cv = Converter(textures=not args.no_textures, flip_green=args.flip_green or FLIP_GREEN,
                   tint=args.tint.split(',') if args.tint else None,
                   side_dir=None if args.no_textures else os.path.join(out_dir, 'textures'))
    try:
        st = cv.convert(model, out, attach, args.extra_variants, args.lods, anim_files(model))
    except Exception as e:
        import traceback; traceback.print_exc()
        results.append(dict(name=name, folder=folder, error='%s: %s' % (type(e).__name__, e)))
        print('FAIL', name, e)
        return
    vr = verify_glb(out)
    st.update(name=name, folder=folder, glb=os.path.relpath(out, ROOT), source=os.path.relpath(model, ROOT),
              attach=[os.path.relpath(a, ROOT) for a in attach], verify=vr, report=cv.report,
              animations=anim_files(model))
    results.append(st)
    print('%-28s tris %6d verts %6d bones %3d markers %3d imgs %2d maxtex %4d  %5.1f MB  ccw %.3f  %s%s' % (
        name, st['main_tris'], st['main_verts'], st['bones'], st['markers'], st['images'], st['max_texture'],
        st['glb_bytes'] / 1e6, vr['ccw_fraction'] or 0, 'OK' if not vr['problems'] else vr['problems'],
        ('  missing tex: %s' % sorted(set(cv.report['missing_textures']))) if cv.report['missing_textures'] else ''))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('model', nargs='?')
    ap.add_argument('out_glb', nargs='?')
    ap.add_argument('--attach', nargs='*', default=[])
    ap.add_argument('--batch', choices=['core', 'all_ig'])
    ap.add_argument('--out', default=OUTROOT)
    ap.add_argument('--extra-variants', action='store_true', help='add damage-state meshes as hidden nodes')
    ap.add_argument('--lods', action='store_true', help='add lower LOD meshes as hidden nodes')
    ap.add_argument('--no-textures', action='store_true')
    ap.add_argument('--flip-green', action='store_true', help='invert normal-map green (default off, see FLIP_GREEN)')
    ap.add_argument('--tint', help='bake team colour (guessed formula): RRGGBB[,RRGGBB]')
    ap.add_argument('--results', help='write per-model results JSON here')
    ap.add_argument('--uv-mode', choices=['neg', 'one_plus'], default=UV_MODE, help='debug: V conversion')
    args = ap.parse_args()
    globals()['UV_MODE'] = args.uv_mode
    results = []
    if args.batch:
        jobs = CORE_JOBS if args.batch == 'core' else all_ig_jobs()
        for folder, name, model, attach in jobs:
            if model is None:
                print('SKIP', name, '(no mesh model found)')
                results.append(dict(name=name, folder=folder, error='no .model with a mesh in the IG archives'))
                continue
            run_job(folder, name, model, attach, args, results)
    else:
        if not args.model or not args.out_glb:
            ap.error('give MODEL and OUT_GLB, or --batch')
        args.out = os.path.dirname(os.path.abspath(args.out_glb))
        run_job('', os.path.splitext(os.path.basename(args.out_glb))[0], args.model, args.attach, args, results)
    if args.results:
        with open(args.results, 'w') as f:
            json.dump(results, f, indent=1, default=str)


if __name__ == '__main__':
    main()
