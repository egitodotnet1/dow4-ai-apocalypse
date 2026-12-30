# add_normals.py - CB060.HQ variant D (12-13, his OK; T271d): write ModKit normal maps beside a bound unit's body textures.
# For every <name>.png in the bind folder with a source <name>_normal.png (SM2 export), writes <name>.normal.png at the albedo's size:
# decoded to vectors, green flipped (SM2 normals are DirectX; Unity wants +Y up - measured corr(G, dH/dy down) = -0.15), resized per
# component, re-normalised (averaged normals come out short), re-encoded. ModKit binds '<texture>.normal.png' as _NormalMap with the
# tangent-space keyword on (T271c / T271d texmem).
# usage: python -I add_normals.py <bind texture folder> <source texture folder>
import os
import sys

import numpy as np
from PIL import Image


def main():
    dst, src = sys.argv[1], sys.argv[2]
    n = 0
    for f in sorted(os.listdir(dst)):
        if not f.endswith('.png') or f.endswith('.normal.png'):
            continue
        s = os.path.join(src, f[:-4] + '_normal.png')
        if not os.path.exists(s):
            continue
        size = Image.open(os.path.join(dst, f)).size
        m = np.asarray(Image.open(s).convert('RGB')).astype(np.float32) / 127.5 - 1.0
        m[..., 1] = -m[..., 1]
        ch = [np.asarray(Image.fromarray(m[..., k]).resize(size, Image.LANCZOS)) for k in range(3)]
        d = np.stack(ch, -1)
        d /= np.maximum(np.linalg.norm(d, axis=-1, keepdims=True), 1e-6)
        Image.fromarray(np.clip((d + 1.0) * 127.5, 0, 255).round().astype(np.uint8)).save(os.path.join(dst, f[:-4] + '.normal.png'))
        n += 1
    print(f'normal maps: {n} written in {dst}')


if __name__ == '__main__':
    main()
