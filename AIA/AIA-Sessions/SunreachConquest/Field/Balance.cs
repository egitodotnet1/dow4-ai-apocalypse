using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Princeps.Sunreach;
using static System.MathF;

namespace Princeps.Ground;

// The ribbon is scoped to this private field HUD. Team emblems are the
// two selected-army badges from the saved campaign. Keep the reticle clear.
internal sealed partial class Display
{
    internal CommandGun Castigator {get;set;}
    TextMeshProUGUI railSide,railState;
    GameObject ribbon;
    TextMeshProUGUI westTickets,eastTickets,minutes,where,verb;
    RawImage marginWest,marginEast,balanceShade,guardSigil,orkSigil;
    RawImage captureTrack,captureAmount,bolt;
    readonly TextMeshProUGUI[] sector=new TextMeshProUGUI[5];
    readonly RawImage[] gauge=new RawImage[5];
    readonly RawImage[] plates=new RawImage[5];
    readonly Color azure=new(.40f,.82f,1,1),ember=new(1,.471f,.264f,1);
    readonly Color muted=new(.76f,.755f,.692f,.97f);
    readonly Color lamp=new(.98f,.823f,.46f,1);
    int refWidth,refHeight;
    bool groundView;
    float redraw;
    static readonly string[] sectors={"SCRIPTORIUM","INTAKES","HIGH NAVE","ARMOURY","POWER RELAY"};
    float TopY(float lines)=>height*.5f-lines*area.Unit;

    Texture2D Badge(string title,byte[] bytes)
    {
        var texture=store.Keep(new Texture2D(2,2,TextureFormat.RGBA32,true,false));
        Il2CppStructArray<byte> data=bytes;
        if(!ImageConversion.LoadImage(texture,data,true)||texture.width!=512||texture.height!=512)
            throw new InvalidOperationException("Campaign emblem");
        texture.name=title;
        texture.filterMode=FilterMode.Trilinear;
        texture.wrapMode=TextureWrapMode.Clamp;
        return texture;
    }

    RawImage Trim(string title,Color colour)
    {
        var item=Block(title,colour);
        item.rectTransform.SetParent(ribbon.transform,false);
        return item;
    }
    TextMeshProUGUI Legend(string name,Color colour)
    {
        var item=Label(name,TextAlignmentOptions.Center);
        item.rectTransform.SetParent(ribbon.transform,false);
        item.color=colour;
        return item;
    }

    Texture2D Brow()
    {
        const int w=384,h=64;
        var t=store.Keep(new Texture2D(w,h,TextureFormat.RGBA32,false,false));
        var pixels=new Color32[w*h];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
        {
            float u=Abs((x+.5f)/w*2-1);
            float v=(y+.5f)/h;
            float side=Math.Clamp(4.2f*(1-u),0,1);
            float edge=Math.Clamp((v-.05f-u*u*.29f)*2.2f,0,1);
            byte opacity=(byte)((197+19*v)*side*edge);
            pixels[y*w+x]=new(8,13,17,opacity);
        }
        t.SetPixels32(pixels);
        t.Apply(false,true);
        t.wrapMode=TextureWrapMode.Clamp;
        return t;
    }

    void MakeRibbon()
    {
        ribbon=Item("Castigator control");
        ribbon.transform.SetParent(insignia.transform,false);
        balanceShade=Trim("Vox shade",Color.white);
        balanceShade.texture=Brow();
        guardSigil=Trim("Guard",Color.white);
        guardSigil.texture=Badge("Astra Militarum",Colours.Guard());
        orkSigil=Trim("Orks",Color.white);
        orkSigil.texture=Badge("Kommando",Colours.Ork());
        westTickets=Legend("Friendly reinforcements",azure);
        eastTickets=Legend("Opposing reinforcements",ember);
        minutes=Legend("Remaining time",parchment);
        marginWest=Trim("Guard reserves",azure);
        marginEast=Trim("Ork reserves",ember);
        for(int i=0;i<sector.Length;i++)
        {
            plates[i]=Trim(sectors[i]+" bed",dark);
            gauge[i]=Trim(sectors[i]+" pressure",muted);
            sector[i]=Legend(sectors[i],muted);
            Write(sector[i],i<4?((char)('A'+i)).ToString():null);
        }
        bolt=Art("Relay",Regalia.Bolt);
        bolt.rectTransform.SetParent(ribbon.transform,false);
        railSide=Legend("Gun crew",muted);
        railState=Legend("Gun cycle",muted);
        where=Legend("Ground held",parchment);
        verb=Legend("Orders",muted);
        captureTrack=Trim("Control track",dark);
        captureAmount=Trim("Control amount",lamp);
        refWidth=0;
    }

