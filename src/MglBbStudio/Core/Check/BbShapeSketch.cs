using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>
    /// Гулзайлтын хүснэгтийн савааны дүрс (Revit-гүй): савааны тэнхлэгийн 3D цэгүүдийг хавтгайд буулгаж, урт хэрчмийг шахсан
    /// бүдүүвч болгоод (12 м саваан дээрх 300 мм-ийн нугалаас харагдахаар), хэрчим бүрийн бодит уртыг хажууд нь бичнэ.
    /// </summary>
    public static class BbShapeSketch
    {
        /// <summary>Хэрчмийн уртыг шахах зэрэг: зурсан урт = бодит урт ^ Pow.</summary>
        public const double Pow = 0.45;
        /// <summary>Үүнээс олон хэрчимтэй (нум, спираль) бол шахахгүй, бодит харьцаагаар.</summary>
        public const int MaxSchematicSegs = 16;

        public sealed class Label { public double X, Y; public string Text = ""; }

        public sealed class Sketch
        {
            /// <summary>Нүдний зүүн дээд булангаас, пикселээр (y доош).</summary>
            public List<double[]> Line = new List<double[]>();
            public List<Label> Labels = new List<Label>();
        }

        static double Dot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
        static double[] Sub(double[] a, double[] b) { return new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] }; }
        static double[] Cross(double[] a, double[] b) { return new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] }; }
        static double Len(double[] a) { return Math.Sqrt(Dot(a, a)); }
        static double[] Unit(double[] a) { double l = Len(a); return l < 1e-12 ? new[] { 0.0, 0, 0 } : new[] { a[0] / l, a[1] / l, a[2] / l }; }

        /// <summary>
        /// 3D цэгүүдийг савааны хавтгайд буулгана (эхний хоёр зэрэгцээ биш хэрчмийн хавтгай).  Шулуун саваа → y = 0.
        /// Цэгийн 4 дэх утга (байвал) = энэ цэгт ИРЖ буй хэрчмийн бичих урт (нумын бодит урт; 0 = бичихгүй) — хэвээр дамжина.
        /// </summary>
        public static List<double[]> Flatten(IList<double[]> p3)
        {
            var res = new List<double[]>();
            if (p3 == null || p3.Count == 0) return res;
            double[] o = p3[0], u = null, v = null;
            for (int i = 1; i < p3.Count && u == null; i++) { double[] d = Sub(p3[i], o); if (Len(d) > 1e-6) u = Unit(d); }
            if (u == null) { res.Add(new[] { 0.0, 0 }); return res; }
            for (int i = 1; i < p3.Count && v == null; i++)
            {
                double[] d = Sub(p3[i], p3[i - 1]);
                double[] n = Cross(u, d);
                if (Len(n) > 1e-6 * Math.Max(1, Len(d))) v = Unit(Cross(Unit(n), u));
            }
            foreach (double[] p in p3) { double[] d = Sub(p, o); res.Add(new[] { Dot(d, u), v == null ? 0 : Dot(d, v), p.Length > 3 ? p[3] : -1 }); }
            return res;
        }

        /// <summary>
        /// Бүдүүвч: хэрчмийн чиглэлийг хадгалж уртыг шахна, хамгийн урт хэрчмийг хэвтээ болгоно.  Буцаана: цэгүүд (y дээш) ба хэрчим бүрийн бодит урт.
        /// </summary>
        public static List<double[]> Schematic(IList<double[]> p2, out List<double> lengths)
        {
            lengths = new List<double>();
            var pts = new List<double[]>();
            if (p2 == null || p2.Count < 2) return pts;
            var dirs = new List<double[]>();
            for (int i = 1; i < p2.Count; i++)
            {
                double dx = p2[i][0] - p2[i - 1][0], dy = p2[i][1] - p2[i - 1][1], l = Math.Sqrt(dx * dx + dy * dy);
                if (l < 1e-6) continue;
                dirs.Add(new[] { dx / l, dy / l, p2[i].Length > 2 ? p2[i][2] : -1 });
                lengths.Add(l);
            }
            if (dirs.Count == 0) return pts;
            double pow = dirs.Count > MaxSchematicSegs ? 1 : Pow;
            int big = 0;
            for (int i = 1; i < lengths.Count; i++) if (lengths[i] > lengths[big] + 1e-6) big = i;
            double ca = dirs[big][0], sa = dirs[big][1];
            double x = 0, y = 0;
            pts.Add(new[] { 0.0, 0 });
            for (int i = 0; i < dirs.Count; i++)
            {
                double l = Math.Pow(lengths[i], pow);
                // −α-аар эргүүлнэ: хамгийн урт хэрчим +x чиглэнэ.
                double rx = dirs[i][0] * ca + dirs[i][1] * sa, ry = -dirs[i][0] * sa + dirs[i][1] * ca;
                x += rx * l; y += ry * l;
                pts.Add(new[] { x, y, dirs[i][2] });
            }
            return pts;
        }

        /// <summary>
        /// Нүдэнд багтаасан дүрс: <paramref name="w"/> × <paramref name="h"/> пиксел, захаас бичээсийн зай үлдээнэ.  Хэрчмийн уртыг 5 мм-ээр бүхэлтгэж бичнэ;
        /// давхцах бичээсээс уртынх нь үлдэнэ (бүх хэмжээ «Хэсгийн хэмжээ» баганад бий).
        /// </summary>
        public static Sketch Build(IList<double[]> p3, double w, double h)
        {
            var sk = new Sketch();
            List<double[]> pts = Schematic(Flatten(p3), out List<double> lens);
            if (pts.Count < 2) return sk;
            const double mx = 30, my = 15, lw = 40, lh = 11;
            double x0 = pts.Min(p => p[0]), x1 = pts.Max(p => p[0]), y0 = pts.Min(p => p[1]), y1 = pts.Max(p => p[1]);
            double bw = Math.Max(1e-9, x1 - x0), bh = Math.Max(1e-9, y1 - y0);
            double aw = Math.Max(10, w - 2 * mx), ah = Math.Max(6, h - 2 * my);
            double s = Math.Min(aw / bw, ah / bh);
            // Шулуун саваа (өндөр 0): өргөнөөр нь.
            if (y1 - y0 < 1e-6) s = aw / bw;
            double ox = (w - (x1 - x0) * s) / 2, oy = (h - (y1 - y0) * s) / 2;
            foreach (double[] p in pts) sk.Line.Add(new[] { ox + (p[0] - x0) * s, oy + (y1 - p[1]) * s });
            if (lens.Count > MaxSchematicSegs) return sk;

            double cx = sk.Line.Average(p => p[0]), cy = sk.Line.Average(p => p[1]);
            var placed = new List<double[]>();
            foreach (int i in Enumerable.Range(0, lens.Count).OrderByDescending(k => lens[k]))
            {
                double show = pts[i + 1][2] < 0 ? lens[i] : pts[i + 1][2];
                if (show <= 0) continue;
                double[] a = sk.Line[i], b = sk.Line[i + 1];
                double mxp = (a[0] + b[0]) / 2, myp = (a[1] + b[1]) / 2, dx = b[0] - a[0], dy = b[1] - a[1], l = Math.Sqrt(dx * dx + dy * dy);
                if (l < 1e-9) continue;
                double nx = -dy / l, ny = dx / l;
                double side = (mxp - cx) * nx + (myp - cy) * ny;
                if (side < -1e-6 || (Math.Abs(side) <= 1e-6 && ny > 0)) { nx = -nx; ny = -ny; }
                // Хэвтээ хэрчимд бичээс дээр/доор (өндрийн тал), босоо хэрчимд хажууд (өргөний тал).
                double off = 3 + Math.Abs(nx) * lw / 2 + Math.Abs(ny) * lh / 2;
                double lx = mxp + nx * off, ly = myp + ny * off;
                lx = Math.Max(lw / 2, Math.Min(w - lw / 2, lx));
                ly = Math.Max(lh / 2, Math.Min(h - lh / 2, ly));
                var r = new[] { lx - lw / 2, ly - lh / 2, lx + lw / 2, ly + lh / 2 };
                if (placed.Any(q => r[0] < q[2] - 6 && r[2] > q[0] + 6 && r[1] < q[3] - 1 && r[3] > q[1] + 1)) continue;
                placed.Add(r);
                sk.Labels.Add(new Label { X = lx, Y = ly, Text = (Math.Round(show / 5) * 5).ToString("0", CultureInfo.InvariantCulture) });
            }
            return sk;
        }
    }
}
