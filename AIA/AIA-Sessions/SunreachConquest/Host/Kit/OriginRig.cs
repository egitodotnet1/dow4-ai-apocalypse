using System;
using System.Collections.Generic;
using System.IO;
using Princeps.Field;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Princeps.Ground;

internal sealed partial class Puppet
{
    OriginRig origin;
    internal void WearOrigin(Objects owned,string folder)
    {
        if(origin!=null)return;
        var source=new OriginArt(folder);
        origin=new OriginRig(owned,source,Root.transform,foreground);
        render.enabled=false;
        if(sights)sights.SetActive(false);
    }
    void ShowOrigin(Runner r,bool optic)
    {
        Body.Animate(r);
        Root.layer=foreground;
        Root.transform.SetPositionAndRotation(r.Foot.U(),r.Facing.U());
        origin.Show(r,Body,optic);
        if(!Root.activeSelf)Root.SetActive(true);
    }
}

internal sealed partial class OriginRig
{
    readonly Objects owned;
    readonly int layer;
    readonly Transform frame;
    readonly OriginPose pose;
    readonly Transform[] bones=new Transform[46];
    readonly List<GameObject> helmet=new();
    bool headVisible;
    readonly GameObject scabbardHilt;
    readonly Load rifle,pistol,dagger;
    readonly Material cloth;
    GameObject previous;

    internal OriginRig(Objects assets,OriginArt source,Transform parent,int layerId)
    {
        owned=assets;layer=layerId;
        frame=Node("Vindicare 2.1",parent).transform;
        frame.gameObject.SetActive(false);
        pose=new OriginPose(source);
        for(int i=0;i<bones.Length;i++)bones[i]=Node(source.Names[i],frame).transform;
        cloth=Paint(source,"Suit");
        var palette=new Il2CppReferenceArray<Transform>(bones.Length);
        for(int i=0;i<bones.Length;i++)palette[i]=bones[i];
        foreach(var entry in source.Body)
        {
            var p=entry.Value;
            bool rig=p.Name=="LegRig";
            var body=Skinned(p,palette,rig?Fittings21.Faces(p,Hardware.Frame):p.Tri,p.Name);
            // Keep the head and alternate clothing skinned but outside
            // the eye camera. The original trouser variant is visible.
            if(p.Name is "Visor" or "Aquila" or "VoxLead")
            {
                helmet.Add(body);
                body.SetActive(false);
            }
            if(p.Name=="Suit_UL_Skirt")body.SetActive(false);
        }
        var leg=source.Body["LegRig"];
        scabbardHilt=Skinned(leg,palette,Fittings21.Faces(leg,Hardware.Hilt),"Sheathed hilt");
        rifle=Gun(source.Rifle,Paint(source,"Rifle"));
        pistol=Gun(source.Pistol,Paint(source,"Pistol"));
        dagger=Knife(leg);
        frame.gameObject.SetActive(true);
        Record.Event("wardrobe21","female joints=46 panels=17 rifle=2406 pistol=2418 hilt=2092");
    }

    GameObject Node(string label,Transform baseNode)
    {
        var item=owned.Make(label,layer);
        item.transform.SetParent(baseNode,false);
        return item;
    }

