using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Хучилтын торон арматурын оролт (мм, хучилтын орон нутгийн X/Y — ирмэгүүд тэнхлэгийн дагуу).</summary>
    public sealed class BbSlabInput
    {
        /// <summary>Хүрээний гогцоонууд (гадна + нүх), орой бүр {x, y} эсвэл {x, y, 1} — 1 = энэ оройгоос эхлэх ирмэг нумын хэсэг.</summary>
        public List<List<double[]>> Loops = new List<List<double[]>>();
        /// <summary>Алтан дүрэм «rebarRule.SlabNoSingleOnBeam»: тэнхлэгийн дамнуруун дээр хэвтэх ганц саваа тавихгүй.</summary>
        public bool NoSingleOnBeam = true;
        /// <summary>
        /// ≤ 3 саваатай жижиг олонлогийг хажуугийн олонлогоор орлуулахгүй (хана): хананд хаалганы дээрх 3 мөр бүтэн урттай саваа байх ёстой — орлуулбал
        /// хаалганы хоёр талын богино саваа дээш үргэлжилж, хаалганы дээр хэвтээ саваагүй үлддэг байв (ЦХ-10, 5-р давхраас дээш, 2026-11-21).
        /// </summary>
        public bool KeepTiny;
        /// <summary>
        /// X чигийн (хананд = хэвтээ) саваануудын ЭХНИЙ мөр хүрээний доод ирмэгээс ийм зайд, мм (0 = хоёр ирмэгт тэнцүү төвлөрүүлнэ).  Хана: хэвтээ саваа
        /// доод, дээд ирмэгээс 50 – 100 мм, «болж өгвөл 50» (хэрэглэгч 2026-11-21) — сүүлийн мөрийн дээрх зай 100-аас их бол дуудагч нэмэлт мөр тавина.
        /// </summary>
        public double EdgeFirst;
        public double Thickness = 160;
        /// <summary>Гадна давхаргын чигийг гаднаас заах (эргүүлсэн бүсийн тор үндсэн тортой ижил давхаргатай байхын тулд); null = хүрээний харьцаагаар.</summary>
        public bool? OuterAlongX;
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
        /// <summary>
        /// Дээд үе: "support" = зөвхөн тулгуур (дамнуруу / хана) дээгүүр, тал бүрд алгаслын 1/4 (энгийн раман систем, альбом х. 40, MODERN LIFE C блок);
        /// "mesh" = бүтэн тор (рам-холбоост систем).
        /// </summary>
        public string TopMode = "support";
        /// <summary>
        /// Доод үе: "bay" = үндсэн тулгуураас дараагийн үндсэн тулгуур хүртэл алгаслаар, тулгуурын цаад нүүрнээс <see cref="BayPast"/> мм илүү гарна, тархалт
        /// зэрэгцээ үндсэн дамнурууны хажуугаас 50–100 мм-ээс (хэрэглэгчийн засвар, MODERN LIFE D 2026-11-15); "mesh" = тасралтгүй тор, 11.7 м-ээр давхцалтай.
        /// </summary>
        public string BottomMode = "bay";
        public double BayPast = 100;
        /// <summary>Хучилтын доорх тулгуурууд (дамнуруу, хана; багана биш): {x0, x1, y0, y1}.</summary>
        public List<double[]> Supports = new List<double[]>();
        /// <summary>Алгаслын дундах дээд үеийн хөнгөн саваа (C блок: Ø10 A240 а=300, тулгуурын саваатай 500 давхцана); 0 = тавихгүй.</summary>
        public int MidD = 10;
        public double MidStep = 300, MidLap = 500;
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
        /// <summary>"main" | "mid" (алгаслын дундах хөнгөн саваа, A240).</summary>
        public string Role = "main";
        /// <summary>Тархалтын зурвас (хөндлөн координат) — зэргэлдээ ижил олонлогийг нэгтгэхэд.</summary>
        public double Lo, Hi;
        /// <summary>
        /// Урт нь хувьсах олонлог (ташуу ирмэг): дараагийн саваа бүрд эхлэл / төгсгөл хэдээр шилжих (мм; 0 = тогтмол).  A0 / A1 = эхний савааных.
        /// </summary>
        public double D0, D1;
        /// <summary>
        /// Нум ирмэг рүү харсан үзүүр: саваа бүрийн эхлэл / төгсгөлийн координат (Count урттай; null = нум биш).  Шулуун хуульгүй тул D0 / D1 = 0.
        /// </summary>
        public double[] E0, E1;
        public bool Vary0 { get { return Count > 1 && (Math.Abs(D0) > 0.5 || E0 != null); } }
        public bool Vary1 { get { return Count > 1 && (Math.Abs(D1) > 0.5 || E1 != null); } }
        public bool Varying { get { return Math.Abs(D0) > 0.5 || Math.Abs(D1) > 0.5 || E0 != null || E1 != null; } }
        /// <summary>k дугаар савааны эхлэл / төгсгөл.</summary>
        public double Start(int k) { return E0 != null ? E0[Math.Min(k, E0.Length - 1)] : A0 + D0 * k; }
        public double End(int k) { return E1 != null ? E1[Math.Min(k, E1.Length - 1)] : A1 + D1 * k; }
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
            // Хучилтад хамааралгүй тулгуурыг (хажуугийн налуу замын дамнуруу г.м.) хасна: тэнхлэгийнх нь аль ч цэг хучилтад / ирмэгт нь тулаагүй.
            p.Supports = p.Supports.Where(s => Touches(p, s)).ToList();
            foreach (bool top in new[] { false, true })
                foreach (bool alongX in new[] { true, false })
                {
                    int d = top ? p.TopD : p.BottomD;
                    double step = top ? p.TopStep : p.BottomStep;
                    if (d <= 0 || step <= 0) continue;
                    bool outer = alongX == res.OuterAlongX;
                    double z = top ? p.Thickness - p.CoverTop - d / 2.0 - (outer ? 0 : d) : p.CoverBottom + d / 2.0 + (outer ? 0 : d);
                    if (top && p.TopMode == "support" && p.Supports.Count > 0) { SupportBars(p, res, alongX, d, step, z); DedupeMid(res, alongX); MergeTop(res, alongX); }
                    else if (!top && p.BottomMode == "bay" && p.Supports.Count > 0) BayBars(p, res, alongX, d, step, z);
                    else Layer(p, res, top, alongX, d, step, z);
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

        static bool Touches(BbSlabInput p, double[] s)
        {
            bool alongY = s[3] - s[2] > s[1] - s[0];
            double len = alongY ? s[3] - s[2] : s[1] - s[0], half = (alongY ? s[1] - s[0] : s[3] - s[2]) / 2 + 60;
            double mid = alongY ? (s[0] + s[1]) / 2 : (s[2] + s[3]) / 2, start = alongY ? s[2] : s[0];
            int n = Math.Max(2, (int)(len / 400));
            for (int i = 0; i <= n; i++)
            {
                double t = start + len * i / n;
                foreach (double off in new[] { 0, -half, half })
                    if (alongY ? Inside(p, mid + off, t) : Inside(p, t, mid + off)) return true;
            }
            return false;
        }

        static bool Inside(BbSlabInput p, double x, double y)
        {
            bool inside = false;
            foreach (List<double[]> l in p.Loops)
                for (int i = 0; i < l.Count; i++)
                {
                    double[] u = l[i], v = l[(i + 1) % l.Count];
                    if ((u[1] <= y) == (v[1] <= y)) continue;
                    if (u[0] + (v[0] - u[0]) * (y - u[1]) / (v[1] - u[1]) > x) inside = !inside;
                }
            return inside;
        }

        /// <summary>
        /// Дээд үеийн тулгуурын саваа (альбом х. 40 «салангид арматуран шилбээр»): тулгуур бүрийн дээгүүр түүнд перпендикуляр, тулгуурын нүүрнээс тал бүрд
        /// хавтангийн (хөндлөн тулгууруудын хоорондох нүдний) богино цэвэр алгаслын 1/4.  Хучилтын захын тулгуурт саваа тулгуурт анкерлагдана (урт хөл);
        /// алгасал талын үзүүр хавтангийн зузаанаар доош хөлтэй (C блок: 21 хэлбэр).  Хоёр тулгуурын савааны завсарт хөнгөн саваа (Ø10 а=300, 500 давхцал).
        /// a = савааны дагуу, c = хөндлөн (тулгуурын дагуу).
        /// </summary>
        static void SupportBars(BbSlabInput p, BbSlabRebar res, bool alongX, int d, double step, double z)
        {
            // Орон нутгийн тэгш өнцөгт {a0, a1, c0, c1}.
            List<double[]> all = p.Supports.Select(s => alongX ? new[] { s[0], s[1], s[2], s[3] } : new[] { s[2], s[3], s[0], s[1] }).ToList();
            Func<double, double, bool> inSlab = (a, c) => alongX ? Inside(p, a, c) : Inside(p, c, a);
            Func<double, double, bool> inSup = (a, c) => all.Any(s => a > s[0] + 1 && a < s[1] - 1 && c > s[2] + 1 && c < s[3] - 1);
            double standing = Math.Max(0, Math.Round(p.Thickness - p.CoverTop - p.CoverBottom - d)), anchor = Math.Round(p.TopLegD * d);
            List<double> cuts = all.SelectMany(s => new[] { s[2], s[3] }).Concat(p.Loops.SelectMany(l => l).Select(q => alongX ? q[1] : q[0])).Select(v => Math.Round(v)).Distinct().OrderBy(v => v).ToList();
            var midDone = new HashSet<string>();
            // Саваа тулгуурыг хөндлөн гарна: тулгуур нь c чигт сунасан.
            // Давхцсан ижил чигийн тулгуурууд (дамнуруу + доорх хана) нэг тулгуур болно — эс бөгөөс саваа давхардана.
            List<double[]> lines = all.Where(s => s[3] - s[2] > s[1] - s[0]).Select(s => (double[])s.Clone()).ToList();
            for (bool merged = true; merged;)
            {
                merged = false;
                for (int i = 0; i < lines.Count && !merged; i++)
                    for (int j = i + 1; j < lines.Count && !merged; j++)
                    {
                        double[] u = lines[i], v = lines[j];
                        if (Math.Min(u[1], v[1]) - Math.Max(u[0], v[0]) < -10 || Math.Min(u[3], v[3]) - Math.Max(u[2], v[2]) < 300) continue;
                        lines[i] = new[] { Math.Min(u[0], v[0]), Math.Max(u[1], v[1]), Math.Min(u[2], v[2]), Math.Max(u[3], v[3]) };
                        lines.RemoveAt(j);
                        merged = true;
                    }
            }
            foreach (double[] s in lines)
            {
                List<double> cs = cuts.Where(v => v > s[2] && v < s[3]).ToList();
                cs.Insert(0, s[2]); cs.Add(s[3]);
                for (int i = 0; i + 1 < cs.Count; i++)
                {
                    double c0 = cs[i], c1 = cs[i + 1], cm = (c0 + c1) / 2;
                    if (c1 - c0 < 2 * EdgeGap + 1) continue;
                    // Тал бүр: хавтан байгаа эсэх, цэвэр алгасал (дараагийн тулгуур / хучилтын ирмэг хүртэл).
                    double[] ext = new double[2], span = new double[2];
                    bool[] slab = new bool[2], farSup = new bool[2];
                    for (int side = 0; side < 2; side++)
                    {
                        int sg = side == 0 ? -1 : 1;
                        double face = side == 0 ? s[0] : s[1];
                        if (!inSlab(face + sg * 30, cm) || inSup(face + sg * 30, cm)) continue;
                        // Дараагийн тулгуурын нүүр (cm дээр).
                        double next = double.MaxValue;
                        foreach (double[] o in all)
                        {
                            if (cm <= o[2] || cm >= o[3]) continue;
                            double dist = sg < 0 ? face - o[1] : o[0] - face;
                            if (dist > 1 && dist < next) next = dist;
                        }
                        // Хучилтын ирмэг.
                        double edge = 0;
                        while (edge < 30000 && inSlab(face + sg * (edge + 50), cm)) edge += 50;
                        slab[side] = true;
                        farSup[side] = next <= edge + 60;
                        span[side] = Math.Min(next, edge);
                        if (span[side] < 300) { slab[side] = false; continue; }
                        ext[side] = Math.Ceiling(span[side] / 4 / 50) * 50;
                    }
                    // C блок: тулгуурын хоёр талд ижил урт (их алгаслынхаар); алгаслын талаас хэтрэхгүй.
                    double both = Math.Max(ext[0], ext[1]);
                    for (int side = 0; side < 2; side++) if (slab[side]) ext[side] = Math.Min(both, Math.Floor(span[side] / 2 / 50) * 50);
                    if (!slab[0] && !slab[1]) continue;
                    int n = (int)Math.Floor((c1 - c0 - 2 * EdgeGap) / step) + 1;
                    double first = c0 + (c1 - c0 - (n - 1) * step) / 2;
                    double a0 = slab[0] ? s[0] - ext[0] : Math.Max(s[0] + SupportCover, s[1] - 1000 + SupportCover);
                    double a1 = slab[1] ? s[1] + ext[1] : Math.Min(s[1] - SupportCover, s[0] + 1000 - SupportCover);
                    res.Sets.Add(new BbSlabBarSet
                    {
                        Top = true, AlongX = alongX, D = d, A0 = a0, A1 = a1, Across0 = first, Count = n, Step = step, Z = z,
                        Leg0 = slab[0] ? standing : anchor, Leg1 = slab[1] ? standing : anchor, Lo = c0, Hi = c1,
                    });
                    // Завсрын хөнгөн саваа: нүд бүрд нэг удаа (нүдийг түүний «бага a» талын тулгуур / ирмэгээр түлхүүрлэнэ).
                    if (p.MidD <= 0 || p.MidStep <= 0) continue;
                    for (int side = 0; side < 2; side++)
                    {
                        if (!slab[side]) continue;
                        int sg = side == 0 ? -1 : 1;
                        double face = side == 0 ? s[0] : s[1];
                        double far = face + sg * span[side];
                        double lo = Math.Min(face, far), hi = Math.Max(face, far);
                        string key = Math.Round(lo) + "|" + Math.Round(hi) + "|" + Math.Round(c0) + "|" + Math.Round(c1);
                        if (!midDone.Add(key)) continue;
                        // Нөгөө талын тулгуурын саваа мөн ext урттай орж ирнэ (ижил нүд); ирмэг бол хажуугийн хамгаалалтын үе хүртэл.
                        double m0 = face + sg * (ext[side] - p.MidLap), m1 = farSup[side] ? far - sg * (ext[side] - p.MidLap) : far - sg * p.CoverSide;
                        double ma = Math.Min(m0, m1), mb = Math.Max(m0, m1);
                        if (mb - ma < 2 * p.MidLap + 200 || (sg > 0 ? m1 <= m0 : m1 >= m0)) continue;
                        int mn = (int)Math.Floor((c1 - c0 - 2 * EdgeGap) / p.MidStep) + 1;
                        res.Sets.Add(new BbSlabBarSet
                        {
                            Top = true, AlongX = alongX, D = p.MidD, A0 = ma, A1 = mb, Across0 = c0 + (c1 - c0 - (mn - 1) * p.MidStep) / 2, Count = mn, Step = p.MidStep,
                            Z = z + (d - p.MidD) / 2.0, Role = "mid", Lo = c0, Hi = c1,
                        });
                    }
                }
            }
        }

        /// <summary>Ижил чигийн, давхцсан тэгш өнцөгтүүдийг нэгтгэнэ (дамнуруу + доорх хана; гинжийн хэсгүүд биш).  {a0, a1, c0, c1}, c чигт сунасан.</summary>
        static List<double[]> MergeLines(IEnumerable<double[]> src)
        {
            List<double[]> lines = src.Select(s => (double[])s.Clone()).ToList();
            for (bool merged = true; merged;)
            {
                merged = false;
                for (int i = 0; i < lines.Count && !merged; i++)
                    for (int j = i + 1; j < lines.Count && !merged; j++)
                    {
                        double[] u = lines[i], v = lines[j];
                        if (Math.Min(u[1], v[1]) - Math.Max(u[0], v[0]) < -10 || Math.Min(u[3], v[3]) - Math.Max(u[2], v[2]) < 300) continue;
                        lines[i] = new[] { Math.Min(u[0], v[0]), Math.Max(u[1], v[1]), Math.Min(u[2], v[2]), Math.Max(u[3], v[3]) };
                        lines.RemoveAt(j);
                        merged = true;
                    }
            }
            return lines;
        }

        /// <summary>
        /// Доод үе алгаслаар (хэрэглэгчийн засвараас сурсан): саваа үндсэн тулгуурыг хөндлөн гарч, хоёр үзүүртээ тулгуурын ЦААД нүүрнээс BayPast (100) мм илүү;
        /// хучилтын захын тулгуурт цаад нүүрнээс 40 мм дутуу.  Тархалт: зэрэгцээ үндсэн тулгуурын хажуу нүүрнээс 50–100 мм-ээс эхэлж дараагийн зэрэгцээ тулгуур хүртэл;
        /// зэрэгцээ тулгуурын дотор саваа тавихгүй.  Туслах дамнуруу тулгуур биш (саваа дээгүүр нь үргэлжилнэ).
        /// </summary>
        static void BayBars(BbSlabInput p, BbSlabRebar res, bool alongX, int d, double step, double z)
        {
            List<double[]> all = p.Supports.Select(s => alongX ? new[] { s[0], s[1], s[2], s[3] } : new[] { s[2], s[3], s[0], s[1] }).ToList();
            List<double[]> cross = MergeLines(all.Where(s => s[3] - s[2] > s[1] - s[0]));
            // Зэрэгцээ (a чигт сунасан): координатыг сольж нэгтгээд буцаана.
            List<double[]> par = MergeLines(all.Where(s => s[3] - s[2] <= s[1] - s[0]).Select(s => new[] { s[2], s[3], s[0], s[1] })).Select(s => new[] { s[2], s[3], s[0], s[1] }).ToList();
            Func<double, double, bool> inSlab = (a, c) => alongX ? Inside(p, a, c) : Inside(p, c, a);
            List<double> cuts = p.Loops.SelectMany(l => l).Select(q => alongX ? q[1] : q[0]).Concat(par.SelectMany(s => new[] { s[2], s[3] })).Select(v => Math.Round(v)).Distinct().OrderBy(v => v).ToList();
            for (int b = 0; b + 1 < cuts.Count; b++)
            {
                double c0 = cuts[b], c1 = cuts[b + 1], cm = (c0 + c1) / 2;
                if (c1 - c0 < 2 * EdgeGap) continue;
                var hits = new List<double>();
                foreach (List<double[]> l in p.Loops)
                    for (int i = 0; i < l.Count; i++)
                    {
                        double[] u = l[i], v = l[(i + 1) % l.Count];
                        double cu = alongX ? u[1] : u[0], cv = alongX ? v[1] : v[0], au = alongX ? u[0] : u[1], av = alongX ? v[0] : v[1];
                        if ((cu <= cm) == (cv <= cm)) continue;
                        hits.Add(au + (av - au) * (cm - cu) / (cv - cu));
                    }
                hits.Sort();
                int n = (int)Math.Floor((c1 - c0 - 2 * EdgeGap) / step) + 1;
                double rem = c1 - c0 - (n - 1) * step;
                double first = c0 + Math.Min(rem / 2, 100);
                for (int h = 0; h + 1 < hits.Count; h += 2)
                {
                    double h0 = hits[h], h1 = hits[h + 1];
                    if (h1 - h0 < 300) continue;
                    List<double[]> xs = cross.Where(s => cm > s[2] && cm < s[3] && s[1] > h0 - 1500 && s[0] < h1 + 1500).OrderBy(s => s[0]).ToList();
                    var bays = new List<double[][]>();     // {зүүн тулгуур | null, баруун тулгуур | null}
                    double[] prev = null;
                    foreach (double[] s in xs)
                    {
                        if (s[0] - (prev != null ? prev[1] : h0) > 300) bays.Add(new[] { prev, s });
                        prev = s;
                    }
                    if (h1 - (prev != null ? prev[1] : h0) > 300) bays.Add(new[] { prev, null });
                    // Богино алгасал (< 2.5 м) зэргэлдээ алгаслтай нэг саваагаар (хэрэглэгчийн засвар: захын 2 м алгаслыг тулгуураар тасдаагүй) — 11.7 м-ээс хэтрэхгүй бол.
                    Func<double[][], double> f0Of = x => x[0] != null ? x[0][1] : h0, f1Of = x => x[1] != null ? x[1][0] : h1;
                    for (int k = 0; k < bays.Count && bays.Count > 1; k++)
                    {
                        if (f1Of(bays[k]) - f0Of(bays[k]) >= 2500) continue;
                        int with = k > 0 ? k - 1 : k + 1;
                        double[][] lo = bays[Math.Min(k, with)], hi = bays[Math.Max(k, with)];
                        if (f1Of(hi) - f0Of(lo) + 1200 > p.StockMm) continue;
                        bays[Math.Min(k, with)] = new[] { lo[0], hi[1] };
                        bays.RemoveAt(Math.Max(k, with));
                        k = -1;
                    }
                    foreach (double[][] bay in bays)
                    {
                        double[] L = bay[0], R = bay[1];
                        double f0 = L != null ? L[1] : h0, f1 = R != null ? R[0] : h1, am = (f0 + f1) / 2;
                        if (!inSlab(am, cm) || par.Any(s => am > s[0] && am < s[1] && cm > s[2] && cm < s[3])) continue;
                        double a0 = L == null ? h0 + p.CoverSide : inSlab(L[0] - 30, cm) ? L[0] - p.BayPast : Math.Max(L[0] + SupportCover, L[1] - 1000 + SupportCover);
                        double a1 = R == null ? h1 - p.CoverSide : inSlab(R[1] + 30, cm) ? R[1] + p.BayPast : Math.Min(R[1] - SupportCover, R[0] + 1000 - SupportCover);
                        Run(p, res, false, alongX, d, step, z, a0, a1, first, n, 0, 0);
                    }
                }
            }
        }

        /// <summary>Нэг нүдний завсрын (mid) саваа хоёр талын тулгуураас тус тусдаа үүсэж давхарддаг (хэрэглэгч 2026-11-15: «давхар үүсэж байгаа нь буруу») — давхцсаныг нэг болгоно.</summary>
        static void DedupeMid(BbSlabRebar res, bool alongX)
        {
            List<BbSlabBarSet> mids = res.Sets.Where(s => s.Top && s.AlongX == alongX && s.Role == "mid").ToList();
            for (int i = 0; i < mids.Count; i++)
                for (int j = mids.Count - 1; j > i; j--)
                {
                    BbSlabBarSet u = mids[i], v = mids[j];
                    double oa = Math.Min(u.A1, v.A1) - Math.Max(u.A0, v.A0), oc = Math.Min(u.Hi, v.Hi) - Math.Max(u.Lo, v.Lo);
                    if (oa < 0.5 * Math.Min(u.A1 - u.A0, v.A1 - v.A0) || oc < 100) continue;
                    u.A0 = Math.Min(u.A0, v.A0); u.A1 = Math.Max(u.A1, v.A1);
                    u.Lo = Math.Min(u.Lo, v.Lo); u.Hi = Math.Max(u.Hi, v.Hi);
                    u.Count = (int)Math.Floor((u.Hi - u.Lo - 2 * EdgeGap) / u.Step) + 1;
                    u.Across0 = u.Lo + (u.Hi - u.Lo - (u.Count - 1) * u.Step) / 2;
                    res.Sets.Remove(v);
                    mids.RemoveAt(j);
                }
        }

        /// <summary>Нэг шугам дээр залгаа, ижил урттай олонлогуудыг нэг болгоно (тулгуурын хэсэг бүрийн хил зураг дээр олон жижиг олонлог үүсгэдэг).</summary>
        static void MergeTop(BbSlabRebar res, bool alongX)
        {
            List<BbSlabBarSet> mine = res.Sets.Where(s => s.Top && s.AlongX == alongX && s.Hi > s.Lo).ToList();
            foreach (var g in mine.GroupBy(s => s.Role + "|" + s.D + "|" + Math.Round(s.A0) + "|" + Math.Round(s.A1) + "|" + s.Leg0 + "|" + s.Leg1 + "|" + s.Step))
            {
                BbSlabBarSet cur = null;
                foreach (BbSlabBarSet s in g.OrderBy(x => x.Lo))
                {
                    if (cur != null && s.Lo - cur.Hi <= 1)
                    {
                        cur.Hi = s.Hi;
                        cur.Count = (int)Math.Floor((cur.Hi - cur.Lo - 2 * EdgeGap) / cur.Step) + 1;
                        cur.Across0 = cur.Lo + (cur.Hi - cur.Lo - (cur.Count - 1) * cur.Step) / 2;
                        res.Sets.Remove(s);
                    }
                    else cur = s;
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
