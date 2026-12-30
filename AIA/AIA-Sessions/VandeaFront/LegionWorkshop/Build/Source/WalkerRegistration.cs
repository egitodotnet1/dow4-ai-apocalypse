// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Only alter newly owned data inside the pack's undo scope. Native weapon
// registration, targeting, ability spending, damage and hit events remain in DW4.
using System;
using System.IO;
using System.Collections.Generic;
using HarmonyLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Data;
using Author=KingArt.Data.UnitData;
using Shared=KingArt.Data.WeaponSharedData;
using Data=KingArt.Data.WeaponData;
using Sim=KingArt.BattleLib.Data.WeaponSharedSimulationData;

namespace Demeisen.Chaos;
internal static class WalkerRegistration {
    static void Demand(bool ok,string key){if(!ok)throw new InvalidDataException(key);}
    internal static void Attach(Harmony h){
        var owner=AccessTools.TypeByName("DoW4.ModKit.Data.VehicleLoadouts");
        var create=owner==null?null:AccessTools.Method(owner,"RegisterGun");
        var finalize=owner==null?null:AccessTools.Method(owner,"Apply");
        if(create==null||create.ReturnType!=typeof(Shared)||finalize==null||finalize.GetParameters().Length!=5)
            throw new MissingMemberException("vehicle registration contract");
        Demand(WalkerKit.All.Length==53,"walker rules");
        h.Patch(create,postfix:new HarmonyMethod(typeof(WalkerRegistration),nameof(Installed)));
        h.Patch(finalize,postfix:new HarmonyMethod(typeof(WalkerRegistration),nameof(Composed)));
    }
    static void Installed(string __0,Shared __2,Stack<Action> __3,Shared __result){
        var g=WalkerKit.Mount(__0);
        // The existing three Defiler guns already have their paid handles and SiegeClock.
        if(g==null||g.Existing||g.Close)return;
        var undo=new Stack<Action>();
        try{
            var gun=__result;
            Demand(__3!=null&&__2!=null&&gun!=null&&gun.Identifier==__0&&__2.Identifier==g.Stock&&
                gun.Pointer!=__2.Pointer&&gun.SimulationData!=null&&__2.SimulationData!=null&&
                gun.SimulationData.Pointer!=__2.SimulationData.Pointer,"isolated gun "+__0);
            var sim=gun.SimulationData;
            Demand(sim.Type==CombatInteractionType.Ranged&&gun.Type==Shared.WeaponType.Ranged&&
                  g.Far<=__2.SimulationData.MaxRange+.001f,"derived range "+__0);
            if(g.Cycle>0&&g.Unit!=WalkerKit.Artillery){
                var before=gun.BurstIntervalV2;var old=sim.BurstInterval;
                var updated=SiegeClock.Copy(before,g.Hold);
                var steps=new Il2CppSystem.Collections.Generic.List<Sim.BurstIntervalSimulationEntry>();
                for(int j=0;j<updated.Count;j++)steps.Add(new Sim.BurstIntervalSimulationEntry(updated[j]));
                undo.Push(()=>gun.BurstIntervalV2=before);
                undo.Push(()=>sim.BurstInterval=old);
                gun.BurstIntervalV2=updated;sim.BurstInterval=steps;
            }
            float lo=sim.MinRange,hi=sim.MaxRange,aim=sim.OptimalRange,stop=sim.CombatRangeOverride;
            float low=gun.MinRange,high=gun.MaxRange,opt=gun.OptimalRange,over=gun.CombatRangeOverride;
            undo.Push(()=>{sim.MaxRange=hi;sim.MinRange=lo;sim.OptimalRange=aim;sim.CombatRangeOverride=stop;});
            undo.Push(()=>{gun.MaxRange=high;gun.MinRange=low;gun.OptimalRange=opt;gun.CombatRangeOverride=over;});
            gun.MaxRange=sim.MaxRange=g.Far;
            gun.MinRange=sim.MinRange=g.Near;
            gun.OptimalRange=sim.OptimalRange=g.Unit==WalkerKit.Artillery&&g.Main?80f:Math.Clamp(aim,g.Near,g.Far);
            gun.CombatRangeOverride=sim.CombatRangeOverride=g.Far;
            Demand((g.Unit!=WalkerKit.Artillery||!g.Main||sim.OptimalRange==80f&&gun.OptimalRange==80f)&&sim.MaxRange==g.Far&&sim.MinRange==g.Near&&sim.CombatRangeOverride==g.Far,"gun readback "+__0);
            __3.Push(()=>SiegeBlast.Revert(undo));
        }catch(Exception e){
            try{SiegeBlast.Revert(undo);}catch(Exception ex){Plugin.Warn("walker weapon rollback",ex);}
            Plugin.Warn("walker retains template timing "+__0,e);
        }
    }
    static void Composed(string __0,UnitSimulationData __1,Author __2,bool __3,Stack<Action> __4){
        var role=WalkerKit.Role(__0);
        if(role==null||!__3)return;
        var undo=new Stack<Action>();
        try{
            var root=__1;var author=__2;
            Demand(root!=null&&author!=null&&__4!=null&&root.Identifier==__0&&author.Identifier==__0&&
                   author.Vehicles?.Count==1&&root.Vehicles?.Length==1,"private actor "+__0);
            var shell=author.Vehicles[0].Vehicle;
            Demand(shell!=null&&shell.Identifier==root.Vehicles[0].VehicleDataIdentifier,"unpaired shell "+__0);
            Data joint=null;
            Shared claw=null;
            foreach(var g in role.Mounts){
                var id=Il2CppSystem.Guid.Parse(g.Guid);
                var component=Data.GetEntry(shell.Identifier,id);
                var sim=WeaponSimulationData.GetEntry(shell.Identifier,id);
                var shared=component?.WeaponSharedData;
                Demand(sim!=null&&shared!=null&&shared.Identifier==g.Id&&component.Name==g.Name&&
                       sim.Enabled&&sim.WeaponSharedIdentifier==g.Id&&sim.SharedSimulationData!=null&&
                       shared.SimulationData!=null&&sim.SharedSimulationData.Pointer==shared.SimulationData.Pointer,
                       "private weapon "+g.Id);
                if(g.Close){
                    Demand(shared.Type==Shared.WeaponType.Melee&&sim.SharedSimulationData.Type==CombatInteractionType.Melee&&
                           shared.VisualMeleeWeapon!=null,"melee type "+g.Id);
                    joint=component;claw=shared;
                }else Demand(sim.SharedSimulationData.Type==CombatInteractionType.Ranged,"ranged type "+g.Id);
            }
            if(role.Unit==WalkerKit.Artillery){
                Demand(joint==null&&claw==null&&role.Reach==110&&role.Close==0,"siege mode");
                float held=root._rangedCombatRange;
                undo.Push(()=>root._rangedCombatRange=held);
                root._rangedCombatRange=role.Reach;
                Demand(root._rangedCombatRange==role.Reach,"artillery range readback");
                __4.Push(()=>SiegeBlast.Revert(undo));
                return;
            }
            Demand(joint!=null&&claw!=null,"missing close weapon");
            // CoDi uses its own timing and a negative sentinel for range. It reads
            // MeleeCombatRange from the actor. Never turn that sentinel into a projectile.
            var prev=joint.VisualMeleeWeapon;
            undo.Push(()=>joint.VisualMeleeWeapon=prev);
            joint.VisualMeleeWeapon=claw.VisualMeleeWeapon;
            var change=root.CombatStyleChange;var policy=author.CombatStyleChange;
            var style=root.DefaultStyle;var bind=root.CanBeMeleeBound;var specialist=root.IsMeleeSpecialist;
            float reach=root.MeleeCombatRange,far=root._rangedCombatRange;
            undo.Push(()=>{root.CombatStyleChange=change;author.CombatStyleChange=policy;});
            undo.Push(()=>{root.CanBeMeleeBound=bind;root.DefaultStyle=style;root.IsMeleeSpecialist=specialist;});
            undo.Push(()=>{root.MeleeCombatRange=reach;root._rangedCombatRange=far;});
            root.CombatStyleChange=author.CombatStyleChange=CombatStyleChange.DependingOnWeapons;
            root.MeleeCombatRange=role.Close;
            root.CanBeMeleeBound=true;
            root.IsMeleeSpecialist=role.MeleeOnly;
            root.DefaultStyle=role.MeleeOnly?CombatStyle.Melee:CombatStyle.Ranged;
            root._rangedCombatRange=role.Reach;
            Demand(root.MeleeCombatRange==role.Close&&root._rangedCombatRange==role.Reach&&
                   joint.VisualMeleeWeapon.Pointer==claw.VisualMeleeWeapon.Pointer,"readback "+__0);
            __4.Push(()=>SiegeBlast.Revert(undo));
            Plugin.Logbook.LogInfo($"Chaos | mounts {__0} {shell.Identifier} {role.Mounts.Length} style {root.DefaultStyle} reach {root.MeleeCombatRange}/{root.RangedCombatRange}");
        }catch(Exception e){
            try{SiegeBlast.Revert(undo);}catch(Exception ex){Plugin.Warn("walker stance rollback",ex);}
            Plugin.Warn("walker retains original stance "+__0,e);
        }
    }
}
