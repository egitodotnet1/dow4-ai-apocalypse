# HQ spots with the real footprints: as near as possible to the original start, no point under the HQ, and everybody can still walk everywhere
# python dow4map_hq.py <layout.json> <out.json>      (then dow4map_starts.py and dow4map_plots.py again)
import sys,json,math
from shapely.geometry import Polygon,Point
from shapely.ops import unary_union
L=json.load(open(sys.argv[1],encoding="utf-8")); U=json.load(open(r"maps\8p_ultimate_apocalypse.json",encoding="utf-8")); s=L["scale"]; ox,oz=L["offset"]
free=Polygon(L["playable_area"]).buffer(0).difference(unary_union([Polygon(h).buffer(0) for h in L["holes"]]))
HQ_R,PT_R,UNIT=18.5,7.0,3.5      # measured on the walk grid of A13: HQ 17 m, points 6 m; widest unit that must pass
K=("strategic_points","critical_locations","relics","slag_deposits"); PT=[(k,m["number"],m["x"],m["z"]) for k in K for m in L[k]]
mk=U["markers"]; sk=next(k for k in mk if "start" in k); orig={int(q.get("number",i+1)):(ox+s*q["z"],oz+s*q["x"]) for i,q in enumerate(mk[sk])}
def walk(hqs): return free.difference(unary_union([Point(h).buffer(HQ_R) for h in hqs]+[Point(p[2],p[3]).buffer(PT_R) for p in PT])).buffer(-UNIT)
def cut(hqs):
    w=walk(hqs); g=max(w.geoms,key=lambda q:q.area) if w.geom_type=="MultiPolygon" else w
    return [f"{k} {n}" for k,n,x,y in PT if g.distance(Point(x,y))>PT_R+UNIT+2.5]+[f"HQ {i}" for i,h in enumerate(hqs) if g.distance(Point(h))>HQ_R+UNIT+2.5]
cur=[(q["x"],q["z"]) for q in L["starts"]]; print("now cut off:",cut(cur)); print("points cut off without any HQ:",cut([]))
base=set(cut([])); room=free.buffer(-(HQ_R+1)); new=list(cur)
for i,q in enumerate(L["starts"]):
    o=orig[q["number"]]; C=[]
    for r in range(0,61,2):
        n=max(1,int(r*2*math.pi/2.5)) if r else 1
        for t in range(n):
            p=(o[0]+r*math.cos(t*2*math.pi/n),o[1]+r*math.sin(t*2*math.pi/n)); pd=min(math.dist(p,(a,b)) for _,_,a,b in PT)
            if not room.contains(Point(p)) or pd<HQ_R+PT_R+1: continue
            C.append((r-min(pd,32)*.5,p,pd,r))
    C.sort(key=lambda c:c[0]); hit=None
    for c in C[:400]:
        h=list(new); h[i]=c[1]
        if set(cut(h[:i+1]))<=base|{x for x in cut(h[:i+1]) if x.startswith("HQ") and x!=f"HQ {i}"} and (not any(x.startswith("HQ") for x in cut(h[:i+1]))): hit=c; break
    if not hit: print("slot",q["slot"],"NO SPOT among",len(C)); continue
    new[i]=hit[1]; print(f"slot {q['slot']} (start {q['number']}): {hit[3]} m from the original spot (was {math.dist(cur[i],o):.0f}), nearest point {hit[2]:.0f} m"); q["x"],q["z"]=round(hit[1][0],2),round(hit[1][1],2)
print("cut off with the new spots:",cut(new)); json.dump(L,open(sys.argv[2],"w",encoding="utf-8"),indent=1)
