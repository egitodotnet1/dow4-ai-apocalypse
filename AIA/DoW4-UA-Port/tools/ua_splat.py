# mixing map of the 14 stock ground materials for our map: python ua_splat.py <ua8_ground.bin> <veins_burn.png> <out splat.gz> <preview.png> [folder with NN_colour.png]
# out: gzip of 'AIAS' int32 px, then 4 pictures px*px*4 bytes (weights of materials 0-3, 4-7, 8-11, 12-13), column = world x up, row = world z up, over the whole ground file
import sys,os,struct,math,gzip,numpy as np,cv2
from PIL import Image
gb,burn,outp,prev=sys.argv[1:5]; ld=sys.argv[5] if len(sys.argv)>5 else None; sys.argv=["x","none"]; sys.path.insert(0,"tools"); import ua_ground as G
SOIL,PATH,GRASS,MOSS,ROCKY,ROCKY2,CLIFF,PEAT,MUD,BURNED,ASH,TOXIC,CONC,YELLOW=range(14)
b=open(gb,"rb").read(); n,s,ox,oz,half=struct.unpack_from("<i4f",b,4); H=np.frombuffer(b,"<f4",n*n,24).reshape(n,n); N=2880; span=2*half*s; print("ground",n,"scale",round(s,3),"half",half,"=",round(span),"m,",round(span/N,2),"m a pixel")
R=np.random.default_rng(41000)
def noise(m,o=4):      # soft random field -1..1, largest form m metres
    f=np.zeros((N,N),np.float32); a=1.; t=0
    for k in range(o): g=max(3,int(span/(m/2**k))+3); f+=a*cv2.resize(R.normal(0,1,(g,g)).astype(np.float32),(N,N),interpolation=cv2.INTER_CUBIC); t+=a*a; a*=.55
    return np.clip(f/math.sqrt(t)/1.1,-1.6,1.6)
S=lambda x,a,c: np.clip((x-a)/(c-a),0,1)**2*(3-2*np.clip((x-a)/(c-a),0,1))
def mask(names,thr=0.,alpha=1.):      # coverage of the old decals, UA orientation (row 0 south)
    M=np.zeros((N,N),np.float32); c={}
    for d in G.m["decals"]:
        t=d["tex"].split("/")[-1]
        if not any(t.startswith(k) for k in names): continue
        if d["tex"] not in c: q=G.tex(d["tex"]); c[d["tex"]]=None if q is None else np.asarray(q)[...,3].astype(np.float32)/255
        a=c[d["tex"]]
        if a is None: continue
        h,w=a.shape; f=d["scale"]*N/(2*half); ca,sa=math.cos(d["rot"]),math.sin(d["rot"]); cx,cy=(d["x"]+half)/(2*half)*N,(d["z"]+half)/(2*half)*N; r=math.hypot(w,h)*f/2+2; x0,x1,y0,y1=max(0,int(cx-r)),min(N,int(cx+r)+1),max(0,int(cy-r)),min(N,int(cy+r)+1)
        if x1<=x0 or y1<=y0: continue
        # picture (x right, y down) -> UA: X=x ca+y sa, Z=-(-x sa+y ca); as an affine map into the window
        A=np.float32([[ca*f,sa*f,cx-x0-(ca*w/2+sa*h/2)*f],[sa*f,-ca*f,cy-y0-(sa*w/2-ca*h/2)*f]]); q=cv2.warpAffine(a,A,(x1-x0,y1-y0),flags=cv2.INTER_LINEAR); M[y0:y1,x0:x1]=np.maximum(M[y0:y1,x0:x1],q)
    return M
