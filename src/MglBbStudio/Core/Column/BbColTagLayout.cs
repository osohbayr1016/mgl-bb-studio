using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Баганын огтлолын нэг ажлын арматур (харагдацын r, u — дурын ижил нэгж).</summary>
    public sealed class BbColBar
    {
        public long Id;
        public double R, U;
        /// <summary>Бүлгийн түлхүүр (позиц / төрөл) — нэг эгнээний ижил түлхүүртэй ширхгүүд НЭГ шошготой.</summary>
        public string Key = "";
    }

    /// <summary>Дэлгээсийн хомутын олонлог: гишүүний дагуух муж ба хөндлөн огтлол дахь хэмжээ (талбай).</summary>
    public sealed class BbStirrupSpan
    {
        public long Id;
        public double U0, U1, Size;
    }

    /// <summary>
    /// Баганын дэлгээс (хэрэглэгч 2026-11-10): MRA-г хомут бүрт биш, ХАМГИЙН ТОМ ГАДНА хомутад л.  Олонлогийн мужийн талаас илүүг
    /// өөрөөс нь том (≥ 5 %) хомутын олонлогууд хамарч байвал хасна — дотор хомут / C-хомут унана, гадна хомут бүс бүрдээ үлдэнэ.
    /// </summary>
    public static class BbStirrupOuter
    {
        public static HashSet<long> Drop(IList<BbStirrupSpan> sets)
        {
            var drop = new HashSet<long>();
            foreach (BbStirrupSpan s in sets)
            {
                double len = s.U1 - s.U0;
                if (len <= 0) continue;
                // Том олонлогуудын мужийн НЭГДЭЛ s-ийн мужид хэдийг хамарч байна.
                var iv = sets.Where(t => t.Id != s.Id && t.Size > s.Size * 1.05)
                    .Select(t => new[] { Math.Max(t.U0, s.U0), Math.Min(t.U1, s.U1) }).Where(x => x[1] > x[0]).OrderBy(x => x[0]).ToList();
                double covered = 0, at = s.U0;
                foreach (double[] x in iv)
                {
                    double a = Math.Max(x[0], at);
                    if (x[1] > a) { covered += x[1] - a; at = x[1]; }
                }
                if (covered >= 0.5 * len) drop.Add(s.Id);
            }
            return drop;
        }
    }

    /// <summary>Хомут: шошгоны хөл тавих цэг (зүүн хөлийн дунд).</summary>
    public sealed class BbColStirrup
    {
        public long Id;
        public double R, U;
        /// <summary>Позицын түлхүүр — нэгтгэх горимд ижил түлхүүртэй хомутууд НЭГ шошготой (хоосон = тус тусдаа).</summary>
        public string Key = "";
    }

    public sealed class BbColTagLeader
    {
        public long Id;
        public double EndR, EndU, ElbowR;
    }

    public sealed class BbColTag
    {
        public bool Stirrup;
        /// <summary>Шошго баруун талд (хөлийн хугарал ширхгийн баруун талд).</summary>
        public bool Right;
        /// <summary>Бичвэрийн тэгшлэх ирмэг (r) — дээд / доод бүсийн шошго огтлолын нүүрэнд тэгшилнэ; NaN = хажуугийн баганын ирмэг (хэмжээсийн цаана).</summary>
        public double AlignR = double.NaN;
        public double HeadU;
        public readonly List<BbColTagLeader> Leaders = new List<BbColTagLeader>();
    }

    /// <summary>
    /// GATEWAY A блокийн баганын огтлол (Б-1 S1, S4; 2026-11-09 хэмжсэн): бүх шошго ЗҮҮН талд нэг баганад (баруун ирмэг нь тэгшилсэн),
    /// нэг эгнээний (ижил өндөр) ижил позицын ширхгүүд НЭГ шошготой — хөл бүр шошгоны өндөрт ширхгийн зүүн талд (≈ 1.7 мм) хугарч ширхэг рүү.
    /// Дээд эгнээний шошго ширхгээс 4.2 мм дээр, доод нь 4.2 мм доор, дунд нь 3 мм дээр; хомутынх хомутын зүүн хөлийн өндөрт.
    /// Шошгонууд давхцахгүй (босоо алхам).  Бүх зай цаасны мм × <paramref name="paper"/> (загварын нэгж / цаасны мм).
    /// </summary>
    public static class BbColTagLayout
    {
        public static List<BbColTag> Plan(IList<BbColBar> bars, IList<BbColStirrup> stirrups, double paper, double pitchPaperMm = 5.5, bool right = false, bool mergeRows = false, IList<double> avoidU = null)
        {
            var tags = new List<BbColTag>();
            double el = (right ? 1.7 : -1.7) * paper;   // хугарал: ширхгээс шошгоны тал руу
            if (bars.Count > 0)
            {
                double rowTol = 6 * paper;   // ≈ 150 мм (1:25) — нэг эгнээ
                var rows = new List<List<BbColBar>>();
                foreach (BbColBar b in bars.OrderByDescending(b => b.U))
                {
                    List<BbColBar> row = rows.LastOrDefault();
                    if (row != null && Math.Abs(row.Average(x => x.U) - b.U) <= rowTol * 0.25) row.Add(b);
                    else rows.Add(new List<BbColBar> { b });
                }
                for (int i = 0; i < rows.Count; i++)
                {
                    double u = rows[i].Average(x => x.U);
                    double off = rows.Count == 1 ? 4.2 : i == 0 ? 4.2 : i == rows.Count - 1 ? -4.2 : 3;
                    foreach (var g in rows[i].GroupBy(b => b.Key ?? "", StringComparer.Ordinal).OrderBy(g => right ? -g.Max(b => b.R) : g.Min(b => b.R)))
                    {
                        var t = new BbColTag { HeadU = u + off * paper, Right = right };
                        foreach (BbColBar b in g.OrderBy(b => b.R))
                            t.Leaders.Add(new BbColTagLeader { Id = b.Id, EndR = b.R, EndU = b.U, ElbowR = b.R + el });
                        tags.Add(t);
                    }
                }
                // Позицыг ДЭЭД / ДООД бүсэд нэг нэг шошготой (хэрэглэгч 2026-11-11, Жишээ-1.pdf): ижил дугаартай ширхэг бүрийг шошгонд холбохгүй —
                // бүс бүрд тухайн позицын хамгийн олон ширхэгтэй (тэнцвэл захын) ЭГНЭЭГ л шошголно.  Өмнөх «бүх ширхгийг нэг шошгонд» нь
                // хөлийн зураасаар хол ширхгүүдийг огтлолыг хөндлөн холбож байв.  Дунд эгнээнд шошгоны талын хагасын ширхгүүд л хөлтэй.
                if (mergeRows && rows.Count > 0)
                {
                    double uTop = rows[0].Average(x => x.U), uBot = rows[rows.Count - 1].Average(x => x.U), uMid = (uTop + uBot) / 2;
                    double rMid = (bars.Min(b => b.R) + bars.Max(b => b.R)) / 2;
                    var keyOf = bars.GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First().Key ?? "");
                    var kept = new List<BbColTag>();
                    foreach (var g in tags.GroupBy(t => (t.Leaders[0].EndU >= uMid ? "T|" : "B|") + keyOf[t.Leaders[0].Id], StringComparer.Ordinal))
                    {
                        bool top = g.Key[0] == 'T';
                        BbColTag best = g.OrderByDescending(t => t.Leaders.Count)
                            .ThenByDescending(t => top ? t.Leaders[0].EndU : -t.Leaders[0].EndU).First();
                        double u = best.Leaders[0].EndU;
                        bool edgeRow = Math.Abs(u - uTop) < rowTol * 0.25 || Math.Abs(u - uBot) < rowTol * 0.25;
                        if (!edgeRow && best.Leaders.Count > 1)
                        {
                            List<BbColTagLeader> near = best.Leaders.Where(l => right ? l.EndR >= rMid : l.EndR <= rMid).ToList();
                            if (near.Count == 0) near.Add(right ? best.Leaders.OrderByDescending(l => l.EndR).First() : best.Leaders.OrderBy(l => l.EndR).First());
                            best.Leaders.Clear();
                            best.Leaders.AddRange(near);
                        }
                        kept.Add(best);
                    }
                    tags = kept.OrderByDescending(t => t.HeadU).ToList();
                }
            }
            var stByKey = new Dictionary<string, BbColTag>(StringComparer.Ordinal);
            foreach (BbColStirrup s in stirrups)
            {
                // Нэгтгэх горим: ижил позицын хомутууд НЭГ шошготой, НЭГ хөлтэй (9 × «⑧ ø10x100» → 1) — олон хөл сэнс шиг тарж хол хомутуудыг
                // холбодог байв (хэрэглэгч 2026-11-11).
                if (mergeRows && !string.IsNullOrEmpty(s.Key) && stByKey.ContainsKey(s.Key)) continue;
                var t = new BbColTag { Stirrup = true, HeadU = s.U, Right = right };
                t.Leaders.Add(new BbColTagLeader { Id = s.Id, EndR = s.R, EndU = s.U, ElbowR = s.R + el });
                tags.Add(t);
                if (mergeRows && !string.IsNullOrEmpty(s.Key)) stByKey[s.Key] = t;
            }
            // Давхцалгүй: дээрээс доош алхамаар (дээд эгнээ хэвээр, доошлуулна).
            double[] hu = BbTagRoles.Separate(tags.Select(t => t.HeadU).ToList(), pitchPaperMm * paper);
            // Нэгтгэсэн горимд шошгоны багана огтлолын эргэн тойронд ТЭНЦҮҮ (зөвхөн доош түлхэгдэж доод хэмжээсийг давдаг байв).
            double shift = mergeRows && tags.Count > 0 ? tags.Average(t => t.HeadU) - hu.Average() : 0;
            for (int i = 0; i < tags.Count; i++) tags[i].HeadU = hu[i] + shift;
            // Хэвтээ тэнхлэгийн шугам (ба түүний дугуй тэмдэг) дээр шошго буухгүй: ±3 мм-ээс доош түлхэж, дараагийнхыг алхмаар нь дагуулна.
            if (avoidU != null && avoidU.Count > 0)
            {
                double clear = 3 * paper, pitch = pitchPaperMm * paper, prev = double.MaxValue;
                foreach (BbColTag t in tags.OrderByDescending(t => t.HeadU).ToList())
                {
                    double h = Math.Min(t.HeadU, prev - pitch);
                    for (int guard = 0; guard < avoidU.Count + 1; guard++)
                    {
                        double hit = double.NaN;
                        foreach (double g in avoidU) if (Math.Abs(h - g) < clear - 1e-9) { hit = g; break; }
                        if (double.IsNaN(hit)) break;
                        h = hit - clear;
                    }
                    t.HeadU = h;
                    prev = h;
                }
            }
            return tags;
        }

        /// <summary>
        /// Жишээ-1.pdf 4-3 «БАГАНА Б-1 ОГТЛОЛ» (хэрэглэгч 2026-11-11: «шошгыг дээд доод бүсэд хуваарилж тавьсан»):
        /// <list type="bullet">
        /// <item>ДЭЭД эгнээний ширхгийн шошго огтлолын ДЭЭР, ДООД эгнээнийх ДООР давхарлаж; бүс бүр ЗҮҮН / БАРУУН овоотой (позицын ширхгүүдийн
        /// дундаж аль хагаст байгаагаар).  Позиц бүр бүсдээ НЭГ шошготой, хөл нь тэр эгнээний өөрийн ширхэг бүр рүү ташуу (сэнс).  Зүүн овоо
        /// огтлолын зүүн нүүрэнд баруун ирмэгээр, баруун овоо баруун нүүрэнд зүүн ирмэгээр тэгшилнэ; нүүрнээс 6.5 мм, алхам 5 мм.</item>
        /// <item>ХАЖУУГИЙН (дунд эгнээний) ширхэг: эгнээ бүрт өөрийн өндөрт, ӨӨРИЙН талд хэвтээ хөлтэй; хоёр талд ижил позиц бол үндсэн талд л.</item>
        /// <item>Хомут: позиц бүрт нэг шошго, нэг хөл, үндсэн талын хажуугийн баганад; багтахгүй бол эсрэг талд.</item>
        /// </list>
        /// </summary>
        public static List<BbColTag> PlanBands(IList<BbColBar> bars, IList<BbColStirrup> stL, IList<BbColStirrup> stR, double paper,
            double r0, double r1, double u0, double u1, bool right, bool overflow, IList<double> avoidU = null, bool once = false, bool adjacentOnly = false)
        {
            var tags = new List<BbColTag>();
            double centre = (r0 + r1) / 2;
            var rows = new List<List<BbColBar>>();
            foreach (BbColBar b in bars.OrderByDescending(b => b.U))
            {
                List<BbColBar> row = rows.LastOrDefault();
                if (row != null && Math.Abs(row.Average(x => x.U) - b.U) <= 1.5 * paper) row.Add(b);
                else rows.Add(new List<BbColBar> { b });
            }
            // ── Нэр дэвшигч бүлгүүд ──
            // Байрлал: 0 дээд-зүүн, 1 дээд-баруун, 2 доод-зүүн, 3 доод-баруун овоо; 4–7 хажуу (үндсэн тал дээд / доод бүс, эсрэг тал дээд / доод).
            // Хөл огтлолцохгүй байх дүрэм (хэрэглэгч 2026-11-11): эгнээг голоор нь хоёр хагаст; шошго ЗЭРЭГЦЭЭ (хооронд нь өөр позиц ороогүй)
            // ижил ширхгүүд рүү л (Runs); захын бүлэг доод түвшинд, ташуу хөл параллель.
            var cands = new List<KeyValuePair<int, List<BbColBar>>>();
            for (int pass = 0; pass < 2 && rows.Count > 0; pass++)
            {
                bool top = pass == 0;
                if (!top && rows.Count < 2) break;
                List<BbColBar> row = (top ? rows[0] : rows[rows.Count - 1]).OrderBy(x => x.R).ToList();
                if (adjacentOnly)
                {
                    foreach (bool stackRight in new[] { false, true })
                    {
                        List<BbColBar> half = row.Where(x => stackRight ? x.R > centre : x.R <= centre).ToList();
                        if (stackRight) half.Reverse();   // овооны талаас дотогш
                        foreach (List<BbColBar> run in Runs(half)) cands.Add(new KeyValuePair<int, List<BbColBar>>((top ? 0 : 2) + (stackRight ? 1 : 0), run));
                    }
                    continue;
                }
                // Үндсэн (хэрэглэгч 2026-11-11, 0.2.0.103-ын зургийг зөвшөөрсөн): позиц бүр эгнээндээ НЭГ шошготой, хөл нь тэр эгнээний БҮХ ижил
                // ширхэг рүү.  Овоо: ширхгүүдийн дундаж аль хагаст байна; яг голд (тэгш хэмтэй) бол цөөн шошготой овоонд.
                var sideOf = new Dictionary<string, bool>(StringComparer.Ordinal);
                var all = row.GroupBy(x => x.Key ?? "", StringComparer.Ordinal).ToList();
                foreach (var g in all.Where(g => Math.Abs(g.Average(x => x.R) - centre) > 2 * paper)) sideOf[g.Key] = g.Average(x => x.R) > centre;
                foreach (var g in all.Where(g => !sideOf.ContainsKey(g.Key)).OrderBy(g => g.Min(x => x.R)))
                    sideOf[g.Key] = sideOf.Values.Count(v => v) < sideOf.Values.Count(v => !v);
                foreach (bool stackRight in new[] { false, true })
                    foreach (var g in all.Where(g => sideOf[g.Key] == stackRight).OrderBy(g => stackRight ? g.Min(x => r1 - x.R) : g.Min(x => x.R - r0)))
                        cands.Add(new KeyValuePair<int, List<BbColBar>>((top ? 0 : 2) + (stackRight ? 1 : 0),
                            (stackRight ? g.OrderByDescending(x => x.R) : g.OrderBy(x => x.R)).ToList()));
            }
            if (rows.Count > 2)
            {
                double uTop = rows[0].Average(x => x.U), uBot = rows[rows.Count - 1].Average(x => x.U), uMid = (uTop + uBot) / 2;
                if (!adjacentOnly)
                {
                    // Үндсэн (хэрэглэгч 2026-11-11, Б-1 «3-3»: хоёр талд ㉗, ⑨ ижил): хажуугийн ширхгийг ДЭЭД / ДООД бүсээр бүсчилж, бүс бүрд
                    // дугаар бүр НЭГ шошготой — хөл нь тэр бүсийн ХОЁР талын бүх ижил ширхэг рүү (дээд / доод эгнээний шошготой адил цэгцтэй).
                    // Хоёр талд байвал үндсэн талд; зөвхөн нэг талд байвал тэр талдаа.
                    var faceBars = new List<KeyValuePair<bool, BbColBar>>();
                    for (int i = 1; i < rows.Count - 1; i++)
                        foreach (bool sr in new[] { false, true })
                        {
                            List<BbColBar> mine = rows[i].Where(x => sr ? x.R > centre : x.R <= centre).ToList();
                            if (mine.Count == 0) continue;
                            faceBars.Add(new KeyValuePair<bool, BbColBar>(sr, sr ? mine.OrderByDescending(x => x.R).First() : mine.OrderBy(x => x.R).First()));
                        }
                    foreach (bool upper in new[] { true, false })
                        foreach (var g in faceBars.Where(f => (f.Value.U >= uMid) == upper).GroupBy(f => f.Value.Key ?? "", StringComparer.Ordinal))
                        {
                            bool onMain = g.Any(f => f.Key == right), onOther = g.Any(f => f.Key != right);
                            bool tagMain = onMain || !onOther;
                            cands.Add(new KeyValuePair<int, List<BbColBar>>(4 + (tagMain ? 0 : 2) + (upper ? 0 : 1), g.Select(f => f.Value).ToList()));
                        }
                }
                else foreach (bool sr in new[] { right, !right })
                {
                    // Тал тус бүрийн ширхэг дээрээс доош (эгнээнд нэг: нүүрэнд хамгийн ойр нь).
                    var col = new List<BbColBar>();
                    for (int i = 1; i < rows.Count - 1; i++)
                    {
                        List<BbColBar> mine = rows[i].Where(x => sr ? x.R > centre : x.R <= centre).ToList();
                        if (mine.Count == 0) continue;
                        col.Add(sr ? mine.OrderByDescending(x => x.R).First() : mine.OrderBy(x => x.R).First());
                    }
                    // Үндсэн: талын ИЖИЛ ДУГААРТАЙ бүх ширхэг НЭГ шошгонд, өөр дугаартай нь тус тусдаа (хэрэглэгч 2026-11-11: «адил дугаартай бол
                    // нэгтгэж шошготой, өөр төрлүүд нь тавь») — дээд / доод хагасаар хуваахгүй.  adjacentOnly горимд хагас бүрд, зэрэгцээгээр.
                    foreach (bool upper in adjacentOnly ? new[] { true, false } : new[] { true })
                    {
                        List<BbColBar> zone = adjacentOnly ? col.Where(x => (x.U >= uMid) == upper).ToList() : col.ToList();
                        if (!upper) zone.Reverse();   // доод бүсэд доороос (захаас) эхэлнэ
                        // Бүсийн ижил позицын ширхгүүд нэг шошгонд (захын эгнээнийхтэй адил); adjacentOnly бол зөвхөн зэрэгцээ эгнээнийх.
                        List<List<BbColBar>> groups = adjacentOnly
                            ? Runs(zone)
                            : zone.GroupBy(x => x.Key ?? "", StringComparer.Ordinal).Select(g => g.ToList()).ToList();
                        foreach (List<BbColBar> run in groups)
                        {
                            string key = run[0].Key ?? "";
                            // Хоёр тал ТУС ТУСДАА шошготой — нэг талд шошголсон гээд нөгөө талын ижил ширхгийг орхихгүй
                            // (хэрэглэгч 2026-11-11: «баруун талын арматур дээр тавьчхаад зүүн талд байхгүй хэсэг байна»).
                            cands.Add(new KeyValuePair<int, List<BbColBar>>(4 + (sr == right ? 0 : 2) + (upper ? 0 : 1), run));
                        }
                    }
                }
            }
            // ── Позиц бүр огтлолд НЭГ шошготой (хэрэглэгч 2026-11-11: «огтлол дээр ижил арматурыг нэг шошгонд») ──
            // Хамгийн олон зэрэгцээ ширхэгтэй бүлэг нь шошго авна; тэнцвэл одоогоор цөөн шошготой байрлал (тэнцвэртэй тархана), дараа нь дугаараар.
            if (once)
            {
                var load = new int[8];
                var chosen = new List<KeyValuePair<int, List<BbColBar>>>();
                foreach (var g in cands.GroupBy(c => c.Value[0].Key ?? "", StringComparer.Ordinal).OrderByDescending(g => g.Max(c => c.Value.Count)))
                {
                    int best = g.Max(c => c.Value.Count);
                    KeyValuePair<int, List<BbColBar>> pick = g.Where(c => c.Value.Count == best).OrderBy(c => load[c.Key]).ThenBy(c => c.Key).First();
                    load[pick.Key]++;
                    chosen.Add(pick);
                }
                // Байрлал доторх анхны дарааллаа (захаас дотогш) хадгална.
                cands = cands.Where(c => chosen.Any(x => ReferenceEquals(x.Value, c.Value))).ToList();
            }
            // ── Дээд / доод овоо ──
            for (int loc = 0; loc < 4; loc++)
            {
                bool top = loc < 2, stackRight = loc % 2 == 1;
                List<List<BbColBar>> runs = cands.Where(c => c.Key == loc).Select(c => c.Value).ToList();
                var stack = new List<BbColTag>();
                // Баруун овоо зүүнээс хагас алхмаар (2.5 мм) дээр — хоёр овооны хэвтээ хөл нэг шугам болж ДАВХЦАХГҮЙ («㊲ ——— ㊾» байв).
                double stagger = stackRight && cands.Any(c => c.Key == loc - 1) ? 2.5 : 0;
                for (int i = 0; i < runs.Count; i++)
                {
                    double h = (6.5 + stagger + 5 * i) * paper;
                    var t = new BbColTag { Right = stackRight, HeadU = top ? u1 + h : u0 - h };
                    foreach (BbColBar x in runs[i])
                    {
                        double e = x.R + (stackRight ? 0.7 : -0.7) * Math.Abs(t.HeadU - x.U);
                        t.Leaders.Add(new BbColTagLeader { Id = x.Id, EndR = x.R, EndU = x.U, ElbowR = e });
                    }
                    stack.Add(t);
                }
                if (stack.Count == 0) continue;
                // Бүх ташуу хөл параллель (хавчихгүй) — овооны бичвэр хамгийн захын хугарлаас гадна тэгшилнэ.
                double align = stackRight
                    ? Math.Max(r1, stack.Max(q => q.Leaders.Max(l => l.ElbowR)) + paper)
                    : Math.Min(r0, stack.Min(q => q.Leaders.Min(l => l.ElbowR)) - paper);
                foreach (BbColTag q in stack) q.AlignR = align;
                tags.AddRange(stack);
            }
            // ── Хажуугийн шошго: бүлгийн дунд өндөрт, өөрийн талд ──
            var sideL = new List<BbColTag>();
            var sideR = new List<BbColTag>();
            foreach (var c in cands.Where(c => c.Key >= 4))
            {
                bool sr = c.Key < 6 ? right : !right;
                var t = new BbColTag { Right = sr, HeadU = c.Value.Average(x => x.U) };
                foreach (BbColBar x in c.Value.OrderByDescending(x => x.U))
                    t.Leaders.Add(new BbColTagLeader { Id = x.Id, EndR = x.R, EndU = x.U, ElbowR = x.R + (sr ? 1.7 : -1.7) * paper });
                (sr ? sideR : sideL).Add(t);
            }
            // ── Хомут ──
            double pitch = 4.6 * paper;
            Func<bool, List<BbColTag>> stirrupTags = sr =>
            {
                var res = new List<BbColTag>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (BbColStirrup s in sr ? stR : stL)
                {
                    if (!string.IsNullOrEmpty(s.Key) && !seen.Add(s.Key)) continue;
                    var t = new BbColTag { Stirrup = true, Right = sr, HeadU = s.U };
                    t.Leaders.Add(new BbColTagLeader { Id = s.Id, EndR = s.R, EndU = s.U, ElbowR = s.R + (sr ? 1.7 : -1.7) * paper });
                    res.Add(t);
                }
                return res;
            };
            List<BbColTag> mineSide = right ? sideR : sideL, otherSide = right ? sideL : sideR;
            List<BbColTag> st = stirrupTags(right);
            bool tight = (mineSide.Count + st.Count) * pitch > (u1 - u0) + 6 * paper;
            // Хомутын шошго ажлын арматурын шошго цөөн талд — хэвтээ хөл нь нөгөө шошгоны сэнстэй огтлолцох магадлал бага.
            if (overflow && st.Count > 0 && mineSide.Count > 0 && (tight || otherSide.Count < mineSide.Count)) otherSide.AddRange(stirrupTags(!right));
            else mineSide.AddRange(st);
            foreach (List<BbColTag> side in new[] { sideL, sideR })
            {
                if (side.Count == 0) continue;
                double[] hu = BbTagRoles.Separate(side.Select(t => t.HeadU).ToList(), pitch);
                double shift = side.Average(t => t.HeadU) - hu.Average();
                for (int i = 0; i < side.Count; i++) side[i].HeadU = hu[i] + shift;
                if (avoidU != null && avoidU.Count > 0)
                {
                    double clear = 3 * paper, prev = double.MaxValue;
                    foreach (BbColTag t in side.OrderByDescending(t => t.HeadU).ToList())
                    {
                        double h = Math.Min(t.HeadU, prev - pitch);
                        for (int guard = 0; guard < avoidU.Count + 1; guard++)
                        {
                            double hit = double.NaN;
                            foreach (double g in avoidU) if (Math.Abs(h - g) < clear - 1e-9) { hit = g; break; }
                            if (double.IsNaN(hit)) break;
                            h = hit - clear;
                        }
                        t.HeadU = h;
                        prev = h;
                    }
                }
                tags.AddRange(side);
            }
            return tags;
        }

        /// <summary>
        /// Дараалсан жагсаалтаас позиц бүрийн ЭХНИЙ (захад хамгийн ойр) тасралтгүй бүлгийг авна: «1,1,2,1,3,3» → [1,1], [2], [3,3] —
        /// хоёр дахь «1» (дунд нь «2» орсон) хөлгүй үлдэнэ.  Бүлгүүд жагсаалтын дарааллаараа, хооронд нь сүлжилдэхгүй тул хөл огтлолцохгүй.
        /// </summary>
        internal static List<List<BbColBar>> Runs(IList<BbColBar> ordered)
        {
            var runs = new List<List<BbColBar>>();
            var done = new HashSet<string>(StringComparer.Ordinal);
            string open = null;
            foreach (BbColBar x in ordered)
            {
                string k = x.Key ?? "";
                if (open != null && k == open) { runs[runs.Count - 1].Add(x); continue; }
                open = null;
                if (!done.Add(k)) continue;
                runs.Add(new List<BbColBar> { x });
                open = k;
            }
            return runs;
        }

        /// <summary>
        /// Талын дүрэм (хэрэглэгч 2026-11-10): бүх шошго <paramref name="right"/> талд; ажлын арматур + хомутын шошго багтахгүй
        /// (хамгийн доод шошго <paramref name="uMin"/>-аас доош) бөгөөд <paramref name="overflow"/> бол хомутын шошго ЭСРЭГ талд.
        /// <paramref name="stirrupsSame"/> / <paramref name="stirrupsOther"/> = хомутын хөлийн цэг тухайн талын хөл дээр.
        /// </summary>
        public static List<BbColTag> PlanSides(IList<BbColBar> bars, IList<BbColStirrup> stirrupsSame, IList<BbColStirrup> stirrupsOther,
            double paper, bool right, bool overflow, double uMin, double pitchPaperMm = 5.5, bool mergeRows = false, IList<double> avoidU = null)
        {
            List<BbColTag> all = Plan(bars, stirrupsSame, paper, pitchPaperMm, right, mergeRows, avoidU);
            if (!overflow || stirrupsSame.Count == 0 || bars.Count == 0 || all.Min(t => t.HeadU) >= uMin) return all;
            List<BbColTag> res = Plan(bars, new List<BbColStirrup>(), paper, pitchPaperMm, right, mergeRows, avoidU);
            res.AddRange(Plan(new List<BbColBar>(), stirrupsOther, paper, pitchPaperMm, !right, mergeRows, avoidU));
            return res;
        }
    }
}
