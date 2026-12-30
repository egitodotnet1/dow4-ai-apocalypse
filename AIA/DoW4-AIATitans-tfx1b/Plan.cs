using System;
using System.Numerics;
namespace AIATitans;

internal sealed record Port(string Socket,string Id,string Part,Vector3 Center,Vector3 Forward,int[] Rim,string Fit,string Effect,string Opening);
internal sealed record SectionSpec(string Name,Vector3 Pivot,int[][] Ranges,int Bone,bool Fixed);
internal sealed record ModelSpec(string Kind,string Marker,string MeshHash,string Geometry,string WalkHash,int BoneCount,float Scale,int[] Bases,int[] Counts,SectionSpec[] Sections,Slot[] Slots);
internal sealed record Slot(int Number,string Name,string Guid,string Visual,params Port[] Ports);
internal static class Plan
{
    internal static Slot Match(ModelSpec spec,string id,string visual,int length)
    {
        foreach(var s in spec.Slots)
            if(string.Equals(s.Guid,id,StringComparison.OrdinalIgnoreCase) &&
               (s.Visual==visual || s.Visual+"(Clone)"==visual) && s.Ports.Length==length) return s;
        return null;
    }
    internal static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    internal static Vector3 RingCenter(Vector3[] rim, Port p)
    {
        Vector3 mean=Vector3.Zero;
        foreach(var v in rim)mean+=v;
        mean/=rim.Length;
        if(p.Fit=="mean")return mean;
        if(p.Fit=="bounds"){
            Vector3 lo=rim[0], hi=rim[0];
            foreach(var v in rim){lo=Vector3.Min(lo,v);hi=Vector3.Max(hi,v);}
            return (lo+hi)*.5f;
        }
        if(p.Fit!="circle")throw new ArgumentException("Unknown rim fit");
        // The right arm's ring has uneven vertex spacing. Fit the circle
        // in the outlet plane instead of averaging those vertices.
        var u=Vector3.Normalize(Vector3.Cross(Vector3.UnitY,p.Forward));
        var v2=Vector3.Cross(p.Forward,u);
        double xx=0,xy=0,yy=0,sx=0,sy=0;
        foreach(var point in rim)
        {
            double x=Vector3.Dot(point-mean,u), y=Vector3.Dot(point-mean,v2);
            xx+=x*x;yy+=y*y;xy+=x*y;sx+=x*(x*x+y*y);sy+=y*(x*x+y*y);
        }
        double det=2*(xx*yy-xy*xy);
        if(!(det>1e-12))throw new ArgumentException("degenerate rim");
        return mean+u*(float)((yy*sx-xy*sy)/det)+v2*(float)((xx*sy-xy*sx)/det);
    }
    static float Bearing(Vector3 x) => MathF.Atan2(x.X,x.Z);
    static float Elevation(Vector3 x) => MathF.Atan2(x.Y,MathF.Sqrt(x.X*x.X+x.Z*x.Z));
    internal static Quaternion Aim(Port p,Vector3 pivot,Vector3 goal)
    {
        const float rad=MathF.PI/180;
        if(!Finite(goal) || Vector3.DistanceSquared(goal,pivot)<0.0025f)return Quaternion.Identity;
        var delta=p.Center-pivot;
        var desired=goal-pivot;
        bool pod=p.Effect=="apoc", tail=p.Effect=="tail", mouth=p.Part=="mouth";
        var q=Quaternion.Identity;
        // Solve about the real joint. Looking straight from the pivot would
        // miss the outlet offset on the right arm at short distances.
        var az0=Bearing(p.Forward);var el0=Elevation(p.Forward);
        var undo=Quaternion.Conjugate(Quaternion.CreateFromYawPitchRoll(az0,-el0,0));
        for(int i=0;i<10;i++)
        {
            var d=desired-Vector3.Transform(delta,q);
            if(d.LengthSquared()<0.0001f)break;
            float yaw=MathF.IEEERemainder(Bearing(d)-az0,2*MathF.PI);
            float limit=(pod?35:tail?32:mouth?16:45)*rad;
            yaw=Math.Clamp(yaw,-limit,limit);
            // Raised launch paths clear the curved back. Only a straight
            // ray or the oral flash bank pitches directly toward a target.
            float pitch=pod ? 0f : tail ? -9f*rad :
                Math.Clamp(el0-Elevation(d),-(mouth?13:22)*rad,(mouth?14:32)*rad);
            // The model axis is canted. Undo its full yaw and pitch
            // before applying the desired frame, preserving the joint.
            var next=Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(az0+yaw,pitch-el0,0)*undo);
            var change=(q-next).LengthSquared();
            q=next;
            if(change<1e-13f)break;
        }
        return q;
    }

    // Interpolate no farther than the angular budget and avoid flipping
    // between antipodal representations of the same rotation.
    internal static Quaternion Advance(Quaternion current,Quaternion next,float dt)
    {
        float dot=Math.Clamp(MathF.Abs(Quaternion.Dot(current,next)),0f,1f);
        float angle=2*MathF.Acos(dot);
        return angle<0.00001f ? next : Quaternion.Normalize(Quaternion.Slerp(current,next,
            Math.Clamp(Math.Max(0,dt)*2.5f/angle,0f,1f)));
    }
}

