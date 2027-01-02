// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Reflection;
using System.Collections;
using HarmonyLib;

namespace Demeisen.Chaos;
internal static partial class SkinAdmission {
    const string Required="b2aaf7a11f69d9267a2a1e11303d0e45e8dea6596aba7b1dc4a95a26f6af00d0";
    internal static void Start(){
        var type=AccessTools.TypeByName("DoW4.ModKit.Visuals.InfantryMeshes");
        if(type==null||!string.Equals(Required,Recipe.Digest(type.Assembly.Location),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("untested ModKit");
        const BindingFlags flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
        IDictionary Map(string k)=>(IDictionary)type.GetField(k,flags).GetValue(null);
        Type Kit(string k)=>type.Assembly.GetType("DoW4.ModKit.Visuals."+k,true);
        if(Map("Live").Count!=0||Map("Published").Count!=0)
            throw new InvalidOperationException("a skin is already in use");
        var result=SkinSources.Bind(Kit("SkinRule"),Kit("SkinFile"),Map("Rules"),
                                    Read(Path.Combine(Plugin.Pack,"aia-chaos.modkit.json")));
        Plugin.Logbook.LogInfo($"Chaos | source arrays | registrations {result.Seen}, shared {result.Shared}, duplicate bytes {result.Bytes}");
    }
}
