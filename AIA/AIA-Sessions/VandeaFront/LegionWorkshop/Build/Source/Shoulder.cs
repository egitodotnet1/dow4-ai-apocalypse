// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Siege tactics for North Vandea. The only geometry used here is public. Do not
// inspect a human garrison, touch stock targeting, teleport or supply waypoints
// to another map. A native attack move remains free to stop and engage.
namespace NorthVandea;

internal static class Shoulder {
    // Keep a member on the same side of the assault split when another squad
    // dies or is busy. Mix high and low bits because native ids need not be consecutive.
    internal static int Section(int entity){
        uint sequence=unchecked((uint)entity*2654435761u);
        return (int)((sequence>>12)%3u);
    }
    // The ring is separated by the same two collision strips that the shutters
    // close. The map has no bypass on its north or east edges.
    internal static bool Inside(in GroundMark feet)=>
        feet.X>Survey.Aperture(GateId.West).Blocker.Right&&
        feet.Z<Survey.Aperture(GateId.South).Blocker.North;
    internal static int Lane(string key,int slot){
        if(slot<2||slot>4)return -1;
        int start=(slot-2)*2;
        return key switch {
            "unit_am_titan_banelord"=>start,_=>-1
        };
    }
    // Outside seats 2 and 3 approach the west shutter. Seat 4 stages to the
    // south. Stagger the second rank and leave the centre lines of both gates
    // clear. Inside, watch the Vault with the centre pair. The other four
    // approach the public headquarters from distinct sides of the yard.
    internal static readonly GroundMark[] Stands={
        new(785,-1492),new(490,-1484),new(762,-1643),new(632,-1642),new(1446,-690),new(1602,-648),
        new(1490,-1562),new(1522,-1496),new(968,-1778),new(1060,-1698),new(1612,-1596),new(1608,-1478)
    };
    internal static void Select(in Front state,in FileMember member,ref Aim purpose,
                                ref GroundMark point,ref float stop){
        if(state.Slot==Survey.Defender||!state.Good)return;
        bool courtyard=Inside(member.Feet);
        if(courtyard){
            // An open passage may have sealed after this detachment crossed.
            // Never spend a scout or melee reserve trying to walk out through it.
            purpose=member.Line&&state.Exists(1)&&!state.Secured(1)?Aim.Vault:Aim.Camp;
            point=state.Position(purpose);
        }
        if(purpose==Aim.Camp){
            // The centre of a living HQ is occupied. Avoid repeatedly resending
            // the same stationary squad from its front step to the centre.
            stop=member.Line?27:36;
        }
        int lane=Lane(member.Key,state.Slot);
        if(lane<0)return;
        bool attack=courtyard||state.West||state.South;
        purpose=attack?Aim.Camp:lane>=4?Aim.South:Aim.North;
        point=Stands[lane+(attack?6:0)];
        stop=10;
    }
}
