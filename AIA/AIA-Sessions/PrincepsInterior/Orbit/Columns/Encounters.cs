using System;
using System.Numerics;
using System.IO;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

internal readonly record struct ShellStrike(int Actor,Discharge Shot,Vector3 End,Part Surface,int Damage,bool Destroyed,float Range,bool AirTarget=false,int Index=0);

// The two hulls are real obstacles for both sides, including the crew that
// has just left. Only the firing vehicle is omitted from the muzzle trace.
internal sealed class Encounters
{
    internal readonly Platoon Group;
    internal readonly MachineHull Imperial,Green,Shuttle,Lifter;
    internal int Facets {get;private set;}
    internal int SurfaceBytes {get;private set;}
    internal Journey Foot {get;set;}
    internal AirDefence AirCover {get;set;}
    internal readonly SkyWatch[] Scouts=new SkyWatch[2];
    internal SkyWatch Patrol=>Scouts[0];
    internal SkyWatch SelectFlyer(long key)=>Scouts[0]?.Key==key?Scouts[0]:Scouts[1]?.Key==key?Scouts[1]:null;
    internal FighterWatch Fighter {get;private set;}
    internal float FighterStop(Vector3 p,Vector3 d,float limit,float radius,bool projectile=true)=>
        Fighter?.Present==true&&limit>0?Fighter.Body.Reach(p,d,limit,radius,projectile,out _):limit;

    static void NearJumper(Airlift group,Vector3 origin,Vector3 dir,ref float distance,ref Airlift closest)
    {
        if(group.InAir==null)return;
        var inverse=Quaternion.Conjugate(group.JumpOrientation);
        var h=Boarders.Capsule(group.InAir,Transform(origin-group.Jump.Feet,inverse),
            Transform(dir,inverse),distance);
        if(h>=distance)return;
        distance=h;
        closest=group;
    }

    internal Airlift Dropping(Vector3 origin,Vector3 dir,ref float distance)
    {
        Airlift first=null;
        if(distance>0)
        {
            NearJumper(Group.Battle.West,origin,dir,ref distance,ref first);
            NearJumper(Group.Battle.East,origin,dir,ref distance,ref first);
        }
        return first;
    }

    internal bool ClearDrops(in Discharge shot,float length)
    {
        var west=Group.Battle.West;
        var east=Group.Battle.East;
        return (west.InAir==null||ShotWorld.Clear(shot,length,west.Jump.Feet+UnitY,1.12f))&&
               (east.InAir==null||ShotWorld.Clear(shot,length,east.Jump.Feet+UnitY*1.12f,1.28f));
    }

    void JoinLane()
    {
        if(Scouts[0]!=null||Scouts[1]!=null||Fighter!=null)return;
        var city=Group.Battle;
        if(city.West.World.Intruder!=null||city.East.World.Intruder!=null)
            throw new InvalidOperationException("Unexpected flight lane owner");
        city.West.World.Intruder=city.East.World.Intruder=Cross;
    }

    void LeaveLane()
    {
        if(Scouts[0]==null&&Scouts[1]==null&&Fighter==null)
            Group.Battle.West.World.Intruder=Group.Battle.East.World.Intruder=null;
    }

    internal void Register(FighterWatch unit)
    {
        if(Fighter!=null)throw new InvalidOperationException("Guard air cover already bound");
        JoinLane();
        Fighter=unit;
    }

    internal void Remove(FighterWatch unit)
    {
        if(Fighter!=unit)return;
        Fighter=null;
        LeaveLane();
    }

    internal void Register(SkyWatch scout)
    {
        if(Scouts[scout.Index]!=null)throw new InvalidOperationException("Reserved air route");
        JoinLane();
        Scouts[scout.Index]=scout;
    }

    internal void Remove(SkyWatch scout)
    {
        if(Scouts[scout.Index]!=scout)return;
        Scouts[scout.Index]=null;
        LeaveLane();
    }

    float Cross(Vector3 from,Vector3 dir,float reach,float r)
    {
        foreach(var unit in Scouts)
            if(unit?.Alive==true&&reach>0)reach=unit.Body.Reach(from,dir,reach,r,false,out _);
        return FighterStop(from,dir,reach,r,false);
    }

