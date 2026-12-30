// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;
namespace Demeisen.Chaos;
internal sealed class Tempo {
    internal readonly Dictionary<string,float> Units=new(StringComparer.Ordinal);
    internal Tempo(string path,Dictionary<string,Recipe> recipes){
        using var json=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(path,"aia-research-costs.json")));
        var root=json.RootElement;
        if(root.GetProperty("faction").GetInt32()!=6)throw new InvalidDataException("faction ID");
        foreach(var pair in root.GetProperty("chaos_motion").EnumerateObject()){
            var f=pair.Value.GetSingle();
            if(!(f>=.75f&&f<=1.6f&&recipes.ContainsKey(pair.Name)))throw new InvalidDataException("travel factor");
            Units.Add(pair.Name,f);
        }
    }
    internal float Apply(string unit,string comp,float factor,float? value){
        if(value.HasValue||comp!="MotionSpeed"||unit==null||!Units.TryGetValue(unit,out float f))return factor;
        return factor*f;
    }
}
