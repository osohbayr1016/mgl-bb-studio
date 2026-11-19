using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Огтлолын нэг хаалттай хүрээ (мм, огтлолын хүндийн төвөөс: [0] = Y1 / өргөн, [1] = Z1 / өндөр).  Radius &gt; 0 бол тойрог.</summary>
    public sealed class LiraProfileLoop
    {
        public readonly List<double[]> Points = new List<double[]>();
        public double[] Center;
        public double Radius;
        public bool IsCircle { get { return Radius > 0; } }
    }

    /// <summary>
    /// LIRA-ийн огтлолын хэлбэр → Revit-ийн family-д шахах хүрээнүүд (гадна + нүх).  Revit-гүй.
    /// Тэгш өнцөгт / дугуй — гадна хэмжээгээр; ган — нимгэн хананы төв шугам (MglLiraSections «S:» хэрчим, «L:» нээлттэй, «C:» хаалттай) + зузаан
    /// (хэвтээ хэрчим = тавиур tf, босоо = хана tw), тэнхлэгт зэрэгцээ тэгш өнцөгтүүдийн нэгдлээр.  Тэнхлэг нь хүндийн төвөөр (LIRA-ийн саваа шиг).
    /// </summary>
    public static class BbLiraProfile
    {
        public static List<LiraProfileLoop> Loops(LiraSection s, List<string> notes = null)
        {
            switch (s.Shape)
            {
                case LiraShape.Rect: return new List<LiraProfileLoop> { Rect(0, 0, s.B, s.H) };
                case LiraShape.Round: return new List<LiraProfileLoop> { Circle(0, 0, s.B / 2) };
                case LiraShape.Plate: return new List<LiraProfileLoop>();
            }
            string tw = s.ThinWall ?? "";
            double tWall = First(s, "tw", "BPS_T_WALL", "BPS_T_WEB", "t");
            double tFl = First(s, "tf", "BPS_T_FLANGE_BOTH_TOP", "BPS_T_FLANGE", "BPS_T_FLANGE_TOP");
            if (double.IsNaN(tWall)) tWall = tFl;
            if (double.IsNaN(tFl)) tFl = tWall;
            if (tw.StartsWith("C:", StringComparison.Ordinal))
            {
                List<double[]> pts = Pts(tw.Substring(2));
                if (pts.Count >= 3 && !double.IsNaN(tWall))
                {
                    double y0 = pts.Min(p => p[0]), y1 = pts.Max(p => p[0]), z0 = pts.Min(p => p[1]), z1 = pts.Max(p => p[1]);
                    double cy = (y0 + y1) / 2, cz = (z0 + z1) / 2;
                    // Хоолой: олон оройтой; хайрцаг: 4 (эсвэл 5) орой.
                    if (s.Type.IndexOf("Pipe", StringComparison.OrdinalIgnoreCase) >= 0 || pts.Count > 8)
                    {
                        double d = First(s, "BPS_DIAMETER");
                        double ro = !double.IsNaN(d) ? d / 2 : (y1 - y0) / 2 + tWall / 2;
                        return new List<LiraProfileLoop> { Circle(cy, cz, ro), Circle(cy, cz, ro - tWall) };
                    }
                    double bo = s.B > 0 ? s.B : y1 - y0 + tWall, ho = s.H > 0 ? s.H : z1 - z0 + tWall;
                    return new List<LiraProfileLoop> { Rect(cy, cz, bo, ho), Rect(cy, cz, bo - 2 * tWall, ho - 2 * tWall) };
                }
            }
            var segs = new List<double[]>();   // y1, z1, y2, z2
            if (tw.StartsWith("S:", StringComparison.Ordinal))
                foreach (string part in tw.Substring(2).Split('|'))
                {
                    List<double[]> p = Pts(part);
                    if (p.Count == 2) segs.Add(new[] { p[0][0], p[0][1], p[1][0], p[1][1] });
                }
            else if (tw.StartsWith("L:", StringComparison.Ordinal))
            {
                List<double[]> p = Pts(tw.Substring(2));
                for (int i = 0; i + 1 < p.Count; i++) segs.Add(new[] { p[i][0], p[i][1], p[i + 1][0], p[i + 1][1] });
            }
            segs = segs.Where(g => Math.Abs(g[0] - g[2]) + Math.Abs(g[1] - g[3]) > 0.01).ToList();
            if (segs.Count > 0 && segs.All(g => Math.Abs(g[0] - g[2]) < 0.01 || Math.Abs(g[1] - g[3]) < 0.01) && s.B > 0 && s.H > 0)
            {
                // Зузаан мэдэгдэхгүй (2× нийлмэл) — талбай / шугамын нийт урт.
                if (double.IsNaN(tWall) && !double.IsNaN(s.AreaMm2))
                {
                    double len = segs.Sum(g => Math.Abs(g[0] - g[2]) + Math.Abs(g[1] - g[3]));
                    if (len > 0) tWall = tFl = s.AreaMm2 / len;
                }
                if (!double.IsNaN(tWall))
                {
                    // Гадна хүрээ (хүндийн төвөөс): Y0 / Z0 мэдэгдэхгүй бол шугамын хүрээний төвд.
                    double ly0 = segs.Min(g => Math.Min(g[0], g[2])), ly1 = segs.Max(g => Math.Max(g[0], g[2]));
                    double lz0 = segs.Min(g => Math.Min(g[1], g[3])), lz1 = segs.Max(g => Math.Max(g[1], g[3]));
                    double by0 = !double.IsNaN(s.Y0) ? -s.Y0 : (ly0 + ly1) / 2 - s.B / 2, bz0 = !double.IsNaN(s.Z0) ? -s.Z0 : (lz0 + lz1) / 2 - s.H / 2;
                    double by1 = by0 + s.B, bz1 = bz0 + s.H;
                    var rects = new List<double[]>();   // y0, y1, z0, z1
                    foreach (double[] g in segs)
                    {
                        bool horiz = Math.Abs(g[1] - g[3]) < 0.01;
                        double ya = Math.Min(g[0], g[2]), yb = Math.Max(g[0], g[2]), za = Math.Min(g[1], g[3]), zb = Math.Max(g[1], g[3]);
                        // LIRA-ийн шугам Ⅰ-д тавиурын дотор талаар, швеллерт гадна талаар — захын шугамын ханыг гадна хүрээнд наана, завсрынхыг төвлүүлнэ.
                        if (horiz)
                        {
                            double t = tFl, z = g[1];
                            double z0 = Near(z, lz1) ? bz1 - t : Near(z, lz0) ? bz0 : z - t / 2;
                            rects.Add(new[] { Near(ya, ly0) ? by0 : ya, Near(yb, ly1) ? by1 : yb, z0, z0 + t });
                        }
                        else
                        {
                            double t = tWall, y = g[0];
                            double y0 = Near(y, ly1) ? by1 - t : Near(y, ly0) ? by0 : y - t / 2;
                            rects.Add(new[] { y0, y0 + t, Near(za, lz0) ? bz0 : za, Near(zb, lz1) ? bz1 : zb });
                        }
                    }
                    List<LiraProfileLoop> u = Union(rects);
                    if (u.Count > 0) return u;
                }
            }
            // Мэдэгдэхгүй хэлбэр — гадна хэмжээний тэгш өнцөгт (жин, хэлбэр зөрнө).
            if (s.B > 0 && s.H > 0)
            {
                notes?.Add("«" + s.Kind + "»: хэлбэрийг тодорхойлж чадсангүй — " + LiraSection.R(s.B) + "×" + LiraSection.R(s.H) + " тэгш өнцөгтөөр.");
                return new List<LiraProfileLoop> { Rect(0, 0, s.B, s.H) };
            }
            notes?.Add("«" + s.Kind + "»: огтлолын хэмжээ алга — алгасав.");
            return new List<LiraProfileLoop>();
        }

        private static bool Near(double a, double b) { return Math.Abs(a - b) < 0.05; }

        private static double First(LiraSection s, params string[] keys)
        {
            foreach (string k in keys) { double v = s.Mm(k); if (!double.IsNaN(v) && v > 0) return v; }
            return double.NaN;
        }

        private static List<double[]> Pts(string s)
        {
            var res = new List<double[]>();
            foreach (string p in s.Split(';'))
            {
                string[] xy = p.Split(',');
                if (xy.Length != 2) continue;
                if (double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                    res.Add(new[] { x * 1000, y * 1000 });
            }
            return res;
        }

        public static LiraProfileLoop Rect(double cy, double cz, double b, double h)
        {
            var l = new LiraProfileLoop();
            l.Points.Add(new[] { cy - b / 2, cz - h / 2 });
            l.Points.Add(new[] { cy + b / 2, cz - h / 2 });
            l.Points.Add(new[] { cy + b / 2, cz + h / 2 });
            l.Points.Add(new[] { cy - b / 2, cz + h / 2 });
            return l;
        }

        public static LiraProfileLoop Circle(double cy, double cz, double r)
        {
            return new LiraProfileLoop { Center = new[] { cy, cz }, Radius = r };
        }

        /// <summary>Тэнхлэгт зэрэгцээ тэгш өнцөгтүүдийн нэгдлийн хүрээ (координат шахсан тор): гадна нь цагийн эсрэг, нүх цагийн зүүгээр.</summary>
        public static List<LiraProfileLoop> Union(List<double[]> rects)
        {
            var ys = rects.SelectMany(r => new[] { Math.Round(r[0], 3), Math.Round(r[1], 3) }).Distinct().OrderBy(v => v).ToList();
            var zs = rects.SelectMany(r => new[] { Math.Round(r[2], 3), Math.Round(r[3], 3) }).Distinct().OrderBy(v => v).ToList();
            int ny = ys.Count - 1, nz = zs.Count - 1;
            if (ny <= 0 || nz <= 0) return new List<LiraProfileLoop>();
            var fill = new bool[ny, nz];
            for (int i = 0; i < ny; i++)
                for (int j = 0; j < nz; j++)
                {
                    double cy = (ys[i] + ys[i + 1]) / 2, cz = (zs[j] + zs[j + 1]) / 2;
                    fill[i, j] = rects.Any(r => cy > r[0] && cy < r[1] && cz > r[2] && cz < r[3]);
                }
            Func<int, int, bool> F = (i, j) => i >= 0 && j >= 0 && i < ny && j < nz && fill[i, j];
            // Чиглэлтэй ирмэг (дүүргэлт зүүн талд): торын оройн индексээр.
            var edges = new Dictionary<(int, int), List<(int, int)>>();
            Action<int, int, int, int> add = (a, b, c, d) =>
            {
                if (!edges.TryGetValue((a, b), out List<(int, int)> l)) edges[(a, b)] = l = new List<(int, int)>();
                l.Add((c, d));
            };
            for (int i = 0; i < ny; i++)
                for (int j = 0; j < nz; j++)
                {
                    if (!fill[i, j]) continue;
                    if (!F(i, j - 1)) add(i, j, i + 1, j);           // доод тал → баруун
                    if (!F(i + 1, j)) add(i + 1, j, i + 1, j + 1);   // баруун тал → дээш
                    if (!F(i, j + 1)) add(i + 1, j + 1, i, j + 1);   // дээд тал → зүүн
                    if (!F(i - 1, j)) add(i, j + 1, i, j);           // зүүн тал → доош
                }
            var loops = new List<LiraProfileLoop>();
            while (edges.Count > 0)
            {
                var start = edges.Keys.First();
                var poly = new List<(int, int)>();
                var cur = start;
                int guard = 0;
                while (guard++ < 100000)
                {
                    poly.Add(cur);
                    if (!edges.TryGetValue(cur, out List<(int, int)> outs) || outs.Count == 0) break;
                    var nx = outs[0];
                    outs.RemoveAt(0);
                    if (outs.Count == 0) edges.Remove(cur);
                    cur = nx;
                    if (cur.Equals(start)) break;
                }
                var l = new LiraProfileLoop();
                foreach (var v in poly) l.Points.Add(new[] { ys[v.Item1], zs[v.Item2] });
                // Шулуун дээрх оройг хасна.
                for (int k = l.Points.Count - 1; k >= 0 && l.Points.Count > 3; k--)
                {
                    double[] a = l.Points[(k - 1 + l.Points.Count) % l.Points.Count], b = l.Points[k], c = l.Points[(k + 1) % l.Points.Count];
                    double cross = (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0]);
                    if (Math.Abs(cross) < 1e-9) l.Points.RemoveAt(k);
                }
                if (l.Points.Count >= 3) loops.Add(l);
            }
            // Гадна (эерэг талбай) эхэнд.
            return loops.OrderByDescending(Area2).ToList();
        }

        /// <summary>Тэмдэгтэй талбай (мм²); тойрогт πr².</summary>
        public static double Area2(LiraProfileLoop l)
        {
            if (l.IsCircle) return Math.PI * l.Radius * l.Radius;
            double a = 0;
            for (int i = 0; i < l.Points.Count; i++)
            {
                double[] p = l.Points[i], q = l.Points[(i + 1) % l.Points.Count];
                a += p[0] * q[1] - q[0] * p[1];
            }
            return a / 2;
        }

        /// <summary>Хүрээнүүдийн цэвэр талбай (мм²): гадна − нүх.</summary>
        public static double NetArea(List<LiraProfileLoop> loops)
        {
            if (loops.Count == 0) return 0;
            return Math.Abs(Area2(loops[0])) - loops.Skip(1).Sum(l => Math.Abs(Area2(l)));
        }
    }
}
