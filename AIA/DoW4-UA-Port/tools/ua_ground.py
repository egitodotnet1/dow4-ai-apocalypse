# paints the ground of a UA map from its own sources: colour map x detail tiles, then every decal in file order. North up, 1 picture = playable 1024 x 1024 m
# usage: python -X utf8 tools\ua_ground.py calib | paint <px> <out.png>
import sys,os,math,json,numpy as np
from PIL import Image
sys.path.insert(0,"tools"); import sgb_map as S
R=r"staging\ua8_terrain_fable\src_textures"; IDX={}
for root,_,fs in os.walk(R):
    for f in fs:
        p=os.path.join(root,f).replace("\\","/"); k=p.lower().rsplit(".",1); i=k[0].find("/art/")
        if i>=0: IDX.setdefault(k[0][i+1:],{})[k[1]]=p
def tex(n):
    c=IDX.get(n.lower()); 
    if not c: return None
    return Image.open(c.get("dds") or c["tga"]).convert("RGBA")
m=S.parse_sgb(r"staging\maps\8p_ultimate_apocalypse.sgb"); m=m[0] if isinstance(m,tuple) else m
CM=Image.open(r"staging\maps\8p_ultimate_apocalypse.tga").convert("RGB")
def base(px,cfg):
    cover,dc,tile=cfg["cm_cover"],cfg["dett_cover"],cfg["tile_m"]; n=px
    xs=(np.arange(n)+.5)/n*1024-512; zs=512-(np.arange(n)+.5)/n*1024; X,Z=np.meshgrid(xs,zs)
    cm=np.asarray(CM).astype(np.float32)/255; h,w=cm.shape[:2]; u=(X/cover+.5)*w; v=(Z/cover+.5)*h
    if cfg["cm_flip"]: v=h-v
    c=cm[np.clip(v,0,h-1).astype(int),np.clip(u,0,w-1).astype(int)]
    g=m["dett"]; gi=np.clip(((Z/dc+.5)*64).astype(int),0,63); gj=np.clip(((X/dc+.5)*64).astype(int),0,63); ids=g[gi,gj]; out=np.zeros_like(c)
    for t in m["detail_textures"]:
        d=np.asarray(tex(t["texture"]).convert("RGB")).astype(np.float32)/255; th,tw=d.shape[:2]; uu=((X/tile)%1*tw).astype(int); vv=((-Z/tile)%1*th).astype(int); k=ids==t["id"]; out[k]=(c*d[vv,uu]*2)[k]
    return np.clip(out,0,1)
def paint(px,cfg,decals=True,skip=("vc_strategic","vc_slag")):
    im=base(px,cfg); s=px/1024; cache={}
    if decals:
        for d in m["decals"]:
            if any(k in d["tex"] for k in skip): continue
            if d["tex"] not in cache: cache[d["tex"]]=tex(d["tex"])
            t=cache[d["tex"]]; 
            if t is None: continue
            f=d["scale"]*cfg["k"]*s; w,h=max(1,round(t.width*f)),max(1,round(t.height*f))
            q=t.resize((w,h),Image.LANCZOS); 
            if cfg["vflip"]: q=q.transpose(Image.FLIP_TOP_BOTTOM)
            q=q.rotate(math.degrees(d["rot"])*cfg["rs"]+cfg["ro"],expand=True,resample=Image.BICUBIC); a=np.asarray(q).astype(np.float32)/255
            cx,cy=(d["x"]+512)*s,(512-d["z"])*s; x0,y0=round(cx-q.width/2),round(cy-q.height/2); X0,Y0,X1,Y1=max(0,x0),max(0,y0),min(px,x0+q.width),min(px,y0+q.height)
            if X1<=X0 or Y1<=Y0: continue
            a=a[Y0-y0:Y1-y0,X0-x0:X1-x0]; al=a[...,3:]; im[Y0:Y1,X0:X1]=im[Y0:Y1,X0:X1]*(1-al)+a[...,:3]*al
    return im
