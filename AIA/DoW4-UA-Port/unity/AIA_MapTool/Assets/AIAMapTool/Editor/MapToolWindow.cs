// AIA_MapTool: the editor window. Menu AIA > Map Layout Tool.
// Left: load / save, layers, tools, the selected item, the checks. Right: the plan view (north up, east right, metres).
// Mouse: left click selects, left drag moves, wheel zooms, right or middle drag pans. Ctrl+Z / Ctrl+Y undo and redo.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace AIAMapTool
{
    public class MapToolWindow : EditorWindow
    {
        enum Tool { Select, AddMarker, AddBlocker }
        enum Sel { None, Marker, Vertex, Rect }

        MapLayout L; PlanView view; Texture2D tex; bool dirty = true;
        string[] stems = new string[0]; int stemIx; string status = "Pick a map and press Load.";
        Tool tool = Tool.Select; int addKind = 1; bool snap = true, editOutline, editBlockers, editEdgeBand;
        Sel sel = Sel.None; int selIx = -1; bool dragging; Vector2 dragStartW; RectM newRect;
        List<Finding> findings = new List<Finding>(); Vector2 scrollLeft, scrollFind;
        const int Tex = 1024;

        [MenuItem("AIA/Map Layout Tool")]
        public static void Open() { var w = GetWindow<MapToolWindow>("AIA Map Layout"); w.minSize = new Vector2(980, 640); }

        void OnEnable() { Undo.undoRedoPerformed += OnUndo; RefreshStems(); }
        void OnDisable() { Undo.undoRedoPerformed -= OnUndo; if (tex != null) DestroyImmediate(tex); }
        void OnUndo() { dirty = true; if (L != null) findings = Validation.Run(L); Repaint(); }

        void RefreshStems()
        {
            var l = new List<string>();
            if (Directory.Exists(LayoutIO.MapsDir))
                foreach (var f in Directory.GetFiles(LayoutIO.MapsDir, "*_blockers.json")) { string s = Path.GetFileName(f); s = s.Substring(0, s.Length - "_blockers.json".Length); if (File.Exists(Path.Combine(LayoutIO.MapsDir, s + ".json"))) l.Add(s); }
            stems = l.ToArray(); stemIx = Mathf.Clamp(stemIx, 0, Math.Max(0, stems.Length - 1));
        }

        void SetLayout(MapLayout n, string msg)
        {
            L = n; view = PlanView.Whole(L, Tex); sel = Sel.None; selIx = -1; dirty = true; findings = Validation.Run(L); status = msg;
            int fail = 0; foreach (var f in findings) if (f.level == "FAIL") fail++; status += "  Checks: " + (findings.Count - fail) + " of " + findings.Count + " lines without a failure.";
        }

        static string F(double d) { return d.ToString("0.###", CultureInfo.InvariantCulture); }
        /// <summary>Loads a map from its two source files (used by the unattended window capture).</summary>
        public void LoadStem(string stem)
        {
            RefreshStems(); stemIx = Math.Max(0, Array.IndexOf(stems, stem));
            SetLayout(LayoutIO.FromSources(Path.Combine(LayoutIO.MapsDir, stem + ".json"), Path.Combine(LayoutIO.MapsDir, stem + "_blockers.json")), "Loaded the two source files (read only).");
            Repaint();
        }
        double Snap(double v) { return snap && L != null ? Math.Round(v / L.cellM) * L.cellM : Math.Round(v * 100) / 100; }

        void OnGUI()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.Width(330)); scrollLeft = EditorGUILayout.BeginScrollView(scrollLeft); LeftPanel(); EditorGUILayout.EndScrollView(); EditorGUILayout.EndVertical();
            Rect area = GUILayoutUtility.GetRect(100, 4000, 100, 4000, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            EditorGUILayout.EndHorizontal();
            float side = Mathf.Min(area.width, area.height); var r = new Rect(area.x + (area.width - side) / 2, area.y + (area.height - side) / 2, side, side);
            EditorGUI.DrawRect(area, new Color(0.06f, 0.07f, 0.09f));
            if (L == null) { GUI.Label(new Rect(area.x + 20, area.y + 20, 500, 40), "No map loaded."); return; }
            if (Event.current.type == EventType.Repaint && (dirty || tex == null))
            {
                view.w = view.h = Tex; view.selMarker = sel == Sel.Marker ? selIx : -1; view.selVertex = sel == Sel.Vertex ? selIx : -1; view.selRect = sel == Sel.Rect ? selIx : -1; view.selRectIsEdge = editEdgeBand;
                tex = PlanRenderer.ToTexture(L, view, tex); dirty = false;
            }
            if (tex != null) GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, false);
            if (newRect != null) { var a = ToGui(r, newRect.x0, newRect.z0); var b = ToGui(r, newRect.x1, newRect.z1); Handles.DrawSolidRectangleWithOutline(Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y)), new Color(1, 0.3f, 0.25f, 0.3f), Color.white); }
            Mouse(r);
        }

        Vector2 ToGui(Rect r, double x, double z) { return new Vector2(r.x + (float)(view.Px(x) / view.w) * r.width, r.y + (1f - (float)(view.Py(z) / view.h)) * r.height); }
        Vector2 ToWorld(Rect r, Vector2 m) { double px = (m.x - r.x) / r.width * view.w, py = (1.0 - (m.y - r.y) / r.height) * view.h; return new Vector2((float)view.Wx(px), (float)view.Wz(py)); }

        void LeftPanel()
        {
            GUILayout.Label("Map", EditorStyles.boldLabel);
            if (stems.Length == 0) EditorGUILayout.HelpBox("No map found in " + LayoutIO.MapsDir, MessageType.Warning);
            else stemIx = EditorGUILayout.Popup("Map", stemIx, stems);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Load sources") && stems.Length > 0)
            {
                try { SetLayout(LayoutIO.FromSources(Path.Combine(LayoutIO.MapsDir, stems[stemIx] + ".json"), Path.Combine(LayoutIO.MapsDir, stems[stemIx] + "_blockers.json")), "Loaded the two source files (read only)."); }
                catch (Exception e) { status = "Load failed: " + e.Message; }
            }
            if (GUILayout.Button("Load sidecar") && stems.Length > 0)
            {
                string p = LayoutIO.SidecarPath(stems[stemIx]);
                try { if (File.Exists(p)) SetLayout(LayoutIO.LoadSidecar(p), "Loaded " + Path.GetFileName(p) + "."); else status = "No sidecar yet: " + p; }
                catch (Exception e) { status = "Load failed: " + e.Message; }
            }
            EditorGUILayout.EndHorizontal();
            using (new EditorGUI.DisabledScope(L == null))
            {
                if (GUILayout.Button("Save sidecar (maps\\<map>_layout.json)") && L != null)
                {
                    string p = LayoutIO.SidecarPath(L.stem);
                    try { LayoutIO.SaveSidecar(L, p); string why; bool ok = Batch.SameLayout(L, LayoutIO.LoadSidecar(p), out why); status = (ok ? "Saved and read back identical: " : "SAVED BUT READ-BACK DIFFERS: ") + p; }
                    catch (Exception e) { status = "Save failed: " + e.Message; }
                }
            }
            EditorGUILayout.HelpBox(status, MessageType.None);
            if (L == null) return;

            GUILayout.Space(4); GUILayout.Label("Layers", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            view.blockedAll = EditorGUILayout.ToggleLeft("Blocked rectangles (rects_all_blocked, " + L.blockedAll.Count + ")", view.blockedAll);
            view.edgeBand = EditorGUILayout.ToggleLeft("Edge band (rects_edge_band_6m, " + L.edgeBand.Count + ")", view.edgeBand);
            view.holes = EditorGUILayout.ToggleLeft("Holes (" + L.holes.Count + ")", view.holes);
            view.markers = EditorGUILayout.ToggleLeft("Markers (" + L.markers.Count + ")", view.markers);
            view.grid = EditorGUILayout.ToggleLeft("Grid, axes and scale bar", view.grid);
            if (EditorGUI.EndChangeCheck()) dirty = true;
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Whole map")) { var keep = view; view = PlanView.Whole(L, Tex); view.blockedAll = keep.blockedAll; view.edgeBand = keep.edgeBand; view.holes = keep.holes; view.markers = keep.markers; view.grid = keep.grid; dirty = true; }
            GUILayout.Label(F(1.0 / view.pxPerM * Tex) + " m across", GUILayout.Width(120));
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.HelpBox("Legend: numbered disc = start position, blue square = strategic point, orange diamond = critical location, purple triangle = relic, grey ring = slag deposit. " +
                                    "Green = walkable (inside the outline), dark red = hole, red tint = blocked rectangle, yellow = edge band.", MessageType.None);

            GUILayout.Space(4); GUILayout.Label("Edit", EditorStyles.boldLabel);
            tool = (Tool)GUILayout.Toolbar((int)tool, new[] { "Select / move", "Add marker", "Add blocker" });
            if (tool == Tool.AddMarker) addKind = EditorGUILayout.Popup("Kind", addKind, MapLayout.Kinds);
            snap = EditorGUILayout.ToggleLeft("Snap to the " + F(L.cellM) + " m grid", snap);
            editOutline = EditorGUILayout.ToggleLeft("Outline vertices can be picked", editOutline);
            editBlockers = EditorGUILayout.ToggleLeft("Blocked rectangles can be picked", editBlockers);
            using (new EditorGUI.DisabledScope(!editBlockers)) editEdgeBand = EditorGUILayout.ToggleLeft("...pick from the edge band list instead", editEdgeBand);

            GUILayout.Space(4); GUILayout.Label("Selected", EditorStyles.boldLabel);
            if (sel == Sel.Marker && selIx >= 0 && selIx < L.markers.Count)
            {
                var m = L.markers[selIx]; GUILayout.Label(m.kind + " #" + m.number + (m.ownerPlayer >= 0 ? "  (player " + m.ownerPlayer + ")" : ""));
                EditorGUI.BeginChangeCheck(); double x = EditorGUILayout.DoubleField("x east (m)", m.x), z = EditorGUILayout.DoubleField("z north (m)", m.z); int num = EditorGUILayout.IntField("number", m.number);
                if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(L, "Edit marker"); m.x = x; m.z = z; m.number = num; Changed(); }
            }
            else if (sel == Sel.Vertex && selIx >= 0 && selIx < L.outline.pts.Count)
            {
                var p = L.outline.pts[selIx]; GUILayout.Label("outline vertex " + selIx + " of " + L.outline.pts.Count);
                EditorGUI.BeginChangeCheck(); double x = EditorGUILayout.DoubleField("x east (m)", p.x), z = EditorGUILayout.DoubleField("z north (m)", p.z);
                if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(L, "Edit outline vertex"); L.outline.pts[selIx] = new P2(x, z); Changed(); }
            }
            else if (sel == Sel.Rect && selIx >= 0 && selIx < RectList().Count)
            {
                var q = RectList()[selIx]; GUILayout.Label((editEdgeBand ? "edge band" : "blocked") + " rectangle " + selIx + ": " + F(q.x1 - q.x0) + " x " + F(q.z1 - q.z0) + " m");
                EditorGUI.BeginChangeCheck(); double x0 = EditorGUILayout.DoubleField("west x0", q.x0), z0 = EditorGUILayout.DoubleField("south z0", q.z0), x1 = EditorGUILayout.DoubleField("east x1", q.x1), z1 = EditorGUILayout.DoubleField("north z1", q.z1);
                if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(L, "Edit rectangle"); q.x0 = x0; q.z0 = z0; q.x1 = x1; q.z1 = z1; Changed(); }
            }
            else GUILayout.Label("nothing");
            using (new EditorGUI.DisabledScope(sel == Sel.None)) if (GUILayout.Button("Delete selected")) DeleteSelected();

            GUILayout.Space(4); GUILayout.Label("Checks", EditorStyles.boldLabel);
            if (GUILayout.Button("Run checks again")) findings = Validation.Run(L);
            scrollFind = EditorGUILayout.BeginScrollView(scrollFind, GUILayout.MinHeight(220));
            foreach (var f in findings)
            {
                var c = GUI.color; GUI.color = f.level == "FAIL" ? new Color(1f, 0.55f, 0.5f) : f.level == "PASS" ? new Color(0.65f, 1f, 0.65f) : Color.white;
                EditorGUILayout.LabelField(f.level + "  " + f.name, EditorStyles.boldLabel); GUI.color = c;
                EditorGUILayout.LabelField(f.detail, EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndScrollView();
        }

        List<RectM> RectList() { return editEdgeBand ? L.edgeBand : L.blockedAll; }
        void Changed() { EditorUtility.SetDirty(L); dirty = true; findings = Validation.Run(L); Repaint(); }

        void DeleteSelected()
        {
            if (L == null || sel == Sel.None) return;
            Undo.RecordObject(L, "Delete");
            if (sel == Sel.Marker && selIx < L.markers.Count) L.markers.RemoveAt(selIx);
            else if (sel == Sel.Rect && selIx < RectList().Count) RectList().RemoveAt(selIx);
            else if (sel == Sel.Vertex && L.outline.pts.Count > 3 && selIx < L.outline.pts.Count) L.outline.pts.RemoveAt(selIx);
            sel = Sel.None; selIx = -1; Changed();
        }

        void Pick(Rect r, Vector2 mouse)
        {
            sel = Sel.None; selIx = -1; float best = 14f;
            if (view.markers) for (int i = 0; i < L.markers.Count; i++) { float d = Vector2.Distance(ToGui(r, L.markers[i].x, L.markers[i].z), mouse); if (d < best) { best = d; sel = Sel.Marker; selIx = i; } }
            if (sel == Sel.None && editOutline) { best = 10f; for (int i = 0; i < L.outline.pts.Count; i++) { float d = Vector2.Distance(ToGui(r, L.outline.pts[i].x, L.outline.pts[i].z), mouse); if (d < best) { best = d; sel = Sel.Vertex; selIx = i; } } }
            if (sel == Sel.None && editBlockers)
            {
                var w = ToWorld(r, mouse); double area = double.MaxValue; var list = RectList();
                for (int i = 0; i < list.Count; i++) if (Geo.InRect(list[i], w.x, w.y)) { double a = (list[i].x1 - list[i].x0) * (list[i].z1 - list[i].z0); if (a < area) { area = a; sel = Sel.Rect; selIx = i; } }
            }
            dirty = true;
        }

        void Mouse(Rect r)
        {
            var e = Event.current; if (!r.Contains(e.mousePosition) && e.type != EventType.MouseUp && e.type != EventType.MouseDrag) return;
            var w = ToWorld(r, e.mousePosition);
            if (e.type == EventType.ScrollWheel)
            {
                double f = e.delta.y > 0 ? 1.0 / 1.2 : 1.2; double span = view.w / view.pxPerM / f; span = Math.Max(20, Math.Min(span, Math.Max(L.playableW, L.playableH) * 1.4));
                double fx = (w.x - view.minX) * view.pxPerM / view.w, fz = (w.y - view.minZ) * view.pxPerM / view.h;
                view.pxPerM = view.w / span; view.minX = w.x - fx * span; view.minZ = w.y - fz * span; dirty = true; e.Use(); Repaint(); return;
            }
            if (e.type == EventType.MouseDrag && (e.button == 1 || e.button == 2))
            { view.minX -= e.delta.x / r.width * view.w / view.pxPerM; view.minZ += e.delta.y / r.height * view.h / view.pxPerM; dirty = true; e.Use(); Repaint(); return; }
            if (e.button != 0) return;
            if (e.type == EventType.MouseDown)
            {
                if (tool == Tool.AddMarker)
                {
                    Undo.RecordObject(L, "Add marker"); string k = MapLayout.Kinds[addKind]; int n = 0; foreach (var m in L.markers) if (m.kind == k) n = Math.Max(n, m.number);
                    L.markers.Add(new Marker { kind = k, id = -1, number = n + 1, x = Snap(w.x), z = Snap(w.y), blueprint = "added_in_map_tool" }); sel = Sel.Marker; selIx = L.markers.Count - 1; Changed();
                }
                else if (tool == Tool.AddBlocker) { newRect = new RectM(Snap(w.x), Snap(w.y), Snap(w.x), Snap(w.y)); dragStartW = w; }
                else { Pick(r, e.mousePosition); if (sel != Sel.None) { Undo.RecordObject(L, "Move"); dragging = true; dragStartW = w; } }
                e.Use(); Repaint();
            }
            else if (e.type == EventType.MouseDrag)
            {
                if (newRect != null) { newRect.x1 = Snap(w.x); newRect.z1 = Snap(w.y); }
                else if (dragging && sel == Sel.Marker) { Undo.RecordObject(L, "Move"); L.markers[selIx].x = Snap(w.x); L.markers[selIx].z = Snap(w.y); dirty = true; }
                else if (dragging && sel == Sel.Vertex) { Undo.RecordObject(L, "Move"); L.outline.pts[selIx] = new P2(Snap(w.x), Snap(w.y)); dirty = true; }
                else if (dragging && sel == Sel.Rect)
                {
                    var q = RectList()[selIx]; double dx = Snap(w.x - dragStartW.x), dz = Snap(w.y - dragStartW.y);
                    if (dx != 0 || dz != 0) { Undo.RecordObject(L, "Move"); q.x0 += dx; q.x1 += dx; q.z0 += dz; q.z1 += dz; dragStartW = new Vector2((float)(dragStartW.x + dx), (float)(dragStartW.y + dz)); dirty = true; }
                }
                e.Use(); Repaint();
            }
            else if (e.type == EventType.MouseUp)
            {
                if (newRect != null)
                {
                    var q = new RectM(Math.Min(newRect.x0, newRect.x1), Math.Min(newRect.z0, newRect.z1), Math.Max(newRect.x0, newRect.x1), Math.Max(newRect.z0, newRect.z1)); newRect = null;
                    if (q.x1 > q.x0 && q.z1 > q.z0) { Undo.RecordObject(L, "Add blocker"); RectList().Add(q); sel = Sel.Rect; selIx = RectList().Count - 1; editBlockers = true; Changed(); }
                }
                else if (dragging) { dragging = false; Changed(); }
                e.Use(); Repaint();
            }
        }
    }
}
