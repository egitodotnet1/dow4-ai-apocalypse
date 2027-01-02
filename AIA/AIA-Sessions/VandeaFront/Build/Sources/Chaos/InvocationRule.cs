// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;
namespace Demeisen.Chaos;

internal static class TargetClasses {
    const string Fingerprint="D460A1B2743DEFCE3DFDAFAB67E8E4A444AD5AAB7211C0E4B5F9208DAB47D0D1";
    static Dictionary<string,byte> known;
    static byte Mask(string armour)=>armour switch{
        "commander" or "infantry_low" or "infantry_med" or "infantry_high" or "infantry_heavy_med" or
        "infantry_heavy_high" or "monster_med" or "daemon_low"=>3,
        "vehicle_low" or "vehicle_med" or "builder"=>2,
        "monster_high" or "titan" or "vehicle_high" or "air_med" or "excluded"=>0,
        _=>throw new InvalidDataException("unsupported targeting class "+armour)
    };
    internal static void Read(JsonElement settings){
        known=null;
        var sorted=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(var row in settings.GetProperty("targets").EnumerateObject())sorted.Add(row.Name,row.Value.GetString());
        var next=new Dictionary<string,byte>(sorted.Count,StringComparer.Ordinal);
        var raw=new System.Text.StringBuilder();
        foreach(var pair in sorted){
            next.Add(pair.Key,Mask(pair.Value));
            raw.Append(pair.Key).Append('=').Append(pair.Value).Append('\n');
        }
        var tag=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw.ToString()));
        if(next.Count!=156||Convert.ToHexString(tag)!=Fingerprint)throw new InvalidDataException("donor target set");
        known=next;
    }
    // Native tags have only one Monster class. Keep those ambiguous units out
    // unless an explicit troop record established their donor armour.
    internal static bool Allows(string key,int tag,bool vehicle,bool builder,bool flying,InvocationKind kind){
        if(known==null||string.IsNullOrEmpty(key)||flying||tag==9||kind==InvocationKind.Sight)return false;
        int i=key.LastIndexOf("unit_",StringComparison.Ordinal);
        if(i>0&&(key[i-1]=='_'||key[i-1]==':'))key=key.Substring(i);
        int ask=kind==InvocationKind.Gaze?1:2;
        if(known.TryGetValue(key,out var mask))return (mask&ask)!=0;
        if(key.StartsWith("unit_cha_",StringComparison.Ordinal)||key.StartsWith("unit_dae_",StringComparison.Ordinal))return false;
        if(tag is 4 or 5)return ask==2;
        if(vehicle||tag is not (1 or 2 or 3 or 8))return false;
        return !builder||ask==2;
    }
}

