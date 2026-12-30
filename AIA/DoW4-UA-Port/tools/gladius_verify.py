"""Sanity checks on converted .glb files (and their source .msh/.anm via report.json).

Usage: python tools/gladius_verify.py donors/gladius/*/*.glb   (or a folder: donors/gladius)
Checks: glb structure, index ranges, JOINTS < joint count, weights sum to 1, UV range,
inverse-bind x rest-world == identity, animation sampler lengths, quaternion norms,
and how far frame 0 of each animation is from the bind pose.
"""
import glob
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gladius_preview import load_glb, accessor, world_mats  # noqa: E402


def check(path):
    j, b = load_glb(path)
    res = dict(glb=path, errors=[], info={})
    W, parent = world_mats(j, {})
    for mi, m in enumerate(j['meshes']):
        for p in m['primitives']:
            A = p['attributes']
            nv = j['accessors'][A['POSITION']]['count']
            idx = accessor(j, b, p['indices'])
            if idx.max() >= nv:
                res['errors'].append('%s: index out of range' % m['name'])
            if 'TEXCOORD_0' in A:
                uv = accessor(j, b, A['TEXCOORD_0'])
                res['info'].setdefault('uv_range', []).append([round(float(uv.min()), 3), round(float(uv.max()), 3)])
            if 'JOINTS_0' in A:
                ji = accessor(j, b, A['JOINTS_0'])
                wt = accessor(j, b, A['WEIGHTS_0'])
                users = [n for n in j['nodes'] if n.get('mesh') == mi]
                nj = len(j['skins'][users[0]['skin']]['joints'])
                if ji.max() >= nj:
                    res['errors'].append('%s: joint index %d >= %d' % (m['name'], ji.max(), nj))
                dev = float(np.abs(wt.sum(1) - 1).max())
                if dev > 1e-3:
                    res['errors'].append('%s: weight sum off by %.4f' % (m['name'], dev))
    for s in j.get('skins', []):
        ibm = accessor(j, b, s['inverseBindMatrices']).astype(float).reshape(-1, 4, 4).transpose(0, 2, 1)
        worst = 0.0
        for q, k in enumerate(s['joints']):
            worst = max(worst, float(np.abs(W[k] @ ibm[q] - np.eye(4)).max()))
        res['info'].setdefault('ibm_rest_max_dev', []).append(round(worst, 6))
        if worst > 1e-3:
            res['errors'].append('skin %s: IBM x rest world deviates %.5f' % (s.get('name'), worst))
    frame0 = {}
    for an in j.get('animations', []):
        ts = accessor(j, b, an['samplers'][0]['input'])
        dmax_t, dmax_r = 0.0, 0.0
        for ch in an['channels']:
            s = an['samplers'][ch['sampler']]
            out = accessor(j, b, s['output'])
            if len(out) != len(accessor(j, b, s['input'])):
                res['errors'].append('%s: sampler length mismatch' % an['name'])
            nd = j['nodes'][ch['target']['node']]
            if ch['target']['path'] == 'rotation':
                nn = np.linalg.norm(out, axis=1)
                if np.abs(nn - 1).max() > 1e-3:
                    res['errors'].append('%s: non-unit quaternion' % an['name'])
                dmax_r = max(dmax_r, float(np.degrees(2 * np.arccos(min(1.0, abs(np.dot(out[0], nd['rotation'])))))))
            if ch['target']['path'] == 'translation':
                dmax_t = max(dmax_t, float(np.linalg.norm(out[0] - nd['translation'])))
        frame0[an['name']] = dict(frames=int(len(ts)), dur=round(float(ts[-1]), 3),
                                  frame0_max_move=round(dmax_t, 3), frame0_max_rot_deg=round(dmax_r, 2))
    res['info']['animations'] = frame0
    return res


def main():
    paths = []
    for a in sys.argv[1:] or ['donors/gladius']:
        paths += glob.glob(os.path.join(a, '*', '*.glb')) if os.path.isdir(a) else glob.glob(a)
    bad = 0
    out = []
    for p in sorted(paths):
        r = check(p)
        out.append(r)
        bad += bool(r['errors'])
        print('%-60s %s' % (os.path.basename(p), 'OK' if not r['errors'] else 'ERRORS: ' + '; '.join(r['errors'][:3])))
    print('%d files, %d with errors' % (len(out), bad))
    if len(sys.argv) > 1 and os.path.isdir(sys.argv[1]):
        with open(os.path.join(sys.argv[1], 'verify.json'), 'w') as f:
            json.dump(out, f, indent=1)


if __name__ == '__main__':
    main()
