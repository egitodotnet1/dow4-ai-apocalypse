// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using KingArt.BattleLib;
using KingArt.GameCore;
using KingArt.GameLib;
using UnityEngine;
using UnityEngine.InputSystem;
using Log=DoW4AIAMap.Plugin;

namespace NorthVandea;
// Simulation snapshots only. Keyboard and GUI code never call navigation,
// production or model queries. A hidden HUD still shows a brief rejection.
internal static class FieldPanel {
    internal static bool GateGuide=>expanded;
    static readonly Color ink=new(.04f,.06f,.075f,.89f),brass=new(.93f,.74f,.41f),
         paper=new(.87f,.91f,.92f),slate=new(.57f,.66f,.71f),
         teal=new(.39f,.88f,.8f),rust=new(1f,.55f,.41f);
    static long generation;
    static bool expanded,failed;
    static int hintUntil;
    static RidgeView ready;
    internal static void View(){
        ready=null;
        var live=FieldService.Current;
        var v=live?.View;
        if(v==null||v.Local<1||v.Local>4)return;
        if(generation!=v.Generation){
            generation=v.Generation;
            expanded=failed=false;hintUntil=v.Tick+v.Hz*15;
        }
        if(failed)return;
        try{
            if(!Application.isFocused||Time.timeScale<=0)return;
            var game=ServiceLocator.GetService<Game>();
            if(game==null||!game.IsBattleRunning||game.IsMultiplayerGame||game.State!=GameState.LocalPlaying||
                (int)game.LocalPlayerBattleSlotId!=v.Local)return;
            var b=Battle.Instance;
            if(b==null||b.Pointer!=v.Battle||b._isMultiplayerGame)return;
            ready=v;
            var kb=Keyboard.current;
            if(kb==null||!kb.altKey.isPressed||kb.shiftKey.isPressed||kb.ctrlKey.isPressed)return;
            if(kb.gKey.wasPressedThisFrame){expanded=!expanded;hintUntil=0;return;}
            if(v.Magnus is {} wall){
                WallAction? op=kb.mKey.wasPressedThisFrame?WallAction.Show:null;
                if(wall.Open&&op==null){
                    bool next=kb.periodKey.wasPressedThisFrame,prior=kb.commaKey.wasPressedThisFrame;
                    bool build=kb.bKey.wasPressedThisFrame,arm=kb.hKey.wasPressedThisFrame;
                    if((next?1:0)+(prior?1:0)+(build?1:0)+(arm?1:0)==1)
                        op=next?WallAction.Next:prior?WallAction.Previous:build?WallAction.Build:WallAction.Switch;
                }
                if(op.HasValue){
                    live.SignalWall(new(v.Generation,v.Tick,v.Local,wall.Revision,wall.Tower,op.Value));
                    return;
                }
            }
            if(v.Status!=Shutters.Ready)return;
            bool west=kb.jKey.wasPressedThisFrame;
            if(west==kb.kKey.wasPressedThisFrame)return;
            GateId id=west?GateId.West:GateId.South;
            var offer=v.Handles.At(id).Offer;
            if(offer.Valid)Stanchion.Send(v,id,offer);
            else expanded=true;
        }catch(Exception e){Error(e);}
    }
    static void Error(Exception e){
        if(!failed)Log.L.LogWarning("North Vandea HUD suspended • "+e.Message);
        failed=true;ready=null;
    }
    static string Door(GatePose pose, int held)=>pose.Phase switch {
        GatePhase.Sealed=>held==100?"Linked":held==0?"Sealed":"Link "+held+"%",
        GatePhase.Open=>"Open",
        GatePhase.Lowering=>"Lowering",
        GatePhase.Securing=>"Securing",
        GatePhase.Raising=>"Raising",
        _=>"Breached"
    };
    internal static void Paint(){
        var v=ready;
        if(v==null||FieldService.Current?.View?.Generation!=v.Generation||failed)return;
        try{
            if(Event.current==null||Event.current.type!=EventType.Repaint)return;
            var old=GUI.color;
            try{
                Stanchion.Paint(v,expanded,hintUntil>v.Tick);
                if(expanded||v.Magnus?.Open==true||v.NoticeUntil>v.Tick||hintUntil>v.Tick)Draw(v);
            }finally{GUI.color=old;}
        }catch(Exception e){Error(e);}
    }
    static void Draw(RidgeView v){
        int sw=Screen.width,sh=Screen.height;
        if(sw<640||sh<480)return;
        bool guard=v.Local==Survey.Defender,active=v.Status==Shutters.Ready;
        float x=sw-328,y=(int)(sh*.29f);
        void Fill(float l,float t,float w,float h,Color c){
            GUI.color=c;GUI.DrawTexture(new Rect(x+l,y+t,w,h),Texture2D.whiteTexture);
        }
        void Line(float l,float t,string s,Color c,float w=292){
            GUI.color=c;GUI.Label(new Rect(x+l,y+t,w,21),s);
        }
        bool note=v.NoticeUntil>v.Tick;
        int body=expanded?(v.Magnus==null?132:154):28;
        bool desk=v.Magnus?.Open==true;
        if(desk)y=Math.Min(y,sh-body-160);
        Fill(0,0,304,body+(note?24:0),ink);Fill(0,0,2,body,brass);
        Line(10,3,"NORTH VANDEA",brass);
        Line(119,3,v.Friendly!=0?"Titan access":"Hold one site",v.Friendly!=0?teal:slate);
        Line(229,3,"Alt + G",paper);
        if(expanded){
            Fill(10,28,284,1,slate);
            void Site(int bit,int row,string name,string gate,int held=0){
                Color side=(v.Friendly&bit)!=0?teal:(v.Occupied&bit)!=0?rust:slate;
                int top=32+22*row;
                Fill(12,top+7,6,6,side);
                Line(23,top,name,side);Line(128,top,gate,paper);
                if(held>0)Fill(126,top+19,held*1.65f,1,brass);
            }
            var leaf=v.Leaves;
            string west=active?Door(leaf.West,leaf.WestProgress):v.Status==Shutters.Clear?"Open":"Checking";
            string south=active?Door(leaf.South,leaf.SouthProgress):v.Status==Shutters.Clear?"Open":"Checking";
            Site(1,0,"West vault",(v.Friendly&1)!=0?"Friendly":(v.Occupied&1)!=0?"Opposing":"Neutral");
            string Health(SignalBox x)=>x.Skin.Total>0&&!x.Skin.Breached?"  "+x.Skin.Percent+"%":"";
            Site(2,1,"Temple","West  "+west+Health(v.Handles.West),leaf.WestProgress);
            Site(4,2,"Snowfield","South  "+south+Health(v.Handles.South),leaf.SouthProgress);
            Line(10,103,!active?"Hold a site to commission Titans":guard?
                "Wall walk    Alt + J / Alt + K":"Link 12 s, then use outside control",slate);
            if(v.Magnus!=null)Line(10,125,"Alt + M   Basilisk Magnus",brass);
        }
        if(note)Line(10,body-2,v.Notice,brass);
        if(!desk)return;
        var m=v.Magnus;
        int p=body+(note?24:0)+4;
        Fill(0,p,304,119,ink);Fill(0,p,2,119,teal);
        string side=m.Tower<=6?"West":m.Tower==7?"Corner":m.Tower<=13?"South":m.Tower<=18?"North":"East";
        Line(10,p+3,$"M{m.Tower:00}    {side}    {Survey.Seat(m.Tower).Height:0} m",brass);
        Line(163,p+3,"Alt + M   Close",slate);
        for(int i=0;i<22;i++){
            int bit=1<<i;
            Color tone=(bit&m.Other)!=0?rust:(bit&m.Held)!=0?brass:(bit&m.Ordered)!=0?paper:
                (bit&m.Active)!=0?teal:(bit&m.Good)!=0?slate:new(.24f,.28f,.32f);
            Fill(11+13*i,p+29,9,5,tone);
            if(i+1==m.Tower)Fill(11+13*i,p+36,9,2,paper);
        }
        bool offer=m.Confirm>v.Tick;
        string detail=m.Note??(m.State switch{
            WallState.Empty=>offer?"Confirm   1,200 R    /    600 P":"Vacant    1,200 R    /    600 P",
            WallState.Requested=>"Awaiting construction",
            WallState.Setting=>"Foundation   "+m.Progress+"%",
            WallState.Building=>"Construction   "+m.Progress+"%",
            WallState.Held=>"Hold fire",
            WallState.Active=>"Weapons free",
            WallState.External=>"Fire blocked by another system",
            WallState.Unbound=>"Native control only",
            _=>"Unavailable"
        });
        Line(10,p+42,detail,m.Note!=null?rust:offer?brass:teal);
        Line(10,p+64,"Alt + ,   Previous        Alt + .   Next",slate);
        if(m.State==WallState.Empty&&m.Note==null)
            Line(10,p+86,offer?"Alt + B   Confirm construction":"Alt + B   Build Magnus",offer?brass:paper);
        else if(m.State is WallState.Held or WallState.Active or WallState.External)
            Line(10,p+86,m.State==WallState.Held?"Alt + H   Allow fire":"Alt + H   Hold fire",paper);
        else Line(10,p+86,"Basilisk Magnus",slate);
        Indicate(m,sw,sh);
    }
    static void Indicate(WallView m,int w,int h){
        // Only the selected permanent deck. No label follows a unit or
        // reveals a building. Completely clipped points remain off screen.
        var camera=Camera.main;
        if(camera==null||!camera.isActiveAndEnabled)return;
        var (x,z,height)=Survey.Seat(m.Tower);
        var pt=camera.WorldToScreenPoint(new Vector3((float)x,(float)height+1.2f,-(float)z));
        if(!(pt.z>0&&pt.x>=24&&pt.x<w-24&&pt.y>=12&&pt.y<h-28))return;
        float u=Mathf.Round(pt.x),v=h-Mathf.Round(pt.y);
        GUI.color=ink;GUI.DrawTexture(new Rect(u-21,v-26,42,22),Texture2D.whiteTexture);
        GUI.color=brass;GUI.Label(new Rect(u-15,v-26,39,21),$"M{m.Tower:00}");
        GUI.DrawTexture(new Rect(u-2,v-4,4,4),Texture2D.whiteTexture);
    }
}
