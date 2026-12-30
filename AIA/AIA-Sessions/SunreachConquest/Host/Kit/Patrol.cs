using System;
using System.IO;
using System.Diagnostics;
using KingArt.BattleLib;
using KingArt.BattleLib.Config;
using KingArt.GameCore;
using KingArt.GameLib;
using KingArt.Ui.Public.Services;
using UnityEngine;
using Princeps.Field;
using Princeps.Sunreach;
using N=System.Numerics;
using static Princeps.Sunreach.Metric;
using Ride=Princeps.Sunreach.Carrier;

namespace Princeps.Ground;

// The only local infantry routine for Conquest. It never deploys a second
// soldier in a skirmish slot. Jump, weapons, stance, optic and reload run in deck metres.
internal sealed partial class Session
{
    Ride titan;
    Motor rider;
    Ordnance rail;
    BoreSurface sleeve;
    System.Threading.Tasks.Task<Princeps.Transit.RailRooms> valley;
    System.Threading.Tasks.Task<Princeps.Transit.Convection> wind;
    static System.IO.Stream FrontAsset(string key)=>key=="Sinter"
        ?District.Checked(Charter.Sinter,Charter.SinterHash):KitFile.Open(key);
    System.Threading.Tasks.Task<GroundVoices> footBank;
    string phase;
    float stageReport,queueUntil,respawnAt;
    int casualties,lockedAttempts;
    int cameraFrame=-1;
    int entries,returns;
    bool handingBack,apronRequested;
    Lens sight;
    float largestEyeError;
    DeckBeat keel;

    bool Guard()
    {
        var owner=Battle.BattleParticipantSystem;
        var slot=game.LocalPlayerBattleSlotId;
        return owner!=null&&owner.HasHumanOperator(slot)&&ConquestLobby.Friendly(owner.GetFaction(slot));
    }

    bool StageCity(Camera camera)
    {
        if(titan==null)
        {
            if(!Guard())throw new InvalidOperationException("Requires the local Imperial slot");
            Record.Event("desert",$"actual={game.ScenarioConfig.Identifier} atlas={AppDomain.CurrentDomain.GetData("aia.atlas.id")} slot={(int)game.LocalPlayerBattleSlotId} camera={camera.name} position={camera.transform.position} far={camera.farClipPlane}");
            Demeisen.F30.Lander.Session.Notify=v=>Record.Event("vestment",v);
            titan=new Ride(Layer(camera));
            {
                footBank=System.Threading.Tasks.Task.Run(GroundVoices.Prepare);
                wind=System.Threading.Tasks.Task.Run(()=>Princeps.Transit.Convection.Prepare(FrontAsset));
                valley=System.Threading.Tasks.Task.Run(()=>Princeps.Transit.RailRooms.Prepare(KitFile.Open));
                try{sleeve=new BoreSurface(Layer(camera));}
                catch(Exception e){Record.Event("sleeve","unavailable "+e.Message);}
            }
        }
        if(!PrepareKit(camera))return false;
        if(wind!=null&&!wind.IsCompleted||valley!=null&&!valley.IsCompleted||footBank!=null&&!footBank.IsCompleted)return false;
        if(sleeve!=null)
        {
            try{if(!sleeve.Stage())return false;}
            catch(Exception e)
            {
                Record.Event("sleeve","fallback "+e.Message);
                sleeve.Dispose();sleeve=null;
            }
        }
        bool ready=titan.Stage();
        if(phase!=titan.Phase || Time.unscaledTime>stageReport)
        {
            stageReport=Time.unscaledTime+5;
            phase=titan.Phase;
            Record.Event("staging",$"step={phase} done={titan.Done}/{titan.Batches} maxMs={titan.SlowStage:f2}");
        }
        if(!ready)return false;
        Record.Event("materials",titan.FinishReport);
        var town=titan.City;
        Record.Event("live",$"cells={town.Map.Count} faces={town.Hull.Triangles} path={town.Route.Sequences} lap={town.Route.Duration}s home={Point(town.Route.Root.Position)}");
        {
            world=new World(game,camera);
            rail=new Ordnance(titan,game,world,Layer(camera),valley,wind);
            wind=null;
            rail.Introduce(footBank);
            footBank=null;
            valley=null;
            rail.AttachHousing(sleeve);
        }
        StartField(camera);
        return true;
    }

