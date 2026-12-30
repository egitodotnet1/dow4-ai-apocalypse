using System;
using System.Collections.Generic;
using Princeps.Field;
using UnityEngine;
using UnityEngine.InputSystem;
using Keys=Princeps.Field.Input;

namespace Princeps.Ground;

internal sealed partial class Session
{
    Runner field => null;
    Wardrobe rack;
    Control control;
    string fitting="unit_am_assassin";
    readonly Sling sling=new();
    string picked=>sling.Source;
    // A single squad can have a sergeant, a specialist and ordinary soldiers.
    // Key the spare to an actual member of this unit, even after J or an RTS turn.
    readonly Dictionary<(long unit,int id,int member),Sling> soldierSlots=new();
    Sling issued;
    Sling ActiveSling=>player==@field?sling:control?.Suited==true && !control.Mounted?issued:null;
    void MatchSling()
    {
        issued=null;
        if(!control.Suited || control.Mounted || !Sling.Supported(player.Gun) || control.SoldierId<0)return;
        var key=(control.Identity,control.Id,control.SoldierId);
        if(!soldierSlots.TryGetValue(key,out var bag) || !bag.Resume(player))
        {
            // A native upgrade or carrier change supersedes the old magazine.
            bag=new Sling();
            bag.Issue(player);
            soldierSlots[key]=bag;
        }
        issued=bag;
        if(!bag.Loaded)return;
        if(bag.InHand)actor=rack.Armed(control.Identifier,bag.Source);
        Record.Event("rearm",$"unit={control.Id} member={control.SoldierId} gun={player.Gun} rounds={player.Rounds} slot={(bag.InHand?2:1)}");
    }
    void FitPickup(string item)
    {
        var replacement=rack.Take(item);
        var kit=control.Identifier;
        var next=rack.Armed(kit,item);
        if(!control.Suited || control.SoldierId<0 || next.Body.Source.WeaponType!=player.Gun)return;
        var bag=issued??new Sling();
        if(!bag.TakeMatching(player,item,replacement.Body.Source.WeaponType))return;
        soldierSlots[(control.Identity,control.Id,control.SoldierId)]=issued=bag;
        actor.Root.SetActive(false);
        actor=next;
        control.Tell("Recovered "+player.Gun+"     1   Issued     2   Recovered",2.3f);
        Record.Event("fieldPickup",$"unit={control.Id} member={control.SoldierId} donor={salvage.Original} source={item} gun={player.Gun} rounds={player.Rounds}");
    }
    void TakeSlot(int slot)
    {
        var current=ActiveSling;
        if(slot==0 || current==null || browsing || player.Climbing || player.Dodging)return;
        if(!current.Loaded)
        {
            if(slot==2)control?.Tell("G   Recover a fallen ally's weapon first",1.4f);
            return;
        }
        bool local=player==field;
        if(!local && !current.Matches(player.Gun))return;
        var stock=local?fitting:control.Identifier;
        string alternate=slot==1?(local?null:control.CarriedKit()):current.Spare;
        var next=rack.Armed(stock,alternate);
        if(!local && next.Body.Source.WeaponType!=player.Gun)return;
        if(!current.Choose(player,slot))return;
        actor.Root.SetActive(false);
        actor=next;
        heldTrigger=false;
        fireLatch=true;
        control?.Tell((slot==1?"1   Issued":"2   Recovered")+"     "+player.Gun,1.12f);
        Record.Event(local?"sling":"fieldSlot",$"slot={slot} source={alternate??stock} gun={player.Gun} rounds={player.Rounds} capacity={player.Magazine} actor={(local?"local":control.Id.ToString())}");
    }
    bool heldTrigger;
    Recovery salvage;
    bool rangeOn=false,detailMode=true;
    GameObject audioRoot;
    readonly Dictionary<int,(long identity,Runner player)> pilots=new();
    bool Present=>control==null || !control.Pending && (!control.Bound || control.Suited && !control.Mounted);

    void TakePlayer(bool readSelection)
    {
        if(actor.Root) actor.Root.SetActive(false);
        muster=-1;
        ClearJoin();
        try
        {
            control=new Control(game,folder);

            if(readSelection && control.Bind(rack))
            {
                Assume();
                return;
            }
            if(readSelection && control.Pick(false,field.Foot))return;
        }
        catch(Exception error)
        {
            Record.Fault("optional unit link",error);
            control?.Dispose();control=null;
        }
        field.InheritView(player);
        player=field;
        actor=rack.Armed(fitting,picked);
        training?.Targets(rangeOn);
        if(sling.Loaded)control?.Tell("1   Issued     2   Recovered",2.5f);
    }

    void Assume()
    {
        ClearJoin();
        if(control.Identifier=="unit_am_kasrkin" && Recovery.Installed(control.Id)) control.FindSpecialist();
        var body=control.Suited?rack.Armed(control.Identifier,control.CarriedKit()):null;
        control.ChangedMember();
        if(actor.Root) actor.Root.SetActive(false);
        float yaw=player.Heading;
        var old=player;
        old.Interrupt();
        int id=control.Id;
        long key=control.Identity;
        if(!pilots.TryGetValue(id,out var cached) || cached.identity!=key)
        {
            player=new Runner(world,world.Spawn.N(),yaw);
            pilots[id]=(key,player);
        }
        else player=cached.player;
        player.InheritView(old);
        FitPair();
        fitAt=0;boltTries=0;heldTrigger=false;
        FitBolt();
        player.Fit(control.Gear.Frame);
        player.Arm(body==null?control.Gear.Arm:body.Body.Source.WeaponType);
        player.Attach(control.Foot().N(),true,control.LocalRifle?.28f:0);
        if(body!=null) actor=body;
        MatchSling();
        training?.Targets(false);
        if(control.Mounted || !control.LocalRifle) control.PlaceCamera(player);
        fireLatch=true;
    }

