using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public enum ScoutRoute { Outer, Inner }
public enum PatrolPhase { Parked, Climb, Join, Orbit, Attack, Break, Return, Hold, Land, Avoid }

// One host-owned Deffkopta, one collision and discharge gate. The host supplies
// a public patrol centre, never an enemy position inferred from hidden units.
public sealed class ScoutPatrol
{
    public const float Height=276,Radius=184;
    public static readonly Dock Home=Deffkopta.Home;
    public static readonly Dock InnerHome=new(new(1090f,13.500927f,107.5f),Quaternion.CreateFromAxisAngle(UnitY,-PI/2),Zero);
    public const float InnerHeight=202f,InnerRadius=116f;
    public ScoutRoute Route {get;}
    public Dock Pad=>Route==ScoutRoute.Inner?InnerHome:Home;
    public float Cruise=>Route==ScoutRoute.Inner?InnerHeight:Height;
    public float OrbitRadius=>Route==ScoutRoute.Inner?InnerRadius:Radius;
    readonly Deffkopta craft;
    readonly ShotWorld gate;
    readonly AirCrew gunner=new();
    float age,clearTime,burstDelay,side,stable;
    int contact=-1,weapon,initialShots;
    public PatrolPhase Phase {get;private set;}
    public bool AtHome=>Phase==PatrolPhase.Parked && craft.State.Landed &&
        DistanceSquared(craft.State.Feet,Pad.Feet)<.01f;
    public int Engaging=>Phase==PatrolPhase.Attack ? contact : -1;
    // True when the target's motion has already been stepped for this tick.
    // Keep the original marked target intact at both authority checks.
    public bool ContactAdvanced {get;set;}=true;
    public int Sorties {get;private set;}
    public int Passes {get;private set;}
    public int BlockedTicks {get;private set;}
    public int Breaks {get;private set;}
    public bool Holding=>Phase==PatrolPhase.Hold;

    public ScoutPatrol(Deffkopta pilot,ShotWorld shots):this(pilot,shots,ScoutRoute.Outer) { }

    public ScoutPatrol(Deffkopta pilot,ShotWorld shots,ScoutRoute route)
    {
        if(route is not (ScoutRoute.Outer or ScoutRoute.Inner))throw new ArgumentOutOfRangeException(nameof(route));
        Route=route;
        craft=pilot??throw new ArgumentNullException(nameof(pilot));
        gate=shots??throw new ArgumentNullException(nameof(shots));
        Resume();
    }

    // Reacquire control after a pilot leaves. Never reset the craft's pose,
    // magazines or health. No stale target point is retained by this controller.
    public void Resume()
    {
        contact=-1;
        gunner.Reset();
        age=clearTime=stable=0;
        burstDelay=1.5f;
        Phase=craft.State.Landed ? PatrolPhase.Parked : PatrolPhase.Climb;
    }

    void Change(PatrolPhase next)
    {
        if(Phase==next)return;
        if(Phase==PatrolPhase.Attack)
        {
            ++Breaks;
            contact=-1;
            burstDelay=6.25f;
            gunner.Reset();
        }
        age=stable=0;
        Phase=next;
    }

    Dock Marker(Vector3 point,Vector3 ahead,Vector3 drift)=>Marker(point,ahead,drift,Cruise);
    static Dock Marker(Vector3 point,Vector3 ahead,Vector3 drift,float ceiling)
        =>new(Flat(point)+UnitY*(ceiling-12),Quaternion.CreateFromAxisAngle(UnitY,Yaw(ahead)),Flat(drift));

    Command To(Dock dock)=>To(dock,Cruise);
    static Command To(Dock dock,float ceiling)=>new(Orders.Approach,dock,default,ceiling,true);
    bool Inside(Vector3 p)=>Sane(p) && Max(Abs(p.X),Abs(p.Z))<Airframe.Edge-OrbitRadius-32;

