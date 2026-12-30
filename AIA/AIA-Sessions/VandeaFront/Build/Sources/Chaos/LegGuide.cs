// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// An upper-body action can reach full weight while the pelvis and feet are
// still playing the run. Compare to the actual leg on each side of that pose.
internal static partial class ArmBank {
    static void Leg(Span<Vector3> dots,ReadOnlySpan<Pose> p,Joint hips,int n){
        var thigh=hips.Step(p[n]);
        dots[0]=thigh.At(-.08f,.05f);dots[1]=thigh.At(-.22f,.05f);
        dots[2]=thigh.At(-.39f,.05f);dots[3]=thigh.At(-.55f,.05f);dots[4]=thigh.At(-.68f,.05f);
        var calf=thigh.Step(p[n+1]);
        dots[5]=calf.At(-.15f);dots[6]=calf.At(-.31f);dots[7]=calf.At(-.45f);dots[8]=calf.At(-.59f);
        var foot=calf.Step(p[n+2]);
        dots[9]=foot.At(-.08f,.1f);dots[10]=foot.At(-.08f,.23f);dots[11]=foot.At(-.08f,.36f);
        dots[12]=foot.Step(p[n+3]).At(-.075f,.01f);
    }
    static void Reach(Span<Vector3> dots,ReadOnlySpan<Pose> p,Joint chest,int n){
        var upper=chest.Step(p[n]);
        dots[0]=upper.At(-.34f);dots[1]=upper.At(-.55f);dots[2]=upper.At(-.72f);
        var lower=upper.Step(p[n+1]);
        dots[3]=lower.At(-.16f);dots[4]=lower.At(-.34f);dots[5]=lower.At(-.51f);dots[6]=lower.At(-.64f);
        var palm=lower.Step(p[n+2]);
        dots[7]=palm.At(-.15f,.055f);dots[8]=palm.At(-.33f,.055f);
        var tip=palm.Step(p[n+3]);
        dots[9]=tip.At(-.09f);dots[10]=tip.At(-.20f);dots[11]=tip.At(-.26f);
    }
    internal static void ClearStep(Span<Pose> p,float overlay,bool blue){
        if(overlay<=.15f)return;
        float t=MathF.Min(1,2*(overlay-.15f));
        float arc=12*t*t*(3-2*t);
        var root=new Joint(p[0].P,p[0].Q);
        var back=root.Step(p[12]).Step(p[13]).Step(p[14]);
        var chest=back.Step(p[15]);var hips=root.Step(p[1]);
        Span<Vector3> leg=stackalloc Vector3[13];
        Span<Vector3> arm=stackalloc Vector3[12];
        var lower=arm[..10];
        var inverse=Quaternion.Conjugate(chest.R);
        Leg(leg,p,hips,2);
        Reach(arm,p,chest,19);
        Rotate(p,19,Vector3.Transform(Vector3.UnitZ,inverse),-arc*Near(arm,leg,.16f,.26f),blue?0:-.8f);
        Lower(lower,p,back,false);
        float lift=blue?Near(lower,leg,.23f,.37f):Near(lower,leg,.19f,.32f);
        Rotate(p,36,Vector3.UnitX,arc*lift,-.8f);
        Leg(leg,p,hips,6);
        Reach(arm,p,chest,23);
        Rotate(p,23,Vector3.Transform(Vector3.UnitX,inverse),-arc*Near(arm,leg,.19f,.37f),blue?0:-.8f);
        if(blue){
            Lower(lower,p,back,true);
            Rotate(p,33,back.ModelY,-8.5f*t*t*(3-2*t)*Near(lower,leg,.19f,.365f),-.6f);
        }
    }
}
