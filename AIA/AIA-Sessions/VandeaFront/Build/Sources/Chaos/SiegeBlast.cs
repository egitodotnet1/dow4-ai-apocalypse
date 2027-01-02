// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using HarmonyLib;
using KingArt.BattleLib.Data;
using KingArt.Data;
using Tag=KingArt.BattleLib.Combat.DamageModel.DamageModelTag;
using Rates=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Data.DamageEfficiencyEntry>;
using Table=Il2CppSystem.Collections.Generic.List<float>;
using Systems=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Data.AbstractSystemData>;
namespace Demeisen.Chaos;

// A damage-only clone for the Vindicator. Leave force, range, donor lists, and
// other factions untouched. Registrations roll back with the host weapon.
internal static class SiegeBlast {
    const string Id=SiegeClock.Shell;
    const string Rocket=Id+"_shell",Blast=Id+"_impact";
    static readonly Type Host=AccessTools.TypeByName("DoW4.ModKit.Data.VehicleLoadouts");
    static void Require(bool valid,string message){
        if(!valid)throw new InvalidDataException("Demolisher "+message);
    }
    static MethodInfo Find(string name){
        return AccessTools.Method(Host,name)??throw new MissingMethodException(Host.FullName,name);
    }
    static T Create<T>(string name,params object[] args) where T:class{
        return (T)Find(name).MakeGenericMethod(typeof(T)).Invoke(null,args);
    }
    static void Publish<T>(string name,params object[] args) where T:class{
        Find(name).MakeGenericMethod(typeof(T)).Invoke(null,args);
    }
    static Rates Entries(float[] scale){
        Require(scale!=null&&scale.Length==10&&scale[0]==1f,"ten armor classes required");
        var r=new Rates();
        for(int i=1;i<scale.Length;i++){
            Require(float.IsFinite(scale[i])&&scale[i]>=1f&&scale[i]<=5f,"invalid armor scale");
            r.Add(new DamageEfficiencyEntry((Tag)i,scale[i]));
        }
        return r;
    }
    internal static void Revert(Stack<Action> undo){
        Exception fault=null;
        while(undo.TryPop(out var reset)){
            try{reset();}catch(Exception e){fault??=e;}
        }
        if(fault!=null)throw new InvalidOperationException("Demolisher rollback",fault);
    }
    internal static void Configure(WeaponSharedData original,WeaponSharedData gun,float[] factors,Stack<Action> owner){
        Require(owner!=null&&gun!=null&&gun.Identifier==Id&&original!=null&&gun.Pointer!=original.Pointer,"weapon pair");
        var pair=((ProjectileData projectile,ExplosionData explosion))Find("ResolveBlast").Invoke(null,new object[]{original});
        var old=pair.projectile;var donor=pair.explosion;
        Require(old.Identifier=="prjctl_imp_rogaldorn_cannon"&&gun.SimulationData.Pointer!=original.SimulationData.Pointer,"unexpected donor");
        var orig=old.SimulationData;var basis=donor.SimulationData;
        var shared=basis.AreaOfEffect;
        Require(shared!=null&&basis.ImpactRadius>0&&orig.ExplosionIdentifier==donor.Identifier,"area of effect");
        var undo=new Stack<Action>();
        try{
            var ex=Create<ExplosionData>("Instantiate",donor,undo);
            var es=Create<ExplosionSimulationData>("Copy",basis);
            var p=Create<ProjectileData>("Instantiate",old,undo);
            var ps=Create<ProjectileSimulationData>("Copy",orig);
            var area=Create<AreaEffectSimulationData>("Copy",shared);
            Require(p.Pointer!=old.Pointer&&ex.Pointer!=donor.Pointer&&ps.Pointer!=orig.Pointer&&
                es.Pointer!=basis.Pointer&&area.Pointer!=shared.Pointer,"independent simulation payloads required");
            Require(area.ImpactRadius==shared.ImpactRadius&&es.ImpactRadius==basis.ImpactRadius&&
                es.Force==basis.Force&&ps.ImpactForce==orig.ImpactForce,"stock geometry");
            Require(ps.ImpactDamage==orig.ImpactDamage&&ps.BlastDamage==orig.BlastDamage&&
                es.ImpactDamage==basis.ImpactDamage&&es.BlastDamage==basis.BlastDamage&&
                area.ImpactDamage==shared.ImpactDamage&&area.BlastDamage==shared.BlastDamage,"stock base damage");
            Require((ps._damageEfficiencies?.Count??0)==0&&(es._damageEfficiencies?.Count??0)==0&&
                (area._damageEfficiencies?.Count??0)==0,"nonempty base profile");
            ex.Identifier=ex.name=Blast; ex.SimulationData=es;
            p.Identifier=p.name=Rocket; p.SimulationData=ps;
            p.UnitySystemData=new KingArt.ListWrapper.SystemDataList();
            ps.SystemData=new Systems();es.SystemData=new Systems();
            ps.ExplosionIdentifier=Blast;es.AreaOfEffect=area;
            // Register independent authored profiles for matching impact types. The host
            // selects its projectile or area path. The direct gun does not multiply them.
            var pr=Entries(factors);var er=Entries(factors);var ar=Entries(factors);
            ps._damageEfficiencies=pr;ps._cachedCombinedDamageEfficiencies=null;
            es._damageEfficiencies=er;es._cachedCombinedDamageEfficiencies=null;
            area._damageEfficiencies=ar;area._cachedCombinedDamageEfficiencies=null;
            var values=new Table();
            foreach(float f in factors)values.Add(f);
            area.DamageEfficiency=values;
            Publish<ExplosionData>("Insert",ExplosionData.DataByName,Blast,ex,undo);
            Publish<ExplosionSimulationData>("GuardRoot",ExplosionSimulationData.DataByName,ExplosionSimulationData.SortedData.Writable,
                Blast,es,(Func<ExplosionSimulationData,string>)(s=>s.Identifier),undo);
            es.Register(Blast);
            Publish<ProjectileData>("Insert",ProjectileData.DataByName,Rocket,p,undo);
            Publish<ProjectileSimulationData>("GuardRoot",ProjectileSimulationData.DataByName,ProjectileSimulationData.SortedData.Writable,
                Rocket,ps,(Func<ProjectileSimulationData,string>)(s=>s.Identifier),undo);
            ps.Register(Rocket);
            Require(ProjectileData.TryGetData(Rocket,out var registeredP)&&registeredP.Pointer==p.Pointer&&
                ExplosionData.TryGetData(Blast,out var registeredE)&&registeredE.Pointer==ex.Pointer&&
                ProjectileSimulationData.TryGetEntry(Rocket,out var registeredPS)&&registeredPS.Pointer==ps.Pointer&&
                ExplosionSimulationData.TryGetEntry(Blast,out var registeredES)&&registeredES.Pointer==es.Pointer,"registration");
            Require(ps._damageEfficiencies.Pointer==pr.Pointer&&es._damageEfficiencies.Pointer==er.Pointer&&
                es.AreaOfEffect.Pointer==area.Pointer&&area._damageEfficiencies.Pointer==ar.Pointer&&
                area.DamageEfficiency.Count==factors.Length,"read back rates");
            for(int i=0;i<factors.Length;i++)Require(area.DamageEfficiency[i]==factors[i],"area rates");
            Require(basis.AreaOfEffect.Pointer==shared.Pointer&&(orig._damageEfficiencies?.Count??0)==0&&
                (basis._damageEfficiencies?.Count??0)==0&&(shared._damageEfficiencies?.Count??0)==0&&
                old.SimulationData.ExplosionIdentifier==donor.Identifier,"donor read back");
            var prior=gun.Projectile;var sim=gun.SimulationData;var previous=sim.ProjectileIdentifier;
            undo.Push(()=>gun.Projectile=prior);
            undo.Push(()=>sim.ProjectileIdentifier=previous);
            gun.Projectile=p;sim.ProjectileIdentifier=Rocket;
            Require(gun.Projectile.Pointer==p.Pointer&&sim.ProjectileIdentifier==Rocket&&original.Projectile.Pointer==old.Pointer,"binding");
            Plugin.Logbook.LogInfo($"Chaos | Demolisher damage profile {p.Identifier} {ex.Identifier} radius={es.ImpactRadius:F2} force={es.Force:F2} impact={ps.ImpactDamage:F3}/{es.ImpactDamage:F3}/{area.ImpactDamage:F3} blast={ps.BlastDamage:F3}/{es.BlastDamage:F3}/{area.BlastDamage:F3} armor={pr.Count}/{er.Count}/{ar.Count}/{area.DamageEfficiency.Count} stock=unchanged");
            owner.Push(()=>Revert(undo));
        }catch{
            Revert(undo);
            throw;
        }
    }
}
