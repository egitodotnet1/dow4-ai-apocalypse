"""Bind a Space Marine 2 skinned GLB (from the fork's tools\\sm2 exporter) onto the DoW4 Space Marine skeleton as a ModKit .mkskin.

  python -I sm2_retarget.py <model.glb> <reference.mkskin> <out_dir> <name> [--textures DIR] [--avatars a,b] [--unit unit_id]

Steps (12-10, his "modernize = SM2 enemies or our donors"):
  1. glTF -> Unity space (x flipped, triangle winding reversed).
  2. scale so SM2 hip/spine/head heights match the DoW4 rig (least squares on heights).
  3. re-pose: spine, arm and leg chains are rotated so each SM2 bone points where the DoW4 bone points in its A-pose rest
     (SM2's own bone lengths are kept, so the armour is not stretched); every vertex follows its SM2 weights (linear blend).
  4. weights move from SM2 bones to DoW4 bones by name (unmapped SM2 bones fall back to their nearest mapped ancestor).
  5. each DoW4 bone's bind = inverse(rest rotation of that DoW4 bone, placed at the re-posed SM2 joint), so animation pivots sit
     on the SM2 joints and each part rides its DoW4 bone.
  6. textures: Black Legion black + gold baked from the SM2 colour masks (R = armour zone, G = trim) - his ruling 8.
Writes <name>.mkskin, textures, a setUnitMesh op json and a solid preview with the DoW4 joints overlaid."""
import argparse, json, os, sys
import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import glb2mkm, mkskin_io

SIDES = ('L', 'R')
def side_map():
    m = {'ROOT': 'Hip_JNT', 'CENTRE': 'Hip_JNT', 'Belt_jiggle': 'Hip_JNT',
         'BACKdown': 'spline01_JNT', 'BACKmiddle': 'spline02_JNT', 'BACKup': 'spline03_JNT', 'Chest_jiggle': 'spline03_JNT',
         'powerplant_backpack': 'spline03_JNT', 'backpack_jiggle': 'spline03_JNT', 'NECK': 'spline03_JNT', 'HEAD': 'head_JNT', 'helmet': 'head_JNT'}
    for s in SIDES:
        m.update({f'clavicle{s}': 'spline03_JNT', f'ARM1{s}': f'{s}_arm_JNT', f'ARM2{s}': f'{s}_elbow_JNT', f'forearm_{s}': f'{s}_elbow_JNT',
                  f'holder_{s}': f'{s}_elbow_JNT', f'Arm_{s}_jiggle': f'{s}_elbow_JNT', f'HAND{s}': f'{s}_hand_JNT',
                  f'LEG1{s}': f'{s}_leg_JNT', f'Hip_{s}_jiggle': f'{s}_leg_JNT', f'LEG2{s}': f'{s}_knee_JNT', f'knee_{s}': f'{s}_knee_JNT',
                  f'knee_{s}_jiggle': f'{s}_knee_JNT', f'FOOT1{s}': f'{s}_ankle_JNT', f'FOOT2{s}': f'{s}_toe_JNT',
                  f'shoulder_{s}': f'{s}_shoulderpauldron_JNT', f'shoulder_skinned_{s}': f'{s}_shoulderpauldron_JNT'})
    return m
MAP = side_map()
# chains: SM2 bone, SM2 child that gives its direction, DoW4 bone, DoW4 child
CHAINS = [('BACKdown', 'BACKmiddle', 'spline01_JNT', 'spline02_JNT'), ('BACKmiddle', 'BACKup', 'spline02_JNT', 'spline03_JNT'),
          ('BACKup', 'HEAD', 'spline03_JNT', 'head_JNT')]
for s in SIDES:
    CHAINS += [(f'ARM1{s}', f'ARM2{s}', f'{s}_arm_JNT', f'{s}_elbow_JNT'), (f'ARM2{s}', f'HAND{s}', f'{s}_elbow_JNT', f'{s}_hand_JNT'),
               (f'LEG1{s}', f'LEG2{s}', f'{s}_leg_JNT', f'{s}_knee_JNT'), (f'LEG2{s}', f'FOOT1{s}', f'{s}_knee_JNT', f'{s}_ankle_JNT'),
               (f'FOOT1{s}', f'FOOT2{s}', f'{s}_ankle_JNT', f'{s}_toe_JNT')]
PRIMARY = {'Hip_JNT': 'CENTRE', 'spline01_JNT': 'BACKdown', 'spline02_JNT': 'BACKmiddle', 'spline03_JNT': 'BACKup', 'head_JNT': 'HEAD'}
for s in SIDES:
    PRIMARY.update({f'{s}_arm_JNT': f'ARM1{s}', f'{s}_elbow_JNT': f'ARM2{s}', f'{s}_hand_JNT': f'HAND{s}', f'{s}_leg_JNT': f'LEG1{s}',
                    f'{s}_knee_JNT': f'LEG2{s}', f'{s}_ankle_JNT': f'FOOT1{s}', f'{s}_toe_JNT': f'FOOT2{s}'})
KEEP_TORSO = {f'shoulder_{s}' for s in SIDES} | {f'shoulder_skinned_{s}' for s in SIDES}   # pauldrons do not hang with the arm
PIVOT_FROM = {f'{s}_shoulderpauldron_JNT': (f'shoulder_{s}', f'{s}_arm_JNT') for s in SIDES}   # pivot = SM2 joint + DoW4 (pauldron - arm)
HEIGHT_PAIRS = [('CENTRE', 'Hip_JNT'), ('BACKup', 'spline03_JNT'), ('HEAD', 'head_JNT'), ('ARM1L', 'L_arm_JNT'), ('ARM1R', 'R_arm_JNT')]
BLACK = np.array([0.105, 0.105, 0.115]); GOLD = np.array([0.80, 0.64, 0.28])


# ---- 12-10: UA / DoW2 daemons use the 3ds Max Biped skeleton ('bip01 l upperarm' ...). DoW4 target bones are found by role so
# the same code fits the Space Marine rig and the Ork rigs the daemon units stand on (names read from the reference skin).
ROLE_CANDIDATES = {
    'hip': ['Hip_JNT', 'hip_JNT', 'Pelvis_JNT', 'pelvis_JNT', 'Hips_JNT', 'root_JNT'],
    'sp1': ['spline01_JNT', 'spine01_JNT', 'Spine1_JNT', 'spine1_JNT', 'torso_JNT'],
    'sp2': ['spline02_JNT', 'spine02_JNT', 'Spine2_JNT', 'spine2_JNT'],
    'sp3': ['spline03_JNT', 'spine03_JNT', 'Spine3_JNT', 'spine3_JNT', 'chest_JNT', 'torso_JNT'],
    'head': ['head_JNT', 'Head_JNT'],
    'arm': ['{s}_arm_JNT', '{s}_upperarm_JNT', '{s}_shoulder_JNT'],
    'elbow': ['{s}_elbow_JNT', '{s}_forearm_JNT'],
    'hand': ['{s}_hand_JNT', '{s}_wrist_JNT', '{s}_weapon_JNT'],
    'leg': ['{s}_leg_JNT', '{s}_thigh_JNT', '{s}_hip_JNT'],
    'knee': ['{s}_knee_JNT', '{s}_shin_JNT'],
    'ankle': ['{s}_ankle_JNT', '{s}_foot_JNT'],
    'toe': ['{s}_toe_JNT', '{s}_ball_JNT', '{s}_toe_f_JNT'],
}


def role(dn, r, side=''):
    for c in ROLE_CANDIDATES[r]:
        n = c.format(s=side)
        if n in dn: return n
        for d in dn:
            if d.lower() == n.lower(): return d
    return None


def biped_tables(names, p_u, dn, legs_ride_hip=False, plantigrade=False):
    """MAP, CHAINS, PRIMARY, HEIGHT_PAIRS for a Biped source. Daemons keep their own posture: only the arms (and plantigrade
    legs) are re-posed to the DoW4 rest directions; spine, digitigrade legs, tails, wings and extra arms keep UA's shape and
    ride their nearest mapped ancestor."""
    idx = {n: i for i, n in enumerate(names)}
    has = lambda n: n in idx
    R = {k: role(dn, k) for k in ('hip', 'sp1', 'sp2', 'sp3', 'head')}
    missing = [k for k, v in R.items() if v is None and k != 'sp2']
    if missing: raise SystemExit(f'reference rig lacks {missing}; bones: {dn}')
    spines = [n for n in ('bip01 spine', 'bip01 spine1', 'bip01 spine2', 'bip01 spine3') if has(n)]
    m = {'skeleton_root': R['hip'], 'bip01': R['hip'], 'bip01 pelvis': R['hip'], 'bip01 footsteps': R['hip']}
    prim = {R['hip']: 'bip01 pelvis' if has('bip01 pelvis') else 'bip01'}
    if len(spines) >= 3 and R['sp2']:
        m.update({spines[0]: R['sp1'], spines[1]: R['sp2']}); m.update({x: R['sp3'] for x in spines[2:]})
        prim.update({R['sp1']: spines[0], R['sp2']: spines[1], R['sp3']: spines[2]})
    elif len(spines) >= 2:
        m.update({spines[0]: R['sp1']}); m.update({x: R['sp3'] for x in spines[1:]})
        prim.update({R['sp1']: spines[0], R['sp3']: spines[1]})
    elif spines:
        m[spines[0]] = R['sp3']; prim[R['sp3']] = spines[0]
    top = spines[-1] if spines else 'bip01 pelvis'
    if has('bip01 neck'): m['bip01 neck'] = R['sp3']
    if has('bip01 head'): m['bip01 head'] = R['head']; prim[R['head']] = 'bip01 head'
    chains = []
    pel_h = p_u[idx['bip01 pelvis']][1] if has('bip01 pelvis') else 1.0
    digi = {}
    for side, s in (('L', 'l'), ('R', 'r')):
        A = {k: role(dn, k, side) for k in ('arm', 'elbow', 'hand', 'leg', 'knee', 'ankle', 'toe')}
        b = lambda part: f'bip01 {s} {part}'
        if has(b('clavicle')): m[b('clavicle')] = R['sp3']
        for src, dst in (('upperarm', 'arm'), ('forearm', 'elbow'), ('hand', 'hand'), ('thigh', 'leg'), ('calf', 'knee'), ('foot', 'ankle'), ('toe0', 'toe')):
            if legs_ride_hip and src in ('thigh', 'calf', 'foot', 'toe0'):
                if has(b(src)): m[b(src)] = R['hip']          # disc riders: legs (and what stands on them) ride the hips rigidly
                continue
            if has(b(src)) and A[dst]: m[b(src)] = A[dst]; prim[A[dst]] = b(src)
        for w in ('weapon', 'weapons'):
            if has(b(w)) and A['hand']: m[b(w)] = A['hand']        # UA swords ride the hand (they are part of the body mesh)
        if all(has(b(x)) for x in ('upperarm', 'forearm', 'hand')) and all(A[x] for x in ('arm', 'elbow', 'hand')):
            chains += [(b('upperarm'), b('forearm'), A['arm'], A['elbow']), (b('forearm'), b('hand'), A['elbow'], A['hand'])]
        # digitigrade (daemon) legs: the Biped 'foot' joint is the hock, high above the ground -> keep UA's leg shape
        # both legs are judged together (the UA Undivided Prince stands mid-stride: one hock low, one high -> a torn shin)
        digi[side] = any(has(f'bip01 {q} foot') and p_u[idx[f'bip01 {q} foot']][1] > 0.15 * pel_h for q in ('l', 'r'))
        if plantigrade:                     # 12-10: Gladius Terminator boots put the foot joint above the 0.15 x pelvis rule
            digi[side] = False
        if legs_ride_hip:
            digi[side] = False
            continue
        if digi[side] and A['knee'] and A['ankle'] and has(b('toe0')):
            m[b('foot')] = A['knee']; m[b('toe0')] = A['ankle']; prim[A['ankle']] = b('toe0'); prim.pop(A['toe'], None)
        if not digi[side] and all(has(b(x)) for x in ('thigh', 'calf', 'foot')) and all(A[x] for x in ('leg', 'knee', 'ankle')):
            chains += [(b('thigh'), b('calf'), A['leg'], A['knee']), (b('calf'), b('foot'), A['knee'], A['ankle'])]
            if has(b('toe0')) and A['toe']: chains.append((b('foot'), b('toe0'), A['ankle'], A['toe']))
    hp = [(prim[R['hip']], R['hip']), (top, R['sp3'])]
    if has('bip01 head'): hp.append(('bip01 head', R['head']))
    for side, s in (('L', 'l'), ('R', 'r')):
        a_ = role(dn, 'arm', side)
        if has(f'bip01 {s} upperarm') and a_: hp.append((f'bip01 {s} upperarm', a_))
    # bone-fit segments: DoW4 bone -> (DoW4 child, UA end joint): the UA segment from the bone's primary joint to the end joint is
    # rotated and stretched along its axis onto the DoW4 segment, so every primary joint lands on its DoW4 joint (no gaps)
    seg = {}
    def add(d, dc):
        if d and dc and d in prim and dc in prim: seg[d] = (dc, prim[dc])
    if R['sp2'] and prim.get(R['sp2']): add(R['sp1'], R['sp2']); add(R['sp2'], R['sp3'])
    else: add(R['sp1'], R['sp3'])
    add(R['sp3'], R['head'])
    for side, s in (('L', 'l'), ('R', 'r')):
        A = {k: role(dn, k, side) for k in ('arm', 'elbow', 'hand', 'leg', 'knee', 'ankle', 'toe')}
        add(A['arm'], A['elbow']); add(A['elbow'], A['hand'])
        if legs_ride_hip: continue
        add(A['leg'], A['knee'])
        if digi[side]:
            if A['knee'] in prim and A['ankle'] in prim: seg[A['knee']] = (A['ankle'], prim[A['ankle']])   # calf+foot onto the shin
        else:
            add(A['knee'], A['ankle']); add(A['ankle'], A['toe'])
    print('biped: spines', spines, '| digitigrade legs', digi, '|', len(chains), 're-posed chains,', len(seg), 'fitted segments')
    return m, chains, prim, hp, seg


