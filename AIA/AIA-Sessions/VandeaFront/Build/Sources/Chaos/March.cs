// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Battle=KingArt.BattleLib.Battle;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Unit=KingArt.BattleLib.Entities.Unit;
namespace Demeisen.Chaos;
// Reuse the host's per-entity *original* MotionSpeed cache, research route,
// balance compensation and simulation queue. Never edit a template or model.
internal static class March {
    static Tempo tempo;
    static FieldInfo enabled,hook,queueEnabled,battleField;
    static Func<int,string,bool> routed;
    static ConcurrentDictionary<int,float> balanced;
    static Action<string,Action> enqueue;
    static MethodInfo apply;
    static float next;
    static IntPtr last;
    static FieldInfo Field(Type t,string name)=>AccessTools.Field(t,name)??throw new MissingFieldException(t.FullName,name);
    static MethodInfo Method(Type t,string name)=>AccessTools.Method(t,name)??throw new MissingMethodException(t.FullName,name);
    internal static void Attach(Harmony h,Dictionary<string,Recipe> recipes){
        var router=AccessTools.TypeByName("DoW4UAPort.StatsRoute");
        var sim=AccessTools.TypeByName("DoW4UAPort.SimQueue");
        var bal=AccessTools.TypeByName("DoW4UAPort.BalanceComp");
        if(router==null||sim==null||bal==null)throw new MissingMemberException("stats interface");
        apply=Method(router,"Apply");
        enabled=Field(router,"Enabled");battleField=Field(router,"_battle");
        hook=Field(sim,"Hooked");queueEnabled=Field(sim,"Enabled");
        balanced=(ConcurrentDictionary<int,float>)Field(bal,"SpeedById").GetValue(null);
        routed=Method(router,"Routes").CreateDelegate<Func<int,string,bool>>();
        enqueue=Method(sim,"Enqueue").CreateDelegate<Action<string,Action>>();
        var rules=new Tempo(Plugin.Pack,recipes);
        h.Patch(apply,prefix:new HarmonyMethod(typeof(March),nameof(Scale)));
        h.Patch(Method(router,"Tick"),postfix:new HarmonyMethod(typeof(March),nameof(After)));
        tempo=rules;
        Plugin.Logbook.LogInfo($"Chaos | movement factors attached for {rules.Units.Count} units");
    }
    static void Scale(string __2,string __3,ref float __4,float? __5){
        var t=tempo;
        if(t!=null&&(bool)enabled.GetValue(null))__4=t.Apply(__2,__3,__4,__5);
    }
    static void After(){
        try{
            if(tempo==null||!(bool)enabled.GetValue(null)||!(bool)hook.GetValue(null)||!(bool)queueEnabled.GetValue(null))return;
            Battle b=Battle.Instance;
            if(b==null||b.Pointer!=(IntPtr)battleField.GetValue(null)||b._unitSystem==null||b._battleParticipantSystem==null)return;
            if(last!=b.Pointer){last=b.Pointer;next=0;}
            float now=Time.time;if(now<next)return;next=now+1f;
            var sys=b._battleParticipantSystem;var us=b._unitSystem;
            for(int s=1;s<=8;s++){
                var slot=(Slot)s;
                try{if(!sys.IsBattleSlotIdValid(slot)||(int)sys.GetFaction(slot)!=6)continue;}catch{continue;}
                var list=new Il2CppSystem.Collections.Generic.List<int>();
                us.GetBattleSlotUnitsEntityIds(slot,list);
                var orders=new List<(int,string)>();
                for(int i=0;i<list.Count;i++){
                    int id=list[i];
                    if(!us.TryGetUnit(id,out Unit u)||u==null)continue;
                    string name=u.Identifier;
                    if(name==null||!tempo.Units.ContainsKey(name)||routed(id,"MotionSpeed")||balanced.ContainsKey(id))continue;
                    orders.Add((id,name));
                }
                var ptr=b.Pointer;
                if(orders.Count!=0)enqueue("Chaos motion "+s,()=>Refresh(ptr,slot,orders));
            }
        }catch(Exception e){Plugin.Warn("movement scan",e);}
    }
    static void Refresh(IntPtr ptr,Slot slot,List<(int,string)> orders){
        var b=Battle.Instance;
        if(b==null||b.Pointer!=ptr||!(bool)enabled.GetValue(null)||b._unitSystem==null||b._battleParticipantSystem==null)return;
        var sys=b._battleParticipantSystem;
        if(!sys.IsBattleSlotIdValid(slot)||(int)sys.GetFaction(slot)!=6)return;
        var us=b._unitSystem;
        var list=new Il2CppSystem.Collections.Generic.List<int>();
        us.GetBattleSlotUnitsEntityIds(slot,list);
        var alive=new HashSet<int>();
        for(int i=0;i<list.Count;i++)alive.Add(list[i]);
        foreach(var (id,name) in orders){
            if(!alive.Contains(id)||routed(id,"MotionSpeed")||balanced.ContainsKey(id))continue;
            if(!us.TryGetUnit(id,out Unit u)||u==null||u.Identifier!=name)continue;
            apply.Invoke(null,new object[]{(int)slot,id,name,"MotionSpeed",1f,null,"Chaos movement",0f});
        }
    }
}
