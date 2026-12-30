using System;
using System.Collections.Generic;
using System.IO;
using KingArt.BattleLib;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Entities;
using Princeps.Field;
using UnityEngine;
using Vehicles=Assets.Code.Gameplay.Vehicles.VehicleSystem;
using Troop=KingArt.BattleLib.Entities.Unit;

namespace Princeps.Ground;

internal sealed partial class Control
{
    // Exact transport protocol checked against the owner's ModKit 0.5 and rig. ModKit handles capacity and release.
    internal readonly Dictionary<(string,string),(int cost,int capacity)> slots=new();
    int carrier=-1;
    long vehicleIdentity;
    bool riding,exitPending,selectCarrier;
    float acceptAt,driverAt;
    Princeps.Field.Command driver;
    float boardBy,unloadBy;
    bool entering=>carrier>=0 && !riding;
    internal bool Passenger=>riding;
    internal bool ProtectedSight {get;private set;}
    internal bool PassengerStep {get;private set;}
    internal Vector3 SideOrigin {get;private set;}
    internal Quaternion VehicleTurn {get;private set;}
    internal Hull Fit {get;private set;}
    float nextStation;
    internal readonly Instruments Gauges=new();
    Vector3 hullOrigin;
    internal Vector3 CarrierOrigin=>hullOrigin;
    internal int CarrierId=>carrier;
    internal bool InBay {get;private set;}
    internal bool HoldActive {get;private set;}
    internal int Fellow
    {
        get
        {
            if(!riding || !HoldActive || !bound || unit==null || unit.MemberCount<2)return -1;
            for(int k=0;k<unit.MemberCount;k++)
            {
                int candidate=unit.GetMemberEntityId(k);
                if(candidate>=0 && candidate!=member) return candidate;
            }
            return -1;
        }
    }
    float reportAt;
    internal void Instrument(Runner pilot,float side,float ahead)
    {
        if(!Mounted) return;
        var course=VehicleTurn*Vector3.forward;
        float yaw=MathF.Atan2(course.x,course.z)/Runner.Rad;
        int key=riding?carrier:Id;
        Gauges.Read(key,hullOrigin.N(),yaw,pilot.Heading,side,ahead,Time.time);
        if(Record.Inspect && Time.unscaledTime>=reportAt)
        {
            reportAt=Time.unscaledTime+.23f;
            Record.Event("instrument",$"vehicle={key} view={ProtectedSight && !pilot.View.Shoulder} passenger={riding} speed={Gauges.MetresPerSecond:0.00} hull={yaw:0.0} look={pilot.Heading:0.0} relative={Gauges.Deflection:0.0} left={Gauges.Port:0.00} right={Gauges.Starboard:0.00} fov={pilot.View.Fov:0.0}");
        }
    }
    internal string SeatName=>(riding?"PASSENGER":Vehicle?"VEHICLE":"ON FOOT")+
        (InBay?"   /   HOLD":InSideView?"   /   HULL":ProtectedSight?"   /   PERISCOPE":"   /   CUPOLA");

    void ResetRide()
    {
        StopDriver();
        driver=null;selectCarrier=false;
        riding=false;exitPending=false;
        carrier=-1;vehicleIdentity=0;InSideView=false;
        ProtectedSight=PassengerStep=InBay=HoldActive=false;Fit=default;
    }

    internal void SwitchSeat()
    {
        if(!Mounted) return;
        bool was=InSideView;
        bool enter=!InBay && ProtectedSight && riding && Bay.HasRoom(Fit.Unit);
        InSideView=!InBay && !was && !ProtectedSight;
        InBay=enter;
        if(InBay) Tell("WASD  Walk    V  Shoulder    X  Cupola    E  Unload",4);
        ProtectedSight=was;nextStation=0;
        Until=0;
        Record.Event("seat",SeatName);
    }

