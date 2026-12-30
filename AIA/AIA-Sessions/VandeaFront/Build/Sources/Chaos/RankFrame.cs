// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;
using TypeOf=Il2CppInterop.Runtime.Il2CppType;
namespace Demeisen.Chaos;

// At most one texture per active portrait. Tab changes retire UI elements
// immediately while keeping a single image resident until the view closes.
internal sealed class RankFrame{
    internal RawImage Anchor{get;private set;}
    internal RawImage Art{get;private set;}
    internal RankPortrait Key{get;private set;}
    Texture2D image;
    CanvasRenderer held;
    GameObject plate;
    float original,aspect;

    internal static bool Active(RawImage img){
        if(!img||!img.isActiveAndEnabled||!img.gameObject.activeInHierarchy||!img.texture)return false;
        var rect=img.rectTransform;
        return rect&&rect.rect.width>=100&&rect.rect.height>=100&&img.color.a>.01f;
    }
    static GameObject Child(RawImage anchor,string name){
        var child=new GameObject(name,TypeOf.Of<RectTransform>());
        child.hideFlags=HideFlags.HideAndDontSave;
        child.layer=anchor.gameObject.layer;
        var frame=child.GetComponent<RectTransform>();
        frame.SetParent(anchor.rectTransform,false);
        frame.anchorMin=Vector2.zero;frame.anchorMax=Vector2.one;
        frame.offsetMin=frame.offsetMax=Vector2.zero;
        frame.localScale=Vector3.one;
        return child;
    }
    internal bool Show(RawImage anchor,RankPortrait unit,string layer="Chaos result"){
        if(!Active(anchor)){Hide();return false;}
        if(Art&&Anchor&&Anchor.Pointer==anchor.Pointer&&Key==unit&&image&&Art.texture&&
           Art.texture.Pointer==image.Pointer&&(!unit.Dies||plate)){
            Refresh();return false;
        }
        Hide();
        if(!image||Key!=unit){
            if(image)Object.Destroy(image);
            image=null;
            Key=unit;
            image=unit.Load();
        }
        Anchor=anchor;
        if(unit.Dies){
            plate=Child(anchor,layer+" ground");
            var backing=plate.AddComponent<Image>();
            backing.raycastTarget=false;backing.maskable=true;
            backing.color=new Color(.035f,.028f,.023f,1f);
        }
        var patch=Child(anchor,layer);
        try{
            Art=patch.AddComponent<RawImage>();
            Art.raycastTarget=false;Art.maskable=true;Art.texture=image;
            Refresh();
        }catch{
            if(!Art)Retire(patch);
            Hide();throw;
        }
        return true;
    }
    void Uncover(){
        var saved=held;held=null;
        if(saved&&saved.GetAlpha()==0f)saved.SetAlpha(original);
    }
    internal void Refresh(){
        if(!Active(Anchor)||!Art||!Art.texture||!Art.isActiveAndEnabled||!Art.gameObject.activeInHierarchy){
            Hide();return;
        }
        var size=Anchor.rectTransform.rect;
        float value=size.width/size.height;
        if(aspect!=value){
            Key.Fit(Art,value);aspect=value;
        }
        var source=Anchor.canvasRenderer;
        if(!source){Uncover();return;}
        if(held&&held.Pointer!=source.Pointer)Uncover();
        float next=source.GetAlpha();
        if(!float.IsFinite(next)||next<=0)return;
        held=source;original=next;source.SetAlpha(0f);
    }
    static void Retire(GameObject item){
        if(!item)return;
        item.SetActive(false);Object.Destroy(item);
    }
    internal void Hide(){
        Uncover();
        Retire(plate);
        if(Art)Retire(Art.gameObject);
        Anchor=null;plate=null;Art=null;aspect=0;
    }
    internal void Reset(){
        Hide();
        if(image)Object.Destroy(image);
        image=null;Key=default;
    }
}
