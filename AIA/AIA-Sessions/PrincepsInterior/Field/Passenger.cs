using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Right hand side of the local vehicle. Source sections and exact triangle references are in Series01/Hulls.
public readonly record struct Hull(string Unit,float Skin,float Back,float Track,float Roof,float BraceLength)
{
    // The RTS body radius describes the formation footprint, not a single soldier.
    public const float BoardingClearance=3,DriveRadius=6.5f;
    public static float InteractionRange(Vector3 eye,Vector3 centre,float radius)
    {
        if(!float.IsFinite(eye.LengthSquared()+centre.LengthSquared()+radius) || radius<0)
            return float.PositiveInfinity;
        return Distance(eye,centre)-Math.Min(radius,3.5f);
    }
    public static float Gap(float centers,float vehicleRadius,float squadRadius)
    {
        if(!float.IsFinite(centers+vehicleRadius+squadRadius) || centers<0 ||
           vehicleRadius<=0 || squadRadius<=0) return float.PositiveInfinity;
        return Math.Max(0,centers-vehicleRadius-squadRadius);
    }
    public const float StepOffset=.537f;
    public Vector3 Rider=>new(Skin+StepOffset,Track,Back);
    public Vector3 Periscope=>new(0,Roof+.26f,.15f);
    public Vector3 Seat=>new(0,Roof-.515f,-1.1f);
    public Vector3 Handhold=>Rider+Carry.LeftWrist;
    public static bool Find(string key,out Hull hull)
    {
        hull=key switch
        {
            "unit_am_chimera"=>new(key,2.917f,-2.22f,1.04f,5.09f,.616f),
            "unit_am_chimera_kronus"=>new(key,3.782f,-2.7f,1.02f,6.57f,.278f),
            "unit_am_taurox"=>new(key,2.25f,-2.5f,.93f,4.92f,.432f),
            "unit_am_lemanruss"=>new(key,2.45f,-2.42f,1.16f,5.2f,.339f),
            _=>default
        };
        return hull.Unit!=null;
    }
}

public static class Carry
{
    // The rail, step and IK use the same anchors. Coordinates are relative to the passenger, facing forwards.
    public static readonly Vector3 LeftWrist=new(-.316f,1.376f,.307f);
    public static readonly Vector3 Grip=new(-.361f,1.401f,.375f);
    public static readonly Vector3 Head=new(.026f,1.526f,.126f);
    public static readonly Link Slung=new(new(.252f,1.05f,-.123f),
            Quaternion.CreateFromYawPitchRoll(.24f,.74f,-.39f));
}

public sealed partial class Suit
{
    public void Hang(Runner r,float lift)
    {
        lift=Math.Clamp(lift,-.025f,.025f);
        var baseDrop=new Vector3(.018f,-.122f+lift,-.024f);
        Pose[105]=Link.Place(rest[105],rest[105]+baseDrop,Quaternion.CreateFromYawPitchRoll(.036f,.068f,.041f));
        Pose[1]=Link.Place(rest[1],Pose[105].Apply(rest[1]),Quaternion.CreateFromYawPitchRoll(.15f,.106f,.052f));
        Pose[2]=Link.Place(rest[2],Pose[1].Apply(rest[2]),Quaternion.CreateFromYawPitchRoll(.19f,.162f,.11f));
        Pose[3]=Link.Place(rest[3],Pose[2].Apply(rest[3]),Quaternion.CreateFromYawPitchRoll(.24f,.13f,.1f));
        Pose[5]=Link.Place(rest[5],Pose[3].Apply(rest[5]),Quaternion.CreateFromYawPitchRoll(-.1f,-.05f,0));
        Pose[Model.Trigger]=Pose[Model.Sling]=Carry.Slung;
        RightPlant=Chain(106,109,111,Pose[105].Apply(rest[106]),new(.132f,rest[111].Y,-.156f),
            new(.37f,.01f,1),Quaternion.CreateFromAxisAngle(UnitY,.225f));
        LeftPlant=Chain(117,120,122,Pose[105].Apply(rest[117]),new(-.11f,rest[122].Y,.151f),
            new(-.58f,.01f,1),Quaternion.CreateFromAxisAngle(UnitY,-.2f));
        Pose[112]=Pose[111];Pose[123]=Pose[122];
        LeftReach=Chain(38,39,40,Pose[3].Apply(rest[38]),Carry.LeftWrist,
            new(-.32f,-1,-.19f),Quaternion.CreateFromYawPitchRoll(-.21f,-.82f,.98f));
        RightReach=Chain(10,11,12,Pose[3].Apply(rest[10]),new(.227f,1.012f,.012f),
            new(.79f,-.54f,-.45f),Quaternion.CreateFromYawPitchRoll(.31f,.2f,-.47f));
        if(Source.Fingers) { Fingers(r,true);Fingers(r,false); }
    }
}