    // Build the personal equipment during district loading. Each call owns
    // one Unity step. Camera, input and army control stay with the RTS.
    int kitStage;
    double kitTime,slowestKit,hudPreparation;
    bool PrepareKit(Camera camera)
    {
        if(kitStage>=9)return true;
        long at=Stopwatch.GetTimestamp();
        switch(kitStage)
        {
            case 0:
                owned.Gear=Lease.EmptyLayer(camera);
                if(owned.Gear<0)throw new InvalidOperationException("No unused foreground layer");
                rack=new Wardrobe(owned,folder,Layer(camera));
                break;
            case 1:
                actor=rack.Take(fitting);
                actor.Root.SetActive(false);
                break;
            case 2:
                actor.WearOrigin(owned,originFolder);
                actor.Root.SetActive(false);
                break;
            case 3:
                audioRoot=owned.Make("personal sound",actor.Layer);
                audioRoot.SetActive(false);
                sound=new Feedback(owned,audioRoot);
                break;
            case 4:
                sound.FieldSound=new Fusillade(owned,Layer(camera));
                keel=new DeckBeat(owned,audioRoot);
                break;
            case 5:
                display=new Display(owned);
                display.Enabled(false);
                break;
            case 6:
                display.PrepareField();
                break;
            case 7:
                PrepareFieldView(camera);
                break;
            case 8:
                // Resolve the existing order filters while loading. They are inert
                // until StartOrders binds this player's active planner on V.
                if(Guard())Control.InstallSeat();
                break;
        }
        long ticks=Stopwatch.GetTimestamp()-at;
        double ms=ticks*1000.0/Stopwatch.Frequency;
        if(kitStage==6)hudPreparation=ms;
        kitTime+=ms;
        slowestKit=Math.Max(slowestKit,ms);
        Record.Event("kit",$"part={kitStage} ms={ms:f2}");
        if(++kitStage==9)Record.Event("equipment",$"warmMs={kitTime:f2} worst={slowestKit:f2}");
        return false;
    }

    void Embark(Camera camera)
    {
        if(!Ready()||!Guard()||!titan.Present||lease!=null||!camera.enabled||control!=null)
            throw new InvalidOperationException("Embark requires a ready solo deck");
        HandoverClock trace=null;
        rider??=titan.City.Join(titan.Priest);
        player=rider.Pilot;
        player.FirstPerson();
        outside=false;
        if(trip==null)
        {
            trip=new Princeps.Transit.Journey(titan.Apron.Transport,titan.Apron.Traffic,rider);
            _=new PersonalSpace(Campaign,trip);
            trip.Friendly=column.West;
            if(boardRequested)
            {
                boardRequested=false;
                if(!trip.Deploy(entryFeet,entryYaw))
                {
                    rider=null;trip=null;
                    Record.Event("orders","Ground entry changed before handover");
                    return;
                }
            }
        }
        if(apronRequested && !trip.Inside && !trip.Gliding && !trip.Apron())
            throw new InvalidOperationException("Blocked ferry apron");
        apronRequested=false;
        if(rider.OnDeck&&rider.Gap<Acolyte.Buffer)throw new InvalidOperationException("Occupied deck");
        trace?.Mark("body");
        control=new Control(game,folder);
        trace?.Mark("control");
        try
        {
            ForgetWrecks();
            salvoFX?.Clear();
            rail?.Handover();
            coverWing?.Silence();
            lease=new Lease(camera,owned.Gear,ownCursor,matchPasses,trace);
            trace?.Mark("lease");
            control.TakeArmy(trace);
            trace?.Mark("army");
            if(!control.Commanded || !control.CheckArmy())throw new InvalidOperationException("Local AI unavailable");
            if(trip.Riding&&!trip.TakeSeat())throw new InvalidOperationException("Occupied tank lost driver");
            audioRoot.SetActive(true);
            player.Rig=actor.Body;
            player.ClearTrigger();
            if(rider.OnDeck)keel.Board(titan.City,player,rail?.ShotsFired??0);
            primed=2;fireLatch=secondaryLatch=true;duckToggle=false;
            StartEscort();
            entries++;
            Record.Event("boarding",$"key=V start={entries} local={Point(rider.Local).ToString("F3")} watch={titan.Crew.State} army=VeryHard height={player.Height:f3} origin={player.OriginKit} actions={lease.OriginalActions}");
        }
        catch{Dock("entry error");throw;}
    }

