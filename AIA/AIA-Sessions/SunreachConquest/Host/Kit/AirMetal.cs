using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using U=UnityEngine.Object;

namespace Princeps.Transit;

// One per Lighter02 material set. The host still owns all original plates
// and skin maps. None are written into, renamed or added to the release list.
public sealed class AirMetal : IDisposable
{
    public const string Key=MetalBook.Key;
    public const int FullBytes=MetalBook.TextureBytes;
    MetalBook book;
    readonly Material[] coats=new Material[6];
    readonly Material[] originals=new Material[6];
    readonly Texture2D[] textures=new Texture2D[8];
    int attempted;
    bool disposed;
    public int UploadBytes {get;private set;}
    public int ReadyMask {get;private set;}
    public int Fitted {get;private set;}
    public bool Complete=>ReadyMask==35&&Fitted==568;
    public string Failure {get;private set;}
    public AirMetal(Func<string,Stream> open):this(MetalBook.Optional(open)){}
    public AirMetal(MetalBook source)
    {
        book=source;
        if(source==null)Failure="No validated AirMetal stream";
    }

    Texture2D Upload(int id,MetalBook.Page p)
    {
        bool detail=p.Layer==3;
        var format=detail?TextureFormat.RGBA32:TextureFormat.BC7;
        var t=textures[id]=new Texture2D(p.Width,p.Height,format,true,p.Layer!=0);
        if(!t||t.mipmapCount!=p.Levels||t.format!=format)throw new InvalidDataException("Metal format");
        t.name="Valkyrie surface "+p.Slot+"."+p.Layer;
        t.hideFlags=HideFlags.HideAndDontSave;
        t.wrapMode=detail||p.Slot!=0?TextureWrapMode.Repeat:TextureWrapMode.Clamp;
        t.filterMode=FilterMode.Trilinear;
        t.anisoLevel=8;
        t.mipMapBias=detail?-.05f:-.23f;
        var bytes=new Il2CppStructArray<byte>(p.Pixels.Length);
        p.Pixels.AsSpan().CopyTo(bytes.AsSpan());
        t.LoadRawTextureData(bytes);
        t.Apply(false,true);
        return t;
    }