    internal float ScoutContact(Vector3 from,Vector3 dir,float reach,float radius,out Part part,out SkyWatch first)
    {
        first=null;
        part=Part.None;
        reach=FighterStop(from,dir,reach,radius);
        foreach(var unit in Scouts)
        {
            if(unit?.Alive!=true||reach<=0)continue;
            float d=unit.Contact(from,dir,reach,radius,out var blade);
            if(blade==Part.None||d>=reach)continue;
            reach=d;
            first=unit;
            part=blade;
        }
        return reach;
    }
    internal bool Combat {get;set;}=true;
    internal delegate bool DirectShot(in Discharge shot,ref float end);
    internal DirectShot Native {get;set;}
    internal Action<ShellStrike> Impact {get;set;}
    internal Platoon.GroundPassage Occupancy {get;set;}
    internal Platoon.ShotPermission Protection {get;set;}
    internal int FiredWest {get;private set;}
    internal int FiredEast {get;private set;}
    internal int Struck {get;private set;}
    internal int Penetration {get;private set;}
    internal int Replacements {get;private set;}
    internal int Relief {get;private set;}
    internal const float Sight=215f;
    internal const float ShotRadius=.048f;

    internal Encounters(Platoon group,Func<string,Stream> load=null)
    {
        Group=group;
        MachineHull Body(Machine kind)
        {
            if(load==null)return new MachineHull(kind);
            ImpactSkin skin;
            if(kind==Machine.Valkyrie)skin=ImpactSkin.FromLighter(Group.Battle.Apron.Art.Skin);
            else
            {
                using var stream=load(kind+".kit");
                skin=ImpactSkin.FromKit(kind,stream);
            }
            Facets+=skin.Triangles;
            SurfaceBytes+=skin.ArrayBytes;
            return new MachineHull(skin);
        }
        Imperial=Body(Machine.Baneblade);
        Green=Body(Machine.KillBursta);
        Shuttle=Body(Machine.Valkyrie);
        Lifter=Body(Machine.Warkopta);
        Group.SetPose=Place;
        Group.Passage=Clear;
        Group.Blockers=Traffic;
        Group.Acquire=Observe;
        Group.Permission=Allowed;
        Group.Fired=Strike;
        if(group.Terrain.Dynamic!=null)throw new InvalidOperationException("Ground contact already bound");
        Group.Terrain.Dynamic=Both;
        DropPassage(Group.Battle.West,Lifter,Machine.Valkyrie);
        DropPassage(Group.Battle.East,Shuttle,Machine.Warkopta);
        Aircraft();
    }

    void DropPassage(Airlift lift,MachineHull other,Machine type)
    {
        // Local cabin probes follow the door in this substep. World models
        // may still represent the aircraft before a multi-step update.
        var cabin=new MachineHull(type);
        lift.CabinLane=(m,a,b)=>
        {
            var f=lift.Ship;
            cabin.Set(new Aircraft(Zero,Quaternion.Identity,Zero,false),f.Hold.Doors,f.Hold.Ramp);
            return cabin.Allows(a,b,m.Height,m.Radius);
        };
        lift.DropLane=(m,a,b)=>
        {
            if(!other.Allows(a,b,m.Height,m.Radius))return false;
            if(Fighter?.Present==true)
            {
                var mid=a+UnitY*(.5f*m.Height);
                var v=b-a;
                float len=v.Length();
                if(len>1e-6f&&FighterStop(mid,v/len,len,m.Height*.5f,false)<len)return false;
            }
            foreach(var craft in Scouts)
                if(craft?.Alive==true&&!craft.Body.Allows(a,b,m.Height,m.Radius))return false;
            return true;
        };
    }

    internal void Aircraft(RotorMotion phase=null)
    {
        var west=Group.Battle.West.Ship;
        var east=Group.Battle.East.Ship;
        Shuttle.VisiblePacks=(byte)west.Hold.Packs;
        Shuttle.Set(west.Air,west.Hold.Doors,west.Hold.Ramp);
        Lifter.Set(east.Air,east.Hold.Doors,east.Hold.Ramp,phase);
    }

    internal void Clear()
    {
        AirCover?.Stop();AirCover=null;
        Fighter?.Clear();
        Group.Battle.West.CabinLane=Group.Battle.East.CabinLane=null;
        Group.Battle.West.DropLane=Group.Battle.East.DropLane=null;
        Group.Terrain.Dynamic=null;
        Imperial.Clear(); Green.Clear(); Shuttle.Clear(); Lifter.Clear();
        Foot=null;
    }

    internal MachineHull Outline(Squadron unit)=>unit.Side>0?Imperial:Green;

    void Place(Squadron agent)
    {
        var hull=Outline(agent);
        if(agent.Active)hull.Set(agent.Tank);else hull.Clear();
    }

    internal void Reserves()
    {
        Replace(Group.West,Baneblade.Home);
        Replace(Group.East,KillBursta.Home);
    }

