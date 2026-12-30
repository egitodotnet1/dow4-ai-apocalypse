// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Optional Undivided computer production. Only redirect an existing ordinary
// recruitment attempt, on the same factory, after the heavy contracts are paid.
using System;
using System.Reflection;
using KingArt.BattleLib;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
namespace NorthVandea;

internal static partial class FieldService {
    internal delegate bool PoolRule(Battle battle,Slot who,string name,bool quiet,out string why);
    internal delegate bool UnitRule(Battle battle,Slot who,string name);
    internal sealed record Permissions(PoolRule Capacity,PoolRule Relic,UnitRule WillTrain);
    static Permissions retinue;
    internal static Permissions ResolveRetinue(Type helper){
        // Same three eligibility checks used by this build's regular production loop.
        // The caller already tested the MVID. A missing hook disables this feature.
        if(helper==null||helper.FullName!="DoW4UAPort.PackAI"||helper.Assembly.GetName().Name!="DoW4UAPort"||
           helper.Module.ModuleVersionId!=NorthernArmy.Module)return null;
        const BindingFlags flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
        var pool=new[]{typeof(Battle),typeof(Slot),typeof(string),typeof(bool),typeof(string).MakeByRefType()};
        var can=new[]{typeof(Battle),typeof(Slot),typeof(string)};
        T Rule<T>(string cls,string kind,Type[] args)where T:Delegate{
            var method=helper.Assembly.GetType("DoW4UAPort."+cls,false)?.GetMethod(kind,flags,null,args,null);
            if(method==null||method.ReturnType!=typeof(bool)||method.ContainsGenericParameters)return null;
            return Delegate.CreateDelegate(typeof(T),method,false) as T;
        }
        try{
            var troops=Rule<PoolRule>("Caps","Allows",pool);
            var relic=Rule<PoolRule>("Relic","Allows",pool);
            var desire=Rule<UnitRule>("Spells","AiWants",can);
            if(troops!=null&&relic!=null&&desire!=null)return new(troops,relic,desire);
        }catch(Exception){return null;}
        return null;
    }
}

internal sealed partial class RidgeBattle {
    sealed record Oath(string Hall,string Mark,string Unit);
    const string ForgeHall="bdg_cha_warpforge_s1";
    static readonly Oath[] GuardTable={
        null, // Khorne already trains the regular Temple squad in the baseline rotation.
        new(ForgeHall,"res_cha_mark_nurgle_research","unit_cha_rise_blightguard"),
        new(ForgeHall,"res_cha_mark_slaanesh_research","unit_cha_rise_ecstatic_guard"),
        new(ForgeHall,"res_cha_mark_tzeentch_research","unit_cha_rise_coven_guard")
    };
    // These are the repeatable line orders present in this profile. Protect
    // vehicles, commanders, workers, spells, upgrades and unknown productions.
    internal static bool CommonOrder(string k)=>k is
        "unit_cha_havoc_marine" or "unit_cha_marine" or "unit_cha_noise_marine" or "unit_cha_plague_marine" or
        "unit_cha_rubric_marine" or "unit_cha_khorne_berserker" or
        "unit_cha_rise_blightguard" or "unit_cha_rise_ecstatic_guard" or "unit_cha_rise_coven_guard";
    static string MenuId(string label){
        // Do not match an unknown unit by a loose substring.
        const string kit="prod_modkit_chaos_",command="order:";
        if(label==null)return "";
        if(label.StartsWith(kit,StringComparison.Ordinal))return label.Substring(kit.Length);
        if(label.StartsWith(command,StringComparison.Ordinal))return label.Substring(command.Length);
        return label;
    }
    readonly int[] nextMuster=new int[5];
    readonly byte[] attempts=new byte[5];
    internal void Muster(Battle b,int entity,Slot seat,ref ProductionOptionId requested,FieldService.Permissions access){
        // Called only inside Fund following Bot, Prefer and Earmark.
        int who=(int)seat;
        if(access==null||b==null||who<2||who>4||entity<=0||hz<=0||attempts[who]>=2||
           b.CurrentTick<nextMuster[who]||purse[who]?.Priority!=null||!Matches(b))return;
        var site=b._structureSystem;
        var offer=b._productionSystem;
        var tech=b._researchSystem;
        var cash=b._resourceSystem;
        var order=GuardTable[Allegiance(b.RandomSeed,seat)];
        if(order==null||site==null||offer==null||tech==null||cash==null||b._unitSystem==null||b._combatSystem==null||
           !site.IsStructure(entity,out var k)||site.GetEntityId(k)!=entity||site.GetBattleSlotId(k)!=seat||
           site.GetIdentifier(k)!=order.Hall||!site.IsConstructionFinished(k)||!offer.IsProductionProvider(entity,out var owner)||
           !offer.TryGetActiveProductionOption(requested,out var original)||original==null||(int)original.Status!=0||
           original.ProductionProviderId!=owner||!FightingOrder(original))return;
        string issuing=MenuId(original.Identifier);
        if(!CommonOrder(issuing)||issuing==order.Unit)return;
        if(!Bot(b,who)||!tech.IsResearched(seat,order.Mark)||!tech.IsResearched(seat,"res_cha_projectiles")||
           !tech.IsResearched(seat,"res_cha_hq_addon_2"))return;
        if(tech.IsResearched(seat,"res_cha_mark_khorne_research"))return;
        foreach(var other in GuardTable)if(other!=null&&other!=order&&tech.IsResearched(seat,other.Mark))return;
        var producer=offer.GetProductionProvider(owner);
        if(producer==null||producer.AvailableProductionSlots<=0)return;
        float cap=cash.GetResourceLimit(seat,ResourceType.Population);
        float spare=cap-cash.GetResource(seat,ResourceType.Population);
        if(!float.IsFinite(spare+cap)||spare<6||spare>cap||PaidFor(b,seat,order.Unit)||Detail(b,seat)<3)return;
        foreach(var h in NorthernArmy.Hulls)if(WarCouncil.Veteran(h.Id)&&!PaidFor(b,seat,h.Id))return;
        options.Clear();
        offer.GetAvailableProductionOptionsFill(owner,options);
        if(options.Count==0||options.Count>160)return;
        for(int i=0;i<options.Count;i++){
            var handle=options[i];
            if((int)handle<0||(int)handle>=8192||!offer.TryGetActiveProductionOption(handle,out var candidate)||
               candidate==null||candidate.ProductionProviderId!=owner||MenuId(candidate.Identifier)!=order.Unit)continue;
            string name=candidate.Identifier;
            if(name!=order.Unit&&offer.GetUnitInProductionCountForBattleSlotWithIdentifier(seat,name)>0)return;
            if(candidate.SpawnsBuildingInsteadOfUnit||(int)candidate.Status!=0||candidate.PopulationCost!=6||
               !Price(candidate,out var r,out var p)||r<=0||p<=0)return;
            float req=cash.GetResource(seat,ResourceType.Requisition);
            float watts=cash.GetResource(seat,ResourceType.Power);
            if(!float.IsFinite(req+watts)||req<r||watts<p||
               !access.WillTrain(b,seat,name)||!access.Capacity(b,seat,name,true,out _)||
               !access.Relic(b,seat,name,true,out _))return;
            attempts[who]++;
            nextMuster[who]=b.CurrentTick+hz*180;
            requested=handle;
            return;
        }
    }
}
