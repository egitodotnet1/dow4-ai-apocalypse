"""titan_walk_bake.py - original Dominus walk for our rigid Titan bodies. Offline, read only on the donors and the shipped pack.
Usage: python -I titan_walk_bake.py IN.glb SHIPPED.mkmesh WALK.anim OUT.npz [--pick "MOUNT=WEAPON" ...] [--ship-anim IDLE.anim --ship-time T] [--fps 15]
Every vertex of the shipped mesh gets up to 4 bones (glb nodes / skin joints) and weights; every bone gets one matrix per frame that moves it from the SHIPPED pose to the walk pose (Unity space, metres of the mesh file).
"""
import argparse, os, re, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from glb2mkm import load_glb, accessor, local_matrix, parse_anim, sample, DEFAULT_EXCLUDE, safe
import mkm_read
def read_mkm(p):
    m = mkm_read.read_mkmesh(p); m = m[0] if isinstance(m, tuple) else m; return m
F = np.diag([-1.0, 1, 1, 1])
def setup(j, picks):
    N = j["nodes"]; par = {c: i for i, n in enumerate(N) for c in n.get("children", [])}; roots = [i for i in range(len(N)) if i not in par]; path = [""] * len(N); order = []
    st = [(r, "") for r in roots]
    while st:
        i, pp = st.pop(); nm = N[i].get("name", ""); path[i] = pp + "/" + nm if pp else nm; order.append(i); st += [(c, path[i]) for c in N[i].get("children", [])]
    ex = [re.compile(x) for x in DEFAULT_EXCLUDE]; forced = set()
    for i, n in enumerate(N):
        nm = n.get("name", ""); segs = path[i].split("/")
        if any(rx.search(s) for s in segs for rx in ex): continue
        for m, w in picks:
            if nm == w and m in segs[:-1]:
                x = i
                while x is not None: forced.add(x); x = par.get(x)
    en = {}
    for i in order:
        n = N[i]; off = bool(n.get("extras", {}).get("inactive_in_prefab")); f = i in forced; p = par.get(i); en[i] = (True if p is None else en[p] or f) and (not off or f) and not any(x.search(n.get("name", "")) for x in ex)
    return N, par, path, order, en
def pose(N, par, path, order, anim, T):
    W = [None] * len(N)
    for i in order:
        nd = N[i]; loc = nd; ak = anim.get(path[i].split("/", 1)[1] if "/" in path[i] else "") if anim else None
        if ak:
            loc = {k: v for k, v in nd.items() if k != "matrix"}
            if "matrix" in nd: M = local_matrix(nd); loc["translation"] = list(M[:3, 3]); loc["scale"] = [np.linalg.norm(M[:3, c]) for c in range(3)]
            r, p, s = (sample(ak.get(c), T) for c in "rps")
            if r: loc["rotation"] = [r[0], -r[1], -r[2], r[3]]
            if p: loc["translation"] = [-p[0], p[1], p[2]]
            if s: loc["scale"] = list(s)
        L = local_matrix(loc); p = par.get(i); W[i] = L if p is None else W[p] @ L
    return W
