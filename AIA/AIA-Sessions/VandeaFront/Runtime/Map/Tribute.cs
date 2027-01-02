// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Some computer opponents can set aside their ordinary Daemon relic trickle
// for one expensive recruit. PackAI still has to offer it and fund it.
using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Production;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
namespace NorthVandea;
internal sealed record Tribute(string Key,string[] Rooms,int Cost);

internal sealed partial class RidgeBattle {
    readonly bool[] unbound=new bool[5];
    static readonly string[] Princes={"unit_dae_daemon_prince_khorne","unit_dae_daemon_prince_nurgle",
        "unit_dae_daemon_prince_slaanesh","unit_dae_daemon_prince_tzeentch"};
    static readonly string[] Greater={"unit_dae_bloodthirster","unit_dae_guo","unit_dae_keeper_of_secrets","unit_dae_lord_of_change"};
    const string Brass="unit_dae_greater_brass_scorpion";
    const string Drake="unit_dae_hell_drake";
    internal static string Patron(int seed,Slot slot){
        int roll=(int)(((uint)seed*3266489917u)>>26);
        int phase=(roll+3*((int)slot-1))&7;
        int mark=Allegiance(seed,slot);
        return phase switch{
            0 or 4=>Princes[mark],
            1 or 5=>Greater[mark],
            2 or 6=>Brass,
            3=>Drake,
            _=>null
        };
    }
    static Tribute Pledge(string key){
        if(string.IsNullOrEmpty(key))return null;
        if(Colleges.Favour.TryGetValue(key,out var exact))return exact;
        foreach(var item in Colleges.Favour.Values){
            int offset=key.Length-item.Key.Length;
            if(offset>0&&key[offset-1] is ('_' or ':' or '/')&&key.EndsWith(item.Key,StringComparison.Ordinal))return item;
        }
        return null;
    }
    bool PaidFor(Battle b,Slot slot,string name){
        if(b._productionSystem.GetUnitInProductionCountForBattleSlotWithIdentifier(slot,name)>0)return true;
        lookup.Clear();b._unitSystem.GetBattleSlotUnitsEntityIds(slot,lookup);
        for(int i=0;i<lookup.Count;i++)if(Life(b,lookup[i],slot,out var u)&&u.Identifier==name)return true;
        return false;
    }
    bool CanKeep(Battle b,Slot slot,string name,int elapsed){
        // Never wait for an absent producer or for a permanently excluded mark.
        // The deadline is in simulated seconds and never advances while paused.
        if(elapsed>Colleges.Favour[name].Cost+720||PaidFor(b,slot,name))return false;
        if(elapsed<670)return true;
        var site=b._structureSystem;
        var places=Colleges.Favour[name].Rooms;
        classRoom.Clear();
        site.GetStructuresEntityIds(classRoom);
        if(classRoom.Count>4096)return false;
        for(int i=0;i<classRoom.Count;i++){
            int e=classRoom[i];
            if(e>0&&site.IsStructure(e,out var k)&&site.GetEntityId(k)==e&&site.GetBattleSlotId(k)==slot&&
                site.IsConstructionFinished(k)&&Array.IndexOf(places,site.GetIdentifier(k))>=0&&b._productionSystem.IsProductionProvider(e,out _))return true;
        }
        return false;
    }
    internal bool Earmark(Battle b,int e,Slot slot,ProductionOptionId proposed){
        int seat=(int)slot;
        if(hz<=0||seat<1||seat>4||unbound[seat]||e<=0||(int)proposed<0)return true;
        string target=Patron(b.RandomSeed,slot);
        if(target==null)return true;
        var prod=b._productionSystem;var s=b._structureSystem;
        if(prod==null||s==null||b._unitSystem==null||b._combatSystem==null||
           !prod.TryGetActiveProductionOption(proposed,out var offer)||offer==null||offer.SpawnsBuildingInsteadOfUnit||
           (int)offer.Status!=0||offer.PopulationCost<=0)return true;
        var item=Pledge(offer.Identifier);
        if(item==null||item.Key==target||!s.IsStructure(e,out var key)||s.GetEntityId(key)!=e||
           s.GetBattleSlotId(key)!=slot||!s.IsConstructionFinished(key)||Array.IndexOf(item.Rooms,s.GetIdentifier(key))<0||
           !prod.IsProductionProvider(e,out var provider)||provider!=offer.ProductionProviderId)return true;
        int elapsed=b.CurrentTick/hz;
        if(!CanKeep(b,slot,target,elapsed)){unbound[seat]=true;return true;}
        // Release all ordinary troops during an emergency. Cheap line troops
        // without a relic price and all player input pass through untouched.
        return elapsed<45||Detail(b,slot)<2;
    }
}
