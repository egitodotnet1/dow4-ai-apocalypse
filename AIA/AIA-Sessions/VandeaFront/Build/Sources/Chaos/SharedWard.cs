// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Battle=KingArt.BattleLib.Battle;
using Unit=KingArt.BattleLib.Entities.Unit;
using Which=KingArt.BattleLib.Combat.UnitAttachmentTargeting;

namespace Demeisen.Chaos;

// The staged host keeps one health baseline per squad. Its first expiring
// cast removes that entry, even when another cast is still protecting it.
// Carry a live baseline only across that particular host operation.
internal static class SharedWard {
    internal const string Shift="unit_dae_plane_shift",Shroud="unit_dae_angron_daemonic_shroud";
    static readonly Guid Ordinary=new("4e2e117c-6ca7-46ad-ac58-9e104ea1d89c");
    static readonly Guid Fast=new("1cf38b29-6003-4afd-a843-c66aababa848");
    static FieldInfo owner,enabled,next,unit,targets,end,holding;
    static IList casts;
    static Dictionary<int,float> baselines;
    static int printed;
    readonly record struct Witness(int Slot,int Member,int Model,IntPtr Handle,float Maximum);
    sealed record Grant(object Cast,int Id,Witness Actor);
    sealed record Claim(Grant Continuing,object Ending,float Prior);
    sealed record Frame(IntPtr Game,int Seed,int Tick,float Time,bool Adding,object[] Old,List<Claim> Claims);
    static readonly List<Grant> grants=new();
    static IntPtr scope;
    static int seed,last=-1;
    static float lastTime;
    static FieldInfo Field(Type t,string name,Type kind,bool shared){
        var attr=(shared?BindingFlags.Static:BindingFlags.Instance)|BindingFlags.Public|BindingFlags.NonPublic;
        var f=t.GetField(name,attr);
        if(f==null||f.FieldType!=kind)throw new MissingFieldException(t.FullName,name);
        return f;
    }
    internal static bool Compatible(string name,Guid build)=>
        name=="DoW4UAPort"&&(build==Ordinary||build==Fast);
    internal static void Attach(Harmony harmony){
        var host=AccessTools.TypeByName("DoW4UAPort.BuffAuras");
        if(host==null||!Compatible(host.Assembly.GetName().Name,host.Module.ModuleVersionId))return;
        Bind(host,harmony);
    }
    internal static void Bind(Type host,Harmony harmony){
        var item=host.GetNestedType("Cast_",BindingFlags.NonPublic|BindingFlags.Public);
        owner=Field(host,"_battle",typeof(IntPtr),true);
        enabled=Field(host,"Enabled",typeof(bool),true);
        next=Field(host,"_next",typeof(float),true);
        unit=Field(item,"Unit",typeof(string),false);
        targets=Field(item,"Targets",typeof(HashSet<int>),false);
        end=Field(item,"Until",typeof(float),false);
        holding=Field(item,"Hold",typeof(bool),false);
        casts=(IList)Field(host,"Timed",typeof(List<>).MakeGenericType(item),true).GetValue(null);
        baselines=(Dictionary<int,float>)Field(host,"Holds",typeof(Dictionary<int,float>),true).GetValue(null);
        var hold=AccessTools.Method(host,"HoldTick");
        var cast=AccessTools.Method(host,"Cast");
        var tick=AccessTools.Method(host,"Tick");
        if(hold==null||!hold.IsStatic||hold.GetParameters().Length!=0||hold.ReturnType!=typeof(void)||
           casts==null||baselines==null||cast==null||tick==null||cast.GetParameters().Length!=4||
           tick.GetParameters().Length!=0||!cast.IsStatic||!tick.IsStatic)throw new MissingMethodException("buff lifetimes");
        harmony.Patch(hold,prefix:new HarmonyMethod(typeof(SharedWard),nameof(BeforeHeal)),
            postfix:new HarmonyMethod(typeof(SharedWard),nameof(AfterHeal)));
        harmony.Patch(tick,prefix:new HarmonyMethod(typeof(SharedWard),nameof(BeforeExpiry)),
            postfix:new HarmonyMethod(typeof(SharedWard),nameof(After)));
        harmony.Patch(cast,prefix:new HarmonyMethod(typeof(SharedWard),nameof(BeforeCast)),
            postfix:new HarmonyMethod(typeof(SharedWard),nameof(After)));
        Plugin.Logbook.LogInfo("Chaos | overlapping Plane Shift and Shroud lifetimes registered");
    }
    static bool Live(Battle b)=>b!=null&&!b._isMultiplayerGame&&(bool)enabled.GetValue(null)&&
        b.Pointer!=IntPtr.Zero&&b.Pointer==(IntPtr)owner.GetValue(null);
    static bool Measure(Battle b,int id,out Witness witness){
        witness=default;
        if(!b._unitSystem.TryGetUnit(id,out Unit u)||u==null||u.EntityId!=id||u.MemberCount!=1||
           u.Identifier!="unit_dae_lost_soul")return false;
        var slot=u.BattleSlotId;
        var teams=b._battleParticipantSystem;
        var cs=b._combatSystem;
        if(!teams.IsBattleSlotIdValid(slot)||(int)teams.GetFaction(slot)!=6||
           !cs.TryGetDamageModelId(id,out var dm)||cs.IsDead(dm,Which.Both)||
           !cs.TryGetDamageModel(dm,out var model)||model==null||model.EntityId!=id||model.Pointer==IntPtr.Zero)return false;
        int member=u.GetMemberEntityId(0);
        float hp=cs.GetCurrentHealth(dm,Which.Both),max=cs.GetMaxHealth(dm,Which.Both);
        if(member<0||!HideClock.Alive(hp,max))return false;
        witness=new Witness((int)slot,member,(int)dm,model.Pointer,max);
        return true;
    }
    static bool Known(object cast)=>(bool)holding.GetValue(cast)&&(string)unit.GetValue(cast) is Shift or Shroud;
    static float Until(object cast)=>(float)end.GetValue(cast);
    static HashSet<int> Targets(object cast)=>(HashSet<int>)targets.GetValue(cast);
    // A saved value can outlive its owner. Follow only baselines witnessed on
    // these two casts, until the last one expires or another writer takes over.
    sealed record Repair(IntPtr Battle,int Seed,int Tick,float Time,Witness Actor,float Value,object[] Original);
    static readonly Dictionary<int,Repair> repaired=new();
    static void TrackBaseline(Frame frame,int id,Witness actor,float value){
        var current=new object[casts.Count];casts.CopyTo(current,0);
        repaired[id]=new Repair(frame.Game,frame.Seed,frame.Tick,frame.Time,actor,value,current);
    }
    static bool StillOurs(int id,Repair r,float now,out bool active){
        active=false;
        bool found=false;
        foreach(var row in casts){
            if(!(bool)holding.GetValue(row)||!Targets(row).Contains(id))continue;
            if(!Known(row)||Array.IndexOf(r.Original,row)<0)return false;
            found=true;
            float expiry=Until(row);
            active|=float.IsFinite(expiry)&&expiry>now;
        }
        return found;
    }
    static void CheckRestored(bool afterHold){
        if(repaired.Count==0)return;
        try{
            var b=Battle.Instance;
            float time=UnityEngine.Time.time;
            lock(casts){
                foreach(var saved in repaired){
                    int id=saved.Key;
                    var r=saved.Value;
                    if(!baselines.TryGetValue(id,out var value)||(IntPtr)owner.GetValue(null)!=r.Battle||
                       !StillOurs(id,r,time,out bool active)){
                        repaired.Remove(id);
                        continue;
                    }
                    bool same=active&&Live(b)&&b.Pointer==r.Battle&&b.RandomSeed==r.Seed&&
                        b.CurrentTick>=r.Tick&&time>=r.Time&&b.CurrentTick>=last&&time>=lastTime&&
                        Measure(b,id,out var now)&&now==r.Actor;
                    if(value!=r.Value){
                        // HoldTick raises its own baseline after legitimate healing.
                        // Never clear or claim an unknown writer's replacement.
                        if(afterHold&&same&&value>r.Value&&
                           b._combatSystem.TryGetDamageModelId(id,out var dm)&&
                           b._combatSystem.GetDamageModel(dm).CurrentHealth==value)
                            repaired[id]=r with{Value=value};
                        else repaired.Remove(id);
                    }else if(!same){
                        baselines.Remove(id);
                        repaired.Remove(id);
                    }
                }
            }
        }catch(Exception e){Plugin.Warn("restored ward lifetime",e);}
    }
    static void BeforeHeal()=>CheckRestored(false);
    static void AfterHeal()=>CheckRestored(true);
    static void Forget(){
        grants.Clear();scope=IntPtr.Zero;last=-1;lastTime=0;
    }
    static bool Same(Battle b,Frame frame)=>Live(b)&&frame.Game==b.Pointer&&frame.Seed==b.RandomSeed&&
        b.CurrentTick==frame.Tick&&UnityEngine.Time.time==frame.Time;
    static void Prune(Battle b){
        for(int n=grants.Count-1;n>=0;n--){
            var g=grants[n];
            if(!casts.Contains(g.Cast)||!Known(g.Cast)||!Targets(g.Cast).Contains(g.Id)||
               !Measure(b,g.Id,out var now)||now!=g.Actor)grants.RemoveAt(n);
        }
    }
    // The host uses a shared dictionary. Each grant below is anchored to the
    // exact cast object and native recipient read at admission. Observing an
    // existing Timed entry on a later frame can never grant ownership.
    static Frame Before(bool adding){
        CheckRestored(false);
        try{
            var b=Battle.Instance;
            float time=UnityEngine.Time.time;
            if(!Live(b)||!float.IsFinite(time)){Forget();return null;}
            if(scope!=b.Pointer||b.RandomSeed!=seed||b.CurrentTick<last||time<lastTime)Forget();
            scope=b.Pointer;seed=b.RandomSeed;last=b.CurrentTick;lastTime=time;
            if(!adding&&time<(float)next.GetValue(null))return null;
            lock(casts){
                Prune(b);
                if(!adding&&(casts.Count<2||baselines.Count==0||grants.Count==0))return null;
                List<Claim> pending=null;
                foreach(var g in grants){
                    float until=Until(g.Cast);
                    if(!float.IsFinite(until)||until<=time||!baselines.TryGetValue(g.Id,out float old)||
                       !HideClock.Alive(old,g.Actor.Maximum))continue;
                    if(adding){
                        (pending??=new()).Add(new Claim(g,null,old));
                        continue;
                    }
                    foreach(var expired in casts){
                        if(!Known(expired)||(string)unit.GetValue(g.Cast)==(string)unit.GetValue(expired)||
                           !float.IsFinite(Until(expired))||Until(expired)>time||!Targets(expired).Contains(g.Id))continue;
                        (pending??=new()).Add(new Claim(g,expired,old));
                        break;
                    }
                }
                if(!adding&&pending==null)return null;
                object[] oldCasts=null;
                if(adding){oldCasts=new object[casts.Count];casts.CopyTo(oldCasts,0);}
                return new Frame(scope,seed,last,time,adding,oldCasts,pending);
            }
        }catch(Exception e){Forget();Plugin.Warn("buff baseline snapshot",e);return null;}
    }
    static void BeforeCast(out Frame __state)=>__state=Before(true);
    static void BeforeExpiry(out Frame __state)=>__state=Before(false);
    static void Admit(Battle b,Frame frame){
        foreach(var row in casts){
            if(Array.IndexOf(frame.Old,row)>=0||!Known(row)||!float.IsFinite(Until(row))||Until(row)<=frame.Time)continue;
            foreach(int id in Targets(row)){
                if(!Measure(b,id,out var actor)||!baselines.TryGetValue(id,out float amount)||
                   !HideClock.Alive(amount,actor.Maximum))continue;
                grants.Add(new Grant(row,id,actor));
                // A baseline authored by the known spell during this call is
                // also bound to its original owner before either cast expires.
                if(b._combatSystem.TryGetDamageModelId(id,out var dm)&&b._combatSystem.GetDamageModel(dm).CurrentHealth==amount)
                    TrackBaseline(frame,id,actor,amount);
            }
        }
    }
    static bool Overlapping(Frame frame,Claim claim){
        var anchor=claim.Continuing;
        if(!grants.Contains(anchor)||!(Until(anchor.Cast)>frame.Time))return false;
        if(!frame.Adding)return !casts.Contains(claim.Ending);
        foreach(var recent in grants){
            if(recent.Id==anchor.Id&&recent.Actor==anchor.Actor&&Array.IndexOf(frame.Old,recent.Cast)<0&&
               (string)unit.GetValue(recent.Cast)!=(string)unit.GetValue(anchor.Cast))return true;
        }
        return false;
    }
    static void After(Frame __state){
        if(__state==null)return;
        try{
            var b=Battle.Instance;
            if(!Same(b,__state)){Forget();return;}
            lock(casts){
                Prune(b);
                if(__state.Adding)Admit(b,__state);
                if(__state.Claims==null)return;
                foreach(var claim in __state.Claims){
                    int id=claim.Continuing.Id;
                    bool present=baselines.TryGetValue(id,out float value);
                    if(present!=__state.Adding||present&&(!(value>0)||value>=claim.Prior))continue;
                    if(!Overlapping(__state,claim))continue;
                    baselines[id]=claim.Prior;
                    TrackBaseline(__state,id,claim.Continuing.Actor,claim.Prior);
                    if(printed++<40)Plugin.Logbook.LogInfo($"Chaos | overlapping wards t{__state.Tick} #{id} preserved={claim.Prior:F3} cast={__state.Adding}");
                }
            }
        }catch(Exception e){Forget();Plugin.Warn("buff baseline restore",e);}
    }
}
