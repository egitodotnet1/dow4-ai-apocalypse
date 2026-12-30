using System;
using System.IO;
using Demeisen.F30.Rig;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Princeps.Sunreach;

// All private to the one F30 material pool. Sunreach turns off the old scene's
// baked probes. Model a small amount of sky return on the unlit side of the ship.
internal sealed partial class Copper
{
    const int Detail=4,Crest=5,Iron=8,Brass=11,Slate=14,Armour=17;
    internal const int Leaves=CoatBook.Total;
    CoatBook finish;
    internal int Loaded {get;private set;}
    internal bool Waiting=>finish.Waiting;
    internal bool Coated=>finish!=null&&Loaded>0&&Loaded==finish.Count;
    internal long TextureBytes=>finish?.Uploaded??0;

    internal void Open()=>finish=new CoatBook(District.Enamel);

    internal void Coat()
    {
        int id=Loaded;
        var page=finish.Take(id);
        bool pigment=id is 0 or Crest or Iron or Brass or Slate or Armour;
        var format=page.Compressed?TextureFormat.BC7:TextureFormat.RGBA32;
        if(page.Width>SystemInfo.maxTextureSize||!SystemInfo.SupportsTextureFormat(format))
            throw new InvalidDataException("Unsupported private material "+id);
        var tex=plates[id]=new Texture2D(page.Width,page.Height,format,true,!pigment);
        tex.name="Princeps material "+id;
        tex.hideFlags=HideFlags.HideAndDontSave;
        Il2CppStructArray<byte> bytes=page.Pixels;
        if(page.Levels>1)
        {
            if(tex.mipmapCount!=page.Levels||tex.format!=format)
                throw new InvalidDataException("Unexpected texture format or mip chain "+id);
            tex.LoadRawTextureData(bytes);
            tex.Apply(false,true);
        }
        else
        {
            tex.SetPixelData<byte>(bytes,0,0);
            tex.Apply(true,true);
        }
        tex.wrapMode=id<4||id>=Crest&&id<Iron?TextureWrapMode.Clamp:TextureWrapMode.Repeat;
        tex.filterMode=FilterMode.Trilinear;
        tex.anisoLevel=id>=Armour?4:8;
        tex.mipMapBias=id>=Armour?0:id==Detail?-.06f:-.31f;
        Loaded++;
    }

    internal Texture2D Substitute(int n)
    {
        // The full-resolution BC7 copies retain the original 8K armour UVs and shader.
        if(n is >=21 and <=23&&Loaded==Leaves)return plates[Armour+n-21];
        int group=n/3;
        int page=group switch {0=>Crest,1 or 2=>Iron,3=>Brass,5=>Slate,_=>-1};
        return page<0?null:plates[page+n%3];
    }

    static void F(Material m,string k,float f)
    {
        if(m.HasProperty(k))m.SetFloat(k,f);
    }

    static Vector4 Tint(int rgb,float scale=1)
    {
        static float Linear(int x)=>MathF.Pow(((x&255)/255f+.055f)/1.055f,2.4f);
        return new Vector4(Linear(rgb>>16)*scale,Linear(rgb>>8)*scale,Linear(rgb)*scale,1);
    }

    static int Bank(string key)=>key switch
    {
        "brass" or "brightedge" or "bronze" or "gold" or "copper" or "conductor" or "annealed" or "shoe" or "dross"=>Brass,
        "slate" or "basalt" or "paver" or "black" or "sootIron" or "leather" or "heatshield"=>Slate,
        "Apocalypse.Bronze"=>Crest,
        _=>Iron
    };

    static Vector4 Cast(string key,Vector4 fallback)=>key switch
    {
        "basalt"=>Tint(0x56566a,1.03f),
        "gunmetal"=>Tint(0x596576,1.07f),
        "sootIron"=>Tint(0x595258),
        "iron"=>Tint(0x65616a),
        "black"=>Tint(0x383c47),
        "rail"=>Tint(0x564c4d),
        "slate"=>Tint(0x566579,1.28f),
        "paver"=>Tint(0x989182),
        "bronze"=>Tint(0x986f51),
        "brass"=>Tint(0xc39259),
        "gold"=>Tint(0xe7b978),
        "brightedge"=>Tint(0xf2d598),
        "plate"=>Tint(0xa0937d),
        "steel"=>Tint(0x969597),
        "forged"=>Tint(0x746061),
        "gun"=>Tint(0x5b5862),
        "heatshield"=>Tint(0x50474a),
        "leather"=>Tint(0x4f3b32),
        "silver"=>Tint(0xb2b4b4),
        "source"=>new Vector4(.951f,.918f,.883f,1),
        "Apocalypse.Bronze"=>new Vector4(.705f,.610f,.49f,1),
        _=>fallback
    };

