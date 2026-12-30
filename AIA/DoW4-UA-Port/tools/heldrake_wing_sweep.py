"""Heldrake wing SWEEP study (offline, 12-11).

The SM2 rest pose has the wing blades reaching forward (tips z 9-10, ahead of the head tip), so the flapping
unit reads as flying tail-first.  This simulates WingFlap (Plugin.cs 0.8.36) with an added constant sweep about
the body's up axis through each shoulder pivot, composed as  Q1 = qFlap * qSweep  (the elbow follows the chain),
on the real skin (linear blend skinning), and measures:
  (a) blade-tip z against the head tip z and the shoulder z
  (b) wing-root clipping: how deep wing-weighted vertices go inside the body (voxel solid of the body pieces,
      flood-filled from outside) + the simple |x| test, and the shoulder blend-zone distortion (edge stretch, folds)
  (c) wing-tail clearance and left-wing / right-wing overlap
and renders top / side / root close-up views.

Run:  python -I tools\\heldrake_wing_sweep.py                    grid + step-4 variants + beat worst
      python -I tools\\heldrake_wing_sweep.py --extra            finer angles + wider-ramp test (in memory)
      python -I tools\\heldrake_wing_sweep.py --chosen 60 -1.0   renders + numbers for a picked sweep / pivot z
Reads only : staging\\sm2_bind\\cha_heldrake\\infantry\\cha_heldrake\\cha_heldrake_wings.mkskin + heldrake_wing_pivots.json,
             the chaos pack json (slot -> texture names).
Writes only: staging\\heldrake_wings_work\\sweep\\*.png, sweep_results.json, sweep_results_extra.json, sweep_results_pick.json
             (this study's own folder; never a skin file).
"""
import argparse, json, math, os, sys, time

TOOLS = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, TOOLS)
import numpy as np
from PIL import Image, ImageDraw
import mkskin_io
import heldrake_wing_split as hws

PORT = os.path.dirname(TOOLS)
BIND = os.path.join(PORT, 'staging', 'sm2_bind', 'cha_heldrake', 'infantry', 'cha_heldrake')
SKIN = os.path.join(BIND, 'cha_heldrake_wings.mkskin')
PIVJ = os.path.join(BIND, 'heldrake_wing_pivots.json')
OUT = os.path.join(PORT, 'staging', 'heldrake_wings_work', 'sweep')

# WingFlap numbers as read in Plugin.cs 0.8.36 on 12-11:
#   q1 = AngleAxis(side*(5 + a1*sin(ph)), forward); q2 = AngleAxis(side*a2*sin(ph-0.9), forward)
#   flying a1 32 / a2 22, hovering a1 16 / a2 10
DIH0, LAG = 5.0, 0.9
AMP = {'fly': (32.0, 22.0), 'hover': (16.0, 10.0)}
PHASES = [('up', math.pi / 2), ('mid', 0.0), ('down', 3 * math.pi / 2)]
SWEEPS = [0, 30, 45, 60, 75]
H = 0.03       # m, voxel size of the body solid
CLIP = 0.06    # m, a wing vertex is "inside the body" when at least this deep (2 voxels)
SECTORS = (('front', 20, 45), ('middle', 45, 75), ('rear', 75, 100))  # blade sectors, deg from forward toward outboard

COL = hws.COL
MAG = np.array([255, 0, 255], float)


def log(*a):
    print(*a, flush=True)


# ----------------------------------------------------------------------------------------- inputs
def slot_textures(nslots):
    try:
        pack = json.load(open(hws.PACK, encoding='utf-8'))
        keys = (hws.SKIN_KEY, 'infantry/cha_heldrake/cha_heldrake_wings.mkskin')
        found = []
        def walk(o):
            if isinstance(o, dict):
                if o.get('skin') in keys and 'materials' in o:
                    found.append(o)
                for v in o.values():
                    walk(v)
            elif isinstance(o, list):
                for v in o:
                    walk(v)
        walk(pack)
        tex = [os.path.splitext(os.path.basename(m['albedo']))[0].replace('ch_heldrake_', '') for m in found[0]['materials']]
        assert len(tex) == nslots
        return tex
    except Exception as e:
        log('  WARNING: pack json not usable (%s); using the 12-11 slot list' % e)
        return hws.FALLBACK_TEX[:nslots]


def load():
    s = mkskin_io.read(SKIN)
    V = s['verts']; P = V['p'].astype(np.float64); nv = len(P)
    idx = np.array(s['idx']); tri = idx.reshape(-1, 3).astype(np.int64)
    W5 = np.zeros((nv, 5))
    np.add.at(W5, (np.repeat(np.arange(nv), 4), V['bi'].astype(np.int64).ravel()), V['bw'].astype(np.float64).ravel())
    slot = np.full(nv, -1)
    for k, (st, c) in enumerate(s['slots']):
        slot[idx[st:st + c]] = k
    tex = slot_textures(len(s['slots']))
    pv = json.load(open(PIVJ, encoding='utf-8'))
    assert s['names'] == hws.BONES, s['names']
    off = np.array(s['binds'][0], float)[:3, 3]
    q = np.round(P / hws.WELD).astype(np.int64)
    _, first, wid = np.unique(q, axis=0, return_index=True, return_inverse=True)
    wid = wid.ravel()
    isl = hws.islands(wid[tri], len(first))[wid]
    wingw = W5[:, 0] < 1
    wingI = np.isin(isl, np.unique(isl[wingw]))     # islands that carry any wing weight (incl. their static inboard part)
    sides = {}
    for key, (bs, be) in (('L', (1, 2)), ('R', (3, 4))):
        S = np.array(pv[key]['shoulder'], float); E = np.array(pv[key]['elbow'], float)
        sides[key] = dict(S=S, E=E, side=1.0 if S[0] > 0 else -1.0, bs=bs, be=be)
    return dict(P=P, tri=tri, W5=W5, slot=slot, tex=tex, pv=pv, off=off, isl=isl, wingw=wingw, wingI=wingI,
                sides=sides, binds=[np.array(b, float) for b in s['binds']])


# ----------------------------------------------------------------------------------------- posing
def skin_mats(D, sweep, dih, a1s, a2s, piv_off=(0.0, 0.0, 0.0)):
    """mesh-space skinning matrices.  Per wing (side = +1 for +x, -1 for -x, as chaos_pack.py writes it):
       qSweep = R(up, side*sweep) about P (= shoulder pivot + offset, x offset mirrored: + = outboard)
       qFlap  = R(fwd, side*(dih + a1s)) about S;  Q1 = qFlap * qSweep;  elbow = Q1-carried, then R(fwd, side*a2s) about E"""
    M = [np.eye(4)] * 5
    for key, w in D['sides'].items():
        S, E, sd = w['S'], w['E'], w['side']
        Pp = S + np.array([sd * piv_off[0], piv_off[1], piv_off[2]])
        qS = hws.R_axis((0, 1, 0), sd * sweep)
        qF = hws.R_axis((0, 0, 1), sd * (dih + a1s))
        q2 = hws.R_axis((0, 0, 1), sd * a2s)
        Ms = hws.T(S) @ qF @ hws.T(-S) @ hws.T(Pp) @ qS @ hws.T(-Pp)
        Me = Ms @ hws.T(E) @ q2 @ hws.T(-E)
        M[w['bs']], M[w['be']] = Ms, Me
    return np.array(M)


def flap_angles(amp, ph):
    a1, a2 = AMP[amp]
    return a1 * math.sin(ph), a2 * math.sin(ph - LAG)


