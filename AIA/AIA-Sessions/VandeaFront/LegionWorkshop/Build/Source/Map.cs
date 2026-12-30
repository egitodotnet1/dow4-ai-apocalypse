// AIA Map 0.6.3.1 (the ground check stood the game still for 30 to 130 s at every battle start: now only with the file test.flag, and in slices of 8 ms; test lists only with test.flag) / 0.6.3 (our map has its own start slots, BattleSlotsConfig.GetCopy: the letters on the menu picture stand on our bases) / 0.6.2 (asleep again as soon as our battle is over) / 0.6.1 (files named after the battle plan - base blueprints - come from the stock map) / 0.6.0 (mode word "entry": the map gets its own place in the skirmish list, "AI Apocalypse", made of copies; the stock map is not touched, every hook sleeps on other maps, any number of battles) / 0.5.1 (huge maps ran at 8 frames a second: SkirmishAIPlanner.UpdateConquerTasks floods the 15 m safe path grid for every capture point on every tick, 80 x the stock work; a known task now refreshes its routes every N plans, N from points x cells) / 0.5.0 (huge maps: walk check on 4 m when the field is wider than 1 km) / 0.4.4 (growth log with income per player and per building; layout "income" {strategic_points, critical_locations, relics, slag_deposits: factor} = income of OUR points x factor, per building, nothing else touched) / 0.4.3 (layout "base_plots": building plots that fell into rock move on to free ground of the same base, tools\\dow4map_plots.py) / 0.4.2 (layout "world_border" [x, y, side]: world border and playable area shrink to a square around our map, so the minimap shows only our map) / 0.4.1 (the AISystem constructor hook never fired in A11; now in front of PurchaseScheduler.SetupTemplate, which every SkirmishAIPlanner calls with its template right before it builds its HQ) / 0.4.0 (computer players: AISystem..ctor -> SkirmishAIPlanner..ctor builds their HQ, BattlePlanSystem skips AIOperators, so the spots are moved before AISystem is made too; minimap: capture point icons at sqrt(24 / points) of the stock size, 24 = most points on any stock map; only while our layout is applied) / 0.3.2 (BaseTemplate.SpawnStartingStructure reads plot.StructureLegalResults - one ready-made spot per building type - not the plot position: those spots move too, spots inside our walls are marked not legal) / 0.3.1 (the HQs are built by BattlePlanSystem.SpawnStartingStructures from each operator's BaseTemplate; a tag action does nothing for a slot that has one -> the plots move right before that call) / 0.3.0 (base plots are moved in the battle setup itself, before the battle is built: ServiceGame.SetupClient) / 0.2.9 (word bare: the stock scenery is not loaded at all - no chunk / zone scenes, no stock walls, covers, garrisons, medium obstacles; the ground itself comes from DoW4AIATerrain) / 0.2.8 (A6: 74 of 74 points right, HQs stock because they come from the map-wide BaseTemplate -> its plots move with their base, just before the first SpawnStructureByTag action reads it) / 0.2.7 (the game loads a FRESH battle plan from disk each time (A5 try 3: walls right, bases and points stock) -> one postfix on BattleSerializationUtil.LoadBattlePlanConfigAtPath moves every copy as it is loaded) / 0.2.6 (positions are checked in raw memory like the walls; A4 2026-12-15 stopped because the check read them through Option<Vector2D>) / 0.2.5 (turrets, units, heroes stand on the searched free spots of the layout, "placements") / 0.2.4 (raw memory check of the wall list against the stock list, OMEN FABLE) / 0.2.3 (FIX of the A1 crash: List<ConvexPolygon>.Add of the interop copies the box header, not the struct -> walls are written straight into the list memory; our walls stay 0.2 m inside the playable area because IsColliderInMeshBounds is strict) / 0.2.2 (word points=N: only N of the points, spread evenly over the list, to find a limit on their number) / 0.2.1 (words after the layout name: nowalls / noplan / nonew, to find what crashes; everything is read back in the menu) / 0.2.0 (apply = layout format 2: stock walls kept, our convex walls added, HQs / starters / heroes / turrets / cameras / all points moved through SpawnPosition, then VERIFY on the real structures) / 0.1.3 (dump: every skirmish battlefield from the menu into stock_all\; the battle dump waits for real structures; plane is world x, MINUS world z) / 0.1.2 (dump: nested battle-plan objects; plans of every skirmish map from the menu) / 0.1.1 (OMEN OPUS, 2026-12-15; 0.1.1 = OMEN FABLE's map check: axis test, winding like the stock map) - puts a converted Ultimate Apocalypse layout (tools\dow4map_convert.py) on a stock DoW4 battlefield.
// No Harmony patches. Nothing happens unless BepInEx\aiamap\mode.txt exists (read once at start; an outside script writes it):
//   dump                      in the next battle, write everything about that battlefield to BepInEx\aiamap\dump_<battlefield>.json (read-only)
//   apply <layout.json>       in the MENU, before any battle loads: on the layout's own scenario only, replace the battlefield's PlayableArea and Obstacles
//                             with ours (the stock values are kept and put back when the battle ends); then verify in the battle and write verify_*.json
//   apply-convex <layout>     the same, with the convex pieces instead of the concave holes (fallback if the game refuses concave shapes)
// Coordinates: the game's battlefield plane (Vector2D X, Y) = layout x, z. "aiamap:" starts every log line.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using System.Runtime.InteropServices; using Il2CppInterop.Runtime; using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib;
using KingArt.BattleLib.BattlePlan;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Navigation;
using KingArt.GameCore;
using KingArt.Serialization;
using UnityEngine;
using Vectrics;
using Il2Gen = Il2CppSystem.Collections.Generic;