    static string Channel(int i)=>i switch {0=>"_BaseColorMap",1=>"_MaskMap",2=>"_NormalMap",
        3=>"_DetailMap",_=>throw new ArgumentOutOfRangeException(nameof(i))};
    static void Set(Material m,string field,float value)
    {
        if(m.HasProperty(field))m.SetFloat(field,value);
    }
    static void Calibrate(Material m,int slot)
    {
        Set(m,"_NormalMapSpace",0);Set(m,"_NormalScale",1);
        Set(m,"_MetallicRemapMin",0);Set(m,"_MetallicRemapMax",1);
        Set(m,"_AORemapMin",0);Set(m,"_AORemapMax",1);
        Set(m,"_SmoothnessRemapMin",0);Set(m,"_SmoothnessRemapMax",1);
        if(slot==0)
        {
            if(!m.HasProperty("_AlbedoAffectEmissive")||!m.HasProperty("_EmissiveExposureWeight")||
               !m.HasProperty("_UVDetailsMappingMask"))throw new InvalidDataException("Flight surface variant");
            m.SetVector("_BaseColor",new Vector4(.914f,.935f,.954f,1));
            m.SetFloat("_AlbedoAffectEmissive",1);
            m.SetFloat("_EmissiveExposureWeight",0);
            m.SetVector("_EmissiveColor",new Vector4(.209f,.216f,.218f,1));
            Set(m,"_UVDetail",1);Set(m,"_LinkDetailsWithBase",0);
            m.SetVector("_UVDetailsMappingMask",new Vector4(0,1,0,0));
            m.SetTextureScale("_DetailMap",new Vector2(2,2));
            m.SetTextureOffset("_DetailMap",Vector2.zero);
            Set(m,"_DetailAlbedoScale",.36f);
            Set(m,"_DetailNormalScale",.52f);
            Set(m,"_DetailSmoothnessScale",.64f);
        }
        // Original livery including every marking and the gun paint remain bound.
        else if(slot==1)m.SetVector("_BaseColor",new Vector4(1.165f,1.175f,1.20f,1));
        if(!HDMaterial.ValidateMaterial(m)||!m.IsKeywordEnabled("_DOUBLESIDED_ON")||
           !m.IsKeywordEnabled("_NORMALMAP")||!m.IsKeywordEnabled("_MASKMAP")||
           slot==0&&!m.IsKeywordEnabled("_DETAIL_MAP")||m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
            throw new InvalidDataException("Unsupported HDRP flight material");
    }

    // Main thread, once per finish during staging. Fallback is unchanged even if
    // a detail or normal shader variant is stripped on this particular build.
    public Material Apply(int slot,Material fallback)
    {
        if(disposed||slot is not (0 or 1 or 5)||!fallback)return fallback;
        if((attempted&(1<<slot))!=0)
            return originals[slot]==fallback&&coats[slot]?coats[slot]:fallback;
        if(book==null)return fallback;
        attempted|=1<<slot;
        int total=0;
        try
        {
            if(!fallback.shader||!fallback.shader.isSupported||fallback.shader.name!="HDRP/Lit"||
               QualitySettings.activeColorSpace!=ColorSpace.Linear||
               !SystemInfo.SupportsTextureFormat(TextureFormat.BC7)||
               slot==0&&!SystemInfo.SupportsTextureFormat(TextureFormat.RGBA32))
                throw new InvalidDataException("Metal backend");
            var m=coats[slot]=new Material(fallback);
            m.name="Valkyrie metal "+slot;
            m.hideFlags=HideFlags.HideAndDontSave;
            int layers=0;
            for(int i=0;i<book.Pages.Length;i++)
            {
                var p=book.Pages[i];
                if(p.Slot!=slot)continue;
                string channel=Channel(p.Layer);
                if(!m.HasProperty(channel))throw new InvalidDataException("Missing "+channel);
                m.SetTexture(channel,Upload(i,p));
                total+=p.Pixels.Length;
                layers|=1<<p.Layer;
            }
            if(layers!=(slot==0?15:6))throw new InvalidDataException("Flight layers");
            Calibrate(m,slot);
            originals[slot]=fallback;
            UploadBytes+=total;
            ReadyMask|=1<<slot;
            return m;
        }
        catch(Exception ex)
        {
            Failure=ex.GetType().Name+" on finish "+slot;
            if(coats[slot])U.Destroy(coats[slot]);
            coats[slot]=null;
            for(int i=0;i<textures.Length;i++)
                if(book.Pages[i].Slot==slot&&textures[i]){U.Destroy(textures[i]);textures[i]=null;}
            return fallback;
        }
    }

    // Call before assigning mesh.uv and recalculating tangents for finish 0.
    // Destinations start as the complete original UVs. Other groups, packs,
    // and any mismatched source remain byte-for-byte untouched.
    int fittedGroups;
    public bool Fit(int group,float[] source,Vector2[] destination)
    {
        if(disposed||book==null||(ReadyMask&1)==0||source==null||destination==null||
           source.Length!=8*destination.Length)return false;
        var chart=book.Match(group,source);
        if(chart==null)return false;
        var index=chart.Index;
        var uv=chart.Coordinates;
        for(int i=0;i<index.Length;i++)destination[index[i]]=new Vector2(uv[i].X,uv[i].Y);
        if((fittedGroups&(1<<group))==0)
        {
            fittedGroups|=1<<group;
            Fitted+=index.Length;
        }
        return true;
    }

    public void Seal()=>book=null;
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;book=null;
        foreach(var m in coats)if(m)U.Destroy(m);
        foreach(var t in textures)if(t)U.Destroy(t);
        Array.Clear(textures,0,textures.Length);
        Array.Clear(coats,0,coats.Length);
        Array.Clear(originals,0,originals.Length);
        ReadyMask=UploadBytes=Fitted=0;
    }
}
