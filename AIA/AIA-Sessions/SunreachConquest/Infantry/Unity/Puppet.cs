using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Princeps.Field;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;
using Obj=UnityEngine.Object;

namespace Princeps.Ground;

internal static class Units
{
    internal static Vector3 U(this V v)=>new(v.X,v.Y,v.Z);
    internal static Quaternion U(this Q q)=>new(q.X,q.Y,q.Z,q.W);
    internal static V N(this Vector3 v)=>new(v.x,v.y,v.z);
}

internal sealed class Objects:IDisposable
{
    readonly List<Obj> items=new();
    internal int Gear=-1;
    internal int Foreground(int fallback)=>Gear<0?fallback:Gear;
    internal readonly Dictionary<string,Texture2D> Pictures=new();
    internal T Keep<T>(T item) where T:Obj
    {
        if(!item) throw new InvalidOperationException("Failed to create local presentation");
        items.Add(item);
        item.hideFlags=HideFlags.HideAndDontSave;
        return item;
    }
    internal GameObject Make(string name,int layer)
    {
        var go=Keep(new GameObject("Princeps "+name));
        go.layer=layer;
        return go;
    }
    Texture2D brushed,cloth,glass;
    internal Texture2D Ocular()=>glass?glass:glass=CreateFinish(false,true);
    internal Texture2D Woven()=>cloth?cloth:cloth=CreateFinish(true);
    internal Texture2D Brushing()
    {
        if(brushed || skipBrush) return brushed;
        try { brushed=CreateFinish(); }
        catch(Exception error)
        {
            skipBrush=true;
            Record.Event("surfaceFallback",error.GetType().Name+" "+error.Message);
        }
        return brushed;
    }
    bool skipBrush;
    Texture2D CreateFinish(bool glove=false,bool coating=false)
    {
        int n=coating?Coating.Size:glove?GloveCloth.Size:Machining.Size;
        var preview=Keep(new Texture2D(n,n,TextureFormat.RGBA32,true,!glove && !coating));
        preview.name=coating?"Princeps lens coating":glove?"Princeps glove weave":"Princeps milled finish";
        preview.wrapMode=coating?TextureWrapMode.Clamp:TextureWrapMode.Repeat;
        preview.filterMode=FilterMode.Trilinear;
        preview.anisoLevel=8;
        byte[] bytes=coating?Coating.Paint():glove?GloveCloth.Weave():Machining.Grain();
        if(bytes.Length!=n*n*4) throw new InvalidDataException("Finish level zero");
        var colors=new Color32[n*n];
        for(int i=0;i<colors.Length;i++)
            colors[i]=new Color32(bytes[4*i],bytes[4*i+1],bytes[4*i+2],bytes[4*i+3]);
        // Supply the top level explicitly. Unity then creates all lower levels.
        Il2CppStructArray<Color32> pixels=colors;
        preview.SetPixels32(pixels,0);
        preview.Apply(true,true);
        Record.Event(coating?"coating":glove?"woven":"milled",$"size={n} levels={preview.mipmapCount}");
        return preview;
    }
    bool opticsLogged;
    internal Material Surface(string label,Color color,float metal,float gloss,Texture picture=null)
    {
        Shader lit=Shader.Find("HDRP/Lit");
        if(!lit || !lit.isSupported) throw new InvalidOperationException("HDRP/Lit unavailable");
        var material=Keep(new Material(lit));
        material.name="Princeps "+label;
        material.SetFloat("_SurfaceType",0);
        material.SetFloat("_AlphaCutoffEnable",0);
        material.SetFloat("_ZWrite",1);
        material.SetFloat("_SrcBlend",(float)BlendMode.One);
        material.SetFloat("_DstBlend",(float)BlendMode.Zero);
        material.SetOverrideTag("RenderType","Opaque");
        material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHATEST_ON");
        material.renderQueue=(int)RenderQueue.Geometry;
        material.SetColor("_BaseColor",color);
        material.SetFloat("_Metallic",metal);
        material.SetFloat("_Smoothness",gloss);
        material.SetFloat("_DoubleSidedEnable",1);
        if(picture) material.SetTexture("_BaseColorMap",picture);
        // These are private HDRP materials. A projected terrain decal must never repaint equipment.
        bool decals=material.HasProperty("_SupportDecals");
        if(decals) material.SetFloat("_SupportDecals",0);
        bool reflections=material.HasProperty("_ReceivesSSR");
        if(reflections) material.SetFloat("_ReceivesSSR",0);
        if(!HDMaterial.ValidateMaterial(material)) throw new InvalidOperationException("HDRP "+label);
        if(decals && !material.IsKeywordEnabled("_DISABLE_DECALS")) material.EnableKeyword("_DISABLE_DECALS");
        if(!opticsLogged)
        {
            opticsLogged=true;
            if(Record.Inspect)
            {
                try {Record.Event("finishPass",$"forward={material.FindPass("Forward")} enabled={material.GetShaderPassEnabled("Forward")} gbuffer={material.FindPass("GBuffer")}");}
                catch(Exception error){Record.Event("passAuditSkipped",error.GetType().Name);}
            }
            Record.Event("finishMaterial",$"shader={material.shader.name} decalsProperty={decals} disabled={material.IsKeywordEnabled("_DISABLE_DECALS")} opaque={material.GetFloat("_SurfaceType")==0}");
        }
        return material;
    }
    public void Dispose()
    {
        for(int i=items.Count-1;i>=0;--i)
            try { if(items[i]) Obj.Destroy(items[i]); } catch(Exception e) { Record.Fault("release asset",e); }
        items.Clear();
    }
}

