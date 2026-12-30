using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Factions;
using KingArt.GameLib;
using KingArt.Selection;
using Princeps.Field;
using UnityEngine;
using Vectrics;
using Members=Il2CppSystem.Collections.Generic.List<int>;
using Troop=KingArt.BattleLib.Entities.Unit;
using V=System.Numerics.Vector3;
using Intent=Princeps.Field.Command;
using Vehicles=Assets.Code.Gameplay.Vehicles.VehicleSystem;
using Structures=Assets.Code.Gameplay.Structures.StructureSystem;

namespace Princeps.Ground;

// Camera authority is local. Movement and attacks are always native orders on the current single selection.
internal sealed partial class Control:IDisposable
{
    readonly Game game;
    readonly Battle battle;
    readonly BattleSlotId slot;
    readonly SelectionManager selection;
    readonly Members list=new();
    readonly Members structures=new();
    Intent pilot;
    Troop unit;
    int member=-1;
    float checkAt,nextReport,nextMoveReport;
    float lastHealth;
    Condition condition;
    internal Condition Vitals=>condition;
    readonly DashMove evade=new();
    bool bound;
    int pending=-1;
    float expiry,nextSelection,pendingReady;
    long pendingIdentity;
    int selectAttempts;
    float nextEntryCheck;
    internal bool Pending=>pending>=0;
    internal bool Bound=>bound;
    internal bool Vehicle=>bound && pilot.Kit.Vehicle;
    internal bool Mounted=>Vehicle || riding;
    internal int Id=>bound?pilot.Entity:-1;
    internal long Identity=>bound?unit.Pointer.ToInt64():0;
    internal string Identifier=>bound?pilot.Identifier:"";
    internal Loadout Gear=>bound?pilot.Kit:default;
    internal bool Suited=>bound && hasSuit;
    internal bool PairedKit {get;set;}
    internal void PairVisible(bool active)
    {
        if(!ArmoredHands || !bound) return;
        if(!active) { if(hidden.Count>0) Reveal();return; }
        if(hidden.Count==0) Conceal();
    }
    internal float Health=>lastHealth;
    internal bool InSideView;
    internal string Status {get;private set;}="";
    internal float Until {get;private set;}
    bool hasSuit;
    internal void Tell(string message,float seconds=3)
    {
        Status=message;
        Until=Time.unscaledTime+seconds;
    }
    internal Control(Game owner,string directory)
    {
        game=owner;
        battle=Battle.Instance;
        slot=game.LocalPlayerBattleSlotId;
        selection=KingArt.Battle.BattleManager._selectionManager?.Value?.TryCast<SelectionManager>();
        if(selection==null || !Battle.BattleParticipantSystem.HasHumanOperator(slot))
            throw new InvalidOperationException("Local commander missing");
    }
    internal static Vector2D Plane(Vector3 p)=>Vector2DUtil.ToVector2D(p);
    static Vector3 WorldPos(Vector2D pos)
    {
        var p=Vector2DUtil.ToVector3(pos,0);
        p.y=World.Height(p.x,p.z); return p;
    }
    internal bool Local(int id,out Troop t)
    {
        t=null;
        if(id<0 || !game.IsBattleRunning || game.IsMultiplayerGame || battle.Pointer!=Battle.Instance?.Pointer ||
           !slot.Equals(game.LocalPlayerBattleSlotId)) return false;
        if(Battle.ReserveSystem!=null && Battle.ReserveSystem.IsUnitInReserve(id)) return false;
        if(!battle._unitSystem.TryGetUnit(id,out Troop u) || u==null || u.EntityId!=id || u.BattleSlotId!=slot ||
           !u.IsActive || u.IsMarkedForDelayedDeath || u.MemberCount<=0 || !Loadout.Try(u.Identifier,out var kit)) return false;
        if(kit.Vehicle || u.HasVehicleMember()) return false;
        if(!Battle.CombatSystem.TryGetDamageModel(u.DamageModelId,out var hp) || hp==null || hp.CurrentHealth<=0) return false;
        t=u;return true;
    }
    bool Selected(int id)
    {
        if(selection==null || id<0 || selection.MainSelection!=id || !selection.IsSelected(id)) return false;
        var display=selection.CurrentlySelectedEntities;
        var selected=battle._battleParticipantSystem.LocalOperator?.Selection;
        if(selected==null) return false;
        var actual=selected.SelectedEntityIds;
        return display.Count==1 && display[0]==id && actual!=null && actual.Count==1 && actual[0]==id;
    }
    Participant Validate(int id)
    {
        if(!Local(id,out var u)) return default;
        return new Participant(id,(int)slot,u.Pointer.ToInt64(),u.Identifier,true,Selected(id),true);
    }
    internal bool Valid()=>bound && pilot.Valid(Validate(pilot.Entity));
    internal void ObserveSelection(string step)
    {
        try
        {
            int main=selection.MainSelection;
            var shown=selection.CurrentlySelectedEntities;
            var actual=battle._battleParticipantSystem.LocalOperator?.Selection?.SelectedEntityIds;
            Record.Event("selection",$"step={step} display={shown.Count} main={main} native={actual?.Count??-1} single={Selected(main)} linked={Id}");
        }
        catch(Exception ex) { Record.Fault("selection readback",ex); }
    }
    internal bool Bind(Wardrobe rack)
    {
        int id=selection.MainSelection;
        if(!Selected(id) || !Local(id,out var u)) return false;
        var handle=new Intent(Validate(id));
        if(bound) Unbind();
        unit=u; pilot=handle;
        rank=0;changedSoldier=false;seekSpecialist=0;
        member=unit.GetMemberEntityId(rank);
        hasSuit=rack.Has(unit.Identifier);
        InSideView=false;
        bound=true;
        checkAt=nextReport=nextMoveReport=0;
        condition=default;
        bearingUntil=0;
        lastHealth=ReadHealth(id,out float maximum);
        condition.Read(lastHealth,maximum,Time.unscaledTime);
        evade.Reset();
        ReservePlayer(Id,Identity);
        HoldPosition();
        ResumeSupport();
        Record.Event("take",$"entity={id} type={Identifier} member={member} slot={(int)slot} health={lastHealth} range={u.AttackRange} vehicle={Vehicle} fitted={hasSuit}");
        if(Vehicle)Tell(Title(Identifier)+"     Shift+V   Command     Tab   Switch",3);
        else Until=0;
        CheckDeparture(true);
        return true;
    }
    internal static string Title(string name)=>name switch
    {
        "unit_am_assassin"=>"VINDICARE",
        "unit_imp_guardsman_shocktroop-lasgun"=>"SHOCK TROOPS",
        "unit_imp_guardsman_lasgun_default"=>"GUARD INFANTRY",
        "unit_am_guardsmen_specialweapons"=>"SPECIAL WEAPONS",
        "unit_am_guardsmen"=>"GUARDSMEN",
        "unit_am_mx_assault_intercessors"=>"ASSAULT INTERCESSORS",
        "unit_am_mx_intercessors" or "unit_spm_intercessor_boltrifle_default"=>"INTERCESSORS",
        "unit_am_lemanruss"=>"LEMAN RUSS",
        "unit_am_lemanruss_vanquisher_command"=>"VANQUISHER COMMAND",
        _=>name.Replace("unit_am_","").Replace("unit_imp_","").Replace("unit_spm_","").Replace('_',' ').ToUpperInvariant()
    };

