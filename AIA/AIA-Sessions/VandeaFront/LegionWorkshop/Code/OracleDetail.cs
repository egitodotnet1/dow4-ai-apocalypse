// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Diagnostics;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using N3=System.Numerics.Vector3;
using UObject=UnityEngine.Object;
namespace Demeisen.Chaos;

// The coat and animated body are ready before the face. Build the optional
// sparse deformations on a detached copy. Switch a renderer only after all
// frames have round-tripped. Never write the native or fallback mesh.
internal sealed class OracleDetail {
    readonly record struct Change(int Vertex,Vector3 Position,Vector3 Normal);
    sealed class Queue : Iris.ISurface {
        internal Change[][] pending=new Change[384][];
        Change[] run;
        int i;
        public void Begin(int n,int vertices){run=new Change[n];i=0;}
        public void Put(int v,N3 p,N3 n){
            run[i++]=new Change(v,new Vector3(p.X,p.Y,p.Z),new Vector3(n.X,n.Y,n.Z));
        }
        public void End(int s){
            if(i!=run.Length)throw new InvalidDataException("shape size");
            pending[s]=run;
        }
    }
    internal readonly Library Extra;
    internal readonly Iris Face;
    internal Mesh Shell{get;private set;}
    Mesh next;
    int index,frame=-1;
    readonly int vertices;
    Queue queue;
    Change[] previous=Array.Empty<Change>();
    Il2CppStructArray<Vector3> position,normal;
    internal OracleDetail(Mesh baseMesh,Library rig){
        var path=Path.Combine(Plugin.Dir,"Legion","Detail");
        string clip=Path.Combine(path,"Oracle.pose");
        if(Recipe.Digest(clip)!=SurfaceProof.OracleCast)throw new InvalidDataException("Oracle casts");
        Extra=Library.Load(clip);
        if(!rig.Parent.AsSpan().SequenceEqual(Extra.Parent)||rig.Scaled!=Extra.Scaled)
            throw new InvalidDataException("Oracle skeleton");
        try{
            string map=Path.Combine(path,"U054_215.eye");
            if(Recipe.Digest(map)!=SurfaceProof.Iris)throw new InvalidDataException("Oracle surface bank");
            if(!baseMesh||!baseMesh.isReadable||baseMesh.blendShapeCount!=0)throw new InvalidDataException("base surface");
            vertices=baseMesh.vertexCount;
            queue=new Queue();
            using var f=File.OpenRead(map);
            Face=new Iris(f,vertices,rig,Extra,queue);
            next=UObject.Instantiate(baseMesh);
            if(!next||next==baseMesh||next.vertexCount!=vertices)throw new InvalidDataException("detached surface");
            next.name="AIA Oracle · lids, eyes and pistons";
            next.hideFlags=HideFlags.HideAndDontSave;
        }catch(Exception e){
            if(next==baseMesh)next=null;
            Reset();Plugin.Warn("Oracle surface unavailable",e);
        }
    }
    void Reset(){
        if(next)UObject.Destroy(next);
        next=null;queue=null;previous=Array.Empty<Change>();
        position=null;normal=null;
    }
    internal void Unload(){
        Reset();
        if(Shell)UObject.Destroy(Shell);
        Shell=null;
    }
    internal void Advance(int current){
        if(!next||frame==current)return;
        frame=current;
        try{
            long begin=Stopwatch.GetTimestamp();
            long budget=Math.Max(1,Stopwatch.Frequency/1200);
            if(position==null){
                position=new Il2CppStructArray<Vector3>(vertices);
                normal=new Il2CppStructArray<Vector3>(vertices);
            }
            int limit=Math.Min(index+6,Face.Count);
            do{
                foreach(var q in previous){position[q.Vertex]=default;normal[q.Vertex]=default;}
                var run=queue.pending[index];
                foreach(var q in run){position[q.Vertex]=q.Position;normal[q.Vertex]=q.Normal;}
                next.AddBlendShapeFrame("Bell_"+index,100f,position,normal,null);
                previous=run;
                queue.pending[index++]=null;
                if(next.blendShapeCount!=index)throw new InvalidDataException("Oracle deformations");
            }while(index<limit&&Stopwatch.GetTimestamp()-begin<budget);
            if(index==Face.Count){
                Shell=next;next=null;Reset();
                Plugin.Logbook.LogInfo($"Chaos | Oracle surface {index} channels, {vertices} vertices");
            }
        }catch(Exception e){Reset();Plugin.Warn("Oracle sparse surface",e);}
    }
}
internal sealed class EyesOnBody {
    readonly OracleDetail detail;
    readonly float[] latest,sent;
    bool rejected,visible;
    internal EyesOnBody(OracleDetail state){
        detail=state;
        int n=state.Face?.Count??0;
        latest=new float[n];sent=new float[n];
    }
    internal void Update(SkinnedMeshRenderer skin,Mesh basic,Carrier weapon,Player control,float distance){
        if(rejected||latest.Length==0||weapon==null||!skin||!skin.isVisible||!weapon.Visible)return;
        try{
            bool near=distance<(visible?470f*470f:395f*395f);
            if(near)detail.Advance(Time.frameCount);
            if(!detail.Shell)return;
            var target=near?detail.Shell:basic;
            if(weapon.Current!=target||skin.sharedMesh!=target){
                if(weapon.Current!=basic&&weapon.Current!=detail.Shell)return;
                if(weapon.Active?.Fit?.kit!="lw_oracle.base")return;
                skin.sharedMesh=target;
                if(skin.sharedMesh!=target)throw new InvalidDataException("Oracle surface swap");
                weapon.Current=target;Array.Fill(sent,-1f);
            }
            visible=near;
            if(!near)return;
            control.Eyes(detail.Face,latest);
            for(int j=0;j<latest.Length;j++){
                float q=latest[j];
                if(q==sent[j]||(MathF.Abs(sent[j]-q)<.065f&&q>0&&q<100))continue;
                skin.SetBlendShapeWeight(j,q);
                sent[j]=q;
            }
        }catch(Exception e){
            rejected=true;
            if(skin&&basic&&(skin.sharedMesh==detail.Shell||skin.sharedMesh==basic)){
                skin.sharedMesh=basic;weapon.Current=basic;
            }
            Plugin.Warn("Oracle detail fallback",e);
        }
    }
}
