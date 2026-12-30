using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.GameLib;
using Princeps.Field;
using Princeps.Sunreach;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;
using Princeps.Transit;
using Shots=Princeps.Sunreach.Battery;
using Ride=Princeps.Sunreach.Carrier;
using static Princeps.Sunreach.Metric;

namespace Princeps.Ground;

// The Castigator uses its four moving posts. Personal weapons keep their own
// independent hit tests and cannot take over the railgun or its cooldown.
internal sealed partial class Ordnance:IDisposable
{
    readonly Ride titan;
    readonly District city;
    readonly Contacts targets;
    internal Contacts Public=>targets;
    internal BattleGuns Guns {get;private set;}
    internal RailControl Dominion=>Guns?.Gun.Order;
    readonly List<Track> scan=new();
    Shots gun=>Guns.Gun.Arm;
    readonly Deposition flash;
    SandSkin scars;
    public int ShotsFired=>gun.Shots;
    internal int Wounds=>targets.Wounds+Guns.NativeHits;
    internal int Kills=>targets.Confirmed+targets.FieldKills;
    internal int Other=>targets.Redirected;
    internal int DeniedBuildings=>targets.Protected;
    internal int CheckedBuildings=>targets.Buildings;
    internal int PersonalHits {get;private set;}
    internal Encounters Patrols {get;set;}
    internal float Travel {get;private set;}
    internal float MaximumStroke=>Guns.Gun.PeakStroke;
    internal float MaximumError=>Guns.Gun.PeakError;
    internal float Age=>gun.Age;
    internal V Mark {get;private set;}
    internal V Origin {get;private set;}
    internal V Axis {get;private set;}
    internal V Muzzle=>gun.Bore.Origin;
    internal V Forward=>gun.Bore.Axis;
    int lastCrew;
    double nextSight,nextReport;

    public Ordnance(Ride carrier,Game game,World ground,int layer,System.Threading.Tasks.Task<RailRooms> rooms,System.Threading.Tasks.Task<Convection> wind)
    {
        titan=carrier;
        city=titan.City;
        targets=new Contacts(game,ground);
        flash=new Deposition(layer,carrier);
        Lights(layer);
        currents=wind;
        Speaker(rooms);
    }

    internal void Connect(Encounters field,Func<V,bool> guardWatch,Func<int,bool> travelling)
    {
        if(Guns!=null)throw new InvalidOperationException("Second Castigator battery");
        targets.Embarked=travelling;
        scars=new SandSkin(field.Group.Terrain,targets);
        Storm(field.Group.Terrain);
        Guns=new BattleGuns(field,titan.Priest,targets)
        {
            Released=Release,
            Result=Arrival,
            GuardWatch=guardWatch
        };
    }

    void Release(RailShot shot)
    {
        Origin=shot.Origin;
        Axis=shot.Axis;
        Mark=Origin+Axis*shot.Range;
        Travel+=shot.Range;
        Discharge(shot);
        Record.Event("salvo",$"n={shot.Number} crew={shot.Side} kind={shot.Kind} physical={shot.Key<0} dist={shot.Range:f2} error={gun.Bore.Error(shot.Impact):f5} motion={city.Route.Index} t={shot.Time:f3}");
    }

    internal Action<RailShot> FallenHull;
    void Arrival(RailShot shot,int damage,Part metal)
    {
        wave.Arrive(shot,damage,metal);
        if(damage>0&&surface!=null&&surface.Strike.Accepted&&surface.Strike.Serial==shot.Number)
            Witness.Burrow(surface.Strike);
        if(Witness.Active)flash.Strike(damage>0,gun.Age);
        if(damage>0&&shot.Kind==RailKind.Armour&&shot.Key<0&&metal!=Part.None&&
           Witness.Active&&Witness.Shot==shot&&(Witness.Allowed&Signs.Hit)!=0)
            FallenHull?.Invoke(shot);
        Record.Event("landing",$"n={shot.Number} crew={shot.Side} delta={gun.Age:f3} damage={damage} expected={shot.FlightTime:f4} surface={metal} line={targets.Stop}");
    }

    double riderSight;
    internal void Scout(V feet,bool airborne)
    {
        if(city.Clock<riderSight)return;
        // The off-map rider has no DW4 sight component. Only scout the actual
        // occupied position, using the same temporary visibility as the lookout.
        targets.Sight(feet,airborne?46:32,airborne?.63f:.85f);
        riderSight=city.Clock+(airborne?.14:.37);
    }

    internal void Tick(float dt)
    {
        // This visual has no built-in scout component. Give its watch the game's
        // ordinary short-lived spotter sight. It never selects a hidden target.
        if(city.Clock>=nextSight)
        {
            targets.Sight(city.Route.Root.Position);
            nextSight=city.Clock+1.45;
        }
        targets.Verify();
        Guns.Tick(dt);
        if(Dominion.Owner!=lastCrew||city.Clock>=nextReport)
        {
            lastCrew=Dominion.Owner;
            nextReport=city.Clock+6;
            var sites=CommandGun.Sites(titan.Front.Match);
            Record.Event("majority",$"t={city.Clock:f2} votes={sites.A}:{sites.B}:{sites.C}:{sites.D} control={lastCrew} rounds={Dominion.Shots} charge={Dominion.Charge:f3} remaining={Dominion.Remaining:f3} cancels={Dominion.Cancels} options={Guns.Gun.Offered} blocks={Guns.Gun.Blocked} checks={Guns.Gun.Checked} vision={targets.TeamReads}:{targets.SightLost} native={targets.FieldKills}:{targets.FieldSurvivors}:{targets.FieldVeto} armour={Guns.TankKills} sky={Guns.ScoutKills} lost={Guns.Missed}");
        }
        if(titan.Front.Match.Result==Outcome.Open&&gun.Age<1.44f)flash.Tick(gun.Age,gun.Bore,OpticsReady);
        else flash.Stop();
    }

