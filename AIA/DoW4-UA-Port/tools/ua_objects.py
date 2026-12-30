# bakes every solid object of the UA map (rocks, walls, towers, bridges, titan cannon) into DoW4 world space, one mesh per texture
# out: ua8_objects.bin  'AIAO' int32 groups; per group: int32 namelen, name, int32 nv, int32 ni, nv*3 pos, nv*3 normal, nv*2 uv (float32), ni int32
import sys,os,math,json,struct,collections,numpy as np
from PIL import Image
sys.path.insert(0,"tools"); import sgb_map as S; from whm_read import WhmModel; import whm2mkm as W2, whm_tex as WT
O=r"staging\ua8_objects"; L=json.load(open(r"staging\aiamap_0.5.1\aiamap\ua8_prism6p.json",encoding="utf-8")); sc=L["scale"]; ox,oz=L["offset"]; out=sys.argv[1]; os.makedirs(out,exist_ok=True)
F={}
for r,_,fs in os.walk(O+r"\whm"):
    for f in fs:
        if f.lower().endswith(".whm"): F[f[:-4].lower()]=os.path.join(r,f)
TX={}
for r,_,fs in os.walk(O+r"\whm"):
    for f in fs:
        if f.lower().endswith((".rsh",".dds",".tga")): TX[os.path.splitext(f)[0].lower()]=os.path.join(r,f)
alias={"titan_cannon_main_01":"titan_cannon_main"}
def model(n):
    p=F.get(alias.get(n,n)); 
    if not p: return None
    m=WhmModel(p); 
    try: vis,_=W2.pick_visibility(m,None,None)
    except Exception: vis={s.name for s in m.slices}
    R=[]; seen=set()
    for s in m.slices:
        if s.name in seen or s.name not in vis or s.name.lower().startswith("placeholder"): continue
        seen.add(s.name)
        for g in s.groups:
            if len(g["idx"]): t=m.textures.get(g["texture"],g["texture"]); R.append((os.path.basename(t.replace("\\","/")).lower(),s.pos.astype(np.float64),s.nrm.astype(np.float64),s.uv.astype(np.float64),np.asarray(g["idx"]).reshape(-1,3)))
    return R
m=S.parse_sgb(r"staging\maps\8p_ultimate_apocalypse.sgb"); m=m[0] if isinstance(m,tuple) else m
solid={o["id"] for o in json.load(open(r"maps\8p_ultimate_apocalypse.json",encoding="utf-8"))["world_objects"]}; G=collections.defaultdict(lambda:[[],[],[],[],0]); C={}; cnt=collections.Counter(); miss=collections.Counter(); hgt=[]
for e in m["entities"]:
    if e["id"] not in solid: continue
    n=m["blueprints"][e["bp"]].split("\\")[-1].replace(".rgd","").lower()
    if n not in C: C[n]=model(n)
    if C[n] is None: miss[n]+=1; continue
    rot=np.array(e["rot"],float).reshape(3,3); x,y,z=e["pos"]; cnt[n]+=1
    for t,P,N,U,I in C[n]:
        lo=P@rot; nn=N@rot; ys=L.get("yscale",sc); hs=ys if n.startswith("titan") else sc      # heights have their own scale on the huge map; the titan cannon keeps its shape
        X=ox+sc*z+hs*lo[:,2]; Z=-(oz+sc*x+hs*lo[:,0]); Y=(y-21)*ys+ys*lo[:,1]; q=G[t]; q[3].append(I+q[4]); q[4]+=len(P); q[0].append(np.c_[X,Y,Z]); q[1].append(np.c_[nn[:,2],nn[:,1],-nn[:,0]]); q[2].append(np.c_[U[:,0],1-U[:,1]])
    hgt.append((n,round(float(min((P@rot)[:,1].min() for _,P,_,_,_ in C[n])),2)))
b=b"AIAO"+struct.pack("<i",len(G)); tot=0
for t,q in G.items():
    P,N,U,I=np.concatenate(q[0]),np.concatenate(q[1]),np.concatenate(q[2]),np.concatenate(q[3]); N/=np.maximum(np.linalg.norm(N,axis=1,keepdims=True),1e-6); nb=t.encode(); b+=struct.pack("<i",len(nb))+nb+struct.pack("<ii",len(P),I.size)+P.astype("<f4").tobytes()+N.astype("<f4").tobytes()+U.astype("<f4").tobytes()+I.astype("<i4").tobytes(); tot+=len(I)
    # facing check: does the winding agree with the stored normals (Unity: clockwise = front)
    a,bb,c=P[I[:,0]],P[I[:,1]],P[I[:,2]]; fn=np.cross(bb-a,c-a); ag=float((np.einsum("ij,ij->i",fn,N[I[:,0]])>0).mean())
    im=None
    if t in TX:
        im=WT.load_texture(TX[t]).convert("RGB"); mean=float(np.asarray(im).mean()); g=min(1.0,math.log(45/255)/math.log(max(mean,1)/255)) if mean<25 else 1.0; im=im.point([min(255,round(255*(v/255)**g)) for v in range(256)]*3) if g<1 else im; im.save(os.path.join(out,"obj_"+t+".jpg"),quality=93)
    print(f"{t:26s} {len(P):7d} points {len(I):7d} triangles, winding agrees {ag:.2f}, texture {im.size if im else 'MISSING'}")
open(os.path.join(out,"ua8_objects.bin"),"wb").write(b); print("placed",sum(cnt.values()),dict(cnt)); print("no model:",dict(miss)); print("triangles",tot,"file MB",round(len(b)/1e6,1))
