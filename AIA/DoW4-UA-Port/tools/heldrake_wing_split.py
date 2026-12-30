"""Heldrake wing split (offline, 12-11).

Re-weights the rigid cha_heldrake skin (1 bone, root_JNT, every vertex 1.0) onto
  root_JNT, pilot_L_shoulder_JNT, pilot_L_elbow_JNT, pilot_R_shoulder_JNT, pilot_R_elbow_JNT
so game code can flap the wings by driving the hidden deffkopta pilot's arm bones.

Run:  python -I tools\\heldrake_wing_split.py [--out DIR]
Reads only : the source .mkskin, the host rig dump, the chaos pack json (slot -> texture names).
Writes only: cha_heldrake_wings.mkskin, heldrake_wing_pivots.json, wing_weights_top.png,
             wing_weights_front.png, wing_flap_sim.png  (refuses to overwrite any existing file).

Method (all numbers are measured from the files unless the log says GUESS):
  * L side   : sign of pilot_L_shoulder_JNT's rest x (inverse of its Unity bind) relative to root_JNT.
  * forward  : head slot centroid vs tail slot centroid.
  * wing     : the three wing-sheet sub-meshes (textures wing_01..03), plus any other mesh island
               mounted outboard of the shoulder line at shoulder height (the shoulder spikes).
               Everything else (body, neck, head, tail, legs, forearm claws, lower flank fins) = root 1.0.
  * shoulder : |x| where the shoulder-height slice histogram turns from thick body to thin sheet;
               pivot at the sheets' mid-thickness (y) and mid-chord (z) just outboard of that line.
  * elbow    : on the leading spar (leading edge of the front blade) at 45 % of the way from the
               shoulder to the spar tip, unless a natural kink is found on both sides.
  * weights  : linear ramps in |x| (hinge lines parallel to the forward axis, the flap axis):
               0.5 m wide centred on the shoulder line, 0.7 m wide centred on the elbow line.
  * binds    : new bones = inverse(T(pivot)) (pure translation), root_JNT bind copied unchanged.
"""
import argparse, json, math, os, re, sys, time

TOOLS = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, TOOLS)
import numpy as np
from PIL import Image, ImageDraw, ImageFont
import mkskin_io

PORT = os.path.dirname(TOOLS)
HELD = os.path.join(PORT, 'staging', 'chaos_pack', 'ChaosDaemonsUA', 'infantry', 'cha_heldrake')
SRC = os.path.join(HELD, 'cha_heldrake.mkskin')
RIG = os.path.join(PORT, 'staging', 'host_rigs', 'ork_deffkopta_rokkitAvatar.json')
PACK = os.path.join(PORT, 'staging', 'chaos_pack', 'ChaosDaemonsUA', 'aia-chaos.modkit.json')
SKIN_KEY = 'infantry/cha_heldrake/cha_heldrake.mkskin'
# slot -> texture as found in the pack on 12-11 (used only if the pack json is missing)
FALLBACK_TEX = ['legs_01', 'tail_01', 'armor_02', 'body_02', 'arms_01', 'armor_01', 'wing_04', 'wing_02',
                'wing_01', 'body_03', 'neck_01', 'head_01', 'body_01', 'wing_03']

BONES = ['root_JNT', 'pilot_L_shoulder_JNT', 'pilot_L_elbow_JNT', 'pilot_R_shoulder_JNT', 'pilot_R_elbow_JNT']
SH_BLEND = 0.5     # m, linear blend centred on the shoulder line (the narrow ramp; also where the shoulder islands are picked)
ELBOW_Y = 2.25     # m; None = the tool's own mid-thickness estimate (see --elbow-y)
SH_WIDE = True     # 12-11 sweep study (staging\\heldrake_wings_work\\sweep\\SWEEP_NOTE.md section 7): the shoulder ramp runs from the narrow
                   # ramp's start to the elbow ramp's start (|x| 1.35 -> ~3.25), so a swept wing bends its inner part gradually
                   # (0 clipped vertices, band stretch 2.3x at 60 deg) instead of shearing a 0.5 m strip (5.5x). --narrow-shoulder = the 12-11 04:50 skin
EL_BLEND = 0.7     # m, linear blend centred on the elbow line
ELBOW_FRAC = 0.45  # elbow at 45 % shoulder -> spar tip
THIN = 0.15        # m, median local thickness below which a slice is "wing sheet"
WELD = 1e-4        # m, the mesh is split per corner; weld positions to get connectivity
SIM_SH, SIM_EL = 30.0, 20.0  # degrees for the flap simulation

COL = np.array([(140, 140, 140), (40, 110, 255), (0, 205, 205), (255, 90, 40), (245, 200, 0)], float)
OUTNAMES = dict(skin='cha_heldrake_wings.mkskin', json='heldrake_wing_pivots.json', top='wing_weights_top.png',
                front='wing_weights_front.png', sim='wing_flap_sim.png')


def log(*a):
    print(*a, flush=True)


def font(size):
    try:
        return ImageFont.load_default(size=size)
    except Exception:
        return ImageFont.load_default()


# ----------------------------------------------------------------------------------------- inputs
def slot_textures(nslots):
    try:
        pack = json.load(open(PACK, encoding='utf-8'))
        ops = pack['ops'] if isinstance(pack, dict) and 'ops' in pack else pack
        found = []
        def walk(o):
            if isinstance(o, dict):
                if o.get('skin') == SKIN_KEY and 'materials' in o:
                    found.append(o)
                for v in o.values():
                    walk(v)
            elif isinstance(o, list):
                for v in o:
                    walk(v)
        walk(ops)
        mats = found[0]['materials']
        tex = [os.path.splitext(os.path.basename(m['albedo']))[0].replace('ch_heldrake_', '') for m in mats]
        assert len(tex) == nslots, (len(tex), nslots)
        return tex, 'pack json (setUnitMesh materials, one per slot)'
    except Exception as e:  # pragma: no cover
        log('  WARNING: pack json not usable (%s); using the 12-11 slot list' % e)
        return FALLBACK_TEX[:nslots], 'fallback list (GUESS: pack json unreadable)'


