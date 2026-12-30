using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.Effects;
using KingArt.Events;
using KingArt.VFX.Pooling;
using UnityEngine;

namespace AIATitans;

// Observe only real visual starts. Keep the native attack, hit, audio, target
// and stop lifecycles. Never write the game's shared weapon definitions.
internal static class Shows
{
    const float MaxSeparation=.05f;
    readonly record struct Key(IntPtr Manager,int Owner,int Model,int Barrel);
    static Key Id(EffectManager m,VisualWeaponSourceId a)=>new(m.Pointer,a.OwnerEntityId,(int)a.WeaponId,a.BarrelIndex);
    static readonly Dictionary<IntPtr,Outlet> Bound=new();
    static readonly Dictionary<Key,Shot> Live=new();
    static readonly Dictionary<IntPtr,Key> Leases=new();
    static readonly List<Key> Remove=new();
    internal static void Attach(Outlet o)=>Bound.Add(o.Tip.Pointer,o);
    internal static void Detach(Outlet o)
    {
        if(o.Tip is not null) Bound.Remove(o.Tip.Pointer);
        Clear(o.Rig);
    }
    internal static void Clear(Rig r)
    {
        if(Live.Count==0)return;
        Remove.Clear();
        foreach(var kv in Live)if(kv.Value.O.Rig==r)Remove.Add(kv.Key);
        foreach(var id in Remove)Release(id);
    }

    sealed class Shot : IDisposable
    {
        internal Outlet O;
        internal Stroke Draw;
        internal Vector3 Target;
        internal float Birth,Duration,MaxGap;
        internal int Count,InView;
        internal IntPtr Main,Wrapper;
        internal readonly Dictionary<IntPtr,List<Renderer>> Owned=new();
        internal void Mute(AbstractPooledParticleEffect pooled,Key key)
        {
            if(!pooled)return;
            var fx=pooled.TryCast<ShurikenPooledVFX>();
            if(!fx || !fx.gameObject.activeInHierarchy)throw new InvalidOperationException("unavailable effect instance");
            var ptr=fx.Pointer;
            if(Leases.ContainsKey(ptr))throw new InvalidOperationException("effect already active");
            var renderers=fx.GetComponentsInChildren<Renderer>(true);
            if(renderers.Length==0)throw new InvalidOperationException("effect renderer unavailable");
            // Acquire only the pooled instance. A pool restart relinquishes the
            // lease before this effect can be shown on another unit.
            Leases.Add(ptr,key);
            var muted=new List<Renderer>();
            Owned.Add(ptr,muted);
            foreach(var r in renderers)
            {
                if(!r || r.forceRenderingOff)continue;
                muted.Add(r);
                r.forceRenderingOff=true;
            }
        }
        internal void Return(IntPtr ptr)
        {
            if(!Owned.Remove(ptr,out var muted))return;
            Leases.Remove(ptr);
            foreach(var r in muted)try{if(r)r.forceRenderingOff=false;}catch(Exception e){Plugin.Warn("fallback release "+e.Message);}
        }
        public void Dispose()
        {
            foreach(var ptr in new List<IntPtr>(Owned.Keys))Return(ptr);
            try{Draw?.Dispose();}catch(Exception e){Plugin.Warn("fallback dispose "+e.Message);}
            if(Count>0)Plugin.Info(FormattableString.Invariant($"end {O.Label} samples={Count} inView={InView} maxGap={MaxGap:F5} frame={Time.frameCount}"));
        }
    }
    static void Release(Key key)
    {
        if(Live.Remove(key,out var shot))shot.Dispose();
    }
    internal static void Reclaim(ShurikenPooledVFX __instance)
    {
        if(Leases.Count==0 || __instance==null || !Leases.TryGetValue(__instance.Pointer,out var key))return;
        if(!Live.TryGetValue(key,out var s))return;
        // A muzzle flash may be pooled long before the round finishes flying.
        if(s.Main==__instance.Pointer)Release(key);
        else s.Return(__instance.Pointer);
    }
    internal static void End(EffectManager __instance,VisualWeaponSourceId __0)
    {
        if(Live.Count!=0 && __instance!=null)Release(Id(__instance,__0));
    }
    internal static void EndEvent(EffectManager __instance,PersistentWeaponAttackStoppedEvent __0)
    {
        if(Live.Count==0)return;
        try{End(__instance,__0.WeaponSourceId);}catch(Exception e){Plugin.Warn("fallback stop "+e.Message);}
    }
    internal static void Retarget(EffectManager __instance,VisualWeaponSourceId __0,Vector3 __1)
    {
        if(Live.Count!=0 && __instance!=null && Live.TryGetValue(Id(__instance,__0),out var s) &&
            float.IsFinite(__1.sqrMagnitude))s.Target=__1;
    }
    internal static void Began(EffectManager __instance,VisualWeaponSourceId __0,Transform __1,Vector3 __2,float __4)
    {
        if(Bound.Count==0)return;
        try{Start(__instance,__0,__1,__2,__4);}
        catch(Exception e){Plugin.Warn("fallback beam start "+e.Message);}
    }
    internal static void Notified(EffectManager __instance,PersistentWeaponAttackStartedEvent __0)
    {
        if(Bound.Count==0)return;
        try{Start(__instance,__0.WeaponSourceId,__0.EffectNode,__0.InitialTargetPosition,__0.PredictedDuration);}
        catch(Exception e){Plugin.Warn("fallback beam event "+e.Message);}
    }
    static void Start(EffectManager m,VisualWeaponSourceId source,Transform origin,Vector3 end,float duration)
    {
        if(m==null || !origin || !Bound.TryGetValue(origin.Pointer,out var o) || !o.Rig.Visible || o.Port.Effect=="native")return;
        var key=Id(m,source);
        if(source.OwnerEntityId!=o.Weapon.OwnerEntityId || source.WeaponId!=o.Weapon.WeaponId || source.BarrelIndex!=o.Barrel)
        {
            Plugin.Warn("fallback mismatched source "+o.Label);
            return;
        }
        var effects=m._persistentWeaponAttackEffects;
        if(effects==null || !effects.TryGetValue(source,out var wrapper) || wrapper==null ||
           !wrapper.ShouldVisualize || !wrapper._mainEffect)
        {
            Plugin.Warn("fallback no displayed native beam "+o.Label);
            return;
        }
        if(Live.TryGetValue(key,out var current))
        {
            if(current.Wrapper==wrapper.Pointer && current.Main==wrapper._mainEffect.Pointer)return;
            Release(key);
        }
        
        float baseline=o.Slot.Number<4?2.5f:1.5f;
        float span=duration>.03f && float.IsFinite(duration)?MathF.Min(duration,6f):baseline;
        var shot=new Shot {O=o,Target=end,Birth=Time.time,Duration=span,Main=wrapper._mainEffect.Pointer,Wrapper=wrapper.Pointer};
        try
        {
            shot.Draw=new Stroke(o.Port.Effect,origin,end,span);
            float gap=Vector3.Distance(o.Rim,shot.Draw.Start);
            if(!(gap<=MaxSeparation))throw new InvalidOperationException("unseated effect "+o.Label);
            shot.MaxGap=gap;
            shot.Mute(wrapper._mainEffect,key);
            if(wrapper._muzzleEffect && wrapper._muzzleEffect.Pointer!=shot.Main)
                shot.Mute(wrapper._muzzleEffect,key);
            Live.Add(key,shot);
            bool seen=Evidence.InFrame(o.Rim,out var coords);
            shot.Count=1;shot.InView=seen?1:0;
            float angle=Vector3.Angle(origin.forward,end-origin.position);
            Plugin.Info(FormattableString.Invariant($"fire {o.Label} gap={gap:F5} effect={o.Port.Effect} frame={Time.frameCount} angle={angle:F1} view={coords}"));
        }
        catch
        {
            Live.Remove(key);
            shot.Dispose();
            throw;
        }
    }