PAULDRON_FOLLOW = 0.6


def partial_rot(Ra, Rb, f):
    """rotation f of the way from Ra to Rb (axis-angle on the difference)"""
    D = Rb @ Ra.T
    ang = np.arccos(np.clip((np.trace(D) - 1) / 2, -1, 1))
    if ang < 1e-6: return Ra
    ax = np.array([D[2, 1] - D[1, 2], D[0, 2] - D[2, 0], D[1, 0] - D[0, 1]]) / (2 * np.sin(ang))
    K = np.array([[0, -ax[2], ax[1]], [ax[2], 0, -ax[0]], [-ax[1], ax[0], 0]])
    Rf = np.eye(3) + np.sin(f * ang) * K + (1 - np.cos(f * ang)) * K @ K
    return Rf @ Ra


def rot_between(a, b):
    a = a / (np.linalg.norm(a) + 1e-12); b = b / (np.linalg.norm(b) + 1e-12)
    v = np.cross(a, b); c = float(np.dot(a, b))
    if c < -0.999999:
        axis = np.cross(a, [1, 0, 0]);
        if np.linalg.norm(axis) < 1e-6: axis = np.cross(a, [0, 1, 0])
        axis /= np.linalg.norm(axis); return 2 * np.outer(axis, axis) - np.eye(3)
    vx = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + vx + vx @ vx / (1 + c)


def chain_w(a_pos, hj, harc):
    """weights for a point a_pos (m) along a host joint chain: full weight on a bone at its segment's middle, 50/50 at each joint,
    so a coil bends smoothly instead of kinking at the joints"""
    if a_pos <= 0.0: return [(hj[0], 1.0)]
    if a_pos >= harc[-1]: return [(hj[-1], 1.0)]
    i = max(k for k in range(len(hj) - 1) if harc[k] <= a_pos)
    f = (a_pos - harc[i]) / max(harc[i + 1] - harc[i], 1e-9)
    if f < 0.5:
        return [(hj[0], 1.0)] if i == 0 else [(hj[i - 1], 0.5 - f), (hj[i], 0.5 + f)]
    return [(hj[i], 1.5 - f), (hj[i + 1], f - 0.5)]


def serpent_fit(names, parent, p_u, P_d, s, tail_end, torso='upright'):
    """12-10 evening (HIS RULE: snake bodies on the Necron Wraith skeleton; T65 restored its hidden 45-bone rig).
    The Wraith's bind pose lies flat: root > body_01 > body_02 > tail_01 > 11 tail points straight back along -Z, neck > head
    forward, claws forward-out; its animations rear it up. Each donor chain is laid along a host chain by arc length: every donor
    joint sits ON the host polyline and its segment is rotated + stretched onto the next mapped point, so the shape is continuous.
    Upright donor (head up, tail down) -> flat host is one 90-degree turn about X, which the rear-up animation turns back."""
    idx = {n: i for i, n in enumerate(names)}
    if 'zerkhub01' not in idx:
        raise SystemExit('serpent: only the UA Herald of Slaanesh rig (zerk* joints) is mapped so far')
    def path_between(a_, b_):
        out = [idx[b_]]
        while out[-1] != idx[a_]:
            out.append(parent[out[-1]])
        return out[::-1]
    host_tail = ['root_JNT', 'body_01_JNT', 'body_02_JNT'] + [f'tail_secondary_cv_{k:02d}_loc_JNT' for k in range(1, 12)]
    if tail_end not in host_tail:
        raise SystemExit('serpent: --serpent-tail-end must be root/body_0x/tail_secondary_cv_xx_loc_JNT')
    host_tail = host_tail[:host_tail.index(tail_end) + 1]   # tail_01 sits 3 cm from cv_01: skipped (no 3 cm segment)
    # (donor start, donor end, host polyline, weights: start / middle / end; None keeps what an earlier chain set)
    MAPS = [('zerkhub01', 'zerktail14', host_tail, (None, 'chain', 'chain')),
            ('zerkhub01', 'zerkhub02', ['root_JNT', 'neck_JNT'], ('root_JNT', 'root_JNT', 'root_JNT')),
            ('zerkhub02', 'zerkhub03', ['neck_JNT', 'head_JNT'], (None, 'neck_JNT', 'head_JNT')),
            ('zerklarm1', 'zerklarmpalm', ['L_claw_01_JNT', 'L_claw_02_JNT'], ('L_claw_01_JNT', 'L_claw_01_JNT', 'L_claw_02_JNT')),
            ('zerkrarm1', 'zerkrarmpalm', ['R_claw_01_JNT', 'R_claw_02_JNT'], ('R_claw_01_JNT', 'R_claw_01_JNT', 'R_claw_02_JNT'))]
    pnew, Lmap, Racc, tw = {}, {}, {}, {}
    report = []
    if torso == 'upright':
        # T65 live pose (tools/pose_preview.py): the Wraith does NOT rear up - root/neck/head/claws stay level ~4.7 m up and only
        # the tail drops to the ground. Laid along root>neck>head the torso lay flat, face down. So the upper body stands upright
        # and rigid on root_JNT (arms + head too: the claw pivots sit ~0.8 m from the donor shoulders and would tear the arms
        # loose), and only the snake tail follows the body/tail chain.
        tail_sub, stack = set(), [idx['zerkspinebspine1']]
        kids = {}
        for c_, p_ in parent.items(): kids.setdefault(p_, []).append(c_)
        while stack:
            q = stack.pop(); tail_sub.add(q); stack.extend(kids.get(q, []))
        h0 = idx['zerkhub01']
        for i in range(len(names)):
            if i in tail_sub: continue
            pnew[i] = P_d['root_JNT'] + s * (p_u[i] - p_u[h0]); Racc[i] = np.eye(3); Lmap[i] = np.eye(3); tw[i] = [('root_JNT', 1.0)]
        MAPS = MAPS[:1]
        report.append('upper body upright + rigid on root_JNT')
    for d0, d1, hp, (w0, wm, we) in MAPS:
        dp = path_between(d0, d1)
        H = np.array([P_d[h] for h in hp], np.float64)
        hseg = np.linalg.norm(np.diff(H, axis=0), axis=1); harc = np.r_[0.0, np.cumsum(hseg)]
        dpos = np.array([s * p_u[i] for i in dp])
        dseg = np.linalg.norm(np.diff(dpos, axis=0), axis=1); darc = np.r_[0.0, np.cumsum(dseg)]
        k_all = harc[-1] / max(darc[-1], 1e-9)
        def h_at(a_):
            a_ = min(max(a_, 0.0), harc[-1])
            k = min(int(np.searchsorted(harc, a_, side='right')) - 1, len(hp) - 2)
            f = (a_ - harc[k]) / max(hseg[k], 1e-9)
            return H[k] + f * (H[k + 1] - H[k])
        apos = darc * k_all
        hpos = [h_at(x) for x in apos]
        Rm, Lm = {}, {}
        for m in range(len(dp) - 1):
            if dseg[m] < 1e-6: continue
            u = dpos[m + 1] - dpos[m]; tv = hpos[m + 1] - hpos[m]
            Rr = rot_between(u, tv); kk = np.linalg.norm(tv) / np.linalg.norm(u); ah = u / np.linalg.norm(u)
            Rm[m] = Rr; Lm[m] = Rr @ (np.eye(3) + (kk - 1.0) * np.outer(ah, ah))
        for m, i in enumerate(dp):
            if m == 0 and w0 is None and i in pnew: continue
            if m in Rm: R_, L_ = Rm[m], Lm[m]
            else:                                   # zero-length segment -> the next real one; the chain end -> the last (no stretch)
                nxt = [q for q in sorted(Rm) if q > m]; prv = [q for q in sorted(Rm) if q < m]
                R_ = Rm[nxt[0]] if nxt else Rm[prv[-1]]; L_ = Lm[nxt[0]] if nxt else Rm[prv[-1]]
            pnew[i] = hpos[m]; Racc[i] = R_; Lmap[i] = L_
            rule = w0 if m == 0 else (we if m == len(dp) - 1 else wm)
            if rule == 'chain': tw[i] = chain_w(apos[m], hp, harc)
            elif rule is not None: tw[i] = [(rule, 1.0)]
        report.append(f'{d0}..{d1} -> {hp[0]}..{hp[-1]} x{k_all:.2f}')
    # everything else rides its parent (side tails, mouths, horns, shoulder spikes)
    order, seen = [], set()
    def visit(i):
        if i in seen: return
        if i in parent: visit(parent[i])
        seen.add(i); order.append(i)
    for i in range(len(names)): visit(i)
    for i in order:
        if i in pnew: continue
        par = parent.get(i)
        if par is None:
            pnew[i] = s * p_u[i]; Racc[i] = np.eye(3); Lmap[i] = np.eye(3); tw[i] = [('root_JNT', 1.0)]; continue
        pnew[i] = pnew[par] + Lmap[par] @ (s * (p_u[i] - p_u[par])); Racc[i] = Racc[par]; Lmap[i] = Racc[par]; tw[i] = tw[par]
    print('serpent: ' + '; '.join(report))
    return pnew, Lmap, Racc, [tw[i] for i in range(len(names))]


