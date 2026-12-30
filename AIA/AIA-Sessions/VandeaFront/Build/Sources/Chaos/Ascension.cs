// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;
namespace Demeisen.Chaos;
internal sealed class Ascension {
    internal const string Lord="unit_dae_lord",Great="unit_dae_great_transformation";
    internal readonly Dictionary<string,string> Transform=new(StringComparer.Ordinal);
    internal Ascension(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(path,"aia-research-costs.json")));
        var root=doc.RootElement;var max=root.GetProperty("caps").GetProperty("unit_max");
        if(max.GetProperty(Lord).GetInt32()!=1||max.GetProperty(Great).GetInt32()!=1)throw new InvalidDataException("Lord cap");
        foreach(var s in root.GetProperty("spells").EnumerateArray()){
            if(s.GetProperty("unit").GetString()!=Great)continue;
            foreach(var p in s.GetProperty("to_by_from").EnumerateObject()){
                if(!p.Name.StartsWith(Lord,StringComparison.Ordinal))throw new InvalidDataException("Lord");
                var target=p.Value.GetString();
                if(target!="unit_dae_daemon_prince"+p.Name.Substring(Lord.Length)||max.GetProperty(target).GetInt32()!=1)throw new InvalidDataException("Prince");
                Transform.Add(p.Name,target);
            }
        }
        if(Transform.Count!=5||!Transform.ContainsKey(Lord))throw new InvalidDataException("paths");
    }
    internal string Match(string ident){
        if(ident==null)return null;
        if(Transform.ContainsKey(ident))return ident;
        if(!ident.Contains(Lord,StringComparison.Ordinal))return null;
        foreach(string k in Transform.Keys)if(Matches(ident,k))return k;
        return null;
    }
    internal static bool Matches(string id,string key)=>id!=null&&(id==key||id.EndsWith("_"+key,StringComparison.Ordinal)||id.EndsWith(":"+key,StringComparison.Ordinal));
    internal bool Competes(string ident){
        if(Matches(ident,Great))return true;
        if(ident?.Contains("unit_dae_daemon_prince",StringComparison.Ordinal)==true)
            foreach(string p in Transform.Values)if(Matches(ident,p))return true;
        return false;
    }
    internal bool Allows(string ident,IEnumerable<string> living,Func<string,int> queued){
        if(!Competes(ident))return true;
        var units=new HashSet<string>(living,StringComparer.Ordinal);
        foreach(var p in Transform){
            if(!units.Contains(p.Key))continue;
            if(Matches(ident,Great)&&(units.Contains(p.Value)||queued(p.Value)>0))return false;
            if(Matches(ident,p.Value)&&queued(Great)>0)return false;
        }
        return true;
    }
}
