using System;
using Princeps.Transit;
using UnityEngine;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Display
{
    internal Journey Ride;
    internal Princeps.Sunreach.Airlift Shuttle;

    string Embarkation()
    {
        var f=Ride.Ferry;
        if(Shuttle!=null&&Shuttle.Ship==f&&Shuttle.WillBoard)
        {
            if(Shuttle.Held)return $"Squad inbound   0/{Shuttle.Expected}";
            int aboard=Shuttle.Seated;
            if(aboard<Shuttle.Count)return $"Boarding   {aboard}/{Shuttle.Count}";
        }
        if(f.Manual)return "PARKED";
        if(f.Dwell<=0)return "Clear the ramp";
        return $"Lift in {Math.Max(1,(int)Ceiling(f.Left))} s";
    }
    bool deckLock;
    Princeps.Field.Condition physical;
    Journey hitTrip,threatTrip;
    float confirmUntil,hazardUntil;
    V sourceOffset;
    internal bool DirectHit=>hitTrip==Ride&&Time.unscaledTime<confirmUntil;
    internal bool Dropped {get;private set;}
    internal void Confirm(Journey who,bool down)
    {
        if(who==null)return;
        Dropped=down;
        hitTrip=who;
        confirmUntil=Time.unscaledTime+.206f;
    }
    internal void UnderFire(Journey who,V incoming)
    {
        if(who==null)return;
        threatTrip=who;
        sourceOffset=incoming;
        hazardUntil=Time.unscaledTime+.46f;
    }
    float IncomingDirection(float now,Princeps.Field.Runner who)=>
        threatTrip==Ride&&now<hazardUntil?Princeps.Field.Condition.Bearing(sourceOffset,who.Heading):float.NaN;
    Journey lastHero;
    Princeps.Field.Condition VitalsAt(float now)
    {
        if(lastHero!=Ride){physical=default;lastHero=Ride;lastStrength=-2;lastWearer=long.MinValue;}
        if(Ride.Riding)physical.Read(Ride.Friendly.Health,Ride.Friendly.Capacity,now);
        else physical.Read(Max(0,100-Ride.Injury),100,now);
        return physical;
    }
    float updateFlight;
    string travelStatus,transportHint;
    bool inSeat;
    Region lastPlace;
    Handle lastUse;
    Voyage lastTrip;
    bool carried;
    bool occupied;

    string UseText()
    {
        if(Ride==null)return null;
        var f=Ride.Ferry;
        var bay=Ride.Bay;
        var action=Ride.Prompt();
        return action switch
        {
            Handle.Embark=>"E    Drive Baneblade",
            Handle.Dismount when Ride.Friendly.Disembark=>Ride.Friendly.Tank.Speed>.72f?"Braking for exit":"Waiting for a clear exit",
            Handle.Dismount=>"E    Dismount",
            Handle.Pilot when Shuttle?.Recovering==true=>"Squad extraction underway",
            Handle.Pilot=>"E    Take pilot seat",
            Handle.Pack=>"E    Take parachute",
            Handle.Hatch when bay.DoorClear=>"E    Close side doors",
            Handle.Hatch=>"E    Open side doors",
            Handle.Chute=>"SPACE    Deploy parachute",
            Handle.Shuttle=>f.Called?"Valkyrie inbound":"E    Call Valkyrie",
            Handle.Leave when f.Ship.Expert.Active && f.Air.Landed=>"SPACE    Lift off     U    Leave seat",
            Handle.Leave when f.Ship.Expert.Active && f.Panel.Cue.Mode!=PadMode.None=>f.Panel.Enabled?"X    Disable landing aid":"X    Enable landing aid",
            Handle.Leave when f.Ship.Expert.Active=>"F    Centre view     U    Leave seat",
            Handle.Leave when f.Air.Landed&&f.High=>"E    Return to cabin     SPACE    Lift off",
            Handle.Leave when f.Air.Landed&&Shuttle!=null&&(Shuttle.Held||Shuttle.Seated<Shuttle.Count)=>"E    Leave pilot seat",
            Handle.Leave when f.Air.Landed=>f.Hold.Stowed?"SPACE    Lift off":"Hold SPACE to lift off",
            Handle.Leave when f.Panel.Cue.Mode!=PadMode.None=>f.Panel.Enabled?"X    Disable landing aid":"X    Enable landing aid",
            Handle.Leave=>"E    Leave pilot seat",
            _ when Ride.Gliding&&!Ride.Man.Parachute=>"No parachute",
            _ when Ride.Inside&&!f.Air.Landed&&bay.DoorClear=>"Move through the hatch to jump",
            _ when Ride.InTail=>"Clear the ramp",
            Handle.None when Ride.Inside&&bay.OpenDeck&&Ride.Man.Grounded&&
                Ride.Man.Foot.Z>1.92f&&Ride.Man.Foot.Z<Companionway.First&&
                Ride.Man.Forward.Z>.61f&&Shuttle?.Recovering!=true=>
                Abs(Ride.Man.Foot.X)+Ride.Man.Radius>Companionway.Lane?
                "Move to the centre aisle":"Walk up the steps to the pilot seat",
            _ when Ride.Inside&&!Ride.Pack=>"Face a seat to take a parachute",
            _ when Ride.Area==Region.Ground && f.Boardable && !f.High &&
                V.DistanceSquared(Ride.Feet,Helipad.Out(f.Frame,new V(0,0,Cabin.Toe)))<49=>"Walk up the rear ramp",
            _=>null
        };
    }

    void FieldStatus()
    {
        if(Ride==null)return;
        var f=Ride.Ferry;
        var place=Ride.Area;
        var use=Ride.Prompt();
        bool changed=!occupied||lastPlace!=place||lastTrip!=f.Phase||lastUse!=use||carried!=Ride.Pack;
        bool landed=Ride.Inside&&f.Air.Landed&&f.High;
        if(Time.unscaledTime<updateFlight&&!changed&&deckLock==landed)return;
        if(landed!=deckLock)redraw=0;
        deckLock=landed;
        occupied=true;
        lastTrip=f.Phase;
        lastUse=use;
        carried=Ride.Pack;
        lastPlace=place;
        updateFlight=Time.unscaledTime+.1f;
        int alt=(int)Round(Max(0,f.Ship.Altitude));
        transportHint=UseText();
        var mode=place switch
        {
            Region.Armour=>"BANEBLADE",
            Region.Ramp=>"RAMP", Region.Ground=>"SUNREACH", Region.Seat=>"PILOT",
            Region.Deck=>"F30", Region.Falling=>"DROP",Region.Canopy=>"DESCENT",
            _=>"VALKYRIE"
        };
        travelStatus=place switch
        {
            Region.Armour=>$"{Round(Ride.Friendly.Tank.SignedSpeed*3.6f):0} km/h",
            Region.Seat when landed=>"F30    ON DECK",
            Region.Seat when f.Air.Landed=>Embarkation(),
            Region.Seat=>$"{Round((f.Ship.Expert.Active?f.Air.Velocity.Length():f.Ship.Speed)*3.6f):0} km/h    {alt} m AGL",
            Region.Canopy or Region.Falling=>$"{Ceiling(Max(0,Ride.Feet.Y-Ride.Man.Floor)):0} m    {Abs(Ride.Man.Rise):0.0} m/s",
            Region.Ramp=>"VALKYRIE",
            Region.Cabin when Shuttle?.Return==Princeps.Sunreach.Backhaul.Boarding=>$"Returning   {Shuttle.Seated}/{Shuttle.Count+Shuttle.ToCollect}",
            Region.Cabin when Shuttle?.Return==Princeps.Sunreach.Backhaul.Disembarking=>"BASE    Disembark at rear",
            Region.Cabin when f.Phase==Voyage.Boarding||f.Manual&&f.Air.Landed&&!f.High=>Embarkation(),
            Region.Cabin when f.Phase==Voyage.Sealing=>"Closing ramp",
            Region.Cabin when landed=>f.Boardable?"F30    Disembark at rear":"F30    Opening ramp",
            Region.Cabin when Shuttle?.Pass==Princeps.Sunreach.PassPhase.Lower=>"DROP    Descending",
            Region.Cabin when Shuttle?.Pass==Princeps.Sunreach.PassPhase.Station=>
                Shuttle.AtDoor?"DROP    Keep left door clear":Shuttle.InAir!=null?"DROP    Jumper away":"DROP    Holding",
            Region.Cabin when Shuttle?.Pass==Princeps.Sunreach.PassPhase.Climb=>"F30    Returning to route",
            Region.Cabin=>f.ToCity?$"F30    {alt} m AGL":$"BASE    {alt} m AGL",
            _=>null
        };
        if(Ride.Inside&&f.Refitting)
            travelStatus=f.Air.Landed&&!f.High?"BASE    REPAIRING":f.Manual?"DAMAGED    RETURN TO BASE":f.ToCity?"DAMAGED    FINAL APPROACH":"DAMAGED    RETURNING";
        if(Ride.Pack&&!Ride.Controls)travelStatus=travelStatus==null?"PARACHUTE":travelStatus+"    /    PACK";
        if(string.IsNullOrEmpty(travelStatus))travelStatus=mode;
        Write(dispatch,travelStatus);
        Write(modeLabel,null);
        Write(context,null);
        if(Ride.Riding)
        {
            Write(title,"BANEBLADE");
            var t=Ride.Friendly.Tank;
            string gun=t.Weapon switch {2=>"BATTLE CANNON",3=>"DEMOLISHER",_=>"HEAVY BOLTER"};
            Write(firearm,t.ReadyIn>.08f?$"{gun}     {t.ReadyIn:0.0}s":$"{gun}     {t.Rounds}");
        }
        else if(Ride.Driving)
        {
            Write(title,f.Armour==Ferry.FullArmour?"VALKYRIE":$"VALKYRIE    {100*f.Armour/Ferry.FullArmour}%");
            var ship=f.Ship;
            Write(firearm,f.Refitting?"WEAPONS OFFLINE":$"{ship.Rounds}  GUN     {ship.Rockets}  PODS");
        }
        else if(inSeat)Write(title,"VINDICARE");
        inSeat=Ride.Controls;
    }

    void TravelGuide()
    {
        if(Ride.Riding)
        {
            Write(guideTitle,"BANEBLADE   /   DRIVER");
            Write(guideKeys,"W S     /     A D\nSPACE\nSHIFT\nMOUSE\nLMB     /     RMB\nWHEEL     /     R\nV\nE\nSHIFT+V");
            Write(guideValues,"Drive or turn\nBrake\nRoad gear\nTraverse gun\nFire or focus\nChange gun or reload\nSight or chase\nStop and dismount\nHand over to crew");
            return;
        }
        bool pilot=Ride.Driving;
        if(pilot && Ride.Ferry.Ship.Expert.Active)
        {
            Write(guideTitle,"VALKYRIE   /   EXPERT");
            Write(guideKeys,"S W     /     A D\nQ E     /     Z C\nSPACE     CTRL\nSHIFT\nMOUSE     /     F\nLMB     /     RMB\nR     /     X\nV\nU\nSHIFT+V");
            Write(guideValues,"Pitch up or down / Roll\nYaw / Level wings\nAccelerate or brake / VTOL\nHigh-G turn\nLook around / Centre view\nGun / Rockets\nReload / Landing aid\nCockpit or chase\nReturn to cabin\nReturn to command");
            return;
        }
        Write(guideTitle,pilot?"VALKYRIE   /   PILOT":Ride.Inside?"VALKYRIE   /   TROOP BAY":"SUNREACH   /   VINDICARE");
        if(pilot)
        {
            Write(guideKeys,"W A S D\nSPACE     CTRL\nSHIFT\nMOUSE\nLMB     /     RMB\nQ     /     R\nX\nV\nE\nSHIFT+V");
            Write(guideValues,"Fly and strafe\nClimb or descend\nBoost\nTurn and aim\nGun or focus\nRockets or reload\nToggle landing aid\nCockpit or chase\nReturn to cabin\nReturn to command");
        }
        else
        {
            Write(guideKeys,"W A S D     SHIFT\nCTRL     /     C\nSPACE\nZ     /     ALT\nLMB     /     RMB\nR     /     F\nWHEEL     /     1 2 3\nE\nV     /     F7\nSHIFT+V / ESC");
            Write(guideValues,"Move or sprint\nCrouch or slide   /   Toggle\nJump, climb or open chute\nDash or walk\nFire or aim\nReload or holster\nChange weapon\n"+(Ride.Inside?"Take pack, door or pilot seat":"Board vehicle or call Valkyrie")+"\nView or camera motion\nReturn to command");
        }
    }
}
