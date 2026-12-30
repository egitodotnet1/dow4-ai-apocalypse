"""Gladius - Relics of War unit -> glTF 2.0 binary (.glb).

Read-only on the game folder. Usage:
  python tools/gladius_to_glb.py AstraMilitarum/Baneblade
  python tools/gladius_to_glb.py AstraMilitarum/Baneblade Orks/Gorkanaut --out donors/gladius
  python tools/gladius_to_glb.py --all            (every Units mesh)
Options: --data <Game>/Data, --out <dir>, --no-textures, --tint RRGGBB, --scale S

Output per unit: donors/gladius/<Faction>_<Unit>/<Unit>.glb, textures/*.png
(also embedded in the glb), report.json.

Coordinate system: the game is Z-up, X-forward (see the game's MeshExporter.py,
"X front"). glTF is Y-up, +Z forward. Mapping used: gltf(x, y, z) = game(y, z, x)
(a pure rotation, det +1). Units are the game's raw units unless --scale is given.
"""
import argparse
import glob
import json
import os
import re
import struct
import sys
import traceback
import xml.etree.ElementTree as ET

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gladius_formats import read_msh, read_anm  # noqa: E402

DEFAULT_DATA = os.path.join(os.getcwd(), 'Data')
HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_OUT = os.path.join(HERE, 'donors', 'gladius')

# game -> glTF basis change
C = np.array([[0, 1, 0],
              [0, 0, 1],
              [1, 0, 0]], dtype=np.float64)


# ---------------------------------------------------------------- math
def quat_to_mat(q):  # xyzw
    x, y, z, w = q
    n = x * x + y * y + z * z + w * w
    if n < 1e-12:
        return np.eye(3)
    s = 2.0 / n
    return np.array([
        [1 - s * (y * y + z * z), s * (x * y - z * w), s * (x * z + y * w)],
        [s * (x * y + z * w), 1 - s * (x * x + z * z), s * (y * z - x * w)],
        [s * (x * z - y * w), s * (y * z + x * w), 1 - s * (x * x + y * y)]])


def mat_to_quat(m):  # returns xyzw
    t = m[0, 0] + m[1, 1] + m[2, 2]
    if t > 0:
        s = np.sqrt(t + 1.0) * 2
        w = 0.25 * s
        x = (m[2, 1] - m[1, 2]) / s
        y = (m[0, 2] - m[2, 0]) / s
        z = (m[1, 0] - m[0, 1]) / s
    elif m[0, 0] > m[1, 1] and m[0, 0] > m[2, 2]:
        s = np.sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2
        w = (m[2, 1] - m[1, 2]) / s
        x = 0.25 * s
        y = (m[0, 1] + m[1, 0]) / s
        z = (m[0, 2] + m[2, 0]) / s
    elif m[1, 1] > m[2, 2]:
        s = np.sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2
        w = (m[0, 2] - m[2, 0]) / s
        x = (m[0, 1] + m[1, 0]) / s
        y = 0.25 * s
        z = (m[1, 2] + m[2, 1]) / s
    else:
        s = np.sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2
        w = (m[1, 0] - m[0, 1]) / s
        x = (m[0, 2] + m[2, 0]) / s
        y = (m[1, 2] + m[2, 1]) / s
        z = 0.25 * s
    q = np.array([x, y, z, w])
    return q / np.linalg.norm(q)


def decompose(M):
    """4x4 -> (t, R(3x3 orthonormal), s). Negative determinant goes into s.x."""
    t = M[:3, 3].copy()
    A = M[:3, :3]
    s = np.linalg.norm(A, axis=0)
    s[s < 1e-12] = 1.0
    R = A / s
    if np.linalg.det(R) < 0:
        s[0] = -s[0]
        R[:, 0] = -R[:, 0]
    # re-orthonormalise (matrices are float32 and slightly skewed)
    u, _, vt = np.linalg.svd(R)
    R = u @ vt
    return t, R, s


def compose(t, R, s):
    M = np.eye(4)
    M[:3, :3] = R * s
    M[:3, 3] = t
    return M


