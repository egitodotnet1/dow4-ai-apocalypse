// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object=UnityEngine.Object;
using Visit=Demeisen.F30.Lander.Session;
namespace Demeisen.F30.Interior;

// Read the installed skin's bind matrices. The optimized prefab only exposes six anchors.
// Create transforms and passive renderers under our own deck. No entity or animator is cloned.
internal sealed class Wardrobe:IDisposable
{
    readonly SkinnedMeshRenderer[] outfits=new SkinnedMeshRenderer[3];
    readonly Dictionary<string,Transform> joints=new(StringComparer.Ordinal);
    GameObject person;
    bool disposed;
    int current=-1;
    internal bool Ready {get;private set;}
    internal Transform Root=>person?person.transform:throw new InvalidOperationException("No crew root");

    static Transform Child(Transform parent,string name)
    {
        var child=new GameObject(name);
        try
        {
            child.hideFlags=HideFlags.DontSave;
            child.layer=parent.gameObject.layer;
            var t=child.transform;
            t.SetParent(parent,false);
            return t;
        }
        catch {Object.Destroy(child);throw;}
    }

    Transform Branch(string path)
    {
        if(joints.TryGetValue(path,out var prior))return prior;
        int cut=path.LastIndexOf('/');
        var parent=Branch(cut<0?"":path.Substring(0,cut));
        var bone=Child(parent,path.Substring(cut+1));
        joints.Add(path,bone);
        return bone;
    }

    static float Distance(Matrix4x4 a,Matrix4x4 b)
    {
        float peak=0;
        for(int i=0;i<16;i++)peak=Math.Max(peak,Math.Abs(a[i]-b[i]));
        return peak;
    }

    static Matrix4x4[] Bind(Mesh mesh)
    {
        var input=mesh.bindposes;
        if(input==null||input.Length!=Selection.Paths.Length)
            throw new InvalidDataException("Native bind poses unavailable");
        var result=new Matrix4x4[input.Length];
        for(int i=0;i<result.Length;i++)result[i]=input[i];
        return result;
    }

    Il2CppReferenceArray<Transform> Bones(Matrix4x4[] bind)
    {
        var paths=Selection.Paths;
        var result=new Il2CppReferenceArray<Transform>(paths.Length);
        joints.Add("",Root);
        for(int i=0;i<paths.Length;i++)result[i]=Branch(paths[i]);
        for(int i=0;i<paths.Length;i++)
        {
            string key=paths[i];
            var bone=result[i];
            int at=key.LastIndexOf('/');
            int parent=at<0?-1:Array.IndexOf(paths,key.Substring(0,at));
            if(parent<0&&key!=Selection.Root[0])
                throw new InvalidDataException("Unresolved parent of "+key);
            var local=bind[i].inverse;
            if(parent>=0)local=bind[parent]*local;
            var position=new Vector3(local.m03,local.m13,local.m23);
            var rotation=local.rotation;
            if(!(Distance(Matrix4x4.TRS(position,rotation,Vector3.one),local)<.0005f))
                throw new InvalidDataException("Nonrigid native joint "+key);
            bone.SetLocalPositionAndRotation(position,rotation);
        }
        float peak=0;
        var inverse=Root.worldToLocalMatrix;
        for(int i=0;i<paths.Length;i++)
            peak=Math.Max(peak,Distance(inverse*result[i].localToWorldMatrix*bind[i],Matrix4x4.identity));
        if(!(peak<.001f))throw new InvalidDataException("Mismatch at rest "+peak);
        Visit.NoteCrew(FormattableString.Invariant($"skeleton={paths.Length} matrices={peak:F7}"));
        return result;
    }

    void Outfit(int tier,Mesh mesh,Material material,Il2CppReferenceArray<Transform> bones)
    {
        var t=Child(Root,"AIA.Crew."+tier);
        var skin=t.gameObject.AddComponent<SkinnedMeshRenderer>();
        outfits[tier]=skin;
        skin.enabled=false;
        skin.bones=bones;
        skin.rootBone=joints[Selection.Root[tier]];
        skin.sharedMesh=mesh;
        skin.sharedMaterial=material;
        skin.localBounds=new Bounds(Vector3.zero,new Vector3(10,12,10));
        skin.quality=SkinQuality.Bone4;
        skin.updateWhenOffscreen=false;
        if(skin.sharedMesh!=mesh||skin.sharedMaterial!=material||skin.rootBone!=joints[Selection.Root[tier]])
            throw new InvalidOperationException("Changed native body assignment");
        var installed=skin.bones;
        if(installed.Length!=bones.Length)throw new InvalidOperationException("Lost native influences");
        for(int i=0;i<installed.Length;i++)
            if(installed[i]!=bones[i])throw new InvalidOperationException("Changed influence "+i);
        Visit.NoteCrew($"assigned {tier} mesh={mesh.name} vertices={mesh.vertexCount} material={material.name}");
    }

    internal void Attach(Transform deck,Library source)
    {
        if(disposed||person||!deck||!source.Poll())throw new InvalidOperationException("Bad deck attachment");
        try
        {
            person=Child(deck,"AIA.F30.Mechanicus").gameObject;
            person.SetActive(false);
            Visit.NoteCrew("installed reference ready");
            var near=source.Shape(0);
            var bind=Bind(near);
            var bones=Bones(bind);
            for(int k=0;k<outfits.Length;k++)
            {
                var shape=k==0?near:source.Shape(k);
                if(k>0)
                {
                    var other=Bind(shape);
                    for(int i=0;i<bind.Length;i++)
                    {
                        // Specific unused slots in the coarse skins are identities in the game.
                        // The independent fit checked the original weights and all rendered points.
                        var expected=Array.IndexOf(Unweighted.Identity[k],i)>=0?Matrix4x4.identity:bind[i];
                        if(!(Distance(other[i],expected)<.0005f))
                            throw new InvalidDataException("Changed binds across detail levels");
                    }
                }
                Outfit(k,shape,source.Colour(k),bones);
            }
            Ready=true;
        }
        catch {Dispose();throw;}
    }

    internal SkinnedMeshRenderer Wear(int tier)
    {
        if(!Ready||!person)throw new InvalidOperationException("Missing visual");
        if(current!=tier)
        {
            if(current>=0)outfits[current].enabled=false;
            outfits[tier].enabled=true;
            current=tier;
            Visit.NoteCrew("selected "+tier);
        }
        var item=outfits[tier];
        if(!item||!item.enabled||!item.sharedMesh||item.sharedMesh.vertexCount!=Selection.Vertices[tier])
            throw new InvalidOperationException("Native visual lost");
        return item;
    }

    internal void Show()
    {
        if(!person.activeSelf)
        {
            person.SetActive(true);
            Visit.NoteCrew("posed");
        }
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Ready=false;
        if(person)
        {
            person.SetActive(false);
            try
            {
                foreach(var item in outfits)
                    if(item)
                    {
                        item.enabled=false;
                        item.sharedMesh=null;
                        item.sharedMaterial=null;
                    }
            }
            finally {Object.Destroy(person);}
        }
        joints.Clear();
        person=null;
    }
}
