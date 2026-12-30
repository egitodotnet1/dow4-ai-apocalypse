using System;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace NorthVandea;

// Optional, main-thread only. The caller owns assignment and restoration.
// This class never looks up scenes, touches a shared ground material or opens a file.
public sealed class Dw4Frost : IDisposable
{
    private Texture2D detail, mask;
    public Material Copy { get; private set; }

    private Dw4Frost() { }

    private static bool Compatible(Material basis)
    {
        if(basis==null || basis.shader==null || basis.shader.name!="HDRP/Lit")return false;
        foreach(string property in new[]{"_BaseColorMap","_DetailMap","_MaskMap",
            "_DetailAlbedoScale","_DetailNormalScale","_DetailSmoothnessScale",
            "_LinkDetailsWithBase","_UVDetailsMappingMask","_SmoothnessRemapMin",
            "_SmoothnessRemapMax","_AORemapMin","_AORemapMax","_MetallicRemapMin","_MetallicRemapMax"})
            if(!basis.HasProperty(property))return false;
        var t=basis.GetTexture("_BaseColorMap");
        if(t==null || t.width!=8192 || t.height!=8192)return false;
        var scale=basis.GetTextureScale("_BaseColorMap");
        var shift=basis.GetTextureOffset("_BaseColorMap");
        return scale.x==1 && scale.y==1 && shift.x==0 && shift.y==0 &&
            !basis.IsKeywordEnabled("_DETAIL_MAP") && !basis.IsKeywordEnabled("_MASKMAP");
    }

    public static bool TryCreate(string entry,string geometry,Material basis,
        byte[] fine,byte[] surface,bool alpine,out Dw4Frost layer,out string reason)
    {
        layer=null;
        reason="Wrong North Vandea survey or texture pair";
        if(!(alpine?CliffFace.Matches(entry,geometry,fine,surface):SnowData.Matches(entry,geometry,fine,surface)))return false;
        var owned=new Dw4Frost();
        try
        {
            if(!Compatible(basis)){reason="An isolated single HDRP/Lit ground is required";return false;}
            owned.Copy=new Material(basis);
            owned.Copy.name="North Vandea / Wind crust";
            owned.detail=Upload("North Vandea / 16 m detail",fine,SnowData.Tile,true);
            owned.mask=Upload("North Vandea / Field mask",surface,SnowData.Mask,false);
            owned.Configure(alpine?CliffFace.Repeats:SnowData.Repeats);
            layer=owned;
            reason="";
            return true;
        }
        catch(Exception e)
        {
            owned.Dispose();
            reason=e.Message;
            return false;
        }
    }

    private static Texture2D Upload(string name,byte[] bytes,int size,bool repeating)
    {
        var image=new Texture2D(size,size,TextureFormat.RGBA32,true,true);
        try
        {
            image.name=name;
            image.wrapMode=repeating?TextureWrapMode.Repeat:TextureWrapMode.Clamp;
            image.filterMode=FilterMode.Trilinear;
            image.anisoLevel=repeating?8:2;
            image.LoadRawTextureData((Il2CppStructArray<byte>)bytes);
            image.Apply(false,true);
            return image;
        }
        catch
        {
            UnityEngine.Object.Destroy(image);
            throw;
        }
    }

    private void Configure(float repeats)
    {
        var m=Copy;
        m.SetTexture("_DetailMap",detail);
        m.SetTexture("_MaskMap",mask);
        m.SetTextureScale("_DetailMap",new Vector2(repeats,repeats));
        m.SetTextureOffset("_DetailMap",new Vector2(0,0));
        m.SetFloat("_LinkDetailsWithBase",0f);
        m.SetVector("_UVDetailsMappingMask",new Vector4(1,0,0,0));
        m.SetFloat("_DetailAlbedoScale",SnowData.Albedo);
        m.SetFloat("_DetailNormalScale",SnowData.Normal);
        m.SetFloat("_DetailSmoothnessScale",SnowData.Smoothness);
        foreach(string name in new[]{"_SmoothnessRemap","_AORemap","_MetallicRemap"})
        {
            m.SetFloat(name+"Min",0f);
            m.SetFloat(name+"Max",1f);
        }
        foreach(string keyword in new[]{"_DETAIL_MAP","_MASKMAP","_NORMALMAP_TANGENT_SPACE","_NORMALMAP"})
        {
            m.EnableKeyword(keyword);
            if(!m.IsKeywordEnabled(keyword))throw new InvalidOperationException("Unavailable keyword "+keyword);
        }
        if(m.GetTexture("_DetailMap")!=detail || m.GetTexture("_MaskMap")!=mask)
            throw new InvalidOperationException("Texture assignments failed");
    }

    public void Dispose()
    {
        if(Copy!=null)UnityEngine.Object.Destroy(Copy);
        if(detail!=null)UnityEngine.Object.Destroy(detail);
        if(mask!=null)UnityEngine.Object.Destroy(mask);
        Copy=null;
        detail=mask=null;
    }
}