def to_gltf_mat(M):
    """Conjugate a game-space 4x4 into glTF space."""
    out = np.eye(4)
    out[:3, :3] = C @ M[:3, :3] @ C.T
    out[:3, 3] = C @ M[:3, 3]
    return out


# ---------------------------------------------------------------- game data index
class GameIndex:
    def __init__(self, data):
        self.data = data
        self.video = os.path.join(data, 'Video')
        self.unit_xml = {}  # mesh ref -> list of xml paths
        for p in glob.glob(os.path.join(data, 'World', 'Units', '**', '*.xml'), recursive=True):
            try:
                root = ET.parse(p).getroot()
            except ET.ParseError:
                continue
            u = root.find('./model/unit')
            if u is not None and u.get('mesh'):
                self.unit_xml.setdefault(u.get('mesh'), []).append(p)

    def mesh_path(self, ref):
        return os.path.join(self.video, 'Meshes', *ref.split('/')) + '.msh'

    def anim_path(self, ref):
        return os.path.join(self.video, 'Animations', *ref.split('/')) + '.anm'

    def tex_path(self, ref):
        return os.path.join(self.video, 'Textures', *ref.split('/')) + '.dds'

    def material_textures(self, ref):
        p = os.path.join(self.video, 'Materials', *ref.split('/')) + '.xml'
        if not os.path.exists(p):
            return None
        root = ET.parse(p).getroot()
        return [t.get('name') for t in root.iter('texture')]


def unit_info(gi, ref):
    """Collect everything the unit XML(s) say about the mesh `ref`."""
    info = dict(mesh=ref, material=ref, xml=[], scale=None, weapons=[], anim_refs=[],
                attrs={}, idle=None, idle_count=0)
    for xp in gi.unit_xml.get(ref, []):
        info['xml'].append(os.path.relpath(xp, gi.data))
        root = ET.parse(xp).getroot()
        u = root.find('./model/unit')
        info['attrs'].update(u.attrib)
        if u.get('material'):
            info['material'] = u.get('material')
        if u.get('scale') and info['scale'] is None:
            info['scale'] = [float(v) for v in u.get('scale').split()]
        if u.get('idleAnimation'):
            info['idle'] = u.get('idleAnimation')
            info['idle_count'] = max(info['idle_count'], int(u.get('idleAnimationCount', '1')))
        for w in root.findall('./weapons/weapon'):
            for mdl in w.findall('./model/*'):
                if mdl.get('mesh'):
                    info['weapons'].append(dict(
                        weapon=w.get('name'), mesh=mdl.get('mesh'),
                        material=mdl.get('material') or mdl.get('mesh'),
                        bone=mdl.get('bone'), requiredUpgrade=w.get('requiredUpgrade'),
                        enabled=w.get('enabled', '1'), count=w.get('count', '1'),
                        muzzleBone=mdl.get('muzzleBone')))
        for el in root.iter():
            for k, v in el.attrib.items():
                if 'nimation' in k and k != 'idleAnimation' and v.startswith('Units/'):
                    info['anim_refs'].append(v)
    return info


def find_animations(gi, ref, info):
    """Return ordered list of (name, path). XML-referenced first, then same-prefix files."""
    found = {}
    fac, unit = ref.split('/')[-2], ref.split('/')[-1]
    adir = os.path.join(gi.video, 'Animations', 'Units', fac)

    def add(path, src):
        if os.path.exists(path):
            n = os.path.splitext(os.path.basename(path))[0]
            found.setdefault(n, (path, src))

    if info['idle']:
        add(gi.anim_path(info['idle']), 'xml')
        for i in range(info['idle_count'] + 2):
            add(gi.anim_path(info['idle'] + str(i)), 'xml')
    for a in info['anim_refs']:
        add(gi.anim_path(a), 'xml')
    # same-prefix files, excluding ones that belong to a longer unit name
    others = [os.path.splitext(os.path.basename(p))[0]
              for p in glob.glob(os.path.join(gi.video, 'Meshes', 'Units', fac, '*.msh'))]
    longer = [o for o in others if o != unit and o.startswith(unit)]
    for p in sorted(glob.glob(os.path.join(adir, unit + '*.anm'))):
        n = os.path.splitext(os.path.basename(p))[0]
        if any(n.startswith(o) for o in longer):
            continue
        rest = n[len(unit):]
        if rest and not (rest[0].isupper() or rest[0].isdigit()):
            continue
        add(p, 'prefix')
    return [(n, p, s) for n, (p, s) in found.items()]


