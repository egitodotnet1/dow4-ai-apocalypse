// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Assets.Code.ArmyPainter;
using KingArt.BattleLib;
using KingArt.BattleLib.Entities;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using UnityEngine;

namespace DoW4UAPort;
static class GunshipTrial
{
    const BindingFlags Private=BindingFlags.Static|BindingFlags.NonPublic;
    static void Call(string name,Lease l)=>typeof(Gunship).GetMethod(name,Private).Invoke(null,new object[]{l});
    static FieldInfo Field(string name)=>typeof(Gunship).GetField(name,Private);
    public static object Verify(string[] sources,ArmyPainterSchemeService painter,Action<bool,string> verify)
    {
        Gunship.Attach();
        var results=new List<object>();
        var battle=Battle.Instance;
        var actor=battle._unitSystem.Actors[71]=new Unit{Identifier="unit_cha_thunderhawk",BattleSlotId=(int)Slot.A};
        var l=new Lease();
        var r=l.explicitSkin;
        var shared=r.sharedMaterial;
        var control=new SkinnedMeshRenderer{sharedMaterial=shared};
        var leases=(IDictionary)Field("leases").GetValue(null);
        var cache=(IDictionary)Field("finishes").GetValue(null);
        void Unchanged(string why)
        {
            Call("Accept",l);
            verify(r.sharedMaterial==shared&&shared.Texture==null&&leases.Count==0,why);
        }
        int warnings=Plugin.L.Problems.Count;
        actor.BattleSlotId=(int)Slot.B;
        battle._battleParticipantSystem.Factions[Slot.B]=1;
        Unchanged("native loyalist");
        actor.BattleSlotId=(int)Slot.C;
        Unchanged("unknown slot");
        actor.BattleSlotId=(int)Slot.A;
        l.Owner=999;
        Unchanged("orphaned lease");
        l.Owner=71;
        actor.Identifier="unit_spm_thunderhawk";
        Unchanged("different underlying unit");
        actor.Identifier="unit_cha_thunderhawk";
        l.Rule.Unit="unit_cha_predator";
        Unchanged("another skin");
        l.Rule.Unit=actor.Identifier;
        r.Multiple=true;
        Unchanged("extra materials");
        r.Multiple=false;
        shared.Map="_unknown";
        Unchanged("unknown shader");
        foreach(string path in sources)
        {
            BepInEx.Paths.PluginPath=path;
            Field("original").SetValue(null,null);
            cache.Clear();
            int run=0;
            foreach(var chapter in ChaosPolicy.Profiles)
            {
                shared.Map=run++%2==0?"_MainTex":"_BaseColorMap";
                painter.Slots[Slot.A].SubFactionId=chapter.Key;
                Call("Accept",l);
                var finish=r.sharedMaterial;
                var tex=finish.Texture;
                verify(finish!=shared&&leases.Count==1&&tex!=null&&tex.applied,"new material and texture "+chapter.Key);
                verify(control.sharedMaterial==shared&&control.sharedMaterial.Texture==null,"shared original untouched");
                verify(tex.alphaChanged==0&&tex.width==1024&&tex.height==1024,"alpha retained");
                verify(tex.changed<1048576&&tex.changed>0,"selective recolour");
                Call("Accept",l);
                verify(leases.Count==1&&r.sharedMaterial==finish,"repeat without reallocation");
                Call("Restore",l);
                Call("Restore",l);
                verify(r.sharedMaterial==shared&&leases.Count==0&&finish.closed&&!shared.closed&&!tex.closed,"restore idempotent");
                Call("Accept",l);
                verify(r.sharedMaterial.Texture==tex&&tex.retained,"palette cache");
                var extra=new Material(shared);
                r.sharedMaterial=extra;
                Call("Restore",l);
                verify(r.sharedMaterial==extra&&!extra.closed&&leases.Count==0,"third party material untouched");
                r.sharedMaterial=shared;
                results.Add(new{edition=results.Count/9,profile=chapter.Key,pixels=tex.pixels.Length,
                                tex.changed,tex.opaqueChanged,tex.alphaChanged});
            }
            verify(cache.Count==9,"separate chapter entries");
        }
        verify(Plugin.L.Problems.Count==warnings,"unexpected lease warning");
        return results;
    }
}
