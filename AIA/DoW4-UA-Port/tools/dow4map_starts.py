# adds "placements" (turrets, starting units, hero per slot) to a converted layout: a free spot is searched for each, nothing is put on rock or on a point
# usage: python -I -X utf8 tools\dow4map_starts.py <layout.json> <stock dump.json> <out.json>
import json,math,sys
KINDS=[("turret1",1.15,30,6,12),("turret2",-1.15,30,6,12),("units",0,22,5,10),("hero",0,32,4,10),("additional",-.75,24,5,10),("builder",.75,24,4,10)]   # name, wanted angle to the map centre, distance, wall clearance, distance to points
def ins(P,x,y):
    c=False
    for i in range(len(P)):
        a,b=P[i],P[i-1]
        if (a[1]>y)!=(b[1]>y) and x<(b[0]-a[0])*(y-a[1])/(b[1]-a[1])+a[0]: c=not c
    return c
def seg(ax,ay,bx,by,x,y):
    dx,dy=bx-ax,by-ay; t=max(0,min(1,((x-ax)*dx+(y-ay)*dy)/((dx*dx+dy*dy) or 1))); return math.hypot(x-ax-t*dx,y-ay-t*dy)
class Walls:
    def __init__(s,W): s.W=[(min(q[0] for q in p),min(q[1] for q in p),max(q[0] for q in p),max(q[1] for q in p),p) for p in W]
    def clear(s,x,y,cap=20):
        m=cap
        for a,b,c,d,p in s.W:
            if a-cap<x<c+cap and b-cap<y<d+cap:
                if ins(p,x,y): return -1
                for i in range(len(p)): m=min(m,seg(*p[i-1],*p[i],x,y))
        return m
def main(layout,stock,out):
    L=json.load(open(layout,encoding="utf-8")); S=json.load(open(stock,encoding="utf-8")); R=Walls([c["v"] for c in S["convex"]]+L["holes_convex"]+L["void_convex"])
    pts=[(m["x"],m["z"]) for k in("strategic_points","critical_locations","relics","slag_deposits") for m in L[k]]; st=L["starts"]; mx=sum(q["x"] for q in st)/len(st); my=sum(q["z"] for q in st)/len(st); ar=L["dow4_rect"]; res=[]; fail=[]
    for q in st:
        hx,hy=q["x"],q["z"]; a0=math.atan2(my-hy,mx-hx); used=[]; row={"slot":q["slot"]}
        for name,o,d0,wc,pc in KINDS:
            best=None
            for r in range(20,47,2):
                for k in range(72):
                    a=k*math.pi/36; x,y=hx+r*math.cos(a),hy+r*math.sin(a)
                    if not(ar[0]+6<x<ar[0]+ar[2]-6 and ar[1]+6<y<ar[1]+ar[3]-6) or any(math.hypot(x-u[0],y-u[1])<9 for u in used) or any(math.hypot(x-p[0],y-p[1])<pc for p in pts): continue
                    da=abs((a-a0-o+math.pi)%(2*math.pi)-math.pi); cost=abs(r-d0)+da*12
                    if best and cost>=best[0]: continue
                    if R.clear(x,y)<wc or any(R.clear(hx+(x-hx)*t/12,hy+(y-hy)*t/12)<2 for t in range(3,13)): continue
                    best=(cost,x,y,r)
            if not best: fail.append((q["slot"],name)); continue
            used.append(best[1:3]); row[name]=[round(best[1],2),round(best[2],2)]; print(f"slot {q['slot']} {name:10s} ({best[1]:.0f},{best[2]:.0f}) {best[3]} m from the HQ, walls {R.clear(best[1],best[2]):.1f} m, nearest point {min(math.hypot(best[1]-p[0],best[2]-p[1]) for p in pts):.1f} m")
        res.append(row)
    print("FAILED",fail); L["placements"]=res; L["placements_ok"]=not fail; json.dump(L,open(out,"w",encoding="utf-8")); return 1 if fail else 0
if __name__=="__main__": sys.exit(main(*sys.argv[1:4]))
