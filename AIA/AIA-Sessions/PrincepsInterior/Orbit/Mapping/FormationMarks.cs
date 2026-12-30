using System;
using UnityEngine;
using UnityEngine.UI;
using Princeps.Sunreach;
using Princeps.Transit;
using TMPro;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

// The map draws one marker per public native unit, never one per member.
// The deck preview is a short future segment of the verified walking route.
internal sealed partial class Display
{
    internal Contacts ReportSight;
    readonly RawImage[] squadMarks=new RawImage[56];
    readonly RawImage[] nextSteps=new RawImage[14];
    readonly RawImage[] finder=new RawImage[4];
    readonly RawImage[] keys=new RawImage[4];
    readonly TextMeshProUGUI[] meanings=new TextMeshProUGUI[4];
    TextMeshProUGUI routeName;
    RawImage routeTab;
    int mapped;
    float nextPlot;

    void MakePositions()
    {
        for(int i=0;i<squadMarks.Length;i++)
        {
            squadMarks[i]=Bar(table,"Section",azure,0,0,7,7);
            squadMarks[i].enabled=false;
        }
        for(int i=0;i<nextSteps.Length;i++)
            nextSteps[i]=Bar(table,"Route",new Color(.96f,.94f,.83f,.86f-.038f*i),0,0,5,5,45);
        for(int i=0;i<keys.Length;i++)
        {
            float x=PlanX-342+182*i;
            var tint=i switch {0=>lamp,1=>azure,2=>ember,_=>paper};
            string name=i switch {0=>"Your position",1=>"Guard",2=>"Spotted Orks",_=>"Titan route"};
            keys[i]=Bar(table,"Map key",tint,x,-354,9,9,i==1?0:45);
            meanings[i]=Type(table,"Map legend",name,paper,x+85,-354,143,27,17);
        }
    }

    void MakeRouteSign()
    {
        routeTab=Bar(table,"Titan position",ink,0,0,48,22);
        routeName=Type(table,"Hull number","F30",paper,0,0,46,23,16,TextAlignmentOptions.Center);
    }

    void MakeSight()
    {
        for(int i=0;i<finder.Length;i++)
            finder[i]=Bar(table,"My position",lamp,0,0,3,8,i*90);
    }

    void LegendFor(bool ground)
    {
        foreach(var step in nextSteps)step.enabled=ground;
        for(int i=0;i<keys.Length;i++)keys[i].enabled=meanings[i].enabled=ground;
        routeName.enabled=routeTab.enabled=ground;
        nextPlot=0;
    }

    void RouteAndPosition(Front front,Journey trip)
    {
        bool surface=trip!=null&&!trip.Rider.OnDeck;
        float scale=surface==onGround?1:.58f;
        var at=surface?worldDot.rectTransform.anchoredPosition:ownDot.rectTransform.anchoredPosition;
        for(int i=0;i<finder.Length;i++)
        {
            var piece=finder[i];
            piece.enabled=trip!=null;
            if(trip==null)continue;
            float a=PI*.5f*i;
            Place(piece.rectTransform,at.x-12*scale*Sin(a),at.y+12*scale*Cos(a),Max(2,3*scale),7*scale,90*i);
        }

        if(onGround)
        {
            var route=front.City.Route;
            for(int i=0;i<nextSteps.Length;i++)
            {
                int j=(route.Index+i+1)%route.Sequences;
                int k=(j+1)%route.Sequences;
                var v=V.Lerp(route.Sites[j].Center,route.Sites[k].Center,route.Phase);
                nextSteps[i].rectTransform.anchoredPosition=WorldCoord(v);
            }
            Vector2 pos=movingCity.rectTransform.anchoredPosition;
            float side=pos.x<PlanX?-1:1;
            routeTab.rectTransform.anchoredPosition=routeName.rectTransform.anchoredPosition=
                pos+new Vector2(side*32,pos.y>PlanY?-17:17);
        }

        if(Time.unscaledTime<nextPlot)return;
        nextPlot=Time.unscaledTime+.165f;
        int index=0;
        if(onGround&&ReportSight!=null&&ReportSight.CheckStreet(false))
        {
            foreach(var unit in ReportSight.Positions)
            {
                if(index>=squadMarks.Length)break;
                var p=WorldCoord(unit.At);
                if(Abs(p.x-PlanX)>405||Abs(p.y-PlanY)>320)continue;
                var mark=squadMarks[index++];
                mark.enabled=true;
                mark.color=unit.Enemy?ember:azure;
                float w=unit.Vehicle?11:7;
                Place(mark.rectTransform,p.x,p.y,w,7,unit.Enemy?45:0);
            }
        }
        for(int i=index;i<mapped;i++)squadMarks[i].enabled=false;
        mapped=index;
    }
}
