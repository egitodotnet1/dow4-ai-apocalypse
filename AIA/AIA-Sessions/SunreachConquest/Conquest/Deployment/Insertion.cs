using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

internal enum PassPhase { Off,Inbound,Lower,Station,Recover,Climb }

internal sealed partial class Airlift
{
    // One section already in the manifest. One open hatch per airframe and
    // always at least one soldier left to take the ramp on an assault flight.
    internal bool Insert;
    internal PassPhase Pass {get;private set;}
    internal DropRun Plan {get;private set;}
    internal int Invitations,Departed,Withdrawn,Aborted;
    internal int MissedWindows,Stowed,Refusals;
    internal float AtHatch,MaxWait,TopExit;
    internal bool AtDoor=>staging!=null;
    internal bool Deploying=>Pass!=PassPhase.Off;
    internal Func<Marine,Vector3,Vector3,bool> CabinLane {get;set;}
    internal Action<string,Airlift,Marine> Advise {get;set;}
    int serial;
    double clock;
    float stationAge,waitForWing,heldDoor;
    Dock station,goal,deck;
    bool sampled;
    Passenger staging;
    int packId;
    Vector3 step;
    bool outside;

    internal void DropFrame(Vector3 at,Quaternion turn,float dt)
    {
        deck=new Dock(at,turn,default);
        if(Plan==null)return;
        Dock FrameAt(Vector3 local,Dock prior)
        {
            var p=at+Transform(local,turn);
            return new(p,turn,sampled&&dt>0?(p-prior.Feet)/dt:Zero);
        }
        station=FrameAt(Plan.Station,station);
        goal=FrameAt(Plan.Local,goal);
        sampled=true;
    }

    void PlanDrop(bool ordinary)
    {
        if(InAir!=null||staging!=null)return;
        Plan=null;
        Pass=PassPhase.Off;
        if(!Insert||!ordinary||Count<3||Recovering||Ship.Manual||
           Ship.Refitting||Trips%2==1)return;
        Span<long> invited=stackalloc long[2];
        int n=0;
        // Nearest people on the hatch side first. They never have to
        // cross an occupied row to reach the centre of the opening.
        for(int j=0;j<3&&n<2;j++)
        {
            int seat=(j==0?2:j==1?4:0)+(Guard?0:1);
            var p=Seats[seat];
            if(!p.Present||p.Member!=0||p.Unit.Player)continue;
            invited[n++]=p.Unit.NextLife;
        }
        if(n==0)return;
        Plan=new DropRun(Side,(long)Side*(++serial),invited[..n]);
        Invitations+=n;
        Pass=PassPhase.Inbound;
        sampled=false;
        stationAge=waitForWing=heldDoor=0;
    }

    bool Crossing()
    {
        var lower=Ship.LowerLane;
        if(lower==null||lower.Air.Landed||lower.Air.Feet.Y<160)return false;
        var delta=lower.Air.Feet-station.Feet;
        delta.Y=0;
        var v=lower.Air.Velocity-station.Velocity;
        v.Y=0;
        float t=Math.Clamp(-Dot(delta,v)/Max(.01f,v.LengthSquared()),0,3);
        return (delta+t*v).LengthSquared()<53*53;
    }

    void Cancel()
    {
        if(Plan==null||Plan.Closed)return;
        Withdrawn+=Plan.Pending;
        Plan.Abort();
        Aborted++;
        if(Pass!=PassPhase.Inbound)Pass=PassPhase.Recover;
        else Pass=PassPhase.Off;
        Advise?.Invoke("withdraw",this,staging?.Unit);
    }

    // Issued before the one physical aircraft tick. No seat, door or
    // flight interpolation can replace a survey of actual position.
    bool InsertionOrder(float dt)
    {
        clock+=dt;
        if(Plan==null||Pass==PassPhase.Off)return false;
        if(Ship.Manual||(!Ship.ToCity&&Ship.Phase==Voyage.Transit)||Ship.Refitting||!Insert||
           Field.Match.Result!=Outcome.Open)Cancel();
        if(Ship.Manual||Ship.Phase!=Voyage.Transit||!Ship.ToCity)
            return staging!=null;
        if(!sampled||Pass==PassPhase.Off)return false;
        float cruise=Ship.CruiseHeight;
        var v=Ship.Air.Velocity-station.Velocity;
        v.Y=0;
        var d=Ship.Air.Feet-station.Feet;
        d.Y=0;
        if(Pass==PassPhase.Inbound&&d.LengthSquared()<6.25f&&v.LengthSquared()<9)
        {
            if(!Crossing())Pass=PassPhase.Lower;
            else if((waitForWing+=dt)>7){Cancel();return false;}
        }
        if(Pass==PassPhase.Lower&&Abs(Ship.Air.Feet.Y-station.Feet.Y)<3)
        {
            Pass=PassPhase.Station;
            Advise?.Invoke("hover",this,null);
        }
        if(Pass==PassPhase.Station)
        {
            stationAge+=dt;
            MaxWait=Max(MaxWait,stationAge);
            if(stationAge>24)Cancel();
            else if(Plan.Pending==0&&Plan.Busy==0)Pass=PassPhase.Recover;
        }
        if(Pass==PassPhase.Recover&&staging==null&&InAir==null)Pass=PassPhase.Climb;
        if(Pass==PassPhase.Climb&&Ship.Air.Feet.Y>=cruise-2.2f)
        {
            Pass=PassPhase.Off;
            Advise?.Invoke("rejoin",this,null);
            return false;
        }
        float height=Pass is PassPhase.Inbound or PassPhase.Climb?cruise:station.Feet.Y;
        if(Pass==PassPhase.Climb&&Ship.Air.Feet.Y<189&&Crossing())height=Max(station.Feet.Y,183);
        Ship.StationOrder=DropRun.Approach(station,height,Ship.Hold.Stowed);
        return staging!=null||Pass is PassPhase.Lower or PassPhase.Station;
    }

