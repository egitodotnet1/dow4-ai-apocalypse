// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Threading;
using HarmonyLib;
using KingArt.BattleLib.Public.Stats;
using Battle=KingArt.BattleLib.Battle;
using Damage=KingArt.BattleLib.Combat.DamageModel;
using Flags=KingArt.BattleLib.DamageFlags;
using Impact=KingArt.BattleLib.Public.Combat.DamageCause.DamageType;
using Heal=KingArt.BattleLib.Control.Actions.HealUnitAction;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Unit=KingArt.BattleLib.Entities.Unit;
using Which=KingArt.BattleLib.Combat.UnitAttachmentTargeting;
using Units=Il2CppSystem.Collections.Generic.List<int>;

namespace Demeisen.Chaos;

internal static class HideDriver {
    static HideClock[] cycles;
    static HideWindow[] active;
    static Units ids;
    static IntPtr match;
    static int last=-1,seed,news;
    internal static void Attach(Harmony harmony){
        var data=HideRules.Read(Path.Combine(Plugin.Pack,"aia-research-costs.json"));
        var step=AccessTools.Method(typeof(StatsSystem),"Update",Type.EmptyTypes);
        var hit=AccessTools.Method(typeof(Damage),"ApplyDamageTypeResistance",
            new[]{typeof(float).MakeByRefType(),typeof(Impact),typeof(Flags)});
        if(step==null||hit==null)throw new MissingMethodException("hide hooks");
        var state=new HideClock[8];
        for(int j=0;j<state.Length;j++)state[j]=new HideClock(data);
        harmony.Patch(hit,postfix:new HarmonyMethod(typeof(HideDriver),nameof(After)){priority=Priority.Last});
        harmony.Patch(step,postfix:new HarmonyMethod(typeof(HideDriver),nameof(Sample)));
        cycles=state;
        Plugin.Logbook.LogInfo("Chaos | Angron extra hide save available");
    }
    static void Clear(){
        Volatile.Write(ref active,null);
        foreach(var cycle in cycles)cycle.Forget();
        match=IntPtr.Zero;last=-1;news=0;ids=null;
    }
    static bool Eligible(Battle battle,Slot slot){
        var players=battle._battleParticipantSystem;
        return players!=null&&players.IsBattleSlotIdValid(slot)&&(int)players.GetFaction(slot)==6&&
               battle._researchSystem!=null&&battle._researchSystem.IsResearched(slot,HideRules.Topic);
    }
    static Bearer Identify(Battle battle,Slot slot,int id,out float health,out float max){
        health=max=0;
        if(!battle._unitSystem.TryGetUnit(id,out Unit unit)||unit==null||unit.EntityId!=id||unit.BattleSlotId!=slot||
           unit.MemberCount!=1||unit.Identifier!=HideRules.Body)return default;
        var combat=battle._combatSystem;
        if(!combat.TryGetDamageModelId(id,out var dm)||combat.IsDead(dm,Which.Both))return default;
        health=combat.GetCurrentHealth(dm,Which.Both);
        max=combat.GetMaxHealth(dm,Which.Both);
        if(!HideClock.Alive(health,max))return default;
        return new Bearer((int)slot,id,unit.GetMemberEntityId(0),(int)dm);
    }
    static Bearer Find(Battle battle,Slot slot,out float hp,out float maximum){
        hp=maximum=0;
        if(!Eligible(battle,slot))return default;
        ids??=new Units();ids.Clear();
        battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,ids);
        Bearer holder=default;
        for(int i=0;i<ids.Count;i++){
            var row=Identify(battle,slot,ids[i],out float a,out float b);
            if(!row.Valid)continue;
            if(holder.Valid&&row!=holder)return default;
            holder=row;hp=a;maximum=b;
        }
        return holder;
    }
    static void Sample(StatsSystem __instance){
        if(cycles==null)return;
        try{
            var b=Battle.Instance;
            if(b==null||b._isMultiplayerGame){
                if(last>=0)Clear();
                return;
            }
            if(b._statsSystem==null||b._statsSystem.Pointer!=__instance.Pointer)return;
            int tick=b.CurrentTick;
            if(match!=b.Pointer||tick<last||seed!=b.RandomSeed){
                Clear();match=b.Pointer;seed=b.RandomSeed;
            }
            if(tick<0||last>=0&&tick-last<HideClock.Hz)return;
            last=tick;
            Volatile.Write(ref active,null);
            HideWindow[] next=null;
            for(int j=0;j<cycles.Length;j++){
                try{
                    var who=Find(b,(Slot)(j+1),out float hp,out float max);
                    var pulse=cycles[j].Step(match,seed,tick,who,hp,max);
                    if(!who.Valid)continue;
                    if(pulse.Roll&&news++<96)
                        Plugin.Logbook.LogInfo($"Chaos | hide t{tick} slot {who.Slot} #{who.Squad} member {who.Member} guard={pulse.Choice.Guard} mend={pulse.Choice.Mending} until={pulse.Window.Until}");
                    if(pulse.Restore>0){
                        float healed=Heal.HealUnit(who.Squad,pulse.Restore);
                        if(news++<96)Plugin.Logbook.LogInfo($"Chaos | hide heal t{tick} #{who.Squad} request={pulse.Restore:F2} returned={healed:F2}");
                    }
                    if(pulse.Window.Until>tick)(next??=new HideWindow[8])[j]=pulse.Window;
                }catch(Exception e){cycles[j].Forget();Plugin.Warn("hide holder",e);}
            }
            Volatile.Write(ref active,next);
        }catch(Exception e){Clear();Plugin.Warn("hide scan",e);}
    }
    // Work only on normal incoming combat multipliers. A stock scripted kill,
    // an unshieldable event and health adjustments never gain a save here.
    static void After(Damage __instance,ref float __0,Impact __1,Flags __2){
        var state=Volatile.Read(ref active);
        if(state==null||!(__0>0f)||!float.IsFinite(__0)||(__2&Flags.NotShieldable)!=0||
           (__1&(Impact.WeaponRanged|Impact.WeaponMelee|Impact.AreaOfEffect|Impact.DamageOverTime))==0)return;
        try{
            int id=__instance.EntityId;
            foreach(var window in state){
                if(!window.Who.Valid||window.Who.Squad!=id)continue;
                var b=Battle.Instance;
                if(b==null||b._isMultiplayerGame||!window.Covers(b.Pointer,b.RandomSeed,b.CurrentTick,id))return;
                var slot=(Slot)window.Who.Slot;
                if(!Eligible(b,slot)||(int)__instance.DamageModelId!=window.Who.Model||
                   !b._combatSystem.TryGetDamageModel(__instance.DamageModelId,out var current)||
                   current==null||current.Pointer!=__instance.Pointer||Identify(b,slot,id,out _,out _)!=window.Who)return;
                float incoming=__0;
                __0=0;
                if(Interlocked.Increment(ref news)<=96)
                    Plugin.Logbook.LogInfo($"Chaos | hide save t{b.CurrentTick} #{id} type={(int)__1} flags={(int)__2} incoming={incoming:F5}");
                return;
            }
        }catch(Exception e){Plugin.Warn("hide hit",e);}
    }
}
