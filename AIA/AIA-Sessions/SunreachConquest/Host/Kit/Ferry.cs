using System;
using System.Numerics;
using Princeps.Sunreach;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

internal enum Voyage { Boarding, Sealing, Rise, Transit, Opening, Unload, Pilot }

// One physical airframe, including during the approach, pause at the berth and empty return.
// Neither the passenger nor the driver creates a second transport.
internal sealed partial class Ferry
{
    internal Command? StationOrder;
    internal readonly PilotLanding Panel=new();
    internal readonly Cabin Hold;
    internal readonly Helipad Berth;
    internal readonly Dock Home;
    internal readonly Valkyrie Ship;
    internal readonly IFlight Model;
    internal Voyage Phase {get;private set;}=Voyage.Boarding;
    internal bool High {get;private set;}
    internal bool ToCity {get;private set;}=true;
    internal bool Manual=>Phase==Voyage.Pilot;
    internal Aircraft Air=>Model.State;
    internal Dock Frame=>new(Air.Feet,Air.Rotation,Air.Velocity);
    internal bool Boardable=>Air.Landed&&Hold.Passage;
    internal int Arrivals {get;private set;}
    internal int Returns {get;private set;}
    internal float Left {get;private set;}
    internal bool Called {get;private set;}
    internal float LastFlight {get;private set;}
    internal float LastGap {get;private set;}
    internal float Elapsed {get;private set;}
    internal float Dwell {get;private set;}
    internal float Idle {get;private set;}
    internal const float Clearance=228;
    // The two berths rotate around the tower. On westbound headings the
    // home approach to one berth can cross the other berth from upwind.
    // Cruise on separate levels, leaving a third level for the high patrol.
    internal readonly float CruiseHeight;
    float takeoff;
    bool manualDeparture;
    Dock park;
    bool remote;

    internal Ferry(float[] keys,int side=1,IFlight hull=null)
    {
        CruiseHeight=side>0?Clearance:252;
        Hold=new Cabin(keys,side==1&&(hull==null||hull is Valkyrie));
        Berth=new Helipad(side);
        Home=side==1?Valkyrie.Home:new(new(1095,13.5f,-47.5f),Quaternion.CreateFromAxisAngle(UnitY,-PI/2),Zero);
        Model=hull??new Valkyrie();
        Ship=Model as Valkyrie;
        Model.Reset(new(Home.Feet,Home.Rotation,Zero,true));
        park=Home;
    }

    internal static bool Near(Vector3 a,Vector3 b,float distance)=>DistanceSquared(a,b)<distance*distance;
    internal bool IntersectsEntry(Vector3 local,float radius=.4f)=>
        Boardable&&Abs(local.X)<Cabin.Inside-radius&&Abs(local.Y)<.38f&&
        local.Z>=Cabin.Toe-.12f&&local.Z<=Cabin.Toe+1.06f;

    // The lower lane crosses the moving Ork pad on some Titan headings.
    // Do not enter that level on a vertical leg until the crossing is clear.
    // Higher traffic waits above on final or below while climbing. The
    // physical bidirectional sweep remains authoritative on every tick.
    internal Ferry LowerLane;
    internal float Waiting {get;private set;}

    bool VerticalConflict()
    {
        var other=LowerLane;
        if(other==null||other.Air.Landed||other.Air.Feet.Y<159)return false;
        var pad=Berth.Now;
        var here=other.Air.Feet-pad.Feet;
        here.Y=0;
        float range=here.LengthSquared();
        if(range>334*334)return false;
        if(range<48*48)return true;
        // Normal routes aim at a moving berth or fixed home. In manual
        // flight consider velocity only and never modify the user's input.
        var v=other.Air.Velocity-pad.Velocity;
        v.Y=0;
        Vector3 line;
        if(other.Manual)line=v*3;
        else
        {
            var end=other.ToCity?other.Berth.Now:other.Home;
            line=end.Feet-other.Air.Feet;
            line.Y=0;
            if(range<62*62&&Dot(here,v)<-5)return true;
        }
        float t=Math.Clamp(-Dot(here,line)/Max(.01f,line.LengthSquared()),0,1);
        return (here+t*line).LengthSquared()<62*62;
    }

    static float FlatRangeSquared(Vector3 a,Vector3 b)
    {
        var diff=a-b;
        return diff.X*diff.X+diff.Z*diff.Z;
    }

    void Sequence(ref Orders task,ref float height,float dt)
    {
        if(LowerLane==null)return;
        bool rising=Phase==Voyage.Rise&&High&&Air.Feet.Y<192;
        bool descending=Phase==Voyage.Transit&&ToCity&&Air.Feet.Y>=CruiseHeight-1.5f&&
            FlatRangeSquared(Air.Feet,Berth.Now.Feet)<24*24;
        if(!(rising||descending)||!VerticalConflict())return;
        if(rising)height=183;
        else task=Orders.Approach;
        Waiting+=dt;
    }

    internal void Call()=>Called=true;

