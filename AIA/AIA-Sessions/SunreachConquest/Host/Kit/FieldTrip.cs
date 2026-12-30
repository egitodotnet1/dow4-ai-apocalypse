using System;
using System.IO;
using UnityEngine;
using Princeps.Field;
using Princeps.Transit;
using Princeps.Sunreach;
using static Princeps.Sunreach.Metric;
using Keys=Princeps.Field.Input;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;

namespace Princeps.Ground;

internal sealed partial class Session
{
    Journey trip;
    Backdrop distant;
    SoundBank engines;
    MachineAudio turbines;
    readonly FlightView flightView=new();
    FlightStick pilotCommand;
    bool outside,paused,once,secondaryLatch;
    Region lastArea;
    int snapped;
    float stepTime;
    V motorPulse;
    float Exposure=>!Playing?1:rider.OnDeck?keel.Sky:trip.Inside?.32f+.5f*Lift.Hold.Doors:trip.Riding?.22f:1;
    double lastDisplay;
    Airfield Site=>titan.Apron;
    Ferry Lift=>Site.Transport;
    Q CurrentTurn=>rider.OnDeck?keel.Basis:trip.Inside?Lift.EyeTurn(1-player.Shake):Q.Identity;
    V HeadMotion=>rider.OnDeck?keel.Offset:trip.Inside?motorPulse:V.Zero;

    void StartField(Camera c)
    {
        try
        {
            distant=new Backdrop(c,Layer(c),KitFile.Open);
            Site.Ground.Horizon=distant.VisualFloor;
            Record.Event("horizon",$"mounted far={distant.Distant} finish={distant.Finish}");
        }
        catch(Exception e)
        {
            Record.Event("horizon","unavailable "+e.Message);
            distant?.Dispose();distant=null;
        }
        engines=new SoundBank(KitFile.Open);
        turbines=new MachineAudio(engines,titan.Flight.Root,Machine.Valkyrie);
        AssembleSections(Layer(c));
        FormColumn(Layer(c));
        outrider=new PatrolWing(this,Layer(c));
        lowWing=new PatrolWing(this,Layer(c),ScoutRoute.Inner);
        coverWing=new GuardFlight(this,Layer(c));
        StartWatch();
        if(rail!=null)
        {
            rail.Patrols=armour;
            rail.Connect(armour,WithinWatch,id=>wing?.Team?.Entity==id&&wing.Team.Cargo&&!wing.Complete);
        }
        SetFooting(Layer(c));
        salvoFX=new Flash(this,Layer(c));
        AssembleWrecks(Layer(c));
        Site.Traffic.Weapon=OnWeapon;
        Lift.Panel.Reserved=_=>Playing&&trip?.Driving==true&&Campaign.Match.Result==Outcome.Open&&Guard();
        Lift.Panel.ClearPad=CheckPad;
        Record.Event("flight",$"started home={Point(Lift.Air.Feet)} real={Site.Art.Faces} parts={Site.Art.Skin.Length} surfaces={Site.Ground.Earth.Triangles}");
    }

    bool CheckPad(bool city)
    {
        var field=Campaign;
        var pad=city?Lift.Berth.Now:Lift.Home;
        var foe=field.East.Ship.Air.Feet;
        if(V.DistanceSquared(foe,pad.Feet)<33*33&&WithinWatch(foe))return false;
        if(city)
        {
            foreach(var person in field.Infantry.Roster)
            {
                if(!person.OnBoard||person.Player)continue;
                var local=person.Feet-Lift.Berth.Centre;
                if(MathF.Abs(local.Y)<2.6f&&MathF.Abs(local.X)<11.58f&&MathF.Abs(local.Z)<15f)
                    return false;
            }
            return true;
        }
        if(column.West.Active&&V.DistanceSquared(column.West.Tank.State.Feet,pad.Feet)<27*27)return false;
        if(column.East.Active&&WithinWatch(column.East.Tank.State.Feet)&&
           V.DistanceSquared(column.East.Tank.State.Feet,pad.Feet)<27*27)return false;
        return rail!=null&&rail.Public.CheckStreet(false)&&rail.Public.Street.Lane(pad.Feet,pad.Feet,10,12);
    }

