// DoW4 Titan Warm 0.1.0 (12-16): the game freezes for seconds when the first Titan of a kind is built (PLAY 3: 7.7 s, 1.4 GB in one go). As soon as a Titan factory stands in a slot, the Titan models are loaded in the background,
// one after the other, through the game's own call (IPuppetFactory.PreloadData, the one its loading screen uses). aiamap\titanwarm.txt: "log" = only the stopwatch, "on" = load ahead. Lines: titanwarm:
using System; using System.Collections.Generic; using System.IO; using System.Linq; using BepInEx; using BepInEx.Logging; using BepInEx.Unity.IL2CPP; using Il2CppInterop.Runtime.Injection; using KingArt.BattleLib; using KingArt.BattleLib.Factions; using KingArt.Data; using UnityEngine;
namespace DoW4TitanWarm
{
    [BepInPlugin("local.dow4.titanwarm", "DoW4 Titan Warm", "0.1.0")]
    public class Plugin : BasePlugin
    {
        internal static ManualLogSource L; internal static bool On;
        public override void Load()
        {
            L = Log; string f = Path.Combine(Paths.BepInExRootPath, "aiamap", "titanwarm.txt"); if (!File.Exists(f)) { L.LogInfo("titanwarm: no titanwarm.txt - idle"); return; }
            On = File.ReadAllText(f).Contains("on"); ClassInjector.RegisterTypeInIl2Cpp<Eye>(); AddComponent<Eye>(); L.LogInfo("titanwarm: " + (On ? "loads Titans ahead" : "stopwatch only"));
        }
    }
    public class Eye : MonoBehaviour { public Eye(IntPtr p) : base(p) { } void Update() { try { Work.Frame(); } catch (Exception e) { if (Work.Err++ < 5) Plugin.L.LogWarning("titanwarm: " + e); if (Work.Err > 20) enabled = false; } } }
    internal static class Work
    {
        static readonly string[] Units = { "unit_warhound", "unit_reaver", "unit_warlord" }; const string Factory = "bdg_am_mars_pattern_s1";
        internal static int Err; static float _next, _t0 = -1f, _last, _start; static int _slot = -1, _at; static Il2CppSystem.Threading.Tasks.Task _job; static string _what = ""; static float _worst;
        internal static void Frame()
        {
            float now = Time.realtimeSinceStartup, gap = _last > 0f ? now - _last : 0f; _last = now; var b = Battle.Instance; var ss = b?._structureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>();
            if (b == null || ss == null) { _t0 = -1f; _slot = -1; _at = 0; _job = null; return; } if (_t0 < 0f) _t0 = now;
            if (gap > .25f) Plugin.L.LogInfo($"titanwarm: hitch {gap * 1000f:0} ms at real second {now - _t0:0}{(_job != null ? " while loading " + _what : "")}"); if (_job != null && gap > _worst) _worst = gap;
            if (_job != null)
            {
                if (!_job.IsCompleted) return; Plugin.L.LogInfo($"titanwarm: {_what} {(_job.IsFaulted ? "FAILED: " + _job.Exception?.Message : "ready")} after {now - _start:0.0} s, longest frame {_worst * 1000f:0} ms"); _job = null; _next = now + 2f; return;
            }
            if (now < _next) return; _next = now + 1f;
            if (_slot < 0) { var ids = new List<int>(); foreach (var k in ss._entityIdToStructureId.Keys) ids.Add(k); foreach (var k in ids) if (ss._entityIdToStructureId.TryGetValue(k, out var sid) && ss.GetIdentifier(sid) == Factory) { _slot = (int)ss.GetBattleSlotId(sid); Plugin.L.LogInfo($"titanwarm: Titan factory of slot {_slot} at real second {now - _t0:0}"); break; } if (_slot < 0) return; }
            if (!Plugin.On || _at >= Units.Length) return; string u = Units[_at++]; UnitData ud; if (!AbstractScriptableData<UnitData>.TryGetData(u, out ud) || ud == null) { Plugin.L.LogInfo("titanwarm: not installed: " + u); return; }
            var l = new Il2CppSystem.Collections.Generic.List<Il2CppSystem.ValueTuple<VehicleData, BattleSlotId>>(); var vs = ud.Vehicles; for (int i = 0; vs != null && i < vs.Count; i++) if (vs[i]?.Vehicle != null) l.Add(new Il2CppSystem.ValueTuple<VehicleData, BattleSlotId>(vs[i].Vehicle, (BattleSlotId)_slot));
            if (l.Count == 0) { Plugin.L.LogInfo("titanwarm: no vehicle model in " + u); return; } var pf = KingArt.GameCore.ServiceLocator.GetService<KingArt.Entities.IPuppetFactory>(); if (pf == null) { Plugin.L.LogWarning("titanwarm: no puppet factory"); return; }
            _what = u; _worst = 0f; _start = now; _job = pf.PreloadData(l.Cast<Il2CppSystem.Collections.Generic.IEnumerable<Il2CppSystem.ValueTuple<VehicleData, BattleSlotId>>>()); Plugin.L.LogInfo("titanwarm: loading " + u);
        }
    }
}
