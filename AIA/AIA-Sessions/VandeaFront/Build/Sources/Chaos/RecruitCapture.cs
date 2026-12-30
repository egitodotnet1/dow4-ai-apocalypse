// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using KingArt.BattleLib.Upgrades;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
namespace Demeisen.Chaos;

// Only called on the simulation thread. The installed list alone does not
// distinguish a new champion from the other users of the same native model.
internal static class RecruitCapture {
    internal static RecruitRead Read(UpgradeSystem system,Slot owner,int squad,int[] life,Quartermaster stock,string unit){
        var slots=system.GetUpgradeSlots(squad);
        if(slots==null||slots.Length==0||slots.Length>64||system.GetUpgradeSlotCount(squad)!=slots.Length)
            return RecruitRead.Missing("slots");
        var rows=new List<RecruitSlot>();
        for(int j=0;j<slots.Length;j++){
            var slot=slots[j];
            if(slot==null)return RecruitRead.Missing("slot");
            bool installed=slot.IsInstalled(),slotted=slot.IsSlotted();
            if(!slotted){
                if(installed||slot.IsExecutionPending||slot.IsBeingReplaced())return RecruitRead.Missing("incomplete");
                continue;
            }
            string key=system.GetUpgradeOption(owner,slot.SlottedUpgrade)?.Identifier;
            if(string.IsNullOrEmpty(key))return RecruitRead.Missing("option");
            if(!stock.Followers.TryGetValue(key,out var option))continue;
            if(option.unit!=unit)return RecruitRead.Missing("foreign");
            bool busy=!installed||slot.IsExecutionPending||slot.IsActionsSkipped||slot.IsBeingReplaced()||slot.IsUpgrading();
            bool provider=slot.HasSubEntityProvider();
            int count=slot.HasRelatedSubEntities()?slot.GetRelatedSubEntitiesCount():0;
            var matched=new List<int>();
            if(count>0)foreach(int member in life)if(member>0&&slot.HasRelatedSubEntity(member))matched.Add(member);
            rows.Add(new RecruitSlot(slot.Id,key,busy,provider,count,matched.ToArray()));
        }
        return rows.Count==0?RecruitRead.Empty:new RecruitRead("",rows.ToArray());
    }
}
