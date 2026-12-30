// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;

namespace Demeisen.Chaos;

// Continue the last shoulder arc into the next draw. The head leads the transfer.
// All vectors are in the actor frame. No edits to the cast hand, torso, lash or blade.
internal static class Regather {
    static float Glide(float age,float open,float peak,float end) {
        float portion=age<peak?(age-open)/(peak-open):(end-age)/(end-peak);
        float t=Math.Clamp(portion,0,1);
        return t*t*t*(10+t*(-15+t*6));
    }
    static void Orient(Pose[] pose,int[] parent,int j,float yaw,float pitch,float roll) {
        var above=Quaternion.Identity;
        for(int k=parent[j];k>=0;k=parent[k])
            above=Quaternion.Normalize(pose[k].Q*above);
        var arc=Quaternion.CreateFromYawPitchRoll(yaw,pitch,roll);
        ref var p=ref pose[j];
        var spin=Quaternion.Conjugate(above)*arc*above*p.Q;
        p=new Pose(p.P,Quaternion.Normalize(spin),p.S);
    }
    internal static void Blend(Track act,Pose[] pose,int[] parent,float age,float rest,float amount,int section) {
        if(pose.Length!=88||!(amount>.0001f)||act==null)return;
        bool cut=act.Id==ActionId.Strike;
        if(cut?section!=0:act.Id!=ActionId.Fire)return;
        float span=act.Duration+rest;
        float t=age>.5f*span?age-span:age;
        if(t<=-.286f||t>=.473f)return;
        // This begins after the staff is unloaded. The last spell sample is 2.217 s.
        float gather=Glide(t,-.253f,.184f,.473f)*amount;
        float gaze=Glide(t,-.286f,.111f,.423f)*amount;
        if(gather>0)
            Orient(pose,parent,11,.100f*gather,.109f*gather,-.102f*gather);
        if(gaze>0)
            Orient(pose,parent,4,-.188f*gaze,.081f*gaze,-.041f*gaze);
    }
}
