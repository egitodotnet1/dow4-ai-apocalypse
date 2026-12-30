// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
namespace Demeisen.Chaos;

// A melee event supplies the victim's transform, not the swinging limb.
// A squad-only source is usable only when the simulation identifies the
// exact living owner of that weapon within the same squad.
internal sealed class MeleeOwners {
    internal MountedNames Mounts;
    readonly int[] life;
    readonly Dictionary<int,int> members=new();
    internal MeleeOwners(int[] alive){life=alive;}
    internal void Add(int weapon,int member){
        if(weapon<0||member<0||Array.IndexOf(life,member)<0)return;
        if(!members.TryAdd(weapon,member)&&members[weapon]!=member)members[weapon]=-1;
    }
    internal bool Accepts(int weapon,int member){
        return weapon>=0&&member>=0&&Array.IndexOf(life,member)>=0&&
            (!members.TryGetValue(weapon,out var explicitOwner)||explicitOwner==member);
    }
    internal int Find(int weapon)=>members.TryGetValue(weapon,out int member)?member:-1;
}