def region(full,x0,y0,n,cfg,skip=("vc_strategic","vc_slag"),rows=512):
    """a square of the full picture (full px wide), north up, painted in strips: the memory stays small"""
    out=np.zeros((n,n,3),np.uint8); s=full/1024; cm=np.asarray(CM).astype(np.float32)/255; h,w=cm.shape[:2]; cover,dc,tile=cfg["cm_cover"],cfg["dett_cover"],cfg["tile_m"]; DT=[(t["id"],np.asarray(tex(t["texture"]).convert("RGB")).astype(np.float32)/255) for t in m["detail_textures"]]
    if cfg.get("mix"):      # even brightness inside a tile, or its bright stones show the repeat
        def flat(d):
            g=d.mean(2); h_,w_=g.shape; F=np.fft.fft2(g); fy=np.fft.fftfreq(h_)[:,None]*h_; fx=np.fft.fftfreq(w_)[None]*w_; low=np.real(np.fft.ifft2(F*np.exp(-(fx**2+fy**2)/(2*4.5**2)))); return np.clip(d*(g.mean()/np.maximum(low,.02))[...,None]**.85,0,1).astype(np.float32)
        DT=[(i,flat(d)) for i,d in DT]
    def up(v,u):      # the colour map is coarse (about 2 m a pixel): blended, not stepped
        v=np.clip(v-.5,0,h-1.001); u=np.clip(u-.5,0,w-1.001); i,j=v.astype(int),u.astype(int); a,b=(v-i)[...,None].astype(np.float32),(u-j)[...,None].astype(np.float32); return (cm[i,j]*(1-b)+cm[i,j+1]*b)*(1-a)+(cm[i+1,j]*(1-b)+cm[i+1,j+1]*b)*a
    D=[]; cache={}
    for d in m["decals"]:
        if any(k in d["tex"] for k in skip): continue
        if d["tex"] not in cache: cache[d["tex"]]=tex(d["tex"])
        t=cache[d["tex"]]
        if t is None: continue
        f=d["scale"]*cfg["k"]*s; rr=math.hypot(t.width*f,t.height*f)/2+2; cx,cy=(d["x"]+512)*s-x0,(512-d["z"])*s-y0
        if cx+rr>0 and cy+rr>0 and cx-rr<n and cy-rr<n: D.append((d,t,f,cx,cy,rr))
    for y in range(0,n,rows):
        k=min(rows,n-y); X,Z=np.meshgrid((np.arange(n)+x0+.5)/s-512,512-(np.arange(k)+y0+y+.5)/s); u=(X/cover+.5)*w; v=(Z/cover+.5)*h
        if cfg["cm_flip"]: v=h-v
        c=up(v,u); ids=m["dett"][np.clip(((Z/dc+.5)*64).astype(int),0,63),np.clip(((X/dc+.5)*64).astype(int),0,63)]; im=np.zeros_like(c)
        mx=cfg.get("mix")          # huge map: two small tile sizes, the second turned a quarter, in soft random patches: no visible repeat
        if mx:
            q=np.zeros_like(X)
            for kx,kz,ph in((.031,.017,.3),(-.013,.029,1.9),(.047,-.041,4.1),(.083,.061,2.2),(-.071,.097,5.3)): q+=np.sin(kx*X+kz*Z+ph+1.3*np.sin(.021*Z-.017*X+ph))
            b=np.clip(q*.9+.5,0,1)[...,None].astype(np.float32); b=b*b*(3-2*b)
        for i,d in DT:
            g=ids==i
            if not g.any(): continue
            f=d[((-Z/(mx[0] if mx else tile))%1*d.shape[0]).astype(int),((X/(mx[0] if mx else tile))%1*d.shape[1]).astype(int)]
            if mx: f=f*(1-b)+d[((X/mx[1])%1*d.shape[0]).astype(int),((Z/mx[1])%1*d.shape[1]).astype(int)]*b
            im[g]=(c*f*2)[g]
        out[y:y+k]=(np.clip(im,0,1)*255+.5).astype(np.uint8)
    for d,t,f,cx,cy,rr in D:
        q=t.resize((max(1,round(t.width*f)),max(1,round(t.height*f))),Image.LANCZOS)
        if cfg["vflip"]: q=q.transpose(Image.FLIP_TOP_BOTTOM)
        q=q.rotate(math.degrees(d["rot"])*cfg["rs"]+cfg["ro"],expand=True,resample=Image.BICUBIC); a0,b0=round(cx-q.width/2),round(cy-q.height/2); X0,Y0,X1,Y1=max(0,a0),max(0,b0),min(n,a0+q.width),min(n,b0+q.height)
        if X1<=X0 or Y1<=Y0: continue
        a=np.asarray(q.crop((X0-a0,Y0-b0,X1-a0,Y1-b0))).astype(np.float32); al=a[...,3:]/255; out[Y0:Y1,X0:X1]=(out[Y0:Y1,X0:X1]*(1-al)+a[...,:3]*al+.5).astype(np.uint8)
    return out
BEST=dict(cm_cover=1024,cm_flip=False,dett_cover=1024,tile_m=32,k=1.0,vflip=False,rs=1,ro=0)
if __name__=="__main__":
    if sys.argv[1]=="calib":
        ic=np.asarray(Image.open(r"staging\maps\8p_ultimate_apocalypse_icon.tga").convert("RGB")).astype(np.float32)/255; N=512; yy=slice(60,452)
        def score(im):
            a=im[yy].mean(-1); b=ic[yy].mean(-1); a=a-a.mean(); b=b-b.mean(); return float((a*b).sum()/np.sqrt((a*a).sum()*(b*b).sum()))
        for cv in (1024,2048):
            for fl in (False,True):
                for dc in (1024,2048): c=dict(BEST,cm_cover=cv,cm_flip=fl,dett_cover=dc); print("base",cv,fl,dc,round(score(base(N,c)),4))
        sys.stdout.flush()
    elif sys.argv[1]=="quads":          # quads <full px> <out prefix>: four quarters q<west 0 / east 1><south 0 / north 1>.png
        full=int(sys.argv[2]); cfg=dict(BEST,**json.load(open(r"staging\ua8_terrain_fable\ground_cfg.json"))); n=full//2
        if len(sys.argv)>5: cfg["mix"]=(float(sys.argv[4]),float(sys.argv[5]))
        for qx in(0,1):
            for qz in(0,1): Image.fromarray(region(full,qx*n,(1-qz)*n,n,cfg)).save(f"{sys.argv[3]}_q{qx}{qz}.png",compress_level=1); print("saved",qx,qz,flush=True)
    else:
        px=int(sys.argv[2]); cfg=dict(BEST,**json.load(open(r"staging\ua8_terrain_fable\ground_cfg.json"))) if os.path.exists(r"staging\ua8_terrain_fable\ground_cfg.json") else BEST
        Image.fromarray((np.clip(paint(px,cfg),0,1)*255+.5).astype(np.uint8)).save(sys.argv[3]); print("saved",sys.argv[3],cfg)
