// AIA Terrain 0.9.5 (pictures and lists for tests only with the file test.flag; a player's folder stays clean) / 0.9.4 (file light.txt: exposure added to the whole picture on our map, in stops) / 0.9.3 (rocks.txt may have several lines: walls wear concrete; file noprobes_late.flag: the stock map's baked light goes off 32 s after the battle started) / 0.9.2 (the game reads its ground materials from an index map + a weight map per tile, TerrainIndexedShaderBinder: ours are built there; cracks as one ribbon with the lava picture) / 0.9.1 (file rocks.txt "<material number> <tint r g b> name ...": rocks wear a stock ground material) / 0.9.0 (file layers.txt: the game's own ground materials instead of one painted picture; "probe <x> <z>" = list + pictures of all materials and a sample chart) / 0.8.1 (file noprobes.flag: the stock map's baked light - green glow of crystals that are gone - is unloaded) / 0.8.0 (own map entry: every interface picture is asked for by name in ImageBinding.OnPropertyChanged - menu, loading screen, minimap; ours is answered there with our own sprite, the stock picture is never touched) / 0.7.2 (the stock map gets its picture back when a battle on another map starts; stock lamps of the separate lighting scene too) / 0.7.1 (the loading screen is one object made at the start and filled per battle: it is watched, not caught at birth) / 0.7.0 (own map entry: works only in a battle on AI Apocalypse, the map plugin says which; picture names of our entry point to the stock picture, whose pixels are ours during the battle) / 0.6.3 (the map is called AI Apocalypse: loading screen name, text and picture = the minimap picture; the picture is swapped as soon as the game loads it, menu and loading screen included) / 0.6.2 (the stock map's own lamps - green and orange point and spot lights of scenery that is gone - are switched off; sun stays) / 0.6.0 (huge map: the nine stock tiles are stretched and moved so they carry our whole map; ground picture in four quarters ua8_ground_q<west 0 / east 1><south 0 / north 1>.dxt) / 0.5.4 (far ground ended in a straight cut: the camera sees at least 1600 m while our map is up) / 0.5.3 (ground picture 8192 as ready DXT1 with mips, ua8_ground.dxt from tools\\pic_dxt.py; the jpg stays as fallback) / 0.5.2 (fx_pick.txt: name TAB effect [TAB r g b a size] = tint and size, for the taint haze) / 0.5.1 (with fx_pick.txt every named spot counts, not only fires) / 0.5.0 (fires: spots from fx_spots.txt; effect per spot from fx_pick.txt, or - first test - a different loaded fire effect on every spot, written to fx_placed.tsv; every loaded effect is listed in fx_list.txt) / 0.4.0 (the 238 solid objects of the UA map: rocks, walls, towers, bridges, titan cannon, one mesh per texture; looks only, the walls decide where units walk) / 0.3.0 (our heights are written into the stock terrain tiles too, so buildings and units stand on our ground; stock vegetation and water off; minimap picture swapped) / 0.2.0 (mode ground: UA ground mesh + picture instead of the stock terrain, as soon as the map scene is there; minimap asked to redraw) / 0.1.0 - test piece for the UA ground in DoW4 (owner 2026-12-15 "Yes, real look"). Idle without BepInEx\aiamap\terrain.txt. No hooks. Changes only the running battle's scene, nothing on disk.
// terrain.txt: probe = write down the scene, then in steps with a picture each: our ground patch, stock ground off, a hill in the height map, stock scenery off
using System; using System.Collections.Generic; using System.Globalization; using System.IO; using System.Linq; using System.Text; using BepInEx; using BepInEx.Logging; using BepInEx.Unity.IL2CPP; using Il2CppInterop.Runtime; using Il2CppInterop.Runtime.Injection; using Il2CppInterop.Runtime.InteropTypes.Arrays; using UnityEngine; using UnityEngine.SceneManagement;
namespace DoW4AIATerrain
{
    [BepInPlugin("local.dow4.aiaterrain", "AIA Terrain", "0.12.0")]
    public class Plugin : BasePlugin
    {
        internal static ManualLogSource L; internal static string Dir;
        public override void Load()
        {
            L = Log; Dir = Path.Combine(Paths.BepInExRootPath, "aiamap"); string f = Path.Combine(Dir, "terrain.txt"); if (!File.Exists(f)) { L.LogInfo("aiaterrain: no terrain.txt - idle"); return; }
            var mw = File.ReadAllText(f).Trim().Split(' '); Work.Mode = mw[0]; if (mw.Length > 1) Work.Go = Path.Combine(Paths.BepInExRootPath, "testrig", "shots", mw[1] + ".png"); L.LogInfo("aiaterrain: mode " + Work.Mode);
            if (Work.Mode == "ground") try { new HarmonyLib.Harmony("local.dow4.aiaterrain.loading").Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.UI.ViewModels.LoadingMenuViewModel), "Init"), postfix: new HarmonyLib.HarmonyMethod(typeof(Work), nameof(Work.Loading))); } catch (Exception e) { L.LogError("aiaterrain: loading screen hook not installed: " + e.Message); }
            if (Work.Mode == "ground") try { new HarmonyLib.Harmony("local.dow4.aiaterrain.picture").Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.Ui.Public.MVVM.ImageBinding), "OnPropertyChanged"), prefix: new HarmonyLib.HarmonyMethod(typeof(Work), nameof(Work.Picture))); } catch (Exception e) { L.LogError("aiaterrain: picture hook not installed: " + e.Message); }
            if (Work.Mode == "ground") try { new HarmonyLib.Harmony("local.dow4.aiaterrain.mini").Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.UI.DataBindingItems.InGameHud.MiniMapModuleViewModel), "Initialize"), postfix: new HarmonyLib.HarmonyMethod(typeof(Work), nameof(Work.MiniImage))); } catch (Exception e) { L.LogError("aiaterrain: minimap hook not installed: " + e.Message); } ClassInjector.RegisterTypeInIl2Cpp<Ticker>(); AddComponent<Ticker>();
        }
    }
    public class Ticker : MonoBehaviour { public Ticker(IntPtr p) : base(p) { } void LateUpdate() { Work.DrawWood(); } void Update() { try { Work.Tick(); } catch (Exception e) { if (Work.Err++ < 5) Plugin.L.LogError("aiaterrain: " + e); Work.Step++; Work.Next = Time.realtimeSinceStartup + 3f; } } }
    internal static partial class Work
    {
        internal static string Mode = "", Go = null;   // Go: start when the rig has written this picture
        internal static string Dummy=null; internal static int Err, Step; internal static float Next; static float _t0 = -1f; static Terrain _tr; static Vector3 _c; static GameObject _patch; static readonly List<Renderer> _off = new List<Renderer>();
        static bool? _test; static bool Test => _test ??= File.Exists(Path.Combine(Plugin.Dir, "test.flag"));
        static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        static void Shot(string n) { string p = Path.Combine(Plugin.Dir, "terrain_" + n + ".png"); ScreenCapture.CaptureScreenshot(p); Plugin.L.LogInfo("aiaterrain: picture " + n); }
        internal static void Tick()
        {
            if(Snow && _phase>0)Travel();
            float now = Time.realtimeSinceStartup; if (now < Next || Step > 20) return; Next = now + (Mode == "ground" ? 0.1f : 0.5f); if (Mode == "ground") { Ground(now); return; }
            if (Step == 0)
            {
                _tr = Terrain.activeTerrain; var cam = Camera.main; bool battle = _tr != null && cam != null && KingArt.BattleLib.Battle.Instance != null; if (!battle) { _t0 = -1f; return; }
                if (_t0 < 0f) _t0 = now; if (Go != null ? !File.Exists(Go) : now - _t0 < 55f) return; Step = 1; Next = now + 1.5f; return;                      // the map plugin and the rig's first steps are done by then
            }
            switch (Step)
            {
                case 1: Probe(); Shot("0_before"); Next = now + 2f; break;
                case 2: Patch(); Next = now + 2f; break;
                case 3: Shot("1_patch"); Next = now + 1.5f; break;
                case 4: foreach (var t in Terrain.activeTerrains) { t.drawHeightmap = false; t.drawTreesAndFoliage = false; } Plugin.L.LogInfo("aiaterrain: stock ground drawing off"); Next = now + 2f; break;
                case 5: Shot("2_stock_ground_off"); Next = now + 1.5f; break;
                case 6: foreach (var t in Terrain.activeTerrains) { t.drawHeightmap = true; t.drawTreesAndFoliage = true; } if (_patch != null) _patch.SetActive(false); Hill(); Next = now + 3f; break;
                case 7: Heights("after the hill"); Shot("3_hill"); Next = now + 1.5f; break;
                case 8: Scenery(); Next = now + 2f; break;
                case 9: Shot("4_scenery_off"); Next = now + 1.5f; break;
                case 10: foreach (var r in _off) if (r != null) r.enabled = true; if (_patch != null) _patch.SetActive(true); Plugin.L.LogInfo("aiaterrain: TEST DONE"); Step = 99; return;
            }
            Step++;
        }
        // ---------------- mode ground
        static GameObject _ground; static Material _gm; static Mesh _mesh; static int _n; static float _s, _ox, _oz, _half; static float[] _h; static int _phase, _farLog; static float _tb = -1f;
        static void LoadData()
        {
            var b = File.ReadAllBytes(Path.Combine(Plugin.Dir, "ua8_ground.bin")); if (b[0] != 'A' || b[3] != 'G') throw new Exception("ua8_ground.bin is not a ground file");
            _n = BitConverter.ToInt32(b, 4); _s = BitConverter.ToSingle(b, 8); _ox = BitConverter.ToSingle(b, 12); _oz = BitConverter.ToSingle(b, 16); _half = BitConverter.ToSingle(b, 20); _h = new float[_n * _n]; Buffer.BlockCopy(b, 24, _h, 0, _n * _n * 4);
        }
        /// UA metres (east u, north v) -> DoW4 world: the layout's own transform (quarter turn, scale, offset), world z = minus config y
        static Vector3 W(float u, float v, float y) => new Vector3(_ox + _s * v, y, -(_oz + _s * u));
        static Material[] _quad;
        static Material GroundMat(string pf,byte[] verified=null)
        {
                    var g = Lit(); if (g == null) throw new Exception("no material"); g.hideFlags = HideFlags.DontUnloadUnusedAsset; Texture2D tex;
                    if (pf.EndsWith(".dxt")) { var fb = verified??File.ReadAllBytes(pf); if (fb[0] != 'A' || fb[3] != 'D') throw new Exception("not a ground picture"); int pn = BitConverter.ToInt32(fb, 4); var body = new byte[fb.Length - 8]; Buffer.BlockCopy(fb, 8, body, 0, body.Length); tex = new Texture2D(pn, pn, TextureFormat.DXT1, true); tex.LoadRawTextureData((Il2CppStructArray<byte>)body); tex.Apply(false, true); }
                    else { tex = new Texture2D(2, 2, TextureFormat.RGB24, true); ImageConversion.LoadImage(tex, (Il2CppStructArray<byte>)File.ReadAllBytes(pf), false); tex.Compress(true); tex.Apply(false, true); }
                    tex.name="AtlasGround"; tex.wrapMode = TextureWrapMode.Clamp; tex.anisoLevel = 12; tex.filterMode = FilterMode.Trilinear; tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    g.SetTexture("_BaseColorMap", tex); g.SetColor("_BaseColor", Color.white); if (g.HasProperty("_Smoothness")) g.SetFloat("_Smoothness", 0.12f); if (g.HasProperty("_Metallic")) g.SetFloat("_Metallic", 0f); if (g.HasProperty("_DoubleSidedEnable")) g.SetFloat("_DoubleSidedEnable", 0f);
                    Plugin.L.LogInfo($"aiaterrain: ground picture {Path.GetFileName(pf)} {tex.width} x {tex.height} {tex.format}");
                    return g;
        }
        static void Ground(float now)
        {
            if (_menuShot > 0f && now > _menuShot) { _menuShot = -1f; if (Test) ScreenCapture.CaptureScreenshot(Path.Combine(Plugin.Dir, $"menu_{_menuN++}.png")); }
            if (_phase == 0) { SelectFolder(); LoadingWatch(); } if(Snow && _phase==0 && Ours() && !VerifiedSnow)return; LoadShot(now); if (_phase == 0 && !Ours()) { GiveBack(); return; } if (_phase < 3) Early(false);
            if (_phase == 0)
            {
                var ts = Terrain.activeTerrains; if (ts == null || ts.Length < 2) return; string sc = ts[0].gameObject.scene.name ?? ""; if (!sc.StartsWith("Highlands_PrismSite")) return;
                if (_h == null) LoadData(); int n = _n; MeshRenderer mr; if(!Snow)SectorBounds=null; if(!Snow||!TrySnowSectors(ts[0],out mr)){
                var v = new Il2CppStructArray<Vector3>(n * n); var uv = new Il2CppStructArray<Vector2>(n * n); var ix = new Il2CppStructArray<int>((n - 1) * (n - 1) * 6); int k = 0; float c = 2f * _half / (n - 1);
                for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { float u = -_half + i * c, w = -_half + j * c; v[j * n + i] = W(u, w, _h[j * n + i]); uv[j * n + i] = new Vector2((w + 512f) / 1024f, (512f - u) / 1024f); }
                var p0 = W(0, 0, 0); var pu = W(1, 0, 0) - p0; var pv = W(0, 1, 0) - p0; bool flip = Vector3.Cross(pv, pu).y < 0f;
                for (int j = 0; j < n - 1; j++) for (int i = 0; i < n - 1; i++) { int a = j * n + i; int q1 = flip ? a + 1 : a + n, q2 = flip ? a + n : a + 1; ix[k++] = a; ix[k++] = q1; ix[k++] = q2; ix[k++] = a + n + 1; ix[k++] = q2; ix[k++] = q1; }
                bool quads = File.Exists(Path.Combine(Plugin.Dir, "ua8_ground_q00.dxt")) && !File.Exists(Path.Combine(Plugin.Dir, "layers.txt")); _mesh = new Mesh(); _mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; _mesh.vertices = v; _mesh.uv = uv;
                if(Snow){
                    _mesh.triangles=ix;
                }
                else if (!quads) {
                    var surface=new List<int>(ix.Length);
                    for(int a=0;a<ix.Length;a+=3) {
                        int a0=ix[a],a1=ix[a+1],a2=ix[a+2];
                        if(_h[a0]<-134 && _h[a1]<-134 && _h[a2]<-134)continue;
                        surface.Add(a0);surface.Add(a1);surface.Add(a2);
                    }
                    _mesh.triangles=new Il2CppStructArray<int>(surface.ToArray());
                    Plugin.L.LogInfo($"Sunreach open shafts {(ix.Length-surface.Count)/3} faces below haze omitted");
                }
                else { var part = new List<int>[4]; for (int q = 0; q < 4; q++) part[q] = new List<int>((n / 2 + 1) * (n / 2 + 1) * 6); int h2 = (n - 1) / 2, w6 = n - 1; for (int j = 0; j < w6; j++) for (int i = 0; i < w6; i++) { var t = part[(i >= h2 ? 1 : 0) * 2 + (j >= h2 ? 1 : 0)]; int o6 = (j * w6 + i) * 6; for (int e = 0; e < 6; e++) t.Add(ix[o6 + e]); } _mesh.subMeshCount = 4; for (int q = 0; q < 4; q++) _mesh.SetTriangles((Il2CppStructArray<int>)part[q].ToArray(), q); }
                _mesh.RecalculateNormals(); _mesh.RecalculateTangents(); _mesh.RecalculateBounds(); _mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
                if (_gm == null)
                {
                    if (quads) { _quad = new Material[4]; for (int q = 0; q < 4; q++) { int qx = q / 2, qz = q % 2; _quad[q] = GroundMat(Path.Combine(Plugin.Dir, $"ua8_ground_q{qx}{qz}.dxt")); _quad[q].SetTextureScale("_BaseColorMap", new Vector2(2f, 2f)); _quad[q].SetTextureOffset("_BaseColorMap", new Vector2(-qx, -qz)); } _gm = _quad[0]; }
                    else if (!File.Exists(Path.Combine(Plugin.Dir,"ua8_ground.dxt")) && File.Exists(Path.Combine(Plugin.Dir, "layers.txt"))) { _gm = Lit(); _gm.hideFlags = HideFlags.DontUnloadUnusedAsset; }      // the painted picture is not needed
                    else _gm = GroundMat(new[] { "ua8_ground.dxt", "ua8_ground.jpg", "ua8_ground.png" }.Select(q => Path.Combine(Plugin.Dir, q)).First(File.Exists));
                }
                _ground = new GameObject("AIA_UA_ground"); SceneManager.MoveGameObjectToScene(_ground, ts[0].gameObject.scene); _ground.layer = ts[0].gameObject.layer; _ground.AddComponent<MeshFilter>().sharedMesh = _mesh; mr = _ground.AddComponent<MeshRenderer>(); if (quads && _quad != null) mr.sharedMaterials = new Il2CppReferenceArray<Material>(_quad); else mr.sharedMaterial = _gm; mr.renderingLayerMask = ts[0].renderingLayerMask; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; mr.receiveShadows = true;
                }
                try { if(Snow){BeginSnow(mr);WinterObjects();}else Objects(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: objects: " + e); }
                try { Sink(ts); } catch (Exception e) { Plugin.L.LogError("aiaterrain: heights: " + e); }
                if (File.Exists(Path.Combine(Plugin.Dir, "noprobes.flag"))) foreach (var g in ts[0].gameObject.scene.GetRootGameObjects()) if (g.name.StartsWith("ProbeVolumePerSceneData")) { g.SetActive(false); Plugin.L.LogInfo("aiaterrain: baked light of the stock map off"); }
                foreach (var g in ts[0].gameObject.scene.GetRootGameObjects()) if (g.name == "---VEGETATION---" || g.name == "---WATER---") { g.SetActive(false); Plugin.L.LogInfo("aiaterrain: off: " + g.name); }
                int off = 0; foreach (var t in ts) { t.drawHeightmap = false; t.drawTreesAndFoliage = false; off++; }
                var names = new List<string>(); foreach (var q in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)) if (q.enabled && q.gameObject != _ground && !q.name.StartsWith("AIA_UA_") && (q.gameObject.scene.name ?? "") == sc) { q.enabled = false; names.Add(q.name); }
                Plugin.L.LogInfo($"aiaterrain: GROUND IN, {n * n} points, bounds {SectorBounds??(_mesh.bounds.min.ToString()+" to "+_mesh.bounds.max.ToString())}; {off} stock terrain tiles not drawn; {names.Count} stock objects hidden: {string.Join(", ", names.GroupBy(q => q).Select(q => q.Key + " x" + q.Count()).Take(30))}");
                if(!Snow) try { SetDunes(_gm); MakeLake(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: layers: " + e); }
                _phase = 1; _tb = -1f; return;
            }
            if (_ground == null) { EndSnow(); Sundown(); Selected=null; _phase = 0; _tb = -1f; Plugin.L.LogInfo("aiaterrain: map scene gone, ready for the next battle"); return; }
            if (KingArt.BattleLib.Battle.Instance == null || Camera.main == null) return; if (_tb < 0f) _tb = now;
            if(Snow) WingDepth(); else { var cm = Camera.main; if (cm.farClipPlane < 1600f) { if (_farLog++ < 3) { var lc = cm.layerCullDistances; Plugin.L.LogInfo($"aiaterrain: camera far plane {N(cm.farClipPlane)} -> 1600, height {N(cm.transform.position.y)}, cull distance of our layer {(lc != null && lc.Length > _ground.layer ? N(lc[_ground.layer]) : "-")}"); } cm.farClipPlane = 1600f; } }
            if(!Snow&&_phase>=1) Simmer(now); if (_phase == 1 && now - _tb > 2f) { _phase = 2; if(!Snow) try { Bright(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: exposure: " + e.Message); } foreach (var t in Terrain.activeTerrains) if (t.drawHeightmap && !_layersOn) { t.drawHeightmap = false; Plugin.L.LogInfo("aiaterrain: a stock tile came back on, off again"); } Minimap("early"); }
            if (_phase == 3 && now - _tb > 32f) { _phase = 4; if (File.Exists(Path.Combine(Plugin.Dir, "noprobes_late.flag"))) try { int off = 0; for (int k = 0; k < SceneManager.sceneCount; k++) { var sn = SceneManager.GetSceneAt(k); if (!sn.isLoaded) continue; foreach (var g in sn.GetRootGameObjects()) if (g.activeSelf && g.name.StartsWith("ProbeVolumePerSceneData")) { g.SetActive(false); off++; } } Plugin.L.LogInfo($"aiaterrain: baked light of the stock map off, late ({off})"); } catch (Exception e) { Plugin.L.LogError("aiaterrain: baked light: " + e.Message); } if (Test) try { Squares(); } catch (Exception e) { Plugin.L.LogWarning("aiaterrain: squares: " + e.Message); } if(!Snow) try { Lamps(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: lamps: " + e.Message); } if(!Snow) try { SteamColumns(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: fires: " + e); } }
            if (_phase == 2 && now - _tb > 30f) { _phase = 3; Minimap("late"); var sb = new StringBuilder(); foreach (var g in SceneManager.GetSceneByName(_ground.scene.name).GetRootGameObjects()) sb.Append(g.name + ", "); Plugin.L.LogInfo("aiaterrain: map scene roots: " + sb.ToString().Substring(0, Math.Min(2500, sb.Length))); }
        }
        /// our heights into the game's own terrain tiles (the game stands buildings and units on them): one float picture in world axes, stretched over each tile by the graphics card
        /// the stock ground is 1536 m wide; a bigger map needs wider tiles, side by side around the middle of OUR map
        static void Stretch(Terrain[] ts, float span)
        {
            float need = 1024f * _s + 64f, min = ts.Min(t => t.GetPosition().x), minz = ts.Min(t => t.GetPosition().z), sx = ts[0].terrainData.size.x; int side = Mathf.RoundToInt(Mathf.Sqrt(ts.Length)); if (need <= sx * side) return;
            float ns = Mathf.Ceil(need / side / 32f) * 32f; var mid = W(0f, 0f, 0f);
            foreach (var t in ts) { var o = t.GetPosition(); int ix = Mathf.RoundToInt((o.x - min) / sx), iz = Mathf.RoundToInt((o.z - minz) / sx); var d = t.terrainData; var z = d.size; d.size = new Vector3(ns, z.y, ns); t.transform.position = new Vector3(mid.x + (ix - side / 2f) * ns, o.y, mid.z + (iz - side / 2f) * ns); t.Flush(); }
            Plugin.L.LogInfo($"aiaterrain: {ts.Length} tiles stretched from {N(sx)} to {N(ns)} m, now x {N(ts.Min(t => t.GetPosition().x))} .. {N(ts.Max(t => t.GetPosition().x) + ns)}, z {N(ts.Min(t => t.GetPosition().z))} .. {N(ts.Max(t => t.GetPosition().z) + ns)}");
        }
        static bool _layersOn; static readonly List<(string, Texture2D)> _mine = new List<(string, Texture2D)>();
        /// the true bytes of a small texture: int32 width, height, then the picture as the graphics card holds it
        static void Raw(Texture2D t, string f)
        {
            try
            {
                byte[] d; if (t.isReadable) d = (byte[])t.GetRawTextureData(); else { var q = UnityEngine.Rendering.AsyncGPUReadback.Request(t, 0); q.WaitForCompletion(); var na = q.GetData<byte>(0); d = new byte[na.Length]; for (int i = 0; i < d.Length; i++) d[i] = na[i]; }
                using (var o = File.Create(f)) { o.Write(BitConverter.GetBytes(t.width)); o.Write(BitConverter.GetBytes(t.height)); o.Write(d); } Plugin.L.LogInfo($"aiaterrain: saved {Path.GetFileName(f)} {Tx(t)} {d.Length} bytes");
            }
            catch (Exception e) { Plugin.L.LogWarning("aiaterrain: " + Path.GetFileName(f) + " not saved: " + e.Message); }
        }
        static string Tx(Texture t) => t == null ? "-" : $"{t.name} {t.width}x{t.height} {t.graphicsFormat}";
        static void Png(Texture t, string f, int px)
        {
            if (t == null) return; var rt = RenderTexture.GetTemporary(px, px, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); var old = RenderTexture.active; Graphics.Blit(t, rt); RenderTexture.active = rt; var o = new Texture2D(px, px, TextureFormat.RGB24, false); o.ReadPixels(new Rect(0, 0, px, px), 0, 0); o.Apply(); RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(f, (byte[])ImageConversion.EncodeToPNG(o)); UnityEngine.Object.Destroy(o);
        }
        /// the mixing maps of all tiles from global pictures (column = world x up, row = world z up), 4 materials per picture
        static void Splat(Terrain[] ts, Texture2D[] src, float span, float x0, float z0)
        {
            var old = RenderTexture.active;
            foreach (var t in ts)
            {
                var d = t.terrainData; var o = t.GetPosition(); int res = d.alphamapResolution, cnt = d.alphamapTextureCount;
                for (int a = 0; a < cnt && a < src.Length; a++)
                {
                    var rt = RenderTexture.GetTemporary(res, res, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear); Graphics.Blit(src[a], rt, new Vector2(d.size.x / span, d.size.z / span), new Vector2((o.x - x0) / span, (o.z - z0) / span)); RenderTexture.active = rt;
                    d.CopyActiveRenderTextureToTexture(TerrainData.AlphamapTextureName, a, new RectInt(0, 0, res, res), new Vector2Int(0, 0), false); RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt);
                }
                d.SetBaseMapDirty(); t.basemapDistance = 3000f; t.Flush();
            }
        }
        static void Layers(Terrain[] ts)
        {
            string f = Path.Combine(Plugin.Dir, "layers.txt"); _layersOn = false; if (!File.Exists(f)) return; var w = File.ReadAllText(f).Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            float span = 2f * _half * _s, x0 = _ox - _s * _half, z0 = -(_oz + _s * _half); var d0 = ts[0].terrainData; var tl = d0.terrainLayers; string dir = Path.Combine(Plugin.Dir, "layers"); if (w[0] == "probe" || Test) Directory.CreateDirectory(dir);
            if (w[0] == "probe")
            {
                var o = new List<string>(); foreach (var t in ts) o.Add($"tile {t.name}: {t.terrainData.terrainLayers.Length} materials, mixing maps {t.terrainData.alphamapTextureCount} x {t.terrainData.alphamapResolution}, material {t.materialTemplate.name}");
                for (int i = 0; i < tl.Length; i++) { var l = tl[i]; if (l == null) { o.Add(i + " none"); continue; } o.Add($"{i} {l.name}: repeats every {N(l.tileSize.x)} x {N(l.tileSize.y)} m | colour {Tx(l.diffuseTexture)} | relief {Tx(l.normalMapTexture)} strength {N(l.normalScale)} | mask {Tx(l.maskMapTexture)} | smooth {N(l.smoothness)} metal {N(l.metallic)} | tint {l.diffuseRemapMin} .. {l.diffuseRemapMax} | mask range {l.maskMapRemapMin} .. {l.maskMapRemapMax}"); try { Png(l.diffuseTexture, Path.Combine(dir, $"{i:00}_colour.png"), 1024); Png(l.normalMapTexture, Path.Combine(dir, $"{i:00}_relief.png"), 512); Png(l.maskMapTexture, Path.Combine(dir, $"{i:00}_mask.png"), 512); } catch (Exception e) { o.Add("   picture: " + e.Message); } }
                var m = ts[0].materialTemplate; var sh = m.shader; o.Add("shader " + sh.name + " keywords " + string.Join(" ", m.shaderKeywords)); for (int i = 0; i < sh.GetPropertyCount(); i++) { string n = sh.GetPropertyName(i); var ty = sh.GetPropertyType(i); string v = ty == UnityEngine.Rendering.ShaderPropertyType.Texture ? Tx(m.GetTexture(n)) : ty == UnityEngine.Rendering.ShaderPropertyType.Color ? m.GetColor(n).ToString() : ty == UnityEngine.Rendering.ShaderPropertyType.Vector ? m.GetVector(n).ToString() : N(m.GetFloat(n)); o.Add($"   {ty} {n} = {v}"); }
                File.WriteAllLines(Path.Combine(dir, "list.txt"), o);
                float ax = float.Parse(w[1], CultureInfo.InvariantCulture), az = float.Parse(w[2], CultureInfo.InvariantCulture); const int g = 1024; int cnt = d0.alphamapTextureCount; var src = new Texture2D[cnt];
                for (int a = 0; a < cnt; a++)
                {
                    var raw = new Il2CppStructArray<byte>(g * g * 4); for (int j = 0; j < g; j++) for (int i = 0; i < g; i++) { float x = x0 + (i + .5f) / g * span - ax, z = z0 + (j + .5f) / g * span - az; int c = Mathf.FloorToInt((x + 90f) / 36f), q = Mathf.FloorToInt((-z - 42f) / 36f), k = c >= 0 && c < 5 && q >= 0 && q < 4 ? q * 5 + c : 0; if (k >= tl.Length) k = 0; if (k / 4 == a) raw[(j * g + i) * 4 + k % 4] = 255; }
                    src[a] = new Texture2D(g, g, TextureFormat.RGBA32, false, true); src[a].wrapMode = TextureWrapMode.Clamp; src[a].filterMode = FilterMode.Point; src[a].SetPixelData(raw, 0, 0); src[a].Apply(false, false);
                }
                Splat(ts, src, span, x0, z0); foreach (var q in src) UnityEngine.Object.Destroy(q);
            }
            else if (w[0] == "map")
            {
                int want = w.Length > 1 ? int.Parse(w[1]) : 1024; bool dump = w.Length > 2 && w[2] == "dump"; byte[] b; using (var z = new System.IO.Compression.GZipStream(File.OpenRead(Path.Combine(Plugin.Dir, "splat.gz")), System.IO.Compression.CompressionMode.Decompress)) using (var ms = new MemoryStream()) { z.CopyTo(ms); b = ms.ToArray(); }
                if (b[0] != 'A' || b[3] != 'S') throw new Exception("splat.gz is not a mixing map"); int g = BitConverter.ToInt32(b, 4), one = g * g * 4; int done = 0; var sw = System.Diagnostics.Stopwatch.StartNew();
                foreach (var t in ts)
                {
                    var bd = t.GetComponent<KingArt.Rendering.Terrain.IndexMap.TerrainIndexedShaderBinder>(); if (bd == null) { Plugin.L.LogWarning("aiaterrain: no index map on " + t.name); continue; } var i0 = bd._indexMap; var w0 = bd._weightMap;
                    if (done == 0) { Plugin.L.LogInfo($"aiaterrain: stock index map {Tx(i0)} filter {i0.filterMode} readable {i0.isReadable} mips {i0.mipmapCount} | weight map {Tx(w0)} filter {w0.filterMode} readable {w0.isReadable} mips {w0.mipmapCount} | shared {KingArt.Rendering.Terrain.IndexMap.TerrainIndexedSharedData._count} materials, formats {string.Join(" ", bd._sharedData._formats)}, terrain material {(t.materialTemplate != null ? t.materialTemplate.name : "-")}"); }
                    if (dump && t.name == "Terrain_1_1") { Raw(i0, Path.Combine(dir, "stock_index.bin")); Raw(w0, Path.Combine(dir, "stock_weight.bin")); for (int a = 0; a < t.terrainData.alphamapTextureCount; a++) Raw(t.terrainData.GetAlphamapTexture(a), Path.Combine(dir, $"stock_alpha{a}.bin")); }
                    var o = t.GetPosition(); float tw = t.terrainData.size.x; var ib = new byte[want * want * 4]; var wb = new byte[want * want * 4];
                    System.Threading.Tasks.Parallel.For(0, want, y =>
                    {
                        Span<float> m = stackalloc float[14]; float fy = Math.Clamp(((y + .5f) / want * tw + o.z - z0) / span * g - .5f, 0f, g - 1.001f); int y0 = (int)fy; float dy = fy - y0;
                        for (int x = 0; x < want; x++)
                        {
                            float fx = Math.Clamp(((x + .5f) / want * tw + o.x - x0) / span * g - .5f, 0f, g - 1.001f); int x1 = (int)fx; float dx = fx - x1; int p00 = (y0 * g + x1) * 4; float a = (1 - dx) * (1 - dy), c = dx * (1 - dy), e = (1 - dx) * dy, f2 = dx * dy;
                            for (int k = 0; k < 14; k++) { int q = 8 + (k >> 2) * one + p00 + (k & 3); m[k] = b[q] * a + b[q + 4] * c + b[q + g * 4] * e + b[q + g * 4 + 4] * f2; }
                            int at = (y * want + x) * 4; float sum = 0f; Span<int> id = stackalloc int[4]; Span<float> we = stackalloc float[4]; for (int n = 0; n < 4; n++) { int best = 0; for (int k = 1; k < 14; k++) if (m[k] > m[best]) best = k; id[n] = best; we[n] = Math.Max(0f, m[best]); sum += we[n]; m[best] = -1f; }
                            for (int n = 0; n < 4; n++) { int wq = (int)Math.Round(we[n] / Math.Max(sum, 1e-4f) * 255f); bool used = n == 0 || wq > 2; ib[at + n] = (byte)(used ? id[n] : 255); wb[at + n] = (byte)(used ? wq : 0); }      // 255 = empty slot, as in the stock maps
                        }
                    });
                    var ni = new Texture2D(want, want, i0.graphicsFormat, UnityEngine.Experimental.Rendering.TextureCreationFlags.None); ni.filterMode = i0.filterMode; ni.wrapMode = i0.wrapMode; ni.LoadRawTextureData((Il2CppStructArray<byte>)ib); ni.Apply(false, false); ni.name = "AIA_index"; ni.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    var nw = new Texture2D(want, want, w0.graphicsFormat, UnityEngine.Experimental.Rendering.TextureCreationFlags.None); nw.filterMode = w0.filterMode; nw.wrapMode = w0.wrapMode; nw.LoadRawTextureData((Il2CppStructArray<byte>)wb); nw.Apply(false, false); nw.name = "AIA_weight"; nw.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    foreach (var q in _mine.Where(q => q.Item1 == t.name).ToList()) { if (q.Item2 != null) UnityEngine.Object.Destroy(q.Item2); _mine.Remove(q); } _mine.Add((t.name, ni)); _mine.Add((t.name, nw));
                    bd.enabled = false; bd._indexMap = ni; bd._weightMap = nw; bd.enabled = true; if (t.materialTemplate != null) bd.ApplyProperties(t.materialTemplate); done++;
                }
                Plugin.L.LogInfo($"aiaterrain: our index maps in {done} tiles, {want} x {want}, {sw.ElapsedMilliseconds} ms");
            }
            string rf = Path.Combine(Plugin.Dir, "rocks.txt"); if (File.Exists(rf)) foreach (var ln in File.ReadAllLines(rf)) { var k = ln.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (k.Length < 5) continue; int li = int.Parse(k[0]), done = 0; var tint = new Color(float.Parse(k[1], CultureInfo.InvariantCulture), float.Parse(k[2], CultureInfo.InvariantCulture), float.Parse(k[3], CultureInfo.InvariantCulture)); foreach (var q in _obj) if (Array.IndexOf(k, q.n, 4) >= 0) { q.t.SetTexture("_BaseColorMap", tl[li].diffuseTexture); q.t.SetColor("_BaseColor", tint); if (q.t.HasProperty("_Smoothness")) q.t.SetFloat("_Smoothness", .1f); done++; } Plugin.L.LogInfo($"aiaterrain: {done} kinds of rock wear {tl[li].name}"); }
            foreach (var t in ts) t.drawHeightmap = true; _ground.GetComponent<MeshRenderer>().enabled = false; try { Cracks(tl); } catch (Exception e) { Plugin.L.LogError("aiaterrain: layers: cracks: " + e); } _layersOn = true; Plugin.L.LogInfo($"aiaterrain: GROUND MATERIALS on ({w[0]}), {tl.Length} materials, {ts.Length} tiles drawn, painted picture hidden");
        }
        /// lava cracks as geometry (veins.bin): crust with one of the stock rock materials, dull red edge, hot core; cracks.txt = "crust <material number> <tint> | edge r g b | core r g b" (light, not bound to exposure)
        static readonly List<(int kind, Mesh m)> _crk = new List<(int, Mesh)>();
        static void Cracks(TerrainLayer[] tl)
        {
            string f = Path.Combine(Plugin.Dir, "veins.bin"), g = Path.Combine(Plugin.Dir, "cracks.txt"); if (!File.Exists(f) || !File.Exists(g)) return; var w = File.ReadAllText(g).Split(new[] { ' ', '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries); float F(int i) => float.Parse(w[i], CultureInfo.InvariantCulture);
            if (_crk.Count == 0 || _crk[0].m == null)
            {
                _crk.Clear(); var b = File.ReadAllBytes(f); if (b[0] != 'A' || b[3] != 'V') throw new Exception("veins.bin is not a crack file"); int parts = BitConverter.ToInt32(b, 4), at = 8;
                for (int q = 0; q < parts; q++)
                {
                    int kind = BitConverter.ToInt32(b, at), nv = BitConverter.ToInt32(b, at + 4), ni = BitConverter.ToInt32(b, at + 8); at += 12; var v = new Il2CppStructArray<Vector3>(nv); var n = new Il2CppStructArray<Vector3>(nv); var u = new Il2CppStructArray<Vector2>(nv); var ix = new Il2CppStructArray<int>(ni);
                    for (int i = 0; i < nv; i++, at += 32) { v[i] = new Vector3(BitConverter.ToSingle(b, at), BitConverter.ToSingle(b, at + 4), BitConverter.ToSingle(b, at + 8)); n[i] = new Vector3(BitConverter.ToSingle(b, at + 12), BitConverter.ToSingle(b, at + 16), BitConverter.ToSingle(b, at + 20)); u[i] = new Vector2(BitConverter.ToSingle(b, at + 24), BitConverter.ToSingle(b, at + 28)); }
                    for (int i = 0; i < ni; i++, at += 4) ix[i] = BitConverter.ToInt32(b, at);
                    var m = new Mesh(); m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; m.vertices = v; m.normals = n; m.uv = u; m.triangles = ix; if (kind == 0) m.RecalculateTangents(); m.RecalculateBounds(); m.UploadMeshData(true); m.hideFlags = HideFlags.DontUnloadUnusedAsset; _crk.Add((kind, m));
                }
            }
            var mt = new Material[4]; int li = int.Parse(w[1]); float tint = F(2); mt[0] = Lit(); mt[0].SetColor("_BaseColor", new Color(tint, tint, tint)); if (li >= 0 && li < tl.Length && tl[li] != null) { mt[0].SetTexture("_BaseColorMap", tl[li].diffuseTexture); if (tl[li].normalMapTexture != null && mt[0].HasProperty("_NormalMap")) { mt[0].SetTexture("_NormalMap", tl[li].normalMapTexture); mt[0].EnableKeyword("_NORMALMAP"); mt[0].EnableKeyword("_NORMALMAP_TANGENT_SPACE"); } }
            for (int k = 1; k < 3; k++) { mt[k] = Lit(); int o = k == 1 ? 4 : 8; var c = new Color(F(o), F(o + 1), F(o + 2)); mt[k].SetColor("_BaseColor", k == 1 ? new Color(.12f, .02f, .01f) : new Color(.3f, .08f, .02f)); mt[k].SetColor("_EmissiveColor", c); if (mt[k].HasProperty("_EmissiveExposureWeight")) mt[k].SetFloat("_EmissiveExposureWeight", 0f); }
            {
                var ls = new Texture2D(2, 2, TextureFormat.RGB24, true); ImageConversion.LoadImage(ls, (Il2CppStructArray<byte>)File.ReadAllBytes(Path.Combine(Plugin.Dir, "lava_strip.png")), false); ls.wrapModeU = TextureWrapMode.Clamp; ls.wrapModeV = TextureWrapMode.Repeat; ls.anisoLevel = 8; ls.filterMode = FilterMode.Trilinear; ls.hideFlags = HideFlags.DontUnloadUnusedAsset; float pw = w.Length > 12 ? F(12) : 1.5f; var us = Shader.Find("HDRP/Unlit");
                if (us != null && us.isSupported) { mt[3] = new Material(us); mt[3].SetTexture("_UnlitColorMap", ls); mt[3].SetColor("_UnlitColor", new Color(pw, pw, pw)); Plugin.L.LogInfo("aiaterrain: lava uses HDRP/Unlit, strength " + N(pw)); }
                else { mt[3] = Lit(); mt[3].SetTexture("_BaseColorMap", ls); mt[3].SetColor("_BaseColor", Color.white); mt[3].SetTexture("_EmissiveColorMap", ls); mt[3].EnableKeyword("_EMISSIVE_COLOR_MAP"); mt[3].SetColor("_EmissiveColor", new Color(pw, pw, pw)); if (mt[3].HasProperty("_EmissiveExposureWeight")) mt[3].SetFloat("_EmissiveExposureWeight", 0f); Plugin.L.LogInfo("aiaterrain: no HDRP/Unlit here, lava uses a glow map, strength " + N(pw)); }
            }
            foreach (var m in mt) { if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", .15f); if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f); m.hideFlags = HideFlags.DontUnloadUnusedAsset; }
            var mask = _ground.GetComponent<MeshRenderer>().renderingLayerMask; foreach (var q in _crk) { var go = new GameObject("AIA_UA_crack" + q.kind); go.transform.SetParent(_ground.transform, false); go.layer = _ground.layer; go.AddComponent<MeshFilter>().sharedMesh = q.m; var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mt[q.kind]; mr.renderingLayerMask = mask; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
            Plugin.L.LogInfo($"aiaterrain: LAVA CRACKS in, {_crk.Count} blocks, crust material {li} {(li >= 0 && li < tl.Length ? tl[li].name : "-")}, glow edge {F(4)} {F(5)} {F(6)}, core {F(8)} {F(9)} {F(10)}");
        }
        static void Sink(Terrain[] ts)
        {
            if(Snow){ WinterTransfer(ts); return; }
            int n = _n; float span = 2f * _half * _s, x0 = _ox - _s * _half, z0 = -(_oz + _s * _half); var src = new Texture2D(n, n, TextureFormat.RFloat, false, true); src.wrapMode = TextureWrapMode.Clamp; src.filterMode = FilterMode.Bilinear; var raw = new Il2CppStructArray<float>(n * n); float ty = ts[0].GetPosition().y, sy = ts[0].terrainData.size.y; var heights=HeightField(ts,ty,ref sy);
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) raw[j * n + i] = Mathf.Clamp01((heights[i * n + (n - 1 - j)] - ty) / sy) * 0.5f;      // the height texture holds 0 .. 0.5
            src.SetPixelData(raw, 0, 0); src.Apply(false, false); var old = RenderTexture.active;
            Stretch(ts, span);
            foreach (var t in ts)
            {
                var d = t.terrainData; var o = t.GetPosition(); var rt = RenderTexture.GetTemporary(d.heightmapTexture.descriptor); float resF=d.heightmapResolution, kTex=(n-1f)/(n*span);
                var scales=new Vector2(d.size.x,d.size.z)*(kTex*resF/(resF-1f));
                var offset=new Vector2(o.x-x0,o.z-z0)*kTex+new Vector2(.5f/n,.5f/n)-scales*(.5f/resF);
                Graphics.Blit(src,rt,scales,offset); RenderTexture.active = rt;
                int res = d.heightmapResolution; d.CopyActiveRenderTextureToHeightmap(new RectInt(0, 0, res, res), new Vector2Int(0, 0), TerrainHeightmapSyncControl.HeightAndLod); d.SyncHeightmap(); RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt);
            }
            UnityEngine.Object.Destroy(src); VerifyY(ts,heights); var sb = new StringBuilder(); float worst = 0f; int cnt = 0; foreach (var q in new[] { (0f, -200f), (-416f, 0f), (416f, 0f), (0f, -448f), (320f, -352f), (-320f, 352f), (200f, 100f), (-150f, 250f) })
            {
                int iu = (int)((q.Item1 + _half) / (2f * _half) * (n - 1)), iv = (int)((q.Item2 + _half) / (2f * _half) * (n - 1)); float want = _h[iv * n + iu]; var w = W(q.Item1, q.Item2, 0f); float got = float.NaN; foreach (var t in ts) { var o = t.GetPosition(); if (w.x >= o.x && w.x < o.x + t.terrainData.size.x && w.z >= o.z && w.z < o.z + t.terrainData.size.z) got = t.SampleHeight(w) + o.y; }
                sb.Append($" {N(want)}/{N(got)}"); worst = Mathf.Max(worst, Mathf.Abs(want - got)); cnt++;
            }
            Plugin.L.LogInfo($"aiaterrain: heights written into {ts.Length} tiles; wanted / measured at {cnt} spots:{sb}; worst {N(worst)} m");
        }
        static readonly List<(string n, Mesh m, Material t)> _obj = new List<(string, Mesh, Material)>();
        static void Objects()
        {
            string f = Path.Combine(Plugin.Dir, "ua8_objects.bin"); if (!File.Exists(f)) return;
            if (_obj.Count == 0)
            {
                var b = File.ReadAllBytes(f); int o = 4; int I() { int v = BitConverter.ToInt32(b, o); o += 4; return v; } int g = I();
                for (int k = 0; k < g; k++)
                {
                    int nl = I(); string t = Encoding.UTF8.GetString(b, o, nl); o += nl; int nv = I(), ni = I(); var fl = new float[nv * 8]; Buffer.BlockCopy(b, o, fl, 0, nv * 32); o += nv * 32; var ii = new int[ni]; Buffer.BlockCopy(b, o, ii, 0, ni * 4); o += ni * 4; string pic = Path.Combine(RootFolder, "obj_" + StoneTexture(t) + ".jpg"); if (!File.Exists(pic)) continue;
                    var v = new Il2CppStructArray<Vector3>(nv); var n = new Il2CppStructArray<Vector3>(nv); var u = new Il2CppStructArray<Vector2>(nv); for (int i = 0; i < nv; i++) { v[i] = new Vector3(fl[i * 3], fl[i * 3 + 1], fl[i * 3 + 2]); n[i] = new Vector3(fl[nv * 3 + i * 3], fl[nv * 3 + i * 3 + 1], fl[nv * 3 + i * 3 + 2]); u[i] = new Vector2(fl[nv * 6 + i * 2], fl[nv * 6 + i * 2 + 1]); }
                    var m = new Mesh(); m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; m.vertices = v; m.normals = n; m.uv = u; m.triangles = (Il2CppStructArray<int>)ii; m.RecalculateTangents(); m.RecalculateBounds(); m.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    var mat = Lit(); mat.hideFlags = HideFlags.DontUnloadUnusedAsset; var tx = new Texture2D(2, 2, TextureFormat.RGB24, true); ImageConversion.LoadImage(tx, (Il2CppStructArray<byte>)File.ReadAllBytes(pic), false); tx.Compress(true); tx.Apply(false, true); tx.name="AtlasObject"; tx.anisoLevel = 8; tx.hideFlags = HideFlags.DontUnloadUnusedAsset; mat.SetTexture("_BaseColorMap", tx); mat.SetColor("_BaseColor", Color.white); if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.2f); if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f); FinishStone(t,mat); _obj.Add((t, m, mat));
                }
            }
            foreach (var q in _obj) { var go = new GameObject("AIA_UA_" + q.n); go.transform.SetParent(_ground.transform, false); go.layer = _ground.layer; go.AddComponent<MeshFilter>().sharedMesh = q.m; var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = q.t; mr.renderingLayerMask = _ground.GetComponent<MeshRenderer>().renderingLayerMask; }
            Plugin.L.LogInfo($"aiaterrain: {_obj.Count} object groups in, {_obj.Sum(q => q.m.vertexCount)} points");
        }
        /// the original's fires (and later its haze) with effects the game itself has loaded; looks only
        /// the whole picture brighter or darker on our map only: one global volume in the map's own scene, it leaves with the map
        static void Bright()
        {
            string f = Path.Combine(RootFolder, "light.txt"); if (!File.Exists(f)) return; float add = float.Parse(File.ReadAllText(f).Trim().Split(' ')[0], CultureInfo.InvariantCulture); float was = 0f;
            try { var st = UnityEngine.Rendering.VolumeManager.instance.stack; var c = st?.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.Rendering.HighDefinition.ColorAdjustments>())?.TryCast<UnityEngine.Rendering.HighDefinition.ColorAdjustments>(); if (c != null) was = c.postExposure.value; } catch (Exception e) { Plugin.L.LogWarning("aiaterrain: exposure not read: " + e.Message); }
            var go = new GameObject("AIA_UA_light"); go.transform.SetParent(_ground.transform, false); var v = go.AddComponent<UnityEngine.Rendering.Volume>(); v.isGlobal = true; v.priority = 10000f; v.weight = 1f; var pr = ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>(); var ca = pr.Add(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.Rendering.HighDefinition.ColorAdjustments>(), false).TryCast<UnityEngine.Rendering.HighDefinition.ColorAdjustments>(); ca.active = true; ca.postExposure.overrideState = true; ca.postExposure.value = was + add; Midday(pr,ca); v.sharedProfile = pr;
            Plugin.L.LogInfo($"aiaterrain: picture exposure {N(was)} -> {N(was + add)} stops on our map; volume layer {go.layer}");
        }
        static void Squares()
        {
            var hits = new List<string>(); foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) { var q = t.position; if (Mathf.Abs(q.x - 85.5f) < 26f && q.z > 880f && q.z < 1150f && q.y > -60f && q.y < 120f && !t.name.StartsWith("AIA_")) hits.Add($"{t.root.name}/{t.name} {N(q.x)},{N(q.y)},{N(q.z)} size {N(t.lossyScale.x)}x{N(t.lossyScale.z)}"); } Plugin.L.LogInfo($"aiaterrain: in front of base 1: {hits.Count} objects: " + string.Join(" | ", hits.Take(40)));
        }
        static void Lamps()
        {
            int n = 0, other = 0; var sb = new StringBuilder(); string home = _ground.scene.name; foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!l.enabled || l.type == LightType.Directional) continue; var g = l.transform.root.gameObject; string sc = g.scene.name ?? ""; if (g == _ground || g.name.EndsWith("(Clone)") || g.name.Contains("POOL")) { other++; continue; }
                bool map = sc == home && g.name.StartsWith("---") || sc != home && (sc.IndexOf("PrismSite", StringComparison.OrdinalIgnoreCase) >= 0 || sc.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0); if (sb.Length < 1500) sb.Append($" [{(map ? "off" : "KEPT")} {sc}/{g.name}/{l.name}]"); if (map) { l.enabled = false; n++; } else other++;
            }
            Plugin.L.LogInfo($"aiaterrain: {n} stock lamps off, {other} others kept:{sb}");
        }
        static void Fires()
        {
            string f = Path.Combine(Plugin.Dir, "fx_spots.txt"); if (!File.Exists(f)) return; var all = new Dictionary<string, GameObject>(); var kind = new Dictionary<string, string>();
            void Add(Component c, string k) { if (c == null) return; var t = c.transform; while (t.parent != null && (t.parent.GetComponent<ParticleSystem>() != null || t.parent.GetComponent<UnityEngine.VFX.VisualEffect>() != null)) t = t.parent; string n = t.name; if (n.EndsWith("(Clone)")) n = n.Substring(0, n.Length - 7); if (!all.ContainsKey(n)) { all[n] = t.gameObject; kind[n] = k + (t.gameObject.scene.IsValid() ? " scene" : " prefab") + (t.parent != null ? " under " + t.root.name : ""); } }
            foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<ParticleSystem>())) Add(o.TryCast<ParticleSystem>(), "particles");
            foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.VFX.VisualEffect>())) Add(o.TryCast<UnityEngine.VFX.VisualEffect>(), "vfx graph");
            if (Test) File.WriteAllLines(Path.Combine(Plugin.Dir, "fx_list.txt"), all.Keys.OrderBy(q => q).Select(q => q + "\t" + kind[q]));
            var spots = File.ReadAllLines(f).Select(q => q.Split('\t')).Where(q => q.Length >= 4).ToList(); string pf = Path.Combine(Plugin.Dir, "fx_pick.txt"); var pick = File.Exists(pf) ? File.ReadAllLines(pf).Where(q => q.Contains('\t')).ToDictionary(q => q.Split('\t')[0], q => q.Split('\t')[1]) : null;
            var tint = File.Exists(pf) ? File.ReadAllLines(pf).Select(q => q.Split('\t')).Where(q => q.Length > 2).ToDictionary(q => q[0], q => q[2].Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()) : new Dictionary<string, float[]>();
            var cand = all.Keys.Where(q => System.Text.RegularExpressions.Regex.IsMatch(q, "fire|flame|burn|lava|ember", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).OrderBy(q => System.Text.RegularExpressions.Regex.IsMatch(q, "loop|ground|onfire|area|campfire|burning", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? 0 : 1).ThenBy(q => q).ToList();
            var rows = new List<string>(); int i = 0, ok = 0; foreach (var q in spots)
            {
                if (pick == null && !q[0].StartsWith("fire")) continue; if (pick != null && !pick.ContainsKey(q[0])) continue;
                string n = pick != null ? (pick.TryGetValue(q[0], out var pn) ? pn : null) : (cand.Count > 0 ? cand[i % cand.Count] : null); i++; if (n == null || !all.TryGetValue(n, out var src) || src == null) { rows.Add(string.Join("\t", q) + "\t-"); continue; }
                float F(string t) => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture); var go = new GameObject("AIA_UA_fire_" + i); go.SetActive(false); go.transform.SetParent(_ground.transform, false); go.transform.position = new Vector3(F(q[1]), F(q[2]), F(q[3]));
                var c = UnityEngine.Object.Instantiate(src, go.transform, false); c.transform.localPosition = Vector3.zero; c.SetActive(true);
                // only the picture: every script of the copied effect goes before it can run
                foreach (var mb in c.GetComponentsInChildren<MonoBehaviour>(true)) { try { UnityEngine.Object.DestroyImmediate(mb); } catch { } }
                foreach (var ps in c.GetComponentsInChildren<ParticleSystem>(true)) { var m = ps.main; m.loop = true; m.playOnAwake = true; m.stopAction = ParticleSystemStopAction.None; if (tint.TryGetValue(q[0], out var tc) && tc.Length >= 4) m.startColor = new ParticleSystem.MinMaxGradient(new Color(tc[0], tc[1], tc[2], tc[3])); }
                if (tint.TryGetValue(q[0], out var ts) && (ts.Length == 1 || ts.Length >= 5)) c.transform.localScale *= ts[ts.Length - 1];      // one number = size only
                go.SetActive(true); foreach (var ps in c.GetComponentsInChildren<ParticleSystem>(true)) ps.Play(); foreach (var v in c.GetComponentsInChildren<UnityEngine.VFX.VisualEffect>(true)) { v.enabled = true; v.Play(); }
                ok++; rows.Add(string.Join("\t", q) + "\t" + n + "\t" + kind[n]);
            }
            if (Test) File.WriteAllLines(Path.Combine(Plugin.Dir, "fx_placed.tsv"), rows); Plugin.L.LogInfo($"aiaterrain: {all.Count} effects loaded, {cand.Count} fire-like, {ok} of {spots.Count} fires placed");
        }
        const string EntryId = "AIA_AIApocalypse_mp_6p_01", StockId = "Highlands_PrismSite_mp_6p_01";
        /// null = test overlay on the stock map, else the map plugin knows whose battle it is
        static bool Ours() { var d = AppDomain.CurrentDomain.GetData("aia.map.active"); return d is bool b ? b : Test; }
        static Sprite _sprite; static int _spriteLog, _menuN; static float _menuShot = -1f;
        static readonly Dictionary<string,Sprite> Icons=new Dictionary<string,Sprite>();
        static readonly string RootFolder=Path.Combine(Paths.BepInExRootPath,"aiamap");
        static readonly Dictionary<string,string> Known=new Dictionary<string,string>();
        static string Selected="AIA_AIApocalypse_mp_6p_01";
        static void Index(){
            if(Known.Count>0)return;
            Known.Add(EntryId,RootFolder);
            var p=Path.Combine(RootFolder,"atlas","index.json");if(!File.Exists(p))return;
            using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(p));
            foreach(var row in doc.RootElement.EnumerateArray()){
                var s=row.GetProperty("slug").GetString();var id=row.GetProperty("id").GetString();
                if(s!=null && s.Length>0 && s.All(char.IsLetterOrDigit) && id=="AIA_"+s+"_mp_"+row.GetProperty("players").GetInt32()+"p_01")
                    Known[id]=(s=="CalderaTwins"||NorthVandea.Survey.Map==id)?Path.Combine(RootFolder,"atlas",s):RootFolder;
            }
        }
        static void SelectFolder(){
            Index();
            if(!(AppDomain.CurrentDomain.GetData("aia.atlas.id") is string id) || !Known.TryGetValue(id,out var dir) || Selected==id)return;
            if(_ground!=null)return;
            EndSnow();
            if(_gm!=null){
                if(_quad!=null){foreach(var m in _quad)DropMaterial(m);}else DropMaterial(_gm);
            }
            if(_mesh!=null)UnityEngine.Object.Destroy(_mesh);
            foreach(var v in _obj){if(v.m!=null)UnityEngine.Object.Destroy(v.m);DropMaterial(v.t);}
            foreach(var v in _crk)if(v.m!=null)UnityEngine.Object.Destroy(v.m);
            _obj.Clear();_crk.Clear();_mesh=null;_gm=null;_quad=null;_h=null;_layersOn=false;_test=null;
            _pic=null;_lmSeen="";_tb=-1f;_farLog=0;
            Selected=id;Plugin.Dir=dir;Plugin.L.LogInfo("atlas-terrain selected "+id);
        }
        static void DropMaterial(Material m){
            if(m==null)return;
            var t=m.GetTexture("_BaseColorMap");
            if(t!=null && (t.hideFlags & HideFlags.DontUnloadUnusedAsset)!=0 && (t.name=="AtlasGround"||t.name=="AtlasObject"))UnityEngine.Object.Destroy(t);
            UnityEngine.Object.Destroy(m);
        }
        static Sprite Ours2(string id)
        {
            if(Icons.TryGetValue(id,out var hit)&&hit!=null)return hit;string f=Path.Combine(Known[id],"ua8_minimap.png"); if (!File.Exists(f)) return null; var t = new Texture2D(2, 2, TextureFormat.RGBA32, true); if (!ImageConversion.LoadImage(t, (Il2CppStructArray<byte>)File.ReadAllBytes(f), false)) return null;
            t.wrapMode = TextureWrapMode.Clamp; t.name = id; t.hideFlags = HideFlags.DontUnloadUnusedAsset; _sprite = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(.5f, .5f), 100f); _sprite.name = id;Icons[id]=_sprite; _sprite.hideFlags = HideFlags.DontUnloadUnusedAsset; return _sprite;
        }
        internal static bool Picture(KingArt.Ui.Public.MVVM.ImageBinding __instance, string __0)
        {
            if (__0 == null || !__0.Contains("AIA_"))return true; Index();string id=Known.Keys.FirstOrDefault(k=>__0.Contains(k));if(id==null)return true;
            try { var sp = Ours2(id); if (sp == null) return true; __instance._value = __0; __instance._imageDirty = false; __instance.AssignSprite(sp); if (KingArt.BattleLib.Battle.Instance == null && _menuN < 4) _menuShot = Time.realtimeSinceStartup + 1.2f; if (_spriteLog++ < 12) Plugin.L.LogInfo($"aiaterrain: our picture given to '{__instance.gameObject.name}' under '{__instance.transform.root.name}' (asked for '{__0}')"); return false; }
            catch (Exception e) { if (_spriteLog++ < 12) Plugin.L.LogWarning("aiaterrain: own picture: " + e.Message); return true; }
        }
        internal static void MiniImage(KingArt.UI.DataBindingItems.InGameHud.MiniMapModuleViewModel __instance)
        {
            try { string q = __instance.MiniMapImage ?? ""; Plugin.L.LogInfo($"aiaterrain: the minimap asks for picture '{q}'"); } catch (Exception e) { Plugin.L.LogWarning("aiaterrain: minimap name: " + e.Message); }
        }
        internal static string MapName => AppDomain.CurrentDomain.GetData("aia.atlas.name") as string ?? "Demeisen / AIA Sunreach";
        internal static string MapText => AppDomain.CurrentDomain.GetData("aia.atlas.text") as string ?? "Take the narrow path to the crater rim.";
        static KingArt.UI.ViewModels.LoadingMenuViewModel _lm; static string _lmSeen = "";
        internal static void Loading(KingArt.UI.ViewModels.LoadingMenuViewModel __instance) { _lm = __instance; }
        /// every frame while no battle runs on our ground yet: what the game writes there for our map becomes our name, text and picture
        static void LoadingWatch()
        {
            if (_lm == null) return; try
            {
                string nm = _lm.ScenarioName ?? "", im = _lm.ScenarioImage ?? "", seen = nm + "|" + im + "|" + (_lm.DisplayTitle ?? "") + "|" + _lm.ShowScenarioImage + "|" + (_lm.BackgroundImage ?? ""); if (seen == _lmSeen) return;
                Plugin.L.LogInfo($"aiaterrain: loading screen: name '{nm}', title '{_lm.DisplayTitle}', picture '{im}' shown {_lm.ShowScenarioImage}, background '{_lm.BackgroundImage}', text '{((_lm.ScenarioDescription ?? "").Length > 60 ? _lm.ScenarioDescription.Substring(0, 60) : _lm.ScenarioDescription)}'");
                bool flag = AppDomain.CurrentDomain.GetData("aia.map.active") is bool b && b, over = Test && AppDomain.CurrentDomain.GetData("aia.map.active") == null && im.IndexOf("PrismSite_mp_6p", StringComparison.OrdinalIgnoreCase) >= 0;
                string MapName=(AppDomain.CurrentDomain.GetData("aia.atlas.name") as string)??Work.MapName; string MapText=(AppDomain.CurrentDomain.GetData("aia.atlas.text") as string)??Work.MapText; if (nm != "" || im != "") if (flag || over || Sunreach(im) || nm.Contains(MapName) || Sunreach(nm) || (im.Contains(NorthVandea.Survey.Map)&&VerifiedSnow)) { if (nm != MapName) _lm.ScenarioName = MapName; _lm.ScenarioDescription = MapText; if (over) Early(true); if (_loadShot < 0f) { _loadShot = Time.realtimeSinceStartup + 2f; _loadN = 0; } }
                _lmSeen = (_lm.ScenarioName ?? "") + "|" + (_lm.ScenarioImage ?? "") + "|" + (_lm.DisplayTitle ?? "") + "|" + _lm.ShowScenarioImage + "|" + (_lm.BackgroundImage ?? "");
            }
            catch (Exception e) { _lm = null; Plugin.L.LogWarning("aiaterrain: loading screen: " + e.Message); }
        }
        static float _loadShot = -1f; static int _loadN;
        static void LoadShot(float now) { if (!Test || _loadShot < 0f || now < _loadShot) return; ScreenCapture.CaptureScreenshot(Path.Combine(Plugin.Dir, $"loading_{_loadN}.png")); Plugin.L.LogInfo($"aiaterrain: picture of the loading screen {_loadN}"); _loadShot = ++_loadN < 3 ? now + 8f : -1f; }
        static readonly List<(Texture2D t, byte[] png)> _kept = new List<(Texture2D, byte[])>();
        /// the stock picture before ours goes in: the stock map gets it back after the battle
        static void Keep(Texture2D t)
        {
            try
            {
                var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); var old = RenderTexture.active; Graphics.Blit(t, rt); RenderTexture.active = rt; var c = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false); c.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0); c.Apply(); RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt);
                _kept.Add((t, (byte[])ImageConversion.EncodeToPNG(c))); UnityEngine.Object.Destroy(c);
            }
            catch (Exception e) { Plugin.L.LogWarning("aiaterrain: stock picture not kept: " + e.Message); }
        }
        static void GiveBack()
        {
            if (_kept.Count == 0) return; int n = 0; foreach (var (t, png) in _kept) try { if (t != null && ImageConversion.LoadImage(t, (Il2CppStructArray<byte>)png, false)) n++; } catch { } _kept.Clear(); _done.Clear(); Plugin.L.LogInfo($"aiaterrain: {n} stock map pictures put back");
        }
        static float _earlyNext; static readonly HashSet<int> _done = new HashSet<int>(); static Il2CppStructArray<byte> _pic;
        /// menu and loading screen: every copy of the stock map picture gets ours the moment it is in memory
        static void Early(bool now)
        {
            if (!Test || AppDomain.CurrentDomain.GetData("aia.map.active") != null) return; if (!now && Time.realtimeSinceStartup < _earlyNext) return; _earlyNext = Time.realtimeSinceStartup + 1f; string f = Path.Combine(Plugin.Dir, "ua8_minimap.png"); if (_pic == null) { if (!File.Exists(f)) return; _pic = (Il2CppStructArray<byte>)File.ReadAllBytes(f); }
            foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>()) { int id = t.GetInstanceID(); if (_done.Contains(id)) continue; string nm = t.name ?? ""; if (nm.IndexOf("PrismSite_mp_6p_01", StringComparison.OrdinalIgnoreCase) < 0 || Math.Abs(t.width - t.height) > 4 || t.width < 128) continue; _done.Add(id); Keep(t); string was = $"{t.width}x{t.height} {t.format}"; bool ok = ImageConversion.LoadImage(t, _pic, false); Plugin.L.LogInfo($"aiaterrain: early picture into '{nm}' ({was}) ok {ok}"); }
        }
        static void MapPicture()
        {
            if (!Test || AppDomain.CurrentDomain.GetData("aia.map.active") != null) return;      // own entry: own sprite
            string f = Path.Combine(Plugin.Dir, "ua8_minimap.png"); var by = File.Exists(f) ? (Il2CppStructArray<byte>)File.ReadAllBytes(f) : null; int hit = 0; var sb = new StringBuilder();
            foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                string nm = t.name ?? "", lo = nm.ToLowerInvariant(); if (!(lo.Contains("minimap") || lo.Contains("prismsite") || lo.Contains("mp_6p"))) continue; if (sb.Length < 3000) sb.Append($"{nm} {t.width}x{t.height} {t.format} | ");
                bool ours = lo.Contains("prismsite") && lo.Contains("6p") && !lo.Contains("atlas") && Math.Abs(t.width - t.height) <= 4 && t.width >= 128; if (ours && by != null) { bool ok = ImageConversion.LoadImage(t, by, false); hit++; Plugin.L.LogInfo($"aiaterrain: minimap picture put into '{nm}' ok {ok}, now {t.width}x{t.height}"); }
            }
            Plugin.L.LogInfo($"aiaterrain: {hit} minimap pictures swapped; candidates: {sb}");
        }
        static void Minimap(string when)
        {
            try { MapPicture(); } catch (Exception e) { Plugin.L.LogWarning("aiaterrain: map picture: " + e.Message); }
            try
            {
                var bs = UnityEngine.Object.FindObjectsByType<KingArt.Dow.Shaders.Public.MiniMapAreaBinder>(FindObjectsInactive.Include, FindObjectsSortMode.None); foreach (var b in bs) { Plugin.L.LogInfo($"aiaterrain: minimap {when}: binder '{b.name}' in {b.gameObject.scene.name} on {b.enabled} perimeter {KingArt.Dow.Shaders.Public.MiniMapAreaBinder._perimeter} height {N(b._height)} density {N(b._texelDensity)} volume {(b._volume != null ? b._volume.name : "none")}"); if (b.enabled) { b.enabled = false; b.enabled = true; } }
                Plugin.L.LogInfo($"aiaterrain: minimap {when}: {bs.Length} binders asked to redraw");
            }
            catch (Exception e) { Plugin.L.LogWarning("aiaterrain: minimap: " + e.Message); }
        }
        static void Heights(string when)
        {
            var sb = new StringBuilder(); foreach (var d in new[] { 0f, 20f, 40f, 80f }) sb.Append($" {N(d)} m: {N(_tr.SampleHeight(_c + new Vector3(d, 0, 0)) + _tr.GetPosition().y)}"); Plugin.L.LogInfo("aiaterrain: heights east of the centre " + when + ":" + sb);
        }
        static void Probe()
        {
            var cam = Camera.main; var ray = new Ray(cam.transform.position, cam.transform.forward); float gy = _tr.GetPosition().y + _tr.terrainData.size.y * 0.3f; for (float d = 5f; d < 400f; d += 1f) { var p = ray.GetPoint(d); float h = _tr.SampleHeight(p) + _tr.GetPosition().y; if (p.y <= h) { _c = new Vector3(p.x, h, p.z); break; } }
            Plugin.L.LogInfo($"aiaterrain: PROBE camera {cam.transform.position} far {N(cam.farClipPlane)} mask {cam.cullingMask}; looks at {_c}; pipeline {(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null ? UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.GetIl2CppType().FullName : "built-in")}");
            foreach (var t in Terrain.activeTerrains) { var d = t.terrainData; var m = t.materialTemplate; Plugin.L.LogInfo($"aiaterrain: PROBE terrain '{t.name}' scene {t.gameObject.scene.name} at {t.GetPosition()} size {d.size} heightmap {d.heightmapResolution} layers {d.alphamapLayers} alpha {d.alphamapResolution} draw {t.drawHeightmap} instanced {t.drawInstanced} material {(m != null ? m.name + " / " + m.shader.name : "none")} go-layer {t.gameObject.layer} trees {d.treeInstanceCount} rendermask {t.renderingLayerMask}"); }
            Heights("stock"); for (int i = 0; i < SceneManager.sceneCount; i++) { var s = SceneManager.GetSceneAt(i); Plugin.L.LogInfo($"aiaterrain: PROBE scene {s.name} roots {s.rootCount}"); }
            var rs = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None); var by = new Dictionary<string, int>(); var sh = new Dictionary<string, int>(); var near = new List<string>();
            foreach (var r in rs) { string k = r.gameObject.scene.name ?? "none"; by[k] = by.TryGetValue(k, out int a) ? a + 1 : 1; var m = r.sharedMaterial; string q = m != null ? m.shader.name : "none"; sh[q] = sh.TryGetValue(q, out int b) ? b + 1 : 1; if ((r.bounds.center - _c).magnitude < 60f && near.Count < 40) near.Add(r.name + " [" + (m != null ? m.name : "-") + "] " + k); }
            Plugin.L.LogInfo($"aiaterrain: PROBE {rs.Length} mesh renderers; scenes " + string.Join(", ", by.Select(k => k.Key + " " + k.Value)) + "; shaders " + string.Join(", ", sh.OrderByDescending(k => k.Value).Take(12).Select(k => k.Key + " " + k.Value))); Plugin.L.LogInfo("aiaterrain: PROBE near the centre: " + string.Join(" | ", near));
            try { var sb = new StringBuilder(); foreach (var w in Unity.Entities.World.All) sb.Append(" " + w.Name); Plugin.L.LogInfo("aiaterrain: PROBE entity worlds:" + sb); } catch (Exception e) { Plugin.L.LogInfo("aiaterrain: PROBE entity worlds not readable: " + e.Message); }
        }
        static Material Lit()
        {
            foreach (var n in new[] { "HDRP/Lit", "Universal Render Pipeline/Lit", "Standard" }) { var s = Shader.Find(n); if (s != null && s.isSupported) { Plugin.L.LogInfo("aiaterrain: material from shader " + n); return new Material(s); } }
            foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)) { var m = r.sharedMaterial; if (m != null && m.shader.name.EndsWith("Lit") && m.renderQueue <= 2500) { Plugin.L.LogInfo("aiaterrain: material cloned from " + m.name + " / " + m.shader.name); return new Material(m); } }
            return null;
        }
        static void Patch()
        {
            const int n = 101; const float cell = 2f; var v = new Il2CppStructArray<Vector3>(n * n); var uv = new Il2CppStructArray<Vector2>(n * n); var ix = new Il2CppStructArray<int>((n - 1) * (n - 1) * 6); int k = 0; float ty = _tr.GetPosition().y;
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { float x = _c.x + (i - 50) * cell, z = _c.z + (j - 50) * cell; v[j * n + i] = new Vector3(x, _tr.SampleHeight(new Vector3(x, 0, z)) + ty + 0.15f, z); uv[j * n + i] = new Vector2(i / 100f, j / 100f); }
            for (int j = 0; j < n - 1; j++) for (int i = 0; i < n - 1; i++) { int a = j * n + i; ix[k++] = a; ix[k++] = a + n; ix[k++] = a + 1; ix[k++] = a + 1; ix[k++] = a + n; ix[k++] = a + n + 1; }
            var mesh = new Mesh(); mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; mesh.vertices = v; mesh.uv = uv; mesh.triangles = ix; mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds(); mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            var mat = Lit(); if (mat == null) { Plugin.L.LogError("aiaterrain: no usable material"); return; }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true); var b = File.ReadAllBytes(Path.Combine(Plugin.Dir, "ua_ground_test.png")); ImageConversion.LoadImage(tex, (Il2CppStructArray<byte>)b); tex.name="AtlasGround"; tex.wrapMode = TextureWrapMode.Clamp; tex.anisoLevel = 8; tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            foreach (var p in new[] { "_BaseColorMap", "_BaseMap", "_MainTex" }) if (mat.HasProperty(p)) mat.SetTexture(p, tex); foreach (var p in new[] { "_BaseColor", "_Color" }) if (mat.HasProperty(p)) mat.SetColor(p, Color.white); foreach (var p in new[] { "_Smoothness", "_Metallic" }) if (mat.HasProperty(p)) mat.SetFloat(p, 0.1f);
            _patch = new GameObject("AIA_ground_patch"); _patch.layer = _tr.gameObject.layer; _patch.AddComponent<MeshFilter>().sharedMesh = mesh; var mr = _patch.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.renderingLayerMask = _tr.renderingLayerMask; Plugin.L.LogInfo($"aiaterrain: ground patch 200 x 200 m, texture {tex.width} x {tex.height}");
        }
        static void Hill()
        {
            var d = _tr.terrainData; int res = d.heightmapResolution; var src = d.heightmapTexture; var old = RenderTexture.active; RenderTexture.active = src; var t = new Texture2D(res, res, src.graphicsFormat, UnityEngine.Experimental.Rendering.TextureCreationFlags.None); t.ReadPixels(new Rect(0, 0, res, res), 0, 0); t.Apply(); RenderTexture.active = old;
            var px = t.GetPixels(); float sx = (res - 1) / d.size.x; var o = _tr.GetPosition(); int cx = (int)((_c.x - o.x) * sx), cz = (int)((_c.z - o.z) * sx), r = (int)(60 * sx); float unit = 0.5f / d.size.y; int ch = 0;      // the height texture stores height / size.y in the lower half of its range
            for (int j = Math.Max(0, cz - r); j < Math.Min(res, cz + r); j++) for (int i = Math.Max(0, cx - r); i < Math.Min(res, cx + r); i++) { float q = Mathf.Sqrt((i - cx) * (i - cx) + (j - cz) * (j - cz)) / r; if (q >= 1f) continue; var c = px[j * res + i]; c.r += 12f * unit * (0.5f + 0.5f * Mathf.Cos(q * Mathf.PI)); px[j * res + i] = c; ch++; }
            var f = new Texture2D(res, res, TextureFormat.RFloat, false, true); f.SetPixels(px); f.Apply(); var rt = RenderTexture.GetTemporary(src.descriptor); Graphics.Blit(f, rt); RenderTexture.active = rt; d.CopyActiveRenderTextureToHeightmap(new RectInt(0, 0, res, res), new Vector2Int(0, 0), TerrainHeightmapSyncControl.HeightAndLod); d.SyncHeightmap(); RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt);
            Plugin.L.LogInfo($"aiaterrain: hill of 12 m written ({ch} of {res * res} samples, format {src.graphicsFormat})");
        }
        static void Scenery()
        {
            string ts = _tr.gameObject.scene.name; int n = 0; foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)) if (r.enabled && r.gameObject != _patch && r.gameObject.scene.name != "DontDestroyOnLoad" && (r.gameObject.scene.name == ts || r.gameObject.isStatic)) { r.enabled = false; _off.Add(r); n++; }
            Plugin.L.LogInfo($"aiaterrain: {n} scenery renderers off");
        }
    }
}
