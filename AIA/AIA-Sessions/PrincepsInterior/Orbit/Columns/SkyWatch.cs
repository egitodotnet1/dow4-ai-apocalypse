using System;
using System.IO;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// The gunner accepts only a currently visible armoured contact. A passenger
// transport, its boarding area and the rider are never expendable shortcuts.
internal sealed class SkyWatch : IShotLane
{
    internal const int Full=290;
    internal const float CoreRadius=.032f;
    internal const int Mark=100;
    internal readonly Deffkopta Ship=new();
    internal readonly ScoutRoute Route;
    internal int Index=>(int)Route;
    internal int Actor=>-3-Index;
    internal long Key=>-((long)Down*8+3+4*Index);
    internal Dock Apron=>Route==ScoutRoute.Inner?ScoutPatrol.InnerHome:Deffkopta.Home;
    SkyWatch Wing=>Field.Scouts[1-Index];
    internal readonly MachineHull Body;
    internal ScoutPatrol Patrol {get;private set;}
    internal readonly ShotWorld Gate;
    readonly Encounters Field;
    readonly Front battle;
    readonly Traffic Zone;
    readonly IScoutPost Post;
    Vector3 previous;
    float relief,clock;
    internal bool Alive=>Health>0;
    internal int Health {get;private set;}
    internal Action<int,Part> Reaction {get;set;}
    // Credited at the one point where damage is actually deducted. An
    // observer of the kill or a friendly aircraft cannot claim that hit.
    internal int Strikes,PilotHits,PilotDamage,TotalDamage,PilotKills;
    internal long PilotLife,LastLoss;
    internal bool PilotDefeat=>LastLoss!=0&&LastLoss==PilotLife&&PilotDamage>0;
    internal int Replacements {get;private set;}
    internal int Fired {get;private set;}
    internal int Damage {get;private set;}
    internal int Down {get;private set;}
    internal int Blocks {get;private set;}
    internal int CityBlocks=>Zone.Contacts;
    internal Vector3 LastTouched=>Zone.Last;
    internal int WingBlocks,ShuttleBlocks;
    internal int Ready {get;private set;}
    internal int Seen {get;private set;}
    internal int Sheltered {get;private set;}
    internal float Nearest {get;private set;}=float.MaxValue;
    internal bool Armed {get;set;}=true;

    internal SkyWatch(Encounters field,IScoutPost post,Stream raw,ScoutRoute route=ScoutRoute.Outer)
    {
        Field=field;
        Route=route;
        service=route==ScoutRoute.Outer?13:26;
        battle=Field.Group.Battle;
        Post=post;
        Body=new MachineHull(ImpactSkin.FromKit(Machine.Deffkopta,raw));
        Zone=new Traffic(battle.City,battle.Apron.Ground){Other=Clearance,Weapon=Deliver};
        Gate=new ShotWorld(Zone,this,FireCaps.Standard);
        previous=battle.City.Route.Root.Position;
        Field.Register(this);
    }

    internal void Clear()
    {
        Field.Remove(this);
        Body.Clear();
        Health=0;
    }

    float Clearance(Vector3 p,Vector3 dir,float limit,float r)
    {
        float a=Front.Separation(battle.West.Ship.Air,p,dir,limit,r);
        a=Front.Separation(battle.East.Ship.Air,p,dir,a,r);
        if(a<limit-.001f)ShuttleBlocks++;
        float b=Wing?.Alive==true&&a>0?Wing.Body.Reach(p,dir,a,r,false,out _):a;
        b=Field.FighterStop(p,dir,b,r,false);
        if(b<a-.001f)WingBlocks++;
        return b;
    }

