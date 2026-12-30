using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Factions;
using UnityEngine;
using Princeps.Transit;
using Princeps.Sunreach;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;
using Troop=KingArt.BattleLib.Entities.Unit;
using Structures=Assets.Code.Gameplay.Structures.StructureSystem;

namespace Princeps.Ground;

internal sealed partial class Contacts
{
    internal readonly Congestion Street=new();
    internal readonly record struct Marker(V At,bool Enemy,bool Vehicle);
    internal readonly System.Collections.Generic.List<Marker> Positions=new(64);
    int streetFrame=-1,streetChecks;
    float streetTime;
    bool streetReady;

    // Use only our own units and public actors. Hidden units cannot affect
    // the menu, a transfer or a crew sight. Never levy damage in this pass.
    internal bool CheckStreet(bool fresh)
    {
        int frame=Time.frameCount;
        if(frame==streetFrame)return streetReady;
        if(!fresh&&streetReady&&Time.unscaledTime<streetTime)return true;
        streetReady=false;
        streetFrame=frame;
        streetTime=Time.unscaledTime+.17f;
        Street.Reset();
        Positions.Clear();
        try
        {
            if(!Active())return false;
            var ids=game.BattleView.UnitSystemActor.GetAllUnitEntityIDs();
            if(ids==null||ids.Count>4096)return false;
            var owners=battle._battleParticipantSystem;
            bool Public(int id)=>owners.HasBattleSlotId(id,side)||Visible(id);
            for(int i=0;i<ids.Count;i++)
            {
                int id=ids[i];
                if(id<0||!Public(id)||!battle._unitSystem.TryGetUnit(id,out Troop unit)||unit==null||
                   !unit.IsActive||unit.IsMarkedForDelayedDeath||unit.MemberCount<=0||unit.MemberCount>64||
                   Battle.ReserveSystem!=null&&Battle.ReserveSystem.IsUnitInReserve(id))continue;
                bool hostile=unit.BattleSlotId>BattleSlotId.Neutral&&owners.IsEnemy(side,unit.BattleSlotId);
                bool machine=unit.HasVehicleMember();
                bool mapped=false;
                float r=machine?Math.Clamp(unit.UnitRadius,1.4f,6f):.51f;
                for(int j=0;j<unit.MemberCount;j++)
                {
                    if(!battle._unitSystem.TryGetMemberPosition(id,j,out var at))continue;
                    var p=Vectrics.Vector2DUtil.ToVector3(at,0);
                    if(Math.Abs(p.x)>1500||Math.Abs(p.z)>1500)continue;
                    p.y=World.Height(p.x,p.z);
                    Street.Unit(Number(p),r,machine?r*1.86f:2.44f,hostile,!machine,id);
                    if(!mapped&&(hostile||unit.BattleSlotId==side))
                    {
                        Positions.Add(new Marker(Number(p),hostile,machine));mapped=true;
                    }
                }
            }
            var sites=battle._structureSystem?.TryCast<Structures>();
            if(sites==null)return false;
            structures.Clear();
            sites.GetStructuresEntityIds(structures);
            if(structures.Count>4096)return false;
            for(int i=0;i<structures.Count;i++)
            {
                int id=structures[i];
                if(id<0||!Public(id)||!sites.TryGetStructurePuppet(id,out var b)||b==null)continue;
                var bounds=b.GetBounds();
                Street.Site(Number(bounds.center),Number(bounds.extents));
            }
            if(streetChecks++%64==0)
                Record.Event("street",$"actors={ids.Count} bodies={Street.Count-Street.Sites} sites={Street.Sites} veto={Street.Denials}");
            return streetReady=true;
        }
        catch(Exception e)
        {
            if(Record.ListRead(e)){Record.Changed("street clearance",e);return false;}
            if(streetChecks++%96==0)Record.Event("streetfault",e.GetType().Name+" "+e.Message);
            return false;
        }
    }
}

internal sealed partial class Session
{
    void BindStreet()
    {
        if(rail==null)return;
        var contacts=rail.Public;
        groundEntry.Threat=p=>!contacts.CheckStreet(false)||contacts.Street.Hot(p);
        groundEntry.Vacant=(p,r)=>contacts.CheckStreet(false)&&contacts.Street.Lane(p,p,1.82f,r);
        armour.Occupancy=(crew,a,b,h,r)=>contacts.CheckStreet(!crew.Active||crew.Disembark)&&contacts.Street.Lane(a,b,h,r);
        armour.Protection=CoverFire;
        armour.Native=NativeShot;
    }

    bool NativeShot(in Discharge shot,ref float end)
    {
        if(!Playing||trip?.Riding!=true||!Guard())return false;
        bool hit=rail.Vehicle(shot,ref end,out bool stopped);
        if(hit)
        {
            display?.Confirm(trip,false);
            sound?.Hit();
        }
        if(stopped)Record.Event("gunnery",$"native=true gun={shot.Weapon} range={end:f2} hit={hit}");
        return stopped;
    }

    bool CoverFire(Squadron unit,in Discharge shot,float distance)
    {
        var contacts=rail.Public;
        bool personal=unit.Side>0&&unit.Manual&&Playing&&trip?.Riding==true&&Guard();
        if(!contacts.CheckStreet(true))return false;
        return contacts.Street.Allows(shot,distance,personal);
    }
}