    internal int AirborneHits {get;private set;}
    bool Jumper(Airlift moving,in Discharge shot,float length)
    {
        var victim=moving.InAir;
        if(victim==null||victim.Side>0||Guns?.GuardWatch?.Invoke(moving.Jump.Feet)!=true||
           titan.Formations?.Men[victim.Slot]?.Shown!=true||!targets.CheckStreet(true)||
           !targets.Street.Allows(shot,length,false))return false;
        long key=moving.Jump.Life;
        int loss=moving.InFlightHit(key,1,(int)MathF.Round(shot.Damage),true);
        if(loss==0)return false;
        AirborneHits++;
        var hero=titan.Front.Infantry.Owner;
        bool killed=moving.InAir==null;
        if(killed)hero.Frags++;
        Record.Event("jumpHit",$"life={key} loss={loss} final={killed} gun={shot.Weapon} d={length:f2}");
        return true;
    }

    internal bool Rifle(Weapon weapon,V origin,V axis,float stop,bool thrust=false)
    {
        float range=MathF.Min(stop,weapon switch{Weapon.Dagger=>2.24f,Weapon.Pistol=>123,_=>Runner.Range});
        var line=new Shots.Ray(origin,V.Normalize(axis));
        if(Patrols!=null)range=Patrols.FighterStop(origin,line.Axis,range,.006f);
        targets.Sweep(scan);
        Track winner=default;
        foreach(var item in scan)
        {
            float distance=FireRules.Distance(line,item.Chest);
            if(distance<.06f||distance>=range)continue;
            winner=item;
            range=distance;
        }
        var air=Princeps.Transit.Part.None;
        SkyWatch flyer=null;
        if(Patrols!=null&&weapon!=Weapon.Dagger)
            range=Patrols.ScoutContact(origin,line.Axis,range,.006f,out air,out flyer);
        var drop=Patrols?.Dropping(origin,line.Axis,ref range);
        var ship=city.Frame;
        int strength=weapon switch {Weapon.Pistol=>63,Weapon.Dagger=>thrust?148:86,_=>178};
        if(titan.Front.Infantry.FirePlayer(ship.Recover(origin),V.Transform(line.Axis,Q.Conjugate(ship.Turn)),
                                          ref range,strength,out var result))
        {
            if(result.Points>0)PersonalHits++;
            return result.Points>0;
        }
        if(drop!=null)
        {
            var check=new Discharge(0,-1,origin,line.Axis,strength,0);
            if(!Jumper(drop,in check,range))return false;
            PersonalHits++;
            return true;
        }
        if(air!=Princeps.Transit.Part.None)
        {
            var check=new Princeps.Transit.Discharge(0,0,origin,line.Axis,strength,0);
            if(!targets.CheckStreet(true)||!targets.Street.Allows(check,range,false))return false;
            int loss=flyer.Hit(strength,air);
            if(loss<=0)return false;
            PersonalHits++;
            return true;
        }
        if(!winner.Permitted)return false;
        if(!targets.Impact(weapon.ToString(),winner,line,range,strength,weapon==Weapon.Sniper?5:1))
            return false;
        PersonalHits++;
        return true;
    }
    internal bool Vehicle(Princeps.Transit.Discharge shot,float limit)
    {
        return Vehicle(shot,ref limit,out _);
    }

    internal bool Vehicle(Princeps.Transit.Discharge shot,ref float limit,out bool intercepted)
    {
        intercepted=false;
        float cap=Princeps.Transit.FireCaps.Standard.For(shot.Weapon);
        limit=MathF.Min(limit,cap);
        if(!(limit>.01f&&shot.Damage>0)||!float.IsFinite(limit+shot.Damage+shot.Axis.LengthSquared())||
           Math.Abs(shot.Axis.LengthSquared()-1)>.0002f)return false;
        var ray=new Shots.Ray(shot.Origin,V.Normalize(shot.Axis));
        targets.Sweep(scan);
        Track target=default;
        foreach(var item in scan)
        {
            float d=FireRules.Distance(ray,item.Chest);
            if(d<.066f||d>=limit)continue;
            limit=d;
            target=item;
            intercepted=true;
        }
        var drop=Patrols?.Dropping(ray.Origin,ray.Axis,ref limit);
        if(drop!=null)
        {
            intercepted=true;
            return Jumper(drop,in shot,limit);
        }
        if(!target.Permitted)return false;
        if(!targets.CheckStreet(true)||!targets.Street.Allows(shot,limit,true))return false;
        string gunName=shot.Weapon switch {0=>"Valkyrie",1=>"Rocket",2=>"Battle cannon",3=>"Demolisher",_=>"Heavy bolter"};
        return targets.Impact(gunName,target,ray,limit,shot.Damage,shot.Weapon switch {0=>1,4=>2,2 or 3=>8,_=>5});
    }
}
