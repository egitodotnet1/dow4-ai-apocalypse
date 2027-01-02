// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;

namespace Demeisen.Chaos;
internal static partial class SkinAdmission {
    internal static IEnumerable<SkinSources.Entry> Read(string name){
        using var stream=File.OpenRead(name);
        using var doc=JsonDocument.Parse(stream);
        var pack=doc.RootElement;
        if(pack.GetProperty("id").GetString()!="aia-chaos")throw new InvalidDataException("pack");
        var keys=new HashSet<(string,string)>();
        foreach(var op in pack.GetProperty("ops").EnumerateArray()){
            if(op.GetProperty("op").GetString()!="setUnitMesh")continue;
            var u=op.GetProperty("unit").GetString();
            var actor=op.GetProperty("avatar").GetString();
            var path=op.GetProperty("skin").GetString();
            if(!keys.Add((u,actor))||!path.EndsWith(".mkskin",StringComparison.Ordinal))throw new InvalidDataException("duplicated or missing skin");
            yield return new SkinSources.Entry(u,actor,path);
        }
    }
}