    // Measure the traverse needed per second, then check the predicted ray
    // after slew. A fixed old-angle threshold penalizes a long simulation step
    // even if the weapon will be on the same line when the shell is spawned.
    static bool Tracked(in AirSight sight,in FlightStick stick,in MarkedTarget mark,float dt,int id)
    {
        if(dt<=0 || Flat(sight.Body.Velocity).LengthSquared()>=64)return false;
        float pan=stick.MouseYaw,rise=stick.MousePitch;
        float yaw=sight.Yaw+pan,tilt=sight.Pitch+rise;
        var axis=Forward(yaw)*Cos(tilt)+UnitY*Sin(tilt);
        bool rocket=id==1;
        var origin=rocket ? sight.NextRocket : sight.Nose;
        if(rocket)axis=Normalize(sight.Nose+axis*sight.Convergence-origin);
        var to=mark.Point-origin-sight.Body.Velocity*dt;
        float distance=Dot(to,axis);
        if(!(distance>6) || (to-distance*axis).LengthSquared()>.90f*.90f)return false;
        // Leave 25 percent authority for corrections inside the same yaw
        // and pitch slew limits used by the pilot. A trackable angular speed
        // should not change merely because the distance has changed.
        const float yawRate=2.16f*.75f,pitchRate=1.59f*.75f;
        float x=pan/yawRate,y=rise/pitchRate;
        return x*x+y*y<dt*dt;
    }

    // The selected weapon is a host decision. Missing marks, key changes,
    // permission loss and recall invalidate the current pass on the same tick.
    public void Tick(float dt,Vector3 centre,Vector3 velocity,bool patrol,bool padClear,
                     MarkedTarget? visible=null,int selected=0)
    {
        if(!(dt>0) || !float.IsFinite(dt))return;
        if(gate.Open)throw new InvalidOperationException("Scout needs an unused shot gate");
        dt=Min(dt,.12f);
        var body=craft.State;
        var sight=craft.Sight;
        age+=dt;
        burstDelay=Max(0,burstDelay-dt);
        clearTime=padClear ? Min(clearTime+dt,3) : 0;
        bool active=patrol && Inside(centre) && Sane(velocity) && velocity.LengthSquared()<24*24;
        bool home=Flat(body.Feet-Pad.Feet).LengthSquared()<.47f*.47f &&
            Abs(body.Feet.Y-Pad.Feet.Y)<.5f;
        if(body.Landed)
        {
            Change(PatrolPhase.Parked);
            if(!active || clearTime<.50f)
            {
                Dock dock=home ? Pad : new Dock(body.Feet,body.Rotation,Zero);
                AirCrew.Tick(craft,dt,gate,sight,new Command(Orders.Park,dock,default,Cruise,false),null);
                return;
            }
            ++Sorties;
            burstDelay=1.5f;
            Change(PatrolPhase.Climb);
        }
        if(craft.Blocked)
        {
            ++BlockedTicks;
            Change(PatrolPhase.Avoid);
            age=0;
        }
        else if(Phase==PatrolPhase.Avoid && age>1.35f) Change(PatrolPhase.Climb);

        var ray=Flat(body.Feet-centre);
        float range=ray.Length();
        var radial=range>.25f && float.IsFinite(range) ? ray/range : UnitX;
        var tangent=new Vector3(radial.Z,0,-radial.X);
        bool inner=Route==ScoutRoute.Inner;
        if(inner)tangent=-tangent;
        Command order;
        MarkedTarget? target=null;
        int held=gate.Held,denied=gate.Denied;
        if(Phase==PatrolPhase.Avoid)
        {
            order=To(Marker(body.Feet,Forward(craft.Heading),Zero,Cruise+46),Cruise+46);
        }
        else if(!active)
        {
            // A direct return at the lower level could intersect the skyline
            // or a descending ferry. Round the city until the way out lies
            // over the outward half of the ring. Abort duty immediately.
            if(inner&&!body.Landed&&Inside(centre)&&Sane(velocity)&&
               Ahead(centre,velocity,body,padClear,radial,tangent,range,out var exitOrder))
                order=exitOrder;
            else order=Egress(body,padClear);
        }
        else if(body.Feet.Y<Cruise-4)
        {
            Change(PatrolPhase.Climb);
            order=To(Marker(body.Feet,radial*-1,Zero));
        }
        else
        {
            if(Phase is not (PatrolPhase.Orbit or PatrolPhase.Attack or PatrolPhase.Break))
                Change(PatrolPhase.Join);
            if(Phase==PatrolPhase.Join && Abs(range-OrbitRadius)<12) Change(PatrolPhase.Orbit);
            if(Phase==PatrolPhase.Break && age>2.8f) Change(PatrolPhase.Join);
            if(Phase==PatrolPhase.Orbit && Abs(range-OrbitRadius)>50) Change(PatrolPhase.Join);
            // Put the marker ahead on the local tangent. Near the ring,
            // target velocity adds a continuous feed-forward component.
            var goal=inner?Circle(centre,velocity,radial,tangent):
                Marker(centre+radial*OrbitRadius+tangent*13.5f,tangent,velocity+tangent*15);
            order=To(goal);
            bool okay=selected is 0 or 1 && visible is {Valid:true} &&
                ShotWorld.InRange(selected==1 ? sight.NextRocket : sight.Nose,visible.Value.Point,
                                  gate.Caps.For(selected),selected==1 ? sight.PodRadius : 0);
            if(Phase==PatrolPhase.Orbit && age>=.62f && burstDelay<=0 && okay)
            {
                Change(PatrolPhase.Attack);
                contact=visible.Value.Key;
                initialShots=craft.Shots;
                weapon=selected;
                var line=visible.Value.Point-body.Feet;
                side=Dot(Right(Yaw(line)),tangent)<0 ? -1 : 1;
                ++Passes;
            }
            if(Phase==PatrolPhase.Attack)
            {
                if(!okay || selected!=weapon || visible.Value.Key!=contact || age>=2.85f)
                {
                    // Losing sight before we can even settle the aim still
                    // requires a fresh circuit and target. There was no burst
                    // to cool down from. Retain the full delay on a blocked
                    // shot or when any round was fired.
                    bool glimpse=!okay && craft.Shots==initialShots && age<.62f;
                    Change(PatrolPhase.Break);
                    if(glimpse)burstDelay=2.8f;
                }
                else
                {
                    // With a current-frame contact only our own machine will
                    // move before the ray is cast. Leading both adds a whole
                    // extra tick of target motion at low frame rates.
                    var aimPoint=ContactAdvanced ? visible.Value with {Velocity=Zero} : visible.Value;
                    var aim=gunner.Order(sight,dt,goal,Cruise,true,false,aimPoint,weapon,gate.Caps);
                    if(gunner.Engaging)
                    {
                        // Keep a small crossing speed while the pilot sights the target.
                        var stick=aim.Input with {Strafe=.135f*side};
                        if(ContactAdvanced)
                        {
                            stable=Tracked(sight,stick,aimPoint,dt,weapon) ? Min(1,stable+dt) : 0;
                            bool fire=age>=.135f && stable>=.06f;
                            stick=stick with {Fire=fire && weapon==0,Secondary=fire && weapon==1};
                        }
                        order=aim with {Input=stick};
                        target=visible;
                    }
                    else Change(PatrolPhase.Break);
                }
            }
        }
        if(ContactAdvanced && target.HasValue)
        {
            gate.Begin(false,target,0);
            try { craft.Tick(dt,gate.Screen(sight,order,dt),gate); }
            finally { gate.End(); }
        }
        else AirCrew.Tick(craft,dt,gate,sight,order,target);
        if(Phase==PatrolPhase.Attack && (gate.Held!=held || gate.Denied!=denied ||
           craft.Shots-initialShots>=(weapon==0 ? 7 : 2))) Change(PatrolPhase.Break);
        if(craft.State.Landed && craft.Feedback.AtDock)Change(PatrolPhase.Parked);
    }

