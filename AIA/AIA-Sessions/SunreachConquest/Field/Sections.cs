using System;
using UnityEngine;
using Princeps.Sunreach;
using Princeps.Transit;
using static Princeps.Sunreach.Metric;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Session
{
    Front Campaign=>titan.Front;
    RotaryVisual kopta;
    Transform hangar;
    MachineAudio propellers;
    int previousFlag=-1;
    double lastSections;
    int nearFrames;
    int eastFrames;

    void AssembleSections(int layer)
    {
        hangar=Item(null,"Sunreach air wing");
        hangar.gameObject.layer=layer;
        kopta=new RotaryVisual(hangar,layer,true,KitFile.Open,1);
        propellers=new MachineAudio(engines,hangar,Machine.Warkopta);
        hangar.gameObject.SetActive(false);
        Campaign.Infantry.Report=DeckHit;
        Campaign.West.Advise=Campaign.East.Advise=DropEvent;
        Record.Event("regiment",$"people={titan.Formations.Men.Length} guard={Campaign.Models.Guard.Joints} orks={Campaign.Models.Orks.Joints} kopta={kopta.Triangles} draws={kopta.Draws} lift={Campaign.West.NextWave:f1}");
    }

    void DropEvent(string step,Airlift transport,Marine who)
    {
        var x=transport;
        Record.Event("insertion",$"t={x.Field.Time:f3} side={x.Side} section={x.Plan.Section} phase={step} slot={who?.Slot??-1} left={x.Count} age={x.Jump.Age:f2} held={x.Plan.Calm:f3} gap={x.Plan.Gap:f3} sent={x.Departed} land={x.Landed} injury={x.LandingDamage} deaths={x.Lost} missed={x.WorstMiss:f3} cause={x.LastFault}");
    }

    void DeckHit(Impact hit)
    {
        var field=Campaign.Infantry;
        if(hit.Points>0)wing?.DeckInjury(field.Roster[hit.Victim]);
        if(Playing&&hit.Victim==field.Owner.Slot&&hit.Points>0)
            display?.UnderFire(trip,hit.From-field.Owner.Feet);
        if(hit.Down||hit.Victim==field.Owner.Slot||hit.Gunner==field.Owner.Slot)
            Record.Event("skirmish",$"t={field.Time:f3} shooter={hit.Gunner} hurt={hit.Victim} hp={field.Roster[hit.Victim].Health} down={hit.Down} points={hit.Points}");
    }

    void CloseSections()
    {
        if(titan?.Front!=null)
        {
            titan.Front.Infantry.Report=null;
            titan.Front.West.Advise=titan.Front.East.Advise=null;
        }
        try {propellers?.Dispose();}
        finally
        {
            try{kopta?.Dispose();}
            finally{if(hangar)UnityEngine.Object.Destroy(hangar.gameObject);}
        }
        propellers=null;kopta=null;hangar=null;
    }

    bool WithinWatch(V pos)
    {
        var origin=titan.City.Route.Root.Position;
        var dx=origin.X-pos.X;
        var dz=origin.Z-pos.Z;
        if(dx*dx+dz*dz<94*94)return true;
        return Playing&&trip!=null&&V.DistanceSquared(pos,trip.Feet)<40*40;
    }

    void PresentSections(V eye,float dt)
    {
        var front=Campaign;
        var foe=front.East.Ship;
        bool see=WithinWatch(foe.Air.Feet)||armour?.AirCover?.Reported(1)==true;
        if(see&&V.DistanceSquared(eye,foe.Air.Feet)<190*190)eastFrames++;
        if(hangar.gameObject.activeSelf!=see)hangar.gameObject.SetActive(see);
        var party=titan.Formations;
        party.Tick(eye,dt,see);
        var jumper=front.West.InAir;
        titan.Flight.RigPassenger(front.West,jumper!=null&&party.Men[jumper.Slot].Shown);
        if(party.Drawn>0)nearFrames++;
        var game=front.Match;
        int encoded=0;
        foreach(var post in game.Sites)encoded=encoded*3+post.Flag+1;
        if(game.Clock<lastSections&&encoded==previousFlag)return;
        previousFlag=encoded;
        lastSections=game.Clock+2;
        var field=front.Infantry;
        Record.Event("sections",$"t={game.Clock:f2} waiting={front.West.Count}:{front.East.Count} landed={front.West.Delivered}:{front.East.Delivered} active={field.Count(1)}:{field.Count(-1)} hits={field.HitCount} kills={field.Kills} sent={field.WestFire}:{field.EastFire} stops={field.FriendlyStops} seen={party.Drawn} near={nearFrames} enemy={eastFrames} tags={encoded} held={game.Blue}:{game.Orange} energy={game.Energy} tickets={game.West}:{game.East} ship={foe.Phase} height={foe.Air.Feet.Y:f2} blocks={front.AirHolds} gap={front.Closest:f2}");
    }

    bool CrewInView(Airlift manifest,V eye)
    {
        if(!Playing||trip==null||trip.Dead||manifest.Side<0&&!hangar.gameObject.activeInHierarchy)
            return false;
        var ship=manifest.Ship;
        if(!ship.Boardable||V.DistanceSquared(eye,ship.Air.Feet)>17*17||ship.In(eye).Z>manifest.Hinge)return false;
        foreach(var seat in manifest.Seats)
        {
            if(!seat.Present||!seat.Arrived||!titan.Formations.Men[seat.Unit.Slot].Shown)continue;
            V target=ship.Out(seat.Feet+V.UnitY);
            var offset=target-eye;
            float d=offset.Length();
            if(d<=.01f||d>17)continue;
            var dir=offset/d;
            if(V.Dot(dir,V.Transform(V.UnitZ,sight.Rotation))<.7f)continue;
            var hull=manifest.Side>0?armour.Shuttle:armour.Lifter;
            if(hull.Reach(eye,dir,d,.015f,true,out _)>=d-.03f&&
               manifest.World.Cast(eye,dir,d,.015f)>=d-.03f)return true;
        }
        return false;
    }

    void SoundSections(V eye,float dt)
    {
        var f=Campaign.East.Ship;
        var state=new VehicleSound(eye,f.Out(new V(0,3.21f,.6f)),f.Air.Velocity,
            Campaign.Kopta.Feedback,f.Air.Landed,!f.Air.Landed||f.Phase!=Voyage.Boarding||f.Dwell>0,
            false,false,f.Hold.Doors,f.Hold.Ramp,Campaign.East.Seated,0,false,CrewInView(Campaign.East,eye));
        propellers.Tick(dt,in state);
    }
}