# Unity maths, written from UnityCsReference (Quaternion.cs) to check the C# change independently of R_axis
def u_angleaxis(deg, axis):
    a = math.radians(deg) * 0.5; k = np.asarray(axis, float); k = k / np.linalg.norm(k)
    return np.array([k[0] * math.sin(a), k[1] * math.sin(a), k[2] * math.sin(a), math.cos(a)])


def u_mul(l, r):
    return np.array([l[3] * r[0] + l[0] * r[3] + l[1] * r[2] - l[2] * r[1],
                     l[3] * r[1] + l[1] * r[3] + l[2] * r[0] - l[0] * r[2],
                     l[3] * r[2] + l[2] * r[3] + l[0] * r[1] - l[1] * r[0],
                     l[3] * r[3] - l[0] * r[0] - l[1] * r[1] - l[2] * r[2]])


def u_rot(q, p):
    x, y, z = q[0] * 2, q[1] * 2, q[2] * 2
    xx, yy, zz, xy, xz, yz = q[0] * x, q[1] * y, q[2] * z, q[0] * y, q[0] * z, q[1] * z
    wx, wy, wz = q[3] * x, q[3] * y, q[3] * z
    p = np.atleast_2d(p)
    return np.stack([(1 - (yy + zz)) * p[:, 0] + (xy - wz) * p[:, 1] + (xz + wy) * p[:, 2],
                     (xy + wz) * p[:, 0] + (1 - (xx + zz)) * p[:, 1] + (yz - wx) * p[:, 2],
                     (xz - wy) * p[:, 0] + (yz + wx) * p[:, 1] + (1 - (xx + yy)) * p[:, 2]], 1)


def unity_pose(D, sweep, dih, a1s, a2s, piv_off=(0.0, 0.0, 0.0)):
    """the proposed C# Late() body (root at the origin, identity rotation, scale 1), then the GPU skinning sum.
       Returns mesh-space positions (world - root_offset) for every vertex."""
    off, P, W5 = D['off'], D['P'], D['W5']
    bones = {}
    for key, w in D['sides'].items():
        sd = w['side']
        qS = u_angleaxis(sd * sweep, (0, 1, 0))
        qF = u_angleaxis(sd * (dih + a1s), (0, 0, 1))
        q1 = u_mul(qF, qS)
        q2 = u_angleaxis(sd * a2s, (0, 0, 1))
        s = w['S'] + off; e = w['E'] + off
        p = s + np.array([sd * piv_off[0], piv_off[1], piv_off[2]])
        sNow = s + u_rot(qF, (p - s) + u_rot(qS, s - p)[0])[0]
        eNow = s + u_rot(qF, (p - s) + u_rot(qS, e - p)[0])[0]
        bones[w['bs']] = (sNow, q1, w['S'])
        bones[w['be']] = (eNow, u_mul(q1, q2), w['E'])
    X = W5[:, [0]] * (P + off)
    for b, (pos, rot, piv) in bones.items():
        m = W5[:, b] > 0
        X[m] += W5[m, b, None] * (pos + u_rot(rot, P[m] - piv))
    return X - off


# ----------------------------------------------------------------------------------------- voxels
class Grid:
    def __init__(self, lo, hi, h):
        self.lo = np.asarray(lo, float); self.h = h
        self.shape = tuple(int(math.ceil((hi[i] - lo[i]) / h)) for i in range(3))

    def index(self, X):
        ij = np.floor((X - self.lo) / self.h).astype(np.int64)
        ok = np.all((ij >= 0) & (ij < np.array(self.shape)), axis=1)
        return ij, ok

    def sample(self, F, X, outside=0.0):
        ij, ok = self.index(X)
        out = np.full(len(X), outside, F.dtype)
        out[ok] = F[ij[ok, 0], ij[ok, 1], ij[ok, 2]]
        return out

    def rasterize(self, Pv, tri):
        occ = np.zeros(self.shape, bool)
        V = Pv[tri]
        e = np.max(np.linalg.norm(V[:, [1, 2, 0]] - V, axis=2), axis=1)
        nsub = np.maximum(1, np.ceil(e / (0.5 * self.h)).astype(np.int64))
        for n in np.unique(nsub):
            sel = V[nsub == n]
            i, j = np.meshgrid(np.arange(n + 1), np.arange(n + 1), indexing='ij'); m = (i + j) <= n
            a = i[m] / n; b = j[m] / n
            B = np.stack([1 - a - b, a, b], 1)
            for c0 in range(0, len(sel), 20000):
                pts = np.einsum('kc,tcd->tkd', B, sel[c0:c0 + 20000]).reshape(-1, 3)
                ij, ok = self.index(pts)
                occ[ij[ok, 0], ij[ok, 1], ij[ok, 2]] = True
        return occ


def dilate6(a):
    b = a.copy()
    b[1:] |= a[:-1]; b[:-1] |= a[1:]
    b[:, 1:] |= a[:, :-1]; b[:, :-1] |= a[:, 1:]
    b[:, :, 1:] |= a[:, :, :-1]; b[:, :, :-1] |= a[:, :, 1:]
    return b


def solid_from_surface(surf):
    """voxels not reachable from the grid boundary through free space (surface dilated by 1 voxel to close pinholes)"""
    free = ~dilate6(surf)
    out = np.zeros_like(free)
    out[0] |= free[0]; out[-1] |= free[-1]; out[:, 0] |= free[:, 0]; out[:, -1] |= free[:, -1]
    out[:, :, 0] |= free[:, :, 0]; out[:, :, -1] |= free[:, :, -1]
    n0, it = int(out.sum()), 0
    while True:
        out = dilate6(out) & free
        n1 = int(out.sum()); it += 1
        if n1 == n0:
            break
        n0 = n1
    return ~out, it


def edt(mask_zero, R):
    """Euclidean distance (voxels) from every voxel to the nearest voxel where mask_zero is True, exact up to R
       (separable brute-force lower envelope, each pass windowed to +-R)"""
    big = np.float32(3 * R * R + 1)
    D = np.where(mask_zero, np.float32(0), big).astype(np.float32)
    for ax in range(3):
        out = D.copy()
        n = D.shape[ax]
        for k in range(1, min(R, n - 1) + 1):
            a = [slice(None)] * 3; b = [slice(None)] * 3
            a[ax] = slice(k, None); b[ax] = slice(None, -k)
            a, b = tuple(a), tuple(b)
            np.minimum(out[a], D[b] + np.float32(k * k), out=out[a])
            np.minimum(out[b], D[a] + np.float32(k * k), out=out[b])
        D = out
    return np.sqrt(np.minimum(D, big))


def build_fields(D):
    P, tri = D['P'], D['tri']
    body = ~D['wingI']
    tex = D['tex']
    body_tri = tri[np.all(body[tri], axis=1)]
    tail_slots = [k for k, t in enumerate(tex) if t.startswith('tail')]
    tail_tri = tri[np.all(np.isin(D['slot'][tri], tail_slots), axis=1)]
    lo = P[body].min(0) - 0.15; hi = P[body].max(0) + 0.15
    G = Grid(lo, hi, H)
    t0 = time.time()
    surf = G.rasterize(P, body_tri)
    solid, it = solid_from_surface(surf)
    # depth below the solid's skin; the skin sits ~1 voxel outside the true surface (pinhole dilation)
    dep = np.maximum(edt(~solid, 60) - 1.0, 0.0) * H
    dep[~solid] = 0
    tsurf = G.rasterize(P, tail_tri)
    tsolid, it2 = solid_from_surface(tsurf)
    tclear = np.maximum(edt(tsolid, 60) - 1.0, 0.0) * H      # distance outside the tail solid (0 inside)
    log(f'body solid: grid {G.shape} h {H} m, surface voxels {int(surf.sum())}, solid {int(solid.sum())} '
        f'({it} flood steps), max depth {dep.max():.3f} m; tail solid {int(tsolid.sum())} ({it2} steps); {time.time() - t0:.1f} s')
    return dict(G=G, surf=surf, solid=solid, dep=dep, tsolid=tsolid, tclear=tclear)


