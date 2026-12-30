// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using HarmonyLib;
using KingArt.BattleLib.Public.Stats;
using KingArt.BattleLib.Combat;
using Battle=KingArt.BattleLib.Battle;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Unit=KingArt.BattleLib.Entities.Unit;
using Tag=KingArt.BattleLib.Combat.DamageModel.DamageModelTag;

namespace Demeisen.Chaos;
// Supplement the stock helper on exact weapon entities. A unit or an entire
// army must never inherit the cannon correction or the pistol's penetration.
internal static class Firepower {
    sealed record Coefficients(string[] tags,float[] melta,float[] shell);
    sealed record Scope(IntPtr Game,int Tick,Dictionary<long,float[]> Guns);
    static readonly HashSet<long> reported=new();
    static Coefficients data;
    internal static float[] ShellRates=>data?.shell;
    static Scope live;
    static long Key(StatsHandle h){
        var id=h.Entity._Identity_k__BackingField;
        return ((long)id.Generation<<32)|(uint)id.Id;
    }
    internal static void Attach(Harmony h){
        var helper=AccessTools.TypeByName("DoW4UAPort.ResearchDamage");
        var parity=AccessTools.TypeByName("DoW4UAPort.DamageParity");
        if(helper==null||parity==null||AccessTools.Field(helper,"Enabled")?.GetValue(null) is not true||
            AccessTools.Field(parity,"Enabled")?.GetValue(null) is not true)return;
        using var json=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Plugin.Pack,"aia-research-costs.json")));
        var weights=json.RootElement.GetProperty("chaos_firepower").Deserialize<Coefficients>();
        static bool Valid(float[] a)=>a.Length==10&&a[0]==1f&&a.All(x=>x>0f&&x<6f);
        if(!Valid(weights.melta)||!Valid(weights.shell)||!weights.tags.SequenceEqual(Enum.GetNames<Tag>())||
            weights.melta[5]<5||weights.melta[2]>=1)throw new InvalidDataException("weapon weights");
        var method=AccessTools.Method(typeof(KingArt.BattleLib.OutgoingDamageCalculation),"TryGetDamageMultiplier");
        if(method==null)throw new MissingMethodException("damage multipliers");
        h.Patch(method,postfix:new HarmonyMethod(typeof(Firepower),nameof(After)){priority=Priority.Last,after=new[]{"local.dow4.uaport"}});
        data=weights;
        Plugin.Logbook.LogInfo("Chaos | scoped cannon and melta factors available");
    }
    internal static void Reset(){
        Volatile.Write(ref live,null);
        lock(reported)reported.Clear();
    }
    // Simulation thread only. Iterate actual armies so offscreen squads,
    // reinforcements and AI are independent of the presence of a skin.
    internal static void Refresh(Battle b){
        if(data==null)return;
        var us=b._unitSystem;var cs=b._combatSystem;var slots=b._battleParticipantSystem;
        if(cs==null||slots==null||us==null||b._isMultiplayerGame)return;
        Dictionary<long,float[]> guns=null;
        for(int s=1;s<=8;s++){
            var sl=(Slot)s;
            if(!slots.IsBattleSlotIdValid(sl)||(int)slots.GetFaction(sl)!=6)continue;
            bool paid=b._researchSystem!=null&&b._researchSystem.IsResearched(sl,"res_cha_wargear03")&&
                b._researchSystem.IsResearched(sl,"res_cha_wargear04");
            bool useHandle=SiegeClock.Adjusted&&!SiegeClock.ProfileBound;
            if(!paid&&!useHandle)continue;
            var ids=new Il2CppSystem.Collections.Generic.List<int>();
            us.GetBattleSlotUnitsEntityIds(sl,ids);
            for(int j=0;j<ids.Count;j++){
                int id=ids[j];
                if(!us.TryGetUnit(id,out Unit u)||u==null||u.MemberCount==0||u.BattleSlotId!=sl)continue;
                string kind=u.Identifier;
                bool pistol=paid&&kind=="unit_cha_lord";
                if(!pistol&&!(useHandle&&kind=="unit_cha_vindicator"))continue;
                string required=pistol?"wpn_spm_phoboscptuniq_boltsniper":SiegeClock.Shell;
                var wl=new Il2CppSystem.Collections.Generic.List<WeaponModelId>();
                cs.FillWeaponModelIds(id,WeaponIterationMode.IncludeMembers,CombatInteractionType.Any,wl,false);
                for(int i=0;i<wl.Count;i++){
                    if(!cs.TryGetWeaponIdentifier(wl[i],out string name)||name!=required)continue;
                    var key=Key(cs.GetWeaponStatsHandle(wl[i]));
                    var factors=pistol?data.melta:data.shell;
                    (guns??=new())[key]=factors;
                    bool first;
                    lock(reported)first=reported.Count<200&&reported.Add(key);
                    if(first)Plugin.Logbook.LogInfo($"Chaos | scoped ammunition slot {s} {kind} #{id} gun {name} stats {key} infantry x{factors[2]:F5} vehicle x{factors[5]:F5}");
                }
            }
        }
        Volatile.Write(ref live,guns==null?null:new Scope(b.Pointer,b.CurrentTick,guns));
    }
    static void After(StatsHandle __0,Tag __1,ref float __2,ref bool __result){
        var scope=Volatile.Read(ref live);
        if(scope==null||(uint)__1>=10||__1==0)return;
        try{
            if(!scope.Guns.TryGetValue(Key(__0),out var factors))return;
            var b=Battle.Instance;
            if(b==null||b.Pointer!=scope.Game||b._isMultiplayerGame||b.CurrentTick<scope.Tick)return;
            float x=__result?__2:1f;
            if(!float.IsFinite(x)||x<0)return;
            __2=x*factors[(int)__1];
            __result=true;
        }catch(Exception e){Plugin.Warn("ammunition factor",e);}
    }
}
