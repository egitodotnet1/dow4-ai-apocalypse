using System;
using System.IO;
using Princeps.Field;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Princeps.Ground;

internal sealed partial class OriginRig
{
    Texture2D Atlas(OriginArt source,string file,bool linear)
    {
        var data=source.Data(file);
        Texture2D t;
        if(file.EndsWith(".dds",StringComparison.Ordinal))
        {
            // These three atlases use DXT1 colour and mask, and DXT5nm
            // tangent space normals. Preserve their authored mip chains.
            if(BitConverter.ToInt32(data,12)!=3072 || BitConverter.ToInt32(data,16)!=3072)
                throw new InvalidDataException("Vindicare DDS dimensions");
            var format=data[87]==(byte)'5'?TextureFormat.DXT5:TextureFormat.DXT1;
            t=owned.Keep(new Texture2D(3072,3072,format,true,linear));
            var raw=new byte[data.Length-128];
            Buffer.BlockCopy(data,128,raw,0,raw.Length);
            Il2CppStructArray<byte> packed=raw;
            t.LoadRawTextureData(packed);
            t.Apply(false,true);
        }
        else
        {
            t=owned.Keep(new Texture2D(4,4,TextureFormat.RGBA32,true,linear));
            Il2CppStructArray<byte> bytes=data;
            if(!ImageConversion.LoadImage(t,bytes,true) || t.width!=2048 || t.height!=2048)
                throw new InvalidDataException("Vindicare PNG dimensions");
        }
        t.name="Princeps "+file;
        t.wrapMode=TextureWrapMode.Clamp;
        t.filterMode=FilterMode.Trilinear;
        t.anisoLevel=8;
        t.mipMapBias=-.23f;
        return t;
    }

    Material Paint(OriginArt source,string item)
    {
        bool body=item=="Suit";
        string name=body?"Suit/Female/":"Guns/"+item+"_";
        string ext=body?".dds":".png";
        var paint=Atlas(source,name+"d"+ext,false);
        var normal=Atlas(source,name+"n"+ext,true);
        var mask=Atlas(source,name+"m"+ext,true);
        // Retain the metal's normal response and contact shadows in deep shade.
        // The suit's diffuse atlas is already calibrated to this environment.
        var albedo=body?Color.white:new Color(1.49f,1.54f,1.58f,1);
        var material=owned.Surface("Vindicare "+item,albedo,body?.18f:.45f,body?.32f:.41f,paint);
        material.SetTexture("_NormalMap",normal);
        material.SetFloat("_NormalScale",body?.8f:.92f);
        material.SetTexture("_MaskMap",mask);
        // Restrict ambient occlusion on the original masks so the grip
        // stays readable against the fore-end in the shadow of the rifle.
        material.SetFloat("_AORemapMin",.89f);
        material.SetFloat("_AORemapMax",1f);
        material.SetFloat("_SmoothnessRemapMin",body?.29f:.35f);
        material.SetFloat("_SmoothnessRemapMax",body?.39f:.54f);
        material.SetFloat("_MetallicRemapMin",body?.012f:.087f);
        material.SetFloat("_MetallicRemapMax",body?.48f:.52f);
        // Use the suit's own colours for a small lift on the gloves.
        // Leave both weapons dependent on the battlefield lighting.
        if(body && material.HasProperty("_EmissiveColor") && material.HasProperty("_EmissiveColorMap"))
        {
            var lift=new Color(.041f,.049f,.059f,1);
            material.SetTexture("_EmissiveColorMap",paint);
            material.SetColor("_EmissiveColor",lift);
            if(material.HasProperty("_EmissiveExposureWeight"))
                material.SetFloat("_EmissiveExposureWeight",0);
            material.EnableKeyword("_EMISSIVE_COLOR_MAP");
        }
        if(!HDMaterial.ValidateMaterial(material))throw new InvalidDataException(item+" material");
        if(material.HasProperty("_SupportDecals"))material.EnableKeyword("_DISABLE_DECALS");
        return material;
    }
}
