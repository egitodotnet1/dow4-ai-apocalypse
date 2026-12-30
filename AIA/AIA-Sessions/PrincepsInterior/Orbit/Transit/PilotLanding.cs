using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

// Advisory probes use only the real deck and static ground. The normal
// controller still checks its dynamic, current-frame world on every step.
internal sealed class PilotLanding : IFlightWorld
{
    readonly LandingAid control=new(){Enabled=false};
    Traffic air;
    float inspect;
    bool checkedCity,clear;
    internal bool City {get;private set;}
    internal PadCue Cue=>control.Cue;
    internal int Tests {get;private set;}
    internal int Corrections {get;private set;}
    internal bool Enabled {get=>control.Enabled;set=>control.Enabled=value;}
    internal Func<bool,bool> Reserved {get;set;}
    internal Func<bool,bool> ClearPad {get;set;}

    public float Height(float x,float z)=>air.Height(x,z);
    public float Sweep(Vector3 from,Vector3 axis,float reach,float radius)
    {
        var land=air.Land;
        float d=land.Walls.Trace(from,axis,reach,radius);
        if(d>0)d=land.Earth.Trace(from,axis,d,radius);
        return d>0?air.Cast(from,axis,d,radius):0;
    }
    public void Fire(Discharge shot)=>throw new InvalidOperationException("Landing survey");

    internal void Release()
    {
        inspect=0;
        clear=false;
        control.Clear();
    }

    internal Command Apply(Ferry ferry,IFlightWorld world,Command move,float dt)
    {
        if(world is not Traffic sense||Reserved==null||ClearPad==null||
           move.Task!=Orders.Manual||!float.IsFinite(dt)||dt<=0)
        {
            Release();return move;
        }
        air=sense;
        City=DistanceSquared(move.Target.Feet,ferry.Berth.Now.Feet)<.01f;
        bool home=DistanceSquared(move.Target.Feet,ferry.Home.Feet)<.01f;
        var line=ferry.Air.Feet-move.Target.Feet;
        if(!(City||home)||line.Y is < -1 or >60||line.X*line.X+line.Z*line.Z>46*46||!Reserved(City))
        {
            Release();return move;
        }
        bool free=ClearPad(City);
        if(!free)
        {
            inspect=0;clear=false;
        }
        else if(ferry.Air.Landed)clear=true;
        else if(ferry.Elapsed>=inspect||City!=checkedCity)
        {
            inspect=ferry.Elapsed+.099f;
            checkedCity=City;
            Tests++;
            clear=LandingAid.ClearApproach(ferry.Model,move.Target,this);
        }
        var result=control.Trim(dt,ferry.Model,move,free&&clear?PadAccess.Clear:PadAccess.Blocked);
        if(Cue.Assisted)Corrections++;
        return result;
    }
}
