using System;
using Princeps.Field;
using Princeps.Ground;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Princeps.Sunreach;

// Owner supplies the selected BoardingParty.Member, never a new soldier.
internal sealed class BoardingView:IDisposable
{
    readonly Objects owned=new();
    readonly BoardingParty.Member member;
    readonly BoardingEye eye;
    readonly Transform frame;
    readonly Transform[] joints;
    readonly int native;
    bool disposed;
    internal BoardingView(BoardingParty.Member selected,Transform parent,int layer)
    {
        member=selected;
        native=selected.Soldier.Native;
        var skin=selected.Motion.Skin;
        if(!parent || !selected.Figure || selected.Soldier.Side!=1 || !selected.Soldier.Alive)
            throw new ArgumentException("Missing Guard");
        eye=new BoardingEye(skin);
        var src=selected.Figure.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if(!src || !src.sharedMesh || src.sharedMesh.vertexCount!=skin.Position.Length ||
           !src.sharedMaterial)throw new ArgumentException("Missing clothing");
        try
        {
            frame=owned.Make("Embarked Guard",layer).transform;
            frame.SetParent(parent,false);
            frame.gameObject.SetActive(false);
            var mesh=owned.Keep(UnityEngine.Object.Instantiate<Mesh>(src.sharedMesh));
            if(skin.Regular)mesh.vertices=Array.ConvertAll(eye.Grip(),p=>p.U());
            Il2CppStructArray<int> list=eye.Faces;
            mesh.SetTriangles(list,0,false);
            if(skin.Regular){mesh.RecalculateNormals();mesh.RecalculateTangents();}
            joints=new Transform[skin.Joints];
            var bones=new Il2CppReferenceArray<Transform>(joints.Length);
            for(int j=0;j<joints.Length;j++)
            {
                var t=owned.Make("Joint "+j,layer).transform;
                t.SetParent(frame,false);
                bones[j]=joints[j]=t;
            }
            var draw=frame.gameObject.AddComponent<SkinnedMeshRenderer>();
            draw.bones=bones;draw.rootBone=frame;
            draw.sharedMesh=mesh;draw.sharedMaterial=src.sharedMaterial;
            draw.localBounds=new Bounds(new(0,1,0),new(5,5,6));
            draw.shadowCastingMode=ShadowCastingMode.Off;
            draw.updateWhenOffscreen=true;
            draw.renderingLayerMask=Puppet.InfantryLayer;
        }
        catch{Dispose();throw;}
    }
    internal bool Show(BoardingParty.Member current,Runner r,bool optic)
    {
        if(disposed)return false;
        if(current!=member || !member.Soldier.Alive || native!=member.Soldier.Native || !member.Figure ||
            !eye.Fit(member.Motion,r,optic))return Hide();
        var rest=member.Motion.Skin.Rest;
        for(int i=0;i<joints.Length;i++)
        {
            var k=eye.Palette[i];
            joints[i].SetLocalPositionAndRotation(k.Offset(rest[i]).U(),k.Turn.U());
        }
        if(!frame.gameObject.activeSelf)frame.gameObject.SetActive(true);
        return true;
    }
    internal bool Hide(){if(frame && frame.gameObject.activeSelf)frame.gameObject.SetActive(false);return false;}
    public void Dispose(){if(disposed)return;Hide();disposed=true;owned.Dispose();}
}
