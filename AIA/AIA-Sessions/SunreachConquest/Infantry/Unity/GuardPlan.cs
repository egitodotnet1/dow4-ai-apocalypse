using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using KingArt.BattleLib;
using KingArt.BattleLib.AI;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Factions;

namespace Princeps.Ground;

// ModKit 0.5 builds the roster from Astra Militarum's aiProfile at lobby time.
// A local player who goes on foot needs the same roster for the temporary
// planner. Its per-battle registration is scoped to that specific owner and
// board. Lobby entries, the human operator and other registrations stay put.
internal sealed class GuardPlan : IDisposable
{
    const BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    const Faction Guard=Faction.ImperialGuard;
    readonly BattleSlotId slot;
    readonly object battle;
    readonly FieldInfo registry;
    readonly Dictionary<BattleSlotId,Faction> attached;
    readonly IDictionary sessions;
    object entry;
    bool registered;

    static object Table(object state,string name)=>state?.GetType().GetField(name,Instance)?.GetValue(state);
    static Assembly ModKit()
    {
        foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies())
            if(assembly.GetName().Name=="DoW4.ModKit")return assembly;
        throw new InvalidOperationException("Install AIA Guard with ModKit");
    }

    internal static bool Available()
    {
        try
        {
            var kit=ModKit();
            var profiles=kit.GetType("DoW4.ModKit.Core.AiProfiles");
            var setup=kit.GetType("DoW4.ModKit.Gate.SkirmishSetupGate");
            return setup?.GetField("_current",Static)!=null &&
                setup.GetMethod("IsPackFactionSlot",Static)!=null &&
                profiles?.GetField("Sessions",Static)!=null &&
                profiles.GetMethod("Has",Static)?.Invoke(null,new object[]{Guard}) is true;
        }
        catch (Exception) { return false; }
    }

    internal GuardPlan(BattleSlotId local)
    {
        var people=Battle.BattleParticipantSystem;
        if(people==null || local!=people.LocalBattleSlotId || !people.HasHumanOperator(local) ||
            people.HasAIOperator(local) || people.GetFaction(local)!=Guard)
            throw new InvalidOperationException("Only an owned Guard player can delegate");
        slot=local;
        var kit=ModKit();
        var setup=kit.GetType("DoW4.ModKit.Gate.SkirmishSetupGate",true);
        var profiles=kit.GetType("DoW4.ModKit.Core.AiProfiles",true);
        registry=setup.GetField("_current",Static);
        battle=registry?.GetValue(null);
        if(battle==null || setup.GetProperty("BattleActive",Static)?.GetValue(null) is not true ||
            setup.GetProperty("OwnsOfflineReplay",Static)?.GetValue(null) is not false ||
            setup.GetMethod("IsPackFactionSlot",Static)?.Invoke(null,new object[]{slot,Guard,null}) is not true ||
            profiles.GetMethod("Has",Static)?.Invoke(null,new object[]{Guard}) is not true)
            throw new InvalidOperationException("Guard profile is not available in this match");
        attached=Table(battle,"AiSlots") as Dictionary<BattleSlotId,Faction>;
        sessions=profiles.GetField("Sessions",Static)?.GetValue(null) as IDictionary;
        if(attached==null || sessions==null || attached.ContainsKey(slot) || sessions.Contains(slot))
            throw new InvalidOperationException("Guard profile already occupied or incompatible");
    }

    internal void Connect(SkirmishAIPlanner planner)
    {
        var owner=planner.Blackboard;
        if(!ReferenceEquals(battle,registry.GetValue(null)) || planner.BattleSlotId!=slot ||
            owner==null || owner.Faction!=Guard || owner.BattleSlotId!=slot || owner._initialized ||
            sessions.Contains(slot) || attached.ContainsKey(slot))
            throw new InvalidOperationException("Guard planner changed");
        var profiles=ModKit().GetType("DoW4.ModKit.Core.AiProfiles",true);
        var prepare=profiles.GetMethod("PrepareBoard",Static);
        if(prepare==null)throw new InvalidOperationException("No Guard planner adapter");
        attached.Add(slot,Guard);
        registered=true;
        try
        {
            if(prepare.Invoke(null,new object[]{planner,Guard}) is not true || !owner._initialized ||
                owner._currentGamePhase==null || sessions[slot]==null ||
                Table(sessions[slot],"Board") is not IntPtr actual || actual!=owner.Pointer)
                throw new InvalidOperationException("Guard plan did not initialize");
        }
        finally { entry=sessions[slot]; }
        Record.Event("guardProfile",$"step=ready slot={(int)slot} faction={owner.Faction} level={owner.Difficulty} phases={owner._gamePhases?.Count}");
    }

    public void Dispose()
    {
        if(!registered)return;
        registered=false;
        if(!ReferenceEquals(battle,registry.GetValue(null)))return;
        if(entry!=null && ReferenceEquals(sessions[slot],entry))sessions.Remove(slot);
        if(!sessions.Contains(slot) && attached.TryGetValue(slot,out var faction) && faction==Guard)
            attached.Remove(slot);
        Record.Event("guardProfile",$"step=release slot={(int)slot} subscribed={attached.ContainsKey(slot)} cached={sessions.Contains(slot)}");
    }
}
