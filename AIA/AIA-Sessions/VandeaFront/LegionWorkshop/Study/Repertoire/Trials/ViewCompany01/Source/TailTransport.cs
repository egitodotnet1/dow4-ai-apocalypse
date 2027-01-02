// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;

namespace Demeisen.Chaos;

internal sealed partial class HeraldFlow {
    // The last four sections can face back towards their root. Blending
    // two world rotations on opposite sides of a coil flips the bend.
    // Aim each of the constant-length bones from the transported parent.
    readonly Quaternion[] preceding;
    bool continuous;
    static Quaternion Within(Quaternion old,Quaternion goal,float cap){
        float dot=Math.Clamp(MathF.Abs(Quaternion.Dot(old,goal)),0f,1f);
        if(dot>=MathF.Cos(.5f*cap))return goal;
        return Quaternion.Normalize(Quaternion.Slerp(old,goal,.5f*cap/MathF.Acos(dot)));
    }
    void Transport(Pose[] dst,ReadOnlySpan<Vector3> target,Vector3 prior,Quaternion parent,float dt,float power){
        for(int i=0;i<chain.Length;i++){
            int j=joint+i;
            var native=dst[j];
            var rot=native.Q;
            prior+=Vector3.Transform(native.P,parent);
            if(i<chain.Length-1){
                var goal=Vector3.Transform(target[i+1]-prior,Quaternion.Conjugate(parent));
                var rest=Vector3.Transform(dst[j+1].P,native.Q);
                var resolved=Quaternion.Normalize(Aim(rest,goal)*native.Q);
                float flex=Ease(i*.27f+.25f);
                rot=Within(native.Q,resolved,power*(.43f+.70f*flex));
            }
            if(continuous)rot=Within(preceding[i],rot,dt*(6.4f+i*.32f));
            preceding[i]=rot;
            parent=Quaternion.Normalize(parent*rot);
            dst[j]=new Pose(native.P,rot,native.S);
        }
        continuous=true;
    }
}
