# menu picture + small map from the NEW floor: python ua_minimap.py <layout.json> <ua8_ground.bin> <splat.gz> <veins.bin> <NN_colour.png folder> <out.png>
import sys,json,struct,gzip,os,numpy as np,cv2
from PIL import Image
lay,gb,sp,vb,ld,out=sys.argv[1:]; L=json.load(open(lay,encoding="utf-8")); bx,by,sd=L["world_border"]; b=open(gb,"rb").read(); n,s,ox,oz,half=struct.unpack_from("<i4f",b,4); H=np.frombuffer(b,"<f4",n*n,24).reshape(n,n); H=H.T[::-1]; span=2*half*s; X0,Z0=ox-s*half,-(oz+s*half); P=2048
d=gzip.open(sp).read(); N=struct.unpack_from("<i",d,4)[0]; gx=bx+(np.arange(P)+.5)/P*sd; gz=-(by+(np.arange(P)+.5)/P*sd); mx,my=np.meshgrid(((gx-X0)/span*N-.5).astype(np.float32),((gz-Z0)/span*N-.5).astype(np.float32))
im=np.zeros((P,P,3),np.float32)
for q in range(4):
    W=np.frombuffer(d,np.uint8,N*N*4,8+q*N*N*4).reshape(N,N,4)
    for c in range(4):
        i=q*4+c
        if i>13 or not W[...,c].any(): continue
        w=cv2.remap(W[...,c],mx,my,cv2.INTER_LINEAR).astype(np.float32)/255; t=np.asarray(Image.open(os.path.join(ld,f"{i:02d}_colour.png")).convert("RGB").resize((96,96),Image.BOX)).astype(np.float32); m=t.mean((0,1)); t=m+(t-m)*.35; im+=w[...,None]*np.tile(t,(P//96+1,P//96+1,1))[:P,:P]
hx,hy=np.meshgrid(((gx-X0)/span*(n-1)).astype(np.float32),((gz-Z0)/span*(n-1)).astype(np.float32)); h=cv2.GaussianBlur(cv2.remap(H.astype(np.float32).copy(),hx,hy,cv2.INTER_CUBIC),(0,0),1.5); c=sd/P; dy,dx=np.gradient(h,c); sh=np.clip(1+1.15*(dx*.7+dy*.7),.35,1.9); im*=sh[...,None]*2.05
g=im.mean(2,keepdims=True); im=g+(im-g)*1.35
pa=lambda Q:np.round(np.array([[(q[0]-bx)/sd*P,(q[1]-by)/sd*P] for q in Q])*16).astype(np.int32); o=np.full((P,P),255,np.uint8); cv2.fillPoly(o,[pa(L["playable_area"])],0,cv2.LINE_AA,4)
for q in L["holes"]:
    a=pa(q)
    if len(q)>3 and cv2.contourArea(a.astype(np.float32)/16)>700: cv2.fillPoly(o,[a],255,cv2.LINE_AA,4)
o=cv2.GaussianBlur(o.astype(np.float32)/255,(0,0),5)[...,None]; im*=1-.86*o
v=open(vb,"rb").read(); parts=struct.unpack_from("<i",v,4)[0]; at=8; C=[np.zeros((P,P),np.float32) for _ in range(4)]
for _ in range(parts):
    k,nv,ni=struct.unpack_from("<3i",v,at); at+=12; a=np.frombuffer(v,"<f4",nv*8,at).reshape(nv,8); at+=nv*32+ni*4; x=((a[:,0]-bx)/sd*P).astype(int); y=((-a[:,2]-by)/sd*P).astype(int); ok=(x>=0)&(x<P)&(y>=0)&(y<P); np.add.at(C[k],(y[ok],x[ok]),1)
C[2]=C[2]+C[3]*.67; C[1]=C[1]+C[3]*.67
core=np.clip(cv2.GaussianBlur(C[2],(0,0),1.0)*.62,0,1)[...,None]; red=np.clip(cv2.GaussianBlur(C[1]+C[2],(0,0),2.2)*.75,0,1)[...,None]; glow=np.clip(cv2.GaussianBlur(C[1]+C[2],(0,0),11)*1.3,0,1)[...,None]
im=im*(1-.45*red)+np.float32([150,34,8])*red*.9+np.float32([70,16,4])*glow; im=im*(1-core)+np.float32([255,150,46])*core
Image.fromarray(np.clip(im,0,255).astype(np.uint8)).resize((1024,1024),Image.LANCZOS).save(out); print("saved",out)
