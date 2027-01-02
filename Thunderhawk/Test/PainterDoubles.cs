// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Minimal, deterministic stand-ins for the game services used by ChaosPaint. Never a loadable plugin.
using System;
using System.Collections.Generic;
using Colors=Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.SimpleColorType;
using Serialized=Assets.Code.ArmyPainter.Serialization;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using UnityEngine;

namespace UnityEngine
{
    struct Color
    {
        public float r,g,b,a;
        public Color(float red,float green,float blue,float alpha){r=red;g=green;b=blue;a=alpha;}
    }
}
namespace HarmonyLib
{
    class Harmony{internal Harmony(string key){} internal void Patch(object target,object postfix=null,object prefix=null){}}
    class HarmonyMethod{internal int priority; internal HarmonyMethod(Type type,string name){}}
    static class Priority{public const int Last=0,First=800;}
    static class AccessTools
    {
        public static object Method(Type type,string name,Type[] args=null)=>name;
        public static Type TypeByName(string n)=>typeof(DoW4UAPort.Lease);
        public static System.Reflection.FieldInfo Field(Type t,string id)=>t.GetField(id);
    }
}
namespace DoW4UAPort
{
    class Logger
    {
        public void LogInfo(string msg){}
        public void LogWarning(string msg){Problems.Add(msg);}
        internal List<string> Problems=new();
    }
    class Plugin{internal const string Guid="local"; internal static Logger L=new();}
    class Token
    {
        static int serial;
        public IntPtr Pointer=(IntPtr)(++serial);
    }
}
namespace KingArt.BattleLib.Factions
{
    enum BattleSlotId{A=1,B=2,C=3}
    struct LocalFaction
    {
        public bool Dynamic;
        public Slot Id;
        public static explicit operator Slot(LocalFaction f)=>f.Id;
    }
    class ModelSchemeID{public LocalFaction FactionScheme;public string Archetype;}
}
namespace KingArt.BattleLib
{
    class Participants
    {
        public readonly Dictionary<Slot,int> Factions=new();
        public bool IsBattleSlotIdValid(Slot slot)=>Factions.ContainsKey(slot);
        public int GetFaction(Slot slot)=>Factions[slot];
    }
    class Battle:DoW4UAPort.Token
    {
        internal static Battle Instance;
        public Participants _battleParticipantSystem=new();
        public Entities.UnitTable _unitSystem=new();
    }
}
namespace Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter
{
    enum SimpleColorType{Primary,Secondary,Tertiary}
}
namespace Assets.Code.ArmyPainter.Serialization
{
    class ArmyPainterMaterial:DoW4UAPort.Token
    {
        public Color Color;
        public string Identifier;
        public void CopyMaterial(ArmyPainterMaterial other,bool type,bool values,bool texture,bool e1,bool e2,bool e3,bool e4)
        {
            if(!type||!values||!texture||!e1||!e2||!e3||!e4)throw new InvalidOperationException();
            Color=other.Color;
            if(ArmyPainterSchemeBaseValues.Shallow)Pointer=other.Pointer;
        }
    }
    class Map:Dictionary<string,ArmyPainterMaterial>{public IntPtr Pointer=new DoW4UAPort.Token().Pointer;}
    class SlotColor:DoW4UAPort.Token
    {
        public string MaterialLink;
        public SlotColor(string link){MaterialLink=link;}
        public void CopyFrom(SlotColor other)=>MaterialLink=other.MaterialLink;
    }
    class ArmyPainterSchemeBaseValues:DoW4UAPort.Token
    {
        public Map _baseMaterialMapping=new();
        public SlotColor PrimaryColor=new("primary"),SecondaryColor=new("secondary"),TertiaryColor=new("trim");
        readonly Color[] named=new Color[3];
        public static bool Shallow;
        public void AddBaseMaterial(ArmyPainterMaterial m)=>_baseMaterialMapping.Add(m.Identifier,m);
        public ArmyPainterMaterial GetBaseMaterial(string key)=>_baseMaterialMapping[key];
        public Color GetSimpleColor(Colors slot)=>named[(int)slot];
        public void SetOverrideStructureColor(Colors slot,Color c)=>named[(int)slot]=c;
    }
    class ArmyPainterSchemeDecalValues:DoW4UAPort.Token{public string Badge;}
    class ArmyPainterSchemeData:DoW4UAPort.Token
    {
        public string Identifier;
        public int Faction;
        public ArmyPainterSchemeBaseValues BaseValues=new();
        public ArmyPainterSchemeDecalValues DecalValues=new();
        public ArmyPainterSchemeData(){}
        public ArmyPainterSchemeData(ArmyPainterSchemeData input)
        {
            Identifier=input.Identifier;Faction=input.Faction;BaseValues=input.BaseValues;DecalValues=input.DecalValues;
        }
    }
}
namespace Assets.Code.ArmyPainter
{
    class Config{public string SubFactionId;public int ChosenFaction;}
    class ArmyPainterSchemeService:DoW4UAPort.Token
    {
        public Dictionary<Slot,Config> Slots=new();
        public Dictionary<string,Serialized.ArmyPainterSchemeData> Presets=new();
        public bool TryGetBattleSlotConfig(Slot id,out Config cfg)=>Slots.TryGetValue(id,out cfg);
        public bool TryGetScheme(string key,out Serialized.ArmyPainterSchemeData result)=>Presets.TryGetValue(key,out result);
        public bool TryGetArchetypeFaction(string name,out string faction){faction=name=="airport"?"SpaceMarine":"Ork";return true;}
    }
}
