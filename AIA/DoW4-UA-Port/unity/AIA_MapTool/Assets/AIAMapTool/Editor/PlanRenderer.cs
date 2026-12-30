// AIA_MapTool: draws the layout as a plan view into a texture (north up, east right). The editor window shows exactly this
// texture, and the batch run saves it as a PNG, so a saved capture is what the window displays.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace AIAMapTool
{
    public class PlanView
    {
        public int w = 2048, h = 2048;
        public double minX, minZ, pxPerM;          // world (minX, minZ) sits at pixel (0, 0) = bottom left
        public bool blockedAll = true, edgeBand = false, holes = true, grid = true, markers = true, labels = true;
        public int selMarker = -1, selRect = -1, selVertex = -1; public bool selRectIsEdge;

        public static PlanView Whole(MapLayout L, int size = 2048, double marginM = 56)
        {
            double span = Math.Max(L.playableW, L.playableH) + 2 * marginM;
            return new PlanView { w = size, h = size, pxPerM = size / span, minX = -span / 2, minZ = -span / 2 };
        }
        public static PlanView Around(double cx, double cz, double spanM, int size = 1024)
        { return new PlanView { w = size, h = size, pxPerM = size / spanM, minX = cx - spanM / 2, minZ = cz - spanM / 2 }; }

        public double Px(double x) { return (x - minX) * pxPerM; }
        public double Py(double z) { return (z - minZ) * pxPerM; }
        public double Wx(double px) { return px / pxPerM + minX; }
        public double Wz(double py) { return py / pxPerM + minZ; }
    }

    public static class PlanRenderer
    {
        static readonly Color32 Bg = new Color32(16, 20, 24, 255), Play = new Color32(30, 36, 44, 255), Walk = new Color32(58, 92, 62, 255),
            Hole = new Color32(104, 44, 40, 255), Edge = new Color32(150, 215, 150, 255), Bound = new Color32(235, 235, 235, 255),
            GridC = new Color32(255, 255, 255, 255), Blk = new Color32(215, 70, 60, 255), Band = new Color32(240, 205, 50, 255), Sel = new Color32(255, 255, 255, 255);
        public static readonly Color32[] StartColors = {
            new Color32(230, 60, 60, 255), new Color32(60, 130, 240, 255), new Color32(60, 200, 90, 255), new Color32(240, 200, 50, 255),
            new Color32(200, 90, 230, 255), new Color32(60, 210, 210, 255), new Color32(245, 140, 40, 255), new Color32(240, 120, 170, 255) };
        public static readonly Color32 CStrategic = new Color32(90, 210, 255, 255), CCritical = new Color32(255, 150, 40, 255), CRelic = new Color32(225, 110, 255, 255), CSlag = new Color32(190, 190, 190, 255);

        static readonly Dictionary<char, string> Font = new Dictionary<char, string> {
            {'0',"01110100011001110101110011000101110"},{'1',"00100011000010000100001000010001110"},{'2',"01110100010000100010001000100011111"},
            {'3',"11110000010000101110000010000111110"},{'4',"00010001100101010010111110001000010"},{'5',"11111100001111000001000011000101110"},
            {'6',"00110010001000011110100011000101110"},{'7',"11111000010001000100010000100001000"},{'8',"01110100011000101110100011000101110"},
            {'9',"01110100011000101111000010001001100"},{'-',"00000000000000011111000000000000000"},{'N',"10001110011010110011100011000110001"},
            {'E',"11111100001000011110100001000011111"},{'m',"00000000001101010101101011010110101"},{'x',"00000000001000101010001000101010001"},
            {'z',"00000000001111100010001000100011111"},{' ',"00000000000000000000000000000000000"} };

        class Canvas
        {
            public Color32[] p; public int w, h;
            public void Set(int x, int y, Color32 c) { if (x >= 0 && y >= 0 && x < w && y < h) p[y * w + x] = c; }
            public void Blend(int x, int y, Color32 c, float a)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) return; var o = p[y * w + x];
                p[y * w + x] = new Color32((byte)(o.r + (c.r - o.r) * a), (byte)(o.g + (c.g - o.g) * a), (byte)(o.b + (c.b - o.b) * a), 255);
            }
            public void Rect(double x0, double y0, double x1, double y1, Color32 c, float a)
            {
                int ix0 = Math.Max(0, (int)Math.Round(Math.Min(x0, x1))), ix1 = Math.Min(w, (int)Math.Round(Math.Max(x0, x1)));
                int iy0 = Math.Max(0, (int)Math.Round(Math.Min(y0, y1))), iy1 = Math.Min(h, (int)Math.Round(Math.Max(y0, y1)));
                for (int y = iy0; y < iy1; y++) for (int x = ix0; x < ix1; x++) { if (a >= 1f) p[y * w + x] = c; else Blend(x, y, c, a); }
            }
            public void Line(double x0, double y0, double x1, double y1, Color32 c, float a = 1f)
            {
                int n = (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) + 1;
                if (n > 200000) return;
                for (int i = 0; i <= n; i++) { double t = n == 0 ? 0 : (double)i / n; int x = (int)Math.Round(x0 + (x1 - x0) * t), y = (int)Math.Round(y0 + (y1 - y0) * t); if (a >= 1f) Set(x, y, c); else Blend(x, y, c, a); }
            }
            public void Disc(double cx, double cy, double r, Color32 c)
            { for (int y = (int)(cy - r); y <= (int)(cy + r); y++) for (int x = (int)(cx - r); x <= (int)(cx + r); x++) if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r) Set(x, y, c); }
            public void Ring(double cx, double cy, double r, double t, Color32 c)
            { for (int y = (int)(cy - r - 1); y <= (int)(cy + r + 1); y++) for (int x = (int)(cx - r - 1); x <= (int)(cx + r + 1); x++) { double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)); if (d <= r && d >= r - t) Set(x, y, c); } }
            public void Diamond(double cx, double cy, double r, Color32 c)
            { for (int y = (int)(cy - r); y <= (int)(cy + r); y++) for (int x = (int)(cx - r); x <= (int)(cx + r); x++) if (Math.Abs(x - cx) + Math.Abs(y - cy) <= r) Set(x, y, c); }
            public void TriUp(double cx, double cy, double r, Color32 c)
            { for (int y = (int)(cy - r); y <= (int)(cy + r); y++) { double half = (cy + r - y) / (2 * r) * r; for (int x = (int)(cx - half); x <= (int)(cx + half); x++) Set(x, y, c); } }
            /// <summary>Even-odd scanline fill of one polygon given in pixel coordinates.</summary>
            public void FillPoly(List<Vector2> q, Color32 c)
            {
                if (q.Count < 3) return; float ymin = float.MaxValue, ymax = float.MinValue;
                foreach (var v in q) { ymin = Math.Min(ymin, v.y); ymax = Math.Max(ymax, v.y); }
                var xs = new List<float>();
                for (int y = Math.Max(0, (int)Math.Ceiling(ymin)); y <= Math.Min(h - 1, (int)Math.Floor(ymax)); y++)
                {
                    xs.Clear(); float yc = y + 0.5f;
                    for (int i = 0, j = q.Count - 1; i < q.Count; j = i++)
                        if ((q[i].y > yc) != (q[j].y > yc)) xs.Add(q[i].x + (yc - q[i].y) * (q[j].x - q[i].x) / (q[j].y - q[i].y));
                    xs.Sort();
                    for (int k = 0; k + 1 < xs.Count; k += 2)
                        for (int x = Math.Max(0, (int)Math.Round(xs[k])); x < Math.Min(w, (int)Math.Round(xs[k + 1])); x++) p[y * w + x] = c;
                }
            }
            public void Text(string s, int x, int y, Color32 c, int scale = 1)   // (x, y) = lower left of the text
            {
                foreach (char ch in s)
                {
                    string g; if (!Font.TryGetValue(ch, out g)) g = Font[' '];
                    for (int r = 0; r < 7; r++) for (int col = 0; col < 5; col++) if (g[r * 5 + col] == '1')
                        for (int sy = 0; sy < scale; sy++) for (int sx = 0; sx < scale; sx++) Set(x + col * scale + sx, y + (6 - r) * scale + sy, c);
                    x += 6 * scale;
                }
            }
        }

        static List<Vector2> ToPx(Poly poly, PlanView v) { var l = new List<Vector2>(poly.pts.Count); foreach (var p in poly.pts) l.Add(new Vector2((float)v.Px(p.x), (float)v.Py(p.z))); return l; }
        static string N(double d) { return d.ToString("0", CultureInfo.InvariantCulture); }

        public static Color32[] Draw(MapLayout L, PlanView v)
        {
            var cv = new Canvas { w = v.w, h = v.h, p = new Color32[v.w * v.h] };
            for (int i = 0; i < cv.p.Length; i++) cv.p[i] = Bg;
            double hx = L.playableW / 2, hz = L.playableH / 2;
            cv.Rect(v.Px(-hx), v.Py(-hz), v.Px(hx), v.Py(hz), Play, 1f);
            var outline = ToPx(L.outline, v);
            cv.FillPoly(outline, Walk);
            if (v.holes) foreach (var h in L.holes) cv.FillPoly(ToPx(h, v), Hole);
            if (v.blockedAll) foreach (var r in L.blockedAll) cv.Rect(v.Px(r.x0), v.Py(r.z0), v.Px(r.x1), v.Py(r.z1), Blk, 0.30f);
            if (v.edgeBand) foreach (var r in L.edgeBand) cv.Rect(v.Px(r.x0), v.Py(r.z0), v.Px(r.x1), v.Py(r.z1), Band, 0.55f);
            if (v.grid)
            {
                double step = v.pxPerM * 128 >= 40 ? 128 : 256;
                for (double g = -Math.Floor(hx / step) * step; g <= hx + 1e-6; g += step)
                {
                    cv.Line(v.Px(g), v.Py(-hz), v.Px(g), v.Py(hz), GridC, 0.10f); cv.Line(v.Px(-hx), v.Py(g), v.Px(hx), v.Py(g), GridC, 0.10f);
                    if (v.labels) { cv.Text(N(g), (int)v.Px(g) - 8, (int)v.Py(-hz) - 12, GridC); cv.Text(N(g), (int)v.Px(-hx) - 30, (int)v.Py(g) - 3, GridC); }
                }
                cv.Line(v.Px(0), v.Py(-hz), v.Px(0), v.Py(hz), GridC, 0.30f); cv.Line(v.Px(-hx), v.Py(0), v.Px(hx), v.Py(0), GridC, 0.30f);   // the two axes through the origin
                if (v.labels)
                {
                    cv.Text("x E", (int)v.Px(hx) + 6, (int)v.Py(0) - 3, GridC, 2); cv.Text("z N", (int)v.Px(0) - 16, (int)v.Py(hz) + 8, GridC, 2);
                    double bar = 100; int bx = (int)v.Px(-hx), by = (int)v.Py(-hz) - 34;   // scale bar
                    cv.Rect(bx, by, bx + bar * v.pxPerM, by + 4, Bound, 1f); cv.Text("100m", bx, by + 8, Bound, 2);
                }
            }
            for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++) cv.Line(outline[j].x, outline[j].y, outline[i].x, outline[i].y, Edge);
            if (v.holes) foreach (var h in L.holes) { var q = ToPx(h, v); for (int i = 0, j = q.Count - 1; i < q.Count; j = i++) cv.Line(q[j].x, q[j].y, q[i].x, q[i].y, new Color32(230, 120, 110, 255)); }
            foreach (var e in new[] { new[] { -hx, -hz, hx, -hz }, new[] { hx, -hz, hx, hz }, new[] { hx, hz, -hx, hz }, new[] { -hx, hz, -hx, -hz } }) cv.Line(v.Px(e[0]), v.Py(e[1]), v.Px(e[2]), v.Py(e[3]), Bound);
            if (v.selRect >= 0) { var list = v.selRectIsEdge ? L.edgeBand : L.blockedAll; if (v.selRect < list.Count) { var r = list[v.selRect]; foreach (var e in new[] { new[] { r.x0, r.z0, r.x1, r.z0 }, new[] { r.x1, r.z0, r.x1, r.z1 }, new[] { r.x1, r.z1, r.x0, r.z1 }, new[] { r.x0, r.z1, r.x0, r.z0 } }) cv.Line(v.Px(e[0]), v.Py(e[1]), v.Px(e[2]), v.Py(e[3]), Sel); } }
            if (v.selVertex >= 0 && v.selVertex < L.outline.pts.Count) { var p = L.outline.pts[v.selVertex]; cv.Ring(v.Px(p.x), v.Py(p.z), 6, 2, Sel); }
            if (v.markers) for (int i = 0; i < L.markers.Count; i++)
            {
                var m = L.markers[i]; double px = v.Px(m.x), py = v.Py(m.z);
                if (px < -20 || py < -20 || px > v.w + 20 || py > v.h + 20) continue;
                switch (m.kind)
                {
                    case "start_position":
                        cv.Disc(px, py, 11, new Color32(0, 0, 0, 255)); cv.Disc(px, py, 9, StartColors[((m.number - 1) % 8 + 8) % 8]);
                        if (v.labels) cv.Text(m.number.ToString(), (int)px - (m.number >= 10 ? 5 : 2), (int)py - 3, new Color32(0, 0, 0, 255)); break;
                    case "strategic_point": cv.Rect(px - 4, py - 4, px + 4, py + 4, new Color32(0, 0, 0, 255), 1f); cv.Rect(px - 3, py - 3, px + 3, py + 3, CStrategic, 1f); break;
                    case "critical_location": cv.Diamond(px, py, 8, new Color32(0, 0, 0, 255)); cv.Diamond(px, py, 6, CCritical); break;
                    case "relic": cv.TriUp(px, py, 8, new Color32(0, 0, 0, 255)); cv.TriUp(px, py - 1, 6, CRelic); break;
                    default: cv.Ring(px, py, 7, 7, new Color32(0, 0, 0, 255)); cv.Ring(px, py, 6, 3, CSlag); break;
                }
                if (i == v.selMarker) cv.Ring(px, py, 15, 2, Sel);
            }
            return cv.p;
        }

        public static Texture2D ToTexture(MapLayout L, PlanView v, Texture2D reuse = null)
        {
            var t = reuse != null && reuse.width == v.w && reuse.height == v.h ? reuse : new Texture2D(v.w, v.h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave, filterMode = FilterMode.Point };
            t.SetPixels32(Draw(L, v)); t.Apply(false); return t;
        }

        public static void SavePng(MapLayout L, PlanView v, string path)
        { var t = ToTexture(L, v); System.IO.File.WriteAllBytes(path, t.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(t); }
    }
}
