using System;
using Princeps.Transit;
using Princeps.Sunreach;
using UnityEngine;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;
using Keys=Princeps.Field.Runner;

namespace Princeps.Ground;

internal sealed partial class Session
{
    Platoon column;
    Encounters armour;
    readonly TankView cupola=new();
    Running westTracks,eastTracks;
    double columnMessage;
    V depotFeet,entryFeet;
    float depotYaw,entryYaw;
    Insertion groundEntry;
    int armTransfers;
    int lastImpression;
    bool boardRequested;

    void FormColumn(int layer)
    {
        column=new Platoon(Campaign);
        armour=new Encounters(column,KitFile.Open);
        armour.Impact=BatteryFire;
        column.Start(32);
        Campaign.Match.Land=new Stations(column);
        groundEntry=new Insertion(Campaign.Match.Land,armour);
        var driver=column.West;
        if(!TankAccess.TryStep(driver.Tank,driver.Gate,driver.Lane,1.82f,.303f,TankSide.Port,false,out var pad))
            throw new InvalidOperationException("Missing guarded apron at the armour depot");
        depotFeet=pad.Approach;
        depotYaw=MathF.Atan2(-pad.Outward.X,-pad.Outward.Z)/Keys.Rad;
        BindStreet();
        westTracks=new Running(this,layer,driver);
        eastTracks=new Running(this,layer,column.East);
        Record.Event("column",$"depot={Point(depotFeet).ToString("F3")} yaw={depotYaw:f2} contact={armour.Facets} bytes={armour.SurfaceBytes} tris={westTracks.Shape.Triangles}:{eastTracks.Shape.Triangles} draws={westTracks.Shape.Draws}:{eastTracks.Shape.Draws}");
    }

    bool DepotOrder()
    {
        if(column==null||armour==null)return false;
        var ground=Site.Ground;
        var p=depotFeet;
        if(!ground.Ground(p,out float y)||Math.Abs(y-p.Y)>.24f||ground.Molten(p)||
           !ground.Clearance(p,p,1.82f,.303f)||!armour.Shuttle.Allows(p,p,1.82f,.303f)||
           !armour.Lifter.Allows(p,p,1.82f,.303f))return false;
        if(column.East.Active&&V.DistanceSquared(column.East.Tank.State.Feet,p)<1444)return false;
        entryFeet=p;
        entryYaw=depotYaw;
        if(rail!=null&&(!rail.Public.CheckStreet(true)||rail.Public.Street.Hot(p)||
            !rail.Public.Street.Lane(p,p,1.82f,.54f)))return false;
        boardRequested=true;
        return true;
    }

    void RetireColumn()
    {
        armour?.Clear();
        armour=null;
        groundEntry=null;
        try{westTracks?.Dispose();}
        finally {eastTracks?.Dispose();}
        westTracks=eastTracks=null;
        column=null;
    }

    void BatteryFire(ShellStrike hit)
    {
        salvoFX?.Salvo(hit);
        bool guard=hit.Actor>0;
        var source=guard?westTracks:eastTracks;
        var victim=guard?eastTracks:westTracks;
        if(source.Visible)source.Audio.Fire(hit.Shot);
        if(!hit.AirTarget&&hit.Destroyed&&hit.Damage>0)
            victim.Fall(hit.End,hit.Shot.Axis,hit.Surface!=Part.None);
        if(!hit.AirTarget&&hit.Damage>0&&victim.Visible)victim.Audio.Hit(Math.Clamp(hit.Damage/185f,.16f,1));
        bool occupied=Playing&&trip?.Riding==true;
        if(guard&&occupied)BarrelFired(hit.Shot);
        if(occupied&&hit.Damage>0)
        {
            if(guard)display?.Confirm(trip,hit.Destroyed);
            else display?.UnderFire(trip,hit.Shot.Origin-trip.Feet);
        }
        Record.Event("barrage",$"side={hit.Actor} manual={guard&&occupied} weapon={hit.Shot.Weapon} contact={hit.Surface} reach={hit.Range:f2} loss={hit.Damage} fatal={hit.Destroyed} hp={column.West.Health}:{column.East.Health}");
    }

    Drive DriverIntent(Pad p)
    {
        var unit=column.West;
        if(!unit.Manual||trip?.Riding!=true||!Playing)return default;
        if(p.Tap(Button.View))outside=!outside;
        if(p.Tap(Button.Use))unit.StopAtExit();
        int weapon=2+(unit.Tank.Weapon-2-p.Wheel+3)%3;
        float gain=player.Sensitivity*Keys.Rad*(p.IsDown(Button.Aim)?.56f:1);
        return new Drive(p.Axis(Button.Forward,Button.Back),p.Axis(Button.Right,Button.Left),
            p.LookX*gain,p.LookY*gain,p.IsDown(Button.Jump),p.IsDown(Button.Sprint),
            !fireLatch&&p.IsDown(Button.Fire),p.Tap(Button.Reload),weapon);
    }

