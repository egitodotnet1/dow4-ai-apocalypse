using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Princeps.Field;

namespace Princeps.Ground;

internal sealed partial class Display
{
    sealed class Line
    {
        internal RawImage Back,Marker,Health,Empty,Seal;
        internal TextMeshProUGUI Name,Details,Range;
    }
    readonly Line[] rows=new Line[5];
    GameObject rosterRoot;
    TextMeshProUGUI headline,instruction,position,noTroops;
    RawImage surround,rule;
    int version=-1,panelW,panelH;
    Platoon activeRoster;
    internal bool RosterFailed {get;private set;}

    void CreateRoster()
    {
        rosterRoot=Item("Unit roster");
        rosterRoot.SetActive(false);
        void Under(Transform t)=>t.SetParent(rosterRoot.transform,false);
        RawImage Shape(string title,Color c)
        {
            var art=Block(title,c);Under(art.rectTransform);return art;
        }
        TextMeshProUGUI Caption(string label,bool right=false)
        {
            var item=Label(label,right?TextAlignmentOptions.MidlineRight:TextAlignmentOptions.MidlineLeft);
            Under(item.rectTransform);
            return item;
        }
        surround=Shape("Roster backing",new Color(.026f,.031f,.034f,.942f));
        rule=Shape("Banner",amber);
        headline=Caption("Control");
        position=Caption("Roster index",true);
        instruction=Caption("Choose");
        noTroops=Caption("Empty roster");
        for(int i=0;i<rows.Length;i++)
        {
            var badge=Shape("Class",Color.white);
            if(artReady)badge.texture=etching;
            rows[i]=new Line{
                Seal=badge,
                Back=Shape("Troop",dark),Marker=Shape("Highlighted",amber),
                Empty=Shape("Maximum",shadowed),Health=Shape("Strength",rested),
                Name=Caption("Formation"),Details=Caption("Role"),Range=Caption("Distance",true)};
            badge.rectTransform.SetAsLastSibling();
        }
    }

    void PaintRoster(Platoon roster)
    {
        if(RosterFailed || roster?.Open!=true)
        {
            if(rosterRoot && rosterRoot.activeSelf) rosterRoot.SetActive(false);
            activeRoster=null;return;
        }
        if(activeRoster==roster && version==roster.Generation && panelW==width && panelH==height) return;
        try
        {
            if(!rosterRoot)CreateRoster();
            int top=roster.Top,count=Math.Clamp(roster.Count,1,rows.Length);
            float k=Math.Min(scale,Math.Min((width-30)/480f,(height-140)/462f));
            k=Math.Max(.39f,k);
            const float w=464,step=68;
            float h=count*step+110,first=h*.5f;
            var right=TextAlignmentOptions.MidlineRight;
            void Rect(Graphic obj,float x,float y,float a,float b)=>Place(obj.rectTransform,x*k,y*k,a*k,b*k);
            void Tag(TextMeshProUGUI tx,string msg,float x,float y,float wide,float size,Color tint)
            {
                float q=wide*.5f*(tx.alignment==right?-1:1);
                Rect(tx,x+q,y,wide,size*1.56f);
                tx.color=tint;
                tx.fontSizeMin=Math.Max(8,size*.69f*k);
                tx.fontSizeMax=size*k;
                tx.fontSize=size*k;
                if(tx.text!=msg)tx.text=msg;
            }
            var subdued=new Color(.797f,.808f,.785f,1);
            if(artReady)
            {
                surround.texture=etching;
                Print(surround,Regalia.Backing);
                surround.color=new Color(1,1,1,.974f);
                rule.texture=etching;
                Print(rule,Regalia.Line);
                rule.color=Color.white;
            }
            float center=-width*.5f+(w*.5f+30)*k;
            Place(rosterRoot.GetComponent<RectTransform>(),center,0,w*k,h*k);
            Rect(surround,0,0,w,h);
            Rect(rule,0,first-49,w-30,4);
            Tag(headline,"CHOOSE A SQUAD",-206,first-27,301,19,bronze);
            Tag(position,roster.Count==0?"0":(roster.Current+1)+" / "+roster.Count,211,first-28,100,16,ivory);
            Tag(instruction,"Wheel   Select       Release Tab   Join       RMB   Cancel",-211,25-first,422,14,subdued);
            noTroops.enabled=roster.Count==0;
            if(noTroops.enabled) Tag(noTroops,"No other friendly unit is available",-211,0,418,17,ivory);
            for(int j=0;j<rows.Length;j++)
            {
                var line=rows[j];
                int i=j+top;
                bool shown=i<roster.Count,chosen=i==roster.Current;
                line.Marker.enabled=chosen && shown;
                line.Seal.enabled=shown && artReady;
                line.Empty.enabled=line.Health.enabled=line.Back.enabled=shown;
                line.Name.enabled=line.Details.enabled=line.Range.enabled=shown;
                if(!shown)continue;
                var item=roster.Option(i);
                Loadout.Try(item.Name,out var kit);
                float y=first-87-step*j;
                Rect(line.Back,0,y,w-28,64);
                line.Back.color=chosen?new Color(.224f,.173f,.094f,.96f):new Color(.103f,.116f,.125f,.89f);
                if(chosen)Rect(line.Marker,-216,y,4,64);
                if(artReady)
                {
                    Print(line.Seal,kit.Vehicle?Regalia.Orders:kit.Frame switch{
                        FrameClass.Marine=>Regalia.Astartes,FrameClass.Augmented=>Regalia.Marksman,_=>Regalia.Infantry});
                    Rect(line.Seal,-179,y,54,54);
                    line.Seal.color=chosen?Color.white:dim;
                }
                int left=artReady?-143:-199;
                Tag(line.Name,Control.Title(item.Name),left,y+12,117-left,18,chosen?parchment:ivory);
                Tag(line.Range,Math.Round(item.Metres)+" m",200,y+12,78,16,ivory);
                string unit=kit.Vehicle?"Armor":kit.Frame==FrameClass.Marine?"Heavy":kit.Frame==FrameClass.Augmented?"Augmented":"Infantry";
                string label=unit+"     "+item.Members+(item.Members==1?" member":" members")+
                    (item.Sighted?"     In view":"");
                Tag(line.Details,label,left,y-13,56-left,14,subdued);
                Rect(line.Empty,134,y-13,131,7);
                float extent=Math.Max(1,129*item.Health);
                Rect(line.Health,69.5f+extent*.5f,y-13,extent,5);
                line.Health.color=item.Health<.28f?warning:new Color(.822f,.259f,.222f,1);
            }
            panelW=width;panelH=height;version=roster.Generation;activeRoster=roster;
            rosterRoot.SetActive(true);
        }
        catch(Exception ex)
        {
            if(rosterRoot)rosterRoot.SetActive(false);
            RosterFailed=true;
            Record.Fault("optional roster display",ex);
        }
    }
}
