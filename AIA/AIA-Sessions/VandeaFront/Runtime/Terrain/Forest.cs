// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using NorthVandea;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using V4=System.Numerics.Vector4;
using Obj=UnityEngine.Object;
namespace DoW4AIATerrain;

internal static partial class Work {
    static Woodland forest;
    static readonly List<MeshRenderer> pineBackup=new();
    static bool staticTrees=true;
    static void SetBackup(bool visible){
        if(staticTrees==visible)return;
        staticTrees=visible;
        foreach(var r in pineBackup)if(r)r.enabled=visible;
    }
    static void EndWood(){
        forest?.Dispose();forest=null;
        pineBackup.Clear(); staticTrees=true;
    }
    static void BeginWood(uint mask){
        if(!VerifiedSnow||pineBackup.Count==0||forest!=null)return;
        try{
            if(!SystemInfo.supportsInstancing||!SystemInfo.SupportsTextureFormat(TextureFormat.BC7))return;
            forest=new Woodland();
            forest.Load(Path.Combine(Plugin.Dir,"Detail","Conifers.bin"),_ground.layer,mask);
            Plugin.L.LogInfo($"North Vandea • {TreeBank.Trees} winter conifers ready, {pineBackup.Count} groups on standby");
        }catch(Exception e){
            EndWood();Plugin.L.LogWarning("Winter silhouettes retained • "+e.Message);
        }
    }
    internal static void DrawWood(){
        if(forest==null)return;
        try{
            bool drew=VerifiedSnow&&_ground&&_ground.activeInHierarchy&&forest.Submit(Camera.main);
            SetBackup(!drew);
        }catch(Exception e){
            SetBackup(true);
            EndWood();
            Plugin.L.LogWarning("Winter tree fallback • "+e.Message);
        }
    }

