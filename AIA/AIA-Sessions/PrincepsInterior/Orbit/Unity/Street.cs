using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Demeisen.F30.Rig;
using N=System.Numerics;
using U=UnityEngine.Object;
using static Princeps.Sunreach.Metric;

namespace Princeps.Sunreach;

internal static class Metric
{
    internal static Vector3 Point(N.Vector3 p)=>new(p.X,p.Y,p.Z);
    internal static N.Vector3 Number(Vector3 p)=>new(p.x,p.y,p.z);
    internal static Quaternion Spin(N.Quaternion q)=>new(q.X,q.Y,q.Z,q.W);
    internal static N.Quaternion Number(Quaternion q)=>new(q.x,q.y,q.z,q.w);

    internal static Transform Item(Transform parent,string name)
    {
        var o=new GameObject(name);
        try
        {
            o.hideFlags=HideFlags.DontSave;
            var t=o.transform;
            if(parent)
            {
                o.layer=parent.gameObject.layer;
                t.SetParent(parent,false);
            }
            return t;
        }
        catch {U.Destroy(o);throw;}
    }

    internal static void Place(Transform t,Demeisen.F30.Rig.Pose p)
    {
        t.localPosition=Point(p.Position);
        t.localRotation=Spin(p.Rotation);
    }
}

// Static district meshes share one opaque HDRP material. Only the flexible lines and
// the three water passes are CPU-deformed. Rigid machinery uses the same joints as shot tracing.
internal sealed class Street : IDisposable
{
    readonly Transform mount;
    readonly Mesh mesh;
    readonly MeshRenderer renderer;
    readonly int slot,level,count;
    readonly N.Vector3 low,high;
    readonly StreetFile.Point[] rest;
    readonly Vector3[] moving,normals;
    readonly Il2CppStructArray<Vector3> posUpload,normUpload;
    bool shown;
    double last=-1;

    internal Street(Transform parent,StreetFile.Leaf leaf,Copper finishes)
    {
        slot=leaf.Slot;level=leaf.Detail;
        count=leaf.Indices.Length/3;
        mount=Item(parent,$"F30.{leaf.Zone:00}.{level}.{slot}.{leaf.Surface}");
        try
        {
            int n=leaf.Vertices.Length;
            bool flexible=slot>=307;
            if(flexible)rest=leaf.Vertices;
            mesh=new Mesh{name=mount.name,hideFlags=HideFlags.HideAndDontSave};
            if(n>65000)mesh.indexFormat=IndexFormat.UInt32;
            if(flexible)mesh.MarkDynamic();
            var p=new Vector3[n];var v=new Vector3[n];var uv=new Vector2[n];
            // A second UV set in actual metres. The atlas continues to supply pigment,
            // so long walls and little floor tiles get the same casting grain.
            var surfaceUV=leaf.Surface==0?new Vector2[n]:null;
            for(int i=0;i<n;i++)
            {
                ref var x=ref leaf.Vertices[i];
                p[i]=Point(x.Position);v[i]=Point(x.Normal);uv[i]=new Vector2(x.UV.X,x.UV.Y);
                if(surfaceUV!=null)
                {
                    var a=x.Position;
                    var b=N.Vector3.Abs(x.Normal);
                    float u=b.X>b.Z&&b.X>b.Y?a.Z:a.X;
                    float t=b.Y>Math.Max(b.X,b.Z)?a.Z:a.Y;
                    surfaceUV[i]=new Vector2(u,t)*(Parade.Scale/3.1f);
                }
            }
            Il2CppStructArray<Vector3> positions=p,vertexNormals=v;
            mesh.vertices=positions; mesh.normals=vertexNormals; mesh.uv=uv;
            if(surfaceUV!=null)mesh.uv2=surfaceUV;
            mesh.triangles=leaf.Indices;
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            var limits=mesh.bounds;
            var center=Number(limits.center);
            var extent=Number(limits.extents);
            low=center-extent;high=center+extent;
            if(flexible)
            {
                var b=limits;b.Expand(slot>309?3.75f:.65f);
                mesh.bounds=b;
                moving=p;normals=v;
                posUpload=positions;normUpload=vertexNormals;
            }
            else mesh.UploadMeshData(true);
            var node=mount.gameObject;
            var surface=node.AddComponent<MeshFilter>();
            surface.sharedMesh=mesh;
            renderer=node.AddComponent<MeshRenderer>();
            renderer.enabled=false;
            renderer.sharedMaterial=finishes[leaf.Surface];
            renderer.shadowCastingMode=leaf.Surface!=0||level==2?ShadowCastingMode.Off:ShadowCastingMode.TwoSided;
            renderer.receiveShadows=true;
            renderer.allowOcclusionWhenDynamic=false;
            if(mesh.vertexCount!=n||!surface.sharedMesh||renderer.sharedMaterial!=finishes[leaf.Surface])
                throw new InvalidDataException("F30 lost draw "+mount.name);
        }
        catch{Dispose();throw;}
    }

    internal int Draw(Vector3 eye,int band,Works plant,double t)
    {
        // Eye and bounds are both in bind space. Thresholds below are in physical metres.
        // The IL2CPP player ships a broken Bounds.Internal_SqrDistance thunk.
        var local=Number(eye);
        float d=N.Vector3.DistanceSquared(local,N.Vector3.Clamp(local,low,high))*(Parade.Scale*Parade.Scale);
        float threshold=level switch {0=>float.MaxValue,1=>shown?63:54,_=>shown?21:17};
        bool live=d<threshold*threshold && (band==0 || level==0 || band==1&&level<=1);
        if(shown!=live)
        {
            renderer.enabled=live;
            shown=live;
            last=-1;
        }
        if(!shown)return 0;
        if(slot==19)Place(mount,plant.Helm);
        else if(slot>=300 && slot<=306)Place(mount,plant.Metals[slot-300]);
        else if(rest!=null && d<45*45 && (last<0 || t-last>=(d<16*16?.016:.045)))
        {
            Deform(plant,t);
            last=t;
        }
        return count;
    }

    void Deform(Works plant,double clock)
    {
        float t=(float)(clock%1800);
        for(int i=0;i<rest.Length;i++)
        {
            ref readonly StreetFile.Point v=ref rest[i];
            N.Vector3 p=v.Position,n=v.Normal;
            switch(slot)
            {
                case 307:
                    p.Y+=plant.Rise(p,clock,out n);
                    break;
                case 308:
                    float fall=Math.Clamp((p.Z-12.819f)*1.81f,0,1);
                    p.X+=fall*fall*(.011f*MathF.Sin(24*p.Y+15*t)+.28f*plant.Wave.X);
                    p.Z+=fall*fall*.26f*plant.Wave.Y;
                    break;
                case 309:
                    float h=plant.Rise(p,clock,out n);
                    p.Y+=h+.024f*MathF.Sin(21*p.X+17*p.Z+19*t);
                    break;
                default:
                    p=plant.Flex(v.Position);
                    n=plant.FlexNormal(v.Position,n);
                    break;
            }
            moving[i]=Point(p);normals[i]=Point(n);
        }
        MarshalPoints(moving,posUpload);
        MarshalPoints(normals,normUpload);
        mesh.vertices=posUpload;
        mesh.normals=normUpload;
    }

    static void MarshalPoints(Vector3[] src,Il2CppStructArray<Vector3> dest)
    {
        src.AsSpan().CopyTo(dest.AsSpan());
    }

    public void Dispose()
    {
        if(renderer)renderer.enabled=false;
        if(mount)U.Destroy(mount.gameObject);
        if(mesh)U.Destroy(mesh);
    }
}