n1,n2,n3,n4=noise(240),noise(70),noise(22),noise(9,3); B=cv2.resize(np.asarray(Image.open(burn)).astype(np.float32)/255,(N,N),interpolation=cv2.INTER_AREA)
near=cv2.GaussianBlur(B,(0,0),5/(span/N)); wide=cv2.GaussianBlur(B,(0,0),16/(span/N)); near=np.clip(near*2.3,0,1); wide=np.clip(wide*2.6,0,1)
cm=np.asarray(G.CM).astype(np.float32).mean(2)/255; h0=cm.shape[0]; cover=1024.; yy=(np.arange(N)+.5)/N*2*half-half; mp=((yy/cover+.5)*h0).astype(np.float32); X,Y=np.meshgrid(mp,mp); L=cv2.remap(cm,X,Y,cv2.INTER_LINEAR,borderMode=cv2.BORDER_REPLICATE); lo,hi=np.percentile(L,(8,92)); L=np.clip((L-lo)/(hi-lo+1e-6),0,1)
dett=G.m["dett"]; k=np.clip(((yy/1024+.5)*64).astype(int),0,63); void=cv2.GaussianBlur((dett[np.ix_(k,k)]==75).astype(np.float32),(0,0),10/(span/N))
import json; LJ=json.load(open(r"staging\aiamap_0.6.3t\aiamap\ua8_prism6p.json",encoding="utf-8")); toa=lambda P:np.round(np.array([[(-(-q[1])-oz)/s,(q[0]-ox)/s] for q in P])/(2*half)*N*16+N*8).astype(np.int32)      # layout x = world x, layout z = -world z
out=np.full((N,N),255,np.uint8); cv2.fillPoly(out,[toa(LJ["playable_area"])],0,cv2.LINE_AA,4); [cv2.fillPoly(out,[toa(h)],255,cv2.LINE_AA,4) for h in LJ["holes"] if len(h)>3 and cv2.contourArea(toa(h).astype(np.float32)/16)>900]; out=cv2.GaussianBlur(out.astype(np.float32)/255,(0,0),7/(span/N)); dark=cv2.GaussianBlur(void,(0,0),34/(span/N))
gz,gx=np.gradient(H,2*half*s/(n-1)); slope=cv2.resize(np.hypot(gx,gz).astype(np.float32),(N,N),interpolation=cv2.INTER_LINEAR); cliffd=mask(("wh_cliff","stone_cliff","chaos_cliff","earthbank","stalagmite")); loose=mask(("desert_loose","earthpile","terrain_dust","sand_")); muck=mask(("chaos_muck","chaos_taint","chaos_greengoop","chaos_blister","jungle_mud")); crat=mask(("all_crater","chaos_crater","chaos_void","crater_vent")); crk=mask(("avatar_cracked",)); pave=mask(("tunnel_entrance",))
W=np.zeros((14,N,N),np.float32)
def lay(i,a):      # material i over everything so far
    global W; a=np.clip(a,0,1); W*=1-a; W[i]+=a
W[ROCKY]=1; lay(ASH,S(n2+.5*n3-.9*L,-.15,.55)*.95); lay(ASH,S(dark+.55*n2+.4*n3,.55,1.1)*.75); lay(PATH,S(L*1.5+.55*n1+.35*n3,.75,1.45)*.9); lay(ROCKY2,S(n1*.6-n2*.8+.4*n4,.35,.95)*.85); lay(SOIL,S(n2*.7+n3*.7-.2,.55,1.15)*.8)
lay(PATH,loose*S(loose+.35*n4,.25,.75)*.85); lay(CONC,0*pave); lay(ROCKY2,pave*.5)
mk=S(muck+.25*n3+.15*n4,.3,.7); n5=noise(13,2); lay(SOIL,mk*.8); lay(YELLOW,mk*S(n3+.5*n2,-.1,.9)*.6); lay(PEAT,mk*S(-n3+.5*n5,.2,.9)*.6); lay(TOXIC,mk*S(.5*n2+.8*n5+.35*n4+.35*muck,.1,.75)*.95); lay(ROCKY,mk*S(n4-.6*n5,.7,1.2)*.8); lay(SOIL,crk*.7)
lay(SOIL,S(crat+.2*n4,.2,.55)*.8); lay(BURNED,S(crat+.15*n4,.55,.9)*.95)
lay(CLIFF,np.maximum(S(slope+.12*n4,.42,.75),S(cliffd+.2*n4,.45,.8)*S(slope+.25*n3,.12,.4))); lay(ROCKY,S(wide+.4*n3+.3*n4,.15,.95)*.7); lay(ASH,S(wide+.45*n3-.3*n2+.3*n4,.4,1.25)*.7); lay(BURNED,S(near+.4*n4+.3*n3,.35,1.25)*.85); lay(BURNED,S(out+.12*n3,.45,.95)*.96)
W/=W.sum(0,keepdims=True)+1e-6; print("share of each material %:",{q:round(float(W[i].mean()*100),1) for i,q in enumerate("soil path grass moss rocky1 rocky2 cliff peat mud burned ash toxic concrete yellow".split())})
# UA (row = v south up, column = u west east) -> world: x = ox+s v, z = -(oz+s u): column = v, row = reversed u
def world(a): return a.T[::-1]
with gzip.open(outp,"wb",6) as f:
    f.write(b"AIAS"+struct.pack("<i",N))
    for q in range(4): o=np.zeros((N,N,4),np.uint8); [o.__setitem__((...,c),np.round(world(W[q*4+c])*255).astype(np.uint8)) for c in range(4) if q*4+c<14]; f.write(o.tobytes())
print(os.path.getsize(outp)//1024,"KiB")
if ld:      # what it looks like from above, with the game's own colours
    C=[np.asarray(Image.open(os.path.join(ld,f"{i:02d}_colour.png")).convert("RGB").resize((1,1),Image.BOX)).reshape(3).astype(np.float32) for i in range(14)]; im=sum(W[i][...,None]*C[i] for i in range(14)); im=np.clip(im*1.9,0,255); im[B>.35]=(255,130,40); Image.fromarray(im[::-1].astype(np.uint8)).resize((1440,1440),Image.LANCZOS).save(prev)
