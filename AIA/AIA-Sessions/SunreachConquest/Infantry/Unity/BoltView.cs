using System;
using System.Collections.Generic;
using Princeps.Field;
using KingArt.BattleLib;
using KingArt.Dow.Pool;
using UnityEngine;
using V=System.Numerics.Vector3;
using Obj=UnityEngine.Object;

namespace Princeps.Ground;

internal sealed partial class Control
{
    internal bool BoltKit {get;set;}
    internal bool LocalRifle=>Suited || BoltKit;
    internal bool ArmoredHands=>PairedKit || BoltKit;
    internal BoltView FitMarine(Transform visible,Objects owned,int layer,bool request,bool waitForFine)
    {
        var stage=Battle.PuppetSystem?.TryCast<Assets.Code.Gameplay.RunAndGunSystem>();
        if(request && stage!=null && stage._entityIdToVisualPuppet.TryGetValue(member,out var visual) &&
           visual!=null && visual.EntityId==member && visual.UnitEntityId==Id)
        {
            var model=visual._model;
            if(Record.Inspect && model!=null)
                Record.Event("boreSource",$"member={member} level={model.LODLevel} cap={model.LODCap} quality={model._modelLODController?._lodQuality}");
            if(model!=null && model.transform==visible && model.LODLevel==VisibilityLOD.Highest &&
               model.LODCap==VisibilityLOD.Highest && model._modelLODController!=null &&
               model._modelLODController._lodQuality==LODQuality.Setting)
            {
                var lod=model._modelLODController;
                // Request this actor's near mesh for this bake only. Leave both quality
                // and all shared materials under the renderer's normal management.
                try
                {
                    bool changed=lod.UpdateLOD((byte)VisibilityLOD.Highest,LODQuality.High);
                    if(Record.Inspect)Record.Event("highBore",$"member={member} mesh={lod.LOD} changed={changed}");
                    if(waitForFine)
                    {
                        bool sharp=false;
                        foreach(var part in visible.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                            if(part && part.enabled && part.sharedMesh && part.sharedMesh.name=="main_LOD0") { sharp=true;break; }
                        // Give the native streaming request time to finish. The ordinary
                        // first-person hands remain available until we have a valid fit.
                        if(!sharp) return null;
                    }
                    return new BoltView(visible,owned,layer);
                }
                catch(ArgumentException unavailable)
                {
                    Record.Event("highBore","unavailable "+unavailable.Message);
                }
                catch(InvalidOperationException unavailable)
                {
                    Record.Event("highBore","unavailable "+unavailable.Message);
                }
                finally
                {
                    if(model.transform==visible && model._modelLODController?.Pointer==lod.Pointer)
                    {
                        lod.UpdateLOD((byte)model.LODLevel,LODQuality.Setting);
                        Record.Event("boreReturn",$"member={member} restored={lod._lodQuality==LODQuality.Setting}");
                    }
                }
            }
        }
        // A selection can arrive while the old RTS camera is still in control of the renderer.
        // Give it two near-camera frames, then fall back to the existing visible rifle.
        if(request) return null;
        return new BoltView(visible,owned,layer);
    }
    internal Transform EquippedMarine()
    {
        if(!Bound || Pending || !Valid() || member<0 || Mounted ||
           Identifier is not ("unit_am_mx_intercessors" or "unit_spm_intercessor_boltrifle_default")) return null;
        var sight=game.BattleView.EntitySystemActor;
        if(sight==null || !sight.TryGetActor(Id,out var view) || view==null ||
           view.InFogOfWar || !view.Visible || !sight.IsVisible(Id)) return null;
        return Part(Id,member,false);
    }
}

// One local, transient rifle fit. The selected unit retains its original weapon and simulation.
// Extract just the connected islands at the live muzzle and release the temporary pose immediately.
internal sealed class BoltView
{
    readonly GameObject root;
    readonly Transform gun,left,right,forearm,arm;
    readonly Bolt fit;
    readonly Transform box,charge;
    bool inspecting;
    int logged;
    static Mesh Surface(Objects owned,Feed.Skin skin,string title)
    {
        var p=new Vector3[skin.Points.Count];
        var d=new Vector3[p.Length];
        var map=new Vector2[p.Length];
        for(int i=0;i<p.Length;i++)
        {
            var v=skin.Points[i];
            p[i]=v.P.U();d[i]=v.N.U();
            map[i]=new(v.UV.X,v.UV.Y);
        }
        var target=owned.Keep(new Mesh());
        target.name=title;
        target.vertices=p;target.normals=d;target.uv=map;target.triangles=skin.Faces.ToArray();
        target.RecalculateBounds();target.RecalculateTangents();
        return target;
    }
    readonly Texture color;
    readonly Vector3 hold,grip;
    internal float Height=>fit.Height;
    internal bool Available=>color && root && gun;
    internal void Hide()
    {
        if(root && root.activeSelf) root.SetActive(false);
    }
    // Only aggregate dimensions of the visible firearm. The private pose never leaves memory.
    static void Survey(V[] local,int[] indices,string name)
    {
        if(!Record.Inspect || sampled>=2)return;
        sampled++;
        var groups=new Sections(local,indices,true);
        int n=0;
        foreach(var p in groups.Parts)
        {
            if(n>47 || p.Tip>1.23f)break;
            if(p.Low.X<-.28f || p.High.X>.28f || p.Faces<5)continue;
            n++;
            Record.Event("boreParts",$"mesh={name} key={p.Key} n={p.Count} tris={p.Faces} gap={p.Tip:0.000} low={p.Low+Bolt.Tip} high={p.High+Bolt.Tip}");
        }
    }
    // Only section extents in the magazine area, in the gun's frame. No mesh, UV or image export.
    static void SurveyFeed(V[] pose,Bolt gun,string name)
    {
        if(!Record.Inspect || sampled>2)return;
        for(int k=-7;k<=27;k++)
        {
            float high=-1,left=0,right=0;
            int hits=0;
            foreach(int j in gun.Indices)
            {
                var p=pose[j]+Bolt.Tip;
                if(p.Z<k*.025f || p.Z>=(k+1)*.025f || p.Y<.077f)continue;
                high=Math.Max(high,p.Y);
                left=Math.Min(left,p.X);
                right=Math.Max(right,p.X);
                hits++;
            }
            if(hits>0)Record.Event("receiverRange",$"z={k*25} y={high*1000:0} x={left*1000:0},{right*1000:0}");
        }
        foreach(int height in new[]{-245,-215,-180,-150,-120,-85,-50,-20,-5,6,18,30,43,60})
        {
            float y=height*.001f;
            int hits=0;
            float left=1,right=-1,close=1,far=-1;
            void Edge(V a,V b)
            {
                if((a.Y<y)==(b.Y<y)) return;
                var p=V.Lerp(a,b,(y-a.Y)/(b.Y-a.Y));
                if(p.Z<.095f || p.Z>.594f || Math.Abs(p.X)>.19f) return;
                hits++;
                left=Math.Min(left,p.X);right=Math.Max(right,p.X);
                close=Math.Min(close,p.Z);far=Math.Max(far,p.Z);
            }
            var f=gun.Indices;
            for(int i=0;i<f.Length;i+=3)
            {
                var a=pose[f[i]]+Bolt.Tip;
                var b=pose[f[i+1]]+Bolt.Tip;
                var c=pose[f[i+2]]+Bolt.Tip;
                Edge(a,b);Edge(b,c);Edge(c,a);
            }
            if(hits>0)Record.Event("feedRange",FormattableString.Invariant(
                $"mesh={name} y={height} n={hits} min={left*1000:0},{close*1000:0} max={right*1000:0},{far*1000:0}"));
        }
    }
    static int sampled;
    internal BoltView(Transform model,Objects owned,int layer)
    {
        SkinnedMeshRenderer skin=null;
        foreach(var candidate in model.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            if(candidate && candidate.enabled && candidate.sharedMesh &&
               candidate.sharedMesh.name.StartsWith("main_LOD",StringComparison.Ordinal) &&
               (!skin || candidate.sharedMesh.vertexCount>skin.sharedMesh.vertexCount)) skin=candidate;
        if(!skin || !skin.sharedMaterial) throw new InvalidOperationException("Marine mesh pending");
        Transform socket=null,support=null,trigger=null;
        foreach(var item in model.GetComponentsInChildren<Transform>(false))
        {
            if(!item) continue;
            switch(item.name)
            {
                case "eff_boltrifle":socket=item;break;
                case "eff_L_hand":support=item;break;
                case "eff_R_hand":trigger=item;break;
            }
        }
        if(!socket || !support || !trigger) throw new InvalidOperationException("Marine is using different equipment");
        var source=skin.sharedMaterial;
        color=source.HasProperty("_BaseColorMap")?source.GetTexture("_BaseColorMap"):null;
        if(!color) throw new InvalidOperationException("Rifle paint unavailable");
        var pose=new Mesh();
        Mesh mesh,moving=null;
        try
        {
            skin.BakeMesh(pose,false);
            if(!pose.isReadable || pose.subMeshCount!=1 || pose.vertexCount<100 || pose.vertexCount>36000)
                throw new InvalidOperationException("Unsupported visible body");
            var change=socket.worldToLocalMatrix*skin.transform.localToWorldMatrix;
            Vector3[] world=pose.vertices;
            Vector3[] normals=pose.normals;
            Vector2[] uv=pose.uv;
            int[] indices=pose.triangles;
            var local=new V[world.Length];
            if(normals.Length!=world.Length || uv.Length!=world.Length)
                throw new InvalidOperationException("No rifle surface");
            for(int i=0;i<local.Length;i++) local[i]=change.MultiplyPoint3x4(world[i]).N();
            Survey(local,indices,skin.sharedMesh.name);
            fit=new Bolt(local,indices,socket.InverseTransformPoint(trigger.position).N(),socket.InverseTransformPoint(support.position).N());
            SurveyFeed(local,fit,skin.sharedMesh.name);
            var table=new Dictionary<int,int>();
            var points=new Feed.Vertex[fit.Count];
            var triangles=new int[fit.Indices.Length];
            for(int i=0;i<triangles.Length;i++)
            {
                int p=fit.Indices[i];
                if(!table.TryGetValue(p,out int key))
                {
                    key=table.Count;
                    table.Add(p,key);
                    points[key]=new(local[p]+Bolt.Tip,change.MultiplyVector(normals[p]).normalized.N(),
                                    new System.Numerics.Vector2(uv[p].x,uv[p].y));
                }
                triangles[i]=key;
            }
            if(table.Count!=fit.Count) throw new InvalidOperationException("Missing bolt rifle vertices");
            var split=new Feed(points,triangles);
            if(split.Detachable)
            {
                mesh=Surface(owned,split.Fixed,"Princeps foreground bolt rifle");
                moving=Surface(owned,split.Box,"Detachable box");
            }
            else
            {
                var whole=new Feed.Skin();
                whole.Points.AddRange(points);
                whole.Faces.AddRange(triangles);
                mesh=Surface(owned,whole,"One-piece bolt rifle");
            }
            Record.Event("feedFit",$"source={skin.sharedMesh.name} moving={split.Detachable} fixedFaces={split.Fixed.Faces.Count/3} movingFaces={split.Box.Faces.Count/3} total={triangles.Length/3}");
        }
        finally { Obj.Destroy(pose); }
        root=owned.Make("Marine",layer);
        root.SetActive(false);
        var body=owned.Make("bolt rifle",layer);
        gun=body.transform;gun.SetParent(root.transform,false);
        body.AddComponent<MeshFilter>().sharedMesh=mesh;
        var view=body.AddComponent<MeshRenderer>();
        view.sharedMaterial=owned.Surface("bolt rifle",Color.white,.47f,.42f,color);
        view.renderingLayerMask=Puppet.InfantryLayer;
        if(moving)
        {
            var feed=owned.Make("detachable box",layer);
            box=feed.transform;
            box.SetParent(gun,false);
            feed.AddComponent<MeshFilter>().sharedMesh=moving;
            var side=feed.AddComponent<MeshRenderer>();
            side.sharedMaterial=view.sharedMaterial;
            side.renderingLayerMask=Puppet.InfantryLayer;
            Puppet.Sight(owned,layer,box,Furniture.FeedLip(),"rounds");
            Puppet.Sight(owned,layer,gun,Furniture.BoltWell(),"magazine well");
            charge=Puppet.Sight(owned,layer,gun,Furniture.ChargingHandle(),"bolt catch").transform;
            charge.localScale=new(1.45f,1.37f,1.16f);
        }
        Puppet.Sight(owned,layer,gun,Furniture.Receiver(fit),"armoured receiver");
        Puppet.Sight(owned,layer,gun,Furniture.BattleSight(Height),"battle sight");
        left=Puppet.Sight(owned,layer,gun,Furniture.Brace(),"forestock gauntlet").transform;
        right=Puppet.Sight(owned,layer,gun,new Furniture(false,false,true),"trigger gauntlet").transform;
        forearm=Puppet.Sight(owned,layer,root.transform,new Furniture(true,true),"left forearm").transform;
        arm=Puppet.Sight(owned,layer,root.transform,new Furniture(false,true),"right forearm").transform;
        hold=new Vector3(-.009f,.052f,Math.Clamp(fit.Left.Z,.535f,.748f));
        grip=new Vector3(.008f,Math.Clamp(fit.Right.Y,-.048f,.026f),fit.Right.Z);
        right.localPosition=grip;
        Record.Event("boltKit",$"fit={fit.Count} faces={fit.Indices.Length/3} source={skin.sharedMesh.name} texture={color.name} low={fit.Low} high={fit.High} stock={fit.StockWidth:0.000}/{fit.StockTop:0.000} zero={fit.Height:0.000} glass={fit.Ocular:0.000} sockets={fit.Right} {fit.Left} trigger={grip} front={hold}");
    }

    static void Place(Transform part,Link at)
    {
        part.localPosition=at.Shift.U();
        part.localRotation=at.Turn.U();
    }
    static void BindArm(Transform sleeve,Vector3 start,Vector3 end)
    {
        Vector3 axis=end-start;
        if(axis.sqrMagnitude<.00001f) {sleeve.gameObject.SetActive(false);return;}
        if(!sleeve.gameObject.activeSelf) sleeve.gameObject.SetActive(true);
        Vector3 normal=Math.Abs(axis.normalized.y)>.95f?Vector3.forward:Vector3.up;
        sleeve.SetPositionAndRotation(start,Quaternion.LookRotation(axis,normal));
        sleeve.localScale=new(1,1,Math.Clamp(axis.magnitude*2.12f,.38f,2.37f));
    }
    internal void Show(Runner r)
    {
        if(r.Held<.014f) { Hide();return; }
        root.transform.SetPositionAndRotation(r.View.Position.U(),r.View.Rotation.U());
        gun.SetPositionAndRotation(r.ToWorld(r.Rifle.Shift).U(),(r.Facing*r.Rifle.Turn).U());
        if(box && charge)
        {
            var action=BoltReload.At(r.ServicePose,hold.N());
            Place(box,action.Box);
            Place(left,action.Palm);
            Place(charge,action.Handle);
            if(Record.Inspect && r.Reload>0 && (!inspecting || (int)(r.Reload*16)!=logged))
            {
                float gap=Vector3.Distance(left.position,box.TransformPoint(new Vector3(-.009f,-.162f,.259f)));
                logged=(int)(r.Reload*16);
                Record.Event("feedPose",$"t={r.Reload:0.000} travel={action.Load:0.000} gap={gap:0.0000} hand={action.Palm.Shift} handle={action.Handle.Shift.Z:0.000}");
            }
            if(Record.Inspect && inspecting && !r.Loading)
                Record.Event("feedSeated",$"box={action.Load:0.000} handle={action.Handle.Shift.Z:0.000} rounds={r.Rounds} capacity={r.Magazine} reloads={r.Reloads}");
            inspecting=r.Reload>0;
        }
        else
        {
            var stow=r.ActionParts;
            left.localPosition=Vector3.Lerp(hold,new Vector3(-.041f,-.135f-.175f*stow.Attend,.316f),stow.Raise);
            left.localRotation=Quaternion.Euler(-17*stow.Raise,-21*stow.Raise,35*stow.Raise);
        }
        BindArm(forearm,left.TransformPoint(Furniture.BraceWrist.U()),root.transform.TransformPoint(new Vector3(-.448f,-.562f,-.019f)));
        BindArm(arm,right.TransformPoint(Duel.Wrist(false).U()),root.transform.TransformPoint(new Vector3(.411f,-.518f,-.038f)));
        if(!root.activeSelf) root.SetActive(true);
    }
}

internal sealed partial class Session
{
    BoltView boltKit;
    float fitAt;
    int boltTries;
    void FitBolt()
    {
        if(control.Gear.Arm!=Weapon.Bolter || control.Identifier is not ("unit_am_mx_intercessors" or "unit_spm_intercessor_boltrifle_default") ||
            boltTries>=5 || Time.unscaledTime<fitAt) return;
        try
        {
            fitAt=Time.unscaledTime+(boltTries==0?.13f:.25f);
            var current=control.EquippedMarine();
            if(!current) return;
            boltTries++;
            if(boltKit?.Available!=true) boltKit=control.FitMarine(current,owned,owned.Foreground(actor.Layer),detailMode && boltTries<5,boltTries<=3);
            if(boltKit==null)return;
            player.ZeroBolt(boltKit.Height);
            control.BoltKit=true;
            Record.Event("boltReady",$"unit={control.Id} height={boltKit.Height:0.000}");
        }
        catch(Exception e) { Record.Event("boltUnavailable",e.GetType().Name+" "+e.Message); }
    }
    void ShowBolt()
    {
        if(boltKit==null) return;
        bool linked=control?.BoltKit==true && control.Bound && !control.Pending && !control.Mounted;
        bool visible=linked && boltKit.Available && !player.View.Shoulder;
        if(visible) boltKit.Show(player);
        else boltKit.Hide();
        if(linked) control.PairVisible(visible);
    }
}
