# minimap picture, fire / haze spots and camera steps for a layout: python ua_dress.py <layout.json> <aiamap out folder>
import sys,json,numpy as np
from PIL import Image
sys.path.insert(0,"tools"); import sgb_map as S
L=json.load(open(sys.argv[1],encoding="utf-8")); out=sys.argv[2]+"\\"; s=L["scale"]; ox,oz=L["offset"]; x0,y0,side=L["world_border"]
N,ss=1024,2; g=np.asarray(Image.open(r"staging\ua8_terrain_fable\ground_4096.png").convert("RGB")); t=(np.arange(N*ss)+.5)/(N*ss); X,Y=np.meshgrid(x0+t*side,y0+t*side); px=(((Y-oz)/s+512)*4).astype(int); py=((512-(X-ox)/s)*4).astype(int); ok=(px>=0)&(px<4096)&(py>=0)&(py<4096); o=np.zeros((N*ss,N*ss,3),np.uint8); o[ok]=g[py[ok],px[ok]]
Image.fromarray(o).resize((N,N),Image.LANCZOS).point([min(255,round(v*1.32)) for v in range(256)]*3).save(out+"ua8_minimap.png")
m=S.parse_sgb(r"staging\maps\8p_ultimate_apocalypse.sgb"); m=m[0] if isinstance(m,tuple) else m; R=[]
for e in m["entities"]:
    n=m["blueprints"][e["bp"]].split("\\")[-1].replace(".rgd","").lower()
    if n in("fire_01","fire_large_01","chaos_taint_haze"): x,y,z=e["pos"]; R.append((n,round(ox+s*z,2),round((y-21)*L.get("yscale",s),2),round(-(oz+s*x),2)))
open(out+"fx_spots.txt","w",newline="\n").write("\n".join("\t".join(map(str,r)) for r in sorted(R))+"\n")
open(out+"fx_pick.txt","w",newline="\n").write("fire_large_01\tFire_FireSmoke_01_Default\nfire_01\tFire_Damage_Vehicle_Edge\nchaos_taint_haze\tDust_Radial_Continuos_biggerShape\t0.40 0.14 0.17 0.12 1.7\n"); print(len(R),"effects; map square",x0,y0,side)
