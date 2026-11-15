using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Хучилтын торон арматурын оролт (мм, хучилтын орон нутгийн X/Y — ирмэгүүд тэнхлэгийн дагуу).</summary>
    public sealed class BbSlabInput
    {
        /// <summary>Хүрээний гогцоонууд (гадна + нүх), орой бүр {x, y}.</summary>
        public List<List<double[]>> Loops = new List<List<double[]>>();
        public double Thickness = 160;
        public double CoverTop = 15, CoverBottom = 15, CoverSide = 25;
        public int BottomD = 12, TopD = 12;
        public double BottomStep = 200, TopStep = 200;
        /// <summary>Савааны дээд урт (үйлдвэрийн 11.7 м).</summary>
        public double StockMm = 11700;
        /// <summary>Давхцлын урт, d-ээр.</summary>
        public double LapD = 50;
        /// <summary>Дээд үеийн саваа тулгууртай ирмэгт доош нугарах хөл, d-ээр (0 = хөлгүй).</summary>
        public double TopLegD = 20;
        /// <summary>
        /// Ирмэгийн цаадах тулгуур (дамнуруу / хана) руу сунгах урт: (x, y) = ирмэг дээрх цэг, (dx, dy) = гадагш чиг → мм (0 = тулгуургүй).
        /// </summary>
        public Func<double, double, int, int, double> EdgeSupport;
    }

    /// <summary>Нэг олонлог: ижил саваа, <see cref="Count"/> ширхэг, <see cref="Step"/> алхмаар хөндлөн чигт.</summary>
    public sealed class BbSlabBarSet
    {
        public bool Top;
        /// <summary>true = саваа X дагуу (Y-ээр тархана).</summary>
        public bool AlongX;
        public int D;
        /// <summary>Савааны эхлэл / төгсгөл (дагуу координат) ба эхний савааны хөндлөн координат.</summary>
        public double A0, A1, Across0;
        public int Count;
        public double Step;
        /// <summary>Савааны тэнхлэгийн өндөр (хучилтын ёроолоос, мм).</summary>
        public double Z;
        /// <summary>Эхлэл / төгсгөлд доош нугарах хөл (мм; 0 = шулуун).</summary>
        public double Leg0, Leg1;
    }

    public sealed class BbSlabRebar
    {
        public readonly List<BbSlabBarSet> Sets = new List<BbSlabBarSet>();
        public readonly List<string> Warnings = new List<string>();
        /// <summary>Гадна давхаргын (ёроол / оройд ойр) саваа X дагуу эсэх.</summary>
        public bool OuterAlongX;
    }

    /// <summary>
    /// Хучилтын доод, дээд үеийн тэгш торон арматур (хэрэглэгч 2026-11-15: «доод үе Ф12 а=200, дээд үе Ф12 а=200»).
    /// Хүрээг оройн координатаар зурвасуудад хувааж (тэгш өнцөгт олон өнцөгт; нүхийг тойрно), зурвас бүрд савааг ирмэгээс ирмэг хүртэл;
    /// тулгууртай ирмэгт тулгуур руу сунгана (дээд үе доош хөлтэй); 11.7 м-ээс урт бол давхцалтай хэсгүүд, давхцлыг зэргэлдээ саваанд
    /// шилжүүлнэ (А / Б бүл, нэг огтлолд 50 %).  Богино талын дагуух саваа гадна давхаргад.
    /// </summary>
    public static class BbSlabRebarPlan
    {
        const double EdgeGap = 50;      // эхний саваа ирмэгээс
        const double SupportCover = 40; // тулгуурын цаад нүүрнээс

        public static BbSlabRebar Plan(BbSlabInput p)
        {
            var res = new BbSlabRebar();
            if (p.Loops.Count == 0 || p.Loops[0].Count < 3) { res.Warnings.Add("Хучилтын хүрээ тодорхойгүй."); return res; }
            double x0 = p.Loops.SelectMany(l => l).Min(q => q[0]), x1 = p.Loops.SelectMany(l => l).Max(q => q[0]);
            double y0 = p.Loops.SelectMany(l => l).Min(q => q[1]), y1 = p.Loops.SelectMany(l => l).Max(q => q[1]);
            res.OuterAlongX = (x1 - x0) <= (y1 - y0);
            if (p.Loops.Any(l => Enumerable.Range(0, l.Count).Any(i => { double[] a = l[i], b = l[(i + 1) % l.Count]; return Math.Abs(a[0] - b[0]) > 1 && Math.Abs(a[1] - b[1]) > 1; })))
                res.Warnings.Add("Хүрээнд ташуу / муруй ирмэг байна — тэр хэсэгт савааны уртыг зурвасын дундаар авсан, гараар шалгана.");
            foreach (bool top in new[] { false, true })
                foreach (bool alongX in new[] { true, false })
                {
                    int d = top ? p.TopD : p.BottomD;
                    double step = top ? p.TopStep : p.BottomStep;
                    if (d <= 0 || step <= 0) continue;
                    bool outer = alongX == res.OuterAlongX;
                    double z = top ? p.Thickness - p.CoverTop - d / 2.0 - (outer ? 0 : d) : p.CoverBottom + d / 2.0 + (outer ? 0 : d);
                    Layer(p, res, top, alongX, d, step, z);
                }
            return res;
        }

        static void Layer(BbSlabInput p, BbSlabRebar res, bool top, bool alongX, int d, double step, double z)
        {
            // Орон нутгийн (a = дагуу, c = хөндлөн).
            Func<double[], double> A = q => alongX ? q[0] : q[1], C = q => alongX ? q[1] : q[0];
            List<double> cs = p.Loops.SelectMany(l => l).Select(C).Select(v => Math.Round(v)).Distinct().OrderBy(v => v).ToList();
            for (int b = 0; b + 1 < cs.Count; b++)
            {
                double c0 = cs[b], c1 = cs[b + 1], cm = (c0 + c1) / 2;
                if (c1 - c0 < 2 * EdgeGap) continue;
                // Зурвасын дундах хөндлөн огтлол: дагуу чигийн огтлолцлууд (тэгш-сондгой).
                var hits = new List<double>();
                foreach (List<double[]> l in p.Loops)
                    for (int i = 0; i < l.Count; i++)
                    {
                        double[] u = l[i], v = l[(i + 1) % l.Count];
                        double cu = C(u), cv = C(v);
                        if ((cu <= cm) == (cv <= cm)) continue;
                        hits.Add(A(u) + (A(v) - A(u)) * (cm - cu) / (cv - cu));
                    }
                hits.Sort();
                int n = (int)Math.Floor((c1 - c0 - 2 * EdgeGap) / step) + 1;
                double first = c0 + (c1 - c0 - (n - 1) * step) / 2;
                for (int h = 0; h + 1 < hits.Count; h += 2)
                {
                    double a0 = hits[h], a1 = hits[h + 1];
                    if (a1 - a0 < 300) continue;
                    double s0 = Support(p, alongX, a0, cm, -1), s1 = Support(p, alongX, a1, cm, +1);
                    double e0 = s0 > 0 ? Math.Max(0, s0 - SupportCover) : -p.CoverSide, e1 = s1 > 0 ? Math.Max(0, s1 - SupportCover) : -p.CoverSide;
                    double leg = top ? Math.Round(p.TopLegD * d) : 0;
                    Run(p, res, top, alongX, d, step, z, a0 - e0, a1 + e1, first, n, s0 > 0 ? leg : 0, s1 > 0 ? leg : 0);
                }
            }
        }

        static double Support(BbSlabInput p, bool alongX, double a, double c, int sign)
        {
            if (p.EdgeSupport == null) return 0;
            return alongX ? p.EdgeSupport(a, c, sign, 0) : p.EdgeSupport(c, a, 0, sign);
        }

        /// <summary>Нэг урсгал (ирмэгээс ирмэг): багтвал нэг олонлог, эс бөгөөс давхцалтай хэсгүүд А / Б бүлээр.</summary>
        static void Run(BbSlabInput p, BbSlabRebar res, bool top, bool alongX, int d, double step, double z, double a0, double a1, double first, int n, double leg0, double leg1)
        {
            double L = a1 - a0, lap = Math.Round(p.LapD * d);
            double stock0 = p.StockMm - leg0, stock1 = p.StockMm - leg1;   // хөлтэй үзүүрийн хэсэгт хөлийн урт орно
            if (L + leg0 + leg1 <= p.StockMm)
            {
                res.Sets.Add(new BbSlabBarSet { Top = top, AlongX = alongX, D = d, A0 = a0, A1 = a1, Across0 = first, Count = n, Step = step, Z = z, Leg0 = leg0, Leg1 = leg1 });
                return;
            }
            List<double[]> pa = Pieces(L, p.StockMm, lap, stock0, stock1, false), pb = Pieces(L, p.StockMm, lap, stock0, stock1, true);
            int na = (n + 1) / 2, nb = n / 2;
            foreach (bool bFam in new[] { false, true })
            {
                List<double[]> ps = bFam ? pb : pa;
                int cnt = bFam ? nb : na;
                if (cnt == 0) continue;
                for (int i = 0; i < ps.Count; i++)
                    res.Sets.Add(new BbSlabBarSet
                    {
                        Top = top, AlongX = alongX, D = d, A0 = a0 + ps[i][0], A1 = a0 + ps[i][1], Across0 = first + (bFam ? step : 0), Count = cnt, Step = 2 * step, Z = z,
                        Leg0 = i == 0 ? leg0 : 0, Leg1 = i == ps.Count - 1 ? leg1 : 0,
                    });
            }
        }

        /// <summary>Давхцлаас бараг уртгүй (ашиггүй) захын хэсгийг хөршөөс 1.5 м авч уртасгана.</summary>
        static List<double[]> FixShort(List<double[]> c, double lap)
        {
            const double shift = 1500;
            int n = c.Count;
            if (n >= 2 && c[n - 1][1] - c[n - 1][0] < lap + 1000 && c[n - 2][1] - c[n - 2][0] > shift + lap + 1000) { c[n - 2][1] -= shift; c[n - 1][0] -= shift; }
            if (n >= 2 && c[0][1] - c[0][0] < lap + 1000 && c[1][1] - c[1][0] > shift + lap + 1000) { c[0][1] += shift; c[1][0] += shift; }
            return c;
        }

        /// <summary>
        /// Урт L-ийг давхцалтай хэсгүүдэд: бүтэн саваанууд, үлдэгдэл төгсгөлд (А) эсвэл эхэнд (Б).  Б-ийн давхцал А-гийнхтай 1.5 давхцлаас ойр
        /// давхцвал Б-г хагас саваагаар эхлүүлнэ.  Хэсэг бүр {эхлэл, төгсгөл}.
        /// </summary>
        internal static List<double[]> Pieces(double L, double stock, double lap, double stockStart, double stockEnd, bool reverse)
        {
            var cuts = new List<double[]>();
            if (!reverse)
            {
                double s = 0, len = stockStart;
                while (s + len < L - 1) { cuts.Add(new[] { s, s + len }); s = s + len - lap; len = stock; }
                cuts.Add(new[] { s, L });
                // Сүүлчийн хэсэг хөлтэй үзүүрт багтах ёстой.
                if (L - s > stockEnd + 1 && cuts.Count >= 1) { double mid = L - stockEnd; cuts[cuts.Count - 1] = new[] { s, mid + lap }; cuts.Add(new[] { mid, L }); }
                return FixShort(cuts, lap);
            }
            List<double[]> a = Pieces(L, stock, lap, stockStart, stockEnd, false);
            // Төгсгөлөөс эхлэл рүү.
            double e = L, ln = stockEnd;
            var rev = new List<double[]>();
            while (e - ln > 1) { rev.Add(new[] { e - ln, e }); e = e - ln + lap; ln = stock; }
            rev.Add(new[] { 0, e });
            if (e > stockStart + 1) { rev[rev.Count - 1] = new[] { stockStart - lap, e }; rev.Add(new[] { 0, stockStart }); }
            rev.Reverse();
            bool clash = rev.Skip(1).Any(r => a.Skip(1).Any(q => Math.Abs(q[0] - r[0]) < 1.5 * lap));
            if (clash)
            {
                // Хагас саваагаар эхэлнэ.
                var half = new List<double[]>();
                double s = 0, len = Math.Min(stockStart, Math.Round(stock / 2));
                while (s + len < L - 1) { half.Add(new[] { s, s + len }); s = s + len - lap; len = stock; }
                half.Add(new[] { s, L });
                if (L - s > stockEnd + 1) { double mid = L - stockEnd; half[half.Count - 1] = new[] { s, mid + lap }; half.Add(new[] { mid, L }); }
                return FixShort(half, lap);
            }
            return FixShort(rev, lap);
        }
    }
}
