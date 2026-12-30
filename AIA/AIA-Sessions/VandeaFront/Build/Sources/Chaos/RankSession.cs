// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Config;
using KingArt.GameCore;
using KingArt.Ui.Public.Services;
using KingArt.UI.ViewModels;
using UnityEngine;
using Game=KingArt.GameLib.Game;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Setup=Assets.Code.GameSetupService;
namespace Demeisen.Chaos;

internal static class RankSession {
    // One native faction bucket identifies both armies. Its XP establishes
    // the initial position and independently verifies each normal result.
    static readonly TrackEvidence proof=new(6,true,true,true,true,false);
    static NativeProgress progress;
    static RankBook book;
    static volatile EarnedRank live;
    static int highTick,openedAt;
    static float pollAt;
    static bool wrapped;
    static MatchResultViewModel page;
    static MatchResultPayload payload;
    const string VerifiedBucket=NativeProgress.Bucket;
    static int received;
    static FactionGain award;
    static nint setup;
    internal static void Attach(Harmony h){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Plugin.Pack,"aia-research-costs.json")));
        var data=doc.RootElement;
        if(data.GetProperty("faction").GetInt32()!=6)return;
        var loaded=RankBook.Read(data.GetProperty("chaos_ladder"));
        var method=AccessTools.Method(typeof(MatchResultViewModel),"OnPayloadReceived",new[]{typeof(MatchResultPayload)});
        if(method==null)throw new MissingMethodException("progression payload");
        h.Patch(method,postfix:new HarmonyMethod(typeof(RankSession),nameof(Result)));
        if(proof.Verified&&FactionGain.IsChaos(VerifiedBucket)){
            var service=typeof(Assets.Code.Gameplay.GameResultService);
            var entry=AccessTools.Method(service,"OnEndSequenceFinished");
            if(entry==null||entry.GetParameters().Length!=6)throw new MissingMethodException("award hook");
            h.Patch(entry,prefix:new HarmonyMethod(typeof(RankSession),nameof(Award)));
            RankOrders.Attach(h);
            try{TrainingOrders.Attach(h);}catch(Exception e){Plugin.Warn("training bonus unavailable",e);}
        }
        WinFlow.Start(loaded,h);
        progress=new NativeProgress(loaded);
        book=loaded;
        Plugin.Logbook.LogInfo($"Chaos | progression available, verified level source={proof.Verified}");
    }
    internal static bool HasRank=>live?.Earned>0&&!wrapped;
    internal static bool Owns(Slot slot){
        var current=live;
        return current!=null&&!wrapped&&current.Owner.Slot==(int)slot&&current.Earned>0;
    }
    internal static EarnedRank Hud{
        get{
            var game=ServiceLocator.GetService<Game>();
            if(game==null||game.IsMultiplayerGame||!game.IsBattleRunning||game.BattleGeneration!=live?.Owner.Generation)return null;
            return Active(Battle.Instance,game.LocalPlayerBattleSlotId);
        }
    }
    static LocalBattle Identity(Battle b,Slot slot,long gen){
        if(b==null||b.Pointer==IntPtr.Zero||b._isMultiplayerGame||
           (b.ScenarioModes&ScenarioModes.Skirmish)==0||(int)slot<=0)return default;
        var p=b._battleParticipantSystem;
        if(p==null||!p.IsBattleSlotIdValid(slot)||(int)p.GetFaction(slot)!=6||
           p.GetBattleSlotById(slot)?.IsOperatedByHuman()!=true)return default;
        return new((long)b.Pointer,b.RandomSeed,gen,(int)slot,6,true,true,true);
    }
    internal static EarnedRank Active(Battle battle,Slot slot){
        var state=live;
        if(state==null||wrapped||state.Earned==0||battle==null||state.Owner.Slot!=(int)slot)return null;
        var game=ServiceLocator.GetService<Game>();
        if(game==null||game.IsMultiplayerGame||!game.IsBattleRunning||game.LocalPlayerBattleSlotId!=slot||
           game.BattleGeneration!=state.Owner.Generation||game.State!=KingArt.GameLib.GameState.LocalPlaying)return null;
        return state.Controls(Identity(battle,slot,game.BattleGeneration),battle.CurrentTick)?state:null;
    }
    static void Forget(){setup=0;progress?.Clear();}
    static void Award(KingArt.KaosClient.Public.Data.IUserProfile __1,Faction __2,
        Il2CppSystem.Collections.Generic.Dictionary<string,int> __3,long __4,bool __5){
        try{
            var state=live;
            var game=ServiceLocator.GetService<Game>();
            if(!proof.Verified||book==null||state==null||game==null||!game.IsBattleRunning||
               game.IsMultiplayerGame||state.Owner.Generation!=__4||game.BattleGeneration!=__4||
               Identity(Battle.Instance,game.LocalPlayerBattleSlotId,__4)!=state.Owner)return;
            award=default;
            if(++received!=1||__1==null||__5||(int)__2!=6||__3==null||__3.Count!=1||
               !__3.TryGetValue(VerifiedBucket,out int amount)||amount<0)return;
            if(progress==null||!progress.Before(__1,out int before))return;
            award=new FactionGain(__4,6,true,false,1,VerifiedBucket,before,amount);
        }catch(Exception e){Plugin.Warn("rank receipt",e);}
    }
    static void Result(MatchResultViewModel __instance,MatchResultPayload __0){
        try{
            var g=ServiceLocator.GetService<Game>();var current=live;
            if(book==null||current==null||__instance==null||__0==null||g==null||g.IsMultiplayerGame||
               !__0.IsCurrentBattle(g)||__0.BattleGeneration!=current.Owner.Generation||
               Identity(Battle.Instance,g.LocalPlayerBattleSlotId,g.BattleGeneration)!=current.Owner)return;
            if(!wrapped)RankHud.Clear(true);
            WinFlow.Bind(__instance,__0.NewLevel);
            wrapped=true;payload=__0;page=__instance;pollAt=0;
            Observe(g);
        }catch(Exception e){Plugin.Warn("rank result",e);}
    }
    static void Withdraw(bool departed){
        WinFlow.Reset();live=null;page=null;payload=null;highTick=openedAt=-1;wrapped=false;received=0;award=default;
        RankHud.Clear(!departed);TrainingOrders.Clear();Forget();
    }
    static void Match(Game game){
        var b=Battle.Instance;
        var key=Identity(b,game.LocalPlayerBattleSlotId,game.BattleGeneration);
        if(!key.Eligible){if(live!=null)Withdraw(true);return;}
        int tick=b.CurrentTick;
        if(tick<0)return;
        if(live==null||live.Owner!=key||tick<highTick){
            if(live!=null)Withdraw(true);
            Forget();openedAt=tick;award=default;received=0;
            live=new EarnedRank(book,proof,key,tick,default);
        }
        highTick=tick;
        // Only admit a fresh profile read at the opening. Never remove orders
        // already in progress to apply a late or stale level change.
        if(proof.Verified&&tick<=80&&openedAt<=16&&live.Earned==0){
            var level=progress.Read();
            if(level.Valid){
                var score=WinFlow.Open(game,key,progress,level);
                if(!score.Valid)return;
                live=new EarnedRank(book,proof,key,tick,level,score.Rank);
                Plugin.Logbook.LogInfo($"Chaos | native eligibility rank={level.Rank} xp={level.Experience} tick={tick} firstUse={progress.FirstUse}");
            }
        }
    }
    static bool Menu(IUiService ui){
        var gss=ServiceLocator.GetService<Setup>();
        var s=gss?.CurrentSetup;
        if(s==null||s.IsMultiplayer||s.SetupType!=Assets.Code.GameSetupType.Skirmish||
           gss.CurrentState!=Assets.Code.GameSetupState.Created)return false;
        var local=gss.LocalSetupSlot;
        if(local==null||!local.IsOccupiedByLocalPlayer||local.BattleSetup==null||(int)local.BattleSetup.ChosenFaction!=6)return false;
        var vm=ui.GetViewModel<ScenarioSetupViewModel>("ScenarioSetup");
        if(vm==null||!ui.IsWindowShown(vm.Id))return false;
        var view=ui.GetView(vm.Id);
        if(view==null||!view.Root||view.ViewModel==null||view.ViewModel.Pointer!=vm.Pointer)return false;
        if(setup!=s.Pointer)Forget();
        var level=progress.Read(s.UserProfileManager);setup=s.Pointer;
        var score=WinFlow.Preview(progress,level);
        return RankPanel.Present(view.Root,book,false,score,0,0);
    }
    static bool Results(Game g,IUiService ui){
        var v=page;var result=payload;var state=live;
        if(state==null||v==null||result==null||!result.IsCurrentBattle(g)||state.Owner.Generation!=g.BattleGeneration||
           !v.Ready||!v.ResultSubTabActive||!ui.IsWindowShown(v.Id)||v.PlayProgressBarAnimation||
           v.PlayLevelUpAnimation||v._levelUps>0||(v._animationActionQueue?.Count??0)>0)return false;
        var view=ui.GetView(v.Id);
        if(view==null||!view.Root||view.ViewModel==null||view.ViewModel.Pointer!=v.Pointer)return false;
        if(WinFlow.Committed&&!WinFlow.Display(v,result))return false;
        return RankPanel.Present(view.Root,book,true,WinFlow.Current,state.Earned,WinFlow.Received);
    }
    static bool Confirmed(Game g,MatchResultViewModel v,EarnedRank state,MatchResultPayload result,
                          out int before,out int after){
        before=after=0;
        if(received!=1||g==null||v==null||result==null||state==null||
           result.BattleGeneration!=state.Owner.Generation||!result.IsCurrentBattle(g))return false;
        var latest=v.GameResultService?.LastMatchResultPayload;
        if(latest==null||latest.Pointer!=result.Pointer||!latest.IsCurrentBattle(g))return false;
        var value=new EarnedResult(result.BattleGeneration,true,result.RewardsConfirmed,
            result.GameResultTransmissionFailed||v.GameResultTransmissionFailed,
            result.OldXP,result.NewXP,result.OldLevel,result.NewLevel,result.AwardedBaseXp,result.AwardedBonusXp);
        return state.Confirm(value,award,VerifiedBucket,out before,out after);
    }
    static void Observe(Game g){
        if(!wrapped||live==null||page==null||payload==null||WinFlow.Committed||!WinFlow.HasBattle)return;
        var local=Identity(Battle.Instance,g.LocalPlayerBattleSlotId,g.BattleGeneration);
        if(local!=live.Owner)return;
        bool joined=Confirmed(g,page,live,payload,out _,out _);
        WinFlow.Record(g,page,payload,local,progress,joined,received,award);
    }
    internal static int PortraitRank(MatchResultViewModel view){
        var state=live;
        if(!wrapped||state==null||book==null||view==null||page==null||
            page.Pointer!=view.Pointer||payload==null)return 0;
        var g=ServiceLocator.GetService<Game>();
        if(g==null||g.IsMultiplayerGame||state.Owner.Generation!=g.BattleGeneration||
           !g.IsBattleRunning||!payload.IsCurrentBattle(g))return 0;
        return WinFlow.Display(view,payload)?WinFlow.Current.Rank:state.Earned;
    }
    internal static BarValues ResultBar(MatchResultViewModel view){
        if(!WinFlow.Committed||view==null||!view.Ready||view.ResetProgressValue||
           view.PlayProgressBarAnimation||view.PlayLevelUpAnimation||view._levelUps>0||
           (view._animationActionQueue?.Count??-1)!=0||PortraitRank(view)==0||
           !WinFlow.Display(view,payload)||view.CurrentLevel!=payload.NewLevel)return default;
        var score=WinFlow.Current;
        return score.Valid?new BarValues(view.CurrentLevel,view.TargetProgressBarValue,score.Rank,score.Fraction):default;
    }
    internal static void Tick(){
        if(book==null)return;
        try{
            float now=Time.unscaledTime;
            if(now<pollAt)return;
            pollAt=now+.16f;
            var g=ServiceLocator.GetService<Game>();
            if(g==null||g.IsMultiplayerGame){
                if(live!=null||setup!=0)Withdraw(true);
                RankPanel.Clear();ChaosFooter.Clear();return;
            }
            if(g.IsBattleRunning){
                ChaosFooter.Clear();
                if(wrapped&&live?.Owner.Generation!=g.BattleGeneration)Withdraw(true);
                if(!wrapped&&g.State==KingArt.GameLib.GameState.LocalPlaying)Match(g);
                if(!wrapped){RankPanel.Clear();return;}
                Observe(g);
            }else if(live!=null)Withdraw(true);
            var machine=ServiceLocator.GetService<IUiStateMachine>();
            var ui=ServiceLocator.GetService<IUiService>();
            bool visible=ui!=null&&machine!=null&&!machine.InTransition;
            if(!g.IsBattleRunning&&visible&&machine.CurrentStateId=="MainMenu")
                ChaosFooter.Inspect(ui,progress,book);
            else if(!g.IsBattleRunning)ChaosFooter.Clear();
            if(visible){
                if(!g.IsBattleRunning&&machine.CurrentStateId=="ScenarioSetup"&&Menu(ui))return;
                if(wrapped&&machine.CurrentStateId=="MatchResult"&&Results(g,ui))return;
            }
            if(!g.IsBattleRunning&&setup!=0)Forget();
            RankPanel.Clear();
        }catch(Exception e){RankPanel.Clear();ChaosFooter.Clear();Plugin.Warn("rank presentation",e);}
    }
    internal static void Stop(){Withdraw(true);WinFlow.Stop();RankPanel.Clear();ChaosFooter.Clear();book=null;progress=null;}
}