    void OnWeapon(Discharge shot)
    {
        if(!Playing||trip?.Driving!=true||!Guard())return;
        float cap=FireCaps.Standard.For(shot.Weapon);
        float stop=Site.Traffic.Sweep(shot.Origin,shot.Axis,cap,SkyWatch.CoreRadius);
        stop=armour.ScoutContact(shot.Origin,shot.Axis,stop,SkyWatch.CoreRadius,out var part,out var target);
        BarrelFired(shot);
        bool hit=rail.Vehicle(shot,ref stop,out bool intercepted);
        bool metal=false;
        if(!intercepted&&part!=Part.None&&rail.Public.CheckStreet(true)&&
           rail.Public.Street.Allows(shot,stop,false))
        {
            int loss=target.Hit((int)MathF.Round(shot.Damage),part,pilot:true);
            if(loss>0)Record.Event("pilotHit",$"key={target.PilotLife} craft={target.Index} points={loss} total={target.PilotDamage} hits={target.PilotHits} final={!target.Alive}");
            metal=hit=loss>0;
        }
        bool solid=!hit&&stop<cap-.04f;
        var impact=metal?ImpactKind.Metal:solid?ImpactKind.Earth:ImpactKind.None;
        salvoFX?.Fire(2,shot,shot.Origin+shot.Axis*stop,impact,
            !intercepted&&(solid||metal)?Signs.All:Signs.Muzzle);
        turbines.Fire(shot);
        if(hit)airMark.Confirm(shot.Origin+shot.Axis*stop);
        Record.Event("gunship",$"n={Lift.Ship.Shots} gun={shot.Weapon} range={stop:f2} hit={hit}");
    }

    void LeaveVehicle()
    {
        airMark.Clear();
        ReleaseCrew();
        if(trip?.Driving==true){Lift.Ship.SeatExpert(false);Lift.Pilot(false);}
        if(trip?.Riding==true)column.West.Release();
        cupola.Reset();
        outside=false;
        flightView.Reset();
    }

    void CloseField()
    {
        wing?.Dispose();wing=null;
        try
        {
            try
            {
                try
                {
                    try{RetireWrecks();}
                    finally{try{ClearFooting();}finally{salvoFX?.Dispose();}}
                }
                finally
                {
                    salvoFX=null;
                    try{try{coverWing?.Dispose();}finally{coverWing=null;lowWing?.Dispose();}}finally
                    {
                        lowWing=null;
                        try{outrider?.Dispose();}finally{outrider=null;RetireColumn();}
                    }
                }
            }
            finally {try{CloseSections();}finally{turbines?.Dispose();}}
        }
        finally
        {
            try{engines?.Dispose();}
            finally{distant?.Dispose();}
        }
        turbines=null;engines=null;distant=null;
    }

    void PauseField(bool stop)
    {
        if(paused==stop)return;
        paused=stop;
        if(stop){titan?.Flight?.Operator?.Hide();airMark.Clear();rail?.PauseEmission();coverWing?.Silence();}
        turbines?.Pause(stop);
        propellers?.Pause(stop);
        outrider?.Pause(stop);lowWing?.Pause(stop);
        westTracks?.Pause(stop);
        eastTracks?.Pause(stop);
        sound?.FieldSound?.Pause(stop);
    }

    readonly PilotPad pilotPad=new();
    bool ExpertSeat=>Playing && trip?.Driving==true;
    FlightStick Stick(Pad p)
    {
        if(ExpertSeat?PilotPad.View(p):p.Tap(Button.View))outside=!outside;
        if(p.Tap(Button.Station))
        {
            Lift.Panel.Enabled=!Lift.Panel.Enabled;
            Record.Event("approach","aid="+Lift.Panel.Enabled);
        }
        if(ExpertSeat)
        {
            var ship=Lift.Ship;
            ship.SeatExpert(true);
            if(ship.Expert.PassengerLimit)ship.Expert.Passengers=Campaign.West.Seated;
            var controls=pilotPad.Sample(p,stepTime,player.Sensitivity*Runner.Rad);
            panelInput=PilotPad.Leave(p)?default:controls;
            return ship.Expert.Sample(ship.State,panelInput,stepTime);
        }
        var focus=p.IsDown(Button.Aim);
        float gain=player.Sensitivity*Runner.Rad*(focus?.59f:1);
        return new(p.Axis(Button.Forward,Button.Back),p.Axis(Button.Right,Button.Left),
            p.Axis(Button.Jump,Button.Crouch),0,p.LookX*gain,p.LookY*gain,p.IsDown(Button.Sprint),
            !fireLatch&&p.IsDown(Button.Fire),!secondaryLatch&&(p.IsDown(Button.Alternate)||p.IsDown(Button.Strike)),p.Tap(Button.Reload));
    }

