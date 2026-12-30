using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// Motor pivots and shaft directions from the supplied rig, expressed in the
// stationary skid frame. Rates integrate the absolute path of DeffkoptaMove.
internal readonly record struct Rotor(Vector3 Hub,Vector3 Axis,float Rate,float Radius)
{
    internal static readonly Rotor[] Scout=
    {
        new(new(-2.9760497f,5.813965f,.2193536f),new(.0029231f,-.9925827f,-.1215363f),22.215014f,3.291f),
        new(new(2.972457f,5.134108f,.0619937f),new(.0029236f,-.9925826f,-.1215366f),33.08961f,3.303f),
        new(new(-2.199422f,2.815351f,-2.221693f),new(.0126322f,-.1214902f,.9925122f),21.408133f,1.4f),
        new(new(2.1523f,2.834725f,-2.275172f),new(.012632f,-.1214901f,.9925123f),21.340607f,1.4f)
    };
    internal static readonly Rotor[] Heavy=
    {
        Scout[0] with {Hub=new(-5.7f,7.44f,-2.06f),Radius=5.341f},
        Scout[1] with {Hub=new(5.7f,6.53f,-2.27f),Radius=5.361f},
        Scout[2] with {Hub=new(-4.76f,3.46f,-6.67f),Radius=2.019f},
        Scout[3] with {Hub=new(4.76f,3.48f,-6.74f),Radius=2.019f}
    };
}

internal readonly record struct Mechanism(Vector3 Offset,Quaternion Turn)
{
    internal static Mechanism Around(Vector3 hub,Vector3 axis,float angle)
    {
        var spin=Quaternion.CreateFromAxisAngle(axis,angle);
        return new(hub-Transform(hub,spin),spin);
    }
    internal Vector3 Apply(Vector3 p) => Transform(p,Turn)+Offset;
}

public sealed class RotorMotion
{
    readonly Rotor[] discs;
    readonly float[] phase=new float[4];
    float drive;
    internal const int First=18,Ramp=22,Port=23,Starboard=24,Pilot=27;
    public static Vector3 Hinge => new(0,1,-6);
    public static Vector3 Foot => new(0,0,-9.5f);
    public const float Slide=2.815f;
    public float RampAngle {get;private set;}=PI/2;
    public float DoorOffset {get;private set;}
    public float Spin => drive;

    public RotorMotion(bool transport)
    {
        discs=transport ? Rotor.Heavy : Rotor.Scout;
    }

    public void Tick(float dt,Aircraft pose,Response response,float doors,float ramp,bool occupied)
    {
        dt=Math.Clamp(Safe(dt),0,.12f);
        float target=pose.Landed ? occupied ? .51f : 0 :
            Math.Clamp(.72f+.21f*Safe(response.Power)+.12f*Safe(response.Lift),.67f,1.09f);
        float rate=target>drive ? 5.7f : pose.Landed ? 1.6f : 4;
        float after=Ease(drive,target,rate,dt);
        float run=dt*target+(drive-after)/rate;
        drive=after;
        for (int i=0;i<4;i++) phase[i]=IEEERemainder(phase[i]+discs[i].Rate*run,Tau);
        // Fractions are already eased by the host's interlock timeline.
        // Hinge angle goes from vertically stowed to the exact shared toe.
        RampAngle=PI/2-(PI/2+Atan2(1,3.5f))*Math.Clamp(Safe(ramp),0,1);
        DoorOffset=Slide*Math.Clamp(Safe(doors),0,1);
    }

    internal Mechanism Pose(int id)
    {
        if (id>=First && id<Ramp)
        {
            int k=id-First;
            return Mechanism.Around(discs[k].Hub,discs[k].Axis,phase[k]);
        }
        if (id==Ramp) return Mechanism.Around(Hinge,UnitX,RampAngle);
        if (id is Port or Starboard) return new(DoorOffset*UnitZ,Quaternion.Identity);
        return new(Zero,Quaternion.Identity);
    }

    public Vector3 Toe => Pose(Ramp).Apply(Hinge-UnitZ*Sqrt(13.25f));
}
