using System;
using Princeps.Field;
using UnityEngine;
using UnityEngine.InputSystem;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Control
{
    internal readonly Platoon Roster=new();

    bool Candidate(int id,Runner player,out Choice option)
    {
        option=default;
        if(id==Id || !Local(id,out var friend) || !Selectable(id)) return false;
        float strength=ReadHealth(id,out float max);
        if(max<=0 || strength<=0 || !float.IsFinite(max+strength))return false;
        float high=friend.HasVehicleMember()?Math.Clamp(friend.UnitRadius,.9f,3.3f):1.28f;
        var v=WorldPos(friend.Position).N()+V.UnitY*high-player.View.Position;
        float bearing=v.LengthSquared()<.01f?0:V.Dot(player.Forward,V.Normalize(v));
        option=new(id,friend.Pointer.ToInt64(),friend.Identifier,friend.MemberCount,
          Math.Min(1,strength/max),V.Distance(WorldPos(friend.Position).N(),player.Foot),bearing);
        return option.Possible;
    }
    internal bool ChooseUnit(Browse input,Runner view,out bool neutral)
    {
        neutral=Roster.Armed || input.Down;
        if(!neutral)return false;
        if(Pending || exitPending || entering)
        {
            Roster.Reset();
            Tell("Finish the transfer before switching units");
            return false;
        }
        switch(Roster.Touch(input,Time.unscaledTime))
        {
            case RequestKind.Cycle:
                return Pick(false,view.Foot);
            case RequestKind.Enumerate:
                list.Clear();
                battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,list);
                for(int i=0;i<list.Count;i++)
                    if(Candidate(list[i],view,out var option))Roster.Add(option,Id);
                Roster.Finish(input.Steps);
                Record.Event("roster",$"open={Roster.Count} from={Id} highlighted={Roster.Chosen.Unit}");
                return false;
            case RequestKind.Cancel:
                Record.Event("roster",$"cancel from={Id}");return false;
            case RequestKind.Take:
                var expected=Roster.Chosen;
                Roster.Reset();
                if(!expected.Possible || !Candidate(expected.Unit,view,out var current) || !expected.Same(current))
                {
                    Tell(expected.Possible?"That unit is no longer available":"No other units are available");
                    return false;
                }
                Record.Event("roster",$"choose={current.Unit} from={Id} type={current.Name} hp={current.Health:0.00} range={current.Metres:0.0}");
                return Request(current.Unit);
            default:return false;
        }
    }
}

internal sealed partial class Session
{
    bool browsing;
    Browse RosterInput(Pad input)
    {
        bool first=input.Tap(Button.Roster);
        if(!first && !control.Roster.Armed)return default;
        if(display==null || display.RosterFailed) return control.Roster.Open?new Browse(Cancel:true):new Browse(Down:first);
        int steps=input.Tap(Button.Next)?1:input.Tap(Button.Previous)?-1:
            input.Tap(Button.LeftPage)?-5:input.Tap(Button.RightPage)?5:-input.Wheel;
        return new Browse(first,input.IsDown(Button.Roster),input.Tap(Button.Aim),steps);
    }
}
