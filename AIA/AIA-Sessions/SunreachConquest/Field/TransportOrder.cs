using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Production;
using Vectrics;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using ActionData=KingArt.BattleLib.Data.AbstractActionConfigData;
using V=System.Numerics.Vector3;
using Troop=KingArt.BattleLib.Entities.Unit;

namespace Princeps.Ground;

// Bridge to one deployment record belonging to one previously verified
// formation. Neither the reserve view nor its other records are changed.
internal sealed partial class Control
{
    const string FlightMarker="AIA.Sunreach.Valkyrie/";
    internal bool Stow(Detachment group,float now)
    {
        var system=Battle.ReserveSystem;
        if(!Commanded||!Mine()||group==null||reserved!=group.Entity||reservedIdentity!=group.Instance||
           group.Cargo||system==null||!Roll(group,now,true)||!group.Verified||!Selected(group.Entity)||
           system.IsUnitInReserve(group.Entity))return false;
        ReadBoots(group,"before");
        group.Mark=FlightMarker+group.Entity+"/"+battle.CurrentTick;
        var actions=new Il2CppReferenceArray<ActionData>(0);
        game.Halt();
        ReservePlayer(-1,0);
        Record.Event("embark",$"calling id={group.Entity} tag={group.Mark} gap={group.Gap:f2} furthest={group.Furthest:f2}");
        system.AddUnit(group.Entity,DeploymentType.Droppod,actions,true,false,false,group.Mark,-1f,0f,-1);
        group.Cargo=true;
        group.Verified=false;
        group.NextCheck=group.NextNote=0;
        return true;
    }

    internal bool Custody(Detachment group,out DeployableReservistModel model)
    {
        model=null;
        if(!group.Cargo||game.IsMultiplayerGame||!game.IsBattleRunning||battle.Pointer!=Battle.Instance?.Pointer||
           game.LocalPlayerBattleSlotId!=slot||!Battle.BattleParticipantSystem.HasHumanOperator(slot))return false;
        var system=Battle.ReserveSystem;
        if(system==null||!system.IsUnitInReserve(group.Entity))return false;
        var key=system.GetDeployableForUnitEntityId(group.Entity);
        if(!system.TryGetDeployableReservistModel(key,out model)||model==null||
           model.BattleSlotId!=slot||model.UnitEntityId!=group.Entity||model.IsUsingSlot||
           model.DeployTypeId!=group.Mark||model.DeploymentType!=DeploymentType.Droppod||
           model.UseDefaultDeploymentAction)return false;
        if(!battle._unitSystem.TryGetUnit(group.Entity,out Troop u)||u==null||u.BattleSlotId!=slot||
           u.Pointer.ToInt64()!=group.Instance||u.Identifier!=group.Label)return false;
        return true;
    }

    internal bool Lower(Detachment group,V pad)
    {
        if(!Custody(group,out var cargo)||group.Unloading||cargo.DeploymentTriggered||!cargo.ReadyToDeploy||
           Across(pad,group.Goal)>12||!float.IsFinite(pad.X+pad.Y+pad.Z))return false;
        var system=Battle.ReserveSystem;
        var key=system.GetDeployableForUnitEntityId(group.Entity);
        Record.Event("lower",$"id={group.Entity} safe={cargo.ReadyToDeploy} duration={cargo.OverrideDeploymentDuration} to={pad}");
        if(system._unitEntityIdsToAdd.Contains(group.Entity)||system._deployingModelsToRemove.Contains(key))return false;
        if(!battle._unitSystem.TryGetUnit(group.Entity,out Troop soldier)||soldier.MemberCount!=group.Members.Length)
            return false;
        var heading=Plane(V.UnitX.U()).Normalized();
        int registered=0;
        for(int i=0;i<group.Members.Length;i++)
        {
            int index=Array.IndexOf(group.Members,soldier.GetMemberEntityId(i));
            if(index<0||(registered&(1<<index))!=0)return false;
            registered|=1<<index;
        }
        // Submit precisely the reserved roster. Hand only our own pending key
        // back to the native cleanup list, once, after the visual transfer.
        system._deployingModelsToRemove.Add(key);
        try
        {
            // Match the native transport. Null arrays ask the formation
            // system to build its own slots around the verified ground point.
            system.SpawnReservist(group.Entity,Plane(group.Centre.U()),heading,null,null);
        }
        catch
        {
            if(Custody(group,out _))system._deployingModelsToRemove.Remove(key);
            throw;
        }
        group.Unloading=true;
        return true;
    }

    internal void InspectTransfer(Detachment g)
    {
        bool visible=battle._unitSystem.TryGetUnit(g.Entity,out Troop body)&&body!=null;
        bool same=visible&&body.Pointer.ToInt64()==g.Instance;
        bool found=Custody(g,out var ticket);
        var system=Battle.ReserveSystem;
        bool pending=found&&system._deployingModelsToRemove.Contains(system.GetDeployableForUnitEntityId(g.Entity));
        Record.Event("release",$"unit={g.Entity} adding={system._unitEntityIdsToAdd.Contains(g.Entity)} cleanup={pending} sync={visible&&body.SyncIsInReserve} started={ticket?.DeploymentTriggered} progress={ticket?.DeploymentProgress}/{ticket?.DeploymentDuration} done={ticket?.WasDeployed}");
        Record.Event("ticket",$"id={g.Entity} reserve={Battle.ReserveSystem.IsUnitInReserve(g.Entity)} owned={found} live={visible&&body.IsActive} same={same} count={(visible?body.MemberCount:-1)} local={Local(g.Entity,out _)} ready={ticket?.ReadyToDeploy} tag={ticket?.DeployTypeId} defaultAction={ticket?.UseDefaultDeploymentAction} type={ticket?.DeploymentType} slot={ticket?.IsUsingSlot}");
    }
}
