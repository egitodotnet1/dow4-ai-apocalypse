// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
namespace Demeisen.Chaos;

// Operate on the host's freshly counted population, never on saved counters.
// A purchase occupies the seats of the force it will deliver. When the proxy
// retires, only the spawned squads, including any partial arrival, remain.
internal sealed class PayloadRules {
    internal sealed record Seats(string Pool,int Squad,int Support);
    internal sealed record Route(string Card,string[] Outputs,Dictionary<string,string> BySource,bool Transform){
        internal IEnumerable<string> Resolve(Dictionary<string,int> current){
            if(BySource==null)return Outputs;
            // For this conversion the chosen mark comes from a living Lord.
            // Until the caster resolves, reserve each possible constrained type,
            // never five sets of squad/support points.
            var available=BySource.Where(pair=>current.GetValueOrDefault(pair.Key)>0)
                                  .Select(pair=>pair.Value).Distinct().ToArray();
            return available.Length==0?Outputs:available;
        }
    }

    internal readonly Dictionary<string,Seats> Usage=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,int> Limits=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,Route> Routes=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,bool> Watch=new(StringComparer.Ordinal);
    internal const string Pod="unit_cha_assaultpod",Great="unit_dae_great_transformation";
    internal static PayloadRules Read(JsonElement helper){
        var cap=helper.GetProperty("caps");
        var rules=new PayloadRules();
        foreach(var e in cap.GetProperty("units").EnumerateObject()){
            var v=e.Value;
            var s=new Seats(v.GetProperty("pool").GetString(),v.GetProperty("squad").GetInt32(),v.GetProperty("support").GetInt32());
            if(s.Pool is not ("chaos" or "daemon")||s.Squad<0||s.Support<0)throw new InvalidDataException(e.Name);
            rules.Usage.Add(e.Name,s);
        }
        foreach(var e in cap.GetProperty("unit_max").EnumerateObject()){
            int limit=e.Value.GetInt32();
            if(limit<1)throw new InvalidDataException(e.Name);
            rules.Limits.Add(e.Name,limit);
        }
        foreach(var card in helper.GetProperty("spells").EnumerateArray()){
            var kind=card.GetProperty("kind").GetString();
            if(kind is not ("summon" or "deepstrike" or "transform"))continue;
            rules.Register(card,kind=="transform");
        }
        if(helper.GetProperty("faction").GetInt32()!=6||rules.Routes.Count!=17||
           !rules.Routes.ContainsKey(Great)||rules.Usage[Pod]!=new Seats("chaos",0,1))
            throw new InvalidDataException("unexpected summon contract");
        return rules;
    }
    void Register(JsonElement card,bool change){
        var id=card.GetProperty("unit").GetString();
        string[] result;
        Dictionary<string,string> variants=null;
        if(!change)result=card.GetProperty("squads").EnumerateArray().Select(s=>s.GetString()).ToArray();
        else if(card.TryGetProperty("to_by_from",out var map)){
            variants=map.EnumerateObject().ToDictionary(e=>e.Name,e=>e.Value.GetString(),StringComparer.Ordinal);
            if(id!=Great||variants.Count!=5||variants.Values.Any(v=>!Limits.ContainsKey(v)||Usage.ContainsKey(v)))
                throw new InvalidDataException(id+" mark-specific occupancy");
            result=variants.Values.Distinct().ToArray();
            foreach(var key in variants.Keys)Watch[key]=true;
        }else result=new[]{card.GetProperty("to").GetString()};
        if(result.Length<1||result.Length>5||result.Distinct().Count()!=result.Length||
           Usage.ContainsKey(id)&&id!=Pod||Limits.ContainsKey(id)&&id!=Great)throw new InvalidDataException(id+" proxy");
        if(change&&card.GetProperty("from").EnumerateArray().Any(x=>Usage.ContainsKey(x.GetString())))
            throw new InvalidDataException(id+" caster usage changed");
        foreach(var u in result){
            if(u==null||u==id||!u.StartsWith(id.StartsWith("unit_cha_",StringComparison.Ordinal)?"unit_cha_":"unit_dae_",StringComparison.Ordinal))
                throw new InvalidDataException(id+" output");
            if(!change&&!Usage.ContainsKey(u)&&!Limits.ContainsKey(u))throw new InvalidDataException(id+" missing cap");
            Watch[u]=true;
        }
        Watch[id]=true;
        Routes.Add(id,new Route(id,result,variants,change));
    }
    internal bool Active(Dictionary<string,int> counts){
        foreach(var row in counts)if(row.Value>0&&Routes.ContainsKey(row.Key))return true;
        return false;
    }

    // Count is a new dictionary on every invocation of Caps.Count. Rebuild
    // reservations once per snapshot. A consumed proxy must be excluded even
    // if the engine briefly exposes its old and new entities together.
    internal void Project(Dictionary<string,int> counts,Dictionary<string,int> consumed){
        Dictionary<string,int> arrivals=null;
        foreach(var route in Routes.Values){
            int n=counts.GetValueOrDefault(route.Card);
            if(n<=0)continue;
            n-=Math.Min(n,consumed?.GetValueOrDefault(route.Card)??0);
            if(route.Card==Great)counts[route.Card]=n; // retain its own queue limit
            else counts.Remove(route.Card); // also removes the pod's legacy one-seat charge
            if(n==0)continue;
            arrivals??=new(StringComparer.Ordinal);
            foreach(var unit in route.Resolve(counts))arrivals[unit]=checked(arrivals.GetValueOrDefault(unit)+n);
        }
        if(arrivals!=null)
            foreach(var pair in arrivals)counts[pair.Key]=checked(counts.GetValueOrDefault(pair.Key)+pair.Value);
    }
    internal int Used(Dictionary<string,int> counts,string pool,string kind){
        int total=0;
        foreach(var item in counts){
            if(!Usage.TryGetValue(item.Key,out var v)||v.Pool!=pool)continue;
            total=checked(total+item.Value*(kind=="squad"?v.Squad:v.Support));
        }
        return total;
    }
    internal string Blocked(Route route,Dictionary<string,int> current,Func<string,string,float> limit){
        int squad=0,support=0;
        string pool=null;
        foreach(string u in route.Resolve(current)){
            if(Limits.TryGetValue(u,out int max)&&current.GetValueOrDefault(u)>=max)
                return u+" limit "+max;
            if(!Usage.TryGetValue(u,out var cost))continue;
            if(pool!=null&&cost.Pool!=pool)throw new InvalidDataException("mixed pools");
            pool=cost.Pool;squad+=cost.Squad;support+=cost.Support;
        }
        string Reason(string kind,int seats){
            if(seats==0)return null;
            int used=Used(current,pool,kind);
            float available=limit(pool,kind);
            if(float.IsFinite(available)&&used+seats<=available+.01f)return null;
            return FormattableString.Invariant($"{pool} {kind} {used}/{available:0.##}, needs {seats}");
        }
        return Reason("squad",squad)??Reason("support",support);
    }
}