# ----------------------------------------------------------------------------------------- measuring
def prep_measure(D):
    P, W5, tri = D['P'], D['W5'], D['tri']
    M = {}
    ax = np.abs(P[:, 0])
    tex = D['tex']
    head = np.isin(D['slot'], [k for k, t in enumerate(tex) if t.startswith('head')])
    M['head_tip_z'] = float(P[head, 2].max())
    torso_slots = [k for k, t in enumerate(tex) if t.startswith(('body', 'armor', 'arms'))]
    tor = np.isin(D['slot'], torso_slots) & ~D['wingI']
    M['torso_z'] = (float(P[tor, 2].min()), float(P[tor, 2].max()))
    M['shoulder_z'] = {k: float(w['S'][2]) for k, w in D['sides'].items()}
    # blade tips (rest): farthest horizontal reach from the shoulder pivot within each sector
    tips = {}
    for key, w in D['sides'].items():
        on = (w['side'] * P[:, 0] > 0) & D['wingw']
        d = P - w['S']
        az = np.degrees(np.arctan2(w['side'] * d[:, 0], d[:, 2]))
        r = np.hypot(d[:, 0], d[:, 2])
        for name, a0, a1 in SECTORS:
            m = on & (az >= a0) & (az < a1)
            j = np.flatnonzero(m)[np.argmax(r[m])]
            tips[(key, name)] = int(j)
    M['tips'] = tips
    # shoulder blend zone (root weight strictly between 0 and 1) and its triangles
    blend = (W5[:, 0] > 0) & (W5[:, 0] < 1)
    M['blend'] = blend
    M['blend_tri'] = tri[np.any(blend[tri], axis=1)]
    M['wing_tri'] = tri[np.any(W5[tri, 0] < 1, axis=1)]
    # the "root line": the first fully swinging vertices (shipped skin: rest |x| 1.85-1.95)
    full = D['wingw'] & (W5[:, 0] == 0)
    x0 = float(ax[full].min())
    M['rootline'] = full & (ax < x0 + 0.1)
    M['rootline_rest_absx'] = (x0, x0 + 0.1)
    M['near_root'] = D['wingw'] & (ax < 2.5)
    # wing surface samples (9 per wing triangle) for the contact-area measure; area per sample from the rest pose
    wt = M['wing_tri']
    M['wsmp'] = hws.Sampler(wt, k=6, seed=11)
    Vt = P[wt]
    area = 0.5 * np.linalg.norm(np.cross(Vt[:, 1] - Vt[:, 0], Vt[:, 2] - Vt[:, 0]), axis=1)
    M['wsmp_area'] = np.broadcast_to(area / M['wsmp'].bary.shape[0], (M['wsmp'].bary.shape[0], len(wt))).reshape(-1)
    M['body_idx'] = np.flatnonzero(~D['wingI'])
    return M


def hit_parts(D, M, Xq, nmax=300):
    """slot texture of the nearest body vertex for (up to nmax) query points -> {part: count}"""
    if len(Xq) == 0:
        return {}
    sel = Xq[np.linspace(0, len(Xq) - 1, min(nmax, len(Xq))).astype(int)]
    B = D['P'][M['body_idx']]
    out = {}
    for q in sel:
        j = M['body_idx'][np.argmin(np.einsum('ij,ij->i', B - q, B - q))]
        t = D['tex'][D['slot'][j]]
        out[t] = out.get(t, 0) + 1
    return dict(sorted(out.items(), key=lambda kv: -kv[1]))


def edge_ratio(X, P, t):
    e0 = np.linalg.norm(P[t[:, [1, 2, 0]]] - P[t], axis=2)
    e1 = np.linalg.norm(X[t[:, [1, 2, 0]]] - X[t], axis=2)
    ok = e0 > 1e-6
    return e1[ok] / e0[ok]


def tri_normals(X, t):
    n = np.cross(X[t[:, 1]] - X[t[:, 0]], X[t[:, 2]] - X[t[:, 0]])
    return n / (np.linalg.norm(n, axis=1, keepdims=True) + 1e-15)


def measure(D, F, M, X, mats, rest_dep, rest_touch=None, parts=False):
    P, W5 = D['P'], D['W5']
    wv = D['wingw']
    r = {}
    # (b) contact area: wing surface samples inside the body solid (its 1-voxel skin included, so thin plates count)
    ws, _ = M['wsmp'].points(X)
    touch = F['G'].sample(F['solid'], ws, outside=False)
    if rest_touch is not None:
        new = touch & ~rest_touch
        r['contact_area_new_m2'] = float(M['wsmp_area'][new].sum())
        r['contact_area_rest_m2'] = float(M['wsmp_area'][rest_touch].sum())
        if parts:
            r['contact_parts'] = hit_parts(D, M, ws[new])
    # (a) tips
    for (key, name), j in M['tips'].items():
        r[f'tip_{key}_{name}_z'] = float(X[j, 2])
        r[f'tip_{key}_{name}_xyz'] = [round(float(c), 3) for c in X[j]]
    r['wing_max_z'] = float(X[wv, 2].max())
    r['wing_min_z'] = float(X[wv, 2].min())
    r['wingspan'] = float(X[wv, 0].max() - X[wv, 0].min())
    # (b) clipping, simple test: wing-weighted vertices pulled inboard inside the torso z span
    z0, z1 = M['torso_z']
    inz = wv & (X[:, 2] >= z0) & (X[:, 2] <= z1)
    axp = np.abs(X[:, 0])
    r['simple_min_absx'] = float(axp[inz].min()) if inz.any() else None
    r['simple_n_absx_lt_1p5'] = int((inz & (axp < 1.5)).sum())
    r['simple_n_absx_lt_1p30'] = int((inz & (axp < 1.30)).sum())   # no wing-weighted vertex sits below |x| 1.357 at rest
    trav = np.abs(P[:, 0]) - axp
    r['simple_max_inboard_travel'] = float(trav[wv].max())
    # (b) clipping, voxel solid
    dep = F['G'].sample(F['dep'], X)
    new_in = wv & (dep >= CLIP) & (rest_dep < 0.03)
    deeper = wv & (dep - rest_dep >= CLIP)
    r['solid_n_new_inside'] = int(new_in.sum())
    r['solid_n_deeper'] = int(deeper.sum())
    r['solid_max_depth_new'] = float(dep[deeper].max()) if deeper.any() else 0.0
    r['solid_p95_depth_new'] = float(np.percentile(dep[deeper], 95)) if deeper.any() else 0.0
    r['solid_n_new_inside_outer'] = int((deeper & ~M['near_root']).sum())   # outer wing (rest |x| >= 2.5) hitting the body
    r['solid_n_exposed'] = int((wv & (rest_dep >= CLIP) & (dep < 0.03)).sum())  # root caps hidden at rest, now out
    r['clip_mask'] = deeper
    if parts:
        r['clip_parts'] = hit_parts(D, M, X[deeper])
        r['clip_parts_outer'] = hit_parts(D, M, X[deeper & ~M['near_root']])
    # (b) shoulder blend-zone distortion
    er = edge_ratio(X, P, M['blend_tri'])
    r['blend_edge_p1'], r['blend_edge_p99'] = float(np.percentile(er, 1)), float(np.percentile(er, 99))
    r['blend_edge_min'], r['blend_edge_max'] = float(er.min()), float(er.max())
    r['blend_frac_stretch_gt1p5'] = float((er > 1.5).mean())
    r['blend_frac_squash_lt0p67'] = float((er < 0.67).mean())
    t = M['blend_tri']
    n0 = tri_normals(P, t); n1 = tri_normals(X, t)
    # reference: the rest normal turned by the shoulder bone of the triangle's side
    sh = np.where(P[t[:, 0], 0] > 0, 3, 1)
    Rn = np.einsum('tij,tj->ti', mats[sh][:, :3, :3], n0)
    fold = (np.einsum('ti,ti->t', n1, n0) < 0) & (np.einsum('ti,ti->t', n1, Rn) < 0)
    r['blend_folds'] = int(fold.sum())
    rl = M['rootline']
    r['rootline_absx_min'], r['rootline_absx_max'] = float(axp[rl].min()), float(axp[rl].max())
    erw = edge_ratio(X, P, M['wing_tri'])
    r['wing_edge_p999'] = float(np.percentile(erw, 99.9))
    # (c) wing-tail clearance (0 = touching / inside)
    tc = F['G'].sample(F['tclear'], X[wv], outside=9.0)
    r['tail_clear_min'] = float(tc.min())
    r['tail_n_within_5cm'] = int((tc < 0.05).sum())
    # (c) left wing vs right wing: lower bound from |x|, exact-ish check near the midline
    L = wv & (P[:, 0] < 0); R = wv & (P[:, 0] > 0)
    r['LR_minabsx_sum'] = float(axp[L].min() + axp[R].min())
    r['LR_min_dist'] = lr_min_dist(X[L], X[R]) if r['LR_minabsx_sum'] < 0.5 else None
    return r


