using System;
using System.Numerics;

namespace Princeps.Sunreach;

// Same pose and pivot evaluation for the live renderer and mesh replay.
// Updating velocity without turning the visual clock must never force a
// landing, change the manifest, or alter the authority of the soldier.
internal class PartyPose
{
    internal readonly InfantryMotion Motion;
    internal readonly Marine Soldier;
    readonly BootPlant soles;
    internal Vector3 Position;
    internal Quaternion Rotation;
    float Mark,stowed;
    internal bool Seated,Flying;
    internal float TouchAge,Range;
    internal PartyPose(Marine man,InfantrySkin rig)
    {
        Soldier=man;
        soles=BootPlant.For(rig);
        Motion=new InfantryMotion(rig,man.Slot);
    }

    internal bool Solve(Front site,Airlift carrier,Passenger passenger,Vector3 eye,float dt,bool shown)
    {
        var m=Soldier;
        bool aboard=passenger!=null;
        bool priorFlight=Flying;
        Flying=carrier.InAir==m;
        bool dead=!Flying&&!aboard&&!m.Alive&&m.Downs>0&&site.Infantry.Time-m.LastHit<8;
        if(!Flying&&!aboard&&!m.OnBoard&&!dead)return false;
        var deck=site.City.Frame;
        Position=Flying?carrier.Jump.Feet:aboard?carrier.Ship.Out(passenger.Feet):deck.Project(dead?m.Feet:m.Show(site.Infantry.Blend));
        Range=Vector3.DistanceSquared(eye,Position);
        if(Range>205*205)return false;
        TouchAge=MathF.Max(0,site.Infantry.VisualTime-m.ContactClock);
        if(Flying&&!priorFlight)Motion.Takeoff(shown&&Seated);
        float progress=Flying?0:aboard?passenger.Stride:m.Progress(site.Infantry.Blend);
        float speed=Flying?0:aboard?passenger.Speed:m.Move;
        if(!aboard&&!dead&&m.Stride-m.PriorStride<.0001f)speed=0;
        float yaw=Flying?carrier.Plan.Hatch*MathF.PI*.5f:aboard?passenger.Angle:m.Facing;
        if(shown&&Seated&&!aboard&&!Flying)Motion.TurnAft();
        if(!shown||Seated!=aboard)Mark=progress;
        float metres=progress-Mark;
        Mark=progress;
        Seated=aboard;
        bool main=!aboard&&!Flying&&!dead;
        Motion.Tick(dt,metres,speed,yaw,main&&(m.Focus>=0||m.Tracking)&&m.Reload<=0,dead,
                    Range<16*16,main?m.Reload:0,main?m.Advance:default);
        if(Flying)Motion.Parachute(site.AirPoses,in carrier.Jump,carrier.ApproachSeconds);
        else if(main)
        {
            if(TouchAge<3)Motion.Touch(site.AirPoses,m.Life,TouchAge);
            m.Elevated.Blend(Motion);
        }
        if(aboard&&!Flying&&!dead&&carrier.Guard&&carrier.Ship.Hold.OpenDeck)
        {
            bool rest=passenger.Arrived;
            float delta=rest?dt*(2.88f+.12f*(passenger.Row%3)):-dt*3.84f;
            stowed=shown?Math.Clamp(stowed+delta,0,1):rest?1:0;
            if(stowed>0)RiflePose.Cradle(Motion.Bones,stowed,passenger.Row);
        }
        else stowed=0;
        if(!Flying&&!dead)soles.Fit(Motion.Bones);
        Rotation=Flying?carrier.JumpOrientation:
            (aboard?carrier.Ship.Air.Rotation:deck.Turn)*Quaternion.CreateFromAxisAngle(Vector3.UnitY,Motion.Heading);
        return true;
    }
}
