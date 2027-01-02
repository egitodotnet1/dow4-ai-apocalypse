// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Production;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
namespace Demeisen.Chaos;

internal static class TrainingOrders{
    sealed record Clock(ProductionProgressModel Model,Slot Owner,int Entity,ProductionOptionId Option,string Unit)
                      : IRecruitClock {
        public float Mature{get=>Model.MatureProductionTime;set=>Model.MatureProductionTime=value;}
        public float Premature{get=>Model.PrematureProductionTime;set=>Model.PrematureProductionTime=value;}
        public float Multiplier=>Model.ProductionTimeMultiplier;
        public int Duration=>Model.ProductionTime;
        public int Elapsed=>Model.ProductionProgress;
        public bool IsCurrent=>Model!=null&&Model.Pointer!=IntPtr.Zero&&Model.BattleSlotId==Owner&&
            Model.ProducerEntityId==Entity&&Model.ProductionOptionId==Option&&Model.UnitIdentifier==Unit&&!Model.Finished;
    }
    readonly record struct Entry(nint Pointer,Slot Owner,int Entity,ProductionOptionId Option,string Unit);
    readonly record struct Admission(Entry Identity,float BaseMature,float BasePremature,bool EndSignal=false){
        internal bool SameOrder(Entry key,Clock current)=>key==Identity&&
            (!EndSignal||current.Mature!=BaseMature||current.Premature!=BasePremature);
    }
    static readonly Dictionary<int,Admission> seen=new();
    static int observations;
    internal static bool Ready{get;private set;}
    internal static void Attach(Harmony h){
        var target=AccessTools.DeclaredMethod(typeof(ProductionSystem),"StartProductionInternal",
            new[]{typeof(int),typeof(Slot),typeof(ProductionProgressId),typeof(ProductionOptionId),typeof(string)});
        if(target==null||target.IsStatic||target.ReturnType!=typeof(void))
            throw new MissingMethodException("production queue admission");
        var cancel=AccessTools.DeclaredMethod(typeof(ProductionSystem),"CancelProductionInternal",
            new[]{typeof(int),typeof(Slot),typeof(ProductionProgressId)});
        var finish=AccessTools.DeclaredMethod(typeof(ProductionSystem),"FinishProduction",
            new[]{typeof(ProductionProgressId),typeof(ProductionProgressModel)});
        if(cancel==null||finish==null||cancel.IsStatic||finish.IsStatic||cancel.ReturnType!=typeof(void)||
           finish.ReturnType!=typeof(bool))throw new MissingMethodException("production queue removal");
        h.Patch(cancel,postfix:new HarmonyMethod(typeof(TrainingOrders),nameof(Cancelled)));
        h.Patch(finish,postfix:new HarmonyMethod(typeof(TrainingOrders),nameof(Finished)));
        h.Patch(target,postfix:new HarmonyMethod(typeof(TrainingOrders),nameof(Queued)));
        Ready=true;
    }
    internal static void Clear(){seen.Clear();observations=0;}
    static bool Current(ProductionSystem system)=>system!=null&&system.Pointer!=IntPtr.Zero&&
        Battle.Instance?._productionSystem?.Pointer==system.Pointer;
    // Cancellation can be a no-op or precede removal from the active queue.
    // Mark a surviving order until its original unmodified clocks are reset.
    static void End(ProductionSystem system,ProductionProgressId id,Admission order){
        if(!system.TryGetActiveProductionProgressModel(id,out var m)||m==null||m.Pointer!=order.Identity.Pointer||m.Finished)
            seen.Remove((int)id);
        else seen[(int)id]=order with{EndSignal=true};
    }
    internal static void Cancelled(ProductionSystem __instance,int __0,Slot __1,ProductionProgressId __2){
        if(!Ready||seen.Count==0)return;
        try{
            int key=(int)__2;
            if(seen.TryGetValue(key,out var e)&&e.Identity.Owner==__1&&e.Identity.Entity==__0&&Current(__instance))
                End(__instance,__2,e);
        }catch(Exception e){Plugin.Warn("training cancellation",e);}
    }
    internal static void Finished(ProductionSystem __instance,ProductionProgressId __0,
                                  ProductionProgressModel __1,bool __result){
        if(!Ready||!__result||seen.Count==0||__1==null)return;
        try{
            int key=(int)__0;
            if(seen.TryGetValue(key,out var e)&&e.Identity.Pointer==__1.Pointer&&Current(__instance))End(__instance,__0,e);
        }catch(Exception e){Plugin.Warn("training completion",e);}
    }
    // This hook is on the regular recruitment system only. Reserve arrivals,
    // restoration, upgrades and research have distinct participants and clocks.
    internal static void Queued(ProductionSystem __instance,int __0,Slot __1,ProductionProgressId __2,
                       ProductionOptionId __3,string __4){
        if(!Ready||!RankOrders.Ready||!RankSession.Owns(__1))return;
        try{
            var b=Battle.Instance;
            var state=RankSession.Active(b,__1);
            if(state==null||!Current(__instance))return;
            var book=state.Book;
            string id=book.Canonical(__4);
            if(id==null||book.TrainingRank(id)==0||book.Locked(id,state.Earned))return;
            if(!__instance.TryGetActiveProductionProgressModel(__2,out var m)||m==null||
               !__instance.TryGetActiveProductionOption(__3,out var option)||option==null||
               !__instance.IsProductionProvider(__0,out var producer)||option.ProductionProviderId!=producer||
               book.Canonical(option.Identifier)!=id||book.Canonical(m.UnitIdentifier)!=id)return;
            var clock=new Clock(m,__1,__0,__3,m.UnitIdentifier);
            int key=(int)__2;
            var entry=new Entry(m.Pointer,__1,__0,__3,id);
            if(!clock.IsCurrent||clock.Elapsed!=0||seen.TryGetValue(key,out var old)&&old.SameOrder(entry,clock))return;
            int bonus=book.Bonus(id,state.Earned);
            if(bonus==0&&observations>=32)return;
            if(bonus!=0){
                if(seen.Count>=4096&&!seen.ContainsKey(key))return;
                seen[key]=new Admission(entry,clock.Mature,clock.Premature);
            }
            int duration=clock.Duration;
            float mature=clock.Mature,premature=clock.Premature,multiplier=clock.Multiplier;
            var status=RecruitClock.Apply(clock,bonus);
            if(observations++<96||status is TimingDecision.Skipped or TimingDecision.Reverted)
                Plugin.Logbook.LogInfo(FormattableString.Invariant($"Chaos | training {id} tick={b.CurrentTick} entity={__0} slot={(int)__1} option={(int)__3} order={key} rank={state.Earned} bonus={bonus} before={duration} after={clock.Duration} mature={mature:R} premature={premature:R} factor={multiplier:R} result={status}"));
        }catch(Exception e){Plugin.Warn("training order",e);}
    }
}