    static void DetailMask(Material m)
    {
        F(m,"_EnableGeometricSpecularAA",1);
        F(m,"_SpecularAAScreenSpaceVariance",.12f);
        F(m,"_SpecularAAThreshold",.18f);
    }

    internal void Surface(Material m,Finish spec)
    {
        string key=spec.Name;
        var pigment=Cast(key,new Vector4(spec.Base[0],spec.Base[1],spec.Base[2],1));
        bool bulk=spec.Map==21;
        int page=Bank(key);
        bool ours=spec.Map>=0&&!bulk&&Substitute(spec.Map);
        bool inscribed=page==Crest;
        bool glass=key.EndsWith("Pane",StringComparison.Ordinal)||key is "amber" or "honey" or "glass" or "railglass";
        m.SetVector("_BaseColor",pigment);
        if(ours)
        {
            m.SetTexture("_BaseColorMap",plates[page]);
            m.SetTexture("_MaskMap",plates[page+1]);
            m.SetTexture("_NormalMap",plates[page+2]);
            if(inscribed)
            {
                m.SetTextureScale("_BaseColorMap",new Vector2(1,2));
                m.SetTextureOffset("_BaseColorMap",new Vector2(0,-.5f));
            }
            F(m,"_MetallicRemapMax",page==Slate?.43f:page==Brass?.86f:inscribed?.85f:.76f);
            F(m,"_NormalScale",inscribed?1.05f:.83f);
            F(m,"_SmoothnessRemapMin",.06f);
            F(m,"_SmoothnessRemapMax",.89f);
        }
        if(bulk)
        {
            F(m,"_MetallicRemapMax",.91f);
            F(m,"_SmoothnessRemapMin",.015f);
            F(m,"_SmoothnessRemapMax",.9f);
            var original=m.GetTexture("_BaseColorMap");
            if(original){original.anisoLevel=8;original.mipMapBias=-.26f;}
        }
        float glow=spec.Glow[0]+spec.Glow[1]+spec.Glow[2];
        if(spec.Map>=0 && !glass && glow<.004f)
        {
            m.SetTexture("_EmissiveColorMap",m.GetTexture("_BaseColorMap"));
            F(m,"_AlbedoAffectEmissive",bulk||inscribed?1:0);
            F(m,"_EmissiveExposureWeight",0);
            var fill=bulk?new Vector4(.033f,.030f,.027f,1):
                inscribed?new Vector4(.038f,.031f,.018f,1):
                new Vector4(pigment.x*.197f,pigment.y*.211f,pigment.z*.255f,1);
            m.SetVector("_EmissiveColor",fill);
            if(inscribed)
            {
                F(m,"_UVEmissive",0);
                m.SetTextureScale("_EmissiveColorMap",new Vector2(1,2));
                m.SetTextureOffset("_EmissiveColorMap",new Vector2(0,-.5f));
            }
            DetailMask(m);
        }
        else if(glass||glow>.004f)
        {
            var v=new Vector4(spec.Glow[0],spec.Glow[1],spec.Glow[2],1);
            if(glass)
            {
                v=key switch
                {
                    "dawnPane" or "palePane" or "honey" or "amber"=>new Vector4(.78f,.33f,.057f,1),
                    "duskPane" or "westPane"=>new Vector4(.353f,.029f,.009f,1),
                    "smokedPane"=>new Vector4(.013f,.012f,.026f,1),
                    _=>new Vector4(.009f,.028f,.036f,1)
                };
                if(spec.Map>=0)m.SetTexture("_EmissiveColorMap",m.GetTexture("_BaseColorMap"));
            }
            F(m,"_EmissiveExposureWeight",0);
            m.SetVector("_EmissiveColor",v);
        }
    }

    void Relief(Material m)
    {
        m.SetTexture("_DetailMap",plates[Detail]);
        F(m,"_UVDetail",1);
        F(m,"_LinkDetailsWithBase",0);
        m.SetVector("_UVDetailsMappingMask",new Vector4(0,1,0,0));
        F(m,"_DetailAlbedoScale",.62f);
        F(m,"_DetailNormalScale",.82f);
        F(m,"_DetailSmoothnessScale",.64f);
        F(m,"_EmissiveExposureWeight",0);
        DetailMask(m);
    }
}
