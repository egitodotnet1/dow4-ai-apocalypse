# AI building room: every base plot that landed in a rock (or too close to one) is moved to the nearest free ground of its own base
# python dow4map_plots.py <layout.json> <baseplots_1.tsv from a run> <out layout.json>      writes "base_plots": {plot id: [x, y]}
import sys,json,math,collections
from shapely.geometry import Polygon,Point
from shapely.ops import unary_union
from shapely.prepared import prep
L=json.load(open(sys.argv[1],encoding="utf-8")); R=[l.rstrip("\n").split("\t") for l in open(sys.argv[2],encoding="utf-8")][1:]
free=Polygon(L["playable_area"]).buffer(0).difference(unary_union([Polygon(h).buffer(0) for h in L["holes"]]))
CLR={"buildings":12,"fortifications":7,"connectors":5}          # metres to the nearest rock or edge
GAP={("buildings","buildings"):26,("buildings","fortifications"):17,("buildings","connectors"):15,("fortifications","fortifications"):12,("fortifications","connectors"):9,("connectors","connectors"):7}
gap=lambda a,b: GAP.get((a,b)) or GAP[(b,a)]
room={k:free.buffer(-v) for k,v in CLR.items()}; pr={k:prep(v) for k,v in room.items()}
HQ={q["slot"]:(q["x"],q["z"]) for q in L["starts"]}; PT=[(m["x"],m["z"]) for k in("strategic_points","critical_locations","relics","slag_deposits") for m in L[k]]
ST=[tuple(v[:2]) for q in L["placements"] for k,v in q.items() if k!="slot"]; near=lambda x,y: min(HQ,key=lambda s: math.dist(HQ[s],(x,y)))
if len(sys.argv)>4:     # plots were logged on an older layout: keep their place relative to the HQ
    O={q["slot"]:(q["x"],q["z"]) for q in json.load(open(sys.argv[4],encoding="utf-8"))["starts"]}
    for r in R: h=int(r[0]); r[9]=str(float(r[9])-O[h][0]+HQ[h][0]); r[10]=str(float(r[10])-O[h][1]+HQ[h][1])
kind=lambda r: r[2].split("_")[1] if "_" in r[2] else "connectors"
done=[]; out={}; stat=collections.defaultdict(collections.Counter); worst=0; lost=[]
def ok(k,x,y,s,strict=True):
    if not pr[k].contains(Point(x,y)): return False
    if any(math.dist((x,y),h)<(34 if k=="buildings" else 24) for h in HQ.values()): return False
    if any(math.dist((x,y),p)<(15 if k=="buildings" else 10) for p in PT): return False
    if any(math.dist((x,y),p)<(13 if k=="buildings" else 8) for p in ST): return False
    return all(math.dist((x,y),(a,b))>=gap(k,c) for c,a,b in done) and near(x,y)==s
for k in("buildings","fortifications","connectors"):
    rows=sorted([r for r in R if kind(r)==k],key=lambda r: math.dist(HQ[int(r[0])],(float(r[9]),float(r[10]))))
    for r in rows:
        s=int(r[0]); x,y=float(r[9]),float(r[10]); best=None
        if ok(k,x,y,s): best=(x,y)
        else:
            # rings around a point pulled towards the own HQ when the old place is far outside
            for rad in range(2,170,2):
                n=max(8,int(rad*2*math.pi/3)); c=[(x+rad*math.cos(t*2*math.pi/n),y+rad*math.sin(t*2*math.pi/n)) for t in range(n)]; c=[q for q in c if ok(k,*q,s)]
                if c: best=min(c,key=lambda q: math.dist(q,HQ[s])); break
        if best is None: lost.append((s,k,r[1])); stat[s][k+" LOST"]+=1; continue
        done.append((k,*best)); out[r[1]]=[round(best[0],2),round(best[1],2)]; d=math.dist(best,(x,y)); worst=max(worst,d); stat[s][k+(" kept" if d<.01 else " moved")]+=1
for s in sorted(stat): print("base",s,dict(stat[s]))
print("worst move",round(worst),"m; no room for",lost)
L["base_plots"]=out; json.dump(L,open(sys.argv[3],"w",encoding="utf-8"),indent=1); print("written",sys.argv[3],len(out),"of",len(R))
