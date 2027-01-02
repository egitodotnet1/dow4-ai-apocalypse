// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Render-side listeners only. Never patch the systems which aim, roll a hit, spend resources or apply damage.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using KingArt.Events;
using KingArt.Effects;
using KingArt.Config;
using Source=KingArt.BattleLib.VisualWeaponSourceId;
using N=System.Numerics.Vector3;
using Abstract=KingArt.VisualWeapon.AbstractVisualWeapon;
using Projectile=KingArt.VisualWeapon.VisualWeaponProjectile;
using Puppet=Code.Gameplay.Weapons.RangedVisualPuppetWeapon;
namespace Demeisen.Chaos;
internal static partial class Ordnance {
    internal static void Attach(Harmony h){
        if(Wargear.Stock==null||!WarpView.PrepareTraces())return;
        foreach(var r in Wargear.Stock.Rounds.Values)if(r.template!="")warm.Enqueue(r);
        void Hook(string name,string method,bool restore=false,bool post=false,Type cls=null){
            var fn=AccessTools.Method(cls??typeof(EffectManager),name)??throw new MissingMethodException(name);
            var cb=new HarmonyMethod(typeof(Ordnance),method);
            h.Patch(fn,prefix:post?null:cb,postfix:post?cb:null,finalizer:restore?new HarmonyMethod(typeof(Ordnance),nameof(Leave)):null);
        }
        Hook("GetWeaponEffect",nameof(Element),post:true);
        try{Hook("TriggerProjectileWeapon",nameof(Travel));}
        catch(Exception e){Plugin.Warn("projectile draw hook",e);}
        Hook("UpdateFrame",nameof(Observe),cls:typeof(Puppet));
        Hook("HandleRangedAttackImpact",nameof(Impact),true);
        Hook("HandleMissedRangeAttackImpact",nameof(MissImpact),true);
        Hook("HandleMeleeAttackImpact",nameof(Touch));
        Hook("UpdatePersistentAttackTarget",nameof(Retarget));
        Hook("HandlePersistentWeaponAttackStopped",nameof(Stop));
        Hook("HandlePersistentWeaponAttackStarted",nameof(Begin),true);
        Hook("HandleChargingAttack",nameof(Charge),true);
        Hook("HandleProjectileStarted",nameof(Started),true);
        Hook("HandleMissedProjectileHitAttack",nameof(MissedHit),true);
        Hook("HandleMissedProjectileMissAttack",nameof(Missed),true);
        Hook("HandleHitRangedAttack",nameof(Hit),true);
        options=true;
        Plugin.Logbook.LogInfo($"Chaos | weapon presentation attached, {Wargear.Stock.Rounds.Count} profiles, {Wargear.Stock.Markers.Count} purchases");
    }
    // A projectile effect is a one-shot burst, often sharing a VFX graph
    // with other shooters. Replace only that burst inside the recognised
    // Chaos launch. Never scale a shared prefab, pooled transform or actor.
    static bool Travel(Projectile __0,Transform __1,Vector3 __2,float __3,float __4,WeaponEffectType __5){
        var frame=current;
        var s=frame?.Shot;
        if(s==null||__5!=WeaponEffectType.Projectile||s.Stream||s.Visual!=null)return true;
        try{
            if(!__0||!frame.Focus||frame.Focus.Pointer!=__0.Pointer||!__1||
                !frame.Muzzle||__1.Pointer!=frame.Muzzle.Pointer||s.From.Ammo!=frame.Ammo||
                !frame.Ammo.UsesProjectileSet||!frame.Ammo.Moving)return true;
            var a=V(__1.position);
            if(!CanDraw(a,s.End)||!Lines.Valid(V(__2)))return true;
            float span=Flight.Transit(__4,__3,N.Distance(a,s.End),frame.Span);
            s.Initial=a;
            Shoot(s,__1,span);
            s.Visual.NativeFlash=true;
            s.NativeImpact=true;
            s.Method="custom";
            if(reported.Count<512&&reported.Add("burst "+frame.Ammo.family))
                Plugin.Logbook.LogInfo(FormattableString.Invariant($"Chaos | burst serial={s.Serial} squad={s.From.Squad} member={s.From.Member} family={frame.Ammo.family} source={frame.Ammo.shot} velocity={__3:F4} delay={__4:F5} transit={s.Visual.Travel:F5} muzzle=host impact=host"));
            return false;
        }catch(Exception e){
            Plugin.Warn("scoped projectile",e);
            if(!s.NativeImpact)s.Visual=null;
            return !s.NativeImpact;
        }
    }
    static bool Launch(object evt,Channel id,int attacker,int target,Transform original,Vector3 fallback,Vector3 point,Abstract visual,float span,bool stream,bool miss,out Frame state){
        state=null;
        if(!options||!Identify(id,attacker,original,visual,out var who,out var port))return true;
        var r=who.Ammo;
        if(r.delivery=="touch")return true;
        float now=Time.time;
        var a=V(port?port.position:original?original.position:fallback);
        var b=V(point);
        if(!Lines.Valid(a)||!Lines.Valid(b))return true;
        var existing=history.Open(id,now);
        if(existing!=null&&existing.From.Model==who.Model&&existing.From.Ammo==r&&existing.Visual!=null&&existing.Visual.Continuous){
            if(!stream&&!miss){
                existing.End=b;existing.Target=target;
                Note("streamTick",existing);
                return false;
            }
            if(stream){existing.Visual.Suppressed=true;existing.Finished=true;}
        }
        var replacement=Compatible(r,visual);
        // Keep the native event and its own muzzle, audio and impact. A
        // nested projectile draw can take over just the travelling geometry.
        // The host omits the projectile burst for an open miss. This event
        // already has an explicit terminal displacement and a duration.
        // Draw it once, leave any later collision to the real impact event.
        bool open=miss&&evt is MissedProjectileMissEvent&&r.UsesProjectileSet&&r.Moving;
        bool native=!open&&replacement&&(!stream||r.Beam)&&(!r.Beam||stream);
        bool custom=!native&&CanDraw(a,b);
        string route=custom?"custom":replacement?"native":"host";
        var s=history.Fire(who,target,Tick(),now,a,b,route,stream,miss,span);
        if(who.Gear.Plan.unit is TraitorEngines.Oracle or SiegeBuffer.Unit)Rig.Casting(who);
        if(custom){
            Shoot(s,port?port:original,span);
            if(open&&replacement){
                s.NativeImpact=true;
                if(reported.Count<512&&reported.Add("open miss "+r.family))
                    Plugin.Logbook.LogInfo(FormattableString.Invariant($"Chaos | open miss serial={s.Serial} id={attacker} owner={id.Owner} family={r.family} span={span:F5} metres={N.Distance(a,b):F4} travel={s.Visual.Travel:F5}"));
            }
        }
        else if(replacement){
            state=Enter(evt,r,visual,replacement,original,port);
            if(!stream&&r.Moving&&r.UsesProjectileSet){
                state.Shot=s;state.Muzzle=port?port:original;state.Span=span;
                return true; // Leave records the actual renderer after the nested event.
            }
        }
        Note(stream?"sustain":miss?"miss":"launch",s);
        return !custom;
    }
    static bool Hit(HitRangedAttackEvent __0,out Frame __state){
        __state=null;
        if(!options||!Arsenal.Ready)return true;
        try{
            var id=Key(__0.WeaponSourceId);
            int owner=__0.OriginEntityId;
            if(!Arsenal.HasOwner(id.Owner)&&!Arsenal.HasOwner(owner))return true;
            var t=__0.Target;var hit=__0.HitInfo;
            if(hit==null&&t==null)return true;
            var position=hit!=null?hit.Position:t.RangedHitPosition;
            return Launch(__0,id,owner,t!=null?t.EntityId:-1,__0.EffectNode,__0.Origin,position,__0.VisualWeapon,0,false,false,out __state);
        }catch(Exception e){Plugin.Warn("attack visual",e);return true;}
    }
    static bool MissVisual(object evt,Transform origin,Vector3 travel,Projectile src,float duration,out Frame state){
        state=null;
        if(!Node(origin,out var id))return true;
        // The miss event contains a displacement. A normalized direction alone has no end position.
        // Leave such an event to the host unless there is a compatible visual assignment.
        if(travel.sqrMagnitude<1.01f){
            if(Identify(id,-1,origin,src,out var who,out var port)){
                var q=Compatible(who.Ammo,src);
                if(q)state=Enter(evt,who.Ammo,src,q,origin,port);
            }
            return true;
        }
        return Launch(evt,id,-1,-1,origin,origin.position,origin.position+travel,src,duration,false,true,out state);
    }
    static bool MissedHit(MissedProjectileHitEvent __0,out Frame __state){
        __state=null;if(!options||!Arsenal.Ready)return true;
        try{return MissVisual(__0,__0.Origin,__0.Trajectory,__0.VisualWeapon,__0.CustomDuration,out __state);}
        catch(Exception e){Plugin.Warn("missed shot landing",e);return true;}
    }
    static bool Missed(MissedProjectileMissEvent __0,out Frame __state){
        __state=null;if(!options||!Arsenal.Ready)return true;
        try{return MissVisual(__0,__0.Origin,__0.Trajectory,__0.VisualWeapon,__0.CustomDuration,out __state);}
        catch(Exception e){Plugin.Warn("missed shot",e);return true;}
    }
    static bool Begin(PersistentWeaponAttackStartedEvent __0,out Frame __state){
        __state=null;if(!options||!Arsenal.Ready)return true;
        try{
            if(!__0.EffectNode)return true;
            return Launch(__0,Key(__0.WeaponSourceId),-1,-1,__0.EffectNode,__0.EffectNode.position,__0.InitialTargetPosition,
                __0.VisualWeapon,__0.PredictedDuration,true,false,out __state);
        }catch(Exception e){Plugin.Warn("weapon start",e);return true;}
    }
    static bool Retarget(Source __0,Vector3 __1){
        if(!options||!Arsenal.Ready)return true;
        try{
            var s=history.Open(Key(__0),Time.time);if(s==null)return true;
            var p=V(__1);
            if(Lines.Valid(p))s.End=p;
            return s.Method!="custom";
        }catch(Exception e){Plugin.Warn("weapon target",e);return true;}
    }
    static bool Stop(PersistentWeaponAttackStoppedEvent __0){
        if(!options||!Arsenal.Ready)return true;
        try{
            var s=history.Open(Key(__0.WeaponSourceId),Time.time);if(s==null)return true;
            s.Finished=true;
            if(s.Visual!=null&&s.Visual.Continuous)s.Visual.Hold=Math.Clamp(Time.time-s.Born+.057f,.07f,s.Visual.Hold+.02f);
            Note("release",s);
            return s.Method!="custom";
        }catch(Exception e){Plugin.Warn("weapon release",e);return true;}
    }
    static void Charge(WeaponChargeStartedEvent __0,out Frame __state){
        __state=null;if(!options||!Arsenal.Ready)return;
        try{
            if(!Node(__0.EffectNode,out var id)||!Identify(id,-1,__0.EffectNode,__0.VisualWeapon,out var z,out var port))return;
            var to=Compatible(z.Ammo,__0.VisualWeapon);
            if(z.Gear.Plan.unit==TraitorEngines.Oracle)Rig.Casting(z,true);
            if(to)__state=Enter(__0,z.Ammo,__0.VisualWeapon,to,__0.EffectNode,port);
        }catch(Exception e){Plugin.Warn("charge assignment",e);}
    }
    static void Started(ProjectileStartedEvent __0,out Frame __state){
        __state=null;if(!options||!Arsenal.Ready)return;
        try{
            if(!Node(__0.Attachment,out var id)||!Identify(id,-1,__0.Attachment,__0.VisualWeapon,out var z,out var port))return;
            var to=Compatible(z.Ammo,__0.VisualWeapon);
            if(to)__state=Enter(__0,z.Ammo,__0.VisualWeapon,to,__0.Attachment,port);
        }catch(Exception e){Plugin.Warn("projectile assignment",e);}
    }


