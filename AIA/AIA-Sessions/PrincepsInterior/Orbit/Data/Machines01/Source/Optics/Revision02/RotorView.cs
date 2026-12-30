using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// Changes the operator's lens only. The exit from a blocked boom is damped.
// A shortening boom snaps to the last visible point before it crosses a wall.
public sealed class RotorView
{
    bool ready,external;
    float arm,roll,pan,zoom,track,pace;
    public void Reset() { ready=false;external=false; }

    public VehicleLens Solve(Rotorcraft ship,IFlightWorld world,float dt,bool outside,
                             bool focus=false,bool comfort=false)
    {
        dt=Math.Clamp(Safe(dt),0,.12f);
        var state=ship.State;
        bool heavy=ship.Transport;
        var eye=state.Feet+Transform(ship.PilotEye,state.Rotation);
        float speed=Math.Clamp(ship.Speed/(heavy ? 90 : 107),0,1);
        pace=ready ? Ease(pace,speed,4.6f,dt) : speed;
        zoom=ready ? Ease(zoom,focus ? 1 : 0,18,dt) : focus ? 1 : 0;
        // The open ramp extends 9.5 m behind the skid frame. Keep its
        // full sweep visible from the launch view on the twin rotor.
        float radius=(heavy ? 37.8f-3.6f*pace : 18)*(1+.18f*pace);
        float yaw=ship.SightYaw;
        if (ready && outside && external && !comfort)
        {
            float diff=Angle(yaw-pan);
            pan=Angle(yaw-Math.Clamp(diff*Exp(-10*dt),-.26f,.26f));
            track=Ease(track,ship.Pitch,12,dt);
        }
        else {pan=yaw;track=ship.Pitch;}
        if (outside)
        {
            var pivot=state.Feet+Transform(new Vector3(0,heavy ? 5.17f : 3.33f,heavy ? 1.95f : 0),state.Rotation);
            var boom=Normalize(-Forward(pan)*Cos(track)+UnitY*(.33f-Sin(track)));
            float distance=DistanceFree(world,pivot,boom*radius,.42f);
            if (distance<radius-.001f) distance=Max(0,distance-.29f);
            arm=ready && external ? Min(distance,Ease(arm,distance,7,dt)) : distance;
            var tip=pivot+boom*arm;
            float floor=Airframe.Ground(world,tip);
            float clearance=heavy ? 17.8f : 9.55f;
            if (external) clearance-=.72f;
            if (arm<clearance || !float.IsFinite(floor)) outside=false;
            else
            {
                if (tip.Y<floor+1.08f)
                {
                    tip.Y=floor+1.08f;
                    if (Obstructed(world,pivot,tip,.42f)) outside=false;
                }
                if (outside) eye=tip;
            }
        }
        bool changed=outside!=external;
        external=outside;
        float lean=comfort ? 0 : ship.Bank*(outside ? .12f : .19f);
        roll=changed || !ready ? lean : Ease(roll,lean,9,dt);
        ready=true;
        // Alternate the physical muzzles but keep a single optical centre.
        Vector3 middle=heavy ? new(.067f,1.1374f,14.87173f) : new(.067f,.3924f,4.16173f);
        Vector3 mark=state.Feet+Transform(middle,state.Rotation)+ship.Aim*240;
        Vector3 look=Normalize(mark-eye);
        float bias=outside ? .061f*(1-zoom) : 0;
        var turn=Quaternion.CreateFromYawPitchRoll(Yaw(look),-Asin(Math.Clamp(look.Y,-1,1))+bias,roll);
        float fov=(outside ? 61 : 68)+(comfort ? 0 : pace*7);
        return new(eye,turn,fov+(42-fov)*zoom,outside,mark);
    }
}
