using System;
using KingArt.BattleLib;
using Princeps.Sunreach;
using KingArt.BattleLib.Public.Combat;
using Troop=KingArt.BattleLib.Entities.Unit;

namespace Princeps.Ground;

internal sealed partial class Control
{
    // While in reserve DW4 disables the health model. Record combat entirely
    // on deck, then reconcile it with the same native squad once it is active.
    bool AtHome(Detachment group,out Troop u)
    {
        u=null;
        if(group==null||!group.Cargo||!group.Unloading||group.Mark==null||
           !Local(group.Entity,out u)||u.Pointer.ToInt64()!=group.Instance||
           u.Identifier!=group.Label||u.BattleSlotId!=slot||
           !Battle.BattleParticipantSystem.HasHumanOperator(slot))return false;
        for(int j=0;j<u.MemberCount;j++)
            if(Array.IndexOf(group.Members,u.GetMemberEntityId(j))<0)return false;
        return true;
    }

    // Reclaim a returning formation on the first active tick, before waiting
    // for the per-member health readback. Protect only the intended squad.
    internal void CoverReturn(Detachment group)
    {
        if(!Commanded||reserved!=-1||Bound||Pending||!Mine()||!AtHome(group,out _))return;
        ReadOrders(group,"contact");
        ReservePlayer(group.Entity,group.Instance);
    }

    internal void ReadOrders(Detachment group,string phase)
    {
        var system=Battle.OrderSystem;
        int id=group.Entity;
        string order=system._entityIdToActiveOrderId.TryGetValue(id,out var key)
            ?system.GetType(key).ToString():"Idle";
        Record.Event("returnOrder",$"tick={battle.CurrentTick} phase={phase} id={id} ai={Commanded} held={reserved==id} active={order} queued={system.HasQueuedOrder(id)} gap={group.Gap:f2} last={group.Furthest:f2}");
    }

    // Once the native roster reflects every death, translate only surviving
    // injuries. DW4 exposes one health pool per squad. Never cross the next
    // lethal threshold or pick a healthy ID to absorb a missing member's hit.
    internal bool DressWounds(Detachment group,FieldCare.Return ledger,out float damage)
    {
        damage=0;
        if(ledger.Member<=0||ledger.Wounded==0)return true;
        if(!AtHome(group,out var u)||u.MemberCount!=group.Members.Length||
           !PresentMember(u,group,ledger.Member))return false;
        var system=Battle.CombatSystem;
        if(!system.TryGetDamageModelMemberId(ledger.Member,out var id)||
           !system.GetDamageModelIdForMemberId(id).Equals(u.DamageModelId)||
           system.IsMemberAttached(id)||system.IsMemberDead(id)||
           !system.TryGetDamageModel(u.DamageModelId,out var hp)||hp==null||!hp.Enabled)return false;
        float old=hp.CurrentHealth;
        float body=system.GetFullMemberHealth(id);
        float wanted=ledger.Shares*body;
        float budget=FieldCare.Budget(old,hp.MaxHealth,u.MemberCount,body,wanted,
            hp.GetFittingMemberCountForRelativeHealth);
        if(budget>0)
        {
            var cause=DamageCause.None;
            hp.ApplyDamageToMember(budget,hp.Armor,0,DamageFlags.InvulnerabilitySaveAsDamageReduction,
                ledger.Member,ref cause);
        }
        damage=old-hp.CurrentHealth;
        Record.Event("wounds",$"tick={battle.CurrentTick} squad={group.Entity} who={ledger.Member} affected={ledger.Wounded} members={u.MemberCount} request={wanted:f3} budget={budget:f3} loss={damage:f3} before={old:f3} after={hp.CurrentHealth:f3} fitting={hp.GetFittingMemberCountForCurrentHealth()}");
        return true;
    }

