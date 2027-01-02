// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos.Sound;

// Require a native actor-owned shout and a terminal token. A jump is not
// a substitute for a move or generic ability. Existing variants take priority.
internal static class NamedShout {
    static readonly string[] Specific={
        "destroyed_notifications","plague_idle","deepstrike","lay_mines","jump","idle"
    };
    internal static string Candidate(string call,string asset,string mapped){
        if((call!="NoCall"&&call!="Ability")||(mapped!=""&&mapped!="ability")||
           string.IsNullOrEmpty(asset)||asset.Length>240)return null;
        if(asset.Contains("deselect",StringComparison.OrdinalIgnoreCase)||
           asset.Contains("declin",StringComparison.OrdinalIgnoreCase)||
           asset.Contains("invalid",StringComparison.OrdinalIgnoreCase)||
           asset.Contains("cancel",StringComparison.OrdinalIgnoreCase)||
           asset.Contains("preview",StringComparison.OrdinalIgnoreCase)||
           asset.Contains("ambient",StringComparison.OrdinalIgnoreCase)||
           asset.Contains("loop",StringComparison.OrdinalIgnoreCase)||
           asset.Contains("fail",StringComparison.OrdinalIgnoreCase))return null;
        foreach(string key in Specific){
            int start=asset.Length-key.Length;
            if(start<0||!asset.EndsWith(key,StringComparison.OrdinalIgnoreCase))continue;
            if(start>0&&asset[start-1]!='_')return null;
            if(call=="Ability"&&key!="deepstrike"&&key!="jump"&&key!="lay_mines")return null;
            return key;
        }
        return null;
    }
}
