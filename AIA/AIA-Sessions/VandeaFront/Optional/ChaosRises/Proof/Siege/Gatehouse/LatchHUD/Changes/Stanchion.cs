// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Perspective labels above the actual four control stations. A tap on a
// live action alone claims the normal selection press and matching release.
using System;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.GameCore;
using KingArt.GameLib;
using KingArt.Selection;
using KingArt.Input.InputModes;
using UnityEngine;
using UnityEngine.InputSystem;
using Log=DoW4AIAMap.Plugin;
namespace NorthVandea;

internal static partial class FieldService {
    internal static bool Clicks {get;private set;}
    static void Touch(){
        try{
            var click=AccessTools.DeclaredMethod(typeof(UnitSelectionInputMode),"LeftMouseButton",new[]{typeof(bool),typeof(bool)})
                ??throw new MissingMethodException("control click");
            hooks.Patch(click,prefix:new HarmonyMethod(typeof(FieldService),nameof(ConsolePress)){priority=Priority.First});
            Clicks=true;
            Log.L.LogInfo("North Vandea • world controls ready");
        }catch(Exception ex){
            Clicks=false;
            Log.L.LogWarning("North Vandea • gate mouse unavailable, use Alt + J or K • "+ex.Message);
        }
    }
    static bool ConsolePress(UnitSelectionInputMode __instance,bool __0,bool __1,ref bool __result){
        try {
            if(Current==null||__instance==null||!Stanchion.Press(__instance,__0,__1))return true;
            __result=true;
            return false;
        }catch(Exception e){Current?.Warn("gate click",e);return true;}
    }
}
internal static class Stanchion {
    readonly record struct Hot(long Serial,int Tick,int Render,GateId Gate,Hand Action,Rect Frame);
    static readonly Hot[] hot=new Hot[4];
    static readonly Color black=new(.026f,.040f,.052f,.94f),ivory=new(.945f,.926f,.847f,.99f),
        gold=new(.92f,.715f,.324f), green=new(.33f,.90f,.745f),dull=new(.65f,.68f,.66f),fire=new(1f,.385f,.175f);
    static long seized;
    static nint mode;
    static bool inside;
    internal static void Stop(){
        mode=0;seized=0;inside=false;
        Array.Clear(hot);
    }
    static bool Local(RidgeView v,Hand hand){
        if(v==null||v.Status!=Shutters.Ready||!hand.Valid||v.Local!=hand.Operator.Slot||
           !Application.isFocused||Time.timeScale<=0)return false;
        var game=ServiceLocator.GetService<Game>();
        if(game==null||!game.IsBattleRunning||game.IsMultiplayerGame||game.State!=GameState.LocalPlaying||
           game.LocalPlayerBattleSlotId!=(KingArt.BattleLib.Factions.BattleSlotId)v.Local)return false;
        var b=Battle.Instance;
        if(b==null||b.Pointer!=v.Battle||b._isMultiplayerGame)return false;
        var selection=KingArt.Battle.BattleManager._selectionManager?.Value?.TryCast<SelectionManager>();
        return selection!=null&&selection.IsSelected(hand.Operator.Squad);
    }
    internal static bool Send(RidgeView v,GateId id,Hand action){
        if(!Local(v,action))return false;
        return FieldService.Current?.Signal(new(v.Generation,v.Tick,v.Local,id,action))==true;
    }
    static Vector2 MousePoint(){
        try{
            var mouse=Mouse.current;
            if(mouse!=null){
                var p=mouse.position.ReadValue();
                return new(p.x,Screen.height-p.y);
            }
        }catch(Exception){ }
        return new(-1,-1);
    }
    internal static bool Press(UnitSelectionInputMode sender,bool down,bool handled){
        var v=FieldService.Current?.View;
        if(!down){
            bool mine=inside&&v!=null&&v.Generation==seized&&sender.Pointer==mode;
            inside=false;return mine;
        }
        inside=false;
        if(handled||v==null||sender.Dragging||v.Status!=Shutters.Ready||!Application.isFocused)return false;
        var keyboard=Keyboard.current;
        if(keyboard!=null&&(keyboard.shiftKey.isPressed||keyboard.ctrlKey.isPressed||keyboard.altKey.isPressed))return false;
        var p=MousePoint();
        for(int j=hot.Length-1;j>=0;j--){
            var hit=hot[j];
            if(hit.Serial!=v.Generation||Time.frameCount<hit.Render||Time.frameCount-hit.Render>1||
               v.Tick<hit.Tick||v.Tick-hit.Tick>Math.Max(1,v.Hz/3)||!hit.Frame.Contains(p))continue;
            if(!Send(v,hit.Gate,hit.Action))continue;
            inside=true;seized=v.Generation;mode=sender.Pointer;return true;
        }
        return false;
    }
    static void Fill(float x,float y,float w,float h,Color c){
        GUI.color=c;
        GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);
    }
    static void Label(float x,float y,float w,string s,Color tone){
        GUI.color=tone;
        GUI.Label(new Rect(x,y,w,21),s);
    }
    static string State(GatePose door)=>door.Phase switch{
        GatePhase.Lowering=>"OPENING",GatePhase.Securing=>"SECURING",GatePhase.Raising=>"CLOSING",
        GatePhase.Open=>"OPEN",GatePhase.Sealed=>"SEALED",_=>"DESTROYED"
    };
    static string Caption(GateId id,Hand h,SignalBox info,int access,bool home,GatePose door){
        if(info.Own>0)return "Operating   "+info.Progress+"%";
        if(info.Busy)return "In use";
        if(h.Valid)return h.Choice switch{
            LatchChoice.Open=>"Open gate",
            LatchChoice.Close=>"Close gate",
            LatchChoice.Override=>"Force open",
            LatchChoice.Bombard=>"Fire on gate",
            LatchChoice.Cease=>"Cease fire",
            _=>"Select squad"
        };
        if(door.Phase is not (GatePhase.Open or GatePhase.Sealed))return State(door);
        if(info.Resetting)return "Latch resetting";
        if(!home&&door.Phase==GatePhase.Open)return "Passage open";
        if(!home&&access<100)return (id==GateId.West?"Temple  ":"Snowfield  ")+access+"%";
        return info.Capacity==0?"Select infantry":home?"Move onto wall walk":"Bring squad here";
    }
    static bool Project(Camera cam,GroundMark p,float y,out float x,out float z){
        var v=cam.WorldToScreenPoint(new Vector3(p.X,y,-p.Z));
        x=Mathf.Round(v.x);z=Screen.height-Mathf.Round(v.y);
        return v.z>.1f&&x>1&&x<Screen.width-1&&z>1&&z<Screen.height-1;
    }
    internal static void Paint(RidgeView v,bool expanded,bool hint=false){
        Array.Clear(hot);
        int w=Screen.width,h=Screen.height;
        if(v.Status!=Shutters.Ready||w<640||h<480)return;
        var c=Camera.main;
        if(c==null||!c.isActiveAndEnabled)return;
        var pointer=MousePoint();
        Rect prior=default;
        bool home=v.Local==1;
        for(int i=0;i<2;i++){
            GateId id=(GateId)i;
            var info=v.Handles.At(id);
            var hp=info.Skin;
            var door=v.Leaves.At(id);
            if(hp.Total<=0)continue;
            var desk=new Lever(id,home);
            bool reachable=info.Crew.Valid||info.Weapon.Valid;
            bool local=reachable||info.Own>0||info.Contact;
            bool flash=hp.LastHit>=0&&v.Tick-hp.LastHit<v.Hz*3;
            string name=i==0?"WEST":"SOUTH";
            float cx=0,cy=0;
            bool focus=Project(c,desk.Foot,desk.Level+7.7f,out cx,out cy);
            bool face=Project(c,Lever.Along(id,0,0),door.Visible?Math.Max(5f,48f+(float)door.OffsetY):4f,out float fx,out float fy);
            if(!focus&&!face)continue;
            if(!focus){cx=fx;cy=fy;}
            bool hoverSite=new Rect(cx-83,cy-80,166,122).Contains(pointer)||
                    face&&new Rect(fx-66,fy-57,132,114).Contains(pointer);
            if(!local&&!expanded&&!flash&&!hoverSite){
                if(!focus||info.Capacity==0||hp.Breached||cx<34||cx+34>w||cy<50)continue;
                // At general zoom leave the centre unobstructed for a normal move
                // order. The card grows when a player points at it or arrives.
                Fill(cx-31,cy-44,62,23,black);Label(cx-24,cy-43,54,name,gold);
                Fill(cx-31,cy-22,(float)(62*hp.Left/hp.Total),2,hp.Percent>=50?green:fire);
                Fill(cx-4,cy-13,8,2,gold);Fill(cx-2,cy-11,4,2,gold);
                continue;
            }
            float left=Math.Clamp(cx-93,10,w-196);
            bool two=info.Weapon.Valid&&info.Crew.Valid;
            var ink=hp.Breached||hp.Percent<26?fire:hp.Percent<61?gold:green;
            int tall=hp.Breached?26:two?89:64;
            float top=cy>=tall+25?cy-tall-21:cy+12;
            if(((expanded||v.Magnus?.Open==true||v.NoticeUntil>v.Tick)&&left>w-520&&top>h*.29f-94&&top<h*.29f+318)||
               (hint&&left+186>w-328&&top+tall>(int)(h*.29f)&&top<(int)(h*.29f)+28))
                left=Math.Max(6,w-522);
            if(prior.width>0&&new Rect(left,top,186,tall+4).Overlaps(prior))
                top=prior.y>=tall+10?prior.y-tall-6:prior.y+prior.height+6;
            if(top<4||top+tall>h-4)continue;
            prior=new Rect(left,top,186,tall);
            if(focus){
                Fill(cx-5,cy-1,10,2,gold);Fill(cx-1,cy-5,2,10,gold);
            }
            Fill(left,top,186,tall,black);Fill(left,top,2,tall,ink);
            Label(left+9,top+2,51,name,gold);
            if(hp.Breached){Label(left+74,top+2,108,"DESTROYED",fire);continue;}
            Label(left+64,top+2,120,$"{Math.Ceiling(hp.Left):0} / {Math.Ceiling(hp.Total):0}",ivory);
            Fill(left+9,top+24,168,3,new(.25f,.27f,.29f));
            Fill(left+9,top+24,(float)(168*hp.Left/hp.Total),3,flash&&v.Tick-hp.LastHit<v.Hz*.2f?ivory:ink);
            int access=i==0?v.Leaves.WestProgress:v.Leaves.SouthProgress;
            void Button(Hand choice,int row){
                float y=top+32+row*25;
                var area=new Rect(left+7,y,172,24);
                bool clickable=choice.Valid&&FieldService.Clicks&&(focus||face&&choice.Battery)&&!info.Busy;
                bool hover=clickable&&area.Contains(pointer);
                if(clickable)hot[i*2+row]=new(v.Generation,v.Tick,Time.frameCount,id,choice,area);
                var action=Caption(id,choice,info,access,home,door);
                Color tint=choice.Battery?fire:green;
                if(choice.Valid)Fill(left+7,y,172,24,hover?tint:new(tint.r*.22f,tint.g*.22f,tint.b*.22f,1f));
                Label(left+11,y+1,row==0&&choice.Valid?122:164,action,hover?black:choice.Valid?ivory:dull);
                if(row==0&&choice.Valid)Label(left+132,y+1,45,i==0?"Alt J":"Alt K",hover?black:tint);
                if(info.Own>0)Fill(left+9,y+22,168*info.Progress/100f,2,gold);
            }
            Button(info.Busy?default:info.Offer,0);
            if(two)Button(info.Weapon,1);
        }
    }
}