# ---------------------------------------------------------------- glTF builder
class GLB:
    def __init__(self):
        self.bin = bytearray()
        self.j = dict(asset=dict(version='2.0', generator='gladius_to_glb.py (DoW4-UA-Port)'),
                      scenes=[dict(nodes=[])], scene=0, nodes=[], meshes=[], accessors=[],
                      bufferViews=[], buffers=[], materials=[], textures=[], images=[],
                      samplers=[], skins=[], animations=[])

    def _view(self, data, target=None):
        while len(self.bin) % 4:
            self.bin.append(0)
        off = len(self.bin)
        self.bin += data
        v = dict(buffer=0, byteOffset=off, byteLength=len(data))
        if target:
            v['target'] = target
        self.j['bufferViews'].append(v)
        return len(self.j['bufferViews']) - 1

    def accessor(self, arr, gltype, ctype, target=None, minmax=False, normalized=False):
        arr = np.ascontiguousarray(arr)
        bv = self._view(arr.tobytes(), target)
        a = dict(bufferView=bv, componentType=ctype, count=int(arr.shape[0]), type=gltype)
        if normalized:
            a['normalized'] = True
        if minmax:
            flat = arr.reshape(arr.shape[0], -1)
            a['min'] = [float(v) for v in flat.min(0)]
            a['max'] = [float(v) for v in flat.max(0)]
        self.j['accessors'].append(a)
        return len(self.j['accessors']) - 1

    def node(self, **kw):
        self.j['nodes'].append({k: v for k, v in kw.items() if v is not None})
        return len(self.j['nodes']) - 1

    def image(self, png_bytes, name):
        bv = self._view(png_bytes)
        self.j['images'].append(dict(bufferView=bv, mimeType='image/png', name=name))
        if not self.j['samplers']:
            self.j['samplers'].append(dict(magFilter=9729, minFilter=9987, wrapS=10497, wrapT=10497))
        self.j['textures'].append(dict(sampler=0, source=len(self.j['images']) - 1, name=name))
        return len(self.j['textures']) - 1

    def save(self, path):
        j = {k: v for k, v in self.j.items() if v != []}
        while len(self.bin) % 4:
            self.bin.append(0)
        j['buffers'] = [dict(byteLength=len(self.bin))]
        js = json.dumps(j, separators=(',', ':')).encode('utf-8')
        while len(js) % 4:
            js += b' '
        total = 12 + 8 + len(js) + 8 + len(self.bin)
        with open(path, 'wb') as f:
            f.write(struct.pack('<III', 0x46546C67, 2, total))
            f.write(struct.pack('<II', len(js), 0x4E4F534A))
            f.write(js)
            f.write(struct.pack('<II', len(self.bin), 0x004E4942))
            f.write(self.bin)


# ---------------------------------------------------------------- textures
def convert_texture(gi, ref, out_dir, tint=None, role=None):
    """DDS -> PNG via Pillow. Returns (png_path, png_bytes, note)."""
    from PIL import Image
    src = gi.tex_path(ref)
    if not os.path.exists(src):
        return None, None, 'missing ' + ref
    try:
        im = Image.open(src)
        im.load()
    except Exception as e:  # noqa: BLE001
        return None, None, 'Pillow cannot read %s: %s' % (ref, e)
    fmt = getattr(im, 'pixel_format', '') or im.mode
    im = im.convert('RGBA')
    name = ref.split('/')[-1]
    os.makedirs(out_dir, exist_ok=True)
    p = os.path.join(out_dir, name + '.png')
    if role == 'diffuse':
        im = im.convert('RGB')
    im.save(p, optimize=False)
    return p, open(p, 'rb').read(), 'ok (%s %dx%d)' % (fmt, im.size[0], im.size[1])


