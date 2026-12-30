// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Demeisen.F30.Rig;

internal sealed class MeshFactory
{
    static void Edges(Part module,Mesh output)
    {
        if (module.EdgeFile==null)return;
        Validate.Require(!output.HasVertexAttribute(VertexAttribute.TexCoord3),"Occupied edge channel");
        var data=new Vector3[module.Vertices];
        var packed=MemoryMarshal.Cast<byte,Vector3>(module.EdgeBytes().AsSpan());
        Validate.Require(packed.Length==module.EdgeCount,"Blade mask length");
        packed.CopyTo(data.AsSpan(module.EdgeStart,module.EdgeCount));
        Il2CppStructArray<Vector3> uv=data;
        output.SetUVs(3,uv);
        Validate.Require(output.GetVertexAttributeDimension(VertexAttribute.TexCoord3)==3,"Lost edge mask");
    }

    internal Mesh Create(Part module,Machine machine,Bounds bounds)
    {
        using var lease=new FileStream(module.File,FileMode.Open,FileAccess.Read,FileShare.Read);
        module.Inspect(machine);
        var mesh=new Mesh();
        try
        {
            mesh.name="AIA F30 "+Path.GetFileName(module.File);
            mesh.hideFlags=HideFlags.HideAndDontSave;
            HullReader.Populate(mesh,lease,machine,module);
            Validate.Require(mesh.vertexCount==module.Vertices && mesh.subMeshCount==module.Materials.Length &&
               mesh.bindposes.Length==machine.Joints && mesh.isReadable,"Imported skin layout");
            for(int i=0;i<mesh.subMeshCount;++i)
                Validate.Require(mesh.GetIndexCount(i)==module.IndexCounts[i],"Incorrect material boundary");
            Validate.Require(mesh.HasVertexAttribute(VertexAttribute.Normal) &&
                mesh.HasVertexAttribute(VertexAttribute.TexCoord0) && mesh.HasVertexAttribute(VertexAttribute.BlendWeight) &&
                mesh.HasVertexAttribute(VertexAttribute.BlendIndices),"Required vertex channels");
            Edges(module,mesh);
            mesh.RecalculateTangents();
            Validate.Require(mesh.GetVertexAttributeDimension(VertexAttribute.Tangent)==4,"Tangent stream");
            mesh.bounds=bounds;
            mesh.UploadMeshData(true);
            return mesh;
        }
        catch { Object.Destroy(mesh); throw; }
    }
}

internal sealed class Visuals : IDisposable
{
    readonly Payload data;
    readonly Coatings materials;
    readonly MeshFactory factory;
    internal readonly Mesh[][] Shells=new Mesh[3][];
    internal readonly Bounds Bounds;
    internal readonly int StageCount;
    internal int WorkDone {get; private set;}
    internal bool Ready=>!disposed && WorkDone==StageCount;
    internal int Textures=>materials.LoadedSheets;
    internal int Finishes=>materials.LoadedFinishes;
    bool disposed;

    internal Visuals(Payload payload,Bounds bounds,Princeps.Sunreach.Copper copper)
    {
        data=payload;
        Bounds=bounds;
        factory=new MeshFactory();
        materials=new Coatings(payload.Table,copper);
        StageCount=payload.Table.Sheets.Length+payload.Table.Finishes.Length;
        for(int i=0;i<3;++i)
        {
            Shells[i]=new Mesh[data.Levels[i].Length];
            StageCount+=Shells[i].Length;
        }
    }

    // One sheet, material or mesh at a time on the Unity thread. A failed load never becomes visible.
    internal bool Stage()
    {
        if (disposed)throw new ObjectDisposedException(nameof(Visuals));
        if (Ready)return true;
        try
        {
            StageNext(WorkDone);
            ++WorkDone;
            return Ready;
        }
        catch { Dispose(); throw; }
    }

    void StageNext(int i)
    {
        if(i<data.Table.Sheets.Length) { materials.Warm(i); return; }
        i-=data.Table.Sheets.Length;
        if(i<data.Table.Finishes.Length) { materials.Get(i); return; }
        i-=data.Table.Finishes.Length;
        for (int level=2;level>=0;--level)
        {
            if (i<Shells[level].Length)
            {
                Shells[level][i]=factory.Create(data.Levels[level][i],data.Skeleton,Bounds);
                return;
            }
            i-=Shells[level].Length;
        }
        throw new InvalidOperationException("Assembly order");
    }

    internal void Mount(SkinnedMeshRenderer target,int level,int index,Transform root,
        Il2CppReferenceArray<Transform> bones)
    {
        if (!Ready || !target || !root || bones.Length!=data.Skeleton.Joints)
            throw new InvalidOperationException("Unready renderer");
        var slots=data.Levels[level][index].Materials;
        var assigned=new Il2CppReferenceArray<Material>(slots.Length);
        for(int j=0;j<slots.Length;++j)assigned[j]=materials.Get(slots[j]);
        target.enabled=false;
        target.bones=bones;
        target.rootBone=root;
        target.sharedMesh=Shells[level][index];
        target.sharedMaterials=assigned;
        target.localBounds=Bounds;
        target.quality=SkinQuality.Bone1;
        target.updateWhenOffscreen=false;
        var seen=target.sharedMaterials;
        Validate.Require(target.sharedMesh==Shells[level][index] && target.bones.Length==bones.Length &&
            target.rootBone==root && seen.Length==assigned.Length,"Incomplete renderer");
        for(int j=0;j<seen.Length;++j)Validate.Require(seen[j]==assigned[j],"Copied material");
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        foreach(var group in Shells)
        {
            foreach(var mesh in group) if(mesh) Object.Destroy(mesh);
            Array.Clear(group,0,group.Length);
        }
        materials.Dispose();
    }
}