    void Replace(Squadron unit,Dock home)
    {
        if(unit.Active||unit.Losses==0||Group.Time<unit.ReleaseTime)return;
        if(!Group.CanDepart(unit,unit.Side>0?SunreachRoads.West:SunreachRoads.East,unit.Side>0?9:2))return;
        // An operator can leave the tracks and return to RTS at this apron.
        // Check two points along the proven straight exit. Each is a NEW hull.
        // Never displace an infantryman or respawn on top of the previous crew.
        for(int index=0;index<2;index++)
        {
            var p=home.Feet+UnitX*(index*32*unit.Side);
            p.Y=unit.Height(p.X,p.Z);
            if(Foot!=null&&!Foot.Dead&&DistanceSquared(Foot.Feet,p)<324)continue;
            if(Group.Other(unit).Active&&DistanceSquared(Group.Other(unit).Tank.State.Feet,p)<1156||
               DistanceSquared(Group.Battle.West.Ship.Air.Feet,p)<1444||
               DistanceSquared(Group.Battle.East.Ship.Air.Feet,p)<1444)continue;
            if(Occupancy!=null&&!Occupancy(unit,p,p,10,13))continue;
            if(!unit.Passable(p.X,p.Z,13)||!unit.Spawn(12,home with {Feet=p}))continue;
            Replacements++;
            Relief+=index;
            return;
        }
    }

    float Both(Vector3 p,Vector3 axis,float limit,float radius)
    {
        if(limit<=0)return 0;
        float d=Imperial.Reach(p,axis,limit,radius,radius<.06f,out _);
        return d>0?Green.Reach(p,axis,d,radius,radius<.06f,out _):0;
    }

    float Traffic(Squadron unit,Vector3 p,Vector3 axis,float limit,float radius)
    {
        if(limit<=0)return 0;
        float d=Outline(Group.Other(unit)).Reach(p,axis,limit,radius,false,out _);
        if(d>0)d=Shuttle.Reach(p,axis,d,radius,false,out _);
        if(d>0)d=Lifter.Reach(p,axis,d,radius,false,out _);
        if(d>0&&Foot!=null&&!Foot.Riding&&!Foot.Dead&&Foot.Area==Region.Ground)
        {
            var box=new Vector3(.32f,0,.32f);
            d=Cabin.Box(p,axis,Foot.Feet-box,Foot.Feet+box+UnitY*Foot.Man.Height,radius,d);
        }
        return d;
    }

    bool Clear(Squadron unit,Vector3 p,Vector3 end,float height,float radius)=>
        Imperial.Allows(p,end,height,radius)&&Green.Allows(p,end,height,radius)&&
        Shuttle.Allows(p,end,height,radius)&&Lifter.Allows(p,end,height,radius)&&
        (Occupancy==null||Occupancy(unit,p,end,height,radius));

    internal static Vector3 AimAt(Squadron unit)=>unit.Tank.State.Feet+
        Transform(new Vector3(0,unit.Side>0?3.05f:3.86f,.15f),unit.Tank.State.Rotation);

    // Sight cues use the same terrain and skin as fire, excluding any
    // unobserved machine. A miss is a neutral parallax reference.
    internal float? RangeMark(in BoreRay gun,bool rival,bool transport)
    {
        bool flying=gun.Weapon<2;
        float radius=flying?.032f:ShotRadius;
        float reach=FireCaps.Standard.For(gun.Weapon);
        var p=gun.Origin;
        var axis=gun.Axis;
        float d=Group.Terrain.Walls.Trace(p,axis,reach,radius);
        d=Group.Terrain.Earth.Trace(p,axis,d,radius);
        d=Group.Battle.West.World.Cast(p,axis,d,radius);
        if(d>0)d=(flying?Imperial:Shuttle).Reach(p,axis,d,radius,true,out _);
        if(d>0&&transport)d=Lifter.Reach(p,axis,d,radius,true,out _);
        if(d>0&&rival&&Group.East.Active)d=Green.Reach(p,axis,d,radius,true,out _);
        if(d>0)d=ScoutContact(p,axis,d,radius,out _,out _);
        return d>=reach-.001f?null:d;
    }

    internal bool Seen(Squadron unit)
    {
        var rival=Group.Other(unit);
        return rival.Active&&SeesPlace(unit,rival.Tank.State.Feet,AimAt(rival));
    }

    // A brief wreck can outlast the living target. Retest only its last
    // observed location with the very same range and occlusion.
    internal bool SeesPlace(Squadron unit,Vector3 feet,Vector3 middle)
    {
        if(!unit.Active||DistanceSquared(unit.Tank.State.Feet,feet)>Sight*Sight)return false;
        Vector3 eye=AimAt(unit)+UnitY*(unit.Side>0?2.7f:3.4f);
        var aim=middle-eye;
        float d=aim.Length();
        return d>1&&Shield(eye,aim/d,d,.058f)>d-.04f;
    }

