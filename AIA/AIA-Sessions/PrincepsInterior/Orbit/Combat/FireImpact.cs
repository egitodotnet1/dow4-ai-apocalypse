using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Public.Combat;
using Princeps.Sunreach;
using Princeps.Transit;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;
using Split=KingArt.BattleLib.Systems.IManableStructureSystem.IDamageSplitProvider;

namespace Princeps.Ground;

internal sealed partial class Contacts
{
    // The cheap candidate pass uses the current public occupation map. Run
    // the complete native terrain, collider and building check on commitment
    // and again on arrival, including when the recipient is a local tank.
    public bool Lane(int team,in RailTarget target,in Battery.Ray ray,float distance,bool final)
    {
        if(!target.Approved||target.Side!=-team||!Active()||!CheckStreet(final))return false;
        bool native=target.Key>0;
        Identity witness=default;
        if(native&&(!known.TryGetValue((int)(target.Key>>32),out witness)||witness.Serial!=target.Key))return false;
        if(!Street.RailLane(ray,distance,native?witness.Key.Unit:0))return false;
        if(!final)return true;
        try
        {
            if(CoveredBySite(new UnityEngine.Ray(Point(ray.Origin),Point(ray.Axis)),distance))
                return Reject("structure");
            bool vehicle=target.Kind is RailKind.Armour or RailKind.Aircraft or RailKind.Titan;
            var model=native?Control.Part(witness.Key.Unit,witness.Key.Member,vehicle):null;
            if(!field.ClearShot(ray.Origin,ray.Axis,distance,null,model,out var stop))return Reject(stop);
            Stop="open";
            return true;
        }
        catch(Exception e)when(Record.ListRead(e)){return Reject("updating");}
    }

    int RefuseRail(){FieldVeto++;return 0;}

    // One real hit on a single native damage model. DW4 retains its immunity,
    // death and attached-member rules. Never destroy objects or bill a second
    // unit to make up for a save, an interrupted charge or an invalid contact.
    public int Destroy(int team,in RailTarget contact,in RailShot shot)
    {
        if(contact.Key!=shot.Key||team!=shot.Side||shot.Kind!=contact.Kind||
           !Live(team,contact,out var unit,out var health,out var live))return RefuseRail();
        bool heavy=live.Kind is RailKind.Armour or RailKind.Titan or RailKind.Aircraft;
        float extent=heavy?Math.Clamp(unit.UnitRadius,.9f,18f):.78f;
        var beam=new Battery.Ray(shot.Origin,shot.Axis);
        if(V.DistanceSquared(live.Point,shot.Impact)>extent*extent||beam.Error(live.Point)>extent)
            return RefuseRail();
        int id=unit.EntityId;
        int members=unit.MemberCount;
        float before=health.CurrentHealth;
        float maximum=Math.Max(before,health.MaxHealth);
        float pierce=Math.Max(100,health.Armor+1);
        if(!(maximum>0&&maximum<=100_000_000&&pierce<=100_000))return RefuseRail();
        float power=Math.Max(2350,maximum*8);
        var cause=DamageCause.None;
        health.ApplyHitDamage(Control.Plane(Point(shot.Origin)),power,pierce,100,split.Cast<Split>(),
            DamageFlags.InvulnerabilitySaveAsDamageReduction,ref cause);
        float after=health.CurrentHealth;
        bool lethal=after<=0||unit.IsMarkedForDelayedDeath;
        if(lethal)FieldKills++;else FieldSurvivors++;
        Record.Event("railDamage",$"shot={shot.Number} owner={team} tick={battle.CurrentTick} kind={shot.Kind} unit={id} members={members} hp={before:f2}->{after:f2} lethal={lethal} range={shot.Range:f2}");
        return float.IsFinite(after)&&after<before?(int)Math.Ceiling(before-Math.Max(after,0)):0;
    }
}
