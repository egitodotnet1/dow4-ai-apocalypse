// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Reflection;
using System.Linq;
using System.Text.Json;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using KingArt.BattleLib;
using KingArt.BattleLib.Factions;
using UnityEngine;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using Scheme=Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData;
using Shade=Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.SimpleColorType;

namespace DoW4UAPort;
static class Colours
{
    static int checks;
    static readonly Color white=new(1,1,1,0.72f);
    static readonly Scheme templar=Donor();
    static readonly ArmyPainterSchemeService svc=new();
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);checks++;}
    static Scheme Donor()
    {
        var v=new Scheme{Identifier="blacktemplars",Faction=1};
        v.DecalValues.Badge="TemplarCross";
        foreach(var key in new[]{"primary","secondary","trim","wing","lens","exhaust","steel"})
            v.BaseValues._baseMaterialMapping[key]=new ArmyPainterMaterial{Color=white};
        return v;
    }
    static Scheme Get(Slot slot,string asset,Scheme baseModel=null)
    {
        object[] args={svc,slot,asset,baseModel??templar};
        typeof(ChaosPaint).GetMethod("AfterSlotConfigScheme",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);
        return (Scheme)args[3];
    }
    static int Rgb(Color c)=>((int)Math.Round(255*c.r)<<16)|((int)Math.Round(255*c.g)<<8)|(int)Math.Round(255*c.b);
    static void Control()
    {
        Check(templar.DecalValues.Badge=="TemplarCross","loyalist badge");
        foreach(var v in templar.BaseValues._baseMaterialMapping.Values)Check(Rgb(v.Color)==0xffffff,"donor immutable");
        Check(Get(Slot.B,"spm_hq")==templar,"loyalist HQ");
        Check(Get(Slot.B,"unit_spm_thunderhawk")==templar,"loyalist aircraft");
    }
    static void Main(string[] args)
    {
        var battle=Battle.Instance=new Battle();
        var owner=battle._battleParticipantSystem.Factions;
        owner[Slot.A]=6;
        owner[Slot.B]=1;
        svc.Slots[Slot.A]=new Config{ChosenFaction=1,SubFactionId="blacktemplars"};
        svc.Slots[Slot.B]=new Config{ChosenFaction=6,SubFactionId="blacklegion"};
        svc.Slots[Slot.C]=new Config{ChosenFaction=6,SubFactionId="modkit_chaos_default"};
        foreach(var name in new[]{"spm_hq","bdg_spm_hq_s1","unit_spm_thunderhawk","unit_cha_thunderhawk",
                                   "ProductionThunderhawkDelivery","airport",""})
        {
            var result=Get(Slot.A,name);
            Check(result!=templar&&result.DecalValues.Badge==null,"decal "+name);
            Check(Rgb(result.BaseValues.GetBaseMaterial("wing").Color)==0x2a2a2a,"stripe "+name);
            Check(Rgb(result.BaseValues.GetBaseMaterial("trim").Color)==0xd09b45,"gold "+name);
            Check(Rgb(result.BaseValues.GetBaseMaterial("exhaust").Color)==0xffffff,"engine "+name);
            Check(result.BaseValues.GetBaseMaterial("primary").Color.a==white.a,"alpha");
        }
        Control();
        Check(Get(Slot.C,"spm_hq")!=templar,"explicit lobby Chaos");
        Check(Get(Slot.A,"ork_warboss")==templar,"unrelated archetype");
        foreach(var pair in ChaosPolicy.Profiles)
        {
            svc.Slots[Slot.A].SubFactionId=pair.Key;
            var result=Get(Slot.A,"spm_hq");
            Check(result.DecalValues.Badge==null,pair.Key);
            Check(ChaosPaint.Colours(Slot.A).SequenceEqual(pair.Value),"unit palette");
            for(int i=0;i<3;i++)
                Check(Rgb(result.BaseValues.GetSimpleColor((Shade)i))==pair.Value[i],"palette slot");
            Check(Armour.Map(42,42,42,pair.Value)==pair.Value[0],"painted body");
            Check(Armour.Map(208,155,69,pair.Value)==pair.Value[2],"gold match");
            foreach(var rgb in new[]{0,0x787878,0xf3f3f3,0xdf0503,0x1e7cee,0x080808})
                Check(Armour.Map(rgb>>16,(rgb>>8)&255,rgb&255,pair.Value)==rgb,"hardware");
            Control();
        }
        var previous=Get(Slot.A,"spm_hq");
        svc.Slots[Slot.A].SubFactionId="alpha_legion";
        Check(ChaosPaint.Colours(Slot.A)[0]==0x001f2e,"slot changed before next render");
        var replacement=Get(Slot.A,"spm_hq",previous);
        Check(replacement!=previous&&Rgb(replacement.BaseValues.GetSimpleColor(Shade.Primary))==0x001f2e,"scheme change with previous output");
        svc.Slots[Slot.A].SubFactionId="blacktemplars";
        var baseA=Get(Slot.A,"spm_hq",replacement);
        ChaosPaint.Chapter="worldeaters";
        var baseB=Get(Slot.A,"spm_hq",baseA);
        Check(baseB!=baseA&&Rgb(baseB.BaseValues.GetSimpleColor(Shade.Primary))==0xaa000a,"fallback change");
        var svc2=new ArmyPainterSchemeService();
        svc2.Slots[Slot.A]=svc.Slots[Slot.A];
        object[] replay={svc2,Slot.A,"spm_hq",baseB};
        typeof(ChaosPaint).GetMethod("AfterSlotConfigScheme",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,replay);
        Check(replay[3]!=baseB,"changed painter service");
        ChaosPaint.Chapter="blacklegion";
        owner[Slot.A]=1;
        Check(Get(Slot.A,"spm_hq")==templar,"slot recycled by a loyalist");
        owner[Slot.A]=6;
        var designed=new Scheme{Identifier="picked scheme",Faction=6};
        designed.BaseValues.SetOverrideStructureColor(Shade.Primary,new Color(0,1,0,1));
        svc.Presets[designed.Identifier]=designed;
        svc.Slots[Slot.A].SubFactionId=designed.Identifier;
        var custom=Get(Slot.A,"spm_thunderhawk");
        Check(custom!=designed&&Rgb(custom.BaseValues.GetSimpleColor(Shade.Primary))==0x00ff00,"custom selection");
        Check(ChaosPaint.Colours(Slot.A)[0]==0x00ff00,"custom gunship");
        svc.Slots[Slot.A].SubFactionId="blacktemplars";
        var reset=Get(Slot.A,"spm_hq",custom);
        Check(reset!=custom&&Rgb(reset.BaseValues.GetSimpleColor(Shade.Primary))==0x2a2a2a,"custom to fallback on recycled result");
        Battle.Instance=new Battle();
        Battle.Instance._battleParticipantSystem.Factions[Slot.A]=1;
        Check(Get(Slot.A,"spm_hq")==templar,"another match, new owner");
        Battle.Instance._battleParticipantSystem.Factions[Slot.A]=6;
        svc.Slots[Slot.A].SubFactionId="blacktemplars";
        Check(Plugin.L.Problems.Count==0,"unexpected exception");
        ArmyPainterSchemeBaseValues.Shallow=true;
        Check(Get(Slot.A,"spm_hq")==templar&&Plugin.L.Problems.Count==1,"never mutate shallow-copy donor");
        ArmyPainterSchemeBaseValues.Shallow=false;
        Check(Get(Slot.A,"spm_hq")!=templar,"recover after a refused palette");
        var slot=new LocalFaction{Dynamic=true,Id=Slot.A};
        var model=new ModelSchemeID{Archetype="spm_hq",FactionScheme=slot};
        var function=typeof(ChaosPaint).GetMethod("AfterModel",BindingFlags.Static|BindingFlags.NonPublic);
        object[] inputs={svc,model,templar,false};
        function.Invoke(null,inputs);
        Check((bool)inputs[3]&&((Scheme)inputs[2]).DecalValues.Badge==null,"dynamic model route");
        slot.Dynamic=false;model.FactionScheme=slot;
        inputs=new object[]{svc,model,templar,true};
        function.Invoke(null,inputs);Check(inputs[2]==templar,"static template remains unchanged");
        object[] direct={svc,Slot.A,"spm_hq",templar,false};
        typeof(ChaosPaint).GetMethod("AfterSlotLookup",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,direct);
        Check((bool)direct[4]&&((Scheme)direct[3]).DecalValues.Badge==null,"slot model route");
        var gunships=GunshipTrial.Verify(args,svc,Check);
        Console.WriteLine(JsonSerializer.Serialize(new{gunships,checks,palettes=ChaosPolicy.Profiles.Count,
            route="offline policy with synthetic painter, slot and service doubles",gameLoaded=false}));
    }
}
