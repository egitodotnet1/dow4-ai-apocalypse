"""titan_walk_export.py IN.npz OUT.twk : baked walk -> runtime file of DoW4-TitanWalk. Splits every part matrix into move / turn / scale, checks the error, measures the step length from the feet on the ground."""
import sys, struct
import numpy as np
z = np.load(sys.argv[1]); M = z["M"].astype(float); n, b = M.shape[:2]; T = M[:, :, :, 3]; A = M[:, :, :, :3]; S = np.linalg.norm(A, axis=2); R = A / np.maximum(S[:, :, None, :], 1e-9)
neg = np.linalg.det(A) < 0; R[neg, :, 0] *= -1; S[neg, 0] *= -1   # mirrored parts
shear = np.abs(np.einsum('fkab,fkac->fkbc', R, R) - np.eye(3)).max((0, 2, 3)); print('parts with shear over 0.02:', [(str(z['names'][k]), round(float(shear[k]), 2)) for k in np.where(shear > .02)[0]][:6])
def quat(m):
    q = np.empty(4); t = np.trace(m)
    if t > 0: s = np.sqrt(t + 1) * 2; q[:] = ((m[2,1]-m[1,2])/s, (m[0,2]-m[2,0])/s, (m[1,0]-m[0,1])/s, .25*s)
    else:
        i = int(np.argmax(np.diag(m))); j, k = (i+1) % 3, (i+2) % 3; s = np.sqrt(max(1e-12, 1 + m[i,i] - m[j,j] - m[k,k])) * 2; q[i] = .25*s; q[j] = (m[j,i]+m[i,j])/s; q[k] = (m[k,i]+m[i,k])/s; q[3] = (m[k,j]-m[j,k])/s
    return q / np.linalg.norm(q)
Q = np.array([[quat(R[f, k]) for k in range(b)] for f in range(n)])
for k in range(b):
    for f in range(1, n):
        if Q[f, k] @ Q[f-1, k] < 0: Q[f, k] *= -1
x, y, zz, w = Q[..., 0], Q[..., 1], Q[..., 2], Q[..., 3]; RR = np.stack([np.stack([1-2*(y*y+zz*zz), 2*(x*y-zz*w), 2*(x*zz+y*w)], -1), np.stack([2*(x*y+zz*w), 1-2*(x*x+zz*zz), 2*(y*zz-x*w)], -1), np.stack([2*(x*zz-y*w), 2*(y*zz+x*w), 1-2*(x*x+y*y)], -1)], -2)
subs = [s for s in range(64) if f"p{s}" in z]; L = float(z["length"]); worst = 0; low = []; 
for s in subs:
    P, B, W = z[f"p{s}"], z[f"b{s}"], z[f"w{s}"]; sel = np.arange(0, len(P), 7); V = np.hstack([P[sel], np.ones((len(sel), 1))])
    for f in (0, n//3, 2*n//3):
        a = np.einsum("vk,vkab,vb->va", W[sel], M[f][B[sel]], V); N = np.concatenate([RR[f] * S[f][:, None, :], T[f][:, :, None]], 2); c = np.einsum("vk,vkab,vb->va", W[sel], N[B[sel]], V); worst = max(worst, np.abs(a-c).max())
    foot = np.where(P[:, 1] < .35)[0]
    if len(foot): low.append((s, foot[::max(1, len(foot)//400)]))
pos = np.array([np.vstack([np.einsum("vk,vkab,vb->va", z[f"w{s}"][i], M[f][z[f"b{s}"][i]], np.hstack([z[f"p{s}"][i], np.ones((len(i), 1))])) for s, i in low]) for f in range(n)]); v = (np.roll(pos, -1, 0) - pos); ground = (pos[:, :, 1] < .3) & (np.roll(pos, -1, 0)[:, :, 1] < .3); back = -v[:, :, 2][ground]; stride = float(np.median(back)) * n; spread = np.percentile(back, [10, 90]) * n
with open(sys.argv[2], "wb") as o:
    o.write(b"TWK1" + struct.pack("<iiiff", n, b, len(subs), L, stride)); o.write(np.concatenate([T, Q, S], 2).astype("<f4").tobytes())
    for s in subs: o.write(struct.pack("<i", len(z[f"p{s}"]))); o.write(z[f"b{s}"].astype("<u2").tobytes()); o.write(z[f"w{s}"].astype("<f4").tobytes())
print(f"{sys.argv[2].split('/')[-1]}: {n} frames, {b} parts, error after splitting {worst:.3f}, step length a cycle {stride:.1f} (most ground points {spread[0]:.1f} to {spread[1]:.1f}), lowest point {pos[:, :, 1].min():.2f}, side drift of ground points {np.abs(v[:, :, 0][ground]).mean()*n:.2f}")