    Dock Circle(Vector3 centre,Vector3 drift,Vector3 radial,Vector3 tangent)
        =>Marker(centre+radial*(OrbitRadius-3)+tangent*19,tangent,drift+tangent*20);

    bool Ahead(Vector3 centre,Vector3 drift,in Aircraft body,bool padClear,
               Vector3 radial,Vector3 tangent,float range,out Command order)
    {
        order=default;
        var goal=Flat(Pad.Feet-centre);
        if(!padClear||clearTime<.5f)goal+=UnitZ*137;
        var toward=Flat(body.Feet-centre);
        if(range>90)
        {
            var leg=goal-toward;
            float f=Math.Clamp(-Dot(leg,toward)/Max(.01f,leg.LengthSquared()),0,1);
            if((toward+leg*f).LengthSquared()>101*101)return false;
        }
        Change(PatrolPhase.Return);
        order=To(Circle(centre,drift,radial,tangent));
        return true;
    }

    Command Egress(in Aircraft body,bool padClear)
    {
        if(!padClear || clearTime<.5f)
        {
            Change(PatrolPhase.Hold);
            var wait=Pad.Feet+UnitZ*137;
            return To(Marker(wait,-UnitZ,Zero));
        }
        Change(Phase==PatrolPhase.Land ? PatrolPhase.Land : PatrolPhase.Return);
        if(Flat(body.Feet-Pad.Feet).LengthSquared()<2.5f*2.5f && Flat(body.Velocity).LengthSquared()<9)
            Change(PatrolPhase.Land);
        return Phase==PatrolPhase.Land ? new Command(Orders.Land,Pad,default,Cruise,true) : To(Pad);
    }
}
