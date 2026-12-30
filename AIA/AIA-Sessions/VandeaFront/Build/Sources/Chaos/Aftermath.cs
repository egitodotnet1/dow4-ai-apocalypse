// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Config;
using KingArt.GameCore;
using KingArt.Ui.Public.Services;
using KingArt.UI.ViewModels;
using UnityEngine;
using UnityEngine.UI;
using Game=KingArt.GameLib.Game;
using Binding=Assets.Code.UI.com.kingart.dow.ui.MVVM.AnimatedPortraitBinding;
namespace Demeisen.Chaos;

// The result window also serves other factions. Keep the puppet, controls and
// progression model intact. The opaque illustration lives only in its own child.
internal static class Aftermath {
    const string Fallback="unit_cha_lord";
    const string PathSuffix="MainContent/Results/CenterComponent/ArtContainer/3DRender";
    sealed record Witness(IntPtr Battle,long Generation,int Slot);
    static Witness owner;
    static MatchResultViewModel panel;
    static readonly RankFrame frame=new();
    static readonly EarnedBar progress=new();
    static float retry;
    static Witness failed;
    static bool shown;
    internal static void Attach(Harmony h){
        var method=AccessTools.Method(typeof(MatchResultViewModel),"OnPayloadReceived",new[]{typeof(MatchResultPayload)});
        if(method==null)throw new MissingMemberException("MatchResult payload");
        h.Patch(method,postfix:new HarmonyMethod(typeof(Aftermath),nameof(Results)));
    }
    // Rank and portrait belong to the native faction, including the opening
    // before a production building exists. Never infer identity from a unit.
    static bool HumanChaos(Game game,Battle battle){
        var people=battle._battleParticipantSystem;
        var slot=game.LocalPlayerBattleSlotId;
        return (int)slot>0&&people!=null&&people.IsBattleSlotIdValid(slot)&&
               (int)people.GetFaction(slot)==6&&people.GetBattleSlotById(slot)?.IsOperatedByHuman()==true;
    }
    internal static void Seen(IntPtr ptr,Dictionary<int,string> _){
        try{
            var b=Battle.Instance;
            if(b==null||b.Pointer!=ptr||b._isMultiplayerGame||(b.ScenarioModes&ScenarioModes.Skirmish)==0)return;
            var g=ServiceLocator.GetService<Game>();
            if(g==null||!g.IsBattleRunning||g.IsMultiplayerGame||g.State!=KingArt.GameLib.GameState.LocalPlaying)return;
            int slot=(int)g.LocalPlayerBattleSlotId;
            bool Same(Witness w)=>w!=null&&w.Battle==ptr&&w.Generation==g.BattleGeneration&&w.Slot==slot;
            if(Same(owner)||Same(failed))return;
            if(!HumanChaos(g,b))return;
            Reset();
            failed=null;
            owner=new Witness(ptr,g.BattleGeneration,slot);
            Plugin.Logbook.LogInfo($"Chaos | result identity faction=6 slot={slot} generation={owner.Generation}");
        }catch(Exception e){Fail(e);}
    }
    internal static bool Local(Game game){
        if(game==null||owner==null||game.IsMultiplayerGame||!game.IsBattleRunning||
           owner.Generation!=game.BattleGeneration||owner.Slot!=(int)game.LocalPlayerBattleSlotId)return false;
        var b=Battle.Instance;
        return b!=null&&!b._isMultiplayerGame&&b.Pointer==owner.Battle&&
               (b.ScenarioModes&ScenarioModes.Skirmish)!=0&&HumanChaos(game,b);
    }
    static void Results(MatchResultViewModel __instance,MatchResultPayload __0){
        if(owner==null)return;
        try{
            Hide();panel=null;shown=false;retry=0;
            var game=ServiceLocator.GetService<Game>();
            if(__instance!=null&&__0!=null&&Local(game)&&__0.IsCurrentBattle(game)){
                panel=__instance;
                Plugin.Logbook.LogInfo($"Chaos | current match results generation={owner.Generation} faction=6");
            }
        }catch(Exception e){Fail(e);}
    }
    static RawImage Unique(GameObject root){
        RawImage found=null;
        foreach(var b in root.GetComponentsInChildren<Binding>(false)){
            if(!b||!b.isActiveAndEnabled)continue;
            var img=b.TargetImage;
            if(!RankFrame.Active(img))continue;
            if(found)return null;
            found=img;
        }
        if(!found)return null;
        string path=found.gameObject.name;
        Transform t=found.transform.parent;
        for(int i=0;t&&i<20;i++,t=t.parent){
            path=t.name+"/"+path;
            if(t.gameObject.Pointer==root.Pointer)
                return path.EndsWith("/"+PathSuffix,StringComparison.Ordinal)?found:null;
        }
        return null;
    }
    static void Place(RawImage anchor){
        int rank=RankSession.PortraitRank(panel);
        var key=RankPortrait.Select(rank,Fallback);
        if(!frame.Show(anchor,key))return;
        shown=true;
        Plugin.Logbook.LogInfo($"Chaos | result card shown {key.Unit} source={anchor.GetInstanceID()} copy={frame.Art.GetInstanceID()} rank={rank} faction=6");
    }
    internal static void Draw(){
        if(owner==null||panel==null)return;
        try{
            if(!Local(ServiceLocator.GetService<Game>())){Reset();return;}
            var state=ServiceLocator.GetService<IUiStateMachine>();
            var ui=ServiceLocator.GetService<IUiService>();
            if(ui==null||state==null||state.InTransition||state.CurrentStateId!="MatchResult"||
               !panel.Ready||!panel.ResultSubTabActive||!ui.IsWindowShown(panel.Id)){
                Hide();return;
            }
            var view=ui.GetView(panel.Id);
            if(view==null||!view.Root||view.ViewModel==null||view.ViewModel.Pointer!=panel.Pointer){
                Hide();return;
            }
            if(shown&&(!RankFrame.Active(frame.Anchor)||!frame.Anchor.transform.IsChildOf(view.Root.transform)))Hide();
            if(Time.unscaledTime>=retry){
                retry=Time.unscaledTime+.2f;
                var anchor=Unique(view.Root);
                if(!anchor){Hide();return;}
                Place(anchor);
                if(shown)progress.Show(anchor,RankSession.ResultBar(panel),false);
                else progress.Clear();
                EndCrest.Draw(anchor,panel.LocalPlayerIsWinner&&!panel.MatchDraw);
            }
            if(shown)frame.Refresh();
        }catch(Exception e){Fail(e);}
    }
    static void Hide(){
        progress.Clear();frame.Hide();EndCrest.Hide();
        if(shown)Plugin.Logbook.LogInfo("Chaos | result card hidden");
        shown=false;
    }
    internal static void Reset(){
        Hide();frame.Reset();EndCrest.Reset();
        panel=null;owner=null;retry=0;
    }
    static void Fail(Exception error){
        // Keep a failed result out of this match only. The next generation
        // gets an independent attempt, even when Unity reuses a pointer.
        failed=owner;
        try{Reset();}catch(Exception cleanup){Plugin.Warn("result card cleanup",cleanup);}
        Plugin.Warn("keeping stock result image",error);
    }
}
