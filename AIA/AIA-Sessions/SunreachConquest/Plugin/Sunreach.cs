// Copyright (c) 2026 Demeisen. See LICENSE and component notices.
using System;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using KingArt.BattleLib;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Factions;
using KingArt.GameCore;
using KingArt.GameLib;
using KingArt.Ui.Public.Services;
using UnityEngine;

[assembly: System.Reflection.AssemblyVersion("0.10.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.10.0.0")]
[assembly: System.Reflection.AssemblyTitle("Sunreach | Conquest")]

namespace Princeps.Ground;

[BepInPlugin(Id, "Sunreach | Conquest", "0.10.0")]
[BepInIncompatibility("local.dow4.aiamap")]
[BepInIncompatibility("local.dow4.aiaterrain")]
[BepInIncompatibility("local.aia.princeps.ground")]
[BepInIncompatibility("aia.princeps.infantry")]
public sealed class SunreachPlugin : BasePlugin
{
    internal const string Id = "net.demeisen.aia.sunreach";
    internal static ManualLogSource Journal;
    internal static string Root { get; private set; }

    public override void Load()
    {
        Journal = Log;
        Root = Path.GetFullPath(Path.GetDirectoryName(typeof(SunreachPlugin).Assembly.Location));
        foreach (var required in new[] { "Map/layout.json", "Map/ua8_ground.bin", "Map/ua8_minimap.png",
            "City/Hull/Assembly.json", "City/Upper.bin.z", "Crew/Origin/Suit/Female/Fitting.mesh",
            "Kit/FlightDeck.vdk", "Kit/Helm.rig" })
            if (!File.Exists(Asset(required)))
                throw new FileNotFoundException("Restore the full AIA.Sunreach folder. Missing " + required);
        var hooks = new Harmony(Id);
        ConquestLobby.Install(hooks);
        ClassInjector.RegisterTypeInIl2Cpp<ConquestHost>();
        DoW4AIATerrain.Plugin.Boot(Log);
        DoW4AIAMap.Plugin.Boot(Log);
        var root = new GameObject(Preset.Title) { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(root);
        root.AddComponent<ConquestHost>();
        Journal.LogInfo("Choose Sunreach | Conquest in a solo skirmish. V for first/third person. Shift+V for RTS.");
    }

    internal static string Asset(string relative) => Path.Combine(Root, relative);
}

public sealed class ConquestHost : MonoBehaviour
{
    // Managed state is shared by Unity's IL2CPP callbacks. Never retain a
    // camera, override, operator or terminal fault across battle generations.
    static Session session;
    static string generation, disabled;
    static float began = -1;
    static float deployedAt = -1;
    static bool skipTips;
    public ConquestHost(IntPtr ptr) : base(ptr) {}

    void Update()
    {
        try { ConquestLobby.Tick(); }
        catch (Exception e) { ConquestLobby.Warn("Lobby unavailable. " + e.GetType().Name); }
        try
        {
            var game = ServiceLocator.GetService<Game>();
            if (game == null || !game.IsBattleRunning || game.IsMultiplayerGame ||
                game.ScenarioConfig?.Identifier != Preset.Map || Battle.Instance == null)
            {
                if (generation != null || session != null) Close();
                generation = disabled = null;
                began = -1;
                return;
            }
            var next = game.BattleGeneration.ToString();
            if (generation != next) { Close(); generation = next; disabled = null; began = -1; }
            if (disabled == next) return;
            if (session == null)
            {
                var ui = ServiceLocator.GetService<IUiStateMachine>();
                if (ui == null || ui.InTransition ||
                    ui.CurrentStateId?.Contains("ingame", StringComparison.OrdinalIgnoreCase) != true ||
                    !Camera.main || !Camera.main.enabled || Time.timeScale <= 0) return;
                var owner = Battle.BattleParticipantSystem;
                var slot = game.LocalPlayerBattleSlotId;
                if (owner == null || (int)slot != 1 || !owner.HasHumanOperator(slot) ||
                    owner.LocalBattleSlotId != slot || !ConquestLobby.Friendly(owner.GetFaction(slot)) ||
                    owner.GetFaction((BattleSlotId)2) != Faction.Ork) return;
                if (began < 0) began = Time.unscaledTime;
                if (Time.unscaledTime - began < 2f) return;
                session = new Session(SunreachPlugin.Root, true, SunreachPlugin.Asset("Crew/Origin"));
                SunreachPlugin.Journal.LogInfo("Preparing Sunreach Conquest.");
            }
            if (!session.PatrolTick()) { disabled = next; Close(); }
            else if (deployedAt < 0 && session.CanDeploy)
            {
                deployedAt = Time.unscaledTime;
                SunreachPlugin.Journal.LogInfo("Sunreach is ready. V deploys. F8 selects a deployment.");
            }
        }
        catch (Exception error) { Fail("battle", error); }
    }
    // A brief, non-interactive hint. A missing IMGUI skin must never prevent
    // a game starting or the player regaining control.
    void OnGUI()
    {
        if (skipTips) return;
        try
        {
            string tip = null;
            if (generation == null) tip = ConquestLobby.Hint;
            else if (disabled == generation) tip = "SUNREACH   /   Conquest stopped. Check BepInEx LogOutput.log.";
            else if (session != null && !session.Playing && Time.timeScale > 0)
            {
                if (deployedAt < 0) tip = "SUNREACH   /   Preparing the Castigator and flight deck…";
                else if (Time.unscaledTime - deployedAt < 12)
                    tip = "CONQUEST     F8   Deployments      V   First / Third person      Shift + V   Command";
            }
            if (tip == null) return;
            float width = Mathf.Min(580, Screen.width - 16);
            if (width > 0) GUI.Box(new Rect((Screen.width - width) * .5f, Screen.height * .12f, width, 30), tip);
        }
        catch (Exception e) { skipTips = true; Record.Fault("status display", e); }
    }
    void LateUpdate()
    {
        try { session?.PatrolView(); }
        catch (Exception error) { Fail("view", error); }
    }
    void OnApplicationFocus(bool focused)
    {
        if (focused) return;
        try { session?.YieldPatrol(); }
        catch (Exception error) { Fail("focus", error); }
    }
    void OnDestroy() => Close();
    void OnApplicationQuit() => Close();
    static void Fail(string area, Exception error)
    {
        if (generation != null) disabled = generation;
        Record.Fault(area, error);
        Close();
    }
    static void Close()
    {
        var prior = session;
        session = null;
        deployedAt = -1;
        try { prior?.EndPatrol(); }
        catch (Exception error) { Record.Fault("handback", error); }
    }
}

internal sealed partial class Session
{
    internal bool CanDeploy => !disposed && titan?.Present == true;
}

internal static class Record
{
    internal static bool Inspect => false;
    [System.Diagnostics.Conditional("SUNREACH_DEVELOPMENT")]
    internal static void Event(string name, string value) {}
    internal static void Fault(string key, Exception error) =>
        SunreachPlugin.Journal?.LogWarning("Sunreach " + key + " | " + error.GetBaseException().Message);
    internal static void Changed(string key, Exception error) =>
        SunreachPlugin.Journal?.LogInfo("Sunreach " + key + " | skipped a changing list");
    internal static bool ListRead(Exception error)
    {
        if (error is not Il2CppInterop.Runtime.Il2CppException) return false;
        var message = error.Message;
        return message.StartsWith("System.ArgumentOutOfRangeException:", StringComparison.Ordinal) &&
            message.Contains("System.Collections.Generic.List" + (char)96 + "1[T].get_Item (System.Int32 index)", StringComparison.Ordinal);
    }
}
