// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Adapted within AIA from Continuity-R2/DirectPolicy.cs (6b5e9fef13c2).
using System;
namespace Demeisen.Chaos.Sound;
internal static class DirectPolicy{
    internal static bool Collection(string name){
        string n=(name??"").ToLowerInvariant();
        return n.StartsWith("sfx_coll_",StringComparison.Ordinal)&&!n.Contains("loop")&&
            !n.Contains("impact")&&!n.Contains("ui_")&&!n.Contains("ambient");
    }
    internal static bool Accept(int created,int current,IntPtr source,IntPtr actual,string role,string kind,string name){
        if(created!=current||actual==IntPtr.Zero||!Collection(name))return false;
        if(role=="fx_fire")return source==actual&&kind=="Weapon";
        if(role=="fx_die")return source==IntPtr.Zero&&kind=="Death";
        return false;
    }
}
