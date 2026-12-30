using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Only the foreground copy is divided. A cut across an indexed triangle retains
// both original UV seams, winding, and a common boundary between the two parts.
public sealed class Feed
{
    public readonly record struct Vertex(Vector3 P,Vector3 N,Vector2 UV)
    {
        internal static Vertex Mix(Vertex a,Vertex b,float t)
        {
            var n=Lerp(a.N,b.N,t);
            return new(Lerp(a.P,b.P,t),n.LengthSquared()>.00001f?Normalize(n):a.N,
                       Vector2.Lerp(a.UV,b.UV,t));
        }
    }

    public sealed class Skin
    {
        public readonly List<Vertex> Points=new();
        public readonly List<int> Faces=new();
        readonly Dictionary<Vertex,int> keys=new();
        int Index(Vertex v)
        {
            if(!keys.TryGetValue(v,out int i))
            {
                i=Points.Count;
                keys.Add(v,i);
                Points.Add(v);
            }
            return i;
        }
        internal void Append(ReadOnlySpan<Vertex> loop)
        {
            for(int i=2;i<loop.Length;i++)
            {
                var a=loop[0];
                var b=loop[i-1];
                var c=loop[i];
                if(Cross(b.P-a.P,c.P-a.P).LengthSquared()<1e-19f)continue;
                Faces.Add(Index(a));Faces.Add(Index(b));Faces.Add(Index(c));
            }
        }
    }
    public const float Ceiling=-.006f, Rear=.108f, Front=.388f;
    public readonly Skin Fixed=new(), Box=new();
    public readonly bool Detachable;
    static float Gap(Vector3 p,int plane)=>plane switch
    {
        0=>Ceiling-p.Y,
        1=>p.Z-Rear,
        _=>Front-p.Z
    };
    // Start from the inside endpoint on both traversals of a shared edge.
    static Vertex Cut(Vertex a,Vertex b,float da,float db)
        =>da>=0?Vertex.Mix(a,b,da/(da-db)):Vertex.Mix(b,a,db/(db-da));
    public Feed(Vertex[] vertices,int[] faces)
    {
        if(vertices.Length>36000 || faces.Length%3!=0) throw new ArgumentException("Unexpected surface");
        foreach(var v in vertices)
            if(!float.IsFinite(v.P.LengthSquared()+v.N.LengthSquared()+v.UV.LengthSquared()))
                throw new ArgumentException("Non-finite surface");
        Span<Vertex> scratch=stackalloc Vertex[18];
        var input=scratch.Slice(0,6);
        var piece=scratch.Slice(6,6);
        var offcut=scratch.Slice(12,6);
        for(int j=0;j<faces.Length;j+=3)
        {
            for(int k=0;k<3;k++)
            {
                int i=faces[j+k];
                if((uint)i>=(uint)vertices.Length) throw new ArgumentException("Missing triangle corner");
                input[k]=vertices[i];
            }
            int size=3;
            for(int plane=0;plane<3 && size>=3;plane++)
            {
                var a=input[size-1];float da=Gap(a.P,plane);
                int n=0,m=0;
                bool crosses=false;
                for(int k=0;k<size;k++)
                {
                    var b=input[k];float db=Gap(b.P,plane);
                    if((da<0 && db>0) || (da>0 && db<0))
                    {
                        var split=Cut(a,b,da,db);
                        piece[n++]=split;offcut[m++]=split;
                    }
                    if(db>=0)piece[n++]=b;
                    if(db<=0)offcut[m++]=b;
                    crosses|=db<0;
                    a=b;da=db;
                }
                // A coplanar face belongs to the magazine exactly once.
                if(crosses) Fixed.Append(offcut.Slice(0,m));
                piece.Slice(0,n).CopyTo(input);
                size=n;
            }
            if(size>=3)Box.Append(input.Slice(0,size));
        }
        Vector3 low=new(10),high=new(-10);
        foreach(var v in Box.Points)
        {
            low=Min(v.P,low);high=Max(v.P,high);
        }
        Detachable=Fixed.Faces.Count>=180 && Box.Faces.Count>=36 &&
                   low.Y<-.13f && low.Y>-.34f && high.Y>-.013f &&
                   low.X<-.027f && low.X>-.09f && high.X>.027f && high.X<.09f &&
                   low.Z>.110f && high.Z<.385f && high.Z-low.Z>.098f &&
                   Fixed.Points.Count<65000 && Box.Points.Count<65000;
    }
}

public readonly record struct BoltReload(Link Box,Link Palm,Link Handle,float Load)
{
    static float Ease(float t,float a,float b)
    {
        float s=Math.Clamp((t-a)/(b-a),0,1);
        return s*s*(3-2*s);
    }
    static float Hold(float t,float a,float b,float c,float d)
        =>Ease(t,a,b)*(1-Ease(t,c,d));

    public static float Present(float t)=>Hold(t,.125f,.285f,.595f,.714f);
    public static BoltReload At(float t,Vector3 rest)
    {
        var identity=Quaternion.Identity;
        // Start the rotation only once the entire top of the magazine is clear.
        float take=Hold(t,.182f,.32f,.537f,.68f);
        float angle=Hold(t,.286f,.408f,.493f,.565f);
        float reach=Hold(t,.326f,.457f,.458f,.564f);
        float press=Hold(t,.673f,ReloadPlan.For(Weapon.Bolter).Seat.At,.71f,.743f);
        var hinge=new Vector3(0,Feed.Ceiling,.234f);
        var move=new Vector3(-.139f*angle,-.148f*take-.087f*reach+.005f*press,.034f*angle-.06f*reach);
        var turn=Quaternion.CreateFromYawPitchRoll(-.34f*angle,.76f*angle,.22f*reach);
        var mag=new Link(hinge+move-Transform(hinge,turn),turn);
        // The armoured gauntlet wraps a 100 mm box. Bring its palm to the base
        // and release the same point after seating, before charging the bolt.
        var grab=Hold(t,.016f,.158f,.713f,.813f);
        var hold=mag.Apply(new Vector3(-.009f,-.162f,.259f));
        var hand=Link.Mix(new(rest,identity),new(hold,turn*Quaternion.CreateFromAxisAngle(UnitX,-.184f)),grab);
        var rack=Hold(t,.811f,.872f,.89f,.938f);
        var handle=new Link(new(-.088f,.129f,.144f-.143f*rack),identity);
        float slide=Hold(t,.739f,.811f,.934f,.999f);
        hand=Link.Mix(hand,new(handle.Shift+new Vector3(-.04f,.034f,0),
                        Quaternion.CreateFromYawPitchRoll(-.55f,.08f,-.48f)),slide);
        return new(mag,hand,handle,t>0?take:0);
    }
}