def lr_min_dist(A, B, cell=0.1):
    """min distance between two point sets restricted to the midline band (|x| < 1.2); hashing, exact within 1 cell"""
    A = A[np.abs(A[:, 0]) < 1.2]; B = B[np.abs(B[:, 0]) < 1.2]
    if len(A) == 0 or len(B) == 0:
        return None
    ka = np.floor(A / cell).astype(np.int64); kb = np.floor(B / cell).astype(np.int64)
    best = np.inf
    from collections import defaultdict
    buck = defaultdict(list)
    for i, k in enumerate(map(tuple, ka)):
        buck[k].append(i)
    keys = {k: np.array(v) for k, v in buck.items()}
    for i, k in enumerate(map(tuple, kb)):
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for dz in (-1, 0, 1):
                    v = keys.get((k[0] + dx, k[1] + dy, k[2] + dz))
                    if v is not None:
                        best = min(best, float(np.min(np.linalg.norm(A[v] - B[i], axis=1))))
    return best if np.isfinite(best) else None


# ----------------------------------------------------------------------------------------- rendering
class Ortho:
    """'top' : camera above looking down, +x right, forward (+z, head) up  -> creature's left on the image left
       'side': camera on the creature's right (+x) looking at it, head (+z) on the image RIGHT, up = +y"""
    def __init__(self, kind, lo, hi, ppm):
        self.kind, self.ppm = kind, ppm
        self.lo, self.hi = np.array(lo, float), np.array(hi, float)   # (u_lo, v_lo), (u_hi, v_hi) in metres
        self.W = int(round((self.hi[0] - self.lo[0]) * ppm)); self.H = int(round((self.hi[1] - self.lo[1]) * ppm))

    def uv(self, X):
        X = np.atleast_2d(X)
        if self.kind == 'top':
            return (X[:, 0] - self.lo[0]) * self.ppm, (self.hi[1] - X[:, 2]) * self.ppm
        return (X[:, 2] - self.lo[0]) * self.ppm, (self.hi[1] - X[:, 1]) * self.ppm

    def near(self, X, N):
        if self.kind == 'top':
            return X[:, 1], 0.35 + 0.65 * np.abs(N[:, 1])
        return X[:, 0], 0.35 + 0.65 * np.abs(N[:, 0])

    def render(self, X, N, rgb):
        u, v = self.uv(X); d, sh = self.near(X, N)
        return hws.zrender(u, v, d, rgb * sh[:, None], self.W, self.H)

    def grid(self, dr, f, step=1):
        for g in np.arange(math.ceil(self.lo[0]), math.floor(self.hi[0]) + 1, step):
            u = (g - self.lo[0]) * self.ppm
            dr.line([(u, 0), (u, self.H)], fill=(38, 38, 38)); dr.text((u + 2, 2), f'{g:g}', fill=(150, 150, 60), font=f)
        for g in np.arange(math.ceil(self.lo[1]), math.floor(self.hi[1]) + 1, step):
            v = (self.hi[1] - g) * self.ppm
            dr.line([(0, v), (self.W, v)], fill=(38, 38, 38)); dr.text((2, v - 14), f'{g:g}', fill=(150, 150, 60), font=f)

    def hline_world(self, dr, val, col, label, f, dash=8):
        v = (self.hi[1] - val) * self.ppm
        for x in range(0, self.W, dash * 2):
            dr.line([(x, v), (min(self.W, x + dash), v)], fill=col, width=2)
        dr.text((self.W - 8 - 7.5 * len(label), v - 18), label, fill=col, font=f)

    def vline_world(self, dr, val, col, label, f, dash=8):
        u = (val - self.lo[0]) * self.ppm
        for y in range(0, self.H, dash * 2):
            dr.line([(u, y), (u, min(self.H, y + dash))], fill=col, width=2)
        dr.text((u + 4, self.H - 20), label, fill=col, font=f)


def draw_case(D, M, smp, sv, rgb_dom, X, clip, kind, lo, hi, ppm, caption, path, rest_cov=None, tips=True, f14=None, f18=None):
    view = Ortho(kind, lo, hi, ppm)
    pts, nrm = smp.points(X)
    img, cov = view.render(pts, nrm, rgb_dom)
    if rest_cov is not None and rest_cov.shape == cov.shape:
        img[rest_cov & ~cov] = (62, 62, 62)
    im = Image.fromarray(img); dr = ImageDraw.Draw(im)
    view.grid(dr, f14)
    # X-ray overlay: wing vertices that went >= CLIP deeper into the body than at rest
    if clip is not None and clip.any():
        u, v = view.uv(X[clip])
        for uu, vv in zip(u[::1], v[::1]):
            dr.point((float(uu), float(vv)), fill=(255, 0, 255))
    if kind == 'top':
        view.hline_world(dr, M['head_tip_z'], (255, 255, 255), f'head tip z {M["head_tip_z"]:.2f}', f14)
        view.hline_world(dr, M['shoulder_z']['R'], (120, 220, 255), f'shoulder pivots z {M["shoulder_z"]["R"]:.2f}', f14)
    else:
        view.vline_world(dr, M['head_tip_z'], (255, 255, 255), f'head tip z {M["head_tip_z"]:.2f}', f14)
        view.vline_world(dr, M['shoulder_z']['R'], (120, 220, 255), 'shoulder z', f14)
    if tips:
        for (key, name), j in M['tips'].items():
            if kind == 'side' and key == 'L':
                continue
            u, v = view.uv(X[j]); u, v = float(u[0]), float(v[0])
            dr.ellipse([u - 7, v - 7, u + 7, v + 7], outline=(255, 255, 255), width=2)
            dr.text((u + 9, v - 8), f'{key} {name} z {X[j, 2]:.2f}', fill=(255, 255, 255), font=f14)
    cap = Image.new('RGB', (view.W, 26 + 20 * len(caption)), (24, 24, 24)); dc = ImageDraw.Draw(cap)
    for i, line in enumerate(caption):
        dc.text((10, 4 + 20 * i), line, fill=(255, 255, 255) if i == 0 else (200, 235, 200), font=f18 if i == 0 else f14)
    full = Image.new('RGB', (view.W, view.H + cap.height), (18, 18, 18)); full.paste(cap, (0, 0)); full.paste(im, (0, cap.height))
    full.save(path)
    return cov


