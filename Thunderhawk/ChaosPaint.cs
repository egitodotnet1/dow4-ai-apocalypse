// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Slot-local livery for the Space Marine presentation inherited by Chaos, including HQ deliveries.
using System;
using System.Collections.Generic;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using HarmonyLib;
using KingArt.BattleLib.Factions;
using UnityEngine;
using Shade = Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.SimpleColorType;
using Scheme = Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData;
using Painter = Assets.Code.ArmyPainter.ArmyPainterSchemeService;

namespace DoW4UAPort;

internal static class ChaosPaint
{
    internal const int ChaosFaction=ChaosPolicy.Faction;
    internal static string Chapter=ChaosPolicy.Default;
    static readonly HashSet<string> reported=new(StringComparer.Ordinal);
    static readonly Dictionary<int,Choice> choices=new();
    static IntPtr lastBattle;
    static Painter active;
    static int[] Pick(Scheme input)
    {
        int Pack(Color c)=>(Byte(c.r)<<16)|(Byte(c.g)<<8)|Byte(c.b);
        var value=input.BaseValues;
        return new[]{Pack(value.GetSimpleColor(Shade.Primary)),Pack(value.GetSimpleColor(Shade.Secondary)),Pack(value.GetSimpleColor(Shade.Tertiary))};
    }

    internal static int[] Colours(BattleSlotId slot)
    {
        var battle=KingArt.BattleLib.Battle.Instance;
        if(battle!=null&&lastBattle==battle.Pointer&&active!=null&&Owned(active,slot,out var selection))
        {
            if(!ChaosPolicy.IsDefaultDonor(selection)&&active.TryGetScheme(selection,out Scheme raw)&&IsCustom(raw))
                return Pick(raw);
            if(choices.TryGetValue((int)slot,out var option)&&option.Service==active.Pointer&&
               option.Selection==selection&&option.Config==Chapter)
            {
                if(ChaosPolicy.Profiles.TryGetValue(option.Chapter,out var scheme))return scheme;
                if(option.Value?.BaseValues!=null)return Pick(option.Value);
            }
            return ChaosPolicy.Profiles[ChaosPolicy.Choose(Chapter,selection,null)];
        }
        return ChaosPolicy.Profiles[ChaosPolicy.Named(Chapter)??ChaosPolicy.Default];
    }
    [ThreadStatic] static bool resolving;

    sealed class Choice
    {
        internal string Chapter,Identifier,Selection,Config;
        internal IntPtr Input,Service;
        internal Scheme Value,Source;
    }

    internal static void Attach()
    {
        var h=new Harmony(Plugin.Guid+".chaoscolours");
        Apply(h,"GetSchemeFromBattleSlotConfig",null,nameof(AfterSlotConfigScheme));
        Apply(h,"TryGetSchemeWithBattleSlot",null,nameof(AfterSlotLookup));
        Apply(h,"TryGetScheme",new[]{typeof(ModelSchemeID),typeof(Scheme).MakeByRefType()},nameof(AfterModel));
        Plugin.L.LogInfo("AIA Chaos colours enabled for faction 6. Fallback "+Chapter);
    }

    static void Apply(Harmony h,string name,Type[] signature,string callback)
    {
        var target=AccessTools.Method(typeof(Painter),name,signature);
        if(target==null)throw new MissingMethodException(typeof(Painter).Name,name);
        h.Patch(target,postfix:new HarmonyMethod(typeof(ChaosPaint),callback){priority=Priority.Last});
    }

    static void Report(string value)
    {
        if(reported.Count<32&&reported.Add(value))Plugin.L.LogWarning("AIA Chaos colours / "+value);
    }

    // Keep dynamic keys dynamic. A fixed chapter key would lose the owning slot before decal selection.
    static void AfterModel(Painter __instance,ModelSchemeID schemeID,ref Scheme scheme,ref bool __result)
    {
        if(resolving||schemeID==null)return;
        try
        {
            if(!schemeID.FactionScheme.Dynamic)return;
            var slot=(BattleSlotId)schemeID.FactionScheme;
            if(Resolve(__instance,slot,schemeID.Archetype,ref scheme))__result=true;
        }
        catch(Exception e){Report("model / "+e.GetBaseException().Message);}
    }

    static void AfterSlotConfigScheme(Painter __instance,BattleSlotId battleSlot,string archetype,ref Scheme __result)
        => Resolve(__instance,battleSlot,archetype,ref __result);

    static void AfterSlotLookup(Painter __instance,BattleSlotId battleSlot,string archetype,ref Scheme scheme,ref bool __result)
    {
        if(Resolve(__instance,battleSlot,archetype,ref scheme))__result=true;
    }

    internal static bool Owned(Painter svc,BattleSlotId slot,out string selection)
    {
        selection=null;
        int? simulated=null,lobby=null;
        var battle=KingArt.BattleLib.Battle.Instance;
        var pointer=battle?.Pointer??IntPtr.Zero;
        if(lastBattle!=pointer)
        {
            lastBattle=pointer;
            choices.Clear();
            reported.Clear();
        }
        var participants=battle?._battleParticipantSystem;
        if(participants!=null&&participants.IsBattleSlotIdValid(slot))
        {
            simulated=(int)participants.GetFaction(slot);
            if(simulated!=ChaosFaction)return false;
        }
        try
        {
            if(svc.TryGetBattleSlotConfig(slot,out var cfg)&&cfg!=null)
            {
                lobby=(int)cfg.ChosenFaction;
                selection=cfg.SubFactionId;
            }
        }
        catch(Exception e){Report("slot setup / "+e.GetBaseException().Message);}
        return ChaosPolicy.Owned(simulated,lobby);
    }

