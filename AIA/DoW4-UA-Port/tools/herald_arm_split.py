"""Herald arm split: the SKIN half of ArmSwing (bug CB-005, his report: her arms never move), offline, 2026-12-11.

The dae_herald_slaanesh skin has all 978 arm vertices (both arms plus the polearm in her left hand) 100% on root_JNT, the bone
that also carries her torso and head, so the arms can never move against the body (prep note 2.5). This tool moves each arm
onto the Necron Wraith's spare claw bones (prep note 2.7 fix (b) ArmSwing; notes\\ANIM_FIX_BONES_T130_2026-12-11.md 6.2):
upper arm -> L/R_claw_01_JNT ("arm" part, ball joint at the shoulder), forearm + hand (+ the polearm) -> L/R_claw_02_JNT
("forearm" part, hinge at the elbow), keeping the donor's own elbow blend. A runtime helper (ClawSnap, written by the main
session; NOT here) then poses every part each LateUpdate with
    W_bone = W_root * B_root * X * inverse(B_bone)          (X = identity is exactly today's look)

Run:  python -I tools\\herald_arm_split.py [--out DIR] [--no-png]
Reads only : staging\\sm2_bind\\dae_herald_slaanesh\\infantry\\dae_herald_slaanesh\\dae_herald_slaanesh.mkskin  (the live skin;
                                                                                pack + installed copies are identical)
             donors\\daemons\\out\\ua_herald_slaanesh.glb     (part membership + pivots; UA rig, 53 zerk* joints)
             staging\\host_rigs\\nec_wraith_clawsAvatar.json  (host bind poses + one dumped frame)
Writes only: <out>\\dae_herald_slaanesh.mkskin, herald_arms.json, armswing_top.png, armswing_side.png  (refuses to overwrite
             any file; default out = staging\\armswing_2026-12-11, created if missing)

Method (every number is measured from the files unless marked PROPOSED; the log prints each check):
  * vertex order : the skin keeps the donor GLB's vertex order (prep note 1): UVs equal once V is flipped, same triangle sets, and
                   every root-rigid vertex (upper body + arms) = one exact affine map of the donor (x mirrored, x0.9).
  * parts        : donor joint weights per vertex: zerk?arm1 -> claw_01 (upper arm), zerk?arm2 + zerk?armpalm -> claw_02 (forearm,
                   hand, polearm). The elbow blend (arm1 + arm2) is kept as claw_01 + claw_02; the wrist blend (arm2 + palm) lands
                   on one bone. A part's vertex count = vertices whose LARGER weight is on its bone. Any arm vertex that blends
                   with a non-arm joint, or with the other arm, stops the tool.
  * R vs L       : by position, not by name: the host's R_* bones all sit at one sign of x (rest = inverse bind), and each donor
                   arm group (zerkl* / zerkr*: shoulder, elbow and wrist joints) sits at one sign of x in skin space.
  * weights      : only bone slots 0-1 of the arm vertex records change (byte-checked); a pure vertex keeps weight 1.0.
  * binds        : the four claw bones are appended (old indices unchanged) with their OWN host binds, read by
                   sm2_retarget.read_ref, the project's host-rig reader (all 45 Wraith binds are real; none is a placeholder).
                   The reference bone is root_JNT with its FULL bind: it is rotated 90 deg (prep note 2.7 trap).
  * pivots       : donor joint bind positions mapped into skin space: shoulder = zerk?arm1, elbow = zerk?arm2.
  * forearm hinge: the donor forearm joint's own bend axis (zerk?arm2 local z; local x runs down the bone) in skin space, signed so
                   a POSITIVE angle bends the elbow: the wrist moves forward (+z) and closer to the shoulder.
  * arm axes     : the donor has NO animation clips, so no main axes can be measured: raise = about her side axis (x), swing_in =
                   about her up axis (y), signed per side (see SIGNS). Ranges per state are PROPOSED (see PROPOSED).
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
SRC = os.path.join(PORT, 'staging', 'sm2_bind', 'dae_herald_slaanesh', 'infantry', 'dae_herald_slaanesh', 'dae_herald_slaanesh.mkskin')
GLB = os.path.join(PORT, 'donors', 'daemons', 'out', 'ua_herald_slaanesh.glb')
RIG = os.path.join(PORT, 'staging', 'host_rigs', 'nec_wraith_clawsAvatar.json')
OUT = os.path.join(PORT, 'staging', 'armswing_2026-12-11')
OUTNAMES = dict(skin='dae_herald_slaanesh.mkskin', json='herald_arms.json', top='armswing_top.png', side='armswing_side.png')

# side, part, spare host bone (prep note 2.7 (b), T130 6.2); donor joints per part (zerk + l/r + suffix)
SPEC = [('L', 'arm', 'L_claw_01_JNT'), ('L', 'forearm', 'L_claw_02_JNT'),
        ('R', 'arm', 'R_claw_01_JNT'), ('R', 'forearm', 'R_claw_02_JNT')]
PART_JOINTS = {'arm': ('arm1',), 'forearm': ('arm2', 'armpalm')}
PIVOT_JOINT = {'arm': 'arm1', 'forearm': 'arm2'}
PIVOT_NAME = {'arm': 'shoulder', 'forearm': 'elbow'}
REF = 'root_JNT'
EXPECT_SIDE = {'L': 612, 'R': 366}     # prep note 2.2 (the L side includes the polearm)
WELD = 1e-4                            # m, coincident-position test for seams
VREC = 56                              # bytes per MKSKIN01 vertex: p 0-11, n 12-23, uv 24-31, bi 32-39 (4 x u16), bw 40-55 (4 x f32)

# PROPOSED motion (deg, signed: + raise = the hand moves forward and up; + swing_in = whatever is in front of the shoulder (hand,
# pole front) sweeps toward her centre line; + elbow = flex). NOT measured: the donor GLB has no clips. Timings = the stock Wraith
# loops measured in T133b (T130 note T1, T2). Angles are relative to the bind pose (= the skin as written = today's look).
FIGHT_KEYS = [  # phase, seconds (T2's one logged cycle), L (raise, swing_in, elbow), R (raise, swing_in, elbow)
    ('neutral stand', 0.6, (0, 0, 10), (0, 0, 20)),
    ('wind-up', 0.9, (-25, -20, 60), (35, 15, 90)),
    ('lunge: chop/thrust across her front', 0.3, (55, 30, 5), (-30, -10, 30)),
    ('spin: pole held out, the stock 360 deg root spin sweeps it', 1.4, (40, -35, 0), (20, -15, 40)),
    ('dash and settle: ease back to the walk pose', 0.5, None, None)]
PROPOSED = {
    ('L', 'raise'): {'idle': [-2.0, 2.0], 'walk': [-6.0, 6.0]},
    ('L', 'swing_in'): {'idle': [-1.5, 1.5], 'walk': [-3.0, 3.0]},
    ('L', 'elbow'): {'idle': [0.0, 4.0], 'walk': [5.0, 15.0]},
    ('R', 'raise'): {'idle': [-4.0, 4.0], 'walk': [-20.0, 20.0]},
    ('R', 'swing_in'): {'idle': [-2.0, 2.0], 'walk': [-5.0, 5.0]},
    ('R', 'elbow'): {'idle': [0.0, 8.0], 'walk': [15.0, 45.0]}}
for _sd, _k in (('L', 2), ('R', 3)):
    for _ax, _i in (('raise', 0), ('swing_in', 1), ('elbow', 2)):
        _v = [float(k[_k][_i]) for k in FIGHT_KEYS if k[_k] is not None]
        PROPOSED[(_sd, _ax)]['fight'] = [min(_v), max(_v)]

COL = {'other': (105, 105, 105), ('L', 'arm'): (40, 110, 255), ('L', 'forearm'): (0, 215, 215), ('L', 'blend'): (190, 90, 255),
       ('R', 'arm'): (255, 90, 40), ('R', 'forearm'): (245, 200, 0), ('R', 'blend'): (60, 220, 60)}
KEYS = [('L', 'arm'), ('L', 'forearm'), ('L', 'blend'), ('R', 'arm'), ('R', 'forearm'), ('R', 'blend')]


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


def about(p, axis, deg):
    p = np.asarray(p, float)
    return T(p) @ R_axis(axis, deg) @ T(-p)


def rows(M, nd=None):
    M = np.asarray(M, np.float64)
    return [[(round(float(x), nd) if nd else float(x)) for x in r] for r in M]


def rot_angle(M):
    return math.degrees(math.acos(max(-1.0, min(1.0, (np.trace(M[:3, :3]) - 1) / 2))))


def apply(M, X):
    return (np.c_[X, np.ones(len(X))] @ np.asarray(M, np.float64).T)[:, :3]


# ----------------------------------------------------------------------------------------- inputs
def load_donor(path):
    j, binc = glb2mkm.load_glb(path)
    assert len(j['meshes']) == 1 and len(j['meshes'][0]['primitives']) == 1, 'expected one mesh with one primitive'
    prim = j['meshes'][0]['primitives'][0]
    A = {k: glb2mkm.accessor(j, binc, v) for k, v in prim['attributes'].items()}
    sk = j['skins'][0]
    names = [j['nodes'][n]['name'] for n in sk['joints']]
    IBM = glb2mkm.accessor(j, binc, sk['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1)   # glTF column-major -> rows
    # the joints form a hierarchy here (the Defiler's were flat): check the IBMs against forward kinematics of the node TRS
    parent = {c: p for p, nd in enumerate(j['nodes']) for c in nd.get('children', [])}
    def world(n):
        M = glb2mkm.local_matrix(j['nodes'][n]); p = parent.get(n)
        while p is not None:
            M = glb2mkm.local_matrix(j['nodes'][p]) @ M; p = parent.get(p)
        return M
    rest_err = max(float(np.abs(np.linalg.inv(IBM[k]) - world(n)).max()) for k, n in enumerate(sk['joints']))
    mesh_node = [nd for nd in j['nodes'] if 'mesh' in nd]
    assert len(mesh_node) == 1 and not any(k in mesh_node[0] for k in ('matrix', 'translation', 'rotation', 'scale')), 'mesh node moved'
    idx = glb2mkm.accessor(j, binc, prim['indices']).astype(np.int64).ravel()
    return dict(j=j, P=A['POSITION'], UV=A['TEXCOORD_0'], J=A['JOINTS_0'].astype(np.int64), W=A['WEIGHTS_0'], names=names,
                IBM=IBM, idx=idx, rest_err=rest_err, clips=[a.get('name') for a in j.get('animations', [])])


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


def chain_to(rig, name, stop=REF):
    """product of the dumped local matrices from just below stop down to name (one dumped frame), i.e. name in stop's frame"""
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


