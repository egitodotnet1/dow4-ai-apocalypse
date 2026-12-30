// Copyright (c) 2026 Demeisen. See LICENSE.
// Lightweight setup service double. Tests real Sunreach reconciliation and start logic without Unity.
using System;
using System.Collections.Generic;
using System.Text.Json;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Config.OperatorConfigs;
using Assets.Code;
using Assets.Code.GameSetup;
using KingArt.GameCore;
using Princeps.Ground;

namespace KingArt.BattleLib.Factions { public enum Faction{Neutral,SpaceMarine,Ork,Necron,AdeptusMechanicus,ImperialGuard} public enum BattleSlotId {Slot=1} }
namespace KingArt.BattleLib.Config { public enum ScenarioModifierType{FogOfWar} }
namespace KingArt.BattleLib.Config.OperatorConfigs { public enum AIDifficulty{Medium,VeryHard} public enum AIType {Other,Skirmish} }
namespace KingArt.GameCore { public static class ServiceLocator { public static GameSetupService Service;public static T GetService<T>() where T:class=>Service as T; } }
namespace KingArt.UI.ViewModels { public class ScenarioSetupViewModel{} }
namespace Assets.Code { public enum GameSetupState{Idle,Created,Starting} public enum GameSetupType{Campaign,Skirmish} }
namespace UnityEngine { internal static class Time { public static float unscaledTime; } }
namespace HarmonyLib {
    public static class AccessTools { public static object Method(Type t,string n,Type[] ts)=>new(); }
    public class HarmonyMethod{public HarmonyMethod(Type t,string n){}}
    public class Harmony{public void Patch(object m,HarmonyMethod prefix){}}
}
namespace Princeps.Ground {
    public static class GuardPlan { public static bool Profile; public static bool Available()=>Profile; }
    public static class SunreachPlugin {public static Journal Journal=new();}
    public class Journal { public void LogWarning(string s){} public void LogInfo(string s){} }
}
namespace Assets.Code.GameSetup {
    public class Scenario { public string Identifier=Preset.Map; }
    public class Setup {
        public Scenario Scenario=new();
        public bool IsMultiplayer;
        public GameSetupType SetupType=GameSetupType.Skirmish;
        public IntPtr Pointer=(IntPtr)1;
    }
    public class Options {
        public bool Guard;
        public Faction[] GetAvailableFactionsAsList()=>Guard ? new[]{Faction.Ork,Faction.ImperialGuard,Faction.SpaceMarine} : new[]{Faction.Ork,Faction.SpaceMarine};
    }
    public class Settings { public bool FogOfWarEnabled; }
    public class Slot {
        public int BattleSlotId;
        public int ChosenTeam=3;
        public Faction ChosenFaction=Faction.Necron;
        public AIType AIType;
        public AIDifficulty AIDifficulty;
        public Settings ScenarioModifiersConfig=new();
    }
    public class GameSetupSlot {
        public Options DefaultConfig=new();
        public Slot BattleSetup=new();
        public bool IsOccupiedByLocalPlayer,IsOccupiedByAI,MayChangeStartingPosition=true,CanBePlayedAsHuman=true;
        public bool IsFree=>!IsOccupiedByAI&&!IsOccupiedByLocalPlayer;
        public int[] GetAvailableTeams()=>new[]{1,2};
        public void RemoveAIUser(){ IsOccupiedByAI=false; ++GameSetupService.Changes; }
        public void AssignAIUser(AIType type,AIDifficulty difficulty) { IsOccupiedByAI=true;BattleSetup.AIType=type;BattleSetup.AIDifficulty=difficulty; ++GameSetupService.Changes; }
        public void SwitchFaction(Faction f){ BattleSetup.ChosenFaction=f; ++GameSetupService.Changes; }
        public void ChangeTeam(int team){ BattleSetup.ChosenTeam=team; ++GameSetupService.Changes; }
        public void ChangeAIDifficulty(AIDifficulty d){ BattleSetup.AIDifficulty=d; ++GameSetupService.Changes; }
    }
    public class GameSetupService {
        public static int Changes;
        public Setup CurrentSetup=new();
        public GameSetupState CurrentState=GameSetupState.Created;
        public List<GameSetupSlot> CurrentSetupSlots=new();
        public void ChangeStartingPosition(GameSetupSlot current,BattleSlotId slot) {
            current.IsOccupiedByLocalPlayer=false;
            CurrentSetupSlots.Find(s=>s.BattleSetup.BattleSlotId==(int)slot).IsOccupiedByLocalPlayer=true; ++Changes;
        }
        public void UpdateScenarioModifier(ScenarioModifierType modifier,bool on) {
            foreach(var s in CurrentSetupSlots)s.BattleSetup.ScenarioModifiersConfig.FogOfWarEnabled=on;
            ++Changes;
        }
    }
}
class LobbyProbe {
    static void Need(bool condition,string what){ if(!condition)throw new Exception(what); }
    static int ticks;
    static void Tick() {
        int before=GameSetupService.Changes;
        UnityEngine.Time.unscaledTime+=.4f;
        ConquestLobby.Tick();
        Need(GameSetupService.Changes-before<=1,"one edit per frame");
        ticks++;
    }
    static void Main(){
        int inputs=InputChecks.Run();
        int scenarios=0,repairs=0;
        for(int b=0;b<128;++b)
        {
            bool Flag(int k)=>(b&(1<<k))!=0;
            var s=ServiceLocator.Service=new GameSetupService();
            var w=new GameSetupSlot();
            var e=new GameSetupSlot();
            w.BattleSetup.BattleSlotId=1;e.BattleSetup.BattleSlotId=2;
            w.DefaultConfig.Guard=Flag(0);GuardPlan.Profile=Flag(1);
            w.IsOccupiedByLocalPlayer=Flag(2);e.IsOccupiedByLocalPlayer=!Flag(2);
            var other=Flag(2)?e:w;
            other.IsOccupiedByAI=Flag(3);
            other.BattleSetup.AIType=Flag(4)?AIType.Other:AIType.Skirmish;
            if(Flag(5))s.CurrentSetupSlots.AddRange(new[]{w,e});else s.CurrentSetupSlots.AddRange(new[]{e,w});
            w.BattleSetup.ScenarioModifiersConfig.FogOfWarEnabled=Flag(6);
            s.CurrentSetup.Pointer=(IntPtr)(b+10);
            int baseCount=GameSetupService.Changes;
            s.CurrentSetup.Scenario.Identifier="Highlands_PrismSite_mp_6p_01";Tick();
            Need(ConquestLobby.BeforeStart(),"allow stock");
            s.CurrentSetup.Scenario.Identifier=Preset.Map;
            s.CurrentSetup.IsMultiplayer=true;Tick();Need(!ConquestLobby.BeforeStart(),"multiplayer");
            s.CurrentSetup.IsMultiplayer=false;s.CurrentSetup.SetupType=GameSetupType.Campaign;
            Tick();Need(!ConquestLobby.BeforeStart(),"campaign");
            s.CurrentSetup.SetupType=GameSetupType.Skirmish;s.CurrentState=GameSetupState.Starting;
            Tick();Need(!ConquestLobby.BeforeStart(),"already starting");
            Need(GameSetupService.Changes==baseCount,"non-target mutation");
            s.CurrentState=GameSetupState.Created;
            Need(!ConquestLobby.BeforeStart(),"block until settled");
            for(int i=0;i<18;i++)Tick();
            Need(ConquestLobby.BeforeStart(),"can start");
            Need(w.IsOccupiedByLocalPlayer&&e.IsOccupiedByAI,"placement");
            Need(w.BattleSetup.ChosenFaction==(Flag(0)&&Flag(1)?Faction.ImperialGuard:Faction.SpaceMarine),"home");
            Need(e.BattleSetup.ChosenFaction==Faction.Ork&&e.BattleSetup.AIDifficulty==AIDifficulty.VeryHard,"opposition");
            Need(w.BattleSetup.ChosenTeam==1&&e.BattleSetup.ChosenTeam==2,"teams");
            Need(w.BattleSetup.ScenarioModifiersConfig.FogOfWarEnabled&&e.BattleSetup.ScenarioModifiersConfig.FogOfWarEnabled,"fog");
            int ready=GameSetupService.Changes;
            for(int i=0;i<10;i++)Tick();
            Need(ready==GameSetupService.Changes,"idempotence");
            e.BattleSetup.AIDifficulty=AIDifficulty.Medium;w.BattleSetup.ChosenTeam=2;
            w.BattleSetup.ScenarioModifiersConfig.FogOfWarEnabled=false;
            Need(!ConquestLobby.BeforeStart(),"detect drift");
            for(int i=0;i<5;i++)Tick();
            Need(ConquestLobby.BeforeStart(),"reconcile edits");
            ++repairs;
            s.CurrentSetupSlots.Add(new GameSetupSlot());Tick();
            Need(!ConquestLobby.BeforeStart(),"extra slot");
            ++scenarios;
        }
        Console.WriteLine(JsonSerializer.Serialize(new {inputs,scenarios,repairs,ticks,mutations=GameSetupService.Changes,scope="Real ConquestLobby code on simulated setup services. No native UI or game."}));
    }
}