    bool SafePad()
    {
        var p=Apron.Feet;
        // A vertical capsule needs a hemisphere at both ends. Keep the full
        // eight-metre radius between the skid plane and the rotor ceiling.
        var basePoint=p-UnitY*8;
        bool Room(MachineHull hull)=>hull.Allows(basePoint,basePoint,26,8);
        if(!Room(Field.Imperial)||!Room(Field.Green)||!Room(Field.Shuttle)||!Room(Field.Lifter))return false;
        if(Wing?.Alive==true&&!Room(Wing.Body))return false;
        if(Field.Foot is {Dead:false} foot&&DistanceSquared(p,foot.Feet)<12*12)return false;
        return Post.HomeClear(p);
    }

    internal float ColumnWait {get;private set;}
    internal int Yields {get;private set;}
    bool waitingOnWing;
    // The upper scout crosses the other scout's 202 m cruise lane during
    // takeoff and descent. The pads are separate, but their approaches
    // can cross well above a clear apron. Give the through flight priority.
    static bool Crosses(Vector3 p,Vector3 goal,Vector3 pad)
    {
        Vector2 offset=new(p.X-pad.X,p.Z-pad.Z);
        Vector2 lane=new(goal.X-p.X,goal.Z-p.Z);
        float alpha=Math.Clamp(-Vector2.Dot(offset,lane)/Max(.01f,lane.LengthSquared()),0,1);
        return (offset+alpha*lane).LengthSquared()<32*32;
    }

    bool ReserveColumn()
    {
        if(Route!=ScoutRoute.Outer||Wing?.Alive!=true||Wing.Ship.State.Landed)return true;
        var pad=Apron.Feet;
        var own=Ship.State;
        // Once committed, finish the descent. Redirecting a low ship to the
        // holding area below cruise would start a second crossing.
        if(!own.Landed&&(Patrol.Phase==PatrolPhase.Land||
            DistanceSquared(new Vector3(own.Feet.X,pad.Y,own.Feet.Z),pad)>190*190))return true;
        var wing=Wing.Ship.State;
        Vector3 at=wing.Feet;
        float horizon=own.Landed?7.15f:5.1f;
        float limit=76*horizon+35;
        if(DistanceSquared(new Vector3(at.X,pad.Y,at.Z),pad)>limit*limit)return true;
        if(Crosses(at,at+wing.Velocity*horizon,pad))return false;
        if(Wing.returning||Wing.clock+horizon>=140||Wing.Patrol.Phase is PatrolPhase.Return or PatrolPhase.Hold)
        {
            var to=Wing.Apron.Feet;
            if(Wing.Patrol.Holding)to+=UnitZ*137;
            if(Crosses(at,to,pad))return false;
        }
        if(Wing.Patrol.Phase==PatrolPhase.Climb)
            return !Crosses(at,battle.City.Route.Root.Position,pad);
        return true;
    }

    bool Start()
    {
        if(!SafePad())return false;
        var home=Apron;
        Ship.Reset(new(home.Feet,home.Rotation,Zero,true));
        Patrol=new ScoutPatrol(Ship,Gate,Route);
        Health=Full;
        if(Down>0)Replacements++;
        clock=0;
        return true;
    }

