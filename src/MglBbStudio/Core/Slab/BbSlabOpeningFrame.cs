using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace MglBb.Core
{
    /// <summary>Нээлхийн хүрээлэх шулуун саваа — нэг чигийн тохиргоо.</summary>
    public sealed class BbOpeningStraight
    {
        public bool Create = true;
        /// <summary>Нээлхийн ирмэгээс эхний саваа хүртэл (мм).</summary>
        public double Offset = 50;
        public int D = 12;
        /// <summary>Нээлхийн булангаас цааш гаргах (анкер) урт (мм).</summary>
        public double Anchor = 500;
        /// <summary>Нэг талд хэдэн мөр, мөр хоорондын зай.</summary>
        public int Rows = 1;
        public double RowStep = 100;
        /// <summary>Үндсэн торны саваатай давхцвал зайлуулах.</summary>
        public bool Shift = true;
    }

    /// <summary>Нээлхийн ирмэгийн П хэлбэрийн саваа — нэг чигийн тохиргоо.</summary>
    public sealed class BbOpeningU
    {
        public bool Create = true;
        public int D = 10;
        /// <summary>Ирмэгийн дагуух алхам (мм).</summary>
        public double Step = 200;
        /// <summary>Хэвтээ хөлийн урт (нээлхийн нүүрнээс хучилт руу, мм).</summary>
        public double Leg = 400;
    }

    /// <summary>«Хучилтын нүхний хүчитгэл» хэрэгслийн тохиргоо (хэрэглэгч 2026-11-24, ОРӨ «Армирование плит → Обрамление отверстий» цонхыг үзүүлж).</summary>
    public sealed class BbOpeningFrameSettings
    {
        /// <summary>X = X тэнхлэгийн дагуух саваа (нээлхийн доод / дээд талд), Y = Y-ийн дагуух (зүүн / баруун талд).</summary>
        public BbOpeningStraight SX = new BbOpeningStraight(), SY = new BbOpeningStraight();
        /// <summary>П саваа: X = хөл нь X-ийн дагуу (нээлхийн зүүн / баруун нүүрэнд), Y = хөл нь Y-ийн дагуу (доод / дээд нүүрэнд).</summary>
        public BbOpeningU UX = new BbOpeningU(), UY = new BbOpeningU();
        /// <summary>Шулуун савааг доод ба дээд үе хоёуланд.</summary>
        public bool BothLayers = true;
        /// <summary>Өмнө энэ хэрэгслээр (эсвэл хуучин «ХҮЧИТГЭЛ») үүсгэсэн тухайн нээлхийн хүчитгэлийг устгаж шинээр хийнэ.</summary>
        public bool DeleteOld = true;
        /// <summary>Хоёр тал нь үүнээс жижиг нээлхийг хүчитгэхгүй (мм).</summary>
        public double MinSide = 200;
        /// <summary>Хучилтын зах / өөр нээлхий хүртэлх хамгаалалт (мм).</summary>
        public double Cover = 25;

        /// <summary>Зангуурын урт ойролцоогоор 40·d (A500, B25; СП 63.13330 — инженер шалгана), 50 мм-ээр дээш бүхэлчилнэ.</summary>
        public static double AnchorFor(int d) => Math.Max(300, Math.Ceiling(40.0 * d / 50) * 50);

        public string Save()
        {
            var sb = new StringBuilder();
            Action<string, object> W = (k, v) => sb.AppendLine(k + "=" + Convert.ToString(v, CultureInfo.InvariantCulture));
            foreach (var kv in new[] { new { K = "sx", S = SX }, new { K = "sy", S = SY } })
            {
                W(kv.K + ".create", kv.S.Create ? 1 : 0); W(kv.K + ".offset", kv.S.Offset); W(kv.K + ".d", kv.S.D); W(kv.K + ".anchor", kv.S.Anchor);
                W(kv.K + ".rows", kv.S.Rows); W(kv.K + ".rowstep", kv.S.RowStep); W(kv.K + ".shift", kv.S.Shift ? 1 : 0);
            }
            foreach (var kv in new[] { new { K = "ux", U = UX }, new { K = "uy", U = UY } })
            {
                W(kv.K + ".create", kv.U.Create ? 1 : 0); W(kv.K + ".d", kv.U.D); W(kv.K + ".step", kv.U.Step); W(kv.K + ".leg", kv.U.Leg);
            }
            W("both", BothLayers ? 1 : 0); W("deleteold", DeleteOld ? 1 : 0); W("minside", MinSide); W("cover", Cover);
            return sb.ToString();
        }

        public static BbOpeningFrameSettings Load(string text)
        {
            var s = new BbOpeningFrameSettings();
            if (string.IsNullOrWhiteSpace(text)) return s;
            foreach (string line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double x);
                bool b = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
                BbOpeningStraight st = k.StartsWith("sx.") ? s.SX : k.StartsWith("sy.") ? s.SY : null;
                BbOpeningU u = k.StartsWith("ux.") ? s.UX : k.StartsWith("uy.") ? s.UY : null;
                string f = eq > 3 && (st != null || u != null) ? k.Substring(3) : k;
                if (st != null)
                    switch (f) { case "create": st.Create = b; break; case "offset": st.Offset = x; break; case "d": st.D = (int)x; break; case "anchor": st.Anchor = x; break; case "rows": st.Rows = Math.Max(1, (int)x); break; case "rowstep": st.RowStep = x; break; case "shift": st.Shift = b; break; }
                else if (u != null)
                    switch (f) { case "create": u.Create = b; break; case "d": u.D = (int)x; break; case "step": u.Step = x; break; case "leg": u.Leg = x; break; }
                else
                    switch (k) { case "both": s.BothLayers = b; break; case "deleteold": s.DeleteOld = b; break; case "minside": s.MinSide = x; break; case "cover": s.Cover = x; break; }
            }
            return s;
        }
    }

    /// <summary>Хучилтын нээлхий (локал мм): хүрээлэх тэгш өнцөгт, дугуй эсэх, хананы дэргэдэх ховил эсэх.</summary>
    public sealed class BbSlabHole
    {
        public List<double[]> Loop = new List<double[]>();
        public double X0, Y0, X1, Y1;
        public bool Round, Notch;
        public bool On = true;
        public double W => X1 - X0;
        public double H => Y1 - Y0;
        public string Name => Round ? "D" + Math.Round(Math.Max(W, H)).ToString("0") : Math.Round(W).ToString("0") + "x" + Math.Round(H).ToString("0") + (Notch ? " (ирмэг)" : "");
        public string Key => Math.Round(X0) + "," + Math.Round(Y0) + "," + Math.Round(X1) + "," + Math.Round(Y1);

        public static BbSlabHole Of(List<double[]> loop, bool round = false, bool notch = false)
        {
            return new BbSlabHole { Loop = loop, X0 = loop.Min(q => q[0]), Y0 = loop.Min(q => q[1]), X1 = loop.Max(q => q[0]), Y1 = loop.Max(q => q[1]), Round = round, Notch = notch };
        }
    }

    /// <summary>Нээлхийн хүчитгэлийн нэг саваа / олонлог (локал мм).</summary>
    public sealed class BbOpeningBar
    {
        /// <summary>true = П саваа (босоо хавтгайд), false = шулуун.</summary>
        public bool U;
        /// <summary>Шулуун: савааны чиг X эсэх.  П: хөлийн чиг X эсэх.</summary>
        public bool AlongX;
        /// <summary>Шулуун: дээд үе эсэх.</summary>
        public bool Top;
        public int D;
        /// <summary>Шулуун: дагуу координат [A0, A1]; хөндлөн C.  П: нүүрний (босоо хэсгийн) дагуу координат A0, хөлийн төгсгөл A1; эхний савааны хөндлөн C.</summary>
        public double A0, A1, C;
        public int Count = 1;
        public double Step;
        public string Hole;
    }

    /// <summary>
    /// Нээлхийн хүрээлэх хүчитгэлийн тооцоо (Revit-гүй).  Шулуун саваа: нээлхийн тал бүрийн гадна, талтай зэрэгцээ, булангаас <see cref="BbOpeningStraight.Anchor"/>
    /// гаргана (хучилтын зах / өөр нээлхийд тулбал хамгаалалтаар тасарна); мөр бүр нэг саваа.  П саваа: нээлхийн нүүрэнд босоо, хоёр хөл нь хучилт руу.
    /// Дугуй нээлхийд — хүрээлэх квадратаар шулуун саваа (П саваа хийхгүй).
    /// </summary>
    public static class BbSlabOpeningFrame
    {
        static bool In(List<double[]> poly, double x, double y)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i][1] > y) != (poly[j][1] > y) && x < (poly[j][0] - poly[i][0]) * (y - poly[i][1]) / (poly[j][1] - poly[i][1]) + poly[i][0]) c = !c;
            return c;
        }

        /// <summary>Шугам (alongX: y = c; үгүй бол x = c) дээр m цэгийг агуулсан бетоны хэрчим.</summary>
        internal static bool Span(List<double[]> outer, IList<List<double[]>> holes, bool alongX, double c, double m, out double lo, out double hi)
        {
            lo = double.MinValue; hi = double.MaxValue;
            double px = alongX ? m : c, py = alongX ? c : m;
            if (!In(outer, px, py) || holes.Any(h => In(h, px, py))) return false;
            foreach (List<double[]> l in new[] { outer }.Concat(holes))
                for (int i = 0; i < l.Count; i++)
                {
                    double[] a = l[i], b = l[(i + 1) % l.Count];
                    double a0 = alongX ? a[1] : a[0], b0 = alongX ? b[1] : b[0];
                    if ((a0 > c) == (b0 > c)) continue;
                    double a1 = alongX ? a[0] : a[1], b1 = alongX ? b[0] : b[1];
                    double s = a1 + (b1 - a1) * (c - a0) / (b0 - a0);
                    if (s < m) lo = Math.Max(lo, s); else hi = Math.Min(hi, s);
                }
            return lo > double.MinValue && hi < double.MaxValue;
        }

        /// <summary>c-г үндсэн торны саваанаас (mains) <paramref name="clear"/>-ээс ойр бол нээлхийгээс холдуулж (sgn чигт) зайлуулна.</summary>
        public static double Shift(double c, int sgn, IList<double> mains, double clear)
        {
            if (mains == null || mains.Count == 0) return c;
            for (int it = 0; it < 20; it++)
            {
                double hit = double.NaN;
                foreach (double m in mains) if (Math.Abs(c - m) < clear - 1e-6) { hit = m; break; }
                if (double.IsNaN(hit)) return c;
                c = hit + sgn * clear;
            }
            return c;
        }

        /// <param name="outer">Нээлхийг агуулах хучилтын гадна хүрээ.</param>
        /// <param name="holes">Хучилтын бүх нээлхий (тасалт, бетон шалгахад).</param>
        /// <param name="mains">(alongX, top) → үндсэн торны саваануудын хөндлөн координат; шилжүүлэлтэд.</param>
        /// <param name="mainD">(top) → үндсэн торны голч.</param>
        public static List<BbOpeningBar> Plan(List<double[]> outer, IList<List<double[]>> holes, BbSlabHole h, BbOpeningFrameSettings s,
            Func<bool, bool, IList<double>> mains = null, Func<bool, int> mainD = null, List<string> warnings = null)
        {
            var res = new List<BbOpeningBar>();
            if (outer == null || h == null || (h.W < s.MinSide && h.H < s.MinSide)) return res;
            foreach (bool alongX in new[] { true, false })
            {
                BbOpeningStraight st = alongX ? s.SX : s.SY;
                if (!st.Create || st.D <= 0) continue;
                // alongX: нээлхийн доод (y0, −) ба дээд (y1, +) талд; үгүй бол зүүн (x0, −) ба баруун (x1, +).
                foreach (int sgn in new[] { -1, 1 })
                {
                    double edge = alongX ? (sgn < 0 ? h.Y0 : h.Y1) : (sgn < 0 ? h.X0 : h.X1);
                    double a = (alongX ? h.X0 : h.Y0) - st.Anchor, b = (alongX ? h.X1 : h.Y1) + st.Anchor, mid = alongX ? (h.X0 + h.X1) / 2 : (h.Y0 + h.Y1) / 2;
                    foreach (bool top in s.BothLayers ? new[] { false, true } : new[] { false })
                    {
                        double clear = ((mainD?.Invoke(top) ?? 12) + st.D) / 2.0 + 10;
                        double prev = double.NaN;
                        for (int k = 0; k < Math.Max(1, st.Rows); k++)
                        {
                            double c = edge + sgn * (st.Offset + k * st.RowStep);
                            if (!double.IsNaN(prev) && sgn * (c - prev) < clear) c = prev + sgn * clear;
                            if (st.Shift) c = Shift(c, sgn, mains?.Invoke(alongX, top), clear);
                            prev = c;
                            if (!Span(outer, holes, alongX, c, mid, out double lo, out double hi)) { warnings?.Add("Нээлхий " + h.Name + ": " + (alongX ? "X" : "Y") + " чигийн саваа бетонд багтсангүй."); break; }
                            double a1 = Math.Max(a, lo + s.Cover), b1 = Math.Min(b, hi - s.Cover);
                            if (b1 - a1 < Math.Max(300, 0.6 * (alongX ? h.W : h.H))) { warnings?.Add("Нээлхий " + h.Name + ": хүчитгэлийн саваа хэт богино — алгасав."); break; }
                            res.Add(new BbOpeningBar { AlongX = alongX, Top = top, D = st.D, A0 = Math.Round(a1), A1 = Math.Round(b1), C = Math.Round(c, 1), Hole = h.Name });
                        }
                    }
                }
            }
            if (h.Round) return res;
            foreach (bool alongX in new[] { true, false })
            {
                BbOpeningU u = alongX ? s.UX : s.UY;
                if (!u.Create || u.D <= 0 || u.Step <= 0) continue;
                // alongX: хөл нь X-ийн дагуу — нээлхийн зүүн (x0, хөл −X) ба баруун (x1, хөл +X) нүүрэнд, Y-ийн дагуу тархана.
                double c0 = (alongX ? h.Y0 : h.X0) + 50, c1 = (alongX ? h.Y1 : h.X1) - 50;
                if (c1 - c0 < 0) continue;
                int n = (int)Math.Floor((c1 - c0) / u.Step + 1e-6) + 1;
                double first = (c0 + c1) / 2 - (n - 1) * u.Step / 2;
                foreach (int sgn in new[] { -1, 1 })
                {
                    double face = alongX ? (sgn < 0 ? h.X0 : h.X1) : (sgn < 0 ? h.Y0 : h.Y1);
                    double fa = face + sgn * s.Cover;
                    double mid = (c0 + c1) / 2;
                    // Нүүрний цаана бетон байх ёстой (хучилтын захтай нийлсэн тал биш).
                    if (!Span(outer, holes, alongX, mid, fa + sgn * 5, out double lo, out double hi)) continue;
                    double end = sgn < 0 ? Math.Max(fa - u.Leg, lo + s.Cover) : Math.Min(fa + u.Leg, hi - s.Cover);
                    if (Math.Abs(end - fa) < 100) continue;
                    res.Add(new BbOpeningBar { U = true, AlongX = alongX, D = u.D, A0 = Math.Round(fa), A1 = Math.Round(end), C = Math.Round(first, 1), Count = n, Step = u.Step, Hole = h.Name });
                }
            }
            return res;
        }
    }
}