def host_rig_evidence(skin_root_bind):
    rig = json.load(open(RIG, encoding='utf-8'))
    binds = {}
    for r in rig['renderers']:
        for b in r['bones']:
            binds.setdefault(b['name'], np.array(b['bind'], float).reshape(4, 4))  # row-major, t in [:3,3]
    need = ['root_JNT', 'pilot_L_shoulder_JNT', 'pilot_R_shoulder_JNT', 'pilot_L_elbow_JNT', 'pilot_R_elbow_JNT']
    rest = {n: np.linalg.inv(binds[n])[:3, 3] for n in need}
    ev = {n: [round(float(c), 4) for c in rest[n]] for n in need}
    dL = rest['pilot_L_shoulder_JNT'][0] - rest['root_JNT'][0]
    dR = rest['pilot_R_shoulder_JNT'][0] - rest['root_JNT'][0]
    dLe = rest['pilot_L_elbow_JNT'][0] - rest['root_JNT'][0]
    all_L = [n for n in binds if n.startswith('pilot_L_')]
    neg = sum(np.linalg.inv(binds[n])[0, 3] < -1e-3 for n in all_L)
    same_space = float(np.abs(binds['root_JNT'] - skin_root_bind).max())
    if abs(dL) < 0.02 or np.sign(dL) == np.sign(dR):
        L_sign, how = +1, 'GUESS (+x): host evidence ambiguous'
    else:
        L_sign, how = int(np.sign(dL)), 'measured'
    return dict(L_sign=L_sign, how=how, rest=ev, dL=float(dL), dR=float(dR), dLe=float(dLe),
                L_bones_negative=f'{neg}/{len(all_L)}', root_bind_diff=same_space)


def islands(tri_w, n):
    """connected components over welded vertex ids (min-label propagation + pointer jumping)"""
    lab = np.arange(n)
    e = np.concatenate([tri_w[:, [0, 1]], tri_w[:, [1, 2]], tri_w[:, [2, 0]]])
    while True:
        m = np.minimum(lab[e[:, 0]], lab[e[:, 1]])
        new = lab.copy()
        np.minimum.at(new, e[:, 0], m)
        np.minimum.at(new, e[:, 1], m)
        new = new[new]
        if np.array_equal(new, lab):
            return lab
        lab = new


def local_thickness(Q, col=0.1):
    """median over 0.1 m z-columns of the y-extent (needs >= 3 points per column)"""
    if len(Q) < 5:
        return np.nan
    zc = np.floor(Q[:, 2] / col).astype(np.int64)
    o = np.argsort(zc, kind='stable'); zc, y = zc[o], Q[o, 1]
    cut = np.flatnonzero(np.diff(zc)) + 1
    ext = [np.ptp(g) for g in np.split(y, cut) if len(g) >= 3]
    return float(np.median(ext)) if ext else np.nan


def two_segment_break(xs, zs):
    best = None
    for k in range(4, len(xs) - 4):
        a1 = np.polyfit(xs[:k], zs[:k], 1); a2 = np.polyfit(xs[k:], zs[k:], 1)
        e = np.sum((zs[:k] - np.polyval(a1, xs[:k])) ** 2) + np.sum((zs[k:] - np.polyval(a2, xs[k:])) ** 2)
        if best is None or e < best[0]:
            best = (e, float(xs[k]), float(a1[0]), float(a2[0]))
    one = np.sum((zs - np.polyval(np.polyfit(xs, zs, 1), xs)) ** 2)
    ang = math.degrees(abs(math.atan(best[3]) - math.atan(best[2])))
    return dict(break_absx=best[1], slope_in=best[2], slope_out=best[3], turn_deg=ang, sse2=float(best[0]), sse1=float(one))


# ----------------------------------------------------------------------------------------- maths
def T(t):
    M = np.eye(4); M[:3, 3] = t; return M


def R_axis(axis, deg):
    a = math.radians(deg); k = np.asarray(axis, float); k = k / np.linalg.norm(k)
    K = np.array([[0, -k[2], k[1]], [k[2], 0, -k[0]], [-k[1], k[0], 0]])
    M = np.eye(4); M[:3, :3] = np.eye(3) + math.sin(a) * K + (1 - math.cos(a)) * K @ K
    return M


def skin_mats(piv, fwd, th_s, th_e):
    """skinning matrices (world @ bind) for the 5 bones; lift = +angle on +x side about +fwd*z"""
    mats = [np.eye(4)] * 5
    axis = (0, 0, fwd)
    for side, (bs, be) in (('L', (1, 2)), ('R', (3, 4))):
        ps, pe, sg = np.array(piv[side]['shoulder']), np.array(piv[side]['elbow']), piv[side]['x_sign']
        lift = sg * fwd  # rotation sign that raises this side's wing tips
        Rs, Re = R_axis(axis, lift * th_s), R_axis(axis, lift * th_e)
        Ms = T(ps) @ Rs @ T(-ps)
        Me = T(ps) @ Rs @ T(pe - ps) @ Re @ T(-pe)
        mats[bs], mats[be] = Ms, Me
    return np.array(mats)


def lbs(P, W5, mats):
    Ph = np.c_[P, np.ones(len(P))]
    out = np.zeros_like(P)
    for b in range(5):
        if np.any(W5[:, b] > 0):
            out += W5[:, b, None] * (Ph @ mats[b].T)[:, :3]
    return out


# ----------------------------------------------------------------------------------------- render
class Sampler:
    def __init__(self, tri, k=8, seed=7):
        rng = np.random.default_rng(seed)
        r1, r2 = rng.random((2, k, len(tri)))
        sq = np.sqrt(r1)
        a = np.concatenate([np.eye(3)[:, :, None].repeat(len(tri), 2), np.stack([1 - sq, sq * (1 - r2), sq * r2], 1)], 0)
        self.bary = a  # (k+3, 3, ntri)
        self.tri = tri
        self.corner = np.argmax(a, axis=1)  # nearest corner per sample (k+3, ntri)

    def points(self, Pv):
        V = Pv[self.tri]  # (ntri,3,3)
        pts = np.einsum('sct,tcd->std', self.bary, V)  # (k+3, ntri, 3)
        n = np.cross(V[:, 1] - V[:, 0], V[:, 2] - V[:, 0])
        n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-12
        return pts.reshape(-1, 3), np.broadcast_to(n, pts.shape).reshape(-1, 3)

    def vert_of_sample(self):
        return np.take_along_axis(self.tri.T[None].repeat(self.bary.shape[0], 0), self.corner[:, None, :], 1)[:, 0, :].reshape(-1)