    // Point defence can be visual hitscan even with a projectile renderer.
    // Different events may describe the same origin in the same frame.
    internal static void Flash(Transform __1)
    {
        if(Bound.Count==0)return;
        try{ Observe(__1,"effect-node",null); }
        catch(Exception e){Plugin.Warn("fallback trigger "+e.Message);}
    }
    internal static void RangedHit(HitRangedAttackEvent __0)
    {
        if(Bound.Count==0)return;
        try{Observe(__0.EffectNode,"hit-node",null);}
        catch(Exception e){Plugin.Warn("fallback hit "+e.Message);}
    }
    internal static void Projectile(ProjectileStartedEvent __0)
    {
        if(Bound.Count==0)return;
        try{Observe(__0.Attachment,"projectile-event",__0.StartPosition);}
        catch(Exception e){Plugin.Warn("fallback projectile "+e.Message);}
    }
    static void Observe(Transform attachment,string kind,Vector3? start)
    {
        if(!attachment || !Bound.TryGetValue(attachment.Pointer,out var o) || o.Port.Effect!="native" || !o.Rig.Visible)return;
        var gap=Vector3.Distance(o.Rim,start??attachment.position);
        if(!(gap<=MaxSeparation))Plugin.Warn("hold projectile event displaced "+o.Label);
        int frame=Time.frameCount;
        if(o.LastFlash==frame && !start.HasValue)return;
        string category=o.LastFlash==frame?"sample":"fire";
        o.LastFlash=frame;
        Evidence.InFrame(o.Rim,out var coords);
        Plugin.Info(FormattableString.Invariant($"{category} {o.Label} gap={gap:F5} effect={kind} frame={frame} view={coords}"));
    }
    internal static void Frame(Rig r)
    {
        if(Live.Count==0)return;
        Remove.Clear();
        foreach(var kv in Live)
        {
            var s=kv.Value;var o=s.O;
            if(o.Rig!=r)continue;
            try
            {
                float age=Time.time-s.Birth;
                if(age<0 || age>s.Duration+.075f || !o.Tip)
                {
                    Remove.Add(kv.Key);
                    continue;
                }
                s.Draw.Step(age,s.Target);
                if(!Stroke.IsRay(o.Port.Effect))continue;
                float gap=Vector3.Distance(s.Draw.Start,o.Rim);
                s.Count++;
                if(Evidence.InFrame(o.Rim))s.InView++;
                s.MaxGap=MathF.Max(s.MaxGap,gap);
                if(!(gap<=MaxSeparation))throw new InvalidOperationException("beam gap "+gap);
            }
            catch(Exception e)
            {
                Plugin.Warn("fallback draw "+o.Label+" "+e.Message);
                Remove.Add(kv.Key);
            }
        }
        foreach(var key in Remove) Release(key);
    }
}

