// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;

namespace Demeisen.Chaos;

// Load the free side of the folded body while it braces to attack. Each
// station rotates its own existing span, with the original scutes planted.
internal sealed partial class Serpent {
    void Brace(Pose[] data,float action){
        float grasp=Smooth(action)*(1-Smooth(load))*(1-Smooth(gather));
        if(grasp<.0001f)return;
        var wave=Frame(2f*still);
        var prior=data[Dorsal].P;
        Vector3 shift=default;
        float bend=0;
        for(int i=1;i<Count;i++){
            ref var p=ref data[Dorsal+i];
            Vector3 edge=p.P-prior;
            prior=p.P;
            // The same forty frame motion as the walking gait, reduced to
            // a small lateral load. The waist fades to the existing action.
            bend=wave.Read(i+1).X*.082f*grasp*Smooth((i-2f)/9f);
            shift+=Spin(edge,bend)-edge;
            p=new Pose(p.P+shift,Quaternion.Normalize(Turn(bend)*p.Q),p.S);
        }
        ref var tip=ref data[1];
        var offset=tip.P-prior;
        tip=new Pose(tip.P+shift+(Spin(offset,bend)-offset),Quaternion.Normalize(Turn(bend)*tip.Q),tip.S);
    }
}
