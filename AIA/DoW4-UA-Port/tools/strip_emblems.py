"""Strip Imperial emblems from a Gladius bl_paint texture (12-12, CB-059a: aquilas showed on the Black Legion Predator / Vindicator / Baneblade).

Two kinds, both measured on the Predator hull 12-12:
  (1) emblems that are HOLES in the team-colour mask (the big aquila: mask 46 inside vs 187 on its panel) - holes (after a 5 px closing
      seals hairline panel lines) of
      600..8000 px (the Vindicator aquila is 887) whose texels are brighter (+18) and greyer (sat < 30) than the panel ring around them -> added to the mask and inpainted;
  (2) bright emblems INSIDE the mask (the winged skull: the bake keeps the albedo's shading, so white stays light on black) - mask texels
      70+ above a wide (121 px) median of the mask's own brightness, in compact blobs (>= 150 px, fill >= 0.25 of the box, both sides
      >= 8 px; thin bevel highlights fail this) -> inpainted.
Writes <mat>_albedo.png / <mat>_cc_mask.png in place; the originals go to ..\\bl_paint_before_cb059\\ once. Prints what it took.
Run: python -I tools\\strip_emblems.py <bl_paint dir> [--mat NAME ...]
"""
import argparse, os, shutil
import numpy as np, cv2
from PIL import Image
ap = argparse.ArgumentParser(); ap.add_argument('dir'); ap.add_argument('--mat', nargs='*'); a = ap.parse_args()
def holes(M):
    pad = cv2.copyMakeBorder((~M).astype(np.uint8), 1, 1, 1, 1, cv2.BORDER_CONSTANT, value=1)
    msk = np.zeros((pad.shape[0] + 2, pad.shape[1] + 2), np.uint8); cv2.floodFill(pad, msk, (0, 0), 2)
    return pad[1:-1, 1:-1] == 1
bak = os.path.join(os.path.dirname(os.path.abspath(a.dir)), 'bl_paint_before_cb059'); os.makedirs(bak, exist_ok=True)
mats = a.mat or sorted(f[:-len('_cc_mask.png')] for f in os.listdir(a.dir) if f.endswith('_cc_mask.png'))
for m in mats:
    ap_, mp_ = os.path.join(a.dir, m + '_albedo.png'), os.path.join(a.dir, m + '_cc_mask.png')
    for p in (ap_, mp_):
        if not os.path.exists(os.path.join(bak, os.path.basename(p))): shutil.copy2(p, bak)
    A = np.asarray(Image.open(os.path.join(bak, m + '_albedo.png')).convert('RGB')).copy()
    MR = np.asarray(Image.open(os.path.join(bak, m + '_cc_mask.png')).convert('RGB')).copy()
    if A.shape[:2] != MR.shape[:2]: print(m, 'albedo / mask sizes differ - skipped'); continue
    M = MR[..., 0] > 128; L = cv2.cvtColor(A, cv2.COLOR_RGB2GRAY)
    Mc = cv2.morphologyEx(M.astype(np.uint8), cv2.MORPH_CLOSE, np.ones((5, 5), np.uint8)) > 0   # seal hairline panel lines that leak a hole out (Vindicator aquila)
    H = holes(Mc) & ~M; n, lab, st, _ = cv2.connectedComponentsWithStats(H.astype(np.uint8), 8)
    h1 = np.zeros_like(M); took1 = []
    for k in range(1, n):
        ar = st[k, cv2.CC_STAT_AREA]
        if ar < 600 or ar > 8000: continue
        r = (cv2.dilate((lab == k).astype(np.uint8), np.ones((7, 7), np.uint8)) > 0) & M
        if not r.any(): continue
        sel = lab == k; sat = (A[sel].max(1).astype(int) - A[sel].min(1)).mean()
        if L[sel].mean() > L[r].mean() + 18 and sat < 30: h1 |= sel; took1.append((int(ar), st[k, :2].tolist()))
    Lm = L.copy(); Lm[~M] = int(np.median(L[M])) if M.any() else 0
    E = M & (L.astype(int) > cv2.medianBlur(Lm, 121).astype(int) + 70) & (A.min(2) > 100)
    n2, lab2, st2, _ = cv2.connectedComponentsWithStats(E.astype(np.uint8), 8); e2 = np.zeros_like(M); took2 = []
    for k in range(1, n2):
        x, y, w, h, ar = st2[k]
        if ar >= 150 and w >= 8 and h >= 8 and ar / float(w * h) >= 0.25: e2 |= lab2 == k; took2.append((int(ar), [int(x), int(y)]))
    fix = cv2.dilate((h1 | e2).astype(np.uint8), np.ones((5, 5), np.uint8)) > 0
    fix &= cv2.dilate((M | h1).astype(np.uint8), np.ones((3, 3), np.uint8)) > 0
    R = cv2.inpaint(A, fix.astype(np.uint8), 9, cv2.INPAINT_TELEA)
    MR2 = MR.copy(); MR2[h1 | (cv2.dilate(h1.astype(np.uint8), np.ones((3, 3), np.uint8)) > 0), 0] = 255
    Image.fromarray(R).save(ap_); Image.fromarray(MR2).save(mp_)
    print(f'{m}: mask holes {took1}; bright blobs {took2}; texels inpainted {int(fix.sum())}')
