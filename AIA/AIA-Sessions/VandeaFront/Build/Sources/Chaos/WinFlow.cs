// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using HarmonyLib;
using KingArt.UI.ViewModels;
using KingArt.Ui.Public.Services;
using KingArt.GameCore;
using KingArt.BattleLib;
using KingArt.BattleLib.Config;
using Game=KingArt.GameLib.Game;
using UnityEngine;
namespace Demeisen.Chaos;

// This adapter has no grant API. The native game owns victory, Steam XP
// and the original results view. The only write is to a verified local scope.
internal static class WinFlow {
    static WinTrack track;
    static WinCampaign campaign;
    static WinMatch match;
    static WinReveal reveal;
    static string last;
    static float nextCheck;
    static nint panel;
    static int targetLevel;
    internal static WinTrack Track=>track;
    internal static void Start(RankBook book,Harmony harmony){
        track=WinPlan.Read(book);
        nextCheck=0;
        AttachScope();
        try{
            void Watch(string method,string listener){
                var hook=AccessTools.Method(typeof(MatchResultViewModel),method,Type.EmptyTypes);
                if(hook!=null)harmony.Patch(hook,prefix:new HarmonyMethod(typeof(WinFlow),listener));
            }
            Watch("StartGainExpAnimation",nameof(BarStart));
            Watch("OnProgressBarAnimationFinish",nameof(BarDone));
        }catch(Exception e){Note("bar timing fallback "+e.GetType().Name);}
    }
    static void Note(string msg){
        if(msg==last)return;
        last=msg;Plugin.Logbook.LogInfo("Chaos | Undivided wins "+msg);
    }
    static bool AttachScope(){
        if(campaign!=null)return true;
        if(track==null||Time.unscaledTime<nextCheck)return false;
        nextCheck=Time.unscaledTime+1f;
        try{
            var folder=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var place=WinScope.Resolve(Plugin.Dir,folder,Environment.ProcessId);
            if(place==null){Note("waiting for recognized launcher");return false;}
            campaign=new WinCampaign(track,place);
            Note("v1 ready mode="+(campaign.IsTrial?"isolated":"vandea")+" cap=126");
            return true;
        }catch(Exception error){
            Note("scope unavailable "+error.GetType().Name);return false;
        }
    }
    internal static WinScore Preview(NativeProgress native,LevelRead read){
        if(!read.Valid||native==null||!AttachScope())return default;
        try{return campaign.Preview(native.Account,read.Experience).Score;}
        catch(Exception e){Note("ledger unavailable "+e.GetType().Name);return default;}
    }
    internal static void Reset(){
        campaign?.Invalidate();match=null;reveal=null;panel=0;
    }
    internal static void Stop(){Reset();campaign=null;track=null;last=null;}
    internal static WinScore Open(Game game,LocalBattle local,NativeProgress native,LevelRead read){
        if(!AttachScope()||game==null||game.IsMultiplayerGame||!game.IsBattleRunning||
           game.State!=KingArt.GameLib.GameState.LocalPlaying||!native.CurrentOwner())return default;
        try{
            match=campaign.Begin(local,native.Account,read,(int)game.LocalPlayerTeamId,game.CurrentGameID);
            if(match==null)return default;
            var b=match.Opening;
            Note($"admitted rank={b.Score.Rank} points={b.Score.Display} seed={b.SeedXp} records={b.Awards} generation={local.Generation} nativeId={match.NativeId} team={(int)game.LocalPlayerTeamId}");
            return b.Score;
        }catch(Exception e){Note("admission unavailable "+e.GetType().Name);return default;}
    }
    internal static void Bind(MatchResultViewModel view,int terminal){
        if(view==null||panel==view.Pointer)return;
        panel=view.Pointer;targetLevel=terminal;reveal=new WinReveal();
    }
    static void BarStart(MatchResultViewModel __instance){
        if(__instance!=null&&panel==__instance.Pointer)reveal?.BeginBar(__instance.CurrentLevel==targetLevel);
    }
    static void BarDone(MatchResultViewModel __instance){
        if(__instance!=null&&panel==__instance.Pointer)reveal?.EndBar();
    }
    internal static bool Committed=>match?.Finished==true;
    internal static WinScore Current=>match?.Current??default;
    internal static int Received=>match?.Posted.Granted??0;
    internal static bool HasBattle=>match!=null;
    internal static void Record(Game g,MatchResultViewModel view,MatchResultPayload p,LocalBattle local,
        NativeProgress owner,bool joined,int events,FactionGain award){
        if(match==null||match.Finished||view==null||p==null||view.Pointer!=panel||!view.Ready||g==null||
           !g.IsBattleRunning||g.IsMultiplayerGame||g.BattleGeneration!=local.Generation||
           p.BattleGeneration!=local.Generation||!p.IsCurrentBattle(g))return;
        try{
            var data=p.ResultData;
            var teams=new List<int>();
            foreach(var team in data.AffectedTeamIds)teams.Add((int)team);
            int self=(int)g.LocalPlayerTeamId;
            bool localUser=owner.CurrentOwner()&&match.Matches(local,owner.Account,self,g.CurrentGameID);
            bool gain=events==1&&joined&&award.Count==1;
            bool zero=gain&&award.Amount==0&&p.AwardedBaseXp==0&&p.AwardedBonusXp==0&&p.NewXP==p.OldXP;
            bool active=g.State==KingArt.GameLib.GameState.LocalPlaying;
            bool ok=!p.GameResultTransmissionFailed&&!view.GameResultTransmissionFailed;
            var e=new LocalOutcome(local.Solo,local.Skirmish,active,local.Human,localUser,gain,true,view.Ready,
                !ok,view.MatchDraw,view.LocalPlayerIsWinner,view.Winners?.Count??0,
                data.GameFinishedType.ToString(),data.GameFinishedResult.ToString(),self,teams.ToArray(),
                p.OldXP,p.NewXP,events,zero);
            var paid=match.Finish(local,owner.Account,g.CurrentGameID,e);
            Note($"outcome={e.Result} end={e.End} winner={e.Winner} winners={e.Winners} teams={string.Join(",",teams)} self={self} local={localUser} game={g.State} joined={gain} events={events} zero={zero} previous={p.OldXP} current={p.NewXP} status={paid.Reason} added={paid.Granted} points={paid.Balance.Score.Display} rank={paid.Balance.Score.Rank} records={paid.Balance.Awards}");
        }catch(Exception e){Note("result pending "+e.GetType().Name);}
    }
    internal static bool Display(MatchResultViewModel view,MatchResultPayload result){
        if(!Committed||view==null||result==null||view.Pointer!=panel||reveal==null)return false;
        return reveal.Ready(Time.unscaledTime,view.Ready,view.ResetProgressValue,view.PlayProgressBarAnimation,
            !view.PlayLevelUpAnimation&&view._levelUps<=0&&(view._animationActionQueue?.Count??-1)==0,
            view.CurrentLevel==result.NewLevel,result.OldXP==result.NewXP);
    }
}