// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using NorthVandea;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Obj=UnityEngine.Object;

namespace DoW4AIATerrain;

internal static partial class Work {
    static Material[] paved;
    static Texture2D bed,slabs,script;
    static int pavedSectors,pavedPasses;
    static void EndPaving(){
        if(paved!=null)foreach(var surface in paved)if(surface)Obj.Destroy(surface);
        if(bed)Obj.Destroy(bed);
        if(slabs)Obj.Destroy(slabs);
        if(script)Obj.Destroy(script);
        bed=slabs=script=null;
        paved=null;
        pavedSectors=pavedPasses=0;
    }
    static Texture2D LoadPaving(string path,PavingSet.Sheet page,bool repeat,bool compact){
        Texture2D texture=null;
        try{
            var payload=PavingSet.Read(path,page,compact);
            var format=compact?TextureFormat.BC7:TextureFormat.RGBA32;
            int n=page.Size;
            texture=new Texture2D(n,n,format,true,true);
            if(!texture||texture.width!=n||texture.height!=n||texture.format!=format)
                throw new InvalidDataException("Unusable detail page");
            texture.name="North Vandea / "+page.Name;
            texture.wrapMode=repeat?TextureWrapMode.Repeat:TextureWrapMode.Clamp;
            texture.filterMode=FilterMode.Trilinear;
            texture.anisoLevel=repeat?8:2;
            texture.LoadRawTextureData((Il2CppStructArray<byte>)payload);
            texture.Apply(false,true);
            return texture;
        } catch(Exception e){
            if(texture)Obj.Destroy(texture);
            if(!compact)throw;
            Plugin.L.LogWarning("North Vandea retains uncompressed "+page.Name+" • "+e.Message);
            return LoadPaving(path,page,repeat,false);
        }
    }
    // A new private material even for wilderness. Leave the successful frost pair
    // entirely alone if any texture or keyword fails, or this map lacks its chart.
    static void BeginPaving(){
        if(film==null||!film.Copy||paved!=null||!VerifiedSnow||!alpineGround||
           !PavingSet.Allowed(Selected,Survey.Geometry))return;
        try{
            string root=Path.Combine(Plugin.Dir,"Detail");
            if(!File.Exists(Path.Combine(root,"Grout.rgba")))return;
            bool bc=SystemInfo.SupportsTextureFormat(TextureFormat.BC7);
            bed=LoadPaving(root,PavingSet.Grout,false,false);
            slabs=LoadPaving(root,PavingSet.Yard,true,bc&&!string.IsNullOrEmpty(PavingSet.Yard.Block));
            script=LoadPaving(root,PavingSet.Altar,true,bc&&!string.IsNullOrEmpty(PavingSet.Altar.Block));
            paved=new Material[PavingPlan.CountKinds];
            for(int i=0;i<paved.Length;i++){
                var mat=new Material(film.Copy);
                paved[i]=mat;
                mat.name="North Vandea / Ground "+i;
                mat.SetTexture("_MaskMap",bed);
                if(mat.GetTexture("_MaskMap")!=bed||!mat.IsKeywordEnabled("_DETAIL_MAP")||!mat.IsKeywordEnabled("_MASKMAP"))
                    throw new InvalidDataException("Surface mapping unavailable");
                if(i==0)continue;
                var face=PavingPlan.Chart(i);
                var image=i==1?slabs:script;
                mat.SetTexture("_DetailMap",image);
                mat.SetFloat("_LinkDetailsWithBase",0f);
                if(mat.HasProperty("_UVDetail"))mat.SetFloat("_UVDetail",1f);
                mat.SetVector("_UVDetailsMappingMask",new Vector4(0,1,0,0));
                mat.SetTextureScale("_DetailMap",new Vector2(face.Scale,face.Scale));
                mat.SetTextureOffset("_DetailMap",new Vector2(face.Offset.X,face.Offset.Y));
                var uv=mat.GetVector("_UVDetailsMappingMask");
                if(mat.GetTexture("_DetailMap")!=image||uv.x!=0||uv.y!=1||mat.GetTextureScale("_DetailMap").x!=face.Scale)
                    throw new InvalidDataException("Secondary texture mapping unavailable");
            }
        }catch(Exception e){
            EndPaving();
            Plugin.L.LogWarning("North Vandea keeps wind crust • "+e.Message);
        }
    }
    static void SurfacePatches(Mesh mesh,MeshRenderer mr,SnowSector.Sample[] samples,int[] original,
                          Il2CppStructArray<int> flat,byte[] scratch,Vector2[] metres){
        var group=PavingPlan.Divide(samples,original,scratch);
        if(group==null){
            mesh.triangles=flat;
            mr.sharedMaterial=paved[0];
            return;
        }
        for(int j=0;j<samples.Length;j++){
            var v=samples[j].Vertex;
            metres[j]=new Vector2(v.X,v.Z);
        }
        mesh.uv2=(Il2CppStructArray<Vector2>)metres;
        var materials=new Il2CppReferenceArray<Material>(group.Length);
        mesh.subMeshCount=group.Length;
        for(int j=0;j<group.Length;j++){
            var patch=group[j];
            materials[j]=paved[patch.Finish];
            mesh.SetTriangles((Il2CppStructArray<int>)patch.Triangles,j,false);
        }
        mr.sharedMaterials=materials;
        if(mesh.subMeshCount!=group.Length)throw new InvalidDataException("Ground section mismatch");
        pavedSectors++;pavedPasses+=group.Length-1;
    }
}
