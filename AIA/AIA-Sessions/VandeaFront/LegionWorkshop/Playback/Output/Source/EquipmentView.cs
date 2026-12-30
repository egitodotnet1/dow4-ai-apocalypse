// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object=UnityEngine.Object;
using Puppet=Assets.Code.Gameplay.Puppet.RunAndGunVisualPuppet;
namespace Demeisen.Chaos;

// No edit to a loaded ModKit mesh. Every body with the same filtered triangle list shares
// one immutable clone. Restoring the lease destroys only that instance's child transforms.
internal static class Wargear {
    static MethodInfo load,materials;
    static PropertyInfo mesh;
    static readonly Dictionary<string,Mesh> cutCache=new();
    static readonly Dictionary<string,Library> moves=new();
    static readonly Dictionary<string,(Mesh m,Material[] mats)> guns=new();
    internal static Quartermaster Stock;
    [ThreadStatic] static object scope;
    static void Enter(object __0,out object __state){__state=scope;scope=__0;}
    static void Exit(object __state){scope=__state;}
    internal static int Member(int squad){
        if(scope is Puppet rifle&&rifle.UnitEntityId==squad)return rifle.EntityId;
        if(scope is Assets.Code.Gameplay.Puppet.ReactionVisualPuppet reaction&&reaction.UnitEntityId==squad)return reaction.EntityId;
        if(scope is Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet vehicle&&vehicle.UnitEntityId==squad)return vehicle.EntityId;
        return -1;
    }
    internal static void Register(Harmony h){
        var frames=AccessTools.TypeByName("DoW4.ModKit.Visuals.InfantryMeshes");
        foreach(string method in new[]{"RifleFrame","ReactionFrame","UpdateVehicleBody"}){
            try{
                var fn=AccessTools.Method(frames,method);
                if(fn!=null)h.Patch(fn,prefix:new HarmonyMethod(typeof(Wargear),nameof(Enter)),finalizer:new HarmonyMethod(typeof(Wargear),nameof(Exit)));
            }catch(Exception e){Plugin.Warn("member registration "+method,e);}
        }
    }
    public static void Load(Dictionary<string,Recipe> bodies){
        var t=AccessTools.TypeByName("DoW4.ModKit.Visuals.MkMesh")??throw new TypeLoadException("MkMesh");
        load=AccessTools.Method(t,"Get")??throw new MissingMethodException("MkMesh.Get");
        materials=AccessTools.Method(t,"MaterialsFor")??throw new MissingMethodException("MkMesh.MaterialsFor");
        mesh=AccessTools.Property(t,"Mesh")??throw new MissingMemberException("MkMesh.Mesh");
        using var data=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Plugin.Pack,"aia-research-costs.json")));
        var hash=data.RootElement.GetProperty("chaos_equipment").GetString();
        Stock=new Quartermaster(Path.Combine(Plugin.Dir,"Arms"),bodies,hash);
        Plugin.Logbook.LogInfo($"Chaos | {Stock.Looks.Count} equipment presets, {Stock.Markers.Count} weapon choices, {Stock.Followers.Count} additional members, {Stock.Rounds.Count} projectile families");
    }
    public static Mesh Cut(Mesh source,string file){
        if(file=="")return source;
        if(cutCache.TryGetValue(file,out var cached)&&cached)return cached;
        using var f=File.OpenRead(Stock.FileFor(file));using var r=new BinaryReader(f);
        if(new string(r.ReadChars(8))!="AIAcut01")throw new InvalidDataException("weapon mask");
        int n=r.ReadInt32(),parts=r.ReadInt32(),mods=r.ReadInt32();
        if(n!=source.vertexCount||parts!=source.subMeshCount||mods<1||mods>parts)throw new InvalidDataException("weapon body");
        var clone=Object.Instantiate(source);
        try{
            var touched=new bool[parts];var bounds=source.bounds;
            for(int j=0;j<mods;j++){
                int slot=r.ReadInt32(),count=r.ReadInt32();
                if(slot<0||slot>=parts||touched[slot]||count<0||count%3!=0||count>=source.GetIndexCount(slot))throw new InvalidDataException("weapon triangles");
                touched[slot]=true;
                int[] subset=new int[count];
                for(int i=0;i<count;i++){
                    subset[i]=r.ReadInt32();
                    if((uint)subset[i]>=(uint)n)throw new InvalidDataException("weapon indices");
                }
                clone.SetTriangles(new Il2CppStructArray<int>(subset),slot,false);
                if(clone.GetIndexCount(slot)!=count)throw new InvalidDataException("weapon cut rejected");
            }
            if(f.Position!=f.Length)throw new InvalidDataException("extra weapon data");
            clone.bounds=bounds;clone.name="Chaos "+Path.GetFileName(file);clone.hideFlags=HideFlags.HideAndDontSave;
            cutCache[file]=clone;return clone;
        }catch{Object.Destroy(clone);throw;}
    }
    internal static (Mesh,Material[]) Part(string name){
        if(guns.TryGetValue(name,out var p)&&p.m&&p.mats.All(m=>m))return p;
        var handle=load.Invoke(null,new object[]{Stock.FileFor(name)});
        Mesh m=mesh.GetValue(handle) as Mesh;
        var set=(Material[])materials.Invoke(handle,new object[]{null,null,null});
        if(!m||set==null||m.subMeshCount!=set.Length||set.Any(a=>!a))throw new InvalidDataException("incomplete weapon materials "+name);
        return guns[name]=(m,set);
    }
    internal static Library Motion(Equipment kit,int[] actual){
        if(!moves.TryGetValue(kit.motion,out var lib))moves[kit.motion]=lib=Library.Load(Stock.FileFor(kit.motion));
        if(lib.Parent.Length!=kit.joints||lib.Parent.Length<actual.Length||!actual.SequenceEqual(lib.Parent.Take(actual.Length)))throw new InvalidDataException("weapon skeleton");
        return lib;
    }
}
internal sealed partial class Carrier {
    public readonly int Owner,Serial;
    public readonly string Unit;
    public int Member=-1;
    public readonly int NativeMember=-1;
    public readonly SkinnedMeshRenderer Skin;
    readonly Transform[] body;
    readonly Mesh original;
    readonly Transform root;
    readonly Recipe recipe;
    public string Body=>recipe.Key;
    readonly Uniform<Material> uniform;
    string failedSurface;
    readonly Library bank;
    public Mesh Current;
    public Player Alternative;
    public Loadout Active;
    Transform[] extra=Array.Empty<Transform>(),sockets=Array.Empty<Transform>();
    readonly List<GameObject> spawned=new();
    readonly List<MeshRenderer> renderers=new();
    bool visible,present=true;
    internal void Present(bool keep){
        if(present==keep)return;
        present=keep;if(!keep){twin?.Clear();rite?.Clear();}
        Show();
    }
    BladeGlow edge;
    string rejected;
    internal void LightEdge(Lines g,float time){
        if(rite!=null){DrawRite(g,time);return;}
            if(twin!=null){DrawCut(g,time);return;}
        if(edge==null)return;
        if(!Alive||!Visible||renderers.Count==0||!renderers[0]||!renderers[0].enabled){
            edge.Break();return;
        }
        var weapon=Active.Fit;
        var t=body[weapon.carry.socket];
        if(!t){edge.Break();return;}
        var a=t.localToWorldMatrix;
        for(int i=0;i<edge.Points.Length;i++){
            var p=a.MultiplyPoint3x4(V(weapon.edge[i]));
            edge.Points[i]=new System.Numerics.Vector3(p.x,p.y,p.z);
        }
        float size=a.MultiplyVector(Vector3.up).magnitude;
        float weight=Alternative!=null&&Alternative.Current==ActionId.Strike?Alternative.Weight:0f;
        edge.Render(g,time,weight,size);
    }
    public Vector3 Origin=>root?root.position:Skin.transform.position;
    public bool Alive=>Skin&&root&&Current&&Skin.sharedMesh==Current;
    public bool Visible=>Skin&&Skin.enabled&&!Skin.forceRenderingOff&&Skin.gameObject.activeInHierarchy;
    public Carrier(int owner,int serial,string unit,SkinnedMeshRenderer skin,Mesh mesh,Transform anchor,Transform[] bones,Recipe d,Library lib){
        Owner=owner;Serial=serial;Unit=unit;Skin=skin;original=Current=mesh;root=anchor;body=bones;recipe=d;bank=lib;
        if(unit=="unit_dae_horblu"&&d.Key=="blue")
            uniform=new Uniform<Material>(()=>Skin.sharedMaterials.ToArray(),
                a=>Skin.sharedMaterials=new Il2CppReferenceArray<Material>(a),
                HorrorMaterials.Lookup,m=>m,
                // The interop array may wrap the same native materials anew on every read.
                (a,b)=>a&&b&&(a.Pointer==b.Pointer||a.GetInstanceID()==b.GetInstanceID()));
        try{
            NativeMember=Member=Wargear.Member(owner);
        }catch(Exception e){Plugin.Warn("member lookup",e);}
    }
    static Vector3 V(float[] a)=>new Vector3(a[0],a[1],a[2]);
    static Quaternion Q(float[] a)=>new Quaternion(a[0],a[1],a[2],a[3]);
    public void Show(){
        if(renderers.Count==0)return;
        bool v=present&&Visible;
        if(v==visible)return;
        visible=v;
        foreach(var r in renderers)if(r)r.enabled=v;
    }
    public void PoseParts(Pose[] data){
        for(int j=0;j<extra.Length;j++){
            ref var p=ref data[body.Length+j];
            extra[j].SetLocalPositionAndRotation(new Vector3(p.P.X,p.P.Y,p.P.Z),new Quaternion(p.Q.X,p.Q.Y,p.Q.Z,p.Q.W));
        }
    }
    public Transform Port(string id,int barrel){
        int i=Active?.NozzleFor(id,barrel)??-1;
        return (uint)i<(uint)sockets.Length?sockets[i]:null;
    }
    internal bool Wearing(Loadout expected)=>Active==expected&&Alive&&
        (expected.Recruit==null||NativeMember>0&&NativeMember==Member)&&
        (uniform==null||uniform.Matches(expected.Recruit?.surface??""));
    public void Equip(Loadout next){
        if(next.Fit==null||!Alive||next.Fit.kit==rejected||recipe.Key!=next.Fit.body)return;
        if(uniform!=null){
            string surface=next.Recruit?.surface??"";
            if(failedSurface==surface&&!uniform.Matches(surface))return;
            try{uniform.Set(surface);failedSurface=null;}
            catch(Exception e){
                failedSurface=surface;
                Plugin.Warn("additional member "+surface+" member="+Member,e);
                return;
            }
        }
        if(Active!=null&&Active.Fit==next.Fit){Active=next;return;}
        var kit=next.Fit;
        var stage=new List<GameObject>();var parts=new List<MeshRenderer>();
        try{
            var nextMesh=Wargear.Cut(original,kit.cut);
            var lib=kit.motion!=""?Wargear.Motion(kit,bank.Parent):null;
            Player player=lib==null?null:new Player(lib,unchecked(Serial*101+Owner),recipe,kit.folding);
            var append=new Transform[kit.joints-body.Length];
            Transform Joint(int i)=>i<0?root:i<body.Length?body[i]:append[i-body.Length];
            Transform New(string name,Transform parent){
                var go=new GameObject(name);stage.Add(go);
                go.layer=Skin.gameObject.layer;
                var t=go.transform;t.SetParent(parent,false);return t;
            }
            for(int i=0;i<append.Length;i++)append[i]=New("CF_Hinge"+i,Joint(lib.Parent[body.Length+i]));
            foreach(var p in kit.parts){
                var (mesh,set)=Wargear.Part(p.file);
                var t=New("CF_"+Path.GetFileName(Path.GetDirectoryName(p.file)),Joint(p.joint));
                t.SetLocalPositionAndRotation(V(p.at),Q(p.q));t.localScale=V(p.size);
                var go=t.gameObject;go.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=go.AddComponent<MeshRenderer>();renderer.enabled=false;
                renderer.sharedMaterials=new Il2CppReferenceArray<Material>(set);renderer.receiveShadows=Skin.receiveShadows;
                renderer.shadowCastingMode=Skin.shadowCastingMode;renderer.renderingLayerMask=Skin.renderingLayerMask;
                parts.Add(renderer);
            }
            var mouths=new Transform[kit.muzzles.Length];
            for(int i=0;i<mouths.Length;i++){
                var n=kit.muzzles[i];var t=New("CF_Port"+i,Joint(n.joint));
                t.SetLocalPositionAndRotation(V(n.at),Quaternion.LookRotation(V(n.direction)));
                mouths[i]=t;
            }
            var glow=kit.edge==null?null:new BladeGlow(kit);
            if(Skin.sharedMesh!=nextMesh)Skin.sharedMesh=nextMesh;
            if(Skin.sharedMesh!=nextMesh)throw new InvalidDataException("renderer refused wargear");
            Clear();
            Current=nextMesh;Alternative=player;extra=append;sockets=mouths;Active=next;
            edge=glow;
            if(kit.kit=="lw_fulgrim.base"&&Body=="lw_fulgrim"&&body.Length==127&&edge==null)twin=new TwinCut();
            if(kit.kit=="lw_crowned.base"&&Body=="lw_crowned"&&body.Length==88&&edge==null)rite=new StaffRite();
            if(edge!=null||twin!=null||rite!=null)Ordnance.Edges.Add(this);
            spawned.AddRange(stage);renderers.AddRange(parts);visible=false;
            if(append.Length>0)PoseParts(player.Output);
            Show();
        }catch(Exception e){
            foreach(var g in stage)if(g){g.SetActive(false);Object.Destroy(g);}
            rejected=kit.kit;
            if(Skin&&Current&&Skin.sharedMesh!=Current)Skin.sharedMesh=Current;
            Plugin.Warn("equipment "+kit.kit,e);
        }
    }
    void Clear(){
        if(edge!=null||twin!=null||rite!=null){Ordnance.Edges.Remove(this);edge=null;twin=null;rite=null;}
        foreach(var g in spawned)if(g){g.SetActive(false);Object.Destroy(g);}
        spawned.Clear();renderers.Clear();
    }
    public void Release(){
        Arsenal.Remove(this);
        Clear();Active=null;Alternative=null;
        if(Alive)uniform?.Release();
    }
}