    bool VehicleValid(int id,long expected,out Troop vehicle)
    {
        return Local(id,out vehicle) && vehicle.HasVehicleMember() && vehicle.Pointer.ToInt64()==expected;
    }

    bool LinkDriver()
    {
        if(Selected(carrier))
        {
            if(driver==null)
            {
                var target=Validate(carrier);
                if(!target.Selected || target.Instance!=vehicleIdentity) return false;
                driver=new Princeps.Field.Command(target);
                Record.Event("helm",$"squad={Id} controls={carrier} selected=true");
            }
            return true;
        }
        if(driver!=null || Time.unscaledTime>acceptAt+2.15f) return false;
        if(selectCarrier || Time.unscaledTime<acceptAt) return true;
        var chosen=selection.CurrentlySelectedEntities;
        if(chosen.Count>0 && (chosen.Count!=1 || chosen[0]!=Id)) return false;
        // DW4 clears the squad from the local selection on boarding. Commands now belong to its carrier.
        selection.SelectEntity(carrier,true);
        selectCarrier=true;
        Record.Event("helm","requested carrier selection "+carrier);
        return true;
    }
    void StopDriver()
    {
        if(driver!=null && driver.Moving && driver.Stop(Validate(carrier))) game.Halt();
    }
    void AtWheel(Runner player,World world,float side,float forward)
    {
        if(driver==null || exitPending || !VehicleValid(carrier,vehicleIdentity,out var car)) return;
        var dir=player.Facing.U()*new Vector3(side,0,forward);
        if(dir.sqrMagnitude<.01f) { StopDriver();return; }
        dir.Normalize();
        float now=Time.unscaledTime;
        var from=WorldPos(car.Position);
        if(!driver.Walk(Validate(carrier),dir.N(),now)) return;
        for(float distance=8.5f;distance>1;distance-=.6f)
        {
            var to=from+dir*distance;
            if(!world.Ground(to.N(),out _)) continue;
            game.Move(Plane(to),Plane(dir),-1,false);
            if(now>driverAt)
            {
                driverAt=now+.75f;
                Record.Event("carry",$"squad={Id} carrier={carrier} from={from} goal={to} step={PassengerStep} scope={ProtectedSight}");
            }
            return;
        }
        StopDriver();
    }

