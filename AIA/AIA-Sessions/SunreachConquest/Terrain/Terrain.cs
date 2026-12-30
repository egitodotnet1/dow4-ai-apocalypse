using System; using System.Collections.Generic; using System.Globalization; using System.IO; using System.Linq; using System.Text; using BepInEx; using BepInEx.Logging; using BepInEx.Unity.IL2CPP; using Il2CppInterop.Runtime; using Il2CppInterop.Runtime.Injection; using Il2CppInterop.Runtime.InteropTypes.Arrays; using UnityEngine; using UnityEngine.SceneManagement;
namespace DoW4AIATerrain
{
    internal static class Plugin
    {
        internal static ManualLogSource L; internal static string Dir;
        internal static void Boot(ManualLogSource Log)
        {
            L = Log;
            Dir = Princeps.Ground.SunreachPlugin.Asset("Map");
            try { new HarmonyLib.Harmony("net.demeisen.aia.sunreach.terrain.loading").Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.UI.ViewModels.LoadingMenuViewModel), "Init"), postfix: new HarmonyLib.HarmonyMethod(typeof(Work), nameof(Work.Loading))); } catch (Exception e) { L.LogError("aiaterrain: loading screen hook not installed: " + e.Message); }
            try { new HarmonyLib.Harmony("net.demeisen.aia.sunreach.terrain.picture").Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.Ui.Public.MVVM.ImageBinding), "OnPropertyChanged"), prefix: new HarmonyLib.HarmonyMethod(typeof(Work), nameof(Work.Picture))); } catch (Exception e) { L.LogError("aiaterrain: picture hook not installed: " + e.Message); }
            try { new HarmonyLib.Harmony("net.demeisen.aia.sunreach.terrain.mini").Patch(HarmonyLib.AccessTools.Method(typeof(KingArt.UI.DataBindingItems.InGameHud.MiniMapModuleViewModel), "Initialize"), postfix: new HarmonyLib.HarmonyMethod(typeof(Work), nameof(Work.MiniImage))); } catch (Exception e) { L.LogError("aiaterrain: minimap hook not installed: " + e.Message); } ClassInjector.RegisterTypeInIl2Cpp<Ticker>(); var root = new GameObject("Sunreach terrain") {hideFlags=HideFlags.HideAndDontSave};
            UnityEngine.Object.DontDestroyOnLoad(root);
            root.AddComponent<Ticker>();
        }
    }
    public class Ticker : MonoBehaviour { public Ticker(IntPtr p) : base(p) { } void Update() { try { Work.Tick(); } catch (Exception e) { if (Work.Err++ < 5) Plugin.L.LogError("aiaterrain: " + e); Work.Step++; Work.Next = Time.realtimeSinceStartup + 3f; } } }
    internal static partial class Work
    {
        internal static int Err, Step;
        internal static float Next;

        static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < Next || Step > 20) return;
            Next = now + 0.1f;
            Ground(now);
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
        static Material GroundMat(string pf)
        {
                    var g = Lit(); if (g == null) throw new Exception("no material"); g.hideFlags = HideFlags.DontUnloadUnusedAsset; Texture2D tex;
                    if (pf.EndsWith(".dxt")) { var fb = File.ReadAllBytes(pf); if (fb[0] != 'A' || fb[3] != 'D') throw new Exception("not a ground picture"); int pn = BitConverter.ToInt32(fb, 4); var body = new byte[fb.Length - 8]; Buffer.BlockCopy(fb, 8, body, 0, body.Length); tex = new Texture2D(pn, pn, TextureFormat.DXT1, true); tex.LoadRawTextureData((Il2CppStructArray<byte>)body); tex.Apply(false, true); }
                    else { tex = new Texture2D(2, 2, TextureFormat.RGB24, true); ImageConversion.LoadImage(tex, (Il2CppStructArray<byte>)File.ReadAllBytes(pf), false); tex.Compress(true); tex.Apply(false, true); }
                    tex.name="AtlasGround"; tex.wrapMode = TextureWrapMode.Clamp; tex.anisoLevel = 12; tex.filterMode = FilterMode.Trilinear; tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    g.SetTexture("_BaseColorMap", tex); g.SetColor("_BaseColor", Color.white); if (g.HasProperty("_Smoothness")) g.SetFloat("_Smoothness", 0.12f); if (g.HasProperty("_Metallic")) g.SetFloat("_Metallic", 0f); if (g.HasProperty("_DoubleSidedEnable")) g.SetFloat("_DoubleSidedEnable", 0f);
                    Plugin.L.LogInfo($"aiaterrain: ground picture {Path.GetFileName(pf)} {tex.width} x {tex.height} {tex.format}");
                    return g;
        }
        static void Ground(float now)
        {
            if (_phase == 0) { SelectFolder(); LoadingWatch(); }  if (_phase == 0 && !Ours()) return;
            if (_phase == 0)
            {
                var ts = Terrain.activeTerrains; if (ts == null || ts.Length < 2) return; string sc = ts[0].gameObject.scene.name ?? ""; if (!sc.StartsWith("Highlands_PrismSite")) return;
                if (_h == null) LoadData(); int n = _n; var v = new Il2CppStructArray<Vector3>(n * n); var uv = new Il2CppStructArray<Vector2>(n * n); var ix = new Il2CppStructArray<int>((n - 1) * (n - 1) * 6); int k = 0; float c = 2f * _half / (n - 1);
                for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { float u = -_half + i * c, w = -_half + j * c; v[j * n + i] = W(u, w, _h[j * n + i]); uv[j * n + i] = new Vector2((w + 512f) / 1024f, (512f - u) / 1024f); }
                var p0 = W(0, 0, 0); var pu = W(1, 0, 0) - p0; var pv = W(0, 1, 0) - p0; bool flip = Vector3.Cross(pv, pu).y < 0f;
                for (int j = 0; j < n - 1; j++) for (int i = 0; i < n - 1; i++) { int a = j * n + i; int q1 = flip ? a + 1 : a + n, q2 = flip ? a + n : a + 1; ix[k++] = a; ix[k++] = q1; ix[k++] = q2; ix[k++] = a + n + 1; ix[k++] = q2; ix[k++] = q1; }
                bool quads = false; _mesh = new Mesh(); _mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; _mesh.vertices = v; _mesh.uv = uv;
                if (!quads) {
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
                    _gm = GroundMat(new[] { "ua8_ground.dxt", "ua8_ground.jpg", "ua8_ground.png" }.Select(q => Path.Combine(Plugin.Dir, q)).First(File.Exists));
                }
                _ground = new GameObject("AIA_UA_ground"); SceneManager.MoveGameObjectToScene(_ground, ts[0].gameObject.scene); _ground.layer = ts[0].gameObject.layer; _ground.AddComponent<MeshFilter>().sharedMesh = _mesh; var mr = _ground.AddComponent<MeshRenderer>(); if (quads && _quad != null) mr.sharedMaterials = new Il2CppReferenceArray<Material>(_quad); else mr.sharedMaterial = _gm; mr.renderingLayerMask = ts[0].renderingLayerMask; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; mr.receiveShadows = true;
                try { Objects(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: objects: " + e); }
                try { Sink(ts); } catch (Exception e) { Plugin.L.LogError("aiaterrain: heights: " + e); }
                foreach (var g in ts[0].gameObject.scene.GetRootGameObjects()) if (g.name == "---VEGETATION---" || g.name == "---WATER---") { g.SetActive(false); Plugin.L.LogInfo("aiaterrain: off: " + g.name); }
                int off = 0; foreach (var t in ts) { t.drawHeightmap = false; t.drawTreesAndFoliage = false; off++; }
                var names = new List<string>(); foreach (var q in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)) if (q.enabled && q.gameObject != _ground && !q.name.StartsWith("AIA_UA_") && (q.gameObject.scene.name ?? "") == sc) { q.enabled = false; names.Add(q.name); }
                Plugin.L.LogInfo($"aiaterrain: GROUND IN, {n * n} points, bounds {_mesh.bounds.min} to {_mesh.bounds.max}; {off} stock terrain tiles not drawn; {names.Count} stock objects hidden: {string.Join(", ", names.GroupBy(q => q).Select(q => q.Key + " x" + q.Count()).Take(30))}");
                try { SetDunes(_gm); MakeLake(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: layers: " + e); }
                _phase = 1; _tb = -1f; return;
            }
            if (_ground == null) { Sundown(); Selected=null; _phase = 0; _tb = -1f; Plugin.L.LogInfo("aiaterrain: map scene gone, ready for the next battle"); return; }
            if (KingArt.BattleLib.Battle.Instance == null || Camera.main == null) return; if (_tb < 0f) _tb = now;
            { var cm = Camera.main; if (cm.farClipPlane < 1600f) { if (_farLog++ < 3) { var lc = cm.layerCullDistances; Plugin.L.LogInfo($"aiaterrain: camera far plane {N(cm.farClipPlane)} -> 1600, height {N(cm.transform.position.y)}, cull distance of our layer {(lc != null && lc.Length > _ground.layer ? N(lc[_ground.layer]) : "-")}"); } cm.farClipPlane = 1600f; } }
            if(_phase>=1) Simmer(now); if (_phase == 1 && now - _tb > 2f) { _phase = 2; try { Bright(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: exposure: " + e.Message); } foreach (var t in Terrain.activeTerrains) if (t.drawHeightmap && !_layersOn) { t.drawHeightmap = false; Plugin.L.LogInfo("aiaterrain: a stock tile came back on, off again"); } Minimap("early"); }
            if (_phase == 3 && now - _tb > 32f) { _phase = 4; try { int off = 0; for (int k = 0; k < SceneManager.sceneCount; k++) { var sn = SceneManager.GetSceneAt(k); if (!sn.isLoaded || !sn.name.StartsWith("Highlands_PrismSite", StringComparison.Ordinal)) continue; foreach (var g in sn.GetRootGameObjects()) if (g.activeSelf && g.name.StartsWith("ProbeVolumePerSceneData")) { g.SetActive(false); off++; } } Plugin.L.LogInfo($"aiaterrain: baked light of the stock map off, late ({off})"); } catch (Exception e) { Plugin.L.LogError("aiaterrain: baked light: " + e.Message); }  try { Lamps(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: lamps: " + e.Message); } try { SteamColumns(); } catch (Exception e) { Plugin.L.LogError("aiaterrain: fires: " + e); } }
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
        static bool _layersOn = false;
        static string Tx(Texture t) => t == null ? "-" : $"{t.name} {t.width}x{t.height} {t.graphicsFormat}";
        static readonly List<(int kind, Mesh m)> _crk = new List<(int, Mesh)>();
        static void Sink(Terrain[] ts)
        {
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
            float add = .44f, was = 0f;
            try { var st = UnityEngine.Rendering.VolumeManager.instance.stack; var c = st?.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.Rendering.HighDefinition.ColorAdjustments>())?.TryCast<UnityEngine.Rendering.HighDefinition.ColorAdjustments>(); if (c != null) was = c.postExposure.value; } catch (Exception e) { Plugin.L.LogWarning("aiaterrain: exposure not read: " + e.Message); }
            var go = new GameObject("AIA_UA_light"); go.transform.SetParent(_ground.transform, false); var v = go.AddComponent<UnityEngine.Rendering.Volume>(); v.isGlobal = true; v.priority = 10000f; v.weight = 1f; var pr = ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>(); var ca = pr.Add(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.Rendering.HighDefinition.ColorAdjustments>(), false).TryCast<UnityEngine.Rendering.HighDefinition.ColorAdjustments>(); ca.active = true; ca.postExposure.overrideState = true; ca.postExposure.value = was + add; Midday(pr,ca); v.sharedProfile = pr;
            Plugin.L.LogInfo($"aiaterrain: picture exposure {N(was)} -> {N(was + add)} stops on our map; volume layer {go.layer}");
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
        const string EntryId = Princeps.Ground.Preset.Map;
        static bool Ours() { var d = AppDomain.CurrentDomain.GetData("aia.map.active"); return d is bool b && b; }
        static Sprite _sprite; static int _spriteLog;
        static readonly Dictionary<string,Sprite> Icons=new Dictionary<string,Sprite>();
        static readonly string RootFolder = Princeps.Ground.SunreachPlugin.Asset("Map");
        static readonly Dictionary<string,string> Known=new Dictionary<string,string>();
        static string Selected=Princeps.Ground.Preset.Map;
        static void Index(){
            if(Known.Count>0)return;
            Known.Add(EntryId,RootFolder);
        }
        static void SelectFolder(){
            Index();
            if(!(AppDomain.CurrentDomain.GetData("aia.atlas.id") is string id) || !Known.TryGetValue(id,out var dir) || Selected==id)return;
            if(_ground!=null)return;
            if(_gm!=null){
                if(_quad!=null){foreach(var m in _quad)DropMaterial(m);}else DropMaterial(_gm);
            }
            if(_mesh!=null)UnityEngine.Object.Destroy(_mesh);
            foreach(var v in _obj){if(v.m!=null)UnityEngine.Object.Destroy(v.m);DropMaterial(v.t);}
            foreach(var v in _crk)if(v.m!=null)UnityEngine.Object.Destroy(v.m);
            _obj.Clear();_crk.Clear();_mesh=null;_gm=null;_quad=null;_h=null;_layersOn=false;
            _lmSeen="";_tb=-1f;_farLog=0;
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
            try { var sp = Ours2(id); if (sp == null) return true; __instance._value = __0; __instance._imageDirty = false; __instance.AssignSprite(sp); if (_spriteLog++ < 12) Plugin.L.LogInfo($"aiaterrain: our picture given to '{__instance.gameObject.name}' under '{__instance.transform.root.name}' (asked for '{__0}')"); return false; }
            catch (Exception e) { if (_spriteLog++ < 12) Plugin.L.LogWarning("aiaterrain: own picture: " + e.Message); return true; }
        }
        internal static void MiniImage(KingArt.UI.DataBindingItems.InGameHud.MiniMapModuleViewModel __instance)
        {
            try { string q = __instance.MiniMapImage ?? ""; Plugin.L.LogInfo($"aiaterrain: the minimap asks for picture '{q}'"); } catch (Exception e) { Plugin.L.LogWarning("aiaterrain: minimap name: " + e.Message); }
        }
        internal static string MapName => AppDomain.CurrentDomain.GetData("aia.atlas.name") as string ?? Princeps.Ground.Preset.Title;
        internal static string MapText => AppDomain.CurrentDomain.GetData("aia.atlas.text") as string ?? Princeps.Ground.Preset.Summary;
        static KingArt.UI.ViewModels.LoadingMenuViewModel _lm; static string _lmSeen = "";
        internal static void Loading(KingArt.UI.ViewModels.LoadingMenuViewModel __instance) { _lm = __instance; }
        /// every frame while no battle runs on our ground yet: what the game writes there for our map becomes our name, text and picture
        static void LoadingWatch()
        {
            if (_lm == null) return; try
            {
                string nm = _lm.ScenarioName ?? "", im = _lm.ScenarioImage ?? "", seen = nm + "|" + im + "|" + (_lm.DisplayTitle ?? "") + "|" + _lm.ShowScenarioImage + "|" + (_lm.BackgroundImage ?? ""); if (seen == _lmSeen) return;
                Plugin.L.LogInfo($"aiaterrain: loading screen: name '{nm}', title '{_lm.DisplayTitle}', picture '{im}' shown {_lm.ShowScenarioImage}, background '{_lm.BackgroundImage}', text '{((_lm.ScenarioDescription ?? "").Length > 60 ? _lm.ScenarioDescription.Substring(0, 60) : _lm.ScenarioDescription)}'");
                bool flag = AppDomain.CurrentDomain.GetData("aia.map.active") is bool b && b;
                string MapName=(AppDomain.CurrentDomain.GetData("aia.atlas.name") as string)??Work.MapName; string MapText=(AppDomain.CurrentDomain.GetData("aia.atlas.text") as string)??Work.MapText; if (nm != "" || im != "") if (flag || Sunreach(im) || nm.Contains(MapName) || Sunreach(nm)) { if (nm != MapName) _lm.ScenarioName = MapName; _lm.ScenarioDescription = MapText;  }
                _lmSeen = (_lm.ScenarioName ?? "") + "|" + (_lm.ScenarioImage ?? "") + "|" + (_lm.DisplayTitle ?? "") + "|" + _lm.ShowScenarioImage + "|" + (_lm.BackgroundImage ?? "");
            }
            catch (Exception e) { _lm = null; Plugin.L.LogWarning("aiaterrain: loading screen: " + e.Message); }
        }
        static void Minimap(string when)
        {
            try
            {
                var bs = UnityEngine.Object.FindObjectsByType<KingArt.Dow.Shaders.Public.MiniMapAreaBinder>(FindObjectsInactive.Include, FindObjectsSortMode.None); foreach (var b in bs) { Plugin.L.LogInfo($"aiaterrain: minimap {when}: binder '{b.name}' in {b.gameObject.scene.name} on {b.enabled} perimeter {KingArt.Dow.Shaders.Public.MiniMapAreaBinder._perimeter} height {N(b._height)} density {N(b._texelDensity)} volume {(b._volume != null ? b._volume.name : "none")}"); if (b.enabled) { b.enabled = false; b.enabled = true; } }
                Plugin.L.LogInfo($"aiaterrain: minimap {when}: {bs.Length} binders asked to redraw");
            }
            catch (Exception e) { Plugin.L.LogWarning("aiaterrain: minimap: " + e.Message); }
        }
        static Material Lit()
        {
            foreach (var n in new[] { "HDRP/Lit", "Universal Render Pipeline/Lit", "Standard" }) { var s = Shader.Find(n); if (s != null && s.isSupported) { Plugin.L.LogInfo("aiaterrain: material from shader " + n); return new Material(s); } }
            foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)) { var m = r.sharedMaterial; if (m != null && m.shader.name.EndsWith("Lit") && m.renderQueue <= 2500) { Plugin.L.LogInfo("aiaterrain: material cloned from " + m.name + " / " + m.shader.name); return new Material(m); } }
            return null;
        }
    }
}
