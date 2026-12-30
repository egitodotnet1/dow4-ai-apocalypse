using KingArt.BattleLib;
using UnityEngine;
using Princeps.Field;
namespace Princeps.Ground;

internal sealed partial class Control
{
    // Call on the selected unit before hiding anything. A rank is never an identity.
    internal bool ReadGuard(long generation,out GuardKey key,out Transform selected,out string memberType)
    {
        key=default;selected=null;memberType=null;
        if(!Bound || Mounted || Pending || member<0 || !GuardRoster.Known(Identifier) ||
            LocateSoldier()<0 || !unit.IsActive || unit.IsMarkedForDelayedDeath ||
            !Battle.UnitSystem.TryGetUnitMemberIdentifier(member,out memberType) ||
            string.IsNullOrWhiteSpace(memberType))return false;
        var system=Battle.PuppetSystem?.TryCast<Assets.Code.Gameplay.RunAndGunSystem>();
        if(system==null || !system._entityIdToVisualPuppet.TryGetValue(member,out var actor) ||
           actor==null || actor.EntityId!=member || actor.UnitEntityId!=Id || actor._model==null ||
           actor._weaponContainer==null)return false;
        var current=actor._weaponContainer.WeaponId;
        if((int)current<0 || !Battle.CombatSystem.TryGetWeaponIdentifier(current,out string weapon))return false;
        var root=actor._model.transform;
        if(!root || !root.gameObject.activeInHierarchy)return false;
        var animator=root.GetComponentInChildren<Animator>();
        if(!animator || !animator.avatar)return false;
        key=new(Identifier,Id,member,animator.avatar.name,weapon,generation);
        if(!key.Valid)return false;
        selected=root;return true;
    }
}
