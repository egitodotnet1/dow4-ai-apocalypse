// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Model space: +Z points to the waiting infantry, Y up. The pad centre is
// walkable. All fixed hardware stands toward the shutter at the back of the ring.
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
using V=System.Numerics.Vector3;
using T=System.Numerics.Vector2;

namespace NorthVandea;
internal enum FoundryPaint { Gate, Brass, Lens }
internal readonly record struct GateVertex(V Point,V Normal,T UV);
internal sealed class LockPlate {
    // Rectangles on the existing winter gate texture. Inset all repeating
    // pieces so the snow, crimson and steel do not bleed at the first mip.
    internal enum Cut { Steel, Stone, Red, Snow, Trim, Shade, Black, Roundel, Inlay }
    internal readonly List<GateVertex> Vertices=new();
    internal readonly List<int> Triangles=new();
    internal int Count=>Triangles.Count/3;
    static (float,float,float,float) Rectangle(Cut mark)=>mark switch {
        Cut.Steel=>(788,539,997,733),
        Cut.Trim=>(11,275,232,475),
        Cut.Red=>(531,536,734,739),
        Cut.Black=>(16,794,238,1001),
        Cut.Snow=>(16,46,245,232),
        Cut.Shade=>(272,795,500,1001),
        Cut.Roundel=>(7,362,108,463),
        Cut.Inlay=>(14,31,240,230),
        _=>(528,278,748,480)
    };
    internal void Face(V a,V b,V c,V d,Cut type,bool flip=false){
        if(flip){(a,b,c,d)=(b,a,d,c);}
        var n=V.Normalize(V.Cross(b-a,c-a));
        if(!float.IsFinite(n.X+n.Y+n.Z))throw new InvalidOperationException("Empty face");
        var (l,t,r,bottom)=Rectangle(type);
        float x0=l/1024f,x1=r/1024f,y0=1-bottom/1024f,y1=1-t/1024f;
        int i=Vertices.Count;
        Vertices.Add(new(a,n,new(x0,y0)));Vertices.Add(new(b,n,new(x1,y0)));
        Vertices.Add(new(c,n,new(x1,y1)));Vertices.Add(new(d,n,new(x0,y1)));
        Triangles.Add(i);Triangles.Add(i+1);Triangles.Add(i+2);
        Triangles.Add(i);Triangles.Add(i+2);Triangles.Add(i+3);
    }
    internal void Tri(V a,V b,V c,Cut type) {
        var n=V.Normalize(V.Cross(b-a,c-a));int i=Vertices.Count;
        if(!float.IsFinite(n.X+n.Y+n.Z))throw new InvalidOperationException("Empty triangle");
        var (l,t,r,z)=Rectangle(type);
        Vertices.Add(new(a,n,new((l+r)/2048f,1-(t+z)/2048f)));
        Vertices.Add(new(b,n,new(l/1024f,1-z/1024f)));Vertices.Add(new(c,n,new(r/1024f,1-z/1024f)));
        Triangles.Add(i);Triangles.Add(i+1);Triangles.Add(i+2);
    }
    internal void Box(V at,float x,float y,float z,Cut type,float pitch=0,float roll=0){
        Quaternion q=Quaternion.CreateFromYawPitchRoll(0,pitch,roll);
        var i=V.Transform(V.UnitX*x*.5f,q);var j=V.Transform(V.UnitY*y*.5f,q);var k=V.Transform(V.UnitZ*z*.5f,q);
        void S(V n,V u,V v)=>Face(at+n-u-v,at+n+u-v,at+n+u+v,at+n-u+v,type);
        S(k,i,j);S(-k,-i,j);S(i,-k,j);S(-i,k,j);S(j,i,-k);S(-j,i,k);
    }
    internal void Post(V a,V b,float r0,float r1,Cut type,int seg=8,bool cap=true) {
        V w=V.Normalize(b-a);
        V u=V.Normalize(V.Cross(Abs(w.Y)>.87f?V.UnitZ:V.UnitY,w));
        V v=V.Cross(w,u),old=u;
        for(int j=1;j<=seg;j++){
            float angle=j*Tau/seg;
            var s=j==seg?u:u*Cos(angle)+v*Sin(angle);
            var p=a+old*r0;var r=a+s*r0;
            var e=b+old*r1;var f=b+s*r1;
            Face(p,r,f,e,type);
            if(cap){Tri(a,r,p,type);Tri(b,e,f,type);}
            old=s;
        }
    }
}
internal readonly struct SignalAxes {
    internal readonly V Centre,Forward,Right,Foot;
    internal readonly bool High;
    internal static readonly V Pivot=new(0,3.07f,1.45f);
    internal static float Angle(float open)=>.40f+1.86f*Math.Clamp(open,0,1);
    internal SignalAxes(in Lever at,Hillside floor) {
        High=at.Yard;
        Centre=new(at.At.X,at.Level,-at.At.Z);
        Foot=new(at.Foot.X,at.Level,-at.Foot.Z);
        Forward=V.Normalize(Centre-Foot);
        Right=V.Cross(V.UnitY,Forward);
        if(!High)Foot.Y=floor.Level(new(Foot.X,-Foot.Z));
        if(!float.IsFinite(Foot.Y)||Abs(Foot.Y-Centre.Y)>1.2f)throw new InvalidOperationException("Gate table height");
    }
    internal V Place(V p)=>Foot+Right*p.X+V.UnitY*p.Y+Forward*p.Z;
    internal static V Reflect(V p)=>new(p.X,p.Y,-p.Z);
}
internal sealed class Lockstand {
    internal readonly LockPlate Frame=new(),Trim=new(),Handle=new(),Lights=new();
    internal const float Radius=Lever.Radius;
    static readonly V Ex=V.UnitX,Ey=V.UnitY,Ez=V.UnitZ;
    internal Lockstand() { Cabinet();Mechanism();Crest(); }
    const LockPlate.Cut Dark=LockPlate.Cut.Black,Blue=LockPlate.Cut.Shade,
        Enamel=LockPlate.Cut.Red,Steel=LockPlate.Cut.Steel,Edge=LockPlate.Cut.Trim,
        Snow=LockPlate.Cut.Snow,Insert=LockPlate.Cut.Inlay;
    void Cabinet(){
        var f=Frame;
        // Low, sloped armour with a separate foot casting to meet uneven snow.
        f.Box(new(0,-.08f,0),5.1f,.84f,2.64f,Dark);
        f.Box(new(0,.39f,0),4.9f,.22f,2.45f,Steel);
        f.Box(new(0,2.21f,-.03f),4.25f,3.47f,1.85f,Blue);
        f.Box(new(0,3.23f,.56f),3.84f,1.95f,1.27f,Steel,-.22f);
        f.Box(new(0,3.23f,1.138f),3.48f,1.6f,.24f,Dark,-.22f);
        f.Box(new(0,2.25f,1.23f),3.75f,.18f,.48f,Edge);
        f.Box(new(0,3.93f,1.02f),3.71f,.17f,.35f,Edge);
        f.Box(new(0,4.16f,-.19f),4.54f,.30f,1.92f,Blue);
        f.Box(new(0,4.36f,-.26f),4.33f,.14f,1.76f,Snow);
        // Rear of the cabinet is visible on a sortie back into the fortress.
        f.Box(new(0,2.49f,-1.008f),3.72f,2.77f,.15f,Enamel);
        for(int k=0;k<5;k++)f.Box(new(0,1.52f+k*.31f,-1.111f),2.96f,.14f,.15f,Dark,.28f);
        for(int i=-1;i<=1;i+=2){
            float x=2.02f*i;
            f.Box(new(x,2.29f,.72f),.36f,3.63f,.91f,Steel);
            f.Box(new(x,2.30f,1.204f),.19f,2.91f,.08f,Enamel);
            f.Box(new(x,.79f,.77f),.62f,.57f,1.03f,Blue);
            f.Box(new(x,3.93f,.69f),.55f,.36f,.99f,Blue);
            var elbow=new V(i*2.46f,2.5f,-.19f);
            f.Post(elbow-.45f*i*Ex,elbow,.79f,.68f,Dark,10);
            f.Post(elbow,elbow+.13f*i*Ex,.57f,.53f,Edge);
            Trim.Post(elbow+.13f*i*Ex,elbow+.16f*i*Ex,.32f,.32f,Insert,6);
            // Raised, gasketed hand rails protect the switch throw.
            V hand=new(i*1.58f,2.54f,1.85f);
            f.Post(hand,hand+.85f*Ey-.2f*Ez,.087f,.087f,Edge,6,false);
            f.Post(hand,hand-.49f*Ez,.087f,.10f,Steel,6);
            f.Post(hand+.85f*Ey-.2f*Ez,hand+.83f*Ey-.69f*Ez,.087f,.10f,Steel,6);
            f.Box(new(i*1.01f,1.38f,.96f),1.63f,1.18f,.18f,Steel);
            for(int a=0;a<3;a++)f.Box(new(i*1.01f,1.02f+.3f*a,1.075f),1.2f,.15f,.13f,Dark);
            Trim.Box(new(i*1.05f,.6f,1.045f),1.64f,.1f,.14f,Insert);
            for(int a=0;a<2;a++){
                var p=new V(x,.93f+a*2.84f,1.26f);
                Trim.Post(p,p+.095f*Ez,.13f,.125f,Insert,6);
            }
        }
    }
    void Mechanism(){
        var v=SignalAxes.Pivot;
        Frame.Post(v-Ex*.92f,v+Ex*.92f,.36f,.36f,Blue,10);
        for(int i=-1;i<=1;i+=2){
            Frame.Post(v+Ex*.72f*i,v+Ex*.95f*i,.40f,.4f,Edge,8);
            Handle.Post(new(.4f*i,0,0),new(.4f*i,1.09f,0),.13f,.1f,Edge,6,false);
            Handle.Post(new(.4f*i,.44f,0),new(.4f*i,.72f,0),.148f,.14f,Dark,6);
            var clock=new V(i*1.19f,3.56f,1.23f);
            Frame.Post(clock,clock+.1f*Ez,.261f,.24f,Edge,10);
            Lights.Post(clock+.102f*Ez,clock+.14f*Ez,.171f,.16f,Insert,10);
        }
        Handle.Post(new(-.72f,1.08f,0),new(.72f,1.08f,0),.207f,.207f,Enamel,10);
        for(int i=-1;i<=1;i+=2)Handle.Post(new(.67f*i,1.08f,0),new(.77f*i,1.08f,0),.22f,.19f,Dark);
        Handle.Box(new(0,1.08f,.207f),.4f,.063f,.017f,Snow);
    }
    void Crest(){
        // A shutter beacon above infantry height. The ornaments face both
        // approaches and are separate from the two self-lit lamp bars.
        Frame.Box(new(0,5.77f,-.74f),.83f,3.70f,.77f,Blue);
        Frame.Box(new(0,5.67f,-.345f),.42f,3.45f,.065f,Enamel);
        Frame.Box(new(0,6.73f,-.73f),5.26f,1.3f,.67f,Blue);
        Frame.Box(new(0,7.42f,-.73f),5.53f,.26f,.91f,Steel);
        Frame.Box(new(0,7.59f,-.73f),5.21f,.12f,.86f,Snow);
        Frame.Box(new(0,6.08f,-.73f),5.34f,.215f,.72f,Dark);
        for(int j=-1;j<=1;j+=2){
            float z=-.73f+.35f*j;
            for(int i=-1;i<=1;i+=2){
                Trim.Box(new(2.45f*i,6.75f,z),.21f,1.17f,.11f,Insert);
                Lights.Box(new(1.49f*i,6.76f,z),1.55f,.665f,.087f,Insert);
                for(int k=0;k<2;k++)
                    Frame.Box(new((1.23f+.51f*k)*i,6.76f,z+.062f*j),.08f,.8f,.07f,Dark,0,-.17f);
            }
            var p=new V(0,6.71f,z+.056f*j);
            Trim.Post(p,p+.17f*j*Ez,.87f,.735f,Insert,8);
            Frame.Post(p+.17f*j*Ez,p+.216f*j*Ez,.679f,.61f,Dark,8);
            float surface=z+.28f*j;
            Frame.Face(new(-.49f*j,6.22f,surface),new(.49f*j,6.22f,surface),
                       new(.49f*j,7.20f,surface),new(-.49f*j,7.20f,surface),LockPlate.Cut.Roundel);
        }
    }
    // Restrict the permanent footprint to a few worn recesses and show its
    // luminous outer edge only for the local side when the control is relevant.
    internal static LockPlate Halo(in SignalAxes a,Hillside map){
        var p=new LockPlate();var centre=a.Centre;var lateral=a.Right;var axis=a.Forward;
        bool high=a.High;
        V Point(float k,float radius){
            float t=k*Tau/72f;
            var q=centre+lateral*(Cos(t)*radius)+axis*(Sin(t)*radius);
            q.Y=high?Gallery.Up+.124f:map.Level(new(q.X,-q.Z))+.098f;
            return q;
        }
        for(int i=0;i<72;i++){
            if(i%6 is 0 or 5||i>=51&&i<=57)continue;
            float r=Radius-(i%18 is 1 or 16?.82f:.43f);
            p.Face(Point(i,r),Point(i+1,r),Point(i+1,Radius),Point(i,Radius),Snow);
        }
        for(int i=0;i<3;i++){
            float t=18+18*i;
            if(i==2)t=0;
            p.Tri(Point(t-1.55f,8.63f),Point(t,7.15f),Point(t+1.55f,8.63f),Snow);
        }
        return p;
    }
}
