// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
namespace Demeisen.Chaos;

internal static class HorrorMaterials {
    // Four choices with a body and limb texture each. Share the prepared
    // material pair across identical purchases. No changes to donor assets.
    static readonly Dictionary<string,Material[]> sets=new();
    internal static Material[] Lookup(string file){
        if(sets.TryGetValue(file,out var old)&&old.All(m=>m))return old;
        var donor=Wargear.Part(file).Item2;
        var ink=HorrorPigment.Tone(file);
        if(ink.Peak==0||donor.Length!=2)return donor;
        var next=new Material[2];
        var paints=new Texture2D[2];
        try{
            for(int i=0;i<2;i++){
                Material m=donor[i];
                string map=m.HasProperty("_BaseColorMap")?"_BaseColorMap":"_UnlitColorMap";
                var tex=m.GetTexture(map)?.TryCast<Texture2D>();
                if(!tex||tex.width!=256||tex.height!=256||!tex.isReadable)
                    throw new InvalidDataException("expected readable 256px donor material "+i);
                var pixels=tex.GetPixels32().ToArray();
                int changed=0;
                for(int j=0;j<pixels.Length;j++){
                    ref var a=ref pixels[j];
                    var tone=ink.Skin(a.r,a.g,a.b);
                    if(tone.r!=a.r||tone.g!=a.g||tone.b!=a.b)changed++;
                    a.r=tone.r;a.g=tone.g;a.b=tone.b;
                }
                if(changed<23000)throw new InvalidDataException("unexpected pigment "+i+" changed="+changed);
                var skin=paints[i]=new Texture2D(tex.width,tex.height,TextureFormat.RGBA32,true);
                skin.hideFlags=HideFlags.HideAndDontSave;skin.name="Chaos "+tex.name;
                skin.filterMode=FilterMode.Trilinear;skin.wrapMode=tex.wrapMode;
                skin.SetPixels32(new Il2CppStructArray<Color32>(pixels));skin.Apply(true,true);
                var copy=next[i]=new Material(m);
                copy.hideFlags=HideFlags.HideAndDontSave;copy.name="Chaos "+m.name;
                copy.SetTexture(map,skin);
                if(copy.GetTexture(map)!=skin||m.GetTexture(map)!=tex)throw new InvalidDataException("material readback");
            }
            Plugin.Logbook.LogInfo($"Chaos | Horror pigment {file} material={next[0].GetInstanceID()},{next[1].GetInstanceID()}");
            return sets[file]=next;
        }catch(Exception e){
            foreach(var copy in next)if(copy)Object.Destroy(copy);
            foreach(var skin in paints)if(skin)Object.Destroy(skin);
            Plugin.Warn("Horror pigment "+file,e);
            return sets[file]=donor;
        }
    }
}
