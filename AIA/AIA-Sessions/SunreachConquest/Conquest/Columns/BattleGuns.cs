using System;
using System.Collections.Generic;
using System.Numerics;
using Princeps.Transit;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// Positive keys identify live battle entities. Negative keys are local to
// one vehicle life in this match. Nothing is looked up by its screen position.
internal interface IArmyFire
{
    void Search(int team,List<RailTarget> found);
    bool Find(int team,in RailTarget old,out RailTarget fresh);
    bool Lane(int team,in RailTarget hostile,in Battery.Ray ray,float length,bool final);
    int Destroy(int team,in RailTarget contact,in RailShot shot);
}

internal sealed class BattleGuns : IRailField
{
    readonly Encounters field;
    readonly IArmyFire armies;
    readonly Front ship;
    readonly Acolyte priest;
    const float radius=.032f;
    internal readonly CommandGun Gun;
    internal Action<RailShot> Released {get;set;}
    internal Action<RailShot,int,Part> Result {get;set;}
    internal Func<Vector3,bool> GuardWatch {get;set;}
    internal int TankKills,ScoutKills,NativeHits,Missed;
    internal BattleGuns(Encounters fight,Acolyte keeper,IArmyFire soldiers=null)
    {
        field=fight;
        ship=field.Group.Battle;
        priest=keeper;
        armies=soldiers;
        Gun=new CommandGun(ship.City);
    }

    int disclosed;
    internal void Tick(float dt)
    {
        if(field.Group.Terrain.Moving)field.Group.Terrain.Settle(dt);
        Gun.Step(dt,ship.Match,this);
    }

    bool Watch(int team,Vector3 p)
    {
        if(team>0&&GuardWatch!=null)return GuardWatch(p);
        var to=ship.City.Route.Root.Position-p;
        return to.X*to.X+to.Z*to.Z<94*94;
    }

    // An occupied battery has a direct optical sight on the two local
    // armoured hulls. It cannot grant a native army vision or identify
    // anything behind a ridge. Only a still valid lock reaches the HUD.
    internal bool SightedGreen
    {
        get
        {
            var foe=@field.Group.East;
            if(!foe.Active||Gun.Order.Owner!=1)return false;
            long life=-((long)foe.Losses*8+2);
            // Commit clears Selected. During physical travel keep an already
            // identified hull only while the same bore sight can still see it.
            return Gun.Order.Selected.Key==life||Gun.InFlight&&Gun.Last.Key==life&&
                   Gun.Last.Side==1&&Gun.Last.Kind==RailKind.Armour&&Scope(1,Encounters.AimAt(foe));
        }
    }

    internal bool WatchingPlace(Vector3 point)=>Scope(1,point);

    bool Scope(int team,Vector3 point)
    {
        if(Gun.Order.Owner!=team||!Gun.Arm.Solve(point,out _))return false;
        var ray=Gun.Arm.Bore;
        var offset=point-ray.Origin;
        float distance=offset.Length();
        return distance>=RailControl.Near&&distance<=RailControl.Far&&
            Dot(ray.Axis,offset)>=distance*MathF.Cos(RailControl.HalfAngle*Battery.Rad)&&
            field.Shield(ray.At(.32f),Normalize(point-ray.At(.32f)),distance-.32f,radius)>=distance-.325f;
    }

    bool Tank(int team,out RailTarget value)
    {
        var own=team>0?field.Group.West:field.Group.East;
        var foe=field.Group.Other(own);
        value=default;
        if(!foe.Active||!(field.Seen(own)||Watch(team,foe.Tank.State.Feet)||
            Scope(team,Encounters.AimAt(foe))))return false;
        long key=-((long)foe.Losses*8+(foe.Side>0?1:2));
        value=new(key,foe.Side,RailKind.Armour,Encounters.AimAt(foe),true);
        return true;
    }

    bool Scout(int team,SkyWatch foe,out RailTarget value)
    {
        value=default;
        if(team!=1||foe==null||!foe.Alive||!foe.Located())return false;
        value=new(foe.Key,-1,RailKind.Aircraft,foe.Core,true);
        return true;
    }

    bool Jet(int team,out RailTarget value)
    {
        value=default;
        var f=field.Fighter;
        if(team!=-1||f?.Present!=true||
           !(field.AirCover?.ReportedByOrks()==true||Scope(team,f.Core)))return false;
        value=new(f.Key,1,RailKind.Aircraft,f.Core,true);
        return true;
    }

    public void Candidates(int team,List<RailTarget> list)
    {
        if(team!=1&&team!=-1)return;
        if(Tank(team,out var enemy))list.Add(enemy);
        foreach(var scout in field.Scouts)if(Scout(team,scout,out var flyer))list.Add(flyer);
        if(Jet(team,out var guard))list.Add(guard);
        armies?.Search(team,list);
    }

    public bool Observe(int team,in RailTarget old,out RailTarget fresh)
    {
        fresh=default;
        if(team==0||old.Key==0||old.Side!=-team)return false;
        if(old.Key>0)return armies!=null&&armies.Find(team,old,out fresh);
        bool exists=old.Kind==RailKind.Armour?Tank(team,out fresh):team<0?Jet(team,out fresh):Scout(team,field.SelectFlyer(old.Key),out fresh);
        return exists&&fresh.Key==old.Key&&fresh.Side==old.Side&&fresh.Kind==old.Kind;
    }

