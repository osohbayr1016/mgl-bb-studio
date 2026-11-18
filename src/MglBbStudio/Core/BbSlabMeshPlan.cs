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
    /// <item>олонлог зэрэгцээ ҮНДСЭН дамнуруу / ханын тэнхлэгээр тасарна; туслах дамнуруун дээгүүр тасрахгүй (хэрэглэгч 2026-11-18: «хэт олон арматур
    ///   үүсч байна» — туслах дамнуруу бүрээр тасалбал ташуу ирмэгт зурвас бүр тусдаа хувьсах олонлог болж байв);</item>
    /// <item>ДООД үе: саваа үндсэн тулгуураас дараагийн үндсэн тулгуур хүртэл, зөрүүлэг тулгуурын тэнхлэг дээр төвлөрсөн (A блок Ø12: 800 мм);</item>
    /// <item>ДЭЭД үе: зөрүүлэг дамнуруун дээр БИШ — зэргэлдээ хоёр дамнурууны (үндсэн, туслах) яг дунд, алгаслын голд (хэрэглэгч 2026-11-18:
    ///   «дээд үеийг дамнурууны голд хийхгүй, А блоктой адил»; A блок 7-11: 1818…2618 = −1032 ба 5468 тэнхлэгийн дунд);</item>
    /// <item>нум ирмэг: үзүүр нь нумыг дагах НЭГ хувьсах урттай олонлог (Revit бүтээж чадаагүй бол шаталсан жижиг олонлогууд);</item>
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
        /// <summary>Нум ирмэг дээр шаталсан (тогтмол урттай) нэг олонлогт орох саваануудын үзүүрийн зөрүү.</summary>
        public const double ArcTol = 300;
        const double ArcJump = 1500;     // нум дээр зэргэлдээ хоёр савааны үзүүрийн зөрүү үүнээс их бол олонлог тасарна
        const double ArcSmooth = 120;    // нумын олонлогт дараагийн савааны үзүүр экстраполяцаас зөрөх дээд хэмжээ
        const double EmbedReserve = 800; // хоёр үзүүрийн тулгуурт зоох уртын нөөц (хэсэглэлийг саваа бүрээр урьдчилан тооцоход)
        const double MinTopBay = 1800;   // дээд үеийн зөрүүлэг багтах дамнуруу хоорондын хамгийн бага зай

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
            var par = new List<double[]>();   // саваатай зэрэгцээ үндсэн тулгуур: {тэнхлэгийн хөндлөн координат, дагуу эхлэл, дагуу төгсгөл}
            foreach (BbSlabSupport s in sup)
            {
                double dx = s.X1 - s.X0, dy = s.Y1 - s.Y0, len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1000 || !s.Main) continue;
                double sin = Math.Abs(alongX ? dy : dx) / len;       // савааны чигээс хазайлт
                if (sin > 0.035) continue;                            // ≈ 2°
                double c = alongX ? (s.Y0 + s.Y1) / 2 : (s.X0 + s.X1) / 2;
                par.Add(new[] { c, Math.Min(alongX ? s.X0 : s.Y0, alongX ? s.X1 : s.Y1), Math.Max(alongX ? s.X0 : s.Y0, alongX ? s.X1 : s.Y1) });
                if (c > cMin + MinBand && c < cMax - MinBand) axes.Add(Math.Round(c));
            }
            axes.Sort();
            var cs = new List<double> { cMin };
            foreach (double c in axes) if (c - cs[cs.Count - 1] >= MinBand) cs.Add(c);
            cs.Add(cMax);

            // Саваанууд хучилтын бүх өргөнд НЭГ жигд алхамтай (зурвас бүрд тусдаа төвлөрүүлэхгүй) — зурвасын хил дээр дамнуруу байхгүй хэсэгт
            // зэргэлдээ хоёр зурвасын ижил хэсгүүд нэг олонлог болж нийлнэ (хэрэглэгч 2026-11-18: «24 дугаартай арматур хэт олон тусдаа үүсээд
            // байна, үндсэн дамнуруу хооронд 1 үүсгэ» — шат, лифтний богино хана байхгүй газартаа ч олонлогийг хэрчиж байв).
            if (cMax - cMin < 2 * EdgeGap) return;
            int nAll = (int)Math.Floor((cMax - cMin - 2 * EdgeGap) / step) + 1;
            double firstAll = cMin + (cMax - cMin - (nAll - 1) * step) / 2;
            var open = new Dictionary<string, BbSlabBarSet>();   // хэсэг → үргэлжилж буй олонлог (зурвас дамжина)
            for (int b = 0; b + 1 < cs.Count; b++)
            {
                double c0 = cs[b], c1 = cs[b + 1], cm = (c0 + c1) / 2;
                int i0 = b == 0 ? 0 : Math.Max(0, (int)Math.Ceiling((c0 - firstAll) / step - 1e-9));
                int i1 = b + 2 == cs.Count ? nAll - 1 : Math.Min(nAll - 1, (int)Math.Ceiling((c1 - firstAll) / step - 1e-9) - 1);
                int n = i1 - i0 + 1;
                if (n < 1) continue;
                double first = firstAll + i0 * step;
                // Зөрүүлгийн төв.  Доод үе: саваатай огтлолцох үндсэн тулгуурын тэнхлэг (зурвасын дунд шугам дээр).  Дээд үе: огтлолцох зэргэлдээ
                // хоёр тулгуурын (үндсэн, туслах) дунд цэг — тулгуур дээр дээд саваа тасралтгүй өнгөрнө.
                var laps = new List<double>();
                var cross = new List<double>();
                foreach (BbSlabSupport s in sup)
                {
                    double a0 = alongX ? s.X0 : s.Y0, a1 = alongX ? s.X1 : s.Y1, k0 = alongX ? s.Y0 : s.X0, k1 = alongX ? s.Y1 : s.X1;
                    double len = Math.Sqrt((a1 - a0) * (a1 - a0) + (k1 - k0) * (k1 - k0));
                    if (len < 1000 || Math.Abs(k1 - k0) / len < 0.5) continue;      // саваатай 30°-аас бага өнцөгтэй — огтлолцохгүй
                    double t = (cm - k0) / (k1 - k0);
                    if (t < -0.02 || t > 1.02) continue;
                    cross.Add(a0 + (a1 - a0) * t);
                    if (s.Main) laps.Add(a0 + (a1 - a0) * t);
                }
                laps.Sort();
                for (int i = laps.Count - 1; i > 0; i--) if (laps[i] - laps[i - 1] < 600) laps.RemoveAt(i);
                if (top)
                {
                    cross.Sort();
                    for (int i = cross.Count - 1; i > 0; i--) if (cross[i] - cross[i - 1] < 600) cross.RemoveAt(i);
                    laps = new List<double>();
                    for (int i = 0; i + 1 < cross.Count; i++) if (cross[i + 1] - cross[i] >= MinTopBay) laps.Add(Math.Round((cross[i] + cross[i + 1]) / 2));
                }

                // Саваа бүрийн хэрчмүүд (өөрийн шугамаар).  Зэргэлдээ саваануудын үзүүр шулуун шугамаар (ташуу ирмэг) өөрчлөгдөж байвал нэг
                // олонлог — тогтмол бол энгийн, шилжилттэй бол «урт нь хувьсах» (Revit: varying length set, үзүүр нь ирмэгийн нүүрэнд бэхлэгдэнэ).
                var rows = new List<List<double[]>>();
                for (int i = 0; i < n; i++) rows.Add(Intervals(p, alongX, first + i * step));
                // Саваа бүрийн хэсэглэлийн (зөрүүлгийн байрлалуудын) гарын үсэг: ижил бол нэг олонлогт орно.  Үзүүрийн зоолтод EmbedReserve нөөц.
                double stockFull = p.StockMm - 2 * leg, stockSig = stockFull - EmbedReserve;
                var sig = rows.Select(rw => rw.Select(iv => string.Join(",", Pieces(Math.Round(iv[0]), Math.Round(iv[1]), laps, lap, stockSig).Skip(1).Select(x => x.Lo.ToString("0")))).ToList()).ToList();
                int g0 = 0;
                while (g0 < n)
                {
                    int m = rows[g0].Count, g1 = g0;
                    var d0 = new double[m]; var d1 = new double[m];
                    // Нум ирмэг дээрх үзүүр: шулуун хуульгүй — үзүүрүүд ArcTol дотор байх саваануудыг нэг (тогтмол, хамгийн богино урттай) олонлогт.
                    var in0 = new double[m]; var out0 = new double[m]; var in1 = new double[m]; var out1 = new double[m];
                    for (int j = 0; j < m; j++) { in0[j] = out0[j] = rows[g0][j][0]; in1[j] = out1[j] = rows[g0][j][1]; }
                    // Үзүүр «нумын горим»-д: эхний эсвэл хоёр дахь саваа нум ирмэгт тулсан (нум эхлэхийн өмнөх ганц шулуун ирмэгийн саваа нумын
                    // олонлогт орно — тусдаа ганц саваатай олонлог болохгүй).
                    var arcM0 = new bool[m]; var arcM1 = new bool[m];
                    bool nextSame = g0 + 1 < n && rows[g0 + 1].Count == m;
                    for (int j = 0; j < m; j++)
                    {
                        // Нумын өмнөх шулуун ирмэгийн саваа нумын гөлгөр үргэлжлэл дээр байвал л (дараагийн гурван савааны экстраполяц) нумын олонлогт.
                        arcM0[j] = rows[g0][j][2] > 0.5 || (nextSame && rows[g0 + 1][j][2] > 0.5 && Smooth(rows, j, 0, g0 + 3, g0 + 2, g0 + 1, g0, n, m));
                        arcM1[j] = rows[g0][j][3] > 0.5 || (nextSame && rows[g0 + 1][j][3] > 0.5 && Smooth(rows, j, 1, g0 + 3, g0 + 2, g0 + 1, g0, n, m));
                        if (nextSame && !arcM0[j]) d0[j] = rows[g0 + 1][j][0] - rows[g0][j][0];
                        if (nextSame && !arcM1[j]) d1[j] = rows[g0 + 1][j][1] - rows[g0][j][1];
                    }
                    bool closing = false;
                    while (!closing && g1 + 1 < n && rows[g1 + 1].Count == m)
                    {
                        bool ok = true, close = false;
                        int q = g1 + 1 - g0;
                        for (int j = 0; j < m && ok; j++)
                        {
                            double[] nx = rows[g1 + 1][j], fs = rows[g0][j];
                            // Нум ирмэг: үзүүр нумыг дагаж аажим өөрчлөгдөж байвал нэг (хувьсах урттай) олонлог; нумын дараах эхний шулуун ирмэгийн
                            // саваа олонлогийг хаана.  Шулуун хууль: тэмдэглэгээнээс үл хамааран хуульд таарч байвал үргэлжилнэ.
                            // Нумын олонлог нэг гөлгөр нүүрэн дээр л үргэлжилнэ (өмнөх гурван савааны экстраполяцаас ArcSmooth дотор) — өөр нум / хугарал
                            // орвол Revit-ийн хувьсах олонлог нэг нүүрэнд бэхлэгддэг тул саваа бетоноос гарна.
                            if (arcM0[j])
                            {
                                if (Math.Abs(nx[0] - rows[g1][j][0]) > ArcJump || (g1 - g0 >= 2 && !Smooth(rows, j, 0, g1 - 2, g1 - 1, g1, g1 + 1, n, m)) || (g1 - g0 < 2 && nx[2] < 0.5 && q > 1)) ok = false;
                                else if (nx[2] < 0.5) close = true;
                            }
                            else if (Math.Abs(nx[0] - (fs[0] + q * d0[j])) > LinTol || (q == 1 && nx[2] > 0.5)) ok = false;
                            if (arcM1[j])
                            {
                                if (Math.Abs(nx[1] - rows[g1][j][1]) > ArcJump || (g1 - g0 >= 2 && !Smooth(rows, j, 1, g1 - 2, g1 - 1, g1, g1 + 1, n, m)) || (g1 - g0 < 2 && nx[3] < 0.5 && q > 1)) ok = false;
                                else if (nx[3] < 0.5) close = true;
                            }
                            else if (Math.Abs(nx[1] - (fs[1] + q * d1[j])) > LinTol || (q == 1 && nx[3] > 0.5)) ok = false;
                            // Зөрүүлгийн байрлалууд бүлгийн бүх саваанд ижил байх ёстой.  Боломжит тулгуурын жагсаалтаар биш, жинхэнэ хэсэглэлээр
                            // харьцуулна — ташуу ирмэгийн дагуу үзүүр тулгуур давах бүрд олонлог тасардаг байв (хэрэглэгч 2026-11-18: «хэт олон арматур»).
                            if (ok && sig[g1 + 1][j] != sig[g0][j]) ok = false;
                        }
                        if (!ok) break;
                        closing = close;
                        g1++;
                        for (int j = 0; j < m; j++)
                        {
                            double[] nx = rows[g1][j];
                            in0[j] = Math.Max(in0[j], nx[0]); out0[j] = Math.Min(out0[j], nx[0]); in1[j] = Math.Min(in1[j], nx[1]); out1[j] = Math.Max(out1[j], nx[1]);
                        }
                    }
                    int cnt = g1 - g0 + 1, gm = (g0 + g1) / 2;
                    double cg = first + (g0 + g1) / 2.0 * step, cFirst = first + g0 * step, cgm = first + gm * step;
                    var seen = new HashSet<string>();
                    for (int j = 0; j < m; j++)
                    {
                        double v0 = cnt < 2 || Math.Abs(d0[j]) < 0.5 ? 0 : d0[j], v1 = cnt < 2 || Math.Abs(d1[j]) < 0.5 ? 0 : d1[j];
                        // Нум ирмэгийн үзүүр: саваа бүр өөрийн урттай (arc0 / arc1) — эхний савааны утгаас эхэлнэ; ганц саваа / тэгш бол тогтмол.
                        bool arc0 = arcM0[j] && cnt > 1 && in0[j] - out0[j] > LinTol, arc1 = arcM1[j] && cnt > 1 && out1[j] - in1[j] > LinTol;
                        double a0f = rows[g0][j][0], a1f = rows[g0][j][1], a0l = arc0 ? rows[g1][j][0] : a0f + (cnt - 1) * v0, a1l = arc1 ? rows[g1][j][1] : a1f + (cnt - 1) * v1;
                        if (arcM0[j] && !arc0) a0f = a0l = in0[j];
                        if (arcM1[j] && !arc1) a1f = a1l = in1[j];
                        double a0In = arc0 ? in0[j] : Math.Max(a0f, a0l), a0Out = arc0 ? out0[j] : Math.Min(a0f, a0l), a1In = arc1 ? in1[j] : Math.Min(a1f, a1l), a1Out = arc1 ? out1[j] : Math.Max(a1f, a1l);
                        if (a1In - a0In < 300) continue;
                        double s0 = arc0 ? Embed(sup, alongX, rows[gm][j][0], cgm, -1) : Embed(sup, alongX, (a0f + a0l) / 2, cg, -1);
                        double s1 = arc1 ? Embed(sup, alongX, rows[gm][j][1], cgm, +1) : Embed(sup, alongX, (a1f + a1l) / 2, cg, +1);
                        // Ташуу (урт нь хувьсах) үзүүр ч тулгуур руу зоогдоно (хэрэглэгч 2026-11-18: «variable арматур дамнуруунд зоож хий»): ташуу дамнурууны
                        // цаад нүүр ирмэгтэй параллель тул савааны дагуух зоолт бүх саваанд ижил — үзүүр тэр нүүрнээс тогтмол зайд бэхлэгдэнэ.
                        double e0 = s0 > 0 ? Math.Max(0, s0 - SupportCover) : -p.CoverSide, e1 = s1 > 0 ? Math.Max(0, s1 - SupportCover) : -p.CoverSide;
                        double slack0 = a0In - a0Out, slack1 = a1Out - a1In;
                        // Дотор талын (хамгийн богино) саваагаар хэсэглэнэ; хувьсах үзүүрийн хэсэг хамгийн урт саваанд савааны уртаас хэтэрвэл л нөөцтэй.
                        double stock = stockFull;
                        List<double> lapsJ = laps;
                        // Бүлгийн бүх саваанд ижил хэсэглэл (эхний савааных); захын хэсэг зоолттойгоо савааны уртаас хэтэрвэл дотор талын саваагаар дахин.
                        List<Piece> ps = Pieces(Math.Round(rows[g0][j][0]), Math.Round(rows[g0][j][1]), lapsJ, lap, stockSig);
                        ps[0].Lo = Math.Round(a0In - e0); ps[ps.Count - 1].Hi = Math.Round(a1In + e1);
                        if (ps[0].Hi - ps[0].Lo + slack0 > stock || ps[ps.Count - 1].Hi - ps[ps.Count - 1].Lo + slack1 > stock || (ps.Count == 1 && ps[0].Hi - ps[0].Lo + slack0 + slack1 > stock))
                        {
                            ps = Pieces(Math.Round(a0In - e0), Math.Round(a1In + e1), lapsJ, lap, stock);
                            // Хувьсах үзүүрийн хэсэг хамгийн урт саваанд савааны уртаас хэтэрвэл тэр хэсгийг л хоёр хуваана: тогтмол урттай хэсэг +
                            // үзүүрийн богино (≥ 1.5 м) хувьсах хэсэг.  Савааны уртыг бүхэлд нь багасгаж олон богино хэсэг үүсгэхээс дээр.
                            Piece pl = ps[ps.Count - 1];
                            if (pl.Hi - pl.Lo + slack1 > stock && pl.Hi - pl.Lo >= 2500 && 1500 + slack1 <= stock)
                            {
                                double cut = pl.Hi - 1500;
                                ps.Add(new Piece { Lo = cut, Hi = pl.Hi });
                                pl.Hi = cut + lap;
                            }
                            Piece pf = ps[0];
                            if (pf.Hi - pf.Lo + slack0 > stock && pf.Hi - pf.Lo >= 2500 && 1500 + slack0 <= stock)
                            {
                                double cut = pf.Lo + 1500;
                                ps.Insert(0, new Piece { Lo = pf.Lo, Hi = cut });
                                pf.Lo = cut - lap;
                            }
                            if (ps[0].Hi - ps[0].Lo + slack0 > stock || ps[ps.Count - 1].Hi - ps[ps.Count - 1].Lo + slack1 > stock || (ps.Count == 1 && ps[0].Hi - ps[0].Lo + slack0 + slack1 > stock))
                                ps = Pieces(Math.Round(a0In - e0), Math.Round(a1In + e1), lapsJ, lap, stock - slack0 - slack1);
                        }
                        for (int k = 0; k < ps.Count; k++)
                        {
                            bool vary0 = k == 0 && (v0 != 0 || arc0), vary1 = k == ps.Count - 1 && (v1 != 0 || arc1);
                            double A0 = k == 0 ? Math.Round(a0f - e0) : ps[k].Lo, A1 = k == ps.Count - 1 ? Math.Round(a1f + e1) : ps[k].Hi;
                            // Өмнөх бүлгийн (эсвэл өмнөх зурвасын) ижил хэсэгтэй бол нэг олонлог болгож үргэлжлүүлнэ: тогтмол үзүүр ижил, хувьсах
                            // үзүүр нэг хуулиар (шулуун: ижил алхам, нум: гөлгөр) үргэлжилж байх, дунд нь зэрэгцээ үндсэн тулгуур байхгүй байх.
                            string key = (vary0 || vary1 ? j + ":" : "") + k + "/" + ps.Count + "|" + (vary0 ? (arc0 ? "arc" : "lin") : A0.ToString("0")) + "|" + (vary1 ? (arc1 ? "arc" : "lin") : A1.ToString("0"));
                            double[] ne0 = null, ne1 = null;
                            if (vary0 && arc0) { ne0 = new double[cnt]; for (int q = 0; q < cnt; q++) ne0[q] = Math.Round(rows[g0 + q][j][0] - e0); }
                            if (vary1 && arc1) { ne1 = new double[cnt]; for (int q = 0; q < cnt; q++) ne1[q] = Math.Round(rows[g0 + q][j][1] + e1); }
                            seen.Add(key);
                            if (open.TryGetValue(key, out BbSlabBarSet prev) && Math.Abs(cFirst - (prev.Hi + step)) < 1 && !Separated(par, prev.Hi, cFirst, Math.Min(A0, prev.A0), Math.Max(A1, prev.A1))
                                && Continues(prev.E0, ne0, prev.A0, prev.D0, prev.Count, A0, vary0 && !arc0 ? v0 : 0, vary0) && Continues(prev.E1, ne1, prev.A1, prev.D1, prev.Count, A1, vary1 && !arc1 ? v1 : 0, vary1))
                            {
                                if (ne0 != null) prev.E0 = prev.E0.Concat(ne0).ToArray();
                                if (ne1 != null) prev.E1 = prev.E1.Concat(ne1).ToArray();
                                prev.Count += cnt; prev.Hi = cFirst + (cnt - 1) * step;
                                continue;
                            }
                            var set = new BbSlabBarSet
                            {
                                Top = top, AlongX = alongX, D = d, A0 = A0, A1 = A1, Across0 = cFirst, Count = cnt, Step = step, Z = z,
                                Leg0 = leg, Leg1 = leg, Lo = cFirst, Hi = cFirst + (cnt - 1) * step, D0 = vary0 && !arc0 ? v0 : 0, D1 = vary1 && !arc1 ? v1 : 0,
                            };
                            set.E0 = ne0; set.E1 = ne1;
                            res.Sets.Add(set);
                            open[key] = set;
                        }
                    }
                    foreach (string k in open.Keys.Where(k => !seen.Contains(k)).ToList()) open.Remove(k);
                    g0 = g1 + 1;
                }
            }
        }

        /// <summary>prevHi ба cFirst мөрийн хооронд [a0, a1] хэрчимтэй 1 м-ээс илүү давхцах зэрэгцээ үндсэн тулгуур байгаа эсэх.</summary>
        static bool Separated(List<double[]> par, double prevHi, double cFirst, double a0, double a1)
        {
            foreach (double[] s in par)
            {
                if (s[0] < prevHi - 1 || s[0] > cFirst + 1) continue;
                if (Math.Min(a1, s[2]) - Math.Max(a0, s[1]) >= 1000) return true;
            }
            return false;
        }

        /// <summary>Шинэ бүлгийн үзүүр өмнөх олонлогийн хуулийг үргэлжлүүлж байгаа эсэх (тогтмол үзүүрт түлхүүр нь ижил тул үнэн).</summary>
        static bool Continues(double[] prevE, double[] newE, double prevA, double prevD, int prevCount, double a, double d, bool vary)
        {
            if (!vary) return prevE == null && Math.Abs(prevD) < 0.5;
            if (newE != null)
            {
                if (prevE == null) return false;
                int n = prevE.Length;
                if (Math.Abs(newE[0] - prevE[n - 1]) > ArcJump) return false;
                return n < 3 || Math.Abs(newE[0] - (3 * prevE[n - 1] - 3 * prevE[n - 2] + prevE[n - 3])) <= ArcSmooth;
            }
            return prevE == null && Math.Abs(prevD) > 0.5 && Math.Abs(prevD - d) < 0.5 && Math.Abs(prevA + prevD * prevCount - a) <= 40;
        }

        /// <summary>a, b, c мөрийн үзүүрээс (квадрат экстраполяц) t мөрийн үзүүр ArcSmooth дотор таарч байгаа эсэх.</summary>
        static bool Smooth(List<List<double[]>> rows, int j, int e, int a, int b, int c, int t, int n, int m)
        {
            foreach (int i in new[] { a, b, c, t }) if (i < 0 || i >= n || rows[i].Count != m) return false;
            double pred = 3 * rows[c][j][e] - 3 * rows[b][j][e] + rows[a][j][e];
            return Math.Abs(rows[t][j][e] - pred) <= ArcSmooth;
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
