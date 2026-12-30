using System;
using Princeps.Transit;
using Princeps.Sunreach;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Session
{
    const int WatchBase=2000;
    readonly record struct WatchSignal(int Serial,int Slot,long Life,int Plane,long Key);
    readonly WatchSignal[] watchSignals=new WatchSignal[64];
    int serial;
    double nextWatch;

    bool SafeAbove(int side,in Discharge shot,float limit)
    {
        var contacts=rail?.Public;
        return side is 1 or -1&&contacts!=null&&contacts.CheckStreet(true)&&
            contacts.Street.Allows(shot,limit,false);
    }

    void StartWatch()
    {
        armour.AirCover=new AirDefence(armour,titan.Priest){
            ClearStreet=SafeAbove,Trigger=WatchReport,Impact=WatchHit};
    }

    // The tracer and later impact can each lose permission. Never point
    // through fog at the aircraft's next life or a replacement in that seat.
    Signs ReviewWatch(int actor,V eye,V origin,V end)
    {
        if(!Playing||trip==null||trip.Dead||armour?.AirCover==null)return Signs.None;
        int id=Math.Abs(actor)-WatchBase;
        if(id<=0)return Signs.None;
        var signal=watchSignals[id%watchSignals.Length];
        if(signal.Serial!=id)return Signs.None;
        var unit=Campaign.Infantry.Roster[signal.Slot];
        var target=armour.AirCover.Planes[signal.Plane];
        bool source=unit.Life==signal.Life&&unit.OnBoard&&titan.Formations.Men[signal.Slot].Shown&&
                    (unit.Side>0||WithinWatch(origin));
        bool sink=target!=null&&target.Present&&target.Key==signal.Key&&
                    (target.Side>0||armour.AirCover.Reported(signal.Plane)||
                    (signal.Plane==1?WithinWatch(end):target.Scout.Located()));
        if(V.DistanceSquared(eye,origin)<.98f)source=false;
        if(V.DistanceSquared(eye,end)<.65f)sink=false;
        if(!source&&!sink)return Signs.None;
        // Both endpoints are part of this shooter's positively identified
        // and clearance-tested line. Never infer the unseen end from a hit.
        if(source&&sink&&unit.Tracking&&unit.Side>0)return Signs.All;
        if(source&&sink&&V.DistanceSquared(eye,end)<40*40&&V.DistanceSquared(eye,origin)<40*40)
            return Signs.All;
        return (source?Signs.Muzzle:0)|(sink?Signs.Hit:0);
    }

    int MarkWatch(in AirShot shot,int craft)
    {
        int id=++serial;
        watchSignals[id%watchSignals.Length]=new(id,shot.Shooter.Slot,shot.Shooter.Life,craft,shot.Mark.Key);
        return shot.Shooter.Side*(WatchBase+id);
    }

    static Discharge Single(in AirShot shot)=>new(0,0,shot.From,shot.Direction,15,0);

    void WatchReport(AirShot shot,int craft)
    {
        if(!Playing)return;
        // The unit's own gun report is played by Fusillade.
        salvoFX?.Fire(MarkWatch(shot,craft),Single(shot),shot.End,ImpactKind.None,Signs.All);
    }

    void WatchHit(AirVolley strike)
    {
        if(strike.Damage<=0)return;
        var s=strike.Shot;
        int i=strike.Plane;
        if(i==0&&Playing&&trip?.Inside==true)
        {
            turbines.Hit(.24f);
            if(WithinWatch(s.From))display?.UnderFire(trip,s.From-trip.Feet);
        }
        else if(i==1&&Playing&&hangar.gameObject.activeInHierarchy)propellers.Hit(.24f);
        if(Playing)salvoFX?.Fire(MarkWatch(s,i),Single(s),strike.Impact,ImpactKind.Metal,Signs.Hit);
        if(strike.Fatal||armour.AirCover.Hits%10==1)
            Record.Event("skyHit",$"clock={s.Time:f3} shooter={s.Shooter.Slot} life={s.Shooter.Life} side={s.Shooter.Side} plane={i} reach={s.Length:f3} hit={strike.Part} loss={strike.Damage} down={strike.Fatal}");
    }

    void WatchTick(float dt)
    {
        var cover=armour.AirCover;
        if(cover==null)return;
        cover.Tick(dt);
        if(cover.Now<nextWatch)return;
        nextWatch=cover.Now+5;
        var men=Campaign.Infantry;
        Record.Event("watch",$"t={cover.Now:f2} ready={men.Watching(1)}:{men.Watching(-1)} reached={men.ReachedWatch} diverted={men.ThreatTurns} locks={cover.Locks} sent={cover.WestShots}:{cover.EastShots} hit={cover.Hits} down={cover.Falls} denied={cover.Screened} spread={cover.PeakError:f6} lift={Campaign.West.Ship.Armour}:{Campaign.East.Ship.Armour}");
    }
}
