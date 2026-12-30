using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// Double-sided triangles in the rest frame of one moving part. A shot with
// thickness encounters either a face, one of the three edges, or a vertex.
internal readonly struct Facet
{
    internal readonly Vector3 A,B,C;
    internal Facet(Vector3 a,Vector3 b,Vector3 c) { A=a; B=b; C=c; }
    internal Vector3 Sum => A+B+C;

    static double Inner(Vector3 a,Vector3 b) =>
        (double)a.X*b.X+(double)a.Y*b.Y+(double)a.Z*b.Z;

    static float Root(double a,double b,double c,float limit)
    {
        if (c<=0) return 0;
        if (b>=0 || a<=1e-15) return limit;
        double disc=b*b-a*c;
        if (disc<0) return limit;
        double t=c/(Math.Sqrt(disc)-b);
        return t<limit ? (float)t : limit;
    }

    // A spherical end cap at p and the open cylinder p -> p + edge.
    // The next edge supplies the other end cap.
    static float Tube(Vector3 p,Vector3 edge,Vector3 dir,double rr,float limit)
    {
        double axis=Inner(edge,edge);
        double motion=Inner(dir,dir),slope=Inner(dir,p),distance=Inner(p,p)-rr;
        limit=Root(motion,slope,distance,limit);
        if (limit==0 || axis<1e-15) return limit;
        double speed=Inner(dir,edge);
        double start=Inner(p,edge);
        float t=Root(motion-speed*speed/axis,slope-start*speed/axis,distance-start*start/axis,limit);
        double at=start+speed*t;
        return at>=0 && at<=axis ? t : limit;
    }

    // The edge test is unchanged by translation along the face normal.
    static bool Inside(Vector3 p,Vector3 ab,Vector3 ac,Vector3 n)
    {
        float u=Dot(Cross(p,ac),n),v=Dot(Cross(ab,p),n);
        float area=Dot(n,n);
        float eps=area*2e-6f;
        return u>=-eps && v>=-eps && u+v<=area+eps;
    }

    internal float Cast(Vector3 from,Vector3 dir,float radius,float limit)
    {
        Vector3 p=from-A,ab=B-A,ac=C-A;
        var n=Cross(ab,ac);
        float nn=n.LengthSquared();
        if (nn>1e-18f)
        {
            float face=Dot(p,n),velocity=Dot(dir,n);
            float dist=radius>0 ? radius*Sqrt(nn) : 0;
            float gap=Abs(face)-dist;
            if (gap<=0)
            {
                if (Inside(p,ab,ac,n)) return 0;
            }
            else if (face*velocity<0)
            {
                float t=gap/Abs(velocity);
                if (t<limit && Inside(p+t*dir,ab,ac,n))
                {
                    if (radius==0) return t;
                    limit=t;
                }
            }
            else return limit;
        }
        if (radius<=0) return limit;
        double rr=(double)radius*radius;
        limit=Tube(p,ab,dir,rr,limit);
        if (limit<=0) return 0;
        limit=Tube(from-B,C-B,dir,rr,limit);
        return limit<=0 ? 0 : Tube(from-C,-ac,dir,rr,limit);
    }
}
