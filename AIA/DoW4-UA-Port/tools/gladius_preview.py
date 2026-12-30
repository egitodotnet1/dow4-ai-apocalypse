"""Render PNG previews of a .glb written by gladius_to_glb.py (reads the glb itself, so
it checks the actual output: skin, inverse bind matrices, animation, textures).

Usage:
  python tools/gladius_preview.py donors/gladius/AstraMilitarum_Baneblade/Baneblade.glb
  python tools/gladius_preview.py X.glb --anim BanebladeAttack --times 0 0.5 1.0
  python tools/gladius_preview.py X.glb --all-anims        (one sheet per animation, 4 timestamps)
Options: --size N (pixels per view), --upgrades (also draw upgrade-only weapons),
         --out file.png, --no-texture

Views (glTF axes: +Y up, +Z unit front): front, left side, top, three-quarter.
Pure numpy + Pillow software rasteriser (matplotlib is not installed here).
"""
import argparse
import io
import json
import os
import struct

import numpy as np
from PIL import Image, ImageDraw

CT = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
NC = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}


def load_glb(path):
    d = open(path, 'rb').read()
    magic, ver, total = struct.unpack_from('<III', d, 0)
    assert magic == 0x46546C67 and ver == 2 and total == len(d), 'not a glb v2'
    jl, jt = struct.unpack_from('<II', d, 12)
    j = json.loads(d[20:20 + jl])
    bl, bt = struct.unpack_from('<II', d, 20 + jl)
    b = d[28 + jl:28 + jl + bl]
    return j, b


def accessor(j, b, i):
    a = j['accessors'][i]
    v = j['bufferViews'][a['bufferView']]
    n = NC[a['type']]
    arr = np.frombuffer(b, CT[a['componentType']], a['count'] * n, v.get('byteOffset', 0) + a.get('byteOffset', 0))
    return arr.reshape(a['count'], n) if n > 1 else arr


