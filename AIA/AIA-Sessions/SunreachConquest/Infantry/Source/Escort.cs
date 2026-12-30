using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Messages.Public;
using KingArt.GameLib;
using Princeps.Field;
using UnityEngine;
using Vectrics;
using V=System.Numerics.Vector3;
using Troop=KingArt.BattleLib.Entities.Unit;

namespace Princeps.Ground;

// A detail is a separate, damageable soldier. No member of the host unit is
// removed, refitted, given rifle damage, or counted as the player's body.
internal sealed partial class Control
{
    internal const string Sniper="unit_am_assassin";
    readonly HashSet<int> priorSoldiers=new();
    internal int HostId {get;private set;}=-1;
    internal int EscortId {get;private set;}=-1;
    internal int NoticedId {get;private set;}=-1;
    internal string Notice {get;private set;}="idle";
    internal float EntryDistance {get;private set;}
    internal bool Fallen {get;private set;}
    internal bool Withdrew {get;private set;}
    internal float VitalFraction {get;private set;}=1;
    internal string HostName {get;private set;}
    long hostHandle,escortHandle;
    int startTick=-1,lastMessage=-1;
    V insertion;
    bool requestedBody,squadReselected,issuedSelection;
    float expires,restoreAt,delayReturn;
    bool SameWorld()=>game.IsBattleRunning && !game.IsMultiplayerGame && battle!=null &&
        Battle.Instance?.Pointer==battle.Pointer && slot==game.LocalPlayerBattleSlotId &&
        Battle.BattleParticipantSystem.HasHumanOperator(slot);
    internal bool HostAlive()=>Local(HostId,out var s) && s.Pointer.ToInt64()==hostHandle;
    bool MyBody(out Troop body)
    {
        body=null;
        return EscortId>=0 && SameWorld() && Local(EscortId,out body) &&
            body.Pointer.ToInt64()==escortHandle && body.Identifier==Sniper && body.MemberCount==1;
    }

    internal bool Deploy(World world,float fraction)
    {
        if(requestedBody || !SameWorld() || !world.Owned(game))return false;
        int selected=selection.MainSelection;
        if(!Selected(selected) || !Local(selected,out var host) || host.HasVehicleMember() || !Selectable(selected))
        {
            Notice="Select one friendly infantry squad";
            return false;
        }
        HostId=selected;
        HostName=Title(host.Identifier);
        hostHandle=host.Pointer.ToInt64();
        var anchor=WorldPos(host.Position).N();
        if(!ChoosePatch(world,anchor,host.UnitRadius,out insertion))
        {
            Notice="Move the squad into open terrain";
            return false;
        }
        list.Clear();
        battle._unitSystem.GetBattleSlotUnitsEntityIds(slot,list);
        for(int i=0;i<list.Count;i++)priorSoldiers.Add(list[i]);
        if(!HostAlive() || !Selected(HostId) || !float.IsFinite(fraction) || fraction<=0 || fraction>1)return false;
        var route=world.Spawn.N()-world.Home.N();
        float yaw=MathF.Atan2(route.X,route.Z);
        if(!float.IsFinite(yaw))return false;
        Notice="deploying";
        expires=Time.unscaledTime+7;
        startTick=battle.CurrentTick;
        requestedBody=true;
        game.SpawnUnit(Sniper,slot,-1,Plane(insertion.U()),yaw,.55f,EntitySpawnedSource.Scripting,fraction);
        return true;
    }

    static bool ChoosePatch(World world,V anchor,float radius,out V patch)
    {
        patch=default;
        var toward=world.Home.N()-anchor;
        float heading=MathF.Atan2(toward.X,toward.Z);
        if(!float.IsFinite(heading+radius+anchor.LengthSquared()))return false;
        float first=Math.Clamp(radius+.92f,2.35f,4.25f);
        for(int band=0;band<3;band++)
        for(int i=0;i<16;i++)
        {
            float a=heading+.59f+(i%2==0?i/2:-(i+1)/2)*(MathF.PI/8);
            V step=new(MathF.Sin(a),0,MathF.Cos(a));
            var p=anchor+step*(first+.86f*band);
            if(!world.Ground(p,out p.Y) || !float.IsFinite(p.Y) || Math.Abs(anchor.Y-p.Y)>.88f)continue;
            bool clear=true;
            foreach(var d in new[]{V.UnitX,-V.UnitX,V.UnitZ,-V.UnitZ})
            {
                if(!world.Ground(p+d*.58f,out float level) || !float.IsFinite(level) ||
                    Math.Abs(level-p.Y)>.43f || world.Reach(p+V.UnitY,d,.57f,.21f)<.55f)
                {clear=false;break;}
            }
            if(clear){patch=p;return true;}
        }
        return false;
    }

    void ObserveCreation()
    {
        if(!requestedBody || EscortId>=0 || !SameWorld())return;
        if(NoticedId<0 && battle.CurrentTick>=startTick && Battle.MessageLog!=null)
        {
            var batch=Battle.MessageLog.ReceiveAsList<EntitySpawnedMessage>();
            int count=batch?.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<EntitySpawnedMessage>>()?.Count??0;
            for(int i=0;i<count;i++)
            {
                var m=batch[i];
                if(m.BattleSlotId!=slot || m.SpawnSource!=EntitySpawnedSource.Scripting ||
                   m.EntityIdentifier!=Sniper || priorSoldiers.Contains(m.EntityId) || m.EntityId==HostId)continue;
                if(NoticedId>=0 && NoticedId!=m.EntityId)throw new InvalidOperationException("Ambiguous escort event");
                NoticedId=m.EntityId;
                Notice="unit arrived";
            }
        }
        if(NoticedId<0 || !Local(NoticedId,out var u) || u.Identifier!=Sniper || u.MemberCount!=1)return;
        EntryDistance=V.Distance(WorldPos(u.Position).N(),insertion);
        if(!float.IsFinite(EntryDistance) || EntryDistance>6)return;
        escortHandle=u.Pointer.ToInt64();
        EscortId=u.EntityId;
        Notice="joining";
    }

