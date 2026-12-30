using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Princeps.Field;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Princeps.Ground;

internal sealed partial class Display
{
    GameObject insignia;
    Texture2D etching;
    bool artReady;
    RawImage banner,kitMark,aid,vessel,loss,wounds,breath,drain,notch,capacitor;
    RawImage shadeLeft,shadeRight,memoShade,barBase,iconBolt,direction;
    readonly RawImage[] divisions=new RawImage[3],count=new RawImage[2],cartridges=new RawImage[30];
    TextMeshProUGUI title,hpLabel,firearm,supply,memo,dispatch,modeLabel,context;
    TextMeshProUGUI guideTitle,guideKeys,guideValues;
    RawImage guideBack,guideRule;
    FieldLayout area;
    LifeRail life;
    int placedW,placedH,stripSize=-1;
    long lastWearer=long.MinValue;
    string currentId;
    float joined;
    static readonly Color parchment=new(1,.943f,.809f,1),bronze=new(.93f,.765f,.491f,1);
    static readonly Color dim=new(.77f,.79f,.77f,1),emptyInk=new(.258f,.246f,.215f,.91f);
    static readonly Color warning=new(1,.474f,.284f,1);
    RawImage Art(string label,Glyph shape)
    {
        var sprite=Block(label,Color.white);
        sprite.rectTransform.SetParent(insignia.transform,false);
        sprite.texture=etching;
        Print(sprite,shape);
        return sprite;
    }
    static void Print(RawImage image,Glyph shape,float amount=1)
    {
        float x=shape.X/(float)Regalia.Width;
        float y=(Regalia.Height-shape.Y-shape.H)/(float)Regalia.Height;
        image.uvRect=new Rect(x,y,amount*shape.W/Regalia.Width,shape.H/(float)Regalia.Height);
    }
    TextMeshProUGUI Script(string name,Color tint,bool right=false)
    {
        var label=Label(name,right?TextAlignmentOptions.MidlineRight:TextAlignmentOptions.MidlineLeft);
        label.rectTransform.SetParent(insignia.transform,false);
        label.color=tint;
        return label;
    }
    void MakeInsignia()
    {
        try
        {
            var sheet=store.Keep(new Texture2D(2,2,TextureFormat.RGBA32,false,false));
            Il2CppStructArray<byte> png=Regalia.Pixels();
            if(!ImageConversion.LoadImage(sheet,png,true) || sheet.width!=2*Regalia.Width ||
               sheet.height!=2*Regalia.Height)throw new InvalidOperationException("Invalid interface sheet");
            sheet.wrapMode=TextureWrapMode.Clamp;
            sheet.filterMode=FilterMode.Bilinear;
            sheet.name="Princeps infantry";
            etching=sheet;
            insignia=Item("Infantry");
            insignia.SetActive(false);
            shadeLeft=Art("Cover",Regalia.Shade);
            shadeRight=Art("Supply cover",Regalia.Shade);
            memoShade=Art("Message shade",Regalia.Paper);
            vessel=Art("Surround",Regalia.LifeSocket);
            loss=Art("Recent injury",Regalia.Pulse);
            wounds=Art("Health",Regalia.Vital);
            for(int i=0;i<divisions.Length;i++)divisions[i]=Art("Quarter",Regalia.Tick);
            barBase=Art("Endurance track",Regalia.Sliver);
            barBase.color=emptyInk;
            breath=Art("Endurance",Regalia.Exertion);
            drain=Art("Exhaustion",Regalia.Pulse);
            notch=Art("Dash threshold",Regalia.Pointer);
            iconBolt=Art("Movement",Regalia.Bolt);
            banner=Art("Corps",Regalia.Infantry);
            aid=Art("Field strength",Regalia.Aid);
            kitMark=Art("Armament",Regalia.Exitus);
            for(int i=0;i<2;i++)count[i]=Art("Counter",Regalia.D0);
            for(int i=0;i<cartridges.Length;i++)cartridges[i]=Art("Ammunition",Regalia.Bead);
            capacitor=Art("Recharge",Regalia.Pulse);
            title=Script("Unit",parchment);
            hpLabel=Script("Strength",parchment,true);
            modeLabel=Script("Role",bronze,true);
            context=Script("Join",ivory);
            dispatch=Script("Support",bronze);
            direction=Art("Advancing squad",Regalia.Pointer);
            direction.enabled=false;
            firearm=Script("Weapon",parchment,true);
            supply=Script("Capacity",dim);
            memo=Script("Field message",parchment);
            guideBack=Art("Commands",Regalia.Backing);
            guideRule=Art("Divider",Regalia.Line);
            guideTitle=Script("Reference",bronze);
            guideKeys=Script("Key",bronze);
            guideValues=Script("Action",parchment);
            artReady=true;
            Record.Event("fieldHud",$"sheet={sheet.width}x{sheet.height} active=True");
        }
        catch(Exception ex)
        {
            if(insignia)insignia.SetActive(false);
            Record.Fault("field art",ex);
        }
    }
    void Format(TextMeshProUGUI label,float x,float y,float w,float h,float size)
    {
        float u=area.Unit;
        Place(label.rectTransform,x,area.Rise(y),w*u,h*u);
        label.fontSizeMin=Math.Max(8,size*.66f*u);
        label.fontSizeMax=Math.Max(9,size*u);
    }
    static void Write(TextMeshProUGUI label,string value)
    {
        bool show=!string.IsNullOrEmpty(value);
        if(label.enabled!=show)label.enabled=show;
        if(show && label.text!=value)label.text=value;
    }
    void SetLayout()
    {
        placedW=width;placedH=height;stripSize=-1;
        area=FieldLayout.Fit(width,height);
        float u=area.Unit;
        void Box(RawImage item,float x,float y,float w,float h)
            =>Place(item.rectTransform,x,area.Rise(y),w*u,h*u);
        Box(shadeLeft,area.Port(171),56,825,354);
        Box(shadeRight,area.Starboard(128),57,713,349);
        Box(banner,area.Port(82),83,106,106);
        Box(aid,area.Port(395),102,19,19);
        Box(vessel,area.Port(269),73,272,24);
        Box(barBase,area.Port(269),49,269,10);
        Box(iconBolt,area.Port(126),49,10,19);
        for(int i=0;i<3;i++)Box(divisions[i],area.Port(138+65.5f*(i+1)),73,9,16);
        Format(title,area.Port(241),103,208,33,21);
        Format(hpLabel,area.Port(359),104,47,38,27);
        Format(modeLabel,area.Port(344),103,116,32,16);
        Format(context,area.Port(274),76,275,29,17.5f);
        Format(dispatch,area.Port(268),132,266,27,16);
        Box(direction,area.Port(117),132,15,14);
        Box(kitMark,area.Starboard(258),94,153,50);
        Format(firearm,area.Starboard(260),60,185,25,17);
        for(int i=0;i<2;i++)Box(count[i],area.Starboard(139-35*i),86,38,60);
        Format(supply,area.Starboard(50),76,59,35,23);
        Format(memo,area.Port(393),167,676,40,21);
        float backing=Math.Min(width*.8f,650*u),g=height*.5f-8*u;
        Place(guideBack.rectTransform,0,g-height*.5f,backing,425*u);
        Place(guideRule.rectTransform,0,g-height*.5f+137*u,backing*.9f,4*u);
        Format(guideTitle,0,g/u+165,backing/u-72,46,24);
        Format(guideKeys,-176*u,g/u-23,221,298,19);
        Format(guideValues,110*u,g/u-23,368,298,19);
        Record.Event("fieldScale",FormattableString.Invariant($"width={width} height={height} factor={u:0.000}"));
    }
}
