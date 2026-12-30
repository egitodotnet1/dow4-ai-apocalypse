using System;
using System.Numerics;
using Princeps.Field;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

// An eye palette for BoardingParty only. The body, straps and both legs
// follow the same selected soldier, including ground planting and air poses.
internal sealed class BoardingEye
{
    readonly InfantrySkin skin;
    readonly PoseKey[] ready;
    readonly int socket,head;
    readonly bool cadian;
    internal readonly PoseKey[] Palette;
    internal readonly int[] Faces;
    internal BoardingEye(InfantrySkin source)
    {
        skin=source;
        cadian=source.Regular;
        if(cadian ? source.Joints!=23 || source.Muzzle!=22 || source.Position.Length!=24312 :
            source.Joints!=19 || source.Muzzle!=0 || source.Position.Length!=3726)
            throw new ArgumentException("Unknown section body");
        socket=cadian?14:17;head=cadian?10:3;
        ready=new PoseKey[source.Joints];Palette=new PoseKey[source.Joints];
        source.Evaluate(ActionTake.Shoot,cadian?4/30f:1.50f,ready);
        if(Abs(Quaternion.Dot(ready[source.Muzzle].Turn,ready[socket].Turn))<.9999f)
            throw new ArgumentException("Unpaired muzzle");
        var list=new System.Collections.Generic.List<int>();
        var tri=source.Triangles;
        bool Face(int v)
        {
            var w=source.Influence[v];
            var id=source.Indices;
            return (w.X>.1f && id[v*4]==head)||(w.Y>.1f && id[v*4+1]==head)||
                (w.Z>.1f && id[v*4+2]==head)||(w.W>.1f && id[v*4+3]==head);
        }
        for(int i=0;i<tri.Length;i+=3)
        {
            if(Face(tri[i])||Face(tri[i+1])||Face(tri[i+2]))continue;
            list.Add(tri[i]);list.Add(tri[i+1]);list.Add(tri[i+2]);
        }
        Faces=list.ToArray();
    }

    // This mesh weights all four off-trigger fingers to a single palm.
    // Curl only the distal part in the reference rifle frame on a private copy.
    internal Vector3[] Grip()
    {
        if(!cadian)return skin.Position;
        var points=(Vector3[])skin.Position.Clone();
        var q=FromTo(ready[22].Pivot-ready[14].Pivot,new(0,.074f,Distance(ready[22].Pivot,ready[14].Pivot)));
        var turn=q*ready[16].Turn;
        var centre=Transform(ready[16].Pivot-ready[14].Pivot,q);
        for(int i=0;i<points.Length;i++)
        {
            if(skin.Indices[i*4]!=16 || skin.Influence[i].X<.98f)continue;
            var p=Transform(points[i]-skin.Rest[16],turn)+centre;
            if(p.X>=-.004f || p.Z<.01f)continue;
            float radius=.036f;
            float theta=Min(2.45f,(-p.X-.004f)/radius);
            float reach=radius+p.Z-.061f;
            var curve=new Vector3(-.004f-reach*Sin(theta),p.Y,.061f-radius+reach*Cos(theta));
            float blend=Math.Clamp((p.Z-.01f)/.03f,0,1)*Math.Clamp((.08f-p.Y)/.04f,0,1);
            points[i]+=Transform((curve-p)*blend,Quaternion.Conjugate(turn));
        }
        // Project the curled glove back onto its original edge lengths.
        // Coincident UV seams share one correction.
        var anchors=new System.Collections.Generic.Dictionary<Vector3,int>();
        var map=new int[points.Length];
        for(int i=0;i<points.Length;i++)
        {
            if(!anchors.TryGetValue(skin.Position[i],out int first))anchors.Add(skin.Position[i],first=i);
            map[i]=first;
        }
        var edges=new System.Collections.Generic.List<(int a,int b,float length)>();
        bool Mobile(int k)=>skin.Indices[k*4]==16 && skin.Influence[k].X>.98f;
        for(int k=0;k<Faces.Length;k++)
        {
            int a=map[Faces[k]],b=map[Faces[k%3==2?k-2:k+1]];
            if(a!=b && (Mobile(a)||Mobile(b)))edges.Add((a,b,Distance(skin.Position[a],skin.Position[b])));
        }
        for(int pass=0;pass<48;pass++)
        foreach(var edge in edges)
        {
            var (a,b,d)=edge;
            var axis=points[b]-points[a];
            float len=axis.Length();
            if(len<.000001f)continue;
            float target=Math.Clamp(len,.95f*d,1.05f*d);
            var fix=axis*((len-target)/len*(Mobile(a)&&Mobile(b)?.5f:1));
            if(Mobile(a))points[a]+=fix;
            if(Mobile(b))points[b]-=fix;
        }
        for(int i=0;i<points.Length;i++)points[i]=points[map[i]];
        return points;
    }
    static Quaternion FromTo(Vector3 a,Vector3 b)
    {
        a=Normalize(a);b=Normalize(b);
        if(Dot(a,b)<-.9999f)return Quaternion.CreateFromAxisAngle(Normalize(Cross(a,Abs(a.X)<.9f?UnitX:UnitY)),PI);
        return Quaternion.Normalize(new Quaternion(Cross(a,b),1+Dot(a,b)));
    }

