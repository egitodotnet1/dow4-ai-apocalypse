"""Self-check a skinned GLB: rebuild joint world matrices from node TRS and compare with inverse bind matrices;
check weights sum to 1, joint indices in range; optional textured front render (face colour = texture at UV centroid)."""
import json, struct, sys, numpy as np
from PIL import Image
import io
sys.path.insert(0, __file__.rsplit("\\",1)[0] if "\\" in __file__ else ".")
p = sys.argv[1]
b = open(p, "rb").read()
jl = struct.unpack_from("<I", b, 12)[0]; G = json.loads(b[20:20+jl]); BIN = b[20+jl+8:]
def acc(i):
    a = G["accessors"][i]; v = G["bufferViews"][a["bufferView"]]
    dt = {5126: "<f4", 5123: "<u2", 5125: "<u4", 5121: "u1"}[a["componentType"]]
    n = {"SCALAR":1,"VEC2":2,"VEC3":3,"VEC4":4,"MAT4":16}[a["type"]]
    return np.frombuffer(BIN, dt, a["count"]*n, v["byteOffset"]).reshape(a["count"], n)
def q2m(q):
    x,y,z,w=q; return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
N=G["nodes"]; par={}
for i,n in enumerate(N):
    for c in n.get("children",[]): par[c]=i
def local(i):
    n=N[i]; m=np.eye(4); m[:3,:3]=q2m(n.get("rotation",[0,0,0,1]))*np.array(n.get("scale",[1,1,1])); m[:3,3]=n.get("translation",[0,0,0]); return m
def world(i):
    return world(par[i])@local(i) if i in par else local(i)
sk=G["skins"][0]; ibm=acc(sk["inverseBindMatrices"]).reshape(-1,4,4).transpose(0,2,1)
err=max(np.abs(world(j)@ibm[k]-np.eye(4)).max() for k,j in enumerate(sk["joints"]))
print("joints",len(sk["joints"]),"max |world*IBM - I| =",f"{err:.2e}")
bad=0; nv=0
for pr in G["meshes"][0]["primitives"]:
    w=acc(pr["attributes"]["WEIGHTS_0"]); j=acc(pr["attributes"]["JOINTS_0"]); nv+=len(w)
    bad+=int((np.abs(w.sum(1)-1)>1e-3).sum()); assert j.max()<len(sk["joints"])
print("verts",nv,"weight-sum errors",bad, "materials",len(G.get("materials",[])),"images",len(G.get("images",[])))
if len(sys.argv)>2:
    from render import render_views
    imgs={}
    def img(t):
        if t not in imgs:
            v=G["bufferViews"][G["images"][G["textures"][t]["source"]]["bufferView"]]
            imgs[t]=np.asarray(Image.open(io.BytesIO(BIN[v["byteOffset"]:v["byteOffset"]+v["byteLength"]])).convert("RGB"),np.float32)/255
        return imgs[t]
    V=[];F=[];C=[];off=0
    for pr in G["meshes"][0]["primitives"]:
        P=acc(pr["attributes"]["POSITION"]); UV=acc(pr["attributes"]["TEXCOORD_0"]); I=acc(pr["indices"]).reshape(-1,3)
        mat=G["materials"][pr["material"]]; t=mat["pbrMetallicRoughness"].get("baseColorTexture",{}).get("index")
        if t is None: c=np.tile([0.5,0.5,0.5],(len(I),1))
        else:
            im=img(t); h,w,_=im.shape; uvc=UV[I].mean(1)
            x=(np.mod(uvc[:,0],1)*(w-1)).astype(int); y=(np.mod(uvc[:,1],1)*(h-1)).astype(int); c=im[y,x]
        V.append(P);F.append(I.astype(np.int64)+off);C.append(c);off+=len(P)
    render_views(np.vstack(V),np.vstack(F),sys.argv[2],views=tuple(sys.argv[3].split(",")) if len(sys.argv)>3 else ("front","back"),size=900,colors=np.vstack(C)*1.25,label="textured (GLB read back)")
