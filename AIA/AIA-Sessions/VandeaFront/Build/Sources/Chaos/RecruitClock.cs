// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos;

// The game owns production progress. An order has two possible durations and
// a separate multiplier from the producer. Adjust only the two durations.
internal interface IRecruitClock{
    float Mature{get;set;}
    float Premature{get;set;}
    float Multiplier{get;}
    int Duration{get;}
    int Elapsed{get;}
    bool IsCurrent{get;}
}
internal enum TimingDecision{Unaffected,Applied,Skipped,Reverted}
internal static class RecruitClock {
    static bool Positive(float n)=>float.IsFinite(n)&&n>0;
    internal static float Scale(float duration,int bonus)=>duration*(100f/(100f+bonus));
    internal static bool Close(int ticks,int prior,int bonus){
        if(ticks<=0||ticks>prior)return false;
        // ProductionTime is integral. Accept either bounding tick from the game's converter.
        double ideal=(double)prior*100/(100+bonus);
        return ticks>=Math.Floor(ideal)&&ticks<=Math.Ceiling(ideal);
    }
    internal static TimingDecision Apply(IRecruitClock clock,int bonus){
        if(bonus==0)return TimingDecision.Unaffected;
        if(bonus is not (10 or 20)||clock==null||!clock.IsCurrent)return TimingDecision.Skipped;
        float mature=clock.Mature,premature=clock.Premature,factor=clock.Multiplier;
        int duration=clock.Duration;
        if(clock.Elapsed!=0||duration<2||!Positive(mature)||!float.IsFinite(premature)||
           premature<0||!Positive(factor))return TimingDecision.Skipped;
        float m=Scale(mature,bonus),p=Scale(premature,bonus);
        if(!Positive(m)||!float.IsFinite(p)||p<0)return TimingDecision.Skipped;
        bool done=false;
        try{
            clock.Mature=m;
            if(premature>0)clock.Premature=p;
            done=clock.Mature==m&&clock.Premature==p&&clock.Multiplier==factor&&clock.Elapsed==0&&
                clock.IsCurrent&&Close(clock.Duration,duration,bonus);
            return done?TimingDecision.Applied:TimingDecision.Reverted;
        }finally{
            if(!done){
                try{clock.Mature=mature;}finally{if(premature>0)clock.Premature=premature;}
                if(clock.Mature!=mature||clock.Premature!=premature)
                    throw new InvalidOperationException("recruit clock rollback");
            }
        }
    }
}
