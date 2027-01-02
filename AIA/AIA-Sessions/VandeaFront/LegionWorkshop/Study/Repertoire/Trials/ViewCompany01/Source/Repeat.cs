// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos;

internal sealed partial class Player {
    // Keep the original cadence, including the former idle interval. The
    // presenter has no access to combat, projectile or damage callbacks.
    const float Recovery=.16f;
    // Fast-running and deep-crouch rigs need the full transfer to absorb
    // the leg swing. Keep the original rate on these while pinning contact.
    bool QuickTransfer=>TracksGround && model.Key is not
        ("bearer" or "bloodletter" or "khherald" or "daemonette" or "possessed" or
         "cr_sorcerer" or "blue" or "pink" or "cultist" or "magister" or "prince_khorne");
    bool PoseAction(float dt, ActionId intent, Track act) {
        float ramp=MathF.Min(role==ActionId.Strike?.34f:.42f,act.Duration*.25f);
        if(intent!=role && fadeOut==0f)fadeOut=dt;
        else if(fadeOut>0f)fadeOut+=dt;
        if(fadeOut>=ramp) {
            role=ActionId.Idle;
            Weight=0;
            return false;
        }
        if(fadeOut==0f){
            fadeIn=MathF.Min(ramp,fadeIn+dt);
            elapsed=Advance(elapsed,dt,act.Duration+Recovery);
        }
        // If cancelled during the seam, fade from precisely that blended
        // pose, rather than re-entering the source clip at its last key.
        Weight=Ease(fadeIn/ramp)*Ease(1f-fadeOut/ramp);
        float t=MathF.Min(elapsed,act.Duration);
        float sample=strikeClock!=null&&role==ActionId.Strike?Heft.Time(strikeClock,t,act.Duration):t;
        if(sequenceCount>1&&role==ActionId.Strike){
            // Visual order only. Interrupted draws do not create another hit.
            float span=act.Duration/sequenceCount;
            sample=(t+span*section)%act.Duration;
            if(fadeOut==0f&&elapsed>((sequenceCount==2?.558f:.45f)+played)*span&&played<sequenceCount){
                ++played;
                returned=(section+played)%sequenceCount;
            }
        }
        act.Sample(sample,attack);
        // A segmented strike already samples its own entry pose at the end.
        if(elapsed>act.Duration&&!(sequenceCount>1&&role==ActionId.Strike)){
            float f=Ease((elapsed-act.Duration)/Recovery);
            for(int i=0;i<attack.Length;i++)attack[i]=Pose.Mix(attack[i],act.Data[i],f);
        }
        if(tether!=null)CastArc.Recover(act,attack,elapsed,Recovery,section,sequenceCount);
        return true;
    }
}
