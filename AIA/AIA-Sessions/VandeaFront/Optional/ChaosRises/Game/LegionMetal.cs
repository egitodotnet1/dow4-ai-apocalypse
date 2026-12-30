// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object=UnityEngine.Object;
namespace Demeisen.Chaos;

// One immutable set per type, shared by that type's squads. An unsupported
// shader, texture format or missing page leaves the original lease intact.
internal sealed class LegionMetal {
    static readonly Dictionary<string,LegionMetal> library=new(StringComparer.Ordinal);
    static readonly string[] maps={"_BaseColorMap","_MaskMap","_NormalMap"};
    readonly Texture2D[] layers=new Texture2D[3];
    readonly Material coat;
    readonly string key;
    LegionMetal(string key,PlateBank.Card data){
        this.key=key;
        if(!SystemInfo.SupportsTextureFormat(TextureFormat.DXT5)||SystemInfo.maxTextureSize<data.Side)
            throw new NotSupportedException("DXT5 armour");
        var shader=Shader.Find("HDRP/Lit");
        if(!shader||!shader.isSupported)throw new NotSupportedException("Lit armour");
        try{
            coat=new Material(shader);
            coat.hideFlags=HideFlags.HideAndDontSave;
            coat.name="Undivided "+key;
            foreach(var id in maps)if(!coat.HasProperty(id))throw new NotSupportedException(id);
            PlateBank.Read(Plugin.Dir,data,Layer);
            coat.SetColor("_BaseColor",Color.white);
            Knob("_SurfaceType",0f);Knob("_AlphaCutoffEnable",0f);Knob("_DoubleSidedEnable",0f);
            Knob("_NormalMapSpace",0f);Knob("_NormalScale",1f);Knob("_Metallic",1f);
            Knob("_MetallicRemapMin",0f);Knob("_MetallicRemapMax",1f);
            Knob("_AORemapMin",0f);Knob("_AORemapMax",1f);
            Knob("_SmoothnessRemapMin",0f);Knob("_SmoothnessRemapMax",1f);
            coat.EnableKeyword("_MASKMAP");coat.EnableKeyword("_NORMALMAP");
            coat.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
            coat.renderQueue=2000;
            if(!coat.IsKeywordEnabled("_MASKMAP")||!coat.IsKeywordEnabled("_NORMALMAP"))
                throw new NotSupportedException("armour material maps");
        }catch{Release();throw;}
    }
    void Knob(string id,float value){if(coat.HasProperty(id))coat.SetFloat(id,value);}
    void Layer(int i,int side,byte[] bc){
        bool linear=i!=0;
        var page=layers[i]=new Texture2D(side,side,TextureFormat.DXT5,true,linear);
        if(!page||page.format!=TextureFormat.DXT5||page.width!=side||page.height!=side||
           page.mipmapCount!=(side==1024?11:12))throw new InvalidDataException("Armour texture");
        page.hideFlags=HideFlags.HideAndDontSave;page.name=key+maps[i];
        page.wrapMode=TextureWrapMode.Repeat;page.anisoLevel=1;page.filterMode=FilterMode.Trilinear;
        page.LoadRawTextureData((Il2CppStructArray<byte>)bc);page.Apply(false,true);
        coat.SetTexture(maps[i],page);
        var live=coat.GetTexture(maps[i]);
        if(!live||live.GetInstanceID()!=page.GetInstanceID())throw new InvalidDataException(maps[i]);
    }
    internal static LegionMetal Get(Recipe d,Mesh mesh){
        var spec=PlateBank.For(d.Key);
        if(spec==null)return null;
        mesh.RecalculateTangents();
        if(!library.TryGetValue(d.Key,out var entry)||!entry.coat){
            entry=new LegionMetal(d.Key,spec);
            library[d.Key]=entry;
            Plugin.Logbook.LogInfo($"Chaos | Legion armour {d.Key} {spec.Side}x{spec.Side} x 3");
        }
        return entry;
    }
    internal void Apply(SkinnedMeshRenderer skin){
        skin.sharedMaterials=new Il2CppReferenceArray<Material>(new[]{coat});
        if(!Ours(skin))throw new InvalidDataException("Legion material lease");
    }
    internal bool Ours(SkinnedMeshRenderer skin){
        if(!skin||!coat)return false;
        var slots=skin.sharedMaterials;
        return slots!=null&&slots.Length==1&&slots[0]&&slots[0].GetInstanceID()==coat.GetInstanceID();
    }
    void Release(){
        if(coat)Object.Destroy(coat);
        foreach(var t in layers)if(t)Object.Destroy(t);
    }
    internal static void Stop(){
        foreach(var set in library.Values)set.Release();
        library.Clear();
    }
}
