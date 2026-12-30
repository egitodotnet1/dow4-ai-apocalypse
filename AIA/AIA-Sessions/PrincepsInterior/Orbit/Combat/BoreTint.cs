using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using U=UnityEngine.Object;
using static Princeps.Ground.BoreLight;

namespace Princeps.Ground;

// Two local textures, no changes to the actual material library, lighting
// volume, world exposure, shader assets or the other arm.
internal sealed class BoreTint:IDisposable
{
    readonly bool strip;
    readonly Texture2D map;
    readonly Il2CppStructArray<byte> storage;
    internal readonly Material Surface;
    bool disposed;

    internal BoreTint(bool isStrip)
    {
        strip=isStrip;
        try
        {
            var shader=Shader.Find("HDRP/Lit");
            if(!shader||!shader.isSupported||QualitySettings.activeColorSpace!=ColorSpace.Linear||
               !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf))
                throw new InvalidDataException("Railgun HDRP surface unavailable");
            int width=strip?Strip:W,height=strip?Rows:H;
            var name=strip?"Railgun reflected light":"Railgun side ports";
            map=new Texture2D(width,height,TextureFormat.RGBAHalf,false,true);
            map.name=name;
            map.hideFlags=HideFlags.HideAndDontSave;
            map.filterMode=FilterMode.Bilinear;
            map.wrapMode=TextureWrapMode.Clamp;
            map.anisoLevel=0;
            storage=new Il2CppStructArray<byte>(width*height*8);
            storage.AsSpan().Clear();
            Apply();
            Surface=new Material(shader);
            Surface.name=name;
            Surface.hideFlags=HideFlags.HideAndDontSave;
            Finish(Surface);
        }
        catch{Dispose();throw;}
    }

    static void Optional(Material surface,string property,float value)
    {
        if(surface.HasProperty(property))surface.SetFloat(property,value);
    }

    void Finish(Material m)
    {
        if(!m.HasProperty("_AlbedoAffectEmissive")||!m.HasProperty("_EmissiveExposureWeight"))
            throw new InvalidDataException("Railgun colour map");
        m.SetFloat("_SurfaceType",1);
        m.SetFloat("_BlendMode",1);
        m.SetFloat("_AlphaCutoffEnable",0);
        m.SetFloat("_DoubleSidedEnable",0);
        m.SetFloat("_ZWrite",0);
        m.SetFloat("_Smoothness",0);
        m.SetFloat("_Metallic",0);
        Optional(m,"_ZTestTransparent",(float)CompareFunction.LessEqual);
        Optional(m,"_TransparentZWrite",0);
        Optional(m,"_TransparentDepthPrepassEnable",0);
        Optional(m,"_TransparentDepthPostpassEnable",0);
        Optional(m,"_TransparentWritingMotionVec",0);
        Optional(m,"_EnableBlendModePreserveSpecularLighting",0);
        Optional(m,"_EnableFogOnTransparent",0);
        Optional(m,"_TransparentSortPriority",1);
        m.SetFloat("_AlbedoAffectEmissive",1);
        m.SetFloat("_EmissiveExposureWeight",0);
        m.SetVector("_BaseColor",new Vector4(.0625f,.0625f,.0625f,1));
        m.SetTexture("_BaseColorMap",map);
        const float scale=16*Energy;
        m.SetVector("_EmissiveColor",new Vector4(scale,scale,scale,1));
        m.renderQueue=3001;
        if(!HDMaterial.ValidateMaterial(m)||!m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")||
           m.IsKeywordEnabled("_EMISSIVE_COLOR_MAP")||m.GetFloat("_AlbedoAffectEmissive")<.99f||
           m.GetFloat("_EmissiveExposureWeight")>.001f||m.GetFloat("_BlendMode")!=1||
           m.GetFloat("_ZWrite")>.5f||m.renderQueue<2900)
            throw new InvalidDataException("Railgun depth or colour path");
    }

    void Apply()
    {
        map.SetPixelData<byte>(storage,0);
        map.Apply(false,false);
    }

    internal void Show(ReadOnlySpan<byte> source,float power)
    {
        var values=MemoryMarshal.Cast<byte,Half>(storage.AsSpan());
        if(strip)Metal(source,power,values);else Openings(source,power,values);
        Apply();
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        if(Surface)U.Destroy(Surface);
        if(map)U.Destroy(map);
    }
}
