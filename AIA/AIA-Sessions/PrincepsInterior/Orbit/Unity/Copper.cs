using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using U=UnityEngine.Object;

namespace Princeps.Sunreach;

internal sealed partial class Copper : IDisposable
{
    readonly Texture2D[] plates=new Texture2D[Leaves];
    readonly List<Material> pool=new();
    readonly Shader shader;
    internal Material this[int i]=>pool[i];
    internal int Count=>pool.Count;

    internal Copper()
    {
        shader=Shader.Find("HDRP/Lit");
        if(!shader||!shader.isSupported||QualitySettings.activeColorSpace!=ColorSpace.Linear)
            throw new InvalidOperationException("The cathedral requires linear HDRP");
    }

    Material Layer(string name)
    {
        var m=new Material(shader);
        pool.Add(m);
        m.name="Princeps "+name;
        m.hideFlags=HideFlags.HideAndDontSave;
        m.SetFloat("_DoubleSidedEnable",1);
        m.SetFloat("_AlphaCutoffEnable",0);
        return m;
    }

    static void Verify(Material m)
    {
        if(!HDMaterial.ValidateMaterial(m)||!m.IsKeywordEnabled("_DOUBLESIDED_ON"))
            throw new InvalidDataException("Unsupported HDRP surface "+m.name);
    }

    internal void Finish(StreetFile data)
    {
        var cover=Layer("Weathered masonry");
        cover.SetFloat("_SurfaceType",0);
        cover.SetVector("_BaseColor",new Vector4(.685f,.696f,.717f,1));
        cover.SetVector("_EmissiveColor",new Vector4(.025f,.027f,.031f,1));
        F(cover,"_AlbedoAffectEmissive",1);
        cover.SetTexture("_BaseColorMap",plates[0]);
        cover.SetTexture("_MaskMap",plates[1]);
        cover.SetTexture("_NormalMap",plates[2]);
        // The player build may strip the detail + emissive-map variant. Use the diffuse pigment itself.
        cover.SetFloat("_NormalMapSpace",0);
        cover.SetFloat("_NormalScale",1);
        cover.SetFloat("_MetallicRemapMin",0);
        cover.SetFloat("_MetallicRemapMax",1);
        cover.SetFloat("_SmoothnessRemapMin",0);
        cover.SetFloat("_SmoothnessRemapMax",1);
        cover.SetFloat("_AORemapMin",0);
        cover.SetFloat("_AORemapMax",1);
        Relief(cover);
        Verify(cover);
        if(!cover.IsKeywordEnabled("_DETAIL_MAP"))throw new InvalidDataException("Missing deck detail");
        if(!cover.IsKeywordEnabled("_NORMALMAP")||!cover.IsKeywordEnabled("_MASKMAP"))
            throw new InvalidDataException("Incomplete street material");
        for(int i=0;i<data.Glass.Length;i++)
        {
            var spec=data.Glass[i];
            var m=Layer("Filigree "+i);
            m.SetVector("_BaseColor",new Vector4(spec.Tint.X,spec.Tint.Y,spec.Tint.Z,spec.Tint.W));
            float glow=spec.Gloss>.86f?.52f:1.17f;
            m.SetVector("_EmissiveColor",new Vector4(spec.Radiance.X*glow,spec.Radiance.Y*glow,spec.Radiance.Z*glow,1));
            F(m,"_EmissiveExposureWeight",0);
            m.SetFloat("_Metallic",spec.Metal);
            m.SetFloat("_Smoothness",spec.Gloss);
            m.SetFloat("_SurfaceType",1);
            m.SetFloat("_BlendMode",0);
            m.SetFloat("_ZWrite",0);
            if(m.HasProperty("_TransparentZWrite"))m.SetFloat("_TransparentZWrite",0);
            if(m.HasProperty("_TransparentDepthPrepassEnable"))m.SetFloat("_TransparentDepthPrepassEnable",0);
            if(m.HasProperty("_TransparentDepthPostpassEnable"))m.SetFloat("_TransparentDepthPostpassEnable",0);
            if(m.HasProperty("_EnableFogOnTransparent"))m.SetFloat("_EnableFogOnTransparent",1);
            m.renderQueue=3000;
            Verify(m);
            if(m.renderQueue<2900 || !m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
                throw new InvalidDataException("Glazing became opaque "+i);
        }
    }

    public void Dispose()
    {
        finish?.Dispose();finish=null;
        foreach(var i in pool)if(i)U.Destroy(i);
        pool.Clear();
        foreach(var t in plates)if(t)U.Destroy(t);
        Array.Clear(plates,0,plates.Length);
    }
}
