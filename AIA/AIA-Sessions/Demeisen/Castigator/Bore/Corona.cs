// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Object=UnityEngine.Object;
namespace Demeisen.F30.Bore;

// The bank remains immutable. Each shader, mask and mesh belongs only to this observer.
internal sealed class Corona:IDisposable
{
    readonly Texture2D[] media=new Texture2D[Donors.Requested.Length];
    readonly Material[] ink=new Material[Donors.Requested.Length];
    internal readonly Mesh Panel;
    internal readonly bool Direct;
    bool disposed;
    internal Material this[MaterialId id]=>ink[(int)id];

    static Texture2D Read(Sheet source)
    {
        Il2CppStructArray<byte> rgba=Plane.Map(source);
        var tex=new Texture2D(source.Width,source.Height,TextureFormat.RGBA32,true,true);
        try
        {
            tex.name="F30.Pressure."+source.Name;
            tex.hideFlags=HideFlags.HideAndDontSave;
            tex.wrapMode=TextureWrapMode.Clamp;
            tex.filterMode=FilterMode.Trilinear;
            tex.SetPixelData<byte>(rgba,0,0);
            tex.Apply(true,true);
            if(tex.width!=source.Width||tex.height!=source.Height||tex.mipmapCount<2)
                throw new InvalidDataException("Unverified effect sheet");
            return tex;
        }
        catch{Object.Destroy(tex);throw;}
    }

    static void Set(Material m,string key,int value)
    {
        if(m.HasProperty(key))m.SetFloat(key,value);
    }

    static Material Make(Shader shader,Texture2D tex,bool direct,bool hot)
    {
        var m=new Material(shader);
        try
        {
            m.name=tex.name;
            m.hideFlags=HideFlags.HideAndDontSave;
            string key=direct?"_UnlitColorMap":"_BaseColorMap";
            if(!m.HasProperty(key)||!m.HasProperty(direct?"_UnlitColor":"_BaseColor"))
                throw new InvalidDataException("No HDRP colour source");
            m.SetTexture(key,tex);
            Set(m,"_EmissiveExposureWeight",0);
            if(!direct&&m.HasProperty("_EmissiveColorMap"))
                m.SetTexture("_EmissiveColorMap",tex);
            Set(m,"_SurfaceType",1);
            Set(m,"_BlendMode",hot?1:0);
            Set(m,"_DoubleSidedEnable",1);
            Set(m,"_AlphaCutoffEnable",0);
            Set(m,"_TransparentZWrite",0);
            Set(m,"_ZWrite",0);
            m.renderQueue=hot?3006:3002;
            if(!HDMaterial.ValidateMaterial(m))throw new InvalidOperationException("Rejected pressure shader");
            // Match the already installed AIA material settings, no depth rectangle in the smoke.
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.EnableKeyword("_DOUBLESIDED_ON");
            if(direct)m.EnableKeyword("_UNLIT_COLOR_MAP");
            else if(m.HasProperty("_EmissiveColorMap"))m.EnableKeyword("_EMISSIVE_COLOR_MAP");
            Set(m,"_SrcBlend",1);
            Set(m,"_DstBlend",hot?1:10);
            Set(m,"_AlphaSrcBlend",1);
            Set(m,"_AlphaDstBlend",10);
            Set(m,"_CullMode",0);
            Set(m,"_CullModeForward",0);
            m.renderQueue=hot?3006:3002;
            if(m.GetTexture(key)!=tex||m.GetFloat("_SurfaceType")!=1||
               m.GetFloat("_DstBlend")!=(hot?1:10)||m.GetFloat("_ZWrite")!=0)
                throw new InvalidDataException("Unverified pressure shader");
            return m;
        }
        catch{Object.Destroy(m);throw;}
    }

    internal Corona(string path)
    {
        try
        {
            var sheets=Donors.Open(path);
            var shader=Shader.Find("HDRP/Unlit");
            Direct=shader&&shader.isSupported;
            if(!Direct)shader=Shader.Find("HDRP/Lit");
            if(!shader||!shader.isSupported||QualitySettings.activeColorSpace!=ColorSpace.Linear)
                throw new InvalidOperationException("Unsupported HDRP colour");
            for(int i=0;i<media.Length;++i)
            {
                var src=sheets[Donors.Requested[i]];
                var tex=media[i]=Read(src);
                bool glow=i==(int)MaterialId.Glint||i==(int)MaterialId.Ring||i==(int)MaterialId.Gas;
                ink[i]=Make(shader,tex,Direct,glow);
            }
            Panel=new Mesh();
            Panel.name="F30.Pressure.Plane";
            Panel.hideFlags=HideFlags.HideAndDontSave;
            Panel.vertices=new Vector3[]{new(-1,-1,0),new(1,-1,0),new(-1,1,0),new(1,1,0)};
            Panel.uv=new Vector2[]{new(0,0),new(1,0),new(0,1),new(1,1)};
            Panel.triangles=new int[]{0,2,1,1,2,3};
            Panel.RecalculateNormals();
            Panel.RecalculateTangents();
            Panel.RecalculateBounds();
            Panel.UploadMeshData(true);
        }
        catch{Dispose();throw;}
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        if(Panel)Object.Destroy(Panel);
        foreach(var m in ink)if(m)Object.Destroy(m);
        foreach(var sheet in media)if(sheet)Object.Destroy(sheet);
    }
}
