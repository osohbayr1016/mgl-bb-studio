using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Тэгш өнцөгт (мм, баганын локал XY).</summary>
    public sealed class BbHcRect
    {
        public double X0, Y0, X1, Y1;
        public double W { get { return X1 - X0; } }
        public double H { get { return Y1 - Y0; } }
        public bool AlongX { get { return W >= H; } }
        public bool Contains(double x, double y, double tol = 0) { return x > X0 + tol && x < X1 - tol && y > Y0 + tol && y < Y1 - tol; }
    }

    /// <summary>Нэг босоо саваа: огтлол дахь байр, диаметр, зам (локал x, y, z мм — z = баганын ёроолоос).</summary>
    public sealed class BbHcBar
    {
        public double X, Y;
        public int D;
        /// <summary>Хомутын булан / гар огтлолцлын булан (том диаметр, дээд түвшний залгаас).</summary>
        public bool Corner;
        /// <summary>Залгаасны хэсэгт дотогш шилжих чиг (нэгж вектор).</summary>
        public double NX, NY;
        public List<double[]> Path = new List<double[]>();
    }

    /// <summary>C хомут: огтлол дахь хоёр үзүүр (гарын зузааныг хөндлөн).</summary>
    public sealed class BbHcPin { public double X0, Y0, X1, Y1; }

    /// <summary>Хомутын бүс: доод хомутын z, тоо, алхам (дээш).</summary>
    public sealed class BbHcZone { public double Z0, Spacing; public int Count; }

    public sealed class BbHiddenColInput
    {
        /// <summary>Огтлолын контур (тэгш өнцөгт эвдэрсэн шугам, мм).</summary>
        public List<double[]> Outline = new List<double[]>();
        public double Height;
        public bool ContinuesAbove, HasBelow;
        /// <summary>Дээд зангилааны (хучилт) зузаан, мм — дээд хомут түүний доор.</summary>
        public double Joint = 200;
        /// <summary>
        /// Доор нь суурь (хавтан суурь) байвал: баганын ёроолоос доош хөлний түвшин хүртэлх зай, мм (суурийн ёроол + 130 — B блокийн ДБГ); 0 = хөлгүй.
        /// </summary>
        public double FootDepth;
    }

    /// <summary>
    /// Далд баганын арматурын тохиргоо.  Анхны утгууд B блокийн (бүрэн цутгамал, «AI суралц» 2026-11-21) инженерийн загвараас: булан Ø22, завсар Ø18,
    /// хомут Ø10 (төгсгөлд 100, дунд 200), C хомут Ø8 а=400.  Зөрүүлгийн урт — АЛБОМООР (хэрэглэгч: «Альбомоор үлдээ»), дуудагч тооцож өгнө.
    /// </summary>
    public sealed class BbHiddenColPreset
    {
        public int CornerD = 22, MidD = 18, TieD = 10, PinD = 8;
        /// <summary>Хамгаалалтын үе — хомутын гадна нүүр хүртэл.</summary>
        public double Cover = 20;
        /// <summary>Нэг тал дагуух зэргэлдээ савааны хамгийн их зай (тэнхлэгээс тэнхлэг).</summary>
        public double MaxSpacing = 220;
        public double DenseStep = 100, NormalStep = 200, PinStep = 400, FirstTie = 60;
        public double LapCorner = 1200, LapMid = 1000;
        /// <summary>Булангийн савааны залгаасны түвшин (шалнаас дээш); 0 = завсрын савааны зөрүүлгийн урт (100-д дээш тэгшилсэн).</summary>
        public double Stagger = 0;
        public double CrankLen = 500, TopCover = 30;
        /// <summary>Суурийн доторх L хөлний урт (гадагш), мм; суурь доторх хомутын алхам.</summary>
        public double FootLen = 250, FootTieStep = 100;
        /// <summary>Зөрүүлгийн уртыг тооцох диаметр (дээд давхрын саваа жижиг бол түүнийх); 0 = өөрийн диаметр.</summary>
        public int LapCornerD = 0, LapMidD = 0;
    }

    public sealed class BbHiddenColRebar
    {
        public List<BbHcRect> Arms = new List<BbHcRect>();
        /// <summary>Битүү хомутын тэнхлэг (гар бүрд нэг).</summary>
        public List<BbHcRect> Hoops = new List<BbHcRect>();
        public List<BbHcBar> Bars = new List<BbHcBar>();
        public List<BbHcPin> Pins = new List<BbHcPin>();
        public List<BbHcZone> Zones = new List<BbHcZone>();
        public BbHcZone PinZone;
        public List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Далд багана (цутгамал ханын уулзвар дахь Г / Т / + хэлбэрийн багана) — Revit-гүй тооцоо.  Ердийн тэгш өнцөгт баганын
    /// <c>BbColumnRebarPlan</c>-аас БҮРЭН ТУСДАА (хэрэглэгч 2026-11-21: «өмнө хийсэн баганын арматурчлалыг эвдэх эрсдэлтэй, тусдаа байлгаарай»).
    /// Огтлолыг хамгийн том тэгш өнцөгтүүдэд («гар») задалж: гар бүрд нэг битүү хомут; хомутын булан ба гаруудын огтлолцлын буланд том саваа,
    /// урт талын завсарт жижиг саваа; завсрын хос савааг C хомутаар холбоно.
    /// </summary>
    public static class BbHiddenColPlan
    {
        const double Tol = 1.0;

        static List<double> Distinct(IEnumerable<double> v)
        {
            var r = new List<double>();
            foreach (double x in v.OrderBy(a => a)) if (r.Count == 0 || x - r[r.Count - 1] > Tol) r.Add(x);
            return r;
        }

        static bool Inside(List<double[]> poly, double x, double y)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i][1] > y) != (poly[j][1] > y) && x < (poly[j][0] - poly[i][0]) * (y - poly[i][1]) / (poly[j][1] - poly[i][1]) + poly[i][0]) c = !c;
            return c;
        }

        /// <summary>Контур тэгш өнцөгт эвдэрсэн шугам уу (тал бүр X эсвэл Y тэнхлэгтэй зэрэгцээ).</summary>
        public static bool IsRectilinear(List<double[]> o)
        {
            if (o == null || o.Count < 4) return false;
            for (int i = 0; i < o.Count; i++)
            {
                double[] a = o[i], b = o[(i + 1) % o.Count];
                if (Math.Abs(a[0] - b[0]) > Tol && Math.Abs(a[1] - b[1]) > Tol) return false;
            }
            return true;
        }

        /// <summary>Контурын доторх хамгийн том (өөр тэгш өнцөгтөд багтаагүй) тэгш өнцөгтүүд.</summary>
        public static List<BbHcRect> Arms(List<double[]> outline)
        {
            var res = new List<BbHcRect>();
            if (!IsRectilinear(outline)) return res;
            List<double> xs = Distinct(outline.Select(p => p[0])), ys = Distinct(outline.Select(p => p[1]));
            int nx = xs.Count - 1, ny = ys.Count - 1;
            if (nx < 1 || ny < 1) return res;
            var cell = new bool[nx, ny];
            for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++) cell[i, j] = Inside(outline, (xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2);
            var all = new List<int[]>();
            for (int i0 = 0; i0 < nx; i0++) for (int i1 = i0; i1 < nx; i1++) for (int j0 = 0; j0 < ny; j0++) for (int j1 = j0; j1 < ny; j1++)
            {
                bool ok = true;
                for (int i = i0; i <= i1 && ok; i++) for (int j = j0; j <= j1 && ok; j++) ok = cell[i, j];
                if (ok) all.Add(new[] { i0, i1, j0, j1 });
            }
            foreach (int[] r in all)
            {
                if (all.Any(q => q != r && q[0] <= r[0] && q[1] >= r[1] && q[2] <= r[2] && q[3] >= r[3])) continue;
                res.Add(new BbHcRect { X0 = xs[r[0]], X1 = xs[r[1] + 1], Y0 = ys[r[2]], Y1 = ys[r[3] + 1] });
            }
            return res.OrderByDescending(r => r.W * r.H).ThenBy(r => r.X0).ThenBy(r => r.Y0).ToList();
        }

        static double CeilTo(double v, double step) { return Math.Ceiling(v / step - 1e-9) * step; }

        public static BbHiddenColRebar Plan(BbHiddenColInput c, BbHiddenColPreset p)
        {
            var res = new BbHiddenColRebar();
            if (!IsRectilinear(c.Outline)) { res.Warnings.Add("Огтлол тэгш өнцөгт хэсгүүдээс тогтоогүй (ташуу тал) — далд баганын арматур үүсгэхгүй."); return res; }
            res.Arms = Arms(c.Outline);
            if (res.Arms.Count == 0) { res.Warnings.Add("Огтлолыг тэгш өнцөгтөд задалж чадсангүй."); return res; }
            if (res.Arms.Count > 4) res.Warnings.Add("Огтлол " + res.Arms.Count + " хэсэгтэй — үр дүнг шалгана уу.");

            double hc = p.Cover + p.TieD / 2.0;                       // хомутын тэнхлэг нүүрнээс
            foreach (BbHcRect a in res.Arms)
            {
                if (Math.Min(a.W, a.H) < 2 * hc + p.TieD + 2 * p.CornerD + 20) { res.Warnings.Add("Гар " + Math.Round(a.W) + "×" + Math.Round(a.H) + " хэт нарийн — хомут багтахгүй, алгаслаа."); continue; }
                res.Hoops.Add(new BbHcRect { X0 = a.X0 + hc, Y0 = a.Y0 + hc, X1 = a.X1 - hc, Y1 = a.Y1 - hc });
            }
            if (res.Hoops.Count == 0) return res;

            // ── саваа: хомут бүрийн урт талын дагуух «зангилаа» (өөрийн булан + бусад хомуттай огтлолцсон булан), завсарт MaxSpacing-аар
            var bars = new List<BbHcBar>();
            Action<double, double, int, bool, double, double> add = (x, y, d, corner, nx, ny) =>
            {
                BbHcBar e = bars.FirstOrDefault(b => Math.Abs(b.X - x) < 30 && Math.Abs(b.Y - y) < 30);
                if (e != null) { if (corner && !e.Corner) { e.Corner = true; e.D = d; } return; }
                bars.Add(new BbHcBar { X = x, Y = y, D = d, Corner = corner, NX = nx, NY = ny });
            };
            foreach (BbHcRect h in res.Hoops)
            {
                bool ax = h.AlongX;
                double off = p.TieD / 2.0 + p.CornerD / 2.0, offM = p.TieD / 2.0 + p.MidD / 2.0;
                double s0 = ax ? h.X0 : h.Y0, s1 = ax ? h.X1 : h.Y1;       // урт тэнхлэг
                double t0 = ax ? h.Y0 : h.X0, t1 = ax ? h.Y1 : h.X1;       // зузааны тэнхлэг
                var nodes = new List<double> { s0 + off, s1 - off };
                foreach (BbHcRect q in res.Hoops)
                {
                    if (q == h) continue;
                    double q0 = ax ? q.X0 : q.Y0, q1 = ax ? q.X1 : q.Y1, r0 = ax ? q.Y0 : q.X0, r1 = ax ? q.Y1 : q.X1;
                    if (r1 < t0 - Tol || r0 > t1 + Tol) continue;         // зузаанаар давхцаагүй
                    foreach (double v in new[] { q0 + off, q1 - off }) if (v > s0 + off + 30 && v < s1 - off - 30) nodes.Add(v);
                }
                nodes = Distinct(nodes);
                foreach (bool low in new[] { true, false })
                {
                    double tc = low ? t0 + off : t1 - off, tm = low ? t0 + offM : t1 - offM, nrm = low ? 1 : -1;
                    foreach (double s in nodes)
                        add(ax ? s : tc, ax ? tc : s, p.CornerD, true, ax ? 0 : nrm, ax ? nrm : 0);
                    for (int i = 0; i + 1 < nodes.Count; i++)
                    {
                        double gap = nodes[i + 1] - nodes[i];
                        if (gap <= p.MaxSpacing + Tol) continue;
                        // Өөр гарын ДОТОР (бетоны нүүрнээс хол) таарсан хэрчимд завсрын саваа хэрэггүй.
                        double mid = (nodes[i] + nodes[i + 1]) / 2;
                        double mx = ax ? mid : tm, my = ax ? tm : mid;
                        if (res.Arms.Any(a => a.Contains(mx, my, hc + 30))) continue;
                        int n = (int)Math.Ceiling(gap / p.MaxSpacing - 1e-9) - 1;
                        for (int k = 1; k <= n; k++)
                        {
                            double s = nodes[i] + gap * k / (n + 1);
                            add(ax ? s : tm, ax ? tm : s, p.MidD, false, ax ? 0 : nrm, ax ? nrm : 0);
                        }
                    }
                }
                // C хомут: энэ хомутын урт талын завсрын хос саваа бүрд (зузааныг хөндлөн)
                foreach (BbHcBar b in bars.Where(b => !b.Corner).ToList())
                {
                    double s = ax ? b.X : b.Y, t = ax ? b.Y : b.X;
                    if (s < s0 || s > s1 || Math.Abs(t - (t0 + offM)) > 2) continue;
                    if (!bars.Any(o => !o.Corner && Math.Abs((ax ? o.X : o.Y) - s) < 2 && Math.Abs((ax ? o.Y : o.X) - (t1 - offM)) < 2)) continue;
                    double e = p.TieD / 2.0 + p.PinD / 2.0;
                    // C хомутын шулуун хэсэг савааны ХАЖУУГААР өнгөрнө (тэнхлэгээр нь биш): нэг тэнхлэгт тавихад Revit савааг 13 мм түлхэж байв (B блок дээр хэмжсэн).
                    double sp = s + (p.MidD + p.PinD) / 2.0;
                    res.Pins.Add(ax ? new BbHcPin { X0 = sp, Y0 = t0 - e, X1 = sp, Y1 = t1 + e } : new BbHcPin { X0 = t0 - e, Y0 = sp, X1 = t1 + e, Y1 = sp });
                }
            }
            res.Pins = res.Pins.GroupBy(q => Math.Round(q.X0) + "|" + Math.Round(q.Y0) + "|" + Math.Round(q.X1) + "|" + Math.Round(q.Y1)).Select(g => g.First()).ToList();

            // ── босоо зам: завсрын саваа шалнаас, булангийн саваа Stagger-ээс; дээшээ зөрүүлгийн уртаар гарч, гарах хэсэг нь дотогш шилжинэ
            double stagger = p.Stagger > 0 ? p.Stagger : CeilTo(p.LapMid, 100);
            if (stagger + p.LapCorner > c.Height && c.ContinuesAbove) res.Warnings.Add("Давхрын өндөр " + Math.Round(c.Height) + " мм — хоёр түвшний залгаас багтахгүй байж болно.");
            foreach (BbHcBar b in bars)
            {
                double z0 = c.HasBelow && b.Corner ? stagger : 0;
                if (!c.HasBelow) z0 = 50;
                bool foot = !c.HasBelow && c.FootDepth > 0;
                // Суурийн гаргалгаа (B блок ДБГ): суурийн ёроол хүртэл бууж гадагш L хөл — хөл нь баганын төвөөс холдох чиг (NX, NY нь дотогш).
                if (foot)
                {
                    z0 = -c.FootDepth;
                    b.Path.Add(new[] { b.X - b.NX * p.FootLen, b.Y - b.NY * p.FootLen, z0 });
                }
                if (!c.ContinuesAbove)
                {
                    b.Path.Add(new[] { b.X, b.Y, z0 });
                    b.Path.Add(new[] { b.X, b.Y, c.Height - p.TopCover });
                    continue;
                }
                double top = c.Height + (b.Corner ? stagger + p.LapCorner : p.LapMid);
                double sh = b.D + 7;                                    // B блок: Ø18 → 25 мм
                double jx = b.X + b.NX * sh, jy = b.Y + b.NY * sh;
                b.Path.Add(new[] { b.X, b.Y, z0 });
                b.Path.Add(new[] { b.X, b.Y, c.Height - p.CrankLen });
                b.Path.Add(new[] { jx, jy, c.Height });
                b.Path.Add(new[] { jx, jy, top });
            }
            res.Bars = bars.OrderByDescending(b => b.Corner).ThenBy(b => b.X).ThenBy(b => b.Y).ToList();

            // ── хомутын бүс: доод / дээд нягт бүс = H / 3.5 (100-д доош), дунд NormalStep (B блок: 4200 → 13 + 7 + 13; 3300 → 10 + 5 + 10)
            double zTop = c.Height - c.Joint - 40;
            double dense = Math.Max(p.DenseStep * 3, Math.Floor(c.Height / 3.5 / 100 + 1e-9) * 100);
            if (zTop - p.FirstTie < 2 * dense + p.NormalStep)
            {
                int n = Math.Max(2, (int)Math.Floor((zTop - p.FirstTie) / p.DenseStep + 1e-9) + 1);
                res.Zones.Add(new BbHcZone { Z0 = p.FirstTie, Count = n, Spacing = p.DenseStep });
            }
            else
            {
                int nd = (int)Math.Round(dense / p.DenseStep) + 1;
                res.Zones.Add(new BbHcZone { Z0 = p.FirstTie, Count = nd, Spacing = p.DenseStep });
                double a = p.FirstTie + dense, b2 = zTop - dense, gap = b2 - a;
                int m = (int)Math.Floor(gap / p.NormalStep + 0.5) - 1;
                if (m >= 1)
                {
                    double span = (m - 1) * p.NormalStep;
                    res.Zones.Add(new BbHcZone { Z0 = a + (gap - span) / 2, Count = m, Spacing = p.NormalStep });
                }
                res.Zones.Add(new BbHcZone { Z0 = b2, Count = nd, Spacing = p.DenseStep });
            }
            if (!c.HasBelow && c.FootDepth > 0)
            {
                // Суурь дотор хомут тасрахгүй (B блок: Ø10-100 суурийн ёроол + 120-оос баганын ёроол хүртэл).
                double zb = -c.FootDepth + 120, ze = p.FirstTie - p.DenseStep;
                int nb = (int)Math.Floor((ze - zb) / p.FootTieStep + 1e-9) + 1;
                if (nb >= 2) res.Zones.Insert(0, new BbHcZone { Z0 = ze - (nb - 1) * p.FootTieStep, Count = nb, Spacing = p.FootTieStep });
            }
            if (res.Pins.Count > 0)
            {
                double pz = p.FirstTie + 300;
                res.PinZone = new BbHcZone { Z0 = pz, Count = Math.Max(1, (int)Math.Floor((zTop - pz) / p.PinStep + 1e-9) + 1), Spacing = p.PinStep };
            }
            return res;
        }
    }
}