    // Delayed relaunches wait at the actual pad until the whole lane is clear.
    // A late arrival earns the same service time as an early one.
    bool returning;
    float service=13;
    internal void Tick(float dt,bool launch)
    {
        if(!(dt>0)||!float.IsFinite(dt)||battle.Match.Result!=Outcome.Open)return;
        var centre=battle.City.Route.Root.Position;
        var drift=(centre-previous)/dt;
        previous=centre;
        if(!Alive)
        {
            if(relief>0){relief-=dt;return;}
            if(!Start()){relief=.5f;return;}
        }
        if(Patrol.AtHome)
        {
            if(returning){returning=false;service=19;clock=0;}
            service=Max(0,service-dt);
        }
        else if(!launch||(clock+=dt)>=140)returning=true;
        bool active=launch&&!returning&&service<=0;
        var track=active?Observe():null;
        int weapon=0;
        if(track is MarkedTarget mark)
        {
            Seen++;
            if(Ship.Rockets>0&&(DistanceSquared(mark.Point,Ship.Nose)>311*311||Patrol.Passes%3==2))
                weapon=1;
        }
        bool checkHome=Patrol.AtHome||returning||Patrol.Phase is PatrolPhase.Return or PatrolPhase.Hold or PatrolPhase.Land;
        bool admitted=!checkHome||ReserveColumn();
        if(!admitted)
        {
            if(!waitingOnWing)Yields++;
            ColumnWait+=dt;
        }
        waitingOnWing=!admitted;
        Patrol.Tick(dt,centre,drift,active,checkHome&&admitted&&SafePad(),track,weapon);
        if(Ship.Blocked)Blocks++;
        var pose=Ship.State;
        var motion=Post.Animate(dt,Ship);
        Body.Set(pose,0,0,motion);
        Nearest=Min(Nearest,Min(Distance(pose.Feet,battle.West.Ship.Air.Feet),
                              Distance(pose.Feet,battle.East.Ship.Air.Feet)));
    }

    bool Open=>Armed&&Alive&&Field.Combat&&battle.Match.Result==Outcome.Open;
    internal Vector3 Core=>Ship.State.Feet+Transform(new Vector3(0,1.70f,1.12f),Ship.State.Rotation);

    MarkedTarget? Observe()
    {
        var foe=Field.Group.West;
        if(!Open||!foe.Active||foe.Tank.State.Feet.X< -790||Ship.State.Landed)return null;
        var point=Encounters.AimAt(foe);
        var v=point-Ship.Nose;
        float distance=v.Length();
        if(!(distance>6&&distance<417))return null;
        var axis=v/distance;
        float d=Field.Shield(Ship.Nose,axis,distance,CoreRadius);
        if(d<distance-.001f||Field.Green.Reach(Ship.Nose,axis,d,CoreRadius,true,out _)<d-.001f)
            return null;
        return new(Mark,point,foe.Tank.State.Velocity);
    }

    // Very first obstruction, including visible native models via the post.
    bool Trace(in Discharge shot,float reach,out Part part,out float d)
    {
        part=Part.None;
        d=0;
        if(!Open||Gate.Manual||!Gate.Open||Gate.Target?.Key!=Mark||shot.Weapon is <0 or >1||
           reach!=FireCaps.Standard.For(shot.Weapon)||Observe()==null)return false;
        var p=shot.Origin;
        var axis=shot.Axis;
        d=Field.Shield(p,axis,reach,CoreRadius);
        if(d<=.05f)return false;
        d=Field.Green.Reach(p,axis,d,CoreRadius,true,out _);
        if(d<=.05f)return false;
        d=Field.Imperial.Reach(p,axis,d,CoreRadius,true,out part);
        if(part==Part.None||d<=6)return false;
        if(Wing?.Alive==true&&!ShotWorld.Clear(shot,d,Wing.Core,9))return false;
        if(!ShotWorld.Clear(shot,d,battle.West.Ship.Air.Feet+UnitY*4,17)||
           !ShotWorld.Clear(shot,d,battle.East.Ship.Air.Feet+UnitY*4,17))return false;
        var ally=Field.Group.East;
        if(ally.Active&&!ShotWorld.Clear(shot,d,Encounters.AimAt(ally),12))return false;
        if(Field.Foot is {Riding:false,Dead:false} foot&&
           !ShotWorld.Clear(shot,d,foot.Feet+UnitY*(foot.Man.Height*.5f),1.08f))return false;
        if(Field.FighterStop(p,axis,d,CoreRadius,true)<d)return false;
        return Field.ClearDrops(in shot,d)&&Post.Allow(in shot,d);
    }

    public bool Allow(in Discharge shot,float reach)
    {
        bool clear=Trace(in shot,reach,out _,out _);
        if(clear)Ready++;
        else Sheltered++;
        return clear;
    }

