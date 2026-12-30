using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public readonly record struct KitService(Link Box,Link Spent,float Travel,float Grip,float Lever,float Present,
    bool ShowOld,bool ShowBox)
{
    public static ReloadPlan Plan(Weapon kind,bool dry)
    {
        // With a round chambered the support hand immediately rejoins the weapon.
        // Empty weapons need a separate return stroke after positive seating.
        if(kind==Weapon.Pistol)
            return dry?new(1.73f,new(.152f,Cue.Latch,.23f),new(.504f,Cue.Guide,.19f),
                          new(.653f,Cue.Seat,.34f),new(.816f,Cue.Rack,.29f)):
                       new(1.38f,new(.177f,Cue.Grip,.20f),new(.596f,Cue.Guide,.18f),
                          new(.744f,Cue.Seat,.28f),new(.888f,Cue.Contact,.1f));
        if(kind!=Weapon.Sniper)return default;
        return dry?new(2.38f,new(.174f,Cue.Latch,.25f),new(.528f,Cue.Guide,.22f),
                      new(.665f,Cue.Seat,.37f),new(.819f,Cue.DrawBolt,.39f)):
                   new(2.04f,new(.198f,Cue.Grip,.21f),new(.577f,Cue.Guide,.19f),
                      new(.723f,Cue.Seat,.35f),new(.869f,Cue.Contact,.125f));
    }

    public static float Smooth(float from,float to,float value)
    {
        float u=Math.Clamp((value-from)/(to-from),0,1);
        return u*u*(3-2*u);
    }
    public static Vector3 Centre(bool pistol)=>pistol?new(0,.032f,.1335f):new(0,.052f,.136f);

    public static KitService Sample(Runner r,float slide)
    {
        float t=r.ServicePose;
        bool pistol=r.Gun==Weapon.Pistol,dry=r.OnEmpty;
        if(t<=0 || r.Gun==Weapon.Dagger)
            return new(Link.Neutral,Link.Neutral,slide,0,0,0,false,true);
        var plan=r.CyclePlan;
        float start=plan.Withdraw.At,guide=plan.Contact.At,seat=plan.Seat.At;
        float hand=Smooth(.016f,start,t)*(1-Smooth(seat+.018f,seat+(dry?.12f:.168f),t));
        float lever=dry?Smooth(seat+.018f,.779f,t)*(1-Smooth(.843f,.966f,t)):0;
        float turn=Smooth(0,start+.08f,t)*(1-Smooth(dry?.822f:seat-.018f,1,t));
        float low=(start+guide)*.5f+.066f;
        float take=Smooth(start,low,t);
        float bring=Smooth(low,guide+.066f,t);
        float feed=Smooth(guide-.032f,seat,t);
        float outOfWell=Smooth(start,start+.107f,t)*(1-feed);
        float dip=take*(1-bring);
        float sweep=Smooth(start+.05f,low,t)*(1-Smooth(low,guide+.03f,t));
        float release=Smooth(start,start+.28f,t);
        float lift=Smooth(seat-.027f,seat,t)*(1-Smooth(seat,seat+.046f,t));
        float z=pistol?.078f:.126f;
        float pitch=.199f*dip+.069f*outOfWell;
        var axis=Quaternion.CreateFromYawPitchRoll(.38f*sweep-.16f*bring*(1-feed),pitch,-.19f*dip);
        var shift=new Vector3(-.117f*sweep-.022f*bring*(1-feed),
                              -z*outOfWell-(pistol?.223f:.19f)*dip+.0072f*lift,
                              -.043f*sweep-.009f*outOfWell);
        var centre=Centre(pistol);
        var fresh=Link.Place(centre,centre+shift,axis);
        var discard=Link.Place(centre,centre+new Vector3(.036f*release,-.284f*release-.784f*release*release,
            .067f*release*release),Quaternion.CreateFromYawPitchRoll(.65f*release,-.9f*release*release,.45f*release));
        if(dry)
        {
            hand*=Smooth(start+.02f,low-.004f,t);
            slide=pistol?1-Smooth(.788f,.852f,t):
                Smooth(.763f,.825f,t)*(1-Smooth(.825f,.882f,t));
        }
        return new(fresh,discard,slide,hand,lever,turn,dry && t>=start && release<1,
                   !dry || t<start || t>=low-.018f);
    }
}
