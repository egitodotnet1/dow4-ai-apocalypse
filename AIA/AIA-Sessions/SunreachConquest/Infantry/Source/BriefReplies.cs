using System;
using HarmonyLib;
using KingArt.Audio;
using KingArt.BattleLib.Entities.Control;
using KingArt.BattleLib.Messages.Public;
using UnityEngine;

namespace Princeps.Ground;

// WASD sends many movement orders. Space out spoken acknowledgements without
// changing the orders themselves or touching the squad's voices and alerts.
internal sealed class BriefReplies
{
    float next;
    internal int Spoken {get;private set;}
    internal int Skipped {get;private set;}
    internal void Enter(float now)=>next=now+6;
    internal bool Allow(int person,int controlled,GivenOrderType order,float now)
    {
        if(person!=controlled || controlled<0 ||
           order is not (GivenOrderType.Move or GivenOrderType.Stop))return true;
        if(now<next){Skipped++;return false;}
        Spoken++;
        next=now+16;
        return true;
    }
}

internal sealed partial class Control
{
    internal readonly BriefReplies replies=new();
    static bool listens,unavailableVoice;
    internal void EnterVoice()
    {
        replies.Enter(Time.unscaledTime);
        if(listens || unavailableVoice)return;
        var hook=new Harmony("aia.princeps.infantry.responses");
        try
        {
            var voice=AccessTools.Method(typeof(ShoutTriggerListener),nameof(ShoutTriggerListener.HandleGivenOrderAccepted));
            if(voice==null)throw new MissingMethodException("Order response");
            hook.Patch(voice,prefix:new HarmonyMethod(typeof(Control),nameof(ShouldAcknowledge)));
            listens=true;
        }
        catch(Exception error)
        {
            unavailableVoice=true;
            hook.UnpatchSelf();
            Record.Fault("order responses",error);
        }
    }
    static bool ShouldAcknowledge(RelayMessage<GivenOrderAcceptedMessage> __0)
    {
        var s=onFoot;
        if(s==null || unavailableVoice)return true;
        try
        {
            if(!s.Commanded || !s.Bound || s.Id!=s.EscortId || s.Id!=s.reserved ||
               s.Identity!=s.escortHandle || !s.SameWorld())return true;
            var order=__0.RelayedMessage;
            return s.replies.Allow(order.EntityId,s.Id,order.AcceptedOrderType,Time.unscaledTime);
        }
        catch(Exception error)
        {
            unavailableVoice=true;
            Record.Fault("response filter",error);
            return true;
        }
    }
}
