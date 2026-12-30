using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Control;
using KingArt.BattleLib.Entities.Control;
using Princeps.Field;
using UnityEngine;
using Members=Il2CppSystem.Collections.Generic.List<int>;
using Troop=KingArt.BattleLib.Entities.Unit;

namespace Princeps.Ground;

// Extra tactical help is opt-in for one period of first-person control. No selection changes, production or spending.
internal sealed partial class Control
{
    internal bool Assistance {get;private set;}
    float thinkAt;
    readonly Dictionary<int,float> considered=new();
    readonly Members candidates=new();
    readonly Members objectives=new(),sent=new();
    float nextObjective;
    float nextIdle;
    readonly Dictionary<int,float> orderedPoints=new();
    bool off;
    CombatStyle? former;
    void ResumeSupport()
    {
        if(!Assistance)return;
        if(escort.Leader!=Id)ReleaseEscort("handover");
        // Reacquiring the responder hands that soldier to the player immediately.
        if(assisting==Id)ClearSupportView();
        thinkAt=Math.Max(thinkAt,Time.time+.45f);
        Record.Event("supportSwitch",$"stage=joined squad={Id} assisting={assisting} enabled={Assistance}");
    }
    void EndAssistance()
    {
        if(Assistance)Record.Event("supportExit",$"squad={Id} stopNewOrders=True");
        Assistance=false;
        ClearSupportView();
    }
    internal void ToggleSupport()
    {
        if(!Assistance && (!Bound || Passenger || off)) { Tell("Take control of a squad to request support");return; }
        Assistance=!Assistance;
        ClearSupportView();
        if(Assistance) thinkAt=nextObjective=nextEscort=0;
        Tell(Assistance?"Squad support on     F8 or V to stop":"Squad support off");
        Record.Event("support","enabled="+Assistance+" unit="+Id);
    }
    void Style(bool close)
    {
        if(Vehicle || !bound || !Valid() || !Battle.UnitSystem.CanChangeCombatStyle(unit.UnitId)) return;
        var system=Battle.BehaviourSystem;
        var desired=system.GetDesiredCombatStyle(Id);
        var want=close?CombatStyle.Melee:CombatStyle.Ranged;
        if(desired==want || !close && !former.HasValue && !PairedKit) return;
        former??=desired;
        game.ChangeCombatStyle(want);
        Record.Event("stance",$"entity={Id} requested={want} previous={desired}");
    }
    void RestoreStyle()
    {
        var was=former;former=null;
        if(!was.HasValue || !bound || !Valid() || was.Value==CombatStyle.None) return;
        if(Battle.BehaviourSystem.GetDesiredCombatStyle(Id)!=was.Value) game.ChangeCombatStyle(was.Value);
    }

    bool Idle(Troop t,float distance,float time,bool following=false)
    {
        int id=t.EntityId;
        if(!Support.Infantry(t.Identifier)) return false;
        if(!Battle.BehaviourSystem.TryGetBehaviourInfos(id,out _,out _,out var stance,out _,
                out var order,out var state,out bool blocked)) return false;
        bool inUse=Battle.OrderSystem.HasActiveOrder(id)||Battle.OrderSystem.HasQueuedOrder(id)||
                   game.BattleView.OrderQueueSystemActor.HasUnitQueuedOrders(id);
        bool clear=order is UnitOrderType.DoNothing or UnitOrderType.Defensive or UnitOrderType.Aggressive;
        bool free=state==UnitStateType.Idle && stance!=CombatStance.Stationary && !blocked && clear;
        bool fighting=Battle.CombatSystem.IsInCombat(id,WeaponIterationMode.IncludeMembers,CombatInteractionType.Combat);
        if(Record.Inspect && time>=nextIdle)
        {
            nextIdle=time+2;
            Record.Event("reserve",$"responder={id} idle={free} active={inUse} fighting={fighting} order={order} state={state} stance={stance} blocked={blocked} dist={distance:0.0}");
        }
        considered.TryGetValue(id,out var after);
        return Support.Available(id,Id,t.BattleSlotId==slot,t.IsActive && !t.IsMarkedForDelayedDeath,
                                  t.HasVehicleMember(),free,inUse,fighting,distance,time,after,
                                  following && escort.Matches(Id,id,t.Pointer.ToInt64()));
    }

