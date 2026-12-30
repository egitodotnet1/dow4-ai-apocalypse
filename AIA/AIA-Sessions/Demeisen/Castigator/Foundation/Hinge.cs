// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using Demeisen.F30.Rig;

namespace Demeisen.F30.Foundation;

internal readonly record struct Jack(int Rod,int Sleeve,Vector3 Head,Vector3 Pin,Vector3 Guide,
    float CaseLength,float RodLength,float Inset);
internal readonly record struct Line(int First,Vector3 Seat,Vector3 End,Vector3 Slack,float Length,
    Vector3 Direction,Vector3[] Neutral);
internal sealed record Linkage(int Pelvis,int Thigh,int Shin,int Shoe,Vector3 Hip,Vector3 Knee,Vector3 Ankle,
    double Femur,double Calf,Jack[] Rams,Line Hose);

internal static class Hinge
{
    internal static Vector3 Unit(Vector3 vector)
    {
        float d=vector.LengthSquared();
        if(!(d>1.0e-10f&&d<1.0e7f))throw new ArithmeticException("Invalid traverse axis");
        return vector/MathF.Sqrt(d);
    }

    internal static Vector3 Move(Pose part,Vector3 v)=>part.Position+Vector3.Transform(v,part.Rotation);

    internal static Pose Relative(Pose parent,Pose world)
    {
        var q=Quaternion.Conjugate(parent.Rotation);
        return new(Vector3.Transform(world.Position-parent.Position,q),Quaternion.Normalize(q*world.Rotation));
    }

    internal static Pose At(Quaternion q,Vector3 old,Vector3 target)
        =>new(target-Vector3.Transform(old,q),q);

    internal static Quaternion Basis(Vector3 span,Vector3 guide)
    {
        var z=Unit(span);
        var y=Unit(Vector3.Cross(z,guide));
        var x=Vector3.Cross(y,z);
        var basis=new Matrix4x4(x.X,x.Y,x.Z,0, y.X,y.Y,y.Z,0, z.X,z.Y,z.Z,0, 0,0,0,1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(basis));
    }

    internal static Quaternion Carry(Vector3 initial,Vector3 current,Vector3 before,Vector3 after)
        =>Quaternion.Normalize(Basis(current,after)*Quaternion.Conjugate(Basis(initial,before)));

    static Pose Rotate(Pose previous,Vector3 a,Vector3 b,Vector3 start,Vector3 end)
    {
        var u=Unit(Vector3.Transform(b-a,previous.Rotation));
        var v=Unit(end-start);
        float cosine=Vector3.Dot(u,v);
        if(!(cosine>.93f))throw new ArithmeticException("Discontinuous leg correction");
        var q=Quaternion.Normalize(new Quaternion(Vector3.Cross(u,v),1+cosine)*previous.Rotation);
        return At(q,a,start);
    }

    static double Dot(Vector3 a,Vector3 b)=>(double)a.X*b.X+(double)a.Y*b.Y+(double)a.Z*b.Z;

    internal static Vector3 Bend(Vector3 hip,Vector3 ankle,Vector3 bend,double upper,double lower)
    {
        var target=ankle-hip;
        double span=Math.Sqrt(Dot(target,target));
        if(!(span>Math.Abs(upper-lower)+.001 && span<=upper+lower && upper>0 && lower>0))
            throw new ArithmeticException("Foot beyond articulated reach");
        double along=.5*(span+(upper*upper-lower*lower)/span);
        var w=target/(float)span;
        var side=Unit(bend-w*Vector3.Dot(w,bend));
        double outwards=Math.Sqrt(Math.Max(0,upper*upper-along*along));
        return hip+w*(float)along+side*(float)outwards;
    }

    // Retain the authored bend side. Do not permit pole flips or link length changes.
    internal static void Seat(Linkage leg,ReadOnlySpan<Pose> world,Span<Pose> local,float rise)
    {
        if(!float.IsFinite(rise)||rise<0||rise>.65f)throw new ArithmeticException("Uncommissioned height");
        if(rise==0)return;
        var pelvis=world[leg.Pelvis];
        var boot=world[leg.Shoe];
        var shoe=new Pose(boot.Position+rise*Vector3.UnitY,boot.Rotation);
        var thigh=world[leg.Thigh];
        var shin=world[leg.Shin];
        var hip=Move(pelvis,leg.Hip);
        var ankle=Move(shoe,leg.Ankle);
        var old=Unit(Move(boot,leg.Ankle)-hip);
        var hint=Move(thigh,leg.Knee)-hip;
        var pole=Unit(hint-old*Vector3.Dot(old,hint));
        var knee=Bend(hip,ankle,pole,leg.Femur,leg.Calf);
        thigh=Rotate(thigh,leg.Hip,leg.Knee,hip,knee);
        shin=Rotate(shin,leg.Knee,leg.Ankle,knee,ankle);
        local[leg.Shoe]=Relative(world[0],shoe);
        local[leg.Thigh]=Relative(pelvis,thigh);
        local[leg.Shin]=Relative(thigh,shin);
        foreach(var jack in leg.Rams)Stroke(jack,pelvis,thigh,shin,local);
        Service.Reach(leg.Hose,pelvis,shin,local);
    }

    static void Stroke(Jack ram,Pose pelvis,Pose thigh,Pose shin,Span<Pose> local)
    {
        var p=Move(thigh,ram.Head);
        var q=Move(shin,ram.Pin);
        float span=Vector3.Distance(p,q);
        if(!(span>Math.Max(ram.CaseLength,ram.RodLength)+ram.Inset && span<ram.CaseLength+ram.RodLength))
            throw new ArithmeticException("Ram beyond its mechanical stops");
        var guide=Vector3.Transform(ram.Guide,thigh.Rotation);
        var turn=Carry(ram.Pin-ram.Head,q-p,ram.Guide,guide);
        local[ram.Sleeve]=Relative(pelvis,At(turn,ram.Head,p));
        local[ram.Rod]=Relative(pelvis,At(turn,ram.Pin,q));
    }
}
