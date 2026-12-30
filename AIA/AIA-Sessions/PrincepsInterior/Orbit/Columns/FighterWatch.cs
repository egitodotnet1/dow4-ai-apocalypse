using System;
using System.IO;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// One fighter and one live target per pass. A flight is admitted from
// the west. There is no additional passenger craft or occupied apron.
internal sealed class FighterWatch : IShotLane
{
    internal const int Full=290,Actor=3;
    internal readonly ThunderPatrol Ship;
    internal readonly ShotWorld Gate;
    readonly Encounters field;
    readonly Front front;
    readonly Traffic zone;
    readonly AirDefence.SafeFire check;
    Vector3 prior;
    float wait=21;
    internal int Health {get;private set;}
    internal int Down {get;private set;}
    internal long Key=>-(5L+8L*Down);
    internal bool Present=>Ship.Present&&Health>0;
    internal ThunderHull Body=>Ship.Body;
    internal Vector3 Core=>Ship.Core;
    internal int Shots,Damage,Kills,Denied,Seen,Light,Heavy;
    internal bool Armed=true;
    internal float Closest=float.MaxValue,TopRange;
    internal Action<ShellStrike> Impact;
    internal Action<int,Part> Hurt;
    SkyWatch current;
    int slot;
    const float radius=.032f;

    internal FighterWatch(Encounters field,Stream data,AirDefence.SafeFire permit)
    {
        this.field=field;
        front=field.Group.Battle;
        check=permit??throw new ArgumentNullException(nameof(permit));
        prior=front.City.Route.Root.Position;
        zone=new Traffic(front.City,front.Apron.Ground){Other=Clearance,Weapon=Deliver};
        Gate=new ShotWorld(zone,this,FireCaps.Standard);
        Ship=new ThunderPatrol(Gate,data);
        field.Register(this);
    }

    float Clearance(Vector3 p,Vector3 axis,float stop,float r)
    {
        if(stop<=0)return 0;
        float d=Front.Separation(front.West.Ship.Air,p,axis,stop,r);
        if(d>0)d=Front.Separation(front.East.Ship.Air,p,axis,d,r);
        foreach(var other in field.Scouts)
            if(other?.Alive==true&&d>0)d=other.Body.Reach(p,axis,d,r,false,out _);
        return d;
    }

    // A moving scout is identified by its actual forward fuselage.
    // Re-query the nearest part for the tube, then again on release.
    bool Trace(SkyWatch enemy,Vector3 from,Vector3 axis,float stop,out float distance,out Part part)
    {
        var d=field.Shield(from,axis,stop,radius);
        foreach(var other in field.Scouts)
            if(other!=enemy&&other?.Alive==true&&d>0)d=other.Body.Reach(from,axis,d,radius,true,out _);
        if(d>0)d=field.Imperial.Reach(from,axis,d,radius,true,out _);
        if(d>0)d=field.Green.Reach(from,axis,d,radius,true,out _);
        distance=0;
        part=Part.None;
        if(d<=.01f)return false;
        distance=enemy.Body.Reach(from,axis,d,radius,true,out part);
        return part!=Part.None&&distance>.01f&&distance<d;
    }

    internal bool Spotted(SkyWatch enemy)
    {
        if(!Present||enemy?.Alive!=true||enemy.Ship.State.Landed||front.Match.Result!=Outcome.Open||
           field.Scouts[enemy.Index]!=enemy||DistanceSquared(enemy.Apron.Feet,enemy.Core)<75*75)return false;
        var delta=enemy.Core-Core;
        float r=delta.Length();
        return r>.02f&&r<=420&&Dot(Ship.Axis,delta)>.57f*r&&Trace(enemy,Core,delta/r,r,out _,out _);
    }

    MarkedTarget? Acquire()
    {
        if(!Armed||!Present||!field.Combat||Ship.Phase==FighterPhase.Depart)
        {
            current=null;
            return null;
        }
        if(!Spotted(current)||Dot(Ship.Axis,Normalize(current.Core-Core))<.815f)
        {
            current=null;
            float best=.82f;
            foreach(var other in field.Scouts)
            {
                if(!Spotted(other))continue;
                float score=Dot(Ship.Axis,Normalize(other.Core-Core));
                if(score<=best)continue;
                best=score;
                current=other;
            }
            if(current==null)return null;
            slot=DistanceSquared(current.Core,Core)>305*305||Ship.Passes%3==1?1:0;
        }
        Seen++;
        return new((int)-current.Key,current.Core,current.Ship.State.Velocity);
    }

    bool Permit(in Discharge shot,float reach,out float stop,out Part part)
    {
        stop=0;part=Part.None;
        if(!Armed||!field.Combat||Gate.Manual||!Gate.Open||!Spotted(current)||
           Gate.Target?.Key!=-current.Key||shot.Weapon is <0 or >1||shot.Radius!=0||
           reach!=Gate.Caps.For(shot.Weapon)||!Trace(current,shot.Origin,shot.Axis,reach,out stop,out part)||
           stop<30||stop>reach)return false;
        float d=stop;
        if(!ShotWorld.Clear(shot,d,front.West.Ship.Air.Feet+4*UnitY,17)||
           !ShotWorld.Clear(shot,d,front.East.Ship.Air.Feet+4*UnitY,17))return false;
        if(field.Foot is {Dead:false,Inside:false,Riding:false} foot&&
           !ShotWorld.Clear(shot,d,foot.Feet+UnitY*(foot.Man.Height*.5f),1.08f))return false;
        if(!field.ClearDrops(in shot,d))return false;
        return check(1,in shot,d);
    }

    public bool Allow(in Discharge shot,float reach)
    {
        bool ok=Permit(in shot,reach,out _,out _);
        if(!ok)Denied++;
        return ok;
    }

    void Deliver(Discharge shot)
    {
        if(!Permit(in shot,Gate.Caps.For(shot.Weapon),out var d,out var part))return;
        int loss=current.Hit((int)Round(shot.Damage),part);
        if(loss<=0)return;
        Damage+=loss;
        if(!current.Alive)Kills++;
        Shots++;
        if(shot.Weapon==0)Light++;else Heavy++;
        TopRange=Max(TopRange,d);
        Impact?.Invoke(new(Actor,shot,shot.Origin+d*shot.Axis,part,loss,!current.Alive,d,true,current.Index));
    }

    internal int Hit(int amount,Part part)
    {
        if(amount<=0||part==Part.None||!Present||front.Match.Result!=Outcome.Open)return 0;
        int spent=Math.Min(Health,amount);
        Health-=spent;
        if(Health==0)
        {
            front.Match.Loss(1,2);
            Down++;
            Ship.Clear();
            current=null;
            wait=45;
        }
        Hurt?.Invoke(spent,part);
        return spent;
    }

    internal void Tick(float dt,bool launch)
    {
        if(!float.IsFinite(dt)||dt<=0||front.Match.Result!=Outcome.Open)return;
        var centre=front.City.Route.Root.Position;
        var drift=(centre-prior)/dt;
        prior=centre;
        if(wait>0){wait-=dt;return;}
        bool up=Ship.Present;
        var target=launch?Acquire():null;
        Ship.Tick(dt,centre,drift,launch,target,slot);
        if(!Ship.Present){current=null;Health=0;return;}
        if(!up)Health=Full;
        foreach(var other in field.Scouts)
            if(other?.Alive==true)Closest=Min(Closest,Distance(other.Ship.State.Feet,Ship.State.Feet));
    }

    internal void Clear()
    {
        field.Remove(this);
        current=null;
        Ship.Clear();
        Health=0;
        Impact=null;
        Hurt=null;
    }
}
