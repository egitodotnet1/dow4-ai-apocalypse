using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.Dow.Pool;
using Princeps.Field;
using UnityEngine;
using Troop=KingArt.BattleLib.Entities.Unit;
using Stage=Assets.Code.Gameplay.RunAndGunSystem;

namespace Princeps.Ground;

// Ask only the current native model for its own highest mesh. Never change the project quality,
// visibility, memory pool, LOD cap, texture file or roster. Release back to the current RTS level.
internal sealed partial class Control
{
    readonly record struct Near(int Squad,int Person,long Instance,long Controller,float Distance,float Rank,bool Glass);
    readonly Dictionary<int,Near> sharper=new();
    sealed class Sample
    {
        internal SkinnedMeshRenderer Body;
        internal int Frames,Improved,Longest,Streak;
        internal float Began,After;
        internal int Captures,Fine,Resets,Delivered,GlassFrames,ClearFrames,TopFrames;
        internal int Native,Last=-1;
    }
    readonly Dictionary<int,Sample> observing=new();
    static bool Sharper(SkinnedMeshRenderer body)
    {
        if(!body || !body.sharedMesh) return false;
        return body.sharedMesh.name is "main_LOD0" or "main_LOD1" or "main_LOD2" or "main_LOD3";
    }
    internal void InspectSharpness(bool finished=false,Runner eye=null)
    {
        if(!Record.Inspect || observing.Count==0) return;
        foreach(var entry in observing)
        {
            var s=entry.Value;
            var surface=s.Body;
            if(!surface || !surface.enabled || surface.forceRenderingOff || !surface.gameObject.activeInHierarchy || !surface.sharedMesh) continue;
            if(finished)
            {
                s.Captures++;
                if(Sharper(surface)) s.Fine++;
                if(eye!=null && sharper.TryGetValue(entry.Key,out var aimed) && aimed.Glass &&
                   Princeps.Field.Detail.InGlass(eye.View,surface.bounds.center.N()-System.Numerics.Vector3.UnitY*1.10f,true))
                {
                    s.GlassFrames++;
                    if(Sharper(surface))s.ClearFrames++;
                    if(surface.sharedMesh.name=="main_LOD0")s.TopFrames++;
                    int count=surface.sharedMesh.vertexCount;
                    if(count!=s.Last)
                    {
                        Record.Event("glassDetail",FormattableString.Invariant(
                            $"squad={aimed.Squad} member={aimed.Person} distance={aimed.Distance:0.00} fov={eye.View.Fov:0.00} stock={s.Native} actual={count} part={surface.sharedMesh.name} frame={Time.frameCount}"));
                        s.Last=count;
                    }
                }
                continue;
            }
            s.Frames++;
            if(Sharper(surface))
            {
                s.Improved++;s.Streak++;
                s.Longest=Math.Max(s.Longest,s.Streak);
            }
            else s.Streak=0;
        }
    }

