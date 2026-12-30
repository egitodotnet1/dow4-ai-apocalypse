// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
namespace Demeisen.Chaos;
using System;

// The seer's rod is a separate arm from the emitting hand. The source's ten
// firing keys only provide 83 ms of blend. Preserve every active emitter key.
// Fully cancelled poses transfer toward the current locomotion, never a future cast.
internal sealed class ReleasePose {
    readonly Pose[] before,held;
    readonly int branchLow,branchHigh;
    readonly float time;
    bool ready,charging;
    float age,decay;
    internal static ReleasePose Match(Recipe model,Library lib){
        var shot=lib.Tracks[2];
        if(shot==null||shot.Count!=11||shot.Fps!=30)return null;
        if(model.Key=="seer" && lib.Parent.Length==209 &&
           lib.Parent[88]==5 && lib.Parent[93]==92 && lib.Parent[113]==5 && lib.Parent[117]==115)
            return new ReleasePose(209,88,113,.37f);
        if(model.Key=="rubric" && lib.Parent.Length==76 && lib.Parent[34]==33 && lib.Parent[75]==41)
            return new ReleasePose(76,0,0,.235f);
        return null;
    }
    ReleasePose(int n,int first,int after,float duration){
        before=new Pose[n];
        held=new Pose[n];
        time=duration;
        branchLow=first;
        branchHigh=after;
        decay=time;
    }
    static float Ease(float t){
        t=Math.Clamp(t,0,1);
        return t*t*(3-2*t);
    }
    internal void Mix(Pose[] body,float dt,ActionId role,float fade,float weight){
        bool casting=role==ActionId.Fire && fade<=0;
        if(!ready){
            Array.Copy(body,before,body.Length);
            ready=true;
        }
        if(casting){
            if(!charging){age=0;Array.Copy(before,held,body.Length);}
            age+=dt;
            decay=time;
            if(age<.215f){
                float f=Ease(age/.215f);
                for(int i=branchLow;i<branchHigh;i++)body[i]=Pose.Mix(held[i],body[i],f);
            }
        }else{
            if(charging){decay=0;Array.Copy(before,held,body.Length);}
            if(decay<time){
                decay+=dt;
                float t=Ease(decay/time);
                if(role==ActionId.Strike)t+=weight*(1-t);
                if(t<1)for(int i=0;i<body.Length;i++)body[i]=Pose.Mix(held[i],body[i],t);
            }
        }
        charging=casting;
        Array.Copy(body,before,body.Length);
    }
}
