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
                // Ижил позицын шошгыг эгнээ харгалзахгүй НЭГ болгоно (хэрэглэгч 2026-11-10: 25 мөр → 10) — толгой нь ширхгүүдийн дундаж өндөрт.
                if (mergeRows)
                {
                    var merged = new List<BbColTag>();
                    var keyOf = bars.GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First().Key ?? "");
                    foreach (var g in tags.GroupBy(t => keyOf[t.Leaders[0].Id], StringComparer.Ordinal))
                    {
                        List<BbColTag> parts = g.ToList();
                        if (parts.Count == 1) { merged.Add(parts[0]); continue; }
                        var t = new BbColTag { Right = right };
                        foreach (BbColTag q in parts) t.Leaders.AddRange(q.Leaders);
                        t.HeadU = t.Leaders.Average(l => l.EndU);
                        merged.Add(t);
                    }
                    tags = merged;
                }
            }
            var stByKey = new Dictionary<string, BbColTag>(StringComparer.Ordinal);
            foreach (BbColStirrup s in stirrups)
            {
                // Нэгтгэх горим: ижил позицын хомутууд нэг шошгонд (9 × «⑧ ø10x100» → 1), толгой нь хөлүүдийн дундаж өндөрт.
                if (mergeRows && !string.IsNullOrEmpty(s.Key) && stByKey.TryGetValue(s.Key, out BbColTag same))
                {
                    same.Leaders.Add(new BbColTagLeader { Id = s.Id, EndR = s.R, EndU = s.U, ElbowR = s.R + el });
                    same.HeadU = same.Leaders.Average(l => l.EndU);
                    continue;
                }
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