    Mesh Geometry(OriginArt.Panel p,int[] faces,string label)
    {
        var m=owned.Keep(new Mesh());
        m.name=label;
        int n=p.Position.Length;
        var v=new Vector3[n];var normal=new Vector3[n];
        var uv=new Vector2[n];var tangent=new Vector4[n];
        for(int i=0;i<n;i++)
        {
            v[i]=p.Position[i].U();normal[i]=p.Normal[i].U();
            uv[i]=new(p.UV[i].X,p.UV[i].Y);
            var t=p.Tangent[i];tangent[i]=new(t.X,t.Y,t.Z,t.W);
        }
        m.vertices=v;m.normals=normal;m.uv=uv;m.tangents=tangent;
        Il2CppStructArray<int> list=faces;
        m.SetTriangles(list,0,false);
        m.RecalculateBounds();
        return m;
    }
    GameObject Skinned(OriginArt.Panel p,Il2CppReferenceArray<Transform> palette,int[] faces,string name)
    {
        var mesh=Geometry(p,faces,name);
        var weights=new BoneWeight[p.Position.Length];
        for(int i=0;i<weights.Length;i++)
        {
            var ids=p.Joints;
            var w=p.Weights[i];
            weights[i]=new BoneWeight{boneIndex0=ids[4*i],boneIndex1=ids[4*i+1],
                boneIndex2=ids[4*i+2],boneIndex3=ids[4*i+3],weight0=w.X,weight1=w.Y,weight2=w.Z,weight3=w.W};
        }
        var bind=new Matrix4x4[46];
        // OriginPose supplies rest-to-current transforms. Bind compensation
        // has already been applied once in those matrices.
        for(int i=0;i<bind.Length;i++)bind[i]=Matrix4x4.identity;
        mesh.bindposes=bind;
        mesh.boneWeights=weights;
        var node=Node(name,frame);
        var draw=node.AddComponent<SkinnedMeshRenderer>();
        draw.renderingLayerMask=Puppet.InfantryLayer;
        draw.bones=palette;
        draw.rootBone=frame;
        draw.sharedMesh=mesh;
        draw.sharedMaterial=cloth;
        draw.localBounds=new Bounds(new(0,1,0),new(4,4,5));
        draw.quality=SkinQuality.Bone4;
        draw.updateWhenOffscreen=true;
        draw.shadowCastingMode=ShadowCastingMode.Off;
        draw.skinnedMotionVectors=true;
        draw.motionVectorGenerationMode=MotionVectorGenerationMode.Object;
        draw.receiveShadows=true;
        if(draw.bones.Length!=46 || mesh.vertexCount!=weights.Length)throw new InvalidDataException("Origin rig");
        return node;
    }
    static void Place(Transform anchor,Link offset)
    {
        anchor.localPosition=offset.Shift.U();
        anchor.localRotation=offset.Turn.U();
    }

    internal void Show(Runner r,Suit body,bool optic)
    {
        pose.Animate(r,body);
        pose.ApplyChute(r);
        var displayGun=pose.DressCarry(r,optic);
        bool show=System.Numerics.Vector3.Distance(r.View.Position,r.Eye)>(headVisible?.39f:.5f);
        if(headVisible!=show)
        {
            foreach(var piece in helmet)piece.SetActive(show);
            headVisible=show;
            Record.Event("helm","visible="+show+" panels="+helmet.Count);
        }
        for(int i=0;i<bones.Length;i++)Place(bones[i],pose.Bones[i]);
        var chosen=r.Gun==Weapon.Pistol?pistol:r.Gun==Weapon.Dagger?dagger:rifle;
        var visible=optic || r.Held<=.004f?null:chosen.Root;
        if(previous!=visible)
        {
            if(previous)previous.SetActive(false);
            if(visible)visible.SetActive(true);
            previous=visible;
        }
        bool stored=chosen!=dagger || !visible;
        if(scabbardHilt.activeSelf!=stored)scabbardHilt.SetActive(stored);
        if(!visible)return;
        Place(chosen.Root.transform,displayGun);
        if(chosen==dagger)return;
        Place(chosen.Action,Fittings21.Motion(r,Hardware.Action));
        if(chosen.Butt)Place(chosen.Butt,Fittings21.Motion(r,Hardware.Butt));
        var m=r.Mechanism;
        if(chosen.Box.activeSelf!=m.ShowBox)chosen.Box.SetActive(m.ShowBox);
        if(chosen.Discard.activeSelf!=m.ShowOld)chosen.Discard.SetActive(m.ShowOld);
        Place(chosen.Box.transform,m.Box);
        if(m.ShowOld)Place(chosen.Discard.transform,m.Spent);
    }
}