internal enum InvocationKind { Gaze, Confusion, Sight }
internal readonly record struct InvocationRule(string Id,InvocationKind Kind,string Tech,string[] Holders,
                                               int Cooldown,float Req,float Power){
    internal const int Rate=16;
    internal const string Gaze="unit_dae_gaze_of_murder";
    internal const string Confusion="unit_cha_ritual_confusion";
    internal const string Eye="unit_cha_ritual_eye";
    internal const string Source="58d903674756cd104036e21fcb6377ef0e073ff00bf85e948e3d31a1813f7c6d";
    internal int Channel=>Kind switch{InvocationKind.Gaze=>10*Rate,InvocationKind.Confusion=>25*Rate,_=>30*Rate};
    internal int End=>Kind switch{InvocationKind.Gaze=>162,InvocationKind.Confusion=>55*Rate,_=>30*Rate};
    internal bool Allows(string actor)=>actor!=null&&Array.IndexOf(Holders,actor)>=0;
    internal static bool Known(string key)=>key is Gaze or Eye or Eye+"_prince" or Confusion or Confusion+"_prince";
    // Exactly the suffixes accepted by the host's Spells.Matches for an order.
    // Keep the catalogue itself strict. Do not admit aliases as a sixth spell.
    static readonly string[] Keys={Gaze,Eye,Eye+"_prince",Confusion,Confusion+"_prince"};
    internal static string Resolve(string key){
        if(Known(key))return key;
        if(string.IsNullOrEmpty(key))return null;
        foreach(var id in Keys){
            int split=key.Length-id.Length-1;
            if(split>=0&&(key[split]==':'||key[split]=='_')&&key.EndsWith(id,StringComparison.Ordinal))
                return id;
        }
        return null;
    }
    internal static InvocationRule Define(string id){
        if(id==Gaze)return new(id,InvocationKind.Gaze,"res_dae_wargear11",new[]{"unit_dae_daemon_prince",
            "unit_dae_lord","unit_dae_lord_khorne","unit_dae_lord_nurgle","unit_dae_lord_slaanesh","unit_dae_lord_tzeentch"},300,0,0);
        if(!Known(id))throw new InvalidDataException(id);
        bool prince=id.EndsWith("_prince",StringComparison.Ordinal);
        var casters=new[]{prince?"unit_cha_daemon_prince":"unit_cha_sorcerer"};
        return id.StartsWith(Eye,StringComparison.Ordinal)?
            new(id,InvocationKind.Sight,"res_cha_ritual_eye_addon",casters,70,0,0):
            new(id,InvocationKind.Confusion,"res_cha_ritual_confusion_addon",casters,prince?500:800,653.75f,57);
    }
    internal static Dictionary<string,InvocationRule> Read(string file){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(file));
        var root=doc.RootElement;
        var settings=root.GetProperty("chaos_invocations");
        if(settings.GetProperty("source").GetString()!=Source||settings.GetProperty("version").GetInt32()!=1)
            throw new InvalidDataException("ability data");
        var rules=new Dictionary<string,InvocationRule>(5,StringComparer.Ordinal);
        foreach(var entry in settings.GetProperty("cards").EnumerateObject()){
            var r=Define(entry.Name);
            var spec=entry.Value;var net=spec.GetProperty("playerPrice");var holders=spec.GetProperty("holders");
            if(spec.GetProperty("topic").GetString()!=r.Tech||net[0].GetSingle()!=r.Req||net[1].GetSingle()!=r.Power||
                holders.GetArrayLength()!=r.Holders.Length)throw new InvalidDataException(entry.Name);
            int j=0;foreach(var h in holders.EnumerateArray())if(h.GetString()!=r.Holders[j++])throw new InvalidDataException(r.Id);
            rules.Add(r.Id,r);
        }
        if(rules.Count!=5)throw new InvalidDataException("missing ability");
        var seen=new HashSet<string>();
        foreach(var s in root.GetProperty("spells").EnumerateArray()){
            string key=s.GetProperty("unit").GetString();
            if(!rules.TryGetValue(key,out var r))continue;
            var required=root.GetProperty("unit_requires").GetProperty(key);
            var near=s.GetProperty("near");
            if(s.GetProperty("kind").GetString()!="stages"||s.GetProperty("stages").GetArrayLength()!=0||
               s.GetProperty("recharge").GetInt32()!=r.Cooldown||!seen.Add(key)||s.GetProperty("R").GetSingle()!=r.Req||
               s.GetProperty("P").GetSingle()!=r.Power||required.GetArrayLength()!=1||required[0].GetString()!=r.Tech||
               near.GetArrayLength()!=r.Holders.Length)throw new InvalidDataException("ability route "+key);
            int j=0;foreach(var h in near.EnumerateArray())if(h.GetString()!=r.Holders[j++])throw new InvalidDataException(key);
        }
        if(seen.Count!=5)throw new InvalidDataException("ability coverage");
        TargetClasses.Read(settings);
        return rules;
    }
}

// A leader strike cannot consume a second squad member. Keep at least one hit
// point through the two lifts. Resolve the last strike against that same life.
internal readonly record struct GazeStep(int First,int Second,bool Finish){
    // Source intervals are 0.08 and 0.04 seconds. Determine due pulses by
    // absolute tick, independent of frame count or a late observer.
    static int Due(int elapsed,int begin,int interval,int duration){
        int t=elapsed*100-begin*16;
        if(t<0)return 0;
        return Math.Min(t/(interval*16)+1,(duration+interval-1)/interval);
    }
    internal static GazeStep Between(int previous,int elapsed){
        if(elapsed<0||elapsed<=previous||previous>=162)return default;
        int t=Math.Min(elapsed,162),p=Math.Max(previous,-1);
        return new(Due(t,0,8,500)-Due(p,0,8,500),Due(t,508,4,500)-Due(p,508,4,500),t>=162);
    }
    internal float Pulse=>First*2.75f+Second*1.375f;
    internal float Strike=>Finish?10000f:0f;
    internal float Leech=>First*3f+Second*1.5f+(Finish?100f:0f);
    internal float Damage(float health,float floor){
        if(!float.IsFinite(health)||!float.IsFinite(floor)||health<=0||floor<0||health<=floor)return 0;
        return Math.Clamp(Pulse+Strike,0,Math.Max(0,health-floor-(Finish?0:1)));
    }
    internal float Restore(float confirmedLoss)=>float.IsFinite(confirmedLoss)?Math.Clamp(confirmedLoss,0,Leech):0;
}
