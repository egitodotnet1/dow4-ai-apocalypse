using System;
using static System.MathF;

namespace Princeps.Field;

public sealed partial class Runner
{
    float portMotion,portVelocity,evadeMotion,evadeVelocity;
    float settleTime,settleFrom,settleSpan;

    // Exact solution for one fixed 120 Hz interval of a critically damped spring.
    // Neither the collision test nor the aim ray inherits display-rate easing.
    static void Settle(ref float x,ref float speed,float target,float rate)
    {
        float offset=x-target;
        float c=speed+rate*offset;
        float decay=Exp(-rate*Interval);
        x=Math.Clamp(target+(offset+c*Interval)*decay,0,1);
        speed=(speed-rate*c*Interval)*decay;
        if((x==0&&speed<0)||(x==1&&speed>0))speed=0;
        if(Abs(x-target)<.00001f&&Abs(speed)<.0002f){x=target;speed=0;}
    }

    void FollowCarry(in Input key)
    {
        bool pressing=trigger>0;
        bool zoom=key.Aim&&Equipped&&!Loading;
        if(pressing)
        {
            // The click has already reserved its release tick. Use that window
            // to bring the barrel back across, with short ramps at each end.
            if(settleTime<=0)
            {
                settleFrom=portMotion;
                settleSpan=Math.Clamp(Max(Run+Interval*10,portMotion)*.10f,Interval,.10f);
            }
            settleTime+=Interval;
            float t=Math.Clamp(settleTime/settleSpan,0,1);
            portMotion=settleFrom*(1-(.76f*t+.24f*Ease(t)));
            portVelocity=0;
        }
        else
        {
            settleTime=0;
            float target=zoom?0:.66f*CarryRaise+.34f*Ease(Run);
            float rate=zoom?24:target>=portMotion?23:16;
            Settle(ref portMotion,ref portVelocity,target,rate);
        }
        // Keep the shoulder connected on lateral bursts. The barrier tuck
        // and mantle retain their full priority over this smaller dodge.
        Settle(ref evadeMotion,ref evadeVelocity,.52f*DashWeight,pressing?55:zoom?38:30);
    }

    void RestCarry()=>settleTime=portMotion=portVelocity=evadeMotion=evadeVelocity=0;
}