    // The shell leaves socket 12. Start outside the muzzle skin, but include
    // the rest of the moving structure, both transports and the terrain.
    bool Ray(in RailTarget target,Battery.Ray ray,float range,out Part struck)
    {
        struck=Part.None;
        if(!float.IsFinite(range)||range<Battery.Near-.001f||range>Battery.CommandReach+.001f)return false;
        var point=ray.At(.32f);
        float limit=range-.32f;
        float gap=field.Shield(point,ray.Axis,limit,radius);
        if(gap<limit-.005f)return false;
        var beam=new Discharge(0,0,point,ray.Axis,0,0);
        if(!field.ClearDrops(in beam,limit))return false;
        if(priest!=null)
        {
            var frame=ship.City.Frame;
            var dir=Transform(ray.Axis,Quaternion.Conjugate(frame.Turn));
            if(priest.Reach(frame.Recover(point),dir,limit,.06f)<limit-.005f)return false;
        }
        var foot=field.Foot;
        if(foot!=null&&!foot.Riding&&!foot.Dead&&!foot.Inside)
        {
            var side=new Vector3(.36f,0,.36f);
            if(Cabin.Box(point,ray.Axis,foot.Feet-side,foot.Feet+side+UnitY*foot.Man.Height,radius,limit)<limit)
                return false;
        }
        var air=field.SelectFlyer(target.Key);
        bool aimedTank=target.Key<0&&target.Kind==RailKind.Armour;
        if(!aimedTank||target.Side<0)
            if(field.Imperial.Reach(point,ray.Axis,limit,radius,true,out _)<limit)return false;
        if(!aimedTank||target.Side>0)
            if(field.Green.Reach(point,ray.Axis,limit,radius,true,out _)<limit)return false;
        foreach(var other in field.Scouts)
            if(other!=air&&other?.Alive==true&&other.Body.Reach(point,ray.Axis,limit,radius,true,out _)<limit)return false;
        if(target.Kind==RailKind.Aircraft&&target.Side==1&&field.Fighter is {Present:true} f&&target.Key==f.Key)
            return f.Body.Reach(point,ray.Axis,limit,radius,true,out struck)<limit&&struck!=Part.None;
        if(field.FighterStop(point,ray.Axis,limit,radius)<limit)return false;
        if(target.Key<0&&target.Kind==RailKind.Aircraft)
            return air?.Alive==true&&air.Contact(point,ray.Axis,limit,radius,out struck)<limit&&struck!=Part.None;
        if(air?.Alive==true&&air.Body.Reach(point,ray.Axis,limit,radius,true,out _)<limit)return false;
        if(!aimedTank)return true;
        var outline=target.Side==1?field.Imperial:field.Green;
        return outline.Reach(point,ray.Axis,limit,radius,true,out struck)<limit&&struck!=Part.None;
    }

    RailTarget admitted;
    // There is only one local observer in this Guard skirmish. Friendly
    // contacts are known, natives must pass Visible and slot vision, and
    // simulated enemies need a positive sighting through the Guard watch.
    internal bool Witnessed(in RailShot shot)=>shot.Number>0&&shot==Gun.Last&&
        admitted.Approved&&admitted.Key==shot.Key&&admitted.Side==-shot.Side&&
        admitted.Kind==shot.Kind&&admitted.Point==shot.Impact;

    public bool Clear(int team,in RailTarget contact,in Battery.Ray beam,float length,bool release)
    {
        bool approved=team!=0&&contact.Side==-team&&contact.Approved&&Ray(contact,beam,length,out _)&&
            (armies==null||armies.Lane(team,contact,beam,length,release));
        if(release)admitted=approved?contact:default;
        return approved;
    }

    public void Fire(in RailShot shot)
    {
        // Preserve the authorized snapshot before clearing the fire ticket.
        // This does not depend on the spectator's view or frame rate.
        disclosed=Witnessed(shot)?shot.Number:0;
        priest?.Duty.Fired();
        Released?.Invoke(shot);
        admitted=default;
    }

    public void Impact(in RailShot shot)
    {
        // An already discharged projectile has its own direction and side.
        // Never redirect it at a replacement after a transfer, death or turn.
        var expected=new RailTarget(shot.Key,-shot.Side,shot.Kind,shot.Impact,true);
        var line=new Battery.Ray(shot.Origin,shot.Axis);
        int damage=0;
        Part metal=Part.None;
        if(Observe(shot.Side,expected,out var live)&&live.Key==shot.Key&&live.Approved&&
           live.Side==-shot.Side&&live.Kind==shot.Kind&&
           Ray(live,line,shot.Range,out metal)&&
           (armies==null||armies.Lane(shot.Side,live,line,shot.Range,true)))
        {
            if(shot.Key>0)
            {
                damage=armies.Destroy(shot.Side,live,shot);
                if(damage>0)NativeHits++;
            }
            else if(shot.Kind==RailKind.Armour)
            {
                var crew=shot.Side>0?field.Group.East:field.Group.West;
                damage=crew.Wound(crew.Health);
                if(damage>0&&!crew.Active)TankKills++;
            }
            else if(shot.Kind==RailKind.Aircraft&&field.Fighter is {Present:true} f&&shot.Key==f.Key)
            {
                damage=f.Hit(f.Health,metal);
                if(damage>0&&!f.Present)ScoutKills++;
            }
            else if(shot.Kind==RailKind.Aircraft&&field.SelectFlyer(shot.Key) is {Alive:true} unit)
            {
                damage=unit.Hit(unit.Health,metal);
                if(damage>0&&!unit.Alive)ScoutKills++;
            }
        }
        if(damage==0)Missed++;
        else field.Group.Terrain.Impact(shot,damage,disclosed==shot.Number);
        Result?.Invoke(shot,damage,metal);
    }
}
