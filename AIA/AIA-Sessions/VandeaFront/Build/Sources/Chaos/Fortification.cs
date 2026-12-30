// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
namespace Demeisen.Chaos;

// The helper carries the first health increase. Keep melee and ranged factors
// separate, use the same reciprocal armour convention as the companion data.
internal sealed record Shelter(string key,float ranged,float armour);
internal sealed record Fortification(string topic,int rank,Shelter[] sites);
internal readonly record struct Protection(string Name,int Count,float Armour,float Ranged) {
    internal float Factor(int kind)=>((kind&1)==1?Ranged:1f)/Armour;
}
// Preserve a few examples from each branch, research rank and attack type.
// Saturation at an early rank must not starve later levels of observations.
internal sealed record ResistanceSample(string Site,int Id,int Rank,int Type,float Initial,float Output);
internal sealed class ResistanceSamples {
    const int Slots=2*5*2,PerSlot=4;
    readonly ResistanceSample[] waiting=new ResistanceSample[Slots];
    readonly int[] sent=new int[Slots];
    internal void Offer(string site,int id,int rank,int type,float initial,float output){
        if(rank<1||rank>5||initial==output)return;
        int slot=(site.StartsWith("bdg_dae_",StringComparison.Ordinal)?10:0)+(rank-1)*2+(type&1);
        if(Volatile.Read(ref sent[slot])>=PerSlot||Volatile.Read(ref waiting[slot])!=null)return;
        Interlocked.CompareExchange(ref waiting[slot],new ResistanceSample(site,id,rank,type,initial,output),null);
    }
    internal void Read(Action<ResistanceSample> visitor){
        for(int i=0;i<Slots;i++){
            var value=Interlocked.Exchange(ref waiting[i],null);
            if(value!=null&&Volatile.Read(ref sent[i])<PerSlot){
                Interlocked.Increment(ref sent[i]);
                visitor(value);
            }
        }
    }
}
internal sealed class Defences {
    internal readonly Fortification[] Ranks;
    internal Defences(string file){
        using var json=JsonDocument.Parse(File.ReadAllBytes(file));
        Ranks=json.RootElement.GetProperty("chaos_fortification").Deserialize<Fortification[]>();
        var carried=json.RootElement.GetProperty("stats_route");
        var seen=new HashSet<string>();
        if(Ranks.Length!=10)throw new InvalidDataException("ten fortification topics");
        foreach(var r in Ranks){
            bool cha=r.topic.StartsWith("res_cha_",StringComparison.Ordinal);
            string branch=cha?"cha":"dae";
            if(!seen.Add(r.topic)||r.topic!=$"res_{branch}_generator_boost_research_{r.rank}"||
               r.rank is <1 or >5||r.sites.Length!=(cha?14:10)||
               r.sites.Select(x=>x.key).Distinct().Count()!=r.sites.Length||
               r.sites.Any(x=>!x.key.StartsWith("bdg_"+branch+"_",StringComparison.Ordinal)||x.ranged!=.97f||
                               (x.armour!=1&&x.armour!=1.01f&&x.armour!=1.02f))||
               carried.TryGetProperty(r.topic,out var baseRule)!=(r.rank==1))
                throw new InvalidDataException(r.topic);
            if(r.rank==1){
                var targets=baseRule[0];
                if(baseRule.GetArrayLength()!=1||targets.GetProperty("comp").GetString()!="Health"||targets.GetProperty("scale").GetSingle()!=1.1f||
                   !targets.GetProperty("structures").EnumerateArray().Select(x=>x.GetString()).ToHashSet().SetEquals(r.sites.Select(x=>x.key)))
                    throw new InvalidDataException(r.topic+" health path");
            }
        }
    }
    // Recompute from the researched set. Repeated scans never compound the effect.
    internal Dictionary<string,Protection> Completed(Func<string,bool> researched){
        var active=new Dictionary<string,Protection>(StringComparer.Ordinal);
        foreach(var r in Ranks){
            if(!researched(r.topic))continue;
            foreach(var s in r.sites){
                if(!active.TryGetValue(s.key,out var p))p=new Protection(s.key,0,1,1);
                active[s.key]=new Protection(s.key,p.Count+1,p.Armour*s.armour,p.Ranged*s.ranged);
            }
        }
        return active;
    }
}
