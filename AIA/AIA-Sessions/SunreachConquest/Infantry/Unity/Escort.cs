using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Control;
using Princeps.Field;
using UnityEngine;
using Members=Il2CppSystem.Collections.Generic.List<int>;

namespace Princeps.Ground;

internal sealed partial class Control
{
    readonly Princeps.Field.Escort escort=new();
    float escortAt,reportEscort;
    int escortDistance=-1;
    string rangeToEscort="ESCORT";
    bool escortBusy;

    void ReleaseEscort(string why)
    {
        if(escort.Unit>0 && Record.Inspect) Record.Event("escortEnd",
            $"pilot={escort.Leader} responder={escort.Unit} legs={escort.Legs} reason={why}");
        escort.End();
        escortDistance=-1;
        rangeToEscort="ESCORT";
        escortBusy=false;
        escortAt=reportEscort=0;
    }

    void FollowLeader(World field,float now)
    {
        if(escort.Unit<=0 || now<escortAt)return;
        escortAt=now+.37f;
        int receiver=escort.Unit;
        if(!Assistance || Vehicle || Id!=escort.Leader || receiver==Id || selection.IsSelected(receiver) ||
           !Local(receiver,out var squad) || !Support.Infantry(squad.Identifier) || squad.HasVehicleMember() ||
           !escort.Matches(Id,receiver,squad.Pointer.ToInt64()))
        {
            ReleaseEscort("left");
            return;
        }
        var at=WorldPos(unit.Position);
        var start=WorldPos(squad.Position);
        var gap=Vector3.Distance(at,start);
        if(!escort.Trace(Id,receiver,squad.Pointer.ToInt64(),now,at.N(),start.N()))
        {
            if(Record.Inspect)Record.Event("escortEnd",$"pilot={Id} responder={receiver} reason=trail range={gap:0.00}");
            ReleaseEscort("trail");
            return;
        }
        int metres=(int)MathF.Round(gap);
        if(metres!=escortDistance)
        {
            escortDistance=metres;
            rangeToEscort="ESCORT "+metres+" M";
        }
        bool active=Battle.OrderSystem.HasActiveOrder(receiver);
        bool queued=Battle.OrderSystem.HasQueuedOrder(receiver) || game.BattleView.OrderQueueSystemActor.HasUnitQueuedOrders(receiver);
        escortBusy=active || queued;
        if(Record.Inspect && now>=reportEscort)
        {
            reportEscort=now+1.18f;
            Record.Event("escortPath",FormattableString.Invariant(
                $"pilot={Id} responder={receiver} at={at.N()} from={start.N()} range={gap:0.00} active={active} queued={queued} legs={escort.Legs}"));
        }
        // The native order queue and combat always have priority. Do not append to a pending order.
        if(escortBusy || !escort.Next(now,start.N(),field,out var rally) || !Idle(squad,gap,now,true) ||
           !Valid() || !Assistance || Passenger || Pending || selection.IsSelected(receiver) ||
           !Local(receiver,out var check) || !escort.Matches(Id,receiver,check.Pointer.ToInt64()) ||
           !Idle(check,gap,now,true))return;
        var one=new Members();one.Add(receiver);
        Battle.OrderSystem.AddAttackMoveToOrder(one,Plane(rally.U()),OrderExecutionType.Queue);
        escort.Sent(now);
        escortBusy=true;
        considered[receiver]=now+1.65f;
        if(assisting==receiver)
        {
            sentFrom=start;
            reviewAt=now+.46f;
        }
        if(Record.Inspect)Record.Event("escortOrder",FormattableString.Invariant(
            $"pilot={Id} responder={receiver} at={at.N()} from={start.N()} goal={rally} range={gap:0.00} route={escort.Count} leg={escort.Legs} active={active} queued={queued}"));
    }
}
