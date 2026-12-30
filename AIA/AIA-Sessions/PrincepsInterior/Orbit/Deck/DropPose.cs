using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class OriginPose
{
    internal static Vector3 FlightSegment(float key,int offset)
    {
        key=Math.Clamp(key,0,99);
        int i=(int)key,j=Math.Min(99,i+1);
        return Normalize(Lerp(DropCurve.Legs[4*i+offset],DropCurve.Legs[4*j+offset],key-i));
    }

    internal void ApplyChute(Runner r)
    {
        float weight=r.AirWeight;
        if(weight<=0)return;
        float key=r.Suspended?r.DropKey:Math.Min(99,r.DropKey+Math.Min(1,r.GroundAge/.39f)*(99-r.DropKey));
        ApplyLeg(true,key,weight);
        ApplyLeg(false,key,weight);
    }

    void ApplyLeg(bool right,float key,float weight)
    {
        int hip=right?38:17,knee=right?40:19,foot=right?39:18,ankle=right?24:3,toe=right?41:20;
        int side=right?2:0;
        Vector3 basePoint=Bones[22].Apply(rest[hip]);
        var first=rest[knee]-rest[hip];
        var second=rest[foot]-rest[knee];
        // Interpolate in rotation space, then forward-solve the child joint.
        // Linear interpolation of end points would shorten the leg.
        var upper=Quaternion.Slerp(Bones[hip].Turn,Turn(first,FlightSegment(key,side)),weight);
        var lower=Quaternion.Slerp(Bones[knee].Turn,Turn(second,FlightSegment(key,side+1)),weight);
        Vector3 joint=basePoint+Transform(first,upper);
        Vector3 shoe=joint+Transform(second,lower);
        Bones[hip]=Link.Place(rest[hip],basePoint,upper);
        Bones[knee]=Bones[ankle]=Link.Place(rest[knee],joint,lower);
        Quaternion sole=Quaternion.Slerp(Bones[foot].Turn,lower,.72f*weight);
        Bones[foot]=Bones[toe]=Link.Place(rest[foot],shoe,sole);
        Bones[right?23:2]=Link.Mix(Bones[hip],Bones[22],.62f);
    }
}