    internal bool Selectable(int id)
    {
        if(!Local(id,out _)) return false;
        var stats=game.BattleView.EntitySystemActor;
        if(stats==null || !stats.TryGetActor(id,out var actor) || actor==null || actor.BattleSlotId!=slot ||
           !actor.IsSelectable) return false;
        return selection.CanBeSelected(id,out _,out var team) && team==slot;
    }

    internal bool Request(int id)
    {
        if(!Local(id,out var next) || Pending) return false;
        if(bound && id==Id) return false;
        Unbind();
        pending=id;
        pendingIdentity=next.Pointer.ToInt64();
        ReservePlayer(id,pendingIdentity);
        expiry=Time.unscaledTime+7;
        selectAttempts=0;pendingReady=-1;
        nextSelection=nextEntryCheck=Time.unscaledTime;
        Record.Event("select","requested owned entity "+id);
        return true;
    }
    internal bool Pick(bool nearest,V eye,bool vehicleOnly=false)
    {
        if(Pending) return false;
        int winner=Candidate(nearest,eye,vehicleOnly);
        if(winner>=0) return Request(winner);
        Tell(nearest?"No friendly unit in reach":"Recruit troops at HQ, select one, then press V");
        return false;
    }
    internal int Candidate(bool nearest,V eye,bool vehicleOnly)
    {
        list.Clear();battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,list);
        int winner=-1,first=-1;
        float best=nearest?Hull.DriveRadius:float.PositiveInfinity;
        for(int i=0;i<list.Count;i++)
        {
            int id=list[i];
            if(id==Id || !Local(id,out var t)) continue;
            if(vehicleOnly && !t.HasVehicleMember()) continue;
            if(nearest)
            {
                float range=Hull.InteractionRange(eye,WorldPos(t.Position).N(),t.UnitRadius);
                if(range>=best) continue;
                winner=id;best=range;
            }
            else
            {
                if(first<0 || id<first) first=id;
                if(id>Id && (winner<0 || id<winner)) winner=id;
            }
        }
        return winner<0?first:winner;
    }
    internal bool ReadyToBind()
    {
        if(!Pending) return false;
        float now=Time.unscaledTime;
        if(!Local(pending,out var unit) || unit.Pointer.ToInt64()!=pendingIdentity)
            throw new InvalidOperationException("Requested unit left the battlefield");
        if(Selected(pending)) { pending=-1;return true; }
        if(now>expiry) throw new InvalidOperationException("Selection not acknowledged");
        if(now<nextSelection) return false;
        bool allowed=Selectable(pending);
        if(Record.Inspect && now>=nextEntryCheck)
        {
            nextEntryCheck=now+.55f;
            Record.Event("selectable",$"candidate={pending} ready={allowed} attempts={selectAttempts} main={selection.MainSelection}");
        }
        if(!allowed) {pendingReady=-1;nextSelection=now+.1f;return false;}
        if(pendingReady<0) pendingReady=now;
        if(now-pendingReady<.075f) return false;
        if(selectAttempts>=3) return false;
        // A fresh unit can precede its presentation. Never alter the native operator selection directly.
        selectAttempts++;
        selection.SelectEntity(pending,true);
        nextSelection=now+.57f;
        return false;
    }

    internal Vector3 Foot()
    {
        if(!bound) throw new InvalidOperationException("No binding");
        if(riding && VehicleValid(carrier,vehicleIdentity,out var car)) return WorldPos(car.Position);
        int at=LocateSoldier();
        if(at>=0 && battle._unitSystem.TryGetMemberPosition(Id,at,out var next)) return WorldPos(next);
        return WorldPos(unit.Position);
    }
    internal bool Refresh()
    {
        if(!bound) return true;
        if(riding || entering) return Boarding();
        if(Time.unscaledTime<checkAt) return true;
        checkAt=Time.unscaledTime+.08f;
        if(!Valid()) return false;
        if(LocateSoldier()<0 && !FollowSoldier(0,"loss")) return false;
        CheckDeparture(false);
        CheckSquad();
        if(hidden.Count==0 && hasSuit) Conceal();
        lastHealth=ReadHealth(Id,out float maximum);
        if(condition.Read(lastHealth,maximum,Time.unscaledTime) && Record.Inspect && Time.unscaledTime>=nextPulse)
        {
            Record.Event("wounded",$"squad={Id} health={lastHealth:0.0} max={maximum:0.0} impact={condition.Served:0.00}");
            nextPulse=Time.unscaledTime+.6f;
        }
        AuditHit();
        if(Time.unscaledTime>=nextReport)
        {
            nextReport=Time.unscaledTime+.7f;
            Record.Event("pilot",$"id={Id} member={member} position={Foot()} hp={lastHealth:0.0} outgoing={Applied(Id):0.00}");
        }
        return lastHealth>0;
    }

    void Reveal()
    {
        ReleaseHands();
        RestoreMask();
    }
    public void Dispose()
    {
        GiveBack();
        ReleaseModels();
        EndAssistance();
        Unbind();
        pending=-1;
    }

    internal void Unbind()
    {
        ReturnPace();
        if(!bound) return;
        int id=Id;
        try
        {
            if(pilot.Stop(Validate(id))) game.Halt();
            StopAttack(true);
            RestoreStyle();
            AuditHit();
        }
        catch(Exception ex){ Record.Fault("orders released",ex); }
        finally
        {
            Reveal(); ResetRide();PairedKit=BoltKit=false;
            pilot=null;unit=null;bound=false;member=-1;hasSuit=false;Departing=false;
            lastVictim=controlledAttack=-1;attribution.Clear();
            former=null;
            if(Assistance)
            {
                // Give the last controlled squad time to receive its release and finish any orders.
                considered.TryGetValue(id,out var reserved);
                considered[id]=Math.Max(reserved,Time.time+4.5f);
                Record.Event("supportSwitch",$"stage=leaving squad={id} assisting={assisting}");
            }
            ConfirmedAt=-100;ConfirmedDamage=0;
            rifleTarget=-1;rifleUntil=-1;shotWindow=default;
            Record.Event("handover","native combat and orders continue for "+id);
        }
    }
    internal void Drive(Runner player,World world,float side,float forward,bool sprint)
    {
        if(!bound || Pending || entering) return;
        if(riding) { AtWheel(player,world,side,forward);return; }
        float t=Time.unscaledTime;
        var dir=V.Transform(new V(side,0,forward),player.Facing);
        var from=WorldPos(unit.Position);
        bool dash=false;
        bool carrying=false;
        if(!Vehicle)
        {
            if(evade.Check(player,from.N(),t,dir,pilot.Moving,out var steer)) return;
            if(steer.HasValue) { dir=steer.Value;dash=true; }
            else if(player.CarriedOrder(out var momentum))
            {
                dir=momentum;
                carrying=true;
            }
        }
        if(dir.LengthSquared()<.01f)
        {
            if(pilot.Moving && pilot.Stop(Validate(Id))) game.Halt();
            StopAttack(false);
            return;
        }
        dir=V.Normalize(dir);
        float length=Vehicle?8.5f:dash?player.Limits.DashLength:sprint?5.8f:3.6f;
        if(!pilot.Walk(Validate(Id),dir,t,dash)) return;
        for(float d=length;d>.6f;d-=.55f)
        {
            var to=from+dir.U()*d;
            if(!world.Ground(to.N(),out _) || (dash || carrying) && !evade.Clear(world,from.N(),dir,d)) continue;
            if(dash)
            {
                evade.Accept(player,from.N(),to.N(),Time.unscaledTime);
                Record.Event("evade",$"unit={Id} from={from} to={to} pace=native");
            }
            game.Move(Plane(to),Plane(dir.U()),-1,false);
            controlledAttack=-1;
            if(t>=nextMoveReport)
            {
                nextMoveReport=t+.75f;
                Record.Event("move",$"entity={Id} start={from} goal={to} sprint={sprint}");
            }
            return;
        }
        if(dash) evade.Cancel();
        if(pilot.Stop(Validate(Id))) game.Halt();
    }
}
