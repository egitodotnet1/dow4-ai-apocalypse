// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using HarmonyLib;
using KingArt.UI.DataBindingItems.InGameHud;
using KingArt.UI.DataBindingItems.InGameHud.Research;
using KingArt.UI.ViewModels;
namespace Demeisen.Chaos;

// Restore just the values we supplied before each native refresh. The game
// recomputes its own resource, mark, producer, research and readiness flags.
internal static class RankHud{
    sealed record Entry(string Key,BaseInteractableViewModel View,bool CanSelect,bool Locked);
    sealed record Text(ContextMenuTooltipViewModel Tooltip,string Previous,string Visible,bool Display);
    static readonly Dictionary<IntPtr,Entry> locks=new();
    static readonly Dictionary<IntPtr,Text> tips=new();
    internal static void Attach(Harmony h){
        void Screen<T>(string refresh,string apply,string before,string explain){
            var update=AccessTools.Method(typeof(T),"Update");
            var hint=AccessTools.Method(typeof(T),"UpdateToolTip",Type.EmptyTypes);
            if(update==null||hint==null||update.IsStatic||hint.IsStatic)throw new MissingMethodException(typeof(T).Name);
            HarmonyMethod Hook(string method)=>new HarmonyMethod(typeof(RankHud),method);
            h.Patch(update,prefix:Hook(refresh),postfix:Hook(apply));
            h.Patch(hint,prefix:Hook(before),postfix:Hook(explain));
        }
        Screen<ProductionUnitsViewModel>(nameof(BeforeUnit),nameof(Unit),nameof(BeforeUnitTip),nameof(UnitTip));
        Screen<ResearchItemViewModel>(nameof(BeforeStudy),nameof(Study),nameof(BeforeStudyTip),nameof(StudyTip));
    }
    static void Undo(Entry state){
        var item=state.View;
        if(item==null||item.Pointer==IntPtr.Zero)return;
        if(!item.IsInteractable&&item.IsLocked){
            item.IsLocked=state.Locked;item.IsInteractable=state.CanSelect;
        }
    }
    static void Undo(Text state){
        var item=state.Tooltip;
        if(item==null||item.Pointer==IntPtr.Zero||item.Description!=state.Visible)return;
        item.Description=state.Previous;item.HasDescription=state.Display;
    }
    internal static void Clear(bool restore){
        if(restore){
            foreach(var entry in locks.Values)try{Undo(entry);}catch(Exception e){Plugin.Warn("release rank lock",e);}
            foreach(var entry in tips.Values)try{Undo(entry);}catch(Exception e){Plugin.Warn("release rank label",e);}
        }
        locks.Clear();tips.Clear();
    }
    static void Before(BaseInteractableViewModel view){
        if(locks.Count==0||view==null)return;
        try{if(locks.Remove(view.Pointer,out var state))Undo(state);}
        catch(Exception e){Plugin.Warn("rank control reset",e);}
    }
    static void Show(BaseInteractableViewModel view,string id){
        if(view==null||!RankOrders.Ready||!RankSession.HasRank||locks.Count>=384)return;
        try{
            var earned=RankSession.Hud;
            if(earned==null||!earned.Book.Locked(id,earned.Earned)||locks.ContainsKey(view.Pointer))return;
            locks[view.Pointer]=new Entry(id,view,view.IsInteractable,view.IsLocked);
            view.IsInteractable=false;view.IsLocked=true;
        }catch(Exception e){Plugin.Warn("rank control",e);}
    }
    static void BeforeTip(ContextMenuTooltipViewModel tip){
        if(tips.Count==0||tip==null)return;
        try{if(tips.Remove(tip.Pointer,out var state))Undo(state);}
        catch(Exception e){Plugin.Warn("rank tooltip reset",e);}
    }
    static void Describe(ContextMenuTooltipViewModel tip,string id){
        if(tip==null||!RankOrders.Ready||!RankSession.HasRank||tips.Count>=384)return;
        try{
            var active=RankSession.Hud;
            if(active==null)return;
            int bonus=TrainingOrders.Ready?active.Book.Bonus(id,active.Earned):0;
            if(active.Book.Required(id)<=1&&bonus==0)return;
            BeforeTip(tip);
            var original=tip.Description;
            string clause=active.Requirement(id);
            if(bonus>0)clause+=(clause.Length==0?"":"\n")+"Recruitment speed +"+bonus+"%";
            string text=string.IsNullOrEmpty(original)?clause:clause+"\n"+original;
            tips[tip.Pointer]=new Text(tip,original,text,tip.HasDescription);
            tip.Description=text;tip.HasDescription=true;
        }catch(Exception e){Plugin.Warn("rank tooltip",e);}
    }
    static void BeforeUnit(ProductionUnitsViewModel __instance)=>Before(__instance);
    static void Unit(ProductionUnitsViewModel __instance){if(RankSession.HasRank)Show(__instance,__instance?.Identifier);}
    static void BeforeUnitTip(ProductionUnitsViewModel __instance){if(tips.Count>0)BeforeTip(__instance?._tooltip);}
    static void UnitTip(ProductionUnitsViewModel __instance){if(RankSession.HasRank)Describe(__instance?._tooltip,__instance?.Identifier);}
    static void BeforeStudy(ResearchItemViewModel __instance)=>Before(__instance);
    static void Study(ResearchItemViewModel __instance){if(RankSession.HasRank)Show(__instance,__instance?.ResearchIdentifier);}
    static void BeforeStudyTip(ResearchItemViewModel __instance){if(tips.Count>0)BeforeTip(__instance?._tooltip);}
    static void StudyTip(ResearchItemViewModel __instance){if(RankSession.HasRank)Describe(__instance?._tooltip,__instance?.ResearchIdentifier);}
}
