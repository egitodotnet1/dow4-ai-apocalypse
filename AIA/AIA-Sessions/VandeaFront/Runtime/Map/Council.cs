// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// The map proposes existing, visible research. Only the original AI can start it.
using System;
using System.Collections.Generic;
using KingArt.BattleLib;
using KingArt.BattleLib.Research;
using KingArt.BattleLib.Resources;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Ids=Il2CppSystem.Collections.Generic.List<int>;
using Choices=Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Research.ResearchOptionModel>;
namespace NorthVandea;

internal sealed record Course(string[] Places,string[] Learned,string[][] Need,string[] Caster,
    string[] Rivals,int Group,int Mark,bool Tier);

internal static partial class FieldService {
    static bool Council(Battle __0,int __2,Slot __3,ref ResearchOptionId __4){
        var state=Current;
        if(state==null||!state.Matches(__0))return true;
        try{
            if(!state.Bot(__0,(int)__3))return true;
            return state.Choose(__0,__2,__3,ref __4);
        }catch(Exception e){state.Warn("research choices",e);return true;}
    }
}

internal sealed partial class RidgeBattle {
    readonly Choices classMenu=new();
    readonly Ids classRoom=new(),classUnits=new();
    readonly HashSet<string> campuses=new(StringComparer.Ordinal),champions=new(StringComparer.Ordinal);
    bool listedRooms,listedHeroes;
    internal static int Allegiance(int seed,Slot slot){
        // Adjacent occupied seats favour different patrons. The map never
        // changes the shared seed or consumes the game's generator.
        int rotation=(seed^(seed>>8)^(seed>>16))&3;
        return (rotation+(int)slot-1)&3;
    }
    bool Campus(Battle b,Slot seat,string[][] rule){
        if(rule.Length==0)return true;
        if(!listedRooms){
            campuses.Clear();classRoom.Clear();
            var s=b._structureSystem;
            s.GetStructuresEntityIds(classRoom);
            if(classRoom.Count>4096)return false;
            for(int i=0;i<classRoom.Count;i++){
                int e=classRoom[i];
                if(e<=0||!s.IsStructure(e,out var k)||s.GetEntityId(k)!=e||
                   s.GetBattleSlotId(k)!=seat||!s.IsConstructionFinished(k))continue;
                string name=s.GetIdentifier(k);
                if(!string.IsNullOrEmpty(name))campuses.Add(name);
            }
            listedRooms=true;
        }
        foreach(var branch in rule){
            bool found=false;
            foreach(string choice in branch)if(campuses.Contains(choice)){found=true;break;}
            if(!found)return false;
        }
        return true;
    }
    bool HolderAlive(Battle b,Slot seat,string[] any){
        if(any.Length==0)return true;
        if(!listedHeroes){
            if(b._combatSystem==null||b._unitSystem==null)return false;
            champions.Clear();classUnits.Clear();
            b._unitSystem.GetBattleSlotUnitsEntityIds(seat,classUnits);
            if(classUnits.Count>4096)return false;
            for(int i=0;i<classUnits.Count;i++)
                if(Life(b,classUnits[i],seat,out var body)&&body.Identifier!=null)champions.Add(body.Identifier);
            listedHeroes=true;
        }
        foreach(var key in any)if(champions.Contains(key))return true;
        return false;
    }
    bool Affordable(Battle b,Slot who,ResearchOptionModel choice,out float cost){
        cost=0;
        var costs=choice.BuildCost;
        if(costs==null||costs.Length>12)return false;
        float r=0,p=0;
        for(int i=0;i<costs.Length;i++){
            var c=costs[i];
            if(!float.IsFinite(c.Amount)||c.Amount<0)return false;
            if(c.TypeOfResource==ResourceType.Requisition)r+=c.Amount;
            else if(c.TypeOfResource==ResourceType.Power)p+=c.Amount;
            else if(c.Amount>0)return false;
        }
        cost=r+p;
        return float.IsFinite(cost)&&b._resourceSystem.GetResource(who,ResourceType.Requisition)>=r&&
            b._resourceSystem.GetResource(who,ResourceType.Power)>=p;
    }
    bool Conditions(Battle b,Slot slot,ResearchOptionModel item,Course plan){
        var know=b._researchSystem;
        if(know.IsResearched(slot,item.Identifier)||know.IsResearching(slot,item.Identifier))return false;
        if(!string.IsNullOrEmpty(item.DependsOnResearch)&&!know.IsResearched(slot,item.DependsOnResearch))return false;
        foreach(var p in plan.Learned)if(!know.IsResearched(slot,p))return false;
        foreach(var other in plan.Rivals)if(know.IsResearched(slot,other)||know.IsResearching(slot,other))return false;
        return Campus(b,slot,plan.Need)&&HolderAlive(b,slot,plan.Caster);
    }
    bool KeepCapital(Battle b,Slot seat){
        var budget=purse[(int)seat];
        if(budget?.Priority==null||b.CurrentTick>=budget.Expire)return false;
        return Retain(b,seat,budget,b.CurrentTick,out int line)&&line>=5;
    }
    bool Rebuilding(Battle b,Slot slot){
        // Keep enough power for the next major tech while the early field
        // force is healthy. Only delay paid electives, never a free Mark.
        if(hz<=0||b.CurrentTick<120*hz||b.CurrentTick>1440*hz)return false;
        var wallet=b._resourceSystem;
        var know=b._researchSystem;
        if(wallet==null||know==null)return false;
        float power=wallet.GetResource(slot,ResourceType.Power);
        float cash=wallet.GetResource(slot,ResourceType.Requisition);
        if(!float.IsFinite(power+cash)||power<0||cash<0||(power>=375f&&cash>=375f))return false;
        if(know.IsResearched(slot,"res_cha_hq_4")&&know.IsResearched(slot,"res_cha_projectiles"))return false;
        return Detail(b,slot)>=3;
    }
    internal bool ClosedCourse(Battle b,string next,Slot seat){
        if(next is not ("res_cha_hq_5" or "res_cha_apocalypse_research")||
           !Colleges.Research.TryGetValue(next,out var rule)||rule.Need.Length!=1||
           rule.Need[0].Length!=1||b._structureSystem==null)return false;
        listedRooms=false;
        return !Campus(b,seat,rule.Need)&&listedRooms;
    }
    internal bool Choose(Battle b,int e,Slot slot,ref ResearchOptionId requested){
        var rs=b._researchSystem;
        var s=b._structureSystem;
        if(e<1||(int)requested<0||rs==null||s==null||b._resourceSystem==null||
            !s.IsStructure(e,out var k)||s.GetEntityId(k)!=e||s.GetBattleSlotId(k)!=slot||
            !s.IsConstructionFinished(k)||rs.IsResearching(e))return true;
        var first=rs.GetResearchOption(slot,requested);
        string room=s.GetIdentifier(k);
        if(first==null||first.ModelId!=requested||first.BattleSlotId!=slot||(int)first.Status!=0||
            string.IsNullOrEmpty(first.Identifier)||!Colleges.Research.TryGetValue(first.Identifier,out var rule)||
            Array.IndexOf(rule.Places,room)<0||!Affordable(b,slot,first,out float price))return true;
        listedHeroes=listedRooms=false;
        bool current=Conditions(b,slot,first,rule);
        int banner=Allegiance(b.RandomSeed,slot);
        bool reserve=KeepCapital(b,slot)||Rebuilding(b,slot);
        bool hold=price>0&&!rule.Tier&&reserve;
        bool freeMark=current&&!rule.Tier&&rule.Group<0&&room is ("bdg_cha_armoury_s1" or "bdg_dae_hq_s1");
        if(current&&!freeMark&&!hold&&(rule.Group<0||rule.Mark==banner))return true;
        if(current&&!freeMark&&hold)return false;
        // There is already an AI proposal. A fresh shortlist on that
        // very building can substitute for a dead commander or locked study.
        classMenu.Clear();
        rs.GetAvailableResearchOptions(e,classMenu);
        if(classMenu.Count>128)return true;
        int best=0;
        ResearchOptionId replacement=requested;
        bool onMenu=false;
        for(int i=0;i<classMenu.Count;i++){
            var item=classMenu[i];
            if(item==null||item.BattleSlotId!=slot||(int)item.Status!=0||
               string.IsNullOrEmpty(item.Identifier)||(int)item.ModelId<0)continue;
            if(item.ModelId==requested){if(item.Identifier==first.Identifier)onMenu=true;continue;}
            if(!Colleges.Research.TryGetValue(item.Identifier,out var alt)||Array.IndexOf(alt.Places,room)<0)continue;
            if(freeMark&&alt.Group<0)continue;
            if(rule.Group>=0&&(alt.Group!=rule.Group||alt.Mark!=banner))continue;
            if(alt.Group>=0&&alt.Mark!=banner)continue;
            if(!Affordable(b,slot,item,out float cost)||cost>0&&reserve&&!alt.Tier||!Conditions(b,slot,item,alt))continue;
            if(alt.Group>=0&&cost>0)continue;
            int value=alt.Tier?4:alt.Group>=0?3:2;
            if(value<=best)continue;
            best=value;replacement=item.ModelId;
        }
        if(!onMenu)return true;
        if(best==0)return current&&!hold;
        requested=replacement;
        return true;
    }
}
