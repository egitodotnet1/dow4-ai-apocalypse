"""Defiler claw split: the SKIN half of ClawSnap (bug CB-006), offline, 2026-12-11.

The cha_defiler skin has all 4,438 claw vertices 100% on hip_JNT, the hull bone, so the claws can never move against the hull.
This tool moves each claw part onto its own spare Dunecrawler bone (T133b final pick, notes\\ANIM_FIX_BONES_T130_2026-12-11.md,
"Answers in short" item 3), so a runtime helper (ClawSnap, Plugin.cs; NOT written here) can pose every part each LateUpdate with
    W_h = W_hip * B_hip * X * inverse(B_h)                (prep note 3.7; X = identity is exactly today's look)

Run:  python -I tools\\defiler_claw_split.py [--out DIR] [--no-png]
Reads only : staging\\sm2_bind\\cha_defiler\\infantry\\cha_defiler\\cha_defiler.mkskin  (the live skin; pack + installed copies are identical)
             donors\\gladius\\ChaosSpaceMarines_Defiler\\Defiler.glb                     (part membership, pivots, the donor's 10 clips)
             staging\\ork_rigs\\adm_dunecrawler_eradicbeamerAvatar.json                   (host bind poses + one dumped frame)
Writes only: <out>\\cha_defiler.mkskin, claw_snap.json, clawsnap_top.png, clawsnap_side.png   (refuses to overwrite any file;
             default out = staging\\clawsnap_2026-12-11, created if missing)

Method (every number is measured from the files; the log prints each check):
  * vertex order : the skin keeps the donor GLB's vertex order (prep note 1): UVs equal once V is flipped, same triangle sets, and
                   claw + hull + upper body = one exact affine map of the donor (x mirrored, x0.04); the legs were re-posed by quad_fit.
  * parts        : donor joint membership per vertex (weight > 0): arm = Bone007+008+009 (incl. the 008/009 blends), lower jaw = Bone010,
                   upper pincer = Bone011. Any vertex mixing parts, or a claw bone with a non-claw bone, stops the tool.
  * R vs L       : by position, not by name: the host's R_* bones all sit at one sign of x (rest = inverse bind), and the donor claw
                   joints of each name group (plain / "(mirrored)") all sit at one sign of x in skin space.
  * weights      : each part 100% onto its spare bone; only bone index 0 of the claw vertex records changes (byte-checked).
  * binds        : new bones are appended (old bone indices unchanged) with their HOST binds, read by sm2_retarget.read_ref, the
                   project's host-rig reader: renderer bindposes; the two autocannon bones have identity placeholder binds in the
                   LOD4 renderer, so read_ref rebuilds them from the parent chain (rest(weapon_JNT) x dumped local).
  * pivots       : donor joint bind positions (inverse IBM) mapped into skin space: shoulder = Bone007, jaw hinge = Bone010,
                   pincer hinge = Bone011. Checked against the clips: each joint stays fixed relative to its parent part.
  * hinge axes   : least-squares rotation axis of jaw / pincer relative to the claw head (Bone009) over every keyframe of the donor
                   clips except Die, in skin space, oriented so a POSITIVE angle opens the part (its tip moves away from the partner's tip).
  * arm axes     : the shoulder is a ball joint; the donor's main rotation axes (PCA of rotation vectors) are given, oriented
                   raise (+ lifts the claw head), swing_in (+ moves it toward the centre line), twist (+ about shoulder -> claw head).
"""
import argparse, hashlib, json, math, os, sys, time

TOOLS = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, TOOLS)
import numpy as np
from PIL import Image, ImageDraw
import mkskin_io
import glb2mkm
import sm2_retarget

PORT = os.path.dirname(TOOLS)
SRC = os.path.join(PORT, 'staging', 'sm2_bind', 'cha_defiler', 'infantry', 'cha_defiler', 'cha_defiler.mkskin')
GLB = os.path.join(PORT, 'donors', 'gladius', 'ChaosSpaceMarines_Defiler', 'Defiler.glb')
RIG = os.path.join(PORT, 'staging', 'ork_rigs', 'adm_dunecrawler_eradicbeamerAvatar.json')
OUT = os.path.join(PORT, 'staging', 'clawsnap_2026-12-11')
OUTNAMES = dict(skin='cha_defiler.mkskin', json='claw_snap.json', top='clawsnap_top.png', side='clawsnap_side.png')

# side, part, donor bone numbers, spare host bone (T133b final pick)
SPEC = [('L', 'arm', (7, 8, 9), 'L_F_hydraulics_01_b_JNT'),
        ('L', 'jaw', (10,), 'L_B_hydraulics_01_b_JNT'),
        ('L', 'pincer', (11,), 'autocannon_low_JNT'),
        ('R', 'arm', (7, 8, 9), 'R_F_hydraulics_01_b_JNT'),
        ('R', 'jaw', (10,), 'R_B_hydraulics_01_b_JNT'),
        ('R', 'pincer', (11,), 'autocannon_high_JNT')]
PIVOT_BONE = {'arm': 7, 'jaw': 10, 'pincer': 11}
PIVOT_NAME = {'arm': 'shoulder', 'jaw': 'lower jaw hinge', 'pincer': 'upper pincer hinge'}
HULL = 'Bone012'
CLAW_HEAD, ELBOW = 9, 8
REF = 'hip_JNT'
SKIP_FIT = ('DefilerDie',)            # the death clip breaks the claw apart; every other clip feeds the axis fits
PREP_AXES = {('R', 'jaw'): (0.65, -0.1, -0.75), ('R', 'pincer'): (0.65, -0.07, -0.76),   # prep note 3.6, sign free
             ('L', 'jaw'): (0.81, 0.1, 0.57), ('L', 'pincer'): (0.81, 0.03, 0.58)}
EXPECT = {('R', 'arm'): 1942, ('R', 'jaw'): 200, ('R', 'pincer'): 134,                   # prep note 3.2 / T130 T3
          ('L', 'arm'): 1870, ('L', 'jaw'): 196, ('L', 'pincer'): 96}
WELD = 1e-4                            # m, coincident-position test for seams between parts
VREC = 56                              # bytes per MKSKIN01 vertex; bone index 0 = bytes 32..33

COL = {'other': (105, 105, 105), ('L', 'arm'): (40, 110, 255), ('L', 'jaw'): (0, 215, 215), ('L', 'pincer'): (190, 90, 255),
       ('R', 'arm'): (255, 90, 40), ('R', 'jaw'): (245, 200, 0), ('R', 'pincer'): (60, 220, 60)}


def log(*a):
    print(*a, flush=True)


def sha256(path):
    return hashlib.sha256(open(path, 'rb').read()).hexdigest()


def T(t):
    M = np.eye(4); M[:3, 3] = t; return M


def R_axis(axis, deg):
    a = math.radians(deg); k = np.asarray(axis, float); k = k / np.linalg.norm(k)
    K = np.array([[0, -k[2], k[1]], [k[2], 0, -k[0]], [-k[1], k[0], 0]])
    M = np.eye(4); M[:3, :3] = np.eye(3) + math.sin(a) * K + (1 - math.cos(a)) * K @ K
    return M


