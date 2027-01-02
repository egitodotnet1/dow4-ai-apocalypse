// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Companion to the matching Chaos pack. Uses only accepted Chaos infantry skin leases.
// Armature hierarchy and meshes live on the explicitly modded renderer, never a donor asset.
using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;
using Battle=KingArt.BattleLib.Battle;
using US=KingArt.BattleLib.Entities.Control.UnitStateType;
namespace Demeisen.Chaos;
[BepInPlugin(Id,"AI Apocalypse • Chaos Undivided","1.0.23.1")]
[BepInDependency("dow4.modkit", BepInDependency.DependencyFlags.HardDependency)]
[BepInDependency("local.dow4.uaport", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin:BasePlugin {
    public const string Id="demeisen.aia.chaos";
    internal static ManualLogSource Logbook;
    internal static string Dir,Pack;
    internal static readonly HashSet<string> Notices=new();
    internal static void Warn(string key,Exception e){
        if(Notices.Add(key))Logbook.LogWarning("Chaos "+key+" | "+e.GetBaseException().Message);
    }
    public override void Load(){
        Logbook=Log;
        Dir=Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        if(string.IsNullOrEmpty(Dir))Dir=Path.Combine(Paths.PluginPath,"AIA.Chaos");
        Pack=Path.Combine(Paths.PluginPath,"DoW4.ModKit.Packs","ChaosDaemonsUA");
        try{
            var recipes=Catalog.Read(Dir,Pack);
            try{SkinAdmission.Start();}catch(Exception e){Warn("sharing skipped",e);}
            ClassInjector.RegisterTypeInIl2Cpp<ChaosView>();
            var host=new GameObject("Demeisen Chaos");
            Object.DontDestroyOnLoad(host);host.hideFlags=HideFlags.HideAndDontSave;
            host.AddComponent<ChaosView>();
            var harmony=new Harmony(Id);
            try{Checkout.Attach(harmony);}catch(Exception e){Warn("checkout inactive",e);}
            try{PriceLabels.Attach(harmony);}catch(Exception e){Warn("fractional labels inactive",e);}
            try{Aftermath.Attach(harmony);}catch(Exception e){Warn("result card inactive",e);}
            try{SiegeClock.Attach(harmony);}catch(Exception e){Warn("cannon timing disabled",e);}
            try{WalkerRegistration.Attach(harmony);}catch(Exception e){Warn("walker configuration unavailable",e);}
            try{Firepower.Attach(harmony);}catch(Exception e){Warn("per-weapon factors disabled",e);}
            try{WarpView.Attach(harmony);}
            catch(Exception e){Warn("cinematic effects disabled, using pack effects",e);}
            try{Sound.Registration.Attach(harmony,Path.Combine(Dir,"Audio"));}
            catch(Exception e){Warn("voice bank inactive, host retained",e);}
            try{Lords.Attach(harmony);}
            catch(Exception e){Warn("shared command slot inactive",e);}
            try{March.Attach(harmony,recipes);}
            catch(Exception e){Warn("movement factors inactive",e);}
            try{Wargear.Load(recipes);Wargear.Register(harmony);Arsenal.Attach(harmony);}catch(Exception e){Warn("war gear disabled",e);}
            try{if(Wargear.Stock!=null)Fortress.Attach(harmony);}catch(Exception e){Warn("structure protection inactive",e);}
            try{SharedWard.Attach(harmony);}catch(Exception e){Warn("overlapping protections inactive",e);}
            try{GrowthPrices.Attach(harmony);}catch(Exception e){Warn("GrowthPrices unavailable",e);}
            try{PayloadCaps.Attach(harmony);}catch(Exception e){Warn("PayloadCaps unavailable",e);}
            try{RelicSource.Attach(harmony);}catch(Exception e){Warn("relic time adapter unavailable",e);}
            try{RankSession.Attach(harmony);}catch(Exception e){Warn("RankSession unavailable",e);}
            try{Invocations.Attach(harmony);}catch(Exception e){Warn("caster abilities inactive",e);}
            try{HideDriver.Attach(harmony);}catch(Exception e){Warn("Angron hide inactive",e);}
            try{Ordnance.Attach(harmony);}catch(Exception e){Warn("weapon visuals inactive",e);}
            try{Rig.Attach(harmony,recipes);}
            catch(Exception e){Warn("animation disabled, using pack meshes",e);}
            Log.LogInfo("Chaos | Legion roster "+PlateBank.Sheet.Count+" integrated in faction 6");
            Log.LogInfo("Chaos | catalog accepted for "+recipes.Count+" unit types");
        }catch(Exception e){Warn("companions inactive",e);}
    }
}
public sealed class ChaosView:MonoBehaviour {
    public ChaosView(IntPtr p):base(p){}
    void Update(){
        RankSession.Tick();
        try{Arsenal.Tick();}catch(Exception e){Plugin.Warn("upgrades",e);}
        try{WarpView.Tick();}catch(Exception e){Plugin.Warn("effect step",e);}
        try{Sound.Audio.Tick();}catch(Exception e){Sound.Audio.Stop();Plugin.Warn("audio host",e);}
    }
    void OnDestroy(){RankSession.Stop();Sound.Audio.Stop();Ordnance.Reset();Aftermath.Reset();Rig.CloseLegion();}
    void LateUpdate(){
        Aftermath.Draw();
        try{Rig.Draw();}catch(Exception e){Plugin.Warn("render step",e);}
        try{Ordnance.Draw();}catch(Exception e){WarpView.DisableTraces(e);}
    }
}
internal static class Rig {
    static Dictionary<string,Recipe> units;
    static FieldInfo rule,unitName,owner,renderer,animator,skinNames;
    static ConstructorInfo create;
    static MethodInfo populate;
    static readonly List<Body> active=new();
    static readonly Dictionary<object,Body> byLease=new();
    static readonly Dictionary<string,Asset> models=new();
    static readonly HashSet<string> failed=new(),reported=new();
    static int counter;
    static FieldInfo Field(Type type,string name)=>AccessTools.Field(type,name)??throw new MissingFieldException(type.FullName,name);
    static MethodInfo Method(Type type,string name)=>AccessTools.Method(type,name)??throw new MissingMethodException(type.FullName,name);
    internal static void Attach(Harmony h, Dictionary<string,Recipe> recipes){
        var lease=AccessTools.TypeByName("DoW4.ModKit.Visuals.InfantrySkinLease");
        var file=AccessTools.TypeByName("DoW4.ModKit.Visuals.SkinFile");
        if(lease==null||file==null)throw new MissingMemberException("skin interface");
        rule=Field(lease,"Rule");unitName=Field(rule.FieldType,"Unit");
        owner=Field(lease,"Owner");renderer=Field(lease,"explicitSkin");animator=Field(lease,"animator");
        create=AccessTools.Constructor(file,new[]{typeof(string)})??throw new MissingMethodException("SkinFile");
        populate=Method(file,"Populate");skinNames=Field(file,"Names");
        units=recipes;
        var accepted=Method(lease,"RouteB");var restore=Method(lease,"Restore");
        h.Patch(restore,prefix:new HarmonyMethod(typeof(Rig),nameof(Removing)));
        h.Patch(accepted,postfix:new HarmonyMethod(typeof(Rig),nameof(Accepted)));
        Plugin.Logbook.LogInfo("Chaos | native skeletal playback attached");
    }
    static void Removing(object __instance){
        try{
            if(byLease.TryGetValue(__instance,out var body)){
                byLease.Remove(__instance);active.Remove(body);body.Release(true);
            }
        }catch(Exception e){Plugin.Warn("lease cleanup",e);}
    }
    static void Accepted(object __instance){
        string id=null;
        Body body=null;
        try{
            if(byLease.ContainsKey(__instance))return;
            id=unitName.GetValue(rule.GetValue(__instance)) as string;
            if(id==null||!units.TryGetValue(id,out var d)||failed.Contains(d.Key))return;
            var smr=renderer.GetValue(__instance) as SkinnedMeshRenderer;
            // The Shadow Fiend has a third surface for the ivory tusks. Its
            // four recruitable Horror types use the two-surface Horror avatar.
            if(id=="unit_dae_horblu"&&d.Key=="shadow"&&smr&&smr.sharedMesh&&smr.sharedMesh.subMeshCount==2){
                if(!units.TryGetValue("unit_dae_blue_horror",out d)||d.Key!="blue"||failed.Contains(d.Key))return;
            }
            int count=PlateBank.Lease(d,id);
            if(!smr||!smr.sharedMesh||smr.sharedMesh.subMeshCount!=count||smr.sharedMaterials.Length!=count)
                throw new InvalidDataException("material layout");
            if(!models.TryGetValue(d.Key,out var asset)||!asset.Mesh){
                try{models[d.Key]=asset=new Asset(d);}
                catch{failed.Add(d.Key);throw;}
            }
            int uid=(int)owner.GetValue(__instance);
            body=new Body(__instance,id,uid,smr,asset,++counter);
            body.Build(animator.GetValue(__instance) as Animator);
            active.Add(body);byLease.Add(__instance,body);
            if(reported.Add(id))Plugin.Logbook.LogInfo($"Chaos | animated {id} owner={uid} donor={d.Key} joints={d.Bones} materials={d.Slots}");
        }catch(Exception e){
            if(body!=null){active.Remove(body);body.Release(true);}
            Plugin.Warn("fallback "+id,e);
        }
    }
    internal static void Casting(Shooter who,bool charging=false){
        if(who.Model<=0||who.Member<0||who.Gear?.Plan?.unit is not (TraitorEngines.Oracle or SiegeBuffer.Unit))return;
        for(int i=active.Count-1;i>=0;i--)if(active[i].Cast(who,charging))return;
    }
    internal static void CloseLegion(){
        for(int i=active.Count-1;i>=0;i--){
            var b=active[i];
            if(b.Model.Plate==null)continue;
            byLease.Remove(b.Lease);active.RemoveAt(i);b.Release(true);
        }
        foreach(var item in new List<KeyValuePair<string,Asset>>(models)){
            if(item.Value.Plate==null)continue;
            models.Remove(item.Key);
            item.Value.Detail?.Unload();
            if(item.Value.Mesh)Object.Destroy(item.Value.Mesh);
        }
        LegionMetal.Stop();
    }
    internal static void Draw(){
        LegionLens.Begin(false);
        if(active.Count==0)return;
        float dt=Time.deltaTime;
        if(!(dt>0))return;
        var cam=Camera.main;
        LegionLens.Begin(cam!=null);
        Vector3 eye=cam?cam.transform.position:Vector3.zero;
        for(int i=active.Count-1;i>=0;i--){
            var b=active[i];
            bool restore=false;
            try{if(b.Step(dt,eye))continue;}
            catch(Exception e){Plugin.Warn("motion "+b.Model.D.Key,e);restore=true;}
            byLease.Remove(b.Lease);active.RemoveAt(i);b.Release(restore);
        }
    }
    sealed class Asset {
        internal readonly Recipe D;
        internal readonly Library Lib;
        internal readonly LegionMetal Plate;
        internal readonly OracleDetail Detail;
        internal readonly Mesh Mesh;
        internal readonly Bounds Bounds;
        public Asset(Recipe d){
            D=d;d.Verify(Plugin.Dir);
            Lib=Library.Load(d.PathOf(Plugin.Dir,".pose"));
            var file=create.Invoke(new object[]{d.PathOf(Plugin.Dir,".mkskin")});
            var names=(string[])skinNames.GetValue(file);
            if(names.Length!=d.Bones||Lib.Parent.Length!=d.Bones)throw new InvalidDataException("skeleton count");
            for(int i=0;i<names.Length;i++)if(names[i]!="AIA_"+i)throw new InvalidDataException("palette order");
            Bearing.Cover(d,out var min,out var max);var mid=(min+max)*.5f;var span=(max-min)*1.18f;
            Bounds=new Bounds(new Vector3(mid.X,mid.Y,mid.Z),new Vector3(span.X+.55f,span.Y+.55f,span.Z+.55f));
            Mesh=new Mesh();
            try{
                populate.Invoke(file,new object[]{Mesh});
                if(Mesh.subMeshCount!=d.Slots)throw new InvalidDataException("submeshes");
                Mesh.name="AIA Chaos "+d.Key;Mesh.bounds=Bounds;
                Mesh.hideFlags=HideFlags.HideAndDontSave;
                Plate=LegionMetal.Get(d,Mesh);
                if(d.Key=="lw_oracle")try{Detail=new OracleDetail(Mesh,Lib);}
                catch(Exception e){Plugin.Warn("Oracle extra take unavailable",e);}
            }catch{Object.Destroy(Mesh);throw;}
        }
    }
    sealed class Body {
        internal readonly object Lease;
        internal readonly Asset Model;
        readonly int uid;
        readonly string code;
        Carrier weapon;
        readonly SkinnedMeshRenderer skin;
        readonly Mesh oldMesh;
        readonly Il2CppReferenceArray<Material> oldFinish;
        readonly Transform oldRoot;
        readonly Il2CppReferenceArray<Transform> oldBones;
        readonly Bounds oldBounds;
        readonly Player player;
        readonly Transform[] bones;
        readonly Pose[] submitted;
        readonly LegionLens snow;
        readonly EyesOnBody face;
        internal bool Cast(Shooter who,bool charging){
            if(phase!=who.Model||weapon==null||weapon.Member!=who.Member||weapon.Owner!=who.Squad)return false;
            if(weapon.Current&&weapon.Skin&&weapon.Active==who.Gear){
                player.Arms?.Signal(who.Ammo.family,charging);
                player.Battery?.Signal(who.Ammo.family,charging);
            }
            return true;
        }
        bool posed;
        float lastSize=1f;
        readonly int phase;
        Transform anchor,mirror;
        bool replaced;
        Vector3 previous,forward;
        float time,speed,untilCheck;
        ActionId intent;
        internal Body(object lease,string code,int id,SkinnedMeshRenderer smr,Asset a,int seed){
            this.code=code;Lease=lease;uid=id;skin=smr;Model=a;phase=seed;
            if(a.Plate!=null)oldFinish=smr.sharedMaterials;
            oldMesh=smr.sharedMesh;oldRoot=smr.rootBone;oldBones=smr.bones;oldBounds=smr.localBounds;
            player=new Player(a.Lib,unchecked(seed*101+uid),a.D);
            if(a.Detail!=null){
                face=new EyesOnBody(a.Detail);
                player.Arms=new OracleArms(a.Lib,a.Detail.Extra);
            }
            submitted=new Pose[a.D.Bones];
            if(a.Plate!=null&&uid>=0)snow=new LegionLens(a.D);
            bones=new Transform[a.D.Bones];
        }
        internal void Build(Animator source){
            var d=Model.D;
            if(d.MirrorScale>0&&source){
                foreach(var t in source.GetComponentsInChildren<Transform>(true)){
                    if(t&&t.name=="root_JNT"){mirror=t;break;}
                }
            }
            anchor=new GameObject("CF_"+d.Key).transform;
            // The explicit renderer is a child of the stock LOD mesh. Some
            // LODs use rotated mesh coordinates (the Intercessor is prone in
            // those coordinates). Place our world-up skeleton on the actor's
            // animation transform. The stock mesh retains the ModKit lease.
            var frame=source?source.transform:skin.transform;
            for(int i=0;i<4&&frame.parent&&frame.up.y<.55f;i++)frame=frame.parent;
            anchor.SetParent(frame,false);
            previous=anchor.position;forward=anchor.forward;
            for(int i=0;i<bones.Length;i++){
                int p=Model.Lib.Parent[i];
                Transform t=new GameObject("CF_J"+i).transform;
                t.SetParent(p<0?anchor:bones[p],false);bones[i]=t;
            }
            SyncSize();Apply();
            var bindings=new Il2CppReferenceArray<Transform>(bones);
            replaced=true;
            skin.bones=bindings;
            skin.rootBone=anchor;
            skin.sharedMesh=Model.Mesh;
            skin.localBounds=Model.Bounds;
            Model.Plate?.Apply(skin);
            if(skin.sharedMesh!=Model.Mesh||skin.bones.Length!=d.Bones||skin.rootBone!=anchor)
                throw new InvalidDataException("renderer refused skeleton");
            if(Wargear.Stock!=null&&Wargear.Stock.Plans.ContainsKey(code)&&uid>=0){
                weapon=new Carrier(uid,phase,code,skin,Model.Mesh,anchor,bones,d,Model.Lib);
                Arsenal.Add(weapon);
            }
        }
        void SyncSize(){
            if(mirror){
                float size=mirror.localScale.x;
                if(size>.05f&&size<12f){
                    size*=Model.D.MirrorScale;
                    if(MathF.Abs(size-lastSize)>.00001f){
                        lastSize=size;anchor.localScale=new Vector3(size,size,size);
                    }
                }
            }
        }
        void Apply(bool allowed=false,float distance=0,Vector3 at=default,Vector3 size=default){
            var q=(weapon?.Alternative??player).Output;
            weapon?.Active?.Fit?.carry?.Bend(q,Model.Lib.Parent);
            if(allowed&&snow!=null)
                q=snow.Place(q,Model.Lib.Parent,skin,anchor,at,size,distance,weapon?.Active?.Fit?.kit);
            weapon?.PoseParts(q);
            for(int i=0;i<bones.Length;i++){
                ref readonly var t=ref q[i];
                ref var prev=ref submitted[i];
                bool redraw=!posed||prev.P!=t.P||prev.Q!=t.Q;
                if(redraw)bones[i].SetLocalPositionAndRotation(new Vector3(t.P.X,t.P.Y,t.P.Z),new Quaternion(t.Q.X,t.Q.Y,t.Q.Z,t.Q.W));
                if(Model.Lib.Scaled&&(!posed||prev.S!=t.S))bones[i].localScale=new Vector3(t.S.X,t.S.Y,t.S.Z);
                prev=t;
            }
            posed=true;
        }
        ActionId Intent(){
            try{
                var ai=Battle.BehaviourSystem;
                if(ai==null||uid<0)return ActionId.Idle;
                if(!ai.TryGetCurrentCombatState(uid,out US state))return ActionId.Idle;
                if(state==US.CombatMelee||state==US.MoveAndMelee)return ActionId.Strike;
                if(state==US.CombatRanged||state==US.MoveAndRanged)return ActionId.Fire;
            }catch(Exception e){Plugin.Warn("combat state",e);}
            return ActionId.Idle;
        }
        internal bool Step(float dt,Vector3 eye){
            if(!skin||!anchor||!Model.Mesh||skin.sharedMesh!=(weapon?.Current??Model.Mesh))return false;
            weapon?.Show();
            time+=dt;
            if(!skin.isVisible&&time<.25f)return true;
            var point=anchor.position;
            float sq=(point-eye).sqrMagnitude;
            float interval=sq<1156f?1f/60f:sq<8100f?1f/30f:1f/15f;
            if(time+.0005f<interval)return true;
            var delta=point-previous;previous=point;
            float velocity=Mathf.Sqrt(delta.x*delta.x+delta.z*delta.z)/time;
            // Ignore teleports on placement and visibility changes.
            bool teleport=velocity>68f,continuous=!teleport;
            if(teleport)velocity=0;
            float metres=0f,yaw=0f,strafe=0f;
            var driving=weapon?.Alternative??player;
            if(Model.Lib.Drives.Length!=0||player.Coil!=null||player.Low!=null||driving.TracksGround){
                var next=anchor.forward;
                if(!teleport){
                    var middle=(next+forward).normalized;
                    metres=delta.x*middle.x+delta.z*middle.z;
                    strafe=delta.x*middle.z-delta.z*middle.x;
                    yaw=MathF.Atan2(forward.z*next.x-forward.x*next.z,forward.x*next.x+forward.z*next.z);
                    if(Math.Abs(yaw)>1.14f){driving.ResetSteps();continuous=false;yaw=0;player.Coil?.Reset();player.Low?.Reset();}
                }
                if(teleport){driving.ResetSteps();player.Coil?.Reset();player.Low?.Reset();}
                forward=next;
            }
            speed+=(velocity-speed)*Mathf.Clamp01(time*8);
            untilCheck-=time;
            if(untilCheck<=0f){intent=Intent();untilCheck=.107f+.006f*(phase%5);}
            SyncSize();
            var size=anchor.lossyScale;
            (weapon?.Alternative??player).StepWorld(time,speed,metres,yaw,Player.Scale(size.x,size.z),intent,strafe);
            time=0;Apply(!teleport,sq,point,size);
            weapon?.SubmitEdge(weapon.Alternative??player,continuous,sq,size.y);
            face?.Update(skin,Model.Mesh,weapon,player,sq);
            return true;
        }
        internal void Release(bool restore){
            try{weapon?.Release();}catch(Exception e){Plugin.Warn("weapon release",e);}
            try{
                if(restore&&replaced&&skin&&oldMesh){
                    skin.sharedMesh=oldMesh;skin.bones=oldBones;skin.rootBone=oldRoot;skin.localBounds=oldBounds;
                }
            }catch(Exception e){Plugin.Warn("mesh restore",e);}
            try{
                if(skin&&oldFinish!=null&&replaced&&(restore||Model.Plate.Ours(skin)))skin.sharedMaterials=oldFinish;
            }catch(Exception e){Plugin.Warn("material restore",e);}
            try{if(anchor)Object.Destroy(anchor.gameObject);}
            catch(Exception e){Plugin.Warn("armature cleanup",e);}
        }
    }
}