def zrender(u, v, depth, rgb, W, H, bg=18):
    ui, vi = np.floor(u).astype(np.int64), np.floor(v).astype(np.int64)
    ok = (ui >= 0) & (ui < W) & (vi >= 0) & (vi < H)
    pix = vi[ok] * W + ui[ok]
    o = np.lexsort((depth[ok], pix)); pix = pix[o]; c = rgb[ok][o]
    last = np.r_[pix[1:] != pix[:-1], True]
    img = np.full((H * W, 3), bg, np.uint8)
    img[pix[last]] = np.clip(c[last], 0, 255).astype(np.uint8)
    cov = np.zeros(H * W, bool); cov[pix] = True
    return img.reshape(H, W, 3), cov.reshape(H, W)


class View:
    """'top': camera above (+y) looking down, +x right, forward up.  'front': camera ahead of the head
    looking back at the creature, so +x appears on the LEFT (true front view)."""
    def __init__(self, kind, lo, hi, ppm, fwd):
        self.kind, self.lo, self.hi, self.ppm, self.fwd = kind, np.array(lo, float), np.array(hi, float), ppm, fwd
        a, b = (0, 2) if kind == 'top' else (0, 1)
        self.W = int(round((self.hi[a] - self.lo[a]) * ppm)); self.H = int(round((self.hi[b] - self.lo[b]) * ppm))

    def uv(self, X):
        X = np.atleast_2d(X)
        if self.kind == 'top':
            u = (X[:, 0] - self.lo[0]) * self.ppm
            v = ((self.hi[2] - X[:, 2]) if self.fwd > 0 else (X[:, 2] - self.lo[2])) * self.ppm
        else:
            u = ((self.hi[0] - X[:, 0]) if self.fwd > 0 else (X[:, 0] - self.lo[0])) * self.ppm
            v = (self.hi[1] - X[:, 1]) * self.ppm
        return u, v

    def depth_shade(self, X, N):
        if self.kind == 'top':
            return X[:, 1], 0.35 + 0.65 * np.abs(N[:, 1])
        return X[:, 2] * self.fwd, 0.35 + 0.65 * np.abs(N[:, 2])

    def render(self, X, N, rgb):
        u, v = self.uv(X); d, sh = self.depth_shade(X, N)
        return zrender(u, v, d, rgb * sh[:, None], self.W, self.H)

    def xpix(self, x):
        return float(self.uv(np.array([[x, 0, 0]]))[0][0])

    def grid(self, dr, f):
        a, b = (0, 2) if self.kind == 'top' else (0, 1)
        for g in range(int(math.ceil(self.lo[a])), int(math.floor(self.hi[a])) + 1):
            p = np.zeros(3); p[a] = g; p[b] = self.lo[b]
            u, _ = self.uv(p); dr.line([(u[0], 0), (u[0], self.H)], fill=(38, 38, 38))
            dr.text((u[0] + 2, 2), str(g), fill=(150, 150, 60), font=f)
        for g in range(int(math.ceil(self.lo[b])), int(math.floor(self.hi[b])) + 1):
            p = np.zeros(3); p[b] = g; p[a] = self.lo[a]
            _, v = self.uv(p); dr.line([(0, v[0]), (self.W, v[0])], fill=(38, 38, 38))
            dr.text((2, v[0] - 14), str(g), fill=(150, 150, 60), font=f)


def mark(dr, view, p, label, f, col=(255, 255, 255)):
    u, v = view.uv(np.array(p)); u, v = float(u[0]), float(v[0])
    dr.ellipse([u - 6, v - 6, u + 6, v + 6], outline=col, width=2)
    dr.line([(u - 9, v), (u + 9, v)], fill=col); dr.line([(u, v - 9), (u, v + 9)], fill=col)
    dr.text((u + 8, v - 18), label, fill=col, font=f)


def dashed_vline(dr, x, H, col, dash=6):
    for y in range(0, H, dash * 2):
        dr.line([(x, y), (x, min(H, y + dash))], fill=col)


