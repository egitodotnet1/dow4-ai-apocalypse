// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// One specific 127-joint skin with two uninterrupted cutting surfaces. No
// target, weapon events or hit queries. Transform only after the skin is posed.
internal sealed partial class TwinCut {
    internal const int First=19,Second=20;
    readonly BladeGlow longBlade=new BladeGlow(Edge19.Length);
    readonly BladeGlow shortBlade=new BladeGlow(Edge20.Length);
    BladeGlow active;
    float stamp,last,energy,size;
    internal int Hand=>active==null?0:active==longBlade?First:Second;
    internal float Strength=>energy;
    internal ReadOnlySpan<Vector3> Markers=>Hand==First?Edge19:Hand==Second?Edge20:ReadOnlySpan<Vector3>.Empty;
    internal Span<Vector3> World=>active==null?Span<Vector3>.Empty:active.Points;
    internal void Clear(){
        active?.Break();
        active=null;
        stamp=last=energy=size=0;
    }
    static float Ease(float v){
        float f=Math.Clamp(v,0,1);
        return f*f*(3-2*f);
    }
    internal bool Begin(float now,float age,float amount,float scale,bool continuous){
        int hand=age>=1.06f&&age<=1.78f?First:age>=1.87f&&age<=2.61f?Second:0;
        if(!continuous||hand==0||!float.IsFinite(now)||!(amount>0&&amount<=1.001f)||!(scale>.025f&&scale<32f)){
            Clear();return false;
        }
        if(hand!=Hand||now<stamp||now-stamp>.12f||age<last||age-last>.12f||
           MathF.Abs(scale-size)>scale*.05f)Clear();
        if(active!=null&&now==stamp)return false;
        active=hand==First?longBlade:shortBlade;
        stamp=now;last=age;size=scale;
        float local=age-(hand==First?1.42f:2.22f);
        // Only allow energy when the tip accelerates away from its own grip.
        energy=amount*Ease((local+.31f)/.215f)*Ease((.309f-local)/.17f);
        return true;
    }
    internal void Commit(){
        if(active==null)return;
        energy=active.Sweep(stamp,size,energy)*(active==longBlade?.82f:1.29f);
    }
    internal void Draw(Lines g,float now){
        if(active==null)return;
        float gap=now-stamp;
        if(!(gap>=0&&gap<=.12f)){Clear();return;}
        if(g.Count>Lines.Capacity-3000||energy<.026f)return;
        active.Polish(g,now,energy*Ease((.115f-gap)/.045f),size);
    }
}
