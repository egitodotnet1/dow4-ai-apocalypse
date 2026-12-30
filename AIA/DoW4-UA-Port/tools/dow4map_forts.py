# the AI's fortification plots go into the mouth of its base, facing out, with an open lane in the middle: python dow4map_forts.py <layout.json> <baseplots_1.tsv> <chokes.json> <out layout.json> <picture>
import sys,json,math,collections
from shapely.geometry import Polygon,Point
from shapely.ops import unary_union
from PIL import Image,ImageDraw
L=json.load(open(sys.argv[1],encoding="utf-8")); R=[l.rstrip("\n").split("\t") for l in open(sys.argv[2],encoding="utf-8")][1:]; CH={int(k):v for k,v in json.load(open(sys.argv[3])).items()}; B=L["base_plots"]
free=Polygon(L["playable_area"]).buffer(0).difference(unary_union([Polygon(h).buffer(0) for h in L["holes"]])); room=free.buffer(-8); LANE=22.0; KEEP=2      # half of the open lane (a Titan is 15 m to each side); two plots stay near the HQ, unless the base has five or fewer
PT=[(m["x"],m["z"]) for k in("strategic_points","critical_locations","relics","slag_deposits") for m in L[k]]; HQ={q["slot"]:(q["x"],q["z"]) for q in L["starts"]}; draw=[]
for s,c in CH.items():
    if not c: continue
    c=c[0]; o=math.radians(c["outward"]); ux,uy=math.cos(o),math.sin(o); vx,vy=-uy,ux; F=[r for r in R if int(r[0])==s and "fortifications" in r[2] and r[1] in B]; F.sort(key=lambda r: math.dist(HQ[s],B[r[1]][:2])); go=F[KEEP:] if len(F)>5 else F; W=c["width"]/2-9; stay=set(B)-{r[1] for r in go}
    spots=[]      # rows behind the line: first row 12 m inside, then 32 m, from the lane outwards, left and right in turn
    for row in(12,32,52):
        k=0
        while LANE+6+k*17<=W+(0 if row==12 else 10):
            for sg in(1,-1): x,y=c["x"]-ux*row+vx*sg*(LANE+6+k*17+(8 if row==32 else 0)),c["z"]-uy*row+vy*sg*(LANE+6+k*17+(8 if row==32 else 0)); spots.append((x,y)) if room.contains(Point(x,y)) and all(math.dist((x,y),p)>12 for p in PT) and all(math.dist((x,y),B[q][:2])>14 for q in stay) else None
            k+=1
    n=0
    for r,(x,y) in zip(go,spots): B[r[1]]=[round(x,2),round(y,2),round(c["outward"],1)]; draw.append((s,x,y,o)); n+=1
    print("base",s,"mouth",c["width"],"m:",n,"of",len(F),"fortification plots in the mouth,",len(spots),"places found")
L["chokes"]={str(k):v for k,v in CH.items()}; json.dump(L,open(sys.argv[4],"w",encoding="utf-8"),indent=1)
x0,y0,sd=L["world_border"]; G=Image.open(r"staging\aiaterrain_0.8.1\aiamap\ua8_minimap.png").convert("RGB").resize((2800,2800)); d=ImageDraw.Draw(G); k=2800/sd
for s,x,y,o in draw: X,Y=(x-x0)*k,(y-y0)*k; d.ellipse([X-6,Y-6,X+6,Y+6],fill=(255,60,60)); d.line([X,Y,X+16*math.cos(o),Y+16*math.sin(o)],fill=(255,255,0),width=3)
G.save(sys.argv[5])
