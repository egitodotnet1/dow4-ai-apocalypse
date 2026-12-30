// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Attack moves get a squad to the landmark. The actual ConquerSystem decides
// whether standing there is enough, or an explicit, reversible order is needed.
using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Control;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Ids=Il2CppSystem.Collections.Generic.List<int>;
using Log=DoW4AIAMap.Plugin;
namespace NorthVandea;

internal sealed partial class RidgeBattle {
    readonly record struct Attempt(int Entity,int Tick,int Unit,nint Life);
    readonly Attempt[,] claims=new Attempt[5,4];
    readonly MusterSites checkPost=new();
    readonly Ids checkIds=new();

    // Conquer orders and any current or pending managed orders have priority over
    // the map's own attack movements, even on sites outside the three landmarks.
    static bool Committed(Battle b,int id){
        var orders=b._orderSystem;
        if(orders!=null&&(orders.HasActiveOrder(id)||orders.HasQueuedOrder(id)))return true;
        var c=b._conquerSystem;
        return c!=null&&(c.IsOrderedToConquer(id)||c.TryGetConquerorId(id,out var target)&&c.IsConquering(target));
    }
    static float Arrival(Battle b,in FileMember u,Aim aim,in Posts markers){
        int i=(int)aim;
        var c=b._conquerSystem;
        if(!u.Line||i<1||i>3||c==null)return 13f;
        int entity=markers.At(i).Entity;
        if(entity<=0||!c.IsConquerable(entity,out var post))return 13f;
        float range=c.GetConquerableRange(post);
        return float.IsFinite(range)&&range>0?Math.Clamp(range*.72f,.75f,13f):13f;
    }
    bool AtPost(Battle b,int who,in FileMember squad,Detachment wing,in Front front,in Posts posts){
        var c=b._conquerSystem;
        var orders=b._orderSystem;
        if(!squad.Line||c==null||!c.CanConquer(squad.Entity))return false;
        var slot=(Slot)who;
        for(int p=1;p<=3;p++){
            var mark=posts.At(p);
            if(mark.Entity<=0||front.Secured(p)||!front.Exists(p))continue;
            float distance=GroundMark.Site(p).Distance2(squad.Feet);
            if(distance>42*42||!c.IsConquerable(mark.Entity,out var site))continue;
            float range=c.GetConquerableRange(site);
            if(!float.IsFinite(range)||range<=0)continue;
            if(!c.IsConqueringPossible(mark.Entity,slot))continue;
            if(!c.IsOrderRequired(site))return distance<=range*range;
            if(orders==null||distance>MathF.Pow(Math.Clamp(range+10f,15f,42f),2))continue;
            int t=b.CurrentTick;
            var prior=claims[who,p];
            if(prior.Entity==mark.Entity&&t>=prior.Tick){
                // Let a surviving assigned squad carry on. If it died, permit
                // another local squad to step in on this scan.
                if(Life(b,prior.Unit,slot,out var living)&&living.Pointer==prior.Life&&
                   (t-prior.Tick<hz*12||c.IsOrderedToConquer(prior.Unit)||
                    c.TryGetConquerorId(prior.Unit,out var owner)&&c.IsConquering(owner)))
                    return prior.Unit==squad.Entity||distance<=range*range;
            }
            // Native checks take precedence. Do not target a reused id, a
            // structure replaced with a listening post or a freshly allied point.
            var current=ReadPosts(b,checkPost,checkIds);
            if(current.At(p)!=mark||(current.With(Friends(b,who))&(1<<(p-1)))!=0)return true;
            if(!ReadMember(b,slot,squad.Entity,wing,out var again)||!again.Line||
               again.Life!=squad.Life||again.Key!=squad.Key||!again.Feet.Good||
               GroundMark.Site(p).Distance2(again.Feet)>MathF.Pow(Math.Clamp(range+10f,15f,42f),2)||
               !c.IsConquerable(mark.Entity,out var latest)||latest!=site||!c.IsOrderRequired(latest)||
               !c.CanConquer(again.Entity)||!c.IsConqueringPossible(mark.Entity,slot)||
               !Bot(b,who)||b.CurrentTick!=t||Committed(b,again.Entity))return true;
            // A fresh list can be retained by the game's order queue.
            Ids ids=new();ids.Add(again.Entity);
            claims[who,p]=new(mark.Entity,t,again.Entity,again.Life);
            orders.AddConquerOrder(ids,mark.Entity,OrderExecutionType.Override);
            if(wing.Claims++<6)
                Log.L.LogInfo($"North Vandea • AI {who} offered capture of T{p} to squad {again.Entity} • awaiting native ownership");
            return true;
        }
        return false;
    }
}
