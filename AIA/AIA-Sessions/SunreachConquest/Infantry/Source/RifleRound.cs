using System;
using Princeps.Field;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Public.Combat;
using KingArt.BattleLib.Public.Combat.Components;
using UnityEngine;
using StoppingPower=KingArt.BattleLib.Public.Combat.Components.Damage;
using Guns=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Combat.WeaponModelId>;

namespace Princeps.Ground;

internal sealed partial class Control
{
    WeaponModelId serviceRifle,handWeapon;
    string bladeType;
    internal string ImpactSource {get;private set;}="none";
    TempDamageSplitProvider fractions;
    int discharge=-1;
    internal string RifleType {get;private set;}="none";
    internal int Impacts {get;private set;}
    internal int Struck {get;private set;}=-1;
    internal float BeforeHit {get;private set;}
    internal float AfterHit {get;private set;}
    internal float Power {get;private set;}
    internal float AppliedHit {get;private set;}
    internal float Penetration {get;private set;}
    internal int Eliminations {get;private set;}
    internal string LastImpact {get;private set;}="ready";

    bool PrepareExitus()
    {
        // Disable the escort's autonomous rifle at its source. The damage model
        // must remain a normal target for the other side.
        if(!MyBody(out var soldier) || Id!=soldier.EntityId || !Valid())return false;
        var sim=Battle.CombatSystem;
        var guns=new Guns();
        sim.FillWeaponModelIds(Id,WeaponIterationMode.IncludeMembers,CombatInteractionType.Ranged,guns,true);
        bool mainFound=false;
        for(int i=0;i<guns.Count;i++)
        {
            var item=sim.GetWeapon(guns[i]);
            if(item==null || item.SourceUnitEntityId!=Id && item.OwningEntityId!=Id && item.ManagingEntityId!=Id)continue;
            sim.DisableWeaponShooting(guns[i]);
            if(mainFound || RifleType!="none" && !item.IsMainWeapon)continue;
            serviceRifle=guns[i];
            RifleType=item.Identifier;
            mainFound=item.IsMainWeapon;
        }
        if(RifleType=="none")return false;
        var blades=new Guns();
        sim.FillWeaponModelIds(Id,WeaponIterationMode.IncludeMembers,CombatInteractionType.Melee,blades,true);
        for(int i=0;i<blades.Count;i++)
        {
            var item=sim.GetWeapon(blades[i]);
            if(item==null || item.SourceUnitEntityId!=Id && item.OwningEntityId!=Id && item.ManagingEntityId!=Id)continue;
            handWeapon=blades[i];
            bladeType=item.Identifier;
            break;
        }
        sim.DisableWeapons(Id,WeaponIterationMode.IncludeMembers,CombatInteractionType.Melee|CombatInteractionType.Charge);
        fractions=new TempDamageSplitProvider();
        fractions.SetValues(1,0);
        return true;
    }

