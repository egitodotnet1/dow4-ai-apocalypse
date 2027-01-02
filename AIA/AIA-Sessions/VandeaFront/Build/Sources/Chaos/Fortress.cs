// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using Battle=KingArt.BattleLib.Battle;
using Damage=KingArt.BattleLib.Combat.DamageModel;
using Impact=KingArt.BattleLib.Public.Combat.DamageCause.DamageType;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
namespace Demeisen.Chaos;

internal static class Fortress {
    static Defences rules;
    sealed record Snapshot(IntPtr Game,int Tick,Dictionary<int,Protection> Sites);
    static Snapshot live;
    static ResistanceSamples samples=new();
    static readonly HashSet<string> news=new();
    internal static void Attach(Harmony h){
        var existing=AccessTools.TypeByName("DoW4UAPort.DamageTaken");
        if(existing==null||AccessTools.Field(existing,"Enabled")?.GetValue(null) is not true)return;
        var data=new Defences(Path.Combine(Plugin.Pack,"aia-research-costs.json"));
        var apply=AccessTools.Method(typeof(Damage),"ApplyDamageTypeResistance");
        if(apply==null)throw new MissingMethodException("structure resistance");
        h.Patch(apply,postfix:new HarmonyMethod(typeof(Fortress),nameof(After)));
        rules=data;
        Plugin.Logbook.LogInfo("Chaos | structure protection active for ten research ranks");
    }
    internal static void Reset(){
        Volatile.Write(ref live,null);
        Volatile.Write(ref samples,new ResistanceSamples());
        news.Clear();
    }
    // Called only by the single-player simulation scan in Arsenal.
    internal static Dictionary<string,Protection> Read(Battle b,Slot sl){
        if(rules==null||b._isMultiplayerGame||b._researchSystem==null)return null;
        return rules.Completed(key=>b._researchSystem.IsResearched(sl,key));
    }
    internal static void Publish(IntPtr game,int tick,Dictionary<int,Protection> buildings){
        if(rules==null)return;
        Volatile.Write(ref live,buildings.Count==0?null:new Snapshot(game,tick,buildings));
        foreach(var pair in buildings){
            var p=pair.Value;
            if(news.Add(p.Name+"#"+p.Count))
                Plugin.Logbook.LogInfo($"Chaos | fortification {p.Name} rank {p.Count} example #{pair.Key} ranged x{p.Factor(1):F6} other x{p.Factor(2):F6}");
        }
        Volatile.Read(ref samples).Read(hit=>
            Plugin.Logbook.LogInfo($"Chaos | protection hit #{hit.Id} {hit.Site} rank {hit.Rank} kind {hit.Type} incoming {hit.Initial:F4} applied {hit.Output:F4}"));
    }
    static void After(Damage __instance,ref float __0,Impact __1){
        var state=Volatile.Read(ref live);
        if(state==null||!(__0>0f)||!float.IsFinite(__0))return;
        try{
            int id=__instance.EntityId;
            if(!state.Sites.TryGetValue(id,out var row))return;
            var battle=Battle.Instance;
            if(battle==null||battle.Pointer!=state.Game||battle._isMultiplayerGame||battle.CurrentTick<state.Tick)return;
            float old=__0;
            __0*=row.Factor((int)__1);
            Volatile.Read(ref samples).Offer(row.Name,id,row.Count,(int)__1,old,__0);
        }catch(Exception){/* Missing entity during battle teardown. */}
    }
}
