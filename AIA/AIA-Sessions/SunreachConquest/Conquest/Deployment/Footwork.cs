using System;
using System.Numerics;
using static System.MathF;

namespace Princeps.Sunreach;

// Keep the legs on the distance clock during a burst, a reload or a turn.
// Work in the local frame: aiming and the march vector need not coincide.
internal sealed partial class InfantryMotion
{
    readonly PoseKey[] legs,burst;
    float stance,drive;
    bool backing;
    internal float Stance=>stance;
    internal float DistancePhase=>walk;

    float Footwork(float dt,Vector3 travel)
    {
        float azimuth=0;
        if(travel.X*travel.X+travel.Z*travel.Z>.0001f)
        {
            float diff=IEEERemainder(Atan2(travel.X,travel.Z)-Heading,2*PI);
            if(Abs(diff)>1.94f)backing=true;
            else if(Abs(diff)<1.22f)backing=false;
            azimuth=backing?IEEERemainder(diff+PI,2*PI):diff;
        }
        else backing=false;
        stance=Seek(stance,Math.Clamp(azimuth,-1.01f,1.01f)*Smooth(Advance),6.9f,dt);
        return backing?-1:1;
    }

    // Slow aimed walking has full support but shorter steps. Blending
    // the trigger pose over the ankles with the same parameter as the
    // stride amplitude would instead leave them fixed at approach speed.
    float LengthOfStep()
    {
        if(Skin.Regular)return 1.59f+.71f*Jog+.17f*Dash;
        drive=.46f+.54f*Smooth((pace-.82f)/2.85f);
        return (Skin.Height>2?2.97f:2.67f)*drive;
    }

    void FittedBurst()
    {
        const float raise=.39f,first=.52f,span=1.24f,overlap=.145f;
        float t=attack-raise;
        if(t>=span)t=overlap+Repeat(t-span,span-overlap);
        Skin.Evaluate(ActionTake.Shoot,t<0?attack*first/raise:first+t,burst);
        if(t>span-overlap)
        {
            float cross=t-(span-overlap);
            Skin.Evaluate(ActionTake.Shoot,first+cross,burst,Smooth(cross/overlap));
        }
        float amount=Smooth(Draw);
        for(int i=0;i<burst.Length;i++)
            Bones[i]=amount>=1?burst[i]:PoseKey.Mix(Bones[i],burst[i],amount);
    }

    static bool Leg(int n,int k)=>n switch
    {
        19=>k is 2 or 4 or >=11 and <=16,
        23=>k<=7,
        33=>k is 9 or 10 or 21 or 22 or 23 or 27 or 28,
        _=>false
    };

    void Overlay()
    {
        int n=Bones.Length;
        int pelvis=n==19?2:n==23?1:21;
        float mix=Smooth(Advance);
        var joint=Bones[pelvis].Pivot;
        var pivot=legs[pelvis].Pivot;
        var turn=Quaternion.CreateFromAxisAngle(Vector3.UnitY,stance);
        var bias=(pivot-joint)*mix;
        for(int i=0;i<n;i++)
        {
            if(!Leg(n,i))
            {
                // Carry the entire upper-body pose with the moving waist.
                // Grips and barrel move together with their original key.
                Bones[i]=new(Bones[i].Pivot+bias,Bones[i].Turn);
                continue;
            }
            var gait=legs[i];
            var foot=new PoseKey(pivot+Vector3.Transform(gait.Pivot-pivot,turn),
                                Quaternion.Normalize(turn*gait.Turn));
            Bones[i]=mix>=1?foot:PoseKey.Mix(Bones[i],foot,mix);
        }
    }
}