# 12-10 batch 2: four-legged donors on the Ork Squighog's squig (178 bones restored with deopt, T71): spine_01..03 + head,
# front legs shoulder > arm > elbow > wrist, back legs leg > knee > ankle > toe, tail_01..02; the Ork rider + gretchin get nothing.
# (donor start, donor end, host polyline, weights start / middle / end; 'chain' = blended along the host chain; None = keep)
QUAD_PRESETS = {
    'dt_hound_squig': {                     # Darktide chaos_hound (Mixamo-style j_* names, bind pose UPRIGHT) -> Squighog
        'maps': [('j_hips', 'j_spine2', ['spine_01_JNT', 'spine_02_JNT', 'spine_03_JNT'], ('hip_JNT', 'chain', 'chain')),
                 ('j_spine2', 'j_head', ['spine_03_JNT', 'head_JNT'], (None, 'chain', 'head_JNT')),
                 ('j_leftshoulder', 'j_lefthand', ['L_shoulder_JNT', 'L_arm_JNT', 'L_elbow_JNT', 'L_wrist_JNT'], ('chain', 'chain', 'chain')),
                 ('j_rightshoulder', 'j_righthand', ['R_shoulder_JNT', 'R_arm_JNT', 'R_elbow_JNT', 'R_wrist_JNT'], ('chain', 'chain', 'chain')),
                 ('j_leftupleg', 'j_lefttoebase', ['L_leg_JNT', 'L_knee_JNT', 'L_ankle_JNT', 'L_toe_JNT'], ('chain', 'chain', 'chain')),
                 ('j_rightupleg', 'j_righttoebase', ['R_leg_JNT', 'R_knee_JNT', 'R_ankle_JNT', 'R_toe_JNT'], ('chain', 'chain', 'chain')),
                 ('j_tail1', 'j_tail3', ['tail_01_JNT', 'tail_02_JNT'], ('chain', 'chain', 'chain'))],
        'fallback': 'hip_JNT'},
    # Gladius Defiler (flat bones under the armature; fork's chain notes 12-10) -> AdMech Dunecrawler (T72: takes bodies).
    # Middle legs -> Dunecrawler FRONT legs, rear legs -> BACK legs (fork's suggestion); plain name = right, (mirrored) = left.
    'gl_defiler_dunecrawler': {
        'maps': [(['Bone001', 'Bone002', 'Bone003'], None, ['R_F_leg_01_JNT', 'R_F_leg_02_JNT', 'R_F_leg_03_JNT', 'R_F_leg_end_JNT'], ('chain', 'chain', 'chain')),
                 (['Bone001(mirrored)', 'Bone002(mirrored)', 'Bone003(mirrored)'], None, ['L_F_leg_01_JNT', 'L_F_leg_02_JNT', 'L_F_leg_03_JNT', 'L_F_leg_end_JNT'], ('chain', 'chain', 'chain')),
                 (['Bone004', 'Bone006', 'Bone005'], None, ['R_B_leg_01_JNT', 'R_B_leg_02_JNT', 'R_B_leg_03_JNT', 'R_B_leg_end_JNT'], ('chain', 'chain', 'chain')),
                 (['Bone004(mirrored)', 'Bone006(mirrored)', 'Bone005(mirrored)'], None, ['L_B_leg_01_JNT', 'L_B_leg_02_JNT', 'L_B_leg_03_JNT', 'L_B_leg_end_JNT'], ('chain', 'chain', 'chain'))],
        # hull + claws keep the Defiler's own proportions, aligned so its leg roots sit on the Dunecrawler's leg roots
        'anchor': (['Bone001', 'Bone001(mirrored)', 'Bone004', 'Bone004(mirrored)'], ['R_F_leg_01_JNT', 'L_F_leg_01_JNT', 'R_B_leg_01_JNT', 'L_B_leg_01_JNT']),
        # upper body (battle cannon, head, lascannon, havoc launcher) on the Dunecrawler turret: it turns to aim
        'weights': {'Bone013': 'body_JNT', 'Bone014': 'body_JNT', 'Bone015': 'body_JNT', 'Bone016': 'body_JNT'},
        'fallback': 'hip_JNT'},
    # Gladius Greater Brass Scorpion (flat bones; 2-joint legs: hip > knee, then straight down): front + rear legs -> Dunecrawler
    # legs, each extended by the donor's ground tip ('tip', raw glTF xyz) onto the host leg + a point on the ground under its end.
    # Middle legs, claws, cannon, tail and stinger ride the hull. _L = +X in Gladius = left.
    'gl_brass_scorpion_dunecrawler': {
        'maps': [(['Leg1-1_R', 'Leg1-2_R', ('tip', -42, 1, 16)], None, ['R_F_leg_01_JNT', 'R_F_leg_02_JNT', 'R_F_leg_03_JNT', 'R_F_leg_end_JNT', ('ground', 'R_F_leg_end_JNT')], ('chain', 'chain', 'chain')),
                 (['Leg1-1_L', 'Leg1-2_L', ('tip', 42, 1, 16)], None, ['L_F_leg_01_JNT', 'L_F_leg_02_JNT', 'L_F_leg_03_JNT', 'L_F_leg_end_JNT', ('ground', 'L_F_leg_end_JNT')], ('chain', 'chain', 'chain')),
                 (['Leg3-1_R', 'Leg3-2_R', ('tip', -22, 1, -52)], None, ['R_B_leg_01_JNT', 'R_B_leg_02_JNT', 'R_B_leg_03_JNT', 'R_B_leg_end_JNT', ('ground', 'R_B_leg_end_JNT')], ('chain', 'chain', 'chain')),
                 (['Leg3-1_L', 'Leg3-2_L', ('tip', 22, 1, -52)], None, ['L_B_leg_01_JNT', 'L_B_leg_02_JNT', 'L_B_leg_03_JNT', 'L_B_leg_end_JNT', ('ground', 'L_B_leg_end_JNT')], ('chain', 'chain', 'chain'))],
        'anchor': (['Leg1-1_R', 'Leg1-1_L', 'Leg3-1_R', 'Leg3-1_L'], ['R_F_leg_01_JNT', 'L_F_leg_01_JNT', 'R_B_leg_01_JNT', 'L_B_leg_01_JNT']),
        'weights': {},
        'fallback': 'hip_JNT'},
    # SM2 Heldrake on the Ork Deffkopta (T71: 96 bones; root_JNT = the kopta body that banks and bobs in flight): rigid, no
    # chains - the whole dragon rides root_JNT, CENTRE on the body, lifted so the drooping wingtips clear the ground
    # step 0.2 (plan 12-10): UA Fiend of Slaanesh (3ds Max CAT 'shek*', l/r = sides; fork's chains) -> Squighog. Front legs off the front
    # hub, hind legs off the rear hub, hoof weighted to the hock -> ground tips; the upright torso + head lie along the squig neck
    # (head hub on the squig head); tail, pincer arms, horns and jaw ride their parents.
    'ua_fiend_squig': {
        'maps': [(['shekpelvis', 'shekspine', 'shekpelvis01'], None, ['spine_01_JNT', 'spine_02_JNT', 'spine_03_JNT'], ('hip_JNT', 'chain', 'chain')),
                 (['shekpelvis01', 'shekspineshekspine1', 'shekspine2', 'shekspine3', 'shekspine4', 'shekpelvis02', 'shekspine(2)', 'shekpelvis03'], None,
                  ['spine_03_JNT', 'head_JNT'], (None, 'chain', 'head_JNT')),
                 (['shekrleg1', 'shekrleg2', 'shekrlegankle', ('tip', -0.32, -0.03, 0.52)], None, ['R_shoulder_JNT', 'R_arm_JNT', 'R_elbow_JNT', 'R_wrist_JNT', ('ground', 'R_wrist_JNT')], ('chain', 'chain', 'chain')),
                 (['sheklleg1', 'sheklleg2', 'shekllegankle', ('tip', 0.50, -0.03, 1.09)], None, ['L_shoulder_JNT', 'L_arm_JNT', 'L_elbow_JNT', 'L_wrist_JNT', ('ground', 'L_wrist_JNT')], ('chain', 'chain', 'chain')),
                 (['shekrleg1(2)', 'shekrleg2(2)', 'shekrlegankle(2)', ('tip', -0.32, -0.02, -0.95)], None, ['R_leg_JNT', 'R_knee_JNT', 'R_ankle_JNT', 'R_toe_JNT', ('ground', 'R_toe_JNT')], ('chain', 'chain', 'chain')),
                 (['sheklleg1(2)', 'sheklleg2(2)', 'shekllegankle(2)', ('tip', 0.61, -0.01, -0.54)], None, ['L_leg_JNT', 'L_knee_JNT', 'L_ankle_JNT', 'L_toe_JNT', ('ground', 'L_toe_JNT')], ('chain', 'chain', 'chain'))],
        'fallback': 'hip_JNT'},
    # step 0.2: UA Juggernaut of Khorne, beast only (Biped 'bip02 ...'; fork split off the Bloodletter rider) -> Squighog
    'ua_juggernaut_squig': {
        'maps': [(['bip02 pelvis', 'bip02 spine', 'bip02 spine1'], None, ['spine_01_JNT', 'spine_02_JNT', 'spine_03_JNT'], ('hip_JNT', 'chain', 'chain')),
                 (['bip02 spine1', 'bip02 neck', 'bip02 head'], None, ['spine_03_JNT', 'head_JNT'], (None, 'chain', 'head_JNT')),
                 (['bip02 l clavicle', 'bip02 l upperarm', 'bip02 l forearm', 'bip02 l hand', 'bip02 l finger0', ('tip', 0.81, 0.0, 1.46)], None,
                  ['L_shoulder_JNT', 'L_arm_JNT', 'L_elbow_JNT', 'L_wrist_JNT', ('ground', 'L_wrist_JNT')], ('chain', 'chain', 'chain')),
                 (['bip02 r clavicle', 'bip02 r upperarm', 'bip02 r forearm', 'bip02 r hand', 'bip02 r finger0', ('tip', -0.81, 0.0, 1.46)], None,
                  ['R_shoulder_JNT', 'R_arm_JNT', 'R_elbow_JNT', 'R_wrist_JNT', ('ground', 'R_wrist_JNT')], ('chain', 'chain', 'chain')),
                 (['bip02 l thigh', 'bip02 l calf', 'bip02 l foot', 'bip02 l toe0', ('tip', 0.55, 0.0, -1.40)], None,
                  ['L_leg_JNT', 'L_knee_JNT', 'L_ankle_JNT', 'L_toe_JNT', ('ground', 'L_toe_JNT')], ('chain', 'chain', 'chain')),
                 (['bip02 r thigh', 'bip02 r calf', 'bip02 r foot', 'bip02 r toe0', ('tip', -0.55, 0.0, -1.40)], None,
                  ['R_leg_JNT', 'R_knee_JNT', 'R_ankle_JNT', 'R_toe_JNT', ('ground', 'R_toe_JNT')], ('chain', 'chain', 'chain'))],
        'fallback': 'hip_JNT'},
    'sm2_heldrake_deffkopta': {'maps': [], 'anchor': (['CENTRE'], ['root_JNT']), 'weights': {}, 'fallback': 'root_JNT', 'lift': 0.5,
                               # T79: SM2's rest pose sweeps the wings ~34 deg down (curtains seen from the RTS camera) -> lift
                               # each wing 30 deg about the forward axis at its clavicle (R = +X in Unity space)
                               'repose': {'R_clawicle': ('z', 30.0), 'L_clawicle': ('z', -30.0)}},
    # 12-12 plan step 3.1: the Gladius Space Marine Thunderhawk Gunship (a Chaos Thunderhawk is a corrupted one) rigid on the Deffkopta
    'gl_thunderhawk_deffkopta': {'maps': [], 'anchor': (['Hull_Master'], ['root_JNT']), 'weights': {}, 'fallback': 'root_JNT', 'lift': 0.5},
    # 12-12 plan step 3.1: UA / Soulstorm flyer bodies (no modern donor) rigid on the Deffkopta
    'ua_hell_talon_deffkopta': {'maps': [], 'anchor': (['htalon_root'], ['root_JNT']), 'weights': {}, 'fallback': 'root_JNT', 'lift': 0.5},
    # T207 probe (CB-057): the same rigid fit on pilot_root_JNT, a body-following bone with no Deffkopta chassis geometry
    'ua_hell_talon_deffkopta_pr': {'maps': [], 'anchor': (['htalon_root'], ['pilot_root_JNT']), 'weights': {}, 'fallback': 'pilot_root_JNT', 'lift': 0.5},
    # 12-12 CB-056: the Screamer's side fins onto the pilot arm bones (fin 01 -> shoulder, 02-03 -> elbow; 'bone_eft_fin_03' is UA's own typo) for WingFlap
    'ua_screamer_deffkopta': {'maps': [], 'anchor': (['bone_body'], ['root_JNT']), 'weights': {}, 'fallback': 'root_JNT', 'lift': 0.5},   # 12-12 22:1x fin weights reverted (tent fold, CB-056)
    'ua_blight_drone_deffkopta': {'maps': [], 'anchor': (['tank_master'], ['root_JNT']), 'weights': {}, 'fallback': 'root_JNT', 'lift': 0.5},
    # 12-12 CB-056 (his rule 'stiff parts = his reports'): the Fury's bat-wing bones onto the hidden Deffkopta pilot's arm bones (upper arm 1-2 ->
    # shoulder, bone 3 + the finger fan 4-7 -> elbow); tools\wing_pivots.py then sets those binds to the wing pivots for the helpers' WingFlap
    'ua_fury_deffkopta': {'maps': [], 'anchor': (['bip01 pelvis'], ['root_JNT']), 'weights': {'bloodthirster_bone_1_wing_l': 'pilot_L_shoulder_JNT', 'bloodthirster_bone_2_wing_l': 'pilot_L_shoulder_JNT', 'bloodthirster_bone_3_wing_l': 'pilot_L_elbow_JNT', 'bloodthirster_bone_4_wing_l': 'pilot_L_elbow_JNT', 'bloodthirster_bone_5_wing_l': 'pilot_L_elbow_JNT', 'bloodthirster_bone_6_wing_l': 'pilot_L_elbow_JNT', 'bloodthirster_bone_7_wing_l': 'pilot_L_elbow_JNT', 'bloodthirster_bone_1_wing_r': 'pilot_R_shoulder_JNT', 'bloodthirster_bone_2_wing_r': 'pilot_R_shoulder_JNT', 'bloodthirster_bone_3_wing_r': 'pilot_R_elbow_JNT', 'bloodthirster_bone_4_wing_r': 'pilot_R_elbow_JNT', 'bloodthirster_bone_5_wing_r': 'pilot_R_elbow_JNT', 'bloodthirster_bone_6_wing_r': 'pilot_R_elbow_JNT', 'bloodthirster_bone_7_wing_r': 'pilot_R_elbow_JNT'}, 'weights_children': True, 'fallback': 'root_JNT', 'lift': 0.5},
    # 12-12 plan step 3.2: UA Flamer of Tzeentch rigid on the Ork Shoota Boy's restored hip (73 bones, T214 deopt): its base column on
    # Hip_JNT, lowered so UA's own 0.18-unit hover stays (scale 1.505 = UA vis_scale 1.3 x UA->DoW4 marine 1.157)
    # 12-12 plan step 3.4: Gladius hulls rigid on the DoW4 tank hosts (T227 dumps); the turret rides the host turret bone (it still traverses);
    # 'lift' puts the tracks on the ground (host roots hover: Repulsor 2.66 m), 'shift' centres the hull on the unit (root z offsets)
    'gl_rhino_repulsor': {'maps': [], 'anchor': (['Bone001'], ['root_JNT']), 'weights': {}, 'fallback': 'root_JNT', 'lift': -1.10},
    'gl_landraider_repulsor': {'maps': [], 'anchor': (['Hull'], ['root_JNT']), 'fallback': 'root_JNT', 'lift': -1.03,
                               'weights': {'turret.L': 'L_stormbolters_hori_JNT', 'turret.R': 'R_stormbolters_hori_JNT'}},
    'gl_predator_gladiator': {'maps': [], 'anchor': (['Hull'], ['root_JNT']), 'fallback': 'root_JNT', 'lift': 0.365, 'shift': (0.0, 0.0, 1.76),
                              'weights': {'Turret': 'turret_JNT', '.BarrelAttachment': 'turret_JNT'}},
    'gl_vindicator_gladiator': {'maps': [], 'anchor': (['Hull'], ['root_JNT']), 'weights': {}, 'fallback': 'root_JNT', 'lift': 0.217, 'shift': (0.0, 0.0, 1.76)},
    'gl_baneblade_rogaldorn': {'maps': [], 'anchor': (['Hull'], ['root_JNT']), 'fallback': 'root_JNT', 'lift': 0.405, 'shift': (0.0, 0.0, 0.33),
                               'weights': {'Turret': 'turret_JNT'}},
    # 12-12 plan step 3.4: the SM2 Helbrute on the DoW4 Dreadnought (T227: hip 2.8 m, two-leg chains, arms): legs chain-fitted, the upper body
    # (BACKup and below) on body_JNT so it turns to aim, the hammer arm (L) on the host left arm, the jaw-claw arm (R) on the host right arm
    'sm2_hellbrute_dread': {
        'maps': [(['LEG1L', 'LEG2L', 'FOOT1L_front_side'], None, ['L_leg_JNT', 'L_lower_leg_JNT', 'L_foot_JNT', 'L_toe_front_JNT'], ('chain', 'chain', 'chain')),
                 (['LEG1R', 'LEG2R', 'FOOT1R_front_side'], None, ['R_leg_JNT', 'R_lower_leg_JNT', 'R_foot_JNT', 'R_toe_front_JNT'], ('chain', 'chain', 'chain'))],
        'anchor': (['LEG1L', 'LEG1R'], ['L_leg_JNT', 'R_leg_JNT']),
        'weights': {'BACKup': 'body_JNT', 'ARM1L': 'upperarm_XY_JNT', 'ARMupL': 'upperarm_XY_JNT', 'ARM2L': 'L_lowerarm_JNT', 'HUMMER_ADD': 'L_lowerarm_JNT',
                    'ARM1R': 'R_arm_JNT', 'ARMupR': 'R_arm_JNT', 'ARM2R': 'R_lower_arm_JNT'},
        'fallback': 'hip_JNT'},
    'ua_flamer_shoota': {'maps': [], 'anchor': (['spine04'], ['Hip_JNT']), 'weights': {}, 'fallback': 'Hip_JNT', 'lift': -0.50},
    # 12-12 plan step 3.2: UA Nurgling rigid on the Necron Scarab swarm's centre crawler (body_JNT, 22 bones, T215b deopt; the 6 ring
    # scarabs vanish with the stock body): one Nurgling per squad member, feet on the ground, its T-pose arms lowered 75 deg
    # (scale 0.926 = UA vis_scale 0.8 x UA->DoW4 marine 1.157)
    'ua_nurgling_scarab': {'maps': [], 'anchor': (['bip01'], ['root_JNT']), 'weights': {}, 'fallback': 'root_JNT', 'lift': 0.478,   # T216: body_JNT sat ~1 m off the unit's ring
                           'repose': {'bip01 l upperarm': ('z', 75.0), 'bip01 r upperarm': ('z', -75.0)}},
    # 12-12 bug window after 3.2, CB-057 route (b): the Scarab swarm's skeleton sits ~1.5 m off its own selection ring (T216 / T217, both anchors), so
    # the Nurglings move to the Assault Intercessor (centred like all infantry); the same rigid UA body at UA size on its Hip_JNT (1.349 m)
    'ua_nurgling_sm': {'maps': [], 'anchor': (['bip01'], ['Hip_JNT']), 'weights': {}, 'fallback': 'Hip_JNT', 'lift': -0.871,
                       'repose': {'bip01 l upperarm': ('z', 75.0), 'bip01 r upperarm': ('z', -75.0)}},   # host frame: donor X mirrored (T-pose arms went up at -/+)
}