    MarkedTarget? Observe(Squadron unit)
    {
        // Restrict the fixed Ork gun to a held bay. Otherwise an acquisition
        // can steer it clear of the validated approach and into another crew.
        if(!Combat||!unit.Parked||!Seen(unit))return null;
        var other=Group.Other(unit);
        return new(other.Side>0?100:200,AimAt(other),other.Tank.State.Velocity);
    }

    internal float Shield(Vector3 from,Vector3 axis,float limit,float radius)
    {
        float d=Group.Terrain.Walls.Trace(from,axis,limit,radius);
        d=Group.Terrain.Earth.Trace(from,axis,d,radius);
        d=Group.Battle.West.World.Cast(from,axis,d,radius);
        if(d>0)d=Shuttle.Reach(from,axis,d,radius,true,out _);
        if(d>0)d=Lifter.Reach(from,axis,d,radius,true,out _);
        return d;
    }

    float Trace(Squadron unit,in Discharge shot,float reach,out Part part,out SkyWatch air)
    {
        air=null;
        float d=Shield(shot.Origin,shot.Axis,reach,ShotRadius);
        part=Part.None;
        if(d>0)d=Outline(Group.Other(unit)).Reach(shot.Origin,shot.Axis,d,ShotRadius,true,out part);
        if(d>0&&unit.Manual&&unit.Side>0)
        {
            float near=ScoutContact(shot.Origin,shot.Axis,d,ShotRadius,out var blade,out air);
            if(blade!=Part.None&&near<d)
            {
                part=blade;
                return near;
            }
        }
        return d;
    }

    bool Allowed(Squadron unit,in Discharge shot,float reach)
    {
        if(!Combat||!unit.Active||Group.Battle.Match.Result!=Outcome.Open||
           shot.Weapon is <2 or >4||reach!=FireCaps.Standard.For(shot.Weapon))return false;
        if(!unit.Manual&&(unit.Gate.Target?.Key!=(unit.Side>0?200:100)||!Seen(unit)))return false;
        float d=Trace(unit,in shot,reach,out var part,out _);
        if(unit.Side<0)foreach(var a in Scouts)
            if(a?.Alive==true&&!ShotWorld.Clear(shot,d,a.Core,10))return false;
        if(d<.12f||!unit.Manual&&part==Part.None||!ClearDrops(in shot,d))return false;
        if(Fighter?.Present==true&&!ShotWorld.Clear(shot,d,Fighter.Core,10))return false;
        var p=shot.Origin+d*shot.Axis;
        float r=shot.Radius;
        if(r>0&&DistanceSquared(p,AimAt(unit))<(r+10)*(r+10))return false;
        // Protect troop transports and all their occupants from direct and splash fire.
        if(!ShotWorld.Clear(shot,d,Group.Battle.West.Ship.Air.Feet+UnitY*4,17)||
           !ShotWorld.Clear(shot,d,Group.Battle.East.Ship.Air.Feet+UnitY*4,17))return false;
        if(Foot!=null&&!Foot.Dead&&!Foot.Riding&&unit.Side>0&&
            !ShotWorld.Clear(shot,d,Foot.Feet+UnitY*(Foot.Man.Height*.5f),1.08f))return false;
        return Protection==null||Protection(unit,in shot,d);
    }

    void Strike(Squadron unit,Discharge shot)
    {
        float reach=FireCaps.Standard.For(shot.Weapon);
        float d=Trace(unit,in shot,reach,out var part,out var air);
        var other=Group.Other(unit);
        int damage=0;
        if(unit.Side>0)FiredWest++;else FiredEast++;
        if(unit.Side>0&&unit.Manual&&Native!=null&&Native(in shot,ref d))part=Part.None;
        if(air!=null&&part!=Part.None)
        {
            damage=air.Hit((int)Round(shot.Damage),part);
            Impact?.Invoke(new(unit.Side,shot,shot.Origin+shot.Axis*d,part,damage,damage>0&&!air.Alive,d,true,air.Index));
            return;
        }
        if(part!=Part.None&&other.Active)
        {
            damage=other.Wound((int)Round(shot.Damage));
            if(damage>0){Struck++;Penetration+=damage;}
        }
        Impact?.Invoke(new(unit.Side,shot,shot.Origin+shot.Axis*d,part,damage,damage>0&&!other.Active,d));
    }
}
