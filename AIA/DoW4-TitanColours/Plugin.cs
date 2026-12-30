// DoW4 Titan Colours 0.1.0 (12-16): the finished Titan colours (<material>__albedo_gm.png, __hdrpmask_gm.png, God Machines palette, his ruling 12-09) straight onto the hull, without the game's army painter.
// Why: the game crashes sometimes when a Titan appears (his report 12-16 00:48, T4 00:35, dump of 12-15 03:51); suspect = the helper's native painter. Use TOGETHER with NativePaint = false in local.dow4.uaport.cfg; stays idle while the painter is on.
using System; using System.Collections.Generic; using System.IO; using System.Linq;
using BepInEx; using BepInEx.Logging; using BepInEx.Unity.IL2CPP; using HarmonyLib; using UnityEngine;
namespace DoW4TitanColours
{
    [BepInPlugin("local.dow4.titancolours", "DoW4 Titan Colours", "0.1.0")]
    public class Plugin : BasePlugin
    {
        internal static ManualLogSource L; internal static string Dir;
        public override void Load()
        {
            L = Log; Dir = Path.Combine(Paths.PluginPath, "DoW4.ModKit.Packs", "AstraMilitarumUA", "vehicles", "titans"); string cfg = Path.Combine(Paths.ConfigPath, "local.dow4.uaport.cfg");
            if (!Directory.Exists(Dir) || !File.Exists(cfg) || !File.ReadAllLines(cfg).Any(x => x.Replace(" ", "").Equals("NativePaint=false", StringComparison.OrdinalIgnoreCase))) { L.LogInfo("titancolours: native painter is on (or no Titans) - idle"); return; }
            var m = AccessTools.DeclaredMethod(typeof(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet), "UpdateVisibility"); if (m == null) { L.LogWarning("titancolours: hook target not found"); return; }
            new Harmony("local.dow4.titancolours").Patch(m, postfix: new HarmonyMethod(typeof(Work), nameof(Work.Seen)) { after = new[] { "local.dow4.uaport.titans", "dow4.modkit" } }); L.LogInfo("titancolours: on");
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
                    Plugin.L.LogInfo($"titancolours: {kind}: {c} colour and {s} surface maps on {ms.Length} materials"); return;
                }
            }
            catch (Exception e) { if (_err++ < 5) Plugin.L.LogWarning("titancolours: " + e); }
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
