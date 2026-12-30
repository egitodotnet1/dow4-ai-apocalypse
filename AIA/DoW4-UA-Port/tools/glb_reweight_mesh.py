"""glb_reweight_mesh.py - bind every vertex of a named mesh 100 % to one joint, in place (12-12 plan step 3.3, OPUS).

    python -I tools/glb_reweight_mesh.py IN.glb OUT.glb MESH=JOINT [MESH=JOINT ...]

Gladius weapon meshes come out of the converter skinned to the torso (T222: the Chaos Lord's plasma pistol on pelvis + spine floated off
his hand once the arm was re-posed; a 24-vertex hammer piece stayed at the hip). This rewrites only the JOINTS_0 / WEIGHTS_0 data of the
named meshes (same accessors, same sizes) in the BIN chunk; the JSON chunk and every other byte are copied unchanged, so the bind pose,
positions, UVs and textures stay as they were and the weapon keeps its exact place relative to the hand.
"""
import json
import struct
import sys

import numpy as np

CT = {5121: np.uint8, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}


def main(src, dst, pairs):
    d = bytearray(open(src, 'rb').read())
    jl = struct.unpack_from('<I', d, 12)[0]
    j = json.loads(bytes(d[20:20 + jl]))
    bin0 = 20 + jl + 8                                   # BIN chunk data start
    sk = j['skins'][0]
    jname = {j['nodes'][n]['name']: k for k, n in enumerate(sk['joints'])}
    want = dict(p.split('=', 1) for p in pairs)
    done = []
    for m in j['meshes']:
        if m.get('name') not in want: continue
        jn = want[m['name']]
        if jn not in jname: raise SystemExit(f'no joint {jn!r} in the skin')
        ji = jname[jn]
        for pr in m['primitives']:
            for attr, value in (('JOINTS_0', None), ('WEIGHTS_0', None)):
                a = j['accessors'][pr['attributes'][attr]]; bv = j['bufferViews'][a['bufferView']]
                dt = np.dtype(CT[a['componentType']]); n = a['count']
                stride = bv.get('byteStride', 4 * dt.itemsize); off = bin0 + bv.get('byteOffset', 0) + a.get('byteOffset', 0)
                for i in range(n):
                    o = off + i * stride
                    if attr == 'JOINTS_0':
                        vals = np.array([ji, 0, 0, 0], dt)
                    elif a['componentType'] == 5126:
                        vals = np.array([1.0, 0.0, 0.0, 0.0], dt)
                    else:                                  # normalized integer weights
                        vals = np.array([np.iinfo(dt).max, 0, 0, 0], dt)
                    d[o:o + 4 * dt.itemsize] = vals.tobytes()
            done.append((m['name'], jn, j['accessors'][pr['attributes']['POSITION']]['count']))
    missing = set(want) - {x[0] for x in done}
    if missing: raise SystemExit(f'meshes not found: {sorted(missing)}')
    open(dst, 'wb').write(bytes(d))
    print(json.dumps({'out': dst, 'reweighted': done}))


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2], sys.argv[3:])
