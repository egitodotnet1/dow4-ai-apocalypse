using System;
using System.Collections.Generic;
using Code.Gameplay.Weapons;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Vehicle=Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet;
using Ranged=Code.Gameplay.Weapons.RangedVisualPuppetWeapon;
using NVec=System.Numerics.Vector3;
using NQuat=System.Numerics.Quaternion;
using UObj=UnityEngine.Object;
namespace AIATitans;

internal sealed class Outlet
{
    internal readonly Rig Rig;
    internal readonly Port Port;
    internal readonly Transform Tip, Joint;
    internal readonly Vector3 Rest;
    internal readonly Slot Slot;
    internal readonly int Barrel;
    internal readonly Vector3 Ring;
    internal Ranged Weapon;
    internal Transform Prior;
    internal int LastFlash=-1;
    internal Vector3 Rim => Joint.TransformPoint(Ring);
    internal static Vector3 U(NVec v) => new Vector3(v.X,v.Y,v.Z);
    internal Outlet(Rig r,Slot s,int i,Surfaces parts)
    {
        Rig=r; Slot=s; Barrel=i; Port=s.Ports[i];
        Joint=parts.Pivot(Port.Part);
        Rest=U(Port.Center)-Joint.localPosition;
        var vertices=Array.ConvertAll(Port.Rim,n=>{
            var v=parts.Rim(Port.Part,n);return new NVec(v.x,v.y,v.z);
        });
        Ring=U(Plan.RingCenter(vertices,Port))-Joint.localPosition;
        if(!(Vector3.Distance(Ring,Rest)<.01f))throw new InvalidOperationException("rim check "+Port.Id);
        var go=new GameObject("UAPort TFX outlet "+Port.Id);
        try
        {
            go.layer=Joint.gameObject.layer;
            Tip=go.transform; Tip.SetParent(Joint,false);
            Tip.localPosition=Rest;
            Tip.localRotation=Quaternion.LookRotation(U(Port.Forward));
            if(!(Vector3.Distance(Rim,Tip.position)<.025f))throw new InvalidOperationException("mount check "+Port.Id);
        }
        catch {UObj.Destroy(go);throw;}
    }
    internal string Label=>"unit="+Rig.Unit+" kind="+Rig.Spec.Kind+" slot="+Slot.Number+" port="+Port.Id+" opening="+Port.Opening;
    internal void Restore()
    {
        if(Weapon==null)return;
        try
        {
            var list=Weapon.EffectBones;
            if(list!=null && Barrel<list.Count && list[Barrel]==Tip && Prior!=null) list[Barrel]=Prior;
        }
        catch(Exception e){Plugin.Warn("hold restore "+Label+" "+e.Message);}
        Shows.Detach(this);
        Weapon=null;Prior=null;
    }
}

