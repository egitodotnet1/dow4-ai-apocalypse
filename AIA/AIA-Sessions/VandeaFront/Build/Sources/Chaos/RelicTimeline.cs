// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos;

// The host refreshes its accounts once a second. Give it whole battle seconds
// so a skipped render frame does not shift every subsequent refresh. Bookings
// retain the exact fraction of a second for the reservation age comparison.
internal sealed class RelicTimeline {
    internal const int Hz=16;
    nint owner;
    long start,latest;
    float origin;
    internal bool Engaged=>owner!=0;
    internal float Begin(nint battle,int tick,bool local,float raw){
        owner=0;
        if(!local||battle==0||!float.IsFinite(raw)||raw<0)return raw;
        owner=battle;
        start=latest=Math.Max(0,tick);
        origin=MathF.Floor(raw);
        return origin;
    }
    internal bool Owns(nint battle)=>Engaged&&owner==battle;
    internal float Last=>origin+(latest-start)/Hz;
    internal float Read(nint battle,int tick,bool booking,float raw){
        if(!Owns(battle))return raw;
        latest=Math.Max(latest,tick);
        return booking?origin+(latest-start)/(float)Hz:Last;
    }
}
