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

    /// <summary>Хомут: шошгоны хөл тавих цэг (зүүн хөлийн дунд).</summary>
    public sealed class BbColStirrup
    {
        public long Id;
        public double R, U;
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
        public static List<BbColTag> Plan(IList<BbColBar> bars, IList<BbColStirrup> stirrups, double paper, double pitchPaperMm = 5.5, bool right = false)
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
            }
            foreach (BbColStirrup s in stirrups)
            {
                var t = new BbColTag { Stirrup = true, HeadU = s.U, Right = right };
                t.Leaders.Add(new BbColTagLeader { Id = s.Id, EndR = s.R, EndU = s.U, ElbowR = s.R + el });
                tags.Add(t);
            }
            // Давхцалгүй: дээрээс доош алхамаар (дээд эгнээ хэвээр, доошлуулна).
            double[] hu = BbTagRoles.Separate(tags.Select(t => t.HeadU).ToList(), pitchPaperMm * paper);
            for (int i = 0; i < tags.Count; i++) tags[i].HeadU = hu[i];
            return tags;
        }

        /// <summary>
        /// Талын дүрэм (хэрэглэгч 2026-11-10): бүх шошго <paramref name="right"/> талд; ажлын арматур + хомутын шошго багтахгүй
        /// (хамгийн доод шошго <paramref name="uMin"/>-аас доош) бөгөөд <paramref name="overflow"/> бол хомутын шошго ЭСРЭГ талд.
        /// <paramref name="stirrupsSame"/> / <paramref name="stirrupsOther"/> = хомутын хөлийн цэг тухайн талын хөл дээр.
        /// </summary>
        public static List<BbColTag> PlanSides(IList<BbColBar> bars, IList<BbColStirrup> stirrupsSame, IList<BbColStirrup> stirrupsOther,
            double paper, bool right, bool overflow, double uMin, double pitchPaperMm = 5.5)
        {
            List<BbColTag> all = Plan(bars, stirrupsSame, paper, pitchPaperMm, right);
            if (!overflow || stirrupsSame.Count == 0 || bars.Count == 0 || all.Min(t => t.HeadU) >= uMin) return all;
            List<BbColTag> res = Plan(bars, new List<BbColStirrup>(), paper, pitchPaperMm, right);
            res.AddRange(Plan(new List<BbColBar>(), stirrupsOther, paper, pitchPaperMm, !right));
            return res;
        }
    }
}