def quat_mat(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def node_local(n, over=None):
    if 'matrix' in n:
        return np.array(n['matrix']).reshape(4, 4).T
    t = np.array(n.get('translation', [0, 0, 0]), float)
    r = np.array(n.get('rotation', [0, 0, 0, 1]), float)
    s = np.array(n.get('scale', [1, 1, 1]), float)
    if over:
        t = over.get('translation', t)
        r = over.get('rotation', r)
        s = over.get('scale', s)
    M = np.eye(4)
    M[:3, :3] = quat_mat(r / np.linalg.norm(r)) * s
    M[:3, 3] = t
    return M


def sample_anim(j, b, anim, t):
    over = {}
    for ch in anim['channels']:
        s = anim['samplers'][ch['sampler']]
        ts = accessor(j, b, s['input']).astype(float)
        vs = accessor(j, b, s['output']).astype(float)
        if t <= ts[0]:
            v = vs[0]
        elif t >= ts[-1]:
            v = vs[-1]
        else:
            k = np.searchsorted(ts, t) - 1
            f = (t - ts[k]) / (ts[k + 1] - ts[k])
            v = vs[k] * (1 - f) + vs[k + 1] * f
            if ch['target']['path'] == 'rotation':
                v = v / np.linalg.norm(v)
        over.setdefault(ch['target']['node'], {})[ch['target']['path']] = v
    return over


def world_mats(j, over):
    nodes = j['nodes']
    W = [None] * len(nodes)
    parent = {}
    for i, n in enumerate(nodes):
        for c in n.get('children', []):
            parent[c] = i

    def get(i):
        if W[i] is None:
            L = node_local(nodes[i], over.get(i))
            W[i] = get(parent[i]) @ L if i in parent else L
        return W[i]
    for i in range(len(nodes)):
        get(i)
    return W, parent


def visible(j, i, parent, upgrades):
    while True:
        ex = j['nodes'][i].get('extras', {})
        if not upgrades and ex.get('default_visible') is False:
            return False
        if i not in parent:
            return True
        i = parent[i]


def gather(j, b, over, upgrades, textures):
    W, parent = world_mats(j, over)
    tris, uvs, texid = [], [], []
    # skinned weapon meshes sit at the root; find their holder via the skin's joints
    for ni, n in enumerate(j['nodes']):
        if 'mesh' not in n:
            continue
        if not visible(j, ni, parent, upgrades):
            continue
        if 'skin' in n:
            sk = j['skins'][n['skin']]
            if not visible(j, sk['joints'][0], parent, upgrades):
                continue
        for p in j['meshes'][n['mesh']]['primitives']:
            A = p['attributes']
            pos = accessor(j, b, A['POSITION']).astype(float)
            if 'skin' in n:
                sk = j['skins'][n['skin']]
                ibm = accessor(j, b, sk['inverseBindMatrices']).astype(float).reshape(-1, 4, 4).transpose(0, 2, 1)
                J = np.array([W[k] @ ibm[q] for q, k in enumerate(sk['joints'])])
                ji = accessor(j, b, A['JOINTS_0']).astype(int)
                wt = accessor(j, b, A['WEIGHTS_0']).astype(float)
                ph = np.hstack([pos, np.ones((len(pos), 1))])
                out = np.zeros((len(pos), 4))
                for c in range(4):
                    out += wt[:, c:c + 1] * np.einsum('nij,nj->ni', J[ji[:, c]], ph)
                pos = out[:, :3]
            else:
                M = W[ni]
                pos = pos @ M[:3, :3].T + M[:3, 3]
            idx = accessor(j, b, p['indices']).astype(int).reshape(-1, 3)
            tris.append(pos[idx])
            if 'TEXCOORD_0' in A:
                uvs.append(accessor(j, b, A['TEXCOORD_0']).astype(float)[idx])
            else:
                uvs.append(np.zeros((len(idx), 3, 2)))
            tex = -1
            if 'material' in p:
                mat = j['materials'][p['material']]
                bct = mat.get('pbrMetallicRoughness', {}).get('baseColorTexture')
                if bct is not None:
                    tex = bct['index']
            texid.append(np.full(len(idx), tex))
    if not tris:
        return np.zeros((0, 3, 3)), np.zeros((0, 3, 2)), np.zeros(0, int)
    return np.concatenate(tris), np.concatenate(uvs), np.concatenate(texid)


def load_textures(j, b, size=512):
    out = {}
    for ti, t in enumerate(j.get('textures', [])):
        im = j['images'][t['source']]
        v = j['bufferViews'][im['bufferView']]
        data = b[v.get('byteOffset', 0):v.get('byteOffset', 0) + v['byteLength']]
        img = Image.open(io.BytesIO(data)).convert('RGB')
        if max(img.size) > size:
            img = img.resize((size, size))
        out[ti] = np.asarray(img).astype(np.float32) / 255.0
    return out


VIEWS = {
    # name: (rotation applied to world points -> camera space, x right, y up, z towards viewer)
    'front': np.eye(3),                                        # looking at the unit's front (+Z faces camera)
    'left': np.array([[0, 0, -1], [0, 1, 0], [1, 0, 0]], float),  # camera on the unit's +X side
    'top': np.array([[1, 0, 0], [0, 0, -1], [0, 1, 0]], float),
}


def three_quarter():
    a, e = np.radians(35), np.radians(25)
    ry = np.array([[np.cos(a), 0, np.sin(a)], [0, 1, 0], [-np.sin(a), 0, np.cos(a)]])
    rx = np.array([[1, 0, 0], [0, np.cos(e), -np.sin(e)], [0, np.sin(e), np.cos(e)]])
    return rx @ ry


VIEWS['3/4'] = three_quarter()


def render(tris, uvs, texid, texs, R, size, bounds, use_tex=True):
    img = np.full((size, size, 3), 0.18, np.float32)
    zb = np.full((size, size), -np.inf)
    if len(tris) == 0:
        return img
    P = tris @ R.T
    c, half = bounds
    sc = (size * 0.45) / half
    X = (P[..., 0] - (R @ c)[0]) * sc + size / 2
    Y = size / 2 - (P[..., 1] - (R @ c)[1]) * sc
    Z = P[..., 2]
    nrm = np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0])
    ln = np.linalg.norm(nrm, axis=1)
    ln[ln == 0] = 1
    nrm = nrm / ln[:, None]
    light = np.array([0.35, 0.6, 0.72])
    light /= np.linalg.norm(light)
    shade = 0.25 + 0.75 * np.abs(nrm @ light)  # two-sided
    for i in range(len(tris)):
        x0, x1, x2 = X[i]
        y0, y1, y2 = Y[i]
        xmin, xmax = int(max(np.floor(min(x0, x1, x2)), 0)), int(min(np.ceil(max(x0, x1, x2)), size - 1))
        ymin, ymax = int(max(np.floor(min(y0, y1, y2)), 0)), int(min(np.ceil(max(y0, y1, y2)), size - 1))
        if xmin > xmax or ymin > ymax:
            continue
        den = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
        if abs(den) < 1e-9:
            continue
        gx, gy = np.meshgrid(np.arange(xmin, xmax + 1) + 0.5, np.arange(ymin, ymax + 1) + 0.5)
        w0 = ((y1 - y2) * (gx - x2) + (x2 - x1) * (gy - y2)) / den
        w1 = ((y2 - y0) * (gx - x2) + (x0 - x2) * (gy - y2)) / den
        w2 = 1 - w0 - w1
        m = (w0 >= -1e-4) & (w1 >= -1e-4) & (w2 >= -1e-4)
        if not m.any():
            continue
        z = w0 * Z[i, 0] + w1 * Z[i, 1] + w2 * Z[i, 2]
        sub = zb[ymin:ymax + 1, xmin:xmax + 1]
        m &= z > sub
        if not m.any():
            continue
        sub[m] = z[m]
        t = texid[i]
        if use_tex and t in texs:
            T = texs[t]
            u = w0 * uvs[i, 0, 0] + w1 * uvs[i, 1, 0] + w2 * uvs[i, 2, 0]
            v = w0 * uvs[i, 0, 1] + w1 * uvs[i, 1, 1] + w2 * uvs[i, 2, 1]
            tx = (np.mod(u, 1.0) * (T.shape[1] - 1)).astype(int)
            ty = (np.mod(v, 1.0) * (T.shape[0] - 1)).astype(int)  # glTF: v=0 is the image top row
            col = T[ty[m], tx[m]]
            col = np.clip(col * 1.6, 0, 1)  # game diffuse is dark grey (team colour is added by shader)
        else:
            col = np.array([0.75, 0.72, 0.65])
        img[ymin:ymax + 1, xmin:xmax + 1][m] = col * shade[i]
    return img


