// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;
using BepInEx;
using Obj=UnityEngine.Object;
using Battle=KingArt.BattleLib.Battle;
using Unit=KingArt.BattleLib.Entities.Unit;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;

namespace DoW4UAPort;

// The recruitable gunship has its own converted albedo and bypasses the native HQ painter entirely.
internal static class Gunship
{
    const string Target="unit_cha_thunderhawk";
    const string TextureFile="DoW4.ModKit.Packs/ChaosDaemonsUA/infantry/cha_thunderhawk/Units_SpaceMarines_ThunderhawkGunship.png";
    const string Night="C6787E947C1DE97F70DF155002D09C2D9C350385AAF5A019F869AFFFEEFF00CE";
    const string Workshop="CE86D3C054FFAA884D885995081109730123391EE5B2CCC803E8803A7C075371";
    static readonly Dictionary<object,Fit> leases=new(ReferenceEqualityComparer.Instance);
    static readonly Dictionary<(int,int,int),Texture2D> finishes=new();
    static FieldInfo rule,unit,owner,skin;
    static byte[] original;
    static bool warned;
    sealed class Fit
    {
        internal SkinnedMeshRenderer Renderer;
        internal Material Prior,Applied;
        internal Texture2D Texture;
        internal bool Owned;
    }
    static void Issue(Exception e)
    {
        if(!warned)Plugin.L.LogWarning("Chaos gunship / retaining converted finish / "+e.GetBaseException().Message);
        warned=true;
    }
    static FieldInfo Lookup(Type t,string id)=>AccessTools.Field(t,id)??throw new MissingFieldException(t.Name,id);

    internal static void Attach()
    {
        var t=AccessTools.TypeByName("DoW4.ModKit.Visuals.InfantrySkinLease");
        if(t==null)return;
        rule=Lookup(t,"Rule");
        unit=Lookup(rule.FieldType,"Unit");
        owner=Lookup(t,"Owner");
        skin=Lookup(t,"explicitSkin");
        var add=AccessTools.Method(t,"RouteB");
        var remove=AccessTools.Method(t,"Restore");
        if(add==null||remove==null)return;
        var h=new Harmony(Plugin.Guid+".chaosgunship");
        h.Patch(remove,prefix:new HarmonyMethod(typeof(Gunship),nameof(Restore)){priority=Priority.Last});
        h.Patch(add,postfix:new HarmonyMethod(typeof(Gunship),nameof(Accept)){priority=Priority.First});
    }

    static Texture2D Finish(int[] palette,out bool owned)
    {
        var key=(palette[0],palette[1],palette[2]);
        owned=false;
        if(finishes.TryGetValue(key,out var old)&&old)return old;
        if(original==null)
        {
            byte[] candidate=File.ReadAllBytes(Path.Combine(Paths.PluginPath,TextureFile));
            string sha=Convert.ToHexString(SHA256.HashData(candidate));
            if(sha!=Night&&sha!=Workshop)throw new InvalidDataException("Unsupported albedo version");
            original=candidate;
        }
        var target=new Texture2D(2,2,TextureFormat.RGBA32,true,false);
        try
        {
            if(!ImageConversion.LoadImage(target,original,false)||target.width!=1024||target.height!=1024)
                throw new InvalidDataException("Gunship albedo size");
            var pixels=target.GetPixels32(0);
            for(int i=0;i<pixels.Length;i++)
            {
                Color32 p=pixels[i];
                int next=Armour.Map(p.r,p.g,p.b,palette);
                pixels[i]=new Color32((byte)(next>>16),(byte)(next>>8),(byte)next,p.a);
            }
            target.SetPixels32(pixels,0);
            target.Apply(true,true);
            target.name="AIA / Chaos gunship";
            if(finishes.Count<12)
            {
                Obj.DontDestroyOnLoad(target);
                finishes[key]=target;
            }
            else owned=true;
            return target;
        }
        catch{Obj.Destroy(target);throw;}
    }

    static void Accept(object __instance)
    {
        if(leases.ContainsKey(__instance))return;
        Fit fit=null;
        try
        {
            if((unit.GetValue(rule.GetValue(__instance)) as string)!=Target)return;
            int id=(int)owner.GetValue(__instance);
            var battle=Battle.Instance;
            var participants=battle?._battleParticipantSystem;
            if(participants==null||battle._unitSystem==null||
               !battle._unitSystem.TryGetUnit(id,out Unit actor)||actor==null||actor.Identifier!=Target)return;
            var slot=(Slot)actor.BattleSlotId;
            if(!participants.IsBattleSlotIdValid(slot)||(int)participants.GetFaction(slot)!=ChaosPolicy.Faction)return;
            var r=skin.GetValue(__instance)as SkinnedMeshRenderer;
            if(!r||r.sharedMaterials.Length!=1||!r.sharedMaterial)return;
            var source=r.sharedMaterial;
            string key=source.HasProperty("_BaseColorMap")?"_BaseColorMap":source.HasProperty("_MainTex")?"_MainTex":null;
            if(key==null)return;
            int[] palette=ChaosPaint.Colours(slot);
            fit=new Fit{Renderer=r,Prior=source};
            fit.Texture=Finish(palette,out fit.Owned);
            fit.Applied=new Material(source);
            fit.Applied.SetTexture(key,fit.Texture);
            r.sharedMaterial=fit.Applied;
            leases.Add(__instance,fit);
            Plugin.L.LogInfo("AIA Chaos colours / gunship slot "+(int)slot+" / "+palette[0].ToString("X6")+
                " "+palette[1].ToString("X6")+" "+palette[2].ToString("X6"));
        }
        catch(Exception e)
        {
            if(fit!=null){leases.Remove(__instance);Release(fit);}
            Issue(e);
        }
    }

    static void Release(Fit fit)
    {
        try
        {
            if(fit.Renderer&&fit.Applied&&fit.Renderer.sharedMaterial&&fit.Renderer.sharedMaterial.Pointer==fit.Applied.Pointer)
                fit.Renderer.sharedMaterial=fit.Prior;
            if(fit.Applied)Obj.Destroy(fit.Applied);
            if(fit.Owned&&fit.Texture)Obj.Destroy(fit.Texture);
        }
        catch(Exception e){Issue(e);}
    }
    static void Restore(object __instance)
    {
        if(leases.Remove(__instance,out Fit fit))Release(fit);
    }
}
