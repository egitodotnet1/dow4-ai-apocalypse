using System;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.AI;
using KingArt.BattleLib.AI.Skirmish;
using Scores=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.AI.Skirmish.ScoredAssignedPair>;

namespace Princeps.Ground;

internal sealed partial class Control
{
    // A unit can appear in a capture force independently of the movement roster.
    // Filter only the temporary commander's choices. Leave the game roster,
    // production accounting, visibility, selection and the other planners intact.
    static Control onFoot;
    static bool installed;
    bool filterFault;
    int planningPasses,filtered,offers,scores,picks,submissions;
    internal static void InstallSeat()
    {
        if(installed)return;
        var hooks=new Harmony("aia.princeps.infantry.command");
        // Typed delegates resolve the overload at compile time. A string lookup
        // also found the player's own Selected(int) command predicate.
        void Around(string method,Delegate before=null,Delegate after=null)
        {
            var original=AccessTools.Method(typeof(SkirmishAIPlanner),method)??throw new MissingMethodException(method);
            hooks.Patch(original,prefix:before==null?null:new HarmonyMethod(before.Method),
                           postfix:after==null?null:new HarmonyMethod(after.Method));
        }
        try
        {
            Around(nameof(SkirmishAIPlanner.FindAllNonCombatAssignments),after:new Action<SkirmishAIPlanner>(FilterInfantryOffers));
            Around(nameof(SkirmishAIPlanner.SelectAssignments),
                   new Action<SkirmishAIPlanner>(FilterInfantryScores),new Action<SkirmishAIPlanner>(FilterInfantryChoices));
            Around(nameof(SkirmishAIPlanner.ApplyPlan),new Action<SkirmishAIPlanner,Scores>(FilterInfantryDispatch));
            installed=true;
        }
        catch
        {
            hooks.UnpatchSelf();
            throw;
        }
    }

    static Control Seat(SkirmishAIPlanner planner)
    {
        var s=onFoot;
        return s!=null && !s.filterFault && s.reserved>=0 && s.staff?.Pointer==planner.Pointer?s:null;
    }
    void FilterError(Exception ex)
    {
        filterFault=true;
        Record.Fault("infantry reservation",ex);
    }
    bool Personal(TaskForce force)=>force?.Units?.Contains(reserved)==true;
    static void FilterInfantryOffers(SkirmishAIPlanner __instance)
    {
        var s=Seat(__instance);
        if(s==null)return;
        try
        {
            ++s.planningPasses;
            var list=__instance._allAssignments;
            for(int i=(list?.Count??0)-1;i>=0;--i)
            {
                if(!s.Personal(list[i].TaskForce))continue;
                list.RemoveAt(i);
                ++s.offers;++s.filtered;
            }
        }
        catch(Exception ex){s.FilterError(ex);}
    }
    void Without(Scores list,ref int count)
    {
        if(reserved<0)return;
        for(int i=(list?.Count??0)-1;i>=0;--i)
        {
            if(!Personal(list[i].Pair.TaskForce))continue;
            list.RemoveAt(i);
            ++count;++filtered;
        }
    }
    static void FilterInfantryScores(SkirmishAIPlanner __instance)
    {
        var s=Seat(__instance);
        if(s==null)return;
        try {s.Without(__instance._scoredAssignments,ref s.scores);}
        catch(Exception ex){s.FilterError(ex);}
    }
    static void FilterInfantryChoices(SkirmishAIPlanner __instance)
    {
        var s=Seat(__instance);
        if(s==null)return;
        try {s.Without(__instance._selectedAssignments,ref s.picks);}
        catch(Exception ex){s.FilterError(ex);}
    }
    static void FilterInfantryDispatch(SkirmishAIPlanner __instance,Scores __3)
    {
        var s=Seat(__instance);
        if(s==null)return;
        try {s.Without(__3,ref s.submissions);}
        catch(Exception ex){s.FilterError(ex);}
    }

    void StartOrders()
    {
        if(onFoot!=null)throw new InvalidOperationException("Existing field commander");
        InstallSeat();
        filterFault=false;
        planningPasses=filtered=offers=scores=picks=submissions=0;
        onFoot=this;
    }
    void EndOrders()
    {
        if(onFoot!=this)return;
        onFoot=null;
        Record.Event("assigned",$"step=release removed={filtered} failed={filterFault} offers={offers} scores={scores} picks={picks} submit={submissions} plan={planningPasses}");
    }

    void HoldPosition()
    {
        if(Commanded && Bound && Id==reserved && Valid() && Battle.OrderSystem.HasActiveOrder(Id))
        {
            game.Halt();
            Record.Event("personalOrder",$"step=handoff id={Id}");
        }
    }
}
