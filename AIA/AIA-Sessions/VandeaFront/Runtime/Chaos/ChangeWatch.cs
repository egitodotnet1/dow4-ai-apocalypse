// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Keep targeting and damage on Battle.ComputeTick. Only an approved contact
// enters the short per-round bridge to the Unity presentation callback.
using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using Battle=KingArt.BattleLib.Battle;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Mode=KingArt.BattleLib.Config.ScenarioModes;

namespace Demeisen.Chaos;

internal sealed class ChangeWatch {
    const int Max=32;
    readonly record struct Cue(Slot Viewer,int Born,string Name,Vector3 At,float Radius);
    readonly Cue[] queue=new Cue[Max];
    readonly nint world;
    readonly ChangeBolt simulation=new();
    readonly ChangeBolt.Present post;
    int read,write;
    static ChangeWatch active;
    static bool installed;
    static readonly Harmony patch=new("aia.undivided.change");
    ChangeWatch(Battle b){world=b.Pointer;post=Post;}

    internal static void Install(){
        void Hook(string key,Type[] args,string name,bool after){
            var method=AccessTools.DeclaredMethod(typeof(Battle),key,args);
            if(method==null||method.IsStatic)throw new MissingMethodException(key);
            var hook=new HarmonyMethod(typeof(ChangeWatch),name);
            if(after)patch.Patch(method,postfix:hook);else patch.Patch(method,prefix:hook);
        }
        try{
            Hook("FinalizeGameStart",new[]{typeof(bool)},nameof(Start),true);
            Hook("ComputeTick",new[]{typeof(int)},nameof(Advance),true);
            Hook("Dispose",Type.EmptyTypes,nameof(Finish),false);
            installed=true;
        }catch{
            installed=false;
            patch.UnpatchSelf();
            throw;
        }
    }
    static void Start(Battle __instance,bool __0){
        Interlocked.Exchange(ref active,null);
        if(!installed||__0||__instance==null||__instance.Pointer==IntPtr.Zero)return;
        try{
            var mode=__instance.ScenarioModes;
            if(__instance._isMultiplayerGame||(mode&Mode.Skirmish)==0||
               (mode&(Mode.Multiplayer|Mode.Campaign|Mode.Crusade|Mode.TheLastStand))!=0)return;
            Volatile.Write(ref active,new ChangeWatch(__instance));
        }catch(Exception e){Plugin.Logbook.LogWarning("Chaos | slot 2 skipped "+e.Message);}
    }
    static void Finish(Battle __instance){
        var watch=Volatile.Read(ref active);
        if(watch!=null&&__instance!=null&&__instance.Pointer==watch.world)Interlocked.CompareExchange(ref active,null,watch);
    }
    static void Advance(Battle __instance){
        var watch=Volatile.Read(ref active);
        if(watch==null||__instance==null||__instance.Pointer!=watch.world)return;
        watch.simulation.Update(__instance,watch.post);
    }
    // One simulation producer and one presentation consumer. Never wait for a particle.
    void Post(Slot viewer,int when,string name,Vector3 at,float radius){
        int i=write,j=(i+1)%Max;
        if(j==Volatile.Read(ref read))return;
        queue[i]=new(viewer,when,name,at,radius);
        Volatile.Write(ref write,j);
    }
    internal static void Paint(Battle b,MethodInfo visual){
        var watch=Volatile.Read(ref active);
        if(watch==null||watch.read==Volatile.Read(ref watch.write))return;
        if(b==null||b.Pointer!=watch.world||b._isMultiplayerGame||visual==null||b._battleParticipantSystem==null){
            Volatile.Write(ref watch.read,Volatile.Read(ref watch.write));return;
        }
        int end=Volatile.Read(ref watch.write);
        for(int n=0;n<Max&&watch.read!=end;n++){
            int i=watch.read;
            var cue=watch.queue[i];
            Volatile.Write(ref watch.read,(i+1)%Max);
            if(watch!=Volatile.Read(ref active)||b._battleParticipantSystem.LocalBattleSlotId!=cue.Viewer||
               b.CurrentTick-cue.Born is <0 or >4)continue;
            visual.Invoke(null,new object[]{cue.Name,cue.At,cue.Radius});
        }
    }
}
