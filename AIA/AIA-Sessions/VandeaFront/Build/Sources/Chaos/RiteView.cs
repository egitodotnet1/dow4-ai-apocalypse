// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Battle=KingArt.BattleLib.Battle;
using Game=KingArt.GameLib.Game;
using ServiceLocator=KingArt.GameCore.ServiceLocator;
namespace Demeisen.Chaos;
internal static partial class WarpView {
    static FieldInfo timed,targets,tag,eyeList,eyeCenter,eyeSize,eyeSlot,castKind,castId,siteName;
    static readonly List<(string id,string site,int slot,float start)> rituals=new();
    static readonly HashSet<(int slot,int entity)> seenSites=new();
    static readonly HashSet<int> scanned=new();
    static int turn;
    static void RitesAttach(Harmony h,Type barrage){
        var type=AccessTools.TypeByName("DoW4UAPort.BuffAuras");
        void Observe(MethodInfo m,string post,string pre=null){
            h.Patch(m,prefix:pre==null?null:new HarmonyMethod(typeof(WarpView),pre),
                postfix:new HarmonyMethod(typeof(WarpView),post));
        }
        try{
            timed=Info(type,"Timed");
            var cast=timed.FieldType.GetGenericArguments()[0];
            tag=Info(cast,"Unit");targets=Info(cast,"Targets");
            Observe(AccessTools.Method(type,"Cast"),nameof(Blessed),nameof(CountBlessings));
        }catch(Exception e){Plugin.Warn("buff cast observer",e);}
        try{
            eyeList=Info(barrage,"Eyes");var eye=eyeList.FieldType.GetGenericArguments()[0];
            eyeCenter=Info(eye,"At");eyeSlot=Info(eye,"Slot");eyeSize=Info(eye,"Radius");
            Observe(AccessTools.Method(barrage,"Eye"),nameof(Revealed),nameof(CountEyes));
        }catch(Exception e){Plugin.Warn("eye observer",e);}
        try{
            var mark=AccessTools.Method(barrage,"MarkCast");
            var spell=mark.GetParameters()[1].ParameterType;
            castKind=Info(spell,"Kind");castId=Info(spell,"Unit");siteName=Info(spell,"Structure");
            Observe(mark,nameof(BuildingOrdered));
        }catch(Exception e){Plugin.Warn("structure cast observer",e);}
    }
    static int Count(FieldInfo fi){
        try{if((bool)enabled.GetValue(null))return ((IList)fi.GetValue(null)).Count;}
        catch(Exception e){Plugin.Warn("cast list",e);}
        return -1;
    }
    static bool Local(int slot){
        var game=ServiceLocator.GetService<Game>();
        return game!=null&&!game.IsMultiplayerGame&&game.IsBattleRunning&&(int)game.LocalPlayerBattleSlotId==slot;
    }
    static void CountBlessings(out int __state){__state=Count(timed);}
    static void CountEyes(out int __state){__state=Count(eyeList);}
    static void Blessed(int __state){
        if(__state<0)return;
        try{
            var l=(IList)timed.GetValue(null);
            for(int j=__state;j<l.Count;j++){
                string id=(string)tag.GetValue(l[j]);int attached=0;
                foreach(int target in (HashSet<int>)targets.GetValue(l[j])){
                    if(!Arsenal.Seen(target,out var where))continue;
                    if(Accent(id,where,4.1f)&&++attached>=4)break;
                }
            }
        }catch(Exception e){Plugin.Warn("buff anchors",e);}
    }
    static void Revealed(int __state){
        if(__state<0)return;
        try{
            var l=(IList)eyeList.GetValue(null);
            for(int j=__state;j<l.Count;j++){
                if(!Local((int)eyeSlot.GetValue(l[j])))continue;
                Accent("unit_cha_eye_of_warp",(Vector3)eyeCenter.GetValue(l[j]),(float)eyeSize.GetValue(l[j]),false);
            }
        }catch(Exception e){Plugin.Warn("eye cast",e);}
    }
    static void BuildingOrdered(int __0,object __1){
        try{
            if(__1==null||(string)castKind.GetValue(__1)!="structure_summon"||!(bool)enabled.GetValue(null)||!Local(__0))return;
            World();
            string code=(string)castId.GetValue(__1),target=(string)siteName.GetValue(__1);
            if(battle==IntPtr.Zero||!scanned.Contains(__0)||!Rites.ForSite(target)||Rites.Resolve(code).form!=Rites.Display.Sanctuary)return;
            rituals.RemoveAll(x=>Time.time-x.start>4f);
            if(rituals.Count<8)rituals.Add((code,target,__0,Time.time));
        }catch(Exception e){Plugin.Warn("structure summon",e);}
    }
    static readonly HashSet<(int slot,int unit)> arrivals=new();
    internal static void Arrival(int slot,int entity,string key,Vector3 point){
        if(bank==null||!Rites.Avian(key))return;
        World();
        if(battle==IntPtr.Zero||!arrivals.Add((slot,entity))||!Local(slot))return;
        Accent(key,point,8f);
    }
    internal static void ScanStart(){
        if(bank==null)return;
        try{World();rituals.RemoveAll(x=>Time.time-x.start>4f);}catch(Exception e){Plugin.Warn("structure schedule",e);}
    }
    internal static void Scanned(int slot){if(bank!=null)scanned.Add(slot);}
    internal static void Seen(int slot,int entity,string id,Vector3 point){
        if(bank==null||battle==IntPtr.Zero||!seenSites.Add((slot,entity)))return;
        // The lock starts on the very first frame. Request just this one
        // addressable when an eligible building first enters the match.
        if(id is "bdg_dae_maledictum_s1" or "bdg_cha_hq_super_s1")Preload("lock");
        for(int i=0;i<rituals.Count;i++){
            var r=rituals[i];
            if(r.site!=id||r.slot!=slot||!Local(slot))continue;
            rituals.RemoveAt(i);Accent(r.id,point,7.2f);break;
        }
    }
    static bool Accent(string id,Vector3 point,float radius,bool cull=true){
        World();
        if(battle==IntPtr.Zero||bank==null||rack.Items.Count>=9||!float.IsFinite(point.x+point.z+radius))return false;
        if(cull){
            var c=Camera.main;if(!c)return false;
            var p=c.WorldToViewportPoint(point);
            if(p.z<=0||p.x<-.22f||p.x>1.22f||p.y<-.25f||p.y>1.25f)return false;
        }
        if(!ShaderReady())return false;
        var plan=Rites.Make(id,radius,(++turn%1024)*137.50776f%360);
        return rack.Admit(new Film(id,V(point),Time.time,plan,true));
    }
}
