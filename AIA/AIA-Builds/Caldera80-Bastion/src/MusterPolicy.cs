// Original AI Apocalypse contributions (c) 2026 Demeisen
// SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// No Claude-assisted work. See LICENSE section 2(e). Third-party terms remain in force.
using System;
namespace DoW4AIAMap;

// Pure thresholds for a private Sunreach skirmish. No funds, units or buildings are granted.
// A positive budget is expanded only after the opening economy phase. A zero means leave it alone.
internal readonly record struct Goals(int MinCount, int MinRating, int DesiredCount, int DesiredRating);
internal static class MusterPolicy {
    internal static Goals Size(Goals g, int phase) {
        if (phase < 1 || g.MinCount < 1 || g.MinRating < 1 ||
            g.DesiredCount < g.MinCount || g.DesiredRating < g.MinRating ||
            g.DesiredCount > 100 || g.DesiredRating > 10000) return g;
        int count = g.DesiredCount + Math.Clamp((g.DesiredCount + 3) / 4, 2, 5);
        int strength = (g.DesiredRating * 5 + 3) / 4;
        int ready = Math.Max(g.MinCount, Math.Min(16, (3 * count + 3) / 4));
        int rating = Math.Max(g.MinRating, Math.Min(g.DesiredRating, (strength * 3 + 4) / 5));
        return new Goals(ready, rating, count, strength);
    }
    internal static int Forts(int current, int phase) {
        if (current <= 0 || current > 16 || phase <= 0) return current;
        // One extra site per category. Add another for a common late-game structure.
        return current + (phase >= 3 && current >= 4 ? 2 : 1);
    }
    internal static float Priority(float weight, int phase) {
        if (phase < 1 || weight <= 0 || weight >= 1 || !float.IsFinite(weight)) return weight;
        return weight + (1f - weight) * (phase == 1 ? .17f : .32f);
    }
    // A call to TryChooseBestAgent selects a candidate only. Native planning
    // marks its request Unconfirmed again on later ticks. For a few seconds
    // keep a single already-selected, unstarted job in contention. Never
    // transfer this preference to another request or past a phase change.
    internal sealed class PendingSite {
        int begin=-1, until=-1, phase=-1, request=-1;
        internal void Select(int tick,int hz,int index) {
            begin=tick;until=tick+Math.Clamp(hz,1,120)*6;phase=index;request=-1;
        }
        internal bool Open(int tick,int index)=>tick>=begin&&tick<=until&&index==phase&&begin>0;
        internal bool Continue(int tick,int index,int count,int id,bool waiting) {
            if(!Open(tick,index))return false;
            if(count!=1||id<0||!waiting||(request>=0&&request!=id)){
                if(request>=0||count!=0)until=-1;
                return false;
            }
            request=id;return true;
        }
    }
    internal const float FortBid=.9725f;
    internal static bool Budget(int seconds, int phase, int built, int builders, int industry,
        int army, float requisition, float power, int sites, int requests, float native,
        float military, float production) {
        if (seconds<120 || phase<1 || built<0 || built>=6 || builders<=0 || industry<1 ||
            sites<=0 || requests!=0 || army<3 || !float.IsFinite(requisition) || !float.IsFinite(power) ||
            !float.IsFinite(native) || !float.IsFinite(military) || !float.IsFinite(production))return false;
        // Never vouch for a zero-value choice or dislodge a critical economic opening.
        // The game still chooses the actual structure, place, builder and payment.
        if(native<.04f||native>=FortBid||production>=.96f||military>=.98f)return false;
        // In the matched Very Hard game the upper quartile at actual fort
        // choices was about 110–125 requisition. Keep a larger opening buffer.
        return power>=40 && requisition>=(army<6 ? 230 : 120);
    }
    internal static int NextOpportunity(int now,int hz,bool accepted) =>
        now + Math.Max(1,hz)*(accepted?102:19);
    internal static int Groups(int nativeLimit) => nativeLimit > 1 ? 1 : nativeLimit;
    // Hold only a fresh base assault. No interference with base defense or a push already under way.
    internal static bool Ready(int seconds, int count, int rating, Goals g, bool threatened, bool engaged) {
        if (threatened || engaged || seconds >= 90 || seconds < 0) return true;
        return (count >= g.MinCount && rating >= g.MinRating) ||
               count >= g.DesiredCount || rating >= g.DesiredRating;
    }
}
