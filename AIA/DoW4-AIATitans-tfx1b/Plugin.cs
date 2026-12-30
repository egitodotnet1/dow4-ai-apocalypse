using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using Assets.Code.Gameplay.Vehicles;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using BepInEx.Logging;
using HarmonyLib;
using KingArt.Effects;
using KingArt.VFX.Pooling;
using UnityEngine;
using Vehicle=Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet;
namespace AIATitans;

[BepInPlugin(Id,"AIA Titan visual alignment","0.2.0.1")]
[BepInDependency("dow4.modkit")]
[BepInDependency("local.dow4.uaport")]
[BepInIncompatibility("local.aia.banelord.visual")]
[BepInDependency("local.dow4.titanwalk",BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BasePlugin
{
    internal const string Id="local.aia.titans.visual";
    static readonly Dictionary<string,ModelSpec> Verified=new();
    internal static bool IsFile(string file,string expected)
    {
        using var stream=File.OpenRead(file);
        using var sha=SHA256.Create();
        return String.Equals(Convert.ToHexString(sha.ComputeHash(stream)),expected,StringComparison.OrdinalIgnoreCase);
    }
    static ManualLogSource log;
    static readonly Dictionary<IntPtr,Rig> Live=new();
    static readonly Dictionary<IntPtr,float> Next=new();
    static readonly HashSet<string> Said=new();
    static bool on;
    Harmony patches;
    internal static void Info(string line)=>log.LogInfo("aia-titan: "+line);
    internal static void Warn(string line)
    {
        if(Said.Count<150 && Said.Add(line)) log.LogWarning("aia-titan: "+line);
    }

    public override void Load()
    {
        log=Log;
        try
        {
            foreach(var spec in Layout.Models)
            {
                string k=spec.Kind;
                var file=Path.Combine(Paths.PluginPath,"DoW4.ModKit.Packs","AstraMilitarumUA","vehicles","titans",k,k+".mkmesh");
                if(File.Exists(file) && IsFile(file,spec.MeshHash)) Verified.Add(spec.Marker,spec);
                else Warn("hold missing or changed mesh "+k);
            }
            if(Verified.Count==0)throw new InvalidDataException("No supported mesh revision");
            patches=new Harmony(Id);
            Hook(typeof(Vehicle),"UpdateVisibility",typeof(Plugin),null,nameof(Visible));
            Hook(typeof(Vehicle),"UpdateFrame",typeof(Plugin),nameof(BeforeFrame),nameof(AfterFrame));
            foreach(string method in new[]{"Reset","Reassign","Hide","StartDestruction"})
                Hook(typeof(Vehicle),method,typeof(Plugin),nameof(Remove),null);
            Hook(typeof(EffectManager),"StartPersistentAttack",typeof(Shows),null,nameof(Shows.Began));
            Hook(typeof(EffectManager),"HandlePersistentWeaponAttackStarted",typeof(Shows),null,nameof(Shows.Notified));
            Hook(typeof(EffectManager),"UpdatePersistentAttackTarget",typeof(Shows),null,nameof(Shows.Retarget));
            Hook(typeof(EffectManager),"HandleProjectileStarted",typeof(Shows),null,nameof(Shows.Projectile));
            Hook(typeof(EffectManager),"TriggerProjectileWeapon",typeof(Shows),null,nameof(Shows.Flash));
            Hook(typeof(EffectManager),"HandleHitRangedAttack",typeof(Shows),null,nameof(Shows.RangedHit));
            foreach(string method in new[]{"StopPersistentAttack","TryStopPersistentAttack"})
                Hook(typeof(EffectManager),method,typeof(Shows),nameof(Shows.End),null);
            Hook(typeof(EffectManager),"HandlePersistentWeaponAttackStopped",typeof(Shows),nameof(Shows.EndEvent),null);
            Hook(typeof(ShurikenPooledVFX),"ResetEffect",typeof(Shows),nameof(Shows.Reclaim),null);
            Hook(typeof(ShurikenPooledVFX),"Play",typeof(Shows),nameof(Shows.Reclaim),null);
            on=true;
            Info($"loaded TFX1b (CLAUDE: UpdateFrame hook fixed). Verified {Verified.Count} Guard models. Waiting for visible hulls.");
        }
        catch(Exception e)
        {
            on=false;
            Warn("hold inactive "+e.Message);
            patches?.UnpatchSelf();
        }
    }
    void Hook(Type target,string method,Type owner,string prefix,string postfix)
    {
        var m=AccessTools.DeclaredMethod(target,method)??AccessTools.Method(target,method)??throw new MissingMethodException(target.FullName,method);
        HarmonyMethod Fix(string s) => s==null ? null :
            new HarmonyMethod(AccessTools.Method(owner,s)??throw new MissingMethodException(owner.FullName,s))
                {priority=s==prefix?Priority.First:Priority.Last,
                 after=s==nameof(Visible)?new[]{"local.dow4.titanwalk","local.dow4.uaport","dow4.modkit"}:Array.Empty<string>()};
        patches.Patch(m,prefix:Fix(prefix),postfix:Fix(postfix));
    }
    public override bool Unload()
    {
        on=false;
        patches?.UnpatchSelf();
        foreach(var a in Live.Values) a.Dispose();
        Live.Clear(); Next.Clear(); Said.Clear(); Verified.Clear();
        return true;
    }
    static void Forget(IntPtr key)
    {
        Next.Remove(key);
        if(Live.Remove(key,out var a)) a.Dispose();
    }
    static void Remove(Vehicle __instance)
    {
        if(!on || __instance==null)return;
        try{ Forget(__instance.Pointer); }
        catch(Exception e){ Warn("hold detach "+e.Message); }
    }
    static void Visible(Vehicle __instance)
    {
        if(!on || __instance==null)return;
        try
        {
            var key=__instance.Pointer;
            if(Live.TryGetValue(key,out var r))
            {
                if(r.Same(__instance)) return;
                Forget(key);
            }
            float now=Time.unscaledTime;
            if(Next.TryGetValue(key,out var after) && now<after && after-now<12)return;
            if(Next.Count>4096)Next.Clear();
            Next[key]=now+0.65f;
            var root=__instance.Model?.transform;
            if(root==null)return;
            if(!__instance.IsVisible || __instance.DestructionInfo.State!=DestructionState.None)return;
            Transform hull=null;
            foreach(var marker in Verified.Keys){hull=root.Find(marker);if(hull)break;}
            if(!hull && (__instance.Identifier??"").IndexOf("titan",StringComparison.OrdinalIgnoreCase)>=0)
                foreach(var tr in root.GetComponentsInChildren<Transform>(true))
                    if(tr && Verified.ContainsKey(tr.name)){hull=tr;break;}
            if(!hull || !hull.gameObject.activeInHierarchy || !Verified.TryGetValue(hull.name,out var spec))return;
            Next[key]=now+10;
            var rig=Rig.Create(__instance,hull,spec);
            Live.Add(key,rig);
        }
        catch(Exception e){ Warn("hold attach "+e.Message); }
    }
    static void BeforeFrame(Vehicle __instance,float __1) => Frame(__instance,__1,true);
    static void AfterFrame(Vehicle __instance) => Frame(__instance,0,false);
    static void Frame(Vehicle p,float dt,bool before)
    {
        if(!on || p==null || !Live.TryGetValue(p.Pointer,out var r))return;
        try
        {
            if(!r.Same(p)){Forget(p.Pointer);return;}
            if(before) r.Update(p,dt);
            else r.Draw();
        }
        catch(Exception e)
        {
            Warn("hold detach unit="+r.Unit+" "+e.Message);
            try{Forget(p.Pointer);Next[p.Pointer]=Time.unscaledTime+10;}catch(Exception x){Warn("hold cleanup "+x.Message);}
        }
    }
}