    sealed class Woodland:IDisposable {
        readonly Material[] surfaces=new Material[TreeBank.Pages],chosen=new Material[TreeBank.Parts];
        readonly Texture2D[] maps=new Texture2D[TreeBank.Pages];
        readonly Mesh[] shapes=new Mesh[TreeBank.Parts];
        readonly Matrix4x4[] models=new Matrix4x4[TreeBank.Trees];
        readonly Il2CppStructArray<Matrix4x4>[] slots=new Il2CppStructArray<Matrix4x4>[TreeBank.Groups];
        const int Batch=511;
        TreeSort order;
        Shader shader;
        int layer;
        Camera previous;
        public void Dispose(){
            foreach(var asset in shapes)if(asset)Obj.Destroy(asset);
            foreach(var asset in surfaces)if(asset)Obj.Destroy(asset);
            foreach(var asset in maps)if(asset)Obj.Destroy(asset);
            previous=null;
        }
        internal void Load(string path,int terrainLayer,uint terrainMask){
            layer=terrainLayer;
            // The shipped non-generic drawing call uses the pipeline default.
            // A custom receiver mask must keep the map's regular renderers.
            if(terrainMask!=RenderingLayerMask.defaultRenderingLayerMask.value)
                throw new InvalidDataException("Custom terrain illumination layers");
            shader=Shader.Find("HDRP/Lit");
            if(!shader||!shader.isSupported)throw new InvalidDataException("Missing HDRP foliage surface");
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan);
            var bank=TreeBank.Read(input,WoodPin.Hash,Edition.Ground,Bind,Create);
            order=new TreeSort(bank);
            for(int i=0;i<models.Length;i++){
                var t=bank.Seed[i];
                models[i]=Matrix4x4.TRS(new Vector3(t.X,t.Y,t.Z),Quaternion.AngleAxis(t.Yaw*Mathf.Rad2Deg,Vector3.up),
                                        new Vector3(t.Width,t.Height,t.Width));
            }
            for(int i=0;i<slots.Length;i++)
                slots[i]=new Il2CppStructArray<Matrix4x4>(Math.Min(Batch,bank.Copies[i/3]));
        }
        void Bind(int i,TreeBank.Page sheet){
            int w=sheet.Size;
            var tx=maps[i]=new Texture2D(w,w,TextureFormat.BC7,true,false);
            if(!tx||tx.format!=TextureFormat.BC7||tx.width!=w||tx.height!=w)
                throw new InvalidDataException("Foliage texture format");
            tx.name="Vandea • wood "+i;
            tx.anisoLevel=4;tx.filterMode=FilterMode.Trilinear;tx.wrapMode=TextureWrapMode.Repeat;
            tx.LoadRawTextureData((Il2CppStructArray<byte>)sheet.Data);
            tx.Apply(false,true);
            var mat=surfaces[i]=new Material(shader);
            mat.name="Vandea • "+(sheet.Bark?"trunk ":"frosted bough ")+i;
            mat.enableInstancing=true;
            mat.SetTexture("_BaseColorMap",tx);mat.SetColor("_BaseColor",Color.white);
            mat.SetFloat("_Metallic",0);mat.SetFloat("_Smoothness",sheet.Bark?.18f:.24f);
            if(!sheet.Bark){
                if(!mat.HasProperty("_AlphaCutoffEnable")||!mat.HasProperty("_AlphaCutoff"))
                    throw new InvalidDataException("Missing cutout");
                mat.SetFloat("_AlphaCutoffEnable",1f);
                foreach(var name in new[]{"_AlphaCutoff","_AlphaCutoffPrepass","_AlphaCutoffPostpass","_ShadowCutoff"})
                    if(mat.HasProperty(name))mat.SetFloat(name,.5f);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue=2450;
                mat.SetOverrideTag("RenderType","TransparentCutout");
                if(!mat.IsKeywordEnabled("_ALPHATEST_ON"))throw new InvalidDataException("Foliage keyword");
            }
        }
        void Create(int i,TreeBank.Surface body){
            var m=shapes[i]=new Mesh();
            m.name="Vandea • conifer "+i;
            var v=body.Vertices;
            int n=v.Length/8;
            var p=new Vector3[n];var normal=new Vector3[n];var uv=new Vector2[n];
            for(int j=0;j<n;j++){
                int k=j*8;
                p[j]=new Vector3(v[k],v[k+1],v[k+2]);
                normal[j]=new Vector3(v[k+3],v[k+4],v[k+5]);uv[j]=new Vector2(v[k+6],v[k+7]);
            }
            m.vertices=(Il2CppStructArray<Vector3>)p;m.normals=(Il2CppStructArray<Vector3>)normal;
            m.uv=(Il2CppStructArray<Vector2>)uv;m.triangles=(Il2CppStructArray<int>)body.Indices;
            m.RecalculateBounds();m.RecalculateTangents();m.UploadMeshData(true);
            chosen[i]=surfaces[body.Page];
        }
        internal bool Submit(Camera cam){
            if(!cam||!cam.isActiveAndEnabled||(cam.cullingMask&(1<<layer))==0)return false;
            if(cam!=previous){previous=cam;order.Forget();}
            var lens=cam.projectionMatrix;
            var v=lens*cam.worldToCameraMatrix;
            var frustum=new TreeCamera(new V4(v.m00,v.m01,v.m02,v.m03),new V4(v.m10,v.m11,v.m12,v.m13),
                new V4(v.m20,v.m21,v.m22,v.m23),new V4(v.m30,v.m31,v.m32,v.m33),.5f*MathF.Abs(lens.m11));
            if(!order.Update(frustum))return false;
            for(int i=0;i<slots.Length;i++){
                var buffer=slots[i];
                int count=order.Count[i];
                for(int source=0;source<count;source+=Batch){
                    int take=Math.Min(count-source,Batch);
                    for(int j=0;j<take;j++)buffer[j]=models[order.Index[i][source+j]];
                    Draw(cam,2*i,buffer,take);Draw(cam,2*i+1,buffer,take);
                }
            }
            return true;
        }
        void Draw(Camera cam,int part,Il2CppStructArray<Matrix4x4> poses,int count){
            var mat=chosen[part];
            var mesh=shapes[part];
            Graphics.DrawMeshInstanced(mesh,0,mat,poses,count,null,ShadowCastingMode.On,true,layer,cam,LightProbeUsage.Off,null);
        }
    }
}
