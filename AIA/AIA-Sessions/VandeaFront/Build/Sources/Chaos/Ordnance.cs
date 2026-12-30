// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Addressable assignments are resolved here. No changes to an archetype, WeaponData or a puppet controller.
using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using Il2CppInterop.Runtime;
using KingArt.VisualWeapon;
using KingArt.Config;
using KingArt.Effects;
using KingArt.Events;
using Source=KingArt.BattleLib.VisualWeaponSourceId;
using Battle=KingArt.BattleLib.Battle;
using Puppet=Code.Gameplay.Weapons.RangedVisualPuppetWeapon;
using Abstract=KingArt.VisualWeapon.AbstractVisualWeapon;
using Projectile=KingArt.VisualWeapon.VisualWeaponProjectile;
using N=System.Numerics.Vector3;
namespace Demeisen.Chaos;
internal static partial class Ordnance {
    static readonly Dictionary<string,AsyncOperationHandle<Projectile>> loading=new();
    static readonly Dictionary<string,Projectile> types=new();
    static readonly Dictionary<string,AssetReferenceGameObject> refs=new();
    static readonly HashSet<string> tried=new(),reported=new();
    static readonly Queue<Round> warm=new();
    static bool options;
    static void Request(Round ammo,bool useGuid=false){
        if(ammo==null||ammo.template==""||types.ContainsKey(ammo.template)||loading.ContainsKey(ammo.template))return;
        string key=useGuid?ammo.template_guid:ammo.template;
        if(!tried.Add(key))return;
        try{
            var op=Addressables.LoadAssetAsync<Projectile>(new Il2CppSystem.Object(IL2CPP.ManagedStringToIl2Cpp(key)));
            loading[ammo.template]=op;
        }catch(Exception e){Plugin.Warn("weapon preload "+key,e);}
    }
    static Projectile Reference(Round r){
        if(!options||r==null||r.template=="")return null;
        if(types.TryGetValue(r.template,out var v)&&v)return v;
        if(!loading.TryGetValue(r.template,out var op)){Request(r);return null;}
        if(!op.IsDone)return null;
        loading.Remove(r.template);
        if(op.Status==AsyncOperationStatus.Succeeded&&op.Result){
            v=op.Result;
            if(v.WeaponId==r.weapon_id&&Beam(v)==r.Beam){
                types[r.template]=v;
                Plugin.Logbook.LogInfo($"Chaos | native shot {r.template} id={v.WeaponId} type={r.stock_type}");
                return v;
            }
            if(reported.Add("mismatch"+r.template))Plugin.Logbook.LogWarning("Chaos | unexpected native shot "+r.template+" -> "+v.WeaponId);
        }
        Request(r,true);return null;
    }
    static void Resolve(){
        if(!options)return;
        if(warm.Count>0)Request(warm.Dequeue());
        if(loading.Count==0)return;
        foreach(var r in Wargear.Stock.Rounds.Values)if(loading.ContainsKey(r.template))Reference(r);
    }
    static bool Beam(Abstract a)=>a&&a.TryCast<VisualWeaponBeam>()!=null;
    static bool Matches(Round r,Abstract a)=>a&&r.template!=""&&a.WeaponId==r.weapon_id&&r.Beam==Beam(a);
    static Projectile Compatible(Round ammo,Abstract src){
        if(!src||ammo.template==""||src.TryCast<Projectile>()==null||Beam(src)!=ammo.Beam)return null;
        return Matches(ammo,src)?src.TryCast<Projectile>():Reference(ammo);
    }
    sealed class Frame {
        internal Frame Parent;
        internal Salvo Shot;
        internal Transform Muzzle;
        internal float Span;
        internal Round Ammo;
        internal Transform Before;
        internal Abstract Original;
        internal Abstract Focus;
        internal Vector3 Source;
        internal object Event;
        internal bool Moved;
        internal void Restore(){
            if(Event is HitRangedAttackEvent h){
                h.VisualWeapon=Original;
                if(Moved){h.EffectNode=Before;h.Origin=Source;}
            }else if(Event is PersistentWeaponAttackStartedEvent p){
                p.VisualWeapon=Original;if(Moved)p.EffectNode=Before;
            }else if(Event is MissedProjectileHitEvent a){
                a._VisualWeapon_k__BackingField=Original.TryCast<Projectile>();
                if(Moved)a._Origin_k__BackingField=Before;
            }else if(Event is MissedProjectileMissEvent b){
                b._VisualWeapon_k__BackingField=Original.TryCast<Projectile>();
                if(Moved)b._Origin_k__BackingField=Before;
            }else if(Event is ProjectileStartedEvent c){
                c.VisualWeapon=Original.TryCast<Projectile>();
                if(Moved){c.Attachment=Before;c.StartPosition=Source;}
            }else if(Event is WeaponChargeStartedEvent d){
                d.VisualWeapon=Original.TryCast<Projectile>();if(Moved)d.EffectNode=Before;
            }else if(Event is AttackImpactEvent i)i._VisualWeapon_k__BackingField=Original;
        }
    }
    [ThreadStatic] static Frame current;
    static Frame Enter(object evt,Round r,Abstract from,Projectile to,Transform src,Transform port){
        var s=new Frame{Parent=current,Event=evt,Ammo=r,Original=from,Focus=to,Before=src,Moved=port&&port!=src};
        current=s;
        try{
            if(evt is HitRangedAttackEvent h){
                s.Source=h.Origin;
                h.VisualWeapon=to;if(s.Moved){h.EffectNode=port;h.Origin=port.position;}
            }else if(evt is PersistentWeaponAttackStartedEvent p){
                p.VisualWeapon=to;if(s.Moved)p.EffectNode=port;
            }else if(evt is MissedProjectileHitEvent a){
                a._VisualWeapon_k__BackingField=to;
                if(s.Moved)a._Origin_k__BackingField=port;
            }else if(evt is MissedProjectileMissEvent b){
                b._VisualWeapon_k__BackingField=to;
                if(s.Moved)b._Origin_k__BackingField=port;
            }else if(evt is ProjectileStartedEvent c){
                s.Source=c.StartPosition;
                c.VisualWeapon=to;if(s.Moved){c.Attachment=port;c.StartPosition=port.position;}
            }else if(evt is WeaponChargeStartedEvent d){
                d.VisualWeapon=to;if(s.Moved)d.EffectNode=port;
            }else if(evt is AttackImpactEvent i)i._VisualWeapon_k__BackingField=to;
            return s;
        }catch{Leave(s);throw;}
    }
    static void Leave(Frame __state){
        if(__state==null)return;
        current=__state.Parent;
        try{__state.Restore();}catch(Exception e){Plugin.Warn("visual event restore",e);}
        if(__state.Shot!=null){
            var s=__state.Shot;
            Note(s.Miss?"miss":"launch",s);
        }
    }
    static void Element(Abstract __0,WeaponEffectType __1,ref AssetReferenceGameObject __result){
        // Only a get inside this specific visual event may use one of the donor overrides.
        if(current==null||!__0||!current.Focus||__0.Pointer!=current.Focus.Pointer)return;
        try{
            var r=current.Ammo;
            string id=__1 switch {
                WeaponEffectType.Projectile=>r.shot_guid,
                WeaponEffectType.MuzzleFlash=>r.flash_guid,
                WeaponEffectType.Charging=>r.warmup_guid,_=>null};
            if(string.IsNullOrEmpty(id))return;
            if(__result!=null&&__result.AssetGUID==id)return;
            if(!refs.TryGetValue(id,out var a))refs[id]=a=new AssetReferenceGameObject(id);
            __result=a;
            if(reported.Add("native "+r.family+" "+__1))Plugin.Logbook.LogInfo($"Chaos | {r.family} {__1} {id}");
        }catch(Exception e){Plugin.Warn("shot assignment",e);}
    }
    static N V(Vector3 p)=>new(p.x,p.y,p.z);
    static Vector3 U(N p)=>new(p.X,p.Y,p.Z);
    static Channel Key(Source src)=>new(Arsenal.Generation,src.OwnerEntityId,(int)src.WeaponId,src.BarrelIndex);
    static int Tick(){var b=Battle.Instance;return b==null?-1:b.CurrentTick;}
    readonly record struct Known(Channel Id,int Seen);
    static readonly Dictionary<IntPtr,Known> nodes=new();
    static void Observe(Puppet __instance,int __0){
        if(!Arsenal.Ready||!Arsenal.HasOwner(__0))return;
        try{
            if(__instance==null)return;
            var bones=__instance.EffectBones;
            if(bones==null)return;
            int count=Math.Min(bones.Count,64);
            var weapon=(int)__instance.WeaponId;
            int now=Time.frameCount;
            if(nodes.Count>8192)nodes.Clear();
            for(int i=0;i<count;i++){
                var bone=bones[i];
                if(bone)nodes[bone.Pointer]=new Known(new Channel(Arsenal.Generation,__0,weapon,i),now);
            }
        }catch(Exception e){Plugin.Warn("weapon origins",e);}
    }
    static bool Node(Transform t,out Channel id){
        id=default;
        if(!Arsenal.Ready||!t||!nodes.TryGetValue(t.Pointer,out var match)||Time.frameCount-match.Seen>12||match.Id.Round!=Arsenal.Generation)return false;
        id=match.Id;return true;
    }
    static bool Identify(Channel id,int attacker,Transform node,Abstract visual,out Shooter shot,out Transform port,bool touch=false){
        shot=null;port=null;
        if(!Arsenal.Ready||!visual||(!Arsenal.HasOwner(id.Owner)&&!Arsenal.HasOwner(attacker)))return false;
        // A named source may briefly lack a renderer. Never borrow a nearby
        // squadmate's muzzle or paid gun. Leave that event to the native view.
        int source=id.Owner>0?id.Owner:attacker;
        Carrier c=touch?Arsenal.Swing(source,id.Weapon):Arsenal.Find(source,node);
        var assignment=c?.Active??Arsenal.Site(source);
        if(assignment==null||c!=null&&(!c.Visible||!c.Alive))return false;
        string name=visual.WeaponId??"";
        if(string.IsNullOrEmpty(name))name=visual.name??"";
        WalkerMount mounted=null;
        if(WalkerKit.Known(assignment.Plan.unit)){
            mounted=Arsenal.Mounted(c,id.Weapon,touch);
            if(mounted==null||mounted.Unit!=assignment.Plan.unit)return false;
        }else if(touch&&!assignment.Touch)return false;
        string key=mounted!=null?(touch?mounted.Contact:
            mounted.FamilyFor(assignment.Missile,assignment.Twin,assignment.Desecration)):
            touch?"Touch":assignment.Select(name);
        if(string.IsNullOrEmpty(key)||!Wargear.Stock.Rounds.TryGetValue(key,out var r))return false;
        r=Wargear.Stock.Display(assignment,r);
        int barrel=mounted!=null?mounted.Index(id.Barrel):assignment.Feed(key,id.Barrel,name);
        port=touch?null:c?.Port(key,barrel);
        if(mounted!=null&&!touch&&!port)return false;
        shot=new Shooter(id,c?.Owner??id.Owner,c?.Member??-1,c?.Serial??-1,assignment,r,port?assignment.NozzleFor(key,barrel):-1,name);
        return true;
    }
}

