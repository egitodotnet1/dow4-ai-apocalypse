using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Demeisen.F30.Rig;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using N=System.Numerics;
using U=UnityEngine.Object;
using static Princeps.Sunreach.Metric;

namespace Princeps.Sunreach;

// A plate fixed to a single transform can use a normal renderer. Keep the
// many small articulated groups on the same original rig and material table.
internal sealed class Plating:IDisposable
{
    sealed record Surface(Mesh Mesh,int Joint,int[] Materials,N.Matrix4x4 Bind);
    readonly List<Surface>[] surfaces={new(),new(),new()};
    readonly Payload data;
    readonly Coatings paint;
    readonly Bounds bounds;
    readonly Queue<(int Band,Part File)> jobs=new();
    Task<PlateBatch> reading;
    int current,piece;
    bool disposed;
    internal int StageCount {get;}
    internal int WorkDone {get;private set;}
    internal bool Ready=>!disposed&&WorkDone==StageCount;
    internal bool Waiting=>reading!=null&&!reading.IsCompleted&&
        WorkDone>=data.Table.Sheets.Length+data.Table.Finishes.Length;

    internal Plating(Payload payload,Bounds box,Copper finish)
    {
        bounds=box;
        data=payload;
        paint=new Coatings(payload.Table,finish);
        for(int level=2;level>=0;level--)
            foreach(var part in payload.Levels[level])jobs.Enqueue((level,part));
        StageCount=data.Table.Sheets.Length+data.Table.Finishes.Length+jobs.Count;
        Prepare();
    }

    void Prepare()
    {
        if(!jobs.TryDequeue(out var item)){reading=null;return;}
        current=item.Band;
        piece=0;
        var rig=data.Skeleton;
        reading=Task.Run(()=>new PlateBatch(item.File,rig));
    }

    internal void Stage()
    {
        if(Ready||Waiting)return;
        int n=WorkDone;
        if(n<data.Table.Sheets.Length)paint.Warm(n);
        else if((n-=data.Table.Sheets.Length)<data.Table.Finishes.Length)paint.Get(n);
        else
        {
            var plan=reading.GetAwaiter().GetResult();
            var section=plan.Pieces[piece++];
            var mesh=Bake(plan,section);
            surfaces[current].Add(new(mesh,section.Joint,section.Materials.ToArray(),
                section.Joint<0?N.Matrix4x4.Identity:plan.Bind[section.Joint]));
            if(piece<plan.Pieces.Length)return;
            Prepare();
        }
        WorkDone++;
    }

    static Matrix4x4 ConvertBind(in N.Matrix4x4 b)=>new(
        new Vector4(b.M11,b.M12,b.M13,b.M14),new Vector4(b.M21,b.M22,b.M23,b.M24),
        new Vector4(b.M31,b.M32,b.M33,b.M34),new Vector4(b.M41,b.M42,b.M43,b.M44));

    static void Populate(Mesh mesh,PlateBatch plan,PlateBatch.Piece section)
    {
        int count=section.Source.Length;
        if(count>65000)mesh.indexFormat=IndexFormat.UInt32;
        var verts=new Il2CppStructArray<Vector3>(count);
        var normals=new Il2CppStructArray<Vector3>(count);
        var texture=new Il2CppStructArray<Vector2>(count);
        var points=verts.AsSpan();
        var axes=normals.AsSpan();
        var uv=texture.AsSpan();
        var src=plan.Vertices;
        for(int i=0;i<count;i++)
        {
            ref readonly var v=ref src[section.Source[i]];
            points[i]=Point(v.P);
            axes[i]=Point(v.Normal);
            uv[i]=new Vector2(v.Uv.X,v.Uv.Y);
        }
        mesh.vertices=verts;
        mesh.normals=normals;
        mesh.uv=texture;
        mesh.subMeshCount=section.Draw.Count;
        for(int i=0;i<section.Draw.Count;i++)
        {
            Il2CppStructArray<int> triangles=section.Draw[i];
            mesh.SetTriangles(triangles,i,false);
            if(mesh.GetIndexCount(i)!=section.Draw[i].Length)throw new InvalidDataException("Material count");
        }
        if(section.Joint<0)
        {
            var bind=new Matrix4x4[plan.Bind.Length];
            for(int i=0;i<bind.Length;i++)bind[i]=ConvertBind(plan.Bind[i]);
            mesh.bindposes=bind;
            var weights=new Il2CppStructArray<BoneWeight>(count);
            var attached=weights.AsSpan();
            for(int i=0;i<count;i++)
                attached[i]=new BoneWeight{boneIndex0=src[section.Source[i]].Joint,weight0=1};
            mesh.boneWeights=weights;
        }
        if(section.Blade)EdgeChannel(mesh,plan.Module,section.Source);
    }