    bool LineRound(int victim,float distance,float range,Runner player)
    {
        bool knife=player.Gun==Princeps.Field.Weapon.Dagger;
        bool pistol=player.Gun==Princeps.Field.Weapon.Pistol;
        if(knife?!player.EdgeContact:!player.Release.HasValue)return false;
        int sequence=player.AttackIndex;
        if(sequence<0 || sequence==discharge || !Commanded || !Valid() || !MyBody(out var soldier) ||
           Id!=EscortId || victim==HostId || !Enemy(victim) || !float.IsFinite(distance) ||
           distance<=0 || distance>range+.5f || !game.IsBattleRunning || game.IsMultiplayerGame)return false;
        discharge=sequence;
        LastImpact="blocked";
        var combat=Battle.CombatSystem;
        if(!combat.MayAttack(soldier.DamageModelId) || !combat.HasLineOfSight(Id,victim,range) ||
           !combat.TryGetDamageModelId(victim,out var model) || !combat.TryGetDamageModel(model,out var health) ||
           health==null || health.CurrentHealth<=0)
        {
            MarkRifle("NO SHOT",.55f);
            return false;
        }
        bool personalBlade=knife && !string.IsNullOrEmpty(bladeType);
        var active=personalBlade?handWeapon:serviceRifle;
        string source=personalBlade?bladeType:RifleType;
        var weapon=combat.GetWeapon(active);
        if(weapon==null || weapon.Identifier!=source ||
           weapon.SourceUnitEntityId!=Id && weapon.OwningEntityId!=Id && weapon.ManagingEntityId!=Id)return false;
        var stats=Battle.Stats;
        var handle=weapon.StatsHandle;
        if(!stats.IsAlive(ref handle) || !stats.TryGet<StoppingPower>(ref handle,out var damage))
        {
            LastImpact="no power";
            return false;
        }
        float ap=stats.TryGet<ArmorPenetration>(ref handle,out var armor)?armor.Value:0;
        float save=stats.TryGet<InvulnerabilitySavePenetration>(ref handle,out var pierce)?pierce.Value:0;
        float power=damage.Value;
        // Guard's sniper has no second issued precision weapon. The pistol
        // takes a weaker short-range profile from the soldier's own attack.
        // Prefer the owned melee slot for the dagger whenever one is present.
        if(pistol){power*=.44f;ap*=.5f;save=0;}
        if(knife)
        {
            // The native melee action can be a short, repeating tick (0.469
            // power on the Guard assassin). This input delivers one contact
            // per stroke. Use the escort's current single-hit stat for its
            // strength and the actual blade slot for cause and resistances.
            if(personalBlade)
            {
                var issued=combat.GetWeapon(serviceRifle);
                if(issued==null || issued.Identifier!=RifleType ||
                   issued.SourceUnitEntityId!=Id && issued.OwningEntityId!=Id && issued.ManagingEntityId!=Id)return false;
                var single=issued.StatsHandle;
                if(!stats.IsAlive(ref single) || !stats.TryGet<StoppingPower>(ref single,out var strike))return false;
                power=strike.Value;
            }
            power*=player.StrongCut?1.54f:.84f;
            ap=Math.Min(ap,1);
            save=0;
        }
        if(!float.IsFinite(power+ap+save) || power<=0)return false;
        Power=power;
        Penetration=ap;
        Struck=victim;
        BeforeHit=health.CurrentHealth;
        ImpactSource=source;
        var cause=DamageCause.Weapon(Id,active,source,knife?CombatInteractionType.Melee:CombatInteractionType.Ranged,power);
        float amount=combat.ApplyHitDamage(model,soldier.Position,power,ap,save,
            fractions.Cast<KingArt.BattleLib.Systems.IManableStructureSystem.IDamageSplitProvider>(),
            DamageFlags.InvulnerabilitySaveAsDamageReduction,ref cause);
        AfterHit=combat.TryGetDamageModel(model,out var after) && after!=null?after.CurrentHealth:-1;
        AppliedHit=amount;
        if(!float.IsFinite(amount) || amount<=0)
        {
            LastImpact="saved";
            MarkRifle("RESISTED",.55f);
            return false;
        }
        Impacts++;
        ConfirmedDamage=amount;
        ConfirmedAt=Time.unscaledTime;
        bool fatal=BeforeHit>0 && AfterHit==0;
        // A direct first-person hit can land between battle ticks. DW4 removes
        // a dead unit before the next collection pass. Finish just the fallen
        // recipient's pending metrics while its cause still exists. The native
        // collector decides which of the actual attackers was strongest.
        if(fatal && combat.TryGetDamageMetrics(victim,out var metrics) && metrics!=null)
        {
            var last=metrics.LastDamageCause;
            if(last.AttackerEntityId==Id && last.WeaponIdentifier==source)
                metrics.Collect();
        }
        if(fatal)Eliminations++;
        LastImpact=fatal?"lethal":"hit";
        MarkRifle(fatal?"KILL":"HIT "+MathF.Round(amount).ToString("0"),.82f);
        return true;
    }
}
