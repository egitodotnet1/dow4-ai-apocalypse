using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// Reported before the tick. NextRocket is the actual world launch point.
// Convergence is the distance from Nose where the selected pod meets the sight.
public readonly record struct AirSight(
    Aircraft Body,float Yaw,float Pitch,float Height,Vector3 Nose,Vector3 NextRocket,
    float Convergence,bool Obstructed,int Pod=1,float GunReady=0,float RocketReady=0,
    float GunDamage=24,float PodDamage=85,float PodRadius=3)
{
    public static AirSight Read(Valkyrie v,ShotWorld gate=null)
    {
        bool left=gate==null ? (v.Rockets&1)==0 : gate.LastRocket!=1;
        Vector3 outlet=left ? Airframe.Port : Airframe.Starboard;
        return new(v.State,v.SightYaw,v.Pitch,v.Altitude,v.Nose,
            v.State.Feet+Transform(outlet,v.State.Rotation),185,v.Blocked,left ? 1 : 2,
            v.MainReady,v.RocketReady);
    }
}

public sealed class AirCrew
{
    readonly Sighting eyes=new();
    float stalled;
    public bool Arrived { get; private set; }
    public bool Engaging { get; private set; }
    public bool NeedsRoute => stalled>.45f;

    public void Reset()
    {
        eyes.Reset();
        stalled=0;
        Arrived=Engaging=false;
    }

    // Set engage=false when carrying a squad on a schedule. Moving dock landing
    // is always an uninterrupted Land order, including the last few metres.
    public Command Order(in AirSight pilot,float dt,Waypoints route,Dock destination,float clearance,
                         bool rampClear,bool land,MarkedTarget? target=null,int weapon=0,
                         FireCaps? caps=null,bool engage=true)
    {
        var body=pilot.Body;
        bool last=route==null;
        if (route!=null)
        {
            var point=route.Advance(body.Feet,true);
            last=route.Last;
            if (!last || !land)
            {
                float heading=Yaw(point-body.Feet);
                destination=new Dock(point,Quaternion.CreateFromAxisAngle(UnitY,heading),Zero);
            }
        }
        return Order(pilot,dt,destination,clearance,rampClear,land && last,target,weapon,caps,engage,last);
    }

    public Command Order(in AirSight p,float dt,Dock goal,float clearance,bool rampClear,bool land,
                         MarkedTarget? target=null,int weapon=0,FireCaps? caps=null,bool engage=true,bool last=true)
    {
        dt=Math.Clamp(Safe(dt),0,.12f);
        Engaging=Arrived=false;
        bool ready=eyes.Ready(target,dt);
        var craft=p.Body;
        bool valid=Sane(goal.Feet) && Unit(goal.Rotation) && Sane(goal.Velocity) &&
            float.IsFinite(clearance) && Max(goal.Feet.Y+12,clearance)<=Airframe.Ceiling &&
            Abs(goal.Feet.X)<=Airframe.Edge && Abs(goal.Feet.Z)<=Airframe.Edge;
        stalled=p.Obstructed ? Min(2,stalled+dt) : Max(0,stalled-dt);
        if (!valid)
        {
            stalled=1;
            return new Command(Orders.Hold,default,default,0,false);
        }
        var plan=new Command(land ? Orders.Land : Orders.Approach,goal,default,clearance,rampClear);
        float height=Max(goal.Feet.Y+12,clearance);
        bool close=Flat(craft.Feet-goal.Feet).LengthSquared()<2*2 &&
                   (craft.Velocity-goal.Velocity).LengthSquared()<2*2;
        Arrived=last && close && (land ? craft.Landed && DistanceSquared(craft.Feet,goal.Feet)<.01f
                                     : !craft.Landed && Abs(craft.Feet.Y-height)<1);
        if (land || !engage || !rampClear || craft.Landed || p.Obstructed || p.Height<30 ||
            craft.Feet.Y<height-8 || target is not {Valid:true} enemy || weapon is <0 or >1)
            return plan;

        bool rockets=weapon==1;
        var start=rockets ? p.NextRocket : p.Nose;
        var cap=(caps ?? FireCaps.Standard).For(weapon);
        if (!ShotWorld.InRange(start,enemy.Point,cap,rockets ? 3 : 0)) return plan;
        var relative=enemy.Ahead(dt)-start-craft.Velocity*dt;
        float length=relative.Length();
        if (length<6 || !float.IsFinite(length)) return plan;
        var forward=relative/length;
        if (rockets)
        {
            if (!(p.Convergence>15)) return plan;
            var arm=start-p.Nose;
            float projection=Dot(arm,forward);
            float h=p.Convergence*p.Convergence-arm.LengthSquared()+projection*projection;
            if (!(h>0)) return plan;
            // Intersect the intended launch ray with the weapon's convergence
            // sphere. This handles close, off-centre targets with either pod.
            forward=Normalize(arm+forward*(Sqrt(h)-projection));
        }
        float pitch=Asin(Math.Clamp(forward.Y,-1,1));
        if (pitch< -1.216f || pitch>1.106f) return plan;
        float yaw=Angle(Yaw(forward)-p.Yaw);
        float tilt=pitch-p.Pitch;
        float pan=Math.Clamp(yaw,-2.16f*dt,2.16f*dt);
        float rise=Math.Clamp(tilt,-1.59f*dt,1.59f*dt);
        float alignment=MathF.Sqrt(yaw*yaw+tilt*tilt);
        float drift=Flat(craft.Velocity).Length();
        bool fire=ready && alignment<Min(.038f,Atan2(1.15f,length)) && drift<8;
        // Hold a stable weapons platform, leaving the flight plan to brake
        // horizontally. Correct vertical drift without pitching the aim line.
        float altitude=Math.Clamp((height-craft.Feet.Y)*.06f,-.54f,.54f);
        var controls=new FlightStick(Lift:altitude,MouseYaw:pan,MousePitch:rise,
            Fire:fire && !rockets,Secondary:fire && rockets);
        Engaging=true;
        return new Command(Orders.Manual,goal,controls,clearance,true);
    }

    public static void Tick(IFlight pilot,float dt,ShotWorld world,in AirSight sight,Command order,MarkedTarget? target)
    {
        world.Begin(false,target,dt);
        try { pilot.Tick(dt,world.Screen(sight,order,dt),world); }
        finally { world.End(); }
    }
}
