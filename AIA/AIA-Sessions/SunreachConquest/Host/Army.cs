using System;
using KingArt.BattleLib;
using KingArt.BattleLib.AI;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Config.OperatorConfigs;
using UnityEngine;

namespace Princeps.Ground;

// One period of first-person control. Never replace the human operator, take
// another team's planner, or stop an AI that wasn't created by this lease.
internal sealed partial class Control
{
    const AIDifficulty highest=AIDifficulty.VeryHard;
    AISystem command;
    GuardPlan profile;
    SkirmishAIPlanner staff;
    int reserved=-1;
    long reservedIdentity;
    int commander=-1;
    internal bool Commanded=>staff!=null;
    bool SameMatch()=>battle!=null && game.IsBattleRunning && !game.IsMultiplayerGame &&
        Battle.Instance?.Pointer==battle.Pointer && Battle.AiSystem?.Pointer==command?.Pointer;
    bool Mine()=>staff!=null && SameMatch() &&
        command.TryGetSkirmishAIPlanner(slot,out var p) && p!=null && p.Pointer==staff.Pointer &&
        p.BattleSlotId==slot;

    internal void TakeArmy(HandoverClock trace=null)
    {
        if(staff!=null || game.IsMultiplayerGame || !game.IsBattleRunning ||
           Battle.Instance?.Pointer!=battle.Pointer || game.LocalPlayerBattleSlotId!=slot)return;
        command=Battle.AiSystem;
        var owner=Battle.BattleParticipantSystem;
        if(command==null || owner==null || !owner.HasHumanOperator(slot) || owner.HasAIOperator(slot) ||
           !ConquestLobby.Friendly(owner.GetFaction(slot)) || command._planners.ContainsKey(slot) ||
           command.TryGetSkirmishAIPlanner(slot,out _))
        {
            Record.Event("armyUnavailable",$"stage=initial local={(int)slot}");
            return;
        }
        commander=owner.LocalOperatorId;
        try
        {
            Record.Event("army",$"step=start slot={(int)slot} tick={battle.CurrentTick} operator={commander} focus={Id} level={highest} count={command._skirmishAICount}");
            trace?.Mark("ownership");if(owner.GetFaction(slot)==Faction.ImperialGuard)profile=new GuardPlan(slot);trace?.Mark("profile");
            try { command.LateEnableAi(slot,highest); }
            finally
            {
                if(SameMatch() && command.TryGetSkirmishAIPlanner(slot,out var p) && p!=null && p.BattleSlotId==slot)
                    staff=p;
            }
            if(!Mine() || staff.Blackboard==null || staff.Blackboard.Difficulty!=highest ||
               !owner.HasHumanOperator(slot) || owner.LocalOperatorId!=commander)
                throw new InvalidOperationException("Local army planner did not confirm Very Hard");
            trace?.Mark("planner");StartOrders();
            ReservePlayer(Pending?pending:Id,Pending?pendingIdentity:Identity);
            trace?.Mark("orders");profile?.Connect(staff);trace?.Mark("connect");
            Record.Event("army",$"step=active slot={(int)slot} tick={battle.CurrentTick} operator={owner.LocalOperatorId} human={owner.HasHumanOperator(slot)} aiOperator={owner.HasAIOperator(slot)} level={staff.Blackboard.Difficulty} count={command._skirmishAICount}");
            HoldPosition();
        }
        catch(Exception ex)
        {
            Record.Event("armyUnavailable",ex.GetType().Name+" "+ex.Message);
            GiveBack();
        }
    }

    void ReservePlayer(int wanted,long key)
    {
        if(!Commanded || reserved==wanted && reservedIdentity==key)return;
        if(!Mine())throw new InvalidOperationException("Army changed hands");
        if(wanted>=0)
        {
            if(!Local(wanted,out var selected) || selected.Pointer.ToInt64()!=key)
                throw new InvalidOperationException("Infantry selection changed");
            command.LockUnit(wanted,slot);
        }
        int old=reserved;
        long previous=reservedIdentity;
        reserved=wanted;
        reservedIdentity=key;
        if(old>=0 && old!=wanted && Local(old,out var was) && was.Pointer.ToInt64()==previous)
            command.UnlockUnit(old,slot);
        Record.Event("army",$"step=protect slot={(int)slot} tick={battle.CurrentTick} old={old} focus={reserved}");
    }

    internal void GiveBack()
    {
        if(!Commanded && profile==null)return;
        try
        {
            if(!Mine())return;
            try { ReservePlayer(-1,0); }
            catch(Exception ex) { Record.Fault("release soldier",ex); }
            if(!Mine())return;
            try { command.LateDisableAi(slot); }
            finally
            {
                if(Mine())command.DisableUpdate(slot);
            }
            var owner=Battle.BattleParticipantSystem;
            Record.Event("army",$"step=return slot={(int)slot} tick={battle.CurrentTick} operator={owner.LocalOperatorId} human={owner.HasHumanOperator(slot)} planner={command.TryGetSkirmishAIPlanner(slot,out _)} count={command._skirmishAICount}");
        }
        catch(Exception ex) { Record.Fault("return army",ex); }
        finally
        {
            EndOrders();
            try { profile?.Dispose(); }
            catch(Exception ex) { Record.Fault("release Guard plan",ex); }
            profile=null;staff=null;command=null;reserved=-1;reservedIdentity=0;
        }
    }

    float nextSurvey;
    internal bool CheckArmy()
    {
        if(!Commanded)return true;
        if(Time.unscaledTime<nextSurvey)return true;
        nextSurvey=Time.unscaledTime+.2f;
        if(filterFault || !Mine() || staff.Blackboard.Difficulty!=highest || slot!=game.LocalPlayerBattleSlotId ||
            !Battle.BattleParticipantSystem.HasHumanOperator(slot) || Battle.BattleParticipantSystem.LocalOperatorId!=commander)
            return false;
        return true;
    }
}
