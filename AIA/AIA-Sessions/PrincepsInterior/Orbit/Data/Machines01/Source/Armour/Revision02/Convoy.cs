using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// Give each AI one authorized road waypoint and, optionally, one visible target.
// Replanning, safe lines of fire and identification remain with the native side.
public sealed class Convoy
{
    float stuck, recovery, side=1;
    public bool Arrived { get; private set; }
    public bool NeedsRoute { get; private set; }

    public void Reset()
    {
        stuck=recovery=0;
        side=1;
        Arrived=NeedsRoute=false;
    }

    public Drive Order(Tank tank,float dt,Vector3 waypoint,Vector3? contact=null,int weapon=2,
                       float radius=2,bool roadGear=true)
    {
        dt=Math.Clamp(Safe(dt),0,.12f);
        bool route=Sane(waypoint);
        bool track=contact.HasValue && Sane(contact.Value);
        Vector3 delta=route ? Flat(waypoint-tank.State.Feet) : Zero;
        float distance=delta.Length();
        float remain=distance-Math.Clamp(Safe(radius),.5f,30);
        Arrived=route && remain<=.24f && tank.Speed<1;
        if (tank.Blocked && route && remain>0 && recovery<=0) stuck+=dt;
        else stuck=Max(0,stuck-dt*.6f);
        if (stuck>.29f)
        {
            side=-side;
            recovery=1.18f;
            stuck=0;
        }
        NeedsRoute=!route || recovery>0;
        float steer=distance>.02f ? Yaw(delta) : tank.Heading;
        bool fixedGun=tank.IsOrk ? weapon!=4 : weapon==3;
        Vector3 target=track ? contact.Value-tank.Nose : Zero;
        // Rotate a casemate on its tracks only inside the actual arrival
        // tolerance. Steering for the gun while still applying throttle can
        // pull a parked vehicle off its bay on a marginally short arrival.
        bool pivot=track && fixedGun && remain<=.24f;
        if (pivot) steer=Yaw(target);
        float error=Angle(steer-tank.Heading);
        float turn=Math.Clamp(error*2.86f,-1,1);
        float throttle=remain>0 ? Math.Clamp(Sqrt(2*5.35f*remain)/17,.11f,1)*Max(0,Cos(error*1.53f)) : 0;
        if (pivot || Abs(error)>1.05f) throttle=0;
        if (remain<=0 && !(track && fixedGun)) turn=0;
        float yaw=steer,pitch=0;
        bool fire=false;
        if (track && target.LengthSquared()>4)
        {
            Vector3 wanted=Normalize(target);
            yaw=Yaw(wanted);
            pitch=Asin(Math.Clamp(wanted.Y,-1,1));
            float tolerance=Atan2(1.25f,target.Length());
            fire=Dot(wanted,tank.Aim)>Cos(Min(.045f,tolerance)) &&
                tank.Weapon==weapon && !tank.Blocked && target.LengthSquared()>(weapon==4 ? 4 : 144);
        }
        float look=Math.Clamp(Angle(yaw-tank.SightYaw),-2.8f*dt,2.8f*dt);
        float lift=Math.Clamp(pitch-tank.Pitch,-1.4f*dt,1.4f*dt);
        if (recovery>0)
        {
            recovery=Max(0,recovery-dt);
            throttle=recovery>.48f ? -.74f : 0;
            turn=recovery>.48f ? 0 : side;
            fire=false;
        }
        bool brake=!route || (throttle==0 && Abs(turn)<.015f);
        return new Drive(throttle,turn,look,lift,brake,roadGear && distance>31 && Abs(error)<.25f,
                         fire,false,weapon);
    }
}
