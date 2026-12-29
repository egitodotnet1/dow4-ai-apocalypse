// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Values in ChapterColours.cs are attributed to narfman0 in the accompanying MIT notice.
using System;
using System.Collections.Generic;
using System.Text;

namespace DoW4UAPort;

internal static partial class ChaosPolicy
{
    internal const int Faction=6;
    internal const string Default="blacklegion";

    // A battle result is authoritative, including an explicit non-Chaos assignment.
    // The lobby is only a fallback until the slot exists in the simulation.
    internal static bool Owned(int? battle,int? lobby) => (battle??lobby)==Faction;

    internal static string Fold(string value)
    {
        var result=new StringBuilder();
        if(value!=null)foreach(char c in value)
            if(char.IsLetterOrDigit(c))result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }

    internal static bool SpaceAsset(string name,bool fromTable)
    {
        if(fromTable||string.IsNullOrEmpty(name))return true;
        string s=Fold(name);
        return s.StartsWith("spm",StringComparison.Ordinal)||s.StartsWith("bdgspm",StringComparison.Ordinal)
            ||s.StartsWith("unitspm",StringComparison.Ordinal)||s.StartsWith("bdgcha",StringComparison.Ordinal)
            ||s.StartsWith("unitcha",StringComparison.Ordinal)||s.Contains("thunderhawk",StringComparison.Ordinal)
            ||s is "chahq" or "chaos" or "chaoshq";
    }

    internal static string Named(string input)
    {
        string k=Fold(input);
        foreach(var key in Profiles.Keys)
            if(k==key||k=="modkitchaos"+key||k=="chaos"+key||k=="aia"+key)return key;
        return null;
    }

    internal static bool IsDefaultDonor(string input)
        => Fold(input) is "" or "modkitchaosdefault" or "blacktemplars" or "blacktemplar" or "bloodravens"
                         or "ultramarines" or "default" or "chaos";

    internal static string Choose(string configured,string chosen,string result)
        => Named(chosen)??Named(result)??Named(configured)??Default;

    internal static int Layer(string key,string primary,string secondary,string trim,int r,int g,int b)
    {
        string name=Fold(key);
        if(name.Length==0)return -1;
        if(name==Fold(trim))return 2;
        if(name==Fold(secondary))return 1;
        if(name==Fold(primary))return 0;
        // Do not recolour glass, exhaust, metallic hardware, lights or weapons.
        if(Contains(name,"emiss","light","lens","glow","metal","silver","steel","exhaust","glass","gun","weapon","skin","rubber","leather","eye","flame","cloth","script","bone","parchment","seal"))return -1;
        if(Contains(name,"trim","gold","brass","tertiary","ornament","border","accent","edge","filigree"))return 2;
        if(Contains(name,"secondary","shoulder","stripe","wing","panel","heraldry","marking"))return 1;
        if(Contains(name,"primary","armour","armor","hull","vehicle","basecolor","basecolour","fuselage","plate"))return 0;
        if(Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b))<26)
        {
            if(Math.Max(r,Math.Max(g,b))<84)return 0;
            if(Math.Min(r,Math.Min(g,b))>160)return 1;
        }
        return -1;
    }
    static bool Contains(string name,params string[] tokens)
    {
        foreach(string v in tokens)if(name.Contains(v,StringComparison.Ordinal))return true;
        return false;
    }
}
