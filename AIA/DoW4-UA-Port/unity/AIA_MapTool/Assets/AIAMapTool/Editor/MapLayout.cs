// AIA_MapTool: the layout model (all coordinates in metres, x = east, z = north, origin at the map centre)
// and its reading / writing. Source files are only ever read.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace AIAMapTool
{
    [Serializable] public struct P2 { public double x, z; public P2(double x, double z) { this.x = x; this.z = z; } }
    [Serializable] public class Poly { public List<P2> pts = new List<P2>(); }
    [Serializable] public class RectM { public double x0, z0, x1, z1; public RectM() { } public RectM(double a, double b, double c, double d) { x0 = a; z0 = b; x1 = c; z1 = d; } }
    [Serializable] public class Marker { public string kind = ""; public int id; public int number; public double x, z, y; public double yawDeg; public int ownerPlayer = -1; public string blueprint = ""; }
    [Serializable] public class SourceRef { public string role = "", path = "", sha256 = ""; }
    [Serializable] public class CountRef { public string kind = ""; public int expected; }

    public class MapLayout : ScriptableObject
    {
        public const string Format = "aia-map-layout/1";
        public static readonly string[] Kinds = { "start_position", "strategic_point", "critical_location", "relic", "slag_deposit" };
        public static readonly string[] KindKeys = { "start_positions", "strategic_points", "critical_locations", "relics", "slag_deposits" };

        public string mapName = "", stem = "", frame = "";
        public double cellM = 2.0, playableW, playableH;
        public double vdatW = -1, vdatH = -1, pathCellM = -1;   // cross-check values from the source, -1 = not present
        public string axisX = "", axisZ = "", originText = "";
        public List<SourceRef> sources = new List<SourceRef>();
        public List<CountRef> expectedCounts = new List<CountRef>();
        public Poly outline = new Poly();
        public List<Poly> holes = new List<Poly>();
        public List<RectM> blockedAll = new List<RectM>();
        public List<RectM> edgeBand = new List<RectM>();
        public List<Marker> markers = new List<Marker>();

        public int Count(string kind) { int n = 0; foreach (var m in markers) if (m.kind == kind) n++; return n; }
    }

    public static class LayoutIO
    {
        /// <summary>The project folder that holds maps\, tools\ and unity\ (three levels above Assets).</summary>
        public static string PortRoot { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..")); } }
        public static string MapsDir { get { return Path.Combine(PortRoot, "maps"); } }

        public static string Sha256(string path)
        {
            using (var sha = SHA256.Create()) using (var fs = File.OpenRead(path))
            { var sb = new StringBuilder(); foreach (byte b in sha.ComputeHash(fs)) sb.Append(b.ToString("x2")); return sb.ToString(); }
        }

        static Poly ReadPoly(object arr)
        {
            var p = new Poly();
            foreach (var pt in MiniJson.Arr(arr)) { var a = MiniJson.Arr(pt); p.pts.Add(new P2(MiniJson.Num(a[0]), MiniJson.Num(a[1]))); }
            return p;
        }
        static List<RectM> ReadRects(object arr)
        {
            var l = new List<RectM>();
            if (arr == null) return l;
            foreach (var r in MiniJson.Arr(arr)) { var a = MiniJson.Arr(r); l.Add(new RectM(MiniJson.Num(a[0]), MiniJson.Num(a[1]), MiniJson.Num(a[2]), MiniJson.Num(a[3]))); }
            return l;
        }

        /// <summary>Builds a layout from the two files sgb_map.py wrote. Reads only.</summary>
        public static MapLayout FromSources(string mapJson, string blockersJson)
        {
            var L = ScriptableObject.CreateInstance<MapLayout>(); L.hideFlags = HideFlags.DontSave;
            var j = MiniJson.Obj(MiniJson.Parse(File.ReadAllText(mapJson, Encoding.UTF8)));
            var b = MiniJson.Obj(MiniJson.Parse(File.ReadAllText(blockersJson, Encoding.UTF8)));
            L.stem = Path.GetFileNameWithoutExtension(mapJson);
            L.mapName = MiniJson.GetStr(j, "name");
            L.frame = MiniJson.GetStr(b, "frame");
            L.cellM = MiniJson.GetNum(b, "cell_m", 2.0);
            var size = MiniJson.Obj(MiniJson.Get(j, "size"));
            var pm = MiniJson.Arr(MiniJson.Get(size, "playable_m"));
            L.playableW = MiniJson.Num(pm[0]); L.playableH = MiniJson.Num(pm[1]);
            var vd = MiniJson.Get(size, "vdat_raw") as Dictionary<string, object>;
            if (vd != null) { double cell = MiniJson.GetNum(vd, "cell", 0); L.vdatW = (MiniJson.GetNum(vd, "vw", 0) - 1) * cell; L.vdatH = (MiniJson.GetNum(vd, "vh", 0) - 1) * cell; }
            var pg = MiniJson.Get(size, "pathing_grid") as Dictionary<string, object>;
            if (pg != null) L.pathCellM = MiniJson.GetNum(pg, "cell_m", -1);
            var cf = MiniJson.Get(j, "coordinate_frame") as Dictionary<string, object>;
            if (cf != null) { L.axisX = MiniJson.GetStr(cf, "x"); L.axisZ = MiniJson.GetStr(cf, "z"); L.originText = MiniJson.GetStr(cf, "origin"); }
            var counts = MiniJson.Get(j, "counts") as Dictionary<string, object>;
            var mk = MiniJson.Obj(MiniJson.Get(j, "markers"));
            for (int k = 0; k < MapLayout.Kinds.Length; k++)
            {
                if (counts != null && counts.ContainsKey(MapLayout.KindKeys[k])) L.expectedCounts.Add(new CountRef { kind = MapLayout.Kinds[k], expected = (int)MiniJson.Num(counts[MapLayout.KindKeys[k]]) });
                var arr = MiniJson.Get(mk, MapLayout.KindKeys[k]);
                if (arr == null) continue;
                foreach (var o in MiniJson.Arr(arr))
                {
                    var d = MiniJson.Obj(o);
                    L.markers.Add(new Marker
                    {
                        kind = MapLayout.Kinds[k], id = (int)MiniJson.GetNum(d, "id"), number = (int)MiniJson.GetNum(d, "number"),
                        x = MiniJson.GetNum(d, "x"), z = MiniJson.GetNum(d, "z"), y = MiniJson.GetNum(d, "y"), yawDeg = MiniJson.GetNum(d, "yaw_deg"),
                        ownerPlayer = d.ContainsKey("owner_player") ? (int)MiniJson.GetNum(d, "owner_player") : -1, blueprint = MiniJson.GetStr(d, "blueprint")
                    });
                }
            }
            L.outline = ReadPoly(MiniJson.Get(b, "playable_outline_2m"));
            var holes = MiniJson.Get(b, "hole_polygons_2m");
            if (holes != null) foreach (var h in MiniJson.Arr(holes)) L.holes.Add(ReadPoly(h));
            L.blockedAll = ReadRects(MiniJson.Get(b, "rects_all_blocked"));
            L.edgeBand = ReadRects(MiniJson.Get(b, "rects_edge_band_6m"));
            L.sources.Add(new SourceRef { role = "map", path = "maps/" + Path.GetFileName(mapJson), sha256 = Sha256(mapJson) });
            L.sources.Add(new SourceRef { role = "blockers", path = "maps/" + Path.GetFileName(blockersJson), sha256 = Sha256(blockersJson) });
            return L;
        }

        static void Pts(StringBuilder sb, Poly p)
        {
            sb.Append('[');
            for (int i = 0; i < p.pts.Count; i++) { if (i > 0) sb.Append(','); sb.Append('[').Append(MiniJson.N(p.pts[i].x)).Append(',').Append(MiniJson.N(p.pts[i].z)).Append(']'); }
            sb.Append(']');
        }
        static void Rects(StringBuilder sb, List<RectM> l)
        {
            sb.Append('[');
            for (int i = 0; i < l.Count; i++) { if (i > 0) sb.Append(','); var r = l[i]; sb.Append('[').Append(MiniJson.N(r.x0)).Append(',').Append(MiniJson.N(r.z0)).Append(',').Append(MiniJson.N(r.x1)).Append(',').Append(MiniJson.N(r.z1)).Append(']'); }
            sb.Append(']');
        }

        /// <summary>The sidecar text. Deterministic: the same layout always gives the same bytes.</summary>
        public static string ToSidecarJson(MapLayout L)
        {
            var sb = new StringBuilder();
            sb.Append("{\n \"format\": ").Append(MiniJson.Q(MapLayout.Format));
            sb.Append(",\n \"map\": ").Append(MiniJson.Q(L.mapName));
            sb.Append(",\n \"stem\": ").Append(MiniJson.Q(L.stem));
            sb.Append(",\n \"frame\": ").Append(MiniJson.Q(L.frame));
            sb.Append(",\n \"axis_x\": ").Append(MiniJson.Q(L.axisX)).Append(",\n \"axis_z\": ").Append(MiniJson.Q(L.axisZ)).Append(",\n \"origin\": ").Append(MiniJson.Q(L.originText));
            sb.Append(",\n \"cell_m\": ").Append(MiniJson.N(L.cellM));
            sb.Append(",\n \"playable_m\": [").Append(MiniJson.N(L.playableW)).Append(',').Append(MiniJson.N(L.playableH)).Append(']');
            sb.Append(",\n \"source_checks\": {\"vdat_playable_m\": [").Append(MiniJson.N(L.vdatW)).Append(',').Append(MiniJson.N(L.vdatH)).Append("], \"pathing_cell_m\": ").Append(MiniJson.N(L.pathCellM)).Append('}');
            sb.Append(",\n \"sources\": [");
            for (int i = 0; i < L.sources.Count; i++) { if (i > 0) sb.Append(", "); var s = L.sources[i]; sb.Append("{\"role\": ").Append(MiniJson.Q(s.role)).Append(", \"path\": ").Append(MiniJson.Q(s.path)).Append(", \"sha256\": ").Append(MiniJson.Q(s.sha256)).Append('}'); }
            sb.Append("],\n \"expected_counts\": {");
            for (int i = 0; i < L.expectedCounts.Count; i++) { if (i > 0) sb.Append(", "); sb.Append(MiniJson.Q(L.expectedCounts[i].kind)).Append(": ").Append(L.expectedCounts[i].expected); }
            sb.Append("},\n \"playable_outline\": "); Pts(sb, L.outline);
            sb.Append(",\n \"holes\": [");
            for (int i = 0; i < L.holes.Count; i++) { if (i > 0) sb.Append(",\n  "); Pts(sb, L.holes[i]); }
            sb.Append("],\n \"rects_all_blocked\": "); Rects(sb, L.blockedAll);
            sb.Append(",\n \"rects_edge_band_6m\": "); Rects(sb, L.edgeBand);
            sb.Append(",\n \"markers\": [");
            for (int i = 0; i < L.markers.Count; i++)
            {
                var m = L.markers[i]; sb.Append(i > 0 ? ",\n  " : "\n  ");
                sb.Append("{\"kind\": ").Append(MiniJson.Q(m.kind)).Append(", \"id\": ").Append(m.id).Append(", \"number\": ").Append(m.number)
                  .Append(", \"x\": ").Append(MiniJson.N(m.x)).Append(", \"z\": ").Append(MiniJson.N(m.z)).Append(", \"y\": ").Append(MiniJson.N(m.y))
                  .Append(", \"yaw_deg\": ").Append(MiniJson.N(m.yawDeg)).Append(", \"owner_player\": ").Append(m.ownerPlayer).Append(", \"blueprint\": ").Append(MiniJson.Q(m.blueprint)).Append('}');
            }
            sb.Append("\n ]\n}\n");
            return sb.ToString();
        }

        public static MapLayout FromSidecarJson(string text)
        {
            var j = MiniJson.Obj(MiniJson.Parse(text));
            if (MiniJson.GetStr(j, "format") != MapLayout.Format) throw new FormatException("Not an " + MapLayout.Format + " file");
            var L = ScriptableObject.CreateInstance<MapLayout>(); L.hideFlags = HideFlags.DontSave;
            L.mapName = MiniJson.GetStr(j, "map"); L.stem = MiniJson.GetStr(j, "stem"); L.frame = MiniJson.GetStr(j, "frame");
            L.axisX = MiniJson.GetStr(j, "axis_x"); L.axisZ = MiniJson.GetStr(j, "axis_z"); L.originText = MiniJson.GetStr(j, "origin");
            L.cellM = MiniJson.GetNum(j, "cell_m");
            var pm = MiniJson.Arr(MiniJson.Get(j, "playable_m")); L.playableW = MiniJson.Num(pm[0]); L.playableH = MiniJson.Num(pm[1]);
            var sc = MiniJson.Obj(MiniJson.Get(j, "source_checks")); var vp = MiniJson.Arr(MiniJson.Get(sc, "vdat_playable_m"));
            L.vdatW = MiniJson.Num(vp[0]); L.vdatH = MiniJson.Num(vp[1]); L.pathCellM = MiniJson.GetNum(sc, "pathing_cell_m");
            foreach (var o in MiniJson.Arr(MiniJson.Get(j, "sources"))) { var d = MiniJson.Obj(o); L.sources.Add(new SourceRef { role = MiniJson.GetStr(d, "role"), path = MiniJson.GetStr(d, "path"), sha256 = MiniJson.GetStr(d, "sha256") }); }
            var ec = MiniJson.Obj(MiniJson.Get(j, "expected_counts"));
            foreach (var k in MapLayout.Kinds) if (ec.ContainsKey(k)) L.expectedCounts.Add(new CountRef { kind = k, expected = (int)MiniJson.Num(ec[k]) });
            L.outline = ReadPoly(MiniJson.Get(j, "playable_outline"));
            foreach (var h in MiniJson.Arr(MiniJson.Get(j, "holes"))) L.holes.Add(ReadPoly(h));
            L.blockedAll = ReadRects(MiniJson.Get(j, "rects_all_blocked"));
            L.edgeBand = ReadRects(MiniJson.Get(j, "rects_edge_band_6m"));
            foreach (var o in MiniJson.Arr(MiniJson.Get(j, "markers")))
            {
                var d = MiniJson.Obj(o);
                L.markers.Add(new Marker
                {
                    kind = MiniJson.GetStr(d, "kind"), id = (int)MiniJson.GetNum(d, "id"), number = (int)MiniJson.GetNum(d, "number"),
                    x = MiniJson.GetNum(d, "x"), z = MiniJson.GetNum(d, "z"), y = MiniJson.GetNum(d, "y"), yawDeg = MiniJson.GetNum(d, "yaw_deg"),
                    ownerPlayer = (int)MiniJson.GetNum(d, "owner_player", -1), blueprint = MiniJson.GetStr(d, "blueprint")
                });
            }
            return L;
        }

        public static void SaveSidecar(MapLayout L, string path) { File.WriteAllText(path, ToSidecarJson(L), new UTF8Encoding(false)); }
        public static MapLayout LoadSidecar(string path) { return FromSidecarJson(File.ReadAllText(path, Encoding.UTF8)); }
        public static string SidecarPath(string stem) { return Path.Combine(MapsDir, stem + "_layout.json"); }
    }
}
