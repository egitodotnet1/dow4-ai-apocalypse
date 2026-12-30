// DoW4 Titan Walk 0.1.3 (12-16; 0.1.3: the game reuses the hidden body of a dead Titan, so a hull is remembered by itself and not by its root; 0.1.2: T4 crashed the .NET runtime 2 s into the first walk - no Unity maths calls per part any more, one position + turn call per part, sizes only where they are not 1, materials copied only when they changed; 0.1.1: dump.flag = hidden.tsv, the bones of the hidden Titan in the space of our mesh, once per kind: for the gun nozzles): gives our four Titan bodies (Warlord, Banelord, Reaver, Warhound) the walk of the game they come from (Adeptus Titanicus: Dominus, clips WL / BL / RV / WH Walk).
// Until now the visible body was one rigid mesh over the hidden, walking God Machines Warlord, so they glided. Files BepInEx\titanwalk\<kind>.twk come from tools\titan_walk_bake.py + titan_walk_export.py.
// The step follows the DISTANCE really covered (cycle length measured from the feet on the ground), not a clock: a planted foot stays where it is. Standing = the body as shipped. titanwalk\log.flag = one line a second per Titan.
using System; using System.Collections.Generic; using System.IO; using System.Runtime.InteropServices;
using BepInEx; using BepInEx.Logging; using BepInEx.Unity.IL2CPP; using HarmonyLib; using Il2CppInterop.Runtime.Injection; using Il2CppInterop.Runtime.InteropTypes.Arrays; using UnityEngine;
namespace DoW4TitanWalk
{
    [BepInPlugin("local.dow4.titanwalk", "DoW4 Titan Walk", "0.1.3")]
    public class Plugin : BasePlugin
    {
        internal static ManualLogSource L; internal static string Dir; internal static bool Talk;
        public override void Load()
        {
            L = Log; Dir = Path.Combine(Paths.BepInExRootPath, "titanwalk"); if (!Directory.Exists(Dir)) { L.LogInfo("titanwalk: no folder titanwalk - idle"); return; } Talk = File.Exists(Path.Combine(Dir, "log.flag"));
            ClassInjector.RegisterTypeInIl2Cpp<Legs>(); AddComponent<Legs>();
            var m = AccessTools.Method(typeof(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet), "UpdateVisibility"); if (m == null) { L.LogWarning("titanwalk: hook target not found"); return; }
            new Harmony("local.dow4.titanwalk").Patch(m, postfix: new HarmonyMethod(typeof(Work), nameof(Work.Seen)) { priority = Priority.Last }); L.LogInfo("titanwalk: on");
        }
    }
    public class Legs : MonoBehaviour { public Legs(IntPtr p) : base(p) { } void LateUpdate() { try { Work.Frame(); } catch (Exception e) { if (Work.Err++ < 5) Plugin.L.LogWarning("titanwalk: " + e); } } }
    internal static class Work
    {
        const string Prefix = "ModKit vehicle hull unit_am_titan_"; internal static int Err;
        sealed class Clip { public int Frames, Parts; public float Length, Stride; public Vector3[] T, S; public Quaternion[] Q; public int[] Count; public ushort[][] B; public float[][] W; public int Total; }
        sealed class Body { public Transform Hull; public MeshRenderer Old; public SkinnedMeshRenderer New; public Transform[] Bones; public Clip C; public string Kind; public float K = 1f; public Vector3 Last; public float LastYaw, Phase, Mix, Speed, NextTalk, NextMat; public bool First = true, Rest; public bool[] Sized; public int MatSum; }
        static readonly Dictionary<string, float> Tall = new Dictionary<string, float> { ["warlord"] = 32.88f, ["banelord"] = 46.15f, ["reaver"] = 22.86f, ["warhound"] = 14.34f };   // height of the mesh file, to see whether ModKit put its scale into the points
        static readonly Dictionary<string, Clip> Clips = new Dictionary<string, Clip>(); static readonly Dictionary<IntPtr, Body> Bodies = new Dictionary<IntPtr, Body>(); static readonly HashSet<int> Known = new HashSet<int>(); static readonly Dictionary<IntPtr, Transform> RootHull = new Dictionary<IntPtr, Transform>(); static readonly HashSet<string> Failed = new HashSet<string>(); static Mesh _empty;
        static Clip Load(string kind)
        {
            if (Clips.TryGetValue(kind, out var c)) return c; string f = Path.Combine(Plugin.Dir, kind + ".twk"); if (!File.Exists(f)) { Clips[kind] = null; return null; }
            var d = File.ReadAllBytes(f); if (d[0] != 'T' || d[1] != 'W' || d[2] != 'K' || d[3] != '1') throw new Exception("not a twk file: " + f); int o = 4; int I() { int v = BitConverter.ToInt32(d, o); o += 4; return v; } float F() { float v = BitConverter.ToSingle(d, o); o += 4; return v; }
            c = new Clip { Frames = I(), Parts = I() }; int subs = I(); c.Length = F(); c.Stride = F(); int n = c.Frames * c.Parts; c.T = new Vector3[n]; c.Q = new Quaternion[n]; c.S = new Vector3[n];
            for (int i = 0; i < n; i++) { c.T[i] = new Vector3(F(), F(), F()); c.Q[i] = new Quaternion(F(), F(), F(), F()); c.S[i] = new Vector3(F(), F(), F()); }
            c.Count = new int[subs]; c.B = new ushort[subs][]; c.W = new float[subs][]; for (int s = 0; s < subs; s++) { int v = c.Count[s] = I(); c.Total += v; c.B[s] = new ushort[v * 4]; Buffer.BlockCopy(d, o, c.B[s], 0, v * 8); o += v * 8; c.W[s] = new float[v * 4]; Buffer.BlockCopy(d, o, c.W[s], 0, v * 16); o += v * 16; }
            Plugin.L.LogInfo($"titanwalk: {kind}: {c.Frames} frames, {c.Parts} parts, {c.Total} points, cycle {c.Stride:0.0} m before scaling"); return Clips[kind] = c;
        }
        internal static void Seen(Assets.Code.Gameplay.Vehicles.VehicleVisualPuppet __instance)
        {
            try
            {
                var root = __instance?.Model?.transform; if (root == null) return; if (RootHull.TryGetValue(root.Pointer, out var old) && old != null && old.name.StartsWith(Prefix) && Known.Contains(old.GetInstanceID())) return; foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t != null && t.name.StartsWith(Prefix) && !t.name.StartsWith("UAPort")) { RootHull[root.Pointer] = t; if (Known.Add(t.GetInstanceID())) { Make(t); Dump(root, t); } return; }
            }
            catch (Exception e) { if (Err++ < 5) Plugin.L.LogWarning("titanwalk: " + e); }
        }
        static readonly HashSet<string> Dumped = new HashSet<string>();
        static void Dump(Transform root, Transform hull)
        {
            if (!File.Exists(Path.Combine(Plugin.Dir, "dump.flag"))) return; string kind = hull.name.Substring(Prefix.Length).Split(' ', '(')[0]; if (!Dumped.Add(kind)) return; var o = new List<string>(); var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) { if (t == null || t.name.StartsWith("UAPort") || t.name.StartsWith("ModKit")) continue; var p = hull.InverseTransformPoint(t.position); var f = hull.InverseTransformDirection(t.forward); o.Add(string.Join("\t", kind, t.name, t.parent == null ? "" : t.parent.name, p.x.ToString("0.00", inv), p.y.ToString("0.00", inv), p.z.ToString("0.00", inv), f.x.ToString("0.00", inv), f.y.ToString("0.00", inv), f.z.ToString("0.00", inv), t.gameObject.activeInHierarchy ? "on" : "off")); }
            File.AppendAllLines(Path.Combine(Plugin.Dir, "hidden.tsv"), o); Plugin.L.LogInfo($"titanwalk: {kind}: {o.Count} hidden bones written");
        }
        static void Make(Transform hull)
        {
            string kind = hull.name.Substring(Prefix.Length).Split(' ', '(')[0]; if (Failed.Contains(kind)) return; var c = Load(kind); if (c == null) return; var mr = hull.GetComponent<MeshRenderer>(); var mf = hull.GetComponent<MeshFilter>(); if (mr == null || mf == null || mf.sharedMesh == null) { Failed.Add(kind); Plugin.L.LogWarning("titanwalk: no mesh on " + hull.name); return; }
            var src = mf.sharedMesh; if (src.vertexCount != c.Total || !src.isReadable) { Failed.Add(kind); Plugin.L.LogWarning($"titanwalk: {kind}: mesh has {src.vertexCount} points (file {c.Total}), readable {src.isReadable} - stays rigid"); return; }
            var go = new GameObject("UAPort titan walk " + kind); go.layer = hull.gameObject.layer; var gt = go.transform; gt.SetParent(hull, false); var bones = new Transform[c.Parts]; var bind = new Il2CppStructArray<Matrix4x4>(c.Parts); for (int i = 0; i < c.Parts; i++) { var b = new GameObject("UAPort part " + i).transform; b.SetParent(gt, false); bones[i] = b; bind[i] = Matrix4x4.identity; }
            var mesh = UnityEngine.Object.Instantiate(src); mesh.name = "UAPort titan walk " + kind; var bw = new Il2CppStructArray<BoneWeight>(c.Total); int at = 0;
            for (int s = 0; s < c.Count.Length; s++) for (int v = 0; v < c.Count[s]; v++, at++) { int k = v * 4; var B = c.B[s]; var W = c.W[s]; var q = new BoneWeight(); q.boneIndex0 = B[k]; q.boneIndex1 = B[k + 1]; q.boneIndex2 = B[k + 2]; q.boneIndex3 = B[k + 3]; q.weight0 = W[k]; q.weight1 = W[k + 1]; q.weight2 = W[k + 2]; q.weight3 = W[k + 3]; bw[at] = q; }
            mesh.boneWeights = bw; mesh.bindposes = bind; var sm = go.AddComponent<SkinnedMeshRenderer>(); sm.sharedMesh = mesh; var ba = new Il2CppReferenceArray<Transform>(c.Parts); for (int i = 0; i < c.Parts; i++) ba[i] = bones[i]; sm.bones = ba; sm.rootBone = gt; sm.sharedMaterials = mr.sharedMaterials; sm.shadowCastingMode = mr.shadowCastingMode; sm.receiveShadows = mr.receiveShadows; sm.renderingLayerMask = mr.renderingLayerMask; sm.quality = SkinQuality.Bone4; sm.updateWhenOffscreen = false; var bo = src.bounds; bo.Expand(12f); sm.localBounds = bo;
            if (_empty == null) { _empty = new Mesh(); _empty.name = "UAPort empty hull"; UnityEngine.Object.DontDestroyOnLoad(_empty); } mf.sharedMesh = _empty;
            float kf = Tall.TryGetValue(kind, out var th) ? src.bounds.size.y / th : 1f; Plugin.L.LogInfo($"titanwalk: {kind}: mesh height {src.bounds.size.y:0.00}, file {th:0.00}, factor {kf:0.000}, bottom {src.bounds.min.y:0.00}"); if (Mathf.Abs(kf - 1f) < .01f) kf = 1f; Bodies[hull.Pointer] = new Body { Hull = hull, Old = mr, New = sm, Bones = bones, C = c, Kind = kind, K = kf, Sized = new bool[c.Parts] }; Plugin.L.LogInfo($"titanwalk: {kind} has legs now (scale {hull.lossyScale.x:0.00}, one cycle = {c.Stride * hull.lossyScale.z:0.0} m)");
        }
        static readonly List<IntPtr> _gone = new List<IntPtr>();
        internal static void Frame()
        {
            if (Bodies.Count == 0) return; float dt = Time.deltaTime, now = Time.realtimeSinceStartup;
            foreach (var kv in Bodies)
            {
                var b = kv.Value; if (b.Hull == null || b.New == null) { _gone.Add(kv.Key); continue; } bool on = b.Old.enabled; if (b.New.enabled != on) b.New.enabled = on; if (now > b.NextMat) { b.NextMat = now + .5f; var ms = b.Old.sharedMaterials; int sum = ms.Length; for (int i = 0; i < ms.Length; i++) sum = sum * 31 + (ms[i] == null ? 0 : ms[i].GetInstanceID()); if (sum != b.MatSum) { b.MatSum = sum; b.New.sharedMaterials = ms; } } if (dt <= 0f) continue;
                var p = b.Hull.position; var fw = b.Hull.forward; float yaw = Mathf.Atan2(fw.x, fw.z) * Mathf.Rad2Deg; if (b.First) { b.First = false; b.Last = p; b.LastYaw = yaw; Pose(b); continue; }
                var m = p - b.Last; m.y = 0f; float turn = Mathf.Abs(Mathf.DeltaAngle(b.LastYaw, yaw)) * Mathf.Deg2Rad; b.Last = p; b.LastYaw = yaw; float way = m.magnitude; if (way > 60f * Mathf.Max(dt, .02f) + 5f) continue;   // put somewhere else, not walked
                float sc = Mathf.Max(.01f, Mathf.Abs(b.Hull.lossyScale.z)), dir = Vector3.Dot(m, fw) < -way * .3f ? -1f : 1f, step = way + (way < .02f ? turn * 6f * sc : 0f); b.Speed = Mathf.Lerp(b.Speed, step / dt, 1f - Mathf.Exp(-6f * dt));
                b.Phase = Mathf.Repeat(b.Phase + dir * step / (b.C.Stride * b.K * sc), 1f); float want = Mathf.Clamp01((b.Speed - .4f) / 2f); b.Mix = Mathf.MoveTowards(b.Mix, want, dt / .7f); Pose(b);
                if (Plugin.Talk && now > b.NextTalk) { b.NextTalk = now + 1f; Plugin.L.LogInfo($"titanwalk: {b.Kind} at {p.x:0.0} {p.z:0.0} speed {b.Speed:0.0} m/s phase {b.Phase:0.00} mix {b.Mix:0.00}"); }
            }
            foreach (var g in _gone) Bodies.Remove(g); _gone.Clear();
        }
        /// all maths here in plain C#: Unity's own Lerp / Slerp are calls into the game (a boxed result each), 94 to 213 parts x 6 of them a frame
        static void Pose(Body b)
        {
            var c = b.C; float f = b.Phase * c.Frames; int a = (int)f; float u = f - a; a %= c.Frames; int e = (a + 1) % c.Frames; float w = b.Mix * b.Mix * (3f - 2f * b.Mix); int A = a * c.Parts, E = e * c.Parts; if (w <= 0f && b.Rest) return; b.Rest = w <= 0f; float k = b.K;
            for (int i = 0; i < c.Parts; i++)
            {
                var t = b.Bones[i]; Vector3 T, S; Quaternion Q;
                if (b.Rest) { T.x = T.y = T.z = 0f; S.x = S.y = S.z = 1f; Q.x = Q.y = Q.z = 0f; Q.w = 1f; }
                else
                {
                    Vector3 t0 = c.T[A + i], t1 = c.T[E + i], s0 = c.S[A + i], s1 = c.S[E + i]; Quaternion q0 = c.Q[A + i], q1 = c.Q[E + i];
                    T.x = (t0.x + (t1.x - t0.x) * u) * w * k; T.y = (t0.y + (t1.y - t0.y) * u) * w * k; T.z = (t0.z + (t1.z - t0.z) * u) * w * k; S.x = 1f + (s0.x + (s1.x - s0.x) * u - 1f) * w; S.y = 1f + (s0.y + (s1.y - s0.y) * u - 1f) * w; S.z = 1f + (s0.z + (s1.z - s0.z) * u - 1f) * w;
                    float d = q0.x * q1.x + q0.y * q1.y + q0.z * q1.z + q0.w * q1.w < 0f ? -1f : 1f; float x = q0.x + (q1.x * d - q0.x) * u, y = q0.y + (q1.y * d - q0.y) * u, z = q0.z + (q1.z * d - q0.z) * u, v = q0.w + (q1.w * d - q0.w) * u; if (v < 0f) { x = -x; y = -y; z = -z; v = -v; } x *= w; y *= w; z *= w; v = 1f + (v - 1f) * w; float n = 1f / (float)Math.Sqrt(x * x + y * y + z * z + v * v); Q.x = x * n; Q.y = y * n; Q.z = z * n; Q.w = v * n;
                }
                t.SetLocalPositionAndRotation(T, Q); bool one = Math.Abs(S.x - 1f) < .002f && Math.Abs(S.y - 1f) < .002f && Math.Abs(S.z - 1f) < .002f; if (!one || b.Sized[i]) { t.localScale = S; b.Sized[i] = !one; }
            }
        }
    }
}
