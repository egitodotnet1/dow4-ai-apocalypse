// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Object=UnityEngine.Object;
using TypeOf=Il2CppInterop.Runtime.Il2CppType;
namespace Demeisen.Chaos;

// A verified local result and a verified local footer each own a pair.
// The game continues to own the original numeral, XP fraction and animation.
internal readonly record struct BarValues(int Native,float Original,int Rank,float Fraction){
    internal bool Valid=>Native is >=1 and <=42&&Rank is >=1 and <=42&&
        Original>=0&&Original<=1&&Fraction>=0&&Fraction<=1;
    internal bool Changed=>Valid&&(Native!=Rank||Math.Abs(Original-Fraction)>.0001f);
    internal bool Matches(string label,float amount)=>Valid&&
        int.TryParse(label,NumberStyles.None,CultureInfo.InvariantCulture,out int shown)&&
        shown==Native&&Math.Abs(Original-amount)<.00015f;
}

internal sealed class EarnedBar{
    const string Numeral="Chaos • earned number",Progress="Chaos • earned fill";
    TextMeshProUGUI digit,originalDigit;
    Image bar,originalBar;
    float digitAlpha,barAlpha;
    bool held;
    BarValues painted;
    string last;
    void Note(string message){
        if(message==last)return;
        last=message;
        Plugin.Logbook.LogInfo("Chaos | progress bar "+message);
    }
    static bool HasLayout(Graphic g){
        if(!g||!g.isActiveAndEnabled||!g.gameObject.activeInHierarchy||g.color.a<=.01f)return false;
        var t=g.rectTransform;
        return t&&t.rect.width>0&&t.rect.height>0;
    }
    static bool Belongs(Transform t,Transform root,string name){
        for(;t&&t.Pointer!=root.Pointer;t=t.parent)if(t.name==name)return true;
        return false;
    }
    static Transform Scope(RawImage slot,bool footer){
        if(!slot)return null;
        string region=footer?"MenuModule_PlayerHeroProfile_New":"Results";
        var node=slot.transform;
        for(int i=0;node&&i<8&&node.name!=region;i++)node=node.parent;
        if(!node||node.name!=region||!node.gameObject.activeInHierarchy)return null;
        // F39's menu has no trailing space. The match-end layout has one.
        // Search only the bar, so a different progress widget cannot qualify.
        var plain=node.Find("FactionProgressBar");
        var padded=node.Find("FactionProgressBar ");
        if(plain&&padded)return null;
        var scope=plain?plain:padded;
        return scope&&scope.gameObject.activeInHierarchy?scope:null;
    }
    bool Visible(Graphic source,Graphic owned,bool emptyFill=false){
        if(!HasLayout(source))return false;
        var renderer=source.canvasRenderer;
        if(!renderer)return false;
        float alpha=renderer.GetAlpha();
        // The engine can cull the originals after we hide them. They still
        // own their layout, so use the exact held pair until its scope changes.
        if(held&&owned&&owned.Pointer==source.Pointer&&alpha==0f)return true;
        // A zero progress image can have no triangles. It requires the same
        // unique visible level, parent, fill type and measured native value.
        return alpha>.01f&&renderer.GetInheritedAlpha()>.01f&&(!renderer.cull||emptyFill);
    }
    bool Locate(Transform scope,BarValues values,out TextMeshProUGUI label,out Image fill){
        label=null;fill=null;
        if(!scope)return false;
        foreach(var t in scope.GetComponentsInChildren<TextMeshProUGUI>(false)){
            if(!t||t.name==Numeral||!Visible(t,originalDigit)||!values.Matches(t.text,values.Original))continue;
            if(!Belongs(t.transform,scope,"LevelText"))continue;
            if(label)return false;
            label=t;
        }
        if(!label)return false;
        foreach(var b in scope.GetComponentsInChildren<Image>(false)){
            if(!b||b.name==Progress||b.type!=Image.Type.Filled||
                !Visible(b,originalBar,values.Original==0f&&b.fillAmount==0f))continue;
            if(!values.Matches(label.text,b.fillAmount))continue;
            if(fill)return false;
            fill=b;
        }
        return fill;
    }
    static GameObject Layer(Graphic source,string name){
        var go=new GameObject(name,TypeOf.Of<RectTransform>());
        try{
            go.hideFlags=HideFlags.HideAndDontSave;
            go.layer=source.gameObject.layer;
            var rect=go.GetComponent<RectTransform>();
            rect.SetParent(source.rectTransform,false);
            rect.pivot=source.rectTransform.pivot;
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
            rect.offsetMin=rect.offsetMax=Vector2.zero;
            rect.localScale=Vector3.one;
            return go;
        }catch{Retire(go);throw;}
    }
    void Create(TextMeshProUGUI text,Image fill,BarValues values){
        GameObject a=null,b=null;
        try{
            a=Layer(text,Numeral);
            digit=a.AddComponent<TextMeshProUGUI>();
            digit.raycastTarget=false;
            digit.maskable=text.maskable;
            digit.font=text.font;
            digit.fontSharedMaterial=text.fontSharedMaterial;
            digit.fontSize=text.fontSize;
            digit.fontStyle=text.fontStyle;
            digit.color=text.color;
            digit.alignment=text.alignment;
            digit.margin=text.margin;
            digit.enableAutoSizing=text.enableAutoSizing;
            digit.fontSizeMin=text.fontSizeMin;
            digit.fontSizeMax=text.fontSizeMax;
            digit.text=values.Rank.ToString(CultureInfo.InvariantCulture);
            b=Layer(fill,Progress);
            bar=b.AddComponent<Image>();
            bar.raycastTarget=false;
            bar.maskable=fill.maskable;
            bar.sprite=fill.overrideSprite?fill.overrideSprite:fill.sprite;
            bar.color=fill.color;
            bar.material=fill.material;
            bar.type=Image.Type.Filled;
            bar.fillMethod=fill.fillMethod;
            bar.fillOrigin=fill.fillOrigin;
            bar.fillClockwise=fill.fillClockwise;
            bar.preserveAspect=fill.preserveAspect;
            bar.fillAmount=values.Fraction;
            originalDigit=text;originalBar=fill;painted=values;
        }catch{
            Retire(a);Retire(b);bar=null;digit=null;
            throw;
        }
    }
    static void Retire(GameObject go){
        if(go){go.SetActive(false);Object.Destroy(go);}
    }
    static void Restore(Graphic source,float amount){
        if(!source)return;
        var r=source.canvasRenderer;
        if(r&&r.GetAlpha()==0f&&amount>0)r.SetAlpha(amount);
    }
    internal void Clear(){
        try{
            if(held){
                try{Restore(originalDigit,digitAlpha);}
                finally{Restore(originalBar,barAlpha);}
            }
        }finally{
            held=false;
            Retire(digit?digit.gameObject:null);Retire(bar?bar.gameObject:null);
            digit=originalDigit=null;bar=originalBar=null;
            digitAlpha=barAlpha=0;
            painted=default;
        }
    }
    bool Same(TextMeshProUGUI source,Image fill,BarValues v)=>
        held&&digit&&bar&&originalDigit&&originalBar&&painted==v&&
        originalDigit.Pointer==source.Pointer&&originalBar.Pointer==fill.Pointer&&
        digit.isActiveAndEnabled&&bar.isActiveAndEnabled&&
        digit.transform.parent?.Pointer==source.transform.Pointer&&bar.transform.parent?.Pointer==fill.transform.Pointer;
    internal void Show(RawImage slot,BarValues values,bool footer){
        string region=footer?"footer":"result";
        if(!values.Changed){Clear();return;}
        try{
            if(!Locate(Scope(slot,footer),values,out var text,out var fill)){
                Clear();Note(region+" awaiting unique native pair");return;
            }
            if(!Same(text,fill,values)){
                Clear();
                Create(text,fill,values);
            }
            float first=text.canvasRenderer.GetAlpha(),second=fill.canvasRenderer.GetAlpha();
            if(first>0)digitAlpha=first;
            if(second>0)barAlpha=second;
            if(!(digitAlpha>0&&barAlpha>0)){Clear();return;}
            digit.canvasRenderer.SetAlpha(digitAlpha);
            bar.canvasRenderer.SetAlpha(barAlpha);
            held=true;
            text.canvasRenderer.SetAlpha(0);
            fill.canvasRenderer.SetAlpha(0);
            Note(FormattableString.Invariant($"{region} native={values.Native} original={values.Original:F6} earned={values.Rank} fill={values.Fraction:F6}"));
        }catch(Exception e){
            Clear();Note(region+" withheld "+e.GetType().Name);
        }
    }
}
