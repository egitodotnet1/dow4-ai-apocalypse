using System;
using System.Numerics;
using System.Collections.Generic;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Separate only the removable energy cell of a supplied Guard weapon.
// Clip in the joint's coordinate frame. Retain both halves of each crossing
// triangle, with the same winding, UV seam and interpolated surface normals.
public sealed class PowerCell
{
    public const float Seam=-.044f;
    public readonly List<Vertex> Fixed=new(),Battery=new();
    public readonly int[] Upper;
    public readonly int DonorFaces;
    public readonly int SectionEdges;
    public readonly float AreaError;
    public readonly Vector3 Pivot;
    public readonly bool Ion;
    static bool Below(Vertex v)=>v.Point.Y<-.054f && v.Point.Z>.083f && v.Point.Z<.235f;
    static float Area(Vertex a,Vertex b,Vertex c)=>Cross(b.Point-a.Point,c.Point-a.Point).Length()*.5f;
    static Vertex Cut(Vertex a,Vertex b)
    {
        if(a.Point.Y>b.Point.Y)(a,b)=(b,a);
        float t=(Seam-a.Point.Y)/(b.Point.Y-a.Point.Y);
        var point=Lerp(a.Point,b.Point,t);
        point.Y=Seam;
        var n=Lerp(a.Normal,b.Normal,t);
        return new(point,n.LengthSquared()>.0001f?Normalize(n):a.Normal,Vector2.Lerp(a.UV,b.UV,t),a.Bones,a.Weights);
    }
    public PowerCell(Model model)
    {
        if(model.WeaponType is not (Weapon.Lasgun or Weapon.Plasma))throw new ArgumentException("No cell fit");
        Ion=model.WeaponType==Weapon.Plasma;
        Pivot=Ion?new(-.003f,Seam,.179f):new(-.007f,Seam,.154f);
        var remain=new List<int>(model.Gun.Length);
        var poly=new Vertex[5];
        var tri=new Vertex[3];
        float error=0;
        for(int k=0;k<model.Gun.Length;k+=3)
        {
            for(int i=0;i<3;i++)tri[i]=model.Mesh[model.Gun[k+i]];
            if(!Below(tri[0]) && !Below(tri[1]) && !Below(tri[2]))
            {
                for(int i=0;i<3;i++)remain.Add(model.Gun[k+i]);
                continue;
            }
            DonorFaces++;
            int count=Battery.Count;
            float covered=Clip(true,Battery);
            float upper=Clip(false,Fixed);
            if(upper>0)SectionEdges++;
            if(Battery.Count==count)throw new InvalidOperationException("Cell cut missed");
            error+=Math.Abs(covered+upper-Area(tri[0],tri[1],tri[2]));
        }
        AreaError=error;
        Upper=remain.ToArray();
        if(DonorFaces!=(Ion?93:42) || SectionEdges!=(Ion?39:21) || !float.IsFinite(error) || error>1e-6f)
            throw new InvalidOperationException("Wrong power cell fit");
        float Clip(bool low,List<Vertex> target)
        {
            int n=0;
            for(int i=0;i<3;i++)
            {
                var x=tri[i];var y=tri[(i+1)%3];
                bool include=x.Point.Y<Seam;
                if(include==low)poly[n++]=x;
                if(include!=(y.Point.Y<Seam))poly[n++]=Cut(x,y);
            }
            float area=0;
            for(int i=1;i+1<n;i++)
            {
                target.Add(poly[0]);target.Add(poly[i]);target.Add(poly[i+1]);
                area+=Area(poly[0],poly[i],poly[i+1]);
            }
            return area;
        }
    }
}

public readonly record struct CellChange(Link Cell,Vector3 Hand,float Touch,float Show,float Seat)
{
    static float Rise(float t,float a,float b)
    {
        float u=Math.Clamp((t-a)/(b-a),0,1);
        return u*u*(3-2*u);
    }
    static float Band(float t,float a,float b,float c,float d)=>Rise(t,a,b)*(1-Rise(t,c,d));
    public static CellChange At(Weapon kind,float t)
    {
        bool plasma=kind==Weapon.Plasma;
        float contact=ReloadPlan.For(kind).Seat.At;
        float present=Band(t,0,plasma?.203f:.212f,contact+.034f,1);
        float grasp=Band(t,.044f,plasma?.177f:.195f,contact+.042f,.974f);
        float outOfSocket=plasma?Band(t,.271f,.403f,.629f,contact):Band(t,.208f,.359f,.604f,contact);
        float low=plasma?Band(t,.372f,.49f,.538f,.688f):Band(t,.324f,.465f,.521f,.664f);
        float seat=Band(t,contact-.014f,contact,contact+.012f,contact+.081f);
        var pivot=plasma?new Vector3(-.003f,PowerCell.Seam,.179f):new Vector3(-.007f,PowerCell.Seam,.154f);
        // Unlock the round plasma connector with a turn and take it
        // straight down. The rectangular lasgun pack leaves its rails square.
        float unlock=plasma?Band(t,.18f,.267f,.72f,.806f):0;
        var twist=Quaternion.CreateFromYawPitchRoll(-.31f*low+.39f*unlock,
            (plasma?-.54f:-.711f)*low,(plasma?-.12f:.172f)*low);
        var motion=new Vector3(-.064f*low,-.132f*outOfSocket-.034f*low+.003f*seat,-.036f*low);
        var cell=new Link(pivot+motion-Transform(pivot,twist),twist);
        var holder=cell.Apply(pivot+new Vector3(-.066f,plasma?-.068f:-.063f,-.023f));
        return new(cell,ShoulderGrip.Reach(ShoulderGrip.Fore(kind),holder,grasp),grasp,present,seat);
    }
}

public sealed partial class Runner
{
    public CellChange CellPose=>CellChange.At(Gun,ServicePose);
}

public sealed partial class Furniture
{
    // A recessed plate seals the receiver. The matching mobile lid has
    // insulated copper terminals that disappear into the well on insertion.
    public static Furniture Contacts(bool ion,bool moving)
    {
        var f=new Furniture(Weapon.Native);
        var flat=Quaternion.Identity;
        float x=ion?-3:-7,z=ion?179:154;
        if(!moving)
        {
            f.Panel(new(x,-41.1f,z),new(ion?94:61,5.4f,ion?96:116),flat,2);
            f.Panel(new(x,-43.65f,z),new(40,.51f,76),flat,0);
            for(int j=-1;j<=1;j+=2)
                f.Panel(new(x,-43.95f,z+19*j),new(22,.51f,6),flat,3);
        }
        else
        {
            if(ion)
            {
                var along=Quaternion.CreateFromAxisAngle(UnitX,-MathF.PI*.5f);
                f.Revolve(new(x,-44.29f,z),along,20,(-3,46,0),(-.7f,46,0),(0,44,1),(0,1,2));
            }
            else f.Panel(new(x,-45.65f,z),new(58,3,113),flat,2);
            for(int j=-1;j<=1;j+=2)
            {
                f.Panel(new(x,-42.1f,z+19*j),new(40,5,14),flat,2);
                for(int i=-1;i<=1;i++)
                    f.Panel(new(x+11*i,-37.8f,z+19*j),new(8,6,8),flat,3);
            }
        }
        return f;
    }
}