def sic_derivatives(sic_png, diffuse_png, out_dir, name, tint):
    """Split SIC (R=specular?, G=self-illumination?, B=team colour mask? -- guesses) into
    single-channel PNGs; optionally bake a team-colour tint into a copy of the diffuse."""
    from PIL import Image
    s = np.asarray(Image.open(sic_png).convert('RGB')).astype(np.float32) / 255.0
    outs = {}
    for c, lab in enumerate(('R_specular', 'G_illumination', 'B_colormask')):
        p = os.path.join(out_dir, '%s_SIC_%s.png' % (name, lab))
        Image.fromarray((s[..., c] * 255 + 0.5).astype(np.uint8)).save(p)
        outs[lab] = p
    if tint is not None and diffuse_png:
        d = np.asarray(Image.open(diffuse_png).convert('RGB')).astype(np.float32) / 255.0
        if d.shape[:2] == s.shape[:2]:
            m = s[..., 2:3]
            t = np.array(tint, np.float32)[None, None, :] / 255.0
            out = d * (1 - m) + d * t * 2.0 * m  # simple multiply tint; game shader unknown
            p = os.path.join(out_dir, '%s_DiffuseTinted.png' % name)
            Image.fromarray((np.clip(out, 0, 1) * 255 + 0.5).astype(np.uint8)).save(p)
            outs['tinted'] = p
    return outs


# ---------------------------------------------------------------- mesh helpers
def weld(m):
    """Non-indexed triangle list -> unique vertices + index buffer."""
    cols = [m.attrs['vertexPosition']]
    names = ['vertexPosition']
    for k in ('vertexNormal', 'vertexTextureCoordinate', 'vertexBoneIndices', 'vertexBoneWeights'):
        if k in m.attrs:
            cols.append(m.attrs[k])
            names.append(k)
    big = np.hstack(cols).astype(np.float32)
    tri = big[m.indices]
    uniq, inv = np.unique(tri.view(np.dtype((np.void, tri.dtype.itemsize * tri.shape[1]))).ravel(),
                          return_inverse=True)
    first = np.zeros(len(uniq), np.int64)
    first[inv[::-1]] = np.arange(len(inv))[::-1]
    verts = tri[first]
    out = {}
    o = 0
    for k, c in zip(names, [x.shape[1] for x in cols]):
        out[k] = verts[:, o:o + c].astype(np.float64)
        o += c
    return out, inv.astype(np.uint32)


def add_mesh_primitive(g, verts, idx, joint_remap, material, name, scale):
    pos = (verts['vertexPosition'] @ C.T) * scale
    attrs = dict(POSITION=g.accessor(pos.astype(np.float32), 'VEC3', 5126, 34962, minmax=True))
    if 'vertexNormal' in verts:
        n = verts['vertexNormal'] @ C.T
        ln = np.linalg.norm(n, axis=1, keepdims=True)
        bad = ln[:, 0] < 1e-8
        n = np.where(bad[:, None], [0, 1, 0], n / np.maximum(ln, 1e-8))
        attrs['NORMAL'] = g.accessor(n.astype(np.float32), 'VEC3', 5126, 34962)
    if 'vertexTextureCoordinate' in verts:
        attrs['TEXCOORD_0'] = g.accessor(verts['vertexTextureCoordinate'].astype(np.float32), 'VEC2', 5126, 34962)
    if joint_remap is not None and 'vertexBoneIndices' in verts:
        bi = np.rint(verts['vertexBoneIndices']).astype(np.int64)
        w = verts['vertexBoneWeights'].copy()
        w[w < 0] = 0
        bi = joint_remap[np.clip(bi, 0, len(joint_remap) - 1)]
        bi[w == 0] = 0
        s = w.sum(1, keepdims=True)
        zero = s[:, 0] <= 1e-8
        w = np.where(zero[:, None], [1, 0, 0, 0], w / np.maximum(s, 1e-8))
        bi[zero] = [joint_remap[0], 0, 0, 0]
        ctype, dt = (5121, np.uint8) if bi.max() < 256 else (5123, np.uint16)
        attrs['JOINTS_0'] = g.accessor(bi.astype(dt), 'VEC4', ctype, 34962)
        attrs['WEIGHTS_0'] = g.accessor(w.astype(np.float32), 'VEC4', 5126, 34962)
    prim = dict(attributes=attrs, indices=g.accessor(idx, 'SCALAR', 5125, 34963), mode=4)
    if material is not None:
        prim['material'] = material
    g.j['meshes'].append(dict(name=name, primitives=[prim]))
    return len(g.j['meshes']) - 1


