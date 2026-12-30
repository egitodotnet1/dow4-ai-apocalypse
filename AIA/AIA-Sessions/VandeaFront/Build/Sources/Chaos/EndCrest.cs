// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;
using TypeOf=Il2CppInterop.Runtime.Il2CppType;
namespace Demeisen.Chaos;

// MatchResult's VictorySPM is inactive on faction 6. Reuse the same Chaos
// Undivided alpha mask as the lower XP badge. All layers are non-interactive.
internal static class EndCrest{
    static RectTransform frame;
    static Texture2D symbol;
    static bool failed;
    static RectTransform Node(Transform host,string title){
        var go=new GameObject("Chaos • "+title,TypeOf.Of<RectTransform>());
        go.layer=host.gameObject.layer;
        go.hideFlags=HideFlags.HideAndDontSave;
        var rect=go.GetComponent<RectTransform>();
        rect.SetParent(host,false);
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
        return rect;
    }
    static void Plate(string name,float x,float y,float span,Color tint){
        var rect=Node(frame,name);
        rect.anchoredPosition=new Vector2(x,y);
        rect.sizeDelta=new Vector2(span,span);
        var surface=rect.gameObject.AddComponent<RawImage>();
        surface.raycastTarget=false;surface.maskable=false;surface.texture=symbol;surface.color=tint;
    }
    static void Build(RectTransform parent,Transform module){
        if(!symbol){
            var f=Path.Combine(Plugin.Pack,"portraits","chaos_undivided.png");
            symbol=new Texture2D(2,2,TextureFormat.RGBA32,false);
            symbol.hideFlags=HideFlags.HideAndDontSave;
            symbol.name="Chaos Undivided • results";
            if(!ImageConversion.LoadImage(symbol,File.ReadAllBytes(f),true)||symbol.width!=symbol.height||
                symbol.width<96||symbol.width>512)throw new InvalidDataException("Chaos crest");
            symbol.filterMode=FilterMode.Bilinear;symbol.wrapMode=TextureWrapMode.Clamp;
        }
        frame=Node(parent,"victory crest");
        frame.sizeDelta=new Vector2(560,560);
        frame.SetSiblingIndex(module.GetSiblingIndex()+1);
        Plate("shadow",0,-12,563,new Color(.025f,.011f,.009f,.94f));
        Plate("iron",0,0,555,new Color(.074f,.04f,.032f));
        Plate("rim",-2,6,538,new Color(.97f,.78f,.46f));
        Plate("burnish",1,-1,536,new Color(.46f,.225f,.12f));
        Plate("patina",2,2,512,new Color(.29f,.119f,.059f));
        Plate("face",-1,5,508,new Color(.8f,.525f,.235f));
        Plugin.Logbook.LogInfo("Chaos | matching victory crest attached");
    }
    internal static void Draw(RawImage portrait,bool winner){
        if(!winner||failed||!portrait){Hide();return;}
        try{
            if(!Supported(portrait,out var holder,out var module,out var title)){Hide();return;}
            if(frame&&(!frame.gameObject.activeInHierarchy||frame.parent?.Pointer!=holder.Pointer))Hide();
            var parent=holder.GetComponent<RectTransform>();
            var label=title.GetComponent<RectTransform>();
            if(!parent||!label||parent.rect.width<=0||parent.rect.height<=0){Hide();return;}
            if(!FitHeader(portrait,parent,label,out var centre,out var size)){Hide();return;}
            if(!frame)Build(parent,module);
            frame.localScale=size;
            frame.localPosition=centre;
        }catch(Exception e){failed=true;Hide();Plugin.Warn("Chaos crest",e);}
    }
    static bool FitHeader(RawImage portrait,RectTransform parent,RectTransform title,out Vector3 centre,out Vector3 size){
        centre=default;size=default;
        var canvas=portrait.canvas;
        if(!canvas)return false;
        var root=canvas.rootCanvas?canvas.rootCanvas:canvas;
        bool overlay=root.renderMode==RenderMode.ScreenSpaceOverlay;
        var camera=overlay?null:root.worldCamera;
        if(!overlay&&!camera)return false;
        Vector2 ScreenPoint(Vector3 world)=>RectTransformUtility.WorldToScreenPoint(camera,world);
        var origin=ScreenPoint(parent.TransformPoint(Vector3.zero));
        var right=ScreenPoint(parent.TransformPoint(new Vector3(512,0,0)))-origin;
        var up=ScreenPoint(parent.TransformPoint(new Vector3(0,512,0)))-origin;
        if(Math.Abs(right.y)>.05f||Math.Abs(up.x)>.05f)return false;
        // Align to the native map caption's top edge, including localized
        // labels and the parent canvas scale. Its pivot is not the top.
        var child=title.Find("MatchTitle");
        if(!child||!child.gameObject.activeInHierarchy)return false;
        var map=child.GetComponent<RectTransform>();
        if(!map||map.rect.width<=0||map.rect.height<=0)return false;
        var aim=ScreenPoint(map.TransformPoint(new Vector3(map.rect.center.x,map.rect.yMax,0)));
        float line=Screen.height-aim.y;
        var box=parent.rect;
        var start=ScreenPoint(parent.TransformPoint(new Vector3(box.xMin,box.yMax,0)));
        var end=ScreenPoint(parent.TransformPoint(new Vector3(box.xMax,box.yMin,0)));
        if(!CrestSpace.Fit(Screen.width,Screen.height,aim.x,line,out var area)||
           !area.Within(start.x,Screen.height-start.y,end.x,Screen.height-end.y)||
           !area.Place(origin.x,origin.y,right.x/512,up.y/512,Screen.height,out float x,out float y,out float sx,out float sy))return false;
        centre=new Vector3(x,y,0f);
        size=new Vector3(sx,sy,1f);
        return true;
    }
    static bool Supported(RawImage portrait,out Transform holder,out Transform module,out Transform title){
        holder=module=title=null;
        var node=portrait.transform;
        for(int i=0;node&&i<15&&node.name!="MenuModule_MatchEnd";i++)node=node.parent;
        if(!node||node.name!="MenuModule_MatchEnd")return false;
        // The results module clips the top 70% of the crest. The full-screen
        // overlay is the closest unmasked sibling host owned by this window.
        module=node;
        holder=module.parent;
        if(!holder||holder.name!="MenuModule_MatchEndOverlay"||!holder.parent||
           holder.parent.name!="MatchResult"||!holder.gameObject.activeInHierarchy)return false;
        for(var p=holder;p;p=p.parent){
            var clip=p.GetComponent<RectMask2D>();
            var stencil=p.GetComponent<Mask>();
            if((clip&&clip.isActiveAndEnabled)||(stencil&&stencil.isActiveAndEnabled))return false;
        }
        var art=module.Find("MatchConclusionArtContainer");
        if(!art||!art.gameObject.activeInHierarchy)return false;
        title=art.Find("MainTitle");
        var victory=art.Find("Victory");
        if(!title||!title.gameObject.activeInHierarchy||!victory)return false;
        // Preserve any native art a later game update supplies.
        foreach(var graphic in victory.GetComponentsInChildren<Image>(false))
            if(graphic&&graphic.isActiveAndEnabled&&graphic.sprite&&graphic.color.a>.01f)return false;
        return true;
    }
    internal static void Hide(){
        if(frame){frame.gameObject.SetActive(false);Object.Destroy(frame.gameObject);}
        frame=null;
    }
    internal static void Reset(){
        Hide();failed=false;
        if(symbol)Object.Destroy(symbol);
        symbol=null;
    }
}
