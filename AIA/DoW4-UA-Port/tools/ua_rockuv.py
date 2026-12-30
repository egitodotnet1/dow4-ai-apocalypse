# rocks get texture coordinates from their place in metres (box projection, 16 m a tile) so they can wear the stock cliff rock: python ua_rockuv.py <in ua8_objects.bin> <out> <name> ...
import sys,struct,numpy as np
b=open(sys.argv[1],"rb").read(); R=set(sys.argv[3:]); g=struct.unpack_from("<i",b,4)[0]; at=8; out=b"AIAO"+struct.pack("<i",g); T=16.
for _ in range(g):
    nl=struct.unpack_from("<i",b,at)[0]; nm=b[at+4:at+4+nl].decode(); at+=4+nl; nv,ni=struct.unpack_from("<2i",b,at); at+=8; P=np.frombuffer(b,"<f4",nv*3,at).reshape(-1,3); N=np.frombuffer(b,"<f4",nv*3,at+nv*12).reshape(-1,3); U=np.frombuffer(b,"<f4",nv*2,at+nv*24).reshape(-1,2); at+=nv*32; I=np.frombuffer(b,"<i4",ni,at).reshape(-1,3); at+=ni*4
    if nm in R:
        A,B,C=P[I[:,0]],P[I[:,1]],P[I[:,2]]; f=np.cross(B-A,C-A); old=U[I]; e=np.linalg.norm(np.stack([B-A,C-B]),axis=2).mean(); t=np.linalg.norm(np.stack([old[:,1]-old[:,0],old[:,2]-old[:,1]]),axis=2).mean(); ax=np.abs(f).argmax(1); key=I*3+ax[:,None]; uq,inv=np.unique(key.ravel(),return_inverse=True); v,a=uq//3,uq%3; q=P[v]
        uv=np.where((a==0)[:,None],q[:,[2,1]],np.where((a==1)[:,None],q[:,[0,2]],q[:,[0,1]]))/T; print(f"{nm:20s} {nv} -> {len(v)} points, one picture covered about {e/max(t,1e-6):.0f} m before, 16 m now"); P,N,U,I=q,N[v],uv.astype("<f4"),inv.reshape(-1,3); nv=len(v)
    e=nm.encode(); out+=struct.pack("<i",len(e))+e+struct.pack("<2i",nv,I.size)+P.astype("<f4").tobytes()+N.astype("<f4").tobytes()+U.astype("<f4").tobytes()+I.astype("<i4").tobytes()
open(sys.argv[2],"wb").write(out); print(len(out)//1024,"KiB")
