"""Wing pivots for the helpers' WingFlap (12-12, CB-056; generalises the Heldrake route of heldrake_wing_split.py).

The bind already weights the wing vertices to the hidden Deffkopta pilot's arm bones (bind_daemons preset with weights_children).
This sets those four bones' binds to inverse(T(pivot)) (pure translation, like heldrake_wing_split.py), so WingFlap - which places
each bone at root * (pivot + root_offset) and turns it - rotates the wing about its own root, and writes wing_pivots.json for chaos_pack.

  pivot = centroid of the seam between the parent part and the wing part (vertices of triangles that hold both dominant bones):
          shoulder = seam root_JNT | shoulder bone, elbow = seam shoulder bone | elbow bone; fallback = the innermost 5 % (|x|) of the part.
Run: python -I tools\\wing_pivots.py <skin.mkskin> --units unit_a,unit_b [--sweep DEG]   (rewrites the skin in place; a rebind restores the rigid skin)
"""
import argparse, json, os, shutil, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mkskin_io

ap = argparse.ArgumentParser(); ap.add_argument('skin'); ap.add_argument('--units', required=True); ap.add_argument('--sweep', type=float, default=None)
a = ap.parse_args()
sk = mkskin_io.read(a.skin); names = list(sk['names']); v = sk['verts']; idx = np.asarray(sk['idx']).reshape(-1, 3)
pos = np.asarray(v['p'], float); bi = np.asarray(v['bi'], int); bw = np.asarray(v['bw'], float)
dom = bi[np.arange(len(v)), bw.argmax(1)]
def part(n): return names.index(n) if n in names else -1
root = part('root_JNT')
rb = sk['binds'][root]
assert np.allclose(rb[:3, :3], np.eye(3), atol=1e-4), 'root_JNT bind is not a pure translation'
off = [float(rb[0][3]), float(rb[1][3]), float(rb[2][3])]
def seam(A, B):
    tA = (dom[idx] == A).any(1) & (dom[idx] == B).any(1)
    vs = np.unique(idx[tA])
    return pos[vs].mean(0) if len(vs) >= 3 else None, len(vs)
binds = [b.copy() for b in sk['binds']]; wings = []; rep = []
for S in ('L', 'R'):
    sb, eb = part(f'pilot_{S}_shoulder_JNT'), part(f'pilot_{S}_elbow_JNT')
    if sb < 0 or eb < 0: sys.exit(f'wing_pivots: pilot_{S} bones not in the skin ({names})')
    out = {}
    for key, A, B in (('shoulder', root, sb), ('elbow', sb, eb)):
        pv, n = seam(A, B)
        if pv is None:
            P = pos[dom == B]; k = max(3, len(P) // 20); pv = P[np.argsort(np.abs(P[:, 0]))[:k]].mean(0); n = -k
        out[key] = [float(x) for x in pv]; rep.append(f'{S} {key} {np.round(pv, 3).tolist()} ({"seam" if n > 0 else "inner"} {abs(n)} verts)')
    for bone, key in ((sb, 'shoulder'), (eb, 'elbow')):
        m = np.eye(4, dtype=np.float32); m[:3, 3] = -np.array(out[key], np.float32); binds[bone] = m
    wings.append({'side': 1.0 if out['elbow'][0] > 0 else -1.0,   # elbow x: the shoulder pivots can sit on the spine (x ~ 0)
                  'shoulder_bone': f'pilot_{S}_shoulder_JNT', 'elbow_bone': f'pilot_{S}_elbow_JNT',
                  'shoulder': out['shoulder'], 'elbow': out['elbow'], 'verts': int((dom == sb).sum() + (dom == eb).sum())})
if wings[0]['side'] == wings[1]['side']: sys.exit('wing_pivots: both wings on one side - check the weights map')
mkskin_io.write(a.skin, names, binds, v['p'], v['n'], v['uv'], v['bi'], v['bw'], sk['idx'], sk['slots'])
doc = {'units': [u for u in a.units.split(',') if u], 'root_offset': off, 'wings': wings}
if a.sweep is not None: doc['sweep'] = a.sweep
json.dump(doc, open(os.path.join(os.path.dirname(a.skin), 'wing_pivots.json'), 'w'), indent=1)
print('wing_pivots: ' + '; '.join(rep) + f'; root_offset {np.round(off, 3).tolist()}; wing verts {[w["verts"] for w in wings]} of {len(v)}')