namespace DoW4AIAMap
{
    [BepInPlugin("local.dow4.aiamap", "AIA Map", "0.9.0")]
    public class Plugin : BasePlugin
    {
        internal static ManualLogSource L; internal static string Dir; internal static bool IsTest => File.Exists(Path.Combine(Dir, "test.flag"));
        public override void Load()
        {
            try { new HarmonyLib.Harmony("local.dow4.aiamap.base").Patch(HarmonyLib.AccessTools.Method(typeof(Assets.Code.BattlePlan.BattlePlanSystem), "SpawnStartingStructures"), prefix: new HarmonyLib.HarmonyMethod(typeof(MapWork.BaseHook), nameof(MapWork.BaseHook.Before))); } catch (Exception e) { Log.LogError("aiamap: base hook not installed: " + e.Message); }
            foreach (var (tp, mn) in new[] { (typeof(KingArt.BattleLib.AI.Skirmish.Purchase.PurchaseScheduler), "SetupTemplate") }) try { new HarmonyLib.Harmony("local.dow4.aiamap.ai").Patch(HarmonyLib.AccessTools.Method(tp, mn), prefix: new HarmonyLib.HarmonyMethod(typeof(MapWork.BaseHook), nameof(MapWork.BaseHook.BeforeAi))); Log.LogInfo("aiamap: AI base hook in"); } catch (Exception e) { Log.LogError("aiamap: AI base hook not installed: " + e.Message); }
            try { new HarmonyLib.Harmony("local.dow4.aiamap").Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.BattleLib.Util.BattleSerializationUtil), "LoadBattlePlanConfigAtPath"), postfix: new HarmonyLib.HarmonyMethod(typeof(MapWork.PlanHook), nameof(MapWork.PlanHook.After))); } catch (Exception e) { Log.LogError("aiamap: plan hook not installed: " + e.Message); }
            L = Log; Dir = Path.Combine(Paths.BepInExRootPath, "aiamap");
            string f = Path.Combine(Dir, "mode.txt");
            if (!File.Exists(f)) { L.LogInfo("aiamap: no mode.txt - idle, nothing is touched"); return; }
            if (!MapWork.Configure(File.ReadAllText(f).Trim())) return;
            NorthVandea.FieldService.Install();
            try { new HarmonyLib.Harmony("local.dow4.aiamap.icons").Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.UI.DataBindingItems.InGameHud.MiniMapCapturePointViewModel), "UpdateIndicatorSize"), prefix: new HarmonyLib.HarmonyMethod(typeof(MapWork.IconHook), nameof(MapWork.IconHook.Before))); } catch (Exception e) { Log.LogError("aiamap: icon hook not installed: " + e.Message); }
            try
            {
                var h = new HarmonyLib.Harmony("local.dow4.aiamap.think");
                h.Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.BattleLib.AI.AISystem), "Plan"), prefix: new HarmonyLib.HarmonyMethod(typeof(MapWork.ThinkHook), nameof(MapWork.ThinkHook.Plan)));
                h.Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.BattleLib.AI.Skirmish.ConquerTask), "Update"), prefix: new HarmonyLib.HarmonyMethod(typeof(MapWork.ThinkHook), nameof(MapWork.ThinkHook.Task))); Log.LogInfo("aiamap: AI route hook in"); MapWork.Muster.Install();
            }
            catch (Exception e) { Log.LogError("aiamap: AI route hook not installed: " + e.Message); }
            ClassInjector.RegisterTypeInIl2Cpp<MapTicker>();
            var go = new GameObject("AIAMap") { hideFlags = HideFlags.HideAndDontSave }; UnityEngine.Object.DontDestroyOnLoad(go); go.AddComponent<MapTicker>();
        }
    }
    public class MapTicker : MonoBehaviour { public MapTicker(IntPtr p) : base(p) { } void Update() { MapWork.Tick(); NorthVandea.FieldPanel.View(); } void LateUpdate() {  NorthVandea.BatteryFit.Late(); NorthVandea.Ascent.Late(); NorthVandea.Indicators.Late(); } void OnDestroy() { NorthVandea.SnowOptics.End(); NorthVandea.BatteryFit.End(); NorthVandea.Ascent.Close(); NorthVandea.Indicators.Close(); } void OnGUI() { NorthVandea.FieldPanel.Paint(); } }

    internal static partial class MapWork
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        internal static string EntryId = "AIA_AIApocalypse_mp_6p_01", EntryName = "Demeisen / AIA Sunreach 3v3", EntryText = "AI Apocalypse by Demeisen. Three citadels per side. Claim the pass and the caldera. Watch for meteors every 20 seconds."; static bool _entry; static string _base = ""; static bool _noWalls, _noPlan, _noNew, _bare; static int _maxPoints = 0; static float _builtSince; static bool _allDone; static bool _dump, _apply, _convex, _done, _menuDone; static float _next, _battleSince = -1f; static JsonDocument _lay; static string _scn = "", _layName = "";
        static Il2Gen.List<ConvexPolygon> _oldConvex; static BattlefieldConfig _cfg;
        static string N(float v) => v.ToString("0.##", Inv);
        static string Q(string s) => JsonSerializer.Serialize(s ?? "");

        internal static bool Configure(string mode)
        {
            if (mode == "dump") { _dump = true; Plugin.L.LogInfo("aiamap: mode dump (read-only)"); return true; }
            foreach (var w in new[] { "nowalls", "noplan", "nonew", "bare", "entry" }) if ((" " + mode + " ").Contains(" " + w + " ")) { if (w == "entry") { _entry = true; PlanHook.Active=false; AppDomain.CurrentDomain.SetData("aia.map.active",false); DisarmWinter(); } else if (w == "nowalls") _noWalls = true; else if (w == "noplan") _noPlan = true; else if (w == "bare") _bare = true; else _noNew = true; mode = string.Join(" ", mode.Split(' ').Where(q => q != w && q.Length > 0)); }
            foreach (var w in mode.Split(' ')) if (w.StartsWith("points=") && int.TryParse(w.Substring(7), out int mp) && mp > 0) { _maxPoints = mp; mode = string.Join(" ", mode.Split(' ').Where(q => q != w && q.Length > 0)); }
            var p = mode.Split(new[] { ' ' }, 2);
            if (p.Length == 2 && (p[0] == "apply" || p[0] == "apply-convex"))
            {
                try
                {
                    bool standalone=_entry && p[1].Trim()=="@atlas";
                    string boot=standalone?Path.Combine(Plugin.Dir,"atlas","GatesOfUltramar","layout.json"):Path.Combine(Plugin.Dir,Path.GetFileName(p[1].Trim()));
                    _lay=JsonDocument.Parse(File.ReadAllText(boot));var r=_lay.RootElement;
                    if(standalone){
                        if(r.GetProperty("entry_id").GetString()!="AIA_GatesOfUltramar_mp_6p_01"||r.GetProperty("players").GetInt32()!=6||!r.GetProperty("placements_ok").GetBoolean()||r.GetProperty("scenario").GetString()!="Highlands_PrismSite_mp_6p_01") throw new InvalidDataException("Invalid Atlas entry");
                        EntryId=r.GetProperty("entry_id").GetString();EntryName="Gates of Ultramar";EntryText="Ultimate Apocalypse  /  6 players  /  958 m per side";
                    }
                    if (r.GetProperty("format").GetString() != "aia-dow4-layout 2" || !r.GetProperty("checks_passed").GetBoolean()) { Plugin.L.LogError("aiamap: layout has the wrong format or failed its own checks - idle"); return false; }
                    _scn = _base = r.GetProperty("scenario").GetString(); _layName = r.GetProperty("ua_name").GetString(); _apply = true; _convex = p[0] == "apply-convex";
                    Plugin.L.LogInfo($"aiamap: mode {p[0]}: '{_layName}' on {_scn}"); return true;
                }
                catch (Exception e) { Plugin.L.LogError("aiamap: layout unreadable - idle: " + e.Message); return false; }
            }
            Plugin.L.LogError("aiamap: unknown mode '" + mode + "' - idle"); return false;
        }

        /// the layout is written in the battlefield config's own plane; this proves that plane is world x / world z (the rig's Vector2DUtil way)
        static bool AxesOk(out string txt)
        {
            var a = Vector2DUtil.ToVector2D(new Vector3(1f, 0f, 0f)); var b = Vector2DUtil.ToVector2D(new Vector3(0f, 0f, 1f));
            txt = $"world +x -> ({N(a.X)},{N(a.Y)}), world +z -> ({N(b.X)},{N(b.Y)})"; bool E(float u, float v) => Mathf.Abs(u - v) < 0.001f;
            return E(a.X, 1f) && E(a.Y, 0f) && E(b.X, 0f) && E(b.Y, -1f);   // measured 2026-12-15: x = world x, y = MINUS world z; layouts are written in this plane
        }
        static float Area2(Il2CppStructArray<Vector2D> p) { float s = 0f; if (p == null) return 0f; for (int i = 0, j = p.Length - 1; i < p.Length; j = i++) s += p[j].X * p[i].Y - p[i].X * p[j].Y; return s; }

        static Il2CppStructArray<Vector2D> Poly(JsonElement a, float wantSign = 0f)
        {
            int n = a.GetArrayLength(); var arr = new Il2CppStructArray<Vector2D>(n); int i = 0;
            foreach (var p in a.EnumerateArray()) { var v = new Vector2D(); v.X = p[0].GetSingle(); v.Y = p[1].GetSingle(); if (_clamp.z > _clamp.x) { v.X = Mathf.Clamp(v.X, _clamp.x, _clamp.z); v.Y = Mathf.Clamp(v.Y, _clamp.y, _clamp.w); } arr[i++] = v; }
            if (wantSign != 0f && Area2(arr) * wantSign < 0f) { var b = new Il2CppStructArray<Vector2D>(n); for (int k = 0; k < n; k++) b[k] = arr[n - 1 - k]; return b; }   // same turning direction as the stock shapes
            return arr;
        }

        static IntPtr LastBattle;
        internal static void Tick()
        {
            if (_entry) {
                var ptr=Battle.Instance?.Pointer ?? IntPtr.Zero;
                if(ptr!=LastBattle) {
                    if(LastBattle!=IntPtr.Zero) NextBattle();
                    LastBattle=ptr;
                }
            }
            VerifySlice(Battle.Instance); float now = Time.unscaledTime; if (now < _next) return; _next = now + 0.5f;
            try
            {
                var b = Battle.Instance;
                if (b == null)
                {
                    _battleSince = -1f;
                    if (_entry) { if (_done) NextBattle(); else if (_apply && !_menuDone) MenuApply(); return; }
                    if (_done && _cfg != null) Restore();
                    else if (_apply && !_menuDone) MenuApply();
                    else if (_dump && !_allDone) DumpAll();
                    return;
                }
                if (_entry && !PlanHook.Active) return;
                if (_done) { if (_apply && now - _incNext > 0f) { _incNext = now + 1f; Income(b); } if (_apply && Test && Time.time - _grown > 60f) { _grown = Time.time; Growth(b); } return; }
                if (b._navigationSystem == null || b._battlefieldConfig == null) return;
                if (_battleSince < 0f) { _battleSince = now; return; }
                if (now - _battleSince < 8f) return;
                if (StructureCount(b) < Slots) { _builtSince = now; if (now - _battleSince < 240f) return; }   // D1: 8 s after Battle.Instance nothing was spawned and every cell read as walkable
                if (now - _builtSince < 12f) return;                       // let the walking mesh settle
                _done = true;
                if (_dump) Dump(b); else if (_apply && Test) { _ver = Verify(b).GetEnumerator(); }
            }
            catch (Exception e) { _done = true; Plugin.L.LogError("aiamap: stopped: " + e); }
        }

        static float _incNext; static bool _incOff; static readonly Dictionary<int, (string kind, KingArt.BattleLib.Resources.ResourceType t)> _pt = new Dictionary<int, (string, KingArt.BattleLib.Resources.ResourceType)>(); static readonly Dictionary<int, float> _set = new Dictionary<int, float>(); static int _incLog;
        static readonly KingArt.BattleLib.Resources.ResourceType Req = KingArt.BattleLib.Resources.ResourceType.Requisition, Pow = KingArt.BattleLib.Resources.ResourceType.Power;
        static (float r, float p) Makes(Battle b, int ent)
        {
            var d = new Il2Gen.Dictionary<KingArt.BattleLib.Resources.ResourceType, float>(); if (!b._resourceSystem.TryGetResourceProductionId(ent, out _)) return (0f, 0f); b._resourceSystem.GetResourceProductionForEntity(ent, d); return (d.TryGetValue(Req, out float x) ? x : 0f, d.TryGetValue(Pow, out float y) ? y : 0f);
        }
        /// owned points of our map only: the game's amount x factor, set once and again whenever the game changed it (new owner, upgrade)
        static void Income(Battle b)
        {
            if (_incOff || !_lay.RootElement.TryGetProperty("income", out var inc)) return;
            try
            {
                var ss = b._structureSystem.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var ks = new List<int>(); var en = ss._entityIdToStructureId.Keys.GetEnumerator(); while (en.MoveNext()) ks.Add(en.Current);
                foreach (var k in ks)
                {
                    if (!ss._entityIdToStructureId.TryGetValue(k, out var id)) continue; int sl = (int)ss.GetBattleSlotId(id); if (sl <= 0) { _set.Remove(k); continue; }
                    if (!_pt.TryGetValue(k, out var q)) { var p = ss.GetStructurePosition(id); string best = ""; float bd = 4f; foreach (var kn in new[] { "strategic_points", "critical_locations", "relics", "slag_deposits" }) foreach (var m in _lay.RootElement.GetProperty(kn).EnumerateArray()) { float d = Mathf.Sqrt(Mathf.Pow(m.GetProperty("x").GetSingle() - p.X, 2) + Mathf.Pow(m.GetProperty("z").GetSingle() - p.Y, 2)); if (d < bd) { bd = d; best = kn; } } _pt[k] = q = (best, best == "relics" || best == "slag_deposits" ? Pow : Req); }
                    if (q.kind == "" || !inc.TryGetProperty(q.kind, out var fe)) continue; var (mr, mp) = Makes(b, k); float now = q.t == Req ? mr : mp; if (now <= 0f || _set.TryGetValue(k, out float had) && Mathf.Abs(had - now) < .0005f) continue;
                    float f = fe.GetSingle(), to = now * f; b._resourceSystem.AdjustResourceProviderIncome((KingArt.BattleLib.Factions.BattleSlotId)sl, k, q.t, to); var (ar, ap) = Makes(b, k); float got = q.t == Req ? ar : ap; _set[k] = got; if (_incLog++ < 40) Plugin.L.LogInfo($"aiamap: INCOME {q.kind} of player {sl}: {now.ToString("0.###", Inv)} -> wanted {to.ToString("0.###", Inv)}, the game says {got.ToString("0.###", Inv)}");
                }
            }
            catch (Exception e) { _incOff = true; Plugin.L.LogError("aiamap: income left alone: " + e); }
        }
        static bool _mindOff;
        /// what each computer player is busy with, in its own words (minds.txt)
        static void Minds(Battle b, float min)
        {
            if (_mindOff || _gn > 20) return;
            try
            {
                var ai = b._aiSystem; var o = new List<string>();
                for (int i = 2; i <= Slots; i++)
                {
                    if (!ai.TryGetSkirmishAIPlanner((KingArt.BattleLib.Factions.BattleSlotId)i, out var q) || q == null) { o.Add($"minute {N(min)} player {i}: no planner"); continue; }
                    string ph = "?"; try { ph = q.CurrentGamePhase?.Cast<Il2CppSystem.Object>().GetIl2CppType().Name ?? "none"; } catch { }
                    o.Add($"minute {N(min)} player {i}: phase {ph}, tasks {q._allTasks?.Count}, task forces {q._allTaskForces?.Count}, all pairs {q._allAssignments?.Count}, scored {q._scoredAssignments?.Count}, chosen {q._selectedAssignments?.Count}, units known {q._unitEntityIds?.Count}, log lines {q._log?.Count}");
                    var lg = q._log; if (lg != null && (i == 2 || i == 3)) for (int k = Math.Max(0, lg.Count - 25); k < lg.Count; k++) o.Add("      " + lg[k]); var st = q._stats; if (st != null && (i == 2 || i == 3)) for (int k = 0; k < Math.Min(12, st.Count); k++) o.Add("   stat " + st[k]);
                }
                File.AppendAllLines(Path.Combine(Plugin.Dir, "minds.txt"), o);
            }
            catch (Exception e) { _mindOff = true; Plugin.L.LogWarning("aiamap: minds not readable: " + e.Message); }
        }
        static float _grown = -999f, _gt0 = -1f; static int _gn, _f0; static float _u0; static bool _mkOff;
        /// once a game minute: what stands per player, so "do the computer players build and conquer" is a table, not a guess
        static void Growth(Battle b)
        {
            try
            {
                if (_gt0 < 0f) _gt0 = Time.time; var ss = b._structureSystem.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var per = new SortedDictionary<int, SortedDictionary<string, int>>(); var rows = new List<string>(); var ks = new List<int>(); var en = ss._entityIdToStructureId.Keys.GetEnumerator(); while (en.MoveNext()) ks.Add(en.Current); float min = (Time.time - _gt0) / 60f;
                foreach (var k in ks) if (ss._entityIdToStructureId.TryGetValue(k, out var id)) { int sl = (int)ss.GetBattleSlotId(id); string n = ss.GetIdentifier(id); var p = ss.GetStructurePosition(id); if (!per.TryGetValue(sl, out var d)) per[sl] = d = new SortedDictionary<string, int>(); d.TryGetValue(n, out int c); d[n] = c + 1; (float r, float p) mk = (0f, 0f); if (!_mkOff) try { mk = Makes(b, k); } catch (Exception e) { _mkOff = true; Plugin.L.LogWarning("aiamap: production per building not readable: " + e.Message); } rows.Add($"{N(min)}\t{sl}\t{n}\t{N(p.X)}\t{N(p.Y)}\t{mk.r.ToString("0.###", Inv)}\t{mk.p.ToString("0.###", Inv)}"); }
                try { var rs = b._resourceSystem; var ln = new List<string>(); for (int i = 1; i <= Slots; i++) { var bs = (KingArt.BattleLib.Factions.BattleSlotId)i; string F(float v) => v.ToString("0.###", Inv); ln.Add($"player {i}: requisition {N(rs.GetResource(bs, Req))} (gross {F(rs.GetLastGrossIncomePerSecond(bs, Req))}/s, net {F(rs.GetLastNetIncomePerSecond(bs, Req))}/s), power {N(rs.GetResource(bs, Pow))} (gross {F(rs.GetLastGrossIncomePerSecond(bs, Pow))}/s, net {F(rs.GetLastNetIncomePerSecond(bs, Pow))}/s), population {N(rs.GetResource(bs, KingArt.BattleLib.Resources.ResourceType.Population))}"); } Minds(b, min); if (_gn < 60) Plugin.L.LogInfo($"aiamap: THINK minute {N(min)}: {ThinkHook.Report()}; frames {Time.frameCount - _f0} in {N(Time.unscaledTime - _u0)} s = {N((Time.frameCount - _f0) / Mathf.Max(.01f, Time.unscaledTime - _u0))} a second"); _f0 = Time.frameCount; _u0 = Time.unscaledTime; if (_gn < 60) Plugin.L.LogInfo($"aiamap: MONEY minute {N(min)}: " + string.Join(" | ", ln)); } catch (Exception e) { if (_gn < 3) Plugin.L.LogWarning("aiamap: money not readable: " + e.Message); }
                File.AppendAllLines(Path.Combine(Plugin.Dir, "growth_" + _scn + ".tsv"), rows); if (_gn++ < 60) Plugin.L.LogInfo($"aiamap: GROWTH minute {N(min)}: " + string.Join(" | ", per.Select(q => $"player {q.Key}: {q.Value.Values.Sum()} ({string.Join(", ", q.Value.Select(e => e.Key.Replace("bdg_", "") + " " + e.Value))})")));
            }
            catch (Exception e) { _grown = 1e9f; Plugin.L.LogWarning("aiamap: growth log off: " + e.Message); }
        }

        static bool _ownSlots; static ScenarioConfig _myScen; static BattlefieldConfig _myField;
        static BattlefieldConfig MakeEntry(ConfigService svc, ScenarioConfig st, BattlefieldConfig sf, out ScenarioConfig sc)
        {
            sc = st.MemberwiseClone().Cast<ScenarioConfig>(); sc.Identifier = EntryId; string kt = sc.TitleLocaKey, kd = sc.DescriptionLocaKey, ks = sc.ScenarioSelectionLocaKey, sel = st.ScenarioSelectionLocaKey; sc.ShowOrder = st.ShowOrder - (NorthVandea.FieldIdentity.Matches(EntryId)?5:Slots==2?4:Slots==4?3:Slots==6?2:1);
            // own start slots; only if the copy still shares its slots with the stock map are the cameras set per battle (Cams)
            _ownSlots = false; int slots = 0; try
            {
                var a = st.BattleSlotsConfig.BattleSlotConfigs.Cast<Il2Gen.List<BattleSlotConfig>>(); var nb = st.BattleSlotsConfig.GetCopy(); var l = nb.BattleSlotConfigs.Cast<Il2Gen.List<BattleSlotConfig>>(); if (l._items.Pointer == a._items.Pointer) throw new Exception("the copy shares its list");
                for (int i = 0; i < l._size; i++) { var q = l._items[i]; if (q == null) continue; slots++; for (int k = 0; k < a._size; k++) if (a._items[k] != null && a._items[k].Pointer == q.Pointer) { l._items[i] = q.MemberwiseClone().Cast<BattleSlotConfig>(); break; } }
                sc.BattleSlotsConfig = nb; _ownSlots = slots > 0;
            }
            catch (Exception e) { Plugin.L.LogWarning("aiamap: own start slots: " + e.Message); }
            SlotsFor(sc,st); slots = Slots; var bf = sf.MemberwiseClone().Cast<BattlefieldConfig>();      // keeps the stock identifier: scenes and baked data are found by it
            _myScen = sc; _myField = bf; svc._availableScenarioConfigs.Add(sc); svc._availableBattlefieldConfigs.Add(bf); svc._availableScenarioConfigNames.Add(EntryId); svc._loadedScenarioConfigs[EntryId] = sc; svc._loadedBattlefieldConfigs[EntryId] = bf;
            int texts = 0; try { var lo = ServiceLocator.GetService<KingArt.Localization.Public.ILocalizationService>().Cast<KingArt.Localization.Internal.LocalizationService>()._textManager; foreach (var t in new[] { lo._baseTable, lo._fallbackTable }) { if (t == null) continue; foreach (var (k, v) in new[] { (kt, EntryName), (kd, EntryText), (ks, EntryName) }) if (!string.IsNullOrEmpty(k) && k != st.TitleLocaKey && k != st.DescriptionLocaKey && k != sel) { t[k] = new KingArt.Localization.Internal.Text.LocalizedTextData(v); texts++; } } } catch (Exception e) { Plugin.L.LogWarning("aiamap: map texts: " + e.Message); }
            Plugin.L.LogInfo($"aiamap: OWN ENTRY '{EntryName}' ({EntryId}) beside {st.Identifier}: {svc._availableScenarioConfigs.Count} maps, {slots} start slots {(_ownSlots ? "of its own" : "SHARED")}, {texts} texts, title key '{kt}' (stock '{st.TitleLocaKey}'), text key '{kd}', selection key '{ks}' (stock '{sel}')"); return bf;
        }
        /// somebody asks for a file of our map: there is none, the stock file is the raw material
        internal static class EntryHook
        {
            [ThreadStatic] static string Wanted, PathAsked;
            internal static string Consume(string file){
                var id=Wanted;var path=PathAsked;Wanted=PathAsked=null;
                if(id==null || string.IsNullOrEmpty(file)||string.IsNullOrEmpty(path))return null;
                return string.Equals(file.Replace((char)92,'/'),path.Replace((char)92,'/'),StringComparison.OrdinalIgnoreCase)?id:null;
            }
            static bool Known(string id) => id != null && (Registry.ContainsKey(id) || id == EntryId);
            internal static bool Plan(string __0, ref string __result) { Wanted=PathAsked=null; if(!Known(__0))return true;
                __result=KingArt.BattleLib.Util.BattleSerializationUtil.GetBattlePlanPath(_base);
                Wanted=__0;PathAsked=__result; return false; }
            internal static bool Field(string __0, ref string __result) { if (!Known(__0)) return true; __result = KingArt.BattleLib.Util.BattleSerializationUtil.GetBattlefieldConfigPath(_base); return false; }
            internal static bool Scen(string __0, ref string __result) { if (!Known(__0)) return true; __result = KingArt.BattleLib.Util.BattleSerializationUtil.GetScenarioPath(_base); return false; }
            internal static bool LoadScen(string __0, ref ScenarioConfig __result) { if (__0!=null && Registry.TryGetValue(__0,out var entry)){__result=entry.Scenario; return false;} if (__0 != EntryId || _myScen == null) return true; __result = _myScen; return false; }
            internal static bool LoadField(string __0, ref BattlefieldConfig __result) { if (__0!=null && Registry.TryGetValue(__0,out var entry)){__result=entry.Field; return false;} if (__0 != EntryId || _myField == null) return true; __result = _myField; return false; }
            /// base blueprints, preload lists and dialogs lie in a folder named after the battle plan: ours is the stock one
            internal static void Id(ref string __0) { if (Known(__0)) __0 = _base; }
            internal static void Install()
            {
                var t = typeof(KingArt.BattleLib.Util.BattleSerializationUtil); var h = new HarmonyLib.Harmony("local.dow4.aiamap.entry"); int n = 0; foreach (var (m, mine) in new[] { ("GetBattlePlanPath", nameof(Plan)), ("GetBattlefieldConfigPath", nameof(Field)), ("GetScenarioPath", nameof(Scen)), ("LoadScenarioConfig", nameof(LoadScen)), ("LoadBattlefieldConfig", nameof(LoadField)) })
                    try { h.Patch(HarmonyLib.AccessTools.Method(t, m), prefix: new HarmonyLib.HarmonyMethod(typeof(EntryHook), mine)); n++; } catch (Exception e) { Plugin.L.LogError($"aiamap: entry hook {m}: {e.Message}"); }
                int f = 0; var nm = new List<string>(); foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    var q = m.GetParameters(); if (m.IsGenericMethod || q.Length == 0 || q[0].ParameterType != typeof(string) || q[0].Name != "battlePlanIdentifier" || m.Name.StartsWith("Save") || m.Name.StartsWith("Delete") || m.Name == "LoadBattlePlanConfig" || m.Name.Contains("AutomatedTesting")) continue;
                    try { h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(EntryHook), nameof(Id))); f++; nm.Add(m.Name); } catch (Exception e) { Plugin.L.LogWarning($"aiamap: folder hook {m.Name}: {e.Message}"); }
                }
                Plugin.L.LogInfo($"aiamap: {n} of 5 entry hooks in, {f} folder hooks: {string.Join(", ", nm)}");
            }
        }
        static void MenuApply()
        {
            IConfigService cs; try { cs = ServiceLocator.GetService<IConfigService>(); } catch { return; }
            if (cs == null) return;
            var scs = new Il2Gen.List<ScenarioConfig>(); var names = new Il2Gen.List<string>(); var bfs = new Il2Gen.List<BattlefieldConfig>();
            cs.GetFilteredScenarioConfigs(scs, names, bfs, ScenarioModes.Skirmish); if (scs.Count == 0) return; if (_entry) EntryHook.Install();
            _menuDone = true;
            for (int i = 0; i < scs.Count && i < bfs.Count; i++) if (scs[i] != null && scs[i].Identifier == _scn) _cfg = bfs[i];
            ScenarioConfig pristineScenario=null; BattlefieldConfig pristineField=_cfg;
            if (_entry && _cfg != null)
            {
                ScenarioConfig st = null; for (int i = 0; i < scs.Count; i++) if (scs[i] != null && scs[i].Identifier == _scn) st = scs[i];
                pristineScenario=st; try { _cfg = MakeEntry(cs.Cast<ConfigService>(), st, _cfg, out var mine); scs = new Il2Gen.List<ScenarioConfig>(); scs.Add(mine); _scn = EntryId; } catch (Exception e) { Plugin.L.LogError("aiamap: own map entry: " + e); _cfg = null; _apply = false; return; }
            }
            if (_cfg == null) { Plugin.L.LogError($"aiamap: scenario {_scn} not found among {scs.Count} - nothing changed"); _apply = false; return; }
            if (!AxesOk(out var ax)) { Plugin.L.LogError("aiamap: the game's plane is not world x / z (" + ax + "): the layout would land mirrored - nothing changed"); _cfg = null; _apply = false; return; }
            Plugin.L.LogInfo("aiamap: axes as expected: " + ax); var r = _lay.RootElement; _oldConvex = _cfg.ConvexPolygons;
            float so = 0f; int stock = _oldConvex?.Count ?? 0; for (int i = 0; i < stock; i++) so += Mathf.Sign(Area2(_oldConvex[i].Vertices)); if (so == 0f) so = -1f;
            if (_bare) { Strip(); stock = 0; }
            var raw = new List<(Il2CppStructArray<Vector2D> v, int los)>(); for (int i = 0; i < stock; i++) raw.Add((_oldConvex[i].Vertices, (int)_oldConvex[i].LineOfSightHeight));
            { var pa = _cfg.PlayableArea; float x0 = 1e9f, y0 = 1e9f, x1 = -1e9f, y1 = -1e9f; for (int i = 0; i < pa.Length; i++) { x0 = Mathf.Min(x0, pa[i].X); y0 = Mathf.Min(y0, pa[i].Y); x1 = Mathf.Max(x1, pa[i].X); y1 = Mathf.Max(y1, pa[i].Y); } _clamp = new Vector4(x0 + .2f, y0 + .2f, x1 - .2f, y1 - .2f); }
            if (!_noWalls) foreach (var k in new[] { "holes_convex", "void_convex" }) foreach (var h in r.GetProperty(k).EnumerateArray()) raw.Add((Poly(h, so), Barrier(r,k,raw.Count-stock)));
            Il2Gen.List<ConvexPolygon> all; try { all = MakeWalls(raw); } catch (Exception e) { Plugin.L.LogError("aiamap: wall list: " + e.Message); _cfg = null; _apply = false; return; }
            _scen = null; for (int i = 0; i < scs.Count; i++) if (scs[i] != null && scs[i].Identifier == _scn) _scen = scs[i];
            string txt = "plan untouched"; BattlePlanConfig shared = null;
            if (!_noPlan)
            {
                PlanHook.Text = ""; PlanHook.Armed = true; try { cs.TryGetBattlePlan(_scn, out shared); } catch (Exception e) { PlanHook.Text = "TryGetBattlePlan: " + e.Message; }
                if (PlanHook.Moved <= 0) { Plugin.L.LogError("aiamap: plan not changed (" + PlanHook.Text + ") - nothing applied"); PlanHook.Armed = false; UndoPlan(); _cfg = null; _apply = false; return; }
                txt = PlanHook.Text;
            }
            // read back: every polygon as the game will see it against what was meant
            _cfg.ConvexPolygons = all; int wrong = 0; var first = ""; var src = new List<List<Vector2>>(); for (int i = 0; i < stock; i++) { var q = _oldConvex[i].Vertices; var l = new List<Vector2>(); for (int k = 0; k < q.Length; k++) l.Add(new Vector2(q[k].X, q[k].Y)); src.Add(l); }
            if (!_noWalls) foreach (var k in new[] { "holes_convex", "void_convex" }) foreach (var h in r.GetProperty(k).EnumerateArray()) { var q = Poly(h, so); var l = new List<Vector2>(); for (int m = 0; m < q.Length; m++) l.Add(new Vector2(q[m].X, q[m].Y)); src.Add(l); }
            GC.Collect(); Il2CppSystem.GC.Collect(); var back = _cfg.ConvexPolygons;
            int rw = RawWrong(back, _bare ? null : _oldConvex, raw); if (rw > 0) { Plugin.L.LogError($"aiamap: READ BACK: raw memory {rw} wrong of {raw.Count} - put back, not applied"); Restore(); _apply = false; return; }
            for (int i = 0; i < src.Count; i++) { bool good = i < back.Count && back[i].Vertices != null && back[i].Vertices.Length == src[i].Count; if (good) for (int k = 0; k < src[i].Count; k++) good &= Mathf.Abs(back[i].Vertices[k].X - src[i][k].x) < .01f && Mathf.Abs(back[i].Vertices[k].Y - src[i][k].y) < .01f; if (!good) { wrong++; if (first == "") first = "#" + i; } }
            int pw = 0, ow = 0; string smp = ""; foreach (var t in _placed)
            {
                var q = Raw(t.a, out string kn, out float rx, out float ry); bool good = q && kn == "ExplicitVector2SValue" && Mathf.Abs(rx - t.x) < .01f && Mathf.Abs(ry - t.y) < .01f; if (!good) pw++;
                string os = ""; try { var o = t.a.SpawnPosition.GetVector2Value(null); os = o is null ? "null" : !o.hasValue ? "absent" : o.hasValue + " " + N(o.value.X) + "/" + N(o.value.Y); if (o is null || !o.hasValue || Mathf.Abs(o.value.X - t.x) > .01f) ow++; } catch (Exception e) { ow++; os = e.GetType().Name; }
                if (smp == "" || (!good && pw == 1)) smp += $" [{t.a.DisplayName}: wanted {N(t.x)}/{N(t.y)}, memory {kn} {N(rx)}/{N(ry)}, wrapper {os}]";
            }
            Plugin.L.LogInfo($"aiamap: POSITIONS: raw {pw} wrong of {_placed.Count}; through the wrapper {ow} differ (not used to decide); stock sample {_stockPos};{smp}");
            Plugin.L.LogInfo($"aiamap: READ BACK: raw memory {rw} wrong of {raw.Count}; {src.Count} walls, {wrong} wrong; {_placed.Count} positions, {pw} wrong {first}");
            if (wrong > 0 || pw > 0) { Plugin.L.LogError("aiamap: the game would see damaged data - put back, not applied"); Restore(); _apply = false; return; }
            string err = ""; bool ok; try { ok = _cfg.IsValid(out err); } catch (Exception e) { ok = false; err = e.Message; }
            int np = new[] { "strategic_points", "critical_locations", "relics", "slag_deposits" }.Sum(k => _lay.RootElement.GetProperty(k).GetArrayLength()); IconHook.Factor = np > 24 ? Mathf.Sqrt(24f / np) : 1f; { var fr = _lay.RootElement.GetProperty("dow4_rect").EnumerateArray().Select(q => q.GetSingle()).ToArray(); float load = fr[2] / 15f * fr[3] / 15f * np / (43f * 51f * 14f); ThinkHook.Clear(); ThinkHook.Every = Mathf.Clamp(Mathf.RoundToInt(load * .75f), 1, 90); Plugin.L.LogInfo($"aiamap: AI route work is {N(load)} x the stock map: every route refreshes once in {ThinkHook.Every} plans"); }
            Plugin.L.LogInfo($"aiamap: APPLIED '{_layName}' on {_scn}: {stock} stock walls kept, {all.Count - stock} of ours added (turned like the stock ones, net {N(so)}); {txt}; plan: every copy is changed as the game loads it ({PlanHook.Loads} so far); config check {(ok ? "valid" : "INVALID " + err)}");
            if (!ok) { Restore(); _apply = false; } else if (_entry && pristineScenario!=null) RegisterAtlas(cs.Cast<ConfigService>(), pristineScenario, pristineField);
            if (_entry) { Cams(); PlanHook.Active = false; AppDomain.CurrentDomain.SetData("aia.map.active", false); DisarmWinter(); }      // asleep until a battle on our map starts
        }

        /// the HQ and the AI's building plots come from one BaseTemplate per map: every plot moves (and turns) with the stock HQ it lies closest to
        /// capture point icons: 60 (70 under the mouse) x map scale in the stock game, whatever the number of points
        internal static class IconHook
        {
            internal static float Factor = 1f; static int _n; static bool _bad;
            internal static void Before(KingArt.UI.DataBindingItems.InGameHud.MiniMapCapturePointViewModel __instance)
            {
                if (_bad || Factor >= 1f || !PlanHook.Active || __instance == null) return;
                try { float a = __instance.GetIndicatorSize() * Factor, b = __instance.GetIndicatorHoverSize() * Factor; if (Math.Abs(__instance._notHoveredSize - a) < .01f && Math.Abs(__instance._hoveredSize - b) < .01f) return; float was = __instance._notHoveredSize; __instance._notHoveredSize = a; __instance._hoveredSize = b; if (_n++ < 2) Plugin.L.LogInfo($"aiamap: minimap icon {N(was)} -> {N(a)}"); }
                catch (Exception e) { _bad = true; Plugin.L.LogError("aiamap: minimap icons left alone: " + e.Message); }
            }
        }
        /// runs on the game's simulation thread
        internal static class ThinkHook
        {
            internal static int Every = 1; static int _plan; static long _ran, _skipped; static readonly Dictionary<IntPtr, (int target, int next)> _t = new Dictionary<IntPtr, (int, int)>(); static bool _bad;
            internal static string Report() { string q = $"route refreshes run {_ran}, saved {_skipped} in {_plan} plans, every {Every} plans"; return q; }
            internal static void Clear() { Muster.Clear(); _t.Clear(); _plan = 0; _ran = _skipped = 0; }
            internal static void Plan(KingArt.BattleLib.AI.AISystem __instance) { _plan++; Muster.BeforePlan(__instance); }
            internal static bool Task(KingArt.BattleLib.AI.Skirmish.ConquerTask __instance)
            {
                if (Every <= 1 || _bad || !PlanHook.Active) return true;
                try
                {
                    var p = __instance.Pointer; int target = __instance.ConquerTargetEntityId;
                    if (_t.TryGetValue(p, out var q) && q.target == target && _plan < q.next) { _skipped++; return false; }
                    _t[p] = (target, _plan + Every + (int)((p.ToInt64() >> 4) & 7) * Every / 16); _ran++; return true;      // a new target at once, known ones spread out
                }
                catch (Exception e) { _bad = true; Plugin.L.LogError("aiamap: AI routes back to stock: " + e.Message); return true; }
            }
        }
        internal static class BaseHook
        {
            static readonly HashSet<IntPtr> _seen = new HashSet<IntPtr>(); internal static void Clear() { _seen.Clear(); } static readonly (int slot, float x, float y)[] Stock = { (1, 9.72f, 346.98f), (2, 37.23f, 13.07f), (3, 8.86f, -273.13f), (4, 377.24f, 343.46f), (5, 343.35f, -6.34f), (6, 401.23f, -270.68f) };   // measured in A5 / A6 on Highlands_PrismSite_mp_6p_01
            static int _lg, _lgOff;
            /// List<PlotStructureLegalResult>: a struct with a string inside, so it is changed in place in memory (24 bytes: name, legal, inside, X, Y, turn in degrees)
            static void MoveLegal(KingArt.BattleLib.BattlePlan.BaseTemplatePlot p, float hx, float hy, float nx, float ny, float co, float si, float deg, List<List<Vector2>> walls)
            {
                var l = p.StructureLegalResults; if (l == null || l.Pointer == IntPtr.Zero) return; IntPtr lc = IL2CPP.il2cpp_object_get_class(l.Pointer); int Off(IntPtr k, string f) { var q = IL2CPP.il2cpp_class_get_field_from_name(k, f); if (q == IntPtr.Zero) q = IL2CPP.il2cpp_class_get_field_from_name(k, "<" + f + ">k__BackingField"); if (q == IntPtr.Zero) throw new Exception("no field " + f); return (int)IL2CPP.il2cpp_field_get_offset(q); }
                int n = Marshal.ReadInt32(l.Pointer + Off(lc, "_size")); if (n <= 0) return; IntPtr arr = Marshal.ReadIntPtr(l.Pointer + Off(lc, "_items")); IntPtr ac = IL2CPP.il2cpp_object_get_class(arr), ec = IL2CPP.il2cpp_class_get_element_class(ac); int es = (int)IL2CPP.il2cpp_array_element_size(ac), h = 2 * IntPtr.Size, oP = Off(ec, "Position") - h, oR = Off(ec, "Rotation") - h, oL = Off(ec, "IsLegal") - h;
                if (es != 24 || oP != 12 || oR != 20 || oL != 8) throw new Exception($"building spot struct is not as expected: size {es}, {oP} / {oR} / {oL}");
                float F(IntPtr a) => BitConverter.Int32BitsToSingle(Marshal.ReadInt32(a)); void W(IntPtr a, float v) => Marshal.WriteInt32(a, BitConverter.SingleToInt32Bits(v));
                for (int i = 0; i < n; i++) { IntPtr a = arr + 4 * IntPtr.Size + i * es; float dx = F(a + oP) - hx, dy = F(a + oP + 4) - hy, x = nx + co * dx - si * dy, y = ny + si * dx + co * dy; W(a + oP, x); W(a + oP + 4, y); W(a + oR, F(a + oR) + deg); _lg++; if (walls.Any(q => Inside(q, x, y))) { Marshal.WriteByte(a + oL, 0); _lgOff++; } }
            }
            static void Move(KingArt.BattleLib.BattlePlan.BaseTemplate tpl)
            {
                        if (_seen.Contains(tpl.Pointer)) return;
                    var work=tpl.MemberwiseClone().Cast<BaseTemplate>(); AdaptPlots(work);
                    var r = _lay.RootElement; var st = r.GetProperty("starts").EnumerateArray().ToArray(); float mx = st.Average(q => q.GetProperty("x").GetSingle()), my = st.Average(q => q.GetProperty("z").GetSingle()); var all = new List<List<Vector2>>(); foreach (var k in new[] { "holes_convex", "void_convex" }) foreach (var h in r.GetProperty(k).EnumerateArray()) all.Add(h.EnumerateArray().Select(q => new Vector2(q[0].GetSingle(), q[1].GetSingle())).ToList());
                        var sb = new StringBuilder(); int n = 0, inWall = 0; var rows = new List<string>(); var hqDir = new Dictionary<int, float>();
                        for (int pass = 0; pass < 2; pass++) for (int i = 0; i < work.Plots.Count; i++)
                        {
                            var p = work.Plots[i]; if (p == null) continue; float px = p.Position.X, py = p.Position.Y; var s0 = Stock.OrderBy(a => (a.x - px) * (a.x - px) + (a.y - py) * (a.y - py)).First(); float d0 = Mathf.Sqrt((s0.x - px) * (s0.x - px) + (s0.y - py) * (s0.y - py));
                            if (pass == 0) { if (d0 < 12f && !hqDir.ContainsKey(s0.slot)) hqDir[s0.slot] = Mathf.Atan2(p.Direction.Y, p.Direction.X); continue; }
                            int destSlot=p.Id>=1000 ? (s0.slot==1?7:8) : s0.slot; if (destSlot>Slots) continue; var m = st.First(a => a.GetProperty("slot").GetInt32() == destSlot); float nx = m.GetProperty("x").GetSingle(), ny = m.GetProperty("z").GetSingle(), want = Mathf.Atan2(my - ny, mx - nx), turn = hqDir.TryGetValue(s0.slot, out float hd) ? want - hd : 0f, co = Mathf.Cos(turn), si = Mathf.Sin(turn), dx = px - s0.x, dy = py - s0.y;
                            float qx = nx + co * dx - si * dy, qy = ny + si * dx + co * dy; if (r.TryGetProperty("base_plots", out var bp) && bp.TryGetProperty(p.Id.ToString(), out var to)) { float tx = to[0].GetSingle(), ty = to[1].GetSingle(); nx += tx - qx; ny += ty - qy; qx = tx; qy = ty; }
                            float r0 = p.Rotation; var dir0 = p.Direction; bool deg = Mathf.Abs(r0) > 7f; float back = deg ? r0 * Mathf.Deg2Rad : r0; float sg = Mathf.Abs(Mathf.Cos(back) - dir0.X) + Mathf.Abs(Mathf.Sin(back) - dir0.Y) < .05f ? 1f : -1f;
                            p.Position = V(qx, qy); p.Rotation = r0 + sg * (deg ? turn * Mathf.Rad2Deg : turn); bool bad = all.Any(a => Inside(a, qx, qy)); if (bad) inWall++; MoveLegal(p, s0.x, s0.y, nx, ny, co, si, sg * turn * Mathf.Rad2Deg, all); n++; rows.Add(string.Join("\t", destSlot, p.Id, p.Identifier, N(px), N(py), N(r0), N(dir0.X), N(dir0.Y), N(d0), N(qx), N(qy), N(p.Rotation), bad ? "IN WALL" : ""));
                        }
                        if(n!=work.Plots.Count)throw new InvalidDataException("Incomplete plot transformation");
                        tpl.Plots=work.Plots;_seen.Add(tpl.Pointer);
                        if (Plugin.IsTest) File.WriteAllLines(Path.Combine(Plugin.Dir, "baseplots_" + _seen.Count + ".tsv"), rows.Prepend("slot\tid\tplot\tx0\ty0\trot0\tdirx0\tdiry0\tfrom_hq\tx\ty\trot\tnote"));
                        Plugin.L.LogInfo($"aiamap: building spots: {_lg} moved, {_lgOff} of them now in a wall and marked not legal"); _lg = _lgOff = 0;
                        Plugin.L.LogInfo($"aiamap: BASE PLOTS of '{tpl.Identifier}' (copy {_seen.Count}): {n} moved with their base, {hqDir.Count} HQ plots found, {inWall} now inside one of our walls");
            }
            internal static void BeforeAi(KingArt.BattleLib.BattlePlan.BaseTemplate __0)
            {
                try { Plugin.L.LogInfo($"aiamap: a computer player gets its base template '{__0?.Identifier}' (armed {PlanHook.Armed}, already moved {(__0 != null && _seen.Contains(__0.Pointer))})"); if (PlanHook.Armed && PlanHook.Active && _base == "Highlands_PrismSite_mp_6p_01" && __0?.Plots != null && __0.Identifier == "HL_PS_6P_01_BP_Template_01") Move(__0); }
                catch (Exception e) { Plugin.L.LogError("aiamap: AI base template: " + e); }
            }
            internal static void Before()
            {
                if (!PlanHook.Armed || !PlanHook.Active || _base != "Highlands_PrismSite_mp_6p_01") return;
                try
                {
var ps = Battle.Instance?._battleParticipantSystem; if (ps == null) { Plugin.L.LogWarning("aiamap: base plots: no participant system"); return; }
                    for (int slot = 1; slot <= Slots; slot++)
                    {
                        if (!ps.TryGetOperatorBaseTemplate((KingArt.BattleLib.Factions.BattleSlotId)slot, out var tpl) || tpl?.Plots == null) { Plugin.L.LogInfo($"aiamap: base plots: slot {slot} has no template"); continue; }
                        Move(tpl);
                    }
                }
                catch (Exception e) { Plugin.L.LogError("aiamap: base plots: " + e); }
            }
        }
        /// postfix of the game's only battle plan loader; every copy of OUR scenario's plan is moved before anybody reads it
        internal static class PlanHook
        {
            internal static bool Armed, Active = true; internal static int Loads, Moved; internal static string Text = "";
            internal static void After(string __0, BattlePlanConfig __result)
            {
                string selected = null;
                if(_entry) {
                    selected=EntryHook.Consume(__0);
                    if(selected==null) {
                        if(LastBattle==IntPtr.Zero && string.Equals(Path.GetFileNameWithoutExtension(__0),_base,StringComparison.OrdinalIgnoreCase)) {
                            Active=false; AppDomain.CurrentDomain.SetData("aia.map.active",false); DisarmWinter();
                        }
                        return;
                    }
                    Active=false;AppDomain.CurrentDomain.SetData("aia.map.active",false); DisarmWinter();Moved=-1;
                }
                if (!Armed || __result?.Data?.InstantActions == null) return;
                try
                {
                    string f = Path.GetFileNameWithoutExtension(__0 ?? ""); if (!_entry && !string.Equals(f, _scn, StringComparison.OrdinalIgnoreCase) && !(__0 ?? "").Contains(_scn)) return;
                    if(_entry){
                        if(Registry.TryGetValue(selected,out var entry))Activate(entry);
                        else if(selected!=EntryId||Registry.Count!=0)throw new InvalidDataException("Unknown Atlas plan");
                        Cams();
                    }
                    _plan = __result; _placed.Clear(); Moved = MovePlan(_lay.RootElement, out Text); Loads++; int bad = 0; foreach (var t in _placed) if (!Raw(t.a, out _, out float x, out float y) || Mathf.Abs(x - t.x) > .01f || Mathf.Abs(y - t.y) > .01f) bad++;
                    if(_entry){
                        var root=_lay.RootElement;
                        int objectives=new[]{"strategic_points","critical_locations","relics","slag_deposits"}.Sum(k=>root.GetProperty(k).GetArrayLength());
                        if(_maxPoints>0)objectives=Math.Min(objectives,_maxPoints);
                        if(bad!=0||Moved<=0||Moved!=_placed.Count||(!_noNew&&Moved!=Slots*7+objectives))throw new InvalidDataException($"Invalid plan {selected}: moved {Moved}, bad {bad} ({Text})");
                        AdmitWinter(selected,Moved);
                        Active=true; AppDomain.CurrentDomain.SetData("aia.map.active",true);
                        Plugin.L.LogInfo($"atlas-map selected {selected} slots={Slots} moved={Moved}");
                    }
                    Plugin.L.LogInfo($"aiamap: PLAN COPY {Loads} ({f}): {Moved} actions moved, {bad} positions wrong, {__result.Data.InstantActions.Count} actions in it; {Text}");
                }
                catch (Exception e) { Moved = -1; Text = e.GetType().Name + ": " + e.Message; Plugin.L.LogError("aiamap: plan hook: " + Text); }
            }
        }
        static string _stockPos = "";
        /// the position object as it lies in memory: object header (16 bytes), then X and Y
        static bool Raw(AbstractSpawnEntityScriptingActionConfig a, out string cls, out float x, out float y)
        {
            cls = "none"; x = y = float.NaN; var sp = a.SpawnPosition; if (sp == null || sp.Pointer == IntPtr.Zero) return false;
            cls = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(IL2CPP.il2cpp_object_get_class(sp.Pointer))); if (cls != "ExplicitVector2SValue") return false;
            x = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(sp.Pointer + 2 * IntPtr.Size)); y = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(sp.Pointer + 2 * IntPtr.Size + 4)); return true;
        }
        static Vector4 _clamp;
        /// the interop's List.Add hands the il2cpp box over for this struct (the first 16 bytes are then the header): write the values ourselves
        static Il2Gen.List<ConvexPolygon> MakeWalls(List<(Il2CppStructArray<Vector2D> v, int los)> w)
        {
            var l = new Il2Gen.List<ConvexPolygon>(w.Count); IntPtr lc = IL2CPP.il2cpp_object_get_class(l.Pointer);
            int Off(IntPtr k, string f) { var q = IL2CPP.il2cpp_class_get_field_from_name(k, f); if (q == IntPtr.Zero) throw new Exception("no field " + f); return (int)IL2CPP.il2cpp_field_get_offset(q); }
            IntPtr arr = Marshal.ReadIntPtr(l.Pointer + Off(lc, "_items")); if (arr == IntPtr.Zero || IL2CPP.il2cpp_array_length(arr) < w.Count) throw new Exception("list has no room");
            IntPtr ec = Il2CppClassPointerStore<ConvexPolygon>.NativeClassPtr; int es = (int)IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(arr)); string vf = "Vertices", lf = "LineOfSightHeight";
            if (IL2CPP.il2cpp_class_get_field_from_name(ec, vf) == IntPtr.Zero) { vf = "<Vertices>k__BackingField"; lf = "<LineOfSightHeight>k__BackingField"; }
            int hdr = 2 * IntPtr.Size, vo = Off(ec, vf) - hdr, lo = Off(ec, lf) - hdr; if (es != 16 || vo != 0 || lo != 8) throw new Exception($"wall struct is not as expected: size {es}, offsets {vo} / {lo}");
            for (int i = 0; i < w.Count; i++) { IntPtr at = arr + 4 * IntPtr.Size + i * es; IL2CPP.il2cpp_gc_wbarrier_set_field(arr, at + vo, w[i].v.Pointer); Marshal.WriteInt32(at + lo, w[i].los); }
            Marshal.WriteInt32(l.Pointer + Off(lc, "_size"), w.Count); GC.KeepAlive(w); return l;
        }
        static IntPtr Items(Il2Gen.List<ConvexPolygon> l) { var f = IL2CPP.il2cpp_class_get_field_from_name(IL2CPP.il2cpp_object_get_class(l.Pointer), "_items"); return Marshal.ReadIntPtr(l.Pointer + (int)IL2CPP.il2cpp_field_get_offset(f)); }
        /// no accessor involved: the stock part must be byte-identical to the game's own list, ours must point at our arrays
        static int RawWrong(Il2Gen.List<ConvexPolygon> now, Il2Gen.List<ConvexPolygon> old, List<(Il2CppStructArray<Vector2D> v, int los)> raw)
        {
            if (now == null || now.Count != raw.Count) return raw.Count; int bad = 0, stock = old?.Count ?? 0; IntPtr a = Items(now) + 4 * IntPtr.Size, o = stock > 0 ? Items(old) + 4 * IntPtr.Size : IntPtr.Zero;
            for (int i = 0; i < raw.Count; i++) { IntPtr wantP = i < stock ? Marshal.ReadIntPtr(o + i * 16) : raw[i].v.Pointer; int wantL = i < stock ? Marshal.ReadInt32(o + i * 16 + 8) : raw[i].los; if (wantP == IntPtr.Zero || Marshal.ReadIntPtr(a + i * 16) != wantP || Marshal.ReadInt32(a + i * 16 + 8) != wantL) bad++; }
            return bad;
        }
        static BattlePlanConfig _plan; static ScenarioConfig _scen; static readonly List<(AbstractSpawnEntityScriptingActionConfig a, float x, float y)> _placed = new List<(AbstractSpawnEntityScriptingActionConfig, float, float)>(); static readonly List<Action> _undo = new List<Action>(); static int _added;
        static readonly List<Action> _cam = new List<Action>(); static void Cams() { for (int i = _cam.Count - 1; i >= 0; i--) try { _cam[i](); } catch { } _cam.Clear(); }
        static void UndoPlan() { for (int i = _undo.Count - 1; i >= 0; i--) try { _undo[i](); } catch (Exception e) { Plugin.L.LogWarning("aiamap: undo: " + e.Message); } _undo.Clear(); }
        static void Put(AbstractSpawnEntityScriptingActionConfig a, float x, float y, float dir)
        {
            if (_stockPos == "") { bool ok = Raw(a, out string kn, out float rx, out float ry); string os; try { var o = a.SpawnPosition.GetVector2Value(null); os = o.hasValue + " " + N(o.value.X) + "/" + N(o.value.Y); } catch (Exception e) { os = e.GetType().Name; } _stockPos = $"{a.DisplayName}: {kn} {N(rx)}/{N(ry)} ok {ok}, wrapper {os}, old field {N(a.Position.X)}/{N(a.Position.Y)}"; }
            var op = a.SpawnPosition; var ot = a.PositionType; var oq = a.Position; float od = a.Direction; _undo.Add(() => { a.SpawnPosition = op; a.PositionType = ot; a.Position = oq; a.Direction = od; });
            var v = V(x, y); a.Position = v; a.PositionType = EntitySpawnPosition.WorldPosition; a.SpawnPosition = new IVector2ScriptingValue(new ExplicitVector2SValue(v).BoxIl2CppObject().Pointer); a.Direction = dir; _placed.Add((a, x, y));
        }
        /// moves every start group and every neutral point; returns how many actions were placed, or -1
        static int MovePlan(JsonElement r, out string txt)
        {
            var d = _plan.Data; AdaptSlots(d,Slots); var ia = d.InstantActions; var rc = r.GetProperty("dow4_rect").EnumerateArray().Select(q => q.GetSingle()).ToArray(); var st = r.GetProperty("starts").EnumerateArray().ToArray();
            float F(JsonElement m, string k) => m.GetProperty(k).GetSingle(); float mx = st.Average(q => F(q, "x")), my = st.Average(q => F(q, "z"));
            var hq = new Dictionary<int, (float x, float y, float a)>(); foreach (var q in st) { float x = F(q, "x"), y = F(q, "z"); hq[q.GetProperty("slot").GetInt32()] = (x, y, Mathf.Atan2(my - y, mx - x)); }
            var spots = new Dictionary<(int, string), Vector2>(); if (!r.TryGetProperty("placements", out var pl) || !r.GetProperty("placements_ok").GetBoolean()) { txt = "layout has no checked placements"; return -1; }
            foreach (var q in pl.EnumerateArray()) foreach (var e in q.EnumerateObject()) if (e.Name != "slot") spots[(q.GetProperty("slot").GetInt32(), e.Name)] = new Vector2(e.Value[0].GetSingle(), e.Value[1].GetSingle());
            var neutral = new List<SpawnStructureScriptingActionConfig>(); var tur = new Dictionary<int, int>(); int n = 0, hqs = 0; var headquarters=new HashSet<int>(); var other = new List<string>();
            for (int i = 0; i < ia.Count; i++)
            {
                var a = Real(ia[i]) as AbstractSpawnEntityScriptingActionConfig; if (a == null) continue; int slot = (int)a.BattleSlotId;
                if (a is SpawnStructureScriptingActionConfig sc && slot == 0) { neutral.Add(sc); continue; }
                if (!hq.TryGetValue(slot, out var h)) { other.Add(a.DisplayName + " slot " + slot); continue; }
                string nm = a.DisplayName ?? "", kind;
                if (nm.Contains("HQ")) { if(!headquarters.Add(slot))throw new InvalidDataException("Repeated HQ"); hqs++; Put(a, h.x, h.y, h.a); n++; continue; }
                if (nm.Contains("Turret")) { tur.TryGetValue(slot, out int k); tur[slot] = k + 1; kind = "turret" + (k + 1); } else kind = nm.Contains("Builder") ? "builder" : nm.Contains("Additional") ? "additional" : nm.Contains("Hero") ? "hero" : "units";
                if (!spots.TryGetValue((slot, kind), out var sp)) { txt = $"no free spot in the layout for slot {slot} {kind} ({nm})"; return -1; }
                spots.Remove((slot, kind)); Put(a, sp.x, sp.y, h.a); n++;
            }
            if(spots.Count>0||other.Count>0)throw new InvalidDataException("Unused placements or invalid player action"); if (hqs != hq.Count) { txt = $"{hqs} HQ actions for {hq.Count} starts"; return -1; }
            // points: the stock ones are re-used per kind, the missing ones are added
            var want = new List<(string id, float x, float y)>(); foreach (var k in new[] { "strategic_points", "critical_locations", "relics", "slag_deposits" }) foreach (var m in r.GetProperty(k).EnumerateArray()) want.Add((k[0] == 's' && k[1] == 't' || k[0] == 'c' ? "bdg_com_requisition_s1" : "bdg_com_powernode_open_s1", F(m, "x"), F(m, "z")));
            if (_maxPoints > 0 && _maxPoints < want.Count) { int all = want.Count; want = Enumerable.Range(0, _maxPoints).Select(i => want[i * all / _maxPoints]).ToList(); }
            var pool = neutral.ToList(); int reused = 0; _added = 0; int suid = d.NextSUID; int suid0 = suid; _undo.Add(() => { d.NextSUID = suid0; });
            foreach (var w in want)
            {
                var a = pool.FirstOrDefault(q => q.StructureIdentifier == w.id); float dir = Mathf.Atan2(my - w.y, mx - w.x);
                if (a != null) { pool.Remove(a); reused++; Put(a, w.x, w.y, dir); n++; continue; }
                if (_noNew) continue;
                var t = neutral.FirstOrDefault(q => q.StructureIdentifier == w.id) ?? neutral.First(q => q.StructureIdentifier.StartsWith("bdg_com")); var c = t.MemberwiseClone().Cast<SpawnStructureScriptingActionConfig>(); c.StructureIdentifier = w.id;
                c.Enabled = true; c.SUID = suid++;
                Put(c, w.x, w.y, dir); ia.Add(c); _undo.Add(() => { ia.RemoveAt(ia.Count - 1); }); _added++; n++;
            }
            d.NextSUID = suid; foreach (var a in pool) { bool was = a.Enabled; var b = a; _undo.Add(() => { b.Enabled = was; }); a.Enabled = false; for (int i = ia.Count - 1; i >= 0; i--) if (ia[i] != null && ia[i].Pointer == a.Pointer) { var gone = ia[i]; ia.RemoveAt(i); _undo.Add(() => { ia.Add(gone); }); } }   // the game builds it even when Enabled is false
            int cam = 0; var bs = _scen?.BattleSlotsConfig; if (bs != null) foreach (var p in bs.GetType().GetProperties()) { if (cam > 0 || !p.PropertyType.Name.Contains("BattleSlotConfig") && !p.PropertyType.ToString().Contains("BattleSlotConfig")) continue; try { if (p.GetValue(bs) is Il2Gen.List<BattleSlotConfig> l) for (int i = 0; i < l.Count; i++) { var q = l[i]; if (q != null && hq.TryGetValue((int)q.BattleSlotId, out var h)) { var o = q.CameraStartPosition; (_entry && !_ownSlots ? _cam : _undo).Add(() => { q.CameraStartPosition = o; }); q.CameraStartPosition = V(h.x, h.y); cam++; } } } catch { } }
            txt = $"{hqs} HQs, {n} actions placed, points {want.Count} ({reused} stock ones re-used, {_added} added, {pool.Count} spare switched off), cameras {cam}" + (other.Count > 0 ? ", untouched: " + string.Join(" / ", other) : ""); return n;
        }
        /// the stock scenery is never loaded: scene pieces and everything in the config that stands for a stock rock, ruin or wreck
        static void Strip()
        {
            if (_lay.RootElement.TryGetProperty("world_border", out var wb))
            {
                var q = wb.EnumerateArray().Select(v => v.GetSingle()).ToArray(); var c0 = _cfg; var ow = c0.WorldBorder; var oa = c0.PlayableArea; _undo.Add(() => { c0.WorldBorder = ow; c0.PlayableArea = oa; });
                Il2CppStructArray<Vector2D> Fit(Il2CppStructArray<Vector2D> a, float m) { float x0 = a.Min(v => v.X), x1 = a.Max(v => v.X), y0 = a.Min(v => v.Y), y1 = a.Max(v => v.Y); var n = new Il2CppStructArray<Vector2D>(a.Length); for (int i = 0; i < a.Length; i++) n[i] = V(q[0] + m + (a[i].X - x0) / (x1 - x0) * (q[2] - 2 * m), q[1] + m + (a[i].Y - y0) / (y1 - y0) * (q[2] - 2 * m)); return n; }
                if (oa != null && oa.Length == 4) { if (ow != null && ow.Length >= 4) c0.WorldBorder = Fit(ow, 0f); c0.PlayableArea = Fit(oa, 0f); Plugin.L.LogInfo($"aiamap: BORDER: {ow?.Length ?? 0} + {oa.Length} corners, now a {N(q[2])} m square at {N(q[0])} / {N(q[1])}"); } else Plugin.L.LogWarning($"aiamap: border left alone ({ow?.Length} / {oa?.Length} corners)");
            }
            var c = _cfg; var sc = c.Scenes; var zs = c.ZoneScenes; var co = c.Covers; var ga = c.Garrisons; var mc = c.ManableConnectors; var mo = c.MediumObstacles; var md = c.MediumDestructibleObstacles; var ob = c.Obstacles;
            _undo.Add(() => { c.Scenes = sc; c.ZoneScenes = zs; c.Covers = co; c.Garrisons = ga; c.ManableConnectors = mc; c.MediumObstacles = mo; c.MediumDestructibleObstacles = md; c.Obstacles = ob; });
            var all = new List<string>(); if (sc != null) for (int i = 0; i < sc.Length; i++) all.Add(sc[i]); string master = ""; try { var sceneName = c.MasterSceneName; if (sceneName is not null && sceneName.hasValue) master = sceneName.value; } catch { }
            var keep = all.Where(q => q.IndexOf("chunk", StringComparison.OrdinalIgnoreCase) < 0).ToArray(); Plugin.L.LogInfo($"aiamap: BARE: scenes [{string.Join(", ", all)}] master '{master}' -> keep [{string.Join(", ", keep)}]; {zs?.Length ?? 0} zone scenes, {co?.Count ?? 0} covers, {ga?.Count ?? 0} garrisons, {mo?.Count ?? 0} + {md?.Count ?? 0} medium obstacles, {_oldConvex?.Count ?? 0} walls dropped");
            var na = new Il2CppStringArray(keep.Length); for (int i = 0; i < keep.Length; i++) na[i] = keep[i]; c.Scenes = na; c.ZoneScenes = new Il2CppStringArray(0);
            if (co != null) c.Covers = new Il2Gen.List<KingArt.BattleLib.ManableStructure.ManableStructureConfig>(); if (ga != null) c.Garrisons = new Il2Gen.List<KingArt.BattleLib.ManableStructure.ManableStructureConfig>(); if (mc != null) c.ManableConnectors = new Il2Gen.List<KingArt.BattleLib.ManableStructure.ManableConnectorConfig>();
            if (mo != null) c.MediumObstacles = new Il2Gen.List<MediumDestructibleObstacle>(); if (md != null) c.MediumDestructibleObstacles = new Il2Gen.List<Il2CppStructArray<Vector2D>>(); if (ob != null) c.Obstacles = new Il2Gen.List<Il2CppStructArray<Vector2D>>();
        }
        /// own entry: the map stays, only what belongs to one battle is forgotten
        static void NextBattle()
        {
            PlanHook.Active = false; AppDomain.CurrentDomain.SetData("aia.map.active", false); DisarmWinter(); Cams();
            _ver=null; _done = false; _battleSince = -1f; _builtSince = 0f; _pt.Clear(); _set.Clear(); _incLog = 0; _grown = -999f; _gt0 = -1f; _gn = 0; BaseHook.Clear(); ThinkHook.Clear(); _incOff=false; _mindOff=false; _undo.Clear(); _plan=null; Plugin.L.LogInfo("aiamap: battle over, ready for the next one");
        }
        static void Restore()
        {
            if (_cfg == null) return;
            _cfg.ConvexPolygons = _oldConvex; PlanHook.Armed = false; UndoPlan(); _cfg = null; Plugin.L.LogInfo("aiamap: stock battlefield values put back");
        }

        static bool Inside(List<Vector2> poly, float x, float y)
        {
            bool c = false; for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if (poly[i].y > y != poly[j].y > y && x < (poly[j].x - poly[i].x) * (y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x) c = !c;
            return c;
        }
        static float EdgeDist(List<Vector2> poly, Vector2 q)
        {
            float best = 1e9f; for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            { var d = poly[i] - poly[j]; float t = d.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(q - poly[j], d) / d.sqrMagnitude); best = Mathf.Min(best, (poly[j] + d * t - q).magnitude); }
            return best;
        }
        static Vector2D V(float x, float y) { var v = new Vector2D(); v.X = x; v.Y = y; return v; }
        static bool Legal(Battle b, float x, float y) => b._navigationSystem.IsLegalPosition(V(x, y), NavMeshType.Ground);

        /// the finished battle against the layout: a 6 m grid (cells closer than 3 m to an edge are not judged), starts, points, one connected area
        static bool? _test; internal static bool Test => _test ??= File.Exists(Path.Combine(Plugin.Dir, "test.flag"));
        static IEnumerator<int> _ver; static Battle _verB;
        /// one slice a frame; stops by itself when the battle it belongs to is gone
        internal static void VerifySlice(Battle b) { if (_ver == null) return; if (_verB != null && b != _verB) { _ver = null; _verB = null; return; } _verB = b; try { if (!_ver.MoveNext()) { _ver = null; _verB = null; } } catch (Exception e) { _ver = null; _verB = null; Plugin.L.LogError("aiamap: check stopped: " + e); } }
        static IEnumerable<int> Verify(Battle b)
        {
            if (b._battlefieldConfig.Identifier != null && _cfg != null && b._battlefieldConfig.Identifier != _cfg.Identifier) { Plugin.L.LogWarning("aiamap: this battle runs on another battlefield - nothing to verify"); yield break; } var sw = System.Diagnostics.Stopwatch.StartNew(); var all = System.Diagnostics.Stopwatch.StartNew();
            var r = _lay.RootElement; var polys = new List<List<Vector2>> { r.GetProperty("playable_area").EnumerateArray().Select(p => new Vector2(p[0].GetSingle(), p[1].GetSingle())).ToList() };
            foreach (var h in r.GetProperty("holes").EnumerateArray()) polys.Add(h.EnumerateArray().Select(p => new Vector2(p[0].GetSingle(), p[1].GetSingle())).ToList());
            var rc = r.GetProperty("dow4_rect").EnumerateArray().Select(v => v.GetSingle()).ToArray(); float st = rc[2] > 1000f ? 4f : 2f; int nx = (int)(rc[2] / st), ny = (int)(rc[3] / st); var legal = new bool[nx, ny];
            var stockW = new List<List<Vector2>>(); for (int i = 0; !_bare && _oldConvex != null && i < _oldConvex.Count; i++) { var q = _oldConvex[i].Vertices; var l = new List<Vector2>(); for (int k = 0; k < q.Length; k++) l.Add(new Vector2(q[k].X, q[k].Y)); stockW.Add(l); }
            var sts = new List<(string id, int slot, Vector2 p)>(); { var ss = b._structureSystem.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var en = ss._entityIdToStructureId.Keys.GetEnumerator(); var ks = new List<int>(); while (en.MoveNext()) ks.Add(en.Current); foreach (var k in ks) if (ss._entityIdToStructureId.TryGetValue(k, out var id)) { var p = ss.GetStructurePosition(id); sts.Add((ss.GetIdentifier(id), (int)ss.GetBattleSlotId(id), new Vector2(p.X, p.Y))); } }
            int same = 0, judged = 0, wall = 0, hole = 0;
            for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++)
            {
                if (sw.ElapsedMilliseconds >= 8) { yield return 0; sw.Restart(); } float x = rc[0] + (i + .5f) * st, y = rc[1] + (j + .5f) * st; bool g = legal[i, j] = Legal(b, x, y); if (i % 3 != 1 || j % 3 != 1) continue; if (polys.Min(p => EdgeDist(p, new Vector2(x, y))) < 3f || stockW.Any(p => EdgeDist(p, new Vector2(x, y)) < 3f) || sts.Any(q => (q.p - new Vector2(x, y)).magnitude < 22f)) continue;
                bool want = Inside(polys[0], x, y) && !polys.Skip(1).Any(p => Inside(p, x, y)) && !stockW.Any(p => Inside(p, x, y)); judged++; if (g == want) same++; else if (want) wall++; else hole++;
            }
            var sb = new StringBuilder(); int bad = 0; float far = 0f; var seen = new bool[nx, ny]; var todo = new Queue<(int, int)>(); var s0 = r.GetProperty("starts")[0]; (int, int) Cell(JsonElement m) => ((int)((m.GetProperty("x").GetSingle() - rc[0]) / st), (int)((m.GetProperty("z").GetSingle() - rc[1]) / st));
            var c0 = Cell(s0); for (int rr = 1; rr < (int)(48f / st) && !legal[c0.Item1, c0.Item2]; rr++) for (int i = -rr; i <= rr; i++) for (int j = -rr; j <= rr; j++) { int u = Cell(s0).Item1 + i, w = Cell(s0).Item2 + j; if (u >= 0 && w >= 0 && u < nx && w < ny && legal[u, w] && !legal[c0.Item1, c0.Item2]) c0 = (u, w); }   // the HQ itself stands on its own cell
            if (legal[c0.Item1, c0.Item2]) { seen[c0.Item1, c0.Item2] = true; todo.Enqueue(c0); }
            while (todo.Count > 0) { var (i, j) = todo.Dequeue(); foreach (var (a, d) in new[] { (i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1) }) if (a >= 0 && d >= 0 && a < nx && d < ny && legal[a, d] && !seen[a, d]) { seen[a, d] = true; todo.Enqueue((a, d)); } }
            foreach (var k in new[] { "starts", "strategic_points", "critical_locations", "relics", "slag_deposits" }) foreach (var m in r.GetProperty(k).EnumerateArray())
            {
                float x = m.GetProperty("x").GetSingle(), y = m.GetProperty("z").GetSingle(); var c = Cell(m); bool con = false; int rr = (int)((k == "starts" ? 36f : 18f) / st);
                for (int i = -rr; i <= rr; i++) for (int j = -rr; j <= rr; j++) if (c.Item1 + i >= 0 && c.Item2 + j >= 0 && c.Item1 + i < nx && c.Item2 + j < ny) con |= seen[c.Item1 + i, c.Item2 + j];
                string kind = k == "starts" ? "_hq" : k[0] == 'r' || k[1] == 'l' ? "powernode" : "requisition"; int slot = k == "starts" ? m.GetProperty("slot").GetInt32() : 0; var near = sts.Where(q => q.slot == slot && q.id.Contains(kind)).Select(q => (q.p - new Vector2(x, y)).magnitude).DefaultIfEmpty(999f).Min(); far = Mathf.Max(far, near < 900f ? near : 0f);
                if (!con || near > 8f) { bad++; sb.Append($"{k} {m.GetProperty("number").GetInt32()} {(con ? "" : "not joined to start 1 ")}{(near > 900f ? "MISSING" : near > 8f ? "off by " + N(near) + " m" : "")}; "); }
            }
            File.WriteAllLines(Path.Combine(Plugin.Dir, "structures_" + _scn + ".tsv"), sts.Select(q => $"{q.slot}\t{q.id}\t{N(q.p.x)}\t{N(q.p.y)}"));
            File.WriteAllLines(Path.Combine(Plugin.Dir, "walkgrid_" + _scn + ".txt"), Enumerable.Range(0, ny).Select(j => new string(Enumerable.Range(0, nx).Select(i => legal[i, j] ? (seen[i, j] ? '1' : '2') : '0').ToArray())));
            float pc = judged > 0 ? 100f * same / judged : 0f; string t = $"grid agreement {N(pc)} % of {judged} cells ({wall} blocked that should be open, {hole} open that should be blocked); {sts.Count} structures stand; farthest from its planned spot {N(far)} m; starts and points with a problem: {bad} of 80: {sb}";
            Plugin.L.LogInfo("aiamap: VERIFY " + (pc >= 98f && bad == 0 ? "PASS " : "FAIL ") + t + $" (checked over {all.ElapsedMilliseconds / 1000} s)"); File.WriteAllText(Path.Combine(Plugin.Dir, "verify_" + _scn + ".json"), "{\"pass\":" + (pc >= 98f && bad == 0 ? "true" : "false") + ",\"text\":" + Q(t) + "}");
        }

        static int StructureCount(Battle b)
        {
            try { var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); return ss?._entityIdToStructureId?.Count ?? 0; } catch { return 0; }
        }
        // ---- dump
        static string Convex(BattlefieldConfig c) { var cv = new List<string>(); if (c.ConvexPolygons != null) for (int i = 0; i < c.ConvexPolygons.Count; i++) { var p = c.ConvexPolygons[i]; cv.Add("{\"los\":" + Q(p.LineOfSightHeight.ToString()) + ",\"v\":" + Pts(p.Vertices) + "}"); } return "[" + string.Join(",\n", cv) + "]"; }
        static void DumpAll()
        {
            IConfigService cs; try { cs = ServiceLocator.GetService<IConfigService>(); } catch { return; } if (cs == null) return;
            var scs = new Il2Gen.List<ScenarioConfig>(); var names = new Il2Gen.List<string>(); var bfs = new Il2Gen.List<BattlefieldConfig>(); cs.GetFilteredScenarioConfigs(scs, names, bfs, ScenarioModes.Skirmish); if (scs.Count == 0) return;
            _allDone = true; string dir = Path.Combine(Plugin.Dir, "stock_all"); Directory.CreateDirectory(dir); int ok = 0;
            for (int k = 0; k < scs.Count && k < bfs.Count; k++)
            {
                string id = scs[k]?.Identifier; var c = bfs[k]; if (id == null || c == null) continue;
                try
                {
                    var rc = KingArt.DOW.Utils.ScenarioUtil.GetPerimeterRect(c); var o = new List<string> { "\"scenario\":" + Q(id), "\"battlefield\":" + Q(c.Identifier), $"\"rect\":[{N(rc.x)},{N(rc.y)},{N(rc.width)},{N(rc.height)}]", "\"playable_area\":" + Pts(c.PlayableArea), $"\"obstacles\":{c.Obstacles?.Count ?? 0}", $"\"covers\":{c.Covers?.Count ?? 0}", $"\"garrisons\":{c.Garrisons?.Count ?? 0}", $"\"medium_obstacles\":{c.MediumObstacles?.Count ?? 0}", "\"convex\":" + Convex(c) };
                    var d = KingArt.BattleLib.Util.BattleSerializationUtil.LoadBattlePlanConfig(id)?.Data; if (d != null) { o.Add("\"instant_actions\":" + Arr(d.InstantActions)); o.Add("\"base_templates\":" + Arr(d.BattleSlotBaseTemplates)); }
                    File.WriteAllText(Path.Combine(dir, id + ".json"), "{" + string.Join(",\n", o) + "}"); ok++;
                }
                catch (Exception e) { Plugin.L.LogWarning($"aiamap: dump of {id} failed: {e.Message}"); }
            }
            Plugin.L.LogInfo($"aiamap: DUMP-ALL written: {ok} of {scs.Count} skirmish battlefields");
        }
        static string Pts(Il2CppStructArray<Vector2D> a) { if (a == null) return "null"; var s = new List<string>(); for (int i = 0; i < a.Length; i++) s.Add($"[{N(a[i].X)},{N(a[i].Y)}]"); return "[" + string.Join(",", s) + "]"; }
        static readonly Dictionary<string, Type> _types = new Dictionary<string, Type>();
        static object Real(Il2CppSystem.Object o)
        {
            string n = o.GetIl2CppType().FullName; if (!_types.TryGetValue(n, out var t)) _types[n] = t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(n) ?? a.GetType("Il2Cpp" + n)).FirstOrDefault(x => x != null);
            return t == null ? o : Activator.CreateInstance(t, o.Pointer);
        }
        static string Obj(Il2CppSystem.Object o, int depth = 0)
        {
            var w = Real(o); var s = new List<string> { "\"type\":" + Q(w.GetType().Name) };
            foreach (var p in w.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var pt = p.PropertyType; if (p.GetIndexParameters().Length > 0 || p.Name.StartsWith("Native") || p.Name.StartsWith("_") || p.Name.Contains("k__BackingField") || p.Name == "Pointer" || p.Name == "WasCollected" || p.Name == "ObjectClass") continue;
                try
                {
                    if (pt.IsPrimitive || pt.IsEnum || pt == typeof(string) || pt == typeof(Vector2D)) { var v = p.GetValue(w); s.Add(Q(p.Name) + ":" + (v is Vector2D q ? $"[{N(q.X)},{N(q.Y)}]" : Q(Convert.ToString(v, Inv)))); }
                    else if (depth < 3 && typeof(Il2CppSystem.Object).IsAssignableFrom(pt))
                    {
                        var v = p.GetValue(w) as Il2CppSystem.Object; if (v == null) continue;
                        var cnt = pt.IsGenericType && pt.Name.StartsWith("List") ? pt.GetProperty("Count") : null;
                        if (cnt == null) { if (!pt.IsGenericType && (pt.Namespace ?? "").StartsWith("KingArt")) s.Add(Q(p.Name) + ":" + Obj(v, depth + 1)); continue; }
                        int n = Math.Min((int)cnt.GetValue(v), 300); var it = pt.GetProperty("Item"); var l = new List<string>();
                        for (int i = 0; i < n; i++) { var e = it.GetValue(v, new object[] { i }); if (e is Vector2D z) l.Add($"[{N(z.X)},{N(z.Y)}]"); else if (e is Il2CppSystem.Object eo) l.Add(Obj(eo, depth + 1)); else l.Add(Q(Convert.ToString(e, Inv))); }
                        s.Add(Q(p.Name) + ":[" + string.Join(",", l) + "]");
                    }
                }
                catch { }
            }
            return "{" + string.Join(",", s) + "}";
        }
        static string Arr<T>(Il2Gen.List<T> l) where T : Il2CppSystem.Object { if (l == null) return "null"; var s = new List<string>(); for (int i = 0; i < l.Count; i++) if (l[i] != null) s.Add(Obj(l[i])); return "[" + string.Join(",\n  ", s) + "]"; }

        static void Dump(Battle b)
        {
            var c = b._battlefieldConfig; var rc = KingArt.DOW.Utils.ScenarioUtil.GetPerimeterRect(c); AxesOk(out var ax); float cc = 0f; if (c.Obstacles != null) for (int i = 0; i < c.Obstacles.Count; i++) cc += Mathf.Sign(Area2(c.Obstacles[i]));
            var o = new List<string> { "\"axes\":" + Q(ax), $"\"winding_outline\":{(Area2(c.PlayableArea) > 0 ? 1 : -1)},\"winding_obstacles_net\":{N(cc)}", "\"battlefield\":" + Q(c.Identifier), "\"scenario\":" + Q(b._scenarioConfig?.Identifier), $"\"rect\":[{N(rc.x)},{N(rc.y)},{N(rc.width)},{N(rc.height)}]", "\"playable_area\":" + Pts(c.PlayableArea), "\"world_border\":" + Pts(c.WorldBorder) };
            var ob = new List<string>(); if (c.Obstacles != null) for (int i = 0; i < c.Obstacles.Count; i++) ob.Add(Pts(c.Obstacles[i])); o.Add("\"obstacles\":[" + string.Join(",\n", ob) + "]");
            var cv = new List<string>(); if (c.ConvexPolygons != null) for (int i = 0; i < c.ConvexPolygons.Count; i++) { var p = c.ConvexPolygons[i]; cv.Add("{\"los\":" + Q(p.LineOfSightHeight.ToString()) + ",\"v\":" + Pts(p.Vertices) + "}"); } o.Add("\"convex\":[" + string.Join(",\n", cv) + "]");
            try
            {
                var ss = b._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>(); var st = new List<string>(); var en = ss._entityIdToStructureId.Keys.GetEnumerator(); var keys = new List<int>(); while (en.MoveNext()) keys.Add(en.Current);
                foreach (var k in keys) if (ss._entityIdToStructureId.TryGetValue(k, out var id)) { var p = ss.GetStructurePosition(id); st.Add($"{{\"entity\":{k},\"id\":{Q(ss.GetIdentifier(id))},\"slot\":{(int)ss.GetBattleSlotId(id)},\"pos\":[{N(p.X)},{N(p.Y)}]}}"); }
                o.Add("\"structures\":[" + string.Join(",\n  ", st) + "]");
            }
            catch (Exception e) { o.Add("\"structures_error\":" + Q(e.Message)); }
            try
            {
                var cs = ServiceLocator.GetService<IConfigService>(); BattlePlanConfig bp = null; cs.TryGetBattlePlan(b._scenarioConfig.Identifier, out bp); var d = bp?.Data;
                if (d == null) { bp = KingArt.BattleLib.Util.BattleSerializationUtil.LoadBattlePlanConfig(b._scenarioConfig.Identifier); d = bp?.Data; }
                var sl = new List<string>(); var sc = b._scenarioConfig; o.Add("\"scenario_config\":" + Obj(sc));
                var bb = new List<string>(); if (d != null && d.BattleSlotBaseBlueprints != null) for (int i = 0; i < d.BattleSlotBaseBlueprints.Count; i++)
                {
                    var q = d.BattleSlotBaseBlueprints[i]; string bi = q.BlueprintIdentifier; if (bb.Any(z => z.StartsWith("{\"for\":" + Q(bi)))) continue;
                    try { var bpo = KingArt.BattleLib.Util.BattleSerializationUtil.LoadBaseBlueprint(b._scenarioConfig.Identifier, bi); if (bpo != null) bb.Add("{\"for\":" + Q(bi) + ",\"blueprint\":" + Obj(bpo) + "}"); } catch (Exception e) { bb.Add("{\"for\":" + Q(bi) + ",\"error\":" + Q(e.Message) + "}"); }
                }
                o.Add("\"blueprint_files\":[" + string.Join(",\n  ", bb) + "]");
                if (d != null) { o.Add("\"instant_actions\":" + Arr(d.InstantActions)); o.Add("\"base_blueprints\":" + Arr(d.BattleSlotBaseBlueprints)); o.Add("\"base_templates\":" + Arr(d.BattleSlotBaseTemplates)); o.Add("\"points_of_interest\":" + Arr(d.PointsOfInterest)); o.Add("\"spawnzones\":" + Arr(d.Spawnzones)); o.Add("\"plan_obstacles\":" + Arr(d.Obstacles)); }
                else o.Add("\"battle_plan\":null");
            }
            catch (Exception e) { o.Add("\"battle_plan_error\":" + Q(e.Message)); }
            const float g = 8f; int nx = (int)(rc.width / g), ny = (int)(rc.height / g); var hs = new StringBuilder(); var wk = new StringBuilder();
            for (int j = 0; j < ny; j++) { for (int i = 0; i < nx; i++) { var v = V(rc.x + (i + .5f) * g, rc.y + (j + .5f) * g); float h = 0f; try { h = Assets.Code.BattleUtil.BattlefieldUtilExtension.GetFloorHeight(v); } catch { } hs.Append(hs.Length > 0 ? "," : "").Append(N(h)); wk.Append(b._navigationSystem.IsLegalPosition(v, NavMeshType.Ground) ? '1' : '0'); } }
            o.Add($"\"grid\":{{\"cell\":{N(g)},\"nx\":{nx},\"ny\":{ny},\"height\":[{hs}],\"walk\":\"{wk}\"}}");
            string f = Path.Combine(Plugin.Dir, "dump_" + c.Identifier + ".json"); File.WriteAllText(f, "{" + string.Join(",\n", o) + "}"); Plugin.L.LogInfo($"aiamap: DUMP written: {Path.GetFileName(f)} ({new FileInfo(f).Length / 1024} KB)");
        }
    }
}
