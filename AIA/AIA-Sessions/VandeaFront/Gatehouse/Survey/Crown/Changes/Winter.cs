// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using NorthVandea;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Obj=UnityEngine.Object;

namespace DoW4AIATerrain;
internal static partial class Work {
    static bool Snow=>Selected==Survey.Map;
    static bool VerifiedSnow=>Snow && AppDomain.CurrentDomain.GetData("aia.north-vandea.survey") as string==Survey.Geometry;
    static bool winterAttempted;
    static Dw4Frost film;
    static readonly Dictionary<string,Material> palettes=new(StringComparer.Ordinal);
    static readonly List<Mesh> parts=new();
    static readonly List<Texture2D> paint=new();
    static readonly Transform[] doors=new Transform[2];
    static Camera exposed;
    static float originalFar,usedFar;
    static void BeginSnow(MeshRenderer renderer){
        if(!VerifiedSnow||winterAttempted)return;
        winterAttempted=true;
        try{
            byte[] Asset(string name,int length){
                string file=Path.Combine(Plugin.Dir,"Detail",name);
                if(new FileInfo(file).Length!=length)throw new InvalidDataException("Wrong snow size "+name);
                return File.ReadAllBytes(file);
            }
            if(Dw4Frost.TryCreate(Selected,Survey.Geometry,_gm,Asset("Wind-snow.rgba",22369620),
                                  Asset(alpineGround?"Filter.rgba":"Surface.rgba",5592404),alpineGround,out film,out string note)){
                renderer.sharedMaterial=film.Copy;
                Plugin.L.LogInfo("North Vandea 16 m frost and terrain mask ready");
            }
            else Plugin.L.LogWarning("North Vandea base snow retained • "+note);
        }catch(Exception e){
            Plugin.L.LogWarning("North Vandea detail unavailable • "+e.Message);
        }
    }
    static void WingDepth(){
        var cam=Camera.main;
        if(!cam||!VerifiedSnow)return;
        if(cam!=exposed){
            ResetDepth();
            exposed=cam;originalFar=cam.farClipPlane;
        }
        const float minimum=6400f;
        if(cam.farClipPlane<minimum){cam.farClipPlane=minimum;usedFar=minimum;}
    }
    static void ResetDepth(){
        if(exposed&&usedFar>0&&Math.Abs(exposed.farClipPlane-usedFar)<.01f)exposed.farClipPlane=originalFar;
        exposed=null;usedFar=0;
    }
    static void EndSnow(){
        EndWood();
        EndPaving();
        ResetFoundations();
        SectorBounds=null;
        ResetDepth();
        doors[0]=doors[1]=null;
        foreach(var item in parts)if(item)Obj.Destroy(item);
        foreach(var item in palettes.Values)if(item)Obj.Destroy(item);
        foreach(var item in paint)if(item)Obj.Destroy(item);
        parts.Clear();palettes.Clear();paint.Clear();
        film?.Dispose();film=null;winterAttempted=false;
        ReleaseChart();
    }
    static Material WinterFinish(string key,ColourBank book){
        if(palettes.TryGetValue(key,out var result))return result;
        var mat=Lit();
        if(!mat)throw new InvalidDataException("Missing terrain shader");
        palettes.Add(key,mat);
        var tx=WinterSheet(key,book);
        tx.name="Vandea "+key;
        tx.anisoLevel=8;tx.filterMode=FilterMode.Trilinear;
        mat.name="North Vandea / "+key;
        mat.SetTexture("_BaseColorMap",tx);mat.SetColor("_BaseColor",Color.white);
        if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.2f);
        if(mat.HasProperty("_Metallic"))mat.SetFloat("_Metallic",0f);
        if(key=="nv_carrier"||key=="nv_pylon"){
            mat.SetColor("_BaseColor",key=="nv_carrier"?new Color(.75f,.81f,.86f):new Color(.84f,.86f,.9f));
            if(mat.HasProperty("_Metallic"))mat.SetFloat("_Metallic",.23f);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.29f);
        }else if(key.StartsWith("nv_local",StringComparison.Ordinal)){
            mat.SetColor("_BaseColor",new Color(.97f,1.02f,1.09f));
            if(mat.HasProperty("_Metallic"))mat.SetFloat("_Metallic",.155f);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.26f);
        }else FinishStone(key,mat);
        return mat;
    }
    static void WinterObjects(){
        ResetFoundations();
        if(!VerifiedSnow)throw new InvalidDataException("Missing accepted North Vandea plan");
        var root=_ground.transform;
        var mask=_ground.GetComponent<MeshRenderer>().renderingLayerMask;
        using var book=TryPaint();
        using var stream=new FileStream(Path.Combine(Plugin.Dir,"ua8_objects.bin"),FileMode.Open,
                                        FileAccess.Read,FileShare.Read,262144,FileOptions.SequentialScan);
        bool seats=false,bastions=false,numbers=false;
        var total=DriftStream.Load(stream,part=>{
            seats|=part.Palette=="nv_seats";
            bastions|=part.Palette=="nv_ramparts";
            numbers|=part.Palette=="nv_tally";
            var surface=WinterFinish(part.Palette,book);
            var geo=new Mesh();parts.Add(geo);geo.name="North Vandea • "+part.Id;
            int count=part.VertexCount;
            var f=part.Data;
            var v=new Vector3[count];var n=new Vector3[count];var uv=new Vector2[count];
            for(int i=0,j=3*count,k=6*count;i<count;i++,j+=3,k+=2){
                int a=3*i;
                v[i]=new Vector3(f[a],f[a+1],f[a+2]);
                n[i]=new Vector3(f[j],f[j+1],f[j+2]);
                uv[i]=new Vector2(f[k],f[k+1]);
            }
            if(count>65534)geo.indexFormat=IndexFormat.UInt32;
            geo.vertices=(Il2CppStructArray<Vector3>)v;
            geo.normals=(Il2CppStructArray<Vector3>)n;
            geo.uv=(Il2CppStructArray<Vector2>)uv;
            geo.triangles=(Il2CppStructArray<int>)part.Indices;
            geo.RecalculateTangents();geo.RecalculateBounds();
            geo.UploadMeshData(true);
            var go=new GameObject("AIA_UA_"+part.Id);go.layer=_ground.layer;
            go.transform.SetParent(root,false);
            go.AddComponent<MeshFilter>().sharedMesh=geo;
            var draw=go.AddComponent<MeshRenderer>();
            if(part.Palette=="nv_firs")pineBackup.Add(draw);
            draw.sharedMaterial=surface;draw.renderingLayerMask=mask;draw.receiveShadows=true;
            if(part.Palette.StartsWith("nv_summits_",StringComparison.Ordinal)||
               part.Palette.StartsWith("nv_spruce_",StringComparison.Ordinal))
                draw.shadowCastingMode=ShadowCastingMode.Off;
            if(part.Id=="nv_gate_w"){doors[0]=go.transform;go.SetActive(false);}
            if(part.Id=="nv_gate_s"){doors[1]=go.transform;go.SetActive(false);}
            bool w=part.Id.EndsWith("__wdoor",StringComparison.Ordinal);
            if(w||part.Id.EndsWith("__sdoor",StringComparison.Ordinal)){
                Transform shutter=doors[w?0:1];
                if(!shutter)throw new InvalidDataException("Missing shutter at "+part.Id);
                go.transform.SetParent(shutter,false);
            }
        });
        Travel();
        stoneReady=seats&&bastions&&numbers&&doors[0]&&doors[1];
        BeginWood(mask);
        if(book!=null)Plugin.L.LogInfo($"North Vandea compressed albedo • {book.Used}/{book.Contents.Count} pages");
        Plugin.L.LogInfo($"North Vandea visible • {total.Groups} sectors, {total.Materials} shared materials, {total.Faces} triangles");
    }
    // Offsets are relative to the same fixed parent. An uncommissioned sill is open.
    // The map owns authority and only publishes confirmed state. No terrain query here.
    static void Travel(){
        if(!Snow||!_ground)return;
        var data=AppDomain.CurrentDomain.GetData("aia.north-vandea.leaves") as float[];
        for(int i=0;i<2;i++){
            var t=doors[i];if(!t)continue;
            bool armed=data?.Length==4&&float.IsFinite(data[i])&&VerifiedSnow;
            float h=armed?Math.Clamp(data[i],-50.25f,0f):-50.25f;
            bool visible=armed&&data[2+i]>0&&h> -50.24f;
            if(t.gameObject.activeSelf!=visible)t.gameObject.SetActive(visible);
            if(visible&&Math.Abs(t.localPosition.y-h)>.0001f)t.localPosition=new Vector3(0,h,0);
        }
    }
    static void WinterFloor(Terrain[] tiles){
        float y=tiles[0].GetPosition().y;
        float floor=MathF.Floor((_h.Min()-4f)/8f)*8f;
        if(y<=floor)return;
        foreach(var t in tiles)
            if(Math.Abs(t.GetPosition().y-y)>.04f)throw new InvalidDataException("Uneven winter tile roots");
        foreach(var t in tiles){
            var p=t.GetPosition();
            t.transform.position=new Vector3(p.x,floor,p.z);
            t.Flush();
        }
    }
    static void WinterTransfer(Terrain[] tiles){
        WinterFloor(tiles);
        float low=tiles[0].GetPosition().y,sy=tiles[0].terrainData.size.y;
        var field=HeightField(tiles,low,ref sy);
        float span=2f*_half*_s,x0=_ox-_s*_half,z0=-(_oz+_s*_half);
        const int size=TileSurface.Size;
        var pixels=TileSurface.Transfer(field,low,sy);
        WallSurface platforms=GetFoundations(pixels,low,sy);
        if(platforms!=null){
            try {
                int cells=Terrace.Fit(pixels,low,sy);
                Plugin.L.LogInfo("North Vandea • steel landing supports "+cells);
            }catch(Exception fault){
                AppDomain.CurrentDomain.SetData(Gallery.Key,null);
                Plugin.L.LogWarning("North Vandea • unconfirmed upper floor • "+fault.Message);
            }
        }
        var buffer=new Texture2D(size,size,TextureFormat.RFloat,false,true);
        var previous=RenderTexture.active;
        try{
            buffer.wrapMode=TextureWrapMode.Clamp;buffer.filterMode=FilterMode.Bilinear;
            buffer.SetPixelData((Il2CppStructArray<float>)pixels,0,0);
            buffer.Apply(false,true);
            Stretch(tiles,span);
            foreach(var t in tiles){
                var d=t.terrainData;var p=t.GetPosition();int res=d.heightmapResolution;
                var auxiliary=RenderTexture.GetTemporary(d.heightmapTexture.descriptor);
                try{
                    float k=(size-1f)/(size*span);
                    var scale=new Vector2(d.size.x,d.size.z)*(k*res/(res-1));
                    var offset=new Vector2(p.x-x0,p.z-z0)*k+new Vector2(.5f/size,.5f/size)-scale*(.5f/res);
                    Graphics.Blit(buffer,auxiliary,scale,offset);
                    RenderTexture.active=auxiliary;
                    d.CopyActiveRenderTextureToHeightmap(new RectInt(0,0,res,res),new Vector2Int(0,0),TerrainHeightmapSyncControl.HeightAndLod);
                    d.SyncHeightmap();
                }finally{
                    RenderTexture.active=previous;
                    RenderTexture.ReleaseTemporary(auxiliary);
                }
            }
        }finally{
            RenderTexture.active=previous;
            Obj.Destroy(buffer);
        }
        VerifyY(tiles,field);
        CheckFoundations(tiles,platforms);
    }
}
