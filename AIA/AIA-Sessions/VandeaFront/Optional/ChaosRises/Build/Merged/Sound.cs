// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Adapted within AIA from GuardPlayback/Sound.cs (69574920f0db).
// AIA Chaos. Reuse the game's chosen voice playback, mixer, position and pause policy.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Public.Stats;
using KingArt.BattleLib.Messages.Public;
using KingArt.GameLib;
using KingArt.GameCore;
using KingArt.Audio;
using UnityEngine;
using Unit=KingArt.BattleLib.Entities.Unit;
using Row=Demeisen.Chaos.Sound.BanelordVoice.Sample;
namespace Demeisen.Chaos.Sound;
internal static class Registration {
    internal static void Attach(Harmony h,string dir){
            Audio.Load(dir);
            var sim=AccessTools.Method(typeof(StatsSystem),"Update");
            var voice=AccessTools.Method(typeof(ShoutDirector),"PlayEntityShout",new[]{typeof(ShoutAudioStateId),typeof(Vector3)});
            var effect=AccessTools.Method(typeof(AbstractSoundModule),"PlayCollection",new[]{
                typeof(AudioCollection),typeof(SfxType),typeof(Il2CppSystem.Nullable<Vector3>),
                typeof(UnityEngine.AddressableAssets.AssetReferenceGameObject),typeof(string),typeof(float),typeof(float)});
            if(sim==null||voice==null)throw new MissingMethodException("Chaos audio host");


            h.Patch(sim,postfix:new HarmonyMethod(typeof(Audio),nameof(Audio.Snapshot)));
            h.Patch(voice,postfix:new HarmonyMethod(typeof(Audio),nameof(Audio.Voice)));
            // Keep voices operational if a host build lacks a specific effect callback.
            void Hook(Type type,string method,string prefix,string postfix){
                try{
                    var target=AccessTools.Method(type,method);
                    if(target==null)throw new MissingMethodException(method);
                    h.Patch(target,
                        prefix:prefix==null?null:new HarmonyMethod(typeof(Audio),prefix),
                        postfix:postfix==null?null:new HarmonyMethod(typeof(Audio),postfix),
                        finalizer:prefix==null?null:new HarmonyMethod(typeof(Audio),nameof(Audio.Leave)));
                }catch(Exception e){Plugin.Logbook.LogWarning("Chaos audio | skipped "+method+" "+e.Message);}
            }
            Hook(typeof(UnitMovementsSoundModule),"PlayStartSound",null,nameof(Audio.StartMove));
            Hook(typeof(UnitMovementsSoundModule),"PlayMoveSound",null,nameof(Audio.Moving));
            Hook(typeof(UnitMovementsSoundModule),"PlayStopSound",null,nameof(Audio.StopMove));
            if(effect!=null){
                try{
                    h.Patch(effect,postfix:new HarmonyMethod(typeof(Audio),nameof(Audio.Effect)));
                    Hook(typeof(CombatSoundModule),"PlayRangedAttackAudioCollection",nameof(Audio.EnterFire),null);
                    Hook(typeof(CombatSoundModule),"HandleVehicleDestruction",nameof(Audio.EnterDeath),null);
                }catch(Exception e){Plugin.Logbook.LogWarning("Chaos audio | effects unavailable "+e.Message);}
            }
            Audio.Ready=true;
    }
}
internal static class Audio
{
    static bool HasBanelord;
    record Identity(int Entity,string Unit);
    internal record Binding(int Actor,int Frame,IntPtr Asset,string Role);
    [ThreadStatic] static Binding Context;
    record Confirmation(AudioCollectionInstanceHandle Handle,string Id,string Key,IntPtr Clip,string Label,float Expiry,Rotation.Claim Ticket);
    static readonly List<Confirmation> Confirm=new();
    record Session(IntPtr Battle,int Slot,long Generation);
    record View(Session Scope,int Tick,Dictionary<int,Identity> Units);
    record Pending(AudioCollectionInstanceHandle Handle,string Id,string Key,float Expiry);
    record Cached(AudioClip Clip,float Until);
    static readonly Dictionary<string,List<Row>> Banks=new();
    static readonly Dictionary<string,string[]> Variants=new();
    static readonly Dictionary<string,Rotation> Cycles=new();
    static readonly Dictionary<string,Cached> Cache=new();
    static readonly List<Pending> Jobs=new();
    static readonly HashSet<string> Once=new();
    static readonly ConcurrentQueue<string> Issues=new();
    static string Archive;
    static volatile View Current;
    static volatile Session Scope;
    internal static volatile bool Ready;
    static int Main,Warns;
    static volatile bool Active;
    static void Log(string key,string text){if(Once.Count<400 && Once.Add(key))Plugin.Logbook.LogInfo("Chaos audio | "+text);}
    internal static void Load(string dir){
        Main=Environment.CurrentManagedThreadId;
        Archive=Path.Combine(dir,"chaos.pcm");
        long length=new FileInfo(Archive).Length;
        foreach(var line in File.ReadLines(Path.Combine(dir,"events.tsv"))){
            if(line.StartsWith("#"))continue;
            var q=line.Split('\t');
            if(q.Length!=7||(!q[0].StartsWith("unit_cha_",StringComparison.Ordinal)&&!q[0].StartsWith("unit_dae_",StringComparison.Ordinal)))throw new InvalidDataException("column count");
            var s=new Row(q[2],long.Parse(q[3]),int.Parse(q[4]),int.Parse(q[5]),int.Parse(q[6]),Archive);
            if(s.Hash.Length!=64||s.Rate!=44100||s.Channels<1||s.Channels>2||s.Frames<1||
               s.Frames>44100*60||s.Offset<0||s.Offset>length-2L*s.Frames*s.Channels)throw new InvalidDataException("event extent");
            string key=q[0]+"/"+q[1];
            if(!Banks.TryGetValue(key,out var bank))Banks.Add(key,bank=new());
            if(!bank.Contains(s))bank.Add(s);
        }
        if(Banks.Count==0)throw new InvalidDataException("no bindings");
        try{
            var owner=WinScope.Resolve(Plugin.Dir,Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),Environment.ProcessId);
            HasBanelord=owner!=null&&!owner.IsTrial&&BanelordVoice.Add(dir,Banks);
            if(owner!=null&&!owner.IsTrial){
                try{
                    bool leg=LegionCalls.Add(dir,Banks);
                    Plugin.Logbook.LogInfo("Chaos audio | Legion voices "+(leg?"linked":"unavailable"));
                }catch(Exception err){Plugin.Warn("Legion speech",err);}
            }
            Plugin.Logbook.LogInfo("Chaos audio | Banelord shared speech "+(HasBanelord?"linked":"unavailable"));
        }catch(Exception e){HasBanelord=false;Plugin.Warn("Banelord speech",e);}
        foreach(string role in new[]{"spotting","ability","fx_fire"}){
            string prefix="/"+role+"_";
            Variants[role]=Banks.Keys.Where(k=>k.Contains(prefix))
                .Select(k=>k.Substring(k.IndexOf(prefix,StringComparison.Ordinal)+prefix.Length))
                .Distinct().OrderByDescending(x=>x.Length).ThenBy(x=>x,StringComparer.Ordinal).ToArray();
        }
        Plugin.Logbook.LogInfo($"Chaos audio | native hooks requested, {Banks.Count} event groups");
    }
    internal static void Snapshot(StatsSystem __instance){
        var sc=Scope;
        if(!Ready||sc==null||!Active)return;
        try {
            var b=Battle.Instance;
            if(b==null||b.Pointer!=sc.Battle||b._statsSystem==null||b._statsSystem.Pointer!=__instance.Pointer||
               b._unitSystem==null||b._battleParticipantSystem==null||b._isMultiplayerGame)return;
            int now=b.CurrentTick;
            var prior=Current;
            if(prior!=null&&prior.Scope==sc&&now>=prior.Tick&&now-prior.Tick<4)return;
            var id=(BattleSlotId)sc.Slot;
            if(b._battleParticipantSystem.GetFaction(id)!=(Faction)6||!b._battleParticipantSystem.HasHumanOperator(id))return;
            var ids=new Il2CppSystem.Collections.Generic.List<int>();
            b._unitSystem.GetBattleSlotUnitsEntityIds(id,ids);
            var units=new Dictionary<int,Identity>();
            for(int i=0;i<ids.Count;i++){
                if(!b._unitSystem.TryGetUnit(ids[i],out Unit u)||u==null||u.BattleSlotId!=id)continue;
                string key=u.Identifier;
                if(!BanelordVoice.Owns(key,HasBanelord))continue;
                units[ids[i]]=new Identity(ids[i],key);
            }
            if(Scope==sc)Current=new View(sc,now,units);
        } catch(Exception e){Current=null;if(Interlocked.Increment(ref Warns)<=3)Issues.Enqueue(e.Message);}
    }
    static View Valid(){
        if(!Ready||Main!=Environment.CurrentManagedThreadId||!Active)return null;
        var v=Current;var b=Battle.Instance;
        if(v==null||v.Scope!=Scope||b==null||b.Pointer!=v.Scope.Battle)return null;
        int age=b.CurrentTick-v.Tick;
        return age>=0&&age<=12?v:null;
    }
    internal static void Voice(ShoutDirector __instance,ShoutAudioStateId __0){
        try{
            var view=Valid();
            if(view==null||!__instance._audioStatePool.TryGetActive(__0,out ShoutAudioState s)||s==null)return;
            if(!view.Units.TryGetValue(s.EntityId,out var actor))return;
            string name=s.ShoutId??"";
            string call=s.ShoutCallType.ToString();
            string role=BanelordVoice.Role(actor.Unit,call,name);
            
            if(Variants.TryGetValue(role,out var list)){
                string precise=Policy.Qualify(role,name+"_"+s.FullAbilityIdentifier,list);
                if(Banks.ContainsKey(actor.Unit+"/"+precise))role=precise;
                else if(role=="spotting")role="spotting_enemy";
            }
            string named=NamedShout.Candidate(call,name,role);
            if(named!=null&&Banks.ContainsKey(actor.Unit+"/"+named))role=named;
            role=LegionCalls.Pick(actor.Unit,name,role,Banks);
            if(role.Length==0)return;
            Log("v/"+actor.Unit+"/"+name,$"native entity={actor.Entity} unit={actor.Unit} shout={name} call={s.ShoutCallType} role={role}");
            Queue(actor.Unit,role,s.AudioHandle);
        }catch(Exception e){if(Interlocked.Increment(ref Warns)<=5)Issues.Enqueue(e.Message);}
    }
    internal static void StartMove(MovingEntityAudioState __0,AudioCollection __1)=>Motion(__0,__1,"fx_start");
    internal static void Moving(MovingEntityAudioState __0,AudioCollection __1)=>Motion(__0,__1,"fx_move");
    internal static void StopMove(MovingEntityAudioState __0,AudioCollection __1)=>Motion(__0,__1,"fx_stop");
    static void Motion(MovingEntityAudioState state,AudioCollection asset,string role){
        try{
            var view=Valid();
            if(view==null||state==null||asset==null||!view.Units.TryGetValue(state.EntityId,out var actor))return;
            var h=state.AudioHandle;
            if(h==null||h.Released||h.Collection==null||h.Collection.Pointer!=asset.Pointer)return;
            if(!DirectPolicy.Collection(asset.name))return;
            Queue(actor.Unit,role,h);
        }catch(Exception e){if(Interlocked.Increment(ref Warns)<=5)Issues.Enqueue(e.Message);}
    }
    // A collection must be opened inside this exact callback on the same
    // thread and frame. Never infer an owner from proximity to a friendly unit.
    internal static void EnterFire(AudioCollection __0,VisualWeaponSourceId __1,bool __4,bool __5,ref Binding __state){
        __state=Context;Context=null;
        try{
            var view=Valid();
            if(view==null||__0==null||__4||__5||!view.Units.ContainsKey(__1.OwnerEntityId))return;
            Context=new Binding(__1.OwnerEntityId,Time.frameCount,__0.Pointer,"fx_fire");
        }catch(Exception e){if(Interlocked.Increment(ref Warns)<=5)Issues.Enqueue(e.Message);}
    }
    internal static void EnterDeath(VehicleDestructionStartedEvent __0,ref Binding __state){
        __state=Context;Context=null;
        try{
            var view=Valid();
            if(view==null||!view.Units.ContainsKey(__0.UnitEntityId))return;
            Context=new Binding(__0.UnitEntityId,Time.frameCount,IntPtr.Zero,"fx_die");
        }catch(Exception e){if(Interlocked.Increment(ref Warns)<=5)Issues.Enqueue(e.Message);}
    }
    internal static void Leave(Binding __state){Context=__state;}
    internal static void Effect(AbstractSoundModule __instance,AudioCollection __0,SfxType __1,
            AudioCollectionInstanceHandle __result){
        try{
            var owner=Context;
            if(owner==null||__0==null||__result==null)return;
            var view=Valid();
            if(view==null||!view.Units.TryGetValue(owner.Actor,out var actor))return;
            if(!DirectPolicy.Accept(owner.Frame,Time.frameCount,owner.Asset,__0.Pointer,owner.Role,
                __1.ToString(),__0.name))return;
            string role=owner.Role;
            if(Variants.TryGetValue(role,out var list)){
                string detailed=Policy.Qualify(role,__0.name,list);
                if(Banks.ContainsKey(actor.Unit+"/"+detailed))role=detailed;
            }
            Queue(actor.Unit,role,__result);
        }catch(Exception e){if(Interlocked.Increment(ref Warns)<=5)Issues.Enqueue(e.Message);}
    }
    static void Queue(string unit,string role,AudioCollectionInstanceHandle h){
        if(h==null||h.Released||Jobs.Count>=12)return;
        // The existing helper gives the four Dominus sets priority. Preserve
        // those handles even when the underlying clip has a human-readable name.
        if(h.Collection!=null&&(h.Collection.name??"").StartsWith("aia_",StringComparison.OrdinalIgnoreCase))return;
        string key=unit+"/"+role;
        if(!Banks.ContainsKey(key))return;
        var id=h.Id.ToString();
        if(Jobs.Any(j=>j.Id==id)||Confirm.Any(c=>c.Id==id))return;
        Jobs.Add(new Pending(h,id,key,Time.realtimeSinceStartup+.35f));
    }
    static int RandomIndex(int count)=>System.Security.Cryptography.RandomNumberGenerator.GetInt32(count);
    static AudioClip Get(Row s){
        float now=Time.realtimeSinceStartup;
        if(Cache.TryGetValue(s.Hash,out var c)){
            Cache[s.Hash]=c with {Until=now+60};
            return c.Clip;
        }
        if(Cache.Count>=128){
            var victim=Cache.FirstOrDefault(x=>x.Value.Until<now);
            if(victim.Key==null)return null;
            UnityEngine.Object.Destroy(victim.Value.Clip);
            Cache.Remove(victim.Key);
        }
        int n=checked(s.Frames*s.Channels);
        byte[] data=BanelordVoice.Read(s);
        var samples=new Il2CppStructArray<float>(n);
        Span<float> a=samples.AsSpan();
        for(int i=0;i<n;i++)a[i]=(short)(data[i*2]|data[i*2+1]<<8)/32768f;
        var clip=AudioClip.Create("aia_chaos_"+s.Hash.Substring(0,12),s.Frames,s.Channels,s.Rate,false);
        if(clip==null)throw new InvalidDataException("Create");
        try{
            if(!clip.SetData(samples,0))throw new InvalidDataException("SetData");
            clip.hideFlags=HideFlags.DontUnloadUnusedAsset;
            Cache.Add(s.Hash,new Cached(clip,now+60));
            return clip;
        }catch{UnityEngine.Object.Destroy(clip);throw;}
    }
    static bool Apply(Pending p){
        var h=p.Handle;
        if(Time.realtimeSinceStartup>p.Expiry||h==null||h.Released||h.HasEnded||h.HasFailed||h.Id.ToString()!=p.Id)return true;
        var src=h.AudioSource;
        if(src==null||src.Released||!src.IsPlaying||src.Clip==null)return false;
        if(src.Loop||src.Time>.14f||src.Clip.name.StartsWith("aia_",StringComparison.OrdinalIgnoreCase))return true;
        if(Confirm.Count>=32)return true;
        var group=Banks[p.Key];
        if(!Cycles.TryGetValue(p.Key,out var cycle))
            Cycles.Add(p.Key,cycle=new Rotation(group.Count,RandomIndex(group.Count)));
        var ticket=cycle.Take();
        if(ticket==null)return true;
        bool pending=false;
        try{
            var clip=Get(group[ticket.Index]);
            if(clip==null)return true;
            var check=new Confirmation(h,p.Id,p.Key,clip.Pointer,clip.name,Time.realtimeSinceStartup+.5f,ticket);
            // This interop method unboxes each nullable before calling the game.
            // A null object reference throws. Empty values keep volume and pitch
            // under the host mixer's control.
            var volume=new Il2CppSystem.Nullable<float>();
            var pitch=new Il2CppSystem.Nullable<float>();
            h.SwitchTo(clip,false,0f,volume,pitch);
            Confirm.Add(check);
            pending=true;
            Log("s/"+p.Key,$"requested {p.Key} id={p.Id} clip={clip.name}");
        }finally{
            if(!pending)ticket.Finish(false);
        }
        return true;
    }
    static void CancelUnconfirmed(){
        foreach(var c in Confirm)c.Ticket.Finish(false);
        Confirm.Clear();
        Jobs.Clear();
    }
    internal static void Tick(){
        if(!Ready)return;
        while(Issues.TryDequeue(out var issue))Plugin.Logbook.LogWarning("Chaos audio | "+issue);
        var g=ServiceLocator.GetService<Game>();
        var b=Battle.Instance;
        Active=g!=null&&g.IsBattleRunning&&!g.IsMultiplayerGame&&g.State==GameState.LocalPlaying&&
            b!=null&&!b._isMultiplayerGame&&Time.timeScale>0&&
            (b.ScenarioModes&KingArt.BattleLib.Config.ScenarioModes.Skirmish)!=0;
        if(!Active){
            CancelUnconfirmed();
            if(b==null&&Scope!=null)Clear();
            return;
        }
        int slot=(int)g.LocalPlayerBattleSlotId;
        if(slot<1||slot>8){Active=false;CancelUnconfirmed();return;}
        var s=Scope;
        if(s==null||s.Battle!=b.Pointer||s.Generation!=g.BattleGeneration||s.Slot!=slot){
            Clear();Scope=new Session(b.Pointer,slot,g.BattleGeneration);
        }
        for(int i=Confirm.Count-1;i>=0;i--){
            var c=Confirm[i];
            try{
                var h=c.Handle;
                if(h!=null&&!h.Released&&h.Id.ToString()==c.Id){
                    var a=h.AudioSource;
                    if(a!=null&&!a.Released&&a.IsPlaying&&a.Clip!=null&&a.Clip.Pointer==c.Clip){
                        c.Ticket.Finish(true);
                        Log("aud/"+c.Key+"/"+c.Label,"source-playing "+c.Key+" "+c.Label);
                        Confirm.RemoveAt(i);continue;
                    }
                    if(Time.realtimeSinceStartup<c.Expiry)continue;
                }
                Log("miss/"+c.Key,"no source confirmation "+c.Key);
            }catch(Exception e){Log("verify/"+c.Key,e.Message);}
            c.Ticket.Finish(false);
            Confirm.RemoveAt(i);
        }
        for(int i=Jobs.Count-1;i>=0;i--){
            bool done=true;
            try{done=Apply(Jobs[i]);}
            catch(Exception e){Log("failure/"+Jobs[i].Key,"retained original "+Jobs[i].Key+" "+e);}
            if(done)Jobs.RemoveAt(i);
        }
    }
    static void Clear(){
        Scope=null;Current=null;Context=null;CancelUnconfirmed();Once.Clear();
        foreach(var c in Cache.Values)if(c.Clip!=null)UnityEngine.Object.Destroy(c.Clip);
        Cache.Clear();
    }
    internal static void Stop(){Ready=Active=false;Clear();}
}