internal sealed class Rig : IDisposable
{
    readonly Transform hull;
    readonly IntPtr model;
    readonly int entity;
    readonly MeshRenderer renderer;
    readonly Surfaces parts;
    internal readonly ModelSpec Spec;
    internal readonly int Unit;
    readonly Dictionary<int,Outlet[]> slots=new();
    readonly List<Outlet> outlets=new();
    IntPtr map;
    int version=-1;
    float retry;
    float nextView;
    int priorView=-1;
    bool disposed;
    internal bool Visible => !disposed && hull && hull.gameObject.activeInHierarchy && renderer && renderer.enabled && parts.Visible;
    Rig(Vehicle p,Transform h,ModelSpec spec)
    {
        hull=h; model=p.Model.Pointer; Unit=p.UnitEntityId;entity=p.EntityId;
        renderer=h.GetComponent<MeshRenderer>();
        Spec=spec;parts=new Surfaces(h,spec);
    }
    internal static Rig Create(Vehicle p,Transform h,ModelSpec spec)
    {
        var r=new Rig(p,h,spec);
        try
        {
            foreach(var s in spec.Slots)
            {
                var tips=new Outlet[s.Ports.Length];
                for(int i=0;i<tips.Length;i++)
                {
                    tips[i]=new Outlet(r,s,i,r.parts);
                    r.outlets.Add(tips[i]);
                }
                r.slots.Add(s.Number,tips);
            }
            r.Bind(p);
            Plugin.Info($"model unit={r.Unit} kind={spec.Kind} mode={(r.parts.Walking?"walk":"rigid")}");
            return r;
        }
        catch {r.Dispose();throw;}
    }
    internal bool Same(Vehicle p)=> !disposed && hull && p.UnitEntityId==Unit && p.EntityId==entity &&
        p.Model!=null && p.Model.Pointer==model && hull.IsChildOf(p.Model.transform);
    void Unbind()
    {
        foreach(var o in outlets)o.Restore();
        map=IntPtr.Zero;version=-1;
    }
    void Bind(Vehicle p)
    {
        var data=p._weapons?._visualWeapons;
        if(data==null || data.Count==0)
        {
            if(map!=IntPtr.Zero) Unbind();
            return;
        }
        if(map==data.Pointer && version==data._version && Time.unscaledTime<retry)return;
        // Inspect live instances only. WeaponData and combat state remain untouched.
        var all=new Il2CppReferenceArray<VisualPuppetWeapon>(data.Count);
        data.Values.CopyTo(all,0);
        var found=new Dictionary<int,Ranged>();
        for(int k=0;k<all.Length;k++)
        {
            var w=all[k]?.TryCast<Ranged>(); var d=w?.WeaponData;
            var bones=w?.EffectBones;
            if(d==null || bones==null || w.FireControlModule==null)continue;
            var visual=d.VisualRangeWeapon;
            if(visual==null)continue;
            var s=Plan.Match(Spec,d.Id,visual.name,bones.Count);
            if(s==null)
            {
                Plugin.Warn("hold unrecognized binding unit="+Unit+" id="+d.Id+" name="+d.Name+" visual="+visual.name+" bones="+bones.Count);
                continue;
            }
            var tips=slots[s.Number];
            bool valid=visual.GetIl2CppType().Name==(s.Visual=="forge_vw_pd"?"VisualWeaponProjectile":"VisualWeaponBeam");
            for(int i=0;i<tips.Length && valid;i++)
            {
                var b=bones[i];
                valid=b!=null && (b.name==tips[i].Port.Socket ||
                    (b==tips[i].Tip && w.Pointer==tips[i].Weapon?.Pointer));
            }
            if(!valid){Plugin.Warn("hold incompatible socket unit="+Unit+" slot="+s.Number);continue;}
            if(!found.TryAdd(s.Number,w))throw new InvalidOperationException("ambiguous slot "+s.Number);
        }
        if(map!=data.Pointer || version!=data._version) Unbind();
        int bound=0;
        foreach(var pair in slots)
        {
            var group=pair.Value;
            found.TryGetValue(pair.Key,out var w);
            for(int i=0;i<group.Length;i++)
            {
                var o=group[i];
                if(o.Weapon!=null && (o.Weapon.Pointer!=w?.Pointer || w.EffectBones[i]!=o.Tip)) o.Restore();
                if(w==null)continue;
                if(o.Weapon==null)
                {
                    var b=w.EffectBones;
                    if(b[i]==null || b[i].name!=o.Port.Socket)throw new InvalidOperationException("socket changed "+o.Port.Id);
                    o.Prior=b[i];o.Weapon=w;
                    b[i]=o.Tip;
                    if(b[i]!=o.Tip)throw new InvalidOperationException("socket assignment "+o.Port.Id);
                    Shows.Attach(o);
                    Plugin.Info("bind "+o.Label+" socket="+o.Port.Socket+" owner="+w.OwnerEntityId+" model="+(int)w.WeaponId);
                }
                bound++;
            }
        }
        if(bound!=12)Plugin.Warn("hold partial binding unit="+Unit+" sockets="+bound+"/12");
        map=data.Pointer; version=data._version;retry=Time.unscaledTime+(bound==12?2f:.4f);
    }
    static NVec N(Vector3 v)=>new NVec(v.x,v.y,v.z);
    void Aim(SectionSpec part,float dt)
    {
        if(part.Fixed && (parts.Walking || part.Name.StartsWith("front_",StringComparison.Ordinal)))return;
        // One pivot may serve several inherited slots. Follow the newest actual
        // attack on that pivot, ahead of an idle track or a point defence cue.
        Outlet best=null;
        Vector3 target=default;
        int score=-1;
        float stamp=float.NegativeInfinity;
        foreach(var o in outlets)
        {
            if(o.Port.Part!=part.Name || o.Weapon==null)continue;
            var w=o.Weapon;
            var active=w.AttackTarget;
            var t=active??w.AimTarget;
            if(t==null)continue;
            int priority=(active!=null?2:0)+(o.Port.Effect=="native"?0:1);
            float when=w.FireControlModule.LastShotTime;
            if(priority<score || (priority==score && when<=stamp))continue;
            var pos=t.RangedHitPosition;
            if(!Plan.Finite(N(pos)))continue;
            score=priority;stamp=when;best=o;target=pos;
        }
        var joint=parts.Pivot(part.Name);
        NQuat goal=NQuat.Identity;
        if(best!=null)goal=Plan.Aim(best.Port,part.Pivot,N(joint.parent.InverseTransformPoint(target)));
        var old=joint.localRotation;
        var next=Plan.Advance(new NQuat(old.x,old.y,old.z,old.w),goal,dt);
        joint.localRotation=new Quaternion(next.X,next.Y,next.Z,next.W);
    }
    internal void Update(Vehicle p,float dt)
    {
        if(!parts.Sync())throw new InvalidOperationException("source replaced");
        if(!Visible){Shows.Clear(this);return;}
        Bind(p);
        dt=float.IsFinite(dt)?Math.Clamp(dt,0f,.1f):0f;
        foreach(var section in Spec.Sections)Aim(section,dt);
    }
    internal void Draw()
    {
        if(!Visible) Shows.Clear(this);
        else
        {
            Shows.Frame(this);
            if(Time.unscaledTime<nextView)return;
            nextView=Time.unscaledTime+.75f;
            int visible=0;
            foreach(var o in outlets)if(Evidence.InFrame(o.Rim))visible++;
            if(visible==priorView)return;
            priorView=visible;
            Plugin.Info($"view unit={Unit} frame={Time.frameCount} outlets={visible}/12");
        }
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        try{Unbind();}finally{parts.Dispose();}
    }
}