def solid_slices(D, F, path, f14, f18):
    """diagnostic: the body solid cut at shoulder height (top) and across the shoulders (front), wing verts overlaid"""
    G, solid, surf = F['G'], F['solid'], F['surf']
    P, wv = D['P'], D['wingw']
    S = D['sides']['R']['S']
    ppm = int(round(1 / G.h)) * 3                   # 3 px per voxel
    panels = []
    for kind, val in (('y', S[1]), ('z', S[2])):
        if kind == 'y':
            j = int((val - G.lo[1]) / G.h); A = solid[:, j, :].T[::-1]; B = surf[:, j, :].T[::-1]   # rows z (top = +z), cols x
            near = wv & (np.abs(P[:, 1] - val) < G.h)
            uu, vv = (P[near, 0] - G.lo[0]) / G.h, (G.shape[2] - 1) - (P[near, 2] - G.lo[2]) / G.h
            title = f'body solid cut at y = {val:.2f} (shoulder height), seen from above, head up, +x right'
        else:
            j = int((val - G.lo[2]) / G.h); A = solid[:, :, j].T[::-1]; B = surf[:, :, j].T[::-1]   # rows y (top = +y), cols x
            near = wv & (np.abs(P[:, 2] - val) < G.h)
            uu, vv = (P[near, 0] - G.lo[0]) / G.h, (G.shape[1] - 1) - (P[near, 1] - G.lo[1]) / G.h
            title = f'body solid cut at z = {val:.2f} (shoulder pivots), seen from behind, +x right'
        img = np.full(A.shape + (3,), 18, np.uint8)
        img[A] = (90, 90, 90); img[B] = (200, 200, 200)
        im = Image.fromarray(img).resize((A.shape[1] * 3, A.shape[0] * 3), Image.NEAREST)
        dr = ImageDraw.Draw(im)
        for u, v in zip(uu, vv):
            dr.point((float(u * 3 + 1), float(v * 3 + 1)), fill=(40, 160, 255))
        cap = Image.new('RGB', (im.width, 48), (24, 24, 24)); dc = ImageDraw.Draw(cap)
        dc.text((8, 4), title, fill=(255, 255, 255), font=f18)
        dc.text((8, 26), 'dark grey = inside the body solid, light grey = body surface voxels (3 cm), blue = wing-weighted vertices in the cut', fill=(200, 200, 200), font=f14)
        pan = Image.new('RGB', (im.width, im.height + 48), (18, 18, 18)); pan.paste(cap, (0, 0)); pan.paste(im, (0, 48))
        panels.append(pan)
    for pan, suffix in zip(panels, ('cut_y_shoulder', 'cut_z_shoulder')):
        pan.save(path.replace('.png', f'_{suffix}.png'))


VIEWS = {  # kind, lo(u,v), hi(u,v), px per m
    'top': ('top', (-12.5, -6.5), (12.5, 10.5), 52),
    'root': ('top', (-4.2, -2.6), (4.2, 5.4), 140),
    'side': ('side', (-6.5, -4.5), (10.5, 11.5), 52),
}


# ----------------------------------------------------------------------------------------- main
def case_name(sweep, phase, amp='fly', dih=DIH0, off=(0, 0, 0)):
    s = f'sw{sweep:02d}_{phase}'
    if amp != 'fly':
        s += f'_{amp}'
    if dih != DIH0:
        s += f'_dih{dih:g}'
    if any(off):
        s += '_piv' + '_'.join(f'{c:+g}' for c in off)
    return s


def stretch_view(D, M, X, path, title, f14, f18, lo=(-4.2, -2.6), hi=(4.2, 5.4), ppm=140):
    """top view of the root: wing triangles coloured by their worst edge stretch (green <= 1.5x, yellow <= 3x,
       red > 3x, blue = squashed below 0.67x); body grey"""
    P, tri = D['P'], D['tri']
    smp = hws.Sampler(tri, k=10, seed=5)
    e0 = np.linalg.norm(P[tri[:, [1, 2, 0]]] - P[tri], axis=2)
    e1 = np.linalg.norm(X[tri[:, [1, 2, 0]]] - X[tri], axis=2)
    rr = np.where(e0 > 1e-6, e1 / np.maximum(e0, 1e-9), 1.0)
    hi_r, lo_r = rr.max(1), rr.min(1)
    wing_t = np.any(D['W5'][tri, 0] < 1, axis=1)
    col = np.tile(np.array([125.0, 125.0, 125.0]), (len(tri), 1))
    col[wing_t] = (60, 190, 60)
    col[wing_t & (hi_r > 1.5)] = (235, 210, 40)
    col[wing_t & (hi_r > 3.0)] = (240, 50, 40)
    col[wing_t & (lo_r < 0.67) & (hi_r <= 1.5)] = (60, 120, 255)
    pts, nrm = smp.points(X)
    tix = np.arange(len(pts)) % len(tri)
    view = Ortho('top', lo, hi, ppm)
    img, _ = view.render(pts, nrm, col[tix])
    im = Image.fromarray(img); dr = ImageDraw.Draw(im); view.grid(dr, f14)
    view.hline_world(dr, M['shoulder_z']['R'], (120, 220, 255), f'shoulder pivots z {M["shoulder_z"]["R"]:.2f}', f14)
    cap = Image.new('RGB', (view.W, 66), (24, 24, 24)); dc = ImageDraw.Draw(cap)
    dc.text((10, 4), title, fill=(255, 255, 255), font=f18)
    dc.text((10, 28), 'wing triangles by worst edge stretch vs rest: green <= 1.5x, yellow 1.5-3x, red > 3x, blue = squashed < 0.67x; '
                      'grey = body. TOP view, head up, +x right.', fill=(220, 220, 220), font=f14)
    full = Image.new('RGB', (view.W, view.H + 66), (18, 18, 18)); full.paste(cap, (0, 0)); full.paste(im, (0, 66))
    full.save(path)


