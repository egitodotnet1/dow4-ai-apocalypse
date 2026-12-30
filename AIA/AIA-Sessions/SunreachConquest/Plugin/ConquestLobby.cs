// Copyright (c) 2026 Demeisen. See LICENSE and component notices.
using System;
using Assets.Code;
using Assets.Code.GameSetup;
using KingArt.GameCore;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Config.OperatorConfigs;
using KingArt.BattleLib.Factions;
using KingArt.UI.ViewModels;
using HarmonyLib;
using UnityEngine;

namespace Princeps.Ground;

// DW4 owns the menus and start button. Only an already-selected solo Sunreach
// setup is changed. Reconcile one native setting per update, then read it back.
internal static class ConquestLobby
{
    static float next, lastWarning = -10;
    static IntPtr setup;
    static bool acknowledged;
    static float confirmedAt, selectedAt;
    internal static string Hint
    {
        get
        {
            if (setup == IntPtr.Zero) return null;
            if (acknowledged) return Time.unscaledTime - confirmedAt < 5
                ? "SUNREACH   /   Conquest ready     ·     Solo vs Very Hard Orks     ·     Fog on" : null;
            return Time.unscaledTime - selectedAt < 12
                ? "SUNREACH   /   Applying the solo Conquest preset…"
                : "SUNREACH   /   Waiting for two slots. Re-select the map in a fresh solo skirmish.";
        }
    }
    static bool Target(GameSetupService service)
    {
        var s = service?.CurrentSetup;
        return s != null && Preset.Own(s.Scenario?.Identifier, s.IsMultiplayer,
            s.SetupType == GameSetupType.Skirmish);
    }
    // The original Guard setup depends on the optional ModKit faction.
    // A stock installation always gets the native Space Marine planner.
    internal static bool Friendly(Faction faction) =>
        faction is Faction.SpaceMarine or Faction.ImperialGuard;
    static Faction Home(GameSetupSlot slot)
    {
        var options = slot.DefaultConfig.GetAvailableFactionsAsList();
        bool guard = false;
        foreach (var faction in options)
            if (faction == Faction.ImperialGuard) guard = true;
        return Preset.UseGuard(guard, guard && GuardPlan.Available()) ?
            Faction.ImperialGuard : Faction.SpaceMarine;
    }
    static bool Teams(GameSetupSlot slot, int target)
    {
        if ((int)slot.BattleSetup.ChosenTeam == target) return true;
        foreach (var t in slot.GetAvailableTeams())
            if ((int)t == target) { slot.ChangeTeam(t); break; }
        return false;
    }
    internal static void Install(Harmony h)
    {
        var start = AccessTools.Method(typeof(ScenarioSetupViewModel), "StartGame", Type.EmptyTypes)
            ?? throw new MissingMethodException("ScenarioSetupViewModel.StartGame");
        h.Patch(start, prefix: new HarmonyMethod(typeof(ConquestLobby), nameof(BeforeStart)));
    }
    internal static void Tick()
    {
        float now = Time.unscaledTime;
        if (now < next) return;
        next = now + .20f;
        var service = ServiceLocator.GetService<GameSetupService>();
        if (!Target(service) || service.CurrentState != GameSetupState.Created)
        {
            setup = IntPtr.Zero;
            acknowledged = false;
            return;
        }
        var id = service.CurrentSetup.Pointer;
        if (id != setup) { setup = id; acknowledged = false; selectedAt = now; }
        bool ready = Apply(service, true);
        if (!ready)
        {
            if (acknowledged) selectedAt = now;
            next = now + Preset.Settle;
        }
        if (ready && !acknowledged)
        {
            confirmedAt = now;
            SunreachPlugin.Journal.LogInfo("Conquest preset confirmed. Imperial army / Orks / Very Hard / Fog on.");
        }
        acknowledged = ready;
    }
    internal static bool BeforeStart()
    {
        // Never interfere with other maps if the game's service is unavailable.
        GameSetupService service;
        try
        {
            service = ServiceLocator.GetService<GameSetupService>();
            if (service?.CurrentSetup?.Scenario?.Identifier != Preset.Map) return true;
        }
        catch { return true; }
        try
        {
            if (Target(service) && service.CurrentState == GameSetupState.Created && Apply(service, false))
                return true;
            Warn("Sunreach requires a solo skirmish. Wait for the Imperial side and Very Hard Orks, then start again.");
        }
        catch (Exception e) { Warn("Sunreach setup check failed. " + e.GetType().Name); }
        return false;
    }
    internal static void Warn(string text)
    {
        if (Time.unscaledTime - lastWarning < 5) return;
        lastWarning = Time.unscaledTime;
        SunreachPlugin.Journal.LogWarning(text);
    }
    static bool Apply(GameSetupService service, bool repair)
    {
        GameSetupSlot west = null, east = null;
        int local = 0;
        foreach (var slot in service.CurrentSetupSlots)
        {
            if (slot == null || slot.BattleSetup == null) return false;
            int i = (int)slot.BattleSetup.BattleSlotId;
            if (i == 1 && west == null) west = slot;
            else if (i == 2 && east == null) east = slot;
            else return false;
            if (slot.IsOccupiedByLocalPlayer) ++local;
        }
        if (west == null || east == null || local != 1) return false;
        var a = west.BattleSetup;
        var b = east.BattleSetup;
        Faction home = Home(west);
        bool fogA = a.ScenarioModifiersConfig?.FogOfWarEnabled == true;
        bool fogB = b.ScenarioModifiersConfig?.FogOfWarEnabled == true;
        if (Preset.Ready(west.IsOccupiedByLocalPlayer, east.IsOccupiedByAI && b.AIType == AIType.Skirmish,
            a.ChosenFaction == home, b.ChosenFaction == Faction.Ork,
            b.AIDifficulty == AIDifficulty.VeryHard, fogA, fogB, (int)a.ChosenTeam, (int)b.ChosenTeam))
            return true;
        if (!repair) return false;
        if (!west.IsOccupiedByLocalPlayer)
        {
            if (west.IsOccupiedByAI) west.RemoveAIUser();
            else if (west.IsFree && east.IsOccupiedByLocalPlayer && east.MayChangeStartingPosition &&
                     west.CanBePlayedAsHuman) service.ChangeStartingPosition(east, (BattleSlotId)1);
            return false;
        }
        if (east.IsFree) { east.AssignAIUser(AIType.Skirmish, AIDifficulty.VeryHard); return false; }
        if (!east.IsOccupiedByAI) return false;
        if (b.AIType != AIType.Skirmish) { east.RemoveAIUser(); return false; }
        if (a.ChosenFaction != home) { west.SwitchFaction(home); return false; }
        if (b.ChosenFaction != Faction.Ork) { east.SwitchFaction(Faction.Ork); return false; }
        if (b.AIDifficulty != AIDifficulty.VeryHard) { east.ChangeAIDifficulty(AIDifficulty.VeryHard); return false; }
        if (!Teams(west, 1) || !Teams(east, 2)) return false;
        if (!fogA || !fogB) service.UpdateScenarioModifier(ScenarioModifierType.FogOfWar, true);
        return false;
    }
}
