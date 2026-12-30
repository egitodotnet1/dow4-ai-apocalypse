// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Control;
using KingArt.BattleLib.Control.Commands;
using KingArt.BattleLib.Research.Commands;
using KingArt.BattleLib.Research.Executors;
using KingArt.BattleLib.Production;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;

namespace Demeisen.Chaos;

// Check only the skirmish player's own orders, ahead of the existing helper's
// exclusivity claims and relic payments. Keep cancellation and refunds native.
internal static class RankOrders {
    static volatile bool attached;
    static int denials;
    internal static void Attach(Harmony harmony){
        void Before<T,C>(string name){
            var method=AccessTools.Method(typeof(T),"Execute",new[]{typeof(C)});
            if(method==null||method.ReturnType!=typeof(void))throw new MissingMethodException(typeof(T).Name,"Execute");
            var filter=new HarmonyMethod(typeof(RankOrders),name){priority=Priority.First};
            harmony.Patch(method,prefix:filter);
        }
        attached=false;
        Before<StartProductionCommandExecutor,StartProductionCommand>(nameof(Train));
        Before<StartReserveProductionCommandExecutor,StartReserveProductionCommand>(nameof(Reserve));
        Before<SetRestorationProductionUnitCommandExecutor,SetRestorationProductionUnitCommand>(nameof(Restore));
        Before<StartResearchCommandExecutor,StartResearchCommand>(nameof(Study));
        var host=AccessTools.TypeByName("DoW4UAPort.Spells");
        if(host==null||!SharedWard.Compatible(host.Assembly.GetName().Name,host.Module.ModuleVersionId))
            throw new MissingMemberException("rank authority host");
        var can=AccessTools.Method(host,"CanStart",new[]{typeof(Battle),typeof(Slot),typeof(string)});
        if(can==null||!can.IsStatic||can.ReturnType!=typeof(bool))throw new MissingMethodException("queued order");
        harmony.Patch(can,postfix:new HarmonyMethod(typeof(RankOrders),nameof(Alternate)));
        RankHud.Attach(harmony);
        attached=true;
    }
    internal static bool Ready=>attached;
    static bool Allowed(EarnedRank snapshot,string id){
        if(snapshot==null||!snapshot.Book.Locked(id,snapshot.Earned))return true;
        if(denials++<48)Plugin.Logbook.LogInfo($"Chaos | {id} requires rank {snapshot.Book.Required(id)}, earned {snapshot.Earned}");
        return false;
    }
    static bool Order(Slot slot,ProductionOptionId id){
        if(!attached||!RankSession.Owns(slot))return true;
        try{
            var b=Battle.Instance;
            var earned=RankSession.Active(b,slot);
            var system=b?._productionSystem;
            if(earned==null||system==null||(int)id<0)return true;
            if(!system.TryGetActiveProductionOption(id,out var option)||option==null)
                option=system.GetProductionOption(id);
            return option==null||Allowed(earned,option.Identifier);
        }catch(Exception e){Plugin.Warn("rank production read",e);return false;}
    }
    static bool Train(StartProductionCommand __0)=>__0==null||Order(__0.BattleSlotId,__0.ProductionOptionId);
    static bool Reserve(StartReserveProductionCommand __0)=>__0==null||Order(__0.BattleSlotId,__0.ProductionOptionId);
    static bool Restore(SetRestorationProductionUnitCommand __0)=>__0==null||Order(__0.BattleSlotId,__0.ProductionOptionId);
    static bool Study(StartResearchCommand __0){
        if(!attached||__0==null||!RankSession.Owns(__0.BattleSlotId))return true;
        try{
            var b=Battle.Instance;var sl=__0.BattleSlotId;
            var earned=RankSession.Active(b,sl);
            if(earned==null||b._researchSystem==null)return true;
            var option=b._researchSystem.GetResearchOption(sl,__0.ResearchOptionId);
            return option==null||Allowed(earned,option.Identifier);
        }catch(Exception e){Plugin.Warn("rank research read",e);return false;}
    }
    static void Alternate(Battle __0,Slot __1,string __2,ref bool __result){
        if(!attached||!__result||!RankSession.Owns(__1))return;
        try{__result=Allowed(RankSession.Active(__0,__1),__2);}
        catch(Exception e){__result=false;Plugin.Warn("rank reserve path",e);}
    }
}
