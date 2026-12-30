// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using Battle=KingArt.BattleLib.Battle;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Slots=Il2CppSystem.Collections.Generic.List<int>;
using Unit=KingArt.BattleLib.Entities.Unit;
using Counts=System.Collections.Generic.Dictionary<string,int>;
namespace Demeisen.Chaos;

// Project card costs in the existing UA capacity calculation. No population,
// queue, cooldown, caster, payment, or spawn action is written by this adapter.
internal static class PayloadCaps {
    delegate Counts Population(Battle battle,Slot slot,out int queued);
    delegate float Capacity(Battle battle,Slot slot,string pool,string kind);
    static Population count;
    static Action<Battle> fresh;
    static Capacity capacity;
    static PayloadRules book;
    static HashSet<int> done;
    static FieldInfo enabled;
    static int reported;
    static volatile bool ready;
    [ThreadStatic] static Slots scratch;
    static volatile Receipt settled;
    sealed record Receipt(nint Battle,long Seed,int Tick,HashSet<int> Completed);
    static MethodInfo Method(Type host,string name,Type model,params Type[] args){
        var m=AccessTools.Method(host,name,args);
        return m!=null&&m.IsStatic&&m.ReturnType==model?m:throw new MissingMethodException(host.FullName,name);
    }
    internal static void Attach(Harmony h){
        var host=AccessTools.TypeByName("DoW4UAPort.Caps");
        if(host==null||!SharedWard.Compatible(host.Assembly.GetName().Name,host.Module.ModuleVersionId))return;
        var spells=host.Assembly.GetType("DoW4UAPort.Spells",true);
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Plugin.Pack,"aia-research-costs.json")));
        Bind(h,host,spells,PayloadRules.Read(doc.RootElement));
    }
    internal static void Bind(Harmony h,Type caps,Type spells,PayloadRules rules){
        ready=false;book=rules;settled=null;
        var counts=Method(caps,"Count",typeof(Counts),typeof(Battle),typeof(Slot),typeof(int).MakeByRefType());
        fresh=Method(caps,"Fresh",typeof(void),typeof(Battle)).CreateDelegate<Action<Battle>>();
        var lookup=Method(caps,"KeyFor",typeof(string),typeof(string));
        var canStart=Method(spells,"CanStart",typeof(bool),typeof(Battle),typeof(Slot),typeof(string));
        var ai=Method(spells,"AiWants",typeof(bool),typeof(Battle),typeof(Slot),typeof(string));
        var tick=Method(spells,"Tick",typeof(void),Type.EmptyTypes);
        capacity=Method(caps,"CapOf",typeof(float),typeof(Battle),typeof(Slot),typeof(string),typeof(string)).CreateDelegate<Capacity>();
        done=AccessTools.Field(spells,"Done")?.GetValue(null) as HashSet<int>??throw new MissingFieldException("Spells.Done");
        enabled=AccessTools.Field(caps,"Enabled");
        if(enabled==null||!enabled.IsStatic||enabled.FieldType!=typeof(bool))throw new MissingFieldException("Caps.Enabled");
        void Observe(MethodInfo method,string after)=>h.Patch(method,postfix:new HarmonyMethod(typeof(PayloadCaps),after));
        Observe(lookup,nameof(Identify));Observe(tick,nameof(Complete));
        Observe(counts,nameof(Counted));
        count=counts.CreateDelegate<Population>();
        Observe(canStart,nameof(Admit));Observe(ai,nameof(Admit));
        ready=true;
        Plugin.Logbook.LogInfo($"Chaos | capacity monitoring {book.Routes.Count} delivery routes");
    }

    // Only extend the helper's blank lookup for cards and mark sources it
    // otherwise ignores. This lets it include each real production queue.
    static void Identify(string __0,ref string __result){
        if(!ready||!string.IsNullOrEmpty(__result))return;
        string id=CardId.Resolve(__0,book.Watch);
        if(id!=null)__result=id;
    }
    static bool Local(Battle battle,Slot slot){
        if(!ready||battle==null||battle._isMultiplayerGame||(int)slot<1)return false;
        var owner=battle._battleParticipantSystem;
        return owner!=null&&owner.IsBattleSlotIdValid(slot)&&(int)owner.GetFaction(slot)==6;
    }
    // The host mutates Done on the main thread. Publish a snapshot only when
    // a new spell resolved. Never enumerate a live mutable set in a simulation read.
    static void Complete(){
        try{
            var battle=Battle.Instance;
            if(!ready||battle==null||battle._isMultiplayerGame||done.Count==0){settled=null;return;}
            var last=settled;
            if(last!=null&&last.Battle==battle.Pointer&&last.Seed==battle.RandomSeed&&
               last.Tick<=battle.CurrentTick&&last.Completed.Count==done.Count)return;
            settled=new Receipt(battle.Pointer,battle.RandomSeed,battle.CurrentTick,new HashSet<int>(done));
        }catch(Exception e){settled=null;Plugin.Warn("completed summon read",e);}
    }
    static Counts Finished(Battle b,Slot slot,Counts live){
        var state=settled;
        if(state==null||state.Battle!=b.Pointer||b.RandomSeed!=state.Seed||b.CurrentTick<state.Tick)return null;
        var units=b._unitSystem;if(units==null)return null;
        var ids=scratch??=new Slots();ids.Clear();
        units.GetBattleSlotUnitsEntityIds(slot,ids);
        Counts result=null;
        for(int i=0;i<ids.Count;i++){
            int id=ids[i];
            if(!state.Completed.Contains(id)||!units.TryGetUnit(id,out Unit member)||member==null||
               member.EntityId!=id||member.BattleSlotId!=slot||member.MemberCount<=0)continue;
            var key=CardId.Resolve(member.Identifier,book.Routes);
            if(key==null||!live.ContainsKey(key))continue;
            result??=new(StringComparer.Ordinal);result[key]=result.GetValueOrDefault(key)+1;
        }
        return result;
    }
    static void Counted(Battle __0,Slot __1,Counts __result){
        try{
            if(!ready||__result==null||!book.Active(__result)||!Local(__0,__1))return;
            // The AI reads status and may ask about a spell before its first
            // purchase, which normally starts the host's new battle state.
            if(Battle.Instance?.Pointer!=__0.Pointer)return;
            fresh(__0);
            book.Project(__result,Finished(__0,__1,__result));
        }catch(Exception e){Plugin.Warn("summon slots",e);}
    }
    static void Admit(Battle __0,Slot __1,string __2,ref bool __result){
        if(!ready||!__result)return;
        var key=CardId.Resolve(__2,book.Routes);
        if(key==null)return;
        try{
            if(!Local(__0,__1)||!(bool)enabled.GetValue(null))return;
            if(Battle.Instance?.Pointer!=__0.Pointer)return;
            fresh(__0);
            var n=count(__0,__1,out _);
            string why=book.Blocked(book.Routes[key],n,(pool,kind)=>capacity(__0,__1,pool,kind));
            if(why==null)return;
            __result=false;
            if(reported++<48)Plugin.Logbook.LogInfo($"Chaos | held {(int)__1} {key} {why}");
        }catch(Exception e){__result=false;Plugin.Warn("summon admission",e);}
    }
}