# ground shape for DoW4 from a UA map: walkable ground flat at 0 (units stand there), chasms sunk, cliffs and rocks raised. Writes a small binary the terrain plugin reads
# file: 'AIAG' int32 n, float32 scale, ox, oz (layout transform), float32 half extent (UA metres); then n*n float32 heights (row = UA z from -half, column = UA x from -half)
import json,struct,numpy as np,sys
from PIL import Image
R="maps\\8p_ultimate_apocalypse_layers\\"; L=json.load(open(r"staging\aiamap_0.5.1\aiamap\ua8_prism6p.json",encoding="utf-8")); s=L["scale"]; ox,oz=L["offset"]
H=np.asarray(Image.open(R+"height_u8_rowZ.png")).astype(np.float32)*.25; I=np.asarray(Image.open(R+"pathing_impa_u8_rowZ.png")); print("pathing",np.unique(I,return_counts=True))
half=560; n=half+1; c=512; a=c-half//2; h=H[a:a+n,a:a+n]                      # 2 m samples, row 0 = south, column 0 = west
w=np.zeros((n,n),bool); o=(half-512)//2; w[o:o+512,o:o+512]=I==2
# 0.3: true heights (the plugin writes them into the game's terrain as well): central plain 21 m = 0, base plateaus 30 m = +4.6, abyss -32
ys=L.get("yscale",s); y=(h-21.)*ys; y=np.where((h<4)&~w,-32.,y); b=y.copy()
for _ in range(3): b=(np.roll(b,1,0)+np.roll(b,-1,0)+np.roll(b,1,1)+np.roll(b,-1,1)+4*b)/8; b=np.where(w,y,b)
y=b; print("walkable heights",np.unique(np.round(y[w],1),return_counts=True))
out=sys.argv[1]; open(out,"wb").write(b"AIAG"+struct.pack("<i4f",n,s,ox,oz,half)+y.astype("<f4").tobytes()); print(out,n,"y",round(float(y.min()),1),round(float(y.max()),1),"flat share",round(float(w.mean()),3))
v=((y-y.min())/(y.max()-y.min())*255).astype(np.uint8)[::-1]; Image.fromarray(v).save(r"staging\ua8_terrain_fable\ground_shape.png")