def previews(P, tri, lab, parts, outs, posed_P, posed_X, pose_txt):
    import heldrake_wing_split as hws
    smp = hws.Sampler(tri, k=6)
    sv = smp.vert_of_sample()
    cols = np.array([COL['other']] + [COL[k] for k in KEYS], float)
    rgb = cols[lab[sv]]
    f14, f18 = hws.font(14), hws.font(18)
    arm = lab > 0
    names_ = {('L', 'blend'): 'L elbow blend (claw_01 + claw_02)', ('R', 'blend'): 'R elbow blend (claw_01 + claw_02)'}

    def legend(dr, x, y):
        dr.rectangle([x - 8, y - 8, x + 420, y + 7 * 20 + 4], fill=(18, 18, 18), outline=(70, 70, 70))
        for k, key in enumerate(['other'] + KEYS):
            dr.rectangle([x, y + k * 20, x + 14, y + k * 20 + 14], fill=tuple(int(c) for c in cols[k]))
            if key == 'other':
                txt = 'body, head, tail (unchanged)'
            elif key in names_:
                txt = f"{names_[key]} ({int((lab == k).sum())})"
            else:
                txt = f"{key[0]} {key[1]} -> {parts[key]['bone']} ({int((lab == k).sum())} pure; {parts[key]['vertices']} by larger weight)"
            dr.text((x + 20, y + k * 20 - 1), txt, fill=(230, 230, 230), font=f14)

    def marks(dr, view, X_of, only=None, axis_len=0.35):
        for key in [('L', 'arm'), ('L', 'forearm'), ('R', 'arm'), ('R', 'forearm')]:
            if only and key[0] != only:
                continue
            pt = parts[key]
            p = X_of(key, np.array(pt['pivot']))
            u, v = view.uv(p); u, v = float(u[0]), float(v[0])
            c = tuple(int(x) for x in cols[KEYS.index(key) + 1])
            dr.ellipse([u - 6, v - 6, u + 6, v + 6], outline=(255, 255, 255), width=2)
            dr.ellipse([u - 3, v - 3, u + 3, v + 3], fill=c)
            if 'hinge_axis' in pt:
                q = X_of(key, np.array(pt['pivot']) + axis_len * np.array(pt['hinge_axis']))
                u2, v2 = view.uv(q); dr.line([(u, v), (float(u2[0]), float(v2[0]))], fill=(255, 255, 255), width=2)

    pts, nrm = smp.points(P)
    lo = np.minimum(P[arm].min(0), posed_P[arm].min(0)) - 0.35
    hi = np.maximum(P[arm].max(0), posed_P[arm].max(0)) + 0.35
    # TOP: from above, forward (+z) up the image, her right (+x) on the image right; cropped to the arms (the tail runs far back)
    vt = Ortho(lo[0], hi[0], lo[2], hi[2], (1, 0, 0), (0, 0, 1), (0, 1, 0), 200)
    im = Image.fromarray(vt.render(pts, nrm, rgb)); dr = ImageDraw.Draw(im)
    marks(dr, vt, lambda key, p: p)
    hdr = Image.new('RGB', (max(vt.W, 900), 196), (18, 18, 18)); dh = ImageDraw.Draw(hdr)
    dh.text((10, 8), 'TOP (skin space): seen from above, forward +z up, her right +x on the image right', fill=(255, 255, 255), font=f18)
    dh.text((10, 32), 'circles = pivots (shoulder / elbow); white line = elbow hinge axis (+ bends)', fill=(200, 200, 200), font=f14)
    legend(dh, 10, 56)
    full = Image.new('RGB', (max(vt.W, 900), vt.H + 196), (18, 18, 18)); full.paste(hdr, (0, 0)); full.paste(im, (0, 196))
    full.save(outs['top'])

    # SIDE: each arm from its own side, the far arm hidden; R from her right (+x; forward to the image right), L from her left
    # (-x; forward to the image left). Rest on top, the test pose below (the helper formula X per part, body frame fixed).
    pts2, nrm2 = smp.points(posed_P)
    lab_s = lab[sv]
    panels = []
    for X_, N_, posed in ((pts, nrm, False), (pts2, nrm2, True)):
        for sd, name, u, tw in (('R', 'R arm from her RIGHT (+x), forward to the image right', (0, 0, 1), (1, 0, 0)),
                                ('L', 'L arm + polearm from her LEFT (-x), forward to the image left', (0, 0, -1), (-1, 0, 0))):
            far = [KEYS.index(k) + 1 for k in KEYS if k[0] != sd]
            keep = ~np.isin(lab_s, far)
            lou, hiu = (lo[2], hi[2]) if u[2] > 0 else (-hi[2], -lo[2])
            vs = Ortho(lou, hiu, lo[1], hi[1], u, (0, 1, 0), tw, 150)
            im = Image.fromarray(vs.render(X_[keep], N_[keep], rgb[keep])); dr = ImageDraw.Draw(im)
            if posed:
                marks(dr, vs, lambda key, p: (posed_X[key] @ np.r_[p, 1])[:3], only=sd)
            else:
                marks(dr, vs, lambda key, p: p, only=sd)
            cap = Image.new('RGB', (vs.W, 54), (24, 24, 24)); dc = ImageDraw.Draw(cap)
            dc.text((8, 4), ('TEST POSE ' if posed else 'REST ') + name, fill=(255, 255, 255), font=f18)
            dc.text((8, 30), pose_txt if posed else 'skin as written (X = identity = today\'s look); far arm hidden',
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
    ap.add_argument('--out', default=OUT, help='output folder (default: staging\\armswing_2026-12-11, created if missing)')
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
    in_sha = {p: sha256(p) for p in (SRC, GLB, RIG)}

    # ---- source skin
    s = mkskin_io.read(SRC)
    V = s['verts']; P = V['p'].astype(np.float64); nv = len(P)
    tri = np.array(s['idx']).reshape(-1, 3).astype(np.int64)
    names = list(s['names'])
    root = names.index(REF)
    new_bones = [b for _, _, b in SPEC]
    already = [b for b in new_bones if b in names]
    if already:
        sys.exit(f'source skin already has {already}: is it a split skin already? Run on the plain bind output.')
    log(f'source {SRC}\n  sha256 {in_sha[SRC]}; {nv} verts, {len(tri)} tris, {len(names)} bones, slots {s["slots"]}')

    # ---- donor + vertex order
    d = load_donor(GLB)
    assert len(d['P']) == nv, (len(d['P']), nv)
    jn = np.array(d['names']); J, W = d['J'], d['W']
    checks['donor_ibm_vs_node_fk_max'] = d['rest_err']
    assert d['rest_err'] < 1e-5
    uv_err = float(max(np.abs(V['uv'][:, 0] - d['UV'][:, 0]).max(), np.abs(V['uv'][:, 1] - (1 - d['UV'][:, 1])).max()))
    tri_same = bool(np.array_equal(np.unique(np.sort(tri, 1), axis=0), np.unique(np.sort(d['idx'].reshape(-1, 3), 1), axis=0)))
    bi, bw = V['bi'], V['bw']
    rigid_root = (bi[:, 0] == root) & (bw[:, 0] == 1) & np.all(bw[:, 1:] == 0, axis=1)
    X = np.c_[d['P'][rigid_root], np.ones(rigid_root.sum())]
    sol = np.linalg.lstsq(X, P[rigid_root], rcond=None)[0]
    Aff = np.eye(4); Aff[:3, :] = sol.T
    fit_res = float(np.abs(X @ sol - P[rigid_root]).max())
    log(f'donor {GLB}\n  same vertex order: UV max diff {uv_err:.1e} (V flipped), same triangle set {tri_same}; '
        f'skin = A x donor + t on {rigid_root.sum()} root-rigid verts, residual {fit_res:.1e} m '
        f'(A diag {np.round(np.diag(Aff)[:3], 6).tolist()}, t {np.round(Aff[:3, 3], 6).tolist()}); donor clips: {len(d["clips"])}')
    assert uv_err < 1e-6 and tri_same and fit_res < 1e-5, 'vertex order check failed'
    L3 = Aff[:3, :3]
    to_skin = lambda p: (Aff @ np.r_[p, 1])[:3]
    dir_skin = lambda v: (L3 @ v) / np.linalg.norm(L3 @ v)
    G = {n: np.linalg.inv(d['IBM'][k]) for k, n in enumerate(d['names'])}
    bindpos = {n: to_skin(G[n][:3, 3]) for n in d['names']}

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
        f'identity binds in the dump: {rig["placeholder"] or "none"}')
    log(f'  R_* bones ({side_x["R"][1]}) rest x {side_x["R"][2]:+.3f}..{side_x["R"][3]:+.3f}; '
        f'L_* ({side_x["L"][1]}) {side_x["L"][2]:+.3f}..{side_x["L"][3]:+.3f}  -> R = {"+x" if side_x["R"][0] > 0 else "-x"}')
    rootB = np.asarray(s['binds'][root], np.float64)
    root_rot = rot_angle(rootB)

    # ---- R vs L for the donor's two arm groups, by position (joints), then every vertex checked
    dj = lambda g, sfx: f'zerk{g}{sfx}'
    grp_sign = {}
    for g in 'lr':
        xs = [bindpos[dj(g, sfx)][0] for sfx in ('arm1', 'arm2', 'armpalm')]
        sg = set(np.sign(xs)); assert len(sg) == 1, f'zerk{g}arm joints straddle x = 0'
        grp_sign[g] = int(sg.pop())
    assert grp_sign['l'] == -grp_sign['r']
    GRP = {sd: next(g for g, sg in grp_sign.items() if sg == side_x[sd][0]) for sd in 'RL'}
    log(f'  donor zerklarm* joints at skin x {"+" if grp_sign["l"] > 0 else "-"}, zerkrarm* at x {"+" if grp_sign["r"] > 0 else "-"}'
        f'  -> R = zerk{GRP["R"]}arm*, L = zerk{GRP["L"]}arm*')
    on = lambda nm: np.any(np.isin(jn[J], nm) & (W > 0), axis=1)
    side_joints = {sd: [dj(GRP[sd], sfx) for sfx in ('arm1', 'arm2', 'armpalm')] for sd in 'RL'}
    arm_side = {sd: on(side_joints[sd]) for sd in 'RL'}
    assert not np.any(arm_side['L'] & arm_side['R']), 'a vertex blends both arms'
    for sd in 'RL':
        only = np.all(np.isin(jn[J], side_joints[sd]) | (W <= 0), axis=1)
        bad = arm_side[sd] & ~only
        assert not bad.any(), f'{bad.sum()} {sd} arm verts blend with a non-arm joint'
    is_arm = arm_side['L'] | arm_side['R']
    side_counts = {sd: int(arm_side[sd].sum()) for sd in 'RL'}
    assert side_counts == EXPECT_SIDE and is_arm.sum() == 978, (side_counts, int(is_arm.sum()))

    # ---- weights onto claw_01 / claw_02 from the donor weights
    w01 = np.zeros(nv); w02 = np.zeros(nv)
    for sd in 'RL':
        g = GRP[sd]
        for k in range(J.shape[1]):
            nm = jn[J[:, k]]
            w01 += np.where(arm_side[sd] & (nm == dj(g, 'arm1')), W[:, k], 0.0)
            w02 += np.where(arm_side[sd] & np.isin(nm, [dj(g, 'arm2'), dj(g, 'armpalm')]), W[:, k], 0.0)
    tot = w01 + w02
    assert np.all(np.abs(tot[is_arm] - 1) < 1e-6), 'donor arm weights do not sum to 1'
    f01 = np.where(is_arm, w01 / np.where(tot > 0, tot, 1), 0.0); f02 = np.where(is_arm, 1.0 - f01, 0.0)
    f02[is_arm & (w01 == 0)] = 1.0; f01[is_arm & (w02 == 0)] = 1.0; f02[is_arm & (w02 == 0)] = 0.0
    blend = is_arm & (w01 > 0) & (w02 > 0)
    ties = int(np.sum(blend & np.isclose(f01, 0.5, atol=1e-7)))
    wrist_blend = {sd: int((arm_side[sd] & on([side_joints[sd][1]]) & on([side_joints[sd][2]])).sum()) for sd in 'RL'}
    donor_blended = {sd: int((arm_side[sd] & ((W > 0).sum(1) > 1)).sum()) for sd in 'RL'}
    donor_blended_001 = {sd: int((arm_side[sd] & ((W > 0.01).sum(1) > 1)).sum()) for sd in 'RL'}
    # dominant part (larger weight; a tie goes to claw_01, the lower bone index, as the sort below does)
    lab = {}
    for sd in 'RL':
        lab[(sd, 'arm')] = arm_side[sd] & (f01 >= f02)
        lab[(sd, 'forearm')] = arm_side[sd] & (f01 < f02)
    counts = {k: int(m.sum()) for k, m in lab.items()}
    blended = {sd: int((blend & arm_side[sd]).sum()) for sd in 'RL'}
    log('parts by the larger weight (elbow-blended in brackets): ' +
        ', '.join(f'{k[0]} {k[1]} {counts[k]}' for k in counts) + f'; elbow blend L {blended["L"]}, R {blended["R"]}; '
        f'total {sum(counts.values())}; wrist blends collapsing onto claw_02: {wrist_blend}; exact 0.5 ties {ties}')
    assert sum(counts.values()) == 978
    side_ok = {}
    for (sd, part), m in lab.items():
        good = np.sign(P[m, 0]) == side_x[sd][0]
        side_ok[f'{sd} {part}'] = f'{int(good.sum())} / {int(m.sum())}'
    log(f'  vertices on their own side of x = 0: {side_ok}')

    # ---- every arm vertex must be exactly root_JNT 1.0 today
    assert np.all(rigid_root[is_arm]), 'an arm vertex is not 100% root_JNT in the source'
    assert np.all(bi[is_arm, 1:] == 0) and np.all(bw[is_arm, 1:] == 0)
    checks['source'] = dict(arm_verts_100pct_root=int(rigid_root[is_arm].sum()), all_root_rigid_verts=int(rigid_root.sum()),
                            skin_binds_vs_host_max=skin_vs_host)

    # ---- binds of the new bones
    new_binds, bind_src, bones_added = [], {}, []
    for sd, part, bone in SPEC:
        Bh = rig['binds'][bone]
        assert bone not in rig['placeholder']
        assert np.array_equal(Bh, rig['raw'][bone])
        bind_src[bone] = f'host renderer bindpose from the rig dump ({rig["renderer"]}, read by sm2_retarget.read_ref)'
        R3 = Bh[:3, :3]
        orth = float(np.abs(R3 @ R3.T - np.eye(3)).max()); det = float(np.linalg.det(R3))
        assert orth < 1e-4 and abs(det - 1) < 1e-4, (bone, orth, det)
        new_binds.append(np.asarray(Bh, np.float32))
        bones_added.append(dict(bone=bone, index=len(names) + len(bones_added), host_parent=rig['parent'][bone],
                                bind_source=bind_src[bone], rest_position=np.round(np.linalg.inv(Bh)[:3, 3], 4).tolist(),
                                rotation_orthonormal_err=orth, det=round(det, 6)))
    log('bones added: ' + '; '.join(f"{b['index']} {b['bone']} (parent {b['host_parent']}, rest {b['rest_position']})" for b in bones_added))

    # ---- pivots, axes, proposed ranges
    parts = {}
    for i, (sd, part, bone) in enumerate(SPEC):
        g = GRP[sd]
        piv = bindpos[dj(g, PIVOT_JOINT[part])]
        parts[(sd, part)] = dict(side=sd, part=part, bone=bone, bone_index=len(names) + i, host_parent=rig['parent'][bone],
                                 vertices=counts[(sd, part)],
                                 vertices_with_weight=int((arm_side[sd] & ((f01 if part == 'arm' else f02) > 0)).sum()),
                                 elbow_blend_vertices=blended[sd],
                                 donor_joints=[dj(g, x) for x in PART_JOINTS[part]],
                                 pivot=np.round(piv, 5).tolist(),
                                 pivot_is=f'{PIVOT_NAME[part]} = donor joint {dj(g, PIVOT_JOINT[part])} (bind position, skin space)',
                                 claw_rest_distance_m=round(float(np.linalg.norm(np.linalg.inv(rig['binds'][bone])[:3, 3] - piv)), 3))
    pole, geo = {}, {}
    for sd in 'RL':
        g = GRP[sd]
        sh, el, wr = (bindpos[dj(g, x)] for x in ('arm1', 'arm2', 'armpalm'))
        up_, fo_ = el - sh, wr - el
        bend = math.degrees(math.acos(np.dot(up_, fo_) / np.linalg.norm(up_) / np.linalg.norm(fo_)))
        n_plane = np.cross(up_, fo_); n_plane /= np.linalg.norm(n_plane)
        ring = blend & arm_side[sd]
        ring_d = float(np.linalg.norm(P[ring].mean(0) - el))
        # far points of the forearm part: L = the polearm's two ends (main axis of the palm-only verts), R = the hand
        fm = lab[(sd, 'forearm')] & ~on([side_joints[sd][1]])
        Q = P[fm]; c = Q.mean(0); vt = np.linalg.svd(Q - c, full_matrices=False)[2][0]; t = (Q - c) @ vt
        ends = [Q[np.argmin(t)], Q[np.argmax(t)]]
        length = float(t.max() - t.min())
        front = max(ends, key=lambda e: e[2]); back = min(ends, key=lambda e: e[2])
        is_pole = length > 2.0
        pole[sd] = dict(is_pole=is_pole, length=length, front=front, back=back, axis=vt * np.sign(vt[2]))
        tip = front if is_pole else wr
        # forearm hinge = the donor forearm joint's local z (local x runs down the bone), signed so + bends forward
        Rz = dir_skin(G[dj(g, 'arm2')][:3, 2]); Rx = dir_skin(G[dj(g, 'arm2')][:3, 0])
        assert abs(np.dot(Rx, fo_ / np.linalg.norm(fo_))) > 0.98, 'donor forearm joint x does not run down the forearm'
        mv = (about(el, Rz, 10.0) @ np.r_[wr, 1])[:3] - wr
        a = Rz * (1 if mv[2] > 0 else -1)
        mv10 = (about(el, a, 10.0) @ np.r_[wr, 1])[:3] - wr
        dd30 = float(np.linalg.norm((about(el, a, 30.0) @ np.r_[wr, 1])[:3] - sh) - np.linalg.norm(wr - sh))
        f90 = (about(el, a, 90.0) @ np.r_[wr, 1])[:3] - el; f90 /= np.linalg.norm(f90)
        assert mv10[2] > 0 and dd30 < 0, 'bend sign unclear'
        tipmv = (about(el, a, 10.0) @ np.r_[tip, 1])[:3] - tip
        pf = parts[(sd, 'forearm')]
        pf.update(hinge_axis=np.round(a, 5).tolist(),
                  hinge_axis_sign='a POSITIVE angle bends the elbow: the forearm turns toward the upper arm, the wrist moves forward '
                                  '(+z) and closer to the shoulder; Rodrigues on skin-space column vectors = Unity '
                                  'Quaternion.AngleAxis(+deg, axis)',
                  hinge_axis_source=f'donor forearm joint {dj(g, "arm2")} local z in skin space (its local x runs down the forearm, '
                                    f'{math.degrees(math.acos(min(1, abs(float(np.dot(Rx, fo_ / np.linalg.norm(fo_))))))):.1f} deg off '
                                    f'the elbow -> wrist line). Not the bind bend plane: ' +
                                    (f'the bind arm is nearly straight ({bend:.1f} deg), so that plane is undefined' if bend < 5 else
                                     f'the {bend:.1f} deg bind bend points mostly inward, so a hinge in that plane '
                                     f'({math.degrees(math.acos(min(1, abs(float(np.dot(Rz, n_plane)))))):.0f} deg from this axis) would '
                                     f'swing the forearm across her body instead of forward'),
                  bend_test=f'+10 deg moves the wrist {np.round(mv10, 3).tolist()} m; +30 deg brings it {-dd30:.3f} m closer to the '
                            f'shoulder; at +90 deg the forearm points {np.round(f90, 2).tolist()} (forward = +z)',
                  bind_bend_deg=round(bend, 1),
                  angle_to_side_axis_deg=round(math.degrees(math.acos(min(1, abs(float(a[0]))))), 1),
                  angle_to_bind_bend_plane_normal_deg=round(math.degrees(math.acos(min(1, abs(float(np.dot(a, n_plane)))))), 1),
                  angle_to_upper_arm_deg=round(math.degrees(math.acos(min(1, abs(float(np.dot(a, up_ / np.linalg.norm(up_))))))), 1),
                  pivot_check=f'centroid of the {int(ring.sum())} elbow-blend verts lies {ring_d:.3f} m from the elbow pivot',
                  plus_10deg_moves_far_point_m=np.round(tipmv, 3).tolist(),
                  far_point=('polearm front tip ' if is_pole else 'wrist (zerk' + g + 'armpalm) ') + str(np.round(tip, 3).tolist()),
                  proposed_angle_deg=PROPOSED[(sd, 'elbow')],
                  chain=f'X_forearm = X_arm({sd}) * T(elbow) * AngleAxis(angle, hinge_axis) * T(-elbow)  (rides the {sd} arm)')
        # arm: ball joint; no clips -> body axes, signed per side
        pa = parts[(sd, 'arm')]
        axes = {}
        ex = np.array([1.0, 0.0, 0.0]); ey = np.array([0.0, 1.0, 0.0])
        m = (about(sh, ex, 10.0) @ np.r_[wr, 1])[:3] - wr
        e_raise = ex * (1 if m[2] > 0 else -1)
        fwd = sh + np.array([0.0, 0.0, 1.0])
        m2 = (about(sh, ey, 10.0) @ np.r_[fwd, 1])[:3]
        e_swing = ey * (1 if abs(m2[0]) < abs(fwd[0]) else -1)
        for name, e, rule in (('raise', e_raise, 'about her side axis (x); + = the hand moves forward (+z) and up'),
                              ('swing_in', e_swing, 'about her up axis (y); + = whatever is in front of the shoulder (hand, pole '
                                                    'front) sweeps toward her centre line (x -> 0)')):
            mw = (about(sh, e, 10.0) @ np.r_[wr, 1])[:3] - wr
            mt = (about(sh, e, 10.0) @ np.r_[tip, 1])[:3] - tip
            ax = dict(axis=e.tolist(), rule=rule, plus_10deg_moves_wrist_m=np.round(mw, 3).tolist(),
                      proposed_range_deg=PROPOSED[(sd, name)])
            if is_pole:
                ax['plus_10deg_moves_pole_front_tip_m'] = np.round(mt, 3).tolist()
            axes[name] = ax
        assert axes['raise']['plus_10deg_moves_wrist_m'][2] > 0
        far = tip if is_pole else wr                      # what the walk swing moves most: pole front tip (L) or hand (R)
        wamp = PROPOSED[(sd, 'raise')]['walk'][1]
        geo[sd] = dict(far_from_shoulder_m=float(np.linalg.norm(far - sh)), walk_amp_deg=wamp,
                       walk_far_travel_m=float(np.linalg.norm((about(sh, e_raise, wamp) @ np.r_[far, 1])[:3] - far)))
        pa.update(chain='X_arm = T(shoulder) * R_arm * T(-shoulder); R_arm = AngleAxis(raise_deg, raise.axis) * '
                        'AngleAxis(swing_in_deg, swing_in.axis) (ball joint: any rotation works)',
                  main_axes=dict(note='NOT measured: the donor GLB has no animation clips, so its main axes cannot be fitted. Body axes '
                                      'in skin space, signed per side; ranges are PROPOSED (deg, relative to the bind pose)', **axes),
                  pivot_check=f'shoulder joint {np.round(sh, 3).tolist()}: {np.linalg.norm(el - sh):.3f} m above the elbow; the upper '
                              f'arm part spans y {P[lab[(sd, "arm")], 1].min():.3f}..{P[lab[(sd, "arm")], 1].max():.3f}',
                  reference_points={f'elbow ({dj(g, "arm2")})': np.round(el, 4).tolist(),
                                    f'wrist ({dj(g, "armpalm")})': np.round(wr, 4).tolist()})
        if is_pole:
            pa['reference_points'].update({'polearm front tip': np.round(front, 3).tolist(), 'polearm back end': np.round(back, 3).tolist(),
                                           'polearm length_m': round(length, 3)})
        log(f'[{sd}] shoulder {pa["pivot"]}, elbow {pf["pivot"]} (claw_01 rest {pa["claw_rest_distance_m"]} m, claw_02 rest '
            f'{pf["claw_rest_distance_m"]} m away); bind bend {bend:.1f} deg; hinge {pf["hinge_axis"]} ({pf["angle_to_side_axis_deg"]} '
            f'deg off the side axis); {pf["bend_test"]}')
        log(f'     raise {axes["raise"]["axis"]}: wrist {axes["raise"]["plus_10deg_moves_wrist_m"]} per +10; swing_in '
            f'{axes["swing_in"]["axis"]}' + (f'; polearm {length:.2f} m, front tip {np.round(front, 3).tolist()}, back end '
                                            f'{np.round(back, 3).tolist()}, +10 raise moves the tip '
                                            f'{axes["raise"]["plus_10deg_moves_pole_front_tip_m"]}' if is_pole else ''))

    # ---- build the new skin: append the 4 bones, re-weight the arm vertices (slots 0-1)
    names2 = names + new_bones
    binds2 = [np.asarray(b, np.float32) for b in s['binds']] + new_binds
    bidx = {(sd, part): len(names) + i for i, (sd, part, _) in enumerate(SPEC)}
    bi2 = np.array(bi, copy=True); bw2 = np.array(bw, copy=True)
    for sd in 'RL':
        for v in np.flatnonzero(arm_side[sd]):
            ws = sorted([(f01[v], bidx[(sd, 'arm')]), (f02[v], bidx[(sd, 'forearm')])], key=lambda t: (-t[0], t[1]))
            ws = [t for t in ws if t[0] > 0]
            if len(ws) == 1:
                bi2[v, 0] = ws[0][1]                                     # weight stays exactly 1.0 (bytes unchanged)
            else:
                hi_ = np.float32(ws[0][0]); lo_ = np.float32(1.0 - float(hi_))
                bi2[v, 0], bi2[v, 1] = ws[0][1], ws[1][1]; bw2[v, 0], bw2[v, 1] = hi_, lo_
    mkskin_io.write(outs['skin'], names2, binds2, V['p'], V['n'], V['uv'], bi2, bw2, s['idx'], s['slots'])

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
    other_identical = int((~rows_changed[~is_arm]).sum())
    allowed = np.zeros(VREC, bool); allowed[32:36] = True; allowed[40:48] = True
    only_slots01 = bool(not diff[:, ~allowed].any())
    pure = is_arm & ~blend
    pure_only_bi0 = bool(not diff[pure][:, np.r_[0:32, 34:VREC]].any())
    tail_ok = old_b[ob + nv * VREC:] == new_b[nb + nv * VREC:]
    rv_ = r['verts']
    Wn = np.zeros((nv, len(names2))); np.add.at(Wn, (np.repeat(np.arange(nv), 4), rv_['bi'].astype(np.int64).ravel()), rv_['bw'].astype(np.float64).ravel())
    per_bone = {names2[b]: int((Wn[:, b] > 0).sum()) for b in range(len(names2))}
    wsum = Wn.sum(1)
    w_err = 0.0
    for sd in 'RL':
        m = arm_side[sd]
        w_err = max(w_err, float(np.abs(Wn[m, bidx[(sd, 'arm')]] - f01[m]).max()), float(np.abs(Wn[m, bidx[(sd, 'forearm')]] - f02[m]).max()))
    rb = dict(header=bool(hdr_ok), old_7_bone_records_byte_identical=bool(old_bones_ok),
              new_bone_names=r['names'][len(names):] == new_bones,
              new_binds_exact=bool(all(np.array_equal(np.asarray(r['binds'][len(names) + i], np.float32), new_binds[i]) for i in range(4))),
              non_arm_vertex_records_byte_identical=f'{other_identical} / {int((~is_arm).sum())}',
              arm_vertex_records_changed=f'{int(rows_changed[is_arm].sum())} / {int(is_arm.sum())}',
              changed_bytes_only_in_bone_slots_0_1=only_slots01,
              pure_arm_records_changed_only_bone_index_0=f'{pure_only_bi0} ({int(pure.sum())} records)',
              index_and_slot_blocks_byte_identical=bool(tail_ok),
              non_arm_weights_unchanged=bool(np.array_equal(rv_['bw'][~is_arm], bw[~is_arm])),
              arm_weights_vs_donor_max_err=w_err, arm_weight_sum_max_err=float(np.abs(wsum[is_arm] - 1).max()),
              max_bone_index=int(rv_['bi'].max()),
              root_JNT_verts_before_after=[int(np.any((bi == root) & (bw > 0), axis=1).sum()), per_bone[REF]],
              file_bytes=len(new_b), size_growth_bytes=len(new_b) - len(old_b))
    log('READ-BACK: ' + json.dumps(rb))
    assert rb['header'] and rb['old_7_bone_records_byte_identical'] and rb['new_bone_names'] and rb['new_binds_exact']
    assert other_identical == int((~is_arm).sum()) and int(rows_changed[is_arm].sum()) == int(is_arm.sum())
    assert only_slots01 and pure_only_bi0 and tail_ok and rb['non_arm_weights_unchanged']
    assert w_err < 1e-6 and rb['arm_weight_sum_max_err'] < 1e-6 and rb['max_bone_index'] == len(names2) - 1
    assert rb['root_JNT_verts_before_after'][1] == rb['root_JNT_verts_before_after'][0] - 978
    checks['read_back'] = rb
    checks['verts_per_bone'] = per_bone

    # ---- seams: coincident positions must move together; triangles joining an arm to the body would stretch
    q = np.round(P / WELD).astype(np.int64)
    _, wid = np.unique(q, axis=0, return_inverse=True); wid = wid.ravel()
    order = np.argsort(wid, kind='stable'); cut = np.flatnonzero(np.diff(wid[order])) + 1
    tear_arm_body = tear_in_arm = 0
    for gidx in np.split(order, cut):
        if len(gidx) < 2 or not is_arm[gidx].any():
            continue
        if (~is_arm[gidx]).any():
            tear_arm_body += 1
        elif np.abs(Wn[gidx] - Wn[gidx[0]]).max() > 1e-6:
            tear_in_arm += 1
    arm_body_tris = int((is_arm[tri].any(1) & ~is_arm[tri].all(1)).sum())
    # stretch at the elbow in a test bend (LBS with the new weights; the donor has no clips to compare with)
    stretch = {}
    for sd in 'RL':
        el = np.array(parts[(sd, 'forearm')]['pivot']); a = np.array(parts[(sd, 'forearm')]['hinge_axis'])
        bt = tri[(blend[tri].any(1)) & arm_side[sd][tri].all(1)]
        E = np.unique(np.sort(np.concatenate([bt[:, [0, 1]], bt[:, [1, 2]], bt[:, [2, 0]]]), 1), axis=0)
        L0 = np.linalg.norm(P[E[:, 0]] - P[E[:, 1]], axis=1)
        res = {}
        for deg in (45.0, 90.0):
            Pp = P.copy(); H = about(el, a, deg)
            Pp[arm_side[sd]] = (f01[arm_side[sd], None] * P[arm_side[sd]] + f02[arm_side[sd], None] * apply(H, P[arm_side[sd]]))
            rr = np.linalg.norm(Pp[E[:, 0]] - Pp[E[:, 1]], axis=1) / np.maximum(L0, 1e-9)
            res[f'+{int(deg)}'] = [round(float(rr.min()), 3), round(float(rr.max()), 3)]
        stretch[sd] = dict(triangles=int(len(bt)), edge_length_ratio=res)
    checks['seams'] = dict(welded_positions_shared_by_an_arm_and_the_body=tear_arm_body,
                           welded_positions_in_an_arm_with_different_weights=tear_in_arm,
                           triangles_joining_an_arm_to_the_body=arm_body_tris, weld_m=WELD,
                           elbow_blend_stretch_in_a_test_bend=stretch,
                           note='each arm is its own set of mesh islands (no shared position or triangle with the body), so the '
                                'shoulder cannot tear; it can show a gap or sink into the torso at large angles (look test)')
    log(f'seams: {tear_arm_body} welded positions shared by an arm and the body, {tear_in_arm} inside an arm with different weights, '
        f'{arm_body_tris} triangles join an arm to the body; elbow-blend edge stretch at +45/+90: '
        + '; '.join(f'{sd} {v["triangles"]} tris {v["edge_length_ratio"]}' for sd, v in stretch.items()))
    assert tear_arm_body == 0 and tear_in_arm == 0

    # ---- formula checks: X = identity gives today's look; locals; helper-off look in the one dumped frame
    ident_err = max(float(np.abs(np.linalg.inv(np.asarray(b, np.float64)) @ np.asarray(b, np.float64) - np.eye(4)).max()) for b in new_binds)
    B = {bone: np.asarray(new_binds[i], np.float64) for i, (_, _, bone) in enumerate(SPEC)}
    Wroot = chain_to(rig, REF, stop=rig['parent'][REF])               # root_JNT's dumped local (its parent is the model root)
    loc_err, today_err = 0.0, 0.0
    for sd in 'RL':
        pa, pf = parts[(sd, 'arm')], parts[(sd, 'forearm')]
        Xa = about(pa['pivot'], [0.3, 0.8, 0.5], 37.0); Xf = Xa @ about(pf['pivot'], pf['hinge_axis'], 52.0)
        b1, b2 = B[pa['bone']], B[pf['bone']]
        W1 = Wroot @ rootB @ Xa @ np.linalg.inv(b1); W2 = Wroot @ rootB @ Xf @ np.linalg.inv(b2)
        loc1 = rootB @ Xa @ np.linalg.inv(b1); loc2 = b1 @ about(pf['pivot'], pf['hinge_axis'], 52.0) @ np.linalg.inv(b2)
        loc_err = max(loc_err, float(np.abs(Wroot @ loc1 - W1).max()), float(np.abs(W1 @ loc2 - W2).max()))
        for bb in (b1, b2):
            today_err = max(today_err, float(np.abs((Wroot @ rootB @ np.eye(4) @ np.linalg.inv(bb)) @ bb - Wroot @ rootB).max()))
    off_now, claw_off_bind = {}, {}
    for sd in 'RL':
        m = arm_side[sd]; Q = P[m]
        b1, b2 = B[parts[(sd, 'arm')]['bone']], B[parts[(sd, 'forearm')]['bone']]
        today = apply(rootB, Q)
        S1 = chain_to(rig, parts[(sd, 'arm')]['bone']) @ b1; S2 = chain_to(rig, parts[(sd, 'forearm')]['bone']) @ b2
        off = f01[m, None] * apply(S1, Q) + f02[m, None] * apply(S2, Q)
        dist = np.linalg.norm(off - today, axis=1)
        for part, mm in (('arm', lab[(sd, 'arm')][m]), ('forearm', lab[(sd, 'forearm')][m])):
            off_now[f'{sd} {part}'] = [round(float(dist[mm].mean()), 3), round(float(dist[mm].max()), 3)]
        for part in ('arm', 'forearm'):
            bone = parts[(sd, part)]['bone']; par = rig['parent'][bone]
            lb = (rig['binds'][par] if par != REF else rootB) @ np.linalg.inv(rig['binds'][bone])     # bind-pose local
            claw_off_bind[bone] = round(rot_angle(np.linalg.inv(lb) @ rig['local'][bone]), 1)
    checks['helper_formula'] = dict(inverse_bind_times_bind_max_err=ident_err,
                                    x_identity_equals_today_max_err=today_err,
                                    local_formulas_vs_world_formula_max_err=loc_err,
                                    helper_off_in_dumped_frame_mean_max_m=off_now,
                                    claw_rotation_off_bind_in_dumped_frame_deg=claw_off_bind,
                                    note='helper off = the claw bones keep their stock pose: one idle frame from the dump. T133b: in idle '
                                         'they swing 26-32 deg (claw_01) and 15-18 deg (claw_02) p-p, in a fight up to 82 deg off idle '
                                         '(T130 note T2), about pivots 1.1-1.3 m from her joints')
    log(f'X = I check: inverse(B) x B max err {ident_err:.1e}, today vs X = I {today_err:.1e}, local formulas {loc_err:.1e}; '
        f'claws off bind in the dumped frame (deg) {claw_off_bind}; helper-off displacement there (mean, max m): {off_now}')

    # ---- JSON
    side_note = {sd: side_ok[f'{sd} forearm'] for sd in 'RL'}
    J_ = dict(
        what='ArmSwing skin data for the Herald of Slaanesh (CB-005): each arm on two spare Necron Wraith claw bones',
        written=time.strftime('%Y-%m-%d %H:%M:%S'), tool='tools\\herald_arm_split.py',
        inputs=dict(skin=dict(path=SRC, sha256=in_sha[SRC]), donor=dict(path=GLB, sha256=in_sha[GLB]), rig=dict(path=RIG, sha256=in_sha[RIG])),
        output_skin=dict(path=outs['skin'], sha256=sha256(outs['skin']), bones=len(names2), vertices=nv),
        units=['unit_dae_slaanesh_herald'], host_avatar='nec_wraith_clawsAvatar',
        format_vs_claw_snap=('same layout as staging\\clawsnap_2026-12-11\\claw_snap.json, except: the reference bone is root_JNT (top-level '
                             'root_JNT.bind, full 4x4) instead of hip_JNT; arm parts carry main_axes.raise/swing_in (axis + '
                             'proposed_range_deg[state]) instead of donor_main_axes (donor_range_deg[clip]); forearm parts carry '
                             'hinge_axis + proposed_angle_deg[state] instead of donor_angle_deg[clip]; states are idle / walk / fight '
                             '(the donor has no clips to name)'),
        space='skin space = the mkskin / host renderer mesh space, metres; +x = her right (host R_* bones), +y up, +z forward',
        matrix_convention='4x4 as rows m[r][c] (the mkskin and Unity Matrix4x4 fields), column vectors p\' = M p, translation = (m03, m13, m23)',
        formula=dict(world='W_bone = W_root * B_root * X * inverse(B_bone)   (B_root = the FULL root_JNT bind below: it is rotated 90 deg, '
                           'so no translate-only shortcut)',
                     local='claw_01 is a root_JNT child: local_claw_01 = B_root * X_arm * inverse(B_claw_01); claw_02 is a claw_01 child: '
                           'local_claw_02 = B_claw_01 * T(elbow) * AngleAxis(angle, hinge_axis) * T(-elbow) * inverse(B_claw_02) '
                           '(X_arm cancels; checked against the world formula)',
                     arm='X_arm = T(shoulder) * R_arm * T(-shoulder)',
                     forearm='X_forearm = X_arm * T(elbow) * AngleAxis(elbow_deg, hinge_axis) * T(-elbow)',
                     identity='X = identity on all four = exactly today\'s look'),
        root_JNT=dict(bone_index=root, bind=rows(rootB), rest=rows(np.linalg.inv(rootB)), rotation_deg=round(root_rot, 2),
                      note='the Wraith root bind is rotated ~90 deg (not translation-only like the Deffkopta root WingFlap uses): carry '
                           'the full 4x4'),
        bones_added=bones_added,
        parts=[dict(parts[(sd, part)], bind=rows(new_binds[i]), rest=rows(np.linalg.inv(np.asarray(new_binds[i], np.float64))),
                    bind_source=bind_src[bone], ref_bone=REF, ref_bind=rows(rootB))
               for i, (sd, part, bone) in enumerate(SPEC)],
        side_evidence=dict(host=f'R_* bones (all {side_x["R"][1]} have real binds) at x {"+" if side_x["R"][0] > 0 else "-"} '
                                f'({side_x["R"][2]:+.3f}..{side_x["R"][3]:+.3f}), L_* all at x {"+" if side_x["L"][0] > 0 else "-"}',
                           donor=f'zerklarm1/2/palm at skin x {"+" if grp_sign["l"] > 0 else "-"}, zerkrarm1/2/palm at x '
                                 f'{"+" if grp_sign["r"] > 0 else "-"} (skin = A x donor mirrors x)',
                           vertices_on_own_side=side_ok,
                           crossing=f'L forearm {side_note["L"]}: the polearm is held diagonally across her body; its back end '
                                    f'reaches x {pole["L"]["back"][0]:+.3f}',
                           result=f'R = zerk{GRP["R"]}arm*, L = zerk{GRP["L"]}arm*'),
        donor_clips=dict(count=len(d['clips']), names=d['clips'],
                         note='the UA export holds the bind pose only: no clip to measure axes or ranges from; every range in this '
                              'file is PROPOSED'),
        proposed_motion=dict(
            signs='+raise = the hand moves forward and up; +swing_in = what is in front of the shoulder (hand, pole front) sweeps toward '
                  'her centre line; +elbow = flex. Angles relative to the bind pose (= today\'s look)',
            idle=dict(period_s=2.0, note='the stock Wraith idle is a 2.00 s loop (T130 note T1); sway each arm as a sine across its range, '
                                         'L and R in counter-phase; root_JNT itself sways 5.5 deg p-p in idle, so a few degrees read alive '
                                         f'without fighting the body. Pole arm smaller: its front tip sits {geo["L"]["far_from_shoulder_m"]:.2f} m '
                                         f'from the shoulder (the R wrist {geo["R"]["far_from_shoulder_m"]:.2f} m)'),
            walk=dict(period_s=2.0, note='the stock walk is the same 2.00 s loop (T1.2; 6.9-8.5 m/s): one swing per loop, L and R in '
                                         'counter-phase, scale with ground speed. R (free hand) swings like a run; the pole arm swings '
                                         f'about a third as far, so the long lever moves its tip about as much as the R hand moves '
                                         f'(+{geo["L"]["walk_amp_deg"]:.0f} deg raise: pole tip {geo["L"]["walk_far_travel_m"]:.2f} m; '
                                         f'+{geo["R"]["walk_amp_deg"]:.0f} deg: R wrist {geo["R"]["walk_far_travel_m"]:.2f} m)'),
            fight=dict(trigger='root_JNT faster than 150 deg/s or more than 30 deg from its idle pose (T2: 37 of 57 melee samples, 0 false '
                               'in idle/walk); ArmSwing does not write root_JNT, so it can read it freely',
                       sequence=[dict(phase=ph, seconds=sec, L=None if lk is None else dict(zip(('raise', 'swing_in', 'elbow'), lk)),
                                      R=None if rk is None else dict(zip(('raise', 'swing_in', 'elbow'), rk))) for ph, sec, lk, rk in FIGHT_KEYS],
                       note='timed to the one stock melee cycle logged in T133b (T2: stand 0.6 s, wind-up 0.9, lunge 0.3, spin 1.4 with '
                            '~360 deg of root turn, dash 0.5; about 4-4.5 s). The fight ranges per part are the span of this '
                            'sequence. Look choices, not measurements: GUESS until he sees it')),
        helper_rules=['write all four bones every LateUpdate from the first frame; "off" = keep writing X = identity (stopping lets the '
                      'stock claw swing, 26-32 deg p-p in idle, tear her arms off the shoulders; see checks.helper_formula)',
                      'claw_01 hangs under root_JNT and claw_02 under claw_01: write locals (formula.local) or world poses parent first',
                      'attack signal: read root_JNT (formula above), never the claw bones the helper overwrites (read-before-write guard '
                      'otherwise)',
                      'L and R are not mirror images (the polearm; R bends 2.8 deg at bind, L 13.6): use each side\'s own axes'],
        checks=checks)
    with open(outs['json'], 'x', encoding='utf-8') as fh:
        json.dump(J_, fh, indent=1)
    log('wrote', outs['skin'], '|', outs['json'])

    # ---- previews
    if 'top' in outs:
        labv = np.zeros(nv, np.int64)
        for sd in 'RL':
            labv[lab[(sd, 'arm')] & ~blend] = KEYS.index((sd, 'arm')) + 1
            labv[lab[(sd, 'forearm')] & ~blend] = KEYS.index((sd, 'forearm')) + 1
            labv[blend & arm_side[sd]] = KEYS.index((sd, 'blend')) + 1
        pose_txt = 'arm raise +30, elbow +45 on both sides (helper formula, LBS with the new weights)'
        posed_X, Pp = {}, P.copy()
        for sd in 'RL':
            pa, pf = parts[(sd, 'arm')], parts[(sd, 'forearm')]
            Xa = about(pa['pivot'], pa['main_axes']['raise']['axis'], 30.0)
            Xf = Xa @ about(pf['pivot'], pf['hinge_axis'], 45.0)
            posed_X[(sd, 'arm')], posed_X[(sd, 'forearm')] = Xa, Xf
            m = arm_side[sd]
            Pp[m] = f01[m, None] * apply(Xa, P[m]) + f02[m, None] * apply(Xf, P[m])
        previews(P, tri, labv, parts, outs, Pp, posed_X, pose_txt)
        for k in ('top', 'side'):
            log('wrote', outs[k], Image.open(outs[k]).size)
    after = {p: sha256(p) for p in (SRC, GLB, RIG)}
    assert after == in_sha, 'an input changed during the run'
    log(f'inputs unchanged (sha256 before = after); done in {time.time() - t0:.1f} s')


if __name__ == '__main__':
    main()