    void Dock(string reason)
    {
        if(handingBack || lease==null && control==null)return;
        handingBack=true;
        contact?.Clear();
        wing?.Cancel();
        rampOwner=null;
        ForgetWrecks();
        salvoFX?.Clear();
        rail?.Handover();
        coverWing?.Silence();
        var saved=lease;
        var command=control;
        control=null;lease=null;
        try
        {
            try {command?.Dispose();}
            finally {saved?.Dispose();}
        }
        finally
        {
            if(sound?.FieldSound is Fusillade effects)
                Record.Event("reports",$"local={effects.Local} world={effects.Outdoor} blocked={effects.Hidden} events={effects.Events} distant={effects.OutOfRange} max={effects.MaximumGain:f3}");
            CloseOrders();
            LeaveVehicle();
            if(audioRoot)audioRoot.SetActive(false);
            if(actor?.Root)actor.Root.SetActive(false);
            display?.Enabled(false);
            player?.Interrupt();
            returns++;
            Record.Event("handback",$"cause={reason} stops={returns} restored={saved?.Restored} exactActions={saved?.ExactInputs} agentReleased={command?.Commanded==false} cursor={Cursor.visible} mode={Cursor.lockState}");
            wait=Time.unscaledTime+.42f;
            handingBack=false;
        }
        if(saved!=null&&!saved.Restored)
        {
            var failure=new InvalidOperationException("RTS controls failed readback");
            // Keep a failure visible without throwing through the native
            // focus-change callback during a result screen transition.
            Record.Fault("command return",failure);
        }
    }

    internal void YieldPatrol()
    {
        queueUntil=0;CloseOrders();Dock("focus");
    }

    internal void EndPatrol()
    {
        if(disposed)return;
        try {Dock("exit");}
        finally
        {
            try
            {
                {
                    try {try {rail?.Dispose();}finally{sleeve?.Dispose();}}
                    finally {try {CloseField();} finally {titan?.Dispose();}}
                }
            }
            finally
            {
                Demeisen.F30.Lander.Session.Notify=null;Dispose();
            }
        }
    }

    bool Gate()
    {
        var ui=ServiceLocator.GetService<IUiStateMachine>();
        if(ui!=null && ui.CurrentStateId?.Contains("ingame",StringComparison.OrdinalIgnoreCase)==true && Time.timeScale>0)
            return true;
        queueUntil=0;
        if(lease!=null)Dock("menu");
        return false;
    }

    void Transfer(Camera camera,Pad input,bool focused,ViewCommand command)
    {
        OrdersInput(input,focused);
        bool toggle=command==ViewCommand.Enter;
        bool cancel=input.Tap(Button.Escape)||command==ViewCommand.Return;
        if(Playing)
        {
            if(cancel)Dock(command==ViewCommand.Return?"Shift+V":"escape");
            return;
        }
        if(!focused||cancel||!titan.Present||queueUntil>0&&toggle)
        {
            queueUntil=0;
            return;
        }
        if(Campaign.Match.Result!=Outcome.Open){queueUntil=0;return;}
        if(Campaign.Match.Clock<respawnAt)
        {
            queueUntil=0;
            if(toggle)
            {
                lockedAttempts++;
                Record.Event("reserve",$"remaining={respawnAt-Campaign.Match.Clock:f2} rejected={lockedAttempts}");
            }
            return;
        }
        if(toggle)
        {
            order=ordersOpen?selection:Walkway;
            apronRequested=rider==null&&order==WestApron;
            queueUntil=Time.unscaledTime+5;
        }
        if(queueUntil<=0)return;
        if(Time.unscaledTime>queueUntil)
        {
            queueUntil=0;
            Record.Event("boarding","cancelled, pedestrian still crossing");
            return;
        }
        // The priest keeps walking when command returns to RTS. If he has
        // crossed the last standing spot, wait for him, keeping camera and AI free.
        if(Time.unscaledTime<wait || !apronRequested&&rider!=null&&rider.OnDeck&&rider.Gap<Acolyte.Buffer)
        {
            if(toggle)Record.Event("boarding","waiting for deck clearance");
            return;
        }
        queueUntil=0;
        if(!PrepareOrder())return;
        CloseOrders();
        Embark(camera);
    }