    static bool Land(AttackImpactEvent evt,bool sustained,bool missed,out Frame state){
        state=null;
        var id=Key(evt.WeaponSourceId);
        var p=V(evt.Position);
        int target=evt.EntityId;
        var s=history.Match(id,target,Time.time,p,sustained,missed,out var how);
        if(s==null){
            if(!Identify(id,-1,null,evt.VisualWeapon,out var who,out var port))return true;
            // Target-only events cannot prove an actual launch. Keep them separate in the review.
            s=history.Fire(who,target,Tick(),Time.time,V(port?port.position:evt.Position-evt.Direction),p,"impact-only",false,missed);
            s.Finished=true;
        }
        string mat=evt.Material.ToString();
        Note(missed?"missImpact":"impact",s,how.ToString(),target,evt.Damage,mat,p);
        if(evt.DodgedReason!=AttackDodgedReasonType.None||mat.Contains("Shield",StringComparison.OrdinalIgnoreCase))return true;
        if(s.Visual!=null&&!s.Visual.Continuous){
            // Collision wins if the event arrives before the predicted visual flight time.
            s.Visual.B=p;
            if(s.Visual.Travel>0)s.Visual.Travel=Math.Max(.001f,Time.time-s.Born);
        }
        var r=s.From.Ammo;
        var match=Reference(r);
        if(!match&&Matches(r,evt.VisualWeapon))match=evt.VisualWeapon.TryCast<Projectile>();
        if((s.Method=="custom"&&!s.NativeImpact)||r.template==""||!match||r.family=="PlasmaCannon"){
            Contact(s,p);
            // A bespoke impact can replace the presentation only if no host callback needs to run.
            // This keeps decal ownership, invulnerability saves and shield responses in the game.
            if(evt.Callback==null&&!evt.SupportsDecal&&WarpView.AllowTraces()&&running.Count<288)return false;
        }
        if(match&&evt.VisualWeapon)state=Enter(evt,r,evt.VisualWeapon,match,null,null);
        return true;
    }
    static bool Impact(RangedAttackImpactEvent __0,out Frame __state){
        __state=null;if(!options||!Arsenal.Ready)return true;
        try{return Land(__0,__0.FromPersistentWeapon,false,out __state);}
        catch(Exception e){Plugin.Warn("ranged impact",e);return true;}
    }
    static bool MissImpact(MissedRangeAttackImpactEvent __0,out Frame __state){
        __state=null;if(!options||!Arsenal.Ready)return true;
        try{return Land(__0,false,true,out __state);}
        catch(Exception e){Plugin.Warn("miss impact",e);return true;}
    }
    static void Touch(MeleeAttackImpactEvent __0){
        if(!options||!Arsenal.Ready)return;
        try{
            if(!Identify(Key(__0.WeaponSourceId),-1,null,__0.VisualWeapon,out var who,out var port,true))return;
            if(__0.DodgedReason!=AttackDodgedReasonType.None)return;
            if(WalkerKit.Known(who.Gear.Plan.unit)&&!(__0.Damage>0))return;
            var p=V(__0.Position);
            var s=history.Fire(who,__0.EntityId,Tick(),Time.time,p-V(__0.Direction),p,"contact",false,false);
            if(who.Gear.Plan.unit==TraitorEngines.Oracle)Rig.Casting(who);
            s.Finished=true;Contact(s,p);
            Note("touch",s,"melee",__0.EntityId,__0.Damage,__0.Material.ToString(),p);
        }catch(Exception e){Plugin.Warn("contact effect",e);}
    }
}