    void RibbonShape()
    {
        refWidth=width;refHeight=height;
        float u=area.Unit;
        void LabelAt(TextMeshProUGUI label,float x,float down,float w,float h,float size)
        {
            Place(label.rectTransform,x*u,TopY(down),w*u,h*u);
            label.fontSizeMin=Max(9,size*.80f*u);
            label.fontSizeMax=Max(10,size*u);
        }
        void Box(RawImage img,float x,float down,float w,float h)=>
            Place(img.rectTransform,x*u,TopY(down),w*u,h*u);
        Box(balanceShade,0,57,926,121);
        Box(guardSigil,-292,37,70,70); Box(orkSigil,291,37,51,51);
        LabelAt(westTickets,-217,36,89,42,32);
        LabelAt(eastTickets,217,36,89,42,32);
        LabelAt(minutes,0,72,145,32,20);
        LabelAt(railSide,-168,77,190,24,17);
        LabelAt(railState,168,77,190,24,17);
        for(int i=0;i<sector.Length;i++)
        {
            float x=Cell(i);
            Box(plates[i],x,35,42,37);
            Box(gauge[i],x,54,42,3.5f);
            LabelAt(sector[i],x,35,41,34,23);
        }
        Box(bolt,Cell(4),35,13,25);
        LabelAt(where,0,109,420,32,23);
        LabelAt(verb,0,149,370,28,17);
        Box(captureTrack,0,129,228,6);
        redraw=0;
    }

    static float Cell(int index)=>index switch {0=>-121,1=>-64,2=>64,3=>121,_=>0};
    Color Status(int team)=>team>0?azure:team<0?ember:muted;

    internal void Sectors(Front field)
    {
        if(!artReady||Ride==null||!insignia.activeSelf)return;
        if(!ribbon)MakeRibbon();
        if(ribbon.activeSelf==optics)ribbon.SetActive(!optics);
        if(optics)return;
        bool surface=field.Match.Land!=null&&!Ride.Rider.OnDeck&&(!Ride.Inside||!Ride.Ferry.High);
        if(groundView!=surface)
        {
            groundView=surface;
            bolt.enabled=!surface;
            for(int j=0;j<sector.Length;j++)
            {
                int n=j switch {2=>3,3=>4,4=>2,_=>j};
                Write(sector[j],surface?Stations.Code[n]:j<4?((char)('A'+j)).ToString():null);
            }
            redraw=0;
        }
        if(refWidth!=width||refHeight!=height)RibbonShape();
        if(Time.unscaledTime<redraw)return;
        redraw=Time.unscaledTime+.075f;
        var score=field.Match;
        float u=area.Unit;
        int left=(int)Ceiling(score.Remaining);
        Write(minutes,$"{left/60:00}:{left%60:00}");
        var gun=GunSignal.Read(score,Castigator);
        bool show=gun.Step!=0&&(!surface||gun.Side!=0);
        Write(railSide,show?$"F30    {gun.Holder}":null);
        Write(railState,show?gun.State:null);
        railSide.color=Status(gun.Side);
        railState.color=gun.Step>=4?lamp:muted;
        Write(westTickets,score.West.ToString());
        Write(eastTickets,score.East.ToString());
        void Reserve(RawImage rail,int direction,int amount)
        {
            float span=147f*amount/Contest.Start;
            Place(rail.rectTransform,direction*(155+span*.5f)*u,TopY(58.5f),span*u,3.5f*u);
        }
        Reserve(marginWest,-1,score.West);
        Reserve(marginEast,1,score.East);
        var local=field.Infantry.Owner;
        int current=surface?score.Land.Standing:local.OnBoard?field.Infantry.Point(local.Feet,local.Cell):-1;
        for(int i=0;i<sector.Length;i++)
        {
            int j=surface?i switch {2=>3,3=>4,4=>2,_=>i}:i;
            var post=surface?score.Land.Field[j]:score.Sites[j];
            var tint=Status(post.Flag);
            plates[i].color=post.Contested?new Color(.392f,.142f,.077f,.91f):
                current==j?new Color(.245f,.224f,.15f,.95f):dark;
            gauge[i].color=post.Contested?lamp:post.Teams==0?tint:Status(Math.Sign(post.Bar));
            sector[i].color=tint;
            if(i==4)bolt.color=post.Flag==0?lamp:tint;
        }
        bool active=current>=0&&score.Result==Outcome.Open;
        captureTrack.enabled=active;captureAmount.enabled=active;
        if(!active)
        {
            if(score.Result==Outcome.Open&&Ride.Driving&&ApproachReadout())return;
            string winner=score.Result switch {Outcome.Guard=>"GUARD VICTORY",Outcome.Orks=>"ORK VICTORY",Outcome.Draw=>"STALEMATE",_=>null};
            Write(where,winner);Write(verb,null);return;
        }
        var point=surface?score.Land.Field[current]:score.Sites[current];
        bool secure=point.Safe(local.Side);
        float bar=point.Bar;
        Write(where,surface?Stations.Name[current].ToUpperInvariant():sectors[current]);
        Write(verb,point.Contested?"CONTESTED":secure?point.Power?"RELAY ONLINE":"SECURED":
              bar<0?"NEUTRALISING":"CAPTURING");
        verb.color=point.Contested?lamp:secure?azure:muted;
        captureAmount.color=point.Contested?lamp:Status(Math.Sign(bar));
        float run=228*Abs(bar);
        Place(captureAmount.rectTransform,(run-228)*.5f*u,TopY(129),run*u,4*u);
    }
}