def chosen(D, F, M, sweep, pz, args):
    """the picked setting: renders (top / side / root / stretch) at up, mid, down + beat-worst numbers, fly and hover,
       and a small pivot refinement around it"""
    P, W5 = D['P'], D['W5']
    sweep = int(round(sweep))
    rest_dep = F['G'].sample(F['dep'], P)
    rest_touch = F['G'].sample(F['solid'], M['wsmp'].points(P)[0], outside=False)
    f14, f18 = hws.font(14), hws.font(18)
    smp = hws.Sampler(D['tri'], k=6); sv = smp.vert_of_sample(); rgb_dom = COL[np.argmax(W5, 1)][sv]
    rest_cov = {vk: Ortho(kind, lo, hi, ppm).render(*smp.points(P), rgb_dom)[1] for vk, (kind, lo, hi, ppm) in VIEWS.items()}
    off = (0.0, 0.0, pz)
    out = {'sweep': sweep, 'pivot_offset': list(off), 'phases': {}, 'cycle': {}, 'refine': {}}
    for amp in ('fly', 'hover'):
        for phase, ph in PHASES:
            a1s, a2s = flap_angles(amp, ph)
            mats = skin_mats(D, sweep, DIH0, a1s, a2s, off)
            X = hws.lbs(P, W5, mats)
            r = measure(D, F, M, X, mats, rest_dep, rest_touch, parts=True)
            clip = r.pop('clip_mask')
            name = case_name(sweep, phase, amp, DIH0, off)
            out['phases'][name] = r
            log(f'CHOSEN {name}: ' + json.dumps({k: (round(v, 3) if isinstance(v, float) else v) for k, v in r.items() if not k.endswith('_xyz')}))
            if amp == 'fly':
                cap = [f'PICK {name}: sweep {sweep} deg about the shoulder pivot moved {pz:+.1f} m along the body (toward the tail), '
                       f'flap {DIH0 + a1s:+.1f} deg, elbow {a2s:+.1f} deg  [fly beat, phase {phase}]',
                       f'tips z: front L {r["tip_L_front_z"]:.2f} R {r["tip_R_front_z"]:.2f} | middle {r["tip_R_middle_z"]:.2f} | rear {r["tip_R_rear_z"]:.2f} | '
                       f'head tip {M["head_tip_z"]:.2f} | shoulder {M["shoulder_z"]["R"]:.2f} | wingspan {r["wingspan"]:.1f} m',
                       f'root: {r["solid_n_deeper"]} wing verts >= {CLIP:.2f} m deeper in the body (magenta), max {r["solid_max_depth_new"]:.2f} m; '
                       f'new contact {r["contact_area_new_m2"]:.2f} m2; blend edges {r["blend_edge_p1"]:.2f}..{r["blend_edge_p99"]:.2f} (1-99%), '
                       f'{r["blend_folds"]} folded tris; tail clearance {r["tail_clear_min"]:.2f} m',
                       'dark grey = rest pose; colours = dominant bone (grey body, blue/cyan L shoulder/elbow, red/yellow R)']
                for vk in ('top', 'side', 'root'):
                    kind, lo, hi, ppm = VIEWS[vk]
                    draw_case(D, M, smp, sv, rgb_dom, X, clip, kind, lo, hi, ppm, cap, os.path.join(OUT, f'PICK_{vk}_{name}.png'),
                              rest_cov=rest_cov[vk], f14=f14, f18=f18)
                stretch_view(D, M, X, os.path.join(OUT, f'PICK_stretch_{name}.png'), f'PICK {name}: shoulder blend stretch', f14, f18)
                if phase == 'mid':   # the same heat view for the plain shoulder pivot, for comparison
                    mats0 = skin_mats(D, sweep, DIH0, a1s, a2s)
                    stretch_view(D, M, hws.lbs(P, W5, mats0), os.path.join(OUT, f'stretch_{case_name(sweep, phase)}.png'),
                                 f'{case_name(sweep, phase)} (pivot at the shoulder): shoulder blend stretch', f14, f18)
                    stretch_view(D, M, hws.lbs(P, W5, skin_mats(D, 0, DIH0, a1s, a2s)), os.path.join(OUT, f'stretch_{case_name(0, phase)}.png'),
                                 f'{case_name(0, phase)} (today, no sweep): shoulder blend stretch', f14, f18)
    for amp in ('fly', 'hover'):
        c = beat_worst(D, M, F, rest_dep, rest_touch, sweep, off, amp=amp)
        out['cycle'][amp] = c
        log(f'CHOSEN beat-worst {amp}: ' + json.dumps({k: (round(v, 3) if isinstance(v, float) else v) for k, v in c.items()}))
    for sw in (sweep - 5, sweep, sweep + 5):
        for p in (pz + 0.25, pz - 0.25, pz - 0.5):
            c = beat_worst(D, M, F, rest_dep, rest_touch, sw, (0.0, 0.0, p))
            key = case_name(int(sw), 'cycle', 'fly', DIH0, (0.0, 0.0, p))
            out['refine'][key] = c
            log(f'REFINE {key}: ' + json.dumps({k: (round(v, 3) if isinstance(v, float) else v) for k, v in c.items()}))
    json.dump(out, open(os.path.join(OUT, 'sweep_results_pick.json'), 'w'), indent=1)
    return out


def reweight(D, sh_lo, sh_hi, el_blend=0.7):
    """the split tool's weights rebuilt in memory with a different shoulder ramp (|x| sh_lo -> sh_hi); with
       1.35 -> 1.85 this must reproduce the shipped skin.  Nothing is written."""
    P = D['P']; ax = np.abs(P[:, 0]); wing = D['wingI']
    W = np.zeros_like(D['W5'])
    for key, w in D['sides'].items():
        on = w['side'] * P[:, 0] > 0
        x_e = float(D['pv']['elbow_line_abs_x'][key])
        sw = np.clip((ax - sh_lo) / (sh_hi - sh_lo), 0, 1) * (wing & on)
        ew = np.clip((ax - (x_e - el_blend / 2)) / el_blend, 0, 1)
        W[on, w['bs']] = (sw * (1 - ew))[on]
        W[on, w['be']] = (sw * ew)[on]
    W[:, 0] = 1 - W[:, 1:].sum(1)
    return W


def beat_worst(Dx, Mx, F, rest_dep, rest_touch, sweep, off=(0.0, 0.0, 0.0), dih=DIH0, amp='fly', n=24):
    """worst value of every measure over one full beat (n phases)"""
    P = Dx['P']
    rows = []
    for i in range(n):
        ph = 2 * math.pi * i / n
        a1s, a2s = flap_angles(amp, ph)
        mats = skin_mats(Dx, sweep, dih, a1s, a2s, off)
        X = hws.lbs(P, Dx['W5'], mats)
        r = measure(Dx, F, Mx, X, mats, rest_dep, rest_touch); r.pop('clip_mask')
        rows.append(r)
    c = dict(front_tip_z_max=max(max(r['tip_L_front_z'], r['tip_R_front_z']) for r in rows),
                 front_tip_z_min=min(min(r['tip_L_front_z'], r['tip_R_front_z']) for r in rows),
                 middle_tip_z_max=max(max(r['tip_L_middle_z'], r['tip_R_middle_z']) for r in rows),
                 rear_tip_z_max=max(max(r['tip_L_rear_z'], r['tip_R_rear_z']) for r in rows),
                 wing_max_z_max=max(r['wing_max_z'] for r in rows),
                 wingspan_max=max(r['wingspan'] for r in rows),
                 solid_n_deeper_max=max(r['solid_n_deeper'] for r in rows),
                 solid_max_depth_new=max(r['solid_max_depth_new'] for r in rows),
                 contact_area_new_max_m2=max(r['contact_area_new_m2'] for r in rows),
                 simple_min_absx=min(r['simple_min_absx'] for r in rows),
                 blend_edge_p99_max=max(r['blend_edge_p99'] for r in rows),
                 blend_frac_stretch_gt1p5_max=max(r['blend_frac_stretch_gt1p5'] for r in rows),
                 blend_folds_max=max(r['blend_folds'] for r in rows),
                 rootline_absx_min=min(r['rootline_absx_min'] for r in rows),
                 rootline_absx_max=max(r['rootline_absx_max'] for r in rows),
                 tail_clear_min=min(r['tail_clear_min'] for r in rows),
                 LR_minabsx_sum_min=min(r['LR_minabsx_sum'] for r in rows),
                 LR_min_dist_min=min([r['LR_min_dist'] for r in rows if r['LR_min_dist'] is not None], default=None))
    c['rootline_rest_absx'] = list(Mx['rootline_rest_absx'])
    return c


