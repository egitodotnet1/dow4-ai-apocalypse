# lava cracks as real geometry: the course comes from the old 128 x 256 vein decals (centre lines), the width is given in real metres and does not grow with the map
# python ua_veins.py <ua8_ground.bin> <out veins.bin> <picture>
# file 'AIAV' int32 parts; each part: int32 kind (0 crust, 1 dull red edge, 2 hot core, 3 strip with the lava picture across), int32 nv, int32 ni, nv*(3 pos, 3 normal, 2 uv) float32 world, ni int32
import sys,os,struct,math,numpy as np,cv2
from PIL import Image
gb,outp,pic=sys.argv[1:4]; sys.argv=["ua_ground.py","none"]; sys.path.insert(0,"tools"); import ua_ground as G
VE=("chaos_vein_01","chaos_vein_02","chaos_vein_04"); rng=np.random.default_rng(40000); UP=4; W_FAC=.19; W_MIN,W_MAX=.13,.62      # owner 12-15 20:15: thinner
b=open(gb,"rb").read(); n,s,ox,oz,half=struct.unpack_from("<i4f",b,4); H=np.frombuffer(b,"<f4",n*n,24).reshape(n,n)
def height(u,v): x=np.clip((u+half)/(2*half)*(n-1),0,n-1.001); y=np.clip((v+half)/(2*half)*(n-1),0,n-1.001); i,j=y.astype(int),x.astype(int); a,c=y-i,x-j; return (H[i,j]*(1-c)+H[i,j+1]*c)*(1-a)+(H[i+1,j]*(1-c)+H[i+1,j+1]*c)*a
def thin(m):
    m=np.pad(m.astype(np.uint8),1)
    while True:
        ch=0
        for st in(0,1):
            P=[np.roll(m,r,(0,1)) for r in((1,0),(1,-1),(0,-1),(-1,-1),(-1,0),(-1,1),(0,1),(1,1))]; B=sum(p.astype(int) for p in P); A=sum(((P[i]==0)&(P[(i+1)%8]==1)).astype(int) for i in range(8))
            c=(P[0]*P[2]*P[4]==0)&(P[2]*P[4]*P[6]==0) if st==0 else (P[0]*P[2]*P[6]==0)&(P[0]*P[4]*P[6]==0); k=(m==1)&(B>=2)&(B<=6)&(A==1)&c; ch+=k.sum(); m=np.where(k,0,m)
        if not ch: return m[1:-1,1:-1]
def trace(sk):
    S={(int(y),int(x)) for y,x in zip(*np.nonzero(sk))}; nb=lambda p:[(p[0]+a,p[1]+c) for a in(-1,0,1) for c in(-1,0,1) if (a or c) and (p[0]+a,p[1]+c) in S and not (a and c and ((p[0]+a,p[1]) in S or (p[0],p[1]+c) in S))]; node={p for p in S if len(nb(p))!=2}; used=set(); L=[]
    for p in node:
        for q in nb(p):
            if (p,q) in used: continue
            path=[p,q]; used|={(p,q),(q,p)}
            while path[-1] not in node:
                nx=[r for r in nb(path[-1]) if r!=path[-2] and (path[-1],r) not in used]
                if not nx: break
                used|={(path[-1],nx[0]),(nx[0],path[-1])}; path.append(nx[0])
            e0,e1=len(nb(path[0]))==1,len(nb(path[-1]))==1
            if len(path)>=(26 if e0 or e1 else 3): L.append((path,e0,e1))
    return L
SRC={}
for t in VE:
    nm=next((d["tex"] for d in G.m["decals"] if d["tex"].endswith("chaos/"+t)),None) or next(d["tex"] for d in G.m["decals"] if d["tex"].endswith(t)); im=np.asarray(G.tex(nm)).astype(np.float32)/255; w0,h0=im.shape[1],im.shape[0]
    sig=im[...,3]*np.clip((im[...,0]-.25)*2.2,0,1); sig=cv2.resize(sig,(w0*UP,h0*UP),interpolation=cv2.INTER_CUBIC); sig=cv2.GaussianBlur(sig,(0,0),2.2); m=(sig>.17).astype(np.uint8); nl,lab,st,_=cv2.connectedComponentsWithStats(m); m=np.isin(lab,[k for k in range(1,nl) if st[k,4]>900]).astype(np.uint8)
    dt=cv2.distanceTransform(m,cv2.DIST_L2,5); sk=thin(m); L=trace(sk); SRC[t]=[(np.array([((x+.5)/UP-w0/2,(y+.5)/UP-h0/2) for y,x in p]),cv2.blur(np.array([[dt[y,x]/UP for y,x in p]],np.float32),(9,1))[0],e0,e1) for p,e0,e1 in L]; print(t,(w0,h0),len(L),"branches")
def chaikin(P,k=2):
    for _ in range(k):
        if len(P)<3: return P
        q=P[:-1]*.75+P[1:]*.25; r=P[:-1]*.25+P[1:]*.75; P=np.vstack([P[:1],np.stack([q,r],1).reshape(-1,P.shape[1]),P[-1:]])
    return P
