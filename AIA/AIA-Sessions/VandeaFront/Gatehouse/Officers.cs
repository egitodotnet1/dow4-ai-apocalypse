// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using KingArt.BattleLib;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Log=DoW4AIAMap.Plugin;
namespace NorthVandea;
internal sealed partial class RidgeBattle {
    readonly Relief detail=new();
    readonly int[] again=new int[5];
    int dispatch;
    // Centre four observations in each match second. Repeated integer
    // division (30/4 -> 7 ticks) walks the check across the second boundary.
    internal static int NextDetail(int tick,int rate) {
        long eighth=8L*tick/rate;
        long next=eighth+1+(eighth&1);
        return (int)Math.Min(int.MaxValue,(next*rate+7)/8);
    }
    void AttendDetail(Battle b) {
        if(dispatch>now||watch==null)return;
        dispatch=NextDetail(now,hz);
        for(int i=0;i<2;i++){
            var id=(GateId)i;
            var unit=detail.Crew(id);
            if(!unit.Good||watch.Working(id).Active)continue;
            bool opening=unit.Slot!=1;
            if(watch.Door(id).Phase!=(opening?GatePhase.Sealed:GatePhase.Open)||
               !Life(b,unit.Squad,(Slot)unit.Slot,out var actor)||actor.Pointer!=unit.Life||
               !Bot(b,unit.Slot)){
                detail.Drop(id);continue;
            }
            if(opening&&watch.Access(id)!=100)continue;
            if(!opening&&watch.Access(id)==100)continue;
            if(watch.Start(now,id,unit,opening,this)==TaskResult.Started&&seenAction++<20)
                Log.L.LogInfo($"North Vandea • AI {unit.Slot} attending {id} at {now}");
        }
        if(!FieldService.Firing)return;
        for(int s=2;s<=4;s++){
            var id=Relief.Face(s);
            if(again[s]>now||orders[(int)id,s].Active||watch.Door(id).Phase!=GatePhase.Sealed||
               watch.Working(id).Active||!Bot(b,s))continue;
            again[s]=now+hz*2;
            var pick=detail.Battery(s);
            if(pick.Good&&StartGun(b,pick,id))continue;
            // Engines keep their pre-surveyed positions and take only legal shots.
            var wing=wings[s];
            if(wing==null)continue;
            foreach(var row in wing.People)
                if(Relief.Engine(row.Key)&&StartGun(b,new(s,row.Entity,row.Life,true),id))break;
        }
    }
}
