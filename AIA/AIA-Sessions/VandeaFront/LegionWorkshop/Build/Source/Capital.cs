// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Suggest an available native option on the same producer to PackAI.Produce.
// No spawn, selection, debit, timer, population, research or ownership mutation.
using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Options=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Production.ProductionOptionId>;
using Log=DoW4AIAMap.Plugin;

namespace NorthVandea;

internal sealed partial class RidgeBattle {
    readonly Options options=new();
    internal static Hull MatchHull(string production){
        var canonical=Commissions.Titan(production);
        if(canonical!=null)foreach(var h in NorthernArmy.Hulls)if(canonical==h.Id)return h;
        return null;
    }
    static bool Learned(Battle b,Slot seat,Hull k){
        if(b._researchSystem==null)return false;
        if(WarCouncil.RequiredMark(k.Id)!=0&&!WarCouncil.Faith(k.Id,
            b._researchSystem.IsResearched(seat,"res_cha_mark_khorne_research"),
            b._researchSystem.IsResearched(seat,"res_cha_mark_nurgle_research"),
            b._researchSystem.IsResearched(seat,"res_cha_mark_slaanesh_research"),
            b._researchSystem.IsResearched(seat,"res_cha_mark_tzeentch_research")))return false;
        foreach(var topic in k.Tech)if(!b._researchSystem.IsResearched(seat,topic))return false;
        return true;
    }
    internal bool Vacant(Battle b,Slot seat,Hull k,string menu){
        var queue=b._productionSystem;
        if(queue==null||b._unitSystem==null||b._combatSystem==null)return false;
        if(queue.GetUnitInProductionCountForBattleSlotWithIdentifier(seat,k.Id)>0||
           (menu!=k.Id&&queue.GetUnitInProductionCountForBattleSlotWithIdentifier(seat,menu)>0))return false;
        lookup.Clear();
        b._unitSystem.GetBattleSlotUnitsEntityIds(seat,lookup);
        for(int j=0;j<lookup.Count;j++){
            if(!b._unitSystem.TryGetUnit(lookup[j],out KingArt.BattleLib.Entities.Unit u)||u==null||u.BattleSlotId!=seat||
               u.EntityId!=lookup[j]||u.MemberCount<=0||u.Identifier!=k.Id)continue;
            if(!b._combatSystem.TryGetDamageModelId(u.EntityId,out var dm)||
               !b._combatSystem.IsDead(dm,KingArt.BattleLib.Combat.UnitAttachmentTargeting.Both))return false;
        }
        return true;
    }
    internal bool Admission(Battle b,Slot seat,string name){
        var k=MatchHull(name);
        if(k==null)return true;
        if(Learned(b,seat,k)&&Vacant(b,seat,k,name))return true;
        if(b._battleParticipantSystem.LocalBattleSlotId==seat)
            Notify("Check the Titan's research, active units and production queue.");
        return false;
    }
    static bool Price(ProductionOptionModel option,out float r,out float p){
        r=p=0;
        var list=option.BuildCosts;
        if(list==null||list.Count>12)return false;
        for(int i=0;i<list.Count;i++){
            var item=list[i];
            if(!float.IsFinite(item.Amount)||item.Amount<0)return false;
            if(item.TypeOfResource==ResourceType.Requisition)r+=item.Amount;
            else if(item.TypeOfResource==ResourceType.Power)p+=item.Amount;
            else if(item.TypeOfResource!=ResourceType.Population&&item.Amount>0)return false;
        }
        return float.IsFinite(r+p);
    }
    int Detail(Battle b,Slot seat){
        if(b._unitSystem==null||b._combatSystem==null)return 0;
        lookup.Clear();b._unitSystem.GetBattleSlotUnitsEntityIds(seat,lookup);
        int spare=0;
        for(int i=0;i<lookup.Count;i++){
            if(!Life(b,lookup[i],seat,out var actor)||!NorthernArmy.Fighters.Contains(actor.Identifier))continue;
            if(++spare>=5)break;
        }
        return spare;
    }
    static bool FightingOrder(ProductionOptionModel order){
        string k=order.Identifier;
        if(string.IsNullOrEmpty(k)||order.SpawnsBuildingInsteadOfUnit||order.PopulationCost<=0)return false;
        if(NorthernArmy.Fighters.Contains(k))return true;
        foreach(var key in NorthernArmy.Fighters){
            int j=k.Length-key.Length;
            if(j>0&&k[j-1] is (':' or '_' or '/')&&k.EndsWith(key,StringComparison.Ordinal))return true;
        }
        return false;
    }
    bool Retain(Battle b,Slot seat,WarChest budget,int now,out int line){
        line=0;
        var s=b._structureSystem;
        var ps=b._productionSystem;
        int e=budget.Entity;
        var k=budget.Priority;
        if(now>=budget.Expire||now-budget.LastGain>=90*hz||!Learned(b,seat,k)||
           !s.IsStructure(e,out var handle)||s.GetEntityId(handle)!=e||s.GetBattleSlotId(handle)!=seat||
           s.GetIdentifier(handle)!=k.Place||!s.IsConstructionFinished(handle)||
           !ps.IsProductionProvider(e,out var owner)||!ps.TryGetActiveProductionOption((ProductionOptionId)budget.Order,out var offer)||
           offer==null||offer.ProductionProviderId!=owner||MatchHull(offer.Identifier)!=k||offer.SpawnsBuildingInsteadOfUnit||
           (int)offer.Status!=0||offer.PopulationCost<=0||offer.PopulationCost>160||
           !Price(offer,out float r,out float p)||r<=0||p<=0||!Vacant(b,seat,k,offer.Identifier))return false;
        var producer=ps.GetProductionProvider(owner);
        if(producer==null||producer.AvailableProductionSlots<=0)return false;
        var cash=b._resourceSystem;
        float limit=cash.GetResourceLimit(seat,ResourceType.Population);
        float available=limit-cash.GetResource(seat,ResourceType.Population);
        if(!float.IsFinite(available)||available<0||available>limit||!Permits(b,seat))return false;
        if(available<offer.PopulationCost&&limit<offer.PopulationCost*2+30)return false;
        budget.Spare=available-offer.PopulationCost;
        line=Detail(b,seat);
        return line>=3;
    }
    internal bool Prefer(Battle b,int entity,Slot seat,ref ProductionOptionId requested){
        int time=b.CurrentTick;
        if(!Bot(b,(int)seat)||(int)requested<0||time<hz*150||entity<=0)return true;
        var wallet=b._resourceSystem;
        var s=b._structureSystem;
        var queue=b._productionSystem;
        if(queue==null||s==null||wallet==null||!s.IsStructure(entity,out var building)||
           s.GetEntityId(building)!=entity||s.GetBattleSlotId(building)!=seat||!s.IsConstructionFinished(building)||
           !queue.IsProductionProvider(entity,out var owner)||!queue.TryGetActiveProductionOption(requested,out var original)||
           original==null||original.ProductionProviderId!=owner)return true;
        var provider=queue.GetProductionProvider(owner);
        if(provider==null||provider.AvailableProductionSlots<=0)return true;
        var budget=purse[(int)seat]??=new();
        if(time<budget.Rest)return true;
        var own=s.GetIdentifier(building);
        Hull plan=null;
        int accepted=-1;
        int line=0;
        if(budget.Priority!=null&&!Retain(b,seat,budget,time,out line)){
            budget.Cancel(time,hz);return true;
        }
        // Never repurpose a spell, repair, worker or unknown mod order as a vehicle.
        if(!Price(original,out float cost,out float electric)||!FightingOrder(original))return true;
        if(budget.Priority!=null&&budget.Entity!=entity)
            return budget.Continue(time,hz,cost,electric,line,false,original.PopulationCost);
        if(budget.Priority==null&&!Permits(b,seat))return true;
        options.Clear();
        queue.GetAvailableProductionOptionsFill(owner,options);
        if(options.Count>160){budget.Cancel(time,hz);return true;}
        int score=-1;
        float purseR=wallet.GetResource(seat,ResourceType.Requisition);
        float purseP=wallet.GetResource(seat,ResourceType.Power);
        float capacity=wallet.GetResourceLimit(seat,ResourceType.Population);
        float free=capacity-wallet.GetResource(seat,ResourceType.Population);
        for(int option=0;option<options.Count;option++){
            var token=options[option];
            if((int)token<0||(int)token>=8192||budget.Priority!=null&&budget.Order!=(int)token||
               !queue.TryGetActiveProductionOption(token,out var offer)||offer==null||offer.ProductionProviderId!=owner||
               (int)offer.Status!=0||offer.SpawnsBuildingInsteadOfUnit)continue;
            var candidate=MatchHull(offer.Identifier);
            if(candidate==null||candidate.Place!=own||!Learned(b,seat,candidate)||!Vacant(b,seat,candidate,offer.Identifier)||
               !Price(offer,out float value,out float watts))continue;
            int quality=WarCouncil.Score(candidate.Id,budget.Priority?.Id,b.RandomSeed,(int)seat,budget.Tries,
                  purseR,purseP,free,capacity,value,watts,offer.PopulationCost);
            if(quality>score){plan=candidate;score=quality;accepted=option;}
        }
        if(accepted<0){budget.Cancel(time,hz);return true;}
        {
            int index=accepted;
            var id=options[index];
            if(!queue.TryGetActiveProductionOption(id,out var offer)||offer==null||offer.ProductionProviderId!=owner||
               (int)offer.Status!=0||offer.SpawnsBuildingInsteadOfUnit||MatchHull(offer.Identifier)!=plan){budget.Cancel(time,hz);return true;}
            if(!Vacant(b,seat,plan,offer.Identifier)||!Price(offer,out float r,out float p)||r<=0||p<=0||
               offer.PopulationCost<=0||offer.PopulationCost>160){budget.Cancel(time,hz);return true;}
            float limit=wallet.GetResourceLimit(seat,ResourceType.Population);
            float available=limit-wallet.GetResource(seat,ResourceType.Population);
            float spare=available-offer.PopulationCost;
            float needR=r-wallet.GetResource(seat,ResourceType.Requisition);
            float needP=p-wallet.GetResource(seat,ResourceType.Power);
            if(!float.IsFinite(available+needR+needP)||available<0||available>limit||
               spare<0&&limit<offer.PopulationCost*2+30){budget.Cancel(time,hz);return true;}
            if(needR>0||needP>0||spare<0){
                if(budget.Priority==null)line=Detail(b,seat);
                if(!budget.Save(time,hz,plan,entity,(int)id,Math.Max(0,needR),Math.Max(0,needP),line,spare))return true;
                return budget.Continue(time,hz,cost,electric,line,true,original.PopulationCost);
            }
            if(budget.Bid(time,hz,plan)){
                requested=id;
                if(budget.Tries<=6)Log.L.LogInfo($"North Vandea • AI {(int)seat} proposes {plan.Id} at {own} • subject to native admission");
            }
            return true;
        }
    }
}
