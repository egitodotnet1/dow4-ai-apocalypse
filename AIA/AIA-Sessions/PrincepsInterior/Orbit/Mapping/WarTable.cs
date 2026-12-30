using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Princeps.Sunreach;
using Princeps.Transit;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using static System.MathF;

namespace Princeps.Ground;

internal sealed partial class Display
{
    // The tactical table is a second non-interactive canvas. Normal chat and
    // cursor ownership remain with the game until V actually starts a session.
    GameObject command,table,reminder;
    TextMeshProUGUI gunLine,timer,ordersTitle,actionLine,ordersTime,scoreA,scoreB,personal,passengers,reserveLine;
    readonly TextMeshProUGUI[] placeName=new TextMeshProUGUI[7],available=new TextMeshProUGUI[7];
    readonly TextMeshProUGUI[] letter=new TextMeshProUGUI[5];
    readonly RawImage[] postField=new RawImage[5],track=new RawImage[5];
    readonly RawImage[] friends=new RawImage[Boarders.Capacity];
    RawImage tankDot,tether,relayDot,selected,movingCity,aircraft,ownDot,worldDot,selectedPost,marker;
    RawImage cityMap,groundMap;
    TextMeshProUGUI insetTag,mapTag;
    readonly RawImage[] fieldLeads=new RawImage[Stations.Count];
    readonly RawImage[] fieldCentres=new RawImage[Stations.Count];
    int commandW,commandH;
    float mapUpdate;
    const float PlanX=-239,PlanY=-16,PlanW=860;
    const float DesertX=304,DesertY=-200,DesertW=184;
    static readonly Color ink=new(.03f,.043f,.057f,.973f);
    static readonly Color paper=new(.946f,.924f,.86f,1);

    RawImage Bar(GameObject parent,string id,Color c,float x,float y,float w,float h,float roll=0)
    {
        var rect=Block(id,c);
        rect.rectTransform.SetParent(parent.transform,false);
        Place(rect.rectTransform,x,y,w,h,roll);
        return rect;
    }

    TextMeshProUGUI Type(GameObject parent,string id,string text,Color c,float x,float y,float w,float h,float size,
        TextAlignmentOptions align=TextAlignmentOptions.MidlineLeft)
    {
        var label=Label(id,align);
        label.rectTransform.SetParent(parent.transform,false);
        Place(label.rectTransform,x,y,w,h);
        label.color=c;
        label.fontSizeMin=size*.79f;
        label.fontSizeMax=size;
        Write(label,text);
        return label;
    }

    Texture2D Plan(string id,Stream input)
    {
        using(input)
        using(var buffer=new MemoryStream())
        {
            input.CopyTo(buffer);
            Il2CppStructArray<byte> bytes=buffer.ToArray();
            var sheet=store.Keep(new Texture2D(2,2,TextureFormat.RGBA32,true,false));
            if(!ImageConversion.LoadImage(sheet,bytes,true))throw new InvalidDataException(id);
            sheet.name=id;
            sheet.wrapMode=TextureWrapMode.Clamp;
            sheet.filterMode=FilterMode.Trilinear;
            return sheet;
        }
    }

    void OpenCanvas()
    {
        command=store.Make("Sunreach orders",5);
        command.name=Name;
        command.SetActive(false);
        command.AddComponent<RectTransform>();
        var canvas=command.AddComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder=32004;
        var group=command.AddComponent<CanvasGroup>();
        group.blocksRaycasts=group.interactable=false;
        reminder=Item("Reinforcements");
        reminder.transform.SetParent(command.transform,false);
        Bar(reminder,"background",ink,0,0,484,48);
        Bar(reminder,"signal",lamp,-242,0,3,48);
        reserveLine=Type(reminder,"Return",null,paper,0,0,464,39,21,TextAlignmentOptions.Center);
        reminder.SetActive(false);
    }

