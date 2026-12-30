using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using UnityEngine;

namespace Princeps.Ground;

// The opening free-walk preview has no combat authority. This shortcut only uses the normal local HQ queue.
// A tap takes an existing Vindicare. A deliberate hold requests one new recruit after showing the current cost.
internal sealed partial class Session
{
    const string marksman="unit_am_assassin";
    int FindFriendly(string name)
    {
        var ids=new Il2CppSystem.Collections.Generic.List<int>();
        var units=Battle.Instance._unitSystem;
        units.GetBattleSlotUnitsEntityIds(game.LocalPlayerBattleSlotId,ids);
        for(int j=0;j<ids.Count;j++)
            if(units.TryGetUnit(ids[j],out KingArt.BattleLib.Entities.Unit u) && u!=null && u.IsActive &&
               u.BattleSlotId==game.LocalPlayerBattleSlotId && !u.IsMarkedForDelayedDeath && u.Identifier==name) return ids[j];
        return -1;
    }
    const float enlistDelay=1.65f;
    float muster=-1,ordered=-100,pollHire;
    bool pendingHire,presentInQueue,disabledHire;
    ProductionOptionId quoteId;
    string quote;
    Charge price;
    bool AlreadyRecruiting()
    {
        var producers=game.BattleView.ProductionSystemActor;
        int hq=world.Headquarters;
        if(producers==null || !producers.IsProducer(hq)) return false;
        var office=producers.GetProducerActor(hq);
        if(office==null || !office.HasProductionProgress()) return false;
        var work=office.ActiveProductionProgress();
        if(work==null) return false;
        foreach(var item in work)
            if(item!=null && item.ProductionIdentifier==marksman) return true;
        return false;
    }

    bool Quote(out ProductionOptionId key,out string cost)
    {
        key=default;cost=null;
        var service=Battle.Instance._productionSystem;
        if(service==null || !world.Owned(game) || !service.IsProductionProvider(world.Headquarters,out var owner))
        {
            if(Record.Inspect) Record.Event("hq","no valid production provider");
            return false;
        }
        for(int j=0;j<8192;j++)
        {
            var id=(ProductionOptionId)j;
            if(!service.TryGetActiveProductionOption(id,out var option) || option==null ||
                option.ProductionProviderId!=owner || option.Identifier!=marksman) continue;
            if(Record.Inspect) Record.Event("hq",$"model={j} status={option.Status} time={option.BuildTime} cap={option.PopulationCost} items={option.BuildCosts?.Count}");
            if(option.Status.ToString()!="Visible")
            {
                Record.Event("hq",$"status={option.Status} lock={option.LockedReason}");
                return false;
            }
            var costs=new ModifiedResourceCostSet();
            service.GetBuildCostNonAlloc(option,costs);
            if(!Charge.Read(costs,option.PopulationCost,out var amount)) return false;
            price=amount;
            cost=amount.ToString();
            key=id;
            return true;
        }
        if(Record.Inspect) Record.Event("hq","no active recruitment entry");
        return false;
    }

    // A second T press during the walk out may join this exact hire on exit.
    // Re-entering RTS, switching, losing the unit or tapping again cancels it.
    int waitingFor=-1;
    long waitingBody;
    float joinBy;
    void ClearJoin() { waitingFor=-1;waitingBody=0;joinBy=0; }
    bool Arrival(int id,float now,bool edge)
    {
        if(!control.Local(id,out var recruit)) return false;
        long key=recruit.Pointer.ToInt64();
        bool again=waitingFor==id && key==waitingBody && now<=joinBy;
        bool visible=control.Selectable(id);
        bool leaving=control.OnRamp(recruit,"hire",true);
        if(!visible || leaving)
        {
            if(edge)
            {
                if(again) ClearJoin();
                else {waitingFor=id;waitingBody=key;joinBy=now+10;}
            }
            pollHire=now+.15f;
            if(Record.Inspect)Record.Event("arriving",$"trained={id} visible={visible} departing={leaving} join={waitingFor==id}");
            control.Tell(waitingFor==id?"Leaving HQ     Joining on exit     T  Cancel":"Leaving HQ     T  Join on exit",.7f);
            if(now-ordered>90)
            {
                pendingHire=false;
                ClearJoin();
                control.Tell("Check the squad at Field Command     Shift+V  Command");
            }
            return false;
        }
        pendingHire=false;
        ClearJoin();
        control.Tell("Vindicare ready     T  Take control",7);
        Record.Event("available",$"trained={id} queued={presentInQueue} after={now-ordered:0.0}");
        return (again || edge) && control.Request(id);
    }
    bool Recruit(bool edge,bool down)
    {
        if(disabledHire || control==null || control.Bound || control.Pending) return false;
        float now=Time.time;
        try
        {
            if(pendingHire && (edge || now>=pollHire))
            {
                pollHire=now+.6f;
                int soldier=FindFriendly(marksman);
                if(waitingFor>=0 && (waitingFor!=soldier || now>joinBy)) ClearJoin();
                if(soldier>=0 && control.Local(soldier,out _)) return Arrival(soldier,now,edge);
                if(AlreadyRecruiting())
                {
                    if(!presentInQueue) Record.Event("hq","Vindicare in native queue");
                    presentInQueue=true;
                }
                else if(now-ordered>3)
                {
                    control.Tell("No active Vindicare order     V  Check HQ, resources and population");
                    Record.Event("hq","production no longer in queue and no unit ready");
                    pendingHire=false;
                }
            }
            if(!down) {muster=-1;return false;}
            if(edge)
            {
                muster=-1;
                int existing=FindFriendly(marksman);
                if(existing>=0 && control.Local(existing,out _)) return control.Request(existing);
                if(pendingHire || AlreadyRecruiting())
                {
                    control.Tell("Vindicare recruitment pending at Field Command");
                    return false;
                }
                if(!Quote(out quoteId,out quote))
                {
                    control.Tell("V  Check Vindicare availability at Field Command");
                    Record.Event("hq","no available quotation");
                    return false;
                }
                if(!price.Funds(game.LocalPlayerBattleSlotId,out var missing))
                {
                    control.Tell($"Vindicare     {missing}",2.7f);
                    return false;
                }
                muster=now;
                Record.Event("hq",$"offer={(int)quoteId} value={quote}");
            }
            if(muster<0) return false;
            float left=enlistDelay-(now-muster);
            if(left>0)
            {
                control.Tell($"Hold T    {left:0.0}s     {quote}",.18f);
                return false;
            }
            muster=-1;
            if(!Ready() || !world.Owned(game) || FindFriendly(marksman)>=0 || AlreadyRecruiting() ||
                !Quote(out var key,out string value) || key!=quoteId || value!=quote)
            {
                control.Tell("Recruitment changed     Check Field Command");
                return false;
            }
            if(!price.Funds(game.LocalPlayerBattleSlotId,out var shortfall))
            {
                control.Tell($"Vindicare     {shortfall}");
                return false;
            }
            game.StartProduction(world.Headquarters,game.LocalPlayerBattleSlotId,key);
            ClearJoin();
            ordered=now;pendingHire=true;presentInQueue=false;pollHire=now+.42f;
            control.Tell("Vindicare requested     T  Join when ready");
            Record.Event("enlist",$"request={marksman} structure={world.Headquarters} quote={quote}");
        }
        catch(Exception e)
        {
            disabledHire=true;
            muster=-1;
            control.Tell("Use V and the Field Command recruitment panel");
            Record.Fault("optional HQ shortcut",e);
        }
        return false;
    }
}
