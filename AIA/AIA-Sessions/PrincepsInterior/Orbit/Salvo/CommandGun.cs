using System;
using System.Collections.Generic;
using System.Numerics;
using Princeps.Transit;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// The combat host alone reads live teams and causes damage. Scans are only
// nominations. A retained contact is read again before the trigger and at impact.
internal interface IRailField
{
    void Candidates(int team,List<RailTarget> list);
    bool Observe(int team,in RailTarget old,out RailTarget fresh);
    bool Clear(int team,in RailTarget contact,in Battery.Ray ray,float distance,bool release);
    void Fire(in RailShot release);
    void Impact(in RailShot release);
}

internal sealed class CommandGun
{
    internal readonly Battery Arm;
    internal readonly RailControl Order=new();
    readonly District city;
    readonly List<RailTarget> pool=new(64);
    RailShot travel;
    double nextSearch;
    int lastTeam;
    internal int Offered,Blocked,Checked,Reached;
    internal float PeakStroke,PeakError;
    internal bool InFlight=>travel.Number!=0;
    internal RailShot Last {get;private set;}

    internal CommandGun(District field)
    {
        city=field;
        Arm=new Battery(city,true);
        if(Battery.CommandReach!=RailControl.Far||Battery.Near!=RailControl.Near||
           Battery.CommandCycle!=RailControl.Period||Battery.Speed!=RailControl.Speed)
            throw new InvalidOperationException("Command battery calibration");
    }

    internal static int Vote(ControlPoint point)=>
        point.Power?0:point.Safe(1)?1:point.Safe(-1)?-1:0;

    internal static RailSites Sites(Contest match)
    {
        if(match==null||match.Result!=Outcome.Open)return default;
        var points=match.Sites;
        return new(Vote(points[0]),Vote(points[1]),Vote(points[2]),Vote(points[3]));
    }

    static bool Same(in RailTarget a,in RailTarget b)=>
        a.Key!=0&&a.Key==b.Key&&a.Side==b.Side&&a.Kind==b.Kind&&b.Approved;

    bool Candidate(IRailField world,in RailTarget contact)
    {
        if(contact.Key==0||contact.Side!=-Order.Owner||!contact.Approved||
           !Arm.Solve(contact.Point,out _))return false;
        var delta=contact.Point-Arm.Bore.Origin;
        float length=delta.Length();
        if(!(length>=RailControl.Near&&length<=RailControl.Far))return false;
        var ray=new Battery.Ray(Arm.Bore.Origin,delta/length);
        if(Dot(ray.Axis,Arm.Bore.Axis)<MathF.Cos(RailControl.HalfAngle*Battery.Rad))return false;
        if(!world.Clear(Order.Owner,contact,ray,length,false)){Blocked++;return false;}
        Offered++;
        return Order.Offer(contact);
    }

    void Acquire(IRailField world)
    {
        var current=Order.Selected;
        if(current.Key!=0&&world.Observe(Order.Owner,current,out var fresh)&&
           Same(current,fresh)&&Candidate(world,fresh))return;
        if(current.Key==0&&city.Clock<nextSearch&&lastTeam==Order.Owner)return;
        nextSearch=city.Clock+.233;
        pool.Clear();
        world.Candidates(Order.Owner,pool);
        foreach(var contact in pool)Candidate(world,contact);
    }

    void Release(IRailField world,Contest match)
    {
        var target=Order.Selected;
        var ray=Arm.Bore;
        if(!Arm.Aligned(target.Point))return;
        Checked++;
        bool valid=world.Observe(Order.Owner,target,out var now)&&Same(target,now)&&
                   Arm.Aligned(now.Point)&&
                   world.Clear(Order.Owner,now,ray,Distance(ray.Origin,now.Point),true);
        if(!Order.Commit(Sites(match),now,ray.Origin,ray.Axis,valid,out var shot))
        {
            Blocked++;
            return;
        }
        Arm.Commit(now.Point);
        PeakError=Math.Max(PeakError,ray.Error(now.Point));
        Last=travel=shot;
        world.Fire(shot);
    }

    // Resolve only after the current poses and the four floor occupations have
    // advanced. The clock is the ship's independent monotone simulation time.
    internal void Step(float dt,Contest match,IRailField world)
    {
        if(!(dt>0)||!float.IsFinite(dt))return;
        var sites=Sites(match);
        bool play=world!=null&&match?.Result==Outcome.Open;
        if(InFlight&&(!play||city.Clock-travel.Time>=travel.FlightTime))
        {
            var shot=travel;
            travel=default;
            if(play){Reached++;world.Impact(shot);}
        }
        // Keep the previous joint angles, but transform them to this stride.
        Arm.Drive(null,0);
        Order.Begin(city.Clock,sites,Arm.Bore.Origin,Arm.Bore.Axis,play);
        if(Order.Owner!=0)Acquire(world);
        lastTeam=Order.Owner;
        bool steer=Order.Select(out var selected);
        Arm.Drive(steer&&Arm.Solve(selected.Point,out var goal)?goal:null,dt);
        city.Frame.Update(city.Route.Model,city.Route.Root,city.Hull);
        PeakStroke=Math.Max(PeakStroke,Arm.Stroke);
        if(steer&&Order.Due&&!InFlight&&Arm.Ready)Release(world,match);
        city.Route.Kick=Arm.Age<.94f?-.025f*MathF.Sin(10.19f*Arm.Age)*MathF.Exp(-4.8f*Arm.Age):0;
    }
}