// A presentation on this private skirmish only. No skeleton, renderer or shared material is taken from an RTS unit.
internal sealed partial class Puppet
{
    internal readonly GameObject Root;
    internal readonly Suit Body;
    readonly Transform[] joints=new Transform[136];
    readonly SkinnedMeshRenderer render;
    readonly Mesh mesh;
    readonly GameObject sights;
    readonly Transform magazine,bolt;
    readonly PowerParts cell;
    readonly Il2CppStructArray<int>[] full,torso;
    readonly Il2CppStructArray<int> weapon;
    readonly Il2CppStructArray<int> empty=new(0);
    readonly List<int> used=new();
    bool shoulder=true,scope;
    internal int Layer {get;}
    readonly int foreground;

    internal static Texture2D Map(Objects owned,string folder,string name,string digest)
    {
        if(owned.Pictures.TryGetValue(digest,out var cached)) return cached;
        Il2CppStructArray<byte> bytes=Model.Pinned(GuardFiles.Paint(folder,name,digest),digest);
        var t=owned.Keep(new Texture2D(4,4,TextureFormat.RGBA32,true,false));
        t.name="Princeps "+Path.GetFileName(name);
        if(!ImageConversion.LoadImage(t,bytes,true) || t.width<512) throw new InvalidDataException(name);
        t.filterMode=FilterMode.Trilinear;
        t.anisoLevel=8;
        t.mipMapBias=-.32f;
        owned.Pictures.Add(digest,t);
        return t;
    }

    internal Material GunMaterial=>render.sharedMaterials[full.Length];