    internal void Assist(World terrain)
    {
        float now=Time.time;
        if(!Assistance || !Bound || Passenger || Pending || entering || off) return;
        bool due=assisting>=0 && now>=reviewAt || escort.Unit>0 && now>=escortAt;
        if(!due && now<thinkAt) return;
        try
        {
            if(!Valid()) return;
            Progress(now);
            FollowLeader(terrain,now);
            if(now<thinkAt) return;
            thinkAt=now+1.6f;
            var home=terrain.Home;
            var here=WorldPos(unit.Position);
            var visible=game.BattleView.UnitSystemActor.GetAllUnitEntityIDs();
            float best=float.PositiveInfinity;
            int threat=-1;
            Vector3 guard=default,goal=default;
            for(int i=0;i<visible.Count;i++)
            {
                int id=visible[i];
                if(!Enemy(id) || !battle._unitSystem.TryGetUnit(id,out Troop enemy) || enemy==null ||
                   !enemy.IsActive || enemy.IsMarkedForDelayedDeath) continue;
                var p=WorldPos(enemy.Position);
                float baseThreat=Vector3.Distance(p,home),squadThreat=Vector3.Distance(p,here);
                if(!Support.Threat(baseThreat,squadThreat,out var defend,out float weight) || weight>=best) continue;
                best=weight;threat=id;goal=p;guard=defend?home:here;
            }
            if(threat<0)
            {
                if(assisting<0) Secure(terrain,home,here,now);
                if(assisting<0) Reinforce(terrain,here,now);
                return;
            }
            candidates.Clear();
            battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,candidates);
            float nearest=100;
            int receiver=-1;
            long identity=0;
            for(int j=0;j<candidates.Count;j++)
            {
                int key=candidates[j];
                if(key==Id || key==escort.Unit && escortBusy || selection.IsSelected(key) || !Local(key,out var friendly) || friendly.HasVehicleMember() || !Support.Infantry(friendly.Identifier)) continue;
                float d=Vector3.Distance(WorldPos(friendly.Position),guard);
                if(d>=nearest || !Idle(friendly,d,now)) continue;
                receiver=key;identity=friendly.Pointer.ToInt64();nearest=d;
            }
            if(receiver<0) return;
            Vector3 rally=Vector3.Lerp(guard,goal,.61f);
            if(!terrain.Ground(rally.N(),out _) || !Enemy(threat) || !Valid() ||
               !Local(receiver,out var responder) || responder.Pointer.ToInt64()!=identity ||
               !Idle(responder,nearest,now) || selection.IsSelected(receiver)) return;
            // The receiver is explicit and the destination is fixed. Losing sight cannot turn the order into a chase.
            var one=new Members();one.Add(receiver);
            Battle.OrderSystem.AddAttackMoveToOrder(one,Plane(rally),OrderExecutionType.Queue);
            if(receiver==escort.Unit) ReleaseEscort("defending");
            assisting=receiver;objective=-1;reviewAt=now+.30f;sentFrom=WorldPos(responder.Position);
            helpTask=guard==home?"BASE DEFENSE":"COVERING";
            involved=responder.Pointer.ToInt64();
            considered[receiver]=now+12;
            thinkAt=now+3.4f;
            Record.Event("supportOrder",$"pilot={Id} responder={receiver} visible={threat} rally={rally}");
        }
        catch(Exception ex) { off=true;Assistance=false;ReleaseEscort("fault");Record.Fault("optional support",ex); }
    }
}
