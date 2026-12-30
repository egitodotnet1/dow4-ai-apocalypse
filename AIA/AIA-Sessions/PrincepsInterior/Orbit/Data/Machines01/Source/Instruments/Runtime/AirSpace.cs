using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

// Probe only static terrain, scenery, the current deck and allowed blockers.
// A read-only view is sufficient. The movement solver still tests each step.
internal readonly struct AirSpace
{
    readonly IFlightWorld world;
    readonly RotorHull rotor;
    AirSpace(IFlightWorld scenery,RotorHull body){world=scenery;rotor=body;}
    internal static bool Open(IFlight pilot,IFlightWorld scenery,out AirSpace air)
    {
        air=default;
        if(scenery==null || pilot is not (Valkyrie or Rotorcraft)) return false;
        var state=pilot.State;
        if(!Sane(state.Feet) || !Sane(state.Velocity) || !Unit(state.Rotation))return false;
        air=new AirSpace(scenery,pilot is Rotorcraft fan ? fan.Transport ? RotorHull.Heavy : RotorHull.Light : null);
        return true;
    }

    internal float Floor(Vector3 at,Quaternion turn)=>rotor==null ?
        Airframe.Floor(world,at,turn) : rotor.Support(world,at,turn);

    internal bool Blocked(in Aircraft from,Vector3 at,Quaternion turn)=>rotor==null ?
        Airframe.Blocked(world,from,at,turn) : rotor.Blocked(world,from,at,turn);

    internal bool Path(in Aircraft from,Dock pad)
    {
        if(!Sane(pad.Feet) || !Sane(pad.Velocity) || !Unit(pad.Rotation))return false;
        var delta=from.Feet-pad.Feet;
        if(delta.Y is < -1 or >60 || Flat(delta).LengthSquared()>46*46)return false;
        // Sweep both half-turns and the final vertical leg. Keep most height
        // during lateral alignment. Test feet, wing ends and the rotor arcs.
        var previous=from;
        for(int i=0;i<3;++i)
        {
            var p=i switch{
                0=>pad.Feet+Flat(delta)*.50f+UnitY*(Max(0,delta.Y)*.79f),
                1=>pad.Feet+UnitY*(Max(0,delta.Y)*.52f),
                _=>pad.Feet
            };
            var q=i==0 ? Quaternion.Slerp(from.Rotation,pad.Rotation,.5f) : pad.Rotation;
            if(!(Floor(p,q)<=p.Y+.05f) || Blocked(previous,p,q))return false;
            previous=new Aircraft(p,q,default,false);
        }
        return true;
    }
}