    static bool PresentMember(Troop u,Detachment group,int member)
    {
        if(Array.IndexOf(group.Members,member)<0)return false;
        for(int i=0;i<u.MemberCount;i++)
            if(u.GetMemberEntityId(i)==member)return true;
        return false;
    }

    // Only the event for a specific soldier on our own live ticket may
    // affect the corresponding native member. Never substitute another ID.
    internal bool MarkCasualty(Detachment group,int member)
    {
        if(member<=0||!AtHome(group,out var u))return false;
        var system=Battle.CombatSystem;
        if(!system.TryGetDamageModelMemberId(member,out var id)||
           !system.GetDamageModelIdForMemberId(id).Equals(u.DamageModelId)||
           system.IsMemberAttached(id)||system.IsMemberDead(id)||
           !system.TryGetDamageModel(u.DamageModelId,out var hp)||hp==null||!hp.Enabled)return false;
        if(!PresentMember(u,group,member))return false;
        int count=u.MemberCount;
        float before=hp.CurrentHealth,body=system.GetFullMemberHealth(id);
        if(!float.IsFinite(body)||body<=0||!float.IsFinite(before)||before<=0)return false;
        var cause=DamageCause.None;
        bool active=hp.Enabled;
        hp.ApplyDamageToMember(body,hp.Armor,0,DamageFlags.InvulnerabilitySaveAsDamageReduction,member,ref cause);
        Record.Event("casualty",$"tick={battle.CurrentTick} squad={group.Entity} member={member} count={count} hp={before:f2} share={body:f2} active={active} immediate={hp.CurrentHealth:f2} fitting={hp.GetFittingMemberCountForCurrentHealth()}");
        return true;
    }

    // Confirm a new roster against a specific set of reported losses. A still
    // pending native event or a different casualty is never considered a match.
    internal bool ReadSurvivors(Detachment group,int fallen)
    {
        if(fallen==0||!AtHome(group,out var u)||
           !Battle.CombatSystem.TryGetDamageModel(u.DamageModelId,out var hp)||hp==null)return false;
        int active=(1<<group.Members.Length)-1;
        if((fallen&~active)!=0)return false;
        int seen=0;
        for(int i=0;i<u.MemberCount;i++)
        {
            int k=Array.IndexOf(group.Members,u.GetMemberEntityId(i));
            if(k<0||(seen&(1<<k))!=0)return false;
            seen|=1<<k;
        }
        if(battle.CurrentTick>=group.NextAudit)
        {
            int marked=0;
            for(int k=0;k<group.Members.Length;k++)
                if(Battle.CombatSystem.TryGetDamageModelMemberId(group.Members[k],out var id)&&Battle.CombatSystem.IsMemberDead(id))
                    marked|=1<<k;
            Record.Event("ticketHealth",$"tick={battle.CurrentTick} unit={u.MemberCount} roster={seen} marked={marked} models={hp.MemberCount} target={hp.GetFittingMemberCountForCurrentHealth()} enabled={hp.Enabled} hp={hp.CurrentHealth:f2}");
            group.NextAudit=battle.CurrentTick+12;
        }
        if(!float.IsFinite(hp.CurrentHealth)||(active^fallen)!=seen||u.MemberCount<1||hp.CurrentHealth<=0||hp.CurrentHealth>=group.LastHealth)
            return false;
        Record.Event("survivors",$"tick={battle.CurrentTick} squad={group.Entity} alive={seen} count={u.MemberCount} hp={hp.CurrentHealth:f2}");
        return true;
    }

    internal static void AcceptSurvivors(Detachment group,int fallen)
    {
        var numbers=group.Members;
        var feet=group.Positions;
        int n=0;
        for(int j=0;j<numbers.Length;j++)
        {
            if((fallen&(1<<j))!=0)continue;
            numbers[n]=numbers[j];
            feet[n]=feet[j];
            n++;
        }
        Array.Resize(ref group.Members,n);
        Array.Resize(ref group.Positions,n);
    }
}
