using System;
using Princeps.Field;
using KingArt.BattleLib;
using KingArt.BattleLib.Entities;
using Troop=KingArt.BattleLib.Entities.Unit;
using UnityEngine;

namespace Princeps.Ground;

internal sealed partial class Control
{
    internal bool Departing {get;private set;}
    float nextDeparture;
    bool departureUnavailable;

    // Read actual model and unit transitions. This never ends a deployment,
    // takes a unit out of reserve, changes its position or interrupts a rally.
    internal bool OnRamp(Troop t,string origin,bool recent=false)
    {
        if(departureUnavailable || t==null || t.HasVehicleMember()) return false;
        try
        {
            int id=t.EntityId;
            var transit=Battle.StructureTransitSystem;
            bool traversing=transit!=null && transit.IsTraversingUnit(id,out _);
            bool inTransit=Battle.UnitSystem.HasMemberInTransit(id);
            bool exiting=t.IsAnyModelInState(ModelState.StructureTransit);
            bool waiting=t.IsAnyModelInState(ModelState.NotDeployed);
            var system=Battle.BehaviourSystem;
            bool found=system.TryGetBehaviourInfos(id,out _,out _,out _,out _,out var order,out var state,out bool blocked);
            bool accepts=system.CanGetNewOrder(id);
            bool execute=Battle.OrderSystem.CanExecuteNewOrder(id);
            var report=new Departure(traversing,inTransit,exiting,waiting,found,blocked,accepts,execute);
            bool hold=report.Hold(recent);
            if(Record.Inspect)
                Record.Event("deployment",$"stage={origin} entity={id} waiting={waiting} transit={inTransit} route={traversing} ramp={exiting} found={found} order={order} state={state} blocked={blocked} accepts={accepts} execute={execute} fresh={recent} hold={hold}");
            return hold;
        }
        catch(Exception error)
        {
            departureUnavailable=true;
            Record.Fault("checking departure",error);
            return false;
        }
    }
    void CheckDeparture(bool joining)
    {
        float now=Time.unscaledTime;
        if(!joining && (!Departing || now<nextDeparture))return;
        nextDeparture=now+.12f;
        Departing=OnRamp(unit,joining?"join":"leaving");
        if(Departing) Tell("Leaving structure     Controls follow on exit",.52f);
        else if(!joining) Tell(Title(Identifier)+"     Ready",1.4f);
    }
}
