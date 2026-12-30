using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using UnityEngine;

namespace Princeps.Ground;

internal sealed partial class Control
{
    int rifleTarget=-1;
    string rifleMark;
    float rifleUntil=-1;
    internal string RifleMark=>Time.unscaledTime<rifleUntil?rifleMark:null;
    internal bool SeekingLane=>RifleMark=="REPOSITION";
    void MarkRifle(string word,float length)
    {
        rifleMark=word;
        rifleUntil=Time.unscaledTime+length;
    }

    void ReadRifle(int target,float distance,float range)
    {
        // A single range measurement on a legal click. Never track a position into fog.
        if(!float.IsFinite(distance) || distance<=0 || !Enemy(target))return;
        if(rifleTarget!=target || Time.unscaledTime-ConfirmedAt>.55f)
            MarkRifle($"{MathF.Round(distance):0} M",1.45f);
        rifleTarget=target;
        if(!Record.Inspect)return;
        var service=Battle.CombatSystem;
        if(!service.TryGetDamageModelId(target,out var damage))return;
        var members=WeaponIterationMode.IncludeMembers;
        bool los=service.HasLineOfSight(Id,target,range);
        bool near=service.IsMainWeaponInRangeOfTarget(Id,members,distance,false);
        var choice=service.HasAttackTargetInRangeAndLineOfSight(Id,members,damage,CombatInteractionType.Ranged,true);
        bool still=Battle.BehaviourSystem.IsStationaryAttackingInRanged(Id);
        Record.Event("sightLine",FormattableString.Invariant(
            $"actor={Id} target={target} member={member} distance={distance:0.00} unitRange={range:0.00} sight={los} weaponRange={near} check={choice} steady={still}"));
    }
}
