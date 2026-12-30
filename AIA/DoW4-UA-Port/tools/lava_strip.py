# the lava picture of the cracks: u across (0 .. 1), v along, repeats along v. python lava_strip.py <out.png>
import sys,numpy as np,cv2
from PIL import Image
R=np.random.default_rng(7); W,H=256,2048
def nz(gx,gy,o=4):
    f=np.zeros((H,W),np.float32); a=1.; t=0
    for k in range(o):
        x,y=max(2,int(gx*2**k)),max(2,int(gy*2**k)); g=R.normal(0,1,(y,x+3)).astype(np.float32); g=np.vstack([g,g[:3]]); q=cv2.resize(g,(int(W*(x+3)/x),int(H*(y+3)/y)),interpolation=cv2.INTER_CUBIC); o0=int(H/y*.5); f+=a*q[o0:o0+H,:W]; t+=a*a; a*=.6
    f/=np.sqrt(t); w=np.linspace(0,1,160)[:,None]; f[-160:]=f[-160:]*(1-w)+f[:160][::-1]*w*1.0; return f      # soft join along v
u=(np.arange(W)+.5)/W*2-1; u=np.tile(u[None],(H,1)).astype(np.float32); edge=.57+.13*nz(3,26,4); cen=.10*nz(1.2,9,3); d=np.abs(u-cen)/np.clip(edge,.2,.95)      # 1 = rim of the glowing part
plate=nz(5,30,4); pl=np.clip((plate-.55)/.35,0,1)*np.clip((d-.12)/.3,0,1)      # cooled plates float on it, fewer in the middle
heat=np.clip(.97-.95*d**1.5,0,1.0)*(1-.82*pl)+.07*nz(9,60,3)*(d<1); heat=np.clip(heat,0,1.1)
K=np.float32([[0,10,7,6],[.16,46,9,4],[.34,150,22,5],[.55,228,66,10],[.75,252,134,28],[.92,255,196,82],[1.1,255,236,170]]); im=np.stack([np.interp(heat,K[:,0],K[:,c]) for c in(1,2,3)],-1)
rock=np.clip(17+7*nz(14,90,4),4,40)[...,None]*np.float32([1.,.93,.9]); m=np.clip((d-.93)/.16,0,1)[...,None]; im=im*(1-m)+rock*m
Image.fromarray(np.clip(im,0,255).astype(np.uint8)).save(sys.argv[1])
