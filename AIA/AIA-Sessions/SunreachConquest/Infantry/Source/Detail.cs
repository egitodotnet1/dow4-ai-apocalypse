using System;
using Princeps.Field;
using UnityEngine;

namespace Princeps.Ground;

internal sealed partial class Session
{
    const Button detailButtons=Button.Forward|Button.Back|Button.Left|Button.Right|Button.Sprint|
        Button.Crouch|Button.ToggleCrouch|Button.Jump|Button.Walk|Button.Fire|Button.Aim|Button.Draw|
        Button.Reload|Button.Dash|Button.Switch|Button.Escape|Button.Support|Button.Motion|Button.Shot|
        Button.Issued|Button.Recovered|Button.Strike|Button.Detail|Button.Guide|Button.Narrower|Button.Wider|Button.Faster|Button.Slower;
    Control returning;
    bool awaitingBody;
    float savedHealth=1;
    readonly string originFolder;
    int cartridges=-1,pistolRounds=-1;
    internal string Handback {get;private set;}="initial";
    internal string Insertion {get;private set;}="idle";
    internal int LastBody {get;private set;}=-1;
    internal int LastHost {get;private set;}=-1;
    static Pad InfantryOnly(Pad pad)=>new(pad.Pressed & detailButtons,pad.Held & detailButtons,
        pad.LookX,pad.LookY,pad.Wheel);

    enum EscortFrame { Active, Deferred, Lost, End }
    int deferred;
    float retryUntil;
    bool reportedFrame;

    EscortFrame InspectDetail(float now)
    {
        // Only sample battle state here. Never retry input, a shot, a spawn,
        // or an order. An explicitly invalid identity is an immediate exit.
        try
        {
            if(!control.CheckEscort())return EscortFrame.Lost;
            if(now>=poll || deferred>0)
            {
                if(!world.Owned(game) || !lease.Camera || Camera.main!=lease.Camera)return EscortFrame.End;
                poll=now+.5f;
            }
            deferred=0;
            return EscortFrame.Active;
        }
        catch(Exception error) when(Record.ListRead(error))
        {
            if(deferred==0)retryUntil=now+.12f;
            if(deferred>=2 || now>=retryUntil)
            {
                Record.Fault("battle state unavailable",error);
                return EscortFrame.Lost;
            }
            if(!reportedFrame)Record.Changed("escort",error);
            reportedFrame=true;
            deferred++;
            control.RecheckEscort();
            return EscortFrame.Deferred;
        }
    }

    void StartDetail()
    {
        if(awaitingBody || returning!=null || control!=null)return;
        deferred=0;
        control=new Control(game,folder);
        awaitingBody=true;
        if(!control.Deploy(world,savedHealth))
        {
            Insertion=control.Notice;
            Leave("unavailable");
            return;
        }
        LastHost=control.HostId;
        Insertion="requested";
    }

    void EnterDetail()
    {
        try
        {
            if(!control.JoinEscort(rack))return;
            var camera=Camera.main;
            if(!camera || !camera.enabled || !world.Owned(game))
                throw new InvalidOperationException("Return to RTS camera");
            lease=new Lease(camera,owned.Gear,ownCursor);
            awaitingBody=false;
            LastBody=control.Id;
            Handback="active";
            Assume();
            if(!control.Suited || actor==null || player.Gun!=Weapon.Sniper)
                throw new InvalidOperationException("Missing Exitus view");
            pilots.Clear();
            soldierSlots.Clear();
            if(cartridges>=0)player.SlingDraw(Weapon.Sniper,cartridges);
            actor.WearOrigin(owned,originFolder);
            player.CarryExitus(pistolRounds);
            control.TakeArmy();
            if(!control.Commanded)throw new InvalidOperationException("Guard Very Hard unavailable");
            control.EnterVoice();
            control.Tell("Attached to "+control.HostName+"     H   Controls",3.2f);
            Insertion="active";
            actor.Show(player,false);
            if(audioRoot)audioRoot.SetActive(true);
            fireLatch=true;
            primed=2;
        }
        catch(Exception ex)
        {
            Insertion=control?.Notice??"aborted";
            Record.Fault("entry",ex);
            Leave("aborted");
        }
    }

    void RetireDetail()
    {
        var active=control;
        awaitingBody=false;
        if(active==null)return;
        bool wasPlaying=active.Bound && active.Id==active.EscortId;
        if(wasPlaying && player!=null)
        {
            cartridges=player.RifleRounds;
            pistolRounds=player.PistolRounds;
        }
        returning=active;
        control=null;
        try
        {
            active.Recall();
            if(wasPlaying)
            {
                savedHealth=active.VitalFraction;
                if(active.Fallen){Handback="death";cartridges=pistolRounds=-1;savedHealth=1;}
            }
        }
        catch(Exception ex){Record.Fault("withdrawal",ex);}
        finally
        {
            try { active.Dispose(); }
            catch(Exception ex) { Record.Fault("dismount",ex); }
        }
    }
    bool Clearing()
    {
        if(returning==null)return false;
        if(!returning.Returned())return true;
        returning=null;
        return false;
    }
}
