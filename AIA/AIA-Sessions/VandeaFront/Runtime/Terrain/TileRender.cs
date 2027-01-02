// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using NorthVandea;
using UnityEngine;
using UnityEngine.SceneManagement;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Obj=UnityEngine.Object;

namespace DoW4AIATerrain;

internal static partial class Work {
    static string SectorBounds;
    static bool alpineGround;
    static void ReleaseChart(){
        if(!alpineGround)return;
        alpineGround=false;
        var current=_gm;_gm=null;
        if(current)DropMaterial(current);
    }
    static CliffFace BeginChart(){
        if(_gm)return null;
        string root=Path.Combine(Plugin.Dir,"Detail");
        try{
            var layout=CliffFace.Load(Selected,Survey.Geometry,root,out var ink);
            if(layout!=null){
                _gm=GroundMat(Path.Combine(root,"Alpine.dxt"),ink);
                alpineGround=true;
                return layout;
            }
        }catch(Exception e){
            ReleaseChart();
            Plugin.L.LogWarning("North Vandea planar ground retained • "+e.Message);
        }
        _gm=GroundMat(Path.Combine(Plugin.Dir,"ua8_ground.dxt"));
        return null;
    }
    static bool TrySnowSectors(Terrain reference,out MeshRenderer parent,bool allowPaving=true){
        parent=null;
        SectorBounds=null;
        if(!VerifiedSnow)return false;
        GameObject group=null;
        try{
            var quilt=new SnowSector(_n,_half,_s,_ox,_oz,_h);
            const int count=SnowSector.Count;
            var input=new SnowSector.Sample[count];
            var v=new Vector3[count];
            var normal=new Vector3[count];
            var tangent=new Vector4[count];
            var uv=new Vector2[count];
            var metres=new Vector2[count];
            var scratch=new byte[SnowSector.Cells*SnowSector.Cells];
            var ix=(Il2CppStructArray<int>)quilt.Indices;
            var chart=BeginChart();
            group=new GameObject("AIA_UA_ground");
            SceneManager.MoveGameObjectToScene(group,reference.gameObject.scene);
            group.layer=reference.gameObject.layer;
            group.SetActive(false);
            uint mask=reference.renderingLayerMask;
            for(int x=0;x<SnowSector.Cuts;x++)for(int z=0;z<SnowSector.Cuts;z++){
                quilt.Fill(x,z,input);
                chart?.Apply(x,z,input);
                for(int k=0;k<count;k++){
                    var a=input[k];
                    v[k]=new Vector3(a.Vertex.X,a.Vertex.Y,a.Vertex.Z);
                    normal[k]=new Vector3(a.Normal.X,a.Normal.Y,a.Normal.Z);
                    tangent[k]=new Vector4(a.Tangent.X,a.Tangent.Y,a.Tangent.Z,a.Tangent.W);
                    uv[k]=new Vector2(a.UV.X,a.UV.Y);
                }
                string name="AIA_UA_ground_"+x+"_"+z;
                var mesh=new Mesh();
                parts.Add(mesh);
                mesh.name=name;
                mesh.vertices=(Il2CppStructArray<Vector3>)v;
                mesh.normals=(Il2CppStructArray<Vector3>)normal;
                mesh.tangents=(Il2CppStructArray<Vector4>)tangent;
                mesh.uv=(Il2CppStructArray<Vector2>)uv;
                bool first=x==0&&z==0;
                var tile=first?group:new GameObject(name);
                if(!first){tile.layer=group.layer;tile.transform.SetParent(group.transform,false);}
                var filter=tile.AddComponent<MeshFilter>();
                var mr=tile.AddComponent<MeshRenderer>();
                mr.renderingLayerMask=mask;
                mr.receiveShadows=true;
                mr.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On;
                if(first){
                    parent=mr;
                    mr.sharedMaterial=_gm;
                    BeginSnow(mr);
                    if(allowPaving&&chart!=null)BeginPaving();
                }
                if(paved!=null)SurfacePatches(mesh,mr,input,quilt.Indices,ix,scratch,metres);
                else{
                    mesh.triangles=ix;
                    if(!first)mr.sharedMaterial=parent.sharedMaterial;
                }
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                filter.sharedMesh=mesh;
            }
            if(paved!=null)Plugin.L.LogInfo($"North Vandea paving • {pavedSectors} sectors +{pavedPasses} sections • {slabs.format}/{script.format}");
            if(chart!=null)Plugin.L.LogInfo("North Vandea contours • 8K sampled across the actual slopes");
            SectorBounds=FormattableString.Invariant($"64 terrain sectors, height {quilt.Low:F2} to {quilt.High:F2}");
            _ground=group;
            _mesh=null;
            group.SetActive(true);
            return true;
        } catch(Exception e){
            bool retry=allowPaving&&paved!=null;
            if(group){group.SetActive(false);Obj.Destroy(group);}
            EndSnow();
            _ground=null;
            parent=null;
            SectorBounds=null;
            if(retry){
                Plugin.L.LogWarning("North Vandea retries sectors without paving • "+e.Message);
                return TrySnowSectors(reference,out parent,false);
            }
            Plugin.L.LogWarning("North Vandea keeps the continuous terrain renderer • "+e.Message);
            return false;
        }
    }
}