def quad_fit(names, parent, p_u, P_d, s, preset):
    """Lay every donor chain along its host chain by arc length (the serpent fit's core, no upright torso): each donor joint
    sits ON the host polyline, its segment rotated + stretched onto the next mapped point; an upright bind pose (Darktide
    hound) is tipped onto all fours by these per-segment turns. Joints off the chains ride their parent."""
    idx = {n: i for i, n in enumerate(names)}
    P = QUAD_PRESETS[preset]
    def path_between(a_, b_):
        out = [idx[b_]]
        while out[-1] != idx[a_]:
            out.append(parent[out[-1]])
        return out[::-1]
    pnew, Lmap, Racc, tw, report = {}, {}, {}, {}, []
    off = np.zeros(3)
    if 'anchor' in P:                       # flat rigs: off-chain parts keep the donor's proportions, moved onto the host
        da, ha = P['anchor']
        off = np.mean([P_d[h] for h in ha], axis=0) - np.mean([s * p_u[idx[d]] for d in da], axis=0)
        off = off + np.array([0.0, P.get('lift', 0.0), 0.0])
        off = off + np.array(P.get('shift', (0.0, 0.0, 0.0)), float)   # 12-12 step 3.4: hosts whose root sits off the unit centre (Gladiator: 1.76 m back)
    for d0, d1, hp, (w0, wm, we) in P['maps']:
        if isinstance(d0, (list, tuple)):      # explicit list = flat rig; ('tip', x, y, z) = a virtual end in raw glTF units
            dp = [idx[x] if not isinstance(x, tuple) else None for x in d0]
            dpts = [p_u[idx[x]] if not isinstance(x, tuple) else np.array([-x[1], x[2], x[3]], np.float64) for x in d0]
        else:
            dp = path_between(d0, d1); dpts = [p_u[i] for i in dp]
        hnames = [h if not isinstance(h, tuple) else h[1] for h in hp]     # ('ground', joint) = the point under that joint
        H = np.array([P_d[h] if not isinstance(h, tuple) else np.array([P_d[h[1]][0], 0.0, P_d[h[1]][2]]) for h in hp], np.float64)
        hseg = np.linalg.norm(np.diff(H, axis=0), axis=1); harc = np.r_[0.0, np.cumsum(hseg)]
        dpos = np.array([s * q for q in dpts])
        dseg = np.linalg.norm(np.diff(dpos, axis=0), axis=1); darc = np.r_[0.0, np.cumsum(dseg)]
        k_all = harc[-1] / max(darc[-1], 1e-9)
        def h_at(a_):
            a_ = min(max(a_, 0.0), harc[-1])
            k = min(int(np.searchsorted(harc, a_, side='right')) - 1, len(hp) - 2)
            return H[k] + (a_ - harc[k]) / max(hseg[k], 1e-9) * (H[k + 1] - H[k])
        apos = darc * k_all
        hpos = [h_at(x) for x in apos]
        Rm, Lm = {}, {}
        for m in range(len(dp) - 1):
            if dseg[m] < 1e-6: continue
            u = dpos[m + 1] - dpos[m]; tv = hpos[m + 1] - hpos[m]
            Rr = rot_between(u, tv); kk = np.linalg.norm(tv) / np.linalg.norm(u); ah = u / np.linalg.norm(u)
            Rm[m] = Rr; Lm[m] = Rr @ (np.eye(3) + (kk - 1.0) * np.outer(ah, ah))
        for m, i in enumerate(dp):
            if i is None: continue                     # a virtual tip only shapes the segment before it
            if m == 0 and w0 is None and i in pnew: continue
            if m in Rm: R_, L_ = Rm[m], Lm[m]
            else:
                nxt = [q for q in sorted(Rm) if q > m]; prv = [q for q in sorted(Rm) if q < m]
                R_ = Rm[nxt[0]] if nxt else Rm[prv[-1]]; L_ = Lm[nxt[0]] if nxt else Rm[prv[-1]]
            pnew[i] = hpos[m]; Racc[i] = R_; Lmap[i] = L_
            rule = w0 if m == 0 else (we if m == len(dp) - 1 else wm)
            if rule == 'chain': tw[i] = chain_w(apos[m], hnames, harc)
            elif rule is not None: tw[i] = [(rule, 1.0)]
        report.append(f'{d0 if not isinstance(d0, (list, tuple)) else d0[0]}..{d1 if d1 else d0[-1]} -> {hnames[0]}..{hnames[-1]} x{k_all:.2f}')
    order, seen = [], set()
    def visit(i):
        if i in seen: return
        if i in parent: visit(parent[i])
        seen.add(i); order.append(i)
    for i in range(len(names)): visit(i)
    for i in order:
        if i in pnew: continue
        par = parent.get(i)
        if par is None or par not in pnew:
            pnew[i] = s * p_u[i] + off; Racc[i] = np.eye(3); Lmap[i] = np.eye(3)
            tw[i] = [(P.get('weights', {}).get(names[i], P['fallback']), 1.0)]; continue
        pnew[i] = pnew[par] + Lmap[par] @ (s * (p_u[i] - p_u[par])); Racc[i] = Racc[par]; Lmap[i] = Racc[par]; tw[i] = tw[par]
        if P.get('weights_children') and names[i] in P.get('weights', {}): tw[i] = [(P['weights'][names[i]], 1.0)]   # 12-12 CB-056: opt-in, a child bone's own map (Fury wing bones -> pilot arm bones)
    for jn_, (ax_, deg_) in P.get('repose', {}).items():       # bind-time re-pose of a joint's subtree (rigid hosts)
        if jn_ not in idx: continue
        c_, s_ = np.cos(np.radians(deg_)), np.sin(np.radians(deg_))
        Rr = {'x': np.array([[1, 0, 0], [0, c_, -s_], [0, s_, c_]]), 'y': np.array([[c_, 0, s_], [0, 1, 0], [-s_, 0, c_]]),
              'z': np.array([[c_, -s_, 0], [s_, c_, 0], [0, 0, 1]])}[ax_]
        piv = pnew[idx[jn_]].copy()
        sub, stack = set(), [idx[jn_]]
        kids_ = {}
        for c2, p2 in parent.items(): kids_.setdefault(p2, []).append(c2)
        while stack:
            q = stack.pop(); sub.add(q); stack.extend(kids_.get(q, []))
        for i in sub:
            pnew[i] = piv + Rr @ (pnew[i] - piv); Lmap[i] = Rr @ Lmap[i]; Racc[i] = Rr @ Racc[i]
        report.append(f'repose {jn_} {ax_}{deg_:+.0f} ({len(sub)} joints)')
    print('quad: ' + '; '.join(report))
    return pnew, Lmap, Racc, [tw[i] for i in range(len(names))]