def extra(D, F, M, args):
    """finer angles, and the same study on in-memory skins with a wider shoulder blend (no skin file is written)"""
    P = D['P']
    out = {}

    def study(Dx, Mx, rest_dep, rest_touch, sweep, off=(0.0, 0.0, 0.0), dih=DIH0, tag=''):
        c = beat_worst(Dx, Mx, F, rest_dep, rest_touch, sweep, off, dih)
        key = tag + case_name(sweep, 'cycle', 'fly', dih, off)
        log(f'EXTRA {key}: ' + json.dumps({k: (round(v, 3) if isinstance(v, float) else v) for k, v in c.items()}))
        out[key] = c
        json.dump(out, open(os.path.join(OUT, 'sweep_results_extra.json'), 'w'), indent=1)
        return c

    rest_dep = F['G'].sample(F['dep'], P)
    rest_touch = F['G'].sample(F['solid'], M['wsmp'].points(P)[0], outside=False)
    # finer angles, shipped skin, shoulder pivot and the pivot moved 0.5 / 1.0 m toward the tail
    for sw in (35, 40, 50, 55, 65):
        for off in ((0.0, 0.0, 0.0), (0.0, 0.0, -0.5), (0.0, 0.0, -1.0)):
            study(D, M, rest_dep, rest_touch, sw, off)
    # wider shoulder blend (in memory): first prove the rebuild reproduces the shipped weights
    W0 = reweight(D, 1.35, 1.85)
    log(f'reweight check: rebuilt 1.35-1.85 ramp vs shipped weights, max diff {np.abs(W0 - D["W5"]).max():.2e}')
    assert np.abs(W0 - D['W5']).max() < 1e-4
    for lo, hi in ((1.35, 2.85), (1.35, 3.25)):
        W = reweight(D, lo, hi)
        Dx = dict(D, W5=W, wingw=W[:, 0] < 1)
        Mx = prep_measure(Dx)
        rd = F['G'].sample(F['dep'], P)
        rt = F['G'].sample(F['solid'], Mx['wsmp'].points(P)[0], outside=False)
        for sw in (45, 60):
            for off in ((0.0, 0.0, 0.0), (0.0, 0.0, -0.5)):
                study(Dx, Mx, rd, rt, sw, off, tag=f'blend{lo:g}-{hi:g}_')
    json.dump(out, open(os.path.join(OUT, 'sweep_results_extra.json'), 'w'), indent=1)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--no-png', action='store_true')
    ap.add_argument('--extra', action='store_true', help='only the finer angles + wider-blend experiment')
    ap.add_argument('--chosen', nargs=2, type=float, metavar=('SWEEP', 'PIVOT_Z'), help='only render + measure the picked setting')
    ap.add_argument('--skin', help='measure this skin instead of the shipped one (12-11: the wide-shoulder candidate)')
    ap.add_argument('--piv', help='its pivots json')
    ap.add_argument('--outdir', help='write renders/results here instead of the sweep folder')
    args = ap.parse_args()
    global SKIN, PIVJ, OUT
    if args.skin:
        SKIN = os.path.abspath(args.skin); PIVJ = os.path.abspath(args.piv) if args.piv else PIVJ
    if args.outdir:
        OUT = os.path.abspath(args.outdir); os.makedirs(OUT, exist_ok=True)
    os.makedirs(OUT, exist_ok=True)
    t0 = time.time()
    D = load()
    P, W5 = D['P'], D['W5']
    log(f'skin {SKIN}: {len(P)} verts, {len(D["tri"])} tris, root offset {np.round(D["off"], 4).tolist()}')
    for k, w in D['sides'].items():
        log(f'  {k}: shoulder {w["S"].tolist()} elbow {w["E"].tolist()} side {w["side"]:+.0f}')
    M = prep_measure(D)
    log(f'head tip z {M["head_tip_z"]:.3f}; torso z {M["torso_z"]}; tips (rest): ' +
        ', '.join(f'{k}/{n} {np.round(P[j], 3).tolist()}' for (k, n), j in M['tips'].items()))
    F = build_fields(D)
    rest_dep = F['G'].sample(F['dep'], P)
    log(f'rest: wing-weighted verts already >= {CLIP} m inside the body solid: {int((D["wingw"] & (rest_dep >= CLIP)).sum())}')
    if args.extra:
        extra(D, F, M, args)
        log(f'done in {time.time() - t0:.1f} s')
        return
    if args.chosen:
        chosen(D, F, M, args.chosen[0], args.chosen[1], args)
        log(f'done in {time.time() - t0:.1f} s')
        return

    # ---- check: matrices == the proposed C# (Unity quaternion maths), several configs
    for cfg in ((0, DIH0, 32, -10), (60, DIH0, 32 * math.sin(1.0), 22 * math.sin(1.0 - LAG)), (45, 12, -20, 7),
                (60, DIH0, 0, 0, (0.3, -0.5, -1.2))):
        sw, dh, a1s, a2s = cfg[:4]; po = cfg[4] if len(cfg) > 4 else (0, 0, 0)
        Xa = hws.lbs(P, W5, skin_mats(D, sw, dh, a1s, a2s, po))
        Xb = unity_pose(D, sw, dh, a1s, a2s, po)
        log(f'check matrices vs C# emulation sweep {sw} dih {dh} a1s {a1s:.2f} a2s {a2s:.2f} pivot off {po}: max diff {np.abs(Xa - Xb).max():.2e} m')
        assert np.abs(Xa - Xb).max() < 1e-6   # float32 weight sums (1 +- 3e-8) times the root offset leave ~4e-8 m
    # ---- check signs on the mesh: sweep turns both blades' tips toward -z; flap +a1 lifts both tips
    for key, w in D['sides'].items():
        j = M['tips'][(key, 'front')]
        X30 = hws.lbs(P[[j]], W5[[j]], skin_mats(D, 30, 0, 0, 0))
        Xup = hws.lbs(P[[j]], W5[[j]], skin_mats(D, 0, 0, 20, 0))
        log(f'sign check {key} front tip: rest {np.round(P[j], 3).tolist()} -> sweep 30 {np.round(X30[0], 3).tolist()} '
            f'(dz {X30[0, 2] - P[j, 2]:+.3f}, d|x| {abs(X30[0, 0]) - abs(P[j, 0]):+.3f}); flap +20 -> dy {Xup[0, 1] - P[j, 1]:+.3f}')
        assert X30[0, 2] < P[j, 2] and Xup[0, 1] > P[j, 1]

    smp = hws.Sampler(D['tri'], k=6)
    sv = smp.vert_of_sample()
    dom = np.argmax(W5, 1)
    rgb_dom = COL[dom][sv]
    f14, f18 = hws.font(14), hws.font(18)
    rest_cov = {}
    solid_slices(D, F, os.path.join(OUT, 'body_solid.png'), f14, f18)
    if not args.no_png:
        for vk, (kind, lo, hi, ppm) in VIEWS.items():
            rest_cov[vk] = Ortho(kind, lo, hi, ppm).render(*smp.points(P), rgb_dom)[1]

    rest_touch = F['G'].sample(F['solid'], M['wsmp'].points(P)[0], outside=False)
    log(f'rest: wing surface already touching / inside the body solid: {M["wsmp_area"][rest_touch].sum():.3f} m2')
    results = []

    def run(sweep, phase, ph, amp='fly', dih=DIH0, off=(0.0, 0.0, 0.0), png=(), quiet=False, parts=False):
        a1s, a2s = flap_angles(amp, ph)
        mats = skin_mats(D, sweep, dih, a1s, a2s, off)
        X = hws.lbs(P, W5, mats)
        r = measure(D, F, M, X, mats, rest_dep, rest_touch, parts=parts)
        clip = r.pop('clip_mask')
        name = case_name(sweep, phase, amp, dih, off)
        r.update(case=name, sweep=sweep, phase=phase, ph=ph, amp=amp, dihedral=dih, pivot_offset=list(off),
                 flap_deg=round(dih + a1s, 2), elbow_deg=round(a2s, 2))
        results.append(r)
        tipz = max(r[f'tip_{k}_front_z'] for k in 'LR')
        if not quiet:
            log(f'{name:30s} flap {dih + a1s:+6.1f} elbow {a2s:+6.1f} | tips z front {tipz:5.2f} mid {max(r[f"tip_{k}_middle_z"] for k in "LR"):5.2f} '
                f'rear {max(r[f"tip_{k}_rear_z"] for k in "LR"):5.2f} wingmax {r["wing_max_z"]:5.2f} | '
                f'simple min|x| {r["simple_min_absx"]:.2f} n<1.30 {r["simple_n_absx_lt_1p30"]:5d} | solid new {r["solid_n_deeper"]:5d} '
                f'max {r["solid_max_depth_new"]:.2f} p95 {r["solid_p95_depth_new"]:.2f} outer {r["solid_n_new_inside_outer"]} | '
                f'contact +{r["contact_area_new_m2"]:.3f} m2 | '
                f'blend p1 {r["blend_edge_p1"]:.2f} p99 {r["blend_edge_p99"]:.2f} max {r["blend_edge_max"]:.2f} >1.5 {100 * r["blend_frac_stretch_gt1p5"]:.1f}% '
                f'<0.67 {100 * r["blend_frac_squash_lt0p67"]:.1f}% folds {r["blend_folds"]} | rootline |x| {r["rootline_absx_min"]:.2f}..{r["rootline_absx_max"]:.2f} | '
                f'tail clr {r["tail_clear_min"]:.2f} | LR {r["LR_minabsx_sum"]:.2f} {r["LR_min_dist"]}'
                + (f' | parts clip {r.get("clip_parts")} outer {r.get("clip_parts_outer")} contact {r.get("contact_parts")}' if parts else ''))
        for vk in png:
            kind, lo, hi, ppm = VIEWS[vk]
            cap = [f'{name}: sweep {sweep} deg (Q1 = qFlap*qSweep), flap {dih + a1s:+.1f} deg, elbow {a2s:+.1f} deg'
                   + (f', sweep pivot moved {tuple(off)} m (x outboard)' if any(off) else '') + f'  [{amp} beat, phase {phase}]',
                   f'tips z: front L {r["tip_L_front_z"]:.2f} R {r["tip_R_front_z"]:.2f} | middle {r["tip_R_middle_z"]:.2f} | rear {r["tip_R_rear_z"]:.2f} | '
                   f'head tip {M["head_tip_z"]:.2f} | shoulder {M["shoulder_z"]["R"]:.2f}',
                   f'root: {r["solid_n_deeper"]} wing verts >= {CLIP:.2f} m deeper in the body (magenta, X-ray), max {r["solid_max_depth_new"]:.2f} m; '
                   f'new contact {r["contact_area_new_m2"]:.2f} m2; blend edges {r["blend_edge_p1"]:.2f}..{r["blend_edge_p99"]:.2f} (1-99%), '
                   f'{r["blend_folds"]} folded tris; tail clearance {r["tail_clear_min"]:.2f} m',
                   ('TOP: seen from above, head up, creature\'s left (L, -x) on the image left' if kind == 'top' else
                    'SIDE: seen from the creature\'s right (+x), head on the image RIGHT, up = +y') +
                   '; dark grey = rest pose; colours = dominant bone (grey body, blue/cyan L shoulder/elbow, red/yellow R)']
            draw_case(D, M, smp, sv, rgb_dom, X, clip, kind, lo, hi, ppm, cap, os.path.join(OUT, f'{vk}_{name}.png'),
                      rest_cov=rest_cov.get(vk), f14=f14, f18=f18)
        return r, X

    def cycle(sweep, amp='fly', dih=DIH0, off=(0.0, 0.0, 0.0), n=24):
        rs = []
        for i in range(n):
            run(sweep, f'cyc{i:02d}', 2 * math.pi * i / n, amp=amp, dih=dih, off=off, quiet=True); rs.append(results.pop())
        c = {
            'solid_n_deeper_max': max(r['solid_n_deeper'] for r in rs),
            'solid_max_depth_new': max(r['solid_max_depth_new'] for r in rs),
            'contact_area_new_max_m2': max(r['contact_area_new_m2'] for r in rs),
            'simple_min_absx': min(r['simple_min_absx'] for r in rs),
            'simple_n_absx_lt_1p30_max': max(r['simple_n_absx_lt_1p30'] for r in rs),
            'blend_edge_p1_min': min(r['blend_edge_p1'] for r in rs),
            'blend_edge_p99_max': max(r['blend_edge_p99'] for r in rs),
            'blend_edge_max': max(r['blend_edge_max'] for r in rs),
            'blend_frac_stretch_gt1p5_max': max(r['blend_frac_stretch_gt1p5'] for r in rs),
            'blend_folds_max': max(r['blend_folds'] for r in rs),
            'tail_clear_min': min(r['tail_clear_min'] for r in rs),
            'front_tip_z_max': max(max(r['tip_L_front_z'], r['tip_R_front_z']) for r in rs),
            'wing_max_z_max': max(r['wing_max_z'] for r in rs),
            'LR_minabsx_sum_min': min(r['LR_minabsx_sum'] for r in rs),
            'LR_min_dist_min': min([r['LR_min_dist'] for r in rs if r['LR_min_dist'] is not None], default=None),
        }
        key = case_name(sweep, 'cycle', amp, dih, off)
        log(f'CYCLE {key}: ' + json.dumps({k: (round(v, 3) if isinstance(v, float) else v) for k, v in c.items()}))
        return key, c

    pngs = () if args.no_png else ('top', 'side', 'root')
    # ---- 1. the asked grid: 5 sweeps x 3 phases, flying beat (deepest stroke)
    for sw in SWEEPS:
        for phase, ph in PHASES:
            run(sw, phase, ph, png=pngs, parts=True)
    # ---- 2. step 4: a bigger raise (dihedral) and a moved sweep pivot
    #      y-lowered pivot: a turn about the vertical axis does not depend on the pivot's height -> must equal the base
    for phase, ph in PHASES[1:2]:
        run(60, phase, ph, off=(0.0, -0.6, 0.0))
    for sw in (30, 45, 60):
        for dih in (10.0, 15.0):
            for phase, ph in PHASES:
                run(sw, phase, ph, dih=dih, png=(('top', 'root') if (phase == 'mid' and not args.no_png) else ()))
        for off in ((0.0, 0.0, -0.5), (0.0, 0.0, -1.0), (0.0, 0.0, -1.8), (0.0, 0.0, 0.5)):
            for phase, ph in PHASES:
                run(sw, phase, ph, off=off, png=(('top', 'root') if (phase == 'mid' and not args.no_png) else ()))
    # ---- 3. worst over a full beat (24 phases): base sweeps flying + hovering, and the variants flying
    cyc = {}
    for amp in ('fly', 'hover'):
        for sw in SWEEPS:
            k, c = cycle(sw, amp); cyc[k] = c
    for sw in (30, 45, 60):
        for dih in (10.0, 15.0):
            k, c = cycle(sw, dih=dih); cyc[k] = c
        for off in ((0.0, 0.0, -0.5), (0.0, 0.0, -1.0), (0.0, 0.0, -1.8), (0.0, 0.0, 0.5)):
            k, c = cycle(sw, off=off); cyc[k] = c
    json.dump(dict(skin=SKIN, head_tip_z=M['head_tip_z'], torso_z=M['torso_z'], shoulder_z=M['shoulder_z'],
                   tips_rest={f'{k}_{n}': [round(float(c), 4) for c in P[j]] for (k, n), j in M['tips'].items()},
                   clip_threshold_m=CLIP, voxel_m=H, rest_contact_m2=float(M['wsmp_area'][rest_touch].sum()),
                   cases=results, cycle_worst=cyc),
              open(os.path.join(OUT, 'sweep_results.json'), 'w'), indent=1)
    log(f'done in {time.time() - t0:.1f} s')


if __name__ == '__main__':
    main()
