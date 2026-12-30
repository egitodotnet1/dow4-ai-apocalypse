using System;
using System.Collections.Generic;
using System.Numerics;
using Princeps.Transit;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

// Positions are copied once from the current local view. This collection is
// only a brake on spawning and firing. It cannot nominate a hostile target.
internal sealed class Congestion
{
    readonly record struct Volume(Vector3 Low,Vector3 High,bool Enemy,bool Member,int Entity);
    readonly List<Volume> bodies=new(256);
    readonly List<Vector3> threats=new(128);
    internal int Count=>bodies.Count;
    internal int Sites {get;private set;}
    internal int Denials {get;private set;}

    internal void Reset()
    {
        bodies.Clear();
        threats.Clear();
        Sites=0;
    }

    internal void Unit(Vector3 feet,float radius,float height,bool hostile,bool infantry,int entity=0)
    {
        if(!float.IsFinite(feet.LengthSquared()+radius+height)||radius<=0||height<=0)
            throw new ArgumentException("Unplaced unit");
        var side=new Vector3(radius,0,radius);
        bodies.Add(new(feet-side,feet+side+UnitY*height,hostile,infantry,entity));
        if(hostile)threats.Add(feet);
    }

    internal void Site(Vector3 centre,Vector3 size)
    {
        if(!float.IsFinite(centre.LengthSquared()+size.LengthSquared())||size.X<=0||size.Y<=0||size.Z<=0)
            return;
        bodies.Add(new(centre-size,centre+size,false,false,0));
        Sites++;
    }

    internal bool Hot(Vector3 centre)
    {
        foreach(var foot in threats)
            if(DistanceSquared(foot,centre)<54*54)return true;
        return false;
    }

    internal bool Lane(Vector3 a,Vector3 b,float height,float radius)
    {
        if(!float.IsFinite(a.LengthSquared()+b.LengthSquared()+radius+height)||height<=0||radius<0)return false;
        float d=Distance(a,b);
        var turn=d>.0001f?(b-a)/d:Zero;
        var width=new Vector3(radius,0,radius);
        var top=UnitY*height;
        float end=d+.0001f;
        foreach(var block in bodies)
        {
            if(Cabin.Box(a,turn,block.Low-width-top,block.High+width,0,end)<end)
                return false;
        }
        return true;
    }

    // Screen friendlies, other squads, vehicles and every known structure
    // on either side. Only the nominated squad is one damage recipient.
    internal bool RailLane(Battery.Ray beam,float distance,int recipient)
    {
        if(!(distance>.01f&&distance<=Battery.CommandReach)||
           !float.IsFinite(beam.Origin.LengthSquared()+beam.Axis.LengthSquared())||
           Abs(beam.Axis.LengthSquared()-1)>.0002f)return false;
        foreach(var b in bodies)
        {
            if(recipient>0&&b.Entity==recipient)continue;
            if(Cabin.Box(beam.Origin,beam.Axis,b.Low,b.High,.035f,distance)<distance)return false;
        }
        return true;
    }

    internal bool Allows(in Discharge shot,float reach,bool localGunner)
    {
        if(!(reach>.05f&&shot.Radius>=0)||Abs(shot.Axis.LengthSquared()-1)>.0002f||
           !float.IsFinite(shot.Origin.LengthSquared()+shot.Axis.LengthSquared()+shot.Radius+reach))return false;
        var point=shot.Origin+shot.Axis*reach;
        foreach(var b in bodies)
        {
            if(localGunner&&b.Enemy&&b.Member)continue;
            if(Cabin.Box(shot.Origin,shot.Axis,b.Low,b.High,.085f,reach)<reach||
               shot.Radius>0&&DistanceSquared(point,Clamp(point,b.Low,b.High))<shot.Radius*shot.Radius)
            {
                Denials++;
                return false;
            }
        }
        return true;
    }
}