def read_ref(path):
    """reference rig: a .mkskin, or a rig dump json from the test rig's 'dumpskins' step (12-10, Ork rigs).
    Dump format 0.3.27: renderers[] (bones with Unity bind poses), skeleton[] (avatar rest locals), transforms[] (name, parent,
    local now). Bind poses come from the renderer with the most bones; without one, rest = the avatar skeleton chained through
    the transform parents. Transforms that carry no weights (att_R_hand ...) get rest = rest(parent) x local."""
    if not path.lower().endswith('.json'):
        return mkskin_io.read(path)
    d = json.load(open(path, encoding='utf-8'))
    M = lambda v: np.asarray(v, np.float64).reshape(4, 4)
    parent = {t['name']: t['parent'] for t in d.get('transforms', [])}
    loc_now = {t['name']: M(t['local']) for t in d.get('transforms', [])}
    rends = [r for r in d.get('renderers', []) if r.get('bones')]
    if 'bones' in d and not rends: rends = [{'bones': d['bones']}]          # 0.3.25 format
    names, binds = [], []
    if rends:
        # T47b: a LOD mesh leaves the bones it does not use at an identity bind pose, and the Warboss has 3 renderers with 175
        # bones each (deadard: 171 empty) -> prefer 'main', then the fewest empty binds; empty bones = rest(parent) x local now
        ident = lambda B: np.allclose(B, np.eye(4), atol=1e-5)
        r = min(rends, key=lambda r: (r['name'] != 'main', sum(ident(M(b['bind'])) for b in r['bones'])))
        empty = set()
        for b in r['bones']:
            if b['name'] in names: continue
            B = M(b['bind'])
            names.append(b['name']); binds.append(B)
            if ident(B): empty.add(b['name'])
        rest = {n: np.linalg.inv(B) for n, B in zip(names, binds) if n not in empty}
        def fill(n, depth=0):
            if n in rest: return rest[n]
            if n not in parent or n not in loc_now or depth > 64: return None
            pr = fill(parent[n], depth + 1)
            if pr is None: return None
            rest[n] = pr @ loc_now[n]
            return rest[n]
        for k, n in enumerate(names):
            if n in empty:
                R_ = fill(n)
                if R_ is not None: binds[k] = np.linalg.inv(R_)
        if empty: print(f'reference: renderer {r["name"]} ({r.get("mesh")}): {len(empty)} empty bind(s) rebuilt from the parent chain')
    else:
        sk = {b['name']: M(b['local']) for b in d.get('skeleton', [])}
        root = d.get('animator')
        rest = {}
        def chain(n, depth=0):
            if n in rest: return rest[n]
            if n == root or n not in parent or depth > 128: rest[n] = np.eye(4); return rest[n]
            L = sk.get(n, loc_now.get(n, np.eye(4)))
            rest[n] = chain(parent[n], depth + 1) @ L
            return rest[n]
        for n in sk:
            if n == root: continue
            chain(n); names.append(n); binds.append(np.linalg.inv(rest[n]))
    def rest_of(n, depth=0):
        if n in rest: return rest[n]
        if n not in parent or n not in loc_now or depth > 64: return None
        pr = rest_of(parent[n], depth + 1)
        if pr is None: return None
        rest[n] = pr @ loc_now[n]
        return rest[n]
    for n in list(parent):
        if n.startswith('att_') and n not in names and rest_of(n) is not None:
            names.append(n); binds.append(np.linalg.inv(rest[n]))
    return {'names': names, 'binds': binds}

