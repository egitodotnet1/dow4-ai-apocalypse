using System;
using KingArt.BattleLib;
using Princeps.Field;
using UnityEngine;

namespace Princeps.Ground;

internal sealed partial class Control
{
    // Index is only a cache. Kills and upgrades can swap slots while preserving a member ID.
    internal int SoldierId=>Bound?member:-1;
    int rank;
    bool changedSoldier;
    const string plasmaKit="unit_am_guardsmen_specialweapons";
    float seekSpecialist,checkSpecialist;
    internal bool InFormation=>bound && !Mounted && !Pending && !entering && unit.MemberCount>1;

    int LocateSoldier()
    {
        if(rank>=0 && rank<unit.MemberCount && unit.GetMemberEntityId(rank)==member) return rank;
        for(int i=0;i<unit.MemberCount;i++)
            if(unit.GetMemberEntityId(i)==member) return rank=i;
        return -1;
    }
    string ModelAt(int number)
    {
        if(number<0 || number>=unit.MemberCount) return "";
        int key=unit.GetMemberEntityId(number);
        return key>=0 && Battle.UnitSystem.TryGetUnitMemberIdentifier(key,out string name)?name??"":"";
    }
    static bool PlasmaModel(string name)=>name.Contains("plasma",StringComparison.OrdinalIgnoreCase);
    internal string CarriedKit()
    {
        if(!Suited || Mounted) return null;
        if(Identifier is not ("unit_am_kasrkin" or plasmaKit or "unit_imp_guardsman_plasmagun-max")) return null;
        string template=ModelAt(LocateSoldier());
        if(PlasmaModel(template)) return plasmaKit;
        if(Identifier==plasmaKit || Identifier=="unit_imp_guardsman_plasmagun-max")
            return string.IsNullOrEmpty(template)?null:"unit_am_guardsmen";
        // Some upgrades replace a weapon on the existing template. Inspect the actual visible weapon too.
        if(ActualPlasma(member)) return plasmaKit;
        return null;
    }
    bool ActualPlasma(int entity)
    {
        if(entity<0) return false;
        var scene=Battle.PuppetSystem?.TryCast<Assets.Code.Gameplay.RunAndGunSystem>();
        if(scene==null || !scene._entityIdToVisualPuppet.TryGetValue(entity,out var model) || model==null ||
           model.UnitEntityId!=Id || model.EntityId!=entity || model._weaponContainer==null) return false;
        var weapon=model._weaponContainer.WeaponId;
        return (int)weapon>=0 && Battle.CombatSystem.TryGetWeaponIdentifier(weapon,out string name) && !string.IsNullOrEmpty(name) && PlasmaModel(name);
    }
    bool FollowSoldier(int number,string reason)
    {
        if(number<0 || number>=unit.MemberCount || !Battle.UnitSystem.TryGetMemberPosition(Id,number,out _)) return false;
        int key=unit.GetMemberEntityId(number);
        if(key<0) return false;
        int last=member;
        if(last!=key)
        {
            Reveal();
            member=key;
            if(hasSuit) Conceal();
            changedSoldier=true;
        }
        rank=number;
        Record.Event("squadmate",$"unit={Id} old={last} now={member} slot={rank+1}/{unit.MemberCount} model={ModelAt(rank)} source={reason}");
        return true;
    }
    internal void CycleMember()
    {
        if(!InFormation || !Valid()) { if(Bound && !Mounted) Tell("No other soldier available",1.35f);return; }
        seekSpecialist=0;
        int middle=LocateSoldier();
        for(int skip=1;skip<unit.MemberCount;skip++)
        {
            int number=(Math.Max(middle,0)+skip)%unit.MemberCount;
            if(!FollowSoldier(number,"J")) continue;
            Tell(Title(Identifier)+"    "+(number+1)+" / "+unit.MemberCount,1.4f);
            return;
        }
        Tell("Waiting for the formation",1);
    }
    internal void FindSpecialist()
    {
        if(!bound || Mounted || entering || Identifier!="unit_am_kasrkin" || !Valid()) return;
        seekSpecialist=Time.time+5;
        checkSpecialist=0;
        CheckSquad(true);
    }
    void CheckSquad(bool observe=false)
    {
        if(seekSpecialist<=0 || Time.time<checkSpecialist || Mounted || entering || Pending) return;
        if(seekSpecialist<Time.time)
        {
            Record.Event("specialist","No active plasma carrier observed on "+Id);
            seekSpecialist=0;
            Tell("Squad upgrade installed    Waiting for a plasma carrier",2.4f);
            return;
        }
        checkSpecialist=Time.time+.25f;
        int candidate=-1;
        for(int i=0;i<Math.Min(unit.MemberCount,64);i++)
        {
            var model=ModelAt(i);
            int key=unit.GetMemberEntityId(i);
            bool gun=ActualPlasma(key);
            if(observe && Record.Inspect) Record.Event("squadKit",$"unit={Id} index={i} member={key} model={model} plasma={gun}");
            if(candidate<0 && (gun || PlasmaModel(model))) candidate=i;
        }
        if(candidate<0 || !FollowSoldier(candidate,"plasma")) return;
        changedSoldier=true;
        seekSpecialist=0;
        Tell("Plasma    "+(rank+1)+" / "+unit.MemberCount,2);
    }
    internal bool ChangedMember()
    {
        bool changed=changedSoldier;
        changedSoldier=false;
        return changed;
    }
}

internal sealed partial class Session
{
    void RefitSoldier()
    {
        if(control?.Bound!=true || control.Mounted || !control.ChangedMember()) return;
        player.Interrupt();
        if(control.Suited)
        {
            var body=rack.Armed(control.Identifier,control.CarriedKit());
            if(actor!=body) { actor.Root.SetActive(false);actor=body; }
            player.Arm(body.Body.Source.WeaponType);
        }
        MatchSling();
        player.Attach(control.Foot().N(),true,control.LocalRifle?.28f:0);
        if(!control.LocalRifle) control.PlaceCamera(player);
        fireLatch=true;
        Record.Event("refit",$"entity={control.Id} kit={player.Gun} location={control.Foot()}");
    }
}
