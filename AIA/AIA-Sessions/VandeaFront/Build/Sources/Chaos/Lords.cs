// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Reflection;
using System.Collections.Generic;
using HarmonyLib;
using Battle=KingArt.BattleLib.Battle;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Unit=KingArt.BattleLib.Entities.Unit;
namespace Demeisen.Chaos;
internal static class Lords {
    static Ascension rule;
    static FieldInfo enabled;
    internal static void Attach(Harmony h){
        var caps=AccessTools.TypeByName("DoW4UAPort.Caps");
        var spells=AccessTools.TypeByName("DoW4UAPort.Spells");
        if(caps==null||spells==null)throw new MissingMemberException("ascension interface");
        var data=new Ascension(Plugin.Pack);
        enabled=AccessTools.Field(caps,"Enabled")??throw new MissingFieldException("Caps.Enabled");
        h.Patch(AccessTools.Method(caps,"KeyFor"),postfix:new HarmonyMethod(typeof(Lords),nameof(Shared)));
        h.Patch(AccessTools.Method(spells,"CanStart"),postfix:new HarmonyMethod(typeof(Lords),nameof(Unique)));
        rule=data;
        Plugin.Logbook.LogInfo("Chaos | five Daemon Lord paths share one command slot");
    }
    static void Shared(string __0,ref string __result){
        if(rule?.Match(__0)!=null)__result=Ascension.Lord;
    }
    static void Unique(Battle __0,Slot __1,string __2,ref bool __result){
        if(!__result||rule==null||!rule.Competes(__2))return;
        try{
            var us=__0?._unitSystem;var ps=__0?._productionSystem;
            if(us==null||ps==null||!(bool)enabled.GetValue(null))return;
            var ids=new Il2CppSystem.Collections.Generic.List<int>();
            us.GetBattleSlotUnitsEntityIds(__1,ids);
            var mine=new HashSet<string>();
            for(int i=0;i<ids.Count;i++){
                if(us.TryGetUnit(ids[i],out Unit u)&&u!=null&&u.MemberCount>0)mine.Add(u.Identifier);
            }
            __result=rule.Allows(__2,mine,ident=>ps.GetUnitInProductionCountForBattleSlotWithIdentifier(__1,ident));
        }catch(Exception e){Plugin.Warn("transformation check",e);}
    }
}
