// AIA_MapTool: the unattended check. Unity.exe -batchmode -projectPath <project> -executeMethod AIAMapTool.Batch.RunAll
// Loads both maps, runs the checks, saves captures, proves the sidecar round trip and that the source files did not change.
// Writes only into <project>\Reports and maps\<map>_layout.json. Exit code 0 = every test passed.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AIAMapTool
{
    public static class Batch
    {
        public static readonly string[] Stems = { "8p_ultimate_apocalypse", "ZZZ_Testing_Range_8p" };
        static string Reports { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Reports")); } }

        public static bool SameLayout(MapLayout a, MapLayout b, out string why)
        {
            string ta = LayoutIO.ToSidecarJson(a), tb = LayoutIO.ToSidecarJson(b);
            if (ta == tb) { why = "identical (" + ta.Length + " characters)"; return true; }
            int i = 0; while (i < ta.Length && i < tb.Length && ta[i] == tb[i]) i++;
            why = "first difference at character " + i + ": '" + ta.Substring(i, Math.Min(40, ta.Length - i)) + "' vs '" + tb.Substring(i, Math.Min(40, tb.Length - i)) + "'";
            return false;
        }

        static bool Near(Color32 a, Color32 b) { return Math.Abs(a.r - b.r) < 6 && Math.Abs(a.g - b.g) < 6 && Math.Abs(a.b - b.b) < 6; }

        public static void RunAll()
        {
            int fails = 0; var all = new StringBuilder();
            try
            {
                Directory.CreateDirectory(Reports);
                foreach (var stem in Stems)
                {
                    var log = new StringBuilder();
                    Action<bool, string, string> T = (ok, n, d) => { log.AppendLine((ok ? "PASS" : "FAIL") + " | " + n + " | " + d); if (!ok) fails++; };
                    string mapJson = Path.Combine(LayoutIO.MapsDir, stem + ".json"), blk = Path.Combine(LayoutIO.MapsDir, stem + "_blockers.json");
                    log.AppendLine("=== " + stem + " | " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " | Unity " + Application.unityVersion);
                    string sha1 = LayoutIO.Sha256(mapJson), sha2 = LayoutIO.Sha256(blk);
                    log.AppendLine("source " + mapJson + " sha256 " + sha1); log.AppendLine("source " + blk + " sha256 " + sha2);

                    var L = LayoutIO.FromSources(mapJson, blk);
                    log.AppendLine("loaded: '" + L.mapName + "', playable " + L.playableW + " x " + L.playableH + " m, outline " + L.outline.pts.Count + " vertices, holes " + L.holes.Count +
                                   ", rects_all_blocked " + L.blockedAll.Count + ", rects_edge_band_6m " + L.edgeBand.Count + ", markers " + L.markers.Count);

                    // ---- 1 checks on the loaded layout
                    log.AppendLine("--- checks");
                    foreach (var f in Validation.Run(L)) { log.AppendLine(f.ToString()); if (f.level == "FAIL") fails++; }

                    // ---- 2 captures (the same texture the editor window shows)
                    log.AppendLine("--- captures");
                    var whole = PlanView.Whole(L);
                    string png = Path.Combine(Reports, stem + "_plan.png"); PlanRenderer.SavePng(L, whole, png); log.AppendLine("wrote " + png + " (" + whole.w + " px, " + whole.pxPerM.ToString("0.###", CultureInfo.InvariantCulture) + " px per metre, north up, east right)");
                    var band = PlanView.Whole(L); band.edgeBand = true; band.blockedAll = false;
                    png = Path.Combine(Reports, stem + "_plan_edgeband.png"); PlanRenderer.SavePng(L, band, png); log.AppendLine("wrote " + png + " (edge band shown, all-blocked rectangles hidden)");
                    Marker s1 = null; foreach (var m in L.markers) if (m.kind == "start_position" && m.number == 1) s1 = m;
                    if (s1 != null)
                    {
                        var z = PlanView.Around(s1.x, s1.z, 220);
                        png = Path.Combine(Reports, stem + "_zoom_start1.png"); PlanRenderer.SavePng(L, z, png); log.AppendLine("wrote " + png + " (220 m around start 1 at " + s1.x + ", " + s1.z + ")");
                        // orientation test on real pixels: start 1's disc must be where east = right and north = up put it, and not at the mirrored spots
                        var px = PlanRenderer.Draw(L, whole); Color32 want = PlanRenderer.StartColors[0];
                        Func<double, double, Color32> At = (x, zz) => { int ix = (int)Math.Round(whole.Px(x)) + 6, iy = (int)Math.Round(whole.Py(zz)) + 5; return px[Mathf.Clamp(iy, 0, whole.h - 1) * whole.w + Mathf.Clamp(ix, 0, whole.w - 1)]; };
                        T(Near(At(s1.x, s1.z), want), "capture: start 1 drawn at its own coordinates", "pixel colour at (" + s1.x + ", " + s1.z + ") is start 1's");
                        bool asym = Math.Abs(s1.x) > 4 && Math.Abs(s1.z) > 4;
                        T(!Near(At(-s1.x, s1.z), want) || !asym, "capture: not mirrored east-west", "no start-1 disc at (" + (-s1.x) + ", " + s1.z + ")");
                        T(!Near(At(s1.x, -s1.z), want) || !asym, "capture: not flipped north-south", "no start-1 disc at (" + s1.x + ", " + (-s1.z) + ")");
                        T(whole.Px(L.playableW / 2) > whole.Px(-L.playableW / 2) && whole.Py(L.playableH / 2) > whole.Py(-L.playableH / 2), "capture axes", "east is to the right, north is up (texture row 0 = south; the PNG is written bottom row last)");
                    }

                    // ---- 3 sidecar round trip, unchanged
                    log.AppendLine("--- sidecar round trip");
                    string tmp = Path.Combine(Reports, "tmp_" + System.Guid.NewGuid().ToString("N") + "_roundtrip.json");
                    LayoutIO.SaveSidecar(L, tmp); var L2 = LayoutIO.LoadSidecar(tmp); string why;
                    T(SameLayout(L, L2, out why), "unchanged layout survives save + reload", why);
                    string t1 = File.ReadAllText(tmp); LayoutIO.SaveSidecar(L2, tmp); T(t1 == File.ReadAllText(tmp), "second save is byte-identical", t1.Length + " characters");
                    var f2 = Validation.Run(L2); int f2fail = 0; foreach (var f in f2) if (f.level == "FAIL") f2fail++;
                    var f1 = Validation.Run(L); int f1fail = 0; foreach (var f in f1) if (f.level == "FAIL") f1fail++;
                    T(f2fail == f1fail && f2.Count == f1.Count, "reloaded layout gives the same check results", f1.Count + " findings, " + f1fail + " failing, both times");

                    // ---- 4 round trip with one edited marker, one moved outline vertex, one added and one deleted blocker
                    var E = LayoutIO.LoadSidecar(tmp); int mi = 0; for (int i = 0; i < E.markers.Count; i++) if (E.markers[i].kind == "start_position" && E.markers[i].number == 1) mi = i;
                    double ox = E.markers[mi].x, oz = E.markers[mi].z; E.markers[mi].x = ox + 10; E.markers[mi].z = oz + 6;
                    var v0 = E.outline.pts[0]; E.outline.pts[0] = new P2(v0.x + 2, v0.z - 2);
                    int nb = E.blockedAll.Count; var second = nb > 1 ? E.blockedAll[1] : null; E.blockedAll.Add(new RectM(-10, -10, 10, 10)); E.blockedAll.RemoveAt(0);
                    E.markers.Add(new Marker { kind = "strategic_point", id = -1, number = 999, x = 2, z = 4, y = 0, blueprint = "added_in_test" });
                    string tmpE = Path.Combine(Reports, "tmp_" + System.Guid.NewGuid().ToString("N") + "_edited.json"); LayoutIO.SaveSidecar(E, tmpE); var E2 = LayoutIO.LoadSidecar(tmpE);
                    T(SameLayout(E, E2, out why), "edited layout survives save + reload", why);
                    T(E2.markers[mi].x == ox + 10 && E2.markers[mi].z == oz + 6, "moved marker read back exactly", "start 1 at (" + E2.markers[mi].x + ", " + E2.markers[mi].z + "), was (" + ox + ", " + oz + ")");
                    T(E2.outline.pts[0].x == v0.x + 2 && E2.outline.pts[0].z == v0.z - 2, "moved outline vertex read back exactly", "vertex 0 at (" + E2.outline.pts[0].x + ", " + E2.outline.pts[0].z + ")");
                    var last = E2.blockedAll[E2.blockedAll.Count - 1]; var first = E2.blockedAll[0];
                    T(E2.blockedAll.Count == nb && last.x0 == -10 && last.z0 == -10 && last.x1 == 10 && last.z1 == 10 &&
                      (second == null || (first.x0 == second.x0 && first.z0 == second.z0 && first.x1 == second.x1 && first.z1 == second.z1)),
                      "added and deleted blocker read back", "count " + E2.blockedAll.Count + " (one added at the end, the first one deleted, the former second now first)");
                    T(E2.markers.Count == L.markers.Count + 1 && E2.markers[E2.markers.Count - 1].number == 999, "added marker read back", "markers " + E2.markers.Count);
                    T(!SameLayout(L, E2, out why), "the edit is really different from the original", why);
                    int moved = 0; foreach (var f in Validation.Run(E2)) if (f.level == "FAIL") moved++;
                    log.AppendLine("INFO | checks on the edited layout | " + moved + " failing (expected: the test edit breaks counts and may leave the grid)");
                    File.Delete(tmp); File.Delete(tmpE);

                    // ---- 5 the neutral sidecar for this map, and the sources untouched
                    string side = LayoutIO.SidecarPath(stem); LayoutIO.SaveSidecar(L, side);
                    T(SameLayout(L, LayoutIO.LoadSidecar(side), out why), "neutral sidecar written and read back", side);
                    T(LayoutIO.Sha256(mapJson) == sha1 && LayoutIO.Sha256(blk) == sha2, "source files unchanged", "sha256 equal before and after");
                    log.AppendLine("sidecar " + side + " sha256 " + LayoutIO.Sha256(side));
                    File.WriteAllText(Path.Combine(Reports, "report_" + stem + ".txt"), log.ToString(), new UTF8Encoding(false));
                    all.Append(log).AppendLine();
                }
            }
            catch (Exception e) { fails++; all.AppendLine("EXCEPTION " + e); }
            all.AppendLine(fails == 0 ? "RESULT: ALL PASS" : "RESULT: " + fails + " FAILED");
            File.WriteAllText(Path.Combine(Reports, "report_all.txt"), all.ToString(), new UTF8Encoding(false));
            Debug.Log("AIAMapTool batch: " + (fails == 0 ? "ALL PASS" : fails + " FAILED"));
            if (Application.isBatchMode) EditorApplication.Exit(fails == 0 ? 0 : 3);
        }
    }
}
