using System;
using System.Collections.Generic;
using Princeps.Field;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using N=System.Numerics;

namespace Princeps.Ground;

// Immutable possession token. Rebind on member death, LOD, upgrades and renderer swaps.
internal readonly record struct GuardKey(string Unit,int Squad,int Member,string Avatar,string Weapon,long Generation)
{
    internal bool Valid=>Squad>=0 && Member>=0 && Generation>0 && GuardRoster.Known(Unit) &&
        !string.IsNullOrWhiteSpace(Avatar) && !string.IsNullOrWhiteSpace(Weapon);
}

// One exact active skin. Keep owner materials and authored weights, never clone a puppet,
// animator or script. Only private transforms are written. Source can remain shadow-only.
internal sealed class MemberView:IDisposable
{
    readonly Objects owned=new();
    readonly GuardKey key;
    readonly Transform model,frame;
    readonly SkinnedMeshRenderer source,draw;
    readonly Mesh mesh;
    readonly Transform[] live,copy;
    readonly bool[] arm;
    readonly Matrix4x4[] bind;
    readonly GuardArms fitted;
    readonly float metres;
    readonly int hand;
    readonly MeshRenderer external;
    readonly MeshFilter mount;
    readonly Transform replica;
    readonly Mesh equipment;
    bool disposed;
    static bool Arm(string name)
    {
        var n=name.Replace("rider_","");
        return n.StartsWith("att_",StringComparison.Ordinal) || n.Contains("sword") || n.Contains("sniper") ||
            ((n.StartsWith("R_",StringComparison.Ordinal)||n.StartsWith("L_",StringComparison.Ordinal)) &&
             !(n.Contains("leg")||n.Contains("knee")||n.Contains("toe")||n.Contains("ankle")||n.Contains("wheel")||n.Contains("foot")));
    }
    static bool Face(string n)=>n.Contains("head")||n.Contains("jaw")||n.Contains("neck")||n.Contains("teeth")||n.Contains("eye");
    static int Dominant(BoneWeight b)
    {
        int i=b.boneIndex0;float w=b.weight0;
        if(b.weight1>w){i=b.boneIndex1;w=b.weight1;}
        if(b.weight2>w){i=b.boneIndex2;w=b.weight2;}
        return b.weight3>w?b.boneIndex3:i;
    }

    internal MemberView(GuardKey id,Transform selected,SkinnedMeshRenderer skin,Transform parent,int layer,float metresPerLocal,MeshRenderer held=null,string nativeFolder=null)
    {
        if(!id.Valid || !selected || !skin || !skin.enabled || !skin.gameObject.activeInHierarchy ||
           !skin.transform.IsChildOf(selected) || !parent || !(metresPerLocal>0 && metresPerLocal<100))
            throw new ArgumentException("Unbound Guard");
        key=id;model=selected;source=skin;mesh=skin.sharedMesh;metres=metresPerLocal;
        if(!mesh || mesh.blendShapeCount!=0)throw new ArgumentException("Needs verified readable member mesh");
        try
        {
            if(!mesh.isReadable)throw new ArgumentException("Requires a readable packed model");
            var data=mesh;
            var bones=skin.bones;int count=bones.Length;
            live=new Transform[count];copy=new Transform[count];arm=new bool[count];bind=new Matrix4x4[count];
            var face=new bool[count];var pivots=new N.Vector3[count];
            var inv=data.bindposes;
            if(inv.Length!=count)throw new ArgumentException("Palette");
            int left=-1;hand=-1;
            for(int i=0;i<count;i++)
            {
                var t=live[i]=bones[i];
                if(!t || !t.IsChildOf(selected))throw new ArgumentException("Foreign joint");
                string n=t.name;
                arm[i]=Arm(n);face[i]=Face(n);
                if(n is "R_hand_JNT" or "rider_R_hand_JNT")hand=i;
                if(n is "L_hand_JNT" or "rider_L_hand_JNT")left=i;
                bind[i]=inv[i].inverse;
                pivots[i]=bind[i].MultiplyPoint3x4(Vector3.zero).N();
            }
            if(hand<0||left<0||Array.IndexOf(face,true)<0)throw new ArgumentException("Unverified anatomy");
            frame=owned.Make("Member "+id.Member,layer).transform;
            frame.SetParent(parent,false);frame.gameObject.SetActive(false);
            var palette=new Il2CppReferenceArray<Transform>(count);
            for(int i=0;i<count;i++)
            {
                var t=copy[i]=owned.Make(live[i].name,layer).transform;
                t.SetParent(frame,false);palette[i]=t;
            }
            var view=owned.Keep(UnityEngine.Object.Instantiate<Mesh>(mesh));
            var weights=data.boneWeights;
            if(weights.Length!=mesh.vertexCount)throw new ArgumentException("Weights");
            int triangles=0;
            for(int s=0;s<mesh.subMeshCount;s++)
            {
                var src=mesh.GetTriangles(s);
                triangles+=src.Length/3;
                var keep=new List<int>(src.Length);
                for(int i=0;i<src.Length;i+=3)
                {
                    if(face[Dominant(weights[src[i]])] || face[Dominant(weights[src[i+1]])] || face[Dominant(weights[src[i+2]])])continue;
                    keep.Add(src[i]);keep.Add(src[i+1]);keep.Add(src[i+2]);
                }
                Il2CppStructArray<int> list=keep.ToArray();
                view.SetTriangles(list,s,false);
            }
            if(count==81 && hand==24 && left==49 && live[25].name=="att_R_hand" &&
                (skin.name=="ModKit infantry "+id.Unit &&
                GuardRoster.Packed(id.Unit,id.Avatar,mesh.vertexCount,triangles,mesh.subMeshCount)))
                fitted=new GuardArms(pivots);
            if(held)
            {
                if(!held.enabled || !held.gameObject.activeInHierarchy || !held.transform.IsChildOf(selected))
                    throw new ArgumentException("Foreign equipment");
                external=held;
                mount=held.GetComponent<MeshFilter>();
                if(!mount || !mount.sharedMesh)throw new ArgumentException("Held mesh");
                equipment=mount.sharedMesh;
                var item=owned.Make("Member equipment",layer);
                replica=item.transform;
                replica.SetParent(frame,false);
                item.AddComponent<MeshFilter>().sharedMesh=equipment;
                var metal=item.AddComponent<MeshRenderer>();
                metal.sharedMaterials=held.sharedMaterials;
                metal.renderingLayerMask=Puppet.InfantryLayer;
                metal.shadowCastingMode=ShadowCastingMode.Off;
            }
            draw=frame.gameObject.AddComponent<SkinnedMeshRenderer>();
            draw.sharedMesh=view;draw.sharedMaterials=skin.sharedMaterials;
            draw.bones=palette;draw.rootBone=frame;draw.quality=SkinQuality.Bone4;
            draw.localBounds=new Bounds(new(0,1,0),new(5,5,6));
            draw.updateWhenOffscreen=true;draw.shadowCastingMode=ShadowCastingMode.Off;
            draw.renderingLayerMask=Puppet.InfantryLayer;
        }
        catch{Dispose();throw;}
    }

