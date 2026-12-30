// AIA_MapTool: scale and consistency checks. Nothing here changes the layout; mismatches are reported, never fixed.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace AIAMapTool
{
    public class Finding
    {
        public string level, name, detail;   // level: PASS, FAIL or INFO
        public Finding(string level, string name, string detail) { this.level = level; this.name = name; this.detail = detail; }
        public override string ToString() { return level + " | " + name + " | " + detail; }
    }

    public static class Geo
    {
        public static bool InPoly(Poly p, double x, double z)   // even-odd rule
        {
            bool c = false; var a = p.pts; int n = a.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
                if (((a[i].z > z) != (a[j].z > z)) && (x < (a[j].x - a[i].x) * (z - a[i].z) / (a[j].z - a[i].z) + a[i].x)) c = !c;
            return c;
        }
        public static bool InRect(RectM r, double x, double z) { return x > Math.Min(r.x0, r.x1) && x < Math.Max(r.x0, r.x1) && z > Math.Min(r.z0, r.z1) && z < Math.Max(r.z0, r.z1); }
        public static bool OnGrid(double v, double cell) { double q = v / cell; return Math.Abs(q - Math.Round(q)) < 1e-6; }

        /// <summary>Cell grid over the playable area (row 0 = south): true where the polygons say "walkable" (inside the outline, outside every hole).</summary>
        public static bool[,] GridFromPolys(MapLayout L, out int nx, out int nz)
        {
            nx = (int)Math.Round(L.playableW / L.cellM); nz = (int)Math.Round(L.playableH / L.cellM);
            var g = new bool[nz, nx];
            for (int r = 0; r < nz; r++)
            {
                double z = -L.playableH / 2 + (r + 0.5) * L.cellM;
                for (int c = 0; c < nx; c++)
                {
                    double x = -L.playableW / 2 + (c + 0.5) * L.cellM;
                    bool w = InPoly(L.outline, x, z);
                    if (w) foreach (var h in L.holes) if (InPoly(h, x, z)) { w = false; break; }
                    g[r, c] = w;
                }
            }
            return g;
        }
        /// <summary>Same grid, true where no rectangle of the list covers the cell centre.</summary>
        public static bool[,] GridFromRects(MapLayout L, List<RectM> rects, int nx, int nz)
        {
            var g = new bool[nz, nx];
            for (int r = 0; r < nz; r++) for (int c = 0; c < nx; c++) g[r, c] = true;
            foreach (var q in rects)
            {
                int c0 = (int)Math.Ceiling((Math.Min(q.x0, q.x1) + L.playableW / 2) / L.cellM - 0.5), c1 = (int)Math.Floor((Math.Max(q.x0, q.x1) + L.playableW / 2) / L.cellM - 0.5);
                int r0 = (int)Math.Ceiling((Math.Min(q.z0, q.z1) + L.playableH / 2) / L.cellM - 0.5), r1 = (int)Math.Floor((Math.Max(q.z0, q.z1) + L.playableH / 2) / L.cellM - 0.5);
                for (int r = Math.Max(0, r0); r <= Math.Min(nz - 1, r1); r++) for (int c = Math.Max(0, c0); c <= Math.Min(nx - 1, c1); c++) g[r, c] = false;
            }
            return g;
        }
    }

    public static class Validation
    {
        static string F(double d) { return d.ToString("0.###", CultureInfo.InvariantCulture); }

        public static List<Finding> Run(MapLayout L)
        {
            var o = new List<Finding>();
            Action<bool, string, string> T = (ok, n, d) => o.Add(new Finding(ok ? "PASS" : "FAIL", n, d));
            Action<string, string> I = (n, d) => o.Add(new Finding("INFO", n, d));

            // ---- frame and scale
            I("frame", "x = '" + L.axisX + "' | z = '" + L.axisZ + "' | origin = '" + L.originText + "' | blockers frame = '" + L.frame + "'");
            T(L.axisX.ToLowerInvariant().Contains("east") && L.axisZ.ToLowerInvariant().Contains("north"), "axis words", "source says x east and z north");
            T(L.playableW > 0 && L.playableH > 0, "playable size", F(L.playableW) + " x " + F(L.playableH) + " m");
            if (L.vdatW >= 0) T(Math.Abs(L.vdatW - L.playableW) < 1e-6 && Math.Abs(L.vdatH - L.playableH) < 1e-6, "playable size vs map header", "(vw - 1) x cell = " + F(L.vdatW) + " x " + F(L.vdatH) + " m against " + F(L.playableW) + " x " + F(L.playableH));
            T(Math.Abs(L.cellM - 2.0) < 1e-9, "cell size", "blockers cell_m = " + F(L.cellM) + " (expected 2)");
            if (L.pathCellM >= 0) T(Math.Abs(L.pathCellM - L.cellM) < 1e-9, "cell size vs pathing grid", "pathing cell " + F(L.pathCellM) + " m against " + F(L.cellM));
            T(Geo.OnGrid(L.playableW, L.cellM) && Geo.OnGrid(L.playableH, L.cellM), "playable size is a whole number of cells", F(L.playableW / L.cellM) + " x " + F(L.playableH / L.cellM) + " cells");

            // ---- geometry on the grid and inside the bounds
            double hx = L.playableW / 2, hz = L.playableH / 2; int off = 0, outside = 0; double minx = 1e9, maxx = -1e9, minz = 1e9, maxz = -1e9;
            foreach (var p in L.outline.pts)
            {
                if (!Geo.OnGrid(p.x, L.cellM) || !Geo.OnGrid(p.z, L.cellM)) off++;
                if (Math.Abs(p.x) > hx + 1e-6 || Math.Abs(p.z) > hz + 1e-6) outside++;
                minx = Math.Min(minx, p.x); maxx = Math.Max(maxx, p.x); minz = Math.Min(minz, p.z); maxz = Math.Max(maxz, p.z);
            }
            T(L.outline.pts.Count >= 3, "outline present", L.outline.pts.Count + " vertices");
            T(off == 0, "outline vertices on the 2 m grid", off + " of " + L.outline.pts.Count + " off the grid");
            T(outside == 0, "outline inside the playable bounds", outside + " vertices outside; outline spans x " + F(minx) + " .. " + F(maxx) + ", z " + F(minz) + " .. " + F(maxz));
            int hoff = 0, hout = 0, hpts = 0;
            foreach (var h in L.holes) foreach (var p in h.pts) { hpts++; if (!Geo.OnGrid(p.x, L.cellM) || !Geo.OnGrid(p.z, L.cellM)) hoff++; if (!Geo.InPoly(L.outline, p.x, p.z) && Math.Abs(p.x) <= hx && Math.Abs(p.z) <= hz) hout++; }
            T(hoff == 0, "hole vertices on the 2 m grid", L.holes.Count + " holes, " + hpts + " vertices, " + hoff + " off the grid");
            I("hole vertices strictly inside the outline", (hpts - hout) + " of " + hpts + " (a hole touching the outline edge counts as outside here)");
            foreach (var pair in new[] { new KeyValuePair<string, List<RectM>>("rects_all_blocked", L.blockedAll), new KeyValuePair<string, List<RectM>>("rects_edge_band_6m", L.edgeBand) })
            {
                int roff = 0, rbad = 0, rout = 0;
                foreach (var r in pair.Value)
                {
                    if (!Geo.OnGrid(r.x0, L.cellM) || !Geo.OnGrid(r.z0, L.cellM) || !Geo.OnGrid(r.x1, L.cellM) || !Geo.OnGrid(r.z1, L.cellM)) roff++;
                    if (r.x1 <= r.x0 || r.z1 <= r.z0) rbad++;
                    if (r.x0 < -hx - 1e-6 || r.x1 > hx + 1e-6 || r.z0 < -hz - 1e-6 || r.z1 > hz + 1e-6) rout++;
                }
                T(roff == 0 && rbad == 0 && rout == 0, pair.Key + " well formed", pair.Value.Count + " rectangles; off grid " + roff + ", empty or reversed " + rbad + ", outside the bounds " + rout);
            }

            // ---- what the two blocker descriptions mean relative to each other (reported, not assumed)
            int nx, nz; var gp = Geo.GridFromPolys(L, out nx, out nz); var gr = Geo.GridFromRects(L, L.blockedAll, nx, nz); var ge = Geo.GridFromRects(L, L.edgeBand, nx, nz);
            int walkP = 0, walkR = 0, agree = 0, edgeCells = 0, edgeInBlocked = 0, edgeInWalkP = 0, polyWalkRectBlocked = 0, polyBlockedRectFree = 0;
            for (int r = 0; r < nz; r++) for (int c = 0; c < nx; c++)
            {
                if (gp[r, c]) walkP++; if (gr[r, c]) walkR++; if (gp[r, c] == gr[r, c]) agree++;
                if (gp[r, c] && !gr[r, c]) polyWalkRectBlocked++; if (!gp[r, c] && gr[r, c]) polyBlockedRectFree++;
                if (!ge[r, c]) { edgeCells++; if (!gr[r, c]) edgeInBlocked++; if (gp[r, c]) edgeInWalkP++; }
            }
            double tot = (double)nx * nz;
            I("walkable by outline minus holes", walkP + " of " + (int)tot + " cells = " + F(100 * walkP / tot) + " %");
            I("walkable by rects_all_blocked", walkR + " of " + (int)tot + " cells = " + F(100 * walkR / tot) + " %");
            // The source says the polygons are a SIMPLIFIED contour of the main walkable region and the rectangles are the exact blocked cells,
            // so the two are not expected to match cell for cell. The difference is measured and shown, not judged.
            I("outline + holes against rects_all_blocked", agree + " of " + (int)tot + " cells agree = " + F(100 * agree / tot) + " %; " + ((int)tot - agree) + " differ: " +
              polyWalkRectBlocked + " walkable by the polygons but inside a blocked rectangle, " + polyBlockedRectFree + " outside the polygons' walkable area but under no rectangle");
            I("rects_edge_band_6m", edgeCells + " cells covered; " + edgeInBlocked + " of them also in rects_all_blocked, " + edgeInWalkP + " of them on ground the polygons call walkable");

            // ---- markers
            foreach (var cr in L.expectedCounts) T(L.Count(cr.kind) == cr.expected, "count " + cr.kind, L.Count(cr.kind) + " in the layout, " + cr.expected + " in the source's own counts");
            var bad = new List<string>(); int inB = 0;
            foreach (var m in L.markers)
            {
                bool inBounds = Math.Abs(m.x) <= hx && Math.Abs(m.z) <= hz;
                bool inOutline = Geo.InPoly(L.outline, m.x, m.z); bool inHole = false; foreach (var h in L.holes) if (Geo.InPoly(h, m.x, m.z)) { inHole = true; break; }
                bool inRect = false; foreach (var r in L.blockedAll) if (Geo.InRect(r, m.x, m.z)) { inRect = true; break; }
                if (inBounds) inB++;
                if (!inBounds || !inOutline || inHole || inRect)
                    bad.Add(m.kind + " #" + m.number + " at (" + F(m.x) + ", " + F(m.z) + "):" + (!inBounds ? " outside bounds" : "") + (!inOutline ? " outside outline" : "") + (inHole ? " in a hole" : "") + (inRect ? " in a blocked rectangle" : ""));
            }
            T(inB == L.markers.Count, "markers inside the playable bounds", inB + " of " + L.markers.Count);
            T(bad.Count == 0, "markers on walkable ground (inside outline, outside holes and blocked rectangles)", bad.Count == 0 ? "all " + L.markers.Count : bad.Count + " not: " + string.Join("; ", bad.ToArray()));
            var nums = new SortedDictionary<int, int>(); int starts = 0;
            foreach (var m in L.markers) if (m.kind == "start_position") { starts++; nums[m.number] = nums.ContainsKey(m.number) ? nums[m.number] + 1 : 1; }
            bool seq = nums.Count == starts; int want = 1; foreach (var kv in nums) { if (kv.Key != want++) seq = false; }
            T(seq, "start positions numbered 1.." + starts + " without gaps or repeats", starts + " starts, numbers " + string.Join(",", new List<int>(nums.Keys).ConvertAll(x => x.ToString()).ToArray()));
            return o;
        }
    }
}