    internal void Pilot(bool manual)
    {
        if(manual==Manual)return;
        Panel.Release();
        manualDeparture=false;
        Dwell=0;
        if(manual)
        {
            Phase=Voyage.Pilot;
            ToCity=!High;
        }
        else if(!Air.Landed)
        {
            // A pilot can let go just after the gear lifts. Turn for home
            // only after clearing the moving shoulder and the other lane.
            var pad=Berth.Now.Feet;
            bool clearing=High && !ToCity && Air.Feet.Y<pad.Y+44 &&
                          FlatRangeSquared(Air.Feet,pad)<14*14;
            Phase=clearing?Voyage.Rise:Voyage.Transit;
        }
        else Phase=Voyage.Opening;
    }

    void Docked()
    {
        LastGap=Distance(Air.Feet,ToCity?Berth.Now.Feet:Home.Feet);
        High=ToCity;
        remote=false;
        if(High)Arrivals++;
        else {Returns++;Hold.Refit();}
        Dwell=0;
        Phase=Voyage.Opening;
        LastFlight=Elapsed-takeoff;
    }

    internal void Tick(float dt,IFlightWorld world,int passengers,bool tail,bool hatch,
                       FlightStick controls=default,bool allInside=true,bool returning=false)
    {
        if(!(dt>0)||!float.IsFinite(dt))return;
        dt=Min(.12f,dt);
        Elapsed+=dt;
        Service(dt,ref controls);
        Idle=passengers>0?0:Idle+dt;
        Dwell+=dt;
        if(Phase==Voyage.Boarding)
        {
            if(passengers==0&&!Called)Dwell=0;
            if(!allInside||tail||Refitting)Dwell=0;
            Left=Max(0,5.4f-Dwell);
            if(Left<=0)
            {
                Phase=Voyage.Sealing;
                ToCity=true;
                Called=false;
            }
        }
        if(Phase==Voyage.Unload)
        {
            if(!allInside||tail)Dwell=0;
            Left=Max(0,(passengers>0&&!returning?22:5)-Dwell);
            if(Left<=0)
            {
                Phase=Voyage.Sealing;
                ToCity=false;
                Called=false;
            }
        }
        if(Manual && controls.Lift>.05f)manualDeparture=true;
        bool open=Air.Landed&&(Phase==Voyage.Boarding||Phase==Voyage.Unload||Phase==Voyage.Opening||
                  Manual&&!manualDeparture);
        if(Phase==Voyage.Sealing&&tail)
        {
            Phase=High?Voyage.Unload:Voyage.Boarding;
            open=true;
            Dwell=0;
        }
        Hold.Animate(dt,open,!Air.Landed,tail,hatch);
        if(Phase==Voyage.Opening&&Hold.Passage)
        {
            Dwell=0;
            Phase=High?Voyage.Unload:Voyage.Boarding;
        }
        if(Phase==Voyage.Sealing&&Hold.Stowed&&!tail)
        {
            if(!High&&passengers==0&&!Called&&Dwell<5.4f){Phase=Voyage.Opening;}
            else {Phase=Voyage.Rise;takeoff=Elapsed;}
        }
        if(Phase==Voyage.Rise && Air.Feet.Y>=CruiseHeight-22)Phase=Voyage.Transit;
        Dock ground=remote?park:Home;
        var attached=High?Berth.Now:ground;
        var goal=ToCity?Berth.Now:Home;
        bool touch=Air.Landed;
        var target=Phase switch
        {
            Voyage.Transit=>goal,
            Voyage.Pilot when !touch=>Near(Air.Feet,Berth.Now.Feet,46)?Berth.Now:Home,
            _=>attached
        };
        var task=Phase switch
        {
            Voyage.Pilot=>Orders.Manual, Voyage.Rise=>Orders.Approach,
            Voyage.Transit=>Orders.Land, _=>Orders.Park
        };
        float height=CruiseHeight;
        Sequence(ref task,ref height,dt);
        var move=new Command(task,target,controls,height,Hold.Stowed&&!tail);
        if(Phase==Voyage.Transit&&StationOrder is Command station)
            move=station with {RampClear=Hold.Stowed&&!tail};
        StationOrder=null;
        if(Manual)move=Panel.Apply(this,world,move,dt);
        Model.Tick(dt,move,world);
        if(Manual&&touch&&!Air.Landed)takeoff=Elapsed-dt;
        if(Phase==Voyage.Transit&&Air.Landed&&!touch)Docked();
        if(Manual && !touch && Air.Landed)
        {
            manualDeparture=false;
            High=Near(Air.Feet,Berth.Now.Feet,.6f);
            remote=!High&&!Near(Air.Feet,Home.Feet,.6f);
            if(remote)park=Frame;
            else
            {
                LastGap=Distance(Air.Feet,High?Berth.Now.Feet:Home.Feet);
                LastFlight=Elapsed-takeoff;
                if(High)Arrivals++;
                else {Returns++;Hold.Refit();}
            }
            ToCity=!High;
            Dwell=0;
        }
    }

    internal Vector3 Out(Vector3 local)=>Air.Feet+Transform(local,Air.Rotation);
    internal Vector3 In(Vector3 world)=>Transform(world-Air.Feet,Quaternion.Conjugate(Air.Rotation));
    internal Quaternion EyeTurn(float comfort)
    {
        var level=Quaternion.CreateFromAxisAngle(UnitY,Helipad.Yaw(Air.Rotation)*(PI/180));
        return Quaternion.Slerp(Air.Rotation,level,Math.Clamp(.43f+.51f*comfort,0,1));
    }
}
