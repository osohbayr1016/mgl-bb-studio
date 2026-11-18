using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Хучилтын доорх тулгуур — тэнхлэгийн хэрчим + өргөн (мм, хучилтын орон нутгийн координат).  Ташуу дамнуруу / хана ч зөв.</summary>
    public sealed class BbSlabSupport
    {
        public double X0, Y0, X1, Y1, W;
        /// <summary>Үндсэн дамнуруу / хана (зөрүүлгийн байрлал); туслах дамнуруу = false (зөвхөн олонлогийн хил, ирмэгийн тулгуур).</summary>
        public bool Main = true;
    }

    /// <summary>
    /// Рам-холбоост системийн хучилтын тасралтгүй тор, GATEWAY A блокийн инженерийн зургаас суралцсан хэв маяг (хэрэглэгч 2026-11-18:
    /// «Раман холбоост хучилтаар хий … А блоктой адил»):
    /// <list type="bullet">
    /// <item>саваа дэлхийн X / Y чигт; ташуу ирмэг / нүхэнд саваа бүрийн уртыг өөрийн шугамаар нь авч, ойролцоо (≤ <see cref="GroupTol"/>) урттайг нэг олонлогт
    ///   (олонлогийн урт = хамгийн богино нь — бетоноос гарахгүй);</item>
    /// <item>олонлог зэрэгцээ дамнуруу бүрийн тэнхлэгээр тасарна (A блок: 2.8–5.8 м өргөн олонлог);</item>
    /// <item>саваа үндсэн тулгуураас дараагийн үндсэн тулгуур хүртэл нэг алгасал, зөрүүлэг тулгуурын тэнхлэг дээр төвлөрсөн (A блок Ø12: 800 мм);</item>
    /// <item>дээд үеийн саваа хоёр үзүүртээ доош хөлтэй (хэлбэр 21; хөл = зузаан − хамгаалалтууд − d);</item>
    /// <item>захын саваа тулгуурын цаад нүүрнээс 40 мм дотор хүртэл орно.</item>
    /// </list>
    /// </summary>
    public static class BbSlabMeshPlan
    {
        const double EdgeGap = 50;       // эхний саваа ирмэг / дамнурууны тэнхлэгээс
        const double SupportCover = 40;  // тулгуурын цаад нүүрнээс
        const double MinPiece = 1500;    // зөрүүлгийн байрлал үзүүрээс наашгүй
        /// <summary>Нэг олонлогт орох савааны үзүүрийн зөрүү (мм).</summary>
        public const double GroupTol = 150;
        const double LinTol = 3;         // үзүүр шулуун шугамаас
        const double MinBand = 450;      // зурвасын хамгийн бага өргөн
        const double ArcTol = 300;       // нум ирмэг дээр нэг олонлогт орох саваануудын үзүүрийн зөрүү

        public static BbSlabRebar Plan(BbSlabInput p, IList<BbSlabSupport> sup, double lapMm)
        {
            var res = new BbSlabRebar();
            if (p.Loops.Count == 0 || p.Loops[0].Count < 3) { res.Warnings.Add("Хучилтын хүрээ тодорхойгүй."); return res; }
            double x0 = p.Loops.SelectMany(l => l).Min(q => q[0]), x1 = p.Loops.SelectMany(l => l).Max(q => q[0]);
            double y0 = p.Loops.SelectMany(l => l).Min(q => q[1]), y1 = p.Loops.SelectMany(l => l).Max(q => q[1]);
            res.OuterAlongX = (x1 - x0) <= (y1 - y0);
            foreach (bool top in new[] { false, true })
                foreach (bool alongX in new[] { true, false })
                {
                    int d = top ? p.TopD : p.BottomD;
                    double step = top ? p.TopStep : p.BottomStep;
                    if (d <= 0 || step <= 0) continue;
                    bool outer = alongX == res.OuterAlongX;
                    double z = top ? p.Thickness - p.CoverTop - d / 2.0 - (outer ? 0 : d) : p.CoverBottom + d / 2.0 + (outer ? 0 : d);
                    double leg = top ? Math.Max(0, Math.Round((p.Thickness - p.CoverTop - p.CoverBottom - d) / 10) * 10) : 0;
                    Layer(p, sup, res, top, alongX, d, step, z, leg, lapMm > 0 ? lapMm : Math.Round(p.LapD * d));
                }
            return res;
        }

        sealed class Piece { public double Lo, Hi; }

        static void Layer(BbSlabInput p, IList<BbSlabSupport> sup, BbSlabRebar res, bool top, bool alongX, int d, double step, double z, double leg, double lap)
        {
            Func<double[], double> C = q => alongX ? q[1] : q[0];
            double cMin = p.Loops.SelectMany(l => l).Min(C), cMax = p.Loops.SelectMany(l => l).Max(C);
            // Хөндлөн чигийн хил: хучилтын зах + саваатай зэрэгцээ тулгуурын тэнхлэг (A блок: олонлог дамнуруу бүрээр тасарна).  Хүрээний
            // орой дээр зурвас таслахгүй — савааны үзүүрийн хууль өөрчлөгдөхөд бүлэг өөрөө тасарна.
            var axes = new List<double>();
            foreach (BbSlabSupport s in sup)
            {
                double dx = s.X1 - s.X0, dy = s.Y1 - s.Y0, len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1000) continue;
                double sin = Math.Abs(alongX ? dy : dx) / len;       // савааны чигээс хазайлт
                if (sin > 0.035) continue;                            // ≈ 2°
                double c = alongX ? (s.Y0 + s.Y1) / 2 : (s.X0 + s.X1) / 2;
                if (c > cMin + MinBand && c < cMax - MinBand) axes.Add(Math.Round(c));
            }
            axes.Sort();
            var cs = new List<double> { cMin };
            foreach (double c in axes) if (c - cs[cs.Count - 1] >= MinBand) cs.Add(c);
            cs.Add(cMax);

            for (int b = 0; b + 1 < cs.Count; b++)
            {
                double c0 = cs[b], c1 = cs[b + 1], cm = (c0 + c1) / 2;
                if (c1 - c0 < 2 * EdgeGap) continue;
                int n = (int)Math.Floor((c1 - c0 - 2 * EdgeGap) / step) + 1;
                if (n < 1) continue;
                double first = c0 + (c1 - c0 - (n - 1) * step) / 2;
                // Зөрүүлгийн төв: саваатай огтлолцох үндсэн тулгуурын тэнхлэг (зурвасын дунд шугам дээр).
                var laps = new List<double>();
                foreach (BbSlabSupport s in sup)
                {
                    if (!s.Main) continue;
                    double a0 = alongX ? s.X0 : s.Y0, a1 = alongX ? s.X1 : s.Y1, k0 = alongX ? s.Y0 : s.X0, k1 = alongX ? s.Y1 : s.X1;
                    double len = Math.Sqrt((a1 - a0) * (a1 - a0) + (k1 - k0) * (k1 - k0));
                    if (len < 1000 || Math.Abs(k1 - k0) / len < 0.5) continue;      // саваатай 30°-аас бага өнцөгтэй — огтлолцохгүй
                    double t = (cm - k0) / (k1 - k0);
                    if (t < -0.02 || t > 1.02) continue;
                    laps.Add(a0 + (a1 - a0) * t);
                }
                laps.Sort();
                for (int i = laps.Count - 1; i > 0; i--) if (laps[i] - laps[i - 1] < 600) laps.RemoveAt(i);

                // Саваа бүрийн хэрчмүүд (өөрийн шугамаар).  Зэргэлдээ саваануудын үзүүр шулуун шугамаар (ташуу ирмэг) өөрчлөгдөж байвал нэг
                // олонлог — тогтмол бол энгийн, шилжилттэй бол «урт нь хувьсах» (Revit: varying length set, үзүүр нь ирмэгийн нүүрэнд бэхлэгдэнэ).
                var rows = new List<List<double[]>>();
                for (int i = 0; i < n; i++) rows.Add(Intervals(p, alongX, first + i * step));
                int g0 = 0;
                var open = new Dictionary<string, BbSlabBarSet>();   // тогтмол хэсэг → үргэлжилж буй олонлог
                while (g0 < n)
                {
                    int m = rows[g0].Count, g1 = g0;
                    var d0 = new double[m]; var d1 = new double[m];
                    // Нум ирмэг дээрх үзүүр: шулуун хуульгүй — үзүүрүүд ArcTol дотор байх саваануудыг нэг (тогтмол, хамгийн богино урттай) олонлогт.
                    var in0 = new double[m]; var out0 = new double[m]; var in1 = new double[m]; var out1 = new double[m];
                    for (int j = 0; j < m; j++) { in0[j] = out0[j] = rows[g0][j][0]; in1[j] = out1[j] = rows[g0][j][1]; }
                    if (g0 + 1 < n && rows[g0 + 1].Count == m)
                        for (int j = 0; j < m; j++)
                        {
                            if (rows[g0][j][2] < 0.5) d0[j] = rows[g0 + 1][j][0] - rows[g0][j][0];
                            if (rows[g0][j][3] < 0.5) d1[j] = rows[g0 + 1][j][1] - rows[g0][j][1];
                        }
                    while (g1 + 1 < n && rows[g1 + 1].Count == m)
                    {
                        bool ok = true;
                        int q = g1 + 1 - g0;
                        for (int j = 0; j < m && ok; j++)
                        {
                            double[] nx = rows[g1 + 1][j], fs = rows[g0][j];
                            if (nx[2] != fs[2] || nx[3] != fs[3]) { ok = false; break; }
                            if (fs[2] > 0.5) { if (Math.Max(in0[j], nx[0]) - Math.Min(out0[j], nx[0]) > ArcTol) ok = false; }
                            else if (Math.Abs(nx[0] - (fs[0] + q * d0[j])) > LinTol) ok = false;
                            if (fs[3] > 0.5) { if (Math.Max(out1[j], nx[1]) - Math.Min(in1[j], nx[1]) > ArcTol) ok = false; }
                            else if (Math.Abs(nx[1] - (fs[1] + q * d1[j])) > LinTol) ok = false;
                            // Зөрүүлгийн байрлалууд бүлгийн бүх саваанд ижил байх ёстой (урт нь хувьсах үзүүр тулгуур давбал бүлэг тасарна).
                            if (ok && Centres(nx[0], nx[1], laps, lap) != Centres(fs[0], fs[1], laps, lap)) ok = false;
                        }
                        if (!ok) break;
                        g1++;
                        for (int j = 0; j < m; j++)
                        {
                            double[] nx = rows[g1][j];
                            in0[j] = Math.Max(in0[j], nx[0]); out0[j] = Math.Min(out0[j], nx[0]); in1[j] = Math.Min(in1[j], nx[1]); out1[j] = Math.Max(out1[j], nx[1]);
                        }
                    }
                    int cnt = g1 - g0 + 1;
                    double cg = first + (g0 + g1) / 2.0 * step, cFirst = first + g0 * step;
                    var seen = new HashSet<string>();
                    for (int j = 0; j < m; j++)
                    {
                        double v0 = cnt < 2 || Math.Abs(d0[j]) < 0.5 ? 0 : d0[j], v1 = cnt < 2 || Math.Abs(d1[j]) < 0.5 ? 0 : d1[j];
                        // Нум ирмэгийн үзүүр = бүлгийн хамгийн дотор талын утга (тогтмол).
                        double a0f = rows[g0][j][2] > 0.5 ? in0[j] : rows[g0][j][0], a1f = rows[g0][j][3] > 0.5 ? in1[j] : rows[g0][j][1], a0l = a0f + (cnt - 1) * v0, a1l = a1f + (cnt - 1) * v1;
                        double a0In = Math.Max(a0f, a0l), a0Out = Math.Min(a0f, a0l), a1In = Math.Min(a1f, a1l), a1Out = Math.Max(a1f, a1l);
                        if (a1In - a0In < 300) continue;
                        double s0 = Embed(sup, alongX, (a0f + a0l) / 2, cg, -1), s1 = Embed(sup, alongX, (a1f + a1l) / 2, cg, +1);
                        // Ташуу (урт нь хувьсах) үзүүр ч тулгуур руу зоогдоно (хэрэглэгч 2026-11-18: «variable арматур дамнуруунд зоож хий»): ташуу дамнурууны
                        // цаад нүүр ирмэгтэй параллель тул савааны дагуух зоолт бүх саваанд ижил — үзүүр тэр нүүрнээс тогтмол зайд бэхлэгдэнэ.
                        double e0 = s0 > 0 ? Math.Max(0, s0 - SupportCover) : -p.CoverSide, e1 = s1 > 0 ? Math.Max(0, s1 - SupportCover) : -p.CoverSide;
                        double slack0 = a0In - a0Out, slack1 = a1Out - a1In;
                        // Дотор талын (хамгийн богино) саваагаар хэсэглэнэ; хувьсах үзүүрийн хэсэг хамгийн урт саваанд савааны уртаас хэтэрвэл л нөөцтэй.
                        double stock = p.StockMm - 2 * leg;
                        List<double> lapsJ = laps;
                        List<Piece> ps = Pieces(Math.Round(a0In - e0), Math.Round(a1In + e1), lapsJ, lap, stock);
                        if (ps[0].Hi - ps[0].Lo + slack0 > stock || ps[ps.Count - 1].Hi - ps[ps.Count - 1].Lo + slack1 > stock || (ps.Count == 1 && ps[0].Hi - ps[0].Lo + slack0 + slack1 > stock))
                            ps = Pieces(Math.Round(a0In - e0), Math.Round(a1In + e1), lapsJ, lap, stock - slack0 - slack1);
                        for (int k = 0; k < ps.Count; k++)
                        {
                            bool vary0 = k == 0 && v0 != 0, vary1 = k == ps.Count - 1 && v1 != 0;
                            double A0 = k == 0 ? Math.Round(a0f - e0) : ps[k].Lo, A1 = k == ps.Count - 1 ? Math.Round(a1f + e1) : ps[k].Hi;
                            string key = vary0 || vary1 ? null : j + "|" + A0.ToString("0") + "|" + A1.ToString("0");
                            if (key != null)
                            {
                                seen.Add(key);
                                // Өмнөх бүлгийн яг ижил хэсэгтэй (дотор талын алгасал) бол нэг олонлог болгож үргэлжлүүлнэ.
                                if (open.TryGetValue(key, out BbSlabBarSet prev)) { prev.Count += cnt; prev.Hi = cFirst + (cnt - 1) * step; continue; }
                            }
                            var set = new BbSlabBarSet
                            {
                                Top = top, AlongX = alongX, D = d, A0 = A0, A1 = A1, Across0 = cFirst, Count = cnt, Step = step, Z = z,
                                Leg0 = leg, Leg1 = leg, Lo = cFirst, Hi = cFirst + (cnt - 1) * step, D0 = vary0 ? v0 : 0, D1 = vary1 ? v1 : 0,
                            };
                            res.Sets.Add(set);
                            if (key != null) open[key] = set;
                        }
                    }
                    foreach (string k in open.Keys.Where(k => !seen.Contains(k)).ToList()) open.Remove(k);
                    g0 = g1 + 1;
                }
            }
        }

        /// <summary>Хөндлөн координат <paramref name="c"/> дээрх савааны шугам хүрээн дотор байх хэрчмүүд (тэгш-сондгой).</summary>
        static List<double[]> Intervals(BbSlabInput p, bool alongX, double c)
        {
            var hh = new List<double[]>();   // {дагуу координат, нум ирмэг эсэх}
            foreach (List<double[]> l in p.Loops)
                for (int i = 0; i < l.Count; i++)
                {
                    double[] u = l[i], v = l[(i + 1) % l.Count];
                    double cu = alongX ? u[1] : u[0], cv = alongX ? v[1] : v[0], au = alongX ? u[0] : u[1], av = alongX ? v[0] : v[1];
                    if ((cu <= c) == (cv <= c)) continue;
                    hh.Add(new[] { au + (av - au) * (c - cu) / (cv - cu), u.Length > 2 ? u[2] : 0 });
                }
            hh.Sort((x, y) => x[0].CompareTo(y[0]));
            var hits = hh.Select(x => x[0]).ToList();
            var res = new List<double[]>();
            for (int h = 0; h + 1 < hits.Count; h += 2)
            {
                if (hits[h + 1] - hits[h] < 300) continue;
                // Саваатай зэрэгцээ ирмэгийн хамгаалалтын бүсэд (≤ 30 мм) унасан саваа тавигдахгүй.
                bool inCover = false;
                foreach (List<double[]> l in p.Loops)
                    for (int i = 0; i < l.Count && !inCover; i++)
                    {
                        double[] u = l[i], v = l[(i + 1) % l.Count];
                        double cu = alongX ? u[1] : u[0], cv = alongX ? v[1] : v[0], au = alongX ? u[0] : u[1], av = alongX ? v[0] : v[1];
                        if (Math.Abs(cu - c) > 30 || Math.Abs(cv - c) > 30) continue;
                        double o0 = Math.Max(Math.Min(au, av), hits[h]), o1 = Math.Min(Math.Max(au, av), hits[h + 1]);
                        if (o1 - o0 > 300) inCover = true;
                    }
                if (!inCover) res.Add(new[] { hits[h], hits[h + 1], hh[h][1], hh[h + 1][1] });
            }
            return res;
        }

        /// <summary>Ирмэгийн цэгээс (a, c) гадагш (<paramref name="dir"/> = ±1, дагуу чигт) тулгуурын цаад нүүр хүртэлх зай; тулгуургүй бол 0.</summary>
        internal static double Embed(IList<BbSlabSupport> sup, bool alongX, double a, double c, int dir)
        {
            double px = alongX ? a : c, py = alongX ? c : a, dx = alongX ? dir : 0, dy = alongX ? 0 : dir;
            double qx = px + dx * 30, qy = py + dy * 30, best = 0;
            foreach (BbSlabSupport s in sup)
            {
                double ux = s.X1 - s.X0, uy = s.Y1 - s.Y0, len = Math.Sqrt(ux * ux + uy * uy);
                if (len < 1) continue;
                ux /= len; uy /= len;
                double t = (qx - s.X0) * ux + (qy - s.Y0) * uy, w = -(qx - s.X0) * uy + (qy - s.Y0) * ux, half = s.W / 2 + 1;
                // Төгсгөлөөс цааш зөвхөн 50 мм (зангилааны завсар): өргөний талаар сунгавал хажуугийн дамнурууны «сунгасан» бие саваа бетоноос гаргана.
                if (t < -50 || t > len + 50 || Math.Abs(w) > half) continue;
                // Туяаны дагуу тулгуурын тэгш өнцөгтөөс гарах зай.
                double dt = dx * ux + dy * uy, dw = -dx * uy + dy * ux, exit = double.MaxValue;
                if (dw > 1e-9) exit = Math.Min(exit, (half - w) / dw); else if (dw < -1e-9) exit = Math.Min(exit, (-half - w) / dw);
                if (dt > 1e-9) exit = Math.Min(exit, (len + 50 - t) / dt); else if (dt < -1e-9) exit = Math.Min(exit, (-50 - t) / dt);
                if (exit == double.MaxValue) continue;
                best = Math.Max(best, Math.Min(30 + exit, 1000));
            }
            return best;
        }

        /// <summary>Хэрчимд хүчинтэй зөрүүлгийн төвүүдийн түлхүүр (бүлэглэхэд харьцуулна).</summary>
        static string Centres(double lo, double hi, List<double> laps, double lap)
        {
            return string.Join(",", laps.Where(c => c - lap / 2 > lo + MinPiece && c + lap / 2 < hi - MinPiece).Select(c => c.ToString("0")));
        }

        /// <summary>
        /// [lo, hi]-г үндсэн тулгуурын тэнхлэг дээр зөрүүлж хэсэглэнэ: хэсэг бүр савааны уртад багтах хамгийн хол тулгуур хүртэл (GATEWAY A-ийн
        /// 9.5 м алгасалд = алгасал бүрд нэг саваа; ойр ойрхон хана / богино алгасалд хэд хэдэн тулгуур дамжина).  Тулгуургүй урт хэсгийг уртаар нь.
        /// </summary>
        static List<Piece> Pieces(double lo, double hi, List<double> laps, double lap, double stock)
        {
            var res = new List<Piece>();
            stock = Math.Max(stock, lap + 2000);
            var centres = laps.Where(c => c - lap / 2 > lo + MinPiece && c + lap / 2 < hi - MinPiece).ToList();
            double start = lo;
            int guard = 0;
            while (hi - start > stock && guard++ < 200)
            {
                double best = double.NaN;
                foreach (double c in centres) if (c - lap / 2 > start + MinPiece && c + lap / 2 - start <= stock) best = c;
                if (double.IsNaN(best))
                {
                    // Савааны уртад тулгуур алга — дараагийн тулгуур (эсвэл үзүүр) хүртэлх зайг тэнцүү хэсгүүдэд.
                    double next = centres.Where(c => c - lap / 2 > start + MinPiece).Select(c => c + lap / 2).DefaultIfEmpty(hi).First();
                    int k = (int)Math.Ceiling((next - start - lap) / (stock - lap));
                    double cut = Math.Round(start + (next - start + (k - 1) * lap) / k);
                    res.Add(new Piece { Lo = start, Hi = cut });
                    start = cut - lap;
                    continue;
                }
                res.Add(new Piece { Lo = start, Hi = Math.Round(best + lap / 2) });
                start = Math.Round(best - lap / 2);
            }
            res.Add(new Piece { Lo = start, Hi = hi });
            return res;
        }
    }
}