    static bool IsCustom(Scheme scheme)
        => scheme!=null&&(int)scheme.Faction==ChaosFaction&&!ChaosPolicy.IsDefaultDonor(scheme.Identifier)
           &&ChaosPolicy.Named(scheme.Identifier)==null&&scheme.BaseValues!=null;

    static bool Resolve(Painter svc,BattleSlotId slot,string archetype,ref Scheme input)
    {
        if(resolving||svc==null)return false;
        resolving=true;
        try
        {
            if(!Owned(svc,slot,out var selection))return false;
            active=svc;
            if(!ChaosPolicy.SpaceAsset(archetype,false))
            {
                if(!svc.TryGetArchetypeFaction(archetype,out var faction)||faction.ToString()!="SpaceMarine")return false;
            }
            int owner=(int)slot;
            choices.TryGetValue(owner,out var prior);

            // Re-enter through the untouched donor even if the game passes back our last result.
            // A slot can outlive a lobby selection, service, or fallback profile.
            Scheme donor=prior!=null&&input!=null&&input.Pointer==prior.Value.Pointer?prior.Source:input;
            Scheme template=donor;
            if(!ChaosPolicy.IsDefaultDonor(selection)&&svc.TryGetScheme(selection,out Scheme selected)&&IsCustom(selected))
                template=selected;
            if(template==null&&!svc.TryGetScheme("modkit_chaos_default",out template))return false;
            if(template==null||template.BaseValues==null)return false;
            bool custom=IsCustom(template);
            var palette=custom?template.Identifier:ChaosPolicy.Choose(Chapter,selection,template.Identifier);
            if(!custom&&prior!=null&&prior.Input==template.Pointer&&prior.Service==svc.Pointer&&
                prior.Chapter==palette&&prior.Identifier==template.Identifier&&prior.Selection==selection&&prior.Config==Chapter)
            {
                input=prior.Value;
                return true;
            }

            // The game owns the donor. Never mutate its materials, decals, or painter storage.
            var copy=new Scheme(template);
            copy.DecalValues=new ArmyPainterSchemeDecalValues();
            if(copy.DecalValues==null||copy.DecalValues.Pointer==template.DecalValues?.Pointer)
                throw new InvalidOperationException("Decals must be independent");
            if(!custom)Recolour(copy,template,ChaosPolicy.Profiles[palette]);
            if(prior==null||prior.Chapter!=palette)
                Plugin.L.LogInfo("AIA Chaos colours / slot "+owner+" / "+(custom?"custom":palette)
                    +" / "+archetype+" / donor decals removed");
            choices[owner]=new Choice{Input=template.Pointer,Service=svc.Pointer,Chapter=palette,
                                      Identifier=template.Identifier,Value=copy,Source=donor??template,
                                      Selection=selection,Config=Chapter};
            input=copy;
            return true;
        }
        catch(Exception e){Report("resolution / "+e.GetBaseException().Message);return false;}
        finally{resolving=false;}
    }

    static Color Rgb(int value)=>new Color(((value>>16)&255)/255f,((value>>8)&255)/255f,(value&255)/255f,1f);
    static int Byte(float f)=>(int)Math.Clamp(f*255f+0.5f,0f,255f);

    static void Recolour(Scheme copy,Scheme original,int[] colours)
    {
        var source=original.BaseValues;
        var values=new ArmyPainterSchemeBaseValues();
        // Copy each layer in isolation. CopyFrom on some builds may retain a donor layer
        // by reference. Never change a colour on a material owned by the stock scheme.
        if(values.Pointer==source.Pointer||values._baseMaterialMapping.Pointer==source._baseMaterialMapping.Pointer)
            throw new InvalidOperationException("Shared material set");
        if(values.PrimaryColor?.Pointer==source.PrimaryColor?.Pointer&&source.PrimaryColor!=null||
           values.SecondaryColor?.Pointer==source.SecondaryColor?.Pointer&&source.SecondaryColor!=null||
           values.TertiaryColor?.Pointer==source.TertiaryColor?.Pointer&&source.TertiaryColor!=null)
            throw new InvalidOperationException("Shared structure palette");
        if(source.PrimaryColor!=null)values.PrimaryColor.CopyFrom(source.PrimaryColor);
        if(source.SecondaryColor!=null)values.SecondaryColor.CopyFrom(source.SecondaryColor);
        if(source.TertiaryColor!=null)values.TertiaryColor.CopyFrom(source.TertiaryColor);
        string main=source.PrimaryColor?.MaterialLink,secondary=source.SecondaryColor?.MaterialLink,trim=source.TertiaryColor?.MaterialLink;
        var cursor=source._baseMaterialMapping.GetEnumerator();
        while(cursor.MoveNext())
        {
            var pair=cursor.Current;
            var before=pair.Value;
            if(before==null)continue;
            var layer=new ArmyPainterMaterial();
            layer.CopyMaterial(before,true,true,true,true,true,true,true);
            layer.Identifier=pair.Key;
            if(layer.Pointer==before.Pointer)throw new InvalidOperationException("Shared paint layer");
            var c=before.Color;
            int slot=ChaosPolicy.Layer(pair.Key,main,secondary,trim,Byte(c.r),Byte(c.g),Byte(c.b));
            if(slot>=0)
            {
                var adjusted=Rgb(colours[slot]);
                adjusted.a=c.a;
                layer.Color=adjusted;
            }
            values.AddBaseMaterial(layer);
        }
        values.SetOverrideStructureColor(Shade.Primary,Rgb(colours[0]));
        values.SetOverrideStructureColor(Shade.Secondary,Rgb(colours[1]));
        values.SetOverrideStructureColor(Shade.Tertiary,Rgb(colours[2]));
        copy.BaseValues=values;
    }
}
