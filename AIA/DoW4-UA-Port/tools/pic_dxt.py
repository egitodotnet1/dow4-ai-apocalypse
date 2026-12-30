# picture -> raw DXT1 with all mip levels for Texture2D.LoadRawTextureData: python pic_dxt.py <in.png> <out.dxt>      file: 'AIAD' int32 size, then the levels
# own encoder (Pillow's picks colours that are not in the block: red squares on the lava veins, A15): main colour axis per block, then 3 least squares rounds
import sys,struct,numpy as np
from PIL import Image
Image.MAX_IMAGE_PIXELS=None
def q565(c): c=np.clip(c,0,255); return np.stack([np.rint(c[:,0]*31/255),np.rint(c[:,1]*63/255),np.rint(c[:,2]*31/255)],1).astype(np.int32)
def u565(q): r,g,b=q[:,0],q[:,1],q[:,2]; return np.stack([(r<<3)|(r>>2),(g<<2)|(g>>4),(b<<3)|(b>>2)],1).astype(np.float32)
W=np.array([0,1,1/3,2/3],np.float32)      # share of end colour 1 for index 0..3
def pick(B,q0,q1):
    a,b=u565(q0),u565(q1); pal=a[:,None]*(1-W)[None,:,None]+b[:,None]*W[None,:,None]; d=((B[:,:,None]-pal[:,None])**2).sum(3); i=d.argmin(2); return i,np.take_along_axis(d,i[:,:,None],2)[:,:,0].sum(1)
def blocks(B):
    m=B.mean(1,keepdims=True); D=B-m; C=np.einsum("nki,nkj->nij",D,D); v=np.ones((len(B),3),np.float32)+np.array([.01,.02,0],np.float32)
    for _ in range(8): v=np.einsum("nij,nj->ni",C,v); v/=np.maximum(np.linalg.norm(v,axis=1,keepdims=True),1e-9)
    t=np.einsum("nki,ni->nk",D,v); lo,hi=t.min(1),t.max(1); in_=(hi-lo)/16; q0=q565(m[:,0]+v*(hi-in_)[:,None]); q1=q565(m[:,0]+v*(lo+in_)[:,None]); I,E=pick(B,q0,q1)
    for _ in range(3):
        w=W[I]; a=((1-w)**2).sum(1); b=(w*(1-w)).sum(1); c=(w**2).sum(1); x=np.einsum("nk,nki->ni",1-w,B); y=np.einsum("nk,nki->ni",w,B); det=a*c-b*b; ok=np.abs(det)>1e-4; dd=np.where(ok,det,1)[:,None]
        n0=q565((c[:,None]*x-b[:,None]*y)/dd); n1=q565((a[:,None]*y-b[:,None]*x)/dd); J,F=pick(B,n0,n1); g=ok&(F<E); q0[g],q1[g],I[g],E[g]=n0[g],n1[g],J[g],F[g]
    p=lambda q:(q[:,0]<<11)|(q[:,1]<<5)|q[:,2]
    c0,c1=p(q0),p(q1); s=c0<c1; c0,c1=np.where(s,c1,c0),np.where(s,c0,c1); I=np.where(s[:,None],np.array([1,0,3,2])[I],I); I=np.where((c0==c1)[:,None],0,I)      # colour 0 must be the larger number, else the block has only three colours
    out=np.zeros(len(B),dtype=[("a","<u2"),("b","<u2"),("i","<u4")]); out["a"],out["b"]=c0,c1; out["i"]=(I.astype(np.uint32)<<(2*np.arange(16,dtype=np.uint32))[None]).sum(1).astype(np.uint32); return out.tobytes(),E.sum()
def encode(a):
    h,w=a.shape[:2]; H,WW=max(4,(h+3)//4*4),max(4,(w+3)//4*4); a=np.pad(a,((0,H-h),(0,WW-w),(0,0)),mode="edge"); o=[]; e=0.
    for y in range(0,H,128): r=a[y:y+128].astype(np.float32); hh=r.shape[0]; r=r.reshape(hh//4,4,WW//4,4,3).transpose(0,2,1,3,4).reshape(-1,16,3); b,x=blocks(r); o.append(b); e+=x
    return b"".join(o),(e/(H*WW*3))**.5
if __name__=="__main__":
    im=Image.open(sys.argv[1]).convert("RGB").transpose(Image.FLIP_TOP_BOTTOM); n=im.size[0]; assert im.size==(n,n) and n&(n-1)==0; f=open(sys.argv[2],"wb"); f.write(b"AIAD"+struct.pack("<i",n)); s=n
    while True:
        d,e=encode(np.asarray(im)); f.write(d); assert len(d)==max(1,(s+3)//4)**2*8; print(s,"error per colour value",round(e,2)) if s>=256 else None
        if s==1: break
        s//=2; im=im.resize((s,s),Image.BOX)
