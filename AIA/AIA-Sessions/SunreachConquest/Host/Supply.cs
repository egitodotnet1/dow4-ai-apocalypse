// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using N=System.Numerics;
namespace Demeisen.F30.Bore;

// Everything here belongs to the local inspection. The four finishes are read-only references
// to the actual hull and are never cloned, assigned new parameters or disposed here.
internal sealed class Carrier:IDisposable
{
    readonly GameObject[] levels=new GameObject[3];
    readonly Mesh[] meshes=new Mesh[12];
    readonly MeshRenderer[] draws=new MeshRenderer[12];
    int shown=-1;
    bool disposed;
    internal int Sightings {get;private set;}
    internal int Frames {get;private set;}
    internal float MaxError {get;private set;}
    internal int Active=>shown;

    internal static Vector3 Vec(N.Vector3 v)=>new(v.X,v.Y,v.Z);
    internal static N.Vector3 Point(Vector3 v)=>new(v.x,v.y,v.z);

    internal static GameObject Add(Transform parent,string key)
    {
        var node=new GameObject("F30."+key);
        try
        {
            node.SetActive(false);
            node.hideFlags=HideFlags.DontSave;
            node.layer=parent.gameObject.layer;
            node.transform.SetParent(parent,false);
            return node;
        }
        catch {Object.Destroy(node);throw;}
    }

    static Dictionary<string,Material> Lookup(Transform root)
    {
        var finishes=new Dictionary<string,Material>();
        foreach(var surface in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            foreach(var paint in surface.sharedMaterials)
            {
                if(!paint||!paint.name.StartsWith("AIA F30 ",StringComparison.Ordinal))continue;
                var key=paint.name.Substring(8);
                if(finishes.TryGetValue(key,out var first)&&first!=paint)
                    throw new InvalidDataException("Ambiguous surface "+key);
                finishes[key]=paint;
            }
        return finishes;
    }

    internal Carrier(Transform parent,Release origin,Transform materials)
    {
        try
        {
            var list=Round.Decode();
            var colors=Lookup(materials);
            var attitude=Quaternion.LookRotation(Vec(origin.Direction),Vec(origin.Up));
            for(int i=0;i<levels.Length;i++)
            {
                var node=levels[i]=Add(parent,"Shot."+i);
                node.transform.localRotation=attitude;
                for(int k=0;k<4;k++)
                {
                    var part=list[i][k];
                    int slot=i*4+k;
                    var item=Add(node.transform,part.Finish);
                    var mesh=meshes[slot]=new Mesh();
                    mesh.name=item.name;
                    mesh.hideFlags=HideFlags.HideAndDontSave;
                    mesh.vertices=Array.ConvertAll(part.Positions,Vec);
                    mesh.normals=Array.ConvertAll(part.Normals,Vec);
                    mesh.uv=Array.ConvertAll(part.Tex,t=>new Vector2(t.X,t.Y));
                    mesh.triangles=part.Indices;
                    mesh.RecalculateBounds();
                    mesh.RecalculateTangents();
                    if(mesh.vertexCount!=part.Positions.Length||mesh.GetIndexCount(0)!=part.Indices.Length||
                       !colors.TryGetValue(part.Finish,out var metal)||!metal)
                        throw new InvalidDataException("Missing projectile surface "+part.Finish);
                    mesh.UploadMeshData(true);
                    item.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var draw=draws[slot]=item.AddComponent<MeshRenderer>();
                    draw.shadowCastingMode=ShadowCastingMode.Off;
                    draw.sharedMaterial=metal;
                    if(draw.sharedMaterial!=metal)throw new InvalidDataException("Shot assignment");
                    item.SetActive(true);
                }
            }
        }
        catch {Dispose();throw;}
    }

    internal void Move(in Flight state,int level)
    {
        if(disposed||level<0||level>=levels.Length)throw new InvalidOperationException("Invalid round");
        if(shown>=0)
        {
            for(int i=0;i<4;i++)
                if(draws[4*shown+i].isVisible){++Sightings;break;}
        }
        int next=state.Flying?level:-1;
        if(shown!=next&&shown>=0)levels[shown].SetActive(false);
        if(next>=0)
        {
            var node=levels[next];
            var desired=Vec(state.Nose);
            node.transform.localPosition=desired;
            if(shown!=next)node.SetActive(true);
            float error=Vector3.Distance(node.transform.localPosition,desired);
            float direction=Vector3.Angle(node.transform.localRotation*Vector3.forward,Vec(state.Direction));
            if(!(error<.002f && direction<.1f))throw new InvalidOperationException("Projectile drift");
            MaxError=Math.Max(MaxError,error);
            ++Frames;
        }
        shown=next;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        foreach(var obj in levels)if(obj){obj.SetActive(false);Object.Destroy(obj);}
        foreach(var mesh in meshes)if(mesh)Object.Destroy(mesh);
    }
}
