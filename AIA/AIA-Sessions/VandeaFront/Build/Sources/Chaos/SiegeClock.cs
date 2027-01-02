// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Restrict timing edits to ModKit's new private data, leaving the template unchanged.
using System;
using System.IO;
using HarmonyLib;
using Data=KingArt.Data.WeaponSharedData;
using Sim=KingArt.BattleLib.Data.WeaponSharedSimulationData;
using Pattern=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Data.WeaponSharedSimulationData.BurstIntervalEntry>;
namespace Demeisen.Chaos;
internal static class SiegeClock {
    internal const string Shell="unit_cha_vindicator_vehicle_82c44060-f6bb-5894-abf7-11664a92623e";
    // The automatic vehicle gun alternates a delay and one trigger in two separate
    // simulation steps. F09 measured 10 steps from a 0.5 s delay at 16 Hz.
    internal const float Delay=3.5f-2f/16f;
    internal const string Rack="unit_cha_hell_talon_vehicle_bf1271a5-5b9e-5740-9e91-6ae24789cc9d";
    internal const string Walker="unit_cha_defiler_vehicle_1d1e02bb-f464-5602-b78f-4153bc062461";
    internal static void Attach(Harmony h){
        var host=AccessTools.TypeByName("DoW4.ModKit.Data.VehicleLoadouts");
        var method=host==null?null:AccessTools.Method(host,"RegisterGun");
        if(method==null||method.ReturnType!=typeof(Data))throw new MissingMemberException("VehicleLoadouts.RegisterGun");
        h.Patch(method,postfix:new HarmonyMethod(typeof(SiegeClock),nameof(Created)));
    }
    internal static Pattern Copy(Pattern pattern,float hold){
        if(pattern==null||pattern.Count!=2)throw new InvalidDataException("unexpected cannon pattern");
        var changed=new Pattern();
        int pauses=0;
        for(int j=0;j<pattern.Count;j++){
            var p=pattern[j];bool rest=p.Type==Sim.IntervalType.Break;
            if(rest)pauses++;
            else if(p.Type!=Sim.IntervalType.Shoot)throw new InvalidDataException("expected a single cannon trigger");
            changed.Add(new Sim.BurstIntervalEntry{Type=p.Type,Barrels=p.Barrels,
                SFXCollectionIndex=p.SFXCollectionIndex,Min=rest?hold:p.Min,Max=rest?hold:p.Max});
        }
        if(pauses!=1)throw new InvalidDataException("unexpected reload sequence");
        return changed;
    }
    sealed record Binding(bool Direct);
    static volatile Binding active;
    internal static bool Adjusted=>active!=null;
    internal static bool ProfileBound=>active?.Direct==true;
    static void Created(string __0,Data __2,System.Collections.Generic.Stack<Action> __3,Data __result){
        if(__0!=Shell&&__0!=Rack&&__0!=Walker)return;
        // ModKit has one global index per shell id. A duplicate callback must
        // never enable a second handle multiplier on an already bound gun.
        if(__0==Shell&&active!=null)return;
        string stock=__0==Rack?"wpn_imp_ordnance_bombast":"wpn_imp_rogaldorntank_oppressorcannon";
        float delay=__0==Rack?5f-2f/16f:__0==Walker?6f-2f/16f:Delay;
        var undo=new System.Collections.Generic.Stack<Action>();
        try{
            if(__2==null||__result==null||__3==null||__result.Identifier!=__0||__result.Pointer==__2.Pointer||
                __2.Identifier!=stock||__result.SimulationData==null||__2.SimulationData==null||
                __result.SimulationData.Pointer==__2.SimulationData.Pointer)
                throw new InvalidDataException("isolated cannon clone required");
            var gun=__result;var sim=gun.SimulationData;
            var oldPattern=gun.BurstIntervalV2;var oldSequence=sim.BurstInterval;
            var pattern=Copy(oldPattern,delay);
            var sequence=new Il2CppSystem.Collections.Generic.List<Sim.BurstIntervalSimulationEntry>();
            for(int j=0;j<pattern.Count;j++)sequence.Add(new Sim.BurstIntervalSimulationEntry(pattern[j]));
            undo.Push(()=>gun.BurstIntervalV2=oldPattern);
            undo.Push(()=>sim.BurstInterval=oldSequence);
            gun.BurstIntervalV2=pattern;
            sim.BurstInterval=sequence;
            if(__0==Shell){
                bool direct=false;
                if(Firepower.ShellRates!=null){
                    try{
                        SiegeBlast.Configure(__2,gun,Firepower.ShellRates,undo);
                        direct=true;
                    }catch(Exception fault){Plugin.Warn("Demolisher keeps host projectile",fault);}
                }
                var current=new Binding(direct);
                undo.Push(()=>{if(ReferenceEquals(active,current))active=null;});
                active=current;
            }
            if(__0==Rack){
                var min=sim.MinRange;var max=sim.MaxRange;var over=sim.CombatRangeOverride;
                undo.Push(()=>sim.MinRange=min);
                undo.Push(()=>sim.MaxRange=max);
                undo.Push(()=>sim.CombatRangeOverride=over);
                sim.MinRange=0f;sim.MaxRange=20f;sim.CombatRangeOverride=20f;
            }
            Plugin.Logbook.LogInfo($"Chaos | cannon clock {__0} delay {delay:F4} range {sim.MaxRange:F2} donor {(__2.BurstIntervalV2[0].Type==Sim.IntervalType.Break?__2.BurstIntervalV2[0].Min:__2.BurstIntervalV2[1].Min):F4} donor range {__2.SimulationData.MaxRange:F2}");
            // Remove this instance's appearance and simulation changes before
            // the parent destroys its clone. Leave all older undo entries intact.
            __3.Push(()=>SiegeBlast.Revert(undo));
        }catch(Exception e){
            try{SiegeBlast.Revert(undo);}catch(Exception reset){Plugin.Warn("cannon registration cleanup",reset);}
            Plugin.Warn("vehicle cannon retains host clock",e);
        }
    }
}
