using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class OriginPose
{
    internal Link DressCarry(Runner r,bool optic)
    {
        var motion=InfantryCarry.Read(r,optic);
        if(motion.Load==0)return r.Rifle;
        var move=motion.Around(r.Rifle.Shift);
        Refit(true,move);
        if(r.Gun==Weapon.Dagger && motion.Pull>0)
        {
            // Draw the free hand down from the left shoulder strap in chest space.
            var hand=Bones[8];
            var start=move.Apply(hand.Apply(rest[8]));
            float u=Math.Clamp(r.Inflation*1.72f,0,1);
            var target=Bones[44].Apply(new(-.154f,1.465f-.17f*u,.203f+.07f*u));
            Arm(false,new(Lerp(start,target,motion.Pull),move.Turn*hand.Turn),
                .38f+.68f*motion.Pull,.22f+.6f*motion.Pull,.29f+.46f*motion.Pull);
        }
        else Refit(false,move);
        return move.Attach(r.Rifle);
    }

    void Refit(bool right,Link move)
    {
        int s=right?37:16,e=right?27:6,h=right?29:8;
        var start=Bones[s].Apply(rest[s]);
        var end=move.Apply(Bones[h].Apply(rest[h]));
        float a=Distance(rest[s],rest[e]),b=Distance(rest[e],rest[h]);
        if(Distance(start,end)>a+b-.002f)start=end+Normalize(start-end)*(a+b-.002f);
        var joint=Bend(start,end,new(right?.43f:-.43f,-.97f,-.41f),a,b);
        Bones[s-1]=Bones[s]=Segment(s,e,start,joint);
        var lower=Bones[e]=Segment(e,h,joint,end);
        int collar=right?26:5;
        Bones[collar]=Segment(collar,s,Bones[44].Apply(rest[collar]),start);
        for(int j=h;j<=h+6;j++)Bones[j]=move.Attach(Bones[j]);
        Bones[e+1]=Link.Place(rest[e+1],lower.Apply(rest[e+1]),Quaternion.Slerp(lower.Turn,Bones[h].Turn,.42f));
    }
}
