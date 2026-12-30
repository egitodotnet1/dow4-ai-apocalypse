using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// Casts work in metres in one primitive's frame. A box with a spherical skin
// represents a slab, a capsule or a sphere without changing the intersection law.
internal static class HullMath
{
    static bool Slab(float p,float v,float half,ref float start,ref float end)
    {
        if (Abs(v)<1e-9f) return Abs(p)<=half;
        float a=(-half-p)/v;
        float b=(half-p)/v;
        start=Max(start,Min(a,b));
        end=Min(end,Max(a,b));
        return start<=end;
    }

    static bool Bounds(Vector3 p,Vector3 v,Vector3 half,ref float start,ref float end) =>
        Slab(p.X,v.X,half.X,ref start,ref end) &&
        Slab(p.Y,v.Y,half.Y,ref start,ref end) &&
        Slab(p.Z,v.Z,half.Z,ref start,ref end);

    static float Next(float p,float v,float half,float at,float end)
    {
        if (Abs(v)<1e-9f) return end;
        float a=(-half-p)/v, b=(half-p)/v;
        if (a>at && a<end) end=a;
        if (b>at && b<end) end=b;
        return end;
    }

    static float Gap2(Vector3 p,Vector3 half)
    {
        var d=Vector3.Max(Vector3.Abs(p)-half,Zero);
        return d.LengthSquared();
    }

    // Squared distance from a line to an axis-aligned box is piecewise
    // quadratic. Only the six face planes can change the active coordinates.
    // Bracket each piece before solving so a grazing hit cannot jump a corner.
    internal static float Hit(Vector3 p,Vector3 unit,Vector3 half,float r,float limit)
    {
        float a=0,end=limit;
        if (!Bounds(p,unit,half+new Vector3(r),ref a,ref end)) return limit;
        if (r<=0) return a;
        float r2=r*r;
        for (int pass=0;pass<7;pass++)
        {
            Vector3 q=p+unit*a;
            float c=Gap2(q,half)-r2;
            if (c<=1e-7f) return a;
            if (a>=end) break;
            float b=Next(p.X,unit.X,half.X,a,end);
            b=Next(p.Y,unit.Y,half.Y,a,b);
            b=Next(p.Z,unit.Z,half.Z,a,b);
            Vector3 mid=q+unit*((b-a)*.5f);
            Vector3 d=q, v=unit;
            if (Abs(mid.X)<=half.X) {d.X=0;v.X=0;} else d.X-=CopySign(half.X,mid.X);
            if (Abs(mid.Y)<=half.Y) {d.Y=0;v.Y=0;} else d.Y-=CopySign(half.Y,mid.Y);
            if (Abs(mid.Z)<=half.Z) {d.Z=0;v.Z=0;} else d.Z-=CopySign(half.Z,mid.Z);
            double s=Dot(d,v);
            if (s<0)
            {
                // Work relative to the entry slab rather than a distant muzzle.
                double h=s*s-(double)Dot(v,v)*c;
                if (h>=-1e-7)
                {
                    double t=c/(Math.Sqrt(Math.Max(0,h))-s);
                    if (t<=b-a+1e-6) return Min(limit,a+(float)t);
                }
            }
            a=b;
        }
        return limit;
    }

    static bool Segment(Vector3 p,Vector3 dir,Vector3 half,float r,float length) =>
        Hit(p,dir,half,r,length)<length || Gap2(p+dir*length,half)<=r*r;

    // Is the perpendicular projection of a point inside the swept axis?
    // The axis spans u, while a step spans flat * span + u * rise.
    static bool Over(Vector3 p,Vector3 u,Vector3 flat,float span,float rise,float length)
    {
        float v=Dot(p,flat)/span;
        if (v<0 || v>1) return false;
        float y=Dot(p,u)-rise*v;
        return y>=0 && y<=length;
    }

    static bool EdgeCross(Vector3 p,Vector3 edge,float h,float dh,Vector3 u,
                          Vector3 flat,float span,float rise,float length)
    {
        if (Abs(dh)<1e-9f) return false;
        float t=-h/dh;
        return t>=0 && t<=1 && Over(p+t*edge,u,flat,span,rise,length);
    }

    // A swept upright capsule is a rounded parallelogram. Test its four
    // borders, then the only remaining possibilities: a projected box vertex
    // over the interior, or an edge piercing the parallelogram. This also
    // handles banked aircraft, slopes and diagonal movement without stepping.
    internal static bool Body(Vector3 lo,Vector3 step,Vector3 up,float body,Vector3 half,float r)
    {
        Vector3 vertical=up*body;
        float a=0,b=1;
        if (!Bounds(lo+vertical*.5f,step,half+Vector3.Abs(vertical)*.5f+new Vector3(r),ref a,ref b))
            return false;
        float length=step.Length();
        if (length<1e-6f) return Segment(lo,up,half,r,body);
        Vector3 unit=step/length;
        if (Abs(up.X)<1e-6f && Abs(up.Z)<1e-6f)
            return Segment(lo+vertical*.5f,unit,half+UnitY*(body*.5f),r,length);
        if (Segment(lo,unit,half,r,length) || Segment(lo+vertical,unit,half,r,length) ||
            Segment(lo,up,half,r,body) || Segment(lo+step,up,half,r,body)) return true;
        float rise=Dot(step,up);
        Vector3 flat=step-rise*up;
        float span=flat.Length();
        if (span<1e-6f) return false;
        flat/=span;
        Vector3 normal=Cross(up,flat);
        var dx=UnitX*(2*half.X);
        var dy=UnitY*(2*half.Y);
        var dz=UnitZ*(2*half.Z);
        for (int k=0;k<8;k++)
        {
            Vector3 p=new((k&1)==0 ? -half.X : half.X,(k&2)==0 ? -half.Y : half.Y,
                          (k&4)==0 ? -half.Z : half.Z);
            p-=lo;
            float h=Dot(normal,p);
            if (Abs(h)<=r && Over(p,up,flat,span,rise,body)) return true;
            if ((k&1)==0 && EdgeCross(p,dx,h,normal.X*dx.X,up,flat,span,rise,body)) return true;
            if ((k&2)==0 && EdgeCross(p,dy,h,normal.Y*dy.Y,up,flat,span,rise,body)) return true;
            if ((k&4)==0 && EdgeCross(p,dz,h,normal.Z*dz.Z,up,flat,span,rise,body)) return true;
        }
        return false;
    }
}