    bool Handover(Pad input)
    {
        browsing=false;
        try
        {
            if(control!=null)
            {
                if(!control.CheckArmy())throw new InvalidOperationException("Army changed hands");
                if(control.Pending)
                {
                    if(!control.ReadyToBind()) return false;
                    if(!control.Bind(rack)) throw new InvalidOperationException("Cannot link this unit");
                    Assume();
                }
                if(!control.Refresh())
                {
                    Leave("lost unit or changed selection");wait=Time.unscaledTime+.36f;return false;
                }
                if(control.Pending) return false;
                if(!browsing && input.Tap(Button.Detail)) detailMode=!detailMode;
                control.Detail(player,detailMode);
                control.FollowArmy(player,!browsing && input.Tap(Button.Support));
                if(browsing)
                {
                    muster=-1;
                    return true;
                }
                if(control.Departing) return true;
            }
            return control?.Bound==true;
        }
        catch(Exception ex)
        {
            Record.Fault("unit change",ex);
            Leave("unit change canceled");wait=Time.unscaledTime+.36f;return false;
        }
    }
    bool AdvancePilot(Keys keys,float seconds,Pad input)
    {
        bool ramp=control?.Departing==true;
        if(salvage!=null && !ramp)
        {
            try
            {
                string item=salvage.Tick(player,control,!browsing && (input.Tap(Button.Recover)),
                    !browsing && (input.IsDown(Button.Recover)),seconds);
                if(item!=null)
                {
                    if(control.Bound)
                    {
                        if(salvage.Original>=0)FitPickup(item);
                        else
                        {
                            control.FindSpecialist();
                            RefitSoldier();
                        }
                    }
                    else
                    {
                        var next=rack.Armed(fitting,item);
                        if(!Sling.Supported(next.Body.Source.WeaponType))return true;
                        sling.Collect(player,item,next.Body.Source.WeaponType);
                        actor.Root.SetActive(false);
                        actor=next;
                        control.Tell("Recovered "+player.Gun+"     1   Issued     2   Recovered     Wheel   Swap",3);
                        Record.Event("sling",$"slot=2 source={picked} gun={player.Gun} rounds={player.Rounds} capacity={player.Magazine} actor=local");
                    }
                    fireLatch=true;
                    keys=keys with{Shoot=false};
                }
            }
            catch(Exception e)
            {
                Record.Fault("weapon recovery",e);
                salvage.Show(false);salvage=null;
            }
        }
        try
        {
            bool native=control?.Bound==true;
            bool ride=native && control.Mounted;
            bool ordinary=native && !control.LocalRifle;
            var cabinInput=keys;
            if(native)
            {
                bool smooth=!ride && (control.LocalRifle || control.PairedKit);
                player.Attach(control.Foot().N(),false,smooth?.33f:0);
                if(smooth) control.AnchorVelocity(player);
                if(ride) keys=keys with{Low=false,Jump=false,Sprint=false,Dash=false,JumpHeld=false};
            }
            if(ramp)
            {
                if(native)control.Pace(player,default);
                player.Advance(seconds,new Keys(Yaw:keys.Yaw,Pitch:keys.Pitch,Mode:keys.Mode));
                if(ordinary) control.PlaceCamera(player);
                heldTrigger=false;
                fireLatch=true;
                return true;
            }
            bool click=keys.Shoot;
            bool samePress=heldTrigger && click;
            heldTrigger=click;
            bool pairReady=native && !ride && control.PairedKit;
            if(ordinary || ride) keys=keys with{Shoot=false,Draw=pairReady && keys.Draw,Reload=false};
            if(ride) player.Advance(seconds,control.InBay?default:keys with{Side=0,Ahead=0});
            else player.Advance(seconds,keys);
            if(!native) return true;
            control.Pace(player,keys);
            if(!ride && issued!=null && control.Suited)issued.Remember(player);
            if(ordinary || ride) control.PlaceCamera(player);
            if(ride && control.InBay)
            {
                if(control.HoldActive) WalkHold(cabinInput,seconds);
                else HideHold();
                heldTrigger=false;
                return true;
            }
            bool strike=player.OriginKit?player.EdgeContact:
                !browsing && (input.Tap(Button.Strike)) && !ride;
            bool wants=ride || ordinary ? click || (!fireLatch && input.IsDown(Button.Fire) && control.Vehicle)
                                        : player.Release.HasValue;
            if(pairReady && (wants || strike) && !player.Climbing)
            {
                bool blade=strike || !keys.Aim;
                if(pair.Ready(player,blade))
                {
                    bool ordered=control.Fire(player,world,blade);
                    try { sound?.PairedAction(blade); }
                    catch(Exception e) { Record.Fault("assault sound",e);sound=null; }
                    Record.Event("paired",$"unit={control.Id} blade={blade} ordered={ordered} shoulder={player.View.Shoulder}");
                    if(ordered) return true;
                }
                wants=strike=false;
            }
            if((wants || strike) && !player.Climbing)
            {
                bool burst=!strike && !ride && !ordinary && player.Automatic;
                bool moving=burst && (keys.Ahead!=0 || keys.Side!=0);
                if(control.Fire(player,world,strike,burst && samePress,moving)) return true;
            }
            control.Drive(player,world,keys.Side,keys.Ahead,keys.Sprint);
            return true;
        }
        catch(Exception ex)
        {
            Record.Fault("native gameplay",ex);
            Leave("unit handoff");wait=Time.unscaledTime+.36f;return false;
        }
    }
}
