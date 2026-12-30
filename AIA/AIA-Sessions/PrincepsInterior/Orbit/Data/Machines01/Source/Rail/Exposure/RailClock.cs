using System;
using System.Numerics;

namespace Princeps.Transit;

// Physical time from the one authorized muzzle event. Before release use the
// current working bore. At and after release keep the initial frame fixed in air.
public readonly record struct RailExposurePose(float Age,Vector3 Origin,Vector3 Axis,Vector3 Up,Vector3 Eye,
    Quaternion View,bool Allowed,float VerticalFov=60f,int PixelHeight=1080,float OrthoHeight=0,
    float Aspect=1.7777778f);

// December 24 optical measurement, Castigator/Signal/bank.py. These are the
// time knots of the slowed recording, not one 30 Hz tick per exposure.
public static class RailClock
{
    public const int First=2508,Start=2569,Last=2842,Count=Last-First+1;
    public const float Begin=-.0665f,Recorded=.213f,End=.483f;
    public const double Scale=(1145.0-560.0)/31.54;
    static double Travel(double x)=>(560.0-x)/Scale/16000.0;
    static readonly (int index,double age)[] Times={
        (2508,-.0665),(2514,-.060),(2569,0),
        (2593,Travel(209)),(2594,Travel(197)),(2595,Travel(196.95)),
        (2596,Travel(175)),(2597,Travel(159)),(2599,Travel(127)),(2600,Travel(126.95)),
        (2601,Travel(113)),(2602,Travel(97)),(2603,Travel(81)),(2604,Travel(73)),
        (2605,Travel(59)),(2607,Travel(20)),(2631,.0147),(2672,.032),
        (2712,.064),(2750,.107),(2842,.213)
    };
    public static int Frame(float age)
    {
        if(!(age>=Begin&&age<End))return 0;
        if(age>=Recorded)return Last;
        for(int j=1;j<Times.Length;j++)
        {
            var b=Times[j];
            if(age>b.age)continue;
            var a=Times[j-1];
            double u=(age-a.age)/(b.age-a.age);
            int key=(int)Math.Round(a.index+(b.index-a.index)*u);
            // No visible flash or dart while the host can still veto the shot.
            return age<0?Math.Clamp(key,First,Start-1):Math.Clamp(key,Start,Last);
        }
        return Last;
    }
    public static float Strength(float age)
    {
        if(!(age>=Begin&&age<End))return 0;
        float fade=1-MathF.Max(0,(age-Recorded)/(End-Recorded));
        return fade*fade;
    }
    public static float Seconds(int frame)
    {
        if(frame<First||frame>Last)throw new ArgumentOutOfRangeException(nameof(frame));
        for(int j=1;j<Times.Length;j++)
        {
            var b=Times[j];
            if(frame>b.index)continue;
            var a=Times[j-1];
            if(frame==b.index)return (float)b.age;
            double u=(frame-a.index)/(double)(b.index-a.index);
            return (float)(a.age+(b.age-a.age)*u);
        }
        return Recorded;
    }
}