def mesh(j, binc, N, en, W):
    """same order as glb2mkm: per material, per node. -> {material: (positions in Unity space, bone ids, weights, rest vertex)}"""
    G = {}; mats = j.get("materials", [])
    for i, nd in enumerate(N):
        if "mesh" not in nd or not en[i]: continue
        me = j["meshes"][nd["mesh"]]
        if nd.get("name", "").startswith("LOOK AT") and sum(j["accessors"][p["attributes"]["POSITION"]]["count"] for p in me["primitives"]) <= 64: continue
        sk = j["skins"][nd["skin"]] if "skin" in nd else None
        if sk: ibm = accessor(j, binc, sk["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1); jm = np.stack([W[q] @ ibm[k] for k, q in enumerate(sk["joints"])])
        for pr in me["primitives"]:
            mi = pr.get("material", -1); nm = mats[mi].get("name", "") if mi >= 0 else "default"
            if pr.get("mode", 4) != 4 or "holographic" in nm.lower(): continue
            at = pr["attributes"]; P = accessor(j, binc, at["POSITION"])[:, :3]; Ph = np.hstack([P, np.ones((len(P), 1))])
            if sk and "JOINTS_0" in at:
                J = accessor(j, binc, at["JOINTS_0"]).astype(int); w = accessor(j, binc, at["WEIGHTS_0"]).astype(float); w /= np.maximum(w.sum(1, keepdims=True), 1e-9); Q = np.einsum("vk,vkab,vb->va", w, jm[J], Ph)[:, :3]; B = np.array(sk["joints"])[J]
            else: Q = (Ph @ W[i].T)[:, :3]; B = np.full((len(P), 4), i); w = np.tile([1.0, 0, 0, 0], (len(P), 1))
            Q = Q.copy(); Q[:, 0] *= -1; g = G.setdefault(mi, [safe(nm), [], [], []]); g[1].append(Q); g[2].append(B); g[3].append(w)
    return {g[0]: (np.vstack(g[1]), np.vstack(g[2]), np.vstack(g[3])) for g in G.values()}
if __name__ == "__main__":
    ap = argparse.ArgumentParser(); [ap.add_argument(x) for x in ("glb", "shipped", "walk", "out")]; ap.add_argument("--pick", action="append", default=[]); ap.add_argument("--ship-anim"); ap.add_argument("--ship-time", type=float, default=0); ap.add_argument("--fps", type=float, default=15); ap.add_argument("--check", action="store_true"); a = ap.parse_args()
    j, binc = load_glb(a.glb); S = setup(j, [tuple(x.strip() for x in p.split("=", 1)) for p in a.pick]); N, par, path, order, en = S
    sh = read_mkm(a.shipped); Wn = pose(N, par, path, order, parse_anim(a.ship_anim) if a.ship_anim else None, a.ship_time); G = mesh(j, binc, N, en, Wn)
    subs = sh.submeshes; ms = sh.materials; worst = 0; tot = same = 0
    for s in subs:
        nm = ms[s["material"]]["name"]; V = np.array(s["pos"], float)[:, :3]; g = G.get(nm)
        if g is None: print("shipped material not in the donor:", nm, len(V)); continue
        if len(g[0]) == len(V): d = np.abs(g[0] - V).max(1); same += (d < 0.02).sum(); worst = max(worst, d.max()); print(f"{nm}: {len(V)} points, same count, {100*(d<0.02).mean():.1f} % on the same spot, worst {d.max():.2f}")
        else: print(f"{nm}: shipped {len(V)}, donor {len(g[0])} points, y {g[0][:,1].min():.1f}..{g[0][:,1].max():.1f}")
        tot += len(V)
    print("donor materials not shipped:", [k for k in G if k not in {ms[s['material']]['name'] for s in subs}], f"| together {same} of {tot} points on the same spot")
    if a.check: sys.exit()
    an = parse_anim(a.walk); T1 = max(k[-1][0] for b in an.values() for k in b.values() if k); n = int(round(T1 * a.fps)); used = sorted({int(b) for g in G.values() for b, w in zip(g[1].ravel(), g[2].ravel()) if w > 1e-4}); ix = {b: k for k, b in enumerate(used)}
    M = np.zeros((n, len(used), 3, 4), np.float32); WN = [np.linalg.inv(Wn[b]) for b in used]
    for f in range(n):
        W = pose(N, par, path, order, an, f / n * T1)
        for k, b in enumerate(used): M[f, k] = (F @ W[b] @ WN[k] @ F)[:3]
    out = {}; miss = 0
    for si, s in enumerate(subs):
        nm = ms[s["material"]]["name"]; P, B, w = G[nm]; out[f"b{si}"] = np.vectorize(lambda x: ix.get(int(x), 0))(B).astype(np.uint16); out[f"w{si}"] = w.astype(np.float32); out[f"p{si}"] = np.array(s["pos"], np.float32)[:, :3]; out[f"i{si}"] = np.array(s["idx"]).astype(np.int32); out[f"m{si}"] = np.array(nm)
    np.savez_compressed(a.out, M=M, names=np.array([path[b].split("/")[-1] for b in used]), length=T1, **out); print(f"baked {n} frames over {T1:.2f} s, {len(used)} moving parts -> {a.out}, {os.path.getsize(a.out)//1024} KB")
    nms = [path[b].split("/")[-1] for b in used]
    for side in ("LH", "RH"):
        c = [k for k, x in enumerate(nms) if x == f"Bone{side} Foot"] or [k for k, x in enumerate(nms) if side in x and "Foot" in x]
        if c: o = np.append(F[:3, :3] @ Wn[used[c[0]]][:3, 3], 1); q = np.array([M[f, c[0]] @ o for f in range(n)]); print(side, nms[c[0]], "forward", np.round(q[:, 2], 1).tolist()[::3], "height", np.round(q[:, 1] - q[:, 1].min(), 2).tolist()[::3])