    internal Puppet(Objects owned,string folder,int layer,Model original=null,Outfit suit=null,
                    Puppet wearer=null,Puppet equipment=null)
    {
        var actor=wearer!=null ? new Model(wearer.Body.Source,equipment.Body.Source):
                  suit==null ? new Model(GuardFiles.Body(folder)) : new Model(original,suit);
        if(!actor.Fingers)
            actor=new Model(actor);
        Body=new Suit(actor);
        Layer=layer;
        foreground=owned.Foreground(layer);
        Root=owned.Make(actor.Identifier,layer);
        Root.SetActive(false);
        var rig=Root.transform;
        mesh=owned.Keep(new Mesh());
        mesh.name=actor.Identifier+" | first and third person";
        var points=new Vector3[actor.Mesh.Length];
        var normals=new Vector3[points.Length];
        var uv=new Vector2[points.Length];
        var weights=new BoneWeight[points.Length];
        var palette=new Il2CppReferenceArray<Transform>(joints.Length);
        var bind=new Matrix4x4[joints.Length];
        bool[] active=new bool[joints.Length];
        for(int i=0;i<points.Length;i++)
        {
            var v=actor.Mesh[i];
            points[i]=v.Point.U(); normals[i]=v.Normal.U(); uv[i]=new Vector2(v.UV.X,v.UV.Y);
            var b=v.Bones; var w=v.Weights;
            for(int j=0;j<4;j++) if(w[j]>0) active[b[j]]=true;
            weights[i]=new BoneWeight {boneIndex0=b[0],boneIndex1=b[1],boneIndex2=b[2],boneIndex3=b[3],
                weight0=w[0],weight1=w[1],weight2=w[2],weight3=w[3]};
        }
        for(int i=0;i<joints.Length;i++)
        {
            bind[i]=Matrix4x4.identity;
            if(!active[i]) { palette[i]=rig; continue; }
            var bone=new GameObject(actor.Labels[i]);
            joints[i]=bone.transform;
            joints[i].SetParent(rig,false);
            palette[i]=joints[i];
            used.Add(i);
        }
        mesh.vertices=points;
        mesh.normals=normals;
        mesh.uv=uv;
        mesh.bindposes=bind;
        mesh.boneWeights=weights;
        int slots=actor.Groups.Length+1;
        mesh.subMeshCount=slots;
        full=new Il2CppStructArray<int>[slots-1];
        torso=new Il2CppStructArray<int>[slots-1];
        for(int i=0;i<slots-1;i++)
        {
            full[i]=actor.Groups[i];
            torso[i]=actor.FirstGroups[i];
            mesh.SetTriangles(full[i],i,false);
        }
        var cartridge=actor.WeaponType is Weapon.Lasgun or Weapon.Plasma?new PowerCell(actor):null;
        weapon=actor.WeaponType==Weapon.Sniper?empty:(Il2CppStructArray<int>)(cartridge?.Upper??actor.Gun);
        mesh.SetTriangles(weapon,slots-1,false);
        mesh.bounds=new Bounds(new Vector3(0,1,0),new Vector3(4,4,5));
        mesh.RecalculateTangents();
        var materials=new Il2CppReferenceArray<Material>(slots);
        for(int i=0;i<slots;i++)
        {
            bool last=i==slots-1;
            if(wearer!=null)
            {
                materials[i]=last?equipment.GunMaterial:wearer.render.sharedMaterials[i];
                continue;
            }
            if(i==actor.GloveSlot)
            {
                materials[i]=owned.Surface("articulated gloves",Color.white,.16f,.38f,owned.Woven());
                continue;
            }
            if(last && actor.WeaponType==Weapon.Sniper)
            {
                // The Exitus is assembled on the trigger bone. The old rifle
                // submesh stays empty in both views and never needs its atlas.
                materials[i]=materials[0];
                continue;
            }
            var part=actor.Texture(i,suit);
            materials[i]=owned.Surface(last?"rifle":"body",Color.white,last?.39f:.13f,last?.41f:.32f,
                                      Map(owned,folder,part.Path,part.Digest));
        }
        if(actor.WeaponType==Weapon.Sniper)
        {
            var receiver=new Furniture(Weapon.Sniper);
            var front=Furniture.BarrelShroud();
            var butt=Furniture.Carriage();
            sights=Sight(owned,layer,joints[Model.Trigger],receiver,"Exitus receiver");
            shroud=Sight(owned,layer,sights.transform,front,"Exitus barrel and suppressor").transform;
            stock=Sight(owned,layer,sights.transform,butt,"Exitus sliding stock").transform;
            var box=Furniture.Magazine();
            var handle=Furniture.ChargingHandle();
            magazine=Sight(owned,layer,sights.transform,box,"box magazine").transform;
            bolt=Sight(owned,layer,sights.transform,handle,"charging handle").transform;
            contactProfile=new LostWeapon(Exterior(receiver,front,butt,box,handle));
            Record.Event("exitus",$"receiver={receiver.Points.Count} shroud={front.Points.Count} stock={butt.Points.Count} travel={Runner.ExitusTravel} muzzle={Model.Axis} donorFaces={weapon.Length/3}");
        }
        else if(cartridge!=null)
        {
            sights=Sight(owned,layer,joints[Model.Trigger],Furniture.Iron(actor.WeaponType),"iron sights");
            cell=new PowerParts(owned,sights.transform,cartridge,materials[slots-1],layer);
        }
        render=Root.AddComponent<SkinnedMeshRenderer>();
        render.renderingLayerMask=InfantryLayer;
        render.bones=palette;
        render.rootBone=rig;
        render.sharedMesh=mesh;
        render.sharedMaterials=materials;
        render.localBounds=mesh.bounds;
        render.quality=SkinQuality.Bone4;
        render.updateWhenOffscreen=true;
        render.shadowCastingMode=ShadowCastingMode.On;
        render.skinnedMotionVectors=true;
        render.motionVectorGenerationMode=MotionVectorGenerationMode.Object;
        render.receiveShadows=true;
        if(render.bones.Length!=136 || mesh.vertexCount!=actor.Mesh.Length || render.sharedMaterials.Length!=slots)
            throw new InvalidOperationException("Lost player skin data");
        Record.Event("model",$"{actor.Identifier} vertices={mesh.vertexCount} weightedBones={used.Count} first={actor.View.Length/3} full={actor.Whole.Length/3} gun={weapon.Length/3} layer={layer}");
    }