def rows(M, nd=None):
    M = np.asarray(M, np.float64)
    return [[(round(float(x), nd) if nd else float(x)) for x in r] for r in M]


def quat_to_R(q):
    x, y, z, w = q.T
    R = np.empty((len(q), 3, 3))
    R[:, 0, 0] = 1 - 2 * (y * y + z * z); R[:, 0, 1] = 2 * (x * y - z * w); R[:, 0, 2] = 2 * (x * z + y * w)
    R[:, 1, 0] = 2 * (x * y + z * w); R[:, 1, 1] = 1 - 2 * (x * x + z * z); R[:, 1, 2] = 2 * (y * z - x * w)
    R[:, 2, 0] = 2 * (x * z - y * w); R[:, 2, 1] = 2 * (y * z + x * w); R[:, 2, 2] = 1 - 2 * (x * x + y * y)
    return R


def R_to_q(R):
    """rotation matrices -> unit quaternions (w, x, y, z), w >= 0"""
    out = np.empty((len(R), 4))
    for i, M in enumerate(R):
        tr = np.trace(M)
        if tr > 0:
            S = math.sqrt(tr + 1.0) * 2; q = [0.25 * S, (M[2, 1] - M[1, 2]) / S, (M[0, 2] - M[2, 0]) / S, (M[1, 0] - M[0, 1]) / S]
        else:
            k = int(np.argmax(np.diag(M)))
            if k == 0:
                S = math.sqrt(1.0 + M[0, 0] - M[1, 1] - M[2, 2]) * 2; q = [(M[2, 1] - M[1, 2]) / S, 0.25 * S, (M[0, 1] + M[1, 0]) / S, (M[0, 2] + M[2, 0]) / S]
            elif k == 1:
                S = math.sqrt(1.0 + M[1, 1] - M[0, 0] - M[2, 2]) * 2; q = [(M[0, 2] - M[2, 0]) / S, (M[0, 1] + M[1, 0]) / S, 0.25 * S, (M[1, 2] + M[2, 1]) / S]
            else:
                S = math.sqrt(1.0 + M[2, 2] - M[0, 0] - M[1, 1]) * 2; q = [(M[1, 0] - M[0, 1]) / S, (M[0, 2] + M[2, 0]) / S, (M[1, 2] + M[2, 1]) / S, 0.25 * S]
        q = np.array(q); out[i] = q * (1 if q[0] >= 0 else -1)
    return out / np.linalg.norm(out, axis=1, keepdims=True)


def hinge_axis(Ms):
    """least-squares common rotation axis of a stack of 4x4 motions: null vector of the stacked (R - I)"""
    D = (Ms[:, :3, :3] - np.eye(3)).reshape(-1, 3)
    return np.linalg.svd(D)[2][-1]


def twist_swing(Ms, a):
    """twist angle about unit axis a (deg, signed) and the remaining off-axis swing (deg) of each motion"""
    q = R_to_q(Ms[:, :3, :3]); w, v = q[:, 0], q[:, 1:]
    tw = np.c_[w, (v @ a)[:, None] * a[None, :]]
    n = np.linalg.norm(tw, axis=1, keepdims=True); tw = tw / np.where(n < 1e-12, 1, n)
    twist = 2 * np.degrees(np.arctan2(tw[:, 1:] @ a, tw[:, 0]))
    swing = 2 * np.degrees(np.arccos(np.clip(np.abs(np.sum(q * tw, axis=1)), -1, 1)))
    return twist, swing


def rot_vectors(Ms):
    q = R_to_q(Ms[:, :3, :3]); ang = 2 * np.degrees(np.arccos(np.clip(q[:, 0], -1, 1)))
    ax = q[:, 1:] / np.maximum(np.linalg.norm(q[:, 1:], axis=1, keepdims=True), 1e-12)
    return ax * ang[:, None]


