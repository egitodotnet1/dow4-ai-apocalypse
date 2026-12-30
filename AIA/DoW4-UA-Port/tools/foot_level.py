# foot_level.py - 2026-12-14 (foot tilt fix, step 2; OMEN FABLE's "level the sole about the ankle joint"): post-process an .mkskin so each foot's
# sole is level and sits at the host sole height. Per side: the vertices riding <S>_ankle_JNT / <S>_toe_JNT (blend weight w = their summed skin
# weight) are rotated about the host ankle joint's rest position around the lateral (X) axis by the angle that makes the lowest-surface slope
# heel -> toe (tools\foot_tilt_check.py method) zero, then lifted / lowered so the lowest foot point sits at --sole (m); each vertex moves by its
# weight w, so the boot top blends into the shin. Normals rotate with the vertices. Weights, bones and binds are unchanged.
#   python -I foot_level.py <in.mkskin> <out.mkskin> [--sole -0.037] [--keep-height]
import argparse, os, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mkskin_io

def contacts(q):
    # 12-14 (OMEN FABLE): judge the foot by its two contact points, not the six-slice fit (a raised heel block or stepped sole reads as
    # tilted while the boot stands flat): the lowest point of the heel sixth and of the toe sixth along +z
    z0, z1 = q[:, 2].min(), q[:, 2].max(); d = (z1 - z0) / 6
    heel = q[q[:, 2] <= z0 + d]; toe = q[q[:, 2] >= z1 - d]
    h = heel[heel[:, 1].argmin()]; t = toe[toe[:, 1].argmin()]
    return h, t

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("src"); ap.add_argument("dst"); ap.add_argument("--sole", type=float, default=-0.037)
    ap.add_argument("--keep-height", action="store_true"); a = ap.parse_args()
    s = mkskin_io.read(a.src); v = s["verts"].copy(); names = s["names"]
    P = v["p"].astype(np.float64); N = v["n"].astype(np.float64)
    for side in "LR":
        ids = [names.index(n) for n in (f"{side}_ankle_JNT", f"{side}_toe_JNT") if n in names]
        if not ids or f"{side}_ankle_JNT" not in names: print(side, "no ankle bone"); continue
        w = np.zeros(len(v))
        for k in range(4):
            for b in ids: w += np.where(v["bi"][:, k] == b, v["bw"][:, k], 0.0)
        dom = w > 0.5
        if dom.sum() < 12: print(side, "too few foot verts"); continue
        piv = np.linalg.inv(s["binds"][names.index(f"{side}_ankle_JNT")].astype(np.float64))[:3, 3]   # ankle joint rest position
        total = 0.0
        for it in range(3):   # 12-14: the lowest contacts change as the foot turns -> repeat until heel and toe are within 1 cm (max 3)
            h, t = contacts(P[dom])
            if abs(h[1] - t[1]) <= 0.01:   # standing on heel and toe within 1 cm: leave the pitch alone
                if it == 0: print(f"{side}: heel {h[1]:+.3f} / toe {t[1]:+.3f} m within 1 cm - pitch kept")
                break
            th = float(np.arctan2(t[1] - h[1], t[2] - h[2]))            # > 0 = toe contact higher than heel (toes up)
            th = float(np.clip(th, -np.radians(20) - total, np.radians(20) - total))   # cap the TOTAL turn at 20 deg
            total += th
            c, sn = np.cos(th), np.sin(th)
            R = np.array([[1, 0, 0], [0, c, -sn], [0, sn, c]])          # rotation about X by th: brings the toe contact to the heel's level
            rot = (P - piv) @ R.T + piv; nrot = N @ R.T
            P = P + w[:, None] * (rot - P); N = N + w[:, None] * (nrot - N)
        th = total
        if not a.keep_height:
            low = P[dom][:, 1].min(); dy = a.sole - low; P[:, 1] += w * dy
        print(f"{side}: contact-line pitch {np.degrees(th):+.1f} deg levelled about {piv.round(3)}; lowest now {P[dom][:, 1].min():+.3f} m; {int(dom.sum())} foot verts, {int((w > 0).sum())} weighted")
    nn = np.linalg.norm(N, axis=1, keepdims=True); N = N / np.maximum(nn, 1e-9)
    mkskin_io.write(a.dst, names, s["binds"], P.astype(np.float32), N.astype(np.float32), v["uv"], v["bi"], v["bw"], s["idx"], s["slots"])
    print("->", a.dst)

if __name__ == "__main__":
    main()