    internal bool PatrolTick()
    {
        if(disposed||!Ready())return false;
        if(!Gate()){CloseOrders();PauseField(true);return true;}
        PauseField(false);
        var main=Camera.main;
        if(!main||!main.enabled)
        {
            if(Playing)Dock("camera changed");
            return true;
        }
        if(titan?.Ready!=true && !StageCity(main))return true;
        float dt=Math.Clamp(Time.deltaTime,0,.12f);
        if(!(dt>0))return true;
        if(!Guard())return false;
        var input=default(Pad);
        bool focused=Application.isFocused&&Desktop.Read(out input,ExpertSeat);
        if(!focused||!input.Sane){Dock("focus");input=default;}
        input=ConquestControls.Route(RespectTextField(input),Playing,out var command);
        if(Playing && (!control.CheckArmy()||main!=lease.Camera))
            throw new InvalidOperationException("Lost Guard authority or original camera");
        Transfer(main,input,focused,command);

        // Resolve the current deck before reading votes. The new poses and
        // either crew's recoil reach the renderer in the very same frame.
        titan.BeginMarch(dt);
        var actual=Playing&&primed>0?ConquestControls.Primed(input):input;
        AdvanceField(dt,actual);
        titan.FinishMarch(dt,Playing&&rider.OnDeck?player.Foot:null);
        FinishBattle();
        if(Playing)
        {
            if(primed>0){primed--;input=actual;}
            else
            {
                if(!input.IsDown(Button.Fire))fireLatch=false;
                if(!input.IsDown(Button.Alternate)&&!input.IsDown(Button.Strike))secondaryLatch=false;
            }
            display.GuideHeld=input.IsDown(Button.Guide);
            var keys=ExpertSeat ? default : (ReadKeys(input) with {Mode=input.Tap(Button.View)});
            WalkField(input,keys,dt);
        }
        var eye=Playing?sight.Position:Number(main.transform.position);
        rail?.Observe(eye);
        titan.PresentAt(eye,dt,Playing&&rider.OnDeck);
        ShowField(eye,dt);
        return true;
    }

    void PilotPose()
    {
        var local=player.View;
        var turn=CurrentTurn;
        var pivot=trip.Out(local.Position)+HeadMotion;
        sight=local with {Position=pivot,Rotation=N.Quaternion.Normalize(turn*local.Rotation)};
        actor.Show(player,player.Aim>.79f&&!sight.Shoulder&&player.Gun==Weapon.Sniper);
        var root=actor.Root.transform;
        var basePosition=pivot+N.Vector3.Transform(Number(root.position)-local.Position,turn);
        var spin=N.Quaternion.Normalize(turn*Number(root.rotation));
        root.SetPositionAndRotation(Point(basePosition),Spin(spin));
        audioRoot.transform.position=Point(pivot);
        var expected=pivot+N.Vector3.Transform(player.Foot-local.Position,turn);
        largestEyeError=Math.Max(largestEyeError,N.Vector3.Distance(expected,Number(root.position)));
        if(largestEyeError>.003f || !actor.Root.activeSelf)throw new InvalidDataException("Divergent player mount");
    }

    void EdgePersonal()
    {
        var origin=player.Eye-N.Vector3.UnitY*.166f;
        var direction=player.Forward;
        if(rider.OnDeck&&Campaign.Infantry.BladeLine(origin,direction,player.StrongCut,player.SlashSide,out var line,out _))
            direction=line;
        float reach=player.StrongCut?2.06f:1.69f;
        FirePersonal(new Shot(origin,direction,origin+direction*reach,player.Strokes));
    }

    void FirePersonal(Shot shot)
    {
        var aim=CurrentTurn;
        var eye=player.View.Position;
        var origin=trip.Out(eye)+HeadMotion+N.Vector3.Transform(shot.From-eye,aim);
        var axis=N.Vector3.Transform(shot.Direction,aim);
        float stop=TravelLimit(origin,axis,shot);
        if(player.Gun==Weapon.Dagger)stop=Math.Min(stop,N.Vector3.Distance(shot.From,shot.End));
        int before=Campaign.Infantry.Owner.Frags;
        int down=LostScouts;
        bool hit=rail!=null && rail.Rifle(player.Gun,origin,axis,stop,player.StrongCut);
        if(hit)
        {
            display?.Confirm(trip,Campaign.Infantry.Owner.Frags>before||LostScouts>down);
            sound?.Hit();
        }
        Record.Event("personal",$"sequence={shot.Sequence} gun={player.Gun} origin={Point(origin)} axis={Point(axis)} solid={stop:f2} hit={hit}");
    }

    internal void PatrolView()
    {
        if(disposed||titan?.Ready!=true||cameraFrame==Time.frameCount)return;
        cameraFrame=Time.frameCount;
        if(Playing)
        {
            if(!Application.isFocused){YieldPatrol();return;}
            var pulse=rail==null||trip.Controls||sight.Shoulder||overview?default:
                rail.Impulse(sight.Position,Exposure,player.Shake,player.Aim);
            lease.Aim(sight with {Position=sight.Position+pulse.Shift,Rotation=pulse.Apply(sight.Rotation)});
            display.Ride=trip;
            SightLine();
            display.Shuttle=Campaign.West;
            display.Paint(player,null,lease.Camera,null,actor.Body.Source.Identifier,false,null);
            display.Castigator=rail?.Guns?.Gun;
            display.Sectors(Campaign);
            if(overview)display.Enabled(false);
        }
        MapView();
        FinalField(Camera.main);
    }
}
