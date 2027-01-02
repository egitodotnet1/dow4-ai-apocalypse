// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Upload one bounded triangle batch per active tint. No Unity object per muzzle flash or spark.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using V=System.Numerics.Vector3;
using Object=UnityEngine.Object;
namespace Demeisen.Chaos;
internal static partial class WarpView {
    static Task<LightMap> loading;
    static Texture2D sheet;
    static readonly Dictionary<int,Emission> batches=new();
    static bool failed;
    sealed class Emission {
        internal GameObject Go;
        internal Mesh M;
        internal Material Ink;
        internal MeshRenderer Draw;
        Il2CppStructArray<Vector3> points;
        Il2CppStructArray<Vector2> uv;
        Il2CppStructArray<int> faces;
        internal void Delete(){
            if(Go)Object.Destroy(Go);
            if(M)Object.Destroy(M);
            if(Ink)Object.Destroy(Ink);
            Go=null;M=null;Ink=null;Draw=null;
        }
        void Create(Lines.Group g){
            Delete();
            Go=new GameObject("Chaos | fire "+g.RGB.ToString("x6"));
            Go.hideFlags=HideFlags.HideAndDontSave;
            M=new Mesh{name=Go.name,hideFlags=HideFlags.HideAndDontSave};
            M.MarkDynamic();
            Ink=SurfaceMaterial(sheet,"Weapon "+g.RGB.ToString("x6"),true,false);
            Ink.hideFlags=HideFlags.HideAndDontSave;
            Vector3 c=new(g.Tint.X,g.Tint.Y,g.Tint.Z);Color tint=new(c.x,c.y,c.z,1);
            if(Ink.HasProperty("_UnlitColor"))Ink.SetColor("_UnlitColor",tint);
            else{
                Ink.SetColor("_BaseColor",tint);
                if(Ink.HasProperty("_EmissiveColor"))Ink.SetColor("_EmissiveColor",tint);
            }
            Go.AddComponent<MeshFilter>().sharedMesh=M;
            Draw=Go.AddComponent<MeshRenderer>();
            Draw.sharedMaterial=Ink;Draw.shadowCastingMode=ShadowCastingMode.Off;
            Draw.receiveShadows=false;Draw.enabled=false;
        }
        internal void Flush(Lines.Group g){
            int n=g?.V.Count??0;
            if(n==0){if(Draw&&Draw.enabled)Draw.enabled=false;return;}
            if(!Draw||!M||!Ink||!Go)Create(g);
            if(points==null||points.Length<n){
                int capacity=Math.Min(Lines.Capacity,Mathf.NextPowerOfTwo(Math.Max(n,512)));
                points=new(capacity);uv=new(capacity);faces=new(capacity*3/2);
            }
            var xyz=points.AsSpan();var map=uv.AsSpan();var idx=faces.AsSpan();
            for(int j=0;j<n;j++){
                var a=g.V[j];xyz[j]=new Vector3(a.P.X,a.P.Y,a.P.Z);map[j]=new Vector2(a.Tex.X,a.Tex.Y);
            }
            int m=g.Faces.Count;
            for(int j=0;j<m;j++)idx[j]=g.Faces[j];
            M.Clear(false);
            M.SetVertices(points,0,n);M.SetUVs(0,uv,0,n);
            M.SetTriangles(faces,0,m,0,true,0);
            Draw.enabled=true;
        }
    }
    internal static bool PrepareTraces(){
        if(bank==null||failed)return false;
        if(loading==null&& !sheet){
            var source=bank;
            loading=Task.Run(()=>new LightMap(source));
        }
        return true;
    }
    internal static bool AllowTraces(){
        if(failed||bank==null)return false;
        if(sheet&&shader&&shader.isSupported)return true;
        if(!PrepareTraces()||loading!=null&&!loading.IsCompleted)return false;
        try{
            if(!shader||!shader.isSupported){
                shader=Shader.Find("HDRP/Unlit");
                if(!shader||!shader.isSupported)shader=Shader.Find("HDRP/Lit");
            }
            if(!shader||!shader.isSupported)return false;
            if(!sheet){
                var map=loading.GetAwaiter().GetResult();
                var t=new Texture2D(LightMap.Width,LightMap.Height,TextureFormat.RGBA32,false,false);
                t.name="Chaos | shots";t.hideFlags=HideFlags.HideAndDontSave;
                t.wrapMode=TextureWrapMode.Clamp;t.filterMode=FilterMode.Bilinear;
                t.LoadRawTextureData(map.Data);t.Apply(false,true);
                var test=SurfaceMaterial(t,"Weapons",true,false);Object.Destroy(test);
                sheet=t;loading=null;
                Plugin.Logbook.LogInfo($"Chaos | firing atlas {LightMap.Rows} masks, {LightMap.Bands} stops, {shader.name}");
            }
            return true;
        }catch(Exception e){DisableTraces(e);return false;}
    }
    internal static void Flush(Lines frame){
        foreach(var g in frame.Paint.Values){
            if(g.V.Count==0&&!batches.ContainsKey(g.RGB))continue;
            if(!batches.TryGetValue(g.RGB,out var b))batches[g.RGB]=b=new Emission();
            b.Flush(g);
        }
    }
    internal static void ForgetTraces(){
        foreach(var m in batches.Values)m.Delete();
        batches.Clear();
    }
    internal static void DisableTraces(Exception e){
        failed=true;ForgetTraces();Plugin.Warn("custom firing geometry inactive, native effects retained",e);
    }
}

