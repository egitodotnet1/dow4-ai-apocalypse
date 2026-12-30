# does the map hold three big Ork bases side by side plus a Warlord Titan? measured base size from a real battle: python map_room.py <layout.json> <picture out>
import sys,json,math,collections
from shapely.geometry import Polygon,Point
from shapely.ops import unary_union
from PIL import Image,ImageDraw
L=json.load(open(sys.argv[1],encoding="utf-8")); O=r"..\DoW4-TestRig\runs\map\A15_out\growth_Highlands_PrismSite_mp_6p_01.tsv"; A=json.load(open(r"staging\aiamap_0.4.4\aiamap\ua8_prism6p.json",encoding="utf-8")); hq={q["slot"]:(q["x"],q["z"]) for q in A["starts"]}
R=[l.rstrip("\n").split("\t") for l in open(O,encoding="utf-8")]; m=R[-1][0]; ext=[]
for s in(4,5,6):
    b=[math.dist(hq[s],(float(r[3]),float(r[4])))for r in R if r[0]==m and r[1]==str(s) and "ork" in r[2] and not any(k in r[2] for k in("banner","powernode","listening"))]; ext.append(max(b)+12); print("player",s,"buildings",len(b),"reach",round(max(b)+12),"m from the HQ")
rb=float(sys.argv[3]) if len(sys.argv)>3 else max(ext); free=Polygon(L["playable_area"]).buffer(0).difference(unary_union([Polygon(h).buffer(0) for h in L["holes"]])); TITAN=15; lane=2*TITAN+10; print("one big base = circle of",round(rb),"m; lane for a Titan",lane,"m")
D=rb*2+lane; best={}
for q in L["starts"]:      # three circles in a triangle or a row near each start
    c=(q["x"],q["z"]); hit=None; room=free.buffer(-rb)
    for d in range(0,400,10):
        for t in range(0,360,15):
            p=(c[0]+d*math.cos(math.radians(t)),c[1]+d*math.sin(math.radians(t)))
            if not room.contains(Point(p)): continue
            for a in range(0,360,10):
                for gap in(60,180,90,120):
                    P=[p]+[(p[0]+D*math.cos(math.radians(a+g)),p[1]+D*math.sin(math.radians(a+g))) for g in(0,gap)]
                    if all(room.contains(Point(x)) for x in P) and all(math.dist(P[i],P[j])>=D-1 for i in range(3) for j in range(i)): hit=(d,P); break
                if hit: break
            if hit: break
        if hit: break
    best[q["slot"]]=hit; print("start",q["slot"],"three bases side by side:",f"yes, the group starts {hit[0]} m from the HQ" if hit else "no")
w=free.buffer(-(TITAN+3)); g=max(w.geoms,key=lambda x:x.area) if w.geom_type!="Polygon" else w; print("ground a Titan (radius 15 m) can walk:",round(w.area/free.area*100),"% of the open ground, joined part",round(g.area/w.area*100),"%; starts joined:",sum(g.distance(Point(q["x"],q["z"]))<5 for q in L["starts"]),"of",len(L["starts"]))
x0,y0,sd=L["world_border"]; G=Image.open(r"staging\aiaterrain_0.6.2\aiamap\ua8_minimap.png").convert("RGB").resize((1600,1600)); d=ImageDraw.Draw(G); k=1600/sd; X=lambda p:((p[0]-x0)*k,(p[1]-y0)*k)
for s,h in best.items():
    if h:
        for p in h[1]: a,b=X(p); d.ellipse([a-rb*k,b-rb*k,a+rb*k,b+rb*k],outline=(90,255,90),width=4)
sb=(1064*k,816*k); d.rectangle([20,1600-20-sb[1],20+sb[0],1580],outline=(80,180,255),width=4); d.text((30,1600-16-sb[1]),"biggest DoW4 map at the same scale",fill=(80,180,255)); G.save(sys.argv[2])