    void AdvanceField(float dt,Pad input)
    {
        stepTime=dt;
        var f=Lift;
        bool seated=Playing && trip?.Driving==true;
        if(seated&&!overview)airMark.Tick(dt);else airMark.Clear();
        var keys=seated?Stick(input):default;
        pilotCommand=keys;
        var before=f.Phase;
        FieldRoster();
        FlyEscort();
        Campaign.Update(dt,trip,Playing,keys);
        DriveColumn(input,dt);
        if(!Playing&&trip?.Gliding==true)
        {
            // A jump already in progress keeps its velocity under the RTS camera.
            if(trip.Pack&&!trip.Man.Parachute)trip.Open();
            trip.Walk(dt,default,advanceCrew:false);
            if(trip.Dead)Casualty();
        }
        if(before!=f.Phase||titan.City.Clock>=lastDisplay)
        {
            lastDisplay=titan.City.Clock+2;
            if(seated)
            {
                var panel=f.Panel;
                Record.Event("approach",$"mode={panel.Cue.Mode} enabled={panel.Enabled} city={panel.City} gap={panel.Cue.Gap:f2} lateral={panel.Cue.Nudge} drift={panel.Cue.Drift:f2} sink={panel.Cue.Sink:f2} sweeps={panel.Tests} corrections={panel.Corrections}");
            }
            Record.Event("voyage",$"time={f.Elapsed:f3} stage={f.Phase} at={Point(f.Air.Feet).ToString("F2")} high={f.High} fast={f.Ship.Speed:f2} locked={f.Air.Landed} blocked={f.Ship.Blocked} door={f.Hold.Doors:f3} ramp={f.Hold.Ramp:f3} packs={f.Hold.Packs} deliveries={f.Arrivals} home={f.Returns} casts={Site.Traffic.Casts} collisions={Site.Traffic.Contacts}");
        }
    }

    void Casualty()
    {
        if(trip==null||!trip.Dead)return;
        var field=Campaign.Infantry;
        bool accounted=field.Owner.Downs>casualtiesByFire;
        if(accounted)casualtiesByFire=field.Owner.Downs;
        else field.Match.Loss(1);
        casualties++;
        respawnAt=accounted?field.Owner.Ready:field.Time+field.Match.Reinforce(1);
        Record.Event("casualty",$"n={casualties} t={field.Time:f3} due={respawnAt:f3} fire={accounted} region={trip.Area} kills={field.Owner.Frags}");
        if(Playing)Dock("casualty");
        field.Rider(false,V.Zero,0,0,0);
        trip=null;rider=null;
        queueUntil=0;
    }
    int casualtiesByFire;

    void WalkField(Pad p,Keys keys,float dt)
    {
        if(!ExpertSeat && InArmour(p,dt))return;
        bool deck=rider.OnDeck,seat=trip.Driving;
        var action=ExpertSeat?PilotPad.Leave(p):p.Tap(Button.Use);
        var was=action?trip.Prompt():Handle.None;
        if(was==Handle.Pilot&&Campaign.West.Recovering)action=false;
        trip.Walk(dt,keys,action,.18,advanceCrew:false);
        if(action||lastArea!=trip.Area||!once)
        {
            once=true;
            lastArea=trip.Area;
            Record.Event("travel",$"region={lastArea} used={was} spot={Point(trip.Feet).ToString("F3")} seat={trip.Driving} chute={trip.Pack} injuries={trip.Injury:f1} crossings={trip.Transfers} max={trip.MaxBreak:f5} gun={player.Gun} rounds={player.Rounds}");
        }
        if(seat!=trip.Driving){ReleaseCrew();ForgetWrecks();airMark.Clear();}
        if(trip.Dead)
        {
            Casualty();
            return;
        }
        if(!rider.OnDeck)
        {
            bool moving=trip.Inside&&!Lift.Air.Landed;
            // Keep the original short radius. In flight the forward sight
            // belongs to the actual cockpit rather than the aft threshold.
            rail?.Scout(moving?Lift.Out(Cabin.PilotEye):trip.Feet,moving);
        }
        if(rider.OnDeck)
        {
            if(!deck)keel.Board(titan.City,player,rail?.ShotsFired??0);
            keel.Tick(titan.City,player,rail?.ShotsFired??0,dt,rail?.HasEmitter==true);
        }
        if(trip.Inside)
        {
            var a=Lift.Ship.Feedback;
            float moment=Lift.Elapsed;
            float weight=Math.Clamp(.001f+a.Power*.0034f+a.Shake*.006f,0,.013f)*player.Shake;
            motorPulse=V.Transform(new V(MathF.Sin(moment*24.33f)*.47f,MathF.Sin(moment*31.62f),a.Impact*.8f)*weight,trip.Rotation);
        }
        if(seat!=trip.Driving)
        {
            {
                Lift.Ship.SeatExpert(trip.Driving);
                if(trip.Driving)pilotPad.Board();
            }
            flightView.Reset();outside=false;fireLatch=secondaryLatch=true;player.ClearTrigger();}
        if(trip.Driving)
        {
            pods=ExpertSeat ? seat && pilotCommand.Secondary : !secondaryLatch&&(p.IsDown(Button.Alternate)||p.IsDown(Button.Strike));
            var lens=flightView.Solve(Lift.Ship,Site.Traffic,Cabin.PilotEye,dt,outside,!ExpertSeat&&p.IsDown(Button.Aim),player.Shake<.28f);
            sight=new(lens.Eye,lens.Turn,lens.VerticalFov,lens.Outside);
            if(actor.Root.activeSelf)actor.Root.SetActive(false);
            audioRoot.transform.position=Point(sight.Position);
        }
        else
        {
            if(player.EdgeContact&&player.Gun==Weapon.Dagger)EdgePersonal();
            else if(player.Release.HasValue)FirePersonal(player.Release.Value);
            PilotPose();
            sound?.Tick(player,null);
        }
    }

