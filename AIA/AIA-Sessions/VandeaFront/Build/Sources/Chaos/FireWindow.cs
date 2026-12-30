// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
namespace Demeisen.Chaos;

// Bound private QA without stranding a launch when the window fills.
// Reserve a terminal callback for all launches and a draw submission for
// custom visuals. Missing callbacks stay unresolved, never inferred.
internal sealed class FireWindow {
    internal const int Limit=48000;
    const int MaxOutstanding=1536;
    readonly HashSet<int> geometry=new(),terminal=new(),touch=new();
    readonly int capacity;
    internal int Count {get;private set;}
    internal int Pending=>Geometry+terminal.Count;
    internal int Geometry=>geometry.Count+touch.Count;
    internal int Melee=>touch.Count;
    internal int Terminal=>terminal.Count;
    internal int FirstExcludedTick {get;private set;}=-1;
    internal bool Closed {get;private set;}
    internal int Omitted {get;private set;}
    internal FireWindow(int limit=Limit){
        if(limit<1||limit>Limit)throw new ArgumentOutOfRangeException(nameof(limit));
        capacity=limit;
    }
    internal bool Include(string kind,int serial,string method,int tick){
        if((kind is "flightMesh" or "flameFeed")&&geometry.Remove(serial)||
           (kind is "impact" or "missImpact")&&terminal.Remove(serial)||
           kind=="contactMesh"&&method=="contact"&&touch.Remove(serial)){
            Count++;return true;
        }
        bool launch=kind is "launch" or "miss" or "sustain";
        bool custom=launch&&method=="custom";
        // Noxious Touch produces a swing callback and a submitted contact
        // mesh. It has no projectile launch, travel or terminal callback.
        bool melee=kind=="touch"&&method=="contact";
        int required=custom?3:(launch||melee)?2:1;
        if(Closed||Count+Pending+required>capacity||launch&&terminal.Count>=MaxOutstanding||
           (custom||melee)&&Geometry>=MaxOutstanding){
            if(!Closed)FirstExcludedTick=tick;
            Closed=true;Omitted++;return false;
        }
        if(launch)terminal.Add(serial);
        if(custom)geometry.Add(serial);
        if(melee)touch.Add(serial);
        Count++;return true;
    }
}