    bool Boarding()
    {
        var reserve=Battle.ReserveSystem;
        if(!VehicleValid(carrier,vehicleIdentity,out _)) return false;
        if(reserve!=null && reserve.IsUnitInReserve(Id))
        {
            var reservation=reserve.GetDeployableForUnitEntityId(Id);
            if(!reserve.TryGetDeployableReservistModel(reservation,out var ticket) || ticket==null ||
                ticket.UnitEntityId!=Id || ticket.BattleSlotId!=slot ||
                !ticket.DeployTypeId.StartsWith("DoW4.ModKit.cargo/",StringComparison.Ordinal)) return false;
            string expected="DoW4.ModKit.cargo/"+carrier;
            if(ticket.EntranceStructureEntityId!=carrier && ticket.DeployTypeId!=expected &&
               !ticket.DeployTypeId.StartsWith(expected+"/",StringComparison.Ordinal)) return false;
            if(!riding)
            {
                riding=true;Reveal();acceptAt=Time.unscaledTime+.14f;
                Tell("WASD  Drive     X  Change station     E  Unload",4);
                Record.Event("boarded",$"squad={Id} carrier={carrier} slot={(int)slot} receipt={ticket.DeployTypeId}");
            }
            if(exitPending && Time.unscaledTime>unloadBy)
            {
                exitPending=false;Tell("Waiting for a clear exit");
                Record.Event("waiting",$"squad={Id} carrier={carrier} remains in cargo");
            }
            return LinkDriver();
        }
        if(riding)
        {
            Record.Event("disembark",$"squad={Id} carrier={carrier} left reserve");
            int id=Id,oldCarrier=carrier;
            ResetRide();
            if(Valid())
            {
                Tell("Back on foot");
                return true;
            }
            if(Local(id,out var released) && released.Identifier==Identifier &&
                (selection.CurrentlySelectedEntities.Count==0 || Selected(id) || Selected(oldCarrier)))
            {
                Unbind();
                return Request(id);
            }
            return false;
        }
        if(Time.unscaledTime<boardBy) return true;
        Record.Event("board","not confirmed before timeout");
        ResetRide();
        Tell("Boarding declined or out of reach");
        return Valid();
    }
    internal bool Interact(Runner player,bool take)
    {
        if(Pending || entering || exitPending) return true;
        if(take) return TakeArmour(player);
        if(!bound) return Pick(true,player.Foot);
        if(Vehicle)
        {
            if(ReturnToSquad()) return true;
            Tell("V  Return to command     X  Hull view     U  Unload transport");
            return false;
        }
        if(riding) { RequestExit();return false; }
        if(!Valid()) return false;
        list.Clear();
        battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,list);
        Troop candidate=null;
        float best=Hull.BoardingClearance+.0001f;
        float nearest=float.MaxValue;
        for(int i=0;i<list.Count;i++)
        {
            int id=list[i];
            if(id==Id || !Local(id,out var vehicle) || !vehicle.HasVehicleMember()) continue;
            if(!slots.ContainsKey((vehicle.Identifier,unit.Identifier))) continue;
            Vector3 offset=WorldPos(unit.Position)-WorldPos(vehicle.Position);
            offset.y=0;
            float distance=Hull.Gap(offset.magnitude,vehicle.UnitRadius,unit.UnitRadius);
            if(Record.Inspect) Record.Event("approach",$"squad={Id} vehicle={id} centers={offset.magnitude:0.00} radius={vehicle.UnitRadius:0.00}+{unit.UnitRadius:0.00} gap={distance:0.00}");
            nearest=Math.Min(nearest,distance);
            if(distance>=best) continue;
            candidate=vehicle;best=distance;
        }
        if(candidate==null)
        {
            if(nearest<17) Tell($"Move the squad {Math.Max(.1f,nearest-2.93f):0.0} m closer, then press E");
            else Tell("No compatible transport nearby     Alt + E  Control nearby armour");
            return false;
        }
        if(!Valid() || candidate.EntityId<0 || (uint)candidate.EntityId>0x0fffffff) return false;
        if(pilot.Stop(Validate(Id))) game.Halt();
        StopAttack(true);
        carrier=candidate.EntityId;
        vehicleIdentity=candidate.Pointer.ToInt64();
        boardBy=Time.unscaledTime+4;
        game.EnterStructure(unchecked((int)(0xA0000000u|(uint)carrier)));
        Record.Event("board",$"requested passenger={Id} carrier={carrier} separation={best:0.00}");
        Tell("Requesting transport");
        return false;
    }
    internal void RequestExit()
    {
        if(exitPending || entering || !Mounted) return;
        int id=riding?carrier:Id;
        if(riding?!VehicleValid(id,vehicleIdentity,out _):!Valid()) return;
        if(id<0 || (uint)id>0x0fffffff) return;
        if(!Local(id,out var transport) || !Selected(id))
        {
            Tell("Waiting for vehicle selection");
            return;
        }
        bool allowed=false;
        foreach(var pair in slots.Keys) if(pair.Item1==transport.Identifier) { allowed=true;break; }
        if(!allowed) { Tell("This vehicle has no passenger hold");return; }
        StopDriver();
        ObserveSelection("unload");
        game.EnterStructure(unchecked((int)(0xB0000000u|(uint)id)));
        exitPending=riding;unloadBy=Time.unscaledTime+4;
        Record.Event("unload",$"requested native transport unload {id} selected={Selected(id)}");
        Tell("Unload requested for this transport");
    }

    internal void PlaceCamera(Runner player)
    {
        if(!Mounted)
        {
            // Use the original member's own appearance and animation for non-fitted bodies.
            var eye=PairedKit?player.Foot.U()+Vector3.up*(1.63f*player.BodyScale-.43f*player.Crouch):
                Foot()+Vector3.up*(1.63f*player.BodyScale+player.Lift-.43f*player.Crouch);
            var dir=player.Facing.U()*Vector3.forward;
            // A first-person equipment rig already hides the pilot's body. Stay behind the muzzle.
            float ahead=PairedKit?.075f:.40f;
            player.Seat((eye+dir*ahead).N(),1.96f,false,infantry:true);
            return;
        }
        int holder=riding?carrier:Id;
        if(!Local(holder,out var car)) throw new InvalidOperationException("Carrier no longer present");
        Vector3 at=WorldPos(car.Position);
        bool fitted=Hull.Find(car.Identifier,out Hull fit);
        bool mount=false;
        float size=Math.Clamp(car.UnitRadius,.85f,4.5f);
        float width=size*.81f,height=size*1.26f;
        Quaternion rotation=Quaternion.identity;
        var system=Battle.VehicleSystem?.TryCast<Vehicles>();
        if(car.MemberCount>0 && system!=null &&
           system.TryGetVisualPuppet(car.GetMemberEntityId(0),out var visual) && visual!=null &&
           visual.UnitEntityId==holder)
        {
            var box=visual.GetBounds();
            var pos=visual.Position;
            if(float.IsFinite(pos.sqrMagnitude+box.size.sqrMagnitude) && (pos-at).sqrMagnitude<144)
            {
                at=pos;
                rotation=visual.Rotation;
                mount=Quaternion.Dot(rotation,rotation)>.98f && Quaternion.Dot(rotation,rotation)<1.02f;
                width=Math.Clamp(Math.Min(box.extents.x,box.extents.z),.82f,7);
                height=Math.Clamp(box.max.y-at.y,1.25f,9.5f);
            }
        }
        var right=rotation*Vector3.right;
        var fore=rotation*Vector3.forward;
        Fit=fitted?fit:default;
        VehicleTurn=mount?rotation:Quaternion.identity;
        hullOrigin=at;
        SideOrigin=fitted?at+rotation*fit.Rider.U():at;
        PassengerStep=riding && fitted && mount && InSideView;
        HoldActive=riding && fitted && mount && InBay && Bay.HasRoom(fit.Unit);
        Vector3 socket;
        if(PassengerStep)
            socket=SideOrigin+rotation*Carry.Head.U();
        else if(InSideView && !riding)
            socket=at+right*(fitted?fit.Skin*.48f:width*.34f)+Vector3.up*(height+.46f);
        else if(InSideView)
            socket=at+right*(width+.295f)+Vector3.up*Math.Clamp(height*.63f,1.52f,3.1f);
        else if(fitted && mount)
            {
                var peak=fit.Periscope.U();
                if(fit.Unit=="unit_am_lemanruss") { peak.y+=1.04f;peak.z+=.53f; }
                socket=at+rotation*peak;
            }
        else socket=at+Vector3.up*(height+.24f)+fore*.21f;
        player.Seat(socket.N(),PassengerStep?2.74f:Math.Clamp(size*2.96f,4.1f,10.1f),InSideView,holder,car.GetMemberEntityId(0));
        if(Time.unscaledTime>=nextStation)
        {
            nextStation=Time.unscaledTime+1;
            Record.Event("station",$"transport={holder} unit={car.Identifier} passenger={riding} fitted={fitted} transform={mount} foot={at} width={width:0.00} height={height:0.00} angle={rotation.eulerAngles.y:0.00} eye={socket} step={PassengerStep} scope={ProtectedSight} outside={player.View.Shoulder} boom={Vector3.Distance(socket,player.View.Position.U()):0.00}");
        }
    }
}