    void Deliver(Discharge shot)
    {
        if(!Trace(in shot,Gate.Caps.For(shot.Weapon),out var part,out var d))return;
        var foe=Field.Group.West;
        int harm=foe.Wound((int)Round(shot.Damage));
        if(harm<=0)return;
        Fired++;
        Damage+=harm;
        Post.Impact(new ShellStrike(Actor,shot,shot.Origin+shot.Axis*d,part,harm,!foe.Active,d));
    }

    // A cockpit or crew observer can look out of their own vehicle. All other
    // transports, ground machines and the Titan still occlude the line.
    internal bool GuardSight(Vector3 from,bool tank=false,bool aboard=false)
    {
        if(!Alive||battle.Match.Result!=Outcome.Open)return false;
        var to=Core-from;
        float distance=to.Length();
        if(!(distance>.05f&&distance<=420))return false;
        var axis=to/distance;
        var ground=Field.Group.Terrain;
        float d=ground.Walls.Trace(from,axis,distance,.03f);
        d=ground.Earth.Trace(from,axis,d,.03f);
        d=battle.West.World.Cast(from,axis,d,.03f);
        if(d<=0)return false;
        if(!tank)d=Field.Imperial.Reach(from,axis,d,.03f,true,out _);
        if(d>0&&!aboard)d=Field.Shuttle.Reach(from,axis,d,.03f,true,out _);
        if(d>0)d=Field.Lifter.Reach(from,axis,d,.03f,true,out _);
        if(d>0)d=Field.Green.Reach(from,axis,d,.03f,true,out _);
        if(d>0&&Wing?.Alive==true)d=Wing.Body.Reach(from,axis,d,.03f,true,out _);
        if(d>0)d=Field.FighterStop(from,axis,d,.03f,true);
        return d>=distance-.001f;
    }

    internal bool Located()
    {
        if(Field.AirCover?.Reported(Index+2)==true||Field.Fighter?.Spotted(this)==true)return true;
        var unit=Field.Group.West;
        if(unit.Active&&GuardSight(Encounters.AimAt(unit)+UnitY*2.7f,true))return true;
        var aircraft=battle.West.Ship.Air;
        if(GuardSight(aircraft.Feet+Transform(Cabin.PilotEye,aircraft.Rotation),false,true))return true;
        var foot=Field.Foot;
        return foot!=null&&!foot.Dead&&!foot.Riding&&!foot.Inside&&
               GuardSight(foot.Feet+UnitY*(foot.Man.Height*.91f));
    }

    internal float Contact(Vector3 p,Vector3 axis,float stop,float radius,out Part where)
    {
        where=Part.None;
        if(!Alive||stop<=0||!Located())return stop;
        return Body.Reach(p,axis,stop,radius,true,out where);
    }

    // The caller has already truncated travel at the first eligible contact.
    internal int Hit(int damage,Part where,bool pilot=false)
    {
        if(!Alive||where==Part.None||damage<=0||battle.Match.Result!=Outcome.Open)return 0;
        int loss=Math.Min(Health,damage);
        long life=Key;
        if(pilot)
        {
            if(PilotLife!=life)
            {
                PilotLife=life;
                PilotHits=PilotDamage=0;
            }
            PilotDamage+=loss;
            PilotHits++;
        }
        Strikes++;
        TotalDamage+=loss;
        Health-=loss;
        if(Health==0)
        {
            if(pilot)PilotKills++;
            LastLoss=life;
            Down++;
            battle.Match.Loss(-1,2);
            Body.Clear();
            relief=45;
            returning=false;
            service=8;
        }
        Reaction?.Invoke(loss,where);
        return loss;
    }
}

internal interface IScoutPost
{
    bool HomeClear(Vector3 feet);
    bool Allow(in Discharge shot,float reach);
    RotorMotion Animate(float dt,Deffkopta ship);
    void Impact(ShellStrike hit);
}
