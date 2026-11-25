using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    public enum BbAsStatus { Ok, Low, High, NoRequired, NoRebar }

    /// <summary>Нэг огтлол дахь шаардлагатай (LIRA) ба тавигдсан (загвар) арматурын талбайн мөр.</summary>
    public sealed class BbAsRow
    {
        public long Id;
        public string Kind = "", Mark = "", Level = "", Where = "", Bars = "";
        /// <summary>мм².</summary>
        public double Required, Provided;
        public BbAsStatus Status;
        public double Ratio { get { return Required > 1e-6 ? Provided / Required : 0; } }
        public string StatusText
        {
            get
            {
                switch (Status)
                {
                    case BbAsStatus.Ok: return "Хангасан";
                    case BbAsStatus.Low: return "ДУТУУ";
                    case BbAsStatus.High: return "Хэт илүү";
                    case BbAsStatus.NoRebar: return "Арматургүй";
                    default: return "LIRA-д утгагүй";
                }
            }
        }
    }

    /// <summary>
    /// Загварт тавигдсан арматурын талбайг LIRA-ийн шаардлагатай As-тай тулгана.  Тавигдсан As = огтлолын хавтгайг
    /// огтолсон, гишүүний тэнхлэгтэй бараг параллель саваануудын талбай; дээд / доод = огтлолын өндрийн гадна гуравны нэгүүд.
    /// </summary>
    public static class BbAsCheck
    {
        /// <summary>Дутуу гэж үзэх зөрүү (2 % — бүхэлтгэлийн алдаа).</summary>
        public const double LowTol = 0.02;
        /// <summary>Хэт илүү: шаардлагатайгаас энэ дахин их.</summary>
        public const double HighFactor = 2.0;
        /// <summary>Гадна давхаргаас энэ зайд (мм) байгаа саваанууд ажлын арматурт тооцогдоно (хоёр дахь давхарга орно).</summary>
        public const double LayerBand = 100;

        public static double BarArea(double dMm) { return Math.PI * dMm * dMm / 4; }

        public static BbAsStatus Judge(double required, double provided, double highFactor = HighFactor)
        {
            if (provided <= 1e-6) return required > 1e-6 ? BbAsStatus.NoRebar : BbAsStatus.NoRequired;
            if (required <= 1e-6) return BbAsStatus.NoRequired;
            if (provided < required * (1 - LowTol)) return BbAsStatus.Low;
            if (provided > required * highFactor) return BbAsStatus.High;
            return BbAsStatus.Ok;
        }

        public sealed class Cut
        {
            public double Top, Bottom, Side, Total;
            /// <summary>Огтлолыг огтолсон саваа бүр: {өндөр v, хажуу s (side өгөөгүй бол 0), Ø}, мм — цэвэр зайн шалгалтад.</summary>
            public readonly List<double[]> Hits = new List<double[]>();
            public readonly Dictionary<double, int> TopBars = new Dictionary<double, int>(), BottomBars = new Dictionary<double, int>(), AllBars = new Dictionary<double, int>();
            public static string Text(Dictionary<double, int> bars)
            {
                return string.Join(" + ", bars.OrderByDescending(k => k.Key).Select(k => k.Value + "Ø" + k.Key.ToString("0.#", CultureInfo.InvariantCulture)));
            }
        }

        /// <summary>
        /// Огтлолын хавтгай: цэг <paramref name="o"/>, нормаль = гишүүний тэнхлэг <paramref name="axis"/> (нэгж), <paramref name="up"/> = огтлолын
        /// өндрийн чиг (нэгж), өндөр <paramref name="h"/> (мм, төв нь o).  Хавтгайг огтолсон, тэнхлэгтэй ≤ 30° өнцөгтэй хэрчмүүд тоологдоно;
        /// нэг савааны (Id + Bar) нэг л хэрчим.
        /// </summary>
        public static Cut Section(IEnumerable<BbBarSeg> segs, double[] o, double[] axis, double[] up, double h, double halfWidth = double.MaxValue, double[] side = null)
        {
            var cut = new Cut();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var hits = new List<double[]>();   // {v, Ø}
            foreach (BbBarSeg s in segs ?? Enumerable.Empty<BbBarSeg>())
            {
                double dx = s.Bx - s.Ax, dy = s.By - s.Ay, dz = s.Bz - s.Az, len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (len < 1e-6) continue;
                double cos = Math.Abs((dx * axis[0] + dy * axis[1] + dz * axis[2]) / len);
                if (cos < 0.866) continue;
                double ta = (s.Ax - o[0]) * axis[0] + (s.Ay - o[1]) * axis[1] + (s.Az - o[2]) * axis[2];
                double tb = (s.Bx - o[0]) * axis[0] + (s.By - o[1]) * axis[1] + (s.Bz - o[2]) * axis[2];
                if (ta * tb > 0) continue;
                double f = Math.Abs(ta - tb) < 1e-9 ? 0 : ta / (ta - tb);
                double px = s.Ax + f * dx - o[0], py = s.Ay + f * dy - o[1], pz = s.Az + f * dz - o[2];
                double v = px * up[0] + py * up[1] + pz * up[2];
                if (Math.Abs(v) > h / 2 + 5) continue;
                if (side != null && Math.Abs(px * side[0] + py * side[1] + pz * side[2]) > halfWidth + 5) continue;
                if (!seen.Add(s.Id + ":" + s.Bar)) continue;
                double a = BarArea(s.Dia), d = Math.Round(s.Dia, 1);
                cut.Total += a;
                cut.AllBars[d] = (cut.AllBars.TryGetValue(d, out int n0) ? n0 : 0) + 1;
                hits.Add(new[] { v, d });
                cut.Hits.Add(new[] { v, side != null ? px * side[0] + py * side[1] + pz * side[2] : 0, d });
            }
            // Дээд / доод ажлын арматур = тухайн хагасын хамгийн гадна давхаргаас LayerBand доторх саваанууд (2 давхарга хүртэл);
            // түүнээс дотогш байгаа нь хажуугийн (хийцийн) арматур.  GATEWAY C ДН-2-11 (550×1200): Ø25 ±528…548, хажуугийн Ø12 ±96…334.
            var up2 = hits.Where(x => x[0] > 1e-6).ToList();
            var dn2 = hits.Where(x => x[0] < -1e-6).ToList();
            double vTop = up2.Count > 0 ? up2.Max(x => x[0]) : 0, vBot = dn2.Count > 0 ? dn2.Min(x => x[0]) : 0;
            foreach (double[] x in hits)
            {
                double a = BarArea(x[1]);
                if (x[0] > 1e-6 && x[0] >= vTop - LayerBand) { cut.Top += a; cut.TopBars[x[1]] = (cut.TopBars.TryGetValue(x[1], out int n) ? n : 0) + 1; }
                else if (x[0] < -1e-6 && x[0] <= vBot + LayerBand) { cut.Bottom += a; cut.BottomBars[x[1]] = (cut.BottomBars.TryGetValue(x[1], out int n) ? n : 0) + 1; }
                else cut.Side += a;
            }
            return cut;
        }

        public static BbAsRow Row(long id, string kind, string mark, string level, string where, double requiredMm2, double providedMm2, string bars)
        {
            return new BbAsRow { Id = id, Kind = kind, Mark = mark ?? "", Level = level ?? "", Where = where, Required = requiredMm2, Provided = providedMm2, Bars = bars ?? "", Status = Judge(requiredMm2, providedMm2) };
        }

        public static BbXlsx.Sheet Sheet(IList<BbAsRow> rows, string title)
        {
            Func<double, string, string> N = (v, f) => v.ToString(f, CultureInfo.InvariantCulture);
            var sh = new BbXlsx.Sheet { Name = "As тулгалт", Title = title };
            sh.Header.AddRange(new[] { "Төрөл", "Тэмдэг", "Давхар", "Огтлол", "Шаардлагатай As, см²", "Тавигдсан As, см²", "Харьцаа", "Тавигдсан саваа", "Дүгнэлт", "Revit Id" });
            sh.Widths.AddRange(new double[] { 11, 12, 14, 26, 14, 14, 9, 24, 13, 11 });
            foreach (int c in new[] { 4, 5, 6 }) sh.Numeric.Add(c);
            sh.Left.Add(3); sh.Left.Add(7);
            foreach (BbAsRow r in rows.OrderBy(x => x.Status == BbAsStatus.Low || x.Status == BbAsStatus.NoRebar ? 0 : x.Status == BbAsStatus.High ? 1 : 2).ThenBy(x => x.Kind, StringComparer.Ordinal).ThenBy(x => x.Mark, StringComparer.Ordinal))
                sh.Rows.Add(new List<string> { r.Kind, r.Mark, r.Level, r.Where, N(r.Required / 100, "0.00"), N(r.Provided / 100, "0.00"), r.Required > 1e-6 ? N(r.Ratio, "0.00") : "", r.Bars, r.StatusText, r.Id.ToString() });
            return sh;
        }
    }
}