    // The simulation may reset a model to its normal quality before LateUpdate.
    // Keep the small visible set near the eye on native mesh requests only.
    // No shared mesh replacement or duplicate character. Yield on expensive frames.
    internal void DressVisible(Runner player)
    {
        if(!CloseModels || trouble || sharper.Count==0 || Battle.Instance?.Pointer!=battle.Pointer) return;
        try
        {
            var system=Battle.PuppetSystem?.TryCast<Stage>();
            var sight=game.BattleView.EntitySystemActor;
            if(system==null || sight==null) return;
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            float maxRange=Princeps.Field.Detail.Range(player.View.Fov)+3;
            int calls=0;
            foreach(var n in nearby)
            {
                if(calls>=limit || System.Diagnostics.Stopwatch.GetTimestamp()-started>
                    System.Diagnostics.Stopwatch.Frequency*13/10000) break;
                if(!sharper.ContainsKey(n.Person) || !observing.TryGetValue(n.Person,out var s) ||
                   n.Person==member && n.Squad==Id && !player.View.Shoulder || Time.unscaledTime<s.After ||
                   !s.Body || !s.Body.enabled || s.Body.forceRenderingOff || !s.Body.gameObject.activeInHierarchy ||
                   !s.Body.sharedMesh || Sharper(s.Body)) continue;
                if(s.Body.sharedMesh.name is not ("main_LOD4" or "main_LOD5") ||
                   !sight.TryGetActor(n.Squad,out var current) || current==null || current.InFogOfWar ||
                   !current.Visible || !sight.IsVisible(n.Squad) || !SameModel(system,n,out var model) ||
                   !Permitted(model,n.Glass && Princeps.Field.Detail.InGlass(player.View,model.transform.position.N(),true)) ||
                   !s.Body.transform.IsChildOf(model.transform) ||
                   Vector3.SqrMagnitude(model.transform.position-player.View.Position.U())>maxRange*maxRange) continue;
                var lod=model._modelLODController;
                if(lod._lodQuality!=LODQuality.Setting) continue;
                calls++;s.Resets++;
                lod.UpdateLOD((byte)VisibilityLOD.Highest,LODQuality.High);
                if(!Sharper(s.Body)) s.After=Time.unscaledTime+.58f;
                else s.Delivered++;
            }
        }
        catch(Exception e)
        {
            trouble=true;
            Record.Fault("update visual detail",e);
            ReleaseModels();
        }
    }
    readonly List<Near> nearby=new(32);
    readonly List<int> release=new(12);
    float detailAt;
    bool trouble;
    internal bool CloseModels=true;
    const int limit=10;
    const int glassLimit=4;
    // A zoomed rifle should request the same skin as standing beside that soldier.
    // Require both native caps, existing visibility, a live mesh and the original controller.
    static bool Permitted(ModelInstance model,bool glass)
    {
        if(model.LODCap!=VisibilityLOD.Highest || model._modelLODController==null ||
            model._modelLODController.LODCap!=(byte)VisibilityLOD.Highest)return false;
        return model.LODLevel==VisibilityLOD.Highest ||
               glass && model.LODLevel is (VisibilityLOD.Low or VisibilityLOD.Medium or VisibilityLOD.High);
    }
    static bool SameModel(Stage system,Near n,out ModelInstance model)
    {
        model=null;
        if(system==null || !system._entityIdToVisualPuppet.TryGetValue(n.Person,out var puppet) || puppet==null ||
           puppet.EntityId!=n.Person || puppet.UnitEntityId!=n.Squad) return false;
        var m=puppet._model;
        if(m==null || m.Pointer.ToInt64()!=n.Instance || m._modelLODController==null ||
           m._modelLODController.Pointer.ToInt64()!=n.Controller || !m.transform) return false;
        model=m;return true;
    }
    void RestoreModel(Stage system,Near saved)
    {
        bool applied=false,matched=false;
        try
        {
            if(SameModel(system,saved,out var model))
            {
                matched=true;
                if(model._modelLODController._lodQuality is LODQuality.High or LODQuality.Ignore)
                {
                    model._modelLODController.UpdateLOD((byte)model.LODLevel,LODQuality.Setting);
                    applied=model._modelLODController._lodQuality==LODQuality.Setting;
                }
                else applied=true;
            }
            if(observing.Remove(saved.Person,out var s) && Record.Inspect)
                Record.Event("detailDuration",$"squad={saved.Squad} id={saved.Person} total={s.Frames} sharper={s.Improved} longest={s.Longest} span={Time.unscaledTime-s.Began:0.000} attempts={s.Resets} obtained={s.Delivered} captures={s.Captures} fine={s.Fine} glass={s.GlassFrames} focused={s.ClearFrames} top={s.TopFrames}");
            if(Record.Inspect) Record.Event("releaseDetail",$"unit={saved.Squad} member={saved.Person} matched={matched} restored={applied}");
        }
        catch(Exception e) { Record.Fault("release visible model",e); }
    }
    internal void ReleaseModels()
    {
        if(sharper.Count==0) return;
        try
        {
            var current=Battle.PuppetSystem?.TryCast<Stage>();
            foreach(var pair in sharper) RestoreModel(current,pair.Value);
        }
        catch(Exception e) { Record.Fault("restore close detail",e); }
        finally { sharper.Clear();observing.Clear(); }
    }
    internal void Detail(Runner player,bool high)
    {
        if(high!=CloseModels)
        {
            CloseModels=high;
            Tell(high?"Close models    High":"Close models    Match settings",1.7f);
            if(!high) ReleaseModels();
        }
        if(!high || trouble || Time.unscaledTime<detailAt || Battle.Instance?.Pointer!=battle.Pointer) return;
        detailAt=Time.unscaledTime+.34f;
        try
        {
            var system=Battle.PuppetSystem?.TryCast<Stage>();
            var world=game.BattleView.EntitySystemActor;
            if(system==null || world==null) return;
            var factory=RuntimeModelLODController.ModelLODFactory?.Value;
            if(factory==null || factory.ResolveLODIndex(4,LODQuality.High)>=factory.ResolveLODIndex(4,LODQuality.Setting)) return;
            var ids=game.BattleView.UnitSystemActor.GetAllUnitEntityIDs();
            var eye=player.View.Position.U();
            float aspect=Math.Clamp(Screen.width/(float)Math.Max(1,Screen.height),.5f,4);
            float scan=Princeps.Field.Detail.Range(player.View.Fov)+10;
            nearby.Clear();
            for(int i=0;i<ids.Count && nearby.Count<80;i++)
            {
                int id=ids[i];
                if(!world.TryGetActor(id,out var entry) || entry==null || !entry.Visible || entry.InFogOfWar ||
                   !world.IsVisible(id) || !Battle.UnitSystem.TryGetUnit(id,out Troop current) || current==null ||
                   !current.IsActive || current.IsMarkedForDelayedDeath || current.HasVehicleMember() ||
                   current.MemberCount<1 || Vector3.SqrMagnitude(WorldPos(current.Position)-eye)>scan*scan) continue;
                for(int j=0;j<Math.Min(current.MemberCount,40);j++)
                {
                    int body=current.GetMemberEntityId(j);
                    if(id==Id && body==member && !player.View.Shoulder) continue;
                    if(body<0 || !system._entityIdToVisualPuppet.TryGetValue(body,out var puppet) || puppet==null ||
                       puppet.UnitEntityId!=id || puppet.EntityId!=body) continue;
                    var at=puppet.Position;
                    float gap=Vector3.Distance(at,eye);
                    if(!Princeps.Field.Detail.TryRank(player.View,at.N(),aspect,sharper.ContainsKey(body),out var rank))continue;
                    var m=puppet._model;
                    bool glass=Princeps.Field.Detail.InGlass(player.View,at.N(),sharper.ContainsKey(body));
                    if(m==null || !m.transform || !m.transform.gameObject.activeInHierarchy ||
                       !Permitted(m,glass)) continue;
                    var lod=m._modelLODController;
                    if(lod==null || lod._lodQuality!=LODQuality.Setting && !sharper.ContainsKey(body)) continue;
                    nearby.Add(new(id,body,m.Pointer.ToInt64(),lod.Pointer.ToInt64(),gap,rank,glass));
                }
            }
            nearby.Sort((a,b)=>a.Rank!=b.Rank?a.Rank.CompareTo(b.Rank):a.Person.CompareTo(b.Person));
            int enlarged=0;
            for(int i=0;i<nearby.Count;)
            {
                if(nearby[i].Glass && ++enlarged>glassLimit)nearby.RemoveAt(i);
                else i++;
            }
            if(nearby.Count>limit) nearby.RemoveRange(limit,nearby.Count-limit);
            release.Clear();
            foreach(var pair in sharper)
            {
                bool retain=false;
                foreach(var n in nearby)
                    if(n.Person==pair.Key && n.Instance==pair.Value.Instance && n.Controller==pair.Value.Controller && n.Glass==pair.Value.Glass) {retain=true;break;}
                if(!retain) release.Add(pair.Key);
            }
            foreach(int key in release)
            {
                RestoreModel(system,sharper[key]);
                sharper.Remove(key);
            }
            int updates=0;
            foreach(var item in nearby)
            {
                if(updates>=3) break;
                // Discover eligible parts once per visit. A pooled replacement is a different visit.
                if(sharper.ContainsKey(item.Person) || !SameModel(system,item,out var m) || m._modelLODController._lodQuality!=LODQuality.Setting) continue;
                bool custom=false;
                SkinnedMeshRenderer body=null;
                foreach(var skin in m.transform.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if(!skin || !skin.enabled || !skin.sharedMesh) continue;
                    if(skin.sharedMesh.name.StartsWith("ModKit",StringComparison.OrdinalIgnoreCase)) {custom=true;break;}
                    if(skin.sharedMesh.name is "main_LOD4" or "main_LOD5") body=skin;
                }
                if(custom || !body || body.forceRenderingOff) continue;
                sharper[item.Person]=item;
                updates++;
                int native=body.sharedMesh.vertexCount;
                var lod=m._modelLODController;
                bool changed=lod.UpdateLOD((byte)VisibilityLOD.Highest,LODQuality.High);
                observing[item.Person]=new Sample{Body=body,Native=native,Began=Time.unscaledTime,After=Time.unscaledTime+.03f};
                if(Record.Inspect)
                {
                    string main="missing";
                    foreach(var visible in m.transform.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                        if(visible && visible.enabled && visible.sharedMesh) {main=visible.sharedMesh.name+"/"+visible.sharedMesh.vertexCount;break;}
                    Record.Event("closeDetail",$"unit={item.Squad} member={item.Person} distance={item.Distance:0.0} priority={item.Rank:0.00} fov={player.View.Fov:0.00} glass={item.Glass} native={native} normal={m.LODLevel} changed={changed} state={lod._lodQuality} cap={m.LODCap} level={lod.LOD} other={lod._useMaxLOD3ForMeshes}/{lod._useMaxLOD3ForTextures} mesh={main} bones={body.bones?.Length??-1} binds={body.sharedMesh?.bindposeCount??-1} blend={body.sharedMesh?.blendShapeCount??-1}");
                }
            }
        }
        catch(Exception e)
        {
            trouble=true;
            Record.Fault("close detail",e);
            ReleaseModels();
        }
    }
}
