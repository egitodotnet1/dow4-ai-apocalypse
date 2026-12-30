// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace Demeisen.F30.Rig;

// One shared set per admitted hull package. No modifications to a donor material or global shader state.
internal sealed class Coatings : IDisposable
{
    readonly SurfaceTable table;
    readonly Texture2D[] maps;
    readonly Material[] materials;
    readonly Shader lit;
    bool closed;
    internal int LoadedSheets { get; private set; }
    internal int LoadedFinishes { get; private set; }

    readonly Princeps.Sunreach.Copper copper;
    internal Coatings(SurfaceTable table,Princeps.Sunreach.Copper finish)
    {
        this.table=table;
        copper=finish;
        maps=new Texture2D[table.Sheets.Length];
        materials=new Material[table.Finishes.Length];
        lit=Shader.Find("HDRP/Lit");
        if (!lit || !lit.isSupported || QualitySettings.activeColorSpace!=ColorSpace.Linear)
            throw new InvalidOperationException("F30 requires its verified linear HDRP shader");
    }

    Texture2D Load(int index)
    {
        if (closed) throw new ObjectDisposedException(nameof(Coatings));
        if (maps[index]) return maps[index];
        var custom=copper.Substitute(index);
        if(custom){++LoadedSheets;return maps[index]=custom;}
        Sheet sheet=table.Sheets[index];
        if (sheet.Width>SystemInfo.maxTextureSize) throw new InvalidOperationException("Unsupported atlas size");
        Il2CppStructArray<byte> data=sheet.Bytes();
        int n=sheet.Base?2:sheet.Width;
        var tex=new Texture2D(n,n,TextureFormat.RGBA32,true,!sheet.Base);
        try
        {
            tex.name="AIA F30 "+sheet.Name;
            tex.hideFlags=HideFlags.HideAndDontSave;
            if (sheet.Base)
            {
                if (!ImageConversion.LoadImage(tex,data,true))
                    throw new InvalidDataException("Base color image");
            }
            else
            {
                // Raw payload is level zero only, already oriented for the reflected UVs.
                tex.SetPixelData<byte>(data,0,0);
                tex.Apply(true,true);
            }
            if (tex.width!=sheet.Width || tex.height!=sheet.Width || tex.mipmapCount<2)
                throw new InvalidDataException("Unexpected dimensions or mip chain "+sheet.Name);
            tex.wrapMode=TextureWrapMode.Repeat;
            tex.filterMode=FilterMode.Trilinear;
            tex.anisoLevel=4;
            ++LoadedSheets;
            return maps[index]=tex;
        }
        catch { Object.Destroy(tex); throw; }
    }

    internal void Warm(int index) => Load(index);

    static void Check(Material m,string id)
    {
        if (!m.HasProperty(id)) throw new InvalidOperationException("Unsupported HDRP property "+id);
    }

    static void Float(Material m,string id,float f)
    {
        Check(m,id);
        m.SetFloat(id,f);
        Validate.Require(Math.Abs(m.GetFloat(id)-f)<.00001f,"Float readback "+id);
    }

    static void Linear(Material m,string id,float[] rgb)
    {
        Check(m,id);
        var value=new Vector4(rgb[0],rgb[1],rgb[2],1);
        m.SetVector(id,value);
        Validate.Require((m.GetVector(id)-value).sqrMagnitude<1e-9f,"Color readback "+id);
    }

    void Bind(Material m,string id,int i)
    {
        Check(m,id);
        var texture=Load(i);
        m.SetTexture(id,texture);
        Validate.Require(m.GetTexture(id)==texture,"Texture readback "+id);
    }

    void Configure(Material m,Finish spec)
    {
        Linear(m,"_BaseColor",spec.Base);
        Linear(m,"_EmissiveColor",spec.Glow);
        Float(m,"_Metallic",spec.Metallic);
        Float(m,"_Smoothness",1-spec.Roughness);
        Float(m,"_DoubleSidedEnable",spec.TwoSided?1:0);
        if (spec.Map>=0)
        {
            Bind(m,"_BaseColorMap",spec.Map);
            Bind(m,"_MaskMap",spec.Map+1);
            Bind(m,"_NormalMap",spec.Map+2);
            Float(m,"_NormalMapSpace",0);
            Float(m,"_NormalScale",1);
            Float(m,"_MetallicRemapMin",0);
            Float(m,"_MetallicRemapMax",spec.Metallic);
            Float(m,"_SmoothnessRemapMin",1-spec.Roughness);
            Float(m,"_SmoothnessRemapMax",1);
        }
        copper.Surface(m,spec);
        if (!HDMaterial.ValidateMaterial(m)) throw new InvalidOperationException("Rejected finish "+spec.Name);
        if (spec.Map>=0 && (!m.IsKeywordEnabled("_MASKMAP") || !m.IsKeywordEnabled("_NORMALMAP")))
            throw new InvalidOperationException("Unsupported shader variant "+spec.Name);
        if (spec.TwoSided && !m.IsKeywordEnabled("_DOUBLESIDED_ON"))
            throw new InvalidOperationException("Missing back surface "+spec.Name);
    }

    internal Material Get(int index)
    {
        if (closed) throw new ObjectDisposedException(nameof(Coatings));
        if (materials[index]) return materials[index];
        var finish=table.Finishes[index];
        var m=new Material(lit);
        try
        {
            m.name="AIA F30 "+finish.Name;
            m.hideFlags=HideFlags.HideAndDontSave;
            Configure(m,finish);
            ++LoadedFinishes;
            return materials[index]=m;
        }
        catch { Object.Destroy(m); throw; }
    }

    public void Dispose()
    {
        if (closed) return;
        closed=true;
        foreach (var item in materials) if (item) Object.Destroy(item);
        for(int i=0;i<maps.Length;i++)if(maps[i]&&!copper.Substitute(i))Object.Destroy(maps[i]);
        Array.Clear(materials,0,materials.Length);
        Array.Clear(maps,0,maps.Length);
        LoadedSheets=LoadedFinishes=0;
    }
}
