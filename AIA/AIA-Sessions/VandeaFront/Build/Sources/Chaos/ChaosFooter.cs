// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using KingArt.Ui.Public.Services;
using KingArt.UI.ViewModels;
using UnityEngine;
using UnityEngine.UI;
using Binding=Assets.Code.UI.com.kingart.dow.ui.MVVM.AnimatedPortraitBinding;
namespace Demeisen.Chaos;

// The native footer sometimes temporarily displays a different faction on
// returning to the menu. Never put Chaos art on that faction's progress bar.
internal static class ChaosFooter{
    static readonly RankFrame art=new();
    static readonly EarnedBar level=new();
    static readonly string[] LeafToRoot={
        "3DRender","3DRender","ArtContainer","DynamicContent",
        "MenuModule_PlayerHeroProfile_New","MenuModule_Footer","MenuFooter"
    };
    static string last;
    static void Note(string state){
        if(last==state)return;
        last=state;
        Plugin.Logbook.LogInfo("Chaos | footer "+state);
    }
    internal static void Clear(){
        if(art.Art)Note("released");
        level.Clear();art.Reset();
    }
    internal static void Inspect(IUiService ui,NativeProgress progress,RankBook book){
        try{
            if(!Present(ui,progress,book))Clear();
        }catch(Exception e){Clear();Plugin.Warn("footer portrait",e);}
    }
    // The native animation binding can be disabled while its 512-square
    // RawImage remains active in the known local profile slot.
    static bool StaticSlot(GameObject root,RawImage target,int bindings){
        if(bindings!=1||!root||!target.texture)return false;
        var renderer=target.canvasRenderer;
        if(!renderer)return false;
        bool ours=art.Anchor&&art.Art&&art.Anchor.Pointer==target.Pointer&&art.Art.gameObject.activeInHierarchy;
        if(!ours&&(renderer.cull||!(renderer.GetAlpha()>.01f)||!(renderer.GetInheritedAlpha()>.01f)))return false;
        var node=target.transform;
        foreach(var expected in LeafToRoot){
            if(!node||node.name!=expected)return false;
            node=node.parent;
        }
        return node&&node.gameObject.Pointer==root.Pointer&&node.name=="MenuFooter";
    }
    static bool Present(IUiService ui,NativeProgress progress,RankBook book){
        var bar=ui.GetViewModel<MenuFooterViewModel>();
        if(bar==null||!bar.PlayerProfileVisible||(int)bar._lastPlayedFaction!=6||
           ((int)bar.OverrideLastPlayFaction is not (-1 or 6)))return false;
        var value=progress.Read(bar.UserProfileManager);
        if(!value.Valid||!int.TryParse($"{bar.LevelText}",out int label)||label!=book.At(value.Rank).NativeLabel||
           !float.IsFinite(bar.LevelProgress)||Math.Abs(bar.LevelProgress-value.Fraction)>.0001f){
            Note("awaiting matching local cache");return false;
        }
        var view=ui.GetView(bar.Id);
        if(view==null||!view.Root||!view.Root.activeInHierarchy||view.ViewModel==null||
           view.ViewModel.Pointer!=bar.Pointer){
            Note("awaiting current footer view");return false;
        }
        var bindings=view.Root.GetComponentsInChildren<Binding>(false);
        RawImage slot=null;
        int count=0;
        foreach(var b in bindings){
            if(!b||!b.gameObject.activeInHierarchy)continue;
            var target=b.TargetImage;
            if(!RankFrame.Active(target)||!target.transform.IsChildOf(view.Root.transform))continue;
            if(!b.isActiveAndEnabled&&!StaticSlot(view.Root,target,bindings.Length))continue;
            if(slot&&slot.Pointer==target.Pointer)continue;
            count++;slot=target;
        }
        if(count!=1){Note($"bindings={bindings.Length} eligible={count}");return false;}
        var score=WinFlow.Preview(progress,value);
        if(!score.Valid){Note("awaiting verified Chaos progress");return false;}
        var key=RankPortrait.Select(score.Rank,null);
        if(art.Show(slot,key,"Chaos faction portrait"))
            Note($"shown {key.Unit} rank={score.Rank} native={value.Rank} source={slot.GetInstanceID()} copy={art.Art.GetInstanceID()}");
        if(!art.Art)return false;
        level.Show(slot,new BarValues(label,bar.LevelProgress,score.Rank,score.Fraction),true);
        return true;
    }
}