    internal bool Show(GuardKey current,Runner r,bool optic,Link? measuredGrip=null)
    {
        if(disposed)return false;
        if(current!=key || !model || !source || !source.enabled || !source.gameObject.activeInHierarchy ||
           !mesh || !source.sharedMesh || source.sharedMesh.Pointer!=mesh.Pointer || !source.transform.IsChildOf(model) ||
           r.Shoulder || r.View.Shoulder || optic || !live[hand] || r.OriginKit)
            return Hide();
        var motion=InfantryCarry.Read(r,false);
        bool plasma=key.Avatar.Contains("_plasmagun_"),launcher=key.Avatar.Contains("_grenadelauncher_");
        if(replica && (!external || !mount || !external.enabled || !external.gameObject.activeInHierarchy ||
            !external.transform.IsChildOf(model) || !mount.sharedMesh || mount.sharedMesh.Pointer!=equipment.Pointer))return Hide();
        bool matching=key.Weapon.Contains(plasma?"plasma":launcher?"grenadelauncher":"lasgun",StringComparison.OrdinalIgnoreCase);
        bool solve=matching && key.Avatar.Contains(plasma?"_plasmagun_":"_lasgun_",StringComparison.Ordinal) && !replica && fitted!=null && !r.Servicing && !r.Cutting && r.Held>.999f &&
            ((plasma && r.Gun==Weapon.Plasma)||(!plasma && !launcher && r.Gun==Weapon.Lasgun));
        if(solve)fitted.Fit(motion.Around(r.Rifle.Shift).Attach(r.Rifle),plasma,launcher);
        var move=motion.Around(model.InverseTransformPoint(live[hand].position).N()*metres);
        // A verified live weapon frame includes the member-specific bore and grip calibration.
        // Preserve the relative transform between both palms and every attached part.
        if(!solve && measuredGrip.HasValue && !r.Servicing && !r.Cutting && r.Held>.999f &&
           r.Gun is Weapon.Lasgun or Weapon.Plasma)
        {
            var socket=measuredGrip.Value;
            if(!float.IsFinite(socket.Shift.LengthSquared()) || socket.Shift.Length()>3 ||
               !(Math.Abs(socket.Turn.LengthSquared()-1)<.001f))return Hide();
            var target=motion.Around(r.Rifle.Shift).Attach(r.Rifle);
            move=Link.Place(socket.Shift,target.Shift,N.Quaternion.Normalize(target.Turn*N.Quaternion.Conjugate(socket.Turn)));
        }
        var local=model.worldToLocalMatrix;
        if(replica)
        {
            var m=local*external.transform.localToWorldMatrix;
            replica.localPosition=move.Apply(m.MultiplyPoint3x4(Vector3.zero).N()*metres).U();
            replica.localRotation=move.Turn.U()*m.rotation;
            replica.localScale=m.lossyScale*metres;
        }
        for(int i=0;i<live.Length;i++)
        {
            if(!live[i])return Hide();
            var t=copy[i];
            if(solve && arm[i])
            {
                var p=fitted.Pose[i];
                float k=i==25?GuardArms.GunScale:GuardArms.BodyScale;
                t.localPosition=p.Apply(bind[i].MultiplyPoint3x4(Vector3.zero).N()*k).U();
                t.localRotation=p.Turn.U()*bind[i].rotation;
                t.localScale=bind[i].lossyScale*k;
            }
            else
            {
                var m=local*live[i].localToWorldMatrix;
                var p=m.MultiplyPoint3x4(Vector3.zero).N()*metres;
                t.localPosition=arm[i]?move.Apply(p).U():p.U();
                t.localRotation=arm[i]?move.Turn.U()*m.rotation:m.rotation;
                t.localScale=m.lossyScale*metres;
            }
        }
        if(!frame.gameObject.activeSelf)frame.gameObject.SetActive(true);
        return true;
    }
    internal bool Hide(){if(frame && frame.gameObject.activeSelf)frame.gameObject.SetActive(false);return false;}
    public void Dispose(){if(disposed)return;Hide();disposed=true;owned.Dispose();}
}
