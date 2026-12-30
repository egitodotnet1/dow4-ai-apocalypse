using System;
using System.IO;
using Princeps.Ground;
using Princeps.Transit;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using static Princeps.Sunreach.Metric;
using N=System.Numerics;

namespace Princeps.Sunreach;

// One visible crew member, no actor clones. Exterior and first person share
// the skeleton, with the helmet and sight-obscuring equipment culled in first.
internal sealed class HelmSeat:IDisposable
{
    readonly Transform parent;
    readonly HelmBook book;
    readonly uint mask;
    Body standard,live;
    bool retired;
    internal SeatMotion Motion=>live?.Pose;
    internal string Failure {get;private set;}
    internal bool UniformReady=>standard!=null;
    internal HelmSeat(Transform frame,uint layerMask,HelmBook fits)
    {
        parent=frame;mask=layerMask;book=fits;
    }
    static void Need(bool ok)
    {
        if(!ok)throw new InvalidDataException("Unmatched flight crew");
    }

    sealed class Body:IDisposable
    {
        internal readonly Objects Local=new();
        internal SeatMotion Pose {get;private set;}
        readonly Transform frame;
        Transform[] links;
        SkinnedMeshRenderer renderer;
        Mesh inside,outside;
        bool first,disposed,drawing;
        internal Body(Transform anchor)
        {
            try
            {
                frame=Local.Make("Flight crew",anchor.gameObject.layer).transform;
                frame.SetParent(anchor,false);
                frame.gameObject.SetActive(false);
            }
            catch{Local.Dispose();throw;}
        }
        internal void Dress(HelmBook.Wear suit,N.Vector2[] uvs,N.Vector4[] factors,byte[] ids,uint layers,
            Material borrow=null,N.Vector3[] normals=null)
        {
            int n=uvs.Length;
            Need(factors.Length==n&&ids.Length==4*n);
            var uv=new Vector2[n];var weight=new BoneWeight[n];
            var normal=normals==null?null:new Vector3[n];
            for(int i=0;i<n;i++)
            {
                uv[i]=new Vector2(uvs[i].X,uvs[i].Y);
                if(normal!=null)normal[i]=Point(normals[i]);
                var w=factors[i];
                weight[i]=new BoneWeight{boneIndex0=ids[i*4],boneIndex1=ids[i*4+1],
                    boneIndex2=ids[i*4+2],boneIndex3=ids[i*4+3],
                    weight0=w.X,weight1=w.Y,weight2=w.Z,weight3=w.W};
            }
            Dress(suit,uv,weight,layers,borrow,normal);
        }
        internal void Dress(HelmBook.Wear suit,Vector2[] uv,BoneWeight[] weights,uint layers,
            Material material,Vector3[] normal)
        {
            Need(suit!=null&&suit.Vertices.Length==uv.Length&&uv.Length==weights.Length&&material);
            Pose=suit.Motion;
            links=new Transform[Pose.Links.Length];
            var palette=new Il2CppReferenceArray<Transform>(links.Length);
            var bind=new Matrix4x4[links.Length];
            for(int i=0;i<links.Length;i++)
            {
                var t=Local.Make("Operator "+i,frame.gameObject.layer).transform;
                palette[i]=links[i]=t;t.SetParent(frame,false);
                bind[i]=Matrix4x4.identity;
            }
            var p=new Vector3[uv.Length];
            for(int j=0;j<p.Length;j++)p[j]=Point(Pose.Scale*suit.Vertices[j]);
            Mesh Make(int[] triangles,string name)
            {
                var mesh=Local.Keep(new Mesh());
                mesh.name=name;
                mesh.vertices=p;mesh.uv=uv;
                mesh.bindposes=bind;mesh.boneWeights=weights;
                mesh.triangles=triangles;
                if(normal!=null&&normal.Length==p.Length)mesh.normals=normal;
                else mesh.RecalculateNormals();
                mesh.RecalculateTangents();mesh.RecalculateBounds();
                Need(mesh.vertexCount==p.Length&&mesh.GetIndexCount(0)==triangles.Length);
                mesh.UploadMeshData(true);return mesh;
            }
            outside=Make(suit.Exterior,"Pilot suit");
            inside=Make(suit.Cockpit,"Pilot view");
            renderer=frame.gameObject.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh=outside;renderer.sharedMaterial=material;
            renderer.bones=palette;renderer.rootBone=frame;
            renderer.quality=SkinQuality.Bone4;
            renderer.renderingLayerMask=layers;
            renderer.updateWhenOffscreen=false;
            renderer.allowOcclusionWhenDynamic=false;
            renderer.receiveShadows=true;
            Bounds();
        }
        void Bounds()=>renderer.localBounds=new Bounds(new(0,5,9.18f),new(2.96f,3.22f,3.10f));
        internal bool Present(in HelmInput feed,float seconds,bool eyes)
        {
            if(disposed||!frame||!renderer||!Pose.Step(feed,seconds))return false;
            if(!drawing||first!=eyes)
            {
                first=eyes;
                renderer.sharedMesh=first?inside:outside;
                Bounds();
                renderer.shadowCastingMode=first?ShadowCastingMode.Off:ShadowCastingMode.TwoSided;
            }
            var pose=Pose.Links;
            for(int i=0;i<links.Length;i++)
                links[i].SetLocalPositionAndRotation(Point(pose[i].Offset),Spin(pose[i].Rotation));
            if(!drawing)frame.gameObject.SetActive(true);
            drawing=true;return true;
        }
        internal void Hide()
        {
            if(drawing&&frame)frame.gameObject.SetActive(false);
            drawing=false;
            Pose?.Clear();
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;Hide();Local.Dispose();
        }
    }
    // Build a separate display mesh from the flight-ready Cadian fit.
    // No live unit is reassigned. Both views use the very same skeleton.
    internal void Prepare(InfantrySkin skin,Material coat)
    {
        if(retired||book==null||skin==null||!coat||standard!=null)return;
        try
        {
            var fit=book.Bind("Cadian",HelmCrew.Regular,skin.Position,skin.Triangles);
            Need(fit!=null&&skin.Regular&&skin.Joints==fit.Motion.Links.Length);
            standard=new Body(parent);
            standard.Dress(fit,skin.UV,skin.Influence,skin.Indices,mask,coat,skin.Normal);
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            Failure="pilot "+e.GetType().Name;
            standard?.Dispose();standard=null;
            Record.Fault("cockpit uniform",e);
        }
    }
    internal void Hide(){live?.Hide();live=null;}
    internal void Reset(){Hide();standard?.Pose?.Clear();}
    internal void Independent(in HelmInput input,float dt,bool first)
    {
        if(retired||standard==null)return;
        live=standard;
        if(!live.Present(input,dt,first))Hide();
    }
    public void Dispose()
    {
        if(retired)return;
        retired=true;Reset();standard?.Dispose();standard=null;
    }
}
