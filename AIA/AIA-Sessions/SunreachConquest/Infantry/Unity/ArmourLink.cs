using System;
using Princeps.Field;
using UnityEngine;

namespace Princeps.Ground;

internal sealed partial class Control
{
    int previousSquad=-1,fromArmor=-1;
    long previousIdentity,armorIdentity;
    internal string Nearby(Runner player)=>null;
    bool TakeArmour(Runner player)
    {
        if(riding)
        {
            if(driver==null || !Selected(carrier) || !VehicleValid(carrier,vehicleIdentity,out _)) return false;
            return Request(carrier);
        }
        bool remember=Bound && !Vehicle && Valid();
        int previous=remember?Id:-1;
        long before=remember?Identity:0;
        if(!Pick(true,player.Foot,true)) return false;
        previousSquad=previous;previousIdentity=before;
        fromArmor=pending;armorIdentity=pendingIdentity;
        if(remember)
        {
            Tell("Taking vehicle control     E  Switch back to your squad",2.5f);
            Record.Event("armourLink",$"from={previous} to={pending} passenger=false");
        }
        return true;
    }
    // Control changes between real units. The squad stays where it was, exposed to the ordinary battle.
    bool ReturnToSquad()
    {
        if(previousSquad<0 || Id!=fromArmor || Identity!=armorIdentity || !Valid() ||
           !Local(previousSquad,out var previous) || previous.Pointer.ToInt64()!=previousIdentity || !Selectable(previousSquad)) return false;
        int back=previousSquad;
        previousSquad=-1;
        if(!Request(back)) return false;
        Tell("Back to "+Title(previous.Identifier),1.7f);
        Record.Event("armourReturn",$"from={fromArmor} to={back} passenger=false");
        return true;
    }
}