def make_material(g, gi, mat_ref, tex_dir, report, cache, tint, embed=True):
    if mat_ref in cache:
        return cache[mat_ref]
    texs = gi.material_textures(mat_ref) or []
    mat = dict(name=mat_ref.replace('/', '_'), pbrMetallicRoughness=dict(metallicFactor=0.0, roughnessFactor=0.7),
               doubleSided=False)
    info = dict(material=mat_ref, textures=texs, converted={})
    diffuse_png = sic_png = None
    for t in texs:
        if t == 'ShadowMapColor':
            continue
        role = None
        low = t.lower()
        if low.endswith('diffuse'):
            role = 'diffuse'
        elif low.endswith('normal'):
            role = 'normal'
        elif low.endswith('sic'):
            role = 'sic'
        elif low.endswith('animation'):
            role = 'animation'
        if tex_dir is None:
            continue
        p, data, note = convert_texture(gi, t, tex_dir, role=role)
        info['converted'][t] = dict(role=role, png=os.path.relpath(p, os.path.dirname(tex_dir)) if p else None, note=note)
        if p is None:
            report['problems'].append(note)
            continue
        if role == 'diffuse':
            diffuse_png = p
            if embed:
                mat['pbrMetallicRoughness']['baseColorTexture'] = dict(index=g.image(data, os.path.basename(p)))
        elif role == 'normal':
            if embed:
                mat['normalTexture'] = dict(index=g.image(data, os.path.basename(p)))
        elif role == 'sic':
            sic_png = p
    if sic_png:
        outs = sic_derivatives(sic_png, diffuse_png, tex_dir, mat_ref.split('/')[-1], tint)
        info['sic_split'] = {k: os.path.relpath(v, os.path.dirname(tex_dir)) for k, v in outs.items()}
        if embed and 'G_illumination' in outs:
            mat['emissiveTexture'] = dict(index=g.image(open(outs['G_illumination'], 'rb').read(),
                                                        os.path.basename(outs['G_illumination'])))
            mat['emissiveFactor'] = [1.0, 1.0, 1.0]
        if embed and 'tinted' in outs:
            mat['pbrMetallicRoughness']['baseColorTexture'] = dict(
                index=g.image(open(outs['tinted'], 'rb').read(), os.path.basename(outs['tinted'])))
    g.j['materials'].append(mat)
    idx = len(g.j['materials']) - 1
    report['materials'].append(info)
    cache[mat_ref] = idx
    return idx


# ---------------------------------------------------------------- conversion
def bone_rest(M):
    """Game-space rest TRS of a bone matrix (as decomposed for animation)."""
    return decompose(M)


