# ua_teamcolour_fix.py - CB-066 (Directive 01, 2026-12-12): rebuild a UA (Dawn of War 1) team-colour texture for DoW4.
# Found 12-12 (offline renders in notes\directive01\cb066): for the Daemonette texture 'daemonets' two export faults stack -
#   1. the albedo PNG (decoded from the .rsh) is upside down against the model's UVs and the .wtp layers (the .wtp face layer lines up
#      with the face triangles; the flipped albedo gives a coherent body: corset, loincloth, leggings);
#   2. DoW1 paints team colour INTO black areas of the default layer (final = default + layer x team colour); the pack shipped the
#      default layer alone, so the skin (primary layer, R of __mask.png) stayed black - the review's 'black featureless faces'.
# This writes <dst>\<mat>__albedo.png = (flipped?) albedo x (1 - primary) + primary x colour, and copies the other files.
# usage: python -I ua_teamcolour_fix.py <src texture dir> <dst texture dir> <material> <r,g,b> [--flip-albedo]
import os
import shutil
import sys

import numpy as np
from PIL import Image


def main():
    src, dst, mat, rgb = sys.argv[1:5]
    flip = '--flip-albedo' in sys.argv
    colour = np.array([float(x) for x in rgb.split(',')], np.float64)
    os.makedirs(dst, exist_ok=True)
    for f in os.listdir(src):
        if not f.startswith(mat + '__albedo'):
            shutil.copy2(os.path.join(src, f), os.path.join(dst, f))
    alb = Image.open(os.path.join(src, mat + '__albedo.png'))
    has_alpha = alb.mode == 'RGBA'
    A = np.asarray(alb.convert('RGBA')).astype(np.float64)
    if flip:
        A = A[::-1]
    M = np.asarray(Image.open(os.path.join(src, mat + '__mask.png')).convert('RGB')).astype(np.float64) / 255.0
    if M.shape[:2] != A.shape[:2]:
        M = np.asarray(Image.fromarray((M * 255).astype(np.uint8)).resize((A.shape[1], A.shape[0]), Image.BILINEAR)).astype(np.float64) / 255.0
    p = M[..., :1]
    A[..., :3] = np.clip(A[..., :3] * (1.0 - p) + p * colour, 0, 255)
    out = Image.fromarray(A.astype(np.uint8), 'RGBA')
    out = out if has_alpha else out.convert('RGB')
    out.save(os.path.join(dst, mat + '__albedo.png'))
    print(f'{mat}: albedo{" flipped" if flip else ""} + primary layer x {tuple(int(c) for c in colour)} -> {dst} '
          f'({int((M[..., 0] > 0.02).sum())} texels coloured)')


if __name__ == '__main__':
    main()