def embedded_albedo(j, binc, mat_name):
    """the base colour image a GLB material embeds (bufferView PNG/JPEG), or None"""
    import io
    for m in j.get('materials', []):
        if m.get('name') != mat_name: continue
        ti = (m.get('pbrMetallicRoughness', {}).get('baseColorTexture') or {}).get('index')
        if ti is None: return None
        src = j['textures'][ti].get('source')
        img = j['images'][src]
        if 'bufferView' not in img: return None
        bv = j['bufferViews'][img['bufferView']]
        data = bytes(binc[bv.get('byteOffset', 0): bv.get('byteOffset', 0) + bv['byteLength']])
        return Image.open(io.BytesIO(data)).convert('RGB')
    return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('glb'); ap.add_argument('ref'); ap.add_argument('out'); ap.add_argument('name')
    ap.add_argument('--textures'); ap.add_argument('--avatars', default='spm_intercessor_boltrifleAvatar,spm_intercessorsgt_boltrifleAvatar')
    ap.add_argument('--unit', default='unit_cha_marine'); ap.add_argument('--relpath', default='infantry/cha_marine_sm2')
    # weapon seated on att_R_hand (DoW4 skins carry their own weapon; T42 showed empty hands). Convention MEASURED on the Guard
    # pack's skins in att_R_hand space: Space Marine rig = barrel +Z, up +Y; Guardsman rig = barrel -X, up +Z; origin at the grip
    ap.add_argument('--weapon'); ap.add_argument('--weapon-textures'); ap.add_argument('--att', choices=['sm', 'guard'], default='sm')
    ap.add_argument('--grip', help='x,y,z of the grip in the weapon GLB frame (default: its grip/hand socket node)')
    ap.add_argument('--muzzle', help='x,y,z of the muzzle in the weapon GLB frame (default: its muzzle node)')
    ap.add_argument('--wscale', type=float, default=0.0, help='weapon scale (default: the body scale)')
    ap.add_argument('--primary', default='', help='armour colour r,g,b 0..1 (default Black Legion black)')
    ap.add_argument('--trim', default='', help='trim colour r,g,b 0..1 (default gold)')
    ap.add_argument('--texmax', type=int, default=1024, help='largest body texture side (RTS distance; 2048 x 9 units was 631 MB)')
    ap.add_argument('--wtexmax', type=int, default=512, help='largest weapon texture side')
    # 12-10: a second (off-hand) weapon on att_L_hand, e.g. the Berserkers' bolt pistol. 'sm_left' = the Space Marine right-hand
    # convention mirrored through the rest pose (MEASURED: att_L_hand forward -Z, up +Y)
    ap.add_argument('--weapon2'); ap.add_argument('--weapon2-textures'); ap.add_argument('--att2', choices=['sm_left', 'sm', 'guard'], default='sm_left')
    ap.add_argument('--grip2'); ap.add_argument('--muzzle2'); ap.add_argument('--wscale2', type=float, default=0.0)
    ap.add_argument('--serpent-scale', type=float, default=0.9, help='--rig serpent: donor thickness scale (lengths follow the host chains)')
    ap.add_argument('--serpent-tail-end', default='tail_secondary_cv_04_loc_JNT',
                    help='--rig serpent: the Wraith tail joint where the donor tail ends (cv_04 touches the ground in the idle)')
    ap.add_argument('--fallback-colour', help='r,g,b (0-255) for texture-less materials (default steel grey); e.g. a red Flesh Hound '
                                                  'until its Darktide textures are matched')
    ap.add_argument('--snap-weapons', action='store_true',
                    help="put each '* weapon' joint ON its '* hand' joint (Gladius bind poses park weapons off the hand; T74 floating combi-bolter)")
    ap.add_argument('--plantigrade', action='store_true',
                    help='force plantigrade legs (chunky Terminator boots fool the digitigrade test; the fork flagged Gladius)')
    ap.add_argument('--cc-sm2', action='store_true',
                    help='SM2 CC masks as SM2 paints them (T69 Berserkers): R is SOFT inside the armour plates (mean 0.18) -> '
                         'smoothstep to full primary; B = metal -> trim colour; the shading of the albedo is kept for detail')
    ap.add_argument('--serpent-torso', choices=['upright', 'along'], default='upright',
                    help='--rig serpent: upright = rigid upper body on root_JNT (Wraith: its front stays level); along = laid along root>neck>head')
    ap.add_argument('--quad-preset', default='dt_hound_squig', help='--rig quad: donor -> host chain table (QUAD_PRESETS)')
    ap.add_argument('--quad-scale', type=float, default=1.3, help='--rig quad: donor thickness scale (lengths follow the host chains)')
    ap.add_argument('--rig', choices=['sm2', 'biped', 'sm2biped', 'serpent', 'quad'], default='sm2',
                    help='source skeleton: SM2 (marines, repose), 3ds Max Biped (UA / DoW2), or an SM2 monster read as Biped (bone fit)')
    ap.add_argument('--legs-ride-hip', action='store_true', help='disc riders and floaters: the legs ride the hips rigidly (no walk)')
    ap.add_argument('--ride-clearance', type=float, default=-1.0,
                    help='with --legs-ride-hip: squash the rigid legs+disc block toward the hips so its lowest point floats this high (m)')
    ap.add_argument('--prefer-painted', action='store_true', help="use <mat>_painted.png when it exists (SM2 monsters without cc masks)")
    ap.add_argument('--hue-map', default='', help='lo,hi,to,sat[,val[,gamma]][;...]: hue in [lo,hi] -> hue to, saturation x sat, brightness v^gamma x val; several maps with ;')
    ap.add_argument('--keep-colours', action='store_true', help='use the albedo as is (no Black Legion bake)')
    ap.add_argument('--flip-v', action='store_true',
                    help='standard glTF UVs (UA / DoW2 exporters) -> the game convention; the fork SM2 exports are already flipped (T48b, measured)')
    ap.add_argument('--foot-keep-pitch', action='store_true', help='12-14: bones fit only - the foot turns about the vertical to the host heading and keeps the donor pitch (fixes toes-up feet)')
    ap.add_argument('--fit', choices=['repose', 'bones'], default='repose',
                    help='repose = keep the donor bone lengths (SM2 marines); bones = stretch each donor bone onto the DoW4 joints (daemons)')
    a = ap.parse_args()
    global MAP, CHAINS, PRIMARY, HEIGHT_PAIRS, KEEP_TORSO, PIVOT_FROM
    os.makedirs(a.out, exist_ok=True)
    j, binc = glb2mkm.load_glb(a.glb)
    skin = j['skins'][0]; jn = skin['joints']
    names = [j['nodes'][n].get('name', f'j{i}') for i, n in enumerate(jn)]
    if a.rig == 'sm2biped':
        # 12-10 evening (his idea: the SM2 Lord of Change for the Greater Daemons): SM2's skeleton names read as Biped roles, so the
        # bone-fit path serves SM2 monsters too; unmapped joints (wings, feathers, tongue, tail) ride their nearest mapped ancestor
        alias = {'CENTRE': 'bip01 pelvis', 'BACKdown': 'bip01 spine', 'BACKmiddle': 'bip01 spine1', 'BACKup': 'bip01 spine2',
                 'NECK': 'bip01 neck', 'NECK1': 'bip01 neck', 'HEAD': 'bip01 head'}
        for sd, sl in (('L', 'l'), ('R', 'r')):
            alias.update({f'clavicle{sd}': f'bip01 {sl} clavicle', f'ARM1{sd}': f'bip01 {sl} upperarm', f'ARM2{sd}': f'bip01 {sl} forearm',
                          f'HAND{sd}': f'bip01 {sl} hand', f'LEG1{sd}': f'bip01 {sl} thigh', f'LEG2{sd}': f'bip01 {sl} calf',
                          f'FOOT1{sd}': f'bip01 {sl} foot', f'FOOT2{sd}': f'bip01 {sl} toe0'})
        names = [alias.get(n, n) for n in names]
        a.rig = 'biped'
    ibm = np.asarray(glb2mkm.accessor(j, binc, skin['inverseBindMatrices']), dtype=np.float64).reshape(-1, 4, 4).transpose(0, 2, 1)
    Wsm = np.linalg.inv(ibm)
    C = np.diag([-1.0, 1.0, 1.0])
    p_u = np.array([C @ W[:3, 3] for W in Wsm])                       # SM2 joints in Unity space
    child_nodes = {n: j['nodes'][n].get('children', []) for n in range(len(j['nodes']))}
    node_to_joint = {n: i for i, n in enumerate(jn)}
    parent = {}
    for n, kids in child_nodes.items():
        for k in kids:
            if k in node_to_joint and n in node_to_joint: parent[node_to_joint[k]] = node_to_joint[n]
    idx = {n: i for i, n in enumerate(names)}

    ref = read_ref(a.ref)
    dn, db = ref['names'], ref['binds']
    Wd = {n: np.linalg.inv(np.asarray(B, np.float64)) for n, B in zip(dn, db)}
    P_d = {n: W[:3, 3] for n, W in Wd.items()}
    R_d = {n: W[:3, :3] for n, W in Wd.items()}

    if a.rig == 'quad':
        MAP, PRIMARY, KEEP_TORSO, PIVOT_FROM = {}, {}, set(), {}
        s = a.quad_scale
        pnew, Lmap, Racc, target_w = quad_fit(names, parent, p_u, P_d, s, a.quad_preset)
        MAP = {names[i]: tw_[0][0] for i, tw_ in enumerate(target_w)}
    elif a.rig == 'serpent':
        MAP, PRIMARY, KEEP_TORSO, PIVOT_FROM = {}, {}, set(), {}
        s = a.serpent_scale
        pnew, Lmap, Racc, target_w = serpent_fit(names, parent, p_u, P_d, s, a.serpent_tail_end, a.serpent_torso)
        MAP = {names[i]: tw_[0][0] for i, tw_ in enumerate(target_w)}
    else:
        SEG = {}
        if a.rig == 'biped':
            MAP, CHAINS, PRIMARY, HEIGHT_PAIRS, SEG = biped_tables(names, p_u, dn, legs_ride_hip=a.legs_ride_hip, plantigrade=a.plantigrade)
            KEEP_TORSO, PIVOT_FROM = set(), {}
        # 2. scale on heights
        num = sum(P_d[d][1] * p_u[idx[b]][1] for b, d in HEIGHT_PAIRS if b in idx)
        den = sum(p_u[idx[b]][1] ** 2 for b, d in HEIGHT_PAIRS if b in idx)
        s = num / den
        # 3. re-pose by FK over the SM2 hierarchy
        order, seen = [], set()
        def visit(i):
            if i in seen: return
            if i in parent: visit(parent[i])
            seen.add(i); order.append(i)
        for i in range(len(names)): visit(i)
        chain = {c[0]: c for c in CHAINS}
        Racc, pnew, Lmap = {}, {}, {}
        prim_of = {}
        if a.fit == 'bones':
            for d, b_ in PRIMARY.items():
                if b_ in idx: prim_of[idx[b_]] = d
        for i in order:
            par = parent.get(i)
            if a.fit == 'bones':
                # bone fit: a primary joint sits on its DoW4 joint; its segment (to the UA end joint of the DoW4 child) is rotated and
                # stretched along the UA bone axis onto the DoW4 segment; other joints ride their parent's map
                d = prim_of.get(i)
                pnew[i] = P_d[d].copy() if d is not None else (s * p_u[i] if par is None else pnew[par] + Lmap[par] @ (s * (p_u[i] - p_u[par])))
                if a.snap_weapons and d is None and par is not None and names[i].endswith(' weapon') and names[par].endswith(' hand'):
                    pnew[i] = pnew[par].copy()     # T74: Gladius parks weapons ~0.85 m off the hand at rest (its anims move them in)
                Rp = Racc[par] if par is not None else np.eye(3)
                if d is not None and d in SEG and SEG[d][1] in idx:
                    dc, e = SEG[d]
                    u = s * (p_u[idx[e]] - p_u[i]); tv = P_d[dc] - P_d[d]
                    if np.linalg.norm(u) > 1e-6 and np.linalg.norm(tv) > 1e-6:
                        if a.foot_keep_pitch and 'ankle' in d.lower():
                            # Ankle calibration. fitting the ankle -> toe segment pitched
                            # the donor foot onto the host's 19.6-deg ankle-to-toe line (toes up 12-61 deg on 13 bodies). With this flag the
                            # foot only turns about the vertical to face the host's heading and keeps the donor's own pitch and length.
                            uh = np.array([u[0], 0.0, u[2]]); th = np.array([tv[0], 0.0, tv[2]])
                            Rr = rot_between(uh, th) if np.linalg.norm(uh) > 1e-6 and np.linalg.norm(th) > 1e-6 else np.eye(3)
                            Racc[i] = Rr; Lmap[i] = Rr
                            continue
                        Rr = rot_between(u, tv); k = np.linalg.norm(tv) / np.linalg.norm(u); ah = u / np.linalg.norm(u)
                        Racc[i] = Rr; Lmap[i] = Rr @ (np.eye(3) + (k - 1.0) * np.outer(ah, ah))
                        continue
                Racc[i] = Rp; Lmap[i] = Rp
                continue
            if par is None:
                Racc[i] = np.eye(3); pnew[i] = s * p_u[i]
            else:
                pnew[i] = pnew[par] + Racc[par] @ (s * (p_u[i] - p_u[par]))
                R = Racc[par]
                nm = names[i]
                if nm in chain and chain[nm][1] in idx:
                    _, cn, d, dc = chain[nm]
                    cur = R @ (p_u[idx[cn]] - p_u[i]); tgt = P_d[dc] - P_d[d]
                    R = rot_between(cur, tgt) @ R
                if nm in KEEP_TORSO:
                    # pauldrons follow the lowered arm only part of the way (real armour stays on the shoulder)
                    k = parent.get(i)
                    while k is not None and names[k].startswith(('ARM', 'shoulder')): k = parent.get(k)
                    Rt = Racc[k] if k is not None else np.eye(3)
                    R = partial_rot(Rt, R, PAULDRON_FOLLOW)
                Racc[i] = R
        if a.fit != 'bones':
            Lmap = Racc
        # 4. DoW4 bone for each SM2 joint (nearest mapped ancestor)
        def dow_of(i):
            k = i
            while k is not None:
                if names[k] in MAP: return MAP[names[k]]
                k = parent.get(k)
            return 'Hip_JNT' if 'Hip_JNT' in dn else dn[0]
        target = [dow_of(i) for i in range(len(names))]
        target_w = [[(t_, 1.0)] for t_ in target]
    palette = sorted({d for tw_ in target_w for d, _ in tw_}, key=lambda d: dn.index(d))
    pal_i = {d: k for k, d in enumerate(palette)}

    # mesh
    P, N, UV, BI, BW, IDX, slots, mats = [], [], [], [], [], [], [], []
    SRC_JW = []
    vbase = 0
    by_mat = {}
    for m in j['meshes']:
        for prim in m['primitives']:
            by_mat.setdefault(prim.get('material', -1), []).append(prim)
    for mi, prims in by_mat.items():
        start = sum(len(t) for t in IDX) * 3          # T41: slots count INDICES (was a piece count -> 'Invalid triangle range')
        for prim in prims:
            at = prim['attributes']
            pos = np.asarray(glb2mkm.accessor(j, binc, at['POSITION']), np.float64)
            nrm = np.asarray(glb2mkm.accessor(j, binc, at['NORMAL']), np.float64)
            uv = np.asarray(glb2mkm.accessor(j, binc, at['TEXCOORD_0']), np.float64)
            if a.flip_v: uv = np.c_[uv[:, 0], 1.0 - uv[:, 1]]
            ji = np.asarray(glb2mkm.accessor(j, binc, at['JOINTS_0']), np.int64)
            jw = np.asarray(glb2mkm.accessor(j, binc, at['WEIGHTS_0']), np.float64)
            tri = np.asarray(glb2mkm.accessor(j, binc, prim['indices']), np.int64).reshape(-1, 3)
            pu = pos @ C.T; nu = nrm @ C.T
            # re-pose
            vnew = np.zeros_like(pu); nnew = np.zeros_like(nu)
            for k in range(4):
                w = jw[:, k:k + 1]
                Rk = np.stack([Lmap[x] for x in ji[:, k]]); pk = np.stack([pnew[x] for x in ji[:, k]]); qk = np.stack([p_u[x] for x in ji[:, k]])
                Rn = np.stack([Racc[x] for x in ji[:, k]])
                vnew += w * (pk + np.einsum('nij,nj->ni', Rk, s * (pu - qk)))
                nnew += w * np.einsum('nij,nj->ni', Rn, nu)
            nnew /= np.linalg.norm(nnew, axis=1, keepdims=True) + 1e-12
            # weights to the DoW4 palette
            bi = np.zeros((len(pos), 4), np.int64); bw = np.zeros((len(pos), 4))
            for v in range(len(pos)):
                acc = {}
                for k in range(4):
                    if jw[v, k] > 0:
                        for d_, f_ in target_w[ji[v, k]]:
                            acc[pal_i[d_]] = acc.get(pal_i[d_], 0.0) + jw[v, k] * f_
                top = sorted(acc.items(), key=lambda kv: -kv[1])[:4]
                tot = sum(w for _, w in top) or 1.0
                for k, (b, w) in enumerate(top): bi[v, k] = b; bw[v, k] = w / tot
            vs0 = sum(len(x) for x in P)
            SRC_JW.append(((vs0, vs0 + len(vnew)), ji.copy(), jw.copy()))
            P.append(vnew); N.append(nnew); UV.append(uv); BI.append(bi); BW.append(bw)
            IDX.append(tri[:, ::-1] + vbase)                              # winding flips with the mirror
            vbase += len(pos)
        cnt = len(IDX) and (sum(len(t) for t in IDX) * 3 - start)
        slots.append((start, sum(len(t) for t in IDX) * 3 - start))
        mats.append(j['materials'][mi]['name'] if mi >= 0 else 'none')
    P = np.vstack(P); N = np.vstack(N); UV = np.vstack(UV); BI = np.vstack(BI); BW = np.vstack(BW); IDX = np.vstack(IDX).reshape(-1)
    if a.legs_ride_hip and a.ride_clearance >= 0 and 'bip01 pelvis' in idx:
        # 12-10 evening (SM2 flying Tzaangor): the legs + disc are long against the torso, so the fitted disc sank ~1.3 m into the
        # ground. In this mode they ride the hips rigidly, so they can be squashed toward the pelvis without moving any joint.
        pel = idx['bip01 pelvis']
        def under(j, root):
            k = j
            while k is not None:
                if k == root: return True
                k = parent.get(k)
            return False
        legset = set()
        for i in range(len(names)):
            if i == pel: continue
            if not under(i, pel) or any(under(i, idx[t]) for t in ('bip01 l thigh', 'bip01 r thigh') if t in idx):
                legset.add(i)
            elif any(under(i, idx[t]) for t in names if t.upper() in ('DISC', 'DISK')):
                legset.add(i)                       # 12-10: the disc Sorcerer's DISC hangs under CENTRE, not under the root
        # leg weight of each vertex from the SOURCE joints (kept per primitive in SRC_J/SRC_W)
        wl = np.zeros(len(P))
        for (vs, ve), jj, ww in SRC_JW:
            m = np.isin(jj, list(legset))
            wl[vs:ve] = (ww * m).sum(1)
        yp = float(pnew[pel][1])
        sel = wl > 0.5
        # 12-10 (disc Sorcerer): a cloak weighted to the spine hung past the disc to the ground -> every vertex below the pelvis
        # is squashed with the legs too, except arms (hands, staff, held weapons keep their shape)
        armset = set()
        for i in range(len(names)):
            if any(under(i, idx[t]) for t in ('bip01 l clavicle', 'bip01 r clavicle', 'bip01 l upperarm', 'bip01 r upperarm') if t in idx):
                armset.add(i)
        wa = np.zeros(len(P))
        for (vs, ve), jj, ww in SRC_JW:
            wa[vs:ve] = (ww * np.isin(jj, list(armset))).sum(1)
        blend = np.where(P[:, 1] < yp, np.maximum(wl, 1.0 - wa), wl)
        if sel.any():
            ymin = float(P[sel, 1].min())
            if ymin < a.ride_clearance and yp > ymin:
                k = (yp - a.ride_clearance) / (yp - ymin)
                P[:, 1] = P[:, 1] + blend * ((yp + (P[:, 1] - yp) * k) - P[:, 1])
                print(f'ride: legs+disc squashed toward the hips x{k:.2f} (lowest point {ymin:.2f} m -> {a.ride_clearance:.2f} m)')
    # 5. binds
    prim_joint = {d: idx[PRIMARY[d]] for d in palette if d in PRIMARY and PRIMARY[d] in idx}
    binds = []
    for d in palette:
        pj = prim_joint.get(d)
        if d in PIVOT_FROM and PIVOT_FROM[d][0] in idx:
            sj, armd = PIVOT_FROM[d]
            at_p = pnew[idx[sj]] + (P_d[d] - P_d[armd])
        else:
            at_p = pnew[pj] if pj is not None else P_d[d]
        M = np.eye(4); M[:3, :3] = R_d[d]; M[:3, 3] = at_p
        binds.append(np.linalg.inv(M))

    # ---- weapons: main on att_R_hand, optional off-hand on att_L_hand
    weapons = []
    if a.weapon: weapons.append((a.weapon, a.grip, a.muzzle, a.att, a.wscale, 'att_R_hand', 'W:'))
    if a.weapon2: weapons.append((a.weapon2, a.grip2, a.muzzle2, a.att2, a.wscale2, 'att_L_hand', 'W2:'))
    for w_path, w_grip, w_muz, w_conv, w_scale, att_name, w_tag in weapons:
        wj, wb = glb2mkm.load_glb(w_path)
        nodes = wj.get('nodes', [])
        def node_world(ni):
            M = np.eye(4); k = ni
            par = {c: n for n, nd in enumerate(nodes) for c in nd.get('children', [])}
            chain = []
            while k is not None: chain.append(k); k = par.get(k)
            for k in reversed(chain): M = M @ np.asarray(glb2mkm.local_matrix(nodes[k]), np.float64).reshape(4, 4)
            return M
        def find_node(words):
            for ni, nd in enumerate(nodes):
                nm = (nd.get('name') or '').lower()
                if any(w in nm for w in words) and 'mesh' not in nd: return node_world(ni)[:3, 3]
            return None
        grip = np.array([float(x) for x in w_grip.split(',')]) if w_grip else find_node(('grip', 'hand', 'handle'))
        muz = np.array([float(x) for x in w_muz.split(',')]) if w_muz else find_node(('muzzle', 'barrel_end', 'fire'))
        wpos, wnrm, wuv, wtri, wmats = [], [], [], [], []
        base = 0
        for ni, nd in enumerate(nodes):
            if 'mesh' not in nd: continue
            Mw = node_world(ni)
            for prim in wj['meshes'][nd['mesh']]['primitives']:
                at = prim['attributes']
                # 12-10 evening (T64): SM2 weapons carry a ~60-triangle 'untextured' hull around the real model (collision or
                # occlusion proxy). It hid the Tzaangor spear behind a grey slab -> drop untextured parts of weapons.
                mname = wj['materials'][prim['material']].get('name', '') if 'material' in prim and wj.get('materials') else ''
                if mname.lower() == 'untextured':
                    print(f'weapon: dropped the untextured hull part ({glb2mkm.accessor(wj, wb, at["POSITION"]).__len__()} verts)')
                    continue
                pp = np.asarray(glb2mkm.accessor(wj, wb, at['POSITION']), np.float64)
                nn = np.asarray(glb2mkm.accessor(wj, wb, at['NORMAL']), np.float64) if 'NORMAL' in at else np.zeros_like(pp)
                uu = np.asarray(glb2mkm.accessor(wj, wb, at['TEXCOORD_0']), np.float64) if 'TEXCOORD_0' in at else np.zeros((len(pp), 2))
                tt = np.asarray(glb2mkm.accessor(wj, wb, prim['indices']), np.int64).reshape(-1, 3)
                pp = (np.c_[pp, np.ones(len(pp))] @ Mw.T)[:, :3]; nn = nn @ Mw[:3, :3].T
                wpos.append(pp); wnrm.append(nn); wuv.append(uu); wtri.append((tt + base, prim.get('material', -1))); base += len(pp)
        wpos = np.vstack(wpos) @ C.T; wnrm = np.vstack(wnrm) @ C.T; wuv = np.vstack(wuv)   # glTF -> Unity (mirror X), like the body
        if grip is not None: grip = C @ grip
        if muz is not None: muz = C @ muz
        if grip is None or muz is None:
            c = wpos.mean(0); u_, sv_, vt_ = np.linalg.svd(wpos - c, full_matrices=False); ax_ = vt_[0]
            pr = (wpos - c) @ ax_
            if muz is None: muz = c + ax_ * pr.max()
            if grip is None: grip = c + ax_ * (pr.min() + 0.3 * (pr.max() - pr.min()))
            print('weapon: no sockets - long axis guess, muzzle', np.round(muz, 3), 'grip', np.round(grip, 3))
        fw = muz - grip; fw /= np.linalg.norm(fw)
        up = np.array([0.0, 1.0, 0.0]); up -= fw * (up @ fw); up /= np.linalg.norm(up); rt = np.cross(up, fw)
        Wfr = np.stack([rt, up, fw], 1)                           # weapon frame columns (right, up, forward), Unity space
        if w_conv == 'sm': Tfr = np.stack([[1, 0, 0], [0, 1, 0], [0, 0, 1]], 1).astype(float)   # right +X, up +Y, forward +Z
        elif w_conv == 'sm_left': Tfr = np.stack([[-1, 0, 0], [0, 1, 0], [0, 0, -1]], 1).astype(float)   # right -X, up +Y, forward -Z
        else: Tfr = np.stack([[0, -1, 0], [0, 0, 1], [-1, 0, 0]], 1).astype(float)           # right = up x fwd = -Y, up +Z, forward -X
        assert np.linalg.det(Tfr) > 0 and np.linalg.det(Wfr) > 0, 'weapon frame would mirror the gun'
        A = Tfr @ Wfr.T                                           # GLB weapon directions -> att local
        ws = w_scale or s
        loc = ((wpos - grip) @ A.T) * ws; nloc = wnrm @ A.T
        if att_name not in dn: raise SystemExit(f'reference skin has no {att_name} bone')
        Watt = Wd[att_name]
        wv = (np.c_[loc, np.ones(len(loc))] @ Watt.T)[:, :3]; wn = nloc @ Watt[:3, :3].T
        if att_name not in palette:
            palette.append(att_name); binds.append(np.linalg.inv(Watt)); pal_i[att_name] = len(palette) - 1
        ai = palette.index(att_name)
        v0 = len(P)
        P = np.vstack([P, wv]); N = np.vstack([N, wn / (np.linalg.norm(wn, axis=1, keepdims=True) + 1e-12)]); UV = np.vstack([UV, wuv])
        bi_w = np.zeros((len(wv), 4), np.int64); bi_w[:, 0] = ai; bw_w = np.zeros((len(wv), 4)); bw_w[:, 0] = 1.0
        BI = np.vstack([BI, bi_w]); BW = np.vstack([BW, bw_w])
        IDX = list(IDX)
        for mi in sorted({m for _, m in wtri}):
            st = len(IDX)
            for tt, m in wtri:
                if m == mi: IDX.extend((tt[:, ::-1] + v0).reshape(-1).tolist())
            slots.append((st, len(IDX) - st))
            mats.append(w_tag + (wj['materials'][mi]['name'] if mi >= 0 else 'none'))
        IDX = np.asarray(IDX)
        print(f'weapon: {len(wv)} verts on {att_name} ({w_conv} convention), length {np.ptp(loc[:, 2] if w_conv in ("sm", "sm_left") else loc[:, 0]):.2f} m')
    pos_ = 0
    for st_, cn_ in slots:
        assert st_ == pos_ and cn_ % 3 == 0, ('bad slot', st_, cn_, pos_)
        pos_ += cn_
    assert pos_ == len(IDX), ('slots do not cover the indices', pos_, len(IDX))
    out_skin = os.path.join(a.out, a.name + '.mkskin')
    mkskin_io.write(out_skin, palette, binds, P, N, UV, BI, BW, IDX, slots)
    # report
    print(f'scale {s:.4f}; {len(P)} verts, {len(IDX)//3} tris, {len(palette)} DoW4 bones, {len(slots)} slots')
    print('rest offsets (DoW4 joint - re-posed SM2 joint), metres:')
    for d in palette:
        pj = prim_joint.get(d)
        if pj is not None: print(f'   {d:16s} {np.round(P_d[d] - pnew[pj], 3)}')
    unmapped = sorted({names[i] for i in range(len(names)) if names[i] not in MAP})
    print('SM2 joints riding an ancestor:', ', '.join(unmapped))
    # 6. textures
    global BLACK, GOLD
    if a.primary: BLACK = np.array([float(x) for x in a.primary.split(',')])
    if a.trim: GOLD = np.array([float(x) for x in a.trim.split(',')])
    tex_rel = []
    for mn in mats:
        src = None
        tdir = a.textures
        if mn.startswith('W2:'):
            mn = mn[3:]; tdir = a.weapon2_textures
        elif mn.startswith('W:'):
            mn = mn[2:]; tdir = a.weapon_textures
        if tdir:
            alb = os.path.join(tdir, mn + '_albedo.png'); msk = os.path.join(tdir, mn + '_cc_mask.png')
            if not os.path.exists(alb) and os.path.exists(os.path.join(tdir, mn + '__albedo.png')):
                alb = os.path.join(tdir, mn + '__albedo.png')            # UA exporter naming
            if a.keep_colours: msk = os.path.join(tdir, '__no_mask__')
            if a.prefer_painted and os.path.exists(os.path.join(tdir, mn + '_painted.png')) and tdir is a.textures:
                alb = os.path.join(tdir, mn + '_painted.png')
            if os.path.exists(alb):
                im = np.asarray(Image.open(alb).convert('RGB'), np.float64) / 255.0
                if os.path.exists(msk):
                    mk = np.asarray(Image.open(msk).convert('RGB').resize((im.shape[1], im.shape[0])), np.float64) / 255.0
                    luma = (im @ np.array([0.299, 0.587, 0.114]))[..., None]
                    r, g = mk[..., 0:1], mk[..., 1:2]
                    if a.cc_sm2:
                        rr = np.clip((r - 0.06) / 0.24, 0, 1); rr = rr * rr * (3 - 2 * rr)
                        bb = np.clip(mk[..., 2:3], 0, 1) * (1 - rr)
                        keep = np.clip(1 - rr - bb, 0, 1)
                        im = np.clip(im * keep + BLACK * (0.5 + luma) * rr + GOLD * (0.35 + 0.8 * luma) * bb, 0, 1)
                    else:
                        rest = np.clip(1 - r - g, 0, 1)
                        im = np.clip(im * rest + (luma * 2.0 * BLACK) * r + (luma * 2.5 * GOLD) * g, 0, 1)
                src = Image.fromarray((im * 255).astype(np.uint8))
        if src is None and not mn.startswith(('W:', 'W2:')) and tdir is a.textures:
            src = embedded_albedo(j, binc, mn)                         # DoW2 / Gladius GLBs carry their textures inside
        rel = f'{a.relpath}/{mn}.png'
        if src is not None and a.hue_map and tdir is a.textures:
            hsv = np.asarray(src.convert('HSV')).astype(np.float32)
            hh = hsv[..., 0] / 255.0
            sels = []
            for part in a.hue_map.split(';'):              # 12-12 CB-060: several maps (';'), each tested on the ORIGINAL hue
                hm = [float(x) for x in part.split(',')]
                lo, hi, to, sat = hm[:4]
                val = hm[4] if len(hm) > 4 else 1.0     # 12-10 T67: optional brightness factor (Black Legion = teal -> near-black)
                gam = hm[5] if len(hm) > 5 else 1.0     # 12-12 CB-060: optional brightness curve v' = (v/255)^gamma: plates dark, bright edges stay (brass -> black + gold)
                sels.append(((hh >= lo) & (hh <= hi) & (hsv[..., 1] > 25), to, sat, val, gam))
            for sel, to, sat, val, gam in sels:
                hsv[..., 0][sel] = (to % 1.0) * 255.0
                hsv[..., 1][sel] = np.clip(hsv[..., 1][sel] * sat, 0, 255)
                v_ = hsv[..., 2][sel] / 255.0
                hsv[..., 2][sel] = np.clip(255.0 * (v_ ** gam) * val, 0, 255)
            src = Image.fromarray(hsv.astype(np.uint8), 'HSV').convert('RGB')
        if src is None:
            # T55: a material with no texture anywhere ('daemon_sword' on the UA Undivided Prince) made ModKit skip the WHOLE skin
            # ("missing or invalid pack asset") -> a small neutral steel texture keeps every op loadable
            fc = tuple(int(x) for x in a.fallback_colour.split(',')) if a.fallback_colour else (92, 92, 98)
            src = Image.new('RGB', (8, 8), fc)
            print(f'texture: {mn} has no albedo - wrote an 8x8 stand-in {fc}')
        if src is not None:
            lim = a.wtexmax if tdir in (a.weapon_textures, a.weapon2_textures) and tdir else a.texmax
            if max(src.size) > lim: src = src.resize((min(lim, src.size[0]), min(lim, src.size[1])), Image.LANCZOS)
            os.makedirs(os.path.join(a.out, os.path.dirname(rel)), exist_ok=True)
            src.save(os.path.join(a.out, rel))
        tex_rel.append(rel)
    ops = [{'op': 'setUnitMesh', 'unit': a.unit, 'avatar': av, 'bodyPath': 'main',
            'bodyMeshes': [f'main_LOD{k}' for k in range(6)], 'skin': f'{a.relpath}/{a.name}.mkskin',
            'materials': [{'albedo': t, 'baseColorScale': 1.0} for t in tex_rel], 'hideStock': True} for av in a.avatars.split(',') if av]
    json.dump(ops, open(os.path.join(a.out, a.name + '_ops.json'), 'w'), indent=1)
    os.makedirs(os.path.join(a.out, a.relpath), exist_ok=True)
    os.replace(out_skin, os.path.join(a.out, a.relpath, a.name + '.mkskin'))
    # what the game shows at rest: each DoW4 bone at its rest transform, skinned with our binds
    S = np.stack([Wd[d] @ B for d, B in zip(palette, binds)])
    Ph = np.hstack([P, np.ones((len(P), 1))])
    Prest = np.zeros_like(P)
    for k in range(4):
        Prest += BW[:, k:k + 1] * np.einsum('nij,nj->ni', S[BI[:, k]], Ph)[:, :3]
    print('rest-pose shift of the mesh (max / mean, m):', round(float(np.linalg.norm(Prest - P, axis=1).max()), 3), round(float(np.linalg.norm(Prest - P, axis=1).mean()), 3))
    P = Prest
    # preview: solid, front + side, DoW4 joints red, re-posed SM2 joints green
    W_, H_ = 900, 900
    img = Image.new('RGB', (W_ * 2, H_), (235, 235, 235)); dr = ImageDraw.Draw(img)
    tris = IDX.reshape(-1, 3)
    for view in (0, 1):
        ax_h = 0 if view == 0 else 2
        span_h = max(2.9, float(P[:, 1].max()) * 1.05); span_w = max(1.0, 2.1 * float(np.abs(P[:, ax_h]).max()))
        sc = min((H_ - 30) / span_h, W_ / span_w); ox = W_ * view + W_ / 2; oy = H_ - 20   # 12-10: fit big daemons
        proj = lambda q: (ox + (q[..., ax_h] * (1 if view == 0 else -1)) * sc, oy - q[..., 1] * sc)
        depth = P[:, 2] if view == 0 else P[:, 0]
        order_t = np.argsort(-depth[tris].mean(1)) if view == 0 else np.argsort(depth[tris].mean(1))
        for t in order_t:
            q = P[tris[t]]; x, y = proj(q)
            n = np.cross(q[1] - q[0], q[2] - q[0]); n /= np.linalg.norm(n) + 1e-12
            lam = 0.35 + 0.65 * abs(n @ np.array([0.3, 0.5, 0.8]))
            c = int(70 + 150 * lam)
            dr.polygon(list(zip(x, y)), fill=(c, c, c))
        for d, pd in P_d.items():
            if d in PRIMARY:
                x, y = proj(pd); dr.ellipse([x - 5, y - 5, x + 5, y + 5], outline=(220, 30, 30), width=2)
        for d, pj in prim_joint.items():
            x, y = proj(pnew[pj]); dr.ellipse([x - 3, y - 3, x + 3, y + 3], fill=(20, 170, 40))
    img.save(os.path.join(a.out, a.name + '_bindcheck.png'))
    for v, nm2 in ((0, 'back'), (1, 'side')):
        img.crop((W_ * v, 0, W_ * (v + 1), H_)).save(os.path.join(a.out, f'{a.name}_rest_{nm2}.png'))
    print('wrote', os.path.join(a.out, a.relpath, a.name + '.mkskin'), 'and', a.name + '_ops.json', a.name + '_bindcheck.png')


if __name__ == '__main__':
    main()