    float TravelLimit(V origin,V axis,Shot shot)
    {
        float stop=Site.Traffic.Sweep(origin,axis,Runner.Range,.006f);
        var frame=titan.City.Frame;
        var p=frame.Recover(origin);
        var dir=V.Transform(axis,Q.Conjugate(frame.Turn));
        stop=titan.Priest.Reach(p,dir,stop,.02f);
        if(trip.Inside)stop=Lift.Hold.Reach(shot.From,shot.Direction,stop,.02f);
        return stop;
    }

    void ShowField(V eye,float dt)
    {
        PresentSections(eye,dt);
        PresentColumn(eye,dt);
        outrider.Render(eye);lowWing.Render(eye);coverWing.Render(eye);
        PresentCrew(eye,dt);
        titan.Flight.Update(eye,Playing&&trip.Inside);
        titan.Flight.Rig(Playing?trip:null);
        ShowFooting(eye);
        if(titan.Flight.Transitions!=snapped)
        {
            snapped=titan.Flight.Transitions;
            Record.Event("airframe",$"near={titan.Flight.Close} dist={V.Distance(eye,Lift.Air.Feet):f2} changes={snapped}");
        }
    }

    void FinalField(Camera camera)
    {
        if(!camera || stepTime<=0 || paused || turbines==null)return;
        if(distant!=null)
        {
            try{distant.Tick(camera,stepTime);}
            catch(Exception e)
            {
                Site.Ground.Horizon=null;
                distant.Dispose();distant=null;
                Record.Event("horizon","detached "+e.Message);
            }
        }
        var f=Lift;
        bool riding=Playing && trip.Inside;
        bool seat=riding && trip.Driving;
        var state=new VehicleSound(Number(camera.transform.position),f.Out(new V(0,4.53f,.8f)),f.Air.Velocity,
            f.Ship.Feedback,f.Air.Landed,!f.Air.Landed||f.Phase!=Voyage.Boarding||f.Dwell>0,
            seat,riding&&!seat,f.Hold.Doors,f.Hold.Ramp,Campaign.West.Seated,0,seat&&outside,
            !riding&&CrewInView(Campaign.West,Number(camera.transform.position)));
        salvoFX?.Draw(camera,stepTime);
        ShowWrecks(camera,stepTime);
        rail?.Render(camera,Exposure,Playing&&rider.OnDeck);
        turbines.Tick(stepTime,in state);
        SoundSections(state.Ear,stepTime);
        coverWing.Listen(stepTime,state.Ear,Number(camera.transform.rotation));
        outrider.Sound(state.Ear,stepTime);lowWing.Sound(state.Ear,stepTime);
        westTracks.Sound(state.Ear,stepTime,outside);
        eastTracks.Sound(state.Ear,stepTime,false);
        sound?.FieldSound?.Tick(titan.Formations,state.Ear,Playing,stepTime);
        stepTime=0;
    }
}