    // Stock infantry all share these two rendering bits on the pinned build.
    // They are distinct from the layers used for physics, fog and view culling.
    internal const uint InfantryLayer=0x10200;
    static Texture2D CabinMap(Objects assets,Furniture item,Vector2[] uv,BayPaint sheet)
    {
        if(sheet==null || !sheet.Finished || sheet.UV.Length!=uv.Length)
            throw new InvalidOperationException("Interior surface unfinished");
        var map=assets.Keep(new Texture2D(sheet.Width,sheet.Height,TextureFormat.RGBA32,false,false));
        map.name="Princeps interior "+item.CabinSection;
        map.wrapMode=TextureWrapMode.Clamp;
        map.filterMode=FilterMode.Bilinear;
        for(int k=0;k<uv.Length;k++)uv[k]=new Vector2(sheet.UV[k].X,sheet.UV[k].Y);
        Il2CppStructArray<byte> raw=sheet.Pixels;
        map.LoadRawTextureData(raw);
        map.Apply(false,true);
        return map;
    }
    static Material CabinSurface(Objects a,Texture2D picture,Furniture.Finish f,int index)
    {
        var m=a.Surface(f.Name,Color.white,f.Metal,f.Gloss,picture);
        if(m.HasProperty("_EmissiveColorMap") && m.HasProperty("_EmissiveColor"))
        {
            m.SetTexture("_EmissiveColorMap",picture);
            // Keep the lamp cages bright. The unlit floor, steel and upholstery
            // should stay in the same exposure range as the passenger's armour.
            Color fill=index switch
            {
                0=>new(1.60f,2.30f,2.12f,1),
                1=>new(3.45f,4.05f,4.62f,1),
                2=>new(.27f,.36f,.41f,1),
                3=>new(12.3f,6.1f,1.37f,1),
                4=>new(14.2f,66.7f,59.2f,1),
                _=>new(3.12f,.6f,.31f,1)
            };
            m.SetColor("_EmissiveColor",fill);
            m.EnableKeyword("_EMISSIVE_COLOR_MAP");
            if(!HDMaterial.ValidateMaterial(m))throw new InvalidOperationException("Interior coating");
            m.EnableKeyword("_DISABLE_DECALS");
        }
        return m;
    }