    void InsertionStep(float dt,Journey rider)
    {
        if(Plan==null)return;
        if(InAir!=null)Fall(dt);
        if(Pass==PassPhase.Off&&staging==null)return;
        if(staging!=null&&(Plan.Closed||Pass!=PassPhase.Station))
        {
            BackToSeat(dt,rider);
            return;
        }
        if(Pass!=PassPhase.Station)return;
        bool ready=Plan.Sample(clock,Ship.Air,station,Ship.Hold.Doors,
            Ship.Hold.Stowed&&!Ship.Manual&&!Ship.Refitting&&Ship.ToCity&&
            (rider==null||!rider.Inside||!rider.InHatch)&&Field.Match.Result==Outcome.Open);
        if(!ready)
        {
            if(staging!=null)
            {
                staging.Speed=0;
                MissedWindows++;
                if((heldDoor+=dt)>1.1f)Cancel();
            }
            return;
        }
        heldDoor=0;
        if(staging==null&&!NextAtHatch())return;
        Stage(dt,rider);
    }

    bool NextAtHatch()
    {
        foreach(int row in hatchRows)
        {
            var seat=Seats[row+(Guard?0:1)];
            if(!seat.Present||!seat.Arrived||seat.Member!=0||seat.Unit.Alive||
               !Plan.Invited(seat.Unit.NextLife))continue;
            int pack=3-seat.Row/2;
            if(Guard&&!Ship.Hold.Has(pack))continue;
            if(!Field.DropZone(seat.Unit,Plan.Local,1.38f))return false;
            staging=seat;
            packId=pack;
            outside=false;
            Advise?.Invoke("moving",this,seat.Unit);
            return true;
        }
        Cancel();
        return false;
    }
    static readonly int[] hatchRows={2,4,0};

    bool StageStep(Vector3 target,float dt,Journey rider,bool rush=false)
    {
        var p=staging;
        var diff=target-p.Feet;
        if(diff.LengthSquared()<.000001f)return true;
        var wanted=Atan2(diff.X,diff.Z);
        p.Angle+=Math.Clamp(IEEERemainder(wanted-p.Angle,2*PI),-dt*8,dt*8);
        float limit=rush?5.57f:3.65f;
        float length=diff.Length();
        float speed=Min(limit,p.Speed+dt*18);
        if(!rush)speed=Min(speed,Sqrt(28*length));
        float dist=Min(length,dt*speed);
        var next=p.Feet+diff*(dist/length);
        if(!Free(p,next,rider)||Guard&&!Ship.Hold.Room(next,p.Unit.Radius,p.Unit.Height)||
           CabinLane?.Invoke(p.Unit,p.Feet,next)==false)
        {
            p.Speed=0;
            Refusals++;
            return false;
        }
        step=(next-p.Feet)/dt;
        p.Speed=speed;
        p.Stride+=dist;
        p.Feet=next;
        MaxStep=Max(dist,MaxStep);
        return length<=dist+.0001f;
    }

    void BackToSeat(float dt,Journey rider)
    {
        var target=Seat(staging.Row);
        if(outside)
        {
            target.Z=0;
            if(StageStep(target,dt,rider))outside=false;
        }
        else if(StageStep(target,dt,rider))
        {
            staging.Speed=0;
            staging=null;
            Stowed++;
        }
    }

    void Stage(float dt,Journey rider)
    {
        var p=staging;
        var soldier=p.Unit;
        AtHatch+=dt;
        if(!outside)
        {
            var seam=Seat(p.Row);
            seam.Z=0;
            if(StageStep(seam,dt,rider)){outside=true;p.Speed=0;}
            return;
        }
        // Use a full measured step across the lip, not the residual
        // distance to a waypoint which can reduce the final speed to zero.
        if(!Field.DropZone(soldier,Plan.Local,1.20f)){Cancel();return;}
        var end=Plan.Exit+Normalize(Plan.Jog)*.44f;
        StageStep(end,dt,rider,true);
        if(p.Feet.X*Plan.Hatch<Plan.Lip)return;
        var item=new Jumper(soldier.NextLife,Plan.Section,Side,p.Feet,step,!soldier.Alive&&
            soldier.Ready<=Field.Time&&p.Member==0&&p.Arrived,!Guard||Ship.Hold.Has(packId));
        if(!Plan.Release(clock,item,true,out flight))
        {
            Cancel();
            return;
        }
        if(Guard&&!Ship.Hold.Take(packId))throw new InvalidOperationException("Pack changed during a jump");
        TopExit=Max(TopExit,Distance(Ship.Out(p.Feet),flight.Origin));
        InAir=soldier;
        LaunchPose();
        previousFoot=Helipad.In(deck,flight.Origin);
        Departed++;
        p.Unit=null;p.Speed=0;p.Member=0;
        Count--;
        staging=null;
        Advise?.Invoke("released",this,soldier);
    }
}