    void DriveColumn(Pad input,float dt)
    {
        armour.Foot=trip;
        var enemy=Campaign.East.Ship;
        kopta.Tick(enemy.Air,Campaign.Kopta.Feedback,enemy.Hold.Doors,enemy.Hold.Ramp,dt);
        armour.Aircraft(kopta.Motion);
        armour.Combat=Campaign.Match.Result==Outcome.Open;
        if(armour.Combat)
        {
            column.Tick(dt,DriverIntent(input));
            outrider.Advance(dt);
            lowWing.Advance(dt);
            coverWing.Advance(dt);
        }
        WatchTick(dt);
        if(dt>0)rail?.Tick(dt);
        if(armour.Combat)
        {
            if(trip?.Riding==true&&!column.West.Active)
            {
                trip.Wound(100);
                Casualty();
            }
            armour.Reserves();
        }
        if(column.Time>columnMessage||lastImpression!=armour.Struck)
        {
            columnMessage=column.Time+3;
            lastImpression=armour.Struck;
            var us=column.West;
            var them=column.East;
            Record.Event("road",$"t={column.Time:f2} guard={Point(us.Tank.State.Feet).ToString("F2")} ork={Point(them.Tank.State.Feet).ToString("F2")} post={us.Destination}:{them.Destination} arrivals={us.Arrivals}:{them.Arrivals} driver={us.Manual} speed={us.Tank.Speed:f2} switches={armTransfers} stops={us.BlockedTicks}:{them.BlockedTicks} rejoin={us.RejoinFailed}:{them.RejoinFailed} recovery={us.Recovery.State}:{them.Recovery.State} link={column.Pass.Owner?.Side??0} shots={us.Tank.Shots}:{them.Tank.Shots} contacts={armour.Struck} rejects={us.Gate.Held}:{them.Gate.Held}");
        }
    }

    void ChangeDriver()
    {
        ForgetWrecks();
        armTransfers++;
        outside=false;
        cupola.Reset();
        fireLatch=secondaryLatch=true;
        player.ClearTrigger();
        player.Interrupt();
        Record.Event("motor",$"on={trip.Riding} position={Point(trip.Feet).ToString("F3")} entry={column.West.Entries} exit={column.West.Exits} handoff={!column.West.RejoinFailed}");
    }

    bool InArmour(Pad p,float dt)
    {
        if(!trip.Riding)
        {
            if(!p.Tap(Button.Use)||rail!=null&&!rail.Public.CheckStreet(true)||!trip.TakeSeat())return false;
            ChangeDriver();
        }
        if(trip.TryDismount())
        {
            ChangeDriver();
            PilotPose();
            sound?.Tick(player,null);
            return true;
        }
        var crew=column.West;
        var t=crew.Tank;
        var lens=cupola.Solve(t,crew.Gate,dt,outside,p.IsDown(Button.Aim),player.Shake<.28f);
        sight=new(lens.Eye,lens.Turn,lens.VerticalFov,lens.Outside);
        if(actor.Root.activeSelf)actor.Root.SetActive(false);
        audioRoot.transform.position=Point(sight.Position);
        rail?.Scout(t.State.Feet,false);
        return true;
    }

    void PresentColumn(V eye,float dt)
    {
        var rival=column.East;
        bool reveal=rival.Active&&(WithinWatch(rival.Tank.State.Feet)||armour.Seen(column.West)||rail?.Guns.SightedGreen==true);
        westTracks.Render(eye,dt,true);
        eastTracks.Render(eye,dt,reveal);
    }

    sealed partial class Running : IDisposable
    {
        readonly Transform root;
        internal readonly ArmourVisual Shape;
        internal readonly MachineAudio Audio;
        readonly Squadron crew;
        internal bool Visible {get;private set;}
        float yaw,rate;
        bool muted;

        internal Running(Session host,int layer,Squadron unit)
        {
            crew=unit;
            bool ork=crew.Side<0;
            root=Item(null,ork?"Kill Bursta":"Baneblade");
            root.gameObject.layer=layer;
            try
            {
                Shape=new ArmourVisual(root,layer,ork,KitFile.Open);
                Audio=new MachineAudio(host.engines,root,ork?Machine.KillBursta:Machine.Baneblade);
                yaw=crew.Tank.Turret;
                root.gameObject.SetActive(false);
            }
            catch{Dispose();throw;}
        }

        internal void Render(V eye,float dt,bool reveal)
        {
            var t=crew.Tank;
            Visible=reveal&&crew.Active&&V.DistanceSquared(eye,t.State.Feet)<1350*1350;
            if(root.gameObject.activeSelf!=Visible)root.gameObject.SetActive(Visible);
            if(Visible){Shape.Tick(t,dt);Remember();}
            rate=dt>0?MathF.IEEERemainder(t.Turret-yaw,2*MathF.PI)/dt:0;
            yaw=t.Turret;
            Pause(false);
        }

        internal void Pause(bool stop)
        {
            bool mute=stop||!Visible;
            if(muted==mute)return;
            muted=mute;
            Audio.Pause(mute);
        }

        internal void Sound(V ear,float dt,bool outside)
        {
            if(!Visible)return;
            var t=crew.Tank;
            var state=new VehicleSound(ear,t.State.Feet+V.UnitY*2.4f,t.State.Velocity,t.Feedback,
                t.Speed<.22f,crew.Active,crew.Manual,false,0,0,0,rate,crew.Manual&&outside);
            Audio.Tick(dt,in state);
        }

        public void Dispose()
        {
            try{try{RetireWreck();}finally{Audio?.Dispose();}}
            finally{try{Shape?.Dispose();}finally{if(root)UnityEngine.Object.Destroy(root.gameObject);}}
        }
    }
}
