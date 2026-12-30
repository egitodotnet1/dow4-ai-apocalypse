using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BepInEx;
using UnityEngine;
using Obj=UnityEngine.Object;

namespace AIATitans;

// In a walking build leave Claude's transforms, body and animation clock alone.
// For a rigid weapon bone, skin through its original transform followed by
// T(pivot) R(aim) T(-pivot). Both the actual vertices and the tip use R(aim).
internal sealed class Surfaces : IDisposable
{
    readonly Transform hull;
    readonly string marker;
    Parts rigid;
    Transform walk;
    SkinnedMeshRenderer skin;
    Mesh mesh;
    Vector3[] vertices;
    readonly Dictionary<string,Transform> pivots=new();
    readonly Dictionary<int,(Transform original,Transform driven)> swaps=new();
    bool attached;
    internal bool Walking => skin!=null;
    internal bool Visible => rigid!=null || (skin && skin.enabled && skin.gameObject.activeInHierarchy);
    internal Transform Pivot(string part)=>rigid!=null?rigid.Pivot(part):pivots[part];
    internal Vector3 Rim(string part,int id)=>rigid!=null?rigid.Rim(part,id):vertices[id];
    internal bool Sync()
    {
        if(rigid!=null)return !hull.Find(marker) && rigid.Sync();
        return walk && skin && skin.sharedMesh==mesh && walk.parent==hull;
    }
    internal Surfaces(Transform h,ModelSpec spec)
    {
        hull=h;
        marker="UAPort titan walk "+spec.Kind;
        walk=h.Find(marker);
        if(!walk){rigid=Parts.Create(h,spec);return;}
        try{Connect(spec);} catch{Dispose();throw;}
    }
    void Connect(ModelSpec spec)
    {
        string clip=Path.Combine(Paths.BepInExRootPath,"titanwalk",spec.Kind+".twk");
        if(!Plugin.IsFile(clip,spec.WalkHash))throw new InvalidDataException("walk clip changed "+spec.Kind);
        skin=walk.GetComponent<SkinnedMeshRenderer>();
        if(!skin || !(mesh=skin.sharedMesh) || !mesh.isReadable ||
           mesh.vertexCount!=spec.Bases[^1] || mesh.subMeshCount!=spec.Counts.Length)
            throw new InvalidOperationException("walk renderer mismatch");
        var v=mesh.vertices;
        using(var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            hash.AppendData(MemoryMarshal.AsBytes(v.AsSpan()));
            for(int i=0;i<spec.Counts.Length;i++){
                var a=mesh.GetTriangles(i);
                if(a.Length!=spec.Counts[i])throw new InvalidOperationException("walk indices");
                hash.AppendData(MemoryMarshal.AsBytes(a.AsSpan()));
                GC.KeepAlive(a);
            }
            if(Convert.ToHexString(hash.GetHashAndReset())!=spec.Geometry)
                throw new InvalidOperationException("walk vertex order or scale");
        }
        vertices=v.AsSpan().ToArray();
        GC.KeepAlive(v);
        var bones=skin.bones;
        var bind=mesh.bindposes;
        var weights=mesh.boneWeights;
        if(bones.Length!=spec.BoneCount || bind.Length!=bones.Length || weights.Length!=vertices.Length)
            throw new InvalidOperationException("walk skin layout");
        foreach(var section in spec.Sections)
        {
            int id=section.Bone;
            var original=bones[id];
            if(!original || original.name!="UAPort part "+id || original.parent!=walk ||
                !bind[id].isIdentity)throw new InvalidOperationException("unexpected gait joint "+id);
            foreach(var slot in spec.Slots)foreach(var p in slot.Ports)if(p.Part==section.Name)
                foreach(var i in p.Rim){
                    var w=weights[i];
                    if(w.boneIndex0!=id || w.weight0!=1f)throw new InvalidOperationException("nonrigid rim "+p.Id);
                }
            var pivot=new GameObject("UAPort TFX pivot "+section.Name).transform;
            pivots.Add(section.Name,pivot);
            pivot.SetParent(original,false);
            pivot.localPosition=Outlet.U(section.Pivot);
            if(section.Fixed)continue;
            var driven=new GameObject("UAPort TFX aim "+section.Name).transform;
            driven.SetParent(pivot,false);
            driven.localPosition=-pivot.localPosition;
            swaps.Add(id,(original,driven));
            bones[id]=driven;
        }
        attached=true;
        skin.bones=bones;
        var check=skin.bones;
        foreach(var pair in swaps)if(check[pair.Key]!=pair.Value.driven)
            throw new InvalidOperationException("walk binding readback failed");
    }
    public void Dispose()
    {
        if(rigid!=null){rigid.Dispose();rigid=null;return;}
        if(attached && skin && skin.sharedMesh==mesh)
        {
            var bones=skin.bones;
            foreach(var pair in swaps)
                if(pair.Key<bones.Length && bones[pair.Key]==pair.Value.driven && pair.Value.original)
                    bones[pair.Key]=pair.Value.original;
            skin.bones=bones;
        }
        attached=false;
        foreach(var p in pivots.Values)if(p)Obj.Destroy(p.gameObject);
        swaps.Clear();pivots.Clear();vertices=null;
    }
}
