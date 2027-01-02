// Original AI Apocalypse contributions (c) 2026 Demeisen
// SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// No Claude-assisted work. See LICENSE section 2(e). Third-party terms remain in force.
using System;
using System.Collections.Generic;
using Il2Gen = Il2CppSystem.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.AI;
using KingArt.BattleLib.AI.Skirmish;
using KingArt.BattleLib.AI.Skirmish.Purchase;
using Difficulty = KingArt.BattleLib.Config.OperatorConfigs.AIDifficulty;

namespace DoW4AIAMap;
internal static partial class MapWork {
    // Only on this mod's single-player field, inside the existing AISystem.Plan prefix.
    // The source phase, config, map templates and purchase dictionaries stay untouched.
    internal static class Muster {
        sealed class LocalPhase {
            internal IntPtr Board, Phase;
            internal int PhaseIndex, Start, Hz;
            internal GamePhaseSimulationData Goal;
            internal Goals Native, Raised;
            internal bool Released, Hold, WasAllowed;
            internal int LastCheck;
        }
        static readonly Dictionary<int,LocalPhase> active=new();
        static readonly HashSet<int> failed=new();
        static IntPtr session;
        static bool stop;
        internal static void Clear() {
            session=IntPtr.Zero;active.Clear();failed.Clear();windows.Clear();stop=false;
        }
        // A choice lives in the native scheduler. Bias one real option briefly.
        // Never create a purchase or skip any construction, budget or placement rules.
        sealed class Window {
            internal int Until,Accepted,Tries;
            internal readonly MusterPolicy.PendingSite Site=new();
            internal int Rechecks;
        }
        static readonly Dictionary<int,Window> windows=new();
        static bool quiet;
        internal static void Install(){
            try{
                var choose=HarmonyLib.AccessTools.Method(typeof(PurchaseScheduler),"TryChooseBestAgent");
                if(choose==null||choose.ReturnType!=typeof(bool)||choose.GetParameters().Length!=1)
                    throw new MissingMethodException("planner purchase selection");
                var patch=new HarmonyLib.Harmony("local.dow4.aiamap.muster");
                patch.Patch(choose,
                    prefix:new HarmonyLib.HarmonyMethod(typeof(Muster),nameof(Offer)),
                    postfix:new HarmonyLib.HarmonyMethod(typeof(Muster),nameof(AfterOffer)));
                Plugin.L.LogInfo("Sunreach fortification priority ready");
            }catch(Exception ex){quiet=true;Plugin.L.LogWarning("Sunreach fortification priority unavailable "+ex.Message);}
        }
        static bool Match(PurchaseScheduler task,out int slot,out int tick,out int hz){
            slot=tick=hz=0;
            if(quiet||stop||!_entry||!PlanHook.Active||task==null||session==IntPtr.Zero)return false;
            var b=Battle.Instance;
            if(b==null||b.Pointer!=session||b._isMultiplayerGame||!Own(EntryId)||
               b._scenarioConfig?.Identifier!=EntryId||(AppDomain.CurrentDomain.GetData("aia.atlas.id") as string)!=EntryId)return false;
            var board=task._blackboard;
            if(board==null)return false;
            slot=(int)board.BattleSlotId;
            if(failed.Contains(slot)||!active.TryGetValue(slot,out var state)||state.Board!=board.Pointer||
               board._currentGamePhase==null||board._currentGamePhase.Pointer!=state.Phase||
               state.PhaseIndex!=board.GamePhaseIndex||state.PhaseIndex<1)return false;
            tick=b.CurrentTick;hz=state.Hz;
            return tick>0&&hz>0;
        }
        static void Offer(PurchaseScheduler __instance,out float __state) {
            __state=0;
            try{
                if(!Match(__instance,out int slot,out int now,out int hz))return;
                if(!windows.TryGetValue(slot,out var w))windows[slot]=w=new Window();
                var b=__instance._blackboard;
                bool retry=now<w.Until;
                if(retry&&!w.Site.Open(now,b.GamePhaseIndex))return;
                var fort=__instance._fortificationAgent;
                var army=__instance._combatUnitAgent;
                var factory=__instance._productionBuildingAgent;
                if(fort==null||army==null||factory==null||fort._plotOptions==null||fort._options==null||fort._constructionRequests==null)return;
                float value=fort._UtilityValue_k__BackingField;
                int sites=Math.Min(fort._plotOptions.Count,fort._options.Count);
                int existing=fort._constructionRequests.Count;
                if(retry){
                    var jobs=__instance._constructionScheduler?._requests;
                    int id=existing==1?fort._constructionRequests[0]:-1;
                    bool waiting=false;
                    if(jobs!=null&&id>=0)for(int i=0;i<jobs.Count;i++){
                        var job=jobs[i];
                        if(job.Id!=id)continue;
                        waiting=job.State is ConstructionScheduler.RequestState.Unconfirmed or ConstructionScheduler.RequestState.Pending;
                        break;
                    }
                    if(!w.Site.Continue(now,b.GamePhaseIndex,existing,id,waiting))return;
                }
                // A retry belongs to the previous bid, never a seventh one.
                if(!MusterPolicy.Budget(now/hz,b.GamePhaseIndex,w.Accepted-(retry?1:0),b.GetOwnedBuilderUnitCount(),
                   b.GetOwnedProductionBuildingCount(),b._unitCount,b.GetResourceAmount(KingArt.BattleLib.Resources.ResourceType.Requisition),
                   b.GetResourceAmount(KingArt.BattleLib.Resources.ResourceType.Power),sites,retry?0:existing,
                   value,army._UtilityValue_k__BackingField,factory._UtilityValue_k__BackingField))return;
                if(!retry){
                    w.Tries++;
                    w.Until=MusterPolicy.NextOpportunity(now,hz,false);
                }
                // Native positive scores only. Sign records a recheck.
                __state=retry?-value:value;
                fort._UtilityValue_k__BackingField=MusterPolicy.FortBid;
            }catch(Exception ex){quiet=true;Plugin.L.LogWarning("Sunreach fort priority paused "+ex.Message);}
        }
        static void AfterOffer(PurchaseScheduler __instance,float __state,bool __result,ref IPurchaseAgent __0){
            if(__state==0||__instance==null)return;
            try{
                var fort=__instance._fortificationAgent;
                if(fort==null)return;
                if(fort._UtilityValue_k__BackingField==MusterPolicy.FortBid)
                    fort._UtilityValue_k__BackingField=Math.Abs(__state);
                if(!Match(__instance,out int slot,out int now,out int hz)||!windows.TryGetValue(slot,out var w))return;
                bool selected=__result&&__0!=null&&__0.Pointer==fort.Pointer;
                if(__state<0){
                    if(++w.Rechecks==1)Plugin.L.LogInfo($"Sunreach fort review slot={slot} tick={now} selected={selected}");
                    return;
                }
                if(selected){
                    w.Accepted++;
                    w.Site.Select(now,hz,__instance._blackboard.GamePhaseIndex);
                    w.Rechecks=0;
                }
                w.Until=MusterPolicy.NextOpportunity(now,hz,selected);
                Plugin.L.LogInfo(FormattableString.Invariant($"Sunreach fort bid slot={slot} tick={now} attempt={w.Tries} native={__state:F4} selected={selected} registered={w.Accepted} next={w.Until}"));
            }catch(Exception ex){quiet=true;Plugin.L.LogWarning("Sunreach fort priority readback "+ex.Message);}
        }
        static bool Own(string id) => id is "AIA_CalderaDuel_mp_2p_01" or "AIA_CalderaTwins_mp_4p_01"
            or "AIA_AIApocalypse_mp_6p_01" or "AIA_CalderaSiege_mp_8p_01";
        static bool Engaged(SkirmishAIPlanner planner) {
            var tasks=planner._plan?._assignments;
            if(tasks!=null)for(int i=0;i<tasks.Count;i++) {
                var task=tasks[i]?.Pair.Task?.TryCast<AttackTask>();
                if(task!=null&&!task.IsDefensive)return true;
            }
            return false;
        }
        static LocalPhase Prepare(SkirmishAIPlanner planner,Blackboard board,GamePhase phase,int slot,int now,int hz) {
            var source=phase._config;
            if(source==null)return null;
            int index=board.GamePhaseIndex;
            var phases=board._gamePhases;
            if(index<0 || phases==null || index>=phases.Count || phases[index]==null || phases[index].Pointer!=phase.Pointer)return null;
            var ownPhase=phase.MemberwiseClone().Cast<GamePhase>();
            var copy=source.MemberwiseClone().Cast<GamePhaseSimulationData>();
            if(copy.Pointer==source.Pointer||ownPhase.Pointer==phase.Pointer)throw new InvalidOperationException("shared planning data");
            var original=new Goals(source.MinimumArmyCount,source.MinimumArmyStrength,source.DesiredArmyCount,source.DesiredArmyStrength);
            var raised=MusterPolicy.Size(original,index);
            copy.MinimumArmyCount=raised.MinCount;copy.MinimumArmyStrength=raised.MinRating;
            copy.DesiredArmyCount=raised.DesiredCount;copy.DesiredArmyStrength=raised.DesiredRating;
            int extra=0;var old=source.FortificationToDesiredCount;
            if(old!=null){
                var goals=new Il2Gen.Dictionary<string,int>();
                var it=old.Keys.GetEnumerator();
                while(it.MoveNext()){
                    string name=it.Current;
                    if(!old.TryGetValue(name,out int count))throw new InvalidOperationException("fortification key");
                    int target=MusterPolicy.Forts(count,index);extra+=target-count;
                    goals.Add(name,target);
                }
                if(goals.Count!=old.Count)throw new InvalidOperationException("fort goal count");
                copy.FortificationToDesiredCount=goals;
                if(extra>0)copy.DefendBaseUtility=MusterPolicy.Priority(source.DefendBaseUtility,index);
            }
            int previous=board.MaxOffensiveAttackTasks;
            var difficulties=source.DifficultySettings;
            if(difficulties!=null&&previous>1&&index>=1){
                var settings=new Il2Gen.Dictionary<Difficulty,DifficultySettings>();
                var it=difficulties.Keys.GetEnumerator();
                while(it.MoveNext()){
                    var k=it.Current;
                    if(!difficulties.TryGetValue(k,out var before))throw new InvalidOperationException("missing setting");
                    var cfg=before;
                    if(before!=null&&k==board.Difficulty){
                        cfg=before.MemberwiseClone().Cast<DifficultySettings>();
                        if(cfg.Pointer==before.Pointer)throw new InvalidOperationException("difficulty alias");
                        cfg.MaxOffensiveAttackTasks=MusterPolicy.Groups(before.MaxOffensiveAttackTasks);
                    }
                    settings.Add(k,cfg);
                }
                if(settings.Count!=difficulties.Count)throw new InvalidOperationException("difficulty keys");
                copy.DifficultySettings=settings;
            }
            bool allow=source.AllowActiveBaseAttack;
            bool hold=allow&&index>0&&raised!=original&&!MusterPolicy.Ready(0,board._unitCount,board._armyRating,raised,board.IsBaseDefenseActive(),Engaged(planner));
            copy.AllowActiveBaseAttack=allow&&!hold;
            ownPhase._config=copy;
            var view=ownPhase.Cast<IGamePhase>();
            var all=new Il2Gen.List<IGamePhase>();
            for(int i=0;i<phases.Count;i++)all.Add(i==index?view:phases[i]);
            var prior=board._currentGamePhase;
            var local=new LocalPhase{Board=board.Pointer,Phase=ownPhase.Pointer,PhaseIndex=index,Start=now,Hz=hz,Goal=copy,Native=original,Raised=raised,
                WasAllowed=allow,Hold=hold,Released=!hold,LastCheck=now};
            try {
                board._gamePhases=all;
                board._currentGamePhase=view;
                if(board._currentGamePhase.Pointer!=view.Pointer||board.MinimumArmyCount!=raised.MinCount||
                    board.MinimumArmyRating!=raised.MinRating||board.DesiredArmyCount!=raised.DesiredCount||
                    board.DesiredArmyRating!=raised.DesiredRating||board.AllowActiveBaseAttack!=(allow&&!hold))
                    throw new InvalidOperationException("planner readback");
                Plugin.L.LogInfo($"Sunreach muster slot={slot} tick={now} phase={index} army={original.MinCount}/{original.MinRating}->{raised.MinCount}/{raised.MinRating} desired={raised.DesiredCount}/{raised.DesiredRating} forts=+{extra} base={allow} hold={hold} groups={previous}->{board.MaxOffensiveAttackTasks}");
                return local;
            }catch{board._currentGamePhase=prior;board._gamePhases=phases;throw;}
        }
        static void Free(LocalPhase p) {
            // The battle-owned copy has no dependency on a later replacement or a shared definition.
            if(p==null||p.Released||p.Goal==null)return;
            p.Goal.AllowActiveBaseAttack=p.WasAllowed;p.Released=true;
        }
        static void Visit(Battle b,AISystem system,int slot,int now,int hz) {
            var id=(BattleSlotId)slot;
            if(failed.Contains(slot)||!b._battleParticipantSystem.IsBattleSlotIdValid(id))return;
            if(!system.TryGetSkirmishAIPlanner(id,out var planner)||planner==null)return;
            var bb=planner._blackboard;
            if(bb==null||bb.BattleSlotId!=id)return;
            var phase=bb._currentGamePhase?.TryCast<GamePhase>();
            if(phase==null)return;
            if(!active.TryGetValue(slot,out var p)||p.Board!=bb.Pointer||p.Phase!=phase.Pointer||p.PhaseIndex!=bb.GamePhaseIndex) {
                Free(p);
                var candidate=Prepare(planner,bb,phase,slot,now,hz);
                if(candidate!=null)active[slot]=candidate;
                return;
            }
            if(p.Released||now-p.LastCheck<hz)return;
            p.LastCheck=now;
            int age=(now-p.Start)/hz;
            if(MusterPolicy.Ready(age,bb._unitCount,bb._armyRating,p.Raised,bb.IsBaseDefenseActive(),Engaged(planner))){
                Free(p);
                Plugin.L.LogInfo($"Sunreach release slot={slot} tick={now} phase={p.PhaseIndex} seconds={age} count={bb._unitCount} strength={bb._armyRating}");
            }
        }
        internal static void BeforePlan(AISystem system) {
            if(stop||!_entry||!PlanHook.Active||system==null)return;
            try {
                var b=Battle.Instance;
                if(b==null||b._isMultiplayerGame||b._aiSystem==null||b._aiSystem.Pointer!=system.Pointer||b._battleParticipantSystem==null)return;
                var id=AppDomain.CurrentDomain.GetData("aia.atlas.id")as string;
                if(!Own(id)||id!=EntryId||b._scenarioConfig?.Identifier!=id||_lay==null)return;
                if(session!=b.Pointer){Clear();session=b.Pointer;}
                int now=b.CurrentTick,hz=SimulationConversionUtil.SecondsToTicks(1);
                if(now<1||hz<1)return;
                int count=Slots;
                for(int s=1;s<=count;s++)try{Visit(b,system,s,now,hz);}
                catch(Exception ex){
                    if(active.TryGetValue(s,out var prior))Free(prior);
                    failed.Add(s);Plugin.L.LogWarning($"Sunreach muster stopped slot={s} {ex.GetType().Name} {ex.Message}");
                }
            }catch(Exception ex){
                stop=true;
                foreach(var p in active.Values)try{Free(p);}catch{}
                Plugin.L.LogWarning("Sunreach muster stopped "+ex.Message);
            }
        }
    }
}