# ----------------------------------------------------------------------------------------- inputs
def load_donor(path):
    j, binc = glb2mkm.load_glb(path)
    assert len(j['meshes']) == 1 and len(j['meshes'][0]['primitives']) == 1, 'expected one mesh with one primitive'
    prim = j['meshes'][0]['primitives'][0]
    A = {k: glb2mkm.accessor(j, binc, v) for k, v in prim['attributes'].items()}
    sk = j['skins'][0]
    names = [j['nodes'][n]['name'] for n in sk['joints']]
    IBM = glb2mkm.accessor(j, binc, sk['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1)   # glTF column-major -> rows
    # joints must be flat under identity parents, so a joint's world matrix is its own TRS (checked, not assumed)
    parent = {c: p for p, nd in enumerate(j['nodes']) for c in nd.get('children', [])}
    for n in sk['joints']:
        p = parent.get(n)
        while p is not None:
            nd = j['nodes'][p]
            assert not any(k in nd for k in ('matrix', 'translation', 'rotation', 'scale')), f'joint parent {nd.get("name")} has a transform'
            p = parent.get(p)
    anim_parents = {c['target']['node'] for a in j.get('animations', []) for c in a['channels']} & set(parent.values())
    assert not anim_parents, 'a clip animates a joint parent'
    rest_err = max(float(np.abs(np.linalg.inv(IBM[k]) - glb2mkm.local_matrix(j['nodes'][n])).max()) for k, n in enumerate(sk['joints']))
    idx = glb2mkm.accessor(j, binc, prim['indices']).astype(np.int64).ravel()
    return dict(j=j, binc=binc, P=A['POSITION'], N=A['NORMAL'], UV=A['TEXCOORD_0'], J=A['JOINTS_0'].astype(np.int64),
                W=A['WEIGHTS_0'], names=names, nodes=list(sk['joints']), IBM=IBM, idx=idx, rest_err=rest_err)


def clip_skinning(d, clip, names):
    """donor skinning matrices S = G x IBM per joint name over the clip's own keyframes (all channels share one time grid)"""
    j, binc = d['j'], d['binc']
    ch = {}
    for c in clip['channels']:
        s = clip['samplers'][c['sampler']]
        assert s.get('interpolation', 'LINEAR') == 'LINEAR'
        ch[(c['target']['node'], c['target']['path'])] = (s['input'], glb2mkm.accessor(j, binc, s['output']))
    grids = {k[0]: v[0] for k, v in ch.items()}
    out, t = {}, None
    for n in names:
        k = d['names'].index(n); nd = d['nodes'][k]
        assert len({ch[(nd, p)][0] for p in ('translation', 'rotation', 'scale')}) == 1
        tr, rq, sc = (ch[(nd, p)][1] for p in ('translation', 'rotation', 'scale'))
        R = quat_to_R(rq / np.linalg.norm(rq, axis=1, keepdims=True))
        G = np.zeros((len(tr), 4, 4)); G[:, :3, :3] = R * sc[:, None, :]; G[:, :3, 3] = tr; G[:, 3, 3] = 1
        out[n] = G @ d['IBM'][k]
        t = glb2mkm.accessor(j, binc, grids[nd]).ravel()
    return t, out


def host_rig(path):
    ref = sm2_retarget.read_ref(path)              # the project's own host-bind reader (empty binds rebuilt from the parent chain)
    binds = {n: np.asarray(B, np.float64) for n, B in zip(ref['names'], ref['binds'])}
    raw = json.load(open(path, encoding='utf-8'))
    rnd = [r for r in raw['renderers'] if r.get('bones')]
    rend = min(rnd, key=lambda r: (r['name'] != 'main', sum(np.allclose(np.reshape(b['bind'], (4, 4)), np.eye(4), atol=1e-5) for b in r['bones'])))
    raw_b = {b['name']: np.asarray(b['bind'], np.float64).reshape(4, 4) for b in rend['bones']}
    placeholder = sorted(n for n, B in raw_b.items() if np.allclose(B, np.eye(4), atol=1e-5))
    parent = {t['name']: t['parent'] for t in raw['transforms']}
    local = {t['name']: np.asarray(t['local'], np.float64).reshape(4, 4) for t in raw['transforms']}
    return dict(binds=binds, raw=raw_b, placeholder=placeholder, parent=parent, local=local, renderer=f"{rend['name']} ({rend.get('mesh')})")


def chain_to_root(rig, name, stop='root_JNT'):
    """product of the dumped local matrices from just below stop down to name (one dumped frame)"""
    M, n = np.eye(4), name
    while n != stop:
        M = rig['local'][n] @ M; n = rig['parent'][n]
    return M


# ----------------------------------------------------------------------------------------- previews
class Ortho:
    """orthographic view; u = image right, v = image up (world vectors), depth = toward the camera wins"""
    def __init__(self, lo_u, hi_u, lo_v, hi_v, u, v, toward, ppm):
        self.u, self.v, self.toward, self.ppm = np.array(u, float), np.array(v, float), np.array(toward, float), ppm
        self.lo_u, self.hi_v = lo_u, hi_v
        self.W, self.H = int(round((hi_u - lo_u) * ppm)), int(round((hi_v - lo_v) * ppm))

    def uv(self, X):
        X = np.atleast_2d(X)
        return (X @ self.u - self.lo_u) * self.ppm, (self.hi_v - X @ self.v) * self.ppm

    def render(self, X, N, rgb):
        import heldrake_wing_split as hws
        u, v = self.uv(X)
        # zrender keeps the LARGEST depth per pixel, so depth = distance toward the camera
        img, _ = hws.zrender(u, v, X @ self.toward, rgb * (0.35 + 0.65 * np.abs(N @ self.toward))[:, None], self.W, self.H)
        return img


def previews(P, tri, lab_key, parts, outs, posed_X, pose_txt):
    import heldrake_wing_split as hws
    smp = hws.Sampler(tri, k=6)
    sv = smp.vert_of_sample()
    keys = [('L', 'arm'), ('L', 'jaw'), ('L', 'pincer'), ('R', 'arm'), ('R', 'jaw'), ('R', 'pincer')]
    cols = np.array([COL['other']] + [COL[k] for k in keys], float)
    rgb = cols[lab_key[sv]]
    f14, f18 = hws.font(14), hws.font(18)
    lo, hi = P.min(0) - 0.3, P.max(0) + 0.3

    def legend(dr, x, y):
        dr.rectangle([x - 8, y - 8, x + 330, y + 7 * 20 + 4], fill=(18, 18, 18), outline=(70, 70, 70))
        for k, key in enumerate(['other'] + keys):
            dr.rectangle([x, y + k * 20, x + 14, y + k * 20 + 14], fill=tuple(int(c) for c in cols[k]))
            txt = 'hull, turret, legs (unchanged)' if key == 'other' else f"{key[0]} {key[1]} -> {parts[key]['bone']} ({parts[key]['vertices']})"
            dr.text((x + 20, y + k * 20 - 1), txt, fill=(230, 230, 230), font=f14)

    def marks(dr, view, X_of, axis_len=0.45, only=None):
        for key in keys:
            if only and key[0] != only:
                continue
            pt = parts[key]
            p = X_of(key, np.array(pt['pivot']))
            u, v = view.uv(p); u, v = float(u[0]), float(v[0])
            c = tuple(int(x) for x in cols[keys.index(key) + 1])
            dr.ellipse([u - 6, v - 6, u + 6, v + 6], outline=(255, 255, 255), width=2)
            dr.ellipse([u - 3, v - 3, u + 3, v + 3], fill=c)
            if 'hinge_axis' in pt:
                q = X_of(key, np.array(pt['pivot']) + axis_len * np.array(pt['hinge_axis']))
                u2, v2 = view.uv(q); dr.line([(u, v), (float(u2[0]), float(v2[0]))], fill=(255, 255, 255), width=2)

    pts, nrm = smp.points(P)
    # TOP: from above, forward (+z) up the image, the unit's right (+x) on the image right
    vt = Ortho(lo[0], hi[0], lo[2], hi[2], (1, 0, 0), (0, 0, 1), (0, 1, 0), 95)
    im = Image.fromarray(vt.render(pts, nrm, rgb)); dr = ImageDraw.Draw(im)
    marks(dr, vt, lambda key, p: p)
    hdr = Image.new('RGB', (vt.W, 196), (18, 18, 18)); dh = ImageDraw.Draw(hdr)
    dh.text((10, 8), 'TOP (skin space): seen from above, forward +z up, unit right +x on the image right', fill=(255, 255, 255), font=f18)
    dh.text((10, 32), 'circles = pivots (shoulder / jaw hinge / pincer hinge); white line = hinge axis, + opens', fill=(200, 200, 200), font=f14)
    legend(dh, 10, 56)
    full = Image.new('RGB', (vt.W, vt.H + 196), (18, 18, 18)); full.paste(hdr, (0, 0)); full.paste(im, (0, 196))
    full.save(outs['top'])

    # SIDE: each claw from its own side, the far claw hidden (both claws project onto the same plane), cropped to the front
    # half: R claw from the unit's right (+x; forward to the image right), L claw from its left (-x; forward to the image left).
    # Rest pose on top, the test pose below (the helper's X applied per part, hull frame fixed).
    Xp = P.copy()
    for key in keys:
        m = lab_key == keys.index(key) + 1
        Xp[m] = (np.c_[P[m], np.ones(m.sum())] @ posed_X[key].T)[:, :3]
    pts2, nrm2 = smp.points(Xp)
    claw = lab_key > 0
    c_lo = np.minimum(P[claw].min(0), Xp[claw].min(0)); c_hi = np.maximum(P[claw].max(0), Xp[claw].max(0))
    z_lo, z_hi, y_lo, y_hi = min(c_lo[2], -0.5) - 0.3, c_hi[2] + 0.3, -0.3, c_hi[1] + 0.4
    lab_s = lab_key[sv]
    panels = []
    for X_, N_, posed in ((pts, nrm, False), (pts2, nrm2, True)):
        for sd, name, u, tw in (('R', 'R claw from the RIGHT (+x), forward to the image right', (0, 0, 1), (1, 0, 0)),
                                ('L', 'L claw from the LEFT (-x), forward to the image left', (0, 0, -1), (-1, 0, 0))):
            far = [keys.index(k) + 1 for k in keys if k[0] != sd]
            keep = ~np.isin(lab_s, far)
            lou, hiu = (z_lo, z_hi) if u[2] > 0 else (-z_hi, -z_lo)
            vs = Ortho(lou, hiu, y_lo, y_hi, u, (0, 1, 0), tw, 140)
            im = Image.fromarray(vs.render(X_[keep], N_[keep], rgb[keep])); dr = ImageDraw.Draw(im)
            if posed:
                marks(dr, vs, lambda key, p: (posed_X[key] @ np.r_[p, 1])[:3], only=sd)
            else:
                marks(dr, vs, lambda key, p: p, only=sd)
            g = (vs.hi_v - 0.0) * vs.ppm
            dr.line([(0, g), (vs.W, g)], fill=(90, 90, 60))
            cap = Image.new('RGB', (vs.W, 54), (24, 24, 24)); dc = ImageDraw.Draw(cap)
            dc.text((8, 4), ('TEST POSE ' if posed else 'REST ') + name, fill=(255, 255, 255), font=f18)
            dc.text((8, 30), pose_txt if posed else 'skin as written (X = identity = today\'s look); far claw hidden; line = y 0',
                    fill=(200, 200, 200), font=f14)
            pan = Image.new('RGB', (vs.W, vs.H + 54), (18, 18, 18)); pan.paste(cap, (0, 0)); pan.paste(im, (0, 54))
            panels.append(pan)
    Wd = panels[0].width + panels[1].width + 10
    hdr = Image.new('RGB', (Wd, 170), (18, 18, 18)); dh = ImageDraw.Draw(hdr)
    dh.text((10, 8), 'SIDE views (skin space). Test pose = the helper formula X per part, applied in Python (preview only).', fill=(255, 255, 255), font=f18)
    legend(dh, 10, 34)
    sheet = Image.new('RGB', (Wd, 170 + panels[0].height + panels[2].height + 10), (18, 18, 18)); sheet.paste(hdr, (0, 0))
    sheet.paste(panels[0], (0, 170)); sheet.paste(panels[1], (panels[0].width + 10, 170))
    sheet.paste(panels[2], (0, 180 + panels[0].height)); sheet.paste(panels[3], (panels[0].width + 10, 180 + panels[0].height))
    sheet.save(outs['side'])


# ----------------------------------------------------------------------------------------- main
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', default=OUT, help='output folder (default: staging\\clawsnap_2026-12-11, created if missing)')
    ap.add_argument('--no-png', action='store_true', help='skip the two preview images')
    args = ap.parse_args()
    out_dir = os.path.abspath(args.out)
    outs = {k: os.path.join(out_dir, n) for k, n in OUTNAMES.items() if not (args.no_png and k in ('top', 'side'))}
    clash = [p for p in outs.values() if os.path.exists(p)]
    if clash:
        sys.exit('REFUSING to overwrite existing file(s):\n  ' + '\n  '.join(clash))
    for p in (SRC, GLB, RIG):
        if os.path.abspath(p).startswith(out_dir + os.sep):
            sys.exit('output folder holds an input: ' + p)
    os.makedirs(out_dir, exist_ok=True)
    t0 = time.time()
    checks = {}

    # ---- source skin
    src_sha = sha256(SRC)
    s = mkskin_io.read(SRC)
    V = s['verts']; P = V['p'].astype(np.float64); nv = len(P)
    tri = np.array(s['idx']).reshape(-1, 3).astype(np.int64)
    names = list(s['names'])
    hip = names.index(REF)
    new_bones = [b for _, _, _, b in SPEC]
    already = [b for b in new_bones if b in names]
    if already:
        sys.exit(f'source skin already has {already}: is it a split skin already? Run on the plain bind output.')
    log(f'source {SRC}\n  sha256 {src_sha}; {nv} verts, {len(tri)} tris, {len(names)} bones, slots {s["slots"]}')

    # ---- donor + vertex order
    d = load_donor(GLB)
    assert len(d['P']) == nv, (len(d['P']), nv)
    jn = np.array(d['names']); J, W = d['J'], d['W']
    checks['donor_ibm_vs_rest_trs_max'] = d['rest_err']
    uv_err = float(max(np.abs(V['uv'][:, 0] - d['UV'][:, 0]).max(), np.abs(V['uv'][:, 1] - (1 - d['UV'][:, 1])).max()))
    tri_same = bool(np.array_equal(np.unique(np.sort(tri, 1), axis=0), np.unique(np.sort(d['idx'].reshape(-1, 3), 1), axis=0)))
    on = lambda nm: np.any(np.isin(jn[J], nm) & (W > 0), axis=1)
    legs = on([f'Bone{k:03d}{sfx}' for k in range(1, 7) for sfx in ('', '(mirrored)')])
    rig_parts = ~legs
    X = np.c_[d['P'][rig_parts], np.ones(rig_parts.sum())]
    sol = np.linalg.lstsq(X, P[rig_parts], rcond=None)[0]
    Aff = np.eye(4); Aff[:3, :] = sol.T; Ai = np.linalg.inv(Aff)
    fit_res = float(np.abs(X @ sol - P[rig_parts]).max())
    leg_dev = float(np.abs((np.c_[d['P'][legs], np.ones(legs.sum())] @ sol) - P[legs]).max())
    log(f'donor {GLB}\n  same vertex order: UV max diff {uv_err:.1e} (V flipped), same triangle set {tri_same}; '
        f'skin = A x donor + t on {rig_parts.sum()} non-leg verts, residual {fit_res:.1e} m '
        f'(A diag {np.round(np.diag(Aff)[:3], 6).tolist()}, t {np.round(Aff[:3, 3], 6).tolist()}); legs differ up to {leg_dev:.2f} m (re-posed by quad_fit)')
    assert uv_err < 1e-6 and tri_same and fit_res < 1e-5, 'vertex order check failed'
    checks.update(vertex_order=dict(uv_max_diff=uv_err, same_triangle_set=tri_same, affine_residual_m=fit_res,
                                    affine_rows=rows(Aff[:3], 7), affine_fit_vertices=int(rig_parts.sum()),
                                    legs_max_dev_from_affine_m=round(leg_dev, 3)))
    to_skin = lambda p: (Aff @ np.r_[p, 1])[:3]
    bindpos = {n: to_skin(np.linalg.inv(d['IBM'][k])[:3, 3]) for k, n in enumerate(d['names'])}

    # ---- host rig
    rig = host_rig(RIG)
    skin_vs_host = float(max(np.abs(np.asarray(s['binds'][k], np.float64) - rig['raw'][n]).max() for k, n in enumerate(names)))
    side_x = {}
    for sd in 'RL':
        xs = [np.linalg.inv(B)[0, 3] for n, B in rig['raw'].items() if n.startswith(sd + '_') and n not in rig['placeholder']]
        sg = np.sign(xs); assert len(set(sg)) == 1, f'host {sd}_ bones on both sides of x = 0'
        side_x[sd] = (int(sg[0]), len(xs), float(min(xs)), float(max(xs)))
    assert side_x['R'][0] == -side_x['L'][0]
    log(f'host {RIG}\n  renderer {rig["renderer"]}; skin binds vs host max diff {skin_vs_host:.1e}; '
        f'identity binds in the dump: {rig["placeholder"]}')
    log(f'  R_* bones ({side_x["R"][1]} with real binds) rest x {side_x["R"][2]:+.3f}..{side_x["R"][3]:+.3f}; '
        f'L_* ({side_x["L"][1]}) {side_x["L"][2]:+.3f}..{side_x["L"][3]:+.3f}  -> R = {"+x" if side_x["R"][0] > 0 else "-x"}')

    # ---- R vs L for the donor's two name groups, by position
    suffix_sign = {}
    for sfx in ('', '(mirrored)'):
        xs = [bindpos[f'Bone{k:03d}{sfx}'][0] for k in range(7, 12)]
        sg = set(np.sign(xs)); assert len(sg) == 1, f'claw joints{sfx} straddle x = 0'
        suffix_sign[sfx] = int(sg.pop())
    assert suffix_sign[''] == -suffix_sign['(mirrored)']
    SUF = {sd: next(sfx for sfx, sg in suffix_sign.items() if sg == side_x[sd][0]) for sd in 'RL'}
    log(f'  donor claw joints Bone007-011 at x {"+" if suffix_sign[""] > 0 else "-"}, "(mirrored)" at x '
        f'{"+" if suffix_sign["(mirrored)"] > 0 else "-"}  -> R = Bone0xx{SUF["R"]}, L = Bone0xx{SUF["L"]}')
    B = lambda sd, k: f'Bone{k:03d}{SUF[sd]}'

    # ---- part membership from the donor weights
    claw_all = [B(sd, k) for sd in 'RL' for k in range(7, 12)]
    is_claw = on(claw_all)
    lab = {}
    member = np.full(nv, -1)
    for i, (sd, part, bones, _) in enumerate(SPEC):
        own = [B(sd, k) for k in bones]
        m = np.all(np.isin(jn[J], own) | (W <= 0), axis=1) & on(own)
        lab[(sd, part)] = m
        assert not np.any(member[m] >= 0), 'vertex in two parts'
        member[m] = i
    stray = is_claw & (member < 0)
    assert not stray.any(), f'{stray.sum()} claw verts mix parts or blend with non-claw bones'
    counts = {k: int(m.sum()) for k, m in lab.items()}
    blended = {k: int((m & ((W > 0).sum(1) > 1)).sum()) for k, m in lab.items()}
    total = sum(counts.values())
    log('parts (verts, blended in the donor): ' + ', '.join(f'{k[0]} {k[1]} {counts[k]} ({blended[k]})' for k in counts) + f'; total {total}')
    assert counts == EXPECT and total == 4438, (counts, total)
    for (sd, part), m in lab.items():
        assert np.all(np.sign(P[m, 0]) == side_x[sd][0]), f'{sd} {part} has vertices across x = 0'

    # ---- every claw vertex must be exactly hip_JNT 1.0 today
    bi, bw = V['bi'], V['bw']
    rigid_hip = (bi[:, 0] == hip) & (bw[:, 0] == 1) & np.all(bw[:, 1:] == 0, axis=1)
    assert np.all(rigid_hip[is_claw]), 'a claw vertex is not 100% hip_JNT in the source'
    assert np.all(bi[is_claw, 1:] == 0)
    checks['source'] = dict(claw_verts_100pct_hip=int(rigid_hip[is_claw].sum()), all_hip_rigid_verts=int(rigid_hip.sum()),
                            skin_binds_vs_host_max=skin_vs_host)

    # ---- binds of the new bones
    new_binds, bind_src, bones_added = [], {}, []
    for sd, part, _, bone in SPEC:
        Bh = rig['binds'][bone]
        if bone in rig['placeholder']:
            par = rig['parent'][bone]
            bind_src[bone] = (f'rebuilt (sm2_retarget.read_ref): the LOD4 renderer bind is an identity placeholder, so rest = '
                              f'rest({par}) [= inverse of its real bind] x the dumped local of {bone}; bind = inverse(rest)')
            exp = np.linalg.inv(np.linalg.inv(rig['raw'][par]) @ rig['local'][bone])
            assert np.allclose(Bh, exp, atol=1e-9)
        else:
            bind_src[bone] = 'host renderer bindpose from the rig dump (sm2_retarget.read_ref)'
            assert np.array_equal(Bh, rig['raw'][bone])
        R3 = Bh[:3, :3]
        orth = float(np.abs(R3 @ R3.T - np.eye(3)).max()); det = float(np.linalg.det(R3))
        assert orth < 1e-4 and abs(det - 1) < 1e-4, (bone, orth, det)
        new_binds.append(np.asarray(Bh, np.float32))
        bones_added.append(dict(bone=bone, index=len(names) + len(bones_added), host_parent=rig['parent'][bone],
                                bind_source=bind_src[bone], rest_position=np.round(np.linalg.inv(Bh)[:3, 3], 4).tolist(),
                                rotation_orthonormal_err=orth, det=round(det, 6)))
    log('bones added: ' + '; '.join(f"{b['index']} {b['bone']} (parent {b['host_parent']}, rest {b['rest_position']})" for b in bones_added))
    for b in bones_added:
        if b['bone'] in rig['placeholder']:
            log(f"  {b['bone']}: dump bind is an identity placeholder -> rebuilt from the parent chain")

    # ---- donor motion: pivots, hinge axes, ranges
    clips = d['j']['animations']
    fit_clips = [c['name'] for c in clips if c['name'] not in SKIP_FIT]
    rel, Sall = {}, {}
    for sd in 'RL':
        need = [B(sd, k) for k in (7, 8, 9, 10, 11)] + [HULL]
        for c in clips:
            t, S = clip_skinning(d, c, need)
            Sall[(sd, c['name'])] = S
            def to_s(Sp, Sc): return Aff @ (np.linalg.inv(Sp) @ Sc) @ Ai
            rel[(sd, 'arm', c['name'])] = to_s(S[HULL], S[B(sd, 7)])
            rel[(sd, 'jaw', c['name'])] = to_s(S[B(sd, CLAW_HEAD)], S[B(sd, 10)])
            rel[(sd, 'pincer', c['name'])] = to_s(S[B(sd, CLAW_HEAD)], S[B(sd, 11)])
    parts = {}
    for i, (sd, part, bones, bone) in enumerate(SPEC):
        piv = bindpos[B(sd, PIVOT_BONE[part])]
        allM = np.concatenate([rel[(sd, part, c)] for c in fit_clips])
        allM_all = np.concatenate([rel[(sd, part, c['name'])] for c in clips])
        res = float(np.linalg.norm((allM_all @ np.r_[piv, 1])[:, :3] - piv, axis=1).max())
        parts[(sd, part)] = dict(side=sd, part=part, bone=bone, bone_index=len(names) + i, host_parent=rig['parent'][bone],
                                 vertices=counts[(sd, part)], donor_bones=[B(sd, k) for k in bones],
                                 donor_blended_vertices=blended[(sd, part)],
                                 pivot=np.round(piv, 5).tolist(),
                                 pivot_is=f'{PIVOT_NAME[part]} = donor joint {B(sd, PIVOT_BONE[part])} (bind position, skin space)',
                                 pivot_fixed_in_clips_max_m=float(f'{res:.2e}'))
        assert res < 1e-3, (sd, part, res)
    for sd in 'RL':
        pj = parts[(sd, 'jaw')]; pp = parts[(sd, 'pincer')]
        a_j = hinge_axis(np.concatenate([rel[(sd, 'jaw', c)] for c in fit_clips]))
        a_p = hinge_axis(np.concatenate([rel[(sd, 'pincer', c)] for c in fit_clips]))
        tips = {}
        for part in ('jaw', 'pincer'):
            m = lab[(sd, part)]; piv = np.array(parts[(sd, part)]['pivot'])
            tips[part] = P[m][np.argmax(np.linalg.norm(P[m] - piv, axis=1))]
        d0 = np.linalg.norm(tips['jaw'] - tips['pincer'])
        for part, a, other in (('jaw', a_j, 'pincer'), ('pincer', a_p, 'jaw')):
            piv = np.array(parts[(sd, part)]['pivot'])
            moved = (R_axis(a, 5.0) @ np.r_[tips[part] - piv, 1])[:3] + piv
            dd = float(np.linalg.norm(moved - tips[other]) - d0)
            assert abs(dd) > 0.01, 'open sign unclear'
            a = a * (1 if dd > 0 else -1)
            pr = np.array(PREP_AXES[(sd, part)], float); pr /= np.linalg.norm(pr)
            rng, off = {}, {}
            for c in clips:
                tw, sw = twist_swing(rel[(sd, part, c['name'])], a)
                rng[c['name']] = [round(float(tw.min()), 1), round(float(tw.max()), 1)]
                off[c['name']] = round(float(sw.max()), 1)
            pt = parts[(sd, part)]
            pt.update(hinge_axis=np.round(a, 5).tolist(),
                      hinge_axis_sign='a POSITIVE angle opens this part (its tip moves away from the partner part tip); '
                                      'Rodrigues on skin-space column vectors = Unity Quaternion.AngleAxis(+deg, axis)',
                      open_test=f'+5 deg alone moves the tip {abs(dd):.3f} m away from the {other} tip (tips {d0:.3f} m apart at rest)',
                      hinge_axis_prep_note_sign_free=list(PREP_AXES[(sd, part)]),
                      angle_to_prep_note_deg=round(math.degrees(math.acos(min(1.0, abs(float(a @ pr))))), 1),
                      donor_angle_deg=rng, donor_offaxis_max_deg=off,
                      chain=f'X_{part} = X_arm({sd}) * T(pivot) * R(hinge_axis, angle) * T(-pivot)  (rides the {sd} arm)')
        log(f'[{sd}] jaw axis {pj["hinge_axis"]} ({pj["angle_to_prep_note_deg"]} deg from the prep note), pincer axis {pp["hinge_axis"]} '
            f'({pp["angle_to_prep_note_deg"]} deg); jaw-pincer axes {math.degrees(math.acos(min(1, abs(np.dot(a_j, a_p) / np.linalg.norm(a_j) / np.linalg.norm(a_p))))):.1f} deg apart')
        log(f'     Move: jaw {pj["donor_angle_deg"]["DefilerMove"]}, pincer {pp["donor_angle_deg"]["DefilerMove"]}; '
            f'Melee: jaw {pj["donor_angle_deg"]["DefilerMelee"]}, pincer {pp["donor_angle_deg"]["DefilerMelee"]} (deg, + opens)')
        # arm: ball joint -> donor PCA axes
        pa = parts[(sd, 'arm')]; s0 = np.array(pa['pivot']); head = bindpos[B(sd, CLAW_HEAD)]
        rv = rot_vectors(np.concatenate([rel[(sd, 'arm', c)] for c in fit_clips]))
        _, svals, vt = np.linalg.svd(rv, full_matrices=False)
        rms = svals / math.sqrt(len(rv))
        axes = {}
        mv = [(R_axis(vt[k], 10.0) @ np.r_[head - s0, 1])[:3] + s0 - head for k in range(3)]
        k_raise = int(np.argmax([abs(m[1]) for m in mv[:2]])); k_swing = 1 - k_raise
        for name, k, sign in (('raise', k_raise, np.sign(mv[k_raise][1])),
                              ('swing_in', k_swing, -np.sign(mv[k_swing][0]) * np.sign(s0[0])),
                              ('twist', 2, np.sign(vt[2] @ (head - s0)))):
            e = vt[k] * sign
            m10 = (R_axis(e, 10.0) @ np.r_[head - s0, 1])[:3] + s0 - head
            per = {}
            for c in clips:
                r = rot_vectors(rel[(sd, 'arm', c['name'])]) @ e
                per[c['name']] = [round(float(r.min()), 1), round(float(r.max()), 1)]
            axes[name] = dict(axis=np.round(e, 4).tolist(), rms_deg=round(float(rms[k]), 1),
                              plus_10deg_moves_claw_head_m=np.round(m10, 3).tolist(), donor_range_deg=per)
        mx = {c['name']: round(float(np.max(np.linalg.norm(rot_vectors(rel[(sd, 'arm', c['name'])]), axis=1))), 1) for c in clips}
        pa.update(chain='X_arm = T(pivot) * R * T(-pivot); R = any rotation (ball joint: no single axis in the donor)',
                  donor_rotation_max_deg=mx,
                  donor_main_axes=dict(note='PCA of the donor shoulder rotation vectors (all clips but Die); range = rotation vector '
                                            'projected on the axis, deg, relative to the bind pose', **axes),
                  reference_points={'elbow (' + B(sd, ELBOW) + ')': np.round(bindpos[B(sd, ELBOW)], 4).tolist(),
                                    'claw head (' + B(sd, CLAW_HEAD) + ')': np.round(head, 4).tolist()})
        log(f'[{sd}] arm: shoulder {pa["pivot"]}; main axes raise {axes["raise"]["axis"]} (rms {axes["raise"]["rms_deg"]}), '
            f'swing_in {axes["swing_in"]["axis"]} (rms {axes["swing_in"]["rms_deg"]}), twist rms {axes["twist"]["rms_deg"]}')

    # ---- build the new skin: append the 6 bones, move bone index 0 of each claw vertex
    names2 = names + new_bones
    binds2 = [np.asarray(b, np.float32) for b in s['binds']] + new_binds
    bi2 = np.array(bi, copy=True)
    for i, (sd, part, _, bone) in enumerate(SPEC):
        bi2[lab[(sd, part)], 0] = len(names) + i
    mkskin_io.write(outs['skin'], names2, binds2, V['p'], V['n'], V['uv'], bi2, bw, s['idx'], s['slots'])

    # ---- read back + byte checks
    r = mkskin_io.read(outs['skin'])
    old_b, new_b = open(SRC, 'rb').read(), open(outs['skin'], 'rb').read()
    def bone_block_len(nm): return sum(2 + len(x.encode('ascii')) + 64 for x in nm)
    ob, nb = 24 + bone_block_len(names), 24 + bone_block_len(names2)
    hdr_ok = (old_b[:16] == new_b[:16] and old_b[20:24] == new_b[20:24]          # magic, vertex + index counts, slot count
              and np.frombuffer(new_b[8:24], '<u4').tolist() == [nv, len(s['idx']), len(names2), len(s['slots'])])
    old_bones_ok = old_b[24:ob] == new_b[24:24 + (ob - 24)]
    ov = np.frombuffer(old_b, np.uint8, nv * VREC, ob).reshape(nv, VREC)
    nvv = np.frombuffer(new_b, np.uint8, nv * VREC, nb).reshape(nv, VREC)
    diff = ov != nvv
    rows_changed = diff.any(1)
    other_identical = int((~rows_changed[~is_claw]).sum())
    claw_only_bi0 = bool(not diff[:, :32].any() and not diff[:, 34:].any())
    tail_ok = old_b[ob + nv * VREC:] == new_b[nb + nv * VREC:]
    rv_ = r['verts']
    W24 = np.zeros((nv, len(names2))); np.add.at(W24, (np.repeat(np.arange(nv), 4), rv_['bi'].astype(np.int64).ravel()), rv_['bw'].astype(np.float64).ravel())
    per_bone = {names2[b]: int((W24[:, b] > 0).sum()) for b in range(len(names2))}
    rb = dict(header=bool(hdr_ok), old_18_bone_records_byte_identical=bool(old_bones_ok),
              new_bone_names=r['names'][len(names):] == new_bones,
              new_binds_exact=bool(all(np.array_equal(np.asarray(r['binds'][len(names) + i], np.float32), new_binds[i]) for i in range(6))),
              non_claw_vertex_records_byte_identical=f'{other_identical} / {int((~is_claw).sum())}',
              claw_vertex_records_changed=f'{int(rows_changed[is_claw].sum())} / {int(is_claw.sum())}',
              changed_bytes_only_bone_index_0=claw_only_bi0, index_and_slot_blocks_byte_identical=bool(tail_ok),
              weights_unchanged=bool(np.array_equal(rv_['bw'], bw)), max_bone_index=int(rv_['bi'].max()),
              claw_part_on_its_bone=bool(all(np.all(W24[lab[(sd, p)], len(names) + i] == 1.0) for i, (sd, p, _, _) in enumerate(SPEC))),
              hip_JNT_verts_before_after=[int(np.any((bi == hip) & (bw > 0), axis=1).sum()), per_bone[REF]],
              file_bytes=len(new_b), size_growth_bytes=len(new_b) - len(old_b))
    log('READ-BACK: ' + json.dumps(rb))
    assert rb['header'] and rb['old_18_bone_records_byte_identical'] and rb['new_bone_names'] and rb['new_binds_exact']
    assert other_identical == int((~is_claw).sum()) and int(rows_changed[is_claw].sum()) == int(is_claw.sum())
    assert claw_only_bi0 and tail_ok and rb['weights_unchanged'] and rb['claw_part_on_its_bone']
    assert rb['hip_JNT_verts_before_after'][1] == rb['hip_JNT_verts_before_after'][0] - 4438
    checks['read_back'] = rb
    checks['verts_per_bone'] = per_bone

    # ---- seams: a claw part must share no position or triangle with anything that moves differently
    q = np.round(P / WELD).astype(np.int64)
    _, wid = np.unique(q, axis=0, return_inverse=True); wid = wid.ravel()
    grp = np.full(nv, -1)                                        # motion group: 0..5 claw parts, 6 + bone index set otherwise
    for i, (sd, part, _, _) in enumerate(SPEC):
        grp[lab[(sd, part)]] = i
    key_other = {}
    for v_ in np.flatnonzero(grp < 0):
        k = tuple(sorted(set(int(b) for b, w_ in zip(bi[v_], bw[v_]) if w_ > 0)))
        grp[v_] = 6 + key_other.setdefault(k, len(key_other))
    seam = 0
    order = np.argsort(wid, kind='stable'); ws, gs = wid[order], grp[order]
    cut = np.flatnonzero(np.diff(ws)) + 1
    for g in np.split(gs, cut):
        if len(g) > 1 and (g < 6).any() and len(set(g.tolist())) > 1:
            seam += 1
    cross = (grp[tri] < 6).any(1) & ~((grp[tri] == grp[tri][:, :1]).all(1))
    cross_tri = int(cross.sum())
    gname = {i: f'{sd} {part}' for i, (sd, part, _, _) in enumerate(SPEC)}
    band_info = {}
    for sd in 'RL':                     # triangles joining two groups stretch when the groups move: measure the donor's own stretch
        bt = tri[cross & (np.sign(P[tri[:, 0], 0]) == side_x[sd][0])]
        if not len(bt):
            continue
        E = np.unique(np.sort(np.concatenate([bt[:, [0, 1]], bt[:, [1, 2]], bt[:, [2, 0]]]), 1), axis=0)
        L0 = np.linalg.norm(P[E[:, 0]] - P[E[:, 1]], axis=1)
        vs_ = np.unique(E); pos = {int(v): i for i, v in enumerate(vs_)}
        ia = np.array([pos[int(a)] for a in E[:, 0]]); ib = np.array([pos[int(b)] for b in E[:, 1]])
        ph = np.c_[d['P'][vs_], np.ones(len(vs_))]
        rmin, rmax = 1.0, 1.0
        for cname in fit_clips:
            S = Sall[(sd, cname)]
            Xd = 0
            for k in range(4):
                w = np.where(W[vs_, k] > 0, W[vs_, k], 0.0)
                for jj in np.unique(J[vs_, k][w > 0]):
                    sel = (J[vs_, k] == jj) & (w > 0)
                    Mt = S[d['names'][jj]]
                    Xk = np.zeros((len(Mt), len(vs_), 3))
                    Xk[:, sel] = np.einsum('tij,nj->tni', Mt, ph[sel])[:, :, :3]
                    Xd = Xd + w[None, :, None] * Xk * sel[None, :, None]
            Xs = Xd @ Aff[:3, :3].T + Aff[:3, 3]
            r = np.linalg.norm(Xs[:, ia] - Xs[:, ib], axis=2) / L0
            rmin, rmax = min(rmin, float(r.min())), max(rmax, float(r.max()))
        groups = sorted({gname.get(int(g), 'other') for g in np.unique(grp[bt])})
        donor_j = sorted({d['names'][int(J[v, k])] for v in vs_ for k in range(4) if W[v, k] > 0})
        band_info[sd] = dict(triangles=int(len(bt)), joins=groups, donor_joints=donor_j,
                             donor_clip_edge_length_ratio=[round(rmin, 3), round(rmax, 3)],
                             note='no shared (welded) positions: a thin sleeve of triangles between the two parts; it stretches '
                                  'in the donor clips by this much, and ClawSnap hinges the same parts the same way')
    checks['seams'] = dict(coincident_positions_shared_by_a_claw_part_and_another_motion_group=seam,
                           triangles_spanning_a_claw_part_and_another_group=cross_tri, weld_m=WELD, sleeves=band_info)
    log(f'seams: {seam} welded positions shared between a claw part and anything else (0 = no tearing); '
        f'{cross_tri} triangles join two groups: ' + '; '.join(f"{sd}: {b['triangles']} tris {b['joins']} (donor joints {b['donor_joints']}), "
                                                              f"donor clips stretch their edges x{b['donor_clip_edge_length_ratio']}"
                                                              for sd, b in band_info.items()))

    # ---- formula checks: X = identity gives today's look; helper-off look in the one dumped frame
    hipB = np.asarray(s['binds'][hip], np.float64)
    ident_err = max(float(np.abs(np.linalg.inv(np.asarray(b, np.float64)) @ np.asarray(b, np.float64) - np.eye(4)).max()) for b in new_binds)
    L_hip = chain_to_root(rig, REF)
    off_now = {}
    for i, (sd, part, _, bone) in enumerate(SPEC):
        m = lab[(sd, part)]; Ph = np.c_[P[m], np.ones(m.sum())]
        today = Ph @ (L_hip @ hipB).T
        off = Ph @ (chain_to_root(rig, bone) @ np.asarray(new_binds[i], np.float64)).T
        dist = np.linalg.norm(off[:, :3] - today[:, :3], axis=1)
        off_now[f'{sd} {part}'] = [round(float(dist.mean()), 3), round(float(dist.max()), 3)]
    checks['helper_formula'] = dict(inverse_bind_times_bind_max_err=ident_err,
                                    helper_off_in_dumped_frame_mean_max_m=off_now,
                                    note='helper off = the bones keep their stock pose: one idle frame from the dump (turret yaw -7.7 deg, '
                                         'hydraulics 1.9-10.3 deg off bind). T133b: the hydraulics swing 1.9-2.7 deg p-p in idle/fight and '
                                         '34-71 deg p-p in walk; the autocannons never move but ride the turret (body_JNT 80 deg p-p in a fight).')
    log(f'X = I check: inverse(B_h) x B_h max err {ident_err:.1e}; helper-off displacement in the dumped idle frame (mean, max m): {off_now}')

    # ---- JSON
    J_ = dict(
        what='ClawSnap skin data for the Defiler (CB-006): each claw part on its own spare Dunecrawler bone',
        written=time.strftime('%Y-%m-%d %H:%M:%S'), tool='tools\\defiler_claw_split.py',
        inputs=dict(skin=dict(path=SRC, sha256=src_sha), donor=dict(path=GLB, sha256=sha256(GLB)), rig=dict(path=RIG, sha256=sha256(RIG))),
        output_skin=dict(path=outs['skin'], sha256=sha256(outs['skin']), bones=len(names2), vertices=nv),
        units=['unit_cha_defiler', 'unit_dae_defiler_khorne', 'unit_dae_defiler_nurgle', 'unit_dae_defiler_slaanesh',
               'unit_dae_defiler_tzeentch'],
        space='skin space = the mkskin / host renderer mesh space, metres; +x = the unit\'s right (host R_* bones), +y up, +z forward',
        matrix_convention='4x4 as rows m[r][c] (the mkskin and Unity Matrix4x4 fields), column vectors p\' = M p, translation = (m03, m13, m23)',
        formula=dict(world='W_h = W_hip * B_hip * X * inverse(B_h)   (the four hydraulics are hip_JNT children: local = B_hip * X * '
                           'inverse(B_h); the autocannons hang under weapon_JNT: local = inverse(W_weapon) * W_h)',
                     arm='X_arm = T(shoulder) * R_arm * T(-shoulder)',
                     jaw='X_jaw = X_arm * T(jaw_pivot) * AngleAxis(jaw_deg, jaw_hinge_axis) * T(-jaw_pivot)',
                     pincer='X_pincer = X_arm * T(pincer_pivot) * AngleAxis(pincer_deg, pincer_hinge_axis) * T(-pincer_pivot)',
                     identity='X = identity on all six = exactly today\'s look'),
        hip_JNT=dict(bone_index=hip, bind=rows(hipB), note='translation-only bind (rest at its inverse)'),
        bones_added=bones_added,
        parts=[dict(parts[(sd, part)], bind=rows(new_binds[i]), rest=rows(np.linalg.inv(np.asarray(new_binds[i], np.float64))),
                    bind_source=bind_src[bone], ref_bone=REF, ref_bind=rows(hipB))
               for i, (sd, part, _, bone) in enumerate(SPEC)],
        side_evidence=dict(host=f'R_* bones (real binds) all at x {"+" if side_x["R"][0] > 0 else "-"} ({side_x["R"][2]:+.3f}..{side_x["R"][3]:+.3f}), '
                                f'L_* all at x {"+" if side_x["L"][0] > 0 else "-"}',
                           donor=f'Bone007-011 (plain names) at skin x {"+" if suffix_sign[""] > 0 else "-"}; "(mirrored)" at x '
                                 f'{"+" if suffix_sign["(mirrored)"] > 0 else "-"}; every part vertex on its side',
                           result=f'R = plain names, L = "(mirrored)"' if SUF['R'] == '' else 'R = "(mirrored)", L = plain names'),
        donor_clips=dict(names=[c['name'] for c in clips], fit_uses=fit_clips, fps=30,
                         note='ranges are relative to the bind pose (the skin as written); jaw/pincer: twist about the hinge axis, + opens'),
        helper_rules_from_T130=['write all six bones every LateUpdate; "off" = keep writing X = identity (stopping lets the stock '
                                'piston swing, up to 71 deg p-p in walk, show on the claws; see checks.helper_formula)',
                                'autocannon_* hang under weapon_JNT (turret): set them in world space from the hull, after the '
                                'turret pose is final; run the late-writer check in the first test',
                                'the hydraulics are hull children: their local = B_hip * X * inverse(B_h) can be written directly'],
        checks=checks)
    with open(outs['json'], 'x', encoding='utf-8') as fh:
        json.dump(J_, fh, indent=1)
    log('wrote', outs['skin'], '|', outs['json'])

    # ---- previews
    if 'top' in outs:
        keys = [(sd, p) for sd, p, _, _ in SPEC]
        lab_key = np.zeros(nv, np.int64)
        for k, key in enumerate(keys):
            lab_key[lab[key]] = k + 1
        posed, pose_txt = {}, 'arm raise +25, jaw +30 (open), pincer -30 (close), as in the donor walk'
        for sd in 'RL':
            pa = parts[(sd, 'arm')]
            Xa = T(pa['pivot']) @ R_axis(pa['donor_main_axes']['raise']['axis'], 25.0) @ T(-np.array(pa['pivot']))
            posed[(sd, 'arm')] = Xa
            for part, deg in (('jaw', 30.0), ('pincer', -30.0)):
                pt = parts[(sd, part)]
                posed[(sd, part)] = Xa @ T(pt['pivot']) @ R_axis(pt['hinge_axis'], deg) @ T(-np.array(pt['pivot']))
        previews(P, tri, lab_key, parts, outs, posed, pose_txt)
        for k in ('top', 'side'):
            log('wrote', outs[k], Image.open(outs[k]).size)
    log(f'done in {time.time() - t0:.1f} s')


if __name__ == '__main__':
    main()