def sheet(j, b, frames, size, upgrades, use_tex, title):
    """frames: list of (label, override dict). Bounds fixed from the rest pose."""
    texs = load_textures(j, b) if use_tex else {}
    rest_tris, _, _ = gather(j, b, {}, upgrades, use_tex)
    lo, hi = rest_tris.reshape(-1, 3).min(0), rest_tris.reshape(-1, 3).max(0)
    c = (lo + hi) / 2
    half = max((hi - lo).max() / 2, 1e-6) * 1.05
    names = list(VIEWS)
    rows = []
    for label, over in frames:
        tris, uvs, texid = gather(j, b, over, upgrades, use_tex)
        row = [render(tris, uvs, texid, texs, VIEWS[v], size, (c, half), use_tex) for v in names]
        rows.append((label, row))
    pad = 22
    W = size * len(names)
    H = (size + pad) * len(rows) + pad
    out = Image.new('RGB', (W, H), (25, 25, 25))
    dr = ImageDraw.Draw(out)
    dr.text((6, 4), title, fill=(255, 255, 255))
    for r, (label, row) in enumerate(rows):
        y = pad + r * (size + pad)
        for k, im in enumerate(row):
            out.paste(Image.fromarray((np.clip(im, 0, 1) * 255).astype(np.uint8)), (k * size, y + pad))
            dr.text((k * size + 6, y + 6), '%s | %s' % (label, names[k]), fill=(230, 230, 120))
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('glb')
    ap.add_argument('--anim')
    ap.add_argument('--times', type=float, nargs='*')
    ap.add_argument('--all-anims', action='store_true')
    ap.add_argument('--size', type=int, default=400)
    ap.add_argument('--upgrades', action='store_true')
    ap.add_argument('--no-texture', action='store_true')
    ap.add_argument('--out')
    a = ap.parse_args()
    j, b = load_glb(a.glb)
    base = os.path.splitext(a.glb)[0]
    anims = {an['name']: an for an in j.get('animations', [])}

    def anim_frames(an, times=None):
        ts = accessor(j, b, an['samplers'][0]['input'])
        dur = float(ts[-1])
        if not times:
            times = [0, dur / 3, 2 * dur / 3, dur]
        return [('%s t=%.2fs' % (an['name'], t), sample_anim(j, b, an, t)) for t in times]

    if a.all_anims:
        for name, an in anims.items():
            im = sheet(j, b, anim_frames(an), a.size // 2, a.upgrades, not a.no_texture, name)
            p = '%s_anim_%s.png' % (base, name)
            im.save(p)
            print(p)
        return
    if a.anim:
        frames = anim_frames(anims[a.anim], a.times)
    else:
        frames = [('rest pose' + (' + upgrades' if a.upgrades else ''), {})]
    im = sheet(j, b, frames, a.size, a.upgrades, not a.no_texture, os.path.basename(a.glb))
    p = a.out or (base + ('_preview_upgrades.png' if a.upgrades else '_preview.png') if not a.anim
                  else '%s_anim_%s.png' % (base, a.anim))
    im.save(p)
    print(p)


if __name__ == '__main__':
    main()