from collections import defaultdict; V=defaultdict(list); I=defaultdict(list); off=defaultdict(int); total=0; lines=[]
for d in G.m["decals"]:
    t=d["tex"].split("/")[-1]
    if t not in VE: continue
    f=d["scale"]; a=d["rot"]; ca,sa=math.cos(a),math.sin(a)
    for P,R,e0,e1 in SRC[t]:
        step=7; idx=list(range(0,len(P),step)); idx=idx if idx[-1]==len(P)-1 else idx+[len(P)-1]
        if len(idx)<2: continue
        x,y=P[idx,0]*f,P[idx,1]*f; X=d["x"]+x*ca+y*sa; Z=d["z"]-(-x*sa+y*ca); Q=chaikin(np.c_[X,Z,R[idx]*f*2*s*W_FAC],3)      # UA metres, width in DoW4 metres
        Q=Q[(np.abs(Q[:,0])<half-2)&(np.abs(Q[:,1])<half-2)]
        if len(Q)<2: continue
        wx,wz=ox+s*Q[:,1],-(oz+s*Q[:,0]); seg=np.r_[0,np.cumsum(np.hypot(np.diff(wx),np.diff(wz)))]
        if seg[-1]<(7 if e0 or e1 else 1): continue      # no tiny side twigs
        k=max(4,int(seg[-1]/(.6 if np.clip(Q[:,2],W_MIN,W_MAX).mean()>.24 else .95))+1); ck=int(np.clip((u0:=(Q[:,0].mean()+half)/(2*half))*6,0,5))*6+int(np.clip((Q[:,1].mean()+half)/(2*half)*6,0,5)); g=np.linspace(0,seg[-1],k); wx,wz,wd=np.interp(g,seg,wx),np.interp(g,seg,wz),np.interp(g,seg,Q[:,2]); u,v=np.interp(g,seg,Q[:,0]),np.interp(g,seg,Q[:,1])
        j=np.convolve(rng.normal(0,1,k+8),np.ones(3)/3,"same")[4:-4]*.16; tx,tz=np.gradient(wx),np.gradient(wz); l=np.hypot(tx,tz)+1e-6; nx,nz=-tz/l,tx/l; wx+=nx*j; wz+=nz*j; u-=nz*j/s; v+=nx*j/s
        wd=np.clip(wd,W_MIN,W_MAX)*(1+.22*np.convolve(rng.normal(0,1,k+8),np.ones(3)/3,"same")[4:-4]*1.6); wd=np.clip(wd,.09,.7); L0=min(9.,seg[-1]*.6); tip=np.ones(k); tip=np.minimum(tip,g/L0+.1) if e0 else tip; tip=np.minimum(tip,(seg[-1]-g)/L0+.1) if e1 else tip; L1=min(2.2,seg[-1]*.3); tip=np.minimum(tip,np.minimum(g if not e0 else 9,seg[-1]-g if not e1 else 9)/L1*.6+.4); wd*=tip; y0=height(u,v); e=1.2/s; sl=np.hypot(height(u+e,v)-height(u-e,v),height(u,v+e)-height(u,v-e))/2.4; y0=y0+np.clip(sl-.12,0,1.2)*.28;      # steep ground: the ribbon is lifted a little or it sinks in
        total+=seg[-1]; lines.append((u,v,wd))
        ed=wd*.5*1.75      # the picture has a dark crust outside the glowing part; the edge lies in the ground
        pts=np.stack([np.c_[wx-nx*ed,y0-.05,wz-nz*ed],np.c_[wx,y0+.07,wz],np.c_[wx+nx*ed,y0-.05,wz+nz*ed]],1); nn=np.zeros_like(pts); nn[...,1]=1; v0=rng.random()*7; uv=np.stack([np.stack([np.full(k,o),v0+g/np.maximum(2.2,wd.mean()*7)],-1) for o in(0,.5,1)],1)
        V[ck,3].append(np.concatenate([pts,nn,uv],2).reshape(-1,8)); q=(np.arange(k-1)[:,None]*3+np.arange(2)[None]).ravel(); I[ck,3].append(np.stack([q,q+1,q+3,q+1,q+4,q+3],1).reshape(-1,3)+off[ck,3]); off[ck,3]+=k*3
cnt=[0]*8
with open(outp,"wb") as fo:
    fo.write(b"AIAV"+struct.pack("<i",len(V)))
    for key in sorted(V):
        kd=key[1]; v=np.vstack(V[key]).astype("<f4"); i=np.vstack(I[key]); A,B,C_=v[i[:,0],:3],v[i[:,1],:3],v[i[:,2],:3]; dn=np.cross(B-A,C_-A)[:,1]<0; i[dn]=i[dn][:,[0,2,1]]; fo.write(struct.pack("<3i",kd,len(v),i.size)+v.tobytes()+i.astype("<i4").tobytes()); cnt[kd]+=len(v); cnt[4+kd]+=len(i)
print(len(V),"blocks; points",sum(cnt[:4]),"triangles",sum(cnt[4:]))
print("cracks",len(lines),"total",round(total/1000,1),"km, lava width mean %.2f m, widest %.2f m"%(np.concatenate([l[2] for l in lines]).mean(),max(l[2].max() for l in lines)),os.path.getsize(outp)//1024,"KiB")
BP=2048; bm=np.zeros((BP,BP),np.uint8)      # scorched ground along the cracks, for ua_splat.py (row 0 = UA south, column 0 = UA west)
for u,v,w in lines:
    q=np.c_[(u+half)/(2*half)*BP,(v+half)/(2*half)*BP]; cv2.polylines(bm,[np.round(q*16).astype(np.int32)],False,255,max(1,int(round(float(w.mean())*6))),cv2.LINE_AA,4)
Image.fromarray(bm).save(outp.replace(".bin","_burn.png"))
px=1800; im=np.full((px,px,3),40,np.uint8)
for u,v,w in lines:
    p=np.c_[(u+half)/(2*half)*px,(half-v)/(2*half)*px]; cv2.polylines(im,[np.round(p*16).astype(np.int32)],False,(255,140,40),1,cv2.LINE_AA,4)
Image.fromarray(im).save(pic)
