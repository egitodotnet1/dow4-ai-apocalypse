using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public sealed class RoadCrew
{
    readonly Convoy driver=new();
    readonly Sighting eyes=new();
    public bool Arrived { get; private set; }
    public bool NeedsRoute => driver.NeedsRoute;

    public void Reset()
    {
        driver.Reset();
        eyes.Reset();
        Arrived=false;
    }

    public Drive Order(Tank t,float dt,Waypoints route,MarkedTarget? contact,int weapon,
                       FireCaps? caps=null,bool roadGear=true)
    {
        ArgumentNullException.ThrowIfNull(route);
        var waypoint=route.Advance(t.State.Feet);
        bool corner=!route.Last;
        bool fast=roadGear && (!corner || route.Bend<.65f || Flat(waypoint-t.State.Feet).LengthSquared()>42*42);
        int slot=weapon==4 ? 4 : weapon==3 && !t.IsOrk ? 3 : 2;
        return Order(t,dt,waypoint,contact,slot,caps,corner ? .75f : route.Stop,fast,corner);
    }

    public Drive Order(Tank t,float dt,Vector3 waypoint,MarkedTarget? contact,int weapon=2,
                       FireCaps? caps=null,float stop=1.5f,bool roadGear=true,bool intermediate=false)
    {
        bool locked=eyes.Ready(contact,dt);
        var limits=caps ?? FireCaps.Standard;
        int slot=weapon==4 ? 4 : weapon==3 && !t.IsOrk ? 3 : 2;
        bool visible=contact is { Valid:true } target && ShotWorld.InRange(t.Nose,target.Point,
                      limits.For(slot),slot==4 ? 0 : slot==3 ? 6.5f : t.IsOrk ? 5.2f : 4.25f);
        // Keep fixed guns from steering the chassis away from an intermediate
        // bend. The final stop leaves the hull free to pivot on the tracks.
        bool fixedGun=t.IsOrk ? slot==2 : slot==3;
        bool track=visible && (!intermediate || !fixedGun || Flat(waypoint-t.State.Feet).LengthSquared()>144);
        Vector3? point=track ? contact.Value.Ahead(dt) : null;
        var drive=driver.Order(t,dt,waypoint,point,slot,stop,roadGear);
        Arrived=!intermediate && driver.Arrived;
        bool fire=drive.Fire && locked && visible && !driver.NeedsRoute;
        return drive with { Fire=fire };
    }

    public void Tick(Tank tank,float dt,ShotWorld world,Waypoints route,MarkedTarget? contact,
                     int weapon=2,bool roadGear=true)
    {
        var controls=Order(tank,dt,route,contact,weapon,world.Caps,roadGear);
        world.Begin(false,contact,dt);
        try { tank.Tick(dt,world.Screen(tank,controls,dt),world); }
        finally { world.End(); }
    }
}