    internal static GameObject Sight(Objects assets,int layer,Transform anchor,Furniture detail,string part="optic and breech",BayPaint paint=null)
    {
        var node=assets.Make(part,layer);
        node.transform.SetParent(anchor,false);
        var skin=assets.Keep(new Mesh());
        var verts=new Vector3[detail.Points.Count];
        var norms=new Vector3[verts.Length];
        var uv=new Vector2[verts.Length];
        for(int i=0;i<verts.Length;i++)
        {
            var vertex=detail.Points[i];
            verts[i]=vertex.Position.U();norms[i]=vertex.Normal.U();
            if(paint!=null)continue;
            var p=Machining.UV(vertex.Position,detail.Points[i-i%4].Normal);
            uv[i]=new Vector2(p.X,p.Y);
        }
        Texture2D deck=detail.CabinSection<0?null:CabinMap(assets,detail,uv,paint);
        bool coated=Coating.Project(detail,out var axis,out var span);
        if(coated)
        {
            foreach(int i in detail.Triangles[4])
                uv[i]=new Vector2(.5f+(verts[i].x-axis.X)/span,.5f+(verts[i].y-axis.Y)/span);
        }
        skin.name=part;
        skin.vertices=verts;skin.normals=norms;skin.uv=uv;
        int count=detail.Palette.Length;
        var materials=new Il2CppReferenceArray<Material>(count);
        skin.subMeshCount=count;
        for(int i=0;i<count;i++)
        {
            var f=detail.Palette[i];
            var col=new Color(f.R/255f,f.G/255f,f.B/255f,1);
            materials[i]=deck?CabinSurface(assets,deck,f,i):i==4 && coated?
                assets.Surface(f.Name,Color.white,.19f,.78f,assets.Ocular()):
                assets.Surface(f.Name,col,f.Metal,f.Gloss,i is 0 or 1 or 3 or 5 || f.Name is "Crimson plate" or "Vermilion glove"?assets.Brushing():null);
            Il2CppStructArray<int> indices=detail.Triangles[i].ToArray();
            skin.SetTriangles(indices,i,false);
        }
        skin.RecalculateBounds();skin.RecalculateTangents();
        node.AddComponent<MeshFilter>().sharedMesh=skin;
        var result=node.AddComponent<MeshRenderer>();
        result.sharedMaterials=materials;
        result.renderingLayerMask=InfantryLayer;
        Record.Event("finish",part+" vertices="+verts.Length);
        return node;
    }

    internal void Show(Runner player,bool optic,Vector3? rider=null,Quaternion? turn=null,float sway=0,bool interior=false,bool whole=false)
    {
        if(player.OriginKit && origin!=null) { ShowOrigin(player,optic);return; }
        var view=player.View;
        if(whole)view=view with{Shoulder=true};
        if(shoulder!=view.Shoulder)
        {
            shoulder=view.Shoulder;
            int layer=shoulder?Layer:foreground;
            Root.layer=layer;
            if(sights) sights.layer=layer;
            if(shroud)shroud.gameObject.layer=layer;
            if(stock)stock.gameObject.layer=layer;
            if(magazine) magazine.gameObject.layer=layer;
            if(bolt) bolt.gameObject.layer=layer;
            for(int i=0;i<full.Length;i++) mesh.SetTriangles(shoulder?full[i]:torso[i],i,false);
        }
        if(scope!=optic)
        {
            scope=optic;
            if(sights) sights.SetActive(!scope);
            mesh.SetTriangles(scope?empty:weapon,full.Length,false);
        }
        if(magazine && bolt && !optic)
        {
            var pose=player.ActionParts;
            stock.localPosition=Vector3.forward*player.StockStroke;
            if(Record.Inspect && nextStock<=player.Age)
            {
                nextStock=player.Age+.11f;
                Record.Event("stock",FormattableString.Invariant($"time={player.Age:F3} stroke={stock.localPosition.z:F5} run={player.Run:F3} aim={player.Aim:F3} slide={player.Slide:F3} load={player.Reload:F3} held={player.Held:F3} shoulder={shoulder}"));
            }
            magazine.localPosition=pose.Magazine.Shift.U();
            magazine.localRotation=pose.Magazine.Turn.U();
            bolt.localPosition=pose.Handle.Shift.U();
        }
        if(interior && whole) Body.Braced(player,sway);
        else if(rider.HasValue && !interior) Body.Hang(player,sway);
        else Body.Animate(player);
        Root.transform.SetPositionAndRotation(rider??player.Foot.U(),turn??player.Facing.U());
        foreach(int id in used)
        {
            var b=Body.Pose[id];
            joints[id].localPosition=b.Shift.U();
            joints[id].localRotation=b.Turn.U();
        }
        cell?.Pose(player,shoulder?Layer:foreground,joints[40],Body.Source.Pivot[40].U());
        if(!Root.activeSelf) Root.SetActive(true);
    }
}
