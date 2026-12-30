// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;

namespace Demeisen.Chaos;

// Shape only the lifting gesture of the occupied upper right hand.
// Palm 28, the actual spell event, and the original planting keys stay intact.
internal static class CastArc {
    static float Ease(float t) {
        t=Math.Clamp(t,0,1);
        return t*t*t*(t*(6*t-15)+10);
    }
    static float Window(float t,float start,float apex,float leave,float end) =>
        Ease((t-start)/(apex-start))*(1-Ease((t-leave)/(end-leave)));
    // Breathe out through the existing recovery. The spell ends at 2.217 s.
    // Preserve the master clock, torso, firing fingers, sword, feet and root.
    // This monotone cubic matches the original speed at both joins.
    internal static void Recover(Track act,Pose[] layer,float age,float rest,int section,int count) {
        bool slash=act.Id==ActionId.Strike;
        if(layer.Length!=88 || act.Count<2 || (!slash&&act.Id!=ActionId.Fire))return;
        float span=slash?.315f:.172f;
        float from=act.Duration-span;
        if(age<=from || span<=rest*.5f)return;
        float t=Math.Clamp((age-from)/(span+rest),0,1);
        float source=MathF.Min(age-rest*t*t*(3f-2f*t),act.Duration);
        if(slash&&count>1)source=(source+act.Duration/count*section)%act.Duration;
        float frame=Math.Clamp(source*act.Fps,0f,act.Count-1f);
        int a=Math.Min((int)frame,act.Count-2);
        for(int j=4;j<=64;j++) {
            if(j>=15 && j<44)continue;
            int at=a*layer.Length+j;
            layer[j]=Pose.Mix(act.Data[at],act.Data[at+layer.Length],frame-a);
        }
    }
    internal static void Weigh(Pose[] p,int[] parents,float age,float weight) {
        if (!(weight>.0001f)||p.Length!=88||age<0||age>=1.256f)return;
        float lift=Window(age,.366f,.881f,.991f,1.256f);
        if(!(lift>0))return;
        var pitch=Quaternion.CreateFromAxisAngle(Vector3.UnitX,-.420f*weight*lift);
        var lean=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.195f*weight*lift);
        var basis=Quaternion.Identity;
        for(int j=parents[13];j>=0;j=parents[j])
            basis=Quaternion.Normalize(p[j].Q*basis);
        var delta=Quaternion.Conjugate(basis)*lean*pitch*basis;
        ref var hand=ref p[13];
        hand=new Pose(hand.P,Quaternion.Normalize(delta*hand.Q),hand.S);
    }
}
