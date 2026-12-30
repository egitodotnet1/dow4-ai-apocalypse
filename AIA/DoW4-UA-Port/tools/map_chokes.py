# choke points around every base: the narrow places every route from outside must pass. python map_chokes.py <layout.json> <out.json> <picture>
import sys,json,math,heapq,numpy as np
from PIL import Image,ImageDraw
from shapely.geometry import Polygon
import cv2
L=json.load(open(sys.argv[1],encoding="utf-8")); x0,y0,sd=L["world_border"]; C=5.0; n=int(sd/C); im=Image.new("1",(n,n)); D=ImageDraw.Draw(im); P=lambda q:((q[0]-x0)/C,(q[1]-y0)/C)
D.polygon([P(q) for q in L["playable_area"]],fill=1); [D.polygon([P(q) for q in h],fill=0) for h in L["holes"]]; F=np.array(im).astype(bool); W=cv2.distanceTransform(F.astype(np.uint8),cv2.DIST_L2,5).astype(float)*C      # metres to the nearest rock
def widest(a,goal,block):      # path from a to the goal set whose narrowest place is as wide as possible
    best=np.full((n,n),-1.); par={}; q=[(-W[a],a)]; best[a]=W[a]
    while q:
        w,c=heapq.heappop(q); w=-w
        if w<best[c]: continue
        if goal[c]:
            path=[c]
            while path[-1] in par: path.append(par[path[-1]])
            return w,path[::-1]
        for dy,dx in((1,0),(-1,0),(0,1),(0,-1)):
            t=(c[0]+dy,c[1]+dx)
            if 0<=t[0]<n and 0<=t[1]<n and F[t] and not block[t]:
                v=min(w,W[t])
                if v>best[t]: best[t]=v; par[t]=c; heapq.heappush(q,(-v,t))
    return None
H={q["slot"]:(int((q["z"]-y0)/C),int((q["x"]-x0)/C)) for q in L["starts"]}; out={}
mid=np.zeros((n,n),bool); yy,xx=np.mgrid[0:n,0:n]
def rock(p,q):      # share of a straight line that is rock
    m=max(2,int(math.dist(p,q)/C*2)); return sum(not F[int(p[1]+(q[1]-p[1])*t/m),int(p[0]+(q[0]-p[0])*t/m)] for t in range(m+1))/(m+1)
for s,a in H.items():
    # the mouth of a base: the shortest straight line from rock to rock, 70 to 380 m from the HQ, that cuts the HQ off from every other base
    goal=[b for t,b in H.items() if t!=s]; ring=np.hypot(yy-a[0],xx-a[1])*C; edge=F&(W<=C*1.5)&(ring>70)&(ring<420); E=[(int(x),int(y)) for y,x in zip(*np.nonzero(edge))]; E=E[::2]; A=np.array(E,float); best=None
    d=np.hypot(A[:,None,0]-A[None,:,0],A[:,None,1]-A[None,:,1])*C; I,J=np.nonzero(np.triu(d>60)&(d<420)); o=np.argsort(d[I,J])
    G8=F.astype(np.uint8)
    for k in o[:60000]:
        p,q=E[I[k]],E[J[k]]; mx,my=(p[0]+q[0])/2,(p[1]+q[1])/2
        if not 70<=math.hypot(mx-a[1],my-a[0])*C<=380 or W[int(my),int(mx)]<.36*d[I[k],J[k]]: continue      # the line must span open ground, not run along a wall
        g=G8.copy(); cv2.line(g,p,q,0,3); m=np.zeros((n+2,n+2),np.uint8); cv2.floodFill(g,m,(a[1],a[0]),2)
        if not any(g[b]==2 for b in goal): best=(d[I[k],J[k]],p,q); break
    if not best: out[s]=[]; print("base",s,"no single mouth"); continue
    w,p,q=best; mx,my=(p[0]+q[0])/2,(p[1]+q[1])/2; ang=math.degrees(math.atan2(q[1]-p[1],q[0]-p[0]))+90
    if math.cos(math.radians(ang))*(mx-a[1])+math.sin(math.radians(ang))*(my-a[0])<0: ang+=180
    out[s]=[dict(x=round(x0+(mx+.5)*C,1),z=round(y0+(my+.5)*C,1),width=round(float(w),1),outward=round((ang+180)%360-180,1),from_hq=round(math.hypot(mx-a[1],my-a[0])*C))]; print("base",s,out[s][0])
json.dump(out,open(sys.argv[2],"w"),indent=1); G=Image.open(r"staging\aiaterrain_0.8.1\aiamap\ua8_minimap.png").convert("RGB").resize((1400,1400)); d=ImageDraw.Draw(G); k=1400/sd
for s,R in out.items():
    c=((L["starts"][s-1]["x"]-x0)*k,(L["starts"][s-1]["z"]-y0)*k); d.ellipse([c[0]-9,c[1]-9,c[0]+9,c[1]+9],fill=(80,180,255))
    for q in R: e=((q["x"]-x0)*k,(q["z"]-y0)*k); h=q["width"]/2*k; a=math.radians(q["outward"]+90); d.line([e[0]-h*math.cos(a),e[1]-h*math.sin(a),e[0]+h*math.cos(a),e[1]+h*math.sin(a)],fill=(255,60,60),width=7); d.text((e[0]+8,e[1]),f"{s}: {q['width']:.0f} m",fill=(255,255,0))
G.save(sys.argv[3])