    static void EdgeChannel(Mesh mesh,Part part,int[] map)
    {
        var channel=new Il2CppStructArray<Vector3>(map.Length);
        var uv=channel.AsSpan();
        var marks=MemoryMarshal.Cast<byte,Vector3>(part.EdgeBytes().AsSpan());
        uv.Clear();
        for(int i=0;i<map.Length;i++)
        {
            int src=map[i]-part.EdgeStart;
            if((uint)src<(uint)marks.Length)uv[i]=marks[src];
        }
        mesh.SetUVs(3,channel);
        if(mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord3)!=3)
            throw new InvalidDataException("Blade mask");
    }

    Mesh Bake(PlateBatch plan,PlateBatch.Piece section)
    {
        var mesh=new Mesh();
        try
        {
            mesh.name=$"F30 L{current} {Path.GetFileName(plan.Module.File)} J{section.Joint}";
            mesh.hideFlags=HideFlags.HideAndDontSave;
            Populate(mesh,plan,section);
            mesh.RecalculateTangents();
            if(mesh.vertexCount!=section.Source.Length||mesh.subMeshCount!=section.Draw.Count||
                mesh.GetVertexAttributeDimension(VertexAttribute.Tangent)!=4)
                throw new InvalidDataException("Missing shell data");
            if(section.Joint>=0)mesh.RecalculateBounds();
            else mesh.bounds=bounds;
            mesh.UploadMeshData(true);
            return mesh;
        }
        catch {U.Destroy(mesh);throw;}
    }

    internal Renderer[] Mount(int level,Transform root,Transform[] palette,
        Il2CppReferenceArray<Transform> joints,out int faces)
    {
        if(!Ready||joints.Length!=data.Skeleton.Joints)throw new InvalidOperationException("Shell assembly");
        var parts=surfaces[level];
        var render=new Renderer[parts.Count];
        faces=0;
        for(int i=0;i<parts.Count;i++)
        {
            var p=parts[i];
            Renderer view;
            if(p.Joint<0)
            {
                var skin=Item(root,p.Mesh.name).gameObject.AddComponent<SkinnedMeshRenderer>();
                view=skin;
                skin.enabled=false;
                skin.bones=joints;
                skin.rootBone=root;
                skin.sharedMesh=p.Mesh;
                skin.localBounds=bounds;
                skin.quality=SkinQuality.Bone1;
                skin.updateWhenOffscreen=false;
            }
            else
            {
                var node=Item(palette[p.Joint],p.Mesh.name);
                node.localPosition=Point(p.Bind.Translation);
                node.localRotation=Spin(N.Quaternion.Normalize(N.Quaternion.CreateFromRotationMatrix(p.Bind)));
                node.gameObject.AddComponent<MeshFilter>().sharedMesh=p.Mesh;
                view=node.gameObject.AddComponent<MeshRenderer>();
                view.enabled=false;
            }
            var assigned=new Il2CppReferenceArray<Material>(p.Materials.Length);
            for(int j=0;j<p.Materials.Length;j++)
            {
                assigned[j]=paint.Get(p.Materials[j]);
                faces+=(int)p.Mesh.GetIndexCount(j)/3;
            }
            view.sharedMaterials=assigned;
            view.allowOcclusionWhenDynamic=false;
            render[i]=view;
        }
        int required=0;
        foreach(var part in data.Levels[level])required+=part.Triangles;
        if(required!=faces)throw new InvalidDataException("Incomplete hull");
        return render;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        foreach(var tier in surfaces)
        {
            foreach(var p in tier)if(p.Mesh)U.Destroy(p.Mesh);
            tier.Clear();
        }
        reading=null;
        jobs.Clear();
        paint.Dispose();
    }
}