# ----------------------------------------------------------------------------------------- main
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', default=HELD, help='output folder (default: the cha_heldrake folder)')
    ap.add_argument('--narrow-shoulder', action='store_true', help='the old 0.5 m shoulder ramp (the 12-11 04:50 skin)')
    ap.add_argument('--elbow-y', type=float, default=2.25, help='elbow pivot height in mesh space (shipped 2.25); -1 = the tool estimate')
    args = ap.parse_args()
    global SH_WIDE, ELBOW_Y
    SH_WIDE = not args.narrow_shoulder
    ELBOW_Y = None if args.elbow_y < 0 else args.elbow_y
    out_dir = os.path.abspath(args.out)
    outs = {k: os.path.join(out_dir, n) for k, n in OUTNAMES.items()}
    clash = [p for p in outs.values() if os.path.exists(p)]
    if clash:
        sys.exit('REFUSING to overwrite existing file(s):\n  ' + '\n  '.join(clash))
    if not os.path.isdir(out_dir):
        sys.exit('output folder missing: ' + out_dir)
    t0 = time.time()

    # ---- source skin
    s = mkskin_io.read(SRC)
    V = s['verts']; P = V['p'].astype(np.float64); nv = len(P)
    idx = np.array(s['idx']); tri = idx.reshape(-1, 3).astype(np.int64)
    assert s['names'] == ['root_JNT'], s['names']
    assert np.all(V['bi'] == 0) and np.all(V['bw'][:, 0] == 1) and np.all(V['bw'][:, 1:] == 0), 'source not rigid'
    root_bind = np.array(s['binds'][0], np.float32)
    log(f'source: {nv} verts, {len(tri)} tris, {len(s["slots"])} slots, bones {s["names"]}, root bind t {root_bind[:3, 3].round(4).tolist()}')
    slot = np.full(nv, -1)
    for k, (st, c) in enumerate(s['slots']):
        vi = idx[st:st + c]
        assert np.all((slot[vi] == -1) | (slot[vi] == k)), 'vertex shared between slots'
        slot[vi] = k
    assert np.all(slot >= 0)
    tex, tex_src = slot_textures(len(s['slots']))
    log('slot textures from', tex_src + ':', ', '.join(f'{k}:{t}' for k, t in enumerate(tex)))

    # ---- L side from the host rig
    ev = host_rig_evidence(root_bind.astype(float))
    sL = ev['L_sign']
    log(f"host rig: rest x  root {ev['rest']['root_JNT'][0]:+.4f}  L_shoulder {ev['rest']['pilot_L_shoulder_JNT'][0]:+.4f}"
        f"  R_shoulder {ev['rest']['pilot_R_shoulder_JNT'][0]:+.4f}  L_elbow {ev['rest']['pilot_L_elbow_JNT'][0]:+.4f}"
        f"  R_elbow {ev['rest']['pilot_R_elbow_JNT'][0]:+.4f}; pilot_L_* bones at -x: {ev['L_bones_negative']};"
        f" host root bind vs skin root bind max diff {ev['root_bind_diff']:.5f}")
    log(f"  -> L is {'+x' if sL > 0 else '-x'} ({ev['how']})")

    # ---- forward axis from head vs tail sub-meshes
    head = np.isin(slot, [k for k, t in enumerate(tex) if t.startswith('head')])
    tail = np.isin(slot, [k for k, t in enumerate(tex) if t.startswith('tail')])
    zh, zt = P[head, 2].mean(), P[tail, 2].mean()
    fwd = int(np.sign(zh - zt))
    log(f'forward: head sub-mesh z {P[head,2].min():.2f}..{P[head,2].max():.2f} (mean {zh:.2f}), tail z {P[tail,2].min():.2f}..'
        f'{P[tail,2].max():.2f} (mean {zt:.2f}) -> forward = {"+" if fwd > 0 else "-"}z')

    # ---- connectivity (position weld) and wing sheets
    q = np.round(P / WELD).astype(np.int64)
    _, first, wid = np.unique(q, axis=0, return_index=True, return_inverse=True)
    wid = wid.ravel()
    lab = islands(wid[tri], len(first))
    isl = lab[wid]
    U = np.zeros(nv, bool); U[first] = True
    sheet_slots = [k for k, t in enumerate(tex) if re.fullmatch(r'wing_0[123]', t)]
    sheet = np.isin(slot, sheet_slots)
    sheet_isl = np.unique(isl[sheet])
    pure = not np.any(np.isin(isl, sheet_isl) & ~sheet)
    ax = np.abs(P[:, 0])
    log(f'{len(first)} unique positions, {len(np.unique(isl))} islands; sheet slots {sheet_slots} '
        f'({[tex[k] for k in sheet_slots]}) -> {len(sheet_isl)} islands, pure={pure}; '
        f'non-sheet geometry max |x| {ax[~sheet].max():.3f} (slot {tex[slot[~sheet][np.argmax(ax[~sheet])]]}), sheet max |x| {ax[sheet].max():.3f}')
    assert pure, 'a sheet island is welded to non-sheet geometry'

    # per-island stats
    nI = isl.max() + 1
    i_min = np.full(nI, np.inf); np.minimum.at(i_min, isl, ax)
    i_max = np.full(nI, -np.inf); np.maximum.at(i_max, isl, ax)
    i_ymin = np.full(nI, np.inf); np.minimum.at(i_ymin, isl, P[:, 1])
    i_sx = np.zeros(nI); np.add.at(i_sx, isl, P[:, 0])

    piv, hist_txt, joint_txt = {}, {}, {}
    wing = sheet.copy()
    mounted_all = []
    W5 = np.zeros((nv, 5))
    for side, sg in (('L', sL), ('R', -sL)):
        on = sg * P[:, 0] > 0
        # -- shoulder-height band from the sheets near the body
        near = sheet & on & (ax < 2.5)
        y_lo = P[near, 1].min() - 0.3
        z_lo, z_hi = P[near, 2].min() - 0.5, P[near, 2].max() + 0.5
        band = on & U & (P[:, 1] > y_lo) & (P[:, 2] > z_lo) & (P[:, 2] < z_hi)
        bins = np.round(np.arange(0.80, 3.0001, 0.05), 3)
        thick, cnt, cnt_sheet = [], [], []
        for b in bins:
            m = band & (ax >= b) & (ax < b + 0.05)
            thick.append(local_thickness(P[m])); cnt.append(int(m.sum())); cnt_sheet.append(int((m & sheet).sum()))
        thick = np.array(thick)
        sm = np.array([np.nanmedian(thick[max(0, k - 1):k + 2]) for k in range(len(thick))])  # 3-bin running median
        k0 = next(k for k in range(1, len(bins) - 10) if np.all(sm[k:k + 10] < THIN))
        x_root = float(bins[k0])
        hist_txt[side] = ' '.join(f'{b:.2f}:{t:.3f}({c})' for b, t, c in zip(bins[:30], thick[:30], cnt[:30]))
        log(f'[{side}] slice histogram |x|:median local thickness m (unique verts), band y>{y_lo:.2f} z {z_lo:.2f}..{z_hi:.2f}:')
        log('   ' + hist_txt[side])
        log(f'[{side}] root: thick->thin at |x| = {x_root:.2f} (smoothed: bin {bins[k0-1]:.2f} = {sm[k0-1]:.3f} m, bin {x_root:.2f} = {sm[k0]:.3f} m,'
            f' stays < {THIN} m for 0.5 m; body-side bins 0.80-{bins[k0-1]:.2f} median {np.median(thick[:k0]):.3f} m, '
            f'sheet-side next 0.5 m median {np.median(thick[k0:k0+10]):.3f} m); sheets start at |x| {ax[sheet & on].min():.3f}')
        # -- shoulder pivot: sheets' mid-thickness / mid-chord just outboard of the root line
        slab = sheet & on & (ax >= x_root) & (ax < x_root + 0.10)
        Q = P[slab]
        y1, y2 = np.percentile(Q[:, 1], [1, 99]); z1, z2 = np.percentile(Q[:, 2], [1, 99])
        p_s = np.round([sg * x_root, 0.5 * (y1 + y2), 0.5 * (z1 + z2)], 4)
        log(f'[{side}] shoulder slab |x| {x_root:.2f}..{x_root+0.1:.2f}: sheet y {y1:.3f}..{y2:.3f}, chord z {z1:.3f}..{z2:.3f} -> pivot {p_s.tolist()}')
        # -- leading spar = leading edge of the front blade (sheet island holding the most forward point)
        cand = sheet & on
        front_isl = isl[np.flatnonzero(cand)[np.argmax(fwd * P[cand, 2])]]
        fb = isl == front_isl
        d = np.linalg.norm(P[fb] - p_s, axis=1)
        tip = P[fb][np.argmax(d)]
        xs, ys, zs = [], [], []
        for b in np.arange(ax[fb].min(), ax[fb].max(), 0.1):
            m = fb & (ax >= b) & (ax < b + 0.1)
            if m.sum() < 3:
                continue
            Qb = P[m]; zz = fwd * Qb[:, 2]; lead = zz > zz.max() - 0.08
            xs.append(np.abs(Qb[lead, 0]).mean()); ys.append(Qb[lead, 1].mean()); zs.append(Qb[lead, 2].mean())
        xs, ys, zs = map(np.array, (xs, ys, zs))
        kink = two_segment_break(xs, zs)
        kink_y = two_segment_break(xs, ys)
        joint_txt[side] = kink
        log(f'[{side}] front blade = slot {tex[slot[fb][0]]}, tip {np.round(tip, 3).tolist()} ({d.max():.2f} m from shoulder); '
            f'leading edge z(|x|) best 2-segment break |x| {kink["break_absx"]:.2f}, turn {kink["turn_deg"]:.1f} deg '
            f'(sse {kink["sse2"]:.3f} vs 1-line {kink["sse1"]:.3f}); y(|x|) turn {kink_y["turn_deg"]:.1f} deg')
        piv[side] = dict(x_sign=int(sg), x_root=x_root, shoulder=p_s, tip=tip, spar=(xs, ys, zs), kink=kink)

    # natural joint? needs a clear turn at the same place on both sides
    kL, kR = piv['L']['kink'], piv['R']['kink']
    natural = (min(kL['turn_deg'], kR['turn_deg']) > 15 and abs(kL['break_absx'] - kR['break_absx']) < 0.2)
    log(f'natural elbow joint on the spar: {natural} (turns {kL["turn_deg"]:.1f}/{kR["turn_deg"]:.1f} deg, '
        f'breaks at |x| {kL["break_absx"]:.2f}/{kR["break_absx"]:.2f}) -> '
        + ('use the kink' if natural else f'no clear joint, use {ELBOW_FRAC:.0%} rule'))
    for side in ('L', 'R'):
        d = piv[side]; xs, ys, zs = d['spar']; sg = d['x_sign']
        x_s = d['x_root']
        x_e = 0.5 * (kL['break_absx'] + kR['break_absx']) if natural else x_s + ELBOW_FRAC * (abs(d['tip'][0]) - x_s)
        m = np.abs(xs - x_e) <= 0.5
        y_e = np.polyval(np.polyfit(xs[m], ys[m], 1), x_e); z_e = np.polyval(np.polyfit(xs[m], zs[m], 1), x_e)
        d['elbow'] = np.round([sg * x_e, y_e, z_e], 4)
        d['x_elbow'] = float(round(x_e, 4))
        log(f'[{side}] elbow on the leading spar at |x| {x_e:.3f} ({ELBOW_FRAC:.0%} of {x_s:.2f}->{abs(d["tip"][0]):.2f}) -> pivot {d["elbow"].tolist()}')

    # ---- wing assembly: sheets + islands mounted outboard of the shoulder line at shoulder height
    log('islands reaching past the shoulder blend start (one side shown, mirrored the same):')
    for side, (bs, be) in (('L', (1, 2)), ('R', (3, 4))):
        d = piv[side]; sg = d['x_sign']; x_s = d['x_root']
        near = sheet & (sg * P[:, 0] > 0) & (ax < 2.5)
        y_lo = P[near, 1].min() - 0.3
        mounted = []
        for i in np.unique(isl[(sg * P[:, 0] > 0) & (ax > x_s - SH_BLEND / 2)]):
            if i in sheet_isl:
                continue
            m = isl == i
            # starts outboard of the blend start and reaches past the blend end, at shoulder height:
            # left on the body it would be cut through by the lifting sheets, so it rides the wing root
            ok = ((np.sign(i_sx[i]) == sg) and i_min[i] >= x_s - SH_BLEND / 2 and i_max[i] >= x_s + SH_BLEND / 2
                  and i_ymin[i] >= y_lo)
            if side == 'R':
                log(f'   isl {i:6d} {tex[slot[m][0]]:9s} n {m.sum():6d} |x| {i_min[i]:.3f}..{i_max[i]:.3f} '
                    f'ymin {i_ymin[i]:.3f} -> {"WING (shoulder-mounted)" if ok else "body"}')
            if ok:
                mounted.append(i)
        log(f'  [{side}] shoulder-mounted islands: {len(mounted)} ({int(np.isin(isl, mounted).sum())} verts)')
        mounted_all += mounted
        wing |= np.isin(isl, mounted)
        on = sg * P[:, 0] > 0
        x_e = d['x_elbow']
        sh_w = ((x_e - EL_BLEND / 2) - (x_s - SH_BLEND / 2)) if SH_WIDE else SH_BLEND
        sw = np.clip((ax - (x_s - SH_BLEND / 2)) / sh_w, 0, 1) * (wing & on)
        ew = np.clip((ax - (x_e - EL_BLEND / 2)) / EL_BLEND, 0, 1)
        W5[on, bs] = (sw * (1 - ew))[on]
        W5[on, be] = (sw * ew)[on]
    W5[:, 0] = 1 - W5[:, 1:].sum(1)
    assert np.all(W5 >= -1e-12) and np.allclose(W5.sum(1), 1)

    # ---- pack to 4 influences (sorted by weight), float32 summing to 1
    order = np.argsort(-W5, axis=1, kind='stable')[:, :4]
    bw = np.take_along_axis(W5, order, 1)
    bi = order.astype(np.uint16)
    bi[bw <= 0] = 0; bw[bw <= 0] = 0
    nz = (W5 > 0).sum(1)
    assert nz.max() <= 4
    bw32 = bw.astype(np.float32)
    bw32[:, 0] = (np.float32(1) - bw32[:, 1:].sum(1, dtype=np.float32)).astype(np.float32)
    if ELBOW_Y is not None:   # 12-11 decision before T127b: elbow pivots at the blade mid-thickness, y 2.25 (was a hand edit after this tool)
        for sd in ('L', 'R'):
            piv[sd]['elbow'] = np.array([float(piv[sd]['elbow'][0]), ELBOW_Y, float(piv[sd]['elbow'][2])])
        log(f'elbow pivots set to y {ELBOW_Y} (--elbow-y)')
    binds = [root_bind] + [np.array(T(-np.array(piv[sd][j])), np.float32)
                           for sd, j in (('L', 'shoulder'), ('L', 'elbow'), ('R', 'shoulder'), ('R', 'elbow'))]

    # ---- body check and counts
    body_wingw = (~wing) & (W5[:, 0] < 1)
    assert not body_wingw.any(), 'body vertex took wing weight'
    dom = np.argmax(W5, 1)
    dom_counts = {BONES[b]: int((dom == b).sum()) for b in range(5)}
    any_counts = {BONES[b]: int((W5[:, b] > 0).sum()) for b in range(5)}
    log('dominant-bone vertex counts:', dom_counts)
    log('vertices with any weight   :', any_counts, '| max influences per vertex', int(nz.max()))
    per_slot = {tex[k]: int(((slot == k) & (W5[:, 0] < 1)).sum()) for k in range(len(tex)) if ((slot == k) & (W5[:, 0] < 1)).any()}
    log('vertices with wing weight per sub-mesh:', per_slot)

    # ---- write + read back
    mkskin_io.write(outs['skin'], BONES, binds, V['p'], V['n'], V['uv'], bi, bw32, s['idx'], s['slots'])
    r = mkskin_io.read(outs['skin'])
    rv = r['verts']
    chk = dict(
        names=r['names'] == BONES,
        vertex_count=len(rv) == nv,
        index_buffer_identical=bool(np.array_equal(r['idx'], s['idx'])),
        slots_identical=[tuple(x) for x in r['slots']] == [tuple(x) for x in s['slots']],
        pos_nrm_uv_identical=bool(np.array_equal(rv['p'], V['p']) and np.array_equal(rv['n'], V['n']) and np.array_equal(rv['uv'], V['uv'])),
        root_bind_unchanged=bool(np.array_equal(np.asarray(r['binds'][0], np.float32), root_bind)),
        new_binds_ok=bool(all(np.allclose(r['binds'][b], binds[b]) for b in range(5))),
        bone_index_lt_5=bool(rv['bi'].max() < 5),
        weights_in_0_1=bool(rv['bw'].min() >= 0 and rv['bw'].max() <= 1),
        weight_sum_max_err=float(np.abs(rv['bw'].astype(np.float64).sum(1) - 1).max()),
        file_bytes=os.path.getsize(outs['skin']),
    )
    W5r = np.zeros((nv, 5)); np.add.at(W5r, (np.repeat(np.arange(nv), 4), rv['bi'].astype(np.int64).ravel()), rv['bw'].astype(np.float64).ravel())
    chk['weights_match_intended'] = float(np.abs(W5r - W5).max())
    chk['dominant_from_file'] = {BONES[b]: int((np.argmax(W5r, 1) == b).sum()) for b in range(5)}
    log('READ-BACK:', json.dumps(chk))
    assert all(v for k, v in chk.items() if isinstance(v, bool)) and chk['weight_sum_max_err'] < 1e-6

    # ---- JSON
    span = float(P[sheet, 0].max() - P[sheet, 0].min())
    J = {
        'L': {'shoulder': piv['L']['shoulder'].tolist(), 'elbow': piv['L']['elbow'].tolist()},
        'R': {'shoulder': piv['R']['shoulder'].tolist(), 'elbow': piv['R']['elbow'].tolist()},
        'forward_axis': [0, 0, fwd],
        'up_axis': [0, 1, 0],
        'wingspan_m': round(span, 3),
        'mesh_space': 'same as the mkskin',
        'L_is': '+x' if sL > 0 else '-x',
        'bone_order': BONES,
        'binds': 'new bones = inverse(T(pivot)), identity rotation; at rest each bone must sit at T(pivot) in mesh space',
        'flap': 'rotate about forward_axis through each pivot; +angle about +z (standard rotation, x toward y; same as Unity '
                'Quaternion.AngleAxis) lifts the +x wing, -angle lifts the -x wing. Sim: elbow world = shoulder rotation, then '
                'elbow rotation (host chain is shoulder > arm > elbow)',
        'blend_m': {'shoulder': SH_BLEND, 'elbow': EL_BLEND, 'profile': 'linear in |x|, centred on |x| of the pivot'},
        'shoulder_line_abs_x': {sd: piv[sd]['x_root'] for sd in ('L', 'R')},
        'elbow_line_abs_x': {sd: piv[sd]['x_elbow'] for sd in ('L', 'R')},
        'spar_tip': {sd: np.round(piv[sd]['tip'], 4).tolist() for sd in ('L', 'R')},
        'evidence': {
            'L_side': f"host bind rest x: root_JNT {ev['rest']['root_JNT'][0]}, pilot_L_shoulder_JNT {ev['rest']['pilot_L_shoulder_JNT'][0]}, "
                      f"pilot_R_shoulder_JNT {ev['rest']['pilot_R_shoulder_JNT'][0]} ({ev['how']})",
            'forward': f'head sub-mesh mean z {zh:.2f} vs tail {zt:.2f}',
            'shoulder': 'slice histogram: median local thickness at shoulder height drops below 0.15 m here and stays thin',
            'elbow': 'no natural joint on the leading spar; 45% of shoulder->spar tip' if not natural else 'natural kink on the leading spar',
        },
    }
    with open(outs['json'], 'x', encoding='utf-8') as fh:
        json.dump(J, fh, indent=2)
    log('JSON:', json.dumps({k: J[k] for k in ('L', 'R', 'forward_axis', 'wingspan_m', 'L_is')}))

    # ---- images
    f14, f18 = font(14), font(18)
    smp = Sampler(tri, k=8)
    sv = smp.vert_of_sample()
    rgb_dom = COL[dom][sv]
    bone_lab = ['root_JNT (body)', 'L shoulder', 'L elbow', 'R shoulder', 'R elbow']
    pts, nrm = smp.points(P)

    def legend(dr, x, y, counts=True, box=0):
        if box:
            dr.rectangle([x - 8, y - 8, x + 285, y + box], fill=(18, 18, 18), outline=(70, 70, 70))
        for b in range(5):
            dr.rectangle([x, y + b * 20, x + 14, y + b * 20 + 14], fill=tuple(int(c) for c in COL[b]))
            txt = bone_lab[b] + (f'  ({dom_counts[BONES[b]]} verts)' if counts else '')
            dr.text((x + 20, y + b * 20 - 1), txt, fill=(230, 230, 230), font=f14)

    # top view + weight profile strip
    vt = View('top', (-8.6, 0, -4.9), (8.6, 0, 9.9), 70, fwd)
    img, _ = vt.render(pts, nrm, rgb_dom)
    im = Image.fromarray(img); dr = ImageDraw.Draw(im); vt.grid(dr, f14)
    for sd in ('L', 'R'):
        d = piv[sd]; sg = d['x_sign']
        for xc, wdt, c in ((d['x_root'], SH_BLEND, (255, 255, 255)), (d['x_elbow'], EL_BLEND, (255, 255, 255))):
            dr.line([(vt.xpix(sg * xc), 0), (vt.xpix(sg * xc), vt.H)], fill=c)
            for e in (-wdt / 2, wdt / 2):
                dashed_vline(dr, vt.xpix(sg * (xc + e)), vt.H, (170, 170, 170))
        mark(dr, vt, d['shoulder'], f'{sd} shoulder', f14); mark(dr, vt, d['elbow'], f'{sd} elbow', f14)
    dr.text((10, vt.H - 26), f'TOP (x-z), seen from above, forward up, +x right  |  L = {J["L_is"]} (image left)', fill=(255, 255, 255), font=f18)
    legend(dr, vt.W - 290, 40, box=150)
    dr.text((vt.W - 290, 150), 'solid line = hinge line, dashed = blend edges', fill=(200, 200, 200), font=f14)
    dr.text((vt.W - 290, 168), 'body pieces stay root_JNT 1.0', fill=(200, 200, 200), font=f14)
    Hs = 200
    strip = Image.new('RGB', (vt.W, Hs), (18, 18, 18)); ds = ImageDraw.Draw(strip)
    xs_px = np.arange(vt.W); xw = vt.lo[0] + (xs_px + 0.5) / vt.ppm
    prof = np.zeros((vt.W, 5)); prof[:, 0] = 1
    for sd, (bs, be) in (('L', (1, 2)), ('R', (3, 4))):
        d = piv[sd]; on = d['x_sign'] * xw > 0; a = np.abs(xw)
        sw = np.clip((a - (d['x_root'] - SH_BLEND / 2)) / SH_BLEND, 0, 1) * on
        ew = np.clip((a - (d['x_elbow'] - EL_BLEND / 2)) / EL_BLEND, 0, 1)
        prof[:, bs] += sw * (1 - ew); prof[:, be] += sw * ew; prof[:, 0] -= sw
    y0, y1 = 24, Hs - 30
    ds.line([(0, y1), (vt.W, y1)], fill=(90, 90, 90)); ds.line([(0, y0), (vt.W, y0)], fill=(60, 60, 60))
    for b in range(5):
        yy = y1 - prof[:, b] * (y1 - y0)
        ds.line(list(zip(xs_px.tolist(), yy.tolist())), fill=tuple(int(c) for c in COL[b]), width=3)
    ds.text((6, 2), 'weight vs x for wing pieces (1.0 at top line, 0 at bottom). Body pieces are root_JNT 1.0 at any x.', fill=(220, 220, 220), font=f14)
    ds.text((6, Hs - 24), 'x axis aligned with the top view above', fill=(160, 160, 160), font=f14)
    full = Image.new('RGB', (vt.W, vt.H + Hs), (18, 18, 18)); full.paste(im, (0, 0)); full.paste(strip, (0, vt.H))
    full.save(outs['top'])

    # front view
    vf = View('front', (-8.6, -0.6, 0), (8.6, 3.8, 0), 90, fwd)
    img, _ = vf.render(pts, nrm, rgb_dom)
    im = Image.fromarray(img); dr = ImageDraw.Draw(im); vf.grid(dr, f14)
    for sd in ('L', 'R'):
        d = piv[sd]; sg = d['x_sign']
        for xc, wdt in ((d['x_root'], SH_BLEND), (d['x_elbow'], EL_BLEND)):
            dr.line([(vf.xpix(sg * xc), 0), (vf.xpix(sg * xc), vf.H)], fill=(255, 255, 255))
            for e in (-wdt / 2, wdt / 2):
                dashed_vline(dr, vf.xpix(sg * (xc + e)), vf.H, (170, 170, 170))
        mark(dr, vf, d['shoulder'], f'{sd} shoulder', f14); mark(dr, vf, d['elbow'], f'{sd} elbow', f14)
        lx = vf.xpix(sg * 7.6)
        dr.text((lx - 40, 30), f'{sd} wing ({"+x" if sg > 0 else "-x"})', fill=(255, 255, 255), font=f18)
    hdr = Image.new('RGB', (vf.W, 140), (18, 18, 18)); dh = ImageDraw.Draw(hdr)
    dh.text((10, 8), 'FRONT (x-y): camera ahead of the head looking back, so +x (R) is on the image LEFT', fill=(255, 255, 255), font=f18)
    legend(dh, 10, 34)
    dh.text((330, 40), 'solid line = hinge line, dashed = blend edges; pivots circled', fill=(200, 200, 200), font=f14)
    full = Image.new('RGB', (vf.W, vf.H + 140), (18, 18, 18)); full.paste(hdr, (0, 0)); full.paste(im, (0, 140))
    full.save(outs['front'])

    # flap simulation (linear blend skinning)
    poses = [('rest', 0.0, 0.0), (f'UP  shoulders +{SIM_SH:.0f}, elbows +{SIM_EL:.0f} more', SIM_SH, SIM_EL),
             (f'DOWN  shoulders -{SIM_SH:.0f}, elbows -{SIM_EL:.0f} more', -SIM_SH, -SIM_EL)]
    posed, stats = [], []
    body = W5[:, 0] == 1
    tri_w = tri[np.any(W5[tri, 0] < 1, axis=1)]
    def elen(X, t):
        return np.linalg.norm(X[t[:, [1, 2, 0]]] - X[t], axis=2)
    L0 = elen(P, tri_w); okL = L0 > 1e-6
    for name, a_s, a_e in poses:
        mats = skin_mats(piv, fwd, a_s, a_e)
        X = lbs(P, W5, mats)
        # coincident (welded) corners must stay together: change of their offset vs rest
        st = dict(pose=name, body_max_move=float(np.abs(X[body] - P[body]).max()),
                  coincident_split=float(np.linalg.norm((X - X[first][wid]) - (P - P[first][wid]), axis=1).max()))
        ratio = elen(X, tri_w)[okL] / L0[okL]
        st['edge_stretch_max'] = float(ratio.max()); st['edge_stretch_min'] = float(ratio.min())
        st['edge_stretch_p999'] = float(np.percentile(ratio, 99.9)); st['edge_stretch_p001'] = float(np.percentile(ratio, 0.1))
        tips = {}
        for sd in ('L', 'R'):
            sg = piv[sd]['x_sign']; m = sheet & (sg * P[:, 0] > 0)
            j = np.flatnonzero(m)[np.argmax(ax[m])]
            tips[sd] = [round(float(c), 3) for c in X[j]]
        st['span_tip'] = tips
        el = {}
        for sd in ('L', 'R'):
            ps = np.array(piv[sd]['shoulder']); Ms = T(ps) @ R_axis((0, 0, fwd), piv[sd]['x_sign'] * fwd * a_s) @ T(-ps)
            el[sd] = (Ms @ np.r_[piv[sd]['elbow'], 1])[:3]
        posed.append((name, X, el)); stats.append(st)
        log('SIM', json.dumps(st))
    for st in stats[1:]:
        assert st['body_max_move'] == 0.0 and st['coincident_split'] < 1e-5
    up, dn = stats[1]['span_tip'], stats[2]['span_tip']
    assert up['L'][1] > stats[0]['span_tip']['L'][1] and up['R'][1] > stats[0]['span_tip']['R'][1], 'UP pose did not lift both wings'
    assert dn['L'][1] < stats[0]['span_tip']['L'][1] and dn['R'][1] < stats[0]['span_tip']['R'][1], 'DOWN pose did not lower both wings'

    allX = np.concatenate([X for _, X, _ in posed])
    lo = np.floor(allX.min(0) * 2) / 2 - 0.5; hi = np.ceil(allX.max(0) * 2) / 2 + 0.5
    panels = []
    rest_cov = None
    for (name, X, el), st in zip(posed, stats):
        vs = View('front', (lo[0], lo[1], 0), (hi[0], hi[1], 0), 44, fwd)
        p2, n2 = smp.points(X)
        img, cov = vs.render(p2, n2, rgb_dom)
        if rest_cov is None:
            rest_cov = cov
        else:
            ghost = rest_cov & ~cov
            img[ghost] = (70, 70, 70)
        im = Image.fromarray(img); dr = ImageDraw.Draw(im); vs.grid(dr, f14)
        for sd in ('L', 'R'):
            mark(dr, vs, piv[sd]['shoulder'], f'{sd} sh', f14)
            mark(dr, vs, el[sd], f'{sd} el', f14)
            dr.text((vs.xpix(piv[sd]['x_sign'] * 7.0) - 20, vs.H - 30), f'{sd} wing', fill=(255, 255, 255), font=f18)
        cap = Image.new('RGB', (vs.W, 84), (24, 24, 24)); dc = ImageDraw.Draw(cap)
        dc.text((10, 4), name, fill=(255, 255, 255), font=f18)
        if st['pose'] != 'rest':
            dc.text((10, 28), f"body max move {st['body_max_move']:.4f} m | coincident-vertex split {st['coincident_split']:.6f} m",
                    fill=(200, 255, 200), font=f14)
            dc.text((10, 46), f"wing edge length ratio {st['edge_stretch_p001']:.2f}..{st['edge_stretch_p999']:.2f} (0.1-99.9 %), "
                              f"extremes {st['edge_stretch_min']:.2f}..{st['edge_stretch_max']:.2f}", fill=(200, 255, 200), font=f14)
            dc.text((10, 64), 'grey = rest pose behind', fill=(160, 160, 160), font=f14)
        pan = Image.new('RGB', (vs.W, vs.H + 84), (18, 18, 18)); pan.paste(cap, (0, 0)); pan.paste(im, (0, 84))
        panels.append(pan)
    Wt = sum(p.width for p in panels) + 10 * (len(panels) - 1)
    hdr = Image.new('RGB', (Wt, 140), (18, 18, 18)); dh = ImageDraw.Draw(hdr)
    dh.text((10, 8), 'FLAP SIM (linear blend skinning in Python), FRONT view: camera ahead of the head, +x (R) on the image LEFT. '
                     'Rotation about the forward axis, mirrored per side so both wings lift / drop together.', fill=(255, 255, 255), font=f18)
    legend(dh, 10, 34, counts=False)
    sim = Image.new('RGB', (Wt, panels[0].height + 140), (18, 18, 18)); sim.paste(hdr, (0, 0))
    x = 0
    for p in panels:
        sim.paste(p, (x, 140)); x += p.width + 10
    sim.save(outs['sim'])
    for k in ('top', 'front', 'sim'):
        log('wrote', outs[k], Image.open(outs[k]).size)
    log('wrote', outs['skin'], '|', outs['json'])
    log(f'done in {time.time() - t0:.1f} s')


if __name__ == '__main__':
    main()
