// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Numerics;
namespace Demeisen.Chaos;

// One native launch drives one travel of the barrel. A squad firing a pintle,
// a cancelled wind-up or a continued combat stance alone must never generate recoil.
internal sealed class SiegeBuffer {
    internal const string Key="lw_siege",Unit="unit_cha_siege_howitzer";
    internal const float Stamp=.6f;
    const int First=1,Last=6,Slide=6;
    readonly Track fire;
    readonly Pose[] sample;
    readonly Pose[] ready;
    float clock,lift;
    bool active;
    internal bool Recoiling=>active;
    internal float Up=>lift;
    internal SiegeBuffer(Library lib){
        fire=lib.Tracks[(int)ActionId.Fire];
        int count=lib.Parent.Length;
        if(count!=220||lib.Drives.Length!=4||fire==null||fire.Fps!=60||fire.Count!=109||
           lib.Parent[Slide]!=5||lib.Parent[Slide+1]!=Slide)
            throw new InvalidDataException("howitzer linkage");
        sample=new Pose[count];ready=new Pose[count];
        fire.Sample(Stamp,ready);
        fire.Sample(Stamp+.1f,sample);
        if(!(ready[Slide].P.Z-sample[Slide].P.Z>.39f))throw new InvalidDataException("barrel stroke");
    }
    internal bool Signal(string family,bool prepare){
        if(prepare||family!="Demolisher"||active)return false;
        clock=0f;
        return active=true;
    }
    internal void Tick(float dt,ActionId intent,Pose[] body){
        if(!(dt>0&&float.IsFinite(dt)))return;
        // Only elevation and the handwheels prepare. Keep the four track runs and
        // axle springs reading the vehicle's own movement while it is traversing.
        float target=intent==ActionId.Fire?1f:0f;
        lift+=Math.Clamp(target-lift,-dt/.50f,dt/.48f);
        float amount=lift*lift*(3f-2f*lift);
        for(int i=2;i<=5;i++)body[i]=Pose.Mix(body[i],ready[i],amount);
        if(!active)return;
        clock+=dt;
        if(clock>=fire.Duration-Stamp){active=false;return;}
        fire.Sample(Stamp+clock,sample);
        // Track deltas from the exact release key. Even a first visible shot without
        // a warm-up can apply its full slide travel without jumping to an absolute pitch.
        for(int i=First;i<=Last;i++){
            ref readonly Pose baseline=ref ready[i];
            ref readonly Pose phase=ref sample[i];
            Pose current=body[i];
            float taper=(i==Slide||i==First)?1f:Math.Clamp((.56f-clock)/.22f,0,1);
            var delta=Quaternion.Conjugate(baseline.Q)*phase.Q;
            current=new Pose(current.P+(phase.P-baseline.P)*taper,
                Quaternion.Normalize(current.Q*Quaternion.Slerp(Quaternion.Identity,delta,taper)),current.S);
            body[i]=current;
        }
    }
}