    void MakeTable()
    {
        const TextAlignmentOptions middle=TextAlignmentOptions.Center,right=TextAlignmentOptions.MidlineRight;
        table=Item("Sunreach tactical map");
        table.transform.SetParent(command.transform,false);
        Bar(table,"rim",new Color(.21f,.211f,.19f,.98f),0,0,1412,904);
        Bar(table,"field",ink,0,0,1408,900);
        Bar(table,"officer line",lamp,0,448,1410,3);
        Bar(table,"divider",new Color(.4f,.395f,.34f,.6f),0,362,1352,1.5f);
        cityMap=Bar(table,"sector plate",new Color(.76f,.8f,.84f,1),PlanX,PlanY,PlanW,PlanW*.8f);
        cityMap.texture=Plan("Castigator",Colours.Deck());
        groundMap=Bar(table,"desert",new Color(.945f,.928f,.88f,1),DesertX,DesertY,DesertW,DesertW);
        groundMap.texture=Plan("Sunreach",Colours.Chart());
        Bar(table,"west",Color.white,-636,405,74,74).texture=guardSigil?guardSigil.texture:Badge("Guard standard",Colours.Guard());
        Bar(table,"east",Color.white,636,405,56,56).texture=orkSigil?orkSigil.texture:Badge("Ork standard",Colours.Ork());
        scoreA=Type(table,"Guard",null,azure,-425,404,340,53,28);
        scoreB=Type(table,"Ork",null,ember,425,404,340,53,28,right);
        mapTag=Type(table,"map","SUNREACH",paper,0,421,478,39,27,middle);
        ordersTime=Type(table,"clock",null,lamp,0,385,350,30,21,middle);
        gunLine=Type(table,"Castigator battery",null,muted,0,350,559,28,19,middle);
        ordersTitle=Type(table,"Orders","DEPLOYMENT",paper,437,308,451,41,29);
        Bar(table,"assignment",new Color(.223f,.219f,.189f,.74f),437,275,452,1);
        selected=Bar(table,"selection",new Color(.20f,.207f,.187f,.9f),438,246,462,41);
        marker=Bar(table,"cursor",lamp,207,246,4,41);
        for(int i=0;i<placeName.Length;i++)
        {
            float y=246-i*45;
            placeName[i]=Type(table,"Destination",null,paper,352,y,268,40,23);
            available[i]=Type(table,"Availability",null,muted,570,y,176,40,17,right);
        }
        timer=Type(table,"relay",null,muted,438,-72,457,34,18);
        personal=Type(table,"record",null,paper,542,-147,246,88,23);
        passengers=Type(table,"passage",null,muted,542,-243,246,83,18);
        actionLine=Type(table,"command",null,lamp,0,-408,1334,47,23,middle);
        insetTag=Type(table,"shown","SUNREACH",muted,DesertX,-314,DesertW,31,15,middle);
        Bar(table,"footer",new Color(.42f,.408f,.37f,.57f),0,-382,1350,1);
        MakePositions();
        for(int i=0;i<friends.Length;i++)friends[i]=Bar(table,"Soldier",azure,0,0,7,7);
        tether=Bar(table,"relay leader",lamp,0,0,76,2,0);
        relayDot=Bar(table,"relay hatch",lamp,0,0,7,7,45);
        for(int i=0;i<Stations.Count;i++)
        {
            fieldLeads[i]=Bar(table,"ground leader",paper,0,0,2,22);
            fieldCentres[i]=Bar(table,"ground flag",paper,0,0,9,9,45);
        }
        selectedPost=Bar(table,"chosen",lamp,0,0,47,47,45);
        for(int i=0;i<5;i++)
        {
            postField[i]=Bar(table,"flag field",ink,0,0,39,39,45);
            letter[i]=Type(table,"position",i==4?"P":((char)('A'+i)).ToString(),paper,0,0,35,34,23,middle);
            track[i]=Bar(table,"ownership",muted,0,0,34,3);
        }
        MakeRouteSign();
        ownDot=Bar(table,"operator",lamp,0,0,11,11,45);
        movingCity=Bar(table,"Titan",paper,0,0,11,11,45);
        aircraft=Bar(table,"shuttle",azure,0,0,7,7,45);
        tankDot=Bar(table,"Tracked armour",azure,0,0,10,6);
        worldDot=Bar(table,"rider",lamp,0,0,7,7,45);
        MakeSight();
        table.SetActive(false);
    }
}
