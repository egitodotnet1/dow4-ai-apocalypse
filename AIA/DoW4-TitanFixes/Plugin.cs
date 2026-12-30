// DoW4 Titan Fixes 0.2.0 (12-16), two repairs for our four Titans until they go into the helper:
// 1. INVISIBLE TITAN (T7, T8): a dead Titan's body (forge_puppet) goes back to the game's pool with every renderer still switched off by our helper (TitanStock). ModKit's Sync then finds 'main' with forceRenderingOff set by somebody else
//    and keeps its hands off, so the next Titan gets no hull. Here: the stock meshes are remembered before the helper empties them and everything is given back when the puppet is reset, hidden or reassigned; the helper forgets the puppet.
// 2. COLOURS: the finished Titan colours (<material>__albedo_gm.png, __hdrpmask_gm.png, God Machines palette, his ruling 12-09) straight onto the hull, without the game's army painter.
// Why: the game crashes sometimes when a Titan appears (his report 12-16 00:48, T4 00:35, dump of 12-15 03:51); suspect = the helper's native painter. Use TOGETHER with NativePaint = false in local.dow4.uaport.cfg; stays idle while the painter is on.
using System; using System.Collections.Generic; using System.IO; using System.Linq;
using BepInEx; using BepInEx.Logging; using BepInEx.Unity.IL2CPP; using HarmonyLib; using UnityEngine;
namespace DoW4TitanFixes
{
    [BepInPlugin("local.dow4.titanfixes", "DoW4 Titan Fixes", "0.2.0")]
    public class Plugin : BasePlugin
    {
        internal static ManualLogSource L; internal static string Dir;
        public override void Load()
        {
            L = Log; Pool.Hook(); Dir = Path.Combine(Paths.PluginPath, "DoW4.ModKit.Packs", "AstraMilitarumUA", "vehicles", "titans"); string cfg = Path.Combine(Paths.ConfigPath, "local.dow4.uaport.cfg");
            if (!Directory.Exists(Dir) || !File.Exists(cfg) || !File.ReadAllLines(cfg).Any(x => x.Replace(" ", "").Equals("NativePaint=false", StringComparison.OrdinalIgnoreCase))) { L.LogInfo("titanfixes: native painter is on (or no Titans) - idle"); return; }
            var m = AccessTools.DeclaredMethod(typeof(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet), "UpdateVisibility"); if (m == null) { L.LogWarning("titanfixes: hook target not found"); return; }
            new Harmony("local.dow4.titanfixes").Patch(m, postfix: new HarmonyMethod(typeof(Work), nameof(Work.Seen)) { after = new[] { "local.dow4.uaport.titans", "dow4.modkit" } }); L.LogInfo("titanfixes: on");
        }
    }
    internal static class Pool
    {
        static System.Collections.IDictionary _helper; static bool _looked; static readonly Dictionary<int, List<(Renderer r, Mesh m, bool off)>> Kept = new Dictionary<int, List<(Renderer, Mesh, bool)>>(); static int _err, _said;
        internal static void Hook()
        {
            var t = typeof(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet); var h = new Harmony("local.dow4.titanfixes.pool"); int n = 0;
            var v = AccessTools.DeclaredMethod(t, "UpdateVisibility"); if (v != null) { h.Patch(v, prefix: new HarmonyMethod(typeof(Pool), nameof(Remember)) { priority = Priority.First }); n++; }
            foreach (var k in new[] { "Reset", "Reassign", "Hide" }) { var m = AccessTools.DeclaredMethod(t, k); if (m != null) { h.Patch(m, prefix: new HarmonyMethod(typeof(Pool), nameof(GiveBack)) { priority = Priority.Last }); n++;   /* before the call: afterwards the puppet may have no model any more */ } else Plugin.L.LogWarning("titanfixes: no " + k); } Plugin.L.LogInfo($"titanfixes: {n} of 4 pool hooks in");
        }
        static System.Collections.IDictionary Helper() { if (_looked) return _helper; var a = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "DoW4UAPort"); if (a == null) return null; _looked = true; var t = a.GetTypes().FirstOrDefault(x => x.Name == "TitanStock"); _helper = t?.GetField("IsTitan", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(null) as System.Collections.IDictionary; Plugin.L.LogInfo("titanfixes: helper's Titan list " + (_helper == null ? "NOT found" : "found")); return _helper; }
        static bool Ours(Transform t) { for (var p = t; p != null; p = p.parent) if (p.name.StartsWith("ModKit") || p.name.StartsWith("UAPort")) return true; return false; }
        internal static void Remember(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet __instance)
        {
            try
            {
                var root = __instance?.Model?.transform; if (root == null) return; int id = root.GetInstanceID(); if (Kept.ContainsKey(id) || !root.name.StartsWith("forge_puppet")) return; var l = new List<(Renderer, Mesh, bool)>();
                foreach (var r in root.GetComponentsInChildren<Renderer>(true)) { if (r == null || r.TryCast<ParticleSystemRenderer>() != null || Ours(r.transform)) continue; var s = r.TryCast<SkinnedMeshRenderer>(); var m = s != null ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh; if (m != null && m.name.StartsWith("UAPort empty")) { Plugin.L.LogWarning("titanfixes: came too late for " + r.name); return; } l.Add((r, m, r.forceRenderingOff)); } Kept[id] = l;
            }
            catch (Exception e) { if (_err++ < 5) Plugin.L.LogWarning("titanfixes: remember: " + e.Message); }
        }
        internal static void GiveBack(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet __instance)
        {
            try
            {
                var root = __instance?.Model?.transform; if (root == null || !Kept.TryGetValue(root.GetInstanceID(), out var l)) return; var h = Helper(); object key = root.Pointer; if (h == null || !h.Contains(key)) return; h.Remove(key); int n = 0;
                foreach (var x in l) { if (x.r == null) continue; var s = x.r.TryCast<SkinnedMeshRenderer>(); if (s != null) s.sharedMesh = x.m; else { var f = x.r.GetComponent<MeshFilter>(); if (f != null) f.sharedMesh = x.m; } x.r.forceRenderingOff = x.off; n++; } if (_said++ < 12) Plugin.L.LogInfo($"titanfixes: body given back, {n} stock parts on again");
            }
            catch (Exception e) { if (_err++ < 5) Plugin.L.LogWarning("titanfixes: give back: " + e.Message); }
        }
    }
    internal static class Work
    {
        const string Prefix = "ModKit vehicle hull unit_am_titan_"; static readonly HashSet<int> Done = new HashSet<int>(); static readonly Dictionary<int, float> Next = new Dictionary<int, float>(); static readonly Dictionary<string, string[]> Names = new Dictionary<string, string[]>(); static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>(); static int _err;
        internal static void Seen(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet __instance)
        {
            try
            {
                var root = __instance?.Model?.transform; if (root == null) return; int id = root.GetInstanceID(); float now = Time.realtimeSinceStartup; if (Next.TryGetValue(id, out var nx) && now < nx) return; Next[id] = now + 1f;
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null || !t.name.StartsWith(Prefix)) continue; var mr = t.GetComponent<MeshRenderer>(); if (mr == null) continue; if (!Done.Add(t.GetInstanceID())) return; string kind = t.name.Substring(Prefix.Length).Split(' ', '(')[0], dir = Path.Combine(Plugin.Dir, kind); var n = Mats(Path.Combine(dir, kind + ".mkmesh")); if (n == null) return; var ms = mr.sharedMaterials; int c = 0, s = 0;
                    for (int i = 0; i < Math.Min(ms.Length, n.Length); i++) { var m = ms[i]; if (m == null) continue; var a = Tex(Path.Combine(dir, n[i] + "__albedo_gm.png"), true); if (a != null) { m.SetTexture("_BaseColorMap", a); m.SetColor("_BaseColor", Color.white); c++; } var k = Tex(Path.Combine(dir, n[i] + "__hdrpmask_gm.png"), false); if (k != null) { m.SetTexture("_MaskMap", k); m.EnableKeyword("_MASKMAP"); s++; } }
                    Plugin.L.LogInfo($"titanfixes: {kind}: {c} colour and {s} surface maps on {ms.Length} materials"); return;
                }
            }
            catch (Exception e) { if (_err++ < 5) Plugin.L.LogWarning("titanfixes: " + e); }
        }
        static string[] Mats(string p)
        {
            if (Names.TryGetValue(p, out var r)) return r; if (File.Exists(p)) using (var b = new BinaryReader(File.OpenRead(p))) { string S() => System.Text.Encoding.UTF8.GetString(b.ReadBytes(b.ReadUInt16())); if (System.Text.Encoding.ASCII.GetString(b.ReadBytes(4)) == "MKM1") { r = new string[b.ReadInt32()]; for (int i = 0; i < r.Length; i++) { r[i] = S(); S(); S(); b.ReadByte(); } } } return Names[p] = r;
        }
        static Texture2D Tex(string p, bool colour)
        {
            if (Cache.TryGetValue(p, out var t)) return t; if (File.Exists(p)) { t = new Texture2D(2, 2, TextureFormat.RGBA32, true, !colour); if (ImageConversion.LoadImage(t, File.ReadAllBytes(p), false)) { t.name = "AIA " + Path.GetFileNameWithoutExtension(p); t.wrapMode = TextureWrapMode.Repeat; t.filterMode = FilterMode.Trilinear; t.anisoLevel = 4; t.Compress(true); t.Apply(false, true); UnityEngine.Object.DontDestroyOnLoad(t); } else t = null; } return Cache[p] = t;
        }
    }
}
