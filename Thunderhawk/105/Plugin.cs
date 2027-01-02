// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Assets.Code.Gameplay.Structures;
namespace DoW4UAPort
{
    [BepInPlugin(Guid, "AI Apocalypse (AIA) helpers", "0.8.105.2")]
    [BepInDependency("dow4.modkit", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "local.dow4.uaport";
        internal static ManualLogSource L;
        internal static string PackDir;
        internal static readonly Dictionary<string, GunSpec> Guns = new Dictionary<string, GunSpec>();
        public override void Load()
        {
            L = Log;
            PackDir = Path.Combine(Paths.PluginPath, "DoW4.ModKit.Packs", "AstraMilitarumUA");
            TitanPaint.Enabled = Config.Bind("Titans", "NativePaint", true,
                "Paint the AIA Titans with the game's own army painter (AIA paint-data catalog in the pack's addressables folder)").Value;
            TitanPaint.TextureLod = Config.Bind("Titans", "PaintArmourLevel", 0,
                "Texture level for the Titans' main armour (body, legs, plates): 0 = full 2048; checked against the game's painter").Value;
            TitanPaint.PartsLod = Config.Bind("Titans", "PaintPartsLevel", 3,
                "Texture level for weapons and machinery: 3 = 512 (God Machines' far level); the game bakes only ~16 full-detail materials").Value;
            TitanPaint.Archetype = Config.Bind("Titans", "PaintArchetype", "",
                "Painter archetype for the Titans' colour scheme; empty = the puppet's own (owner + God Machines Warlord)").Value;
            Guns["bdg_am_earthshaker_s1"] = new GunSpec("buildings/earthshaker_platform/gun.mkmesh", new Vector3(-0.0860f, 0f, 0.1312f), null, "turret_base_JNT");
            Guns["bdg_am_basilisk_magnus_s1"] = new GunSpec("buildings/basilisk_magnus/gun.mkmesh", new Vector3(-0.8677f, 11.2724f, -0.4166f), null, "turret_base_JNT");
            Guns["bdg_am_hbturret_s1"] = new GunSpec("buildings/guard_hbturret/gun.mkmesh", new Vector3(0.0038f, 0.6423f, 0.0003f), null, "turret_Y_JNT", "eff_heavybolter_L,eff_heavybolter_R", 0f);
            try
            {
                var h = new Harmony(Guid + ".instant");
                int n = 0;
                var sco = AccessTools.Method(typeof(KingArt.UI.DataBindingItems.InGameHud.Construction.ConstructionItemViewModel), "SetConstructionOption");
                if (sco != null) { h.Patch(sco, postfix: new HarmonyMethod(typeof(InstantBuild), nameof(InstantBuild.AfterSetOption))); n++; }
                Log.LogInfo($"uaport: instant placement for {string.Join(", ", InstantBuild.Ids)} ({n} hooks)");
            }
            catch (Exception e) { Log.LogError("uaport: instant placement hook failed: " + e.Message); }
            try
            {
                var uv = AccessTools.Method(typeof(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet), "UpdateVisibility");
                if (uv != null) { new Harmony(Guid + ".titans").Patch(uv, postfix: new HarmonyMethod(typeof(TitanStock), nameof(TitanStock.AfterVisibility))); Log.LogInfo("uaport: Titan stock-Knight hiding on"); }
                else Log.LogWarning("uaport: VehicleVisualPuppet.UpdateVisibility not found; Titans may show the stock Knight");
            }
            catch (Exception e) { Log.LogError("uaport: Titan hook failed: " + e.Message); }
            try
            {
                var uf = AccessTools.Method(typeof(Assets.Code.Gameplay.Puppet.RunAndGunVisualPuppet), "UpdateFrame");
                var hz = new Harmony(Guid + ".sizes"); int nz = 0;
                if (uf != null) { hz.Patch(uf, postfix: new HarmonyMethod(typeof(SizeVariety), nameof(SizeVariety.AfterFrame))); nz++; }
                var vf = AccessTools.Method(typeof(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet), "UpdateModelTransform");
                if (vf != null) { hz.Patch(vf, postfix: new HarmonyMethod(typeof(SizeVariety), nameof(SizeVariety.AfterVehicleFrame))); nz++; }
                Log.LogInfo($"uaport: size variety: {nz} of 2 hooks (infantry + vehicle puppets)");
            }
            catch (Exception e) { Log.LogError("uaport: size variety hook failed: " + e.Message); }
            TitanSound.Enabled = Config.Bind("Titans", "Sounds", true,
                "Play each AIA Titan class its own Adeptus Titanicus: Dominus sounds (footsteps, guns, impacts, warhorn, crew voice)").Value;
            try
            {
                if (TitanSound.Enabled)
                {
                    var hs = new Harmony(Guid + ".sounds");
                    var play = AccessTools.Method(typeof(KingArt.Audio.AudioManager), "PlayAudioCollection");
                    if (play != null) hs.Patch(play, prefix: new HarmonyMethod(typeof(TitanSound), nameof(TitanSound.BeforePlay)));
                    var mod = AccessTools.Method(typeof(KingArt.Audio.AbstractSoundModule), "PlayCollection", new[] {
                        typeof(KingArt.Audio.AudioCollection), typeof(KingArt.Audio.SfxType), typeof(Il2CppSystem.Nullable<Vector3>),
                        typeof(UnityEngine.AddressableAssets.AssetReferenceGameObject), typeof(string), typeof(float), typeof(float) });
                    if (mod != null) hs.Patch(mod, prefix: new HarmonyMethod(typeof(TitanSound), nameof(TitanSound.BeforeModulePlay)));
                    var init = AccessTools.Method(typeof(KingArt.Audio.AudioCollectionInstanceHandle), "Init", new[] {
                        typeof(UnityEngine.AddressableAssets.AssetReferenceGameObject), typeof(KingArt.Audio.AudioCollection), typeof(Il2CppSystem.Nullable<Vector3>) });
                    if (init != null) hs.Patch(init, prefix: new HarmonyMethod(typeof(TitanSound), nameof(TitanSound.BeforeHandleInit)));
                    Log.LogInfo($"uaport: Titan sounds on (AudioManager {(play != null ? "yes" : "no")}, sound modules {(mod != null ? "yes" : "no")}, instance handles {(init != null ? "yes" : "no")})");
                    DeathFx.Enabled = Config.Bind("Chaos", "DeathEffects", true, "Plan step 4.4: our daemons die with a stock banishment effect (death_fx in the pack; Nurgle bursts, Horror splits, greater-daemon rifts). false = stock deaths").Value;
                    TangentFix.Enabled = Config.Bind("Chaos", "TangentFix", false, "Test only. Recompute tangents on the allowlisted ModKit skins that have a normal map and no tangents, so the normal map can render. Default off").Value;
                    TangentFix.SetAllow(Config.Bind("Chaos", "TangentFixUnits", "unit_cha_dreadnought,unit_am_kasrkin", "Units whose ModKit skins TangentFix may touch (comma list)").Value);
                    try { var kr = AccessTools.Method(typeof(KingArt.Effects.EffectManager), "HandleKilledReactionImpact"); if (kr != null && DeathFx.Enabled) { hs.Patch(kr, prefix: new HarmonyMethod(typeof(DeathFx), nameof(DeathFx.BeforeKilledImpact))); Log.LogInfo("uaport: death effects: patched the killed-reaction impact"); } }
                    catch (Exception e) { Log.LogWarning("uaport: death effects: patch failed: " + e.Message); }
                    AbilityFx.Enabled = Config.Bind("Chaos", "AbilityEffects", true, "Plan step 4.3: our strikes, storms, superweapon stages and gates show a stock effect where their damage lands, scaled to the hit radius. false = no ability effects").Value;
                    WeaponFxSwap.Enabled = Config.Bind("Chaos", "WeaponFxSwap", true, "Plan step 4.2: Chaos / Daemon units fire the weapon visuals UA's family calls for (muzzle, tracer, impact from another stock visual set), on our units only. false = template visuals").Value;
                    if (WeaponFxSwap.Enabled)
                    {
                        try { var g = AccessTools.PropertyGetter(typeof(Code.Gameplay.Weapons.RangedVisualPuppetWeapon), "VisualRangeWeapon"); if (g != null) { hs.Patch(g, postfix: new HarmonyMethod(typeof(WeaponFxSwap), nameof(WeaponFxSwap.AfterVisualRangeWeapon))); Log.LogInfo("uaport: weapon fx swap: patched the puppet weapon visual getter"); } }
                        catch (Exception e) { Log.LogWarning("uaport: weapon fx swap: patch failed: " + e.Message); }
                        try { var f = AccessTools.Method(typeof(Code.Gameplay.Weapons.VisualPuppetWeaponFactory), "CreateVisualWeapon"); if (f != null) { hs.Patch(f, prefix: new HarmonyMethod(typeof(WeaponFxSwap), nameof(WeaponFxSwap.BeforeCreate)), postfix: new HarmonyMethod(typeof(WeaponFxSwap), nameof(WeaponFxSwap.AfterCreate))); Log.LogInfo("uaport: weapon fx swap: patched the visual weapon factory"); } else Log.LogWarning("uaport: weapon fx swap: factory CreateVisualWeapon not found"); }
                        catch (Exception e) { Log.LogWarning("uaport: weapon fx swap: factory patch failed: " + e.Message); }
                        foreach (var mn in new[] { "UpdateFrame", "UpdateTick" })
                        {
                            try { var u = AccessTools.Method(typeof(Code.Gameplay.Weapons.RangedVisualPuppetWeapon), mn); if (u != null) { hs.Patch(u, prefix: new HarmonyMethod(typeof(WeaponFxSwap), nameof(WeaponFxSwap.BeforeUpdate)), postfix: new HarmonyMethod(typeof(WeaponFxSwap), nameof(WeaponFxSwap.AfterUpdate))); Log.LogInfo($"uaport: weapon fx swap: patched {mn}"); } }
                            catch (Exception e) { Log.LogWarning($"uaport: weapon fx swap: {mn} patch failed: " + e.Message); }
                        }
                    }
                    WeaponFxProbe.Enabled = Config.Bind("Chaos", "WeaponFxProbe", false, "Plan step 4.2 probe: log the game's weapon effect spawns (asset, form, unit model). Logging only; off = no patches").Value;
                    if (WeaponFxProbe.Enabled)
                    {
                        int np = 0;
                        foreach (var m in AccessTools.GetDeclaredMethods(typeof(KingArt.Effects.EffectManager)))
                        {
                            try
                            {
                                var ps = m.GetParameters();
                                if (m.Name.StartsWith("SpawnVisualEffect") && ps.Length >= 2 && ps[0].ParameterType == typeof(UnityEngine.AddressableAssets.AssetReferenceGameObject))
                                {
                                    string pre = ps[1].ParameterType == typeof(Transform) ? nameof(WeaponFxProbe.BeforeSpawnT) : ps[1].ParameterType == typeof(Vector3) ? nameof(WeaponFxProbe.BeforeSpawnV) : null;
                                    if (pre == null) continue;
                                    hs.Patch(m, prefix: new HarmonyMethod(typeof(WeaponFxProbe), pre)); np++; WeaponFxProbe.Forms.Add(m.Name + "(" + string.Join(",", ps.Select(x => x.ParameterType.Name)) + ")");
                                }
                                else if (m.Name == "CreateImpactEffect" && ps.Length == 4) { hs.Patch(m, prefix: new HarmonyMethod(typeof(WeaponFxProbe), nameof(WeaponFxProbe.BeforeImpact))); np++; WeaponFxProbe.Forms.Add("CreateImpactEffect(4)"); }
                            }
                            catch (Exception e) { Log.LogWarning($"uaport: weapon fx probe: patch {m.Name} failed: {e.Message}"); }
                        }
                        foreach (var (mn, pre) in new[] { ("HandleProjectileStarted", nameof(WeaponFxProbe.BeforeProjectile)), ("HandlePersistentWeaponAttackStarted", nameof(WeaponFxProbe.BeforePersistent)), ("HandleHitRangedAttack", nameof(WeaponFxProbe.BeforeHitRanged)) })
                        {
                            try { var m = AccessTools.Method(typeof(KingArt.Effects.EffectManager), mn); if (m != null) { hs.Patch(m, prefix: new HarmonyMethod(typeof(WeaponFxProbe), pre)); np++; WeaponFxProbe.Forms.Add(mn); } }
                            catch (Exception e) { Log.LogWarning($"uaport: weapon fx probe: patch {mn} failed: {e.Message}"); }
                        }
                        Log.LogInfo($"uaport: weapon fx probe ON: {np} patches: {string.Join("; ", WeaponFxProbe.Forms)}");
                    }
                }
            }
            catch (Exception e) { Log.LogError("uaport: Titan sound hook failed: " + e.Message); }
            ChaosPaint.Chapter = ChaosPolicy.Named(Config.Bind("Chaos", "ChaosScheme", "blacklegion",
                "Fallback Chaos paint profile. An explicit Chaos army painter choice wins.").Value) ?? ChaosPolicy.Default;
            try { ChaosPaint.Attach(); Gunship.Attach(); }
            catch (Exception e) { Log.LogError("Chaos colours setup failed " + e.Message); }
            ResearchTuner.Enabled = Config.Bind("Chaos", "UAResearchPrices", true, "Write UA's research prices and times into the Chaos research (ModKit requires them to be free, 60-90 s) and enforce UA's pick-one Marks and multi-research unit requirements").Value;
            ResearchTuner.TimeScale = Config.Bind("Chaos", "ResearchTimeScale", 0.822f, "UA research seconds x this = DoW4 seconds (the Guard calibration)").Value;
            try
            {
                Relic.Enabled = Config.Bind("Chaos", "UARelicResource", true, "UA's relic resource (plan step 2.1b): relic units (Heldrake, Land Raider, Greater Daemons, Angron ...) spend a stock that grows over time; Tier I/II Relics and the Daemon Lab raise it. On since 12-11 (gate passed in T129/T130)").Value;
                Grenades.Enabled = Config.Bind("Chaos", "UAGrenades", true, "UA grenades (plan step 2.3b): DoW4's stock grenade throw stays switched off on Chaos squads until UA's Frag Grenades research, and for good on squads UA gives no grenades (Rubrics, Icon Bearers, Daemons)").Value;
                StripAbilities.Enabled = Config.Bind("Chaos", "UAStripForeignAbilities", true, "Inherited DoW4 damage abilities UA's unit does not have (aia-research-costs.json strip_abilities: the Phobos Captain snipershot on the six Lords) stay switched off on Chaos units (SetAbilityEnabled, TemporarilyLocked). Off = the stock abilities stay usable.").Value;
                ExtraBones.Enabled = Config.Bind("Chaos", "UAExtraBones", true, "Extra skeleton joints. Bones named in aia-research-costs.json extra_bones that the host skeleton lacks are created under their parent just before ModKit binds the skin (prefix on InfantrySkinLease.ResolveBones), then swung each frame. Off = no bones created (a skin that needs one then fails its lease).").Value;
                BuffAuras.Enabled = Config.Bind("Chaos", "UAResearchAuras", true, "UA research auras (plan step 2.4b): Icon Bearer auras, Fear Aura, Warp Scream, Nurgle's Rot and the like reach squads within UA's radius once their research is done (damage taken, weapon damage, regeneration)").Value;
                AbilityGate.Enabled = Config.Bind("Chaos", "UAResearchAbilities", true, "UA abilities switched on by research (plan step 2.4c): ability cards (Worship of Khorne / Slaanesh, Warp Time, Smoke Launchers, Plane Shift) work only after all of UA's research gates, and stock DoW4 abilities are given to squads by UA research (Personal Teleporters -> teleport jump)").Value;
                SimQueue.Enabled = Config.Bind("Chaos", "SimThreadQueue", true, "Run the helpers' ability grants inside the game's simulation tick (prefix on StatsSystem.Update). Off = no ability grants (plan step 2.4c)").Value;
                DamageTaken.Enabled = Config.Bind("Chaos", "UAResearchToughness", true, "UA health and armour research (plan step 2.4a): Chaos squads take UA's research damage factor per hit type through the game's victim-side damage multiplier; health research counts as effective health (the health bar keeps DoW4's number). Turn off if a ModKit update makes its research effects work").Value;
                ResearchDamage.Enabled = Config.Bind("Chaos", "UAResearchDamage", true, "UA weapon research (plan step 2.3a): Chaos squads deal UA's research damage per squad, ranged and melee apart, through the game's own damage multiplier (ModKit's research effects reach no Chaos squad, CB-035). Turn off if a ModKit update makes its research effects work (the two would stack)").Value;
                DamageParity.Enabled = Config.Bind("Chaos", "UADamageParity", false, "Directive 02: Chaos squads deal UA's relative damage per target class (infantry, vehicle, building ...), measured factors per unit and target tag (aia-research-costs.json damage_parity)").Value;
                WeaponSwap.Enabled = Config.Bind("Chaos", "UAWeaponSwaps", true, "UA champion weapon research (plan step 2.3b): Plasma Pistols / Power Swords / Power Fists / Daemonic Fire give squads with a UA champion DoW4's sergeant weapon set, free and instant like UA's swap").Value;
                LeaderGate.Enabled = Config.Bind("Chaos", "UALeaders", true, "UA squad leaders (plan step 2.2b): the leader choices on 11 squads get UA's gates (buildings, tier add-ons) and UA's price (ModKit charges 20-40 R; the helpers the rest)").Value;
                SquadShape.Enabled = Config.Bind("Chaos", "UASquadSize", true, "UA squad sizes (plan step 2.2a): Chaos squads grow from UA's starting size to UA's maximum, one model per UA reinforce time at UA's reinforce price (+ Squad Size Increase, Rapid Mutation, Desecrated Fortress); the Bike only after the Desecrated Fortress").Value;
                Caps.Enabled = Config.Bind("Chaos", "UACaps", true, "UA's squad cap, support cap and per-unit limits for the Chaos faction (plan step 2.1a). Checked where research prices are, so it needs UAResearchPrices on").Value;
                BuildGate.Enabled = Config.Bind("Chaos", "UABuildResearchLocks", true, "UA's research half of building requirements: Desecrated Castle Tier IV, build-menu Chaos Shrine Tier III, Tainted Wall Tier I, Nightmare Altar Daemon Tier IV, Infernal Lab Daemon Tier I (plan step 1.11)").Value;
                if (ResearchTuner.Enabled)
                {
                    ResearchTuner.Load(Path.Combine(Paths.PluginPath, "DoW4.ModKit.Packs", "ChaosDaemonsUA", "aia-research-costs.json"));
                    var hr = new Harmony(Guid + ".research");
                    var srx = AccessTools.Method(typeof(KingArt.BattleLib.Research.Executors.StartResearchCommandExecutor), "Execute");
                    var spx = AccessTools.Method(typeof(KingArt.BattleLib.Control.StartProductionCommandExecutor), "Execute");
                    if (srx != null) hr.Patch(srx, prefix: new HarmonyMethod(typeof(ResearchTuner), nameof(ResearchTuner.BeforeStartResearch)));
                    if (spx != null) hr.Patch(spx, prefix: new HarmonyMethod(typeof(ResearchTuner), nameof(ResearchTuner.BeforeStartProduction)));
                    var scx = AccessTools.Method(typeof(KingArt.BattleLib.Construction.Executors.StartConstructionCommandExecutor), "Execute");
                    if (scx != null && BuildGate.Enabled) hr.Patch(scx, prefix: new HarmonyMethod(typeof(BuildGate), nameof(BuildGate.BeforeStartConstruction)));
                    var sux = AccessTools.Method(typeof(KingArt.BattleLib.Upgrades.Executors.StartUpgradeCommandExecutor), "Execute");
                    if (sux != null && LeaderGate.Enabled) hr.Patch(sux, prefix: new HarmonyMethod(typeof(LeaderGate), nameof(LeaderGate.BeforeStartUpgrade)));
                    var rux = AccessTools.Method(typeof(KingArt.BattleLib.Upgrades.Executors.ReplaceUpgradeCommandExecutor), "Execute");
                    if (rux != null && LeaderGate.Enabled) hr.Patch(rux, prefix: new HarmonyMethod(typeof(LeaderGate), nameof(LeaderGate.BeforeReplaceUpgrade)));
                    Log.LogInfo($"uaport: leader gates {(sux != null && LeaderGate.Enabled ? "on" : "off")} (replace path {(rux != null && LeaderGate.Enabled ? "on" : "off")})");
                    var tdm = AccessTools.Method(typeof(KingArt.BattleLib.OutgoingDamageCalculation), "TryGetDamageMultiplier");
                    if (tdm != null && ResearchDamage.Enabled) hr.Patch(tdm, postfix: new HarmonyMethod(typeof(ResearchDamage), nameof(ResearchDamage.AfterDamageMultiplier)));
                    Log.LogInfo($"uaport: research damage {(tdm != null && ResearchDamage.Enabled ? "on" : "off")}");
                    var adr = AccessTools.Method(typeof(KingArt.BattleLib.Combat.DamageModel), "ApplyDamageTypeResistance");
                    if (adr != null && DamageTaken.Enabled) hr.Patch(adr, postfix: new HarmonyMethod(typeof(DamageTaken), nameof(DamageTaken.AfterTypeResistance)));
                    Log.LogInfo($"uaport: research toughness {(adr != null && DamageTaken.Enabled ? "on" : "off")}");
                    var ssu = AccessTools.Method(typeof(KingArt.BattleLib.Public.Stats.StatsSystem), "Update");
                    if (ssu != null && SimQueue.Enabled) { hr.Patch(ssu, prefix: new HarmonyMethod(typeof(SimQueue), nameof(SimQueue.Drain))); SimQueue.Hooked = true; }
                    Log.LogInfo($"uaport: simulation queue {(SimQueue.Hooked ? "on" : "off")}");
                    Log.LogInfo($"uaport: building research locks {(scx != null && BuildGate.Enabled ? "on" : "off")}");
                    Log.LogInfo($"uaport: research rules {(srx != null ? "on" : "NOT hooked (research)")} / {(spx != null ? "on" : "NOT hooked (production)")}");
                }
            }
            catch (Exception e) { Log.LogError("uaport: research rules hook failed: " + e.Message); }
            PackAI.Enabled = Config.Bind("AI", "DriveChaosAI", true, "Drive AI slots that play the Chaos pack faction (ModKit's own skirmish planner is suspended for pack factions on this game build)").Value;
            PackAI.ReqPerMinute = Config.Bind("AI", "RequisitionPerMinute", 300f, "Requisition the Chaos AI receives per minute").Value;
            PackAI.PowerPerMinute = Config.Bind("AI", "PowerPerMinute", 100f, "Power the Chaos AI receives per minute").Value;
            PackAI.WaveEvery = Config.Bind("AI", "AttackWaveSeconds", 100f, "Seconds between the Chaos AI's attack waves").Value;
            PackAI.WaveMin = Config.Bind("AI", "AttackWaveMinUnits", 6, "Units the Chaos AI gathers before it attacks").Value;
            PackAI.BattleRequests = Config.Bind("AI", "BattleRequests", false, "Send the Chaos AI's build / train / research orders as battle requests (Battle.RequestStart*, as the stock AI does) instead of commands from the local player (plan step 1.10: in T118 the player's selected HQ was deselected)").Value;
            SizeVariety.Enabled = Config.Bind("Chaos", "SizeVariety", true, "Heldrake / Brass Scorpion spawn sizes (18-35 m / 7-18 m) and growth with veterancy").Value;
            WingFlap.Enabled = Config.Bind("Chaos", "WingFlap", true, "Winged flyers flap (his 12-11 report: the Heldrake's wings were rigid): the skin binds each wing to the hidden pilot's shoulder / elbow bones and the helpers beat them each frame").Value;
            HoverTrailOff.Enabled = Config.Bind("Chaos", "HideHostHoverTrails", true, "CB-059b (M2 bug window 12-12): our Chaos tanks borrowed the Repulsor / Gladiator hover hulls; their hover-jet glow, flames, distortion and dust (the TrailRepulsor effect) are switched off on Chaos and Daemon units only. Weapon effects are not under it (T240). false = the host jets show").Value;
            ClawSnap.Enabled = Config.Bind("Chaos", "ClawSnap", true, "Defiler claws move (his 12-11 report, CB-006: the claws were welded to the hull): the skin puts each claw's arm, lower jaw and upper pincer on spare Dunecrawler bones, which the helpers turn every frame - idle sway, gait swing while walking, wind-up and snap with an enemy within 14 m").Value;
            StripUpgrades.Enabled = Config.Bind("Chaos", "StripStockExtras", true, "Stock DoW4 upgrades our clones inherit and UA's units do not have are taken off at spawn (bug window: the Lords were INVISIBLE from spawn through the Phobos Captain's stealth upgrade - concealed 15 m, invisible 40 m, T171)").Value;
            StatsRoute.Enabled = Config.Bind("Chaos", "UAStatsRoute", true, "UA research numbers DoW4 keeps as stats components (speed x1.6 / x1.25 / x1.1, Infiltration stealth 15 / 40 m) are written on the researched units' own stats in the simulation tick (M1 long window: CB-039 speed, CB-041 stealth)").Value;
            WeaponOptions.Enabled = Config.Bind("Chaos", "UAWeaponOptions", true, "UA's squad weapon options bought through ModKit marker choices (LeaderGate gates and charges them): the squad's own DoW4 weapon where one exists (Terminator heavy flamer), else its damage x UA's ratio (plan step 2.10a)").Value;
            try
            {
                var ipu = AccessTools.Method(typeof(KingArt.BattleLib.Upgrades.UpgradeSystem), "InstallPreInstalledUpgrades");
                if (ipu != null && StripUpgrades.Enabled)
                {
                    new Harmony(Guid + ".strippre").Patch(ipu, prefix: new HarmonyMethod(typeof(StripUpgrades), nameof(StripUpgrades.BeforePreinstall)), postfix: new HarmonyMethod(typeof(StripUpgrades), nameof(StripUpgrades.AfterPreinstall)));
                    StripUpgrades.Hooked = true;
                }
                Log.LogInfo($"uaport: strip stock extras {(StripUpgrades.Hooked ? "on (pre-install hook)" : StripUpgrades.Enabled ? "NOT hooked (InstallPreInstalledUpgrades not found)" : "off")}");
            }
            catch (Exception e) { Log.LogError("uaport: strip hook failed: " + e.Message); }
            CommanderRules.HolderEnabled = Config.Bind("Chaos", "UACommanderHolder", true, "UA commander wargear and Hero Levels (plan step 2.7) are bought on a living commander: such a topic is refused while none of its commanders is alive for that player").Value;
            CommanderRules.RefuseEnabled = Config.Bind("Chaos", "UAGrandLord", true, "Units UA retires after a research can no longer be trained (plan step 2.7: no plain Chaos Lord after Grand Lord of Chaos)").Value;
            CommanderRules.ByVeterancy = Config.Bind("Chaos", "UAHeroLevelsByVeterancy", false, "Off (UA's way, plan step 2.7): Hero Levels are bought topics and the strike cards / passive auras tied to them follow those topics. On: the phase-1 stand-in, DoW4 veterancy N = Hero Level N").Value;
            WingFlap.SweepDeg = Config.Bind("Chaos", "WingSweep", 0f, "Degrees the Heldrake's wings are swept back about the body's up axis. 12-12 HIS REPORT (\"the wings on the heldrake are inverted, they're pointing backwards\"): default 0 = the SM2 donor's own forward-reaching blades; 60 was my 12-11 CB-023 sweep. 0 = the old look").Value;
            WingFlap.SweepPivotZ = Config.Bind("Chaos", "WingSweepPivotZ", -0.75f, "Metres along the body from each shoulder pivot to the sweep pivot (- = toward the tail). -0.75 keeps every blade tip behind the shoulders all beat with no wing-root clipping on the wide-shoulder skin (12-11 sweep study)").Value;
            TailWave.Enabled = Config.Bind("Chaos", "TailWave", true, "The Herald of Slaanesh's serpent tail waves (a sideways S runs down it after the animator; his 12-11 animation report, CB-005)").Value;
            Income.Enabled = Config.Bind("Chaos", "UABuildingIncome", true, "UA's power from the Warp Signature (+1 power/s) and the Infernal Lab (+3 power/s) (plan step 1.11)").Value;
            Mines.Enabled = Config.Bind("Chaos", "UAMineFields", true, "UA's Mine Field: enemy infantry within 5 m sets it off, everything within 6 m takes 178 -> 112, 6 blasts 0.8 s apart, then it is spent (plan step 1.11)").Value;
            Barrage.Enabled = Config.Bind("Chaos", "UAStrikes", true, "UA's strike cards: Doombolt, Meteors, Warp Storm, Eye of the Warp, Wall of Fire, Hellmouth, Doom, Doom Blast (plan steps 1.2-1.3)").Value;
            Worship.Enabled = Config.Bind("Chaos", "DaemonWorship", true, "UA's Daemon Worship: once a god is worshipped, the rival god's daemons are held at UA's share of their health (x0.6 / x0.75 / x0.9) (plan step 1.8)").Value;
            Auras.Enabled = Config.Bind("Chaos", "UAAuras", true, "UA's always-on auras: Radiation on Daemon buildings and turrets (after Daemonic Gift 1), passive Corruption round Sorcerers / Daemon Princes at veterancy 5 (plan step 1.7)").Value;
            TurretStorm.Enabled = Config.Bind("Chaos", "DaemonTurretStorm", true, "UA's Daemon turret storm: enemies within 30 m of a Daemon turret take 65 -> 35 every 7 s (plan step 1.3)").Value;
            TurretStorm.NeedsAddon = Config.Bind("Chaos", "DaemonTurretStormNeedsAddon", true, "UA locks the Daemon turrets' warp storm behind the Mini Warp Storm add-on (plan step 2.8); off = the storm runs from the start as before").Value;
            ResearchStructures.Enabled = Config.Bind("Chaos", "UAResearchStructures", true, "UA research that needs a building (plan step 2.8, CB-038: Tier V needs the Desecrated Castle, Projectiles the Greater Sacrificial Circle ...) is refused until the player owns a finished one").Value;
            Barrage.FollowSpare = Config.Bind("Chaos", "UAStrikeFollowSpare", true, "UA strike cards (plan step 2.11): 'follow' cards re-centre every later hit on the squad they struck (Chains of Torment rides on its target); 'spare_caster' cards may land with their caster inside and spare him (the Commander Bomb: UA's Lord walks away during the fuse). Off = fixed-point hits, caster-safe aim").Value;
            Spells.SummonAtCaster = Config.Bind("Chaos", "UASummonAtCaster", true, "UA's Summon Chaos Shrine (plan step 2.11): a building-summon card that names casters needs one alive and places its building beside him (UA range 20 m); off = beside the card's building, like Maledictum Protection").Value;
            Spells.RechargeAtFinish = Config.Bind("Chaos", "UARechargeAtFinish", true, "CB-054 (bug window after plan step 3.2): a recharge card that finishes while its recharge is still running (a second copy ordered while the first was queued) is refunded, not cast. false = the recharge is checked only when a card is ordered").Value;
            BalanceComp.Enabled = Config.Bind("Chaos", "UABalanceCounterScale", true, "CB-034 (M2 bug window): an installed balance mod that changes stock weapon damage (BepInEx\\balance\\applied.txt, this game session only) is undone on Chaos-slot units, weapon by weapon (stock / modded), so AIA keeps UA 1:1; other factions keep the mod. false = AIA units fire the modded weapons").Value;
            BalanceComp.SpeedEnabled = Config.Bind("Chaos", "UABalanceSpeedUndo", true, "CB-070 (Directive 02 step 6): a balance mod that changes a stock model's run speed (applied.txt 'Model <m> _RunSpeed: a -> b', Lore-Accurate Space Marines 5.5 -> 8.8) also speeds our Chaos squads built on that model; on = their MotionSpeed is scaled back by a / b (research speed bonuses still stack on top)").Value;
            ResearchFx.BaseEnabled = Config.Bind("Chaos", "UABaseRegen", true, "CB-071 (Directive 02 step 6): UA's base health regeneration (ebps regeneration_rate, aia-research-costs.json base_regen: Daemon Prince 150 hp/s, Bloodletters 8, Nurglings 2.5, Marines 0.5 per model) healed every second on Chaos squads, on top of research regeneration; off = research regeneration only (before 0.8.97)").Value;
            RiftPortal.Enabled = Config.Bind("Chaos", "InfernalRiftPortal", true, "UA's Summon Infernal Rift Portal cards: the rift opens, holds 4 squads (ModKit transport: Ctrl+Shift+B / Ctrl+Shift+U over it), stands still and closes after ~94 s").Value;
            ClassInjector.RegisterTypeInIl2Cpp<GunTicker>();
            var go = new GameObject("DoW4UAPortTicker");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<GunTicker>();
            var sv = AccessTools.TypeByName("DoW4.ModKit.Visuals.StructureVisuals");
            var show = sv == null ? null : AccessTools.Method(sv, "Show");
            if (show == null || !StructureGuns.Init(sv)) { Log.LogError("uaport: ModKit's StructureVisuals.Show or MkMesh not found; structure guns are off"); return; }
            new Harmony(Guid).Patch(show, postfix: new HarmonyMethod(typeof(StructureGuns), nameof(StructureGuns.AfterShow)));
            Log.LogInfo("uaport: AI Apocalypse (AIA) helpers 0.8.29 loaded; turning guns for " + string.Join(", ", Guns.Keys) +
                        $"; Titan native paint {(TitanPaint.Enabled ? "on" : "off")}" + (TitanPaint.Archetype.Length > 0 ? $" (archetype {TitanPaint.Archetype})" : ""));
        }
    }
    internal static class TitanLook
    {
        const string Prefix = "ModKit vehicle hull unit_am_titan_";
        static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();
        static readonly HashSet<IntPtr> DoneMats = new HashSet<IntPtr>();
        static readonly Dictionary<string, string[]> MkmNames = new Dictionary<string, string[]>();
        static readonly HashSet<string> Seen = new HashSet<string>();
        internal static void Apply(Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || !t.name.StartsWith(Prefix)) continue;
                var mr = t.GetComponent<MeshRenderer>(); if (mr == null) continue;
                string kind = t.name.Substring(Prefix.Length);
                string dir = Path.Combine(Plugin.PackDir, "vehicles", "titans", kind);
                var names = MkmMaterialNames(Path.Combine(dir, kind + ".mkmesh")); if (names == null) continue;
                var mats = mr.sharedMaterials;
                int n = Math.Min(mats.Length, names.Length), maps = 0, newMats = 0;
                if (Seen.Add(kind))
                {
                    var info = new List<string>();
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var m = mats[i]; if (m == null) { info.Add("null"); continue; }
                        info.Add($"{(i < names.Length ? names[i] : "?")}: shader {m.shader?.name}, normal {(m.HasProperty("_NormalMap") && m.GetTexture("_NormalMap") != null ? "yes" : "no")}, mask {(m.HasProperty("_MaskMap") && m.GetTexture("_MaskMap") != null ? "yes" : "no")}, kw [{string.Join(" ", m.shaderKeywords)}]");
                    }
                    Plugin.L.LogInfo($"uaport: Titan look {kind}: renderer {mats.Length} materials, mesh file {names.Length}; as ModKit left them: " + string.Join(" | ", info));
                }
                for (int i = 0; i < n; i++)
                {
                    var m = mats[i]; if (m == null || DoneMats.Contains(m.Pointer)) continue;
                    DoneMats.Add(m.Pointer); newMats++;
                    var nt = Tex(Path.Combine(dir, names[i] + "__normal.png"));
                    if (nt != null) { m.SetTexture("_NormalMap", nt); m.EnableKeyword("_NORMALMAP"); m.EnableKeyword("_NORMALMAP_TANGENT_SPACE"); m.SetFloat("_NormalScale", 1f); maps++; }
                    var mt = Tex(Path.Combine(dir, names[i] + "__hdrpmask.png")) ?? Tex(Path.Combine(dir, names[i] + "__maskmap.png"));
                    if (mt != null)
                    {
                        m.SetTexture("_MaskMap", mt); m.EnableKeyword("_MASKMAP");
                        m.SetFloat("_MetallicRemapMin", 0f); m.SetFloat("_MetallicRemapMax", 1f);
                        m.SetFloat("_SmoothnessRemapMin", 0f); m.SetFloat("_SmoothnessRemapMax", 1f);
                        m.SetFloat("_AORemapMin", 0f); m.SetFloat("_AORemapMax", 1f);
                        maps++;
                    }
                }
                if (newMats > 0)
                    Plugin.L.LogInfo($"uaport: Titan look on {kind}: {maps} map(s) on {newMats} new material(s)" +
                                     (mats.Length != names.Length ? $" (renderer has {mats.Length} materials, mesh file {names.Length})" : ""));
            }
        }
        internal static string[] MkmMaterialNames(string path)
        {
            if (MkmNames.TryGetValue(path, out var cached)) return cached;
            string[] res = null;
            try
            {
                using (var br = new BinaryReader(File.OpenRead(path)))
                {
                    var magic = System.Text.Encoding.ASCII.GetString(br.ReadBytes(4));
                    if (magic == "MKM1")
                    {
                        int nMat = br.ReadInt32();
                        res = new string[nMat];
                        for (int i = 0; i < nMat; i++) { res[i] = Str(br); Str(br); Str(br); br.ReadByte(); }
                    }
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: Titan look: cannot read " + path + ": " + e.Message); }
            MkmNames[path] = res;
            return res;
        }
        static string Str(BinaryReader br) { int len = br.ReadUInt16(); return System.Text.Encoding.UTF8.GetString(br.ReadBytes(len)); }
        internal static Texture2D Tex(string path, bool srgb = false)
        {
            string key = srgb ? "srgb|" + path : path;
            if (Cache.TryGetValue(key, out var cached)) return cached;
            Texture2D tex = null;
            if (File.Exists(path))
            {
                try
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, !srgb);
                    if (ImageConversion.LoadImage(tex, File.ReadAllBytes(path), false))
                    {
                        tex.name = "AIA " + Path.GetFileNameWithoutExtension(path);
                        tex.wrapMode = TextureWrapMode.Repeat; tex.filterMode = FilterMode.Trilinear; tex.anisoLevel = 4;
                        tex.Compress(true);
                        tex.Apply(false, true);
                        UnityEngine.Object.DontDestroyOnLoad(tex);
                    }
                    else tex = null;
                }
                catch (Exception e) { Plugin.L.LogWarning("uaport: Titan look: texture " + path + " failed: " + e.Message); tex = null; }
            }
            Cache[key] = tex;
            return tex;
        }
    }
    internal static class TitanStock
    {
        const string Marker = "ModKit vehicle hull unit_am_titan_";
        static Mesh _empty;
        static Mesh Empty { get { if (_empty == null) { _empty = new Mesh(); _empty.name = "UAPort empty"; UnityEngine.Object.DontDestroyOnLoad(_empty); } return _empty; } }
        static readonly Dictionary<IntPtr, bool> IsTitan = new Dictionary<IntPtr, bool>();
        static readonly HashSet<string> Logged = new HashSet<string>();
        internal static void AfterVisibility(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet __instance)
        {
            try
            {
                var model = __instance?.Model; if (model == null) return;
                var root = model.transform; if (root == null) return;
                if (!IsTitan.TryGetValue(root.Pointer, out var titan))
                {
                    titan = false; string hullName = null;
                    foreach (var t in root.GetComponentsInChildren<Transform>(true))
                        if (t != null && t.name.StartsWith(Marker)) { titan = true; hullName = t.name; break; }
                    if (titan) IsTitan[root.Pointer] = true;
                    if (!titan) { TitanPaint.NoteScheme(__instance, root, false); return; }
                }
                if (!titan) return;
                TitanPaint.NoteScheme(__instance, root, true);
                TitanLook.Apply(root);
                TitanPaint.Request(__instance, root);
                TitanSound.Register(__instance, root);
                int off = 0; var names = new List<string>();
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    var n = r.gameObject.name;
                    if (n.StartsWith("ModKit") || n.StartsWith("UAPort")) continue;
                    bool ours = false;
                    for (var p = r.transform.parent; p != null && p != root; p = p.parent) if (p.name.StartsWith("ModKit") || p.name.StartsWith("UAPort")) { ours = true; break; }
                    if (ours) continue;
                    if (r.TryCast<ParticleSystemRenderer>() != null) continue;
                    if (!r.forceRenderingOff) r.forceRenderingOff = true;
                    var smr = r.TryCast<SkinnedMeshRenderer>();
                    if (smr != null) { if (smr.sharedMesh == null || smr.sharedMesh.Pointer != Empty.Pointer) { smr.sharedMesh = Empty; off++; names.Add(n); } continue; }
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf != null && (mf.sharedMesh == null || mf.sharedMesh.Pointer != Empty.Pointer)) { mf.sharedMesh = Empty; off++; names.Add(n); }
                }
                if (off > 0 && Logged.Add(root.name + "|" + string.Join(",", names)))
                    Plugin.L.LogInfo($"uaport: Titan on '{root.name}': emptied {off} stock renderer(s): {string.Join(", ", names)}");
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: Titan stock hiding failed: " + e.Message); }
        }
    }
    internal static class TitanPaint
    {
        internal static bool Enabled = true;
        internal static string Archetype = "";
        internal static int TextureLod = 0;
        internal static int PartsLod = 3;
        const int MaxInFlight = 4;
        static bool IsMainArmour(string mat) =>
            mat == "19_-_Default" || mat.EndsWith("_Body") || mat.EndsWith("_Legs") || mat.Contains("Armour_plates");
        static int LevelFor(string mat) => IsMainArmour(mat) ? TextureLod : PartsLod;
        static bool LevelsChecked;
        static void CheckLevels(KingArt.Dow.Pool.ModelLODFactory f)
        {
            if (LevelsChecked) return;
            LevelsChecked = true;
            try
            {
                var mats = f.Materials;
                var have = new List<int>();
                int n = mats == null ? 0 : mats.Length;
                for (int i = 0; i < n; i++) if (mats[i] != null) have.Add(i);
                Plugin.L.LogInfo($"uaport: native paint: the game's painter has texture levels [{string.Join(", ", have)}] of {n}");
                int fallback = have.Count > 0 ? have[0] : 0;
                if (!have.Contains(TextureLod)) { Plugin.L.LogWarning($"uaport: native paint: armour level {TextureLod} missing, using {fallback}"); TextureLod = fallback; }
                if (!have.Contains(PartsLod)) { Plugin.L.LogWarning($"uaport: native paint: parts level {PartsLod} missing, using {fallback}"); PartsLod = fallback; }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: native paint: level check failed (" + e.Message + "); using level 0"); TextureLod = PartsLod = 0; }
        }
        const string Prefix = "ModKit vehicle hull unit_am_titan_";
        const string GmPaintGuid = "ba1ad83d4c8a4c349b318f16288ce0a2";
        static string Root;
        static Dictionary<string, string> Guids;
        internal static int CatalogState;
        static UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<UnityEngine.AddressableAssets.ResourceLocators.IResourceLocator> CatalogOp;
        static int GmState;
        static UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<KingArt.Dow.ArmyPainter.ArmyPainterModelData> GmOp;
        static Material GmSource;
        static readonly Dictionary<string, UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<KingArt.Dow.ArmyPainter.ArmyPainterModelData>> DataOps =
            new Dictionary<string, UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<KingArt.Dow.ArmyPainter.ArmyPainterModelData>>();
        static readonly HashSet<string> Prepared = new HashSet<string>();
        static readonly Dictionary<string, Mesh> Parts = new Dictionary<string, Mesh>();
        static readonly HashSet<string> Said = new HashSet<string>();
        sealed class Job
        {
            public MeshRenderer Hull; public int Slot; public string Key, Guid, Kind, Mat, SchemeText;
            public KingArt.BattleLib.Factions.ModelSchemeID Scheme;
            public Il2CppSystem.Threading.Tasks.Task<KingArt.Rendering.DecalBaker.ModelRenderTexture> Bake;
            public Material Painted; public int State;
            public int Retries, Wait;
        }
        static readonly Dictionary<IntPtr, List<Job>> Hulls = new Dictionary<IntPtr, List<Job>>();
        static readonly List<Job> Pending = new List<Job>();
        static int NextSummary;
        static void Once(string key, string msg) { if (Said.Add(key)) Plugin.L.LogInfo(msg); }
        static readonly HashSet<(IntPtr, bool)> SchemeNoted = new HashSet<(IntPtr, bool)>();
        internal static void NoteScheme(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet puppet, Transform root, bool titan)
        {
            if (root == null || SchemeNoted.Count >= 60 || !SchemeNoted.Add((root.Pointer, titan))) return;
            try
            {
                Plugin.L.LogInfo($"uaport: colour scheme of {(titan ? "AIA Titan" : "vehicle")} '{root.name}': {puppet.Model.SchemeID.ToString()}");
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: colour scheme note failed: " + e.Message); }
        }
        static Il2CppSystem.Object Key(string guid) => new Il2CppSystem.Object(Il2CppInterop.Runtime.IL2CPP.ManagedStringToIl2Cpp(guid));
        static KingArt.Dow.Pool.ModelLODFactory Factory;
        static KingArt.Dow.Pool.ModelLODFactory FindFactory(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet puppet)
        {
            try
            {
                var f = KingArt.Dow.Pool.RuntimeModelLODController.ModelLODFactory?.Value;
                if (f != null) { Plugin.L.LogInfo("uaport: native paint: model factory found through the LOD controllers' service"); return f; }
                f = KingArt.Dow.Pool.ModelInstance.ModelFactory?.Value?.TryCast<KingArt.Dow.Pool.ModelFactory>()?._modelLODFactory;
                if (f != null) { Plugin.L.LogInfo("uaport: native paint: model factory found through the model factory service"); return f; }
                f = KingArt.Dow.Pool.Entities.EntityRuntimeModelSystem._instance?._factory;
                if (f != null) Plugin.L.LogInfo("uaport: native paint: model factory found through the entity model system");
                return f;
            }
            catch (Exception e) { Once("findfactory|" + e.Message, "uaport: native paint: factory lookup failed: " + e.Message); return null; }
        }
        internal static void Request(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet puppet, Transform root)
        {
            if (!Enabled || CatalogState < 0) return;
            if (Factory == null) Factory = FindFactory(puppet);
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || !t.name.StartsWith(Prefix)) continue;
                var hull = t.GetComponent<MeshRenderer>(); if (hull == null) continue;
                if (Hulls.TryGetValue(hull.Pointer, out var jobs)) { Keep(hull, jobs); continue; }
                if (!EnsureCatalog()) return;
                string kind = t.name.Substring(Prefix.Length);
                var names = TitanLook.MkmMaterialNames(Path.Combine(Plugin.PackDir, "vehicles", "titans", kind, kind + ".mkmesh"));
                if (names == null) continue;
                var scheme = string.IsNullOrEmpty(Archetype) ? puppet.Model.SchemeID
                                                              : new KingArt.BattleLib.Factions.ModelSchemeID(puppet._visualBattleSlot, Archetype);
                string schemeText = scheme.ToString();
                jobs = new List<Job>();
                for (int i = 0; i < names.Length; i++)
                {
                    string key = kind + "/" + names[i];
                    if (!Guids.TryGetValue(key, out var guid)) continue;
                    var j = new Job { Hull = hull, Slot = i, Key = key, Guid = guid, Kind = kind, Mat = names[i], Scheme = scheme, SchemeText = schemeText };
                    jobs.Add(j); Pending.Add(j);
                }
                Hulls[hull.Pointer] = jobs;
                Plugin.L.LogInfo($"uaport: native paint {kind} on '{root.name}': {jobs.Count} of {names.Length} materials have paint data; scheme {schemeText}");
            }
        }
        static void Keep(MeshRenderer hull, List<Job> jobs)
        {
            Il2CppReferenceArray<Material> mats = null; bool dirty = false;
            foreach (var j in jobs)
            {
                if (j.State != 2 || j.Painted == null) continue;
                if (mats == null) mats = hull.sharedMaterials;
                if (j.Slot < mats.Length && (mats[j.Slot] == null || mats[j.Slot].Pointer != j.Painted.Pointer)) { mats[j.Slot] = j.Painted; dirty = true; }
            }
            if (dirty) hull.sharedMaterials = mats;
        }
        static bool EnsureCatalog()
        {
            if (CatalogState == 2) return true;
            if (CatalogState != 0) return false;
            try
            {
                Root = Path.Combine(Plugin.PackDir, "addressables");
                string cat = Path.Combine(Root, "catalog_aia.bin"), man = Path.Combine(Root, "aia_apdata_manifest.tsv");
                if (!File.Exists(cat) || !File.Exists(man)) { CatalogState = -1; Plugin.L.LogWarning("uaport: native paint off: no AIA catalog in " + Root); return false; }
                Guids = new Dictionary<string, string>();
                foreach (var line in File.ReadAllLines(man))
                {
                    if (line.StartsWith("#")) continue;
                    var p = line.Split('\t'); if (p.Length >= 2) Guids[p[0]] = p[1];
                }
                UnityEngine.AddressableAssets.Initialization.AddressablesRuntimeProperties.SetPropertyValue("AIA.Root", Root.Replace('\\', '/'));
                CatalogOp = UnityEngine.AddressableAssets.Addressables.LoadContentCatalogAsync(cat, false, null);
                CatalogState = 1;
                Plugin.L.LogInfo($"uaport: native paint: loading {cat} ({Guids.Count} paint assets listed)");
            }
            catch (Exception e) { CatalogState = -1; Plugin.L.LogError("uaport: native paint: catalog load failed: " + e); }
            return false;
        }
        internal static void Tick()
        {
            if (!Enabled || CatalogState == 0 || CatalogState < 0) return;
            try
            {
                if (CatalogState == 1)
                {
                    if (!CatalogOp.IsDone) return;
                    if (CatalogOp.Status == UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded)
                    { CatalogState = 2; Plugin.L.LogInfo("uaport: native paint: AIA catalog loaded, locator " + CatalogOp.Result?.LocatorId); }
                    else { CatalogState = -1; Plugin.L.LogError("uaport: native paint: AIA catalog failed: " + CatalogOp.OperationException?.ToString()); return; }
                }
                if (Pending.Count == 0 || !EnsureGmSource()) return;
                var factory = Factory;
                if (factory == null) { Once("nofactory", "uaport: native paint waits: no model factory found on the Titan puppets yet"); return; }
                for (int k = Pending.Count - 1; k >= 0; k--)
                {
                    var j = Pending[k];
                    try { if (Step(j, factory)) Pending.RemoveAt(k); }
                    catch (Exception e) { j.State = -1; Pending.RemoveAt(k); Plugin.L.LogError($"uaport: native paint {j.Key} failed: {e}"); }
                }
                if (Pending.Count > 0 && Time.frameCount >= NextSummary)
                {
                    NextSummary = Time.frameCount + 600;
                    Plugin.L.LogInfo($"uaport: native paint pending at frame {Time.frameCount}: " +
                                     string.Join(", ", Pending.Select(p => $"{p.Key} ({(p.State == 0 ? $"waiting, {p.Retries} tries" : "baking")})")));
                }
            }
            catch (Exception e) { Once("tick|" + e.Message, "uaport: native paint tick failed: " + e); }
        }
        static bool EnsureGmSource()
        {
            if (GmState == 2) return true;
            if (GmState == 0)
            {
                GmOp = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<KingArt.Dow.ArmyPainter.ArmyPainterModelData>(Key(GmPaintGuid));
                GmState = 1;
                return false;
            }
            if (GmState == 1 && GmOp.IsDone)
            {
                var d = GmOp.Status == UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded ? GmOp.Result : null;
                if (d != null && d._material != null)
                {
                    GmSource = d._material; GmState = 2;
                    Plugin.L.LogInfo($"uaport: native paint: source material '{GmSource.name}', shader '{GmSource.shader?.name}', kw [{string.Join(" ", GmSource.shaderKeywords)}]");
                    return true;
                }
                GmState = -1;
                Plugin.L.LogError("uaport: native paint: God Machines' paint data did not load: " + GmOp.OperationException?.ToString());
            }
            if (GmState < 0) Once("nogm", "uaport: native paint stops: no source material");
            return false;
        }
        static bool Step(Job j, KingArt.Dow.Pool.ModelLODFactory factory)
        {
            if (j.State == 0)
            {
                if (!DataOps.TryGetValue(j.Key, out var op))
                {
                    DataOps[j.Key] = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<KingArt.Dow.ArmyPainter.ArmyPainterModelData>(Key(j.Guid));
                    return false;
                }
                if (!op.IsDone) return false;
                var d = op.Status == UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded ? op.Result : null;
                if (d == null) throw new Exception("paint data did not load: " + op.OperationException?.ToString());
                if (Prepared.Add(j.Key)) Prepare(j, d);
                if (j.Wait > 0) { j.Wait--; return false; }
                if (Pending.Count(p => p.State == 1) >= MaxInFlight) return false;
                CheckLevels(factory);
                int level = LevelFor(j.Mat);
                var paintRef = new KingArt.Dow.ArmyPainter.AssetReferenceArmyPainter(j.Guid);
                paintRef._lod = level;
                var desc = new KingArt.Dow.Pool.ModelLODInstanceDescriptor((byte)level, new UnityEngine.AddressableAssets.AssetReferenceGameObject(j.Guid), paintRef);
                j.Bake = factory.ResolveMaterial(j.Scheme, desc);
                if (j.Bake == null)
                {
                    if (++j.Retries > 120) throw new Exception("the factory returned no bake task after 120 tries (~30 s)");
                    j.Wait = 15;
                    return false;
                }
                Plugin.L.LogInfo($"uaport: native paint {j.Key}: bake started at frame {Time.frameCount}, texture level {LevelFor(j.Mat)}" + (j.Retries > 0 ? $" after {j.Retries} retries" : ""));
                j.State = 1;
                return false;
            }
            if (j.State == 1)
            {
                if (j.Bake == null) throw new Exception("the factory returned no bake task");
                if (!j.Bake.IsCompleted) return false;
                if (j.Bake.IsFaulted) throw new Exception("bake faulted: " + j.Bake.Exception?.ToString());
                var rt = j.Bake.Result;
                if (rt == null || rt.Material == null) throw new Exception("the bake gave no material");
                var inst = new Material(rt.Material);
                inst.name = $"AIA {j.Key} painted";
                rt.Apply(inst);
                UnityEngine.Object.DontDestroyOnLoad(inst);
                j.Painted = inst;
                var mats = j.Hull.sharedMaterials;
                if (j.Slot < mats.Length) { mats[j.Slot] = j.Painted; j.Hull.sharedMaterials = mats; }
                j.State = 2;
                Plugin.L.LogInfo($"uaport: native paint {j.Key}: painted for {j.SchemeText} -> '{j.Painted.name}'");
                if (Said.Add("rt|" + j.Key)) Plugin.L.LogInfo($"uaport: native paint {j.Key}: baked maps {DescribeBake(rt, inst)}");
                DescribeModifiers(factory, j.Scheme, j.SchemeText);
                if (j.Key == "warhound/19_-_Default") { Dump(inst.GetTexture("_BaseColorMap"), "aia_warhound_19_baked_base"); Dump(rt.Material.GetTexture("_BaseColorMap"), "aia_warhound_19_source_base"); }
                DescribeStock(j.Hull.transform.root);
                return true;
            }
            return true;
        }
        static string Tx(Texture t) => t == null ? "null" : $"{t.name} {t.width}x{t.height} {t.GetIl2CppType().Name}";
        static Texture2D _flatNormal;
        static Texture2D FlatNormal
        {
            get
            {
                if (_flatNormal != null) return _flatNormal;
                _flatNormal = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = "AIA flat normal" };
                var px = new Il2CppStructArray<Color32>(16);
                for (int i = 0; i < 16; i++) px[i] = new Color32(255, 128, 128, 128);
                _flatNormal.SetPixels32(px);
                _flatNormal.Apply(false, true);
                UnityEngine.Object.DontDestroyOnLoad(_flatNormal);
                return _flatNormal;
            }
        }
        static void DescribeModifiers(KingArt.Dow.Pool.ModelLODFactory f, KingArt.BattleLib.Factions.ModelSchemeID scheme, string schemeText)
        {
            if (!Said.Add("mods|" + schemeText)) return;
            try
            {
                var list = f.GetSchemeModifiers(scheme);
                var names = new List<string>();
                if (list != null)
                {
                    var en = list.GetEnumerator();
                    var ne = en.Cast<Il2CppSystem.Collections.IEnumerator>();
                    while (ne.MoveNext()) { var m = en.Current; names.Add(m == null ? "null" : m.Cast<Il2CppSystem.Object>().GetIl2CppType().FullName); }
                }
                Plugin.L.LogInfo($"uaport: native paint: {names.Count} paint modifier(s) for {schemeText}: {string.Join(", ", names)}");
            }
            catch (Exception ex) { Plugin.L.LogWarning("uaport: native paint: modifier list failed: " + ex.Message); }
        }
        static void Dump(Texture t, string name)
        {
            try
            {
                string dir = Path.Combine(Paths.GameRootPath, "BepInEx", "testrig", "shots");
                if (t == null || !Directory.Exists(dir) || !Said.Add("dump|" + name)) return;
                var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(t, rt);
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0); tex.Apply();
                RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
                var png = ImageConversion.EncodeToPNG(tex);
                var bytes = new byte[png.Length];
                for (int i = 0; i < bytes.Length; i++) bytes[i] = png[i];
                File.WriteAllBytes(Path.Combine(dir, "dump_" + name + ".png"), bytes);
                UnityEngine.Object.Destroy(tex);
                Plugin.L.LogInfo($"uaport: native paint: saved {t.name} ({t.width}x{t.height}) as dump_{name}.png");
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: native paint: dump failed: " + e.Message); }
        }
        static string DescribeBake(KingArt.Rendering.DecalBaker.ModelRenderTexture rt, Material m)
        {
            var names = new Dictionary<int, string>();
            foreach (var n in m.GetTexturePropertyNames()) names[Shader.PropertyToID(n)] = n;
            var props = rt._properties; var texs = rt._textures; var parts = new List<string>();
            int count = Math.Max(props == null ? 0 : props.Length, texs == null ? 0 : texs.Length);
            for (int i = 0; i < count; i++)
            {
                string pn = props != null && i < props.Length ? (names.TryGetValue(props[i], out var s) ? s : "#" + props[i]) : "?";
                parts.Add($"{pn} = {Tx(texs != null && i < texs.Length ? texs[i] : null)}");
            }
            return parts.Count == 0 ? "(none)" : string.Join("; ", parts);
        }
        static bool StockDescribed;
        static void DescribeStock(Transform root)
        {
            if (StockDescribed || root == null) return;
            foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r == null || r.name != "main") continue;
                var m = r.sharedMaterial; if (m == null) continue;
                StockDescribed = true;
                var parts = new List<string>();
                foreach (var n in m.GetTexturePropertyNames()) { var t = m.GetTexture(n); if (t != null) parts.Add($"{n} = {Tx(t)}"); }
                Plugin.L.LogInfo($"uaport: native paint: God Machines' painted 'main' material '{m.name}', kw [{string.Join(" ", m.shaderKeywords)}]: {string.Join("; ", parts)}");
                Dump(m.GetTexture("_BaseColorMap"), "gm_main_painted_base");
                return;
            }
        }
        static void Prepare(Job j, KingArt.Dow.ArmyPainter.ArmyPainterModelData d)
        {
            var src = new Material(GmSource) { name = "AIA " + j.Key };
            string dir = Path.Combine(Plugin.PackDir, "vehicles", "titans", j.Kind);
            var col = TitanLook.Tex(Path.Combine(dir, j.Mat + "__albedo_gm.png"), true) ?? TitanLook.Tex(Path.Combine(dir, j.Mat + "__albedo.png"), true);
            var nrm = TitanLook.Tex(Path.Combine(dir, j.Mat + "__normal_ag.png")) ?? TitanLook.Tex(Path.Combine(dir, j.Mat + "__normal.png"));
            var msk = TitanLook.Tex(Path.Combine(dir, j.Mat + "__hdrpmask_gm.png")) ?? TitanLook.Tex(Path.Combine(dir, j.Mat + "__hdrpmask.png"));
            if (col != null) src.SetTexture("_BaseColorMap", col);
            src.SetTexture("_NormalMap", nrm != null ? nrm : FlatNormal);
            if (msk != null) src.SetTexture("_MaskMap", msk);
            UnityEngine.Object.DontDestroyOnLoad(src);
            d._material = src;
            var mf = j.Hull.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) d._mesh = Part(mf.sharedMesh, j.Slot);
            Plugin.L.LogInfo($"uaport: native paint {j.Key}: paint data '{d.name}' (APid {d._regionMaskTexture?.width}x{d._regionMaskTexture?.height}), " +
                             $"maps colour {(col != null ? "yes" : "no")} normal {(nrm != null ? "yes" : "no")} surface {(msk != null ? "yes" : "no")}, mesh '{d._mesh?.name}'");
        }
        static Mesh Part(Mesh src, int i)
        {
            string k = src.Pointer.ToString() + "/" + i;
            if (Parts.TryGetValue(k, out var m)) return m;
            try
            {
                if (src.subMeshCount <= 1 || !src.isReadable) m = src;
                else
                {
                    m = new Mesh();
                    m.name = src.name + " part " + i;
                    m.indexFormat = src.indexFormat;
                    m.vertices = src.vertices; m.normals = src.normals; m.tangents = src.tangents; m.uv = src.uv;
                    m.SetTriangles(src.GetTriangles(i), 0);
                    m.RecalculateBounds();
                    UnityEngine.Object.DontDestroyOnLoad(m);
                }
            }
            catch (Exception e) { Plugin.L.LogWarning($"uaport: native paint: part {i} of '{src.name}' failed ({e.Message}); using the whole mesh"); m = src; }
            Parts[k] = m;
            return m;
        }
    }
    internal static class TitanSound
    {
        internal static bool Enabled = true;
        const string Prefix = "ModKit vehicle hull unit_am_titan_";
        static int LoadState;
        static Dictionary<string, string> GmRoles;
        static Dictionary<string, Dictionary<string, List<string>>> Sets;
        static Dictionary<string, string> ClipGuids;
        sealed class Titan { public Transform Root; public string Kind; public int Entity; }
        static readonly Dictionary<IntPtr, Titan> Titans = new Dictionary<IntPtr, Titan>();
        static readonly Dictionary<string, KingArt.Audio.AudioCollection> Ours = new Dictionary<string, KingArt.Audio.AudioCollection>();
        static readonly Dictionary<string, int> Swaps = new Dictionary<string, int>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static string LastShooter; static float LastShotTime = -99f;
        static int Diag;
        static KingArt.Selection.SelectionManager Selection;
        static readonly Dictionary<string, float> Radius = new Dictionary<string, float>
            { { "warhound", 18f }, { "reaver", 24f }, { "warlord", 36f }, { "banelord", 36f } };
        internal static void Register(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet puppet, Transform root)
        {
            if (!Enabled || root == null || Titans.ContainsKey(root.Pointer)) return;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name.StartsWith(Prefix))
                {
                    var ti = new Titan { Root = root, Kind = t.name.Substring(Prefix.Length), Entity = puppet.UnitEntityId };
                    Titans[root.Pointer] = ti;
                    if (Said.Add("reg|" + ti.Kind)) Plugin.L.LogInfo($"uaport: sounds: tracking the {ti.Kind} (entity {ti.Entity})");
                    Horns.Add((ti, Time.time + 2f));
                    return;
                }
        }
        static bool EnsureLoaded()
        {
            if (LoadState != 0) return LoadState > 0;
            LoadState = -1;
            try
            {
                string dir = Path.Combine(Plugin.PackDir, "addressables");
                string roles = Path.Combine(dir, "aia_titan_sounds.json"), man = Path.Combine(dir, "aia_audio_manifest.tsv");
                if (!File.Exists(roles) || !File.Exists(man)) { Plugin.L.LogWarning("uaport: sounds off: no role map or clip list in " + dir); return false; }
                using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(roles)))
                {
                    GmRoles = new Dictionary<string, string>();
                    foreach (var p in doc.RootElement.GetProperty("gm_roles").EnumerateObject()) GmRoles[p.Name] = p.Value.GetString();
                    Sets = new Dictionary<string, Dictionary<string, List<string>>>();
                    foreach (var k in doc.RootElement.GetProperty("sets").EnumerateObject())
                    {
                        var r = new Dictionary<string, List<string>>();
                        foreach (var role in k.Value.EnumerateObject()) r[role.Name] = role.Value.EnumerateArray().Select(x => x.GetString()).ToList();
                        Sets[k.Name] = r;
                    }
                }
                ClipGuids = new Dictionary<string, string>();
                foreach (var line in File.ReadAllLines(man))
                {
                    if (line.StartsWith("#")) continue;
                    var p = line.Split('\t'); if (p.Length >= 2) ClipGuids[p[0]] = p[1];
                }
                LoadState = 1;
                Plugin.L.LogInfo($"uaport: sounds: {Sets.Count} Titan classes, {ClipGuids.Count} clips, {GmRoles.Count} God Machines collections to swap");
            }
            catch (Exception e) { Plugin.L.LogError("uaport: sounds: role map failed: " + e.Message); }
            return LoadState > 0;
        }
        static string NearestTitan(Vector3 p)
        {
            string best = null; float bestD = float.MaxValue;
            foreach (var ti in Titans.Values)
            {
                if (ti.Root == null || !ti.Root.gameObject.activeInHierarchy) continue;
                var d = new Vector2(ti.Root.position.x - p.x, ti.Root.position.z - p.z).magnitude;
                if (d < bestD && d <= (Radius.TryGetValue(ti.Kind, out var r) ? r : 30f)) { bestD = d; best = ti.Kind; }
            }
            return best;
        }
        static string SelectedTitan()
        {
            try
            {
                if (Selection == null) Selection = KingArt.Battle.BattleManager._selectionManager?.Value?.TryCast<KingArt.Selection.SelectionManager>();
                if (Selection == null) return null;
                foreach (var ti in Titans.Values)
                    if (ti.Root != null && ti.Root.gameObject.activeInHierarchy && Selection.IsSelected(ti.Entity)) return ti.Kind;
            }
            catch (Exception e) { if (Said.Add("sel|" + e.Message)) Plugin.L.LogWarning("uaport: sounds: selection lookup failed: " + e.Message); }
            return null;
        }
        static KingArt.Audio.AudioCollection Get(string kind, string role, KingArt.Audio.AudioCollection template)
        {
            string key = kind + "|" + role;
            if (Ours.TryGetValue(key, out var c)) return c;
            Ours[key] = null;
            if (!Sets.TryGetValue(kind, out var roles) || !roles.TryGetValue(role, out var names)) return null;
            var list = new Il2CppSystem.Collections.Generic.List<UnityEngine.AddressableAssets.AssetReferenceT<AudioClip>>();
            foreach (var n in names)
                if (ClipGuids.TryGetValue(n, out var guid)) list.Add(new UnityEngine.AddressableAssets.AssetReferenceT<AudioClip>(guid));
            if (list.Count == 0) return null;
            c = KingArt.Audio.AudioCollection.CreateFromTemplate(template, list);
            if (c != null) { c.name = "aia_" + kind + "_" + role; UnityEngine.Object.DontDestroyOnLoad(c); }
            Ours[key] = c;
            Plugin.L.LogInfo($"uaport: sounds: made {kind} {role} from '{template.name}' with {list.Count} clips" + (c == null ? " - FAILED" : ""));
            return c;
        }
        static readonly Dictionary<string, int> Calls = new Dictionary<string, int>();
        static int NextReport;
        static readonly Dictionary<string, int> Names = new Dictionary<string, int>();
        static void Note(string fn, string what, bool hasPos)
        {
            Calls[fn] = Calls.TryGetValue(fn, out var n) ? n + 1 : 1;
            string k = fn + "|" + what;
            Names[k] = Names.TryGetValue(k, out var c) ? c + 1 : 1;
            if (Names[k] == 1) Plugin.L.LogInfo($"uaport: sounds diag: first {fn} '{what}'" + (hasPos ? " at a position" : ""));
        }
        internal static void TickDiag()
        {
            PlayHorns();
            if (Time.frameCount < NextReport) return;
            NextReport = Time.frameCount + 900;
            if (Titans.Count > 0)
                Plugin.L.LogInfo("uaport: sounds diag: calls so far " + (Calls.Count == 0 ? "none" : string.Join(", ", Calls.Select(kv => $"{kv.Key} {kv.Value}"))) +
                                 "; God Machines sounds " + string.Join(", ", Names.Where(kv => kv.Key.Contains("forge_")).Select(kv => $"{kv.Key.Split('|')[1]} x{kv.Value}")) +
                                 $"; AudioListener paused {AudioListener.pause}, volume {AudioListener.volume:0.00}");
        }
        static readonly List<(Titan ti, float at)> Horns = new List<(Titan, float)>();
        static KingArt.Audio.AudioCollection HornTemplate;
        static void PlayHorns()
        {
            if (Horns.Count == 0 || !Enabled || TitanPaint.CatalogState != 2 || !EnsureLoaded()) return;
            for (int i = Horns.Count - 1; i >= 0; i--)
            {
                var (ti, at) = Horns[i];
                if (Time.time < at) continue;
                Horns.RemoveAt(i);
                try
                {
                    if (ti.Root == null || !ti.Root.gameObject.activeInHierarchy) continue;
                    if (HornTemplate == null)
                    {
                        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<KingArt.Audio.AudioCollection>()))
                        {
                            var c = o.TryCast<KingArt.Audio.AudioCollection>();
                            if (c != null && c.name == "forge_coll_warhorn") { HornTemplate = c; break; }
                        }
                        if (HornTemplate == null) { if (Said.Add("nohorn")) Plugin.L.LogWarning("uaport: sounds: God Machines' warhorn collection not loaded; no arrival horns"); continue; }
                    }
                    var ours = Get(ti.Kind, "warhorn", HornTemplate);
                    var mgr = KingArt.Audio.AudioManager.Instance;
                    if (ours == null || mgr == null) continue;
                    mgr.PlayAudioCollection(ours, new Il2CppSystem.Nullable<Vector3>(ti.Root.position), null, 0f, 0f);
                    Plugin.L.LogInfo($"uaport: sounds: the {ti.Kind} blows its Dominus warhorn on arrival");
                }
                catch (Exception e) { if (Said.Add("horn|" + e.Message)) Plugin.L.LogWarning("uaport: sounds: warhorn failed: " + e.Message); }
            }
        }
        internal static void BeforePlay(ref KingArt.Audio.AudioCollection audioCollection, Il2CppSystem.Nullable<Vector3> position) =>
            Swap(ref audioCollection, position, "AudioManager");
        internal static void BeforeModulePlay(ref KingArt.Audio.AudioCollection __0, Il2CppSystem.Nullable<Vector3> __2) =>
            Swap(ref __0, __2, "SoundModule");
        internal static void BeforeHandleInit(ref KingArt.Audio.AudioCollection __1, Il2CppSystem.Nullable<Vector3> __2) =>
            Swap(ref __1, __2, "Handle");
        static void Swap(ref KingArt.Audio.AudioCollection audioCollection, Il2CppSystem.Nullable<Vector3> position, string via)
        {
            try
            {
                Note(via, audioCollection == null ? "null" : audioCollection.name, position != null && position.HasValue);
                if (!Enabled || audioCollection == null || Titans.Count == 0) return;
                string name = audioCollection.name;
                if (!name.StartsWith("forge_")) return;
                bool hasPos = position != null && position.HasValue;
                if (Diag < 40) { Diag++; Plugin.L.LogInfo($"uaport: sounds: '{name}' plays " + (hasPos ? $"at {position.Value}" : "with no position")); }
                if (!EnsureLoaded() || !GmRoles.TryGetValue(name, out var role)) return;
                string kind = hasPos ? NearestTitan(position.Value) : null;
                if (kind == null && role == "arm_impact" && Time.time - LastShotTime < 3f) kind = LastShooter;
                if (kind == null && role.StartsWith("vo_")) kind = SelectedTitan();
                if (kind == null) return;
                var ours = Get(kind, role, audioCollection);
                if (ours == null) return;
                audioCollection = ours;
                if (role == "arm_shoot") { LastShooter = kind; LastShotTime = Time.time; }
                string key = kind + "|" + role;
                Swaps[key] = Swaps.TryGetValue(key, out var n) ? n + 1 : 1;
                if (Swaps[key] == 1 || Swaps[key] % 25 == 0) Plugin.L.LogInfo($"uaport: sounds: '{name}' at the {kind} -> its Dominus {role} (x{Swaps[key]}, via {via})");
            }
            catch (Exception e) { if (Said.Add("play|" + e.Message)) Plugin.L.LogWarning("uaport: sounds: swap failed: " + e); }
        }
    }
    internal static class InstantBuild
    {
        internal static readonly HashSet<string> Ids = new HashSet<string> { "bdg_am_wall_s1", "bdg_am_wall_fortified_s1", "bdg_am_tanktrap_s1",
                                                                            "bdg_cha_wall_s1", "bdg_cha_tanktrap_s1", "bdg_cha_mine_field_s1" };
        static readonly HashSet<string> Logged = new HashSet<string>();
        static readonly KingArt.BattleLib.Systems.StructurePhaseSpawnOption Fin = KingArt.BattleLib.Systems.StructurePhaseSpawnOption.FinishedStructure;
        internal static void AfterSetOption(KingArt.BattleLib.Actors.Construction.ConstructionOptionActor optionActor)
        {
            try
            {
                var oid = optionActor?.Identifier;
                if (oid == null || !Ids.Any(i => oid.EndsWith(i))) return;
                var log = new List<string>();
                int n = Walk(optionActor.ConstructionPlacementEffects, 0, log);
                if (Logged.Add(oid)) Plugin.L.LogInfo($"uaport: {oid}: {n} placement effect(s) set to spawn finished" + (log.Count > 0 ? " (" + string.Join(", ", log) + ")" : ""));
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: instant placement failed: " + e.Message); }
        }
        static int Walk(Il2CppReferenceArray<KingArt.BattleLib.Data.AbstractActionConfigData> arr, int depth, List<string> log)
        {
            if (arr == null || depth > 4) return 0;
            int n = 0;
            for (int i = 0; i < arr.Length; i++)
            {
                var a = arr[i];
                if (a == null) continue;
                var sp = a.TryCast<KingArt.BattleLib.Data.Actions.SpawnStructureActionConfigSimulationData>();
                if (sp != null)
                {
                    if (sp.StructureIdentifier != null && Ids.Contains(sp.StructureIdentifier) && sp.StructurePhase != Fin)
                    { log.Add($"{sp.StructureIdentifier} {sp.StructurePhase} -> {Fin}"); sp.StructurePhase = Fin; n++; }
                    continue;
                }
                var c = a.TryCast<KingArt.BattleLib.Data.Actions.ConditionalActionConfigSimulationData>();
                if (c != null) { n += Walk(c.FulfilledActions, depth + 1, log); n += Walk(c.FailedActions, depth + 1, log); }
            }
            return n;
        }
    }
    public class GunSpec
    {
        public string Mesh; public Vector3 Pivot; public string AimTarget; public string Joint;
        public string[] Muzzles; public float RestYaw;
        public GunSpec(string mesh, Vector3 pivot, string aimTarget = null, string joint = null, string muzzles = null, float restYaw = 0f)
        {
            Mesh = mesh; Pivot = pivot; AimTarget = aimTarget; Joint = joint; RestYaw = restYaw;
            Muzzles = string.IsNullOrEmpty(muzzles) ? null : muzzles.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        }
    }
    internal class Cand
    {
        public Transform T; public Vector3 Axis; public float Yaw0; public string Path;
    }
    internal class Attached
    {
        public string Id; public Transform Root, Vis, Gun; public List<Cand> Cands; public Cand Joint;
        public Transform AimT; public float AimRest; public bool AimRestSet; public float NextAimLog;
        public float NextScan; public float Since;
        public List<Transform> Muzzles; public Transform YawT; public float RestYaw;
    }
    internal static class StructureGuns
    {
        static Type _mk;
        static MethodInfo _get, _matsFor, _firstStock, _scheme;
        static PropertyInfo _meshProp;
        internal static readonly List<Attached> Live = new List<Attached>();
        internal static readonly List<(Transform root, string id, float until)> Pending = new List<(Transform, string, float)>();
        internal static readonly Dictionary<string, string> KnownJoint = new Dictionary<string, string>();
        static readonly HashSet<string> JointsWritten = new HashSet<string>();
        static readonly string[] Hints = { "turret", "aim", "yaw", "barrel", "cannon", "_gun", "gun_", "weapon", "rotat", "swivel", "traverse", "mount" };
        static readonly string[] Body = { "hand", "finger", "thumb", "eff_", "arm", "elbow", "wrist", "shoulder", "clav", "leg", "knee", "foot", "toe",
                                          "hip", "pelvis", "spine", "neck", "head", "jaw", "eye", "brow", "lip", "tongue", "chest", "root_jnt_ik", "ik_" };
        static bool IsBody(string n) { n = n.ToLowerInvariant(); return Body.Any(b => n.Contains(b)); }
        internal static bool Init(Type sv)
        {
            _mk = AccessTools.TypeByName("DoW4.ModKit.Visuals.MkMesh");
            if (_mk == null) return false;
            _get = AccessTools.Method(_mk, "Get", new[] { typeof(string) });
            _meshProp = AccessTools.Property(_mk, "Mesh");
            _matsFor = AccessTools.Method(_mk, "MaterialsFor");
            _firstStock = AccessTools.Method(sv, "FirstStockRenderer");
            _scheme = AccessTools.Method(sv, "GetSchemeColours");
            return _get != null && _meshProp != null && _matsFor != null;
        }
        internal static void AfterShow(StructureVisualInstance __0)
        {
            try
            {
                var inst = __0;
                if (inst == null) return;
                string id = inst.Identifier;
                if (id != null && RiftSpin.Ids.Contains(id) && inst.Root != null) RiftSpin.Add(inst.Root, id);
                if (id == null || !Plugin.Guns.ContainsKey(id)) return;
                var root = inst.Root;
                if (root == null) return;
                if (!TryAttach(root, id)) Pending.Add((root, id, Time.unscaledTime + 15f));
            }
            catch (Exception e) { Plugin.L.LogError("uaport: structure gun (show) failed: " + e); }
        }
        static float YawOf(Vector3 d) => Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        internal static float RelYaw(Transform root, Cand c) => Mathf.DeltaAngle(YawOf(root.forward), YawOf(c.T.TransformDirection(c.Axis)));
        static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent) parts.Add(x.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
        internal static bool TryAttach(Transform root, string id)
        {
            var spec = Plugin.Guns[id];
            Transform vis = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "ModKit visual " + id) { vis = t; break; }
            if (vis == null) return false;
            for (int i = 0; i < vis.childCount; i++)
                if (vis.GetChild(i).name == "UAPort gun") return true;
            var path = Path.Combine(Plugin.PackDir, spec.Mesh.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) { Plugin.L.LogError("uaport: gun mesh missing: " + path); return true; }
            var mk = _get.Invoke(null, new object[] { path });
            var mesh = (Mesh)_meshProp.GetValue(mk);
            object c1 = null, c2 = null, c3 = null;
            try
            {
                var r = _firstStock?.Invoke(null, new object[] { root });
                if (r != null && _scheme != null)
                {
                    var args = new object[] { r, null, null, null };
                    _scheme.Invoke(null, args);
                    c1 = args[1]; c2 = args[2]; c3 = args[3];
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: team colours not read (" + e.Message + "); using the mesh's own"); }
            var mats = (Material[])_matsFor.Invoke(mk, new object[] { c1, c2, c3 });
            var go = new GameObject("UAPort gun");
            go.layer = vis.gameObject.layer;
            go.transform.SetParent(vis, false);
            go.transform.localPosition = spec.Pivot;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new Il2CppReferenceArray<Material>(mats);
            var visR = vis.GetComponent<MeshRenderer>();
            if (visR != null) mr.renderingLayerMask = visR.renderingLayerMask;
            foreach (var an in root.GetComponentsInChildren<Animator>(true))
                try { an.cullingMode = AnimatorCullingMode.AlwaysAnimate; } catch { }
            var a = new Attached { Id = id, Root = root, Vis = vis, Gun = go.transform, Cands = new List<Cand>(), Since = Time.unscaledTime };
            var allPaths = new List<string>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root || t.IsChildOf(vis)) continue;
                allPaths.Add(PathOf(t, root));
                if (IsBody(t.name)) continue;
                Vector3 best = Vector3.forward; float flat = 2f;
                foreach (var ax in new[] { Vector3.forward, Vector3.right, Vector3.up })
                {
                    float y = Mathf.Abs(t.TransformDirection(ax).normalized.y);
                    if (y < flat) { flat = y; best = ax; }
                }
                var c = new Cand { T = t, Axis = best, Path = PathOf(t, root) };
                c.Yaw0 = RelYaw(root, c);
                a.Cands.Add(c);
            }
            try
            {
                var dir = Path.Combine(Paths.BepInExRootPath, "uaport");
                Directory.CreateDirectory(dir);
                var f = Path.Combine(dir, "joints_" + id + ".txt");
                if (JointsWritten.Add(id)) File.WriteAllLines(f, allPaths);
            }
            catch { }
            if (spec.Muzzles != null)
            {
                a.Muzzles = new List<Transform>(); a.RestYaw = spec.RestYaw;
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.IsChildOf(vis)) continue;
                    if (spec.Muzzles.Contains(t.name)) a.Muzzles.Add(t);
                    if (!string.IsNullOrEmpty(spec.Joint) && t.name == spec.Joint) a.YawT = t;
                }
                if (a.Muzzles.Count > 0)
                    Plugin.L.LogInfo($"uaport: {id}: aims at its muzzles ({string.Join(", ", a.Muzzles.Select(m => m.name))}) from '{(a.YawT != null ? a.YawT.name : "the gun pivot")}'");
                else { Plugin.L.LogWarning($"uaport: {id}: none of the muzzles {string.Join(", ", spec.Muzzles)} found; using joint discovery"); a.Muzzles = null; }
            }
            if (KnownJoint.TryGetValue(id, out var jp)) a.Joint = a.Cands.FirstOrDefault(c => c.Path == jp);
            if (!string.IsNullOrEmpty(spec.Joint)) { var named = a.Cands.FirstOrDefault(c => c.T != null && c.T.name == spec.Joint); if (named != null) a.Joint = named; }
            if (!string.IsNullOrEmpty(spec.AimTarget))
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == spec.AimTarget && !t.IsChildOf(vis)) { a.AimT = t; break; }
            if (a.AimT != null) Plugin.L.LogInfo($"uaport: {id}: aims by the position of '{spec.AimTarget}'");
            Live.Add(a);
            Plugin.L.LogInfo($"uaport: {id}: gun attached ({mesh.vertexCount} verts, {mats.Length} materials), watching {a.Cands.Count} stock joints" +
                             (a.Joint != null ? $", follows '{a.Joint.Path}' (known)" : ""));
            return true;
        }
        internal static void Tick()
        {
            float now = Time.unscaledTime;
            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                var p = Pending[i];
                bool done = false;
                try { done = p.root == null || TryAttach(p.root, p.id); } catch (Exception e) { Plugin.L.LogError("uaport: attach retry failed: " + e.Message); done = true; }
                if (done || now > p.until) Pending.RemoveAt(i);
            }
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                var a = Live[i];
                try
                {
                    if (a.Gun == null || a.Root == null || a.Vis == null) { Live.RemoveAt(i); continue; }
                    if (a.Muzzles != null)
                    {
                        Vector3 mid = Vector3.zero; int n = 0;
                        foreach (var m in a.Muzzles) if (m != null) { mid += m.position; n++; }
                        if (n == 0) { a.Muzzles = null; continue; }
                        mid /= n;
                        var d = mid - (a.YawT != null ? a.YawT.position : a.Gun.position); d.y = 0f;
                        if (d.sqrMagnitude > 0.0025f)
                        {
                            float bearing = Mathf.DeltaAngle(YawOf(a.Root.forward), YawOf(d));
                            float myaw = Mathf.DeltaAngle(a.RestYaw, bearing);
                            a.Gun.localRotation = Quaternion.Euler(0f, myaw, 0f);
                            if (now - a.Since < 30f && now >= a.NextAimLog) { a.NextAimLog = now + 2f; Plugin.L.LogInfo($"uaport: {a.Id}: muzzle bearing {bearing:0} (vs the structure's forward), gun yaw {myaw:0}"); }
                        }
                        continue;
                    }
                    if (a.AimT != null)
                    {
                        var d = a.AimT.position - a.Gun.position; d.y = 0f;
                        if (d.sqrMagnitude > 0.25f)
                        {
                            float bearing = Mathf.DeltaAngle(YawOf(a.Root.forward), YawOf(d));
                            if (!a.AimRestSet) { a.AimRest = bearing; a.AimRestSet = true; Plugin.L.LogInfo($"uaport: {a.Id}: aim point rest bearing {bearing:0} deg, {d.magnitude:0.0} m from the gun"); }
                            float ayaw = Mathf.DeltaAngle(a.AimRest, bearing);
                            a.Gun.localRotation = Quaternion.Euler(0f, ayaw, 0f);
                            if (now >= a.NextAimLog) { a.NextAimLog = now + 2f; Plugin.L.LogInfo($"uaport: {a.Id}: aim point bearing {bearing:0}, gun yaw {ayaw:0}, {d.magnitude:0.0} m"); }
                        }
                        continue;
                    }
                    if (a.Joint == null)
                    {
                        if (now < a.NextScan) continue;
                        a.NextScan = now + 0.25f;
                        Cand top = null, hinted = null; float topD = 0, hintD = 0;
                        foreach (var c in a.Cands)
                        {
                            if (c.T == null) continue;
                            float d = Mathf.Abs(Mathf.DeltaAngle(c.Yaw0, RelYaw(a.Root, c)));
                            if (d > topD) { topD = d; top = c; }
                            var n = c.T.name.ToLowerInvariant();
                            if (Hints.Any(h => n.Contains(h)) && d > hintD) { hintD = d; hinted = c; }
                        }
                        Cand pick = hintD > 2f ? hinted : (topD > 6f ? top : null);
                        if (pick != null)
                        {
                            a.Joint = pick; KnownJoint[a.Id] = pick.Path;
                            var movers = a.Cands.Where(c => c.T != null)
                                .Select(c => (c, d: Mathf.Abs(Mathf.DeltaAngle(c.Yaw0, RelYaw(a.Root, c)))))
                                .OrderByDescending(x => x.d).Take(5).Select(x => $"{x.c.Path} {x.d:0}deg");
                            Plugin.L.LogInfo($"uaport: {a.Id}: gun now follows '{pick.Path}' (turned {Mathf.Abs(Mathf.DeltaAngle(pick.Yaw0, RelYaw(a.Root, pick))):0} deg after {now - a.Since:0} s); top movers: {string.Join(", ", movers)}");
                        }
                        continue;
                    }
                    if (a.Joint.T == null) { a.Joint = null; continue; }
                    float yaw = Mathf.DeltaAngle(a.Joint.Yaw0, RelYaw(a.Root, a.Joint));
                    a.Gun.localRotation = Quaternion.Euler(0f, yaw, 0f);
                }
                catch (Exception e) { Plugin.L.LogError("uaport: gun tick failed for " + a.Id + ": " + e.Message); Live.RemoveAt(i); }
            }
        }
    }
    public class GunTicker : MonoBehaviour
    {
        public GunTicker(IntPtr p) : base(p) { }
        void Update() { ClawSnap.Trace(); StructureGuns.Tick(); TitanPaint.Tick(); TitanSound.TickDiag(); ResearchTuner.Tick(); Spells.Tick(); Barrage.Tick(); TurretStorm.Tick(); Auras.Tick(); Worship.Tick(); Income.Tick(); Mines.Tick(); RiftPortal.Tick(); RiftSpin.Tick(); StockExtras.Tick(); ShrineAura.Tick(); ResearchFx.Tick(); Relic.Tick(); SquadShape.Tick(); LeaderGate.Tick(); Grenades.Tick(); WeaponSwap.Tick(); BuffAuras.Tick(); BuffAuras.HoldTick(); AbilityGate.Tick(); StripUpgrades.Tick(); StripAbilities.Tick(); StatsRoute.Tick(); WeaponOptions.Tick(); SimQueue.Flush(); ResearchDamage.Tick(); DamageTaken.Tick(); SizeVariety.Tick(); PackAI.Tick(); }
        void LateUpdate() { SizeVariety.Late(); WingFlap.Late(); TailWave.Late(); ClawSnap.Late(); ExtraBones.Late(); DeathFx.Tick(); TangentFix.Tick(); }
    }
    internal static class TailWave
    {
        internal static bool Enabled = true;
        sealed class Cfg { public string[] Bones = new string[0]; public float Amp = 5f, AmpMove = 9f, Hz = 0.5f, HzMove = 1.0f, Lag = 0.8f; }
        static readonly Dictionary<string, Cfg> Kinds = new Dictionary<string, Cfg>();
        sealed class St { public Cfg C; public Transform Model; public Transform[] B; public Quaternion[] Base, Wrote; public bool[] Has; public float Phase, Born, Speed, LastT; public Vector3 LastPos; public bool Bad; public int Fails; }
        static readonly Dictionary<int, St> Live = new Dictionary<int, St>();
        static readonly HashSet<int> Skip = new HashSet<int>();
        static IntPtr _battle; static bool _said;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("tail_wave", out var w)) return;
            foreach (var u in w.EnumerateObject())
            {
                var c = new Cfg { Bones = u.Value.GetProperty("bones").EnumerateArray().Select(x => x.GetString()).ToArray() };
                if (u.Value.TryGetProperty("amp", out var a)) c.Amp = a.GetSingle();
                if (u.Value.TryGetProperty("amp_move", out var am)) c.AmpMove = am.GetSingle();
                Kinds[u.Name] = c;
            }
            Plugin.L.LogInfo($"uaport: tail wave: {string.Join(", ", Kinds.Select(k => $"{k.Key} ({k.Value.Bones.Length} joints)"))}" + (Enabled ? "" : " (TailWave off)"));
        }
        internal static void Note(int uid, Transform model)
        {
            if (!Enabled || Kinds.Count == 0 || model == null || Skip.Contains(uid)) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b != null && b.Pointer != _battle) { _battle = b.Pointer; Live.Clear(); Skip.Clear(); }
            if (Live.TryGetValue(uid, out var st)) { st.Model = model; return; }
            KingArt.BattleLib.Entities.Unit u;
            if (b?._unitSystem == null || !b._unitSystem.TryGetUnit(uid, out u) || u == null) return;
            if (u.Identifier == null || !Kinds.TryGetValue(u.Identifier, out var c)) { Skip.Add(uid); return; }
            Live[uid] = new St { C = c, Model = model, Born = Time.time, LastT = Time.time, LastPos = model.position, Phase = (uid * 0.6180339f % 1f) * 6.2832f };
        }
        internal static void Late()
        {
            if (!Enabled || Live.Count == 0) return;
            foreach (var kv in Live)
            {
                var st = kv.Value;
                try
                {
                    if (st.Bad || st.Model == null || Time.time - st.Born < 2f) continue;
                    if (st.B != null && st.B.Any(t => t == null)) st.B = null;
                    if (st.B == null)
                    {
                        var all = st.Model.GetComponentsInChildren<Transform>(true);
                        Transform Find(string n) { foreach (var t in all) if (t != null && t.name == n) return t; return null; }
                        st.B = st.C.Bones.Select(Find).ToArray();
                        if (st.B.Any(t => t == null))
                        {
                            int found = st.B.Count(t => t != null); st.B = null;
                            if (++st.Fails >= 120) { st.Bad = true; Plugin.L.LogWarning($"uaport: tail wave: unit #{kv.Key}: bones missing ({found}/{st.C.Bones.Length} found)"); }
                            continue;
                        }
                        st.Fails = 0;
                        st.Base = new Quaternion[st.B.Length]; st.Wrote = new Quaternion[st.B.Length]; st.Has = new bool[st.B.Length];
                        if (!_said) { _said = true; Plugin.L.LogInfo($"uaport: tail wave: unit #{kv.Key} waves {st.B.Length} joints ({string.Join(", ", st.C.Bones)})"); }
                    }
                    float dt = Time.time - st.LastT;
                    if (dt > 0.05f)
                    {
                        float v = (st.Model.position - st.LastPos).magnitude / dt;
                        st.Speed = Mathf.Lerp(st.Speed, v, 0.35f); st.LastPos = st.Model.position; st.LastT = Time.time;
                    }
                    float mv = Mathf.Clamp01((st.Speed - 0.5f) / 3f);
                    float amp = Mathf.Lerp(st.C.Amp, st.C.AmpMove, mv), hz = Mathf.Lerp(st.C.Hz, st.C.HzMove, mv);
                    float ph = Time.time * hz * 6.2832f + st.Phase;
                    Vector3 up = st.Model.up;
                    for (int i = 0; i < st.B.Length; i++)
                    {
                        var bone = st.B[i];
                        var cur = bone.localRotation;
                        if (st.Has[i] && Quaternion.Angle(cur, st.Wrote[i]) < 0.01f) cur = st.Base[i];
                        st.Base[i] = cur; bone.localRotation = cur;
                        bone.rotation = Quaternion.AngleAxis(amp * Mathf.Sin(ph - st.C.Lag * i), up) * bone.rotation;
                        st.Wrote[i] = bone.localRotation; st.Has[i] = true;
                    }
                }
                catch (Exception e)
                {
                    st.B = null;
                    if (++st.Fails >= 120) { st.Bad = true; Plugin.L.LogWarning($"uaport: tail wave: unit #{kv.Key} stopped after repeated errors: {e.Message}"); }
                    else if (st.Fails == 1) Plugin.L.LogInfo($"uaport: tail wave: unit #{kv.Key} error (bones looked up again): {e.Message}");
                }
            }
        }
    }
    internal static class ClawSnap
    {
        internal static bool Enabled = true;
        sealed class Part { public string Side = "L", Kind = "arm", Bone = ""; public Vector3 Pivot, Axis = Vector3.right, Axis2 = Vector3.up; public Matrix4x4 BindInv; public float[,] Lo = new float[3, 2], Hi = new float[3, 2]; }
        sealed class Rig { public string Hip = "hip_JNT"; public Matrix4x4 BindHip; public List<Part> Parts = new List<Part>(); public float[] Periods = { 3.0f, 0.67f, 1.5f }; }
        static readonly Dictionary<string, Rig> Rigs = new Dictionary<string, Rig>();
        sealed class St { public Rig R; public Transform Model, Hip; public Transform[] B; public float Phase, Born, Speed, LastT, NextFoe, Fight, Alert; public Vector3 LastPos; public bool Bad; public int Fails, Slot, FoeLvl;
                          public float NearD = -1f, LWalk, LIdle, NextTrace; public int NearId, NearN; public string NearIdent = ""; public Vector3[] WPos;
                          public List<Low> Lows; public bool LowTried; public float NextLowTry; public int LowFails; public Transform[] Legs;
                          public int HitCount; public float LastHitT = -99f, ClampS = 1f;
                          public Matrix4x4[] PW; public Vector3[][] Ext; public float ClampL = 1f, ClampR = 1f, NextExtTry;
                          public bool Sparta; public int State = -1, TargetId; public float TargetD = -1f, NextSig;
                          public bool Intent; public float EdgeD = -1f; public string Cause = "none"; public int StrikeT;
                          public float UnL, UnR, ClL, ClR, RchUnL, RchUnR, RchClL, RchClR, PhL, PhR; public int TgtBeh = -9, TgtUb = -9, UbMelee = -9, UbFight = -1; public string TKind = "none", SurveyText = "";
                          public float MyR = -1f, NearC = -1f, NearR = -1f; public int NearM; public Vector3 SpatPos, NearDir; public float[] Proj = new float[6]; public float Bearing;
                          public int HoldT, WRaw = -1, WSq, OSq = -1; public float HoldUntil, LastNamedT = -99f; public string TSrc = "none", CancelWhy = "-";
                          public Vector3[] Tip; public float TipUnL, TipUnR, TipClL, TipClR, TipRchL, TipRchR; public int SigSeq, TrSeq; }
        static void BuildExtremes(St st)
        {
            st.NextExtTry = Time.time + 1f;
            var dirs = new List<Vector3> { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            for (int sx = -1; sx <= 1; sx += 2) for (int sy = -1; sy <= 1; sy += 2) for (int sz = -1; sz <= 1; sz += 2) dirs.Add(new Vector3(sx, sy, sz).normalized);
            var ext = new Vector3[st.R.Parts.Count][]; int found = 0;
            foreach (var smr in st.Model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr?.sharedMesh; if (mesh == null || !mesh.isReadable) continue;
                var bones = smr.bones; var bp = mesh.bindposes; var bw = mesh.boneWeights; var vs = mesh.vertices;
                if (bones == null || bp == null || bw == null || vs == null || bw.Length != vs.Length) continue;
                for (int k = 0; k < st.R.Parts.Count; k++)
                {
                    if (ext[k] != null || st.B == null || k >= st.B.Length || st.B[k] == null) continue;
                    int bi = -1; for (int j = 0; j < bones.Length; j++) if (bones[j] == st.B[k]) { bi = j; break; }
                    if (bi < 0 || bi >= bp.Length) continue;
                    var best = new Vector3[dirs.Count]; var bd = new float[dirs.Count]; for (int d = 0; d < bd.Length; d++) bd[d] = float.MinValue;
                    int n = 0;
                    for (int i = 0; i < vs.Length; i++)
                    {
                        var w = bw[i]; if (w.boneIndex0 != bi || w.weight0 < 0.99f) continue;
                        var p = bp[bi].MultiplyPoint3x4(vs[i]); n++;
                        for (int d = 0; d < dirs.Count; d++) { float v = Vector3.Dot(p, dirs[d]); if (v > bd[d]) { bd[d] = v; best[d] = p; } }
                    }
                    if (n > 0)
                    {
                        ext[k] = best.Distinct().ToArray(); found++;
                        if (st.Tip == null || st.Tip.Length != st.R.Parts.Count) st.Tip = new Vector3[st.R.Parts.Count];
                        var pts = new List<Vector3>(); var ids = new List<int>(); int farId = -1; float far = -1f;
                        for (int i = 0; i < vs.Length; i++) { var w = bw[i]; if (w.boneIndex0 != bi || w.weight0 < 0.99f) continue; var p = bp[bi].MultiplyPoint3x4(vs[i]); pts.Add(p); ids.Add(i); if (p.sqrMagnitude > far) { far = p.sqrMagnitude; farId = i; } }
                        var cen = Vector3.zero; foreach (var p in pts) cen += p; cen /= pts.Count;
                        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
                        foreach (var p in pts) { var q = p - cen; xx += q.x * q.x; xy += q.x * q.y; xz += q.x * q.z; yy += q.y * q.y; yz += q.y * q.z; zz += q.z * q.z; }
                        var ax = new Vector3(1f, 1f, 1f).normalized;
                        for (int it = 0; it < 50; it++) { var nx = new Vector3(xx * ax.x + xy * ax.y + xz * ax.z, xy * ax.x + yy * ax.y + yz * ax.z, xz * ax.x + yz * ax.y + zz * ax.z); if (nx.sqrMagnitude < 1e-12f) break; ax = nx.normalized; }
                        float tmin = float.MaxValue, tmax = float.MinValue; int imin = 0, imax = 0;
                        for (int j = 0; j < pts.Count; j++) { float tt = Vector3.Dot(pts[j], ax); if (tt > tmax) { tmax = tt; imax = j; } if (tt < tmin) { tmin = tt; imin = j; } }
                        int pick = Mathf.Abs(tmax) >= Mathf.Abs(tmin) ? imax : imin;
                        st.Tip[k] = pts[pick];
                        if (TraceOn && st.R.Parts[k].Kind == "jaw")
                            Plugin.L.LogInfo(string.Format(System.Globalization.CultureInfo.InvariantCulture, "uaport: claw trace landmark #{0} {1} {2}: long-axis far end = vertex {3} of mesh '{4}' ({5} v, renderer '{6}'), bone space ({7:0.000}, {8:0.000}, {9:0.000}); axis length {10:0.000} m; old cr2 pick (farthest from the bone origin) = vertex {11}; {12} fully bound vertices",
                                st.Model.GetInstanceID(), st.R.Parts[k].Side, st.R.Parts[k].Bone, ids[pick], mesh.name, vs.Length, smr.name, st.Tip[k].x, st.Tip[k].y, st.Tip[k].z, tmax - tmin, farId, pts.Count));
                    }
                }
            }
            if (found > 0) { st.Ext = ext; Plugin.L.LogInfo($"uaport: claw snap: ground clamp ready ({found}/{st.R.Parts.Count} claw parts, {ext.Where(e => e != null).Sum(e => e.Length)} extreme points)"); }
        }
        static readonly System.Collections.Concurrent.ConcurrentDictionary<int, int> MeleeHits = new System.Collections.Concurrent.ConcurrentDictionary<int, int>();
        internal static float HitHoldS = 1.5f, ClampMarginM = 0.03f, ClawReachM = 3.0f, KeepSlackM = 1.0f, WeaponHoldS = 4.0f;
        internal static bool GroundClamp = true;
        internal static void NoteMeleeHit(int entity) { if (Enabled) MeleeHits.AddOrUpdate(entity, 1, (k, v) => v + 1); }
        sealed class Low { public Transform Bone; public string Name; public Matrix4x4 BindPose; public Vector3[] V; }
        static void BuildLows(St st)
        {
            st.LowTried = true; st.Lows = new List<Low>();
            var notes = new List<string>();
            foreach (var smr in st.Model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr?.sharedMesh; if (mesh == null) continue;
                if (!mesh.isReadable) { notes.Add(smr.name + " not readable"); continue; }
                var bones = smr.bones; var bp = mesh.bindposes; var bw = mesh.boneWeights; var vs = mesh.vertices;
                if (bones == null || bp == null || bw == null || vs == null || bw.Length != vs.Length) { notes.Add(smr.name + " no weights"); continue; }
                for (int bi = 0; bi < bones.Length && bi < bp.Length; bi++)
                {
                    var t = bones[bi]; if (t == null) continue; string n = t.name;
                    if (!st.R.Parts.Any(p => p.Bone == n) && !n.EndsWith("_leg_end_JNT")) continue;
                    var list = new List<Vector3>();
                    for (int i = 0; i < vs.Length; i++) { var w = bw[i]; if (w.boneIndex0 == bi && w.weight0 >= 0.99f) list.Add(vs[i]); }
                    if (list.Count > 0) { st.Lows.Add(new Low { Bone = t, Name = n, BindPose = bp[bi], V = list.ToArray() }); notes.Add($"{n} {list.Count}v"); }
                }
            }
            if (st.Lows.Count == 0) { st.LowTried = false; st.NextLowTry = Time.time + 1f; if (++st.LowFails > 1) return; }
            Plugin.L.LogInfo("uaport: claw trace low points: " + (notes.Count > 0 ? string.Join(", ", notes) : "no skinned mesh found (retrying)"));
        }
        static readonly Dictionary<int, St> Live = new Dictionary<int, St>();
        static readonly HashSet<int> Skip = new HashSet<int>();
        static IntPtr _battle; static bool _said;
        static Vector3 V(System.Text.Json.JsonElement a) => new Vector3((float)a[0].GetDouble(), (float)a[1].GetDouble(), (float)a[2].GetDouble());
        static Matrix4x4 M(System.Text.Json.JsonElement a)
        {
            var m = new Matrix4x4();
            for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) m[r, c] = (float)a[r * 4 + c].GetDouble();
            return m;
        }
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("claw_snap", out var w)) return;
            foreach (var u in w.EnumerateObject())
            {
                var r = new Rig { Hip = u.Value.TryGetProperty("hip", out var h) ? h.GetString() : "hip_JNT", BindHip = M(u.Value.GetProperty("bind_hip")) };
                if (u.Value.TryGetProperty("periods", out var pr) && pr.ValueKind == System.Text.Json.JsonValueKind.Array && pr.GetArrayLength() == 3)
                    r.Periods = pr.EnumerateArray().Select(x => Mathf.Max(0.2f, (float)x.GetDouble())).ToArray();
                foreach (var x in u.Value.GetProperty("parts").EnumerateArray())
                {
                    var pt = new Part { Side = x.GetProperty("side").GetString(), Kind = x.GetProperty("part").GetString(), Bone = x.GetProperty("bone").GetString(),
                                        Pivot = V(x.GetProperty("pivot")), Axis = V(x.GetProperty("axis")).normalized,
                                        Axis2 = x.TryGetProperty("axis2", out var a2) ? V(a2).normalized : Vector3.up, BindInv = M(x.GetProperty("bind")).inverse };
                    var rg = x.GetProperty("ranges");
                    for (int st_ = 0; st_ < 3; st_++) for (int d = 0; d < 2; d++) { pt.Lo[st_, d] = (float)rg[st_][d][0].GetDouble(); pt.Hi[st_, d] = (float)rg[st_][d][1].GetDouble(); }
                    r.Parts.Add(pt);
                }
                Rigs[u.Name] = r;
            }
            Plugin.L.LogInfo($"uaport: claw snap rigs: {string.Join(", ", Rigs.Select(k => $"{k.Key} ({k.Value.Parts.Count} parts)"))}" + (Enabled ? "" : " (ClawSnap off)"));
        }
        sealed class Cal { public Transform Model; public string Ident = ""; public float Next; }
        static readonly Dictionary<int, Cal> Calib = new Dictionary<int, Cal>();
        static IntPtr _calBattle;
        static void CalibNote(int uid, Transform model)
        {
            var b = KingArt.BattleLib.Battle.Instance;
            if (b != null && b.Pointer != _calBattle) { _calBattle = b.Pointer; Calib.Clear(); }
            if (Calib.TryGetValue(uid, out var c)) { c.Model = model; return; }
            if (Calib.Count >= 40) return;
            string id = ""; try { KingArt.BattleLib.Entities.Unit u; if (b?._unitSystem != null && b._unitSystem.TryGetUnit(uid, out u) && u != null) id = u.Identifier ?? ""; } catch { }
            Calib[uid] = new Cal { Model = model, Ident = id };
        }
        static void CalibTrace(System.Globalization.CultureInfo ci)
        {
            foreach (var kv in Calib)
            {
                var c = kv.Value;
                if (c.Model == null || Time.time < c.Next) continue;
                c.Next = Time.time + 0.5f;
                var rp = c.Model.position; float g = Ground(rp), bmin = float.MaxValue; int nr = 0;
                foreach (var r in c.Model.GetComponentsInChildren<Renderer>(false)) { if (r == null || !r.enabled) continue; nr++; float y = r.bounds.min.y; if (y < bmin) bmin = y; }
                Plugin.L.LogInfo(string.Format(ci, "uaport: claw trace calib #{0} {1} t={2:0.00} rootY={3:0.000} terrain={4:0.000} root-terrain={5:0.000} boundsMin-terrain={6:0.000} boundsMin-root={7:0.000} renderers={8} at=({9:0.0},{10:0.0})",
                    kv.Key, c.Ident, Time.time, rp.y, g, rp.y - g, bmin - g, bmin - rp.y, nr, rp.x, rp.z));
            }
        }
        internal static void Note(int uid, Transform model)
        {
            if (TraceOn && model != null) { try { CalibNote(uid, model); } catch { } }
            if (!Enabled || Rigs.Count == 0 || model == null || Skip.Contains(uid)) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b != null && b.Pointer != _battle) { _battle = b.Pointer; Live.Clear(); Skip.Clear(); MeleeHits.Clear(); }
            if (Live.TryGetValue(uid, out var st)) { st.Model = model; return; }
            KingArt.BattleLib.Entities.Unit u;
            if (b?._unitSystem == null || !b._unitSystem.TryGetUnit(uid, out u) || u == null) return;
            if (u.Identifier == null || !Rigs.TryGetValue(u.Identifier, out var rig)) { Skip.Add(uid); return; }
            foreach (var old in Live.Where(x => x.Value.Model == model).Select(x => x.Key).ToList()) Live.Remove(old);
            Live[uid] = new St { R = rig, Model = model, Born = Time.time, LastT = Time.time, LastPos = model.position, Phase = (uid * 0.6180339f % 1f) * 6.2832f, Slot = -1 };
        }
        internal static float ContactM = 6f;
        static int FoeNear(int uid, St st)
        {
            var b = KingArt.BattleLib.Battle.Instance; var bps = b?._battleParticipantSystem; if (bps == null) return 0;
            Vector3 me = st.Model.position; int foe = 0; float c2 = ContactM * ContactM;
            if (st.Slot < 0)
                for (int e = 1; e <= 8 && st.Slot < 0; e++)
                {
                    try { if (!bps.IsBattleSlotIdValid((KingArt.BattleLib.Factions.BattleSlotId)e)) continue; } catch { continue; }
                    if (Spells.UnitsOf(b, (KingArt.BattleLib.Factions.BattleSlotId)e).Any(x => x.id == uid)) st.Slot = e;
                }
            if (st.Slot < 0) return 0;
            bool tr = TraceOn; float best = float.MaxValue; int bestId = 0, n14 = 0; string bestIdent = "";
            for (int e = 1; e <= 8 && (foe < 2 || tr); e++)
            {
                var el = (KingArt.BattleLib.Factions.BattleSlotId)e;
                try { if (!bps.IsBattleSlotIdValid(el) || !bps.IsEnemy((KingArt.BattleLib.Factions.BattleSlotId)st.Slot, el)) continue; } catch { continue; }
                foreach (var x in Spells.UnitsOf(b, el))
                {
                    float dx = x.pos.x - me.x, dz = x.pos.z - me.z, d2 = dx * dx + dz * dz;
                    if (tr) { if (d2 < best) { best = d2; bestId = x.id; bestIdent = x.ident; } if (d2 < 196f) n14++; }
                    if (d2 < c2) { foe = 2; if (!tr) break; } else if (d2 < 196f && foe < 1) foe = 1;
                }
            }
            if (tr) { st.NearD = best < float.MaxValue ? Mathf.Sqrt(best) : -1f; st.NearId = bestId; st.NearIdent = bestIdent; st.NearN = n14; }
            return foe;
        }
        static bool TraceOn, KeepB; static float _traceChk = -1f, _traceDt = 0.1f; static readonly Dictionary<int, int> _lastSurveySeq = new Dictionary<int, int>();
        static float _holdS = 4.0f; static float HoldS() => _holdS;
        static float _reachM = 3.0f; static float ReachM() => _reachM;
        static int TAlive(int squad)
        {
            try { KingArt.BattleLib.Entities.Unit u; var us = KingArt.BattleLib.Battle.Instance?._unitSystem; return squad > 0 && us != null && us.TryGetUnit(squad, out u) && u != null ? u.MemberCount : -1; }
            catch { return -1; }
        }
        static float Ground(Vector3 p) { try { var tr = Terrain.activeTerrain; return tr != null ? tr.SampleHeight(p) + tr.GetPosition().y : float.NaN; } catch { return float.NaN; } }
        internal static void Trace()
        {
            try
            {
                float rt = Time.realtimeSinceStartup;
                if (rt >= _traceChk)
                {
                    _traceChk = rt + 2f; var fp = Path.Combine(BepInEx.Paths.BepInExRootPath, "testrig", "clawtrace.flag"); TraceOn = File.Exists(fp); KeepB = File.Exists(Path.Combine(BepInEx.Paths.BepInExRootPath, "testrig", "clawkeep.flag"));
                    _holdS = WeaponHoldS; try { var hp = Path.Combine(BepInEx.Paths.BepInExRootPath, "testrig", "clawhold.flag"); if (File.Exists(hp) && float.TryParse(File.ReadAllText(hp).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hv) && hv >= 0f && hv <= 10f) _holdS = hv; } catch { }
                    _reachM = ClawReachM; try { var rp = Path.Combine(BepInEx.Paths.BepInExRootPath, "testrig", "clawreach.flag"); if (File.Exists(rp) && float.TryParse(File.ReadAllText(rp).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var rv) && rv >= 0f && rv <= 10f) _reachM = rv; } catch { }
                    _traceDt = 0.1f; try { if (TraceOn && float.TryParse(File.ReadAllText(fp).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dtv) && dtv >= 0.01f && dtv <= 1f) _traceDt = dtv; } catch { }
                }
                if (!TraceOn || !Enabled) return;
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                CalibTrace(ci);
                if (Live.Count == 0) return;
                foreach (var kv in Live)
                {
                    var st = kv.Value;
                    if (st.Model == null || st.Hip == null || st.B == null || st.WPos == null || Time.time < st.NextTrace) continue;
                    st.NextTrace = Time.time + _traceDt;
                    float gy = st.Model.position.y;
                    var sb = new System.Text.StringBuilder();
                    sb.Append(string.Format(ci, "uaport: claw trace #{0} t={1:0.00} lvl={2} near={3:0.0}m ({4} #{5}, {6} within 14 m) spd={7:0.00} fight={8:0.00} alert={9:0.00} walk={10:0.00} idle={11:0.00} rootY={12:0.00}",
                        kv.Key, Time.time, st.FoeLvl, st.NearD, st.NearIdent, st.NearId, st.NearN, st.Speed, st.Fight, st.Alert, st.LWalk, st.LIdle, gy));
                    sb.Append(string.Format(ci, " hits={0} sinceHit={1:0.00} clampL={2:0.00} clampR={3:0.00} sparta={4} state={5} target=#{6} tgtD={7:0.0} intent={8} edgeD={9:0.00} cause={10} strikeT=#{11}",
                        st.HitCount, Time.time - st.LastHitT, st.ClampL, st.ClampR, st.Sparta ? 1 : 0, st.State, st.TargetId, st.TargetD, st.Intent ? 1 : 0, st.EdgeD, st.Cause, st.StrikeT));
                    sb.Append(string.Format(ci, " cr L ph={0:0.000} un={1:0.000} cl={2:0.000} rchUn={3:0.00} rchCl={4:0.00} R ph={5:0.000} un={6:0.000} cl={7:0.000} rchUn={8:0.00} rchCl={9:0.00}", st.PhL, st.UnL, st.ClL, st.RchUnL, st.RchClL, st.PhR, st.UnR, st.ClR, st.RchUnR, st.RchClR));
                    sb.Append(string.Format(ci, " tip L un={0:0.000} cl={1:0.000} rch={2:0.00} R un={3:0.000} cl={4:0.000} rch={5:0.00} seq={6} fresh={7}", st.TipUnL, st.TipClL, st.TipRchL, st.TipUnR, st.TipClR, st.TipRchR, st.SigSeq, st.SigSeq != st.TrSeq ? 1 : 0)); st.TrSeq = st.SigSeq;
                    sb.Append(string.Format(ci, " tSrc={0} tAlive={1} holdS={2:0.0} age={3:0.00} wRaw=#{5} wSq=#{6} oSq=#{7} cancel={4}", st.TSrc, TAlive(st.TargetId), HoldS(), Time.time - st.LastNamedT, st.CancelWhy.Replace(' ', '_'), st.WRaw, st.WSq, st.OSq));
                    sb.Append(string.Format(ci, " reach gate={0:0.00} myR={1:0.00} nearM=#{2} nearC={3:0.00} nearR={4:0.00} bearing={5:0} proj L {6:0.00}/{7:0.00}/{8:0.00} R {9:0.00}/{10:0.00}/{11:0.00}", ReachM(), st.MyR, st.NearM, st.NearC, st.NearR, st.Bearing, st.Proj[0], st.Proj[1], st.Proj[2], st.Proj[3], st.Proj[4], st.Proj[5]));
                    if (st.SigSeq != _lastSurveySeq.GetValueOrDefault(kv.Key, -1)) { sb.Append(" survey seq=" + st.SigSeq + st.SurveyText); _lastSurveySeq[kv.Key] = st.SigSeq; } else sb.Append(" survey=same");
                    for (int k = 0; k < st.B.Length && k < st.R.Parts.Count; k++)
                    {
                        var t = st.B[k]; if (t == null) continue; var p = st.R.Parts[k];
                        var pos = t.position;
                        sb.Append(string.Format(ci, " | {0} {1} {2} dev={3:0.000} hy={4:0.00} pos=({5:0.00},{6:0.00},{7:0.00})", p.Side, p.Kind, p.Bone, (pos - st.WPos[k]).magnitude, pos.y - gy, pos.x, pos.y, pos.z));
                    }
                    if (!st.LowTried && Time.time >= st.NextLowTry) BuildLows(st);
                    if (st.Lows != null && st.Lows.Count > 0)
                    {
                        sb.Append(" || low");
                        foreach (var lw in st.Lows)
                        {
                            if (lw.Bone == null) continue;
                            var m = lw.Bone.localToWorldMatrix * lw.BindPose; float lo = float.MaxValue; Vector3 lp = Vector3.zero;
                            for (int i = 0; i < lw.V.Length; i++) { var w = m.MultiplyPoint3x4(lw.V[i]); if (w.y < lo) { lo = w.y; lp = w; } }
                            sb.Append(string.Format(ci, " {0}={1:0.00} clear={2:0.00} at=({3:0.00},{4:0.00})", lw.Name, lo - gy, lo - Ground(lp), lp.x, lp.z));
                        }
                    }
                    bool alive = false; try { var bb = KingArt.BattleLib.Battle.Instance; KingArt.BattleLib.Entities.Unit uu; alive = bb?._unitSystem != null && bb._unitSystem.TryGetUnit(kv.Key, out uu) && uu != null; } catch { }
                    var rp = st.Model.position;
                    sb.Append(string.Format(ci, " || live={0} groundUnderRoot={1:0.00} hip=({2:0.000},{3:0.000},{4:0.000}) hipR=({5:0.0},{6:0.0},{7:0.0})", alive ? 1 : 0, Ground(rp) - gy,
                        st.Hip.position.x, st.Hip.position.y, st.Hip.position.z, st.Hip.eulerAngles.x, st.Hip.eulerAngles.y, st.Hip.eulerAngles.z));
                    if (st.Legs == null)
                    {
                        var all = st.Model.GetComponentsInChildren<Transform>(true); var ln = new List<Transform>();
                        foreach (var lg in new[] { "L_F", "L_B", "R_F", "R_B" }) foreach (var seg in new[] { "leg_01", "leg_02", "leg_03", "leg_end" })
                        { string nm = lg + "_" + seg + "_JNT"; Transform f = null; foreach (var t in all) if (t != null && t.name == nm) { f = t; break; } ln.Add(f); }
                        st.Legs = ln.ToArray();
                    }
                    sb.Append(" || legs");
                    foreach (var t in st.Legs)
                    {
                        if (t == null) { sb.Append(" missing"); continue; }
                        var q = t.rotation;
                        sb.Append(string.Format(ci, " {0} p=({1:0.000},{2:0.000},{3:0.000}) q=({4:0.0000},{5:0.0000},{6:0.0000},{7:0.0000})", t.name, t.position.x, t.position.y, t.position.z, q.x, q.y, q.z, q.w));
                    }
                    Plugin.L.LogInfo(sb.ToString());
                }
            }
            catch (Exception e) { Plugin.L.LogInfo("uaport: claw trace error: " + e.Message); }
        }
        static float _pruneT;
        internal static void Late()
        {
            if (!Enabled || Live.Count == 0) return;
            if (Time.time >= _pruneT)
            {
                _pruneT = Time.time + 2f;
                try
                {
                    var bb = KingArt.BattleLib.Battle.Instance; var gone = new List<int>();
                    foreach (var kv in Live) { KingArt.BattleLib.Entities.Unit uu; if (bb?._unitSystem == null || !bb._unitSystem.TryGetUnit(kv.Key, out uu) || uu == null) gone.Add(kv.Key); }
                    foreach (var g in gone) Live.Remove(g);
                }
                catch { }
            }
            foreach (var kv in Live)
            {
                var st = kv.Value;
                try
                {
                    if (st.Model == null) continue;
                    if (st.Hip != null && (st.Hip == null || st.B.Any(t => t == null))) st.Hip = null;
                    if (st.Hip == null)
                    {
                        var all = st.Model.GetComponentsInChildren<Transform>(true);
                        Transform Find(string n) { foreach (var t in all) if (t != null && t.name == n) return t; return null; }
                        st.Hip = Find(st.R.Hip); st.B = st.R.Parts.Select(p => Find(p.Bone)).ToArray();
                        if (st.Hip == null || st.B.Any(t => t == null))
                        {
                            if (++st.Fails == 120) Plugin.L.LogWarning($"uaport: claw snap: unit #{kv.Key}: bones still missing after 120 frames (hip {(st.Hip != null)}, parts {st.B.Count(t => t != null)}/{st.B.Length}) - still looking");
                            st.Hip = null; continue;
                        }
                        st.Fails = 0;
                        if (!_said) { _said = true; Plugin.L.LogInfo($"uaport: claw snap: unit #{kv.Key} moves its claws ({string.Join(", ", st.R.Parts.Select(p => p.Side + " " + p.Kind + " on " + p.Bone))})"); }
                    }
                    float now = Time.time, dt = now - st.LastT;
                    if (dt > 0.05f) { float v = (st.Model.position - st.LastPos).magnitude / dt; st.Speed = Mathf.Lerp(st.Speed, v, 0.35f); st.LastPos = st.Model.position; st.LastT = now; }
                    if (now >= st.NextFoe) { st.NextFoe = now + 0.5f; st.FoeLvl = FoeNear(kv.Key, st); }
                    if (MeleeHits.TryGetValue(kv.Key, out var hc) && hc != st.HitCount) { st.HitCount = hc; st.LastHitT = now; }
                    if (now >= st.NextSig)
                    {
                        st.NextSig = now + 0.2f; st.SigSeq++;
                        st.Intent = false; st.EdgeD = -1f; st.TargetD = -1f;
                        try
                        {
                            var sp = KingArt.BattleLib.Battle.SpartaSystem; var bsys = KingArt.BattleLib.Battle.BehaviourSystem; var spat = KingArt.BattleLib.Battle.SpatialSystem;
                            st.Sparta = sp != null && sp.IsInMelee(kv.Key);
                            st.State = bsys != null ? (int)bsys.GetCurrentCombatState(kv.Key) : -1;
                            var bb2 = KingArt.BattleLib.Battle.Instance; KingArt.BattleLib.Entities.Unit tu;
                            var csys = bb2?._combatSystem; var usys = bb2?._unitSystem;
                            int selfM = -1; try { if (usys != null && usys.TryGetUnit(kv.Key, out KingArt.BattleLib.Entities.Unit su) && su != null && su.MemberCount > 0) selfM = su.GetMemberEntityId(0); } catch { }
                            bool haveMe = false; var meV = Vector3.zero; float meR = 0f;
                            if (spat != null && spat.TryGetPositionAndRadius(kv.Key, out var mp1, out var mr1)) { haveMe = true; meV = Vectrics.Vector2DUtil.ToVector3(mp1, 0f); meR = mr1; }
                            var sv = new System.Text.StringBuilder(); var ci2 = System.Globalization.CultureInfo.InvariantCulture;
                            sv.Append(string.Format(ci2, " q=#{0}(squad) m=#{1}(member)", kv.Key, selfM));
                            void Cand(string name, Func<int> call)
                            {
                                int raw; try { raw = call(); } catch (Exception ex) { sv.Append($" | {name} exc {ex.GetType().Name}"); return; }
                                string type = "none", ident = "-"; int squad = 0, alive = 0; float edge = -1f;
                                try
                                {
                                    if (raw > 0 && usys != null)
                                    {
                                        if (usys.IsUnit(raw)) { type = "squad"; squad = raw; }
                                        else if (usys.TryGetMember(raw, out var mem) && mem != null) { type = "member"; squad = mem.UnitEntityId; }
                                        else type = "other";
                                        if (squad > 0 && usys.TryGetUnit(squad, out KingArt.BattleLib.Entities.Unit tu2) && tu2 != null)
                                        {
                                            ident = tu2.Identifier; alive = tu2.MemberCount; float best = float.MaxValue;
                                            for (int i = 0; haveMe && i < tu2.MemberCount; i++)
                                            {
                                                int me = tu2.GetMemberEntityId(i);
                                                if (me > 0 && spat.TryGetPositionAndRadius(me, out var p, out var r)) { var pv = Vectrics.Vector2DUtil.ToVector3(p, 0f); float e = new Vector2(pv.x - meV.x, pv.z - meV.z).magnitude - meR - r; if (e < best) best = e; }
                                            }
                                            if (best < float.MaxValue) edge = best;
                                        }
                                    }
                                }
                                catch (Exception ex) { type += "/norm-exc " + ex.GetType().Name; }
                                sv.Append(string.Format(ci2, " | {0} raw={1} {2} sq=#{3} {4} alive={5} edge={6:0.00}", name, raw, type, squad, ident, alive, edge));
                            }
                            Cand("behSq", () => bsys != null ? bsys.GetTargetEntityId(kv.Key) : -9);
                            Cand("behMem", () => (bsys != null && selfM > 0) ? bsys.GetTargetEntityId(selfM) : -9);
                            KingArt.BattleLib.Entities.Control.UnitBehaviour ubh = null; bool ubOk = false;
                            try { ubOk = bsys != null && bsys.TryGetBehaviour(kv.Key, out ubh) && ubh != null; } catch { }
                            sv.Append(ubOk ? "" : " | ub lookup failed");
                            if (ubOk)
                            {
                                Cand("ubTarget", () => ubh.TargetEntityId);
                                Cand("ubMelee", () => ubh.HasMeleeTarget(out int mt) ? mt : -1);
                                try { sv.Append(" ubFight=" + (ubh.IsInMeleeFight() ? 1 : 0)); } catch { sv.Append(" ubFight=exc"); }
                            }
                            Cand("csSqAny", () => csys != null ? csys.GetCurrentTargetEntityId(kv.Key, KingArt.BattleLib.Combat.WeaponIterationMode.IncludeMembers, KingArt.BattleLib.Combat.CombatInteractionType.Any, false) : -9);
                            Cand("csSqRng", () => csys != null ? csys.GetCurrentTargetEntityId(kv.Key, KingArt.BattleLib.Combat.WeaponIterationMode.IncludeMembers, KingArt.BattleLib.Combat.CombatInteractionType.Ranged, false) : -9);
                            Cand("csMemAny", () => (csys != null && selfM > 0) ? csys.GetCurrentTargetEntityId(selfM, KingArt.BattleLib.Combat.WeaponIterationMode.SelfOnly, KingArt.BattleLib.Combat.CombatInteractionType.Any, false) : -9);
                            st.SurveyText = sv.ToString();
                            int wRaw = csys != null ? csys.GetCurrentTargetEntityId(kv.Key, KingArt.BattleLib.Combat.WeaponIterationMode.IncludeMembers, KingArt.BattleLib.Combat.CombatInteractionType.Ranged, false) : -1;
                            int wSq = 0;
                            if (wRaw > 0 && usys != null) { if (usys.IsUnit(wRaw)) wSq = wRaw; else if (usys.TryGetMember(wRaw, out var wm) && wm != null) wSq = wm.UnitEntityId; }
                            int oSq = bsys != null ? bsys.GetTargetEntityId(kv.Key) : -1;
                            int prevT = st.HoldT; float hold = HoldS(); string why0 = st.CancelWhy;
                            bool conflict = oSq > 0 && wSq > 0 && wSq != oSq;
                            if (conflict) wSq = 0;
                            bool engaged = st.State == (int)KingArt.BattleLib.Entities.Control.UnitStateType.CombatRanged || st.State == (int)KingArt.BattleLib.Entities.Control.UnitStateType.MoveAndRanged
                                        || st.State == (int)KingArt.BattleLib.Entities.Control.UnitStateType.CombatMelee || st.State == (int)KingArt.BattleLib.Entities.Control.UnitStateType.MoveAndMelee;
                            if (oSq > 0 && st.HoldT > 0 && oSq != st.HoldT) { st.HoldT = 0; st.CancelWhy = "conflicting order"; }
                            if (wSq > 0 && st.HoldT > 0 && wSq != st.HoldT) st.CancelWhy = "changed target";
                            if (wSq > 0) { st.HoldT = wSq; st.HoldUntil = now + hold; st.LastNamedT = now; st.TSrc = "named"; }
                            else if (oSq > 0) { st.HoldT = oSq; st.HoldUntil = now + hold; st.LastNamedT = now; st.TSrc = conflict ? "order(over weapon)" : "order"; }
                            else if (st.HoldT > 0 && !engaged) { st.CancelWhy = "disengaged"; st.HoldT = 0; st.TSrc = "none"; }
                            else if (st.HoldT > 0 && now < st.HoldUntil) st.TSrc = "held";
                            else { if (st.HoldT > 0) st.CancelWhy = hold > 0f ? "retention expired" : "empty read (no retention)"; st.HoldT = 0; st.TSrc = "none"; }
                            if (st.HoldT > 0 && prevT > 0 && st.HoldT != prevT) st.TSrc += "(retarget)";
                            st.TargetId = st.HoldT;
                            if (st.TargetId > 0 && !(usys != null && usys.TryGetUnit(st.TargetId, out KingArt.BattleLib.Entities.Unit tchk) && tchk != null && tchk.MemberCount > 0))
                            { st.TSrc = "dead"; st.CancelWhy = "target dead"; st.HoldT = 0; st.TargetId = 0; }
                            st.WRaw = wRaw; st.WSq = conflict ? -2 : wSq; st.OSq = oSq;
                            if (TraceOn && prevT > 0 && st.HoldT != prevT)
                                Plugin.L.LogInfo(string.Format(System.Globalization.CultureInfo.InvariantCulture, "uaport: claw hold cancel #{0} t={1:0.00} squad #{2} reason '{3}' age {4:0.00} s (hold {5:0.0} s)", kv.Key, now, prevT, st.CancelWhy, now - st.LastNamedT, hold));
                            bool combat = st.TargetId > 0 && engaged;
                            if (st.TargetId > 0 && bb2?._unitSystem != null && bb2._unitSystem.TryGetUnit(st.TargetId, out tu) && tu != null && tu.MemberCount > 0)
                            {
                                st.Intent = combat;
                                var tp = Vectrics.Vector2DUtil.ToVector3(tu.Position, 0f); var mp0 = st.Model.position; st.TargetD = new Vector2(tp.x - mp0.x, tp.z - mp0.z).magnitude;
                                if (spat != null && spat.TryGetPositionAndRadius(kv.Key, out var myP, out var myR))
                                {
                                    var mp = Vectrics.Vector2DUtil.ToVector3(myP, 0f); float best = float.MaxValue;
                                    st.MyR = myR; st.SpatPos = mp; st.NearM = 0; st.NearC = -1f; st.NearR = -1f;
                                    for (int i = 0; i < tu.MemberCount; i++)
                                    {
                                        int me = tu.GetMemberEntityId(i); if (me <= 0) continue;
                                        if (!spat.TryGetPositionAndRadius(me, out var p, out var r)) continue;
                                        var pv = Vectrics.Vector2DUtil.ToVector3(p, 0f);
                                        float cd = new Vector2(pv.x - mp.x, pv.z - mp.z).magnitude;
                                        float edge = cd - myR - r; if (edge < best) { best = edge; st.NearM = me; st.NearC = cd; st.NearR = r; st.NearDir = new Vector3(pv.x - mp.x, 0f, pv.z - mp.z).normalized; }
                                    }
                                    if (best < float.MaxValue) st.EdgeD = best;
                                }
                            }
                        }
                        catch { }
                    }
                    bool reachNow = st.Intent && st.EdgeD > -50f && st.EdgeD <= ReachM();
                    if (st.TSrc == "held" && st.HoldT > 0 && !reachNow) { st.CancelWhy = "lost reach"; st.HoldT = 0; st.TSrc = "none"; }
                    bool freshT = st.TSrc.StartsWith("named") || st.TSrc.StartsWith("order");
                    bool start = reachNow && (freshT || (st.TSrc == "held" && st.Fight > 0.05f));
                    if (start) st.StrikeT = st.TargetId;
                    bool valid = st.Intent && st.TargetId == st.StrikeT && st.EdgeD > -50f && st.EdgeD <= ReachM() + KeepSlackM;
                    bool keep = false;
                    st.Cause = start ? "reach/" + st.TSrc : (st.Fight > 0.05f ? "end/" + st.TSrc : "none/" + st.TSrc);
                    st.Fight = Mathf.MoveTowards(st.Fight, (start || keep) ? 1f : 0f, Time.deltaTime * 2f);
                    st.Alert = Mathf.MoveTowards(st.Alert, st.FoeLvl >= 1 ? 1f : 0f, Time.deltaTime * 2f);
                    float walk = Mathf.Clamp01((st.Speed - 0.5f) / 2.5f) * (1f - st.Fight);
                    float idle = (1f - walk) * (1f - st.Fight);
                    st.LWalk = walk; st.LIdle = idle;
                    if (st.WPos == null || st.WPos.Length != st.B.Length) st.WPos = new Vector3[st.B.Length];
                    var hipW = st.Hip.localToWorldMatrix * st.R.BindHip;
                    var armX = new Dictionary<string, Matrix4x4>();
                    if (st.PW == null || st.PW.Length != st.R.Parts.Count) st.PW = new Matrix4x4[st.R.Parts.Count];
                    void Pose(float sL, float sR)
                    {
                        armX.Clear();
                        for (int pass = 0; pass < 2; pass++)
                            for (int k = 0; k < st.R.Parts.Count; k++)
                            {
                                var p = st.R.Parts[k];
                                if ((pass == 0) != (p.Kind == "arm")) continue;
                                float lr = p.Side == "L" ? 0f : 3.1416f;
                                var per = st.R.Periods;
                                float[] ph = { now * 6.2832f / per[0] + st.Phase + 0.4f * lr, now * 6.2832f / per[1] + st.Phase + lr, now * 6.2832f / per[2] + st.Phase + lr };
                                float s = p.Side == "L" ? sL : sR;
                                float[] wt = { idle + st.Fight * (1f - s), walk, st.Fight * s };
                                float Ang(int d) { float a = 0f; for (int q = 0; q < 3; q++) { float m = 0.5f - 0.5f * Mathf.Cos(ph[q] + d * 0.9f); a += wt[q] * Mathf.Lerp(p.Lo[q, d], p.Hi[q, d], m); } return a; }
                                Matrix4x4 X;
                                if (p.Kind == "arm")
                                {
                                    var q = Quaternion.AngleAxis(Ang(0), p.Axis) * Quaternion.AngleAxis(Ang(1), p.Axis2);
                                    X = Matrix4x4.Translate(p.Pivot) * Matrix4x4.Rotate(q) * Matrix4x4.Translate(-p.Pivot);
                                    armX[p.Side] = X;
                                }
                                else
                                {
                                    var hinge = Matrix4x4.Translate(p.Pivot) * Matrix4x4.Rotate(Quaternion.AngleAxis(Ang(0), p.Axis)) * Matrix4x4.Translate(-p.Pivot);
                                    X = (armX.TryGetValue(p.Side, out var ax) ? ax : Matrix4x4.identity) * hinge;
                                }
                                st.PW[k] = hipW * X * p.BindInv;
                            }
                    }
                    float Lowest(string side)
                    {
                        float lo = float.MaxValue;
                        for (int k = 0; k < st.R.Parts.Count; k++)
                        {
                            if (st.R.Parts[k].Side != side || st.Ext == null || k >= st.Ext.Length || st.Ext[k] == null) continue;
                            foreach (var e in st.Ext[k]) { float y = st.PW[k].MultiplyPoint3x4(e).y; if (y < lo) lo = y; }
                        }
                        return lo;
                    }
                    float tL = 1f, tR = 1f, floorY = st.Model.position.y + ClampMarginM;
                    if (GroundClamp && st.Fight > 0.01f)
                    {
                        if (st.Ext == null && now >= st.NextLowTry) BuildExtremes(st);
                        if (st.Ext != null)
                        {
                            Pose(1f, 1f);
                            float lL = Lowest("L"), lR = Lowest("R");
                            if (lL < floorY || lR < floorY)
                            {
                                float aL = 0f, bL = 1f, aR = 0f, bR = 1f;
                                for (int it = 0; it < 6; it++)
                                {
                                    float mL = lL < floorY ? (aL + bL) * 0.5f : 1f, mR = lR < floorY ? (aR + bR) * 0.5f : 1f;
                                    Pose(mL, mR);
                                    if (lL < floorY) { if (Lowest("L") >= floorY) aL = mL; else bL = mL; }
                                    if (lR < floorY) { if (Lowest("R") >= floorY) aR = mR; else bR = mR; }
                                }
                                if (lL < floorY) tL = aL; if (lR < floorY) tR = aR;
                            }
                        }
                    }
                    st.ClampL = tL < st.ClampL ? tL : Mathf.MoveTowards(st.ClampL, tL, Time.deltaTime * 1.4f);
                    st.ClampR = tR < st.ClampR ? tR : Mathf.MoveTowards(st.ClampR, tR, Time.deltaTime * 1.4f);
                    st.ClampS = Mathf.Min(st.ClampL, st.ClampR);
                    float Reach(string side)
                    {
                        float r = 0f; var o = st.Model.position;
                        for (int k = 0; k < st.R.Parts.Count; k++)
                        {
                            if (st.R.Parts[k].Side != side || st.Ext == null || k >= st.Ext.Length || st.Ext[k] == null) continue;
                            foreach (var e in st.Ext[k]) { var w = st.PW[k].MultiplyPoint3x4(e); float h = new Vector2(w.x - o.x, w.z - o.z).magnitude; if (h > r) r = h; }
                        }
                        return r;
                    }
                    float TipY(string side, out float reach)
                    {
                        reach = -1f;
                        for (int k = 0; k < st.R.Parts.Count; k++)
                        {
                            var p = st.R.Parts[k]; if (p.Side != side || p.Kind != "jaw" || st.Tip == null || k >= st.Tip.Length) continue;
                            var w = st.PW[k].MultiplyPoint3x4(st.Tip[k]); var o = st.Model.position; reach = new Vector2(w.x - o.x, w.z - o.z).magnitude; return w.y;
                        }
                        return float.NaN;
                    }
                    bool review = TraceOn && st.Ext != null;
                    float rootY = st.Model.position.y;
                    if (review && st.Fight > 0.01f) { Pose(1f, 1f); st.UnL = Lowest("L") - rootY; st.UnR = Lowest("R") - rootY; st.RchUnL = Reach("L"); st.RchUnR = Reach("R"); st.TipUnL = TipY("L", out _) - rootY; st.TipUnR = TipY("R", out _) - rootY; }
                    Pose(st.ClampL, st.ClampR);
                    if (review)
                    {
                        st.ClL = Lowest("L") - rootY; st.ClR = Lowest("R") - rootY; st.RchClL = Reach("L"); st.RchClR = Reach("R");
                        if (st.Fight <= 0.01f) { st.UnL = st.ClL; st.UnR = st.ClR; st.RchUnL = st.RchClL; st.RchUnR = st.RchClR; }
                        float f = now / st.R.Periods[2] + st.Phase / 6.2832f; st.PhL = f - Mathf.Floor(f); st.PhR = (f + 0.5f) - Mathf.Floor(f + 0.5f);
                        st.TipClL = TipY("L", out st.TipRchL) - rootY; st.TipClR = TipY("R", out st.TipRchR) - rootY; if (st.Fight <= 0.01f) { st.TipUnL = st.TipClL; st.TipUnR = st.TipClR; }
                        for (int j = 0; j < 6; j++) st.Proj[j] = float.NaN;
                        if (st.NearM > 0 && st.NearDir.sqrMagnitude > 0.5f)
                        {
                            var fw = st.Model.forward; fw.y = 0f; st.Bearing = fw.sqrMagnitude > 1e-6f ? Vector3.SignedAngle(fw.normalized, st.NearDir, Vector3.up) : 0f;
                            for (int k = 0; k < st.R.Parts.Count; k++)
                            {
                                var p = st.R.Parts[k]; if (st.Ext == null || k >= st.Ext.Length || st.Ext[k] == null) continue;
                                int slot = (p.Side == "L" ? 0 : 3) + (p.Kind == "arm" ? 0 : p.Kind == "jaw" ? 1 : 2);
                                float mx = float.MinValue;
                                foreach (var e in st.Ext[k]) { var w = st.PW[k].MultiplyPoint3x4(e); float d = (w.x - st.SpatPos.x) * st.NearDir.x + (w.z - st.SpatPos.z) * st.NearDir.z; if (d > mx) mx = d; }
                                if (mx > float.MinValue) st.Proj[slot] = mx;
                            }
                        }
                    }
                    for (int k = 0; k < st.R.Parts.Count; k++)
                    {
                        var W = st.PW[k];
                        st.B[k].position = W.GetColumn(3);
                        st.B[k].rotation = W.rotation;
                        st.WPos[k] = st.B[k].position;
                    }
                }
                catch (Exception e)
                {
                    st.Hip = null;
                    if (++st.Fails >= 120) { st.Bad = true; Plugin.L.LogWarning($"uaport: claw snap: unit #{kv.Key} stopped after repeated errors: " + e.Message); }
                    else if (st.Fails == 1) Plugin.L.LogInfo($"uaport: claw snap: unit #{kv.Key} error (bones looked up again): " + e.Message);
                }
            }
        }
    }
    internal static class HoverTrailOff
    {
        internal static bool Enabled = true;
        static readonly Dictionary<int, float> Next = new Dictionary<int, float>();
        static readonly HashSet<int> Skip = new HashSet<int>();
        static IntPtr _battle; static bool _said;
        internal static void Note(int uid, Transform model)
        {
            if (!Enabled || model == null || Skip.Contains(uid)) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b != null && b.Pointer != _battle) { _battle = b.Pointer; Next.Clear(); Skip.Clear(); }
            int key = model.GetInstanceID();
            if (Next.TryGetValue(key, out var t) && Time.time < t) return;
            if (!Next.ContainsKey(key))
            {
                KingArt.BattleLib.Entities.Unit u;
                if (b?._unitSystem == null || !b._unitSystem.TryGetUnit(uid, out u) || u == null || u.Identifier == null) return;
                if (!u.Identifier.StartsWith("unit_cha_") && !u.Identifier.StartsWith("unit_dae_")) { Skip.Add(uid); return; }
            }
            Next[key] = Time.time + 1f;
            try
            {
                int n = 0; bool host = false;
                var all = model.GetComponentsInChildren<Transform>(true);
                foreach (var tr in all) if (tr != null && tr.name.StartsWith("TrailRepulsor")) { host = true; break; }
                if (!host) { Next[key] = Time.time + 5f; return; }
                foreach (var pr in model.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    if (pr == null || !pr.enabled) continue;
                    bool ours = false;
                    for (var q = pr.transform; q != null && q != model; q = q.parent) if (q.name.StartsWith("ModKit") || q.name.StartsWith("UAPort")) { ours = true; break; }
                    if (ours) continue;
                    pr.enabled = false; n++;
                }
                foreach (var lt in model.GetComponentsInChildren<Light>(true))
                {
                    if (lt == null || !lt.enabled) continue;
                    bool ours = false;
                    for (var q = lt.transform; q != null && q != model; q = q.parent) if (q.name.StartsWith("ModKit") || q.name.StartsWith("UAPort")) { ours = true; break; }
                    if (ours) continue;
                    lt.enabled = false; n++;
                }
                if (n > 0 && !_said) { _said = true; Plugin.L.LogInfo($"uaport: hover trails: unit #{uid}: {n} host hover-jet renderer(s) / light(s) off (CB-059b)"); }
            }
            catch (Exception e) { Skip.Add(uid); Plugin.L.LogWarning("uaport: hover trails: " + e.Message); }
        }
    }
    internal static class WeaponFxSwap
    {
        internal static bool Enabled = true;
        static Dictionary<string, Dictionary<string, string>> Map = new Dictionary<string, Dictionary<string, string>>();
        static readonly Dictionary<string, KingArt.VisualWeapon.VisualWeaponProjectile> Loaded = new Dictionary<string, KingArt.VisualWeapon.VisualWeaponProjectile>();
        static readonly HashSet<string> Failed = new HashSet<string>(), Said = new HashSet<string>();
        static readonly Dictionary<int, string> Owner = new Dictionary<int, string>();
        static float _rebuilt = -10f; static IntPtr _battle; static int _calls;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            var m = new Dictionary<string, Dictionary<string, string>>();
            if (root.TryGetProperty("weapon_fx", out var w))
                foreach (var u in w.EnumerateObject()) { var d = new Dictionary<string, string>(); foreach (var e in u.Value.EnumerateObject()) d[e.Name] = e.Value.GetString(); m[u.Name] = d; }
            Map = m;
            Plugin.L.LogInfo($"uaport: weapon fx swap: {m.Count} unit(s): " + string.Join(", ", m.Select(x => x.Key.Replace("unit_", "") + "->" + string.Join("/", x.Value.Values))) + (Enabled ? "" : " (WeaponFxSwap off)"));
        }
        static void Rebuild()
        {
            if (Time.unscaledTime - _rebuilt < 0.25f) return;
            _rebuilt = Time.unscaledTime;
            var b = KingArt.BattleLib.Battle.Instance; var us = b?._unitSystem; if (us == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; Owner.Clear(); }
            for (int s = 0; s < 9; s++)
            {
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds((KingArt.BattleLib.Factions.BattleSlotId)s, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    try
                    {
                        int id = ids[i]; KingArt.BattleLib.Entities.Unit u;
                        if (!us.TryGetUnit(id, out u) || u == null || u.Identifier == null || !Map.ContainsKey(u.Identifier)) continue;
                        Owner[id] = u.Identifier;
                        var ms = new Il2CppSystem.Collections.Generic.List<int>();
                        us.GetAliveMemberEntityIds(id, ms, KingArt.BattleLib.Combat.UnitAttachmentTargeting.Both);
                        for (int k = 0; k < ms.Count; k++) Owner[ms[k]] = u.Identifier;
                    }
                    catch { }
                }
            }
        }
        static KingArt.VisualWeapon.VisualWeaponProjectile Get(string addr)
        {
            if (Loaded.TryGetValue(addr, out var v)) return v;
            if (Failed.Contains(addr)) return null;
            try
            {
                var op = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<KingArt.VisualWeapon.VisualWeaponProjectile>(new Il2CppSystem.Object(Il2CppInterop.Runtime.IL2CPP.ManagedStringToIl2Cpp(addr)));
                v = op.WaitForCompletion();
            }
            catch (Exception e) { Plugin.L.LogWarning($"uaport: weapon fx swap: '{addr}' failed: {e.Message}"); v = null; }
            if (v == null) { Failed.Add(addr); Plugin.L.LogWarning($"uaport: weapon fx swap: '{addr}' is not a loadable projectile visual set"); return null; }
            Loaded[addr] = v; return v;
        }
        internal static void BeforeCreate(KingArt.Data.WeaponData __0, Code.Gameplay.Weapons.VisualPuppetWeaponCreationOptions __1, out KingArt.VisualWeapon.VisualWeaponProjectile __state)
        {
            __state = null;
            try
            {
                if (!Enabled || __0 == null || Map.Count == 0) return;
                int owner = __1.OwnerEntityId;
                if (!Owner.TryGetValue(owner, out var unit)) { Rebuild(); if (!Owner.TryGetValue(owner, out unit)) return; }
                if (!Map.TryGetValue(unit, out var m)) return;
                var orig = __0.VisualRangeWeapon; if (orig == null) return;
                string on = orig.name ?? "";
                if (!m.TryGetValue(on, out var to) && !m.TryGetValue("*", out to)) return;
                if (on == to) return;
                var r = Get(to); if (r == null) return;
                __state = orig; __0.VisualRangeWeapon = r;
                if (Said.Add(unit + "|" + on)) Plugin.L.LogInfo($"uaport: weapon fx swap: {unit}: {on} -> {to} (owner #{owner})");
            }
            catch (Exception e) { if (Said.Add("err|" + e.Message)) Plugin.L.LogWarning("uaport: weapon fx swap: " + e.Message); }
        }
        static readonly Dictionary<IntPtr, KingArt.VisualWeapon.VisualWeaponProjectile> PerWeapon = new Dictionary<IntPtr, KingArt.VisualWeapon.VisualWeaponProjectile>();
        static readonly HashSet<IntPtr> NoSwap = new HashSet<IntPtr>();
        static int _typeSaid;
        internal static void BeforeUpdate(Code.Gameplay.Weapons.RangedVisualPuppetWeapon __instance, out KingArt.VisualWeapon.VisualWeaponProjectile __state)
        {
            __state = null;
            try
            {
                if (!Enabled || Map.Count == 0 || __instance == null) return;
                var key = __instance.Pointer; if (NoSwap.Contains(key)) return;
                var wd = __instance.WeaponData; if (wd == null) return;
                if (!PerWeapon.TryGetValue(key, out var r))
                {
                    int owner = __instance.OwnerEntityId;
                    if (!Owner.TryGetValue(owner, out var unit)) { Rebuild(); if (!Owner.TryGetValue(owner, out unit)) return; }
                    if (!Map.TryGetValue(unit, out var m)) { NoSwap.Add(key); return; }
                    var orig0 = wd.VisualRangeWeapon; string on = orig0 != null ? orig0.name ?? "" : "";
                    if (!m.TryGetValue(on, out var to) && !m.TryGetValue("*", out to)) { NoSwap.Add(key); return; }
                    r = on == to ? null : Get(to); if (r == null) { NoSwap.Add(key); return; }
                    string ot = "", rt = "";
                    try { ot = orig0 == null ? "" : orig0.GetIl2CppType().Name; rt = r.GetIl2CppType().Name; } catch { ot = "?"; rt = "!"; }
                    if (ot != rt) { NoSwap.Add(key); if (_typeSaid++ < 8) Plugin.L.LogWarning($"uaport: weapon fx: {unit} '{on}' is a {ot}, '{to}' a {rt} - not swapped (like for like only, CB-076)"); return; }
                    PerWeapon[key] = r;
                    if (Said.Add("upd|" + unit + "|" + on)) Plugin.L.LogInfo($"uaport: weapon fx swap: {unit}: {on} -> {to} on every frame of its weapon (owner #{owner})");
                }
                var orig = wd.VisualRangeWeapon; if (orig == null || orig.Pointer == r.Pointer) return;
                __state = orig; wd.VisualRangeWeapon = r;
            }
            catch { }
        }
        internal static void AfterUpdate(Code.Gameplay.Weapons.RangedVisualPuppetWeapon __instance, KingArt.VisualWeapon.VisualWeaponProjectile __state)
        {
            try { if (__state != null) { var wd = __instance?.WeaponData; if (wd != null) wd.VisualRangeWeapon = __state; } } catch { }
        }
        internal static void AfterCreate(KingArt.Data.WeaponData __0, KingArt.VisualWeapon.VisualWeaponProjectile __state)
        {
            try { if (__state != null && __0 != null) __0.VisualRangeWeapon = __state; } catch { }
        }
        internal static void AfterVisualRangeWeapon(Code.Gameplay.Weapons.RangedVisualPuppetWeapon __instance, ref KingArt.VisualWeapon.VisualWeaponProjectile __result)
        {
            try
            {
                if (!Enabled || __result == null || Map.Count == 0) return;
                int owner = __instance.OwnerEntityId;
                if (!Owner.TryGetValue(owner, out var unit)) { Rebuild(); if (!Owner.TryGetValue(owner, out unit)) return; }
                if (!Map.TryGetValue(unit, out var m)) return;
                string orig = __result.name ?? "";
                if (!m.TryGetValue(orig, out var to) && !m.TryGetValue("*", out to)) return;
                if (orig == to) return;
                var rep = Get(to); if (rep == null) return;
                __result = rep;
                if (Said.Add(unit + "|" + orig)) Plugin.L.LogInfo($"uaport: weapon fx swap: {unit}: {orig} -> {to}");
            }
            catch { }
        }
    }
    internal static class WeaponFxProbe
    {
        internal static bool Enabled;
        internal static readonly List<string> Forms = new List<string>();
        static readonly Dictionary<string, string> Path = new Dictionary<string, string>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static int _n;
        static string Where(UnityEngine.AddressableAssets.AssetReferenceGameObject a)
        {
            if (a == null) return "null";
            string g = a.AssetGUID ?? "";
            if (Path.TryGetValue(g, out var p)) return p;
            p = g;
            try
            {
                var op = UnityEngine.AddressableAssets.Addressables.LoadResourceLocationsAsync(new Il2CppSystem.Object(Il2CppInterop.Runtime.IL2CPP.ManagedStringToIl2Cpp(g)), null);
                var locs = op.WaitForCompletion();
                var l = locs?.TryCast<Il2CppSystem.Collections.Generic.List<UnityEngine.ResourceManagement.ResourceLocations.IResourceLocation>>();
                if (l != null && l.Count > 0) p = l[0].InternalId;
            }
            catch { }
            Path[g] = p; return p;
        }
        static string Owner(Transform t)
        {
            if (t == null) return "(no parent)";
            var r = t; int d = 0; while (r.parent != null && d++ < 30) r = r.parent;
            return r.name + " / " + t.name;
        }
        static void Say(string form, string asset, string owner)
        {
            if (_n > 160) return;
            string key = form + "|" + asset + "|" + owner;
            if (!Said.Add(key)) return;
            _n++; Plugin.L.LogInfo($"uaport: weapon fx probe: {form}: {asset} on {owner}");
        }
        internal static void BeforeSpawnT(UnityEngine.AddressableAssets.AssetReferenceGameObject __0, Transform __1) { try { Say("SpawnVisualEffect(T)", Where(__0), Owner(__1)); } catch { } }
        internal static void BeforeSpawnV(UnityEngine.AddressableAssets.AssetReferenceGameObject __0, Vector3 __1) { try { Say("SpawnVisualEffect(V)", Where(__0), $"at {__1}"); } catch { } }
        internal static void BeforeProjectile(KingArt.Events.ProjectileStartedEvent __0) { try { var vw = __0.VisualWeapon; var at = __0.Attachment; Say("ProjectileStarted", vw != null ? vw.name : "null", at != null ? Owner(at.TryCast<Transform>() ?? at.TryCast<Component>()?.transform) + " [" + at.GetIl2CppType().Name + "]" : "(no attachment)"); } catch (Exception e) { Say("ProjectileStarted", "error", e.Message); } }
        internal static void BeforePersistent(KingArt.Events.PersistentWeaponAttackStartedEvent __0) { try { var vw = __0.VisualWeapon; var en = __0.EffectNode; Say("PersistentStarted", vw != null ? vw.name : "null", en != null ? Owner(en.TryCast<Transform>()) + " [" + en.GetIl2CppType().Name + "] src " + __0.WeaponSourceId.ToString() : "src " + __0.WeaponSourceId.ToString()); } catch (Exception e) { Say("PersistentStarted", "error", e.Message); } }
        internal static void BeforeHitRanged(KingArt.Events.HitRangedAttackEvent __0) { try { Say("HitRanged", "origin entity " + __0.OriginEntityId.ToString(), "-"); } catch (Exception e) { Say("HitRanged", "error", e.Message); } }
        internal static void BeforeImpact(Il2CppSystem.Object __1) { try { var o = __1 == null ? null : __1.TryCast<UnityEngine.Object>(); Say("CreateImpactEffect", o != null ? o.name : "null", "-"); } catch { } }
    }
    internal static class WingFlap
    {
        internal static bool Enabled = true;
        internal static float SweepDeg = 60f, SweepPivotZ = -0.75f;
        sealed class Wing { public string SBone, EBone; public Vector3 S, E; public float Side; }
        sealed class Rig { public Vector3 Off; public float? Sweep; public float Amp = 1f; public List<Wing> Wings = new List<Wing>(); }
        static readonly Dictionary<string, Rig> Rigs = new Dictionary<string, Rig>();
        sealed class St { public Rig R; public Transform Model, Root; public Transform[] S, E; public float Phase, Born, Speed, LastT; public Vector3 LastPos; public bool Bad; public int Fails, Refinds; }
        static readonly Dictionary<int, St> Live = new Dictionary<int, St>();
        static readonly HashSet<int> Skip = new HashSet<int>();
        static IntPtr _battle; static bool _said;
        static Vector3 V(System.Text.Json.JsonElement a) => new Vector3((float)a[0].GetDouble(), (float)a[1].GetDouble(), (float)a[2].GetDouble());
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("wings", out var w)) return;
            foreach (var u in w.EnumerateObject())
            {
                var r = new Rig { Off = V(u.Value.GetProperty("root_offset")) };
                if (u.Value.TryGetProperty("sweep", out var sw)) r.Sweep = (float)sw.GetDouble();
                if (u.Value.TryGetProperty("amp", out var am)) r.Amp = (float)am.GetDouble();
                foreach (var x in u.Value.GetProperty("wings").EnumerateArray())
                    r.Wings.Add(new Wing { SBone = x.GetProperty("shoulder_bone").GetString(), EBone = x.GetProperty("elbow_bone").GetString(),
                                           S = V(x.GetProperty("shoulder")), E = V(x.GetProperty("elbow")), Side = (float)x.GetProperty("side").GetDouble() });
                Rigs[u.Name] = r;
            }
            Plugin.L.LogInfo($"uaport: wing flap rigs: {string.Join(", ", Rigs.Keys)}");
        }
        internal static void Note(int uid, Transform model)
        {
            if (!Enabled || Rigs.Count == 0 || model == null || Skip.Contains(uid)) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b != null && b.Pointer != _battle) { _battle = b.Pointer; Live.Clear(); Skip.Clear(); }
            int key = model.GetInstanceID();
            if (Live.TryGetValue(key, out var st)) { st.Model = model; return; }
            KingArt.BattleLib.Entities.Unit u;
            if (b?._unitSystem == null || !b._unitSystem.TryGetUnit(uid, out u) || u == null) return;
            if (u.Identifier == null || !Rigs.TryGetValue(u.Identifier, out var rig)) { Skip.Add(uid); return; }
            Live[key] = new St { R = rig, Model = model, Born = Time.time, LastT = Time.time, LastPos = model.position, Phase = (Math.Abs(key) * 0.6180339f % 1f) * 6.2832f };
        }
        internal static void Late()
        {
            if (!Enabled || Live.Count == 0) return;
            foreach (var kv in Live)
            {
                var st = kv.Value;
                try
                {
                    if (st.Bad || st.Model == null || Time.time - st.Born < 2f) continue;
                    if (st.Root != null && (st.Root == null || st.S.Any(t => t == null) || st.E.Any(t => t == null))) { st.Root = null; st.Refinds++; }
                    if (st.Root == null)
                    {
                        var all = st.Model.GetComponentsInChildren<Transform>(true);
                        Transform Find(string n) { foreach (var t in all) if (t != null && t.name == n) return t; return null; }
                        st.Root = Find("root_JNT");
                        st.S = st.R.Wings.Select(w => Find(w.SBone)).ToArray(); st.E = st.R.Wings.Select(w => Find(w.EBone)).ToArray();
                        if (st.Root == null || st.S.Any(t => t == null) || st.E.Any(t => t == null))
                        {
                            if (++st.Fails < 120) { st.Root = null; continue; }
                            st.Bad = true;
                            Plugin.L.LogWarning($"uaport: wing flap: unit #{kv.Key}: bones missing (root {(st.Root != null)}, wings {st.S.Count(t => t != null)}/{st.S.Length}+{st.E.Count(t => t != null)}/{st.E.Length})");
                            continue;
                        }
                        st.Fails = 0;
                        if (st.Refinds > 0 && st.Refinds <= 3) Plugin.L.LogInfo($"uaport: wing flap: unit #{kv.Key} bones found again after a skin re-bind ({st.Refinds})");
                        if (!_said) { _said = true; Plugin.L.LogInfo($"uaport: wing flap: unit #{kv.Key} flaps ({st.R.Wings.Count} wings, bones {string.Join(", ", st.R.Wings.Select(w => w.SBone + "/" + w.EBone))})"); }
                    }
                    float dt = Time.time - st.LastT;
                    if (dt > 0.05f)
                    {
                        float v = (st.Model.position - st.LastPos).magnitude / dt;
                        st.Speed = Mathf.Lerp(st.Speed, v, 0.35f); st.LastPos = st.Model.position; st.LastT = Time.time;
                    }
                    float fly = Mathf.Clamp01((st.Speed - 1f) / 4f);
                    float hz = Mathf.Lerp(0.55f, 1.1f, fly), a1 = Mathf.Lerp(16f, 32f, fly) * st.R.Amp, a2 = Mathf.Lerp(10f, 22f, fly) * st.R.Amp;
                    float ph = Time.time * hz * 6.2832f + st.Phase;
                    for (int k = 0; k < st.R.Wings.Count; k++)
                    {
                        var w = st.R.Wings[k];
                        var qSweep = Quaternion.AngleAxis(w.Side * (st.R.Sweep ?? SweepDeg), Vector3.up);
                        var qFlap = Quaternion.AngleAxis(w.Side * (5f * st.R.Amp + a1 * Mathf.Sin(ph)), Vector3.forward);
                        var q1 = qFlap * qSweep;
                        var q2 = Quaternion.AngleAxis(w.Side * (a2 * Mathf.Sin(ph - 0.9f)), Vector3.forward);
                        Vector3 s = w.S + st.R.Off, e = w.E + st.R.Off, p = s + new Vector3(0f, 0f, st.R.Sweep.HasValue && st.R.Sweep.Value == 0f ? 0f : SweepPivotZ);
                        Vector3 sNow = s + qFlap * ((p - s) + qSweep * (s - p)), eNow = s + qFlap * ((p - s) + qSweep * (e - p));
                        st.S[k].position = st.Root.TransformPoint(sNow);
                        st.S[k].rotation = st.Root.rotation * q1;
                        st.E[k].position = st.Root.TransformPoint(eNow);
                        st.E[k].rotation = st.Root.rotation * q1 * q2;
                    }
                }
                catch (Exception e)
                {
                    st.Root = null;
                    if (++st.Fails >= 120) { st.Bad = true; Plugin.L.LogWarning($"uaport: wing flap: unit #{kv.Key} stopped after repeated errors: " + e.Message); }
                    else if (st.Fails == 1) Plugin.L.LogInfo($"uaport: wing flap: unit #{kv.Key} error (bones looked up again): " + e.Message);
                }
            }
        }
    }
    internal static class BuildGate
    {
        internal static bool Enabled = true;
        static readonly Dictionary<string, string[]> Needs = new Dictionary<string, string[]>();
        static readonly HashSet<string> Said = new HashSet<string>();
        sealed class Cap { public string Per; public int Count; }
        static readonly Dictionary<string, Cap> Caps = new Dictionary<string, Cap>();
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (root.TryGetProperty("construction_requires", out var cr))
                foreach (var p in cr.EnumerateObject()) Needs[p.Name] = p.Value.EnumerateArray().Select(x => x.GetString()).ToArray();
            if (root.TryGetProperty("construction_caps", out var cc))
                foreach (var p in cc.EnumerateObject()) Caps[p.Name] = new Cap { Per = p.Value.GetProperty("per").GetString(), Count = p.Value.GetProperty("count").GetInt32() };
            Plugin.L.LogInfo($"uaport: building research locks loaded for {Needs.Count} buildings, UA caps for {Caps.Count}");
        }
        static int CountOf(Assets.Code.Gameplay.Structures.StructureSystem ss, KingArt.BattleLib.Factions.BattleSlotId sl, string sid)
        {
            var ids = new Il2CppSystem.Collections.Generic.List<int>(); int n = 0;
            try { ss.GetBattleSlotStructuresEntityIds(sl, ids); } catch { return 0; }
            for (int i = 0; i < ids.Count; i++) { try { if (ss._entityIdToStructureId.TryGetValue(ids[i], out var x) && ss.GetIdentifier(x) == sid) n++; } catch { } }
            return n;
        }
        internal static bool BeforeStartConstruction(KingArt.BattleLib.Construction.Commands.StartConstructionCommand command)
        {
            try
            {
                if (!Enabled || (Needs.Count == 0 && Caps.Count == 0) || command == null) return true;
                var b = KingArt.BattleLib.Battle.Instance; var rsys = b?._researchSystem; var cs = b?._constructionSystem;
                if (rsys == null || cs == null) return true;
                var sl = command.BattleSlotId;
                if (!cs.TryGetConstructionOption(sl, command.ConstructionOptionId, out var com) || com == null) return true;
                string oid = com.Identifier ?? "";
                foreach (var kv in Needs)
                {
                    if (!oid.EndsWith(kv.Key)) continue;
                    foreach (var rid in kv.Value)
                        if (!rsys.IsResearched(sl, rid))
                        {
                            if (Said.Add((int)sl + "|" + kv.Key)) Plugin.L.LogInfo($"uaport: building: slot {(int)sl} cannot build {kv.Key} yet - UA also needs {rid}");
                            return false;
                        }
                    Plugin.L.LogInfo($"uaport: building: slot {(int)sl} builds {kv.Key} (UA research {string.Join(", ", kv.Value)} done)");
                    break;
                }
                foreach (var kv in Caps)
                {
                    if (!oid.EndsWith(kv.Key)) continue;
                    var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>();
                    if (ss == null) break;
                    int have = CountOf(ss, sl, kv.Key), per = CountOf(ss, sl, kv.Value.Per);
                    if (have >= kv.Value.Count * per)
                    {
                        Plugin.L.LogInfo($"uaport: building: slot {(int)sl} cannot build {kv.Key} - UA allows {kv.Value.Count} per {kv.Value.Per} ({have} standing, {per} {kv.Value.Per})");
                        return false;
                    }
                    break;
                }
            }
            catch (Exception e) { if (Said.Add("err " + e.Message)) Plugin.L.LogWarning("uaport: building research lock check failed: " + e.Message); }
            return true;
        }
    }
    internal static class Caps
    {
        internal static bool Enabled = true;
        sealed class Use { public string Pool; public int Squad, Support; }
        sealed class Bonus { public string Pool, Type; public float Value; }
        static readonly Dictionary<string, Dictionary<string, float>> Pools = new Dictionary<string, Dictionary<string, float>>();
        static readonly Dictionary<string, Use> Usage = new Dictionary<string, Use>();
        static readonly Dictionary<string, int> UnitMax = new Dictionary<string, int>();
        static readonly Dictionary<string, List<Bonus>> Structures = new Dictionary<string, List<Bonus>>();
        static readonly Dictionary<int, Dictionary<string, float>> Added = new Dictionary<int, Dictionary<string, float>>();
        static readonly Dictionary<string, string> KeyOf = new Dictionary<string, string>();
        static readonly HashSet<string> Seen = new HashSet<string>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static IntPtr _battle;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("caps", out var c)) return;
            if (c.TryGetProperty("pools", out var pl))
                foreach (var p in pl.EnumerateObject())
                {
                    var d = new Dictionary<string, float>();
                    foreach (var kv in p.Value.EnumerateObject()) d[kv.Name] = kv.Value.GetSingle();
                    Pools[p.Name] = d;
                }
            if (c.TryGetProperty("units", out var us))
                foreach (var u in us.EnumerateObject())
                    Usage[u.Name] = new Use { Pool = u.Value.GetProperty("pool").GetString(), Squad = u.Value.GetProperty("squad").GetInt32(), Support = u.Value.GetProperty("support").GetInt32() };
            if (c.TryGetProperty("unit_max", out var um))
                foreach (var u in um.EnumerateObject()) UnitMax[u.Name] = u.Value.GetInt32();
            if (c.TryGetProperty("structures", out var ss))
                foreach (var s in ss.EnumerateObject())
                    Structures[s.Name] = s.Value.EnumerateArray().Select(e => new Bonus { Pool = e.GetProperty("pool").GetString(), Type = e.GetProperty("type").GetString(), Value = e.GetProperty("value").GetSingle() }).ToList();
            Plugin.L.LogInfo($"uaport: caps: UA pools {string.Join("; ", Pools.Select(p => $"{p.Key} squad {P(p.Key, "squad")}/{P(p.Key, "max_squad")} support {P(p.Key, "support")}/{P(p.Key, "max_support")}"))}; usage for {Usage.Count} units, limits for {UnitMax.Count}, bonuses at {Structures.Count} buildings" + (Enabled ? "" : " (UACaps off)"));
        }
        static float P(string pool, string k) => Pools.TryGetValue(pool, out var d) && d.TryGetValue(k, out var v) ? v : 0f;
        static float A(int slot, string pool, string type) => Added.TryGetValue(slot, out var d) && d.TryGetValue(pool + "|" + type, out var v) ? v : 0f;
        static void Fresh(KingArt.BattleLib.Battle b) { if (b.Pointer != _battle) { _battle = b.Pointer; Added.Clear(); Said.Clear(); } }
        static string KeyFor(string ident)
        {
            if (string.IsNullOrEmpty(ident)) return "";
            if (KeyOf.TryGetValue(ident, out var k)) return k;
            k = Usage.Keys.Concat(UnitMax.Keys).FirstOrDefault(x => Spells.Matches(ident, x)) ?? "";
            KeyOf[ident] = k;
            return k;
        }
        static float FromBuildings(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string pool, string type)
        {
            if (Structures.Count == 0) return 0f;
            var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); if (ss == null) return 0f;
            var ids = new Il2CppSystem.Collections.Generic.List<int>();
            try { ss.GetBattleSlotStructuresEntityIds(sl, ids); } catch { return 0f; }
            float sum = 0f;
            for (int i = 0; i < ids.Count; i++)
            {
                if (!ss._entityIdToStructureId.TryGetValue(ids[i], out var sid)) continue;
                string ident = null; try { ident = ss.GetIdentifier(sid); } catch { }
                if (ident == null || !Structures.TryGetValue(ident, out var bl)) continue;
                try { if (ss.GetCurrentPhase(sid).ToString() != "FinishedStructure") continue; } catch { }
                foreach (var x in bl) if (x.Pool == pool && x.Type == type) sum += x.Value;
            }
            return sum;
        }
        static float MaxOf(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string pool, string kind)
            => P(pool, "max_" + kind) + A((int)sl, pool, "max_" + kind + "_cap") + FromBuildings(b, sl, pool, "max_" + kind + "_cap");
        static float CapOf(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string pool, string kind)
            => Math.Min(P(pool, kind) + A((int)sl, pool, kind + "_cap") + FromBuildings(b, sl, pool, kind + "_cap"), MaxOf(b, sl, pool, kind));
        static Dictionary<string, int> Count(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, out int queued)
        {
            var n = new Dictionary<string, int>(); queued = 0;
            var us = b._unitSystem;
            if (us != null)
            {
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { }
                for (int i = 0; i < ids.Count; i++)
                {
                    try
                    {
                        KingArt.BattleLib.Entities.Unit u;
                        if (!us.TryGetUnit(ids[i], out u) || u == null || u.MemberCount <= 0) continue;
                        string ident = u.Identifier ?? "", k = KeyFor(ident);
                        if (k.Length == 0) continue;
                        Seen.Add(ident);
                        n[k] = (n.TryGetValue(k, out var c) ? c : 0) + 1;
                    }
                    catch { }
                }
            }
            var ps = b._productionSystem;
            if (ps != null)
                foreach (var ident in Seen)
                {
                    int q = 0; try { q = ps.GetUnitInProductionCountForBattleSlotWithIdentifier(sl, ident); } catch { }
                    if (q <= 0) continue;
                    string k = KeyFor(ident);
                    n[k] = (n.TryGetValue(k, out var c) ? c : 0) + q; queued += q;
                }
            return n;
        }
        static int Used(Dictionary<string, int> n, string pool, string kind)
        {
            int used = 0;
            foreach (var kv in n) if (Usage.TryGetValue(kv.Key, out var u) && u.Pool == pool) used += kv.Value * (kind == "squad" ? u.Squad : u.Support);
            return used;
        }
        internal static string Status(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl)
        {
            if (!Enabled || Pools.Count == 0 || b == null) return "";
            var n = Count(b, sl, out int q);
            return string.Join("; ", Pools.Keys.Select(p => $"{p} squad {Used(n, p, "squad")}/{CapOf(b, sl, p, "squad"):0} support {Used(n, p, "support")}/{CapOf(b, sl, p, "support"):0}")) + (q > 0 ? $" ({q} queued)" : "");
        }
        internal static void AddEffect(int slot, string pool, string type, float value, string why)
        {
            var b = KingArt.BattleLib.Battle.Instance; if (b == null || string.IsNullOrEmpty(pool)) return;
            Fresh(b);
            var sl = (KingArt.BattleLib.Factions.BattleSlotId)slot;
            string kind = type.Contains("support") ? "support" : "squad";
            float before = CapOf(b, sl, pool, kind);
            if (!Added.TryGetValue(slot, out var d)) Added[slot] = d = new Dictionary<string, float>();
            d[pool + "|" + type] = (d.TryGetValue(pool + "|" + type, out var o) ? o : 0f) + value;
            Plugin.L.LogInfo($"uaport: caps: slot {slot} completed {why}: {pool} {kind} cap {before:0} -> {CapOf(b, sl, pool, kind):0} (max {MaxOf(b, sl, pool, kind):0}); now {Status(b, sl)}");
        }
        internal static bool Allows(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string ident, bool quiet, out string why)
        {
            why = null;
            if (!Enabled || Pools.Count == 0 || b == null) return true;
            string key = KeyFor(ident); if (key.Length == 0) return true;
            Fresh(b); Seen.Add(ident);
            var n = Count(b, sl, out int q);
            if (Said.Add("start|" + (int)sl)) Plugin.L.LogInfo($"uaport: caps: slot {(int)sl} first capped order this battle; {Status(b, sl)}");
            if (Usage.TryGetValue(key, out var u))
                foreach (var kind in new[] { "squad", "support" })
                {
                    int need = kind == "squad" ? u.Squad : u.Support; if (need <= 0) continue;
                    int used = Used(n, u.Pool, kind); float cap = CapOf(b, sl, u.Pool, kind);
                    if (used + need > cap + 0.01f) { why = $"UA {u.Pool} {kind} cap {used}/{cap:0}, needs {need} ({(kind == "squad" ? "Squad" : "Vehicle")} limit reached!){(q > 0 ? $", {q} queued" : "")}"; break; }
                }
            if (why == null && UnitMax.TryGetValue(key, out var mx) && n.TryGetValue(key, out var have) && have >= mx) why = $"UA allows {mx} ({have} alive or queued)";
            if (why != null)
            {
                if (Said.Add((int)sl + "|" + key + "|" + why)) Plugin.L.LogInfo($"uaport: caps: slot {(int)sl} cannot train {key} - {why}");
                return false;
            }
            if (!quiet && !PackAI.Drives((int)sl)) Plugin.L.LogInfo($"uaport: caps: slot {(int)sl} trains {key}; {Status(b, sl)}");
            return true;
        }
    }
    internal static class Grenades
    {
        internal static bool Enabled = true;
        static string _abi = "";
        static readonly List<string> Never = new List<string>();
        static readonly List<(string topic, HashSet<string> units)> Unlocks = new List<(string, HashSet<string>)>();
        static readonly Dictionary<int, bool> State = new Dictionary<int, bool>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            Unlocks.Clear(); Never.Clear();
            if (root.TryGetProperty("weapons", out var w) && w.TryGetProperty("stock_grenade", out var g)) _abi = g.GetString() ?? "";
            if (root.TryGetProperty("weapons", out var w2) && w2.TryGetProperty("stock_locked", out var nl)) Never.AddRange(nl.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrEmpty(x)));
            if (root.TryGetProperty("ua_effects", out var all))
                foreach (var t in all.EnumerateObject())
                    foreach (var e in t.Value.EnumerateArray())
                        if (e.TryGetProperty("type", out var ty) && ty.GetString() == "grenade" && e.TryGetProperty("stock", out var st) && st.ValueKind == System.Text.Json.JsonValueKind.True && e.TryGetProperty("units", out var us))
                            Unlocks.Add((t.Name, new HashSet<string>(us.EnumerateArray().Select(x => x.GetString()))));
            if (_abi.Length > 0) Plugin.L.LogInfo($"uaport: grenades: stock throw {_abi}; {Unlocks.Count} UA grenade topic(s) unlock it ({string.Join(", ", Unlocks.Select(x => x.topic + ": " + x.units.Count + " squads"))})" + (Enabled ? "" : " (UAGrenades off)"));
        }
        internal static void Tick()
        {
            if (!Enabled || _abi.Length == 0) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; State.Clear(); lock (Said) Said.Clear(); }
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; var us = b._unitSystem; var abs = b._abilitySystem; var rsys = b._researchSystem;
            if (bps == null || us == null || abs == null || rsys == null) return;
            var mt = KingArt.BattleLib.Abilities.AbilityType.MultiStep;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                var open = new Dictionary<string, string>();
                foreach (var (topic, units) in Unlocks) { bool done = false; try { done = rsys.IsResearched(sl, topic); } catch { } if (done) foreach (var u in units) open[u] = topic; }
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    int id = ids[i];
                    try
                    {
                        KingArt.BattleLib.Entities.Unit u; if (!us.TryGetUnit(id, out u) || u == null) continue;
                        string ident = u.Identifier;
                        if (!ident.StartsWith("unit_cha_") && !ident.StartsWith("unit_dae_")) continue;
                        foreach (var nv in Never)
                            if (abs.HasAbility(mt, id, nv, out var aid0, false) && abs.IsAbilityEnabled(mt, nv, id))
                            {
                                abs.SetAbilityEnabled(id, nv, mt, false, KingArt.BattleLib.Abilities.AbilityDisableReason.TemporarilyLocked);
                                bool f0; lock (Said) f0 = Said.Add(s + "|" + ident + "|never|" + nv);
                                if (f0) Plugin.L.LogInfo($"uaport: grenades: slot {s} {ident} #{id} {nv} locked for good (UA gives this squad no thrown ability)");
                            }
                        if (!abs.HasAbility(mt, id, _abi, out var aid, false)) continue;
                        bool want = open.ContainsKey(ident), cur = abs.IsAbilityEnabled(mt, _abi, id);
                        bool had = State.TryGetValue(id, out var prev);
                        if (cur == want) { State[id] = want; continue; }
                        abs.SetAbilityEnabled(id, _abi, mt, want, KingArt.BattleLib.Abilities.AbilityDisableReason.TemporarilyLocked);
                        State[id] = want;
                        bool back = had && prev == want;
                        var need = Unlocks.Where(x => x.units.Contains(ident)).Select(x => x.topic).ToList();
                        string msg = want ? $"grenade throw unlocked by {open[ident]}" : need.Count > 0 ? $"grenade throw locked (UA needs {string.Join(" or ", need)})" : "grenade throw locked for good (UA gives this squad no grenades)";
                        bool first; lock (Said) first = Said.Add(s + "|" + ident + "|" + want + (back ? "|back" : ""));
                        if (first) Plugin.L.LogInfo($"uaport: grenades: slot {s} {ident} #{id} {msg}" + (back ? " - the game had switched it back" : ""));
                    }
                    catch (Exception e) { bool f; lock (Said) f = Said.Add("err " + e.Message); if (f) Plugin.L.LogWarning("uaport: grenades: " + e.Message); }
                }
            }
        }
    }
    internal static class BalanceComp
    {
        internal static bool Enabled = true;
        internal static Dictionary<string, float> Factor = new Dictionary<string, float>();
        internal static Dictionary<string, float> TplArmor = new Dictionary<string, float>();
        internal static Dictionary<string, float> TplInvuln = new Dictionary<string, float>();
        internal static bool SpeedEnabled = true;
        internal static Dictionary<string, float> ModelSpeed = new Dictionary<string, float>();
        internal static readonly System.Collections.Concurrent.ConcurrentDictionary<int, float> SpeedById = new System.Collections.Concurrent.ConcurrentDictionary<int, float>();
        static Dictionary<string, string> Templates = new Dictionary<string, string>();
        internal static void Load(System.Text.Json.JsonElement root)
        {
            var t = new Dictionary<string, string>();
            if (root.TryGetProperty("balance_templates", out var bt)) foreach (var p in bt.EnumerateObject()) t[p.Name] = p.Value.GetString() ?? "";
            Templates = t;
        }
        internal static bool StockArmor(string unit, out float a) { a = 0f; return Enabled && Templates.TryGetValue(unit, out var tpl) && TplArmor.TryGetValue(tpl, out a); }
        internal static bool StockInvuln(string unit, out float a) { a = 0f; return Enabled && Templates.TryGetValue(unit, out var tpl) && TplInvuln.TryGetValue(tpl, out a); }
        static IntPtr _battle;
        internal static bool Active => Enabled && Factor.Count > 0;
        internal static void Refresh(IntPtr battle)
        {
            if (battle == _battle) return; _battle = battle;
            var f = new Dictionary<string, float>(); var ta = new Dictionary<string, float>(); var ti = new Dictionary<string, float>(); var msp = new Dictionary<string, float>(); SpeedById.Clear();
            var rxs = new System.Text.RegularExpressions.Regex(@"^Model (\S+) _RunSpeed_k__BackingField: ([\d.]+) -> ([\d.]+)");
            try
            {
                string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "balance", "applied.txt");
                if (Enabled && System.IO.File.Exists(path))
                {
                    var start = System.Diagnostics.Process.GetCurrentProcess().StartTime.AddMinutes(-2);
                    bool session = false; var rx = new System.Text.RegularExpressions.Regex(@"^Weapon (\S+) _damage: ([\d.]+) -> ([\d.]+)"); var rxa = new System.Text.RegularExpressions.Regex(@"^Unit (\S+) _armor: ([\d.]+) -> ([\d.]+)"); var rxi = new System.Text.RegularExpressions.Regex(@"^Unit (\S+) _invulnerabilitySave: ([\d.]+) -> ([\d.]+)");
                    foreach (var line in System.IO.File.ReadAllLines(path))
                    {
                        if (line.StartsWith("--- ") && line.Length > 23)
                        { session = DateTime.TryParse(line.Substring(4, 19), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) && t >= start; continue; }
                        if (!session) continue;
                        var msm = rxs.Match(line);
                        if (msm.Success) { if (!msp.ContainsKey(msm.Groups[1].Value)) { float sa = float.Parse(msm.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), sb = float.Parse(msm.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture); msp[msm.Groups[1].Value] = (sa > 0f && sb > 0f) ? sa / sb : 1f; } continue; }
                        var mi = rxi.Match(line);
                        if (mi.Success) { if (!ti.ContainsKey(mi.Groups[1].Value)) { float a1 = float.Parse(mi.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), b1 = float.Parse(mi.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture); if (Math.Abs(a1 - b1) > 0.0001f) ti[mi.Groups[1].Value] = a1; } continue; }
                        var ma = rxa.Match(line);
                        if (ma.Success && !ta.ContainsKey(ma.Groups[1].Value)) { float a0 = float.Parse(ma.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), b0 = float.Parse(ma.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture); if (Math.Abs(a0 - b0) > 0.001f) ta[ma.Groups[1].Value] = a0; continue; }
                        var m = rx.Match(line); if (!m.Success || f.ContainsKey(m.Groups[1].Value)) continue;
                        float a = float.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), b2 = float.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
                        if (a > 0f && b2 > 0f && Math.Abs(a - b2) > 0.001f) f[m.Groups[1].Value] = a / b2;
                    }
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: balance counter-scale: " + e.Message); }
            Factor = f; TplArmor = ta; TplInvuln = ti; ModelSpeed = msp.Where(kv => Math.Abs(kv.Value - 1f) > 0.001f).ToDictionary(kv => kv.Key, kv => kv.Value);
            Plugin.L.LogInfo($"uaport: balance speed undo: {ModelSpeed.Count} model(s) with a changed run speed this session" + (SpeedEnabled ? "" : " (UABalanceSpeedUndo off)") + (ModelSpeed.Count > 0 ? ", e.g. " + string.Join(", ", ModelSpeed.Take(3).Select(kv => kv.Key + " x" + kv.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))) : ""));
            Plugin.L.LogInfo($"uaport: balance counter-scale: {f.Count} weapon(s) changed by a balance mod this session, {ta.Count} template armour, {ti.Count} invulnerable-save change(s)" + (Enabled ? "" : " (UABalanceCounterScale off)") + (f.Count > 0 ? " - e.g. " + string.Join(", ", f.Take(3).Select(x => x.Key + " x" + x.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))) : ""));
        }
    }
    internal static class DamageParity
    {
        internal static bool Enabled = false;
        internal static readonly Dictionary<string, float[]> Units = new Dictionary<string, float[]>();
        internal static bool Active => Enabled && Units.Count > 0;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            Units.Clear();
            if (root.TryGetProperty("damage_parity", out var dp) && dp.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var u in dp.EnumerateObject())
                {
                    if (u.Value.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                    var a = u.Value.EnumerateArray().Select(x => x.GetSingle()).ToArray();
                    if (a.Length != 10 || a.Any(x => !(x >= 0f) || x > 100f)) { Plugin.L.LogWarning($"uaport: damage parity: {u.Name} skipped (needs 10 factors 0-100)"); continue; }
                    Units[u.Name] = a;
                }
            Plugin.L.LogInfo($"uaport: damage parity: {Units.Count} unit(s)" + (Enabled ? "" : " (UADamageParity off)"));
        }
    }
    internal static class ResearchDamage
    {
        internal static bool Enabled = true;
        sealed class E { public string Topic = "", Kind = "all"; public float Ua = 1f, Carried = 1f; public string[] Units = new string[0], Requires = new string[0]; }
        static readonly List<E> All = new List<E>();
        static volatile Dictionary<long, float> Map = new Dictionary<long, float>();
        static volatile Dictionary<long, float[]> TagMap = new Dictionary<long, float[]>();
        static long Key(KingArt.BattleLib.Public.Stats.StatsHandle h) { var idn = h.Entity._Identity_k__BackingField; return ((long)idn.Generation << 32) | (uint)idn.Id; }
        static readonly Dictionary<int, HashSet<string>> Done = new Dictionary<int, HashSet<string>>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            All.Clear();
            if (!root.TryGetProperty("ua_effects", out var fx)) return;
            foreach (var t in fx.EnumerateObject())
                foreach (var e in t.Value.EnumerateArray())
                {
                    if (!e.TryGetProperty("type", out var ty) || ty.GetString() != "weapon_damage") continue;
                    All.Add(new E { Topic = t.Name, Kind = e.TryGetProperty("kind", out var k) ? k.GetString() ?? "all" : "all",
                                    Ua = e.TryGetProperty("ua", out var u) ? u.GetSingle() : 1f, Carried = e.TryGetProperty("carried", out var c) ? c.GetSingle() : 1f,
                                    Units = e.TryGetProperty("units", out var us) ? us.EnumerateArray().Select(x => x.GetString()).ToArray() : new string[0],
                                    Requires = e.TryGetProperty("requires", out var rq) && rq.ValueKind == System.Text.Json.JsonValueKind.Array ? rq.EnumerateArray().Select(x => x.GetString()).ToArray() : new string[0] });
                }
            Plugin.L.LogInfo($"uaport: research damage: {All.Count} UA weapon research entries on {All.Select(x => x.Topic).Distinct().Count()} topics" + (Enabled ? "" : " (UAResearchDamage off)"));
        }
        internal static void AfterDamageMultiplier(KingArt.BattleLib.Public.Stats.StatsHandle __0, KingArt.BattleLib.Combat.DamageModel.DamageModelTag __1, ref float __2, ref bool __result)
        {
            var m = Map; var tm = TagMap; if (m.Count == 0 && tm.Count == 0) return;
            try
            {
                long key = Key(__0);
                float f = 1f; bool hit = false;
                if (m.Count > 0 && m.TryGetValue(key, out var f0)) { f = f0; hit = true; }
                if (tm.Count > 0 && tm.TryGetValue(key, out var arr)) { int t = (int)__1; if (t >= 0 && t < arr.Length) { f *= arr[t]; hit = true; } }
                if (!hit) return;
                if (!__result) { __result = true; __2 = 1f; }
                __2 *= f;
            }
            catch { }
        }
        internal static void Tick()
        {
            if (!Enabled || (All.Count == 0 && BuffAuras.DamageExtra.Count == 0 && WeaponOptions.Extra.Count == 0 && StructWeapons.Count == 0 && !BalanceComp.Enabled && !DamageParity.Active)) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) { if (Map.Count > 0) Map = new Dictionary<long, float>(); if (TagMap.Count > 0) TagMap = new Dictionary<long, float[]>(); return; }
            if (b.Pointer != _battle) { _battle = b.Pointer; Done.Clear(); lock (Said) Said.Clear(); Map = new Dictionary<long, float>(); TagMap = new Dictionary<long, float[]>(); }
            BalanceComp.Refresh(b.Pointer);
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; var us = b._unitSystem; var cs = b._combatSystem; var rsys = b._researchSystem;
            if (bps == null || us == null || cs == null || rsys == null) return;
            var map = new Dictionary<long, float>(); var tmap = new Dictionary<long, float[]>();
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                bool chaos; try { if (!bps.IsBattleSlotIdValid(sl)) continue; chaos = (int)bps.GetFaction(sl) == ChaosPaint.ChaosFaction; } catch { continue; }
                if (!Done.TryGetValue(s, out var done)) Done[s] = done = new HashSet<string>();
                foreach (var topic in chaos ? All.Select(x => x.Topic).Distinct() : Enumerable.Empty<string>())
                {
                    if (done.Contains(topic)) continue;
                    bool r = false; try { r = rsys.IsResearched(sl, topic); } catch { }
                    if (!r) continue;
                    done.Add(topic);
                    var parts = All.Where(x => x.Topic == topic && Math.Abs(x.Ua - 1f) > 0.001f)
                                   .Select(x => $"{x.Kind} x{x.Ua.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} on {string.Join(",", x.Units.Select(u => u.Replace("unit_", "")))}").ToList();
                    Plugin.L.LogInfo($"uaport: weapons: slot {s} completed {topic}: " + (parts.Count > 0 ? "UA " + string.Join("; ", parts) : "no UA damage change on our squads") + " (helpers apply it; ModKit's research effect does not reach Chaos squads, CB-035)");
                }
                var extra = BuffAuras.DamageExtra;
                var wextra = WeaponOptions.Extra;
                bool bal = chaos && BalanceComp.Active;
                bool par = chaos && DamageParity.Active;
                if (done.Count == 0 && extra.Count == 0 && wextra.Count == 0 && (!chaos || StructWeapons.Count == 0) && !bal && !par) continue;
                var fr = new Dictionary<string, float>(); var fm = new Dictionary<string, float>();
                foreach (var x in All)
                {
                    if (!done.Contains(x.Topic)) continue;
                    if (x.Requires.Length > 0) { bool all = false; try { all = x.Requires.All(q => rsys.IsResearched(sl, q)); } catch { } if (!all) continue; }
                    foreach (var u in x.Units)
                    {
                        if (x.Kind != "melee") fr[u] = (fr.TryGetValue(u, out var a) ? a : 1f) * x.Ua;
                        if (x.Kind != "ranged") fm[u] = (fm.TryGetValue(u, out var c) ? c : 1f) * x.Ua;
                    }
                }
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    int id = ids[i];
                    try
                    {
                        KingArt.BattleLib.Entities.Unit u; if (!us.TryGetUnit(id, out u) || u == null) continue;
                        string ident = u.Identifier;
                        if (bal && BalanceComp.StockArmor(ident, out var sArm)) { int sc = s, ic = id; string nc = ident; float ac = sArm; SimQueue.Enqueue("balarmor " + ic, () => StatsRoute.Apply(sc, ic, nc, "Armor", 1f, ac, "balance counter-scale")); }
                        if (bal && BalanceComp.StockInvuln(ident, out var sInv)) { int sc2 = s, ic2 = id; string nc2 = ident; float iv = sInv; SimQueue.Enqueue("balinv " + ic2, () => StatsRoute.Apply(sc2, ic2, nc2, "InvulnerabilitySave", 1f, iv, "balance counter-scale")); }
                        if (bal && BalanceComp.SpeedEnabled && BalanceComp.ModelSpeed.Count > 0)
                        {
                            float sf = 1f;
                            try { if (us.TryGetUnitId(id, out var uidS)) { var smS = us.GetUnitData(uidS)?.Models; for (int j = 0; smS != null && j < smS.Length; j++) if (smS[j] != null && BalanceComp.ModelSpeed.TryGetValue(smS[j].ModelDataIdentifier, out var f0)) { sf = f0; break; } } } catch { }
                            if (Math.Abs(sf - 1f) > 0.001f)
                            {
                                BalanceComp.SpeedById[id] = sf;
                                if (!StatsRoute.Routes(id, "MotionSpeed")) { int sc3 = s, ic3 = id; string nc3 = ident; SimQueue.Enqueue("balspeed " + ic3, () => StatsRoute.Apply(sc3, ic3, nc3, "MotionSpeed", 1f, null, "balance speed undo")); }
                            }
                        }
                        float r = fr.TryGetValue(ident, out var rv) ? rv : 1f, me = fm.TryGetValue(ident, out var mv) ? mv : 1f;
                        if (extra.TryGetValue(id, out var ex)) { r *= ex.r; me *= ex.m; }
                        if (wextra.TryGetValue(id, out var wx)) { r *= wx.r; me *= wx.m; }
                        float[] pt = null; bool hasPar = par && DamageParity.Units.TryGetValue(ident, out pt);
                        if (Math.Abs(r - 1f) < 0.0005f && Math.Abs(me - 1f) < 0.0005f && !bal && !hasPar) continue;
                        var wl = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Combat.WeaponModelId>();
                        cs.FillWeaponModelIds(id, KingArt.BattleLib.Combat.WeaponIterationMode.IncludeMembers, KingArt.BattleLib.Combat.CombatInteractionType.Any, wl, false);
                        if (hasPar)
                        {
                            for (int k = 0; k < wl.Count; k++) { try { tmap[Key(cs.GetWeaponStatsHandle(wl[k]))] = pt; } catch { } }
                            bool pf; lock (Said) pf = Said.Add("par|" + s + "|" + id + "|" + wl.Count);
                            if (pf) Plugin.L.LogInfo($"uaport: damage parity: slot {s} {ident} #{id}: {wl.Count} weapon(s), per tag [{string.Join(" ", pt.Select((x, ti) => ti + "=" + x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Skip(1))}]");
                        }
                        int nr = 0, nm = 0, nb = 0;
                        for (int k = 0; k < wl.Count; k++)
                        {
                            string wt = ""; try { wt = cs.GetWeapon(wl[k]).WeaponType.ToString(); } catch { }
                            bool melee = wt == "Melee" || wt == "Charge";
                            float f = melee ? me : r;
                            if (bal) { string wn = null; try { cs.TryGetWeaponIdentifier(wl[k], out wn); } catch { } if (wn != null && BalanceComp.Factor.TryGetValue(wn, out var bf)) { f *= bf; nb++; } }
                            if (Math.Abs(f - 1f) < 0.0005f) continue;
                            map[Key(cs.GetWeaponStatsHandle(wl[k]))] = f;
                            if (melee) nm++; else nr++;
                        }
                        bool first; lock (Said) first = Said.Add(s + "|" + id + "|" + r.ToString("0.###") + "|" + me.ToString("0.###") + "|" + nr + "|" + nm + "|" + nb);
                        if (first && nb > 0) Plugin.L.LogInfo($"uaport: balance counter-scale: slot {s} {ident} #{id}: {nb} modded weapon(s) set back to stock damage");
                        if (first) Plugin.L.LogInfo($"uaport: weapons: slot {s} {ident} #{id}: ranged x{r.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} on {nr} weapon(s), melee x{me.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} on {nm} (UA research)");
                    }
                    catch (Exception e) { bool f2; lock (Said) f2 = Said.Add("err " + e.Message); if (f2) Plugin.L.LogWarning("uaport: research damage: " + e.Message); }
                }
                if (chaos && StructWeapons.Count > 0)
                {
                    try
                    {
                        var sf = new Dictionary<string, float>();
                        foreach (var x in StructWeapons)
                        {
                            bool ok = false; try { ok = rsys.IsResearched(sl, x.Topic) && x.Requires.All(q => rsys.IsResearched(sl, q)); } catch { }
                            if (!ok) continue;
                            foreach (var st in x.Structures) sf[st] = (sf.TryGetValue(st, out var a0) ? a0 : 1f) * x.Damage;
                        }
                        if (sf.Count > 0)
                        {
                            var sts = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>();
                            var sids = new Il2CppSystem.Collections.Generic.List<int>(); sts?.GetBattleSlotStructuresEntityIds(sl, sids);
                            for (int i = 0; i < sids.Count; i++)
                            {
                                if (!sts._entityIdToStructureId.TryGetValue(sids[i], out var sx)) continue;
                                string sident = sts.GetIdentifier(sx) ?? ""; if (!sf.TryGetValue(sident, out var f) || Math.Abs(f - 1f) < 0.0005f) continue;
                                var wl = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Combat.WeaponModelId>();
                                cs.FillWeaponModelIds(sids[i], KingArt.BattleLib.Combat.WeaponIterationMode.IncludeMembers, KingArt.BattleLib.Combat.CombatInteractionType.Any, wl, false);
                                for (int k = 0; k < wl.Count; k++) map[Key(cs.GetWeaponStatsHandle(wl[k]))] = f;
                                bool first; lock (Said) first = Said.Add("st|" + s + "|" + sids[i] + "|" + f.ToString("0.###"));
                                if (first) Plugin.L.LogInfo($"uaport: weapons: slot {s} {sident} #{sids[i]}: building weapons x{f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} on {wl.Count} weapon(s) (UA building research)");
                            }
                        }
                    }
                    catch (Exception e) { bool f2; lock (Said) f2 = Said.Add("err st " + e.Message); if (f2) Plugin.L.LogWarning("uaport: building weapons: " + e.Message); }
                }
            }
            Map = map;
            TagMap = tmap;
        }
        sealed class SW { public string Topic; public string[] Structures, Requires; public float Damage; }
        static readonly List<SW> StructWeapons = new List<SW>();
        internal static void LoadStructures(System.Text.Json.JsonElement root)
        {
            StructWeapons.Clear();
            if (!root.TryGetProperty("structure_weapons", out var r) || r.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            foreach (var kv in r.EnumerateObject())
                foreach (var e in kv.Value.EnumerateArray())
                    StructWeapons.Add(new SW { Topic = kv.Name, Structures = e.GetProperty("structures").EnumerateArray().Select(x => x.GetString()).ToArray(),
                                               Requires = e.TryGetProperty("requires", out var q) ? q.EnumerateArray().Select(x => x.GetString()).ToArray() : new string[0],
                                               Damage = (float)e.GetProperty("damage").GetDouble() });
            Plugin.L.LogInfo($"uaport: building weapons: {StructWeapons.Count} UA building weapon research entries ({StructWeapons.Select(x => x.Topic).Distinct().Count()} topics)");
        }
    }
    internal static class DamageTaken
    {
        internal static bool Enabled = true;
        sealed class E { public string Topic = "", Type = "", Kind = "all", Ua = ""; public float Factor = 1f, Add = float.NaN, Base = float.NaN; public string[] Units = new string[0]; public bool LeaderOnly; public HashSet<string> Leaders = new HashSet<string>(); }
        static readonly List<E> All = new List<E>();
        static volatile Dictionary<int, (float all, float ranged, float melee)> Map = new Dictionary<int, (float, float, float)>();
        static readonly Dictionary<int, HashSet<string>> Done = new Dictionary<int, HashSet<string>>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            All.Clear();
            if (!root.TryGetProperty("ua_effects", out var fx)) return;
            foreach (var t in fx.EnumerateObject())
                foreach (var e in t.Value.EnumerateArray())
                {
                    string ty = e.TryGetProperty("type", out var tv) ? tv.GetString() ?? "" : "";
                    if (ty != "max_hp" && ty != "taken") continue;
                    var x = new E { Topic = t.Name, Type = ty,
                                    Kind = e.TryGetProperty("kind", out var k) && k.ValueKind == System.Text.Json.JsonValueKind.String ? k.GetString() : "all",
                                    Ua = e.TryGetProperty("ua", out var u) && u.ValueKind == System.Text.Json.JsonValueKind.String ? u.GetString() : "",
                                    Factor = e.TryGetProperty("factor", out var f) && f.ValueKind == System.Text.Json.JsonValueKind.Number ? f.GetSingle() : 1f,
                                    Units = e.TryGetProperty("units", out var us) ? us.EnumerateArray().Select(z => z.GetString()).ToArray() : new string[0],
                                    LeaderOnly = e.TryGetProperty("leaders", out var le) && le.ValueKind == System.Text.Json.JsonValueKind.Array && le.GetArrayLength() > 0 };
                    if (x.LeaderOnly) x.Leaders = new HashSet<string>(le.EnumerateArray().Select(z => z.GetString()));
                    if (e.TryGetProperty("add", out var ad) && ad.ValueKind == System.Text.Json.JsonValueKind.Number && e.TryGetProperty("base", out var ba) && ba.ValueKind == System.Text.Json.JsonValueKind.Number && ba.GetSingle() > 0f)
                    { x.Add = ad.GetSingle(); x.Base = ba.GetSingle(); }
                    if (x.Factor > 0f && Math.Abs(x.Factor - 1f) > 0.0005f) All.Add(x);
                }
            Plugin.L.LogInfo($"uaport: toughness: {All.Count} UA health/armour research entries on {All.Select(x => x.Topic).Distinct().Count()} topics" + (Enabled ? "" : " (UAResearchToughness off)"));
        }
        internal static void AfterTypeResistance(KingArt.BattleLib.Combat.DamageModel __instance, ref float __0, KingArt.BattleLib.Public.Combat.DamageCause.DamageType __1)
        {
            try { if (((int)__1 & 2) != 0) ClawSnap.NoteMeleeHit(__instance.EntityId); } catch { }
            var m = Map; if (m.Count == 0) return;
            try
            {
                if (!m.TryGetValue(__instance.EntityId, out var f)) return;
                int ty = (int)__1; float g = f.all;
                if ((ty & 1) != 0) g *= f.ranged;
                if ((ty & 2) != 0) g *= f.melee;
                __0 *= g;
            }
            catch { }
        }
        internal static void Tick()
        {
            if (!Enabled || (All.Count == 0 && BuffAuras.TakenExtra.Count == 0)) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) { if (Map.Count > 0) Map = new Dictionary<int, (float, float, float)>(); return; }
            if (b.Pointer != _battle) { _battle = b.Pointer; Done.Clear(); lock (Said) Said.Clear(); Map = new Dictionary<int, (float, float, float)>(); }
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; var us = b._unitSystem; var rsys = b._researchSystem; var cs = b._combatSystem;
            if (bps == null || us == null || rsys == null) return;
            var map = new Dictionary<int, (float, float, float)>();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                if (!Done.TryGetValue(s, out var done)) Done[s] = done = new HashSet<string>();
                foreach (var topic in All.Select(x => x.Topic).Distinct())
                {
                    if (done.Contains(topic)) continue;
                    bool r = false; try { r = rsys.IsResearched(sl, topic); } catch { }
                    if (!r) continue;
                    done.Add(topic);
                    var parts = All.Where(x => x.Topic == topic).Select(x => (x.Type == "max_hp" ? $"health x{x.Factor.ToString("0.###", inv)} = damage taken x{(1f / x.Factor).ToString("0.###", inv)}" : $"{x.Kind} damage taken x{x.Factor.ToString("0.###", inv)}")
                                                                          + $" on {string.Join(",", x.Units.Select(u => u.Replace("unit_", "")))}" + (x.Ua.Length > 0 ? $" (UA {x.Ua})" : "") + (x.LeaderOnly ? (x.Type == "max_hp" && !float.IsNaN(x.Add) ? " [leader models: added to the squad's pool]" : " [leader models only: not carried, B2]") : ""));
                    Plugin.L.LogInfo($"uaport: toughness: slot {s} completed {topic}: " + string.Join("; ", parts));
                }
                if (done.Count == 0) continue;
                var fa = new Dictionary<string, (float a, float r, float m)>();
                var hpAdd = new Dictionary<string, (float sum, float bas)>(); var arAdd = new Dictionary<string, (float sum, float bas)>();
                foreach (var x in All)
                {
                    if (!done.Contains(x.Topic) || x.LeaderOnly) continue;
                    bool additive = !float.IsNaN(x.Add) && !float.IsNaN(x.Base);
                    foreach (var u in x.Units)
                    {
                        if (additive && x.Type == "max_hp") { (float sum, float bas) h = hpAdd.TryGetValue(u, out var hv) ? hv : (0f, x.Base); h.sum += x.Add; hpAdd[u] = h; continue; }
                        if (additive && x.Type == "taken" && x.Kind == "all") { (float sum, float bas) r0 = arAdd.TryGetValue(u, out var rv) ? rv : (0f, x.Base); r0.sum += x.Add; arAdd[u] = r0; continue; }
                        float g = x.Type == "max_hp" ? 1f / x.Factor : x.Factor;
                        (float a, float r, float m) c = fa.TryGetValue(u, out var cv) ? cv : (1f, 1f, 1f);
                        if (x.Type == "max_hp" || x.Kind == "all") c.a *= g; else if (x.Kind == "ranged") c.r *= g; else if (x.Kind == "melee") c.m *= g; else c.a *= g;
                        fa[u] = c;
                    }
                }
                foreach (var kv in hpAdd) { (float a, float r, float m) c = fa.TryGetValue(kv.Key, out var cv) ? cv : (1f, 1f, 1f); c.a *= kv.Value.bas / (kv.Value.bas + kv.Value.sum); fa[kv.Key] = c; }
                foreach (var kv in arAdd) { (float a, float r, float m) c = fa.TryGetValue(kv.Key, out var cv) ? cv : (1f, 1f, 1f); c.a *= kv.Value.bas / (kv.Value.bas + kv.Value.sum); fa[kv.Key] = c; }
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    int id = ids[i];
                    try
                    {
                        KingArt.BattleLib.Entities.Unit u; if (!us.TryGetUnit(id, out u) || u == null) continue;
                        (float a, float r, float m) c = fa.TryGetValue(u.Identifier, out var cf) ? cf : (1f, 1f, 1f);
                        float leaderAdd = 0f;
                        foreach (var x in All)
                        {
                            if (!x.LeaderOnly || x.Type != "max_hp" || float.IsNaN(x.Add) || !done.Contains(x.Topic) || !x.Units.Contains(u.Identifier)) continue;
                            int k = LeaderGate.CountAny(b, sl, id, x.Leaders); if (k > 0) leaderAdd += x.Add * k;
                        }
                        if (leaderAdd > 0f && cs != null && cs.TryGetDamageModelId(id, out var dmid))
                        {
                            float pool = 0f; try { pool = cs.GetMaxHealthWithCurrentMembers(dmid); } catch { }
                            if (pool > 0f) c.a *= pool / (pool + leaderAdd);
                        }
                        if (Math.Abs(c.a - 1f) < 0.0005f && Math.Abs(c.r - 1f) < 0.0005f && Math.Abs(c.m - 1f) < 0.0005f) continue;
                        map[id] = c;
                        bool first; lock (Said) first = Said.Add(s + "|" + id + "|" + c.a.ToString("0.###") + "|" + c.r.ToString("0.###") + "|" + c.m.ToString("0.###"));
                        if (first) Plugin.L.LogInfo($"uaport: toughness: slot {s} {u.Identifier} #{id}: damage taken x{c.a.ToString("0.###", inv)} all, x{c.r.ToString("0.###", inv)} more on ranged, x{c.m.ToString("0.###", inv)} more on melee (UA research)");
                    }
                    catch (Exception e) { bool f2; lock (Said) f2 = Said.Add("err " + e.Message); if (f2) Plugin.L.LogWarning("uaport: toughness: " + e.Message); }
                }
            }
            foreach (var kv in BuffAuras.TakenExtra)
            {
                var c = map.TryGetValue(kv.Key, out var cv) ? cv : (1f, 1f, 1f);
                map[kv.Key] = (c.Item1 * kv.Value.a, c.Item2 * kv.Value.r, c.Item3 * kv.Value.m);
            }
            Map = map;
        }
    }
    internal static class BuffAuras
    {
        internal static bool Enabled = true;
        sealed class Fx { public string Type = "", Kind = "all"; public float Factor = 1f, Value, Add = float.NaN, Base = float.NaN; }
        sealed class A { public string Topic = "", Ua = "", Filter = "own", Area = "circle"; public float Radius; public HashSet<string> Holders = new HashSet<string>(), Leaders = new HashSet<string>(), Requires = new HashSet<string>(); public List<Fx> Fxs = new List<Fx>(); }
        static readonly List<A> All = new List<A>();
        internal static volatile Dictionary<int, (float a, float r, float m)> TakenExtra = new Dictionary<int, (float, float, float)>();
        internal static volatile Dictionary<int, (float r, float m)> DamageExtra = new Dictionary<int, (float, float)>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static IntPtr _battle; static float _next;
        sealed class Cast_ { public int Slot; public string Ua = "", Unit = ""; public HashSet<int> Targets = new HashSet<int>(); public List<Fx> Fxs = new List<Fx>(); public float Until; public bool Hold; }
        static readonly Dictionary<int, float> Holds = new Dictionary<int, float>();
        static float _nextHold; internal static int HoldHeals;
        internal static void HoldTick()
        {
            if (Holds.Count == 0) return;
            float now = Time.time; if (now < _nextHold) return; _nextHold = now + 0.1f;
            var b = KingArt.BattleLib.Battle.Instance; var cs = b?._combatSystem; if (cs == null) { Holds.Clear(); return; }
            foreach (var id in Holds.Keys.ToList())
            {
                try
                {
                    if (!cs.TryGetDamageModelId(id, out var dm)) { Holds.Remove(id); continue; }
                    float cur = cs.GetDamageModel(dm).CurrentHealth, held = Holds[id];
                    if (cur <= 0f) { Holds.Remove(id); continue; }
                    if (cur < held - 0.01f) { KingArt.BattleLib.Control.Actions.HealUnitAction.HealUnit(id, held - cur); HoldHeals++; }
                    else if (cur > held) Holds[id] = cur;
                }
                catch { Holds.Remove(id); }
            }
        }
        static readonly List<Cast_> Timed = new List<Cast_>();
        internal static List<(int id, string ident, Vector3 pos)> Holders(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, Spells.Spell sp)
        {
            var lead = new HashSet<string>(sp.Leaders);
            return Spells.UnitsOf(b, sl).Where(u => sp.Near.Contains(u.ident) && (lead.Count == 0 || LeaderGate.HasAny(b, sl, u.id, lead))).ToList();
        }
        internal static void Cast(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, int s, Spells.Spell sp)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var holders = Holders(b, sl, sp);
            var c = new Cast_ { Slot = s, Ua = sp.Ua, Unit = sp.Unit, Until = Time.time + sp.Duration };
            foreach (var f in sp.Fx) c.Fxs.Add(new Fx { Type = f.type, Kind = f.kind, Factor = f.factor });
            if (sp.Area == "squad") foreach (var h in holders) c.Targets.Add(h.id);
            else
            {
                var bps = b._battleParticipantSystem; float r2 = sp.Radius * sp.Radius;
                for (int e = 1; e <= 8; e++)
                {
                    var el = (KingArt.BattleLib.Factions.BattleSlotId)e; bool ok;
                    try { if (!bps.IsBattleSlotIdValid(el)) continue; ok = sp.Filter == "all" || (sp.Filter == "enemy" ? bps.IsEnemy(sl, el) : sp.Filter == "allied" ? bps.IsSelfOrAlly(sl, el) : e == s); }
                    catch { continue; }
                    if (!ok) continue;
                    foreach (var t in Spells.UnitsOf(b, el))
                    {
                        if (Spells.ByUnit.Keys.Any(k => Spells.Matches(t.ident, k))) continue;
                        foreach (var h in holders) { float dx = t.pos.x - h.pos.x, dz = t.pos.z - h.pos.z; if (dx * dx + dz * dz <= r2) { c.Targets.Add(t.id); break; } }
                    }
                }
            }
            c.Hold = c.Fxs.Any(f => f.Type == "taken" && f.Kind == "all" && f.Factor <= 0f);
            if (c.Hold)
            {
                var cs = b._combatSystem;
                foreach (var id in c.Targets)
                    try { if (cs != null && cs.TryGetDamageModelId(id, out var dm)) Holds[id] = cs.GetDamageModel(dm).CurrentHealth; } catch { }
            }
            lock (Timed) Timed.Add(c);
            if (sp.Recharge > 0f) Barrage.MarkCast(s, sp);
            _next = 0f;
            Plugin.L.LogInfo($"uaport: abilities: slot {s} {sp.Ua} cast from {holders.Count} holder squad(s) on {c.Targets.Count} squad(s) ({(sp.Area == "squad" ? "the holder squads" : sp.Filter + " within " + sp.Radius.ToString("0.#", inv) + " m")}) for {sp.Duration.ToString("0.#", inv)} s: " +
                             string.Join(", ", c.Fxs.Select(f => (f.Type == "taken" ? f.Kind + " damage taken x" : f.Kind + " damage x") + f.Factor.ToString("0.###", inv))) + $" (UA recharge {sp.Recharge.ToString("0", inv)} s; squads {string.Join(",", c.Targets)})");
        }
        static float Num(System.Text.Json.JsonElement e, string k, float d) => e.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetSingle() : d;
        static string Str(System.Text.Json.JsonElement e, string k, string d) => e.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? d : d;
        static HashSet<string> Set(System.Text.Json.JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Array ? new HashSet<string>(v.EnumerateArray().Select(x => x.GetString())) : new HashSet<string>();
        internal static void Load(System.Text.Json.JsonElement root)
        {
            All.Clear();
            if (!root.TryGetProperty("ua_effects", out var fx)) return;
            foreach (var t in fx.EnumerateObject())
                foreach (var e in t.Value.EnumerateArray())
                {
                    if (Str(e, "type", "") != "aura") continue;
                    var a = new A { Topic = t.Name, Ua = Str(e, "ua", "aura"), Filter = Str(e, "filter", "own"), Area = Str(e, "area", "circle"), Radius = Num(e, "radius", 0f), Holders = Set(e, "holders"), Leaders = Set(e, "leaders"),
                                    Requires = Set(e, "requires") };
                    if (e.TryGetProperty("fx", out var fl) && fl.ValueKind == System.Text.Json.JsonValueKind.Array)
                        foreach (var f in fl.EnumerateArray())
                            a.Fxs.Add(new Fx { Type = Str(f, "type", ""), Kind = Str(f, "kind", "all"), Factor = Num(f, "factor", Num(f, "ua", 1f)), Value = Num(f, "value", 0f), Add = Num(f, "add", float.NaN), Base = Num(f, "base", float.NaN) });
                    if (a.Radius > 0f && a.Holders.Count > 0) All.Add(a);
                }
            Plugin.L.LogInfo($"uaport: auras: {All.Count} UA research auras on {All.Select(x => x.Topic).Distinct().Count()} topics" + (Enabled ? "" : " (UAAuras off)"));
        }
        internal static void Tick()
        {
            if (!Enabled || (All.Count == 0 && Timed.Count == 0)) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) { TakenExtra = new Dictionary<int, (float, float, float)>(); DamageExtra = new Dictionary<int, (float, float)>(); return; }
            if (b.Pointer != _battle) { _battle = b.Pointer; lock (Said) Said.Clear(); lock (Timed) Timed.Clear(); Holds.Clear(); }
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; var rsys = b._researchSystem; var us = b._unitSystem;
            if (bps == null || rsys == null || us == null) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var taken = new Dictionary<int, (float a, float r, float m)>(); var dmg = new Dictionary<int, (float r, float m)>(); var heal = new Dictionary<int, float>();
            var applied = new HashSet<string>();
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                List<(int id, string ident, Vector3 pos)> mine = null;
                foreach (var a in All)
                {
                    bool done = false; try { done = rsys.IsResearched(sl, a.Topic) && a.Requires.All(q => rsys.IsResearched(sl, q)); } catch { }
                    if (!done) continue;
                    if (mine == null) mine = Spells.UnitsOf(b, sl);
                    var holders = mine.Where(u => a.Holders.Contains(u.ident) && (a.Leaders.Count == 0 || LeaderGate.HasAny(b, sl, u.id, a.Leaders))).ToList();
                    if (holders.Count == 0) continue;
                    var cands = new List<(int id, string ident, Vector3 pos)>();
                    for (int e = 1; e <= 8; e++)
                    {
                        var el = (KingArt.BattleLib.Factions.BattleSlotId)e; bool ok;
                        try
                        {
                            if (!bps.IsBattleSlotIdValid(el)) continue;
                            ok = a.Filter == "enemy" ? bps.IsEnemy(sl, el) : a.Filter == "allied" ? bps.IsSelfOrAlly(sl, el) : e == s;
                        }
                        catch { ok = e == s && a.Filter != "enemy"; }
                        if (ok) cands.AddRange(e == s ? mine : Spells.UnitsOf(b, el));
                    }
                    if (a.Area == "squad") cands = holders.ToList();
                    float r2 = a.Radius * a.Radius; int n = 0;
                    foreach (var t in cands)
                    {
                        bool inside = false;
                        foreach (var h in holders) { float dx = t.pos.x - h.pos.x, dz = t.pos.z - h.pos.z; if (dx * dx + dz * dz <= r2) { inside = true; break; } }
                        if (!inside) continue;
                        if (!applied.Add(t.id + "|" + a.Ua)) continue;
                        n++;
                        foreach (var f in a.Fxs)
                        {
                            if (f.Type == "max_hp" || f.Type == "taken")
                            {
                                float g = f.Type == "max_hp" ? (!float.IsNaN(f.Add) && !float.IsNaN(f.Base) && f.Base > 0f ? f.Base / (f.Base + f.Add) : (f.Factor > 0f ? 1f / f.Factor : 1f))
                                                             : (!float.IsNaN(f.Add) && !float.IsNaN(f.Base) && f.Base > 0f ? f.Base / (f.Base + f.Add) : f.Factor);
                                (float a, float r, float m) c = taken.TryGetValue(t.id, out var cv) ? cv : (1f, 1f, 1f);
                                if (f.Type == "max_hp" || f.Kind == "all") c.a *= g; else if (f.Kind == "ranged") c.r *= g; else if (f.Kind == "melee") c.m *= g; else c.a *= g;
                                taken[t.id] = c;
                            }
                            else if (f.Type == "weapon_damage")
                            {
                                (float r, float m) d = dmg.TryGetValue(t.id, out var dv) ? dv : (1f, 1f);
                                if (f.Kind != "melee") d.r *= f.Factor; if (f.Kind != "ranged") d.m *= f.Factor;
                                dmg[t.id] = d;
                            }
                            else if (f.Type == "regen" && f.Value > 0f) heal[t.id] = (heal.TryGetValue(t.id, out var hv) ? hv : 0f) + f.Value;
                        }
                    }
                    bool first; lock (Said) first = Said.Add(s + "|" + a.Topic + "|" + a.Ua + "|" + (n > 0));
                    if (first && n > 0)
                        Plugin.L.LogInfo($"uaport: auras: slot {s} {a.Ua} ({a.Topic}) from {holders.Count} holder squad(s) reaches {n} {a.Filter} squad(s) within {a.Radius.ToString("0.#", inv)} m: " +
                                         string.Join(", ", a.Fxs.Select(f => f.Type == "regen" ? $"+{f.Value.ToString("0.##", inv)} HP/s per model" : f.Type == "max_hp" ? $"health x{(!float.IsNaN(f.Add) && f.Base > 0 ? (f.Base + f.Add) / f.Base : f.Factor).ToString("0.###", inv)} (effective)" : f.Type == "taken" ? $"{f.Kind} damage taken x{(!float.IsNaN(f.Add) && f.Base > 0 ? f.Base / (f.Base + f.Add) : f.Factor).ToString("0.###", inv)}" : f.Type == "weapon_damage" ? $"{f.Kind} damage x{f.Factor.ToString("0.###", inv)}" : f.Type)));
                }
            }
            lock (Timed)
            {
                foreach (var c in Timed.Where(x => now >= x.Until))
                {
                    if (c.Hold) foreach (var id in c.Targets) Holds.Remove(id);
                    Plugin.L.LogInfo($"uaport: abilities: slot {c.Slot} {c.Ua} ended ({c.Targets.Count} squad(s){(c.Hold ? $"; {HoldHeals} heal-back(s) so far" : "")})");
                }
                Timed.RemoveAll(x => now >= x.Until);
                foreach (var c in Timed)
                    foreach (var id in c.Targets)
                        foreach (var f in c.Fxs)
                        {
                            if (f.Type == "taken")
                            {
                                (float a, float r, float m) cv = taken.TryGetValue(id, out var tv) ? tv : (1f, 1f, 1f);
                                if (f.Kind == "ranged") cv.r *= f.Factor; else if (f.Kind == "melee") cv.m *= f.Factor; else cv.a *= f.Factor;
                                taken[id] = cv;
                            }
                            else if (f.Type == "weapon_damage")
                            {
                                (float r, float m) dv = dmg.TryGetValue(id, out var dw) ? dw : (1f, 1f);
                                if (f.Kind != "melee") dv.r *= f.Factor; if (f.Kind != "ranged") dv.m *= f.Factor;
                                dmg[id] = dv;
                            }
                        }
            }
            TakenExtra = taken; DamageExtra = dmg;
            foreach (var kv in heal)
            {
                try { KingArt.BattleLib.Entities.Unit u; if (us.TryGetUnit(kv.Key, out u) && u != null && u.MemberCount > 0) KingArt.BattleLib.Control.Actions.HealUnitAction.HealUnit(kv.Key, kv.Value * u.MemberCount); } catch { }
            }
        }
    }
    internal static class StripAbilities
    {
        internal static bool Enabled = true;
        static readonly Dictionary<string, HashSet<string>> Strip = new Dictionary<string, HashSet<string>>();
        static readonly HashSet<(int, string)> Off = new HashSet<(int, string)>();
        static readonly HashSet<int> Seen = new HashSet<int>();
        static readonly Dictionary<int, float> First = new Dictionary<int, float>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            Strip.Clear();
            if (root.TryGetProperty("strip_abilities", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var kv in r.EnumerateObject()) Strip[kv.Name] = new HashSet<string>(kv.Value.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrEmpty(x)));
            Plugin.L.LogInfo($"uaport: strip abilities: {Strip.Count} unit(s) lose inherited damage abilities UA does not give them ({string.Join(", ", Strip.Select(k => k.Key.Replace("unit_", "") + ": " + string.Join(" ", k.Value)))})" + (Enabled ? "" : " (UAStripForeignAbilities off)"));
        }
        internal static void Tick()
        {
            if (!Enabled || Strip.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; Off.Clear(); Seen.Clear(); First.Clear(); lock (Said) Said.Clear(); }
            float now = Time.time; bool full = now >= _next; if (full) _next = now + 1f;
            var bps = b._battleParticipantSystem; var us = b._unitSystem; var abs = b._abilitySystem;
            if (bps == null || us == null || abs == null) return;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    int id = ids[i];
                    if (!full && Seen.Contains(id)) continue;
                    try
                    {
                        KingArt.BattleLib.Entities.Unit u; if (!us.TryGetUnit(id, out u) || u == null) continue;
                        string ident = u.Identifier;
                        if (ident == null || !Strip.TryGetValue(ident, out var list)) { Seen.Add(id); continue; }
                        if (!First.ContainsKey(id)) First[id] = now;
                        int found = 0;
                        foreach (var nm in list)
                            for (int ty = 1; ty <= 6; ty++)
                            {
                                var at = (KingArt.BattleLib.Abilities.AbilityType)ty;
                                if (!abs.HasAbility(at, id, nm, out var aid, false)) continue;
                                found++;
                                if (!abs.IsAbilityEnabled(at, nm, id)) continue;
                                bool ok = abs.SetAbilityEnabled(id, nm, at, false, KingArt.BattleLib.Abilities.AbilityDisableReason.TemporarilyLocked);
                                bool back = !Off.Add((id, nm));
                                bool first; lock (Said) first = Said.Add(s + "|" + ident + "|" + nm + (back ? "|back" : "") + (ok ? "" : "|refused"));
                                if (first) Plugin.L.LogInfo($"uaport: strip abilities: slot {s} {ident} #{id} {ty}:{nm} switched off (UA's unit has no such ability)" + (back ? " - the game had switched it back on" : "") + (ok ? "" : " - REFUSED by the ability system"));
                            }
                        if (found >= list.Count || now - First[id] > 3f) Seen.Add(id);
                    }
                    catch (Exception e) { bool f; lock (Said) f = Said.Add("err " + e.Message); if (f) Plugin.L.LogWarning("uaport: strip abilities: " + e.Message); }
                }
            }
        }
    }
    internal static class ExtraBones
    {
        internal static bool Enabled = true;
        sealed class Spec { public string Name = "", Parent = ""; public Vector3 Pos; public Quaternion Rot = Quaternion.identity; public Vector3 Axis = Vector3.right; public float Amp, Period = 1.5f; }
        sealed class Live { public Transform T; public Quaternion Rest, Wrote; public bool HasWrote, Checked; public Spec S; public string Unit = ""; }
        static readonly Dictionary<string, List<Spec>> Specs = new Dictionary<string, List<Spec>>();
        static readonly List<Live> Bones = new List<Live>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static bool _patched; static float _nextTry; static int _tries;
        static System.Reflection.FieldInfo _fRule, _fRoot; static System.Reflection.MemberInfo _mUnit;
        static float F(System.Text.Json.JsonElement a, int i) => (float)a[i].GetDouble();
        internal static void Load(System.Text.Json.JsonElement root)
        {
            Specs.Clear();
            if (!root.TryGetProperty("extra_bones", out var eb) || eb.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            foreach (var u in eb.EnumerateObject())
            {
                var list = new List<Spec>();
                foreach (var e in u.Value.EnumerateArray())
                {
                    var sp = new Spec { Name = e.GetProperty("name").GetString(), Parent = e.GetProperty("parent").GetString() };
                    var p = e.GetProperty("local_position"); sp.Pos = new Vector3(F(p, 0), F(p, 1), F(p, 2));
                    var q = e.GetProperty("local_rotation_xyzw"); sp.Rot = new Quaternion(F(q, 0), F(q, 1), F(q, 2), F(q, 3));
                    if (e.TryGetProperty("swing", out var sw))
                    {
                        var ax = sw.GetProperty("axis"); sp.Axis = new Vector3(F(ax, 0), F(ax, 1), F(ax, 2)).normalized;
                        sp.Amp = (float)sw.GetProperty("amp_deg").GetDouble(); sp.Period = (float)sw.GetProperty("period_s").GetDouble();
                    }
                    list.Add(sp);
                }
                Specs[u.Name] = list;
            }
            Plugin.L.LogInfo($"uaport: extra bones: {Specs.Sum(k => k.Value.Count)} bone(s) for {Specs.Count} unit(s) ({string.Join(", ", Specs.Select(k => k.Key.Replace("unit_", "") + ": " + string.Join(" ", k.Value.Select(x => x.Name + " under " + x.Parent))))})" + (Enabled ? "" : " (UAExtraBones off)"));
        }
        static void TryPatch()
        {
            if (_patched || !Enabled || Specs.Count == 0 || Time.unscaledTime < _nextTry) return;
            _nextTry = Time.unscaledTime + 2f;
            try
            {
                var lt = HarmonyLib.AccessTools.TypeByName("DoW4.ModKit.Visuals.InfantrySkinLease");
                if (lt == null) { if (++_tries == 1) Plugin.L.LogInfo("uaport: extra bones: ModKit InfantrySkinLease not loaded yet - retrying"); return; }
                var m = HarmonyLib.AccessTools.Method(lt, "ResolveBones");
                if (m == null) { Plugin.L.LogWarning("uaport: extra bones: InfantrySkinLease.ResolveBones not found - extra bones off"); _patched = true; return; }
                foreach (var f in HarmonyLib.AccessTools.GetDeclaredFields(lt))
                {
                    if (f.FieldType.Name == "SkinRule" && _fRule == null) _fRule = f;
                    if (f.FieldType == typeof(Transform) && (_fRoot == null || f.Name.ToLowerInvariant().Contains("root"))) _fRoot = f;
                }
                if (_fRule != null)
                {
                    var rt = _fRule.FieldType;
                    _mUnit = (System.Reflection.MemberInfo)HarmonyLib.AccessTools.GetDeclaredProperties(rt).FirstOrDefault(x => x.PropertyType == typeof(string) && x.Name.ToLowerInvariant().Contains("unit"))
                          ?? HarmonyLib.AccessTools.GetDeclaredFields(rt).FirstOrDefault(x => x.FieldType == typeof(string) && x.Name.ToLowerInvariant().Contains("unit"));
                }
                new HarmonyLib.Harmony("local.dow4.uaport.extrabones").Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(ExtraBones), nameof(BeforeResolve)));
                _patched = true;
                Plugin.L.LogInfo($"uaport: extra bones: prefix on InfantrySkinLease.ResolveBones (rule field {_fRule?.Name ?? "?"}, root field {_fRoot?.Name ?? "?"}, unit member {_mUnit?.Name ?? "?"})");
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: extra bones patch: " + e.Message); _patched = true; }
        }
        public static void BeforeResolve(object __instance)
        {
            try
            {
                if (!Enabled || _fRule == null || _mUnit == null) return;
                var rule = _fRule.GetValue(__instance);
                if (rule == null) return;
                string unit = _mUnit is System.Reflection.PropertyInfo pi ? pi.GetValue(rule) as string : (_mUnit as System.Reflection.FieldInfo)?.GetValue(rule) as string;
                if (unit == null || !Specs.TryGetValue(unit, out var specs)) return;
                Transform root = null; string via = "";
                foreach (var f in HarmonyLib.AccessTools.GetDeclaredFields(__instance.GetType()))
                {
                    Transform cand = null;
                    try
                    {
                        var v = f.GetValue(__instance);
                        if (v is Transform tr0) cand = tr0; else if (v is Animator an0) cand = an0.transform; else if (v is SkinnedMeshRenderer sm0) cand = sm0.transform.root;
                    }
                    catch { }
                    if (cand == null) continue;
                    foreach (var tt in cand.GetComponentsInChildren<Transform>(true)) if (tt != null && tt.name == specs[0].Parent) { root = cand; via = f.Name; break; }
                    if (root != null) break;
                }
                if (root == null) { Say($"{unit}: no lease hierarchy contains {specs[0].Parent} - {specs[0].Name} not created"); return; }
                Say($"{unit}: bind root from lease field '{via}' ({root.name})");
                var all = root.GetComponentsInChildren<Transform>(true);
                foreach (var sp in specs)
                {
                    Transform have = null, parent = null;
                    foreach (var t in all) { if (t == null) continue; if (t.name == sp.Name) have = t; else if (t.name == sp.Parent) parent = t; }
                    if (have != null) { Track(have, sp, unit, false); continue; }
                    if (parent == null) { Say($"{unit}: parent {sp.Parent} not found under {root.name} - {sp.Name} not created"); continue; }
                    var go = new GameObject(sp.Name); var tr = go.transform;
                    tr.SetParent(parent, false); tr.localPosition = sp.Pos; tr.localRotation = sp.Rot; tr.localScale = Vector3.one;
                    Track(tr, sp, unit, true);
                }
            }
            catch (Exception e) { Say("prefix: " + e.GetType().Name + ": " + e.Message); }
        }
        static void Track(Transform t, Spec s, string unit, bool created)
        {
            lock (Bones) { foreach (var b in Bones) if (b.T == t) return; Bones.Add(new Live { T = t, Rest = s.Rot, S = s, Unit = unit }); }
            Say($"{unit}: {(created ? "created" : "found")} {s.Name} under {s.Parent} (local {s.Pos}, rest {s.Rot.eulerAngles})");
        }
        static void Say(string m) { bool f; lock (Said) f = Said.Add(m); if (f) Plugin.L.LogInfo("uaport: extra bones: " + m); }
        internal static void Late()
        {
            if (!Enabled || Specs.Count == 0) return;
            TryPatch();
            lock (Bones)
            {
                for (int i = Bones.Count - 1; i >= 0; i--)
                {
                    var b = Bones[i];
                    if (b.T == null) { Bones.RemoveAt(i); continue; }
                    if (b.S.Amp <= 0) continue;
                    if (b.HasWrote && !b.Checked) { b.Checked = true; Say($"{b.Unit}: {b.S.Name} read-back {Quaternion.Angle(b.T.localRotation, b.Wrote):0.##} deg off what was written the frame before (0 = nothing else drives it)"); }
                    float a = b.S.Amp * Mathf.Sin(2f * Mathf.PI * Time.time / Mathf.Max(0.1f, b.S.Period));
                    b.T.localRotation = b.Rest * Quaternion.AngleAxis(a, b.S.Axis);
                    b.Wrote = b.T.localRotation; b.HasWrote = true;
                }
            }
        }
    }
    internal static class StripUpgrades
    {
        internal static bool Enabled = true, Hooked;
        static readonly Dictionary<string, HashSet<string>> Strip = new Dictionary<string, HashSet<string>>();
        static readonly HashSet<string> Stealth = new HashSet<string>();
        static readonly HashSet<int> Zeroed = new HashSet<int>();
        static IntPtr _battle; static float _next; static string _route;
        static readonly List<KeyValuePair<KingArt.BattleLib.Data.UpgradeSlotSimulationData, string>> Blanked = new List<KeyValuePair<KingArt.BattleLib.Data.UpgradeSlotSimulationData, string>>();
        static readonly HashSet<string> Seen = new HashSet<string>();
        static int _ids;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            Strip.Clear();
            if (!root.TryGetProperty("strip_upgrades", out var r) || r.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            foreach (var kv in r.EnumerateObject()) Strip[kv.Name] = new HashSet<string>(kv.Value.EnumerateArray().Select(x => x.GetString()));
            Stealth.Clear();
            if (root.TryGetProperty("strip_stealth", out var st) && st.ValueKind == System.Text.Json.JsonValueKind.Array) foreach (var x in st.EnumerateArray()) Stealth.Add(x.GetString());
            Plugin.L.LogInfo($"uaport: strip stealth: {Stealth.Count} unit(s) lose the Phobos body's concealed / invisible ranges ({string.Join(", ", Stealth.Select(u => u.Replace("unit_", "")))})" + (Enabled ? "" : " (StripStockExtras off)"));
            Plugin.L.LogInfo($"uaport: strip upgrades: {Strip.Count} unit(s) spawn without stock extras UA does not give them ({string.Join(", ", Strip.Select(k => k.Key.Replace("unit_", "") + ": " + string.Join("/", k.Value)))})" + (Enabled ? "" : " (StripStockExtras off)"));
        }
        public static void BeforePreinstall(int entityId, string unitIdentifier, KingArt.BattleLib.Data.UpgradeSlotsSimulationData upgradeSlotsSimData)
        {
            try
            {
                Restore();
                if (!Enabled || Strip.Count == 0 || string.IsNullOrEmpty(unitIdentifier) || upgradeSlotsSimData == null) return;
                if (_ids < 6 && (unitIdentifier.StartsWith("unit_cha_") || unitIdentifier.StartsWith("unit_dae_"))) { _ids++; Plugin.L.LogInfo($"uaport: strip upgrades: pre-install for {unitIdentifier} #{entityId}"); }
                if (!Strip.TryGetValue(unitIdentifier, out var ids)) return;
                var slots = upgradeSlotsSimData.UpgradeSlots; if (slots == null) return;
                foreach (var sl in slots)
                {
                    if (sl == null) continue;
                    string pre = sl.PreInstalledUpgradeIdentifier;
                    if (string.IsNullOrEmpty(pre) || !ids.Contains(pre)) continue;
                    Blanked.Add(new KeyValuePair<KingArt.BattleLib.Data.UpgradeSlotSimulationData, string>(sl, pre));
                    sl.PreInstalledUpgradeIdentifier = null;
                    if (Seen.Add(unitIdentifier + "|" + pre)) Plugin.L.LogInfo($"uaport: strip upgrades: {unitIdentifier} #{entityId} spawns without {pre} (UA's unit does not have it)");
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: strip upgrades: " + e.Message); }
        }
        public static void AfterPreinstall() { Restore(); }
        internal static void Tick()
        {
            if (!Enabled || Stealth.Count == 0 || !SimQueue.Hooked) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; lock (Zeroed) Zeroed.Clear(); }
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; if (bps == null) return;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                foreach (var u in Spells.UnitsOf(b, sl))
                {
                    if (!Stealth.Contains(u.ident)) continue;
                    int id = u.id, slot = s; string ident = u.ident;
                    SimQueue.Enqueue("stealth " + id, () => ZeroStealth(slot, id, ident));
                }
            }
        }
        static void ZeroStealth(int slot, int id, string ident)
        {
            var ss = KingArt.BattleLib.Battle.Instance?._statsSystem; if (ss == null) return;
            KingArt.BattleLib.Public.Combat.Components.ConcealedRange cr = default; KingArt.BattleLib.Public.Combat.Components.InvisibleRange ir = default;
            bool hc = false, hi = false;
            try { hc = ss.TryGet<KingArt.BattleLib.Public.Combat.Components.ConcealedRange>(id, out cr); hi = ss.TryGet<KingArt.BattleLib.Public.Combat.Components.InvisibleRange>(id, out ir); }
            catch (Exception e) { if (_route == null) { _route = "read failed"; SimQueue.Lines.Enqueue("uaport: strip stealth: cannot read the ranges (" + e.Message + ")"); } return; }
            if ((!hc || cr.BaseValue <= 0f) && (!hi || ir.BaseValue <= 0f)) return;
            try
            {
                if (hc) ss.SetOrAdd<KingArt.BattleLib.Public.Combat.Components.ConcealedRange>(id, new KingArt.BattleLib.Public.Combat.Components.ConcealedRange(0f));
                if (hi) ss.SetOrAdd<KingArt.BattleLib.Public.Combat.Components.InvisibleRange>(id, new KingArt.BattleLib.Public.Combat.Components.InvisibleRange(0f));
                bool first; lock (Zeroed) first = Zeroed.Add(id);
                SimQueue.Lines.Enqueue($"uaport: strip stealth: slot {slot} {ident} #{id} " + (first ? "" : "AGAIN ") + $"concealed range {(hc ? cr.BaseValue : 0):0.#} -> 0, invisible range {(hi ? ir.BaseValue : 0):0.#} -> 0 (UA's unit has no stealth)");
            }
            catch (Exception e) { if (_route != "write failed") { _route = "write failed"; SimQueue.Lines.Enqueue("uaport: strip stealth: cannot write the ranges (" + e.Message + ")"); } }
        }
        static void Restore()
        {
            if (Blanked.Count == 0) return;
            foreach (var kv in Blanked) { try { kv.Key.PreInstalledUpgradeIdentifier = kv.Value; } catch { } }
            Blanked.Clear();
        }
    }
    internal static class StatsRoute
    {
        internal static bool Enabled = true;
        sealed class Entry { public string Topic, Comp; public HashSet<string> Units, Structures; public float? Scale, Set, Add; }
        static readonly List<Entry> Entries = new List<Entry>();
        static readonly Dictionary<(int, string), float> Orig = new Dictionary<(int, string), float>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static readonly Dictionary<(int, string), int> Writes = new Dictionary<(int, string), int>();
        static readonly HashSet<(int, string)> Routed = new HashSet<(int, string)>();
        internal static bool Routes(int id, string comp) { lock (Routed) return Routed.Contains((id, comp)); }
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            Entries.Clear();
            if (!root.TryGetProperty("stats_route", out var r) || r.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            foreach (var kv in r.EnumerateObject())
                foreach (var e in kv.Value.EnumerateArray())
                    Entries.Add(new Entry { Topic = kv.Name, Comp = e.GetProperty("comp").GetString(),
                                            Units = new HashSet<string>(e.TryGetProperty("units", out var us_) ? us_.EnumerateArray().Select(x => x.GetString()) : Enumerable.Empty<string>()),
                                            Structures = new HashSet<string>(e.TryGetProperty("structures", out var ss_) ? ss_.EnumerateArray().Select(x => x.GetString()) : Enumerable.Empty<string>()),
                                            Scale = e.TryGetProperty("scale", out var sc) ? (float)sc.GetDouble() : (float?)null, Set = e.TryGetProperty("set", out var st) ? (float)st.GetDouble() : (float?)null,
                                            Add = e.TryGetProperty("add", out var ad) ? (float)ad.GetDouble() : (float?)null });
            Plugin.L.LogInfo($"uaport: stats route: {Entries.Count} UA research effect(s) on stats components: " + string.Join("; ", Entries.Select(e => $"{e.Topic.Replace("res_", "")} {e.Comp} {(e.Scale.HasValue ? "x" + e.Scale.Value.ToString("0.##") : e.Add.HasValue ? "+" + e.Add.Value.ToString("0.##") : "= " + e.Set.Value.ToString("0.##"))} on {string.Join(",", e.Units.Concat(e.Structures).Select(u => u.Replace("unit_", "").Replace("bdg_", "")))}")) + (Enabled ? "" : " (UAStatsRoute off)"));
        }
        internal static void Tick()
        {
            if (!Enabled || Entries.Count == 0 || !SimQueue.Hooked) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; lock (Orig) Orig.Clear(); lock (Writes) Writes.Clear(); lock (Routed) Routed.Clear(); }
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; var rs = b._researchSystem; if (bps == null || rs == null) return;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                var live = Entries.Where(e => { try { return rs.IsResearched(sl, e.Topic); } catch { return false; } }).ToList();
                if (live.Count == 0) continue;
                var targets = Spells.UnitsOf(b, sl).Select(u => (u.id, u.ident, isStructure: false)).ToList();
                if (live.Any(e => e.Structures.Count > 0))
                {
                    var sts = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>();
                    var sids = new Il2CppSystem.Collections.Generic.List<int>();
                    try { sts?.GetBattleSlotStructuresEntityIds(sl, sids); } catch { }
                    for (int i = 0; i < sids.Count; i++)
                    {
                        try
                        {
                            if (!sts._entityIdToStructureId.TryGetValue(sids[i], out var x)) continue;
                            if (sts.GetCurrentPhase(x).ToString() != "FinishedStructure") continue;
                            targets.Add((sids[i], sts.GetIdentifier(x) ?? "", true));
                        }
                        catch { }
                    }
                }
                foreach (var tg in targets)
                {
                    foreach (var g in live.Where(e => tg.isStructure ? e.Structures.Contains(tg.ident) : e.Units.Contains(tg.ident)).GroupBy(e => e.Comp))
                    {
                        float scale = 1f, add = 0f; float? set = null;
                        foreach (var e in g) { if (e.Scale.HasValue) scale *= e.Scale.Value; if (e.Add.HasValue) add += e.Add.Value; if (e.Set.HasValue) set = Math.Max(set ?? float.MinValue, e.Set.Value); }
                        int id = tg.id, slot = s; string ident = tg.ident, comp = g.Key, topics = string.Join("+", g.Select(e => e.Topic.Replace("res_", "")));
                        lock (Routed) Routed.Add((id, comp));
                        SimQueue.Enqueue("stats " + id + " " + comp, () => Apply(slot, id, ident, comp, scale, set, topics, add));
                    }
                }
            }
        }
        internal static void Apply(int slot, int id, string ident, string comp, float scale, float? set, string topics, float add = 0f)
        {
            var b = KingArt.BattleLib.Battle.Instance; var us = b?._unitSystem; var ss = b?._statsSystem; if (us == null || ss == null) return;
            var ents = new List<int> { id };
            foreach (var e in ents)
            {
                try
                {
                    bool has = Read(ss, e, comp, out float cur);
                    if (!has && !set.HasValue) continue;
                    float orig; lock (Orig) { if (!Orig.TryGetValue((e, comp), out orig)) { orig = has ? cur : 0f; Orig[(e, comp)] = orig; } }
                    float target = set ?? (orig + add) * scale;
                    if (comp == "MotionSpeed" && !set.HasValue && BalanceComp.SpeedEnabled && BalanceComp.SpeedById.TryGetValue(e, out var bsf)) target *= bsf;
                    if (has && Math.Abs(cur - target) < 0.001f) continue;
                    if (!Write(ss, e, comp, target, has)) continue;
                    int n; lock (Writes) { Writes.TryGetValue((e, comp), out n); Writes[(e, comp)] = ++n; }
                    if (n == 3) SimQueue.Lines.Enqueue($"uaport: stats route: slot {slot} {ident} #{e} {comp} was reset by the game {n - 1} time(s) after our write; still writing it each second");
                    bool first; lock (Said) first = Said.Add(ident + "|" + comp + "|" + (e == id ? "squad" : "model"));
                    if (first) SimQueue.Lines.Enqueue($"uaport: stats route: slot {slot} {ident} #{e} {comp} {(has ? cur.ToString("0.##") : "none")} -> {target:0.##} ({topics}{(set.HasValue ? "" : (add != 0f ? ", +" + add.ToString("0.##") : "") + (Math.Abs(scale - 1f) > 0.0005f ? ", x" + scale.ToString("0.##") : ""))})");
                }
                catch (Exception ex) { bool f2; lock (Said) f2 = Said.Add("err|" + comp); if (f2) SimQueue.Lines.Enqueue($"uaport: stats route: {comp} on #{e} failed: {ex.GetType().Name} {ex.Message}"); }
            }
        }
        static bool Read(KingArt.BattleLib.Public.Stats.StatsSystem ss, int e, string comp, out float v)
        {
            v = 0f;
            switch (comp)
            {
                case "MotionSpeed": { if (!ss.TryGet<KingArt.BattleLib.Public.Entities.Entities.Components.MotionSpeed>(e, out var x)) return false; v = x.BaseValue; return true; }
                case "ConcealedRange": { if (!ss.TryGet<KingArt.BattleLib.Public.Combat.Components.ConcealedRange>(e, out var x)) return false; v = x.BaseValue; return true; }
                case "InvisibleRange": { if (!ss.TryGet<KingArt.BattleLib.Public.Combat.Components.InvisibleRange>(e, out var x)) return false; v = x.BaseValue; return true; }
                case "Health": { if (!ss.TryGet<KingArt.BattleLib.Entities.Entities.Components.Health>(e, out var x)) return false; v = x.BaseMax; return true; }
                case "Armor": { if (!ss.TryGet<KingArt.BattleLib.Entities.Entities.Components.Armor>(e, out var x)) return false; v = x.BaseValue; return true; }
                case "InvulnerabilitySave": { if (!ss.TryGet<KingArt.BattleLib.Entities.Entities.Components.InvulnerabilitySave>(e, out var x)) return false; v = x.BaseValue; return true; }
            }
            return false;
        }
        static bool Write(KingArt.BattleLib.Public.Stats.StatsSystem ss, int e, string comp, float val, bool has)
        {
            switch (comp)
            {
                case "MotionSpeed":
                    if (!has) return false;
                    ss.SetOrAdd<KingArt.BattleLib.Public.Entities.Entities.Components.MotionSpeed>(e, new KingArt.BattleLib.Public.Entities.Entities.Components.MotionSpeed(val)); return true;
                case "ConcealedRange":
                    ss.SetOrAdd<KingArt.BattleLib.Public.Combat.Components.ConcealedRange>(e, new KingArt.BattleLib.Public.Combat.Components.ConcealedRange(val)); return true;
                case "InvisibleRange":
                    ss.SetOrAdd<KingArt.BattleLib.Public.Combat.Components.InvisibleRange>(e, new KingArt.BattleLib.Public.Combat.Components.InvisibleRange(val)); return true;
                case "Health":
                {
                    if (!has) return false;
                    ss.SetOrAdd<KingArt.BattleLib.Entities.Entities.Components.Health>(e, new KingArt.BattleLib.Entities.Entities.Components.Health((int)Math.Round(val))); return true;
                }
                case "Armor":
                    if (!has) return false;
                    ss.SetOrAdd<KingArt.BattleLib.Entities.Entities.Components.Armor>(e, new KingArt.BattleLib.Entities.Entities.Components.Armor((int)Math.Round(val))); return true;
                case "InvulnerabilitySave":
                    if (!has) return false;
                    ss.SetOrAdd<KingArt.BattleLib.Entities.Entities.Components.InvulnerabilitySave>(e, new KingArt.BattleLib.Entities.Entities.Components.InvulnerabilitySave(val)); return true;
            }
            return false;
        }
    }
    internal static class ResearchStructures
    {
        internal static bool Enabled = true;
        internal static readonly Dictionary<string, List<string[]>> Need = new Dictionary<string, List<string[]>>();
        internal static void Load(System.Text.Json.JsonElement root)
        {
            Need.Clear();
            if (!root.TryGetProperty("research_requires_structures", out var r) || r.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            foreach (var kv in r.EnumerateObject())
                Need[kv.Name] = kv.Value.EnumerateArray().Select(g => g.EnumerateArray().Select(x => x.GetString()).ToArray()).ToList();
            Plugin.L.LogInfo($"uaport: research structures: {Need.Count} UA topics need a building" + (Enabled ? "" : " (UAResearchStructures off)"));
        }
        internal static string Missing(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string topic)
        {
            if (!Enabled || topic == null || !Need.TryGetValue(topic, out var groups)) return null;
            var ss = b?._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); if (ss == null) return null;
            var have = new HashSet<string>();
            try
            {
                var ids = new Il2CppSystem.Collections.Generic.List<int>(); ss.GetBattleSlotStructuresEntityIds(sl, ids);
                for (int i = 0; i < ids.Count; i++)
                {
                    if (!ss._entityIdToStructureId.TryGetValue(ids[i], out var sid)) continue;
                    if (ss.GetCurrentPhase(sid).ToString() != "FinishedStructure") continue;
                    string ident = ss.GetIdentifier(sid); if (ident != null) have.Add(ident);
                }
            }
            catch { return null; }
            foreach (var g in groups)
                if (!g.Any(x => have.Contains(x) || have.Any(h => Spells.Matches(h, x)))) return string.Join(" or ", g);
            return null;
        }
    }
    internal static class CommanderRules
    {
        internal static bool HolderEnabled = true, RefuseEnabled = true, ByVeterancy = false;
        internal static readonly Dictionary<string, HashSet<string>> HolderRequires = new Dictionary<string, HashSet<string>>();
        internal static readonly Dictionary<string, string[]> RefuseAfter = new Dictionary<string, string[]>();
        internal static void Load(System.Text.Json.JsonElement root)
        {
            HolderRequires.Clear(); RefuseAfter.Clear();
            if (root.TryGetProperty("holder_requires", out var hr) && hr.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var kv in hr.EnumerateObject()) HolderRequires[kv.Name] = new HashSet<string>(kv.Value.EnumerateArray().Select(x => x.GetString()));
            if (root.TryGetProperty("unit_refuse_after", out var ra) && ra.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var kv in ra.EnumerateObject()) RefuseAfter[kv.Name] = kv.Value.EnumerateArray().Select(x => x.GetString()).ToArray();
            Plugin.L.LogInfo($"uaport: commander rules: {HolderRequires.Count} topics need a living commander, {RefuseAfter.Count} unit(s) retired after a topic; Hero Levels by {(ByVeterancy ? "veterancy (phase 1)" : "research (UA)")}" + (HolderEnabled ? "" : " (holder gate off)"));
        }
        internal static bool LevelGated(IEnumerable<string> topics) => !ByVeterancy && topics != null && topics.Any(t => !string.IsNullOrEmpty(t) && t.Contains("commander_level"));
        internal static IEnumerable<string> CardTopics(string unit)
        {
            foreach (var kv in ResearchTuner.UnitRequires) if (Spells.Matches(unit ?? "", kv.Key)) return kv.Value;
            return new string[0];
        }
        internal static string HolderMissing(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string topic)
        {
            if (!HolderEnabled || !HolderRequires.TryGetValue(topic ?? "", out var units)) return null;
            return Spells.UnitsOf(b, sl).Any(u => units.Contains(u.ident)) ? null : string.Join("/", units.Select(x => x.Replace("unit_", "")));
        }
        internal static string RetiredBy(KingArt.BattleLib.Research.ResearchSystem rsys, KingArt.BattleLib.Factions.BattleSlotId sl, string ident)
        {
            if (!RefuseEnabled || rsys == null || RefuseAfter.Count == 0) return null;
            foreach (var kv in RefuseAfter)
            {
                if (!Spells.Matches(ident ?? "", kv.Key)) continue;
                foreach (var rid in kv.Value) { bool done = false; try { done = rsys.IsResearched(sl, rid); } catch { } if (done) return rid; }
            }
            return null;
        }
    }
    internal static class SimQueue
    {
        internal static bool Enabled = true, Hooked;
        static readonly System.Collections.Concurrent.ConcurrentQueue<(string what, Action act)> Q = new System.Collections.Concurrent.ConcurrentQueue<(string, Action)>();
        internal static readonly System.Collections.Concurrent.ConcurrentQueue<string> Lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
        internal static void Enqueue(string what, Action act) { if (Enabled && Hooked) Q.Enqueue((what, act)); }
        internal static void Drain()
        {
            for (int n = 0; n < 16 && Q.TryDequeue(out var it); n++)
            {
                try { it.act(); }
                catch (Exception e) { Lines.Enqueue($"uaport: simulation queue: {it.what} failed: {e.GetType().Name}: {e.Message}"); }
            }
        }
        internal static void Flush() { for (int n = 0; n < 32 && Lines.TryDequeue(out var line); n++) Plugin.L.LogInfo(line); }
    }
    internal static class AbilityGate
    {
        internal static bool Enabled = true;
        sealed class G { public string Topic = "", Ua = "", Stock = ""; public int Type = 2; public HashSet<string> Holders = new HashSet<string>(), Requires = new HashSet<string>(); }
        static readonly List<G> All = new List<G>();
        static readonly HashSet<string> Given = new HashSet<string>(), Said = new HashSet<string>();
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            All.Clear();
            if (!root.TryGetProperty("abilities", out var arr) || arr.ValueKind != System.Text.Json.JsonValueKind.Array) return;
            foreach (var e in arr.EnumerateArray())
            {
                var g = new G { Topic = e.GetProperty("topic").GetString(), Ua = e.TryGetProperty("ua", out var u) ? u.GetString() : "", Stock = e.GetProperty("stock").GetString(),
                                Type = e.TryGetProperty("type", out var ty) ? ty.GetInt32() : 2,
                                Holders = new HashSet<string>(e.GetProperty("holders").EnumerateArray().Select(x => x.GetString())),
                                Requires = e.TryGetProperty("requires", out var rq) ? new HashSet<string>(rq.EnumerateArray().Select(x => x.GetString())) : new HashSet<string>() };
                if (g.Holders.Count > 0 && g.Stock.Length > 0) All.Add(g);
            }
            Plugin.L.LogInfo($"uaport: abilities: {All.Count} stock DoW4 abilities given by UA research ({string.Join(", ", All.Select(x => x.Ua + " -> " + x.Stock))})" + (Enabled ? "" : " (UAResearchAbilities off)"));
        }
        internal static void Tick()
        {
            if (!Enabled || All.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; lock (Given) Given.Clear(); Said.Clear(); }
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; var rsys = b._researchSystem;
            if (bps == null || rsys == null || b._abilitySystem == null) return;
            if (!SimQueue.Hooked) { if (Said.Add("nosim")) Plugin.L.LogWarning("uaport: abilities: the simulation queue is off - no ability grants (Chaos / SimThreadQueue)"); return; }
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                List<(int id, string ident, Vector3 pos)> mine = null;
                foreach (var g in All)
                {
                    bool done = false; try { done = rsys.IsResearched(sl, g.Topic) && g.Requires.All(q => rsys.IsResearched(sl, q)); } catch { }
                    if (!done) continue;
                    if (mine == null) mine = Spells.UnitsOf(b, sl);
                    foreach (var u in mine)
                    {
                        if (!g.Holders.Contains(u.ident)) continue;
                        string key = u.id + "|" + g.Stock;
                        lock (Given) { if (!Given.Add(key)) continue; }
                        int id = u.id, slot = s; string ident = u.ident; var gg = g;
                        SimQueue.Enqueue("grant " + key, () =>
                        {
                            var a2 = KingArt.BattleLib.Battle.Instance?._abilitySystem; if (a2 == null) return;
                            var at = (KingArt.BattleLib.Abilities.AbilityType)gg.Type;
                            bool had = false; try { had = a2.HasAbility(at, id, gg.Stock, out _, false); } catch { }
                            if (!had) a2.RegisterAbility(at, gg.Stock, id);
                            bool has = false; try { has = a2.HasAbility(at, id, gg.Stock, out _, false); } catch { }
                            SimQueue.Lines.Enqueue($"uaport: abilities: slot {slot} {ident} #{id} {(had ? "already has" : has ? "gets" : "was refused")} {gg.Stock} (UA {gg.Ua}, {gg.Topic})");
                        });
                    }
                }
            }
        }
    }
    internal static class WeaponSwap
    {
        internal static bool Enabled = true;
        internal static bool InstalledOn(KingArt.BattleLib.Upgrades.UpgradeSystem ups, KingArt.BattleLib.Factions.BattleSlotId sl, int id, string opt) => Installed(ups, sl, id, opt);
        sealed class Sw { public string Topic = "", Set = "", Row = ""; public bool AnySquad; public HashSet<string> Units = new HashSet<string>(), Leaders = new HashSet<string>(); }
        static readonly List<Sw> Swaps = new List<Sw>();
        static readonly Dictionary<string, Dictionary<string, string>> Sets = new Dictionary<string, Dictionary<string, string>>();
        static readonly Dictionary<string, int> Tries = new Dictionary<string, int>(); static readonly Dictionary<string, float> NextTry = new Dictionary<string, float>();
        static readonly HashSet<string> Done = new HashSet<string>(); static readonly HashSet<string> Said = new HashSet<string>();
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            Swaps.Clear(); Sets.Clear();
            if (!root.TryGetProperty("weapons", out var w)) return;
            if (w.TryGetProperty("swap_sets", out var ss))
                foreach (var r in ss.EnumerateObject()) { var d = new Dictionary<string, string>(); foreach (var kv in r.Value.EnumerateObject()) d[kv.Name] = kv.Value.GetString(); Sets[r.Name] = d; }
            if (w.TryGetProperty("swaps", out var sw))
                foreach (var e in sw.EnumerateArray())
                    Swaps.Add(new Sw { Topic = e.GetProperty("topic").GetString(), Set = e.GetProperty("set").GetString(),
                                       Row = e.TryGetProperty("row", out var ro) ? ro.GetString() ?? "" : "",
                                       AnySquad = e.TryGetProperty("any_squad", out var an) && an.ValueKind == System.Text.Json.JsonValueKind.True,
                                       Units = new HashSet<string>(e.GetProperty("units").EnumerateArray().Select(x => x.GetString())),
                                       Leaders = e.TryGetProperty("leaders", out var le) ? new HashSet<string>(le.EnumerateArray().Select(x => x.GetString())) : new HashSet<string>() });
            if (Swaps.Count > 0) Plugin.L.LogInfo($"uaport: weapon swaps: {Swaps.Count} UA weapon research topic(s) on {Swaps.SelectMany(x => x.Units).Distinct().Count()} squads, {Sets.Count} DoW4 sergeant set row(s)" + (Enabled ? "" : " (UAWeaponSwaps off)"));
        }
        static bool Installed(KingArt.BattleLib.Upgrades.UpgradeSystem ups, KingArt.BattleLib.Factions.BattleSlotId sl, int id, string opt)
        {
            if (!ups.TryGetUpgradeOptionId(sl, opt, out var oid)) return false;
            var inst = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Upgrades.UpgradeOptionId>(); ups.FillInstalledUpgrades(id, inst);
            for (int k = 0; k < inst.Count; k++) if (inst[k].Equals(oid)) return true;
            return false;
        }
        internal static void Tick()
        {
            if (!Enabled || Swaps.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; Done.Clear(); Tries.Clear(); NextTry.Clear(); lock (Said) Said.Clear(); }
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; var us = b._unitSystem; var ups = b._upgradeSystem; var rsys = b._researchSystem;
            if (bps == null || us == null || ups == null || rsys == null) return;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                var want = new Dictionary<string, Sw>();
                foreach (var x in Swaps)
                {
                    bool done = false; try { done = rsys.IsResearched(sl, x.Topic); } catch { }
                    if (!done) continue;
                    foreach (var unit in x.Units) if (!want.TryGetValue(unit, out var cur) || (cur.Set != "pistol" && x.Set == "pistol")) want[unit] = x;
                }
                if (want.Count == 0) continue;
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    int id = ids[i];
                    try
                    {
                        KingArt.BattleLib.Entities.Unit u; if (!us.TryGetUnit(id, out u) || u == null) continue;
                        string ident = u.Identifier;
                        if (!want.TryGetValue(ident, out var x)) continue;
                        string row = x.Row.Length > 0 ? x.Row : LeaderGate.RowOf(ident);
                        if (!Sets.TryGetValue(row, out var set) || !set.TryGetValue(x.Set, out var opt)) continue;
                        string key = id + "|" + opt;
                        if (Done.Contains(key)) continue;
                        if (!x.AnySquad && (x.Leaders.Count == 0 || LeaderGate.LeadersOnRow(b, sl, id, row, x.Leaders) == 0)) continue;
                        if (Installed(ups, sl, id, opt))
                        {
                            Done.Add(key);
                            bool first; lock (Said) first = Said.Add(s + "|" + ident + "|" + opt);
                            if (first) Plugin.L.LogInfo($"uaport: weapon swaps: slot {s} {ident} #{id} {(x.Set == "pistol" || x.Set == "melee" ? "champion" : "commander")} now carries {opt} ({x.Topic}: UA {(x.Set == "pistol" ? "plasma pistol" : x.Set == "melee" ? "power weapon" : x.Set.Replace('_', ' '))}{(x.Set == "pistol" ? "; DoW4's set adds a thunder hammer" : x.Set == "melee" ? "; DoW4's set adds a hand flamer" : "")})");
                            continue;
                        }
                        Tries.TryGetValue(key, out int n); NextTry.TryGetValue(key, out float at);
                        if (now < at) continue;
                        if (n >= 3) { Done.Add(key); bool f2; lock (Said) f2 = Said.Add("fail|" + s + "|" + ident + "|" + opt); if (f2) Plugin.L.LogWarning($"uaport: weapon swaps: slot {s} {ident} #{id}: {opt} did not install after 3 tries ({x.Topic})"); continue; }
                        ups.StartInstantUpgrade(sl, id, opt);
                        Tries[key] = n + 1; NextTry[key] = now + 3f;
                    }
                    catch (Exception e) { bool f; lock (Said) f = Said.Add("err " + e.Message); if (f) Plugin.L.LogWarning("uaport: weapon swaps: " + e.Message); }
                }
            }
        }
    }
    internal static class WeaponOptions
    {
        internal static bool Enabled = true;
        sealed class O { public string Unit, Name, Route, Stock, Kind; public float Factor = 1f; }
        static readonly Dictionary<string, O> ById = new Dictionary<string, O>();
        internal static volatile Dictionary<int, (float r, float m)> Extra = new Dictionary<int, (float, float)>();
        static readonly HashSet<string> Said = new HashSet<string>(), StockDone = new HashSet<string>();
        static readonly Dictionary<string, int> Tries = new Dictionary<string, int>();
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            ById.Clear();
            if (!root.TryGetProperty("weapon_options", out var w) || w.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            foreach (var x in w.EnumerateObject())
            {
                var v = x.Value;
                ById[x.Name] = new O { Unit = v.GetProperty("unit").GetString(), Name = v.GetProperty("name").GetString(), Route = v.GetProperty("route").GetString(),
                                       Stock = v.GetProperty("stock").GetString() ?? "", Kind = v.GetProperty("kind").GetString(), Factor = (float)v.GetProperty("factor").GetDouble() };
            }
            Plugin.L.LogInfo($"uaport: weapon options: {ById.Count} marker choices on {ById.Values.Select(o => o.Unit).Distinct().Count()} squads ({ById.Values.Count(o => o.Route == "stock")} DoW4 weapon, {ById.Values.Count(o => o.Route == "factor")} damage stand-in)" + (Enabled ? "" : " (UAWeaponOptions off)"));
        }
        internal static void Tick()
        {
            if (!Enabled || ById.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) { if (Extra.Count > 0) Extra = new Dictionary<int, (float, float)>(); return; }
            if (b.Pointer != _battle) { _battle = b.Pointer; StockDone.Clear(); Tries.Clear(); lock (Said) Said.Clear(); Extra = new Dictionary<int, (float, float)>(); }
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; var us = b._unitSystem; var ups = b._upgradeSystem; if (bps == null || us == null || ups == null) return;
            var units = new HashSet<string>(ById.Values.Select(o => o.Unit));
            var ex = new Dictionary<int, (float, float)>();
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    int id = ids[i];
                    try
                    {
                        KingArt.BattleLib.Entities.Unit u; if (!us.TryGetUnit(id, out u) || u == null || u.MemberCount <= 0) continue;
                        string ident = u.Identifier ?? ""; if (!units.Contains(ident)) continue;
                        var inst = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Upgrades.UpgradeOptionId>(); ups.FillInstalledUpgrades(id, inst);
                        var have = new HashSet<string>();
                        for (int k = 0; k < inst.Count; k++) { string gid = ""; try { gid = ups.GetUpgradeOption(sl, inst[k])?.Identifier ?? ""; } catch { } if (ById.ContainsKey(gid)) have.Add(gid); }
                        float r = 1f, m = 1f;
                        foreach (var gid in have)
                        {
                            var o = ById[gid];
                            bool first; lock (Said) first = Said.Add(id + "|" + gid);
                            if (o.Route == "factor")
                            {
                                if (o.Kind == "melee") m *= o.Factor; else r *= o.Factor;
                                if (first) Plugin.L.LogInfo($"uaport: weapon options: slot {s} {ident} #{id} bought {o.Name} ({gid}) -> stand-in: {o.Kind} damage x{o.Factor:0.###}");
                            }
                            else if (o.Route == "stock" && !string.IsNullOrEmpty(o.Stock))
                            {
                                string key = id + "|" + o.Stock; if (StockDone.Contains(key)) continue;
                                if (Installed(ups, sl, id, o.Stock)) { StockDone.Add(key); Plugin.L.LogInfo($"uaport: weapon options: slot {s} {ident} #{id} bought {o.Name} ({gid}) -> DoW4 weapon {o.Stock} installed"); continue; }
                                Tries.TryGetValue(key, out int n);
                                if (n >= 3) { StockDone.Add(key); Plugin.L.LogWarning($"uaport: weapon options: slot {s} {ident} #{id}: {o.Stock} did not install after 3 tries"); continue; }
                                ups.StartInstantUpgrade(sl, id, o.Stock); Tries[key] = n + 1;
                            }
                        }
                        if (Math.Abs(r - 1f) > 0.0005f || Math.Abs(m - 1f) > 0.0005f) ex[id] = (r, m);
                    }
                    catch (Exception e) { bool f; lock (Said) f = Said.Add("err " + e.Message); if (f) Plugin.L.LogWarning("uaport: weapon options: " + e.Message); }
                }
            }
            Extra = ex;
        }
        static bool Installed(KingArt.BattleLib.Upgrades.UpgradeSystem ups, KingArt.BattleLib.Factions.BattleSlotId sl, int id, string opt)
        {
            if (!ups.TryGetUpgradeOptionId(sl, opt, out var oid)) return false;
            var inst = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Upgrades.UpgradeOptionId>(); ups.FillInstalledUpgrades(id, inst);
            for (int k = 0; k < inst.Count; k++) if (inst[k].Equals(oid)) return true;
            return false;
        }
    }
    internal static class LeaderGate
    {
        internal static bool Enabled = true;
        sealed class L { public string Unit, Name, Row = ""; public int Place, R, P, ModR; public float S; public string[] Structures = new string[0], Research = new string[0]; }
        static readonly Dictionary<int, List<(int r, int p, long at)>> Owed = new Dictionary<int, List<(int, int, long)>>();
        static bool _base;
        static readonly Dictionary<string, L> ById = new Dictionary<string, L>();
        static readonly HashSet<string> Said = new HashSet<string>();
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("leaders", out var ls)) return;
            foreach (var x in ls.EnumerateObject())
            {
                var v = x.Value;
                ById[x.Name] = new L { Unit = v.GetProperty("unit").GetString(), Name = v.GetProperty("name").GetString(), Place = v.GetProperty("place").GetInt32(),
                                       R = v.GetProperty("r").GetInt32(), P = v.GetProperty("p").GetInt32(), ModR = v.GetProperty("modkit_r").GetInt32(), S = v.GetProperty("s").GetSingle(),
                                       Structures = v.GetProperty("structures").EnumerateArray().Select(e => e.GetString()).ToArray(),
                                       Research = v.GetProperty("research").EnumerateArray().Select(e => e.GetString()).ToArray() };
                if (v.TryGetProperty("row", out var rw)) ById[x.Name].Row = rw.GetString() ?? "";
            }
            Plugin.L.LogInfo($"uaport: leaders: {ById.Count} UA leader choices on {ById.Values.Select(l => l.Unit).Distinct().Count()} squads" + (Enabled ? "" : " (UALeaders off)"));
        }
        static bool Standing(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string sid)
        {
            var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); if (ss == null) return true;
            var ids = new Il2CppSystem.Collections.Generic.List<int>();
            try { ss.GetBattleSlotStructuresEntityIds(sl, ids); } catch { return true; }
            for (int i = 0; i < ids.Count; i++)
            {
                if (!ss._entityIdToStructureId.TryGetValue(ids[i], out var x)) continue;
                string ident = null; try { ident = ss.GetIdentifier(x); } catch { }
                if (ident != sid) continue;
                try { if (ss.GetCurrentPhase(x).ToString() != "FinishedStructure") continue; } catch { }
                return true;
            }
            return false;
        }
        static bool Refuse(KingArt.BattleLib.Factions.BattleSlotId sl, string id, L l, string why)
        {
            bool first; lock (Said) first = Said.Add((int)sl + "|" + id + "|" + why);
            if (first) Plugin.L.LogInfo($"uaport: leaders: slot {(int)sl} cannot buy {l.Name} ({id}) for {l.Unit} - {why}");
            return false;
        }
        internal static bool BeforeStartUpgrade(KingArt.BattleLib.Upgrades.Commands.StartUpgradeCommand command)
        {
            if (!Enabled || ById.Count == 0 || command == null) return true;
            return Check(command.BattleSlotId, command.UpgradeOptionId);
        }
        internal static bool BeforeReplaceUpgrade(KingArt.BattleLib.Upgrades.Commands.ReplaceUpgradeCommand command)
        {
            if (!Enabled || ById.Count == 0 || command == null) return true;
            return Check(command.BattleSlotId, command.UpgradeOptionId);
        }
        static bool Check(KingArt.BattleLib.Factions.BattleSlotId sl, KingArt.BattleLib.Upgrades.UpgradeOptionId opt)
        {
            try
            {
                var b = KingArt.BattleLib.Battle.Instance; var ups = b?._upgradeSystem; var rsys = b?._researchSystem; var rs = b?._resourceSystem;
                if (ups == null || rsys == null || rs == null) return true;
                string id = ""; try { id = ups.GetUpgradeOption(sl, opt)?.Identifier ?? ""; } catch { }
                if (!ById.TryGetValue(id, out var l)) return true;
                foreach (var sid in l.Structures) if (!Standing(b, sl, sid)) return Refuse(sl, id, l, "UA also needs " + sid);
                foreach (var rid in l.Research) { bool done = false; try { done = rsys.IsResearched(sl, rid); } catch { } if (!done) return Refuse(sl, id, l, "UA also needs " + rid); }
                var req = KingArt.BattleLib.Resources.ResourceType.Requisition; var pow = KingArt.BattleLib.Resources.ResourceType.Power;
                int addR = Math.Max(0, l.R - l.ModR), addP = l.P;
                float haveR = rs.GetResource(sl, req), haveP = rs.GetResource(sl, pow);
                int owR = 0, owP = 0; long nowMs = Environment.TickCount64;
                lock (Owed) { if (Owed.TryGetValue((int)sl, out var ow)) { ow.RemoveAll(o => nowMs - o.at > 90000); foreach (var o in ow) { owR += o.r; owP += o.p; } } }
                if (haveR < addR + l.ModR + owR || haveP < addP + owP) return Refuse(sl, id, l, $"UA price {l.R} R {l.P} P (have {haveR:0} R {haveP:0} P, {owR} R {owP} P already ordered)");
                lock (Owed) { if (!Owed.TryGetValue((int)sl, out var ow2)) Owed[(int)sl] = ow2 = new List<(int, int, long)>(); ow2.Add((addR, addP, nowMs)); }
            }
            catch (Exception e) { bool f; lock (Said) f = Said.Add("err " + e.Message); if (f) Plugin.L.LogWarning("uaport: leaders: check failed: " + e.Message); }
            return true;
        }
        static readonly HashSet<string> Charged = new HashSet<string>();
        static IntPtr _battle; static float _next;
        internal static int CountAny(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, int entity, HashSet<string> opts)
        {
            var ups = b?._upgradeSystem; if (ups == null || opts == null || opts.Count == 0) return 0;
            int n = 0;
            try
            {
                var inst = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Upgrades.UpgradeOptionId>(); ups.FillInstalledUpgrades(entity, inst);
                for (int k = 0; k < inst.Count; k++) { string gid = ""; try { gid = ups.GetUpgradeOption(sl, inst[k])?.Identifier ?? ""; } catch { } if (opts.Contains(gid)) n++; }
            }
            catch { }
            return n;
        }
        internal static bool HasAny(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, int entity, HashSet<string> opts)
        {
            var ups = b?._upgradeSystem; if (ups == null || opts == null || opts.Count == 0) return false;
            try
            {
                var inst = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Upgrades.UpgradeOptionId>(); ups.FillInstalledUpgrades(entity, inst);
                for (int k = 0; k < inst.Count; k++) { string gid = ""; try { gid = ups.GetUpgradeOption(sl, inst[k])?.Identifier ?? ""; } catch { } if (opts.Contains(gid)) return true; }
            }
            catch { }
            return false;
        }
        internal static string RowOf(string unit) { foreach (var l in ById.Values) if (l.Unit == unit && !string.IsNullOrEmpty(l.Row)) return l.Row; return ""; }
        internal static int LeadersOnRow(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, int entity, string row) => LeadersOnRow(b, sl, entity, row, null);
        internal static int LeadersOnRow(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, int entity, string row, HashSet<string> only)
        {
            if (ById.Count == 0 || string.IsNullOrEmpty(row)) return 0;
            var ups = b?._upgradeSystem; if (ups == null) return 0;
            int n = 0;
            try
            {
                var inst = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Upgrades.UpgradeOptionId>(); ups.FillInstalledUpgrades(entity, inst);
                for (int k = 0; k < inst.Count; k++) { string gid = ""; try { gid = ups.GetUpgradeOption(sl, inst[k])?.Identifier ?? ""; } catch { } if (ById.TryGetValue(gid, out var l) && l.Row == row && (only == null || only.Contains(gid))) n++; }
            }
            catch { }
            return n;
        }
        internal static void Tick()
        {
            if (!Enabled || ById.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; Charged.Clear(); _base = true; lock (Owed) Owed.Clear(); lock (Said) Said.Clear(); }
            float now = Time.time; if (now < _next) return; _next = now + 1f;
            var bps = b._battleParticipantSystem; var us = b._unitSystem; var ups = b._upgradeSystem; var rs = b._resourceSystem;
            if (bps == null || us == null || ups == null || rs == null) return;
            var req = KingArt.BattleLib.Resources.ResourceType.Requisition; var pow = KingArt.BattleLib.Resources.ResourceType.Power;
            var why = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
            var units = new HashSet<string>(ById.Values.Select(l => l.Unit));
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    try
                    {
                        KingArt.BattleLib.Entities.Unit u;
                        if (!us.TryGetUnit(ids[i], out u) || u == null || u.MemberCount <= 0) continue;
                        string ident = u.Identifier ?? "";
                        if (!units.Any(x => Spells.Matches(ident, x))) continue;
                        var inst = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Upgrades.UpgradeOptionId>();
                        ups.FillInstalledUpgrades(ids[i], inst);
                        var cur = new HashSet<string>(); string pre = ids[i] + "|";
                        for (int k = 0; k < inst.Count; k++) { string g0 = ""; try { g0 = ups.GetUpgradeOption(sl, inst[k])?.Identifier ?? ""; } catch { } if (ById.ContainsKey(g0)) cur.Add(pre + g0); }
                        Charged.RemoveWhere(x => x.StartsWith(pre, StringComparison.Ordinal) && !cur.Contains(x));
                        for (int k = 0; k < inst.Count; k++)
                        {
                            string gid = ""; try { gid = ups.GetUpgradeOption(sl, inst[k])?.Identifier ?? ""; } catch { }
                            if (!ById.TryGetValue(gid, out var l) || !Charged.Add(ids[i] + "|" + gid)) continue;
                            if (_base) continue;
                            int addR = l.R - l.ModR, addP = l.P;
                            lock (Owed) { if (Owed.TryGetValue(s, out var ow)) { int ix = ow.FindIndex(o => o.r == Math.Max(0, addR) && o.p == addP); if (ix >= 0) ow.RemoveAt(ix); } }
                            if (addR != 0) rs.SetResource(sl, req, why, rs.GetResource(sl, req) - addR);
                            if (addP > 0) rs.SetResource(sl, pow, why, rs.GetResource(sl, pow) - addP);
                            Plugin.L.LogInfo($"uaport: leaders: slot {s} {l.Unit} #{ids[i]} got {l.Name} (place {l.Place}): UA {l.R} R {l.P} P = ModKit {l.ModR} R {(addR >= 0 ? "+ " + addR : "- refund " + (-addR))} R + {addP} P now");
                        }
                    }
                    catch (Exception e) { bool f; lock (Said) f = Said.Add("tick " + e.Message); if (f) Plugin.L.LogWarning("uaport: leaders: tick failed: " + e.Message); }
                }
            }
            _base = false;
        }
    }
    internal static class SquadShape
    {
        internal static bool Enabled = true;
        sealed class Shape { public int Min, Max, R, P, Enable; public float S; }
        static readonly Dictionary<string, Shape> Units = new Dictionary<string, Shape>();
        static readonly Dictionary<string, float> Add = new Dictionary<string, float>();
        static readonly Dictionary<int, float> Next = new Dictionary<int, float>();
        static readonly Dictionary<int, (int max, string key, int slot, float at)> Check = new Dictionary<int, (int, string, int, float)>();
        static readonly HashSet<string> NoGrow = new HashSet<string>();
        static readonly Dictionary<string, bool> ModelOk = new Dictionary<string, bool>();
        static readonly Dictionary<string, string> KeyOf = new Dictionary<string, string>();
        static readonly Dictionary<string, int> Shown = new Dictionary<string, int>();
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("squad_shape", out var ss)) return;
            foreach (var u in ss.EnumerateObject())
            {
                var v = u.Value;
                Units[u.Name] = new Shape { Min = v.GetProperty("min").GetInt32(), Max = v.GetProperty("max").GetInt32(), R = v.GetProperty("r").GetInt32(), P = v.GetProperty("p").GetInt32(), S = v.GetProperty("s").GetSingle(), Enable = v.GetProperty("enable").GetInt32() };
            }
            Plugin.L.LogInfo($"uaport: squad shape: {Units.Count} growable UA squads (e.g. {string.Join(", ", Units.Take(3).Select(k => $"{k.Key.Replace("unit_", "")} {k.Value.Min}-{k.Value.Max}"))})" + (Enabled ? "" : " (UASquadSize off)"));
        }
        static string KeyFor(string ident)
        {
            if (string.IsNullOrEmpty(ident)) return "";
            if (KeyOf.TryGetValue(ident, out var k)) return k;
            k = Units.Keys.FirstOrDefault(x => Spells.Matches(ident, x)) ?? "";
            KeyOf[ident] = k; return k;
        }
        static float A(int slot, string type, string key) => Add.TryGetValue(slot + "|" + type + "|" + key, out var v) ? v : 0f;
        static void Fresh(KingArt.BattleLib.Battle b) { if (b.Pointer != _battle) { _battle = b.Pointer; Add.Clear(); Next.Clear(); Check.Clear(); Shown.Clear(); NoGrow.RemoveWhere(k => !(ModelOk.TryGetValue(k, out var ok) && !ok)); } }
        static int TargetOf(int slot, string key)
        {
            var sh = Units[key];
            if (sh.Enable + A(slot, "shape_reinforce", key) < 0) return sh.Min;
            return sh.Max + (int)Math.Round(A(slot, "shape_max", key));
        }
        internal static void AddEffect(int slot, string type, string[] units, float value, string why)
        {
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            Fresh(b);
            var parts = new List<string>();
            if (type == "shape_leaders" || type == "shape_upgrades")
            {
                Plugin.L.LogInfo($"uaport: squad shape: slot {slot} completed {why}: UA {(type == "shape_leaders" ? "leader places" : "weapon upgrades per squad")} {value:+0;-0} on {string.Join(", ", units.Select(x => x.Replace("unit_", "")))}");
                return;
            }
            foreach (var u in units)
            {
                if (!Units.ContainsKey(u)) { parts.Add(u.Replace("unit_", "") + " (not growable here)"); continue; }
                int before = TargetOf(slot, u);
                string k = slot + "|" + type + "|" + u; Add[k] = (Add.TryGetValue(k, out var o) ? o : 0f) + value;
                parts.Add($"{u.Replace("unit_", "")} {before} -> {TargetOf(slot, u)}");
            }
            Plugin.L.LogInfo($"uaport: squad shape: slot {slot} completed {why} ({type.Replace("shape_", "")} {value:+0;-0}): " + string.Join(", ", parts));
        }
        internal static void Tick()
        {
            if (!Enabled || Units.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            Fresh(b);
            float now = Time.time; if (now < _next) return; _next = now + 0.5f;
            var bps = b._battleParticipantSystem; var us = b._unitSystem; var rs = b._resourceSystem; var mcs = b._memberCountSystem;
            if (bps == null || us == null || rs == null || mcs == null) return;
            var game = KingArt.GameCore.ServiceLocator.GetService<KingArt.GameLib.Game>(); if (game == null) return;
            var req = KingArt.BattleLib.Resources.ResourceType.Requisition; var pow = KingArt.BattleLib.Resources.ResourceType.Power;
            var why = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
            foreach (var kv in Check.ToList())
            {
                try
                {
                    KingArt.BattleLib.Entities.Unit u0;
                    if (!us.TryGetUnit(kv.Key, out u0) || u0 == null) { Check.Remove(kv.Key); continue; }
                    int mx = -1; try { mx = u0.MaxMemberCount; } catch { }
                    if (mx > kv.Value.max) { Check.Remove(kv.Key); continue; }
                    if (now - kv.Value.at < 3f) continue;
                    Check.Remove(kv.Key);
                    var sh0 = Units[kv.Value.key]; var sl0 = (KingArt.BattleLib.Factions.BattleSlotId)kv.Value.slot;
                    rs.SetResource(sl0, req, why, rs.GetResource(sl0, req) + sh0.R); if (sh0.P > 0) rs.SetResource(sl0, pow, why, rs.GetResource(sl0, pow) + sh0.P);
                    Plugin.L.LogWarning($"uaport: squad shape: no model reached {kv.Value.key} #{kv.Key} within 3 s (max stayed {mx}) - refunded, will try again");
                }
                catch { Check.Remove(kv.Key); }
            }
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    int id = ids[i];
                    try
                    {
                        KingArt.BattleLib.Entities.Unit u;
                        if (!us.TryGetUnit(id, out u) || u == null || u.MemberCount <= 0) continue;
                        string key = KeyFor(u.Identifier ?? ""); if (key.Length == 0 || NoGrow.Contains(key)) continue;
                        int target = TargetOf(s, key), max = u.MaxMemberCount;
                        if (max >= target)
                        {
                            int troopers = max;
                            try
                            {
                                var opt = mcs.GetMemberCounts(id);
                                string dm = null; mcs.TryGetDefaultMemberIdentifier(id, out dm);
                                var lst = opt.IsSome ? opt.ValueOrNull()?.TryCast<Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Public.ModelCountOverride.MemberCountEntry>>() : null;
                                if (lst != null && dm != null && us.TryGetUnitId(id, out var uidT))
                                {
                                    var rows = us.GetUnitData(uidT)?.Models; int t = 0;
                                    for (int q = 0; q < lst.Count; q++)
                                    {
                                        var e = lst[q]; if (e == null) continue;
                                        if (e.MemberIdentifier == dm) { t += e.Count; continue; }
                                        int bse = 0; for (int j = 0; rows != null && j < rows.Length; j++) if (rows[j] != null && rows[j].ModelDataIdentifier == e.MemberIdentifier) { bse = rows[j].BaseAmount; break; }
                                        t += Math.Min(e.Count, bse);
                                    }
                                    troopers = t - LeaderGate.LeadersOnRow(b, sl, id, dm);
                                }
                            }
                            catch { troopers = max; }
                            if (troopers >= target) continue;
                        }
                        var sh = Units[key];
                        if (!Next.TryGetValue(id, out var nt)) { Next[id] = now + sh.S; continue; }
                        if (now < nt) continue;
                        if (rs.GetResource(sl, req) < sh.R || rs.GetResource(sl, pow) < sh.P) { Next[id] = now + 1f; continue; }
                        if (!mcs.TryGetDefaultMemberIdentifier(id, out var member) || string.IsNullOrEmpty(member)) { Next[id] = now + 1f; continue; }
                        if (!ModelOk.TryGetValue(key, out var okRow))
                        {
                            okRow = false;
                            try
                            {
                                if (us.TryGetUnitId(id, out var unitId))
                                {
                                    var sm = us.GetUnitData(unitId)?.Models;
                                    for (int j = 0; sm != null && j < sm.Length; j++) if (sm[j] != null && sm[j].ModelDataIdentifier == member) { okRow = true; break; }
                                }
                            }
                            catch { okRow = false; }
                            ModelOk[key] = okRow;
                            if (!okRow) { NoGrow.Add(key); Plugin.L.LogInfo($"uaport: squad shape: {key} is a vehicle squad (member '{member}' is no model row) - it keeps its DoW4 size {max}; UA {sh.Min}-{sh.Max}"); continue; }
                        }
                        if (!okRow) continue;
                        rs.SetResource(sl, req, why, rs.GetResource(sl, req) - sh.R); if (sh.P > 0) rs.SetResource(sl, pow, why, rs.GetResource(sl, pow) - sh.P);
                        game.AddModelToUnit(id, member, 1);
                        Check[id] = (max, key, s, now); Next[id] = now + sh.S;
                        Shown.TryGetValue(key, out var n0); Shown[key] = n0 + 1;
                        if (n0 < 6) Plugin.L.LogInfo($"uaport: squad shape: slot {s} {key} #{id} grows to {max + 1} models (UA troopers {sh.Min}-{target}; paid {sh.R}R{(sh.P > 0 ? $" {sh.P}P" : "")}, next in {sh.S:0.#} s)");
                    }
                    catch (Exception e) { if (Shown.TryGetValue("err", out var ne) && ne > 3) continue; Shown["err"] = (Shown.TryGetValue("err", out var e0) ? e0 : 0) + 1; Plugin.L.LogWarning($"uaport: squad shape: #{id} error: {e.Message}"); }
                }
            }
        }
    }
    internal static class Relic
    {
        internal static bool Enabled = true;
        sealed class Pool { public float Start, Cap, MaxCap, Rate; }
        static readonly Dictionary<string, Pool> Pools = new Dictionary<string, Pool>();
        static readonly Dictionary<string, (string pool, float cost)> Cost = new Dictionary<string, (string, float)>();
        static readonly Dictionary<string, Dictionary<string, float>> CostMods = new Dictionary<string, Dictionary<string, float>>();
        static readonly Dictionary<string, List<(string pool, float v)>> RateAt = new Dictionary<string, List<(string, float)>>();
        static readonly Dictionary<string, float> Stock = new Dictionary<string, float>(), CapAdd = new Dictionary<string, float>(), RateAdd = new Dictionary<string, float>();
        static readonly Dictionary<string, List<float>> Pending = new Dictionary<string, List<float>>();
        static readonly Dictionary<string, string> IdentOf = new Dictionary<string, string>();
        static readonly Dictionary<string, float> Short = new Dictionary<string, float>();
        static readonly Dictionary<int, HashSet<int>> Known = new Dictionary<int, HashSet<int>>();
        static readonly Dictionary<string, string> KeyOf = new Dictionary<string, string>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static readonly HashSet<int> Active = new HashSet<int>();
        static IntPtr _battle; static float _last, _nextLog;
        const float PendingFor = 3600f;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("caps", out var c) || !c.TryGetProperty("relic", out var rl)) return;
            foreach (var p in rl.EnumerateObject())
                Pools[p.Name] = new Pool { Start = p.Value.GetProperty("start").GetSingle(), Cap = p.Value.GetProperty("cap").GetSingle(), MaxCap = p.Value.GetProperty("max_cap").GetSingle(), Rate = p.Value.GetProperty("rate").GetSingle() };
            if (c.TryGetProperty("relic_cost", out var rc))
                foreach (var u in rc.EnumerateObject()) Cost[u.Name] = (u.Value.GetProperty("pool").GetString(), u.Value.GetProperty("cost").GetSingle());
            if (c.TryGetProperty("relic_cost_mods", out var rm))
                foreach (var r in rm.EnumerateObject()) { var d = new Dictionary<string, float>(); foreach (var u in r.Value.EnumerateObject()) d[u.Name] = u.Value.GetSingle(); CostMods[r.Name] = d; }
            if (c.TryGetProperty("structures", out var ss))
                foreach (var s in ss.EnumerateObject())
                    foreach (var e in s.Value.EnumerateArray())
                        if (e.GetProperty("type").GetString() == "relic_rate")
                        {
                            if (!RateAt.TryGetValue(s.Name, out var l)) RateAt[s.Name] = l = new List<(string, float)>();
                            l.Add((e.GetProperty("pool").GetString(), e.GetProperty("value").GetSingle()));
                        }
            Plugin.L.LogInfo($"uaport: relic: UA pools {string.Join("; ", Pools.Select(p => $"{p.Key} start {p.Value.Start:0} cap {p.Value.Cap:0} rate {p.Value.Rate:0.##}/s"))}; {Cost.Count} relic units, {CostMods.Count} cost changes, rate bonuses at {RateAt.Count} buildings" + (Enabled ? "" : " (UARelicResource off)"));
        }
        static string KeyFor(string ident)
        {
            if (string.IsNullOrEmpty(ident)) return "";
            if (KeyOf.TryGetValue(ident, out var k)) return k;
            k = Cost.Keys.FirstOrDefault(x => Spells.Matches(ident, x)) ?? "";
            KeyOf[ident] = k;
            return k;
        }
        static void Fresh(KingArt.BattleLib.Battle b)
        {
            if (b.Pointer == _battle) return;
            _battle = b.Pointer; Stock.Clear(); CapAdd.Clear(); RateAdd.Clear(); Pending.Clear(); IdentOf.Clear(); Short.Clear(); Known.Clear(); Said.Clear(); Active.Clear(); _last = Time.time;
        }
        static float Get(Dictionary<string, float> d, string k) => d.TryGetValue(k, out var v) ? v : 0f;
        static float CapOf(int s, string pool) => Pools.TryGetValue(pool, out var p) ? Math.Min(p.Cap + Get(CapAdd, s + "|" + pool), p.MaxCap) : 0f;
        static float StockOf(int s, string pool) { string k = s + "|" + pool; if (!Stock.ContainsKey(k)) Stock[k] = Pools.TryGetValue(pool, out var p) ? p.Start : 0f; return Stock[k]; }
        static float CostOf(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string key)
        {
            if (!Cost.TryGetValue(key, out var c)) return 0f;
            float v = c.cost; var rsys = b?._researchSystem;
            foreach (var kv in CostMods) if (kv.Value.TryGetValue(key, out var d)) { bool done = false; try { done = rsys != null && rsys.IsResearched(sl, kv.Key); } catch { } if (done) v += d; }
            return Math.Max(0f, v);
        }
        static float Reserved(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string pool)
        {
            float r = 0f; string pre = (int)sl + "|";
            foreach (var kv in Pending) if (kv.Key.StartsWith(pre) && kv.Value.Count > 0) { string key = kv.Key.Substring(pre.Length); if (Cost.TryGetValue(key, out var c) && c.pool == pool) r += kv.Value.Count * CostOf(b, sl, key); }
            return r;
        }
        static float RateOf(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string pool)
        {
            float r = (Pools.TryGetValue(pool, out var p) ? p.Rate : 0f) + Get(RateAdd, (int)sl + "|" + pool);
            if (RateAt.Count == 0) return r;
            var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); if (ss == null) return r;
            var ids = new Il2CppSystem.Collections.Generic.List<int>();
            try { ss.GetBattleSlotStructuresEntityIds(sl, ids); } catch { return r; }
            for (int i = 0; i < ids.Count; i++)
            {
                if (!ss._entityIdToStructureId.TryGetValue(ids[i], out var sid)) continue;
                string ident = null; try { ident = ss.GetIdentifier(sid); } catch { }
                if (ident == null || !RateAt.TryGetValue(ident, out var l)) continue;
                try { if (ss.GetCurrentPhase(sid).ToString() != "FinishedStructure") continue; } catch { }
                foreach (var x in l) if (x.pool == pool) r += x.v;
            }
            return r;
        }
        internal static string Status(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl)
        {
            if (!Enabled || Pools.Count == 0 || b == null) return "";
            Fresh(b); int s = (int)sl;
            return string.Join("; ", Pools.Keys.Select(p => $"{p} relic {StockOf(s, p):0}/{CapOf(s, p):0} +{RateOf(b, sl, p):0.##}/s" + (Reserved(b, sl, p) > 0 ? $" ({Reserved(b, sl, p):0} ordered)" : "")));
        }
        internal static void Tick()
        {
            if (!Enabled || Pools.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            Fresh(b);
            float now = Time.time, dt = now - _last; if (dt < 1f) return;
            _last = now; if (dt > 5f) dt = 5f;
            var bps = b._battleParticipantSystem; var us = b._unitSystem; if (bps == null) return;
            bool log = now >= _nextLog; if (log) _nextLog = now + 60f;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                foreach (var pool in Pools.Keys)
                {
                    string k = s + "|" + pool;
                    Stock[k] = Math.Min(StockOf(s, pool) + RateOf(b, sl, pool) * dt, Math.Max(CapOf(s, pool), StockOf(s, pool)));
                }
                foreach (var kv in Pending) if (kv.Key.StartsWith(s + "|")) kv.Value.RemoveAll(t => now - t > PendingFor);
                if (us != null)
                {
                    if (!Known.TryGetValue(s, out var known)) Known[s] = known = new HashSet<int>();
                    var ids = new Il2CppSystem.Collections.Generic.List<int>();
                    try { us.GetBattleSlotUnitsEntityIds(sl, ids); } catch { }
                    for (int i = 0; i < ids.Count; i++)
                    {
                        if (!known.Add(ids[i])) continue;
                        string ident = ""; try { KingArt.BattleLib.Entities.Unit u; if (us.TryGetUnit(ids[i], out u) && u != null) ident = u.Identifier ?? ""; } catch { }
                        string key = KeyFor(ident); if (key.Length == 0) continue;
                        Active.Add(s);
                        if (!Pending.TryGetValue(s + "|" + key, out var pl) || pl.Count == 0) { Plugin.L.LogInfo($"uaport: relic: slot {s} {key} appeared without an order - free (spawn or transform)"); continue; }
                        pl.RemoveAt(0);
                        var c = Cost[key]; float cost = CostOf(b, sl, key), before = StockOf(s, c.pool);
                        Stock[s + "|" + c.pool] = before - cost;
                        Plugin.L.LogInfo($"uaport: relic: slot {s} {key} arrived - charged {cost:0}: {c.pool} relic {before:0} -> {before - cost:0}");
                    }
                }
                var ps = b._productionSystem;
                if (ps != null)
                    foreach (var kv in Pending.Where(x => x.Key.StartsWith(s + "|") && x.Value.Count > 0).ToList())
                    {
                        int q = kv.Value.Count;
                        try { if (IdentOf.TryGetValue(kv.Key, out var gid)) q = ps.GetUnitInProductionCountForBattleSlotWithIdentifier(sl, gid); } catch { q = kv.Value.Count; }
                        if (q >= kv.Value.Count) { Short.Remove(kv.Key); continue; }
                        if (!Short.TryGetValue(kv.Key, out var since)) { Short[kv.Key] = now; continue; }
                        if (now - since < 3f) continue;
                        int drop = kv.Value.Count - Math.Max(0, q); kv.Value.RemoveRange(0, drop); Short.Remove(kv.Key);
                        Plugin.L.LogInfo($"uaport: relic: slot {s} {drop} {kv.Key.Substring(kv.Key.IndexOf('|') + 1)} order(s) left production without a unit (cancelled or refused) - reservation freed");
                    }
                if (log && Active.Contains(s)) Plugin.L.LogInfo($"uaport: relic: slot {s} {Status(b, sl)}");
            }
        }
        internal static void AddEffect(int slot, string pool, string type, float value, string why)
        {
            var b = KingArt.BattleLib.Battle.Instance; if (b == null || string.IsNullOrEmpty(pool)) return;
            Fresh(b); string k = slot + "|" + pool; Active.Add(slot);
            if (type == "relic_cap") { float o = CapOf(slot, pool); CapAdd[k] = Get(CapAdd, k) + value; Plugin.L.LogInfo($"uaport: relic: slot {slot} completed {why}: {pool} relic cap {o:0} -> {CapOf(slot, pool):0}"); }
            else { float o = RateOf(b, (KingArt.BattleLib.Factions.BattleSlotId)slot, pool); RateAdd[k] = Get(RateAdd, k) + value; Plugin.L.LogInfo($"uaport: relic: slot {slot} completed {why}: {pool} relic rate {o:0.##} -> {RateOf(b, (KingArt.BattleLib.Factions.BattleSlotId)slot, pool):0.##}/s"); }
        }
        internal static bool Allows(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string ident, bool quiet, out string why)
        {
            why = null;
            if (!Enabled || Pools.Count == 0 || b == null) return true;
            string key = KeyFor(ident); if (key.Length == 0) return true;
            Fresh(b);
            var c = Cost[key]; float cost = CostOf(b, sl, key), stock = StockOf((int)sl, c.pool), res = Reserved(b, sl, c.pool);
            if (stock - res + 0.01f >= cost) return true;
            why = $"UA relic resource: {c.pool} has {stock:0}" + (res > 0 ? $" ({res:0} already ordered)" : "") + $", {key} costs {cost:0}" + (cost > CapOf((int)sl, c.pool) ? $" - above the cap {CapOf((int)sl, c.pool):0}, research Relics first" : "");
            if (Said.Add((int)sl + "|" + key + "|" + (quiet ? "ai" : ((int)(stock - res) / 50).ToString()))) Plugin.L.LogInfo($"uaport: relic: slot {(int)sl} cannot {(quiet ? "(AI) " : "")}train {key} - {why}");
            return false;
        }
        internal static void Commit(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string ident)
        {
            if (!Enabled || Pools.Count == 0 || b == null) return;
            string key = KeyFor(ident); if (key.Length == 0) return;
            Fresh(b); Active.Add((int)sl);
            string k = (int)sl + "|" + key;
            if (!Pending.TryGetValue(k, out var l)) Pending[k] = l = new List<float>();
            l.Add(Time.time); IdentOf[k] = ident; Short.Remove(k);
            Plugin.L.LogInfo($"uaport: relic: slot {(int)sl} ordered {key} ({CostOf(b, sl, key):0}); {Status(b, sl)}");
        }
    }
    internal static class Income
    {
        internal static bool Enabled = true;
        static readonly Dictionary<string, float> Rate = new Dictionary<string, float>();
        static readonly Dictionary<int, float> Paid = new Dictionary<int, float>();
        static float _next, _nextLog; static IntPtr _battle;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("income", out var inc)) return;
            foreach (var p in inc.EnumerateObject()) Rate[p.Name] = (float)p.Value.GetDouble();
            Plugin.L.LogInfo($"uaport: income buildings: {string.Join(", ", Rate.Select(kv => $"{kv.Key} +{kv.Value:0.#} power/s"))}");
        }
        internal static void Tick()
        {
            if (!Enabled || Rate.Count == 0 || Time.time < _next) return;
            _next = Time.time + 1f;
            try
            {
                var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
                if (b.Pointer != _battle) { _battle = b.Pointer; Paid.Clear(); }
                var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var rs = b._resourceSystem;
                if (ss == null || rs == null) return;
                var pow = KingArt.BattleLib.Resources.ResourceType.Power; var why = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
                for (int s = 1; s <= 8; s++)
                {
                    var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                    var ids = new Il2CppSystem.Collections.Generic.List<int>();
                    try { ss.GetBattleSlotStructuresEntityIds(sl, ids); } catch { continue; }
                    float sum = 0f;
                    for (int i = 0; i < ids.Count; i++)
                    {
                        if (!ss._entityIdToStructureId.TryGetValue(ids[i], out var sid)) continue;
                        string ident = null; try { ident = ss.GetIdentifier(sid); } catch { }
                        if (ident == null || !Rate.TryGetValue(ident, out var r)) continue;
                        try { if (ss.GetCurrentPhase(sid).ToString() != "FinishedStructure") continue; } catch { }
                        sum += r;
                    }
                    if (sum <= 0f) continue;
                    rs.SetResource(sl, pow, why, rs.GetResource(sl, pow) + sum);
                    Paid.TryGetValue(s, out var tot); Paid[s] = tot + sum;
                }
                if (Paid.Count > 0 && Time.time >= _nextLog)
                {
                    _nextLog = Time.time + 30f;
                    Plugin.L.LogInfo("uaport: income: " + string.Join(", ", Paid.Select(kv => $"slot {kv.Key} +{kv.Value:0} power so far")));
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: income failed: " + e.Message); _next = Time.time + 30f; }
        }
    }
    internal static class Mines
    {
        internal static bool Enabled = true;
        sealed class Kind { public float Radius, Hi, Lo; }
        static readonly Dictionary<string, Kind> Kinds = new Dictionary<string, Kind>();
        static readonly Dictionary<int, int> Used = new Dictionary<int, int>();
        static readonly Dictionary<int, float> NextBlast = new Dictionary<int, float>();
        static float _next; static IntPtr _battle;
        const float Trigger = 7.5f, Edge = 2f, Gap = 0.8f; const int Charges = 6;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("mines", out var m)) return;
            foreach (var p in m.EnumerateObject())
                Kinds[p.Name] = new Kind { Radius = (float)p.Value.GetProperty("radius").GetDouble() + Edge, Hi = (float)p.Value.GetProperty("hi").GetDouble(), Lo = (float)p.Value.GetProperty("lo").GetDouble() };
            Plugin.L.LogInfo($"uaport: mine fields: {Kinds.Count} kind(s)");
        }
        internal static void Tick()
        {
            if (!Enabled || Kinds.Count == 0 || Time.time < _next) return;
            _next = Time.time + 0.25f;
            try
            {
                var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
                if (b.Pointer != _battle) { _battle = b.Pointer; Used.Clear(); NextBlast.Clear(); }
                var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var us = b._unitSystem; var bps = b._battleParticipantSystem;
                if (ss == null || us == null || bps == null) return;
                for (int s = 1; s <= 8; s++)
                {
                    var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                    var ids = new Il2CppSystem.Collections.Generic.List<int>();
                    try { ss.GetBattleSlotStructuresEntityIds(sl, ids); } catch { continue; }
                    for (int i = 0; i < ids.Count; i++)
                    {
                        int ent = ids[i];
                        if (!ss._entityIdToStructureId.TryGetValue(ent, out var sid)) continue;
                        string ident = null; try { ident = ss.GetIdentifier(sid); } catch { }
                        if (ident == null || !Kinds.TryGetValue(ident, out var k)) continue;
                        Used.TryGetValue(ent, out var used);
                        if (used >= Charges) continue;
                        if (NextBlast.TryGetValue(ent, out var nb) && Time.time < nb) continue;
                        var at = Vectrics.Vector2DUtil.ToVector3(ss.GetStructurePosition(sid), 0f);
                        bool tripped = false; var hit = new List<(int id, string ident, Vector3 pos)>();
                        for (int e = 1; e <= 8; e++)
                        {
                            bool enemy = false; try { enemy = bps.IsEnemy(sl, (KingArt.BattleLib.Factions.BattleSlotId)e); } catch { }
                            foreach (var u in Spells.UnitsOf(b, (KingArt.BattleLib.Factions.BattleSlotId)e))
                            {
                                float d2 = (u.pos - at).sqrMagnitude;
                                if (d2 <= k.Radius * k.Radius) hit.Add(u);
                                if (!enemy || tripped || d2 > Trigger * Trigger || Spells.ByUnit.ContainsKey(u.ident)) continue;
                                bool veh = false;
                                try { KingArt.BattleLib.Entities.Unit vu; if (us.TryGetUnit(u.id, out vu) && vu != null) veh = vu.HasVehicleMember(); } catch { }
                                if (!veh) tripped = true;
                            }
                        }
                        if (!tripped) continue;
                        Used[ent] = used + 1; NextBlast[ent] = Time.time + Gap;
                        var parts = new List<string>();
                        foreach (var u in hit)
                        {
                            if (Spells.ByUnit.ContainsKey(u.ident)) continue;
                            float dmg = Mathf.Lerp(k.Hi, k.Lo, Mathf.Clamp01((u.pos - at).magnitude / Mathf.Max(0.1f, k.Radius)));
                            if (Barrage.Damage(b, u.id, dmg, out var before, out var after)) parts.Add($"{u.ident.Replace("unit_", "")}#{u.id} {before:0}->{after:0}");
                        }
                        Plugin.L.LogInfo($"uaport: mines: slot {s} Mine Field #{ent} at {at.x:0},{at.z:0} blast {used + 1}/{Charges}: {hit.Count} squad(s) within {k.Radius:0} m | {string.Join(", ", parts)}");
                        if (used + 1 >= Charges)
                        {
                            try { KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.SetHealthPercent(ent, 0f); } catch { }
                            Plugin.L.LogInfo($"uaport: mines: slot {s} Mine Field #{ent} is spent ({Charges} blasts, UA max_explosions)");
                        }
                    }
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: mines failed: " + e.Message); _next = Time.time + 10f; }
        }
    }
    internal static class PackAI
    {
        internal static bool Enabled = true;
        internal static float ReqPerMinute = 300f, PowerPerMinute = 100f, WaveEvery = 100f;
        internal static int WaveMin = 6, PopLimitBoost = 150;
        sealed class SlotState
        {
            public int Slot; public float NextIncome, NextBuild, NextTrain, NextWave, NextStatus, NextResearch, SavingSince, Mult = 1f; public bool PopRaised;
            public string SavingFor;
            public readonly Dictionary<string, float> Ordered = new Dictionary<string, float>();
            public readonly Dictionary<string, int> Tries = new Dictionary<string, int>();
            public readonly Dictionary<int, int> Rotation = new Dictionary<int, int>();
            public string PendingId, PendingKey; public float PendingAt; public int PendingCount; public bool PendingRepeat; public Vector3 PendingPos;
            public readonly List<Vector3> BadSpots = new List<Vector3>();
            public readonly HashSet<string> Seen = new HashSet<string>();
        }
        static readonly Dictionary<int, SlotState> Slots = new Dictionary<int, SlotState>();
        internal static bool Drives(int s) => Enabled && Slots.ContainsKey(s);
        internal static bool BattleRequests;
        static bool _saidPath;
        static void SayPath() { if (!_saidPath) { _saidPath = true; Plugin.L.LogInfo("uaport: pack AI: orders go as battle requests (config AI / BattleRequests)"); } }
        static void Construct(KingArt.BattleLib.Battle b, KingArt.GameLib.Game game, KingArt.BattleLib.Factions.BattleSlotId slot, KingArt.BattleLib.Construction.ConstructionOptionId oid, Vector3 pos)
        {
            var at = Vectrics.Vector2DUtil.ToVector2D(pos);
            if (BattleRequests)
            {
                try { b.RequestStartConstruction(slot, oid, at, 0f, false); SayPath(); return; }
                catch (Exception e) { if (_errors++ < 5) Plugin.L.LogWarning("uaport: pack AI battle request (construction) failed, sending the command: " + e.Message); }
            }
            game.StartConstruction(slot, oid, at, 0f, false);
        }
        static void Research(KingArt.BattleLib.Battle b, KingArt.GameLib.Game game, int ent, KingArt.BattleLib.Factions.BattleSlotId slot, KingArt.BattleLib.Research.ResearchOptionId rid)
        {
            if (BattleRequests)
            {
                try { b.RequestStartResearch(ent, slot, rid); SayPath(); return; }
                catch (Exception e) { if (_errors++ < 5) Plugin.L.LogWarning("uaport: pack AI battle request (research) failed, sending the command: " + e.Message); }
            }
            game.StartResearch(ent, slot, rid);
        }
        static void Produce(KingArt.BattleLib.Battle b, KingArt.GameLib.Game game, int ent, KingArt.BattleLib.Factions.BattleSlotId slot, KingArt.BattleLib.Production.ProductionOptionId opt)
        {
            if (BattleRequests)
            {
                if (!ResearchTuner.MayStart(slot, opt)) return;
                try { b.RequestStartProduction(ent, slot, opt); SayPath(); return; }
                catch (Exception e) { if (_errors++ < 5) Plugin.L.LogWarning("uaport: pack AI battle request (production) failed, sending the command: " + e.Message); }
            }
            game.StartProduction(ent, slot, opt);
        }
        static float TowardEnemy(Assets.Code.Gameplay.Structures.StructureSystem ss, int own, Vector3 home)
        {
            Vector3 best = Vector3.zero; float bestD = float.MaxValue;
            for (int s = 1; s <= 8; s++)
            {
                if (s == own) continue;
                var eh = new Il2CppSystem.Collections.Generic.List<int>();
                try { ss.GetHqEntitiesOfBattleSlot((KingArt.BattleLib.Factions.BattleSlotId)s, eh); } catch { continue; }
                for (int j = 0; j < eh.Count; j++)
                {
                    if (!ss._entityIdToStructureId.TryGetValue(eh[j], out var esid)) continue;
                    var p = Vectrics.Vector2DUtil.ToVector3(ss.GetStructurePosition(esid), 0f);
                    float d = (p - home).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = p; }
                }
            }
            return bestD == float.MaxValue ? 0f : Mathf.Atan2(best.z - home.z, best.x - home.x);
        }
        static readonly Dictionary<int, List<int>> OptionsOf = new Dictionary<int, List<int>>();
        static IntPtr _battle; static float _scan;
        static readonly string[] BuildOrder = {
            "bdg_cha_temple_s1", "bdg_cha_armoury_s1", "bdg_dae_hq_s1", "bdg_cha_turret_bolter_s1", "bdg_cha_sacrificial_circle_s1",
            "bdg_cha_machine_pit_s1", "bdg_dae_sacrificial_circle_s1", "bdg_dae_gift_circle_s1", "bdg_dae_turret_s1",
            "bdg_cha_greater_sacrificial_circle_s1", "bdg_cha_warpforge_s1", "bdg_dae_daemon_pit_s1", "bdg_dae_warp_portal_s1",
            "bdg_cha_warpgate_s1", "bdg_dae_doom_gateway_s1", "bdg_dae_maledictum_s1", "bdg_cha_shrine_khorne_s1",
            "bdg_cha_turret_bolter_s1", "bdg_dae_turret_s1" };
        internal static void Tick()
        {
            if (!Enabled) return;
            try
            {
                var b = KingArt.BattleLib.Battle.Instance;
                if (b == null) { if (Slots.Count > 0) { Slots.Clear(); OptionsOf.Clear(); } return; }
                if (b.Pointer != _battle) { _battle = b.Pointer; Slots.Clear(); OptionsOf.Clear(); _scan = 0f; _scanLogs = 0; }
                float now = Time.time;
                if (now >= _scan) { _scan = now + 10f; Discover(); }
                foreach (var st in Slots.Values) Drive(b, st, now);
            }
            catch (Exception e) { if (_errors++ < 5) Plugin.L.LogWarning("uaport: pack AI tick failed: " + e.Message); }
        }
        static int _errors;
        static void Discover()
        {
            var b = KingArt.BattleLib.Battle.Instance;
            var bps = b?._battleParticipantSystem;
            if (bps == null) return;
            int local = (int)bps.LocalBattleSlotId;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                if (Slots.ContainsKey(s)) continue;
                bool valid = false, ai = false; int fac = -1; string diff = "?";
                try
                {
                    valid = bps.IsBattleSlotIdValid(sl);
                    if (valid) { ai = bps.HasAIOperator(sl); fac = (int)bps.GetFaction(sl); if (bps.TryGetBattleSlotAiDifficulty(sl, out var d)) diff = d.ToString(); }
                }
                catch (Exception e) { if (_errors++ < 5) Plugin.L.LogWarning($"uaport: pack AI scan slot {s}: {e.Message}"); }
                if (valid && _scanLogs++ < 8) Plugin.L.LogInfo($"uaport: pack AI scan: slot {s} faction {fac} ai {ai} difficulty {diff} (local slot {local})");
                if (!valid || !ai || s == local || fac != ChaosPaint.ChaosFaction) continue;
                float mult = diff.Contains("VeryEasy") ? 0.6f : diff.Contains("Easy") ? 0.8f : diff.Contains("VeryHard") || diff.Contains("Insane") ? 1.8f : diff.Contains("Hard") ? 1.3f : 1.0f;
                Slots[s] = new SlotState { Slot = s, Mult = mult };
                Plugin.L.LogInfo($"uaport: pack AI drives slot {s} (faction {fac}, difficulty {diff}); income {ReqPerMinute * mult:0}R {PowerPerMinute * mult:0}P per minute, waves every {WaveEvery}s from {WaveMin} units");
            }
        }
        static int _scanLogs;
        static bool IsTier(string id) => id != null && (id.Contains("hq_addon") || id.StartsWith("res_cha_hq_") || id.Contains("_tier")
                                                        || id == "res_cha_projectiles" || id == "res_cha_sorcerer_research_2" || id == "res_cha_apocalypse_research");
        static bool CentreLegal(KingArt.BattleLib.Navigation.NavigationSystem nav, Vector3 c)
        {
            try { return nav.IsLegalPosition(Vectrics.Vector2DUtil.ToVector2D(c), KingArt.BattleLib.Navigation.NavMeshType.Ground); }
            catch { return true; }
        }
        static bool FootprintClear(KingArt.BattleLib.Navigation.NavigationSystem nav, Vector3 c, float r)
        {
            if (!Ground.Flat(nav, c, r, 1.5f)) return false;
            var g = KingArt.BattleLib.Navigation.NavMeshType.Ground;
            try
            {
                if (!nav.IsLegalPosition(Vectrics.Vector2DUtil.ToVector2D(c), g)) return false;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * Mathf.PI / 4f;
                    if (!nav.IsLegalPosition(Vectrics.Vector2DUtil.ToVector2D(new Vector3(c.x + r * Mathf.Cos(a), 0f, c.z + r * Mathf.Sin(a))), g)) return false;
                }
                return true;
            }
            catch { return true; }
        }
        static void Drive(KingArt.BattleLib.Battle b, SlotState st, float now)
        {
            var game = KingArt.GameCore.ServiceLocator.GetService<KingArt.GameLib.Game>();
            var slot = (KingArt.BattleLib.Factions.BattleSlotId)st.Slot;
            var rs = b._resourceSystem;
            var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>();
            if (game == null || rs == null || ss == null) return;
            if (now >= st.NextIncome)
            {
                st.NextIncome = now + 5f;
                var req = KingArt.BattleLib.Resources.ResourceType.Requisition; var pow = KingArt.BattleLib.Resources.ResourceType.Power;
                var why = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
                rs.SetResource(slot, req, why, rs.GetResource(slot, req) + ReqPerMinute * st.Mult / 12f);
                rs.SetResource(slot, pow, why, rs.GetResource(slot, pow) + PowerPerMinute * st.Mult / 12f);
                if (!st.PopRaised)
                {
                    st.PopRaised = true;
                    try { rs.AddResourceLimit(slot, KingArt.BattleLib.Resources.ResourceType.Population, why, PopLimitBoost, false, 0); } catch (Exception e) { Plugin.L.LogWarning("uaport: pack AI population limit: " + e.Message); }
                }
            }
            var mine = new Il2CppSystem.Collections.Generic.List<int>();
            ss.GetBattleSlotStructuresEntityIds(slot, mine);
            var have = new HashSet<string>();
            for (int i = 0; i < mine.Count; i++) { try { if (ss._entityIdToStructureId.TryGetValue(mine[i], out var sid)) have.Add(ss.GetIdentifier(sid)); } catch { } }
            var hqs = new Il2CppSystem.Collections.Generic.List<int>();
            ss.GetHqEntitiesOfBattleSlot(slot, hqs);
            if (hqs.Count == 0) return;
            if (!ss._entityIdToStructureId.TryGetValue(hqs[0], out var hqSid)) return;
            var home = Vectrics.Vector2DUtil.ToVector3(ss.GetStructurePosition(hqSid), 0f);
            if (now >= st.NextStatus)
            {
                st.NextStatus = now + 120f;
                var ucount = new Il2CppSystem.Collections.Generic.List<int>();
                b._unitSystem?.GetBattleSlotUnitsEntityIds(slot, ucount);
                Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot} status: {mine.Count} structures [{string.Join(", ", have.Select(h => h.Replace("bdg_", "").Replace("_s1", "")))}], {ucount.Count} units, " +
                                 $"{rs.GetResource(slot, KingArt.BattleLib.Resources.ResourceType.Requisition):0}R {rs.GetResource(slot, KingArt.BattleLib.Resources.ResourceType.Power):0}P; caps {Caps.Status(b, slot)}" + (Relic.Enabled ? $"; {Relic.Status(b, slot)}" : ""));
            }
            if (st.PendingId != null && now - st.PendingAt >= 4f)
            {
                if (mine.Count > st.PendingCount)
                    Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot}: {st.PendingId} is going up at {st.PendingPos.x:0},{st.PendingPos.z:0}");
                else
                {
                    st.BadSpots.Add(st.PendingPos);
                    if (st.PendingRepeat) st.Ordered.Remove(st.PendingKey); else st.Ordered[st.PendingKey] = now - 75f;
                    st.NextBuild = now;
                    Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot}: the game refused {st.PendingId} at {st.PendingPos.x:0},{st.PendingPos.z:0} - trying the next spot");
                }
                st.PendingId = null;
            }
            if (st.PendingId == null && now >= st.NextBuild)
            {
                st.NextBuild = now + 20f;
                var cs = b._constructionSystem;
                for (int k = 0; k < BuildOrder.Length; k++)
                {
                    string id = BuildOrder[k];
                    bool repeat = Array.IndexOf(BuildOrder, id) != k;
                    if (!repeat && have.Contains(id)) continue;
                    string key = id + "#" + k;
                    if (st.Ordered.TryGetValue(key, out var t0) && now - t0 < 75f) break;
                    if (repeat && st.Ordered.ContainsKey(key)) continue;
                    st.Tries.TryGetValue(key, out var tries);
                    if (tries >= 8 && st.Ordered.TryGetValue(key, out var tl) && now - tl < 180f) continue;
                    if (tries >= 8) tries = 0;
                    if (cs == null || !cs.TryGetConstructionOptionId("con_modkit_" + ChaosPaint.ChaosFaction + "_" + id, slot, out var oid)) continue;
                    float needR = 0f, needP = 0f;
                    try
                    {
                        if (cs.TryGetConstructionOption(slot, oid, out var com) && com != null && com.BuildCost != null)
                            foreach (var c in com.BuildCost)
                            {
                                if (c.TypeOfResource == KingArt.BattleLib.Resources.ResourceType.Requisition) needR += c.Amount;
                                else if (c.TypeOfResource == KingArt.BattleLib.Resources.ResourceType.Power) needP += c.Amount;
                            }
                    }
                    catch { }
                    float haveR = rs.GetResource(slot, KingArt.BattleLib.Resources.ResourceType.Requisition), haveP = rs.GetResource(slot, KingArt.BattleLib.Resources.ResourceType.Power);
                    if (haveR < needR || haveP < needP)
                    {
                        if (st.SavingFor != id) { st.SavingFor = id; st.SavingSince = now; Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot}: saving for {id} (needs {needR:0}R {needP:0}P, has {haveR:0}R {haveP:0}P)"); }
                        break;
                    }
                    st.SavingFor = null;
                    st.Tries[key] = tries + 1;
                    var nav = b._navigationSystem;
                    Vector3 pos = home; bool found = false;
                    float foot = id.Contains("turret") ? 5f : (id.Contains("armoury") || id.Contains("gift_circle")) ? 8f : id.Contains("warpgate") ? 14f : 10f;
                    var built = new List<Vector3>();
                    for (int i = 0; i < mine.Count; i++) { try { if (ss._entityIdToStructureId.TryGetValue(mine[i], out var bsid)) built.Add(Vectrics.Vector2DUtil.ToVector3(ss.GetStructurePosition(bsid), 0f)); } catch { } }
                    float face = TowardEnemy(ss, st.Slot, home);
                    int passUsed = -1;
                    for (int pass = 0; pass < 3 && !found; pass++)
                    {
                        float fr = pass == 0 ? foot : pass == 1 ? Mathf.Min(foot, 6f) : 0f;
                        float gap = pass == 0 ? foot + 14f : pass == 1 ? foot + 8f : 14f;
                        for (int c = 0; c < 224 && !found; c++)
                        {
                            int ring = c / 16, jj = c % 16;
                            float off = ((jj + 1) / 2) * 0.3927f * (jj % 2 == 1 ? 1f : -1f);
                            float ang = face + off + 0.13f * ring, rad = 30f + 9f * ring;
                            pos = new Vector3(home.x + rad * Mathf.Cos(ang), 0f, home.z + rad * Mathf.Sin(ang));
                            var p0 = pos;
                            if (st.BadSpots.Any(q => (q - p0).sqrMagnitude < 49f)) continue;
                            if (built.Any(q => (q - p0).sqrMagnitude < gap * gap)) continue;
                            found = nav == null || (fr > 0f ? FootprintClear(nav, pos, fr) : CentreLegal(nav, pos));
                        }
                        if (found) passUsed = pass;
                    }
                    if (found && passUsed > 0) Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot}: {id} - no full-footprint spot left, trying a looser one (pass {passUsed + 1} of 3)");
                    if (!found) { Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot}: no clear ground for {id} around its HQ this round - next building"); continue; }
                    Construct(b, game, slot, oid, pos);
                    st.Ordered[key] = now;
                    st.PendingId = id; st.PendingKey = key; st.PendingAt = now; st.PendingCount = mine.Count; st.PendingRepeat = repeat; st.PendingPos = pos;
                    Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot}: building {id} (try {tries + 1}; {have.Count} structures so far; requisition {rs.GetResource(slot, KingArt.BattleLib.Resources.ResourceType.Requisition):0})");
                    break;
                }
            }
            if (now >= st.NextResearch && (st.SavingFor == null || st.SavingFor.StartsWith("res_")))
            {
                st.NextResearch = now + 30f;
                var rsys = b._researchSystem;
                for (int i = 0; rsys != null && i < mine.Count; i++)
                {
                    int ent = mine[i];
                    try
                    {
                        if (rsys.IsResearching(ent)) continue;
                        var list = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Research.ResearchOptionModel>();
                        rsys.GetAvailableResearchOptions(ent, list);
                        var cands = new List<KingArt.BattleLib.Research.ResearchOptionModel>();
                        for (int j = 0; j < list.Count; j++) if (list[j] != null) cands.Add(list[j]);
                        cands.Sort((x, y) => (IsTier(y.Identifier) ? 1 : 0).CompareTo(IsTier(x.Identifier) ? 1 : 0));
                        foreach (var m in cands)
                        {
                            if (m.Status.ToString() != "Visible") continue;
                            if (rsys.IsResearched(slot, m.Identifier) || rsys.IsResearching(slot, m.Identifier)) continue;
                            string dep = m.DependsOnResearch;
                            if (!string.IsNullOrEmpty(dep) && !rsys.IsResearched(slot, dep)) continue;
                            if (ResearchTuner.Exclusive.TryGetValue(m.Identifier, out var rivals))
                            {
                                bool taken = false;
                                foreach (var o in rivals) if (rsys.IsResearched(slot, o) || rsys.IsResearching(slot, o)) taken = true;
                                if (taken) continue;
                            }
                            bool afford = true;
                            var bc = m.BuildCost;
                            for (int c = 0; bc != null && c < bc.Length; c++) if (rs.GetResource(slot, bc[c].TypeOfResource) < bc[c].Amount) afford = false;
                            if (!afford && IsTier(m.Identifier))
                            {
                                if (st.SavingFor != m.Identifier)
                                {
                                    st.SavingFor = m.Identifier; st.SavingSince = now;
                                    string need = "";
                                    for (int c = 0; bc != null && c < bc.Length; c++) need += $"{bc[c].Amount:0}{(bc[c].TypeOfResource == KingArt.BattleLib.Resources.ResourceType.Requisition ? "R" : bc[c].TypeOfResource == KingArt.BattleLib.Resources.ResourceType.Power ? "P" : "?")} ";
                                    Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot}: saving for tier research {m.Identifier} (needs {need.Trim()})");
                                }
                                break;
                            }
                            if (!afford) continue;
                            if (st.SavingFor == m.Identifier) st.SavingFor = null;
                            Research(b, game, ent, slot, m.ModelId);
                            Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot}: researching {m.Identifier}");
                            break;
                        }
                    }
                    catch (Exception e) { if (_errors++ < 5) Plugin.L.LogWarning("uaport: pack AI research: " + e.Message); }
                }
            }
            if (now >= st.NextTrain && !(st.SavingFor != null && now - st.SavingSince < 120f))
            {
                st.NextTrain = now + 12f;
                var ps = b._productionSystem;
                for (int i = 0; ps != null && i < mine.Count; i++)
                {
                    int ent = mine[i];
                    if (!ps.IsProductionProvider(ent, out var pid)) continue;
                    var prod = ps.GetProductionProvider(pid);
                    if (prod == null || prod.AvailableProductionSlots <= 0) continue;
                    if (!OptionsOf.TryGetValue((int)pid, out var opts))
                    {
                        opts = new List<int>();
                        for (int o = 0; o < 8192; o++)
                        {
                            KingArt.BattleLib.Production.ProductionOptionModel m;
                            try { if (ps.TryGetActiveProductionOption((KingArt.BattleLib.Production.ProductionOptionId)o, out m) && m != null && m.ProductionProviderId == pid) opts.Add(o); } catch { }
                        }
                        OptionsOf[(int)pid] = opts;
                    }
                    if (opts.Count == 0) continue;
                    st.Rotation.TryGetValue(ent, out var r);
                    int pick = -1;
                    for (int j = 0; j < opts.Count && pick < 0; j++)
                    {
                        int o = opts[(r + j) % opts.Count];
                        string oi = "";
                        try { if (ps.TryGetActiveProductionOption((KingArt.BattleLib.Production.ProductionOptionId)o, out var om) && om != null) oi = om.Identifier ?? ""; } catch { }
                        if (Spells.AiWants(b, slot, oi) && Caps.Allows(b, slot, oi, true, out _) && Relic.Allows(b, slot, oi, true, out _)) pick = (r + j) % opts.Count;
                    }
                    if (pick < 0) continue;
                    st.Rotation[ent] = pick + 1;
                    Produce(b, game, ent, slot, (KingArt.BattleLib.Production.ProductionOptionId)opts[pick]);
                }
                var fresh = new List<string>();
                foreach (var u in Spells.UnitsOf(b, slot)) if (u.ident.Length > 0 && st.Seen.Add(u.ident)) fresh.Add(u.ident.Replace("unit_", ""));
                if (fresh.Count > 0) Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot} fielded new kinds ({st.Seen.Count} so far): {string.Join(", ", fresh)}");
            }
            if (now >= st.NextWave)
            {
                st.NextWave = now + WaveEvery;
                var units = new Il2CppSystem.Collections.Generic.List<int>();
                b._unitSystem?.GetBattleSlotUnitsEntityIds(slot, units);
                if (units.Count < WaveMin) return;
                Vector3 best = Vector3.zero; float bestD = float.MaxValue;
                for (int s = 1; s <= 8; s++)
                {
                    if (s == st.Slot) continue;
                    var eh = new Il2CppSystem.Collections.Generic.List<int>();
                    ss.GetHqEntitiesOfBattleSlot((KingArt.BattleLib.Factions.BattleSlotId)s, eh);
                    for (int j = 0; j < eh.Count; j++)
                    {
                        if (!ss._entityIdToStructureId.TryGetValue(eh[j], out var esid)) continue;
                        var p = Vectrics.Vector2DUtil.ToVector3(ss.GetStructurePosition(esid), 0f);
                        float d = (p - home).sqrMagnitude;
                        if (d < bestD) { bestD = d; best = p; }
                    }
                }
                if (bestD == float.MaxValue) return;
                var bsys = b._behaviourSystem; int accepted = 0;
                var target = Vectrics.Vector2DUtil.ToVector2D(best);
                for (int u = 0; bsys != null && u < units.Count; u++) { try { if (bsys.OrderAttackMoveTo(units[u], target).DidAcceptOrder) accepted++; } catch { } }
                Plugin.L.LogInfo($"uaport: pack AI slot {st.Slot}: attack wave of {units.Count} units ({accepted} took the order) toward the enemy HQ at {best.x:0},{best.z:0}");
            }
        }
    }
    internal static class ResearchTuner
    {
        internal static bool Enabled = true;
        internal static float TimeScale = 0.822f;
        internal static readonly Dictionary<string, (float r, float p, int s)> Costs = new Dictionary<string, (float, float, int)>();
        internal static readonly Dictionary<string, string[]> Exclusive = new Dictionary<string, string[]>();
        internal static readonly Dictionary<string, string[]> UnitRequires = new Dictionary<string, string[]>();
        internal static readonly Dictionary<string, string[]> ResearchRequires = new Dictionary<string, string[]>();
        static IntPtr _battle; static float _next;
        static readonly HashSet<int> Done = new HashSet<int>();
        static readonly Dictionary<int, Dictionary<string, float>> Claims = new Dictionary<int, Dictionary<string, float>>();
        static readonly HashSet<string> Said = new HashSet<string>();
        internal static void Load(string path)
        {
            try
            {
                if (!File.Exists(path)) { Plugin.L.LogInfo("uaport: research prices: no " + path); return; }
                using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path)))
                {
                    var root = doc.RootElement;
                    if (root.TryGetProperty("research", out var res))
                        foreach (var kv in res.EnumerateObject())
                            Costs[kv.Name] = (kv.Value.GetProperty("requisition").GetSingle(), kv.Value.GetProperty("power").GetSingle(), kv.Value.GetProperty("seconds").GetInt32());
                    if (root.TryGetProperty("exclusive", out var ex))
                        foreach (var kv in ex.EnumerateObject()) Exclusive[kv.Name] = kv.Value.EnumerateArray().Select(x => x.GetString()).ToArray();
                    if (root.TryGetProperty("unit_requires", out var ur))
                        foreach (var kv in ur.EnumerateObject()) UnitRequires[kv.Name] = kv.Value.EnumerateArray().Select(x => x.GetString()).ToArray();
                    Spells.Load(root);
                    Auras.Load(root);
                    Worship.Load(root);
                    BuildGate.Load(root); Income.Load(root); Mines.Load(root);
                    Caps.Load(root);
                    Relic.Load(root);
                    SquadShape.Load(root);
                    LeaderGate.Load(root);
                    Grenades.Load(root); WeaponSwap.Load(root);
                    StripAbilities.Load(root);
                    ExtraBones.Load(root);
                    BalanceComp.Load(root);
                    WeaponFxSwap.Load(root);
                    AbilityFx.Load(root);
                    DeathFx.Load(root);
                    ResearchDamage.Load(root);
                    DamageParity.Load(root);
                    DamageTaken.Load(root);
                    BuffAuras.Load(root);
                    AbilityGate.Load(root);
                    if (root.TryGetProperty("research_requires", out var rrq))
                        foreach (var kv in rrq.EnumerateObject()) ResearchRequires[kv.Name] = kv.Value.EnumerateArray().Select(x => x.GetString()).ToArray();
                    CommanderRules.Load(root);
                    ResearchStructures.Load(root);
                    StripUpgrades.Load(root);
                    StatsRoute.Load(root);
                    WeaponOptions.Load(root);
                    ResearchDamage.LoadStructures(root);
                    WingFlap.Load(root);
                    ClawSnap.Load(root);
                    TailWave.Load(root);
                    ResearchFx.Load(root);
                }
                Plugin.L.LogInfo($"uaport: research prices: {Costs.Count} UA research prices, {Exclusive.Count} pick-one Marks, {UnitRequires.Count} units with extra requirements");
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: research prices failed to load: " + e.Message); }
        }
        static bool IsChaos(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl)
        {
            var bps = b?._battleParticipantSystem;
            try { return bps != null && bps.IsBattleSlotIdValid(sl) && (int)bps.GetFaction(sl) == ChaosPaint.ChaosFaction; } catch { return false; }
        }
        static string Describe(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<KingArt.BattleLib.Resources.ResourceCost> a)
        {
            if (a == null) return "none";
            var parts = new List<string>();
            for (int i = 0; i < a.Length; i++) parts.Add($"{a[i].Amount:0}{a[i].TypeOfResource.ToString().Substring(0, 1)}");
            return string.Join(" ", parts);
        }
        static string SetCost(KingArt.BattleLib.Data.ResearchSimulationData d, float r, float p)
        {
            var req = KingArt.BattleLib.Resources.ResourceType.Requisition; var pow = KingArt.BattleLib.Resources.ResourceType.Power;
            var arr = d.Cost; bool hasR = false, hasP = false;
            if (arr != null)
                for (int i = 0; i < arr.Length; i++)
                {
                    var c = arr[i];
                    if (c.TypeOfResource == req) { c.Amount = r; arr[i] = c; hasR = true; }
                    else if (c.TypeOfResource == pow) { c.Amount = p; arr[i] = c; hasP = true; }
                }
            if (hasR && hasP) return "in place";
            var n = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<KingArt.BattleLib.Resources.ResourceCost>(2);
            var a0 = n[0]; a0.TypeOfResource = req; a0.Amount = r; n[0] = a0;
            var a1 = n[1]; a1.TypeOfResource = pow; a1.Amount = p; n[1] = a1;
            d.Cost = n;
            return "new array";
        }
        internal static float TestFast = 1f;
        static void ReadTestFast()
        {
            TestFast = 1f;
            try
            {
                var f = Path.Combine(BepInEx.Paths.BepInExRootPath, "testrig", "fast.flag");
                if (File.Exists(f) && float.TryParse(File.ReadAllText(f).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0.01f && v < 1f)
                {
                    TestFast = v;
                    Plugin.L.LogWarning($"uaport: TEST SPEED: research times x{v:0.00} for this battle (testrig fast.flag)");
                }
            }
            catch { }
        }
        internal static void Tick()
        {
            if (!Enabled || Costs.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b == null) { Done.Clear(); return; }
            if (b.Pointer != _battle) { _battle = b.Pointer; Done.Clear(); Claims.Clear(); _next = Time.time + 3f; ReadTestFast(); }
            if (Time.time < _next) return;
            _next = Time.time + 5f;
            var rsys = b._researchSystem;
            if (rsys == null) return;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                if (Done.Contains(s) || !IsChaos(b, sl)) continue;
                int set = 0, missing = 0; string how = null, sample = null;
                foreach (var kv in Costs)
                {
                    KingArt.BattleLib.Research.ResearchOptionModel m = null;
                    try { m = rsys.GetResearchOption(sl, rsys.GetResearchOptionId(sl, kv.Key)); } catch { }
                    if (m == null || m.Identifier != kv.Key || m.Data == null) { missing++; continue; }
                    try
                    {
                        how = SetCost(m.Data, kv.Value.r, kv.Value.p);
                        if (kv.Value.s >= 0)
                        {
                            int dur = Math.Max(TestFast < 1f ? 3 : 5, (int)Math.Round(kv.Value.s * TimeScale * TestFast));
                            m.Data._duration = dur; m.Duration = dur;
                        }
                        set++;
                        if (sample == null) sample = $"{kv.Key} now costs {Describe(m.BuildCost)}, {m.Duration}s";
                    }
                    catch (Exception e) { if (Said.Add("set " + e.Message)) Plugin.L.LogWarning($"uaport: research prices: {kv.Key}: {e.Message}"); }
                }
                Done.Add(s);
                Plugin.L.LogInfo($"uaport: research prices slot {s}: {set} UA prices/times written ({how}), {missing} not found; e.g. {sample}");
            }
        }
        internal static bool BeforeStartResearch(KingArt.BattleLib.Research.Commands.StartResearchCommand command)
        {
            try
            {
                if (!Enabled || (Exclusive.Count == 0 && ResearchRequires.Count == 0 && CommanderRules.HolderRequires.Count == 0 && ResearchStructures.Need.Count == 0) || command == null) return true;
                var b = KingArt.BattleLib.Battle.Instance; var rsys = b?._researchSystem;
                var sl = command.BattleSlotId;
                if (rsys == null || !IsChaos(b, sl)) return true;
                var m = rsys.GetResearchOption(sl, command.ResearchOptionId);
                if (m == null) return true;
                if (ResearchRequires.TryGetValue(m.Identifier ?? "", out var need))
                    foreach (var r in need)
                        if (!rsys.IsResearched(sl, r))
                        {
                            if (Said.Add((int)sl + "|rr|" + m.Identifier + "|" + r)) Plugin.L.LogInfo($"uaport: research: slot {(int)sl} cannot start {m.Identifier} yet - UA also needs {r}");
                            return false;
                        }
                string lack = ResearchStructures.Missing(b, sl, m.Identifier);
                if (lack != null)
                {
                    if (Said.Add((int)sl + "|bld|" + m.Identifier)) Plugin.L.LogInfo($"uaport: research: slot {(int)sl} cannot start {m.Identifier} yet - UA also needs a finished {lack}");
                    return false;
                }
                string miss = CommanderRules.HolderMissing(b, sl, m.Identifier);
                if (miss != null)
                {
                    if (Said.Add((int)sl + "|hold|" + m.Identifier)) Plugin.L.LogInfo($"uaport: research: slot {(int)sl} cannot start {m.Identifier} - UA buys it on a living {miss}");
                    return false;
                }
                if (!Exclusive.TryGetValue(m.Identifier ?? "", out var others)) return true;
                if (!Claims.TryGetValue((int)sl, out var cl)) Claims[(int)sl] = cl = new Dictionary<string, float>();
                foreach (var o in others)
                {
                    bool busy = rsys.IsResearched(sl, o) || rsys.IsResearching(sl, o);
                    if (busy || (cl.TryGetValue(o, out var t) && Time.time - t < 15f))
                    {
                        Plugin.L.LogInfo($"uaport: research: slot {(int)sl} cannot start {m.Identifier} - {o} is already chosen (UA: {((m.Identifier ?? "").Contains("mark") ? "one Mark of Chaos per army" : "pick one of these")})");
                        return false;
                    }
                }
                cl[m.Identifier] = Time.time;
            }
            catch (Exception e) { if (Said.Add("res " + e.Message)) Plugin.L.LogWarning("uaport: research check failed: " + e.Message); }
            return true;
        }
        internal static bool BeforeStartProduction(KingArt.BattleLib.Control.Commands.StartProductionCommand command)
        {
            try
            {
                if (!Enabled || command == null) return true;
                var b = KingArt.BattleLib.Battle.Instance; var rsys = b?._researchSystem; var ps = b?._productionSystem;
                var sl = command.BattleSlotId;
                if (rsys == null || ps == null || !IsChaos(b, sl)) return true;
                if (!ps.TryGetActiveProductionOption(command.ProductionOptionId, out var m) || m == null) return true;
                string ident = m.Identifier ?? "";
                foreach (var kv in UnitRequires)
                {
                    if (!Spells.Matches(ident, kv.Key)) continue;
                    foreach (var rid in kv.Value)
                        if (!rsys.IsResearched(sl, rid))
                        {
                            if (Said.Add(kv.Key + "|" + rid)) Plugin.L.LogInfo($"uaport: production: slot {(int)sl} cannot train {kv.Key} yet - UA also needs {rid}");
                            return false;
                        }
                    break;
                }
                string gone = CommanderRules.RetiredBy(rsys, sl, ident);
                if (gone != null) { if (Said.Add((int)sl + "|after|" + ident)) Plugin.L.LogInfo($"uaport: production: slot {(int)sl} cannot train {ident} - UA retires it after {gone}"); return false; }
                if (Caps.Enabled && !Caps.Allows(b, sl, ident, false, out _)) return false;
                if (Relic.Enabled && !Relic.Allows(b, sl, ident, false, out _)) return false;
                if (!Spells.CanStart(b, sl, ident)) return false;
                Relic.Commit(b, sl, ident);
            }
            catch (Exception e) { if (Said.Add("prod " + e.Message)) Plugin.L.LogWarning("uaport: production check failed: " + e.Message); }
            return true;
        }
        internal static bool MayStart(KingArt.BattleLib.Factions.BattleSlotId sl, KingArt.BattleLib.Production.ProductionOptionId opt)
        {
            try
            {
                if (!Enabled) return true;
                var b = KingArt.BattleLib.Battle.Instance; var rsys = b?._researchSystem; var ps = b?._productionSystem;
                if (rsys == null || ps == null || !IsChaos(b, sl)) return true;
                if (!ps.TryGetActiveProductionOption(opt, out var m) || m == null) return true;
                string ident = m.Identifier ?? "";
                foreach (var kv in UnitRequires)
                {
                    if (!Spells.Matches(ident, kv.Key)) continue;
                    foreach (var rid in kv.Value) if (!rsys.IsResearched(sl, rid)) return false;
                    break;
                }
                if (CommanderRules.RetiredBy(rsys, sl, ident) != null) return false;
                if (Caps.Enabled && !Caps.Allows(b, sl, ident, true, out _)) return false;
                if (Relic.Enabled && !Relic.Allows(b, sl, ident, true, out _)) return false;
                if (!Spells.CanStart(b, sl, ident)) return false;
                Relic.Commit(b, sl, ident);
            }
            catch (Exception e) { if (Said.Add("prod2 " + e.Message)) Plugin.L.LogWarning("uaport: production check (battle request) failed: " + e.Message); }
            return true;
        }
    }
    internal static class StockExtras
    {
        static float _next;
        static readonly HashSet<string> Said = new HashSet<string>();
        static readonly HashSet<int> Done = new HashSet<int>();
        internal static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            try
            {
                foreach (var smr in UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>())
                {
                    if (smr == null) continue;
                    string n = smr.name;
                    if (!n.StartsWith("ModKit infantry unit_dae_") && !n.StartsWith("ModKit infantry unit_cha_")) continue;
                    var root = smr.transform.root;
                    if (root == null) continue;
                    int key = root.GetInstanceID();
                    if (Done.Contains(key)) continue;
                    int off = 0;
                    foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r == null || r.name.StartsWith("ModKit infantry")) continue;
                        if (r.name == "main" || r.name.StartsWith("main_")) continue;
                        if (r.TryCast<SkinnedMeshRenderer>() == null && r.TryCast<MeshRenderer>() == null) continue;
                        if (r.enabled) { r.enabled = false; off++; if (Said.Add("x:" + r.name)) Plugin.L.LogInfo("uaport: stock extras: hiding '" + r.name + "'"); }
                    }
                    Done.Add(key);
                    if (off > 0 && Said.Add("u:" + n + "|" + root.name.Split('(')[0]))
                        Plugin.L.LogInfo($"uaport: stock extras: {off} stock renderer(s) hidden under {n.Replace("ModKit infantry ", "")} ({root.name.Split('(')[0]})");
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: stock extras failed: " + e.Message); _next = Time.unscaledTime + 10f; }
        }
    }
    internal static class SizeVariety
    {
        sealed class Kind { public float Min, Max, Base; public string Measure; public bool Grow = true; }
        static readonly Dictionary<string, Kind> Kinds = new Dictionary<string, Kind> {
            { "unit_cha_heldrake", new Kind { Min = 18f, Max = 35f, Base = 16.2f, Measure = "wingspan" } },
            { "unit_cha_brass_scorpion", new Kind { Min = 7f, Max = 18f, Base = 6.0f, Measure = "length" } },
            { "unit_dae_greater_brass_scorpion", new Kind { Min = 12f, Max = 18f, Base = 6.0f, Measure = "length" } },
            { "unit_dae_hell_spawn", new Kind { Min = 9.0f, Max = 9.0f, Base = 2.893f, Measure = "height", Grow = false } },
            { "unit_dae_warp_spawn", new Kind { Min = 6.22f, Max = 7.07f, Base = 2.893f, Measure = "height", Grow = false } },
        };
        const float GrowCap = 1.25f;
        internal static bool Enabled = true;
        sealed class St { public Kind K; public string Id; public int Member; public float Spawn, Target, Current; public int Level = -1; public Transform Bone; }
        static readonly Dictionary<int, St> Sized = new Dictionary<int, St>();
        static readonly HashSet<int> Skip = new HashSet<int>();
        static float _next;
        static bool _saidErr;
        internal static void AfterFrame(Assets.Code.Gameplay.Puppet.RunAndGunVisualPuppet __instance)
        {
            try
            {
                int uid = __instance.UnitEntityId;
                TailWave.Note(uid, __instance._model?.transform);
                ClawSnap.Note(uid, __instance._model?.transform);
                if (Skip.Contains(uid)) return;
                var st = Find(uid, __instance.EntityId); if (st == null) return;
                Scale(st, __instance._model?.transform);
            }
            catch (Exception e) { if (!_saidErr) { _saidErr = true; Plugin.L.LogWarning("uaport: size: hook error: " + e.Message); } }
        }
        internal static void AfterVehicleFrame(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet __instance)
        {
            try
            {
                int uid = __instance.UnitEntityId;
                RiftPortal.Frame(uid, __instance.Model?.transform);
                WingFlap.Note(uid, __instance.Model?.transform);
                HoverTrailOff.Note(uid, __instance.Model?.transform);
                ClawSnap.Note(uid, __instance.Model?.transform);
                TailWave.Note(uid, __instance.Model?.transform);
                if (Skip.Contains(uid)) return;
                var st = Find(uid, __instance.EntityId); if (st == null) return;
                Scale(st, __instance.Model?.transform);
            }
            catch (Exception e) { if (!_saidErr) { _saidErr = true; Plugin.L.LogWarning("uaport: size: vehicle hook error: " + e.Message); } }
        }
        static St Find(int uid, int member)
        {
            if (Sized.TryGetValue(uid, out var st)) return st;
            if (!Enabled) { Skip.Add(uid); return null; }
            var us = KingArt.BattleLib.Battle.Instance?._unitSystem;
            KingArt.BattleLib.Entities.Unit u;
            if (us == null || !us.TryGetUnit(uid, out u) || u == null) return null;
            string id = u.Identifier;
            if (id == null || !Kinds.TryGetValue(id, out var k)) { Skip.Add(uid); return null; }
            st = new St { K = k, Id = id, Member = member, Spawn = k.Min + (k.Max - k.Min) * Roll(uid) };
            st.Target = st.Current = st.Spawn;
            Sized[uid] = st;
            Plugin.L.LogInfo($"uaport: size: {id} #{uid} spawns at {st.Spawn:0.0} m {k.Measure} (range {k.Min:0.#}-{k.Max:0.#} m; " + (k.Grow ? $"veterancy grows it toward {k.Max * GrowCap:0.0} m)" : "UA size, no growth)"));
            return st;
        }
        static void Scale(St st, Transform tr)
        {
            if (tr == null || st.Bone != null) return;
            foreach (var t in tr.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name == "root_JNT") { st.Bone = t; break; }
            if (st.Bone == null) Plugin.L.LogWarning($"uaport: size: no root_JNT under '{tr.name}' for {st.Id}");
        }
        internal static void Late()
        {
            if (!Enabled) return;
            foreach (var st in Sized.Values)
            {
                if (st.Bone == null) continue;
                float sc = st.Current / st.K.Base;
                try { st.Bone.localScale = new Vector3(sc, sc, sc); } catch { st.Bone = null; }
            }
        }
        static float Roll(int id) { unchecked { uint h = (uint)id * 2654435761u; h ^= h >> 16; h *= 2246822519u; h ^= h >> 13; return (h & 0xFFFFFF) / (float)0x1000000; } }
        internal static void Tick()
        {
            if (!Enabled || Sized.Count == 0) return;
            float dt = Time.deltaTime;
            foreach (var st in Sized.Values)
                if (st.Current != st.Target) st.Current = Mathf.MoveTowards(st.Current, st.Target, 4f * dt);
            if (Time.time < _next) return;
            _next = Time.time + 1f;
            try
            {
                var vs = KingArt.BattleLib.Battle.Instance?._veterancySystem;
                if (vs == null) return;
                foreach (var kv in Sized)
                {
                    var st = kv.Value;
                    KingArt.BattleLib.Public.Veterancy.VeterancyId vid = default;
                    if (!vs.HasVeterancy(kv.Key, out vid) && !vs.HasVeterancy(st.Member, out vid)) continue;
                    int lvl = 0, max = 0;
                    if (!vs.TryGetLevel(vid, out lvl, out max) || max <= 0 || lvl == st.Level) continue;
                    st.Level = lvl;
                    float cap = st.K.Grow ? st.K.Max * GrowCap : st.Spawn;
                    st.Target = st.Spawn + (cap - st.Spawn) * Mathf.Clamp01(lvl / (float)max);
                    Plugin.L.LogInfo($"uaport: size: {st.Id} #{kv.Key} veterancy {lvl}/{max} -> {st.Target:0.0} m {st.K.Measure}");
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: size: veterancy read failed: " + e.Message); _next = Time.time + 10f; }
        }
    }
    internal static class ResearchFx
    {
        sealed class Fx { public string Type, Pool = ""; public float Value; public string[] Units = new string[0], Structures = new string[0]; }
        static readonly Dictionary<string, List<Fx>> ByTopic = new Dictionary<string, List<Fx>>();
        static readonly HashSet<string> Applied = new HashSet<string>();
        static readonly Dictionary<int, Dictionary<string, float>> Regen = new Dictionary<int, Dictionary<string, float>>();
        static readonly Dictionary<int, List<(string[] sids, float f)>> Speed = new Dictionary<int, List<(string[], float)>>();
        static readonly HashSet<string> Scaled = new HashSet<string>();
        static IntPtr _battle; static float _next, _nextRegen; static int _heals;
        internal static bool BaseEnabled = true;
        static readonly Dictionary<string, float> BaseRegen = new Dictionary<string, float>();
        internal static void Load(System.Text.Json.JsonElement root)
        {
            BaseRegen.Clear();
            if (root.TryGetProperty("base_regen", out var brg) && brg.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var kv in brg.EnumerateObject()) { float v0 = kv.Value.GetSingle(); if (v0 > 0f && v0 < 10000f) BaseRegen[kv.Name] = v0; }
            Plugin.L.LogInfo($"uaport: base regeneration: {BaseRegen.Count} unit(s)" + (BaseEnabled ? "" : " (UABaseRegen off)"));
            if (!root.TryGetProperty("ua_effects", out var all)) return;
            foreach (var t in all.EnumerateObject())
            {
                var lst = new List<Fx>();
                foreach (var e in t.Value.EnumerateArray())
                {
                    var f = new Fx { Type = e.GetProperty("type").GetString() };
                    if (e.TryGetProperty("value", out var v)) f.Value = v.GetSingle();
                    if (e.TryGetProperty("factor", out var fa)) f.Value = fa.GetSingle();
                    if (e.TryGetProperty("units", out var us)) f.Units = us.EnumerateArray().Select(x => x.GetString()).ToArray();
                    if (e.TryGetProperty("structures", out var ss)) f.Structures = ss.EnumerateArray().Select(x => x.GetString()).ToArray();
                    if (e.TryGetProperty("pool", out var po)) f.Pool = po.GetString();
                    lst.Add(f);
                }
                ByTopic[t.Name] = lst;
            }
            Plugin.L.LogInfo($"uaport: research effects: {ByTopic.Count} topics with UA effects ModKit cannot carry (regeneration, production speed, squad/support caps, relic, squad size)");
        }
        internal static void Tick()
        {
            if (ByTopic.Count == 0 && (BaseRegen.Count == 0 || !BaseEnabled)) return;
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; Applied.Clear(); Regen.Clear(); Speed.Clear(); Scaled.Clear(); _heals = 0; }
            var bps = b._battleParticipantSystem; var rsys = b._researchSystem;
            if (bps == null || rsys == null) return;
            if (Time.time >= _next)
            {
                _next = Time.time + 2f;
                for (int s = 1; s <= 8; s++)
                {
                    var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                    try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                    if (BaseEnabled && BaseRegen.Count > 0 && Applied.Add(s + "|base_regen"))
                    {
                        if (!Regen.TryGetValue(s, out var d0)) Regen[s] = d0 = new Dictionary<string, float>();
                        foreach (var kv0 in BaseRegen) d0[kv0.Key] = (d0.TryGetValue(kv0.Key, out var o0) ? o0 : 0f) + kv0.Value;
                        Plugin.L.LogInfo($"uaport: base regeneration: slot {s}: {BaseRegen.Count} unit type(s) heal UA's base rate every second (e.g. " + string.Join(", ", BaseRegen.OrderByDescending(x => x.Value).Take(3).Select(x => x.Key.Replace("unit_", "") + " " + x.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "/s")) + ")");
                    }
                    foreach (var kv in ByTopic)
                    {
                        string key = s + "|" + kv.Key;
                        if (Applied.Contains(key)) continue;
                        bool done = false; try { done = rsys.IsResearched(sl, kv.Key); } catch { }
                        if (!done) continue;
                        Applied.Add(key);
                        foreach (var f in kv.Value)
                        {
                            if (f.Type == "regen")
                            {
                                if (!Regen.TryGetValue(s, out var d)) Regen[s] = d = new Dictionary<string, float>();
                                foreach (var u in f.Units) d[u] = (d.TryGetValue(u, out var old) ? old : 0f) + f.Value;
                            }
                            else if (f.Type == "production_speed")
                            {
                                if (!Speed.TryGetValue(s, out var l)) Speed[s] = l = new List<(string[], float)>();
                                l.Add((f.Structures, f.Value));
                            }
                            else if (f.Type.StartsWith("shape_")) SquadShape.AddEffect(s, f.Type, f.Units, f.Value, kv.Key);
                            else if (f.Type == "relic_cap" || f.Type == "relic_rate") Relic.AddEffect(s, f.Pool, f.Type, f.Value, kv.Key);
                            else if (f.Type.EndsWith("_cap")) Caps.AddEffect(s, f.Pool, f.Type, f.Value, kv.Key);
                        }
                        Plugin.L.LogInfo($"uaport: research effects: slot {s} completed {kv.Key}: " + string.Join("; ", kv.Value.Select(f => f.Type == "regen" ? $"+{f.Value:0.##} HP/s per model on {string.Join(",", f.Units.Select(x => x.Replace("unit_", "")))}" : f.Type.StartsWith("shape_") ? $"squad {f.Type.Substring(6)} {f.Value:+0;-0} on {string.Join(",", f.Units.Select(x => x.Replace("unit_", "")))}" : f.Type.EndsWith("_cap") || f.Type == "relic_rate" ? $"{f.Pool} {f.Type} +{f.Value:0.##}" : f.Type == "production_speed" ? $"production x{f.Value:0.##} at {string.Join(",", f.Structures.Select(x => x.Replace("bdg_", "")))}" : $"{f.Type} on {string.Join(",", f.Units.Select(x => x.Replace("unit_", "")))} (see the uaport: weapons / toughness / grenades / weapon swaps lines)")));
                    }
                    if (Speed.TryGetValue(s, out var sp)) ApplySpeed(b, sl, sp);
                }
            }
            if (Time.time >= _nextRegen && Regen.Count > 0)
            {
                _nextRegen = Time.time + 1f;
                var us = b._unitSystem; if (us == null) return;
                foreach (var kv in Regen)
                {
                    var ids = new Il2CppSystem.Collections.Generic.List<int>();
                    us.GetBattleSlotUnitsEntityIds((KingArt.BattleLib.Factions.BattleSlotId)kv.Key, ids);
                    for (int i = 0; i < ids.Count; i++)
                    {
                        KingArt.BattleLib.Entities.Unit u;
                        if (!us.TryGetUnit(ids[i], out u) || u == null || u.MemberCount <= 0) continue;
                        if (!kv.Value.TryGetValue(u.Identifier ?? "", out var hp) || hp <= 0f) continue;
                        try { KingArt.BattleLib.Control.Actions.HealUnitAction.HealUnit(ids[i], hp * u.MemberCount); _heals++; } catch { }
                    }
                }
            }
        }
        static void ApplySpeed(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, List<(string[] sids, float f)> sp)
        {
            var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var ps = b._productionSystem;
            if (ss == null || ps == null) return;
            var ents = new Il2CppSystem.Collections.Generic.List<int>();
            try { ss.GetBattleSlotStructuresEntityIds(sl, ents); } catch { return; }
            for (int i = 0; i < ents.Count; i++)
            {
                if (!ss._entityIdToStructureId.TryGetValue(ents[i], out var sid)) continue;
                string ident = null; try { ident = ss.GetIdentifier(sid); } catch { }
                float factor = 1f;
                foreach (var (sids, f) in sp) if (ident != null && sids.Contains(ident)) factor *= f;
                if (factor <= 1.0001f) continue;
                KingArt.BattleLib.Production.ProductionProviderId pid;
                try { if (!ps.IsProductionProvider(ents[i], out pid)) continue; } catch { continue; }
                int n = 0; string sample = null;
                for (int o = 0; o < 4096; o++)
                {
                    KingArt.BattleLib.Production.ProductionOptionModel m;
                    try { if (!ps.TryGetActiveProductionOption((KingArt.BattleLib.Production.ProductionOptionId)o, out m) || m == null) continue; } catch { continue; }
                    if (m.ProductionProviderId != pid) continue;
                    string key = (int)sl + "|" + ents[i] + "|" + o;
                    if (Scaled.Contains(key)) continue;
                    Scaled.Add(key);
                    int before = m._baseBuildTime;
                    m._baseBuildTime = Math.Max(1, (int)Math.Round(before / factor));
                    n++; if (sample == null) sample = $"{m.Identifier} {before}s -> {m._baseBuildTime}s";
                }
                if (n > 0) Plugin.L.LogInfo($"uaport: research effects: slot {(int)sl} {ident}: production x{factor:0.##} on {n} option(s), e.g. {sample}");
            }
        }
    }
    internal static class ShrineAura
    {
        internal static readonly HashSet<string> Shrines = new HashSet<string> { "bdg_cha_shrine_khorne_s1" };
        static float _next, _nextLog; static int _heals;
        internal static void Tick()
        {
            var b = KingArt.BattleLib.Battle.Instance; if (b == null) return;
            if (Time.time < _next) return;
            _next = Time.time + 1f;
            try
            {
                var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var us = b._unitSystem;
                if (ss == null || us == null) return;
                for (int s = 1; s <= 8; s++)
                {
                    var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                    var ents = new Il2CppSystem.Collections.Generic.List<int>();
                    try { ss.GetBattleSlotStructuresEntityIds(sl, ents); } catch { continue; }
                    List<Vector3> at = null;
                    for (int i = 0; i < ents.Count; i++)
                    {
                        if (!ss._entityIdToStructureId.TryGetValue(ents[i], out var sid)) continue;
                        string id = null; try { id = ss.GetIdentifier(sid); } catch { }
                        if (id == null || !Shrines.Contains(id)) continue;
                        (at ??= new List<Vector3>()).Add(Vectrics.Vector2DUtil.ToVector3(ss.GetStructurePosition(sid), 0f));
                    }
                    if (at == null) continue;
                    var ids = new Il2CppSystem.Collections.Generic.List<int>();
                    us.GetBattleSlotUnitsEntityIds(sl, ids);
                    for (int i = 0; i < ids.Count; i++)
                    {
                        KingArt.BattleLib.Entities.Unit u;
                        if (!us.TryGetUnit(ids[i], out u) || u == null || u.MemberCount <= 0) continue;
                        var p = Vectrics.Vector2DUtil.ToVector3(u.Position, 0f);
                        bool near = false;
                        foreach (var c in at) if ((c - p).sqrMagnitude <= 400f) { near = true; break; }
                        if (!near) continue;
                        string ident = u.Identifier ?? "";
                        bool commander = ident.Contains("lord") || ident.Contains("prince") || ident.Contains("sorcerer") || ident.Contains("herald");
                        KingArt.BattleLib.Control.Actions.HealUnitAction.HealUnit(ids[i], (commander ? 2f : 1f) * u.MemberCount);
                        _heals++;
                    }
                }
                if (_heals > 0 && Time.time > _nextLog) { _nextLog = Time.time + 30f; Plugin.L.LogInfo($"uaport: shrine aura: {_heals} heal ticks so far (UA taint: +1 HP/s per model, commanders +2, 20 m)"); }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: shrine aura failed: " + e.Message); _next = Time.time + 10f; }
        }
    }
    internal static class Ground
    {
        static float FloorY(float x, float z)
        {
            float h = 0f;
            try { h = Assets.Code.BattleUtil.BattlefieldUtilExtension.GetFloorHeight(Vectrics.Vector2DUtil.ToVector2D(new Vector3(x, 0f, z))); } catch { }
            try { bool hit; var p = KingArt.Utils.Collision.BattlefieldUtil.GetFloorPositionFromRaycast(new Vector3(x, h + 60f, z), out hit); if (hit) return p.y; } catch { }
            return h;
        }
        internal static bool Flat(KingArt.BattleLib.Navigation.NavigationSystem nav, Vector3 c, float r, float tol)
        {
            var g = KingArt.BattleLib.Navigation.NavMeshType.Ground;
            try
            {
                if (nav != null && !nav.IsLegalPosition(Vectrics.Vector2DUtil.ToVector2D(c), g)) return false;
                float lo = FloorY(c.x, c.z), hi = lo;
                for (int ring = 1; ring <= 2; ring++)
                {
                    float rr = r * ring / 2f; int n = ring == 1 ? 8 : 12;
                    for (int k = 0; k < n; k++)
                    {
                        float a = k * 2f * Mathf.PI / n, x = c.x + rr * Mathf.Cos(a), z = c.z + rr * Mathf.Sin(a);
                        if (nav != null && !nav.IsLegalPosition(Vectrics.Vector2DUtil.ToVector2D(new Vector3(x, 0f, z)), g)) return false;
                        float y = FloorY(x, z); if (y < lo) lo = y; if (y > hi) hi = y;
                        if (hi - lo > tol) return false;
                    }
                }
                return true;
            }
            catch { return true; }
        }
        internal static Vector3 FlatSpot(KingArt.BattleLib.Navigation.NavigationSystem nav, Vector3 c, float r, float tol, float search)
        {
            if (Flat(nav, c, r, tol)) return c;
            for (float d = 2f; d <= search; d += 2f)
            {
                int n = Mathf.Max(8, Mathf.RoundToInt(2f * Mathf.PI * d / 2.5f));
                for (int k = 0; k < n; k++)
                {
                    float a = k * 2f * Mathf.PI / n; var q = new Vector3(c.x + d * Mathf.Cos(a), 0f, c.z + d * Mathf.Sin(a));
                    if (Flat(nav, q, r, tol)) return q;
                }
            }
            try { if (nav != null) return Vectrics.Vector2DUtil.ToVector3(nav.LegalizePosition(Vectrics.Vector2DUtil.ToVector2D(c), KingArt.BattleLib.Navigation.NavMeshType.Ground), 0f); } catch { }
            return c;
        }
    }
    internal static class Spells
    {
        internal sealed class Stage { public string Name, Filter, Spawn, Only = "", SpawnSid = ""; public float Delay, Dur, Refresh, Radius, Hi, Lo; public string[] Mods = new string[0]; }
        internal sealed class Spell
        {
            public string Unit, Kind, To; public int Cap; public float R, P, Range = 60f, Radius = 10f, Delay = 3f;
            public bool Rally; public float Recharge, Decay;
            public float[] Dmg = new float[0], Delays = new float[0]; public float Scatter; public string Filter = "enemy"; public int MinVet;
            public float Duration;
            public string Structure;
            public bool Self; public float[] Radii = new float[0]; public float Backfire;
            public bool Follow, SpareCaster;
            public List<Stage> Stages = new List<Stage>(); public string Pillar, Aim = "rally", At;
            public string[] From = new string[0], Near = new string[0], Squads = new string[0];
            public Dictionary<string, string> ToByFrom = new Dictionary<string, string>();
            public string[] Leaders = new string[0]; public string Area = "circle", Ua = ""; public List<(string type, string kind, float factor)> Fx = new List<(string, string, float)>();
        }
        internal static readonly Dictionary<string, Spell> ByUnit = new Dictionary<string, Spell>();
        internal static bool SummonAtCaster = true;
        internal static bool RechargeAtFinish = true;
        static readonly HashSet<int> Done = new HashSet<int>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static IntPtr _battle; static float _next;
        static readonly List<(Vector3 at, float when, int slot, Spell sp)> Strikes = new List<(Vector3, float, int, Spell)>();
        static readonly List<(int id, float when)> Finish = new List<(int, float)>(); static int FinishRemoved;
        internal static bool Matches(string ident, string key) => ident == key || ident.EndsWith("_" + key) || ident.EndsWith(":" + key);
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("spells", out var arr)) return;
            foreach (var e in arr.EnumerateArray())
            {
                var sp = new Spell
                {
                    Unit = e.GetProperty("unit").GetString(), Kind = e.GetProperty("kind").GetString(),
                    To = e.TryGetProperty("to", out var to) ? to.GetString() : null,
                    Cap = e.TryGetProperty("cap", out var cap) ? cap.GetInt32() : 0,
                    R = e.TryGetProperty("R", out var r) ? r.GetSingle() : 0f, P = e.TryGetProperty("P", out var pw) ? pw.GetSingle() : 0f,
                };
                if (e.TryGetProperty("range", out var rg)) sp.Range = rg.GetSingle();
                if (e.TryGetProperty("radius", out var ra)) sp.Radius = ra.GetSingle();
                if (e.TryGetProperty("delay", out var dl)) sp.Delay = dl.GetSingle();
                if (e.TryGetProperty("rally", out var ry)) sp.Rally = ry.ValueKind == System.Text.Json.JsonValueKind.True;
                if (e.TryGetProperty("recharge", out var rc)) sp.Recharge = rc.GetSingle();
                if (e.TryGetProperty("decay", out var dc)) sp.Decay = dc.GetSingle();
                if (e.TryGetProperty("dmg", out var dg)) sp.Dmg = dg.EnumerateArray().Select(x => x.GetSingle()).ToArray();
                if (e.TryGetProperty("delays", out var dly)) sp.Delays = dly.EnumerateArray().Select(x => x.GetSingle()).ToArray();
                if (e.TryGetProperty("scatter", out var sct)) sp.Scatter = sct.GetSingle();
                if (e.TryGetProperty("filter", out var flt)) sp.Filter = flt.GetString();
                if (e.TryGetProperty("minvet", out var mvt)) sp.MinVet = mvt.GetInt32();
                if (e.TryGetProperty("duration", out var dur)) sp.Duration = dur.GetSingle();
                if (e.TryGetProperty("self", out var slf)) sp.Self = slf.ValueKind == System.Text.Json.JsonValueKind.True;
                if (e.TryGetProperty("radii", out var rdi)) sp.Radii = rdi.EnumerateArray().Select(x => x.GetSingle()).ToArray();
                if (e.TryGetProperty("backfire", out var bkf)) sp.Backfire = bkf.GetSingle();
                if (e.TryGetProperty("pillar", out var pil)) sp.Pillar = pil.GetString();
                if (e.TryGetProperty("aim", out var aim)) sp.Aim = aim.GetString();
                if (e.TryGetProperty("at", out var atb)) sp.At = atb.GetString();
                if (e.TryGetProperty("structure", out var stb) && stb.ValueKind == System.Text.Json.JsonValueKind.String) sp.Structure = stb.GetString();
                if (e.TryGetProperty("leaders", out var ldr) && ldr.ValueKind == System.Text.Json.JsonValueKind.Array) sp.Leaders = ldr.EnumerateArray().Select(x => x.GetString()).ToArray();
                if (e.TryGetProperty("area", out var ara) && ara.ValueKind == System.Text.Json.JsonValueKind.String) sp.Area = ara.GetString();
                if (e.TryGetProperty("ua", out var uab) && uab.ValueKind == System.Text.Json.JsonValueKind.String) sp.Ua = uab.GetString();
                if (e.TryGetProperty("fx", out var fxb) && fxb.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var fxe in fxb.EnumerateArray())
                        sp.Fx.Add((fxe.GetProperty("type").GetString(), fxe.TryGetProperty("kind", out var fk) ? fk.GetString() : "all", fxe.TryGetProperty("factor", out var ff) ? ff.GetSingle() : 1f));
                if (e.TryGetProperty("stages", out var stg))
                    foreach (var x in stg.EnumerateArray())
                    {
                        var dmgs = x.GetProperty("dmg").EnumerateArray().Select(v => v.GetSingle()).ToArray();
                        sp.Stages.Add(new Stage
                        {
                            Name = x.GetProperty("name").GetString(), Filter = x.GetProperty("filter").GetString(), Spawn = x.GetProperty("spawn").GetString(),
                            Delay = x.GetProperty("delay").GetSingle(), Dur = x.GetProperty("dur").GetSingle(), Refresh = x.GetProperty("refresh").GetSingle(),
                            Radius = x.GetProperty("radius").GetSingle(), Hi = dmgs.Length > 0 ? dmgs[0] : 0f, Lo = dmgs.Length > 1 ? dmgs[1] : 0f,
                            Mods = x.GetProperty("mods").EnumerateArray().Select(v => v.GetString()).ToArray(),
                            Only = x.TryGetProperty("only", out var onl) ? onl.GetString() : "",
                            SpawnSid = x.TryGetProperty("spawn_sid", out var ssid) ? ssid.GetString() : "",
                        });
                    }
                if (e.TryGetProperty("from", out var fr)) sp.From = fr.EnumerateArray().Select(x => x.GetString()).ToArray();
                if (e.TryGetProperty("near", out var nr)) sp.Near = nr.EnumerateArray().Select(x => x.GetString()).ToArray();
                sp.Follow = e.TryGetProperty("follow", out var fol) && fol.ValueKind == System.Text.Json.JsonValueKind.True;
                sp.SpareCaster = e.TryGetProperty("spare_caster", out var spc) && spc.ValueKind == System.Text.Json.JsonValueKind.True;
                if (e.TryGetProperty("squads", out var sq)) sp.Squads = sq.EnumerateArray().Select(x => x.GetString()).ToArray();
                if (e.TryGetProperty("to_by_from", out var tbf)) foreach (var kv in tbf.EnumerateObject()) sp.ToByFrom[kv.Name] = kv.Value.GetString();
                ByUnit[sp.Unit] = sp;
            }
            Plugin.L.LogInfo($"uaport: spells: {ByUnit.Count} cards ({string.Join(", ", ByUnit.Values.Select(x => x.Kind + ":" + x.Unit.Replace("unit_", "")))})");
        }
        internal static List<(int id, string ident, Vector3 pos)> UnitsOf(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl)
        {
            var res = new List<(int, string, Vector3)>();
            var us = b?._unitSystem; if (us == null) return res;
            var ids = new Il2CppSystem.Collections.Generic.List<int>();
            us.GetBattleSlotUnitsEntityIds(sl, ids);
            for (int i = 0; i < ids.Count; i++)
            {
                try
                {
                    KingArt.BattleLib.Entities.Unit u;
                    if (us.TryGetUnit(ids[i], out u) && u != null) res.Add((ids[i], u.Identifier ?? "", Vectrics.Vector2DUtil.ToVector3(u.Position, 0f)));
                }
                catch { }
            }
            return res;
        }
        static string TargetOf(Spell sp, string from) => sp.To ?? (sp.ToByFrom.TryGetValue(from, out var t) ? t : null);
        internal static bool AiWants(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string ident)
        {
            Spell sp = null;
            foreach (var kv in ByUnit) if (Matches(ident, kv.Key)) { sp = kv.Value; break; }
            if (sp == null) return true;
            try
            {
                switch (sp.Kind)
                {
                    case "barrage": return Barrage.AiReady(b, sl, sp, sp.Self ? sp.Radius : sp.Range);
                    case "stages": return sp.Near.Length == 0 ? Barrage.Enabled && Barrage.RechargeLeft((int)sl, sp) <= 0f : Barrage.AiReady(b, sl, sp, sp.Range);
                    case "eye": return Barrage.Enabled && Barrage.RechargeLeft((int)sl, sp) <= 0f && Barrage.AnyFoe(b, sl);
                    case "portal": case "rift_release": return false;
                    case "structure_summon": return Barrage.RechargeLeft((int)sl, sp) <= 0f;
                    case "buff": return false;
                    case "summon": case "strike": return (sp.Near.Length == 0 || UnitsOf(b, sl).Any(u => sp.Near.Contains(u.ident))) && Barrage.RechargeLeft((int)sl, sp) <= 0f;
                    default: return true;
                }
            }
            catch { return false; }
        }
        internal static bool CanStart(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, string ident)
        {
            Spell sp = null;
            foreach (var kv in ByUnit) if (Matches(ident, kv.Key)) { sp = kv.Value; break; }
            if (sp == null) return true;
            if (sp.Kind == "strike")
            {
                if (UnitsOf(b, sl).Any(u => sp.Near.Contains(u.ident))) return true;
                if (Said.Add("nocaster|" + sp.Unit)) Plugin.L.LogInfo($"uaport: spells: slot {(int)sl} cannot start {sp.Unit} - no Chaos Lord, Daemon Prince or Sorcerer alive (UA: their ability)");
                return false;
            }
            if (sp.Kind == "portal")
            {
                if (!RiftPortal.Enabled) { if (Said.Add("portaloff")) Plugin.L.LogInfo("uaport: rift: off in the helpers config (Chaos / InfernalRiftPortal)"); return false; }
                if (sp.Near.Length > 0 && !UnitsOf(b, sl).Any(u => sp.Near.Contains(u.ident)))
                {
                    if (Said.Add("nocaster|" + sp.Unit)) Plugin.L.LogInfo($"uaport: rift: slot {(int)sl} cannot start {sp.Unit} - no {string.Join("/", sp.Near.Select(x => x.Replace("unit_", "")))} alive (UA: their ability)");
                    return false;
                }
                float left = RiftPortal.RechargeLeft((int)sl, sp);
                if (left > 0f) { Plugin.L.LogInfo($"uaport: rift: slot {(int)sl} {sp.Unit} is recharging, {left:0} s left (UA recharge {sp.Recharge:0} s)"); return false; }
                return true;
            }
            if (sp.Kind == "summon" && sp.Recharge > 0f)
            {
                if (sp.Near.Length > 0 && !UnitsOf(b, sl).Any(u => sp.Near.Contains(u.ident)))
                {
                    if (Said.Add("nocaster|" + sp.Unit)) Plugin.L.LogInfo($"uaport: spawns: slot {(int)sl} cannot start {sp.Unit} - no {string.Join("/", sp.Near.Select(x => x.Replace("unit_", "")))} alive (UA: its own button)");
                    return false;
                }
                float sl2 = Barrage.RechargeLeft((int)sl, sp);
                if (sl2 > 0f) { Plugin.L.LogInfo($"uaport: spawns: slot {(int)sl} {sp.Unit} is recharging, {sl2:0} s left (UA recharge {sp.Recharge:0} s)"); return false; }
                return true;
            }
            if (sp.Kind == "structure_summon")
            {
                float sl3 = Barrage.RechargeLeft((int)sl, sp);
                if (sl3 > 0f) { Plugin.L.LogInfo($"uaport: spells: slot {(int)sl} {sp.Unit} is recharging, {sl3:0} s left (UA recharge {sp.Recharge:0} s)"); return false; }
                if (SummonAtCaster && sp.Near.Length > 0 && !UnitsOf(b, sl).Any(u => sp.Near.Contains(u.ident)))
                {
                    if (Said.Add("nocaster|" + sp.Unit)) Plugin.L.LogInfo($"uaport: spells: slot {(int)sl} cannot start {sp.Unit} - no {string.Join("/", sp.Near.Select(x => x.Replace("unit_", "")))} alive (UA: their ability)");
                    return false;
                }
                return true;
            }
            if (sp.Kind == "stages")
            {
                if (!Barrage.Enabled) return false;
                if (sp.Near.Length > 0 && Barrage.Casters(b, sl, sp).Count == 0)
                {
                    Plugin.L.LogInfo($"uaport: superweapon: slot {(int)sl} cannot start {sp.Unit} - no {string.Join("/", sp.Near.Select(x => x.Replace("unit_", "")))} alive{(sp.MinVet > 0 && !CommanderRules.LevelGated(CommanderRules.CardTopics(sp.Unit)) ? $" at veterancy {sp.MinVet}+ (UA: Hero Level {sp.MinVet})" : "")}");
                    return false;
                }
                float sleft = Barrage.RechargeLeft((int)sl, sp);
                if (sleft > 0f) { Plugin.L.LogInfo($"uaport: superweapon: slot {(int)sl} {sp.Unit} is recharging, {sleft:0} s left (UA recharge {sp.Recharge:0} s)"); return false; }
                return true;
            }
            if (sp.Kind == "eye")
            {
                if (!Barrage.Enabled) return false;
                float eleft = Barrage.RechargeLeft((int)sl, sp);
                if (eleft > 0f) { Plugin.L.LogInfo($"uaport: strikes: slot {(int)sl} {sp.Unit} is recharging, {eleft:0} s left (UA recharge {sp.Recharge:0} s)"); return false; }
                return true;
            }
            if (sp.Kind == "buff")
            {
                if (!AbilityGate.Enabled || !BuffAuras.Enabled) { if (Said.Add("abiloff")) Plugin.L.LogInfo("uaport: abilities: off in the helpers config (Chaos / UAResearchAbilities or UAResearchAuras)"); return false; }
                if (BuffAuras.Holders(b, sl, sp).Count == 0)
                {
                    Plugin.L.LogInfo($"uaport: abilities: slot {(int)sl} cannot start {sp.Unit} - no {string.Join("/", sp.Near.Select(x => x.Replace("unit_", "")))}{(sp.Leaders.Length > 0 ? " with UA's leader model" : "")} alive");
                    return false;
                }
                float bleft = Barrage.RechargeLeft((int)sl, sp);
                if (bleft > 0f) { Plugin.L.LogInfo($"uaport: abilities: slot {(int)sl} {sp.Unit} is recharging, {bleft:0} s left (UA recharge {sp.Recharge:0} s)"); return false; }
                return true;
            }
            if (sp.Kind == "barrage")
            {
                if (!Barrage.Enabled) { if (Said.Add("strikesoff")) Plugin.L.LogInfo("uaport: strikes: off in the helpers config (Chaos / UAStrikes)"); return false; }
                if (Barrage.Casters(b, sl, sp).Count == 0)
                {
                    Plugin.L.LogInfo($"uaport: strikes: slot {(int)sl} cannot start {sp.Unit} - no {string.Join("/", sp.Near.Select(x => x.Replace("unit_", "")))} alive{(sp.MinVet > 0 && !CommanderRules.LevelGated(CommanderRules.CardTopics(sp.Unit)) ? $" at veterancy {sp.MinVet}+ (UA: Hero Level {sp.MinVet})" : "")}");
                    return false;
                }
                float left = Barrage.RechargeLeft((int)sl, sp);
                if (left > 0f) { Plugin.L.LogInfo($"uaport: strikes: slot {(int)sl} {sp.Unit} is recharging, {left:0} s left (UA recharge {sp.Recharge:0} s)"); return false; }
                return true;
            }
            if (sp.Kind == "rift_release")
            {
                if (!RiftPortal.Enabled) return false;
                string why = RiftPortal.WhyNoRelease((int)sl);
                if (why != null) { Plugin.L.LogInfo($"uaport: rift: slot {(int)sl} cannot start {sp.Unit} - {why}"); return false; }
                return true;
            }
            if (sp.Kind != "transform") return true;
            var mine = UnitsOf(b, sl);
            if (!mine.Any(u => sp.From.Contains(u.ident)))
            {
                if (Said.Add("nocaster|" + sp.Unit)) Plugin.L.LogInfo($"uaport: spells: slot {(int)sl} cannot start {sp.Unit} - no {string.Join("/", sp.From)} alive (UA: the caster possesses itself)");
                return false;
            }
            if (sp.Cap > 0)
            {
                var targets = new HashSet<string>(sp.From.Select(f => TargetOf(sp, f)).Where(t => t != null));
                if (mine.Count(u => targets.Contains(u.ident)) >= sp.Cap)
                {
                    if (Said.Add("cap|" + sp.Unit)) Plugin.L.LogInfo($"uaport: spells: slot {(int)sl} cannot start {sp.Unit} - cap {sp.Cap} reached");
                    return false;
                }
            }
            return true;
        }
        internal static void Tick()
        {
            if (ByUnit.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b == null) { Done.Clear(); return; }
            if (b.Pointer != _battle) { _battle = b.Pointer; Done.Clear(); Strikes.Clear(); Finish.Clear(); }
            if (Time.time < _next) return;
            _next = Time.time + 0.4f;
            var game = KingArt.GameCore.ServiceLocator.GetService<KingArt.GameLib.Game>();
            var bps = b._battleParticipantSystem;
            if (game == null || bps == null) return;
            for (int k = Finish.Count - 1; k >= 0; k--)
            {
                var (id, when) = Finish[k];
                if (Time.time < when) continue;
                Finish.RemoveAt(k);
                try
                {
                    KingArt.BattleLib.Entities.Unit fu;
                    if (b._unitSystem != null && b._unitSystem.TryGetUnit(id, out fu) && fu != null && fu.MemberCount > 0) { game.RemoveUnit(id); FinishRemoved++; }
                }
                catch { }
            }
            for (int k = Strikes.Count - 1; k >= 0; k--)
            {
                var st = Strikes[k];
                if (Time.time < st.when) continue;
                Strikes.RemoveAt(k);
                float rr = st.sp.Radius + 3f;
                var foes = new List<(int id, string ident, Vector3 pos)>();
                for (int e = 1; e <= 8; e++)
                {
                    if (e == st.slot) continue;
                    var el = (KingArt.BattleLib.Factions.BattleSlotId)e;
                    try { if (!bps.IsBattleSlotIdValid(el)) continue; } catch { continue; }
                    foes.AddRange(UnitsOf(b, el).Where(u => (u.pos - st.at).sqrMagnitude <= (rr + 8f) * (rr + 8f)));
                }
                var at = st.at;
                if (foes.Count > 0) at = foes.OrderByDescending(u => foes.Count(v => (v.pos - u.pos).sqrMagnitude <= rr * rr)).First().pos;
                int hit = 0;
                foreach (var u in foes)
                {
                    if ((u.pos - at).sqrMagnitude > rr * rr) continue;
                    try { KingArt.BattleLib.Control.Actions.HealUnitAction.HealUnit(u.id, -10000000f); } catch { }
                    Finish.Add((u.id, Time.time + 0.5f));
                    hit++;
                }
                Plugin.L.LogInfo($"uaport: spells: slot {st.slot} Summon Gate opened at {at.x:0},{at.z:0}: {hit} enemy squad(s) inside {st.sp.Radius:0} m (+3 m squad spread) struck for 10,000,000 (UA: 100,000 damage)");
            }
            if (FinishRemoved > 0 && Finish.Count == 0) { Plugin.L.LogInfo($"uaport: spells: Summon Gate: {FinishRemoved} squad(s) still had survivors after the damage and were removed"); FinishRemoved = 0; }
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                var mine = UnitsOf(b, sl);
                foreach (var card in mine.Where(u => ByUnit.ContainsKey(u.ident) && !Done.Contains(u.id)).ToList())
                {
                    Done.Add(card.id);
                    var sp = ByUnit[card.ident];
                    if (RechargeAtFinish && sp.Recharge > 0f && sp.Kind != "transform" && sp.Kind != "rift_release")
                    {
                        float leftNow = sp.Kind == "portal" ? RiftPortal.RechargeLeft(s, sp) : Barrage.RechargeLeft(s, sp);
                        if (leftNow > 0f)
                        {
                            try
                            {
                                var rs0 = b._resourceSystem; var why0 = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
                                rs0?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition, why0, rs0.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition) + sp.R);
                                rs0?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power, why0, rs0.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power) + sp.P);
                                game.RemoveUnit(card.id);
                            }
                            catch (Exception e0) { if (Said.Add("cb054 " + e0.Message)) Plugin.L.LogWarning("uaport: spells: recharge re-check failed: " + e0.Message); }
                            Plugin.L.LogInfo($"uaport: spells: slot {s} {sp.Unit}: still recharging when the card finished ({leftNow:0} s left, UA recharge {sp.Recharge:0} s) - refunded, not cast (CB-054)");
                            continue;
                        }
                    }
                    try
                    {
                        if (sp.Kind == "transform")
                        {
                            var src = mine.Where(u => sp.From.Contains(u.ident) && !Done.Contains(u.id)).OrderBy(u => (u.pos - card.pos).sqrMagnitude).FirstOrDefault();
                            string tgt = src.ident == null ? null : TargetOf(sp, src.ident);
                            if (src.ident == null || tgt == null)
                            {
                                var rs = b._resourceSystem; var why = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
                                rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition) + sp.R);
                                rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power) + sp.P);
                                Plugin.L.LogInfo($"uaport: spells: slot {s} {sp.Unit}: the caster is gone - refunded");
                            }
                            else
                            {
                                Done.Add(src.id);
                                var at3 = Ground.FlatSpot(b._navigationSystem, src.pos, 4f, 1.2f, 20f);
                                AbilityFx.Land(sp.Unit, at3, 6f);
                                game.SpawnUnit(tgt, sl, -1, Vectrics.Vector2DUtil.ToVector2D(at3), 0f, 2f, KingArt.BattleLib.Messages.Public.EntitySpawnedSource.Debug, 1f);
                                game.RemoveUnit(src.id);
                                Plugin.L.LogInfo($"uaport: spells: slot {s} {src.ident} -> {tgt} at {at3.x:0},{at3.z:0} (UA possession; caster stood {(at3 - src.pos).magnitude:0.0} m away)");
                            }
                        }
                        else if (sp.Kind == "strike")
                        {
                            var casterAt = mine.Where(u => sp.Near.Contains(u.ident)).OrderBy(u => (u.pos - card.pos).sqrMagnitude).Select(u => u.pos).DefaultIfEmpty(card.pos).First();
                            var foes = new List<(int id, string ident, Vector3 pos)>();
                            for (int e = 1; e <= 8; e++)
                            {
                                if (e == s) continue;
                                var el = (KingArt.BattleLib.Factions.BattleSlotId)e;
                                try { if (!bps.IsBattleSlotIdValid(el)) continue; } catch { continue; }
                                foes.AddRange(UnitsOf(b, el).Where(u => (u.pos - casterAt).sqrMagnitude <= sp.Range * sp.Range));
                            }
                            if (foes.Count == 0)
                            {
                                var rs = b._resourceSystem; var why = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
                                rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition) + sp.R);
                                rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power) + sp.P);
                                Plugin.L.LogInfo($"uaport: spells: slot {s} {sp.Unit}: no enemy within {sp.Range:0} m of the caster - refunded");
                            }
                            else
                            {
                                float r2 = sp.Radius * sp.Radius;
                                var target = foes.OrderByDescending(u => foes.Count(v => (v.pos - u.pos).sqrMagnitude <= r2)).First();
                                Strikes.Add((target.pos, Time.time + sp.Delay, s, sp));
                                Plugin.L.LogInfo($"uaport: spells: slot {s} Summon Gate opening at {target.pos.x:0},{target.pos.z:0} in {sp.Delay:0.0} s ({foes.Count(v => (v.pos - target.pos).sqrMagnitude <= r2)} enemy squad(s) inside {sp.Radius:0} m)");
                            }
                        }
                        else if (sp.Kind == "summon")
                        {
                            var at = mine.Where(u => sp.Near.Contains(u.ident)).OrderBy(u => (u.pos - card.pos).sqrMagnitude).Select(u => u.pos).DefaultIfEmpty(card.pos).First();
                            for (int k = 0; k < sp.Squads.Length; k++)
                            {
                                float a = k * Mathf.PI * 2f / Math.Max(1, sp.Squads.Length), r = 7f;
                                var p = new Vector3(at.x + r * Mathf.Cos(a), 0f, at.z + r * Mathf.Sin(a));
                                var nav = b._navigationSystem;
                                var p2 = Vectrics.Vector2DUtil.ToVector2D(Ground.FlatSpot(nav, p, 3f, 0.8f, 20f));
                                AbilityFx.Land(sp.Unit, Vectrics.Vector2DUtil.ToVector3(p2, 0f), 4f);
                                game.SpawnUnit(sp.Squads[k], sl, -1, p2, a, 2f, KingArt.BattleLib.Messages.Public.EntitySpawnedSource.Debug, 1f);
                            }
                            if (sp.Recharge > 0f) Barrage.MarkCast(s, sp);
                            Plugin.L.LogInfo($"uaport: spells: slot {s} {sp.Unit}: summoned {string.Join(", ", sp.Squads.Select(q => q.Replace("unit_", "")))} at {at.x:0},{at.z:0} ({(sp.Recharge > 0f ? "UA direct spawn beside its spawner" : "UA Catastrophic Power")})");
                        }
                        else if (sp.Kind == "structure_summon")
                        {
                            string home = string.IsNullOrEmpty(sp.At) ? "bdg_dae_maledictum" : sp.At;
                            Vector3 bpos = card.pos; string from = home; float ring = 14f;
                            if (RiftPortal.HqAt(b, card.pos, out var hent, out var hpos, home)) bpos = hpos;
                            if (SummonAtCaster && sp.Near.Length > 0)
                            {
                                var cst = UnitsOf(b, sl).Where(u => sp.Near.Contains(u.ident)).ToList();
                                if (cst.Count > 0) { bpos = cst[0].pos; from = cst[0].ident.Replace("unit_", "") + " #" + cst[0].id; ring = 10f; }
                            }
                            float a = (Time.time * 1.7f) % (Mathf.PI * 2f);
                            var p = new Vector3(bpos.x + ring * Mathf.Cos(a), 0f, bpos.z + ring * Mathf.Sin(a));
                            var spot = Ground.FlatSpot(b._navigationSystem, p, 4f, 0.8f, 24f);
                            if (!string.IsNullOrEmpty(sp.Structure))
                                game.SpawnStructure(sp.Structure, sl, KingArt.BattleLib.Systems.StructurePhaseSpawnOption.FinishedStructure, Vectrics.Vector2DUtil.ToVector2D(spot), a * Mathf.Rad2Deg);
                            if (sp.Recharge > 0f) Barrage.MarkCast(s, sp);
                            Plugin.L.LogInfo($"uaport: spells: slot {s} {sp.Unit}: {sp.Structure} placed at {spot.x:0},{spot.z:0}, {(spot - bpos).magnitude:0} m from {from} ({(from == home ? "UA Maledictum Protection" : "UA building summon by its caster")}; recharge {sp.Recharge:0} s)");
                        }
                        else if (sp.Kind == "portal") RiftPortal.Open(b, game, sl, s, sp, card.pos, mine);
                        else if (sp.Kind == "rift_release") RiftPortal.Release(b, game, sl, s, "the release card");
                        else if (sp.Kind == "barrage") Barrage.Cast(b, sl, s, sp);
                        else if (sp.Kind == "buff") BuffAuras.Cast(b, sl, s, sp);
                        else if (sp.Kind == "eye") Barrage.Eye(b, sl, s, sp, card.pos);
                        else if (sp.Kind == "stages") Barrage.RunStages(b, game, sl, s, sp, card.pos);
                        else if (sp.Kind == "deepstrike") Barrage.DeepStrike(b, game, sl, s, sp, card.pos);
                        game.RemoveUnit(card.id);
                    }
                    catch (Exception e) { if (Said.Add("tick " + e.Message)) Plugin.L.LogWarning("uaport: spells failed: " + e.Message); }
                }
            }
        }
    }
    internal static class AbilityFx
    {
        internal static bool Enabled = true;
        sealed class Fx { public string Addr; public float Size = 10f, Life = 6f, Max = 4f; }
        static Dictionary<string, List<Fx>> Map = new Dictionary<string, List<Fx>>();
        static readonly Dictionary<string, GameObject> Prefabs = new Dictionary<string, GameObject>();
        static readonly HashSet<string> Failed = new HashSet<string>(), Said = new HashSet<string>();
        static readonly List<float> Until = new List<float>();
        internal static void Load(System.Text.Json.JsonElement root)
        {
            var m = new Dictionary<string, List<Fx>>();
            if (root.TryGetProperty("ability_fx", out var w))
                foreach (var c in w.EnumerateObject())
                {
                    var l = new List<Fx>();
                    foreach (var e in c.Value.EnumerateArray())
                    {
                        var f = new Fx { Addr = e.GetProperty("fx").GetString() };
                        if (e.TryGetProperty("size", out var sz)) f.Size = sz.GetSingle();
                        if (e.TryGetProperty("life", out var lf)) f.Life = lf.GetSingle();
                        if (e.TryGetProperty("max", out var mx)) f.Max = mx.GetSingle();
                        l.Add(f);
                    }
                    m[c.Name] = l;
                }
            Map = m;
            Plugin.L.LogInfo($"uaport: ability effects: {m.Count} card(s)" + (Enabled ? "" : " (AbilityEffects off)"));
        }
        static GameObject Prefab(string addr)
        {
            if (Prefabs.TryGetValue(addr, out var g)) return g;
            if (Failed.Contains(addr)) return null;
            try
            {
                var op = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<GameObject>(new Il2CppSystem.Object(Il2CppInterop.Runtime.IL2CPP.ManagedStringToIl2Cpp(addr)));
                g = op.WaitForCompletion();
            }
            catch (Exception e) { Plugin.L.LogWarning($"uaport: ability effects: '{addr}' failed: {e.Message}"); g = null; }
            if (g == null) { Failed.Add(addr); Plugin.L.LogWarning($"uaport: ability effects: '{addr}' is not a loadable prefab"); return null; }
            Prefabs[addr] = g; return g;
        }
        internal static void Land(string card, Vector3 at, float radius)
        {
            try
            {
                if (!Enabled || card == null || !Map.TryGetValue(card, out var l)) return;
                Until.RemoveAll(t => t < Time.time); if (Until.Count > 60) return;
                float y = 0f; var cam = Camera.main; float top = cam != null ? cam.transform.position.y - 1f : 60f;
                if (Physics.Raycast(new Vector3(at.x, top, at.z), Vector3.down, out var hit, 300f)) y = hit.point.y;
                foreach (var f in l)
                {
                    var p = Prefab(f.Addr); if (p == null) continue;
                    float k = Mathf.Clamp(radius / Mathf.Max(0.5f, f.Size), 0.5f, f.Max);
                    var inst = UnityEngine.Object.Instantiate(p, new Vector3(at.x, y, at.z), Quaternion.identity);
                    inst.transform.localScale = Vector3.one * k;
                    foreach (var ps in inst.GetComponentsInChildren<ParticleSystem>(true)) { try { ps.Play(true); } catch { } }
                    UnityEngine.Object.Destroy(inst, f.Life); Until.Add(Time.time + f.Life);
                    if (Said.Add(card + "|" + f.Addr)) Plugin.L.LogInfo($"uaport: ability effects: {card}: {f.Addr} at {at.x:0},{at.z:0} (radius {radius:0.#} m, scale {k:0.##})");
                }
            }
            catch (Exception e) { if (Said.Add("err|" + e.Message)) Plugin.L.LogWarning("uaport: ability effects: " + e.Message); }
        }
    }
    internal static class TangentFix
    {
        internal static bool Enabled = false;
        static readonly HashSet<string> Allow = new HashSet<string>();
        static readonly HashSet<IntPtr> Seen = new HashSet<IntPtr>();
        static float _next;
        internal static void SetAllow(string csv) { Allow.Clear(); foreach (var x in (csv ?? "").Split(',')) if (x.Trim().Length > 0) Allow.Add(x.Trim()); }
        static string UnitOf(string rendererName) { foreach (var u in Allow) if (rendererName.Contains(u)) return u; return null; }
        internal static void Tick()
        {
            if (!Enabled || Allow.Count == 0 || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            try
            {
                var all = UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>();
                var users = new Dictionary<IntPtr, List<string>>();
                foreach (var r in all)
                {
                    if (r == null) continue; var m = r.sharedMesh; if (m == null) continue;
                    if (!users.TryGetValue(m.Pointer, out var l)) users[m.Pointer] = l = new List<string>();
                    l.Add(r.gameObject.name ?? "");
                }
                foreach (var r in all)
                {
                    if (r == null) continue; string nm = r.gameObject.name ?? ""; if (!nm.StartsWith("ModKit")) continue;
                    string unit = UnitOf(nm); if (unit == null) continue;
                    var m = r.sharedMesh; if (m == null || Seen.Contains(m.Pointer)) continue;
                    Seen.Add(m.Pointer);
                    string why = null;
                    foreach (var other in users[m.Pointer]) if (UnitOf(other) == null) { why = "mesh also used by '" + other + "' (not allowlisted)"; break; }
                    bool hasNormal = false;
                    if (why == null) foreach (var mat in r.sharedMaterials) { try { if (mat != null && mat.GetTexture("_NormalMap") != null) { hasNormal = true; break; } } catch { } }
                    if (why == null && !hasNormal) why = "no _NormalMap on its materials";
                    int vc = 0, tPre = -1, uv = 0, nrm = 0; uint idx = 0;
                    if (why == null)
                    {
                        try { vc = m.vertexCount; tPre = m.tangents.Length; uv = m.uv.Length; nrm = m.normals.Length; for (int k = 0; k < m.subMeshCount; k++) idx += m.GetIndexCount(k); }
                        catch (Exception e) { why = "mesh not readable: " + e.GetType().Name; }
                    }
                    if (why == null && tPre == vc && vc > 0) why = $"already has {tPre} tangents";
                    if (why == null && (uv != vc || nrm != vc || idx == 0)) why = $"UV0 {uv} / normals {nrm} / indices {idx} do not fit {vc} vertices";
                    if (why != null) { Plugin.L.LogInfo($"uaport: tangent fix: {unit} '{nm}' skipped - {why}"); continue; }
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try { m.RecalculateTangents(); } catch (Exception e) { Plugin.L.LogWarning($"uaport: tangent fix: {unit} '{nm}' failed: {e.GetType().Name}: {e.Message}"); continue; }
                    sw.Stop();
                    int tPost = -1; try { tPost = m.tangents.Length; } catch { }
                    Plugin.L.LogInfo($"uaport: tangent fix: {unit} '{nm}' {vc} vertices, tangents {tPre} -> {tPost}, {sw.Elapsed.TotalMilliseconds:0.00} ms");
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: tangent fix: " + e.GetType().Name + ": " + e.Message); }
        }
    }
    internal static class DeathFx
    {
        internal static bool Enabled = true;
        static readonly Dictionary<int, string> Member = new Dictionary<int, string>();
        static HashSet<string> Units = new HashSet<string>();
        static float _next; static IntPtr _battle; static int _said;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            var u = new HashSet<string>();
            if (root.TryGetProperty("death_fx", out var w)) foreach (var e in w.EnumerateObject()) u.Add(e.Name);
            Units = u;
            Plugin.L.LogInfo($"uaport: death effects: {u.Count} unit kind(s)" + (Enabled ? "" : " (DeathEffects off)"));
        }
        static readonly System.Collections.Concurrent.ConcurrentQueue<(string unit, Vector3 at, int id)> Pending = new System.Collections.Concurrent.ConcurrentQueue<(string, Vector3, int)>();
        internal static void Tick()
        {
            for (int n = 0; n < 12 && Pending.TryDequeue(out var q); n++)
            {
                try { AbilityFx.Land("death:" + q.unit, q.at, 3f); if (_said++ < 6) Plugin.L.LogInfo($"uaport: death effects: {q.unit} model #{q.id} died at {q.at.x:0},{q.at.z:0}"); }
                catch (Exception e) { if (_said++ < 6) Plugin.L.LogWarning($"uaport: death effects: {q.unit} #{q.id} effect failed: {e.GetType().Name}: {e.Message}"); }
            }
            if (!Enabled || Units.Count == 0 || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            try
            {
                var b = KingArt.BattleLib.Battle.Instance; var us = b?._unitSystem; if (us == null) return;
                if (b.Pointer != _battle) { _battle = b.Pointer; Member.Clear(); }
                for (int s = 0; s < 9; s++)
                {
                    var ids = new Il2CppSystem.Collections.Generic.List<int>();
                    try { us.GetBattleSlotUnitsEntityIds((KingArt.BattleLib.Factions.BattleSlotId)s, ids); } catch { continue; }
                    for (int i = 0; i < ids.Count; i++)
                    {
                        try
                        {
                            int id = ids[i]; KingArt.BattleLib.Entities.Unit u;
                            if (!us.TryGetUnit(id, out u) || u == null || u.Identifier == null || !Units.Contains(u.Identifier)) continue;
                            Member[id] = u.Identifier;
                            var ms = new Il2CppSystem.Collections.Generic.List<int>();
                            us.GetAliveMemberEntityIds(id, ms, KingArt.BattleLib.Combat.UnitAttachmentTargeting.Both);
                            for (int k = 0; k < ms.Count; k++) Member[ms[k]] = u.Identifier;
                        }
                        catch { }
                    }
                }
                if (Member.Count > 4000) Member.Clear();
            }
            catch { }
        }
        internal static void BeforeKilledImpact(KingArt.Events.KilledReactionImpactEvent __0)
        {
            try
            {
                if (!Enabled || __0 == null) return;
                int id = __0.EntityId;
                if (!Member.TryGetValue(id, out var unit)) return;
                var p = __0.Position;
                if (Mathf.Abs(p.x) < 0.01f && Mathf.Abs(p.z) < 0.01f) return;
                if (Pending.Count < 64) Pending.Enqueue((unit, new Vector3(p.x, p.y, p.z), id));
            }
            catch { }
        }
    }
    internal static class Barrage
    {
        internal static bool Enabled = true;
        static readonly Dictionary<(int, string), float> LastCast = new Dictionary<(int, string), float>();
        static readonly List<(Vector3 at, float when, int slot, Spells.Spell sp, int k)> Hits = new List<(Vector3, float, int, Spells.Spell, int)>();
        internal static bool FollowSpare = true;
        static readonly Dictionary<(int, string), (int target, int caster)> CastInfo = new Dictionary<(int, string), (int, int)>();
        static readonly List<(int id, float when)> Finish = new List<(int, float)>();
        static readonly List<(int id, float when, float dmg, string what)> Backfires = new List<(int, float, float, string)>();
        static readonly System.Random Rng = new System.Random(20261210);
        internal static bool Damage(KingArt.BattleLib.Battle b, int id, float dmgPerModel, out float before, out float after)
        {
            before = after = -1f;
            var us = b._unitSystem; if (us == null) return false;
            KingArt.BattleLib.Entities.Unit uu; if (!us.TryGetUnit(id, out uu) || uu == null || uu.MemberCount <= 0) return false;
            float pct; KingArt.BattleLib.Combat.DamageModelId dm;
            if (!KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.TryGetEntityHealthPercentage(b._combatSystem, id, out pct, out dm)) return false;
            float scale = pct > 1.5f ? 100f : 1f, max = 1f;
            if (us.TryGetUnitId(id, out var uid)) { var sd = us.GetUnitData(uid); if (sd != null) max = Mathf.Max(1f, sd.GetMaxHealth()); }
            before = KingArt.BattleLib.AI.Skirmish.AiUtils.GetHealth(id);
            float next = pct - scale * dmgPerModel * uu.MemberCount / max;
            KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.SetHealthPercent(id, Mathf.Max(0f, next));
            if (next <= 0f) Finish.Add((id, Time.time + 0.5f));
            after = KingArt.BattleLib.AI.Skirmish.AiUtils.GetHealth(id);
            return true;
        }
        static IntPtr _battle;
        internal static float RechargeLeft(int slot, Spells.Spell sp)
            => LastCast.TryGetValue((slot, sp.Unit), out var t) ? Mathf.Max(0f, t + sp.Recharge - Time.time) : 0f;
        internal static void MarkCast(int slot, Spells.Spell sp) => LastCast[(slot, sp.Unit)] = Time.time;
        internal static void DeepStrike(KingArt.BattleLib.Battle b, KingArt.GameLib.Game game, KingArt.BattleLib.Factions.BattleSlotId sl, int s, Spells.Spell sp, Vector3 cardAt)
        {
            string home = string.IsNullOrEmpty(sp.At) ? "bdg_cha_warpforge" : sp.At;
            Vector3 at = cardAt; string how = "the card (no building found)";
            if (RiftPortal.HqAt(b, cardAt, out var bid, out var bpos, home))
            {
                KingArt.BattleLib.Production.RallyPosition rp = default; bool has = false;
                try { has = b._productionSystem != null && b._productionSystem.TryGetRallyPoint(bid, out rp) && rp.Exists; } catch { }
                if (has) { at = Vectrics.Vector2DUtil.ToVector3(rp.Position, 0f); how = $"{home}'s rally point ({(at - bpos).magnitude:0} m out)"; }
                else { var dir = cardAt - bpos; dir.y = 0f; if (dir.sqrMagnitude < 0.01f) dir = new Vector3(0f, 0f, 1f); at = bpos + dir.normalized * 20f; how = $"20 m out of {home} (no rally point set)"; }
            }
            var p = Ground.FlatSpot(b._navigationSystem, at, 4f, 1.2f, 25f);
            AbilityFx.Land(sp.Unit, p, 6f);
            foreach (var q in sp.Squads)
                game.SpawnUnit(q, sl, -1, Vectrics.Vector2DUtil.ToVector2D(p), 0f, 2f, KingArt.BattleLib.Messages.Public.EntitySpawnedSource.Debug, 1f);
            Plugin.L.LogInfo($"uaport: spawns: slot {s} {sp.Unit} lands {string.Join(", ", sp.Squads.Select(x => x.Replace("unit_", "")))} at {p.x:0},{p.z:0} - {how} (UA deep strike)");
        }
        sealed class StageHit { public Vector3 At; public float When; public int Slot, K, N; public Spells.Stage St; public string Card; public string PillarUnit; public int PillarNo; }
        static readonly List<StageHit> StageHits = new List<StageHit>();
        static float _runEnd, _fpsNext, _fpsBefore, _fpsMin = 999f, _fpsSum, _fpsFlagNext; static int _fpsN; static string _runName;
        static readonly Queue<float> FpsWin = new Queue<float>();
        static float FpsNow() { float sum = 0f; foreach (var x in FpsWin) sum += x; return FpsWin.Count > 0 ? FpsWin.Count / Mathf.Max(0.001f, sum) : 0f; }
        internal static void RunStages(KingArt.BattleLib.Battle b, KingArt.GameLib.Game game, KingArt.BattleLib.Factions.BattleSlotId sl, int s, Spells.Spell sp, Vector3 cardAt)
        {
            string home = string.IsNullOrEmpty(sp.At) ? "bdg_cha_hq" : sp.At;
            KingArt.BattleLib.Production.RallyPosition rp = default; bool has = false; Vector3 at = cardAt;
            bool found = RiftPortal.HqAt(b, cardAt, out var hq, out var hqPos, home);
            if (sp.Aim == "caster")
            {
                found = false; has = false;
                var bpsC = b._battleParticipantSystem;
                var foesC = UnitsWhere(b, e => { try { return bpsC.IsEnemy(sl, (KingArt.BattleLib.Factions.BattleSlotId)e); } catch { return e != s; } });
                float hitR = sp.Stages.Where(x => x.Hi > 0f).Select(x => x.Radius).DefaultIfEmpty(10f).Max(), hr2 = hitR * hitR, rg2 = sp.Range * sp.Range; int bestN = 0;
                var friendsC = UnitsWhere(b, e => { try { return bpsC.IsSelfOrAlly(sl, (KingArt.BattleLib.Factions.BattleSlotId)e); } catch { return e == s; } })
                                   .Where(u => !Spells.ByUnit.ContainsKey(u.ident)).ToList();
                float bestScore = 0f; int skippedOnCaster = 0;
                foreach (var c in Casters(b, sl, sp))
                    foreach (var f in foesC.Where(f => (f.pos - c.pos).sqrMagnitude <= rg2))
                    {
                        if ((c.pos - f.pos).sqrMagnitude <= hr2) { skippedOnCaster++; continue; }
                        int n = foesC.Count(v => (v.pos - f.pos).sqrMagnitude <= hr2);
                        int own = friendsC.Count(v => (v.pos - f.pos).sqrMagnitude <= hr2);
                        float score = n - own;
                        if (n > 0 && score > bestScore) { bestScore = score; bestN = n; at = f.pos; hqPos = c.pos; home = c.ident.Replace("unit_", "") + " #" + c.id; has = true; found = true; }
                    }
                if (skippedOnCaster > 0) Plugin.L.LogInfo($"uaport: superweapon: slot {s} {sp.Unit}: {skippedOnCaster} aim spot(s) skipped - the caster would stand inside the {hitR:0} m blast (CB-018)");
                if (!has)
                {
                    var rs0 = b._resourceSystem; var why0 = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
                    rs0?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition, why0, rs0.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition) + sp.R);
                    rs0?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power, why0, rs0.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power) + sp.P);
                    Plugin.L.LogInfo($"uaport: superweapon: slot {s} {sp.Unit}: no spot within {sp.Range:0} m of a qualifying caster with more enemy than own squads and the caster outside the blast - refunded");
                    return;
                }
            }
            else if (found && sp.Aim == "building") { has = true; at = hqPos; }
            else if (found)
            {
                try { has = b._productionSystem != null && b._productionSystem.TryGetRallyPoint(hq, out rp) && rp.Exists; } catch { }
                if (has) at = Vectrics.Vector2DUtil.ToVector3(rp.Position, 0f);
            }
            if (!has && found && PackAI.Drives(s) && DensestFoe(b, sl, 30f, out var aiAt))
            {
                has = true; at = aiAt;
                Plugin.L.LogInfo($"uaport: superweapon: slot {s} {sp.Unit}: AI aim - the densest enemy group at {aiAt.x:0},{aiAt.z:0}");
            }
            if (!has)
            {
                var rs = b._resourceSystem; var why = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
                rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition) + sp.R);
                rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power) + sp.P);
                Plugin.L.LogInfo($"uaport: superweapon: slot {s} {sp.Unit}: {(found ? $"no rally point on {home} to aim at (set one with it selected)" : $"no {home} found")} - refunded");
                return;
            }
            LastCast[(s, sp.Unit)] = Time.time;
            int pulses = 0, pillars = 0; float end = 0f; var notCopied = new HashSet<string>();
            foreach (var st in sp.Stages)
            {
                end = Mathf.Max(end, st.Delay + st.Dur);
                foreach (var m in st.Mods) notCopied.Add(m);
                bool pillar = !string.IsNullOrEmpty(sp.Pillar) && st.Spawn == "chaos_catastrophic_power_end";
                var spot = at;
                if (pillar)
                {
                    float a = pillars * 2.39996f, r = 6f + 24f * Mathf.Sqrt((pillars + 0.5f) / 30f);
                    spot = new Vector3(at.x + r * Mathf.Cos(a), 0f, at.z + r * Mathf.Sin(a));
                    StageHits.Add(new StageHit { At = spot, When = Time.time + st.Delay, Slot = s, K = 0, N = 1, St = st, Card = sp.Unit, PillarUnit = sp.Pillar, PillarNo = ++pillars });
                    if (st.Hi <= 0f) continue;
                }
                if (st.Hi <= 0f) continue;
                if (pillar) { pulses++; continue; }
                int n = 0;
                for (float t = 0f; n == 0 || (st.Refresh > 0f && st.Refresh < st.Dur && t < st.Dur - 0.001f); t += Mathf.Max(0.05f, st.Refresh)) n++;
                for (int k = 0; k < n; k++)
                    StageHits.Add(new StageHit { At = spot, When = Time.time + st.Delay + k * st.Refresh, Slot = s, K = k, N = n, St = st, Card = sp.Unit });
                pulses += n;
            }
            Eyes.Add(new EyeAt { Slot = s, At = at, Until = Time.time + end, Radius = 90f });
            _runEnd = Time.time + end; _runName = sp.Unit; _fpsBefore = FpsNow(); _fpsMin = 999f; _fpsSum = 0f; _fpsN = 0; _fpsNext = Time.time + 15f;
            Plugin.L.LogInfo($"uaport: superweapon: slot {s} {sp.Unit} cast at {at.x:0},{at.z:0} ({(sp.Aim == "building" ? "on " + home : sp.Aim == "caster" ? "by " + home : home + "'s rally point")}, {(at - hqPos).magnitude:0} m out): {sp.Stages.Count} stages over {end:0} s, {pulses} damaging pulses, {pillars} pillars; fps before {_fpsBefore:0}" +
                             (notCopied.Count > 0 ? $"; not copied: {string.Join(", ", notCopied)}" : ""));
        }
        sealed class EyeAt { public int Slot; public Vector3 At; public float Until, Radius, Next; public HashSet<int> Seen = new HashSet<int>(); }
        static readonly List<EyeAt> Eyes = new List<EyeAt>();
        internal static void Eye(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, int s, Spells.Spell sp, Vector3 cardAt)
        {
            KingArt.BattleLib.Production.RallyPosition rp = default; bool has = false;
            if (RiftPortal.HqAt(b, cardAt, out var hq, out var hqPos, "bdg_cha_hq"))
                try { has = b._productionSystem != null && b._productionSystem.TryGetRallyPoint(hq, out rp) && rp.Exists; } catch { }
            Vector3 at = default; bool rallyAim = has;
            if (has) at = Vectrics.Vector2DUtil.ToVector3(rp.Position, 0f);
            else if (PackAI.Drives(s) && DensestFoe(b, sl, Mathf.Max(10f, sp.Radius), out at)) has = true;
            if (!has) { Plugin.L.LogInfo($"uaport: strikes: slot {s} {sp.Unit}: no rally point on the Chaos HQ to aim at (set one with the HQ selected) - free card, nothing spent"); return; }
            LastCast[(s, sp.Unit)] = Time.time;
            Eyes.Add(new EyeAt { Slot = s, At = at, Until = Time.time + Mathf.Max(1f, sp.Duration), Radius = sp.Radius });
            Plugin.L.LogInfo($"uaport: strikes: slot {s} Eye of the Warp opens at {at.x:0},{at.z:0} ({(rallyAim ? "the Chaos HQ's rally point" : "AI aim: the densest enemy group")}, {(at - hqPos).magnitude:0} m out): enemies within {sp.Radius:0} m revealed for {sp.Duration:0} s");
        }
        static int VetOf(KingArt.BattleLib.Battle b, int id)
        {
            try { var vs = b._veterancySystem; KingArt.BattleLib.Public.Veterancy.VeterancyId vid; if (vs != null && vs.HasVeterancy(id, out vid) && vs.TryGetLevel(vid, out var lvl, out var mx)) return lvl; } catch { }
            return 0;
        }
        internal static bool AiReady(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, Spells.Spell sp, float reach)
        {
            if (!Enabled || RechargeLeft((int)sl, sp) > 0f) return false;
            var casters = Casters(b, sl, sp);
            if (casters.Count == 0) return false;
            var bps = b._battleParticipantSystem;
            var foes = UnitsWhere(b, e => { try { return bps.IsEnemy(sl, (KingArt.BattleLib.Factions.BattleSlotId)e); } catch { return e != (int)sl; } });
            float r2 = reach * reach;
            return casters.Any(c => foes.Any(f => (f.pos - c.pos).sqrMagnitude <= r2));
        }
        internal static bool AnyFoe(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl)
        {
            var bps = b._battleParticipantSystem;
            return UnitsWhere(b, e => { try { return bps.IsEnemy(sl, (KingArt.BattleLib.Factions.BattleSlotId)e); } catch { return e != (int)sl; } }).Count > 0;
        }
        internal static bool DensestFoe(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, float radius, out Vector3 at)
        {
            at = default;
            var bps = b._battleParticipantSystem;
            var foes = UnitsWhere(b, e => { try { return bps.IsEnemy(sl, (KingArt.BattleLib.Factions.BattleSlotId)e); } catch { return e != (int)sl; } })
                           .Where(u => !Spells.ByUnit.ContainsKey(u.ident)).ToList();
            float r2 = radius * radius; int best = 0;
            foreach (var f in foes)
            {
                int n = foes.Count(v => (v.pos - f.pos).sqrMagnitude <= r2);
                if (n > best) { best = n; at = f.pos; }
            }
            return best > 0;
        }
        internal static List<(int id, string ident, Vector3 pos)> Casters(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, Spells.Spell sp)
            => Spells.UnitsOf(b, sl).Where(u => sp.Near.Contains(u.ident) && (sp.MinVet <= 0 || CommanderRules.LevelGated(CommanderRules.CardTopics(sp.Unit)) || VetOf(b, u.id) >= sp.MinVet)).ToList();
        static List<(int id, string ident, Vector3 pos, int slot)> UnitsWhere(KingArt.BattleLib.Battle b, Func<int, bool> slotOk)
        {
            var res = new List<(int, string, Vector3, int)>();
            var bps = b._battleParticipantSystem; if (bps == null) return res;
            for (int e = 1; e <= 8; e++)
            {
                var el = (KingArt.BattleLib.Factions.BattleSlotId)e;
                try { if (!bps.IsBattleSlotIdValid(el) || !slotOk(e)) continue; } catch { continue; }
                foreach (var u in Spells.UnitsOf(b, el)) res.Add((u.id, u.ident, u.pos, e));
            }
            return res;
        }
        internal static void Cast(KingArt.BattleLib.Battle b, KingArt.BattleLib.Factions.BattleSlotId sl, int s, Spells.Spell sp)
        {
            var bps = b._battleParticipantSystem;
            var casters = Casters(b, sl, sp);
            var foes = UnitsWhere(b, e => { try { return bps.IsEnemy(sl, (KingArt.BattleLib.Factions.BattleSlotId)e); } catch { return e != s; } });
            float r2 = sp.Radius * sp.Radius, g2 = sp.Range * sp.Range;
            var friends = sp.Filter == "all" ? UnitsWhere(b, e => { try { return bps.IsSelfOrAlly(sl, (KingArt.BattleLib.Factions.BattleSlotId)e); } catch { return e == s; } })
                                                .Where(u => !Spells.ByUnit.ContainsKey(u.ident)).ToList() : new List<(int, string, Vector3, int)>();
            (int id, string ident, Vector3 pos) bestC = default; Vector3 bestAt = default; int bestN = 0; float bestScore = float.MinValue; int bestFid = -1;
            if (sp.Self)
                foreach (var c in casters)
                {
                    int n = foes.Count(v => (v.pos - c.pos).sqrMagnitude <= r2);
                    if (n > 0 && n > bestScore) { bestScore = n; bestN = n; bestC = c; bestAt = c.pos; }
                }
            foreach (var c in sp.Self ? new List<(int id, string ident, Vector3 pos)>() : casters)
                foreach (var f in foes.Where(f => (f.pos - c.pos).sqrMagnitude <= g2))
                {
                    int n = foes.Count(v => (v.pos - f.pos).sqrMagnitude <= r2);
                    float rs = sp.Radius + (sp.Filter == "all" ? sp.Scatter : 0f), rs2 = rs * rs;
                    bool spareC = FollowSpare && sp.SpareCaster;
                    int own = friends.Count(v => (v.Item3 - f.pos).sqrMagnitude <= rs2 && !(spareC && v.Item1 == c.id));
                    bool casterIn = sp.Filter == "all" && (c.pos - f.pos).sqrMagnitude <= rs2;
                    if (casterIn && !spareC) continue;
                    float score = n - own;
                    if (n > 0 && score > bestScore) { bestScore = score; bestN = n; bestC = c; bestAt = f.pos; bestFid = f.id; }
                }
            if (bestN == 0)
            {
                var rs = b._resourceSystem; var why = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
                rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition) + sp.R);
                rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power) + sp.P);
                Plugin.L.LogInfo($"uaport: strikes: slot {s} {sp.Unit}: no enemy within {sp.Range:0} m of a {string.Join("/", sp.Near.Select(x => x.Replace("unit_", "")))}{(sp.MinVet > 0 && !CommanderRules.LevelGated(CommanderRules.CardTopics(sp.Unit)) ? $" at veterancy {sp.MinVet}+" : "")} - refunded");
                return;
            }
            LastCast[(s, sp.Unit)] = Time.time;
            CastInfo[(s, sp.Unit)] = (bestFid, bestC.id);
            if (sp.Backfire > 0f && sp.Delays.Length > 0) Backfires.Add((bestC.id, Time.time + sp.Delays[0], sp.Backfire, sp.Unit));
            for (int k = 0; k < sp.Delays.Length; k++)
            {
                var at = bestAt;
                if (sp.Scatter > 0f) { double a = Rng.NextDouble() * Math.PI * 2, d = Math.Sqrt(Rng.NextDouble()) * sp.Scatter; at = new Vector3(at.x + (float)(d * Math.Cos(a)), 0f, at.z + (float)(d * Math.Sin(a))); }
                Hits.Add((at, Time.time + sp.Delays[k], s, sp, k));
            }
            float hi = sp.Dmg.Length > 0 ? sp.Dmg[0] : 0f, lo = sp.Dmg.Length > 1 ? sp.Dmg[1] : hi;
            Plugin.L.LogInfo($"uaport: strikes: slot {s} {sp.Unit} from {bestC.ident.Replace("unit_", "")} #{bestC.id} at {bestAt.x:0},{bestAt.z:0} ({(bestC.pos - bestAt).magnitude:0} m out, {bestN} enemy squad(s) in {sp.Radius:0} m): {sp.Delays.Length} hit(s) over {sp.Delays.LastOrDefault():0.0} s, {hi:0}{(lo != hi ? $" to {lo:0}" : "")} in {sp.Radius:0} m, {(sp.Filter == "all" ? "everyone inside" : "enemies only")}");
        }
        internal static void Tick()
        {
            var b = KingArt.BattleLib.Battle.Instance;
            if (b == null) { Hits.Clear(); Finish.Clear(); return; }
            if (b.Pointer != _battle) { _battle = b.Pointer; Hits.Clear(); Finish.Clear(); LastCast.Clear(); Eyes.Clear(); Backfires.Clear(); StageHits.Clear(); _runEnd = 0f; }
            FpsWin.Enqueue(Time.unscaledDeltaTime); while (FpsWin.Count > 120) FpsWin.Dequeue();
            if (Time.time >= _fpsFlagNext)
            {
                _fpsFlagNext = Time.time + 10f;
                try { if (File.Exists(Path.Combine(BepInEx.Paths.BepInExRootPath, "testrig", "fps.flag"))) Plugin.L.LogInfo($"uaport: fps: {FpsNow():0} (units on the map {Spells.UnitsOf(b, (KingArt.BattleLib.Factions.BattleSlotId)1).Count} slot 1)"); } catch { }
            }
            if (_runEnd > 0f)
            {
                float f = FpsNow(); _fpsMin = Mathf.Min(_fpsMin, f); _fpsSum += f; _fpsN++;
                if (Time.time >= _fpsNext) { _fpsNext = Time.time + 15f; Plugin.L.LogInfo($"uaport: superweapon: {_runName} fps now {f:0} (before {_fpsBefore:0}, lowest so far {_fpsMin:0})"); }
                if (Time.time > _runEnd) { Plugin.L.LogInfo($"uaport: superweapon: {_runName} finished: fps before {_fpsBefore:0}, average during {(_fpsN > 0 ? _fpsSum / _fpsN : 0):0}, lowest {_fpsMin:0}{(_fpsBefore > 0 && _fpsMin < _fpsBefore * 2f / 3f ? " - DROP OVER A THIRD (B1)" : "")}"); _runEnd = 0f; }
            }
            if (Hits.Count == 0 && Finish.Count == 0 && Eyes.Count == 0 && Backfires.Count == 0 && StageHits.Count == 0) return;
            for (int i = Backfires.Count - 1; i >= 0; i--)
            {
                if (Time.time < Backfires[i].when) continue;
                var bf = Backfires[i]; Backfires.RemoveAt(i);
                if (Damage(b, bf.id, bf.dmg, out var bb, out var ba)) Plugin.L.LogInfo($"uaport: strikes: {bf.what} backfires on its caster #{bf.id}: {bb:0} -> {ba:0} (UA: {bf.dmg:0})");
            }
            var us = b._unitSystem; var bps = b._battleParticipantSystem;
            if (us == null || bps == null) return;
            for (int i = Eyes.Count - 1; i >= 0; i--)
            {
                var ey = Eyes[i];
                if (Time.time > ey.Until) { Eyes.RemoveAt(i); Plugin.L.LogInfo($"uaport: strikes: slot {ey.Slot} Eye of the Warp at {ey.At.x:0},{ey.At.z:0} closed: {ey.Seen.Count} enemy squad(s) revealed in all"); continue; }
                if (Time.time < ey.Next) continue;
                ey.Next = Time.time + 0.5f;
                var own = (KingArt.BattleLib.Factions.BattleSlotId)ey.Slot;
                foreach (var u in UnitsWhere(b, e => { try { return bps.IsEnemy(own, (KingArt.BattleLib.Factions.BattleSlotId)e); } catch { return false; } }))
                {
                    if ((u.pos - ey.At).sqrMagnitude > ey.Radius * ey.Radius) continue;
                    try
                    {
                        float pct; KingArt.BattleLib.Combat.DamageModelId dm;
                        if (KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.TryGetEntityHealthPercentage(b._combatSystem, u.id, out pct, out dm))
                        { b._combatSystem.RevealUnit(dm, 30, true); if (ey.Seen.Add(u.id)) Plugin.L.LogInfo($"uaport: strikes: Eye of the Warp reveals {u.ident.Replace("unit_", "")} #{u.id} ({(u.pos - ey.At).magnitude:0} m from the eye)"); }
                    }
                    catch { }
                }
            }
            var game = KingArt.GameCore.ServiceLocator.GetService<KingArt.GameLib.Game>();
            for (int i = Finish.Count - 1; i >= 0; i--)
            {
                if (Time.time < Finish[i].when) continue;
                int fid = Finish[i].id; Finish.RemoveAt(i);
                try { KingArt.BattleLib.Entities.Unit fu; if (us.TryGetUnit(fid, out fu) && fu != null && fu.MemberCount > 0) game?.RemoveUnit(fid); } catch { }
            }
            for (int i = StageHits.Count - 1; i >= 0; i--)
            {
                var sh = StageHits[i];
                if (Time.time < sh.When) continue;
                StageHits.RemoveAt(i);
                var stg = sh.St; var owner = (KingArt.BattleLib.Factions.BattleSlotId)sh.Slot;
                if (sh.K == 0 || stg.Hi > 0f) AbilityFx.Land(sh.Card, sh.At, Mathf.Max(2f, stg.Radius));
                if (sh.PillarUnit != null)
                {
                    try
                    {
                        var p2 = Ground.FlatSpot(b._navigationSystem, sh.At, 2f, 1.5f, 12f);
                        if (sh.PillarUnit.StartsWith("bdg_"))
                            game?.SpawnStructure(sh.PillarUnit, owner, KingArt.BattleLib.Systems.StructurePhaseSpawnOption.FinishedStructure, Vectrics.Vector2DUtil.ToVector2D(p2), 0f);
                        else
                            game?.SpawnUnit(sh.PillarUnit, owner, -1, Vectrics.Vector2DUtil.ToVector2D(p2), 0f, 2f, KingArt.BattleLib.Messages.Public.EntitySpawnedSource.Debug, 1f);
                        sh.At = p2;
                    }
                    catch { }
                    if (sh.PillarNo == 1 || sh.PillarNo == 30) Plugin.L.LogInfo($"uaport: superweapon: {sh.Card} pillar {sh.PillarNo}/30 rises at {sh.At.x:0},{sh.At.z:0}");
                    if (stg.Hi <= 0f) continue;
                }
                if (stg.Filter == "own" || stg.Hi <= 0f) continue;
                var victims = UnitsWhere(b, e => stg.Filter == "all" || bps.IsEnemy(owner, (KingArt.BattleLib.Factions.BattleSlotId)e))
                              .Where(u => (u.pos - sh.At).sqrMagnitude <= stg.Radius * stg.Radius && !Spells.ByUnit.ContainsKey(u.ident) && u.ident != sh.PillarUnit && u.ident != "unit_cha_warp_pillar").ToList();
                int hit = 0; var sample = new List<string>();
                foreach (var u in victims)
                {
                    if (stg.Only == "infantry" || stg.Only == "vehicle")
                    {
                        bool veh = false;
                        try { KingArt.BattleLib.Entities.Unit vu; if (us.TryGetUnit(u.id, out vu) && vu != null) veh = vu.HasVehicleMember(); } catch { }
                        if ((stg.Only == "vehicle") != veh) continue;
                    }
                    float dd = Mathf.Lerp(stg.Hi, stg.Lo, Mathf.Clamp01((u.pos - sh.At).magnitude / Mathf.Max(0.1f, stg.Radius)));
                    if (Damage(b, u.id, dd, out var hb, out var ha)) { hit++; if (sample.Count < 2) sample.Add($"{u.ident.Replace("unit_", "")}#{u.id} {hb:0}->{ha:0}"); }
                }
                if (!string.IsNullOrEmpty(stg.SpawnSid) && sh.K == 0)
                {
                    try
                    {
                        var gp = Ground.FlatSpot(b._navigationSystem, sh.At, 8f, 1.5f, 20f);
                        game?.SpawnStructure(stg.SpawnSid, owner, KingArt.BattleLib.Systems.StructurePhaseSpawnOption.FinishedStructure, Vectrics.Vector2DUtil.ToVector2D(gp), 0f);
                        Plugin.L.LogInfo($"uaport: superweapon: {sh.Card} raises {stg.SpawnSid} at {gp.x:0},{gp.z:0}");
                    }
                    catch (Exception e) { Plugin.L.LogWarning($"uaport: superweapon: {sh.Card} could not raise {stg.SpawnSid}: {e.Message}"); }
                }
                string sn = stg.Name.Replace("chaos_warp_storm_super", "").Replace("daemons_planetary_exterminator", "exterminator").Replace("_world_end", "world_end").TrimStart('_');
                if (sh.K == 0 || sh.K == sh.N - 1 || hit > 0) Plugin.L.LogInfo($"uaport: superweapon: {sh.Card} stage {sn} pulse {sh.K + 1}/{sh.N} ({stg.Radius:0} m, {stg.Hi:0}->{stg.Lo:0}, {stg.Filter}): {hit} squad(s){(sample.Count > 0 ? " | " + string.Join(", ", sample) : "")}");
            }
            for (int i = Hits.Count - 1; i >= 0; i--)
            {
                var h = Hits[i];
                if (Time.time < h.when) continue;
                Hits.RemoveAt(i);
                var sp = h.sp; var own = (KingArt.BattleLib.Factions.BattleSlotId)h.slot;
                int spare = -1;
                if (FollowSpare && (sp.Follow || sp.SpareCaster) && CastInfo.TryGetValue((h.slot, sp.Unit), out var ci))
                {
                    if (sp.SpareCaster) spare = ci.caster;
                    if (sp.Follow && ci.target >= 0) { var tu = UnitsWhere(b, e => true).FirstOrDefault(u => u.id == ci.target); if (tu.ident != null) h.at = tu.pos; }
                }
                float hi = sp.Dmg.Length > 0 ? sp.Dmg[0] : 0f, lo = sp.Dmg.Length > 1 ? sp.Dmg[1] : hi;
                float hr = sp.Radii.Length > h.k ? sp.Radii[h.k] : sp.Radius;
                AbilityFx.Land(sp.Unit, h.at, hr);
                var inside = UnitsWhere(b, e => sp.Filter == "all" || bps.IsEnemy(own, (KingArt.BattleLib.Factions.BattleSlotId)e))
                             .Where(u => (u.pos - h.at).sqrMagnitude <= hr * hr && !Spells.ByUnit.ContainsKey(u.ident) && u.id != spare).ToList();
                int squads = 0, vehicles = 0; float total = 0f; var seen = new List<string>();
                foreach (var u in inside)
                {
                    float d = (u.pos - h.at).magnitude, dmg = Mathf.Lerp(hi, lo, Mathf.Clamp01(d / Mathf.Max(0.1f, hr)));
                    try
                    {
                        KingArt.BattleLib.Entities.Unit uu; if (!us.TryGetUnit(u.id, out uu) || uu == null || uu.MemberCount <= 0) continue;
                        float pct; KingArt.BattleLib.Combat.DamageModelId dm;
                        if (!KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.TryGetEntityHealthPercentage(b._combatSystem, u.id, out pct, out dm)) continue;
                        float scale = pct > 1.5f ? 100f : 1f, max = 1f;
                        if (us.TryGetUnitId(u.id, out var uid)) { var sd = us.GetUnitData(uid); if (sd != null) max = Mathf.Max(1f, sd.GetMaxHealth()); }
                        float before = KingArt.BattleLib.AI.Skirmish.AiUtils.GetHealth(u.id);
                        float next = pct - scale * dmg * uu.MemberCount / max;
                        KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.SetHealthPercent(u.id, Mathf.Max(0f, next));
                        if (next <= 0f) Finish.Add((u.id, Time.time + 0.5f));
                        float after = KingArt.BattleLib.AI.Skirmish.AiUtils.GetHealth(u.id);
                        if (uu.HasVehicleMember()) vehicles++;
                        squads++; total += dmg;
                        if (seen.Count < 4) seen.Add($"{u.ident.Replace("unit_", "")}#{u.id} {before:0}->{after:0}");
                    }
                    catch (Exception e) { if (seen.Count < 4) seen.Add("error " + e.Message); }
                }
                Plugin.L.LogInfo($"uaport: strikes: slot {h.slot} {sp.Unit} hit {h.k + 1}/{sp.Delays.Length} at {h.at.x:0},{h.at.z:0}: {squads} squad(s) hit ({vehicles} vehicle(s)), {(squads > 0 ? total / squads : 0):0} per model on average{(seen.Count > 0 ? " | " + string.Join(", ", seen) : "")}");
            }
        }
    }
    internal static class Worship
    {
        internal static bool Enabled = true;
        static readonly Dictionary<string, Dictionary<string, float>> ByResearch = new Dictionary<string, Dictionary<string, float>>();
        static readonly HashSet<string> Said = new HashSet<string>();
        static IntPtr _battle; static float _next;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("worship", out var w)) return;
            foreach (var kv in w.EnumerateObject())
            {
                var d = new Dictionary<string, float>();
                foreach (var r in kv.Value.EnumerateArray()) { var u = r.GetProperty("unit").GetString(); var f = r.GetProperty("factor").GetSingle(); if (!d.ContainsKey(u) || f < d[u]) d[u] = f; }
                ByResearch[kv.Name] = d;
            }
            Plugin.L.LogInfo($"uaport: worship: {ByResearch.Count} worship researches, {ByResearch.Values.Sum(x => x.Count)} capped unit kinds");
        }
        internal static void Tick()
        {
            if (!Enabled || ByResearch.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; Said.Clear(); }
            if (Time.time < _next) return;
            _next = Time.time + 0.5f;
            var bps = b._battleParticipantSystem; var rsys = b._researchSystem;
            if (bps == null || rsys == null) return;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                var caps = new Dictionary<string, float>();
                foreach (var kv in ByResearch)
                {
                    bool done = false; try { done = rsys.IsResearched(sl, kv.Key); } catch { }
                    if (!done) continue;
                    foreach (var u in kv.Value) if (!caps.ContainsKey(u.Key) || u.Value < caps[u.Key]) caps[u.Key] = u.Value;
                    if (Said.Add($"{s}|{kv.Key}")) Plugin.L.LogInfo($"uaport: worship: slot {s} worships with {kv.Key}: {string.Join(", ", kv.Value.Select(x => x.Key.Replace("unit_dae_", "") + " x" + x.Value.ToString("0.##")))}");
                }
                if (caps.Count == 0) continue;
                foreach (var u in Spells.UnitsOf(b, sl))
                {
                    if (!caps.TryGetValue(u.ident, out var f)) continue;
                    try
                    {
                        float pct; KingArt.BattleLib.Combat.DamageModelId dm;
                        if (!KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.TryGetEntityHealthPercentage(b._combatSystem, u.id, out pct, out dm)) continue;
                        float scale = pct > 1.5f ? 100f : 1f, cap = f * scale;
                        if (pct <= cap + 0.002f * scale) continue;
                        float before = KingArt.BattleLib.AI.Skirmish.AiUtils.GetHealth(u.id);
                        KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.SetHealthPercent(u.id, cap);
                        if (Said.Add($"{s}|unit|{u.id}"))
                        {
                            KingArt.BattleLib.Entities.Unit uu; int alive = -1; try { if (b._unitSystem.TryGetUnit(u.id, out uu) && uu != null) alive = uu.MemberCount; } catch { }
                            Plugin.L.LogInfo($"uaport: worship: slot {s} {u.ident.Replace("unit_", "")} #{u.id} held at x{f:0.##}: {before:0} -> {KingArt.BattleLib.AI.Skirmish.AiUtils.GetHealth(u.id):0} ({alive} models)");
                        }
                    }
                    catch { }
                }
            }
        }
    }
    internal static class Auras
    {
        internal static bool Enabled = true;
        sealed class A { public string Name, Research = ""; public string[] Buildings = new string[0], Units = new string[0], Requires = new string[0]; public int MinVet; public float Radius, Hi, Lo, Every = 1f; public int Pulses, Hits; public float Next; }
        static readonly List<A> List = new List<A>();
        static IntPtr _battle; static float _next, _report;
        internal static void Load(System.Text.Json.JsonElement root)
        {
            if (!root.TryGetProperty("auras", out var arr)) return;
            foreach (var e in arr.EnumerateArray())
            {
                var d = e.GetProperty("dmg").EnumerateArray().Select(x => x.GetSingle()).ToArray();
                List.Add(new A
                {
                    Name = e.GetProperty("name").GetString(), Radius = e.GetProperty("radius").GetSingle(), Hi = d[0], Lo = d.Length > 1 ? d[1] : d[0],
                    Every = e.TryGetProperty("every", out var ev) ? ev.GetSingle() : 1f, MinVet = e.TryGetProperty("minvet", out var mv) ? mv.GetInt32() : 0,
                    Research = e.TryGetProperty("research", out var rs) ? rs.GetString() : "",
                    Requires = e.TryGetProperty("requires", out var rq) && rq.ValueKind == System.Text.Json.JsonValueKind.Array ? rq.EnumerateArray().Select(x => x.GetString()).ToArray() : new string[0],
                    Buildings = e.TryGetProperty("buildings", out var bl) ? bl.EnumerateArray().Select(x => x.GetString()).ToArray() : new string[0],
                    Units = e.TryGetProperty("units", out var ul) ? ul.EnumerateArray().Select(x => x.GetString()).ToArray() : new string[0],
                });
            }
            Plugin.L.LogInfo($"uaport: auras: {List.Count} always-on auras ({string.Join(", ", List.Select(x => x.Name))})");
        }
        static int VetOf(KingArt.BattleLib.Battle b, int id)
        {
            try { var vs = b._veterancySystem; KingArt.BattleLib.Public.Veterancy.VeterancyId vid; if (vs != null && vs.HasVeterancy(id, out vid) && vs.TryGetLevel(vid, out var lvl, out var mx)) return lvl; } catch { }
            return 0;
        }
        internal static void Tick()
        {
            if (!Enabled || List.Count == 0) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b == null) return;
            if (b.Pointer != _battle) { _battle = b.Pointer; foreach (var a in List) { a.Pulses = 0; a.Hits = 0; a.Next = 0f; } _report = Time.time + 15f; }
            if (Time.time < _next) return;
            _next = Time.time + 0.25f;
            var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var bps = b._battleParticipantSystem; var rsys = b._researchSystem;
            if (bps == null) return;
            foreach (var a in List)
            {
                if (Time.time < a.Next) continue;
                a.Next = Time.time + a.Every;
                for (int s = 1; s <= 8; s++)
                {
                    var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                    try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                    if (!string.IsNullOrEmpty(a.Research)) { bool done = false; try { done = rsys != null && rsys.IsResearched(sl, a.Research); } catch { } if (!done) continue; }
                    if (a.Requires.Length > 0) { bool all = false; try { all = rsys != null && a.Requires.All(q => rsys.IsResearched(sl, q)); } catch { } if (!all) continue; }
                    var sources = new List<Vector3>(); var reach = new List<float>();
                    if (a.Buildings.Length > 0 && ss != null)
                    {
                        var ids = new Il2CppSystem.Collections.Generic.List<int>();
                        try { ss.GetBattleSlotStructuresEntityIds(sl, ids); } catch { }
                        for (int i = 0; i < ids.Count; i++)
                        {
                            try
                            {
                                if (!ss._entityIdToStructureId.TryGetValue(ids[i], out var sid)) continue;
                                string ident = ss.GetIdentifier(sid);
                                if (ident == null || !a.Buildings.Any(p => ident.StartsWith(p))) continue;
                                if (ss.GetCurrentPhase(sid).ToString() != "FinishedStructure") continue;
                                sources.Add(Vectrics.Vector2DUtil.ToVector3(ss.GetStructurePosition(sid), 0f)); reach.Add(a.Radius + 8f);
                            }
                            catch { }
                        }
                    }
                    if (a.Units.Length > 0)
                        foreach (var u in Spells.UnitsOf(b, sl))
                            if (a.Units.Contains(u.ident) && (a.MinVet <= 0 || CommanderRules.LevelGated(a.Requires.Append(a.Research)) || VetOf(b, u.id) >= a.MinVet)) { sources.Add(u.pos); reach.Add(a.Radius); }
                    if (sources.Count == 0) continue;
                    var foes = new List<(int id, string ident, Vector3 pos)>();
                    for (int e = 1; e <= 8; e++)
                    {
                        var el = (KingArt.BattleLib.Factions.BattleSlotId)e;
                        try { if (!bps.IsBattleSlotIdValid(el) || !bps.IsEnemy(sl, el)) continue; } catch { continue; }
                        foes.AddRange(Spells.UnitsOf(b, el));
                    }
                    for (int si = 0; si < sources.Count; si++)
                    {
                        var src = sources[si]; float rr = reach[si];
                        a.Pulses++;
                        foreach (var f in foes)
                        {
                            float d = (f.pos - src).magnitude; if (d > rr) continue;
                            if (Barrage.Damage(b, f.id, Mathf.Lerp(a.Hi, a.Lo, d / rr), out var hb, out var ha))
                            {
                                a.Hits++;
                                if (a.Hits <= 2) Plugin.L.LogInfo($"uaport: auras: slot {s} {a.Name} at {src.x:0},{src.z:0} hits {f.ident.Replace("unit_", "")}#{f.id} {hb:0}->{ha:0} ({d:0} m)");
                            }
                        }
                    }
                }
            }
            if (Time.time > _report)
            {
                _report = Time.time + 15f;
                var busy = List.Where(x => x.Pulses > 0).ToList();
                if (busy.Count > 0) Plugin.L.LogInfo("uaport: auras: " + string.Join("; ", busy.Select(x => $"{x.Name} {x.Pulses} pulses, {x.Hits} hits")));
            }
        }
    }
    internal static class TurretStorm
    {
        internal static bool NeedsAddon = true;
        static readonly HashSet<int> SaidLocked = new HashSet<int>();
        internal static bool Enabled = true;
        const float Radius = 30f, Every = 7f, FirstAfter = 12f, Hi = 65f, Lo = 35f;
        static readonly Dictionary<int, float> NextPulse = new Dictionary<int, float>();
        static readonly HashSet<string> SaidPhase = new HashSet<string>();
        static IntPtr _battle; static float _next; static int _pulses;
        internal static void Tick()
        {
            if (!Enabled) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b == null) { NextPulse.Clear(); return; }
            if (b.Pointer != _battle) { _battle = b.Pointer; NextPulse.Clear(); _pulses = 0; }
            if (Time.time < _next) return;
            _next = Time.time + 0.5f;
            var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var bps = b._battleParticipantSystem;
            if (ss == null || bps == null) return;
            for (int s = 1; s <= 8; s++)
            {
                var sl = (KingArt.BattleLib.Factions.BattleSlotId)s;
                try { if (!bps.IsBattleSlotIdValid(sl) || (int)bps.GetFaction(sl) != ChaosPaint.ChaosFaction) continue; } catch { continue; }
                if (NeedsAddon)
                {
                    bool open = false; try { open = b._researchSystem != null && b._researchSystem.IsResearched(sl, "res_cha_turret_warpstorm"); } catch { }
                    if (!open) { if (SaidLocked.Add(s)) Plugin.L.LogInfo($"uaport: turret storm: slot {s} waits for UA's Mini Warp Storm add-on (res_cha_turret_warpstorm)"); continue; }
                    if (SaidLocked.Remove(s)) Plugin.L.LogInfo($"uaport: turret storm: slot {s} has the Mini Warp Storm add-on - the Daemon turrets' storm is on");
                }
                var ids = new Il2CppSystem.Collections.Generic.List<int>();
                try { ss.GetBattleSlotStructuresEntityIds(sl, ids); } catch { continue; }
                for (int i = 0; i < ids.Count; i++)
                {
                    int eid = ids[i];
                    try
                    {
                        if (!ss._entityIdToStructureId.TryGetValue(eid, out var sid)) continue;
                        string ident = ss.GetIdentifier(sid);
                        if (ident == null || !ident.StartsWith("bdg_dae_turret")) continue;
                        string phase = ss.GetCurrentPhase(sid).ToString();
                        if (SaidPhase.Add(phase)) Plugin.L.LogInfo($"uaport: turret storm: a Daemon turret in phase '{phase}'");
                        if (phase.Contains("Construct") || phase.Contains("Blueprint") || phase.Contains("Plac")) { NextPulse.Remove(eid); continue; }
                        if (!NextPulse.TryGetValue(eid, out var due)) { NextPulse[eid] = Time.time + FirstAfter; continue; }
                        if (Time.time < due) continue;
                        NextPulse[eid] = Time.time + Every;
                        var at = Vectrics.Vector2DUtil.ToVector3(ss.GetStructurePosition(sid), 0f);
                        int hit = 0; var seen = new List<string>();
                        for (int e = 1; e <= 8; e++)
                        {
                            var el = (KingArt.BattleLib.Factions.BattleSlotId)e;
                            try { if (!bps.IsBattleSlotIdValid(el) || !bps.IsEnemy(sl, el)) continue; } catch { continue; }
                            foreach (var u in Spells.UnitsOf(b, el))
                            {
                                float d = (u.pos - at).magnitude; if (d > Radius) continue;
                                if (Barrage.Damage(b, u.id, Mathf.Lerp(Hi, Lo, d / Radius), out var hb, out var ha)) { hit++; if (seen.Count < 3) seen.Add($"{u.ident.Replace("unit_", "")}#{u.id} {hb:0}->{ha:0}"); }
                            }
                        }
                        _pulses++;
                        if (hit > 0 || _pulses <= 3) Plugin.L.LogInfo($"uaport: turret storm: slot {s} turret #{eid} pulse at {at.x:0},{at.z:0}: {hit} enemy squad(s) within {Radius:0} m{(seen.Count > 0 ? " | " + string.Join(", ", seen) : "")}");
                    }
                    catch { }
                }
            }
        }
    }
    internal static class RiftPortal
    {
        internal static bool Enabled = true;
        internal const string Unit = "unit_dae_rift_portal";
        sealed class Rift { public int Slot; public float Born, Decay, LastDrain, Drained, MaxHp = 300f, Scale = -1f; public Vector3 At; public bool Still, SaidMove, SaidHp; public int Moves; }
        static readonly Dictionary<(int, string), float> LastCast = new Dictionary<(int, string), float>();
        static readonly List<(int slot, Vector3 at, float when, float decay)> Pending = new List<(int, Vector3, float, float)>();
        static readonly Dictionary<int, Rift> Rifts = new Dictionary<int, Rift>();
        static readonly HashSet<int> Spun = new HashSet<int>();
        static IntPtr _battle; static float _next;
        internal const int Spots = 4; const float EnterRadius = 8f, StillFor = 1.5f;
        static readonly Dictionary<int, List<(string ident, int vet)>> Held = new Dictionary<int, List<(string, int)>>();
        static readonly Dictionary<int, (Vector3 pos, float since)> Still = new Dictionary<int, (Vector3, float)>();
        static readonly Dictionary<int, float> Immune = new Dictionary<int, float>();
        static readonly Dictionary<int, float> Outside = new Dictionary<int, float>();
        static readonly List<(int slot, string ident, Vector3 at, int vet, float when)> Restores = new List<(int, string, Vector3, int, float)>();
        internal static string WhyNoRelease(int slot)
        {
            if (!Held.TryGetValue(slot, out var h) || h.Count == 0) return "no squad is in the rift";
            if (!Rifts.Values.Any(r => r.Slot == slot)) return "no rift is open";
            return null;
        }
        internal static void Release(KingArt.BattleLib.Battle b, KingArt.GameLib.Game game, KingArt.BattleLib.Factions.BattleSlotId sl, int s, string why, Vector3? at0 = null)
        {
            if (!Held.TryGetValue(s, out var held) || held.Count == 0) return;
            Vector3 at;
            if (at0.HasValue) at = at0.Value;
            else
            {
                var newest = Rifts.Values.Where(r => r.Slot == s).OrderByDescending(r => r.Born).FirstOrDefault();
                if (newest == null) { Plugin.L.LogInfo($"uaport: rift: slot {s} release - no rift open, {held.Count} squad(s) stay inside"); return; }
                at = newest.At;
            }
            var nav = b._navigationSystem;
            for (int k = 0; k < held.Count; k++)
            {
                float a = k * Mathf.PI * 2f / Math.Max(1, held.Count) + 0.4f, r = 7.5f;
                var p = Ground.FlatSpot(nav, new Vector3(at.x + r * Mathf.Cos(a), 0f, at.z + r * Mathf.Sin(a)), 3f, 0.8f, 20f);
                AbilityFx.Land("unit_dae_rift_release", p, 4f);
                game.SpawnUnit(held[k].ident, sl, -1, Vectrics.Vector2DUtil.ToVector2D(p), a, 2f, KingArt.BattleLib.Messages.Public.EntitySpawnedSource.Debug, 1f);
                Restores.Add((s, held[k].ident, p, held[k].vet, Time.time));
            }
            Plugin.L.LogInfo($"uaport: rift: slot {s} {held.Count} squad(s) come out at {at.x:0},{at.z:0} ({why}): {string.Join(", ", held.Select(h => h.ident.Replace("unit_", "") + (h.vet > 0 ? $" (veterancy {h.vet})" : "")))}");
            held.Clear();
        }
        internal static float RechargeLeft(int slot, Spells.Spell sp)
            => LastCast.TryGetValue((slot, sp.Unit), out var t) ? Mathf.Max(0f, t + sp.Recharge - Time.time) : 0f;
        internal static bool HqAt(KingArt.BattleLib.Battle b, Vector3 near, out int entity, out Vector3 pos, string prefix = "bdg_dae_hq")
        {
            entity = -1; pos = near; float best = 1e9f;
            var ss = b?._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>();
            if (ss == null) return false;
            var en = ss._entityIdToStructureId.GetEnumerator();
            while (en.MoveNext())
            {
                var sid = en.Current.Value; string ident = null;
                try { ident = ss.GetIdentifier(sid); } catch { }
                if (ident == null || !ident.StartsWith(prefix)) continue;
                var p3 = Vectrics.Vector2DUtil.ToVector3(ss.GetStructurePosition(sid), 0f);
                float d = (p3 - near).sqrMagnitude;
                if (d < best) { best = d; entity = en.Current.Key; pos = p3; }
            }
            return entity >= 0;
        }
        internal static void Open(KingArt.BattleLib.Battle b, KingArt.GameLib.Game game, KingArt.BattleLib.Factions.BattleSlotId sl, int s,
                                  Spells.Spell sp, Vector3 cardAt, List<(int id, string ident, Vector3 pos)> mine)
        {
            Vector3 want; string how;
            if (sp.Rally)
            {
                if (HqAt(b, cardAt, out var hqId, out var hqPos))
                {
                    KingArt.BattleLib.Production.RallyPosition rp = default;
                    bool has = false;
                    try { has = b._productionSystem != null && b._productionSystem.TryGetRallyPoint(hqId, out rp) && rp.Exists; } catch { }
                    if (has)
                    {
                        want = Vectrics.Vector2DUtil.ToVector3(rp.Position, 0f);
                        var off = want - hqPos; off.y = 0f;
                        how = $"the Daemon HQ's rally point ({off.magnitude:0} m out)";
                        if (off.magnitude > sp.Range) { want = hqPos + off.normalized * sp.Range; how += $", pulled in to UA's {sp.Range:0} m"; }
                    }
                    else
                    {
                        var dir = cardAt - hqPos; dir.y = 0f;
                        if (dir.sqrMagnitude < 0.01f) dir = new Vector3(0f, 0f, 1f);
                        want = hqPos + dir.normalized * 20f;
                        how = "20 m out of the Daemon HQ (no rally point set)";
                    }
                }
                else { want = cardAt; how = "the card (no Daemon HQ found)"; }
            }
            else
            {
                var home = cardAt;
                var caster = mine.Where(u => sp.Near.Contains(u.ident)).OrderByDescending(u => (u.pos - home).sqrMagnitude).FirstOrDefault();
                if (caster.ident == null)
                {
                    var rs = b._resourceSystem; var why = KingArt.BattleLib.Messages.Public.ResourceChangeReason.Scripting;
                    rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Requisition) + sp.R);
                    rs?.SetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power, why, rs.GetResource(sl, KingArt.BattleLib.Resources.ResourceType.Power) + sp.P);
                    Plugin.L.LogInfo($"uaport: rift: slot {s} {sp.Unit}: the caster is gone - refunded");
                    return;
                }
                var back = home - caster.pos; back.y = 0f;
                if (back.sqrMagnitude < 0.01f) back = new Vector3(0f, 0f, -1f);
                float off = Mathf.Min(12f, sp.Range);
                want = caster.pos + back.normalized * off;
                how = $"beside {caster.ident.Replace("unit_", "")} #{caster.id} ({off:0} m on its home side; UA range {sp.Range:0} m)";
            }
            var at = Ground.FlatSpot(b._navigationSystem, want, 5f, 1.2f, 30f);
            AbilityFx.Land(sp.Unit, at, 6f);
            game.SpawnUnit(Unit, sl, -1, Vectrics.Vector2DUtil.ToVector2D(at), 0f, 2f, KingArt.BattleLib.Messages.Public.EntitySpawnedSource.Debug, 1f);
            Pending.Add((s, at, Time.time, sp.Decay));
            LastCast[(s, sp.Unit)] = Time.time;
            Plugin.L.LogInfo($"uaport: rift: slot {s} {sp.Unit}: opening at {at.x:0},{at.z:0} - {how}; flat spot {(at - want).magnitude:0.0} m from the aim");
        }
        static KingArt.BattleLib.Data.VehicleSimulationData VehicleData(KingArt.BattleLib.Data.VehicleDataAmount vda)
        {
            if (vda == null) return null;
            foreach (var key in new[] { vda.MemberDataIdentifier, vda.VehicleDataIdentifier })
            {
                if (string.IsNullOrEmpty(key)) continue;
                KingArt.BattleLib.Data.IMemberSimulationData md;
                try { if (KingArt.BattleLib.Data.IMemberSimulationData.TryGet(key, out md) && md != null) { var vd = md.TryCast<KingArt.BattleLib.Data.VehicleSimulationData>(); if (vd != null) return vd; } } catch { }
            }
            return null;
        }
        static string Key(KingArt.BattleLib.Data.VehicleDataAmount vda) => vda == null ? "" : vda.VehicleDataIdentifier + "|" + vda.MemberDataIdentifier;
        static bool _pinned;
        static string Pin(KingArt.BattleLib.Data.VehicleSimulationData vd)
        {
            if (vd == null) return "no data";
            string was = $"IsImmobile {vd.IsImmobile}, motion {vd.MotionSpeed:0.##}, turn {vd.RotationSpeed:0.##}, body {vd.BodyLength:0.#} x {vd.BodyWidth:0.#} m";
            vd.IsImmobile = true; vd.MotionSpeed = 0.001f; vd.RotationSpeed = 0.001f;
            vd.BodyLength = 1f; vd.BodyWidth = 1f;
            return was + " -> immobile, 0.001, 0.001, body 1 x 1 m";
        }
        static void PinData()
        {
            _pinned = true;
            KingArt.BattleLib.Data.IMemberSimulationData md;
            try
            {
                if (KingArt.BattleLib.Data.IMemberSimulationData.TryGet(Unit + "_vehicle", out md) && md != null)
                    Plugin.L.LogInfo($"uaport: rift: vehicle data {Unit}_vehicle pinned at battle start ({Pin(md.TryCast<KingArt.BattleLib.Data.VehicleSimulationData>())})");
                else Plugin.L.LogInfo($"uaport: rift: vehicle data {Unit}_vehicle not found at battle start (pinned when a rift opens)");
                if (KingArt.BattleLib.Data.IMemberSimulationData.TryGet("unit_cha_warp_pillar_vehicle", out md) && md != null)
                    Plugin.L.LogInfo($"uaport: superweapon: pillar vehicle data pinned at battle start ({Pin(md.TryCast<KingArt.BattleLib.Data.VehicleSimulationData>())})");
            }
            catch (Exception e) { Plugin.L.LogWarning("uaport: rift: pin at battle start failed: " + e.Message); }
        }
        static HashSet<string> OtherVehicleData(KingArt.BattleLib.Battle b)
        {
            var set = new HashSet<string>();
            var us = b?._unitSystem; var bps = b?._battleParticipantSystem;
            if (us == null || bps == null) return set;
            for (int e = 1; e <= 8; e++)
            {
                var el = (KingArt.BattleLib.Factions.BattleSlotId)e;
                try { if (!bps.IsBattleSlotIdValid(el)) continue; } catch { continue; }
                foreach (var u in Spells.UnitsOf(b, el))
                {
                    if (u.ident == Unit) continue;
                    try
                    {
                        KingArt.BattleLib.Entities.Unit uu;
                        if (!us.TryGetUnit(u.id, out uu) || uu == null || uu.Data == null || uu.Data.Vehicles == null) continue;
                        for (int k = 0; k < uu.Data.Vehicles.Length; k++) if (uu.Data.Vehicles[k] != null) set.Add(Key(uu.Data.Vehicles[k]));
                    }
                    catch { }
                }
            }
            return set;
        }
        internal static void Frame(int uid, Transform model)
        {
            if (model == null || !Rifts.ContainsKey(uid) || !Spun.Add(uid)) return;
            RiftSpin.Add(model, Unit);
        }
        internal static void Tick()
        {
            if (!Enabled) return;
            var b = KingArt.BattleLib.Battle.Instance;
            if (b == null) { Rifts.Clear(); Pending.Clear(); return; }
            if (b.Pointer != _battle) { _battle = b.Pointer; Rifts.Clear(); Pending.Clear(); LastCast.Clear(); Spun.Clear(); Held.Clear(); Still.Clear(); Immune.Clear(); Restores.Clear(); Outside.Clear(); _pinned = false; }
            if (!_pinned && b._unitSystem != null) PinData();
            if (Time.time < _next || (Rifts.Count == 0 && Pending.Count == 0 && Restores.Count == 0)) return;
            _next = Time.time + 0.5f;
            var us = b._unitSystem; if (us == null) return;
            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                var pd = Pending[i];
                var hit = Spells.UnitsOf(b, (KingArt.BattleLib.Factions.BattleSlotId)pd.slot)
                                .Where(u => u.ident == Unit && !Rifts.ContainsKey(u.id) && (u.pos - pd.at).sqrMagnitude < 15f * 15f).ToList();
                if (hit.Count > 0)
                {
                    var r = hit[0];
                    Rifts[r.id] = new Rift { Slot = pd.slot, Born = Time.time, Decay = pd.decay, LastDrain = Time.time, At = r.pos };
                    Pending.RemoveAt(i);
                    int hp = -1;
                    try { if (us.TryGetUnitId(r.id, out var uid)) { var sd = us.GetUnitData(uid); if (sd != null) hp = sd.GetMaxHealth(); } } catch { }
                    if (hp > 0) Rifts[r.id].MaxHp = hp;
                    Plugin.L.LogInfo($"uaport: rift: #{r.id} open for slot {pd.slot} at {r.pos.x:0},{r.pos.z:0}: {hp} HP, drains {pd.decay:0.0} HP/s (closes in ~{(hp > 0 && pd.decay > 0 ? hp / pd.decay : 0):0} s), holds {Spots} squads per player");
                }
                else if (Time.time > pd.when + 10f) { Pending.RemoveAt(i); Plugin.L.LogWarning($"uaport: rift: the rift for slot {pd.slot} at {pd.at.x:0},{pd.at.z:0} never appeared"); }
            }
            foreach (var kv in Rifts.ToList())
            {
                var rf = kv.Value;
                KingArt.BattleLib.Entities.Unit u = null;
                bool alive = false;
                try { alive = us.TryGetUnit(kv.Key, out u) && u != null && u.MemberCount > 0; } catch { }
                if (!alive)
                {
                    Rifts.Remove(kv.Key);
                    Plugin.L.LogInfo($"uaport: rift: #{kv.Key} closed after {Time.time - rf.Born:0} s (drained {rf.Drained:0} HP)");
                    if (!Rifts.Values.Any(r => r.Slot == rf.Slot) && Held.TryGetValue(rf.Slot, out var hh) && hh.Count > 0)
                    {
                        var g2 = KingArt.GameCore.ServiceLocator.GetService<KingArt.GameLib.Game>();
                        if (g2 != null) Release(b, g2, (KingArt.BattleLib.Factions.BattleSlotId)rf.Slot, rf.Slot, "the last rift closed", rf.At);
                    }
                    continue;
                }
                if (!rf.Still)
                {
                    rf.Still = true;
                    try
                    {
                        var vs = u.Data?.Vehicles;
                        var vda = vs != null && vs.Length > 0 ? vs[0] : null;
                        var vd = VehicleData(vda);
                        if (vd == null) Plugin.L.LogWarning($"uaport: rift: #{kv.Key} vehicle data not found ({Key(vda)}) - cannot hold it still");
                        else if (OtherVehicleData(b).Contains(Key(vda))) Plugin.L.LogWarning($"uaport: rift: #{kv.Key} shares its vehicle data ({Key(vda)}) with another unit on the map - NOT made immobile (it would freeze that unit too)");
                        else Plugin.L.LogInfo($"uaport: rift: #{kv.Key} held still (vehicle data {Key(vda)}, no other unit uses it; {Pin(vd)})");
                    }
                    catch (Exception e) { Plugin.L.LogWarning($"uaport: rift: #{kv.Key} hold-still failed: {e.Message}"); }
                }
                float dt = Time.time - rf.LastDrain;
                if (rf.Decay > 0f && dt >= 1f)
                {
                    rf.LastDrain = Time.time;
                    rf.Drained = rf.Decay * (Time.time - rf.Born);
                    bool done = false;
                    try
                    {
                        float pct; KingArt.BattleLib.Combat.DamageModelId dm;
                        if (KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.TryGetEntityHealthPercentage(b._combatSystem, kv.Key, out pct, out dm))
                        {
                            if (rf.Scale < 0f) rf.Scale = pct > 1.5f ? 100f : 1f;
                            float curve = rf.Scale * Mathf.Max(0f, 1f - rf.Drained / Mathf.Max(1f, rf.MaxHp));
                            if (curve <= 0.001f * rf.Scale) done = true;
                            else if (pct > curve) KingArt.BattleLib.Control.Actions.SetScriptGroupHealthPercentAction.SetHealthPercent(kv.Key, curve);
                        }
                        else if (!rf.SaidHp) { rf.SaidHp = true; Plugin.L.LogInfo($"uaport: rift: #{kv.Key} has no health percentage - closing on UA's lifetime instead"); }
                    }
                    catch (Exception e) { if (!rf.SaidHp) { rf.SaidHp = true; Plugin.L.LogWarning($"uaport: rift: #{kv.Key} drain failed: {e.Message} - closing on UA's lifetime instead"); } }
                    if (done || rf.Drained >= rf.MaxHp)
                    {
                        Plugin.L.LogInfo($"uaport: rift: #{kv.Key} drained ({rf.Drained:0} of {rf.MaxHp:0} HP) - it closes");
                        try { KingArt.GameCore.ServiceLocator.GetService<KingArt.GameLib.Game>()?.RemoveUnit(kv.Key); } catch { }
                    }
                }
                var now = Vectrics.Vector2DUtil.ToVector3(u.Position, 0f);
                if ((now - rf.At).sqrMagnitude > 4f)
                {
                    rf.Moves++;
                    if (!rf.SaidMove) { rf.SaidMove = true; Plugin.L.LogWarning($"uaport: rift: #{kv.Key} moved {(now - rf.At).magnitude:0.0} m from where it opened (said once)"); }
                    rf.At = now;
                }
            }
            var vsys = b._veterancySystem;
            for (int i = Restores.Count - 1; i >= 0; i--)
            {
                var rs = Restores[i];
                var got = Spells.UnitsOf(b, (KingArt.BattleLib.Factions.BattleSlotId)rs.slot).Where(x => x.ident == rs.ident && !Immune.ContainsKey(x.id) && (x.pos - rs.at).sqrMagnitude < 8f * 8f).ToList();
                if (got.Count > 0)
                {
                    Immune[got[0].id] = Time.time + 12f;
                    if (rs.vet > 0) { try { vsys?.SetToLevel(got[0].id, rs.vet); } catch { } }
                    Restores.RemoveAt(i);
                }
                else if (Time.time > rs.when + 10f) { Restores.RemoveAt(i); Plugin.L.LogWarning($"uaport: rift: released {rs.ident} never appeared at {rs.at.x:0},{rs.at.z:0}"); }
            }
            foreach (var slot in Rifts.Values.Select(r => r.Slot).Distinct().ToList())
            {
                if (!Held.TryGetValue(slot, out var held)) Held[slot] = held = new List<(string, int)>();
                var mine = Spells.UnitsOf(b, (KingArt.BattleLib.Factions.BattleSlotId)slot);
                var open = Rifts.Where(r => r.Value.Slot == slot).ToList();
                foreach (var m in mine)
                {
                    if (m.ident == Unit || Spells.ByUnit.ContainsKey(m.ident)) continue;
                    if (Immune.TryGetValue(m.id, out var until) && Time.time < until) continue;
                    var near = open.Where(r => (r.Value.At - m.pos).sqrMagnitude <= EnterRadius * EnterRadius).Select(r => r.Key).DefaultIfEmpty(-1).First();
                    if (near < 0) { Still.Remove(m.id); Outside[m.id] = Time.time; continue; }
                    if (!Outside.TryGetValue(m.id, out var lastOut) || lastOut < Rifts[near].Born) continue;
                    bool vehicle = true;
                    try { KingArt.BattleLib.Entities.Unit mu; if (us.TryGetUnit(m.id, out mu) && mu != null) vehicle = mu.HasVehicleMember(); } catch { }
                    if (vehicle) continue;
                    if (!Still.TryGetValue(m.id, out var st) || (st.pos - m.pos).sqrMagnitude > 0.25f) { Still[m.id] = (m.pos, Time.time); continue; }
                    if (Time.time - st.since < StillFor) continue;
                    if (held.Count >= Spots) { if (!Immune.ContainsKey(-slot)) { Immune[-slot] = 0f; Plugin.L.LogInfo($"uaport: rift: slot {slot} the rift is full ({Spots}/{Spots} squads)"); } continue; }
                    int vet = 0;
                    try { KingArt.BattleLib.Public.Veterancy.VeterancyId vid; if (vsys != null && vsys.HasVeterancy(m.id, out vid) && vsys.TryGetLevel(vid, out var lvl, out var mx)) vet = lvl; } catch { }
                    held.Add((m.ident, vet));
                    Still.Remove(m.id);
                    var gm = KingArt.GameCore.ServiceLocator.GetService<KingArt.GameLib.Game>();
                    try { gm?.RemoveUnit(m.id); } catch { }
                    Plugin.L.LogInfo($"uaport: rift: slot {slot} {m.ident.Replace("unit_", "")} #{m.id} went into rift #{near} ({held.Count}/{Spots} held{(vet > 0 ? $", veterancy {vet}" : "")})");
                }
            }
        }
    }
    internal static class RiftSpin
    {
        internal static readonly HashSet<string> Ids = new HashSet<string> { "bdg_dae_warp_portal_s1" };
        internal static float DegPerSecond = 60f;
        static readonly List<Transform> Spinning = new List<Transform>();
        static readonly List<(Transform root, string id, float until)> Pending = new List<(Transform, string, float)>();
        internal static void Add(Transform root, string id) { if (!TryFind(root, id)) Pending.Add((root, id, Time.unscaledTime + 15f)); }
        static bool TryFind(Transform root, string id)
        {
            if (root == null) return true;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "ModKit visual " + id || (t.name.StartsWith("ModKit") && t.name.Contains(id))) { if (!Spinning.Contains(t)) Spinning.Add(t); return true; }
            return false;
        }
        internal static void Tick()
        {
            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                var (r, id, until) = Pending[i];
                if (r == null || TryFind(r, id)) { Pending.RemoveAt(i); continue; }
                if (Time.unscaledTime > until)
                {
                    Pending.RemoveAt(i);
                    try
                    {
                        var names = r.GetComponentsInChildren<Transform>(true).Select(x => x.name).Where(n => n.Contains("ModKit") || n.Contains("visual")).Take(6).ToList();
                        Plugin.L.LogInfo($"uaport: rift spin: no swirl found under {r.name} for {id}; ModKit children: {(names.Count > 0 ? string.Join(", ", names) : "none")}");
                    }
                    catch { }
                }
            }
            for (int i = Spinning.Count - 1; i >= 0; i--)
            {
                var t = Spinning[i];
                if (t == null) { Spinning.RemoveAt(i); continue; }
                t.Rotate(0f, DegPerSecond * Time.deltaTime, 0f, Space.Self);
            }
        }
    }
}