def convert_unit(gi, ref, out_root, textures=True, tint=None, scale=1.0, verbose=True):
    fac, unit = ref.split('/')[-2], ref.split('/')[-1]
    out_dir = os.path.join(out_root, '%s_%s' % (fac, unit))
    os.makedirs(out_dir, exist_ok=True)
    tex_dir = os.path.join(out_dir, 'textures') if textures else None
    report = dict(unit=ref, problems=[], materials=[], weapons=[], animations=[])
    info = unit_info(gi, ref)
    report['unit_xml'] = info['xml']
    report['unit_xml_scale'] = info['scale']
    report['unit_xml_attrs'] = info['attrs']

    m = read_msh(gi.mesh_path(ref))
    nb = len(m.bone_names)
    report['msh'] = dict(path=os.path.relpath(m.path, gi.data), bones=nb,
                         raw_vertices=int(len(m.attrs['vertexPosition'])),
                         triangles=int(len(m.indices) // 3), layout=m.layout,
                         aabb_min=m.blockA[1:4].tolist(), aabb_max=m.blockA[5:8].tolist(),
                         bone_names=m.bone_names, obbs=m.obbs)

    g = GLB()
    root = g.node(name=unit, extras=dict(gladius_unit=ref, unit_xml_scale=info['scale'],
                                         note='raw game units; Z-up game axes rotated to glTF Y-up, front +Z'),
                  children=[])
    g.j['scenes'][0]['nodes'].append(root)
    mat_cache = {}

    # skeleton: flat in the game (every bone is stored in model space); joints are
    # children of an 'Armature' node so node-local == model space.
    arm = g.node(name='Armature', children=[])
    g.j['nodes'][root]['children'].append(arm)
    rest = []
    joint_nodes = []
    ibms = []
    for name, M in zip(m.bone_names, m.bone_mats):
        t, R, s = bone_rest(M)
        rest.append((t, R, s))
        Mg = to_gltf_mat(compose(t, R, s))
        Mg[:3, 3] *= scale
        tg, Rg, sg = decompose(Mg)
        n = g.node(name=name, translation=tg.tolist(), rotation=mat_to_quat(Rg).tolist(), scale=sg.tolist(),
                   children=[])
        joint_nodes.append(n)
        g.j['nodes'][arm]['children'].append(n)
        ibms.append(np.linalg.inv(compose(tg, Rg, sg)).T.reshape(-1))
    bone_index = {n: i for i, n in enumerate(m.bone_names)}

    skin = None
    if nb:
        ibm_acc = g.accessor(np.array(ibms, np.float32), 'MAT4', 5126)
        g.j['skins'].append(dict(name=unit + '_skin', joints=list(joint_nodes), inverseBindMatrices=ibm_acc,
                                 skeleton=arm))
        skin = len(g.j['skins']) - 1

    # main mesh
    mat = make_material(g, gi, info['material'], tex_dir, report, mat_cache, tint)
    verts, idx = weld(m)
    report['msh']['welded_vertices'] = int(len(verts['vertexPosition']))
    remap = np.arange(max(nb, 1))
    has_skin = skin is not None and 'vertexBoneIndices' in verts
    mi = add_mesh_primitive(g, verts, idx, remap if has_skin else None, mat, unit, scale)
    mn = g.node(name=unit + '_mesh', mesh=mi, skin=skin if has_skin else None)
    g.j['nodes'][root]['children'].append(mn)
    if has_skin:
        used = np.unique(np.rint(m.attrs['vertexBoneIndices'][m.attrs['vertexBoneWeights'] > 0]).astype(int))
        report['msh']['bones_with_weights'] = [m.bone_names[i] for i in used]

    # weapons that the XML attaches as separate meshes
    seen = set()
    for w in info['weapons']:
        key = (w['mesh'], w['bone'], w['material'])
        if key in seen:
            continue
        seen.add(key)
        wr = dict(w)
        try:
            wm = read_msh(gi.mesh_path(w['mesh']))
        except Exception as e:  # noqa: BLE001
            wr['error'] = repr(e)
            report['weapons'].append(wr)
            report['problems'].append('weapon %s: %r' % (w['mesh'], e))
            continue
        status = 'upgrade' if w['requiredUpgrade'] else 'base'
        wname = '%s__%s__%s' % (w['mesh'].split('/')[-1], w['weapon'], status)
        parent = joint_nodes[bone_index[w['bone']]] if w['bone'] in bone_index else root
        if w['bone'] and w['bone'] not in bone_index:
            report['problems'].append('weapon %s: attach bone %s not in unit skeleton; put at root'
                                      % (w['mesh'], w['bone']))
        wmat = make_material(g, gi, w['material'], tex_dir, report, mat_cache, tint)
        wv, widx = weld(wm)
        wnb = len(wm.bone_names)
        wskin = None
        # weapon mesh space == attach bone's (rotated) frame, per MeshExporter.saveUnit
        holder = g.node(name=wname, children=[], extras=dict(weapon=w['weapon'], requiredUpgrade=w['requiredUpgrade'],
                                                             enabled=w['enabled'], attach_bone=w['bone'],
                                                             default_visible=status == 'base'))
        g.j['nodes'][parent]['children'].append(holder)
        if wnb and 'vertexBoneIndices' in wv:
            wj, wib = [], []
            # the holder sits at the attach joint; inverse of its glTF world rest matrix
            if parent != root:
                bi_ = bone_index[w['bone']]
                Pw = to_gltf_mat(compose(*rest[bi_]))
                Pw[:3, 3] *= scale
            else:
                Pw = np.eye(4)
            for bn, BM in zip(wm.bone_names, wm.bone_mats):
                Mg = to_gltf_mat(compose(*decompose(BM)))
                Mg[:3, 3] *= scale
                tg, Rg, sg = decompose(Mg)
                jn = g.node(name='%s:%s' % (wname, bn), translation=tg.tolist(),
                            rotation=mat_to_quat(Rg).tolist(), scale=sg.tolist())
                g.j['nodes'][holder]['children'].append(jn)
                wj.append(jn)
                # IBM must map skinned-mesh space (here: the holder's world frame, since the
                # skinned mesh node itself is ignored) into joint space
                wib.append(np.linalg.inv(Pw @ compose(tg, Rg, sg)).T.reshape(-1))
            acc = g.accessor(np.array(wib, np.float32), 'MAT4', 5126)
            g.j['skins'].append(dict(name=wname + '_skin', joints=wj, inverseBindMatrices=acc))
            wskin = len(g.j['skins']) - 1
            # skinned vertices must be given in the space the IBMs expect: holder world
            wv = dict(wv)
            P3 = Pw[:3, :3]
            pos_g = (wv['vertexPosition'] @ C.T) * scale
            pos_w = pos_g @ P3.T + Pw[:3, 3]
            wv['vertexPosition'] = (pos_w / scale) @ C  # back to game axes; add_mesh_primitive re-applies C
            if 'vertexNormal' in wv:
                nrm_w = (wv['vertexNormal'] @ C.T) @ np.linalg.inv(P3).T
                wv['vertexNormal'] = nrm_w @ C
        wmi = add_mesh_primitive(g, wv, widx, np.arange(max(wnb, 1)) if wskin is not None else None,
                                 wmat, wname, scale)
        wn = g.node(name=wname + '_mesh', mesh=wmi, skin=wskin)
        # skinned meshes are placed at the scene root (glTF ignores their node transform anyway,
        # but validators warn when they are parented under transformed nodes)
        if wskin is not None:
            g.j['nodes'][root]['children'].append(wn)
        else:
            g.j['nodes'][holder]['children'].append(wn)
        wr.update(bones=wnb, bone_names=wm.bone_names, welded_vertices=int(len(wv['vertexPosition'])),
                  triangles=int(len(widx) // 3), status=status, node=wname)
        report['weapons'].append(wr)

    # animations
    for aname, apath, src in find_animations(gi, ref, info):
        try:
            a = read_anm(apath)
        except Exception as e:  # noqa: BLE001
            report['problems'].append('anim %s: %r' % (aname, e))
            continue
        missing = [b for b in a.order if b not in bone_index]
        not_animated = [b for b in m.bone_names if b not in a.bones]
        ar = dict(name=aname, file=os.path.relpath(apath, gi.data), source=src, frames=a.frames, fps=a.fps,
                  duration=round(a.frames / a.fps, 4), anm_bones=len(a.order),
                  anm_bones_not_in_mesh=missing, mesh_bones_not_in_anm=not_animated)
        if missing and len(missing) == len(a.order):
            ar['skipped'] = 'no bone names match the mesh'
            report['animations'].append(ar)
            report['problems'].append('anim %s: no matching bones (not exported)' % aname)
            continue
        times = (np.arange(a.frames) / float(a.fps)).astype(np.float32)
        tacc = g.accessor(times.reshape(-1, 1), 'SCALAR', 5126, minmax=True)
        samplers, channels = [], []
        for bname in a.order:
            if bname not in bone_index:
                continue
            bi_ = bone_index[bname]
            t0, R0, s0 = rest[bi_]
            k = a.bones[bname]
            T = np.empty((a.frames, 3))
            Q = np.empty((a.frames, 4))
            S = np.empty((a.frames, 3))
            for f in range(a.frames):
                dp, dq, ds = k[f, 0:3], k[f, 3:7], k[f, 7:10]
                Rw = quat_to_mat(dq) @ R0          # model-space delta rotation on top of rest
                tw = t0 + dp                        # model-space delta position
                sw = s0 * ds                        # scale ratio
                Mg = to_gltf_mat(compose(tw, Rw, sw))
                Mg[:3, 3] *= scale
                tg, Rg, sg = decompose(Mg)
                T[f], S[f] = tg, sg
                q = mat_to_quat(Rg)
                if f and np.dot(q, Q[f - 1]) < 0:
                    q = -q
                Q[f] = q
            nd = joint_nodes[bi_]
            for path, arr, typ in (('translation', T, 'VEC3'), ('rotation', Q, 'VEC4'), ('scale', S, 'VEC3')):
                acc = g.accessor(arr.astype(np.float32), typ, 5126)
                samplers.append(dict(input=tacc, output=acc, interpolation='LINEAR'))
                channels.append(dict(sampler=len(samplers) - 1, target=dict(node=nd, path=path)))
        if not channels:  # glTF forbids animations without channels
            ar['skipped'] = 'no channels (.anm has %d bones, %d frames)' % (len(a.order), a.frames)
            report['animations'].append(ar)
            report['problems'].append('anim %s: empty, not exported' % aname)
            continue
        g.j['animations'].append(dict(name=aname, samplers=samplers, channels=channels))
        report['animations'].append(ar)

    glb_path = os.path.join(out_dir, unit + '.glb')
    g.save(glb_path)
    report['glb'] = os.path.relpath(glb_path, out_root)
    report['glb_bytes'] = os.path.getsize(glb_path)
    with open(os.path.join(out_dir, 'report.json'), 'w') as f:
        json.dump(report, f, indent=1)
    if verbose:
        print('%-45s bones %3d  verts %6d  tris %6d  weapons %d  anims %d  problems %d  -> %s' % (
            ref, nb, report['msh']['welded_vertices'], report['msh']['triangles'], len(report['weapons']),
            len([x for x in report['animations'] if 'skipped' not in x]), len(report['problems']), glb_path))
    return report


def all_unit_refs(gi):
    base = os.path.join(gi.video, 'Meshes')
    refs = []
    for p in sorted(glob.glob(os.path.join(base, 'Units', '**', '*.msh'), recursive=True)):
        refs.append(os.path.relpath(p, base)[:-4].replace(os.sep, '/'))
    return refs


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('units', nargs='*', help='Faction/Unit (mesh name under Video/Meshes/Units)')
    ap.add_argument('--all', action='store_true', help='convert every unit mesh')
    ap.add_argument('--data', default=DEFAULT_DATA)
    ap.add_argument('--out', default=DEFAULT_OUT)
    ap.add_argument('--no-textures', action='store_true')
    ap.add_argument('--tint', help='bake a team colour (RRGGBB) into the base colour using SIC blue as mask')
    ap.add_argument('--scale', type=float, default=1.0, help='multiply positions (game units are raw)')
    args = ap.parse_args()
    gi = GameIndex(args.data)
    refs = all_unit_refs(gi) if args.all else []
    for u in args.units:
        refs.append(u if u.startswith('Units/') else 'Units/' + u)
    if not refs:
        ap.error('give Faction/Unit names or --all')
    tint = None
    if args.tint:
        tint = [int(args.tint[i:i + 2], 16) for i in (0, 2, 4)]
    summary = []
    for ref in refs:
        try:
            r = convert_unit(gi, ref, args.out, textures=not args.no_textures, tint=tint, scale=args.scale)
            summary.append(dict(unit=ref, ok=True, bones=r['msh']['bones'], verts=r['msh']['welded_vertices'],
                                tris=r['msh']['triangles'],
                                anims=[a['name'] for a in r['animations'] if 'skipped' not in a],
                                weapons=len(r['weapons']), problems=r['problems'], glb_bytes=r['glb_bytes']))
        except Exception as e:  # noqa: BLE001
            traceback.print_exc()
            summary.append(dict(unit=ref, ok=False, error=repr(e)))
    os.makedirs(args.out, exist_ok=True)
    sp = os.path.join(args.out, 'batch_summary.json' if args.all else 'last_run_summary.json')
    with open(sp, 'w') as f:
        json.dump(summary, f, indent=1)
    print('ok %d / %d   summary: %s' % (sum(s['ok'] for s in summary), len(summary), sp))


if __name__ == '__main__':
    main()