    internal bool JoinEscort(Wardrobe rack)
    {
        if(!requestedBody || !SameWorld())throw new InvalidOperationException("Match lost during insertion");
        if(Time.unscaledTime>=expires)throw new InvalidOperationException("No acknowledgement of escort "+Notice);
        ObserveCreation();
        if(!HostAlive())throw new InvalidOperationException("Squad lost during insertion");
        if(!issuedSelection && selection.MainSelection!=HostId && selection.MainSelection!=EscortId)
            throw new InvalidOperationException("Selected squad changed during insertion");
        if(EscortId<0)return false;
        if(!MyBody(out _))throw new InvalidOperationException("Escort lost during insertion");
        if(!issuedSelection)
        {
            if(!Request(EscortId))throw new InvalidOperationException("Cannot request escort selection");
            issuedSelection=true;
        }
        if(!ReadyToBind())return false;
        if(!Bind(rack) || Id!=EscortId || Identity!=escortHandle || !Suited || !PrepareExitus())
            throw new InvalidOperationException("Could not equip the Vindicare");
        Notice="deployed";
        return true;
    }

    bool reportedCue;
    internal void NoticeFire()
    {
        // This notification only drives the incoming-fire bearing. Live HP,
        // selection, ownership and death are checked separately every time.
        int tick=battle.CurrentTick;
        if(lastMessage==tick)return;
        lastMessage=tick;
        try
        {
            var log=Battle.MessageLog;
            if(log==null)return;
            int phase=log.CurrentPhase;
            var batch=log.ReceiveAsList<DamageReceivedMessage>();
            var view=batch?.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<DamageReceivedMessage>>();
            int count=view?.Count??0;
            for(int i=0;i<count;i++)
            {
                if(tick!=battle.CurrentTick || phase!=log.CurrentPhase || view.Count!=count)return;
                var hit=batch[i];
                if(hit.ReceiverEntityId!=Id && hit.ReceiverEntityId!=member)continue;
                int from=hit.AttackerEntityId,to=hit.ReceiverEntityId;
                float amount=hit.Damage;
                if(tick!=battle.CurrentTick || phase!=log.CurrentPhase || view.Count!=count)return;
                Attribute(from,to,amount,tick);
            }
        }
        catch(Exception error) when(Record.ListRead(error))
        {
            // The producer can retire its batch even between Count and the indexer.
            if(!reportedCue)Record.Changed("incoming fire",error);
            reportedCue=true;
        }
    }
    internal void RecheckEscort()
    {
        // Refresh and CheckArmy cache their next poll before all reads complete.
        // Force fresh selection, health and planner checks after a failed read.
        checkAt=nextSurvey=0;
    }
    internal bool CheckEscort()
    {
        if(!SameWorld() || !Bound || Id!=EscortId || Identity!=escortHandle || !CheckArmy())return false;
        if(!MyBody(out _))
        {
            Fallen=true;
            Notice="fallen";
            return false;
        }
        NoticeFire();
        return Refresh();
    }
    internal void Recall()
    {
        if(!requestedBody || !SameWorld())return;
        restoreAt=Time.unscaledTime;
        delayReturn=restoreAt+.4f;
        GiveBack();
        if(EscortId<0)ObserveCreation();
        if(EscortId<0)return;
        bool live=MyBody(out _);
        if(live)
        {
            float hp=ReadHealth(EscortId,out float maximum);
            if(maximum>0 && hp>0 && float.IsFinite(maximum+hp))
                VitalFraction=Math.Clamp(hp/maximum,.000001f,1);
        }
        else Fallen=true;
        Unbind();
        Withdraw();
    }
    void Withdraw()
    {
        if(Withdrew || Fallen || !MyBody(out _))return;
        // This is always the scripting event's unique, freshly created unit.
        // Never remove a previously recruited soldier, even on selection loss.
        if(EscortId!=NoticedId || EscortId==HostId || priorSoldiers.Contains(EscortId))
            throw new InvalidOperationException("Escort identity lost");
        Withdrew=true;
        Notice="recalling";
        game.RemoveUnit(EscortId);
    }

    internal bool Returned()
    {
        if(!requestedBody || !SameWorld())return true;
        if(EscortId<0)
        {
            ObserveCreation();
            if(EscortId<0)return Time.unscaledTime>expires;
        }
        Withdraw();
        float now=Time.unscaledTime;
        bool alive=MyBody(out _);
        if(!squadReselected && now>=restoreAt)
        {
            int main=selection.MainSelection;
            if(HostAlive() && Selectable(HostId) && (main==EscortId || main<0) && !Selected(HostId))
            {
                selection.SelectEntity(HostId,true);
                restoreAt=now+.2f;
            }
            else squadReselected=true;
        }
        if(alive || now<delayReturn)return false;
        Notice=Fallen?"fallen":"returned";
        return squadReselected || now>delayReturn+1;
    }
}