    void Chain(int upper,int lower,int hand,float side)
    {
        var a=ready[upper].Pivot;var b=ready[lower].Pivot;var c=ready[hand].Pivot;
        float first=Distance(a,b),second=Distance(b,c);
        var end=Palette[hand].Pivot;
        var shoulder=Palette[upper].Pivot;
        var reach=end-shoulder;
        float d=reach.Length();
        var line=d>.0001f?reach/d:UnitZ;
        d=Math.Clamp(d,Abs(first-second)+.001f,first+second-.001f);
        shoulder=end-line*d;
        float x=(first*first-second*second+d*d)/(2*d);
        var pole=new Vector3(side*.55f,-1,-.3f);
        var cross=pole-line*Dot(line,pole);
        if(cross.LengthSquared()<.00001f)cross=Cross(line,UnitX);
        var elbow=shoulder+x*line+Sqrt(Max(0,first*first-x*x))*Normalize(cross);
        Palette[upper]=new(shoulder,FromTo(b-a,elbow-shoulder)*ready[upper].Turn);
        Palette[lower]=new(elbow,FromTo(c-b,end-elbow)*ready[lower].Turn);
    }

    internal bool Fit(InfantryMotion selected,Runner r,bool optic)
    {
        if(selected.Skin!=skin || r.OriginKit || r.Gun!=Weapon.Lasgun || optic ||
            r.Shoulder || r.View.Shoulder || r.Held<.999f || r.Cutting)return false;
        selected.Bones.CopyTo(Palette,0);
        if(r.Servicing)return true;
        var gun=InfantryCarry.Read(r,false).Around(r.Rifle.Shift).Attach(r.Rifle);
        var at=ready[socket].Pivot;
        var forward=ready[skin.Muzzle].Pivot-at;
        var q=gun.Turn*FromTo(forward,new(0,cadian?.074f:.01f,forward.Length()));
        var joint=Link.Place(at,gun.Apply(cadian?new(0,.001f,0):new(0,.066f,-.09f)),q);
        void FitPoint(int i)=>Palette[i]=new(joint.Apply(ready[i].Pivot),q*ready[i].Turn);
        FitPoint(skin.Muzzle);FitPoint(socket);
        if(cadian)
        {
            FitPoint(15);FitPoint(16);FitPoint(20);FitPoint(21);
            Chain(12,13,15,1);Chain(18,19,20,-1);
        }
        else
        {
            FitPoint(9);FitPoint(10);
            Chain(5,7,9,1);Chain(6,8,10,-1);
        }
        return true;
    }
}
