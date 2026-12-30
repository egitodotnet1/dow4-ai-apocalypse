"""glb_drop_meshes.py - copy a GLB without some of its meshes (12-12 plan step 3.4, OPUS).

    python -I tools/glb_drop_meshes.py IN.glb OUT.glb MESH_NAME [MESH_NAME ...]

Gladius vehicle exports carry every wargear mesh, the upgrade-only ones too (report.json 'requiredUpgrade': the Rhino's Havoc
launcher, the Predator's heavy-bolter sponsons, the Baneblade's extra bolters and lascannons); bound as is, they would stack on
the default guns. This drops the named meshes: their entries leave 'meshes', the nodes that pointed at them lose 'mesh' / 'skin',
and every other mesh index is renumbered. Buffers, accessors, skins and textures are copied unchanged (the dropped meshes' data
stays in the BIN chunk, unreferenced).
"""
import json
import struct
import sys


def main(src, dst, names):
    d = open(src, 'rb').read()
    jl = struct.unpack_from('<I', d, 12)[0]
    j = json.loads(d[20:20 + jl])
    rest = d[20 + jl:]
    have = [m.get('name') for m in j['meshes']]
    missing = [n for n in names if n not in have]
    if missing: raise SystemExit(f'meshes not found: {missing}; have {have}')
    keep = [i for i, m in enumerate(j['meshes']) if m.get('name') not in names]
    remap = {old: new for new, old in enumerate(keep)}
    j['meshes'] = [j['meshes'][i] for i in keep]
    for n in j['nodes']:
        if 'mesh' in n:
            if n['mesh'] in remap: n['mesh'] = remap[n['mesh']]
            else: n.pop('mesh'); n.pop('skin', None)
    js = json.dumps(j, separators=(',', ':')).encode('utf-8')
    js += b' ' * ((4 - len(js) % 4) % 4)
    out = b'glTF' + struct.pack('<II', 2, 12 + 8 + len(js) + len(rest)) + struct.pack('<I', len(js)) + b'JSON' + js + rest
    open(dst, 'wb').write(out)
    print(json.dumps({'out': dst, 'dropped': names, 'kept': [m.get('name') for m in j['meshes']]}))


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2], sys.argv[3:])
