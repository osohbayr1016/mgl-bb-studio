using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Тайрах жагсаалтын нэг мөр: нэг диаметрийн ижил урттай саваанууд.</summary>
    public sealed class BbCutItem
    {
        public double Dia, LengthMm;
        public int Count;
        public BbCutItem() { }
        public BbCutItem(double dia, double lengthMm, int count) { Dia = dia; LengthMm = lengthMm; Count = count; }
    }

    /// <summary>Нэг шилбэнээс тайрах схем: тайралтууд (мм), хэдэн шилбэ ингэж тайрах, үлдэгдэл.</summary>
    public sealed class BbCutPattern
    {
        public readonly List<double> Cuts = new List<double>();
        public int Repeat = 1;
        public double WasteMm;
        public string Text
        {
            get
            {
                return string.Join(" + ", Cuts.GroupBy(c => c).OrderByDescending(g => g.Key)
                    .Select(g => (g.Count() > 1 ? g.Count() + "×" : "") + g.Key.ToString("0", CultureInfo.InvariantCulture)));
            }
        }
    }

    /// <summary>Нэг диаметрийн тайралтын төлөвлөгөө.</summary>
    public sealed class BbCutPlan
    {
        public double Dia, StockMm;
        public readonly List<BbCutPattern> Patterns = new List<BbCutPattern>();
        public int StockBars, Pieces;
        /// <summary>Шилбэнээс урт тул давхцуулж залгасан савааны тоо.</summary>
        public int Spliced;
        public double NetMm, WasteMm;
        /// <summary>Үлдэгдлээс дахин ашиглаж болох (≥ хамгийн бага урт) хэсгийн нийлбэр.</summary>
        public double ReusableMm;
        public double WastePct { get { return StockBars > 0 ? 100 * WasteMm / (StockBars * StockMm) : 0; } }
        public double OrderKg { get { return BbRebarRatio.Kg(Dia, StockBars * StockMm / 1000); } }
        public double NetKg { get { return BbRebarRatio.Kg(Dia, NetMm / 1000); } }
    }

    /// <summary>
    /// Арматурын шилбэнээс (12 м г.м.) тайрах оновчлол — диаметр бүрд «best-fit decreasing»: урт саваанаас эхэлж, багтах
    /// хамгийн бага үлдэгдэлтэй шилбэнд тавина.  Шилбэнээс урт савааг давхцалтай (lap) хэсгүүдэд хуваана.
    /// </summary>
    public static class BbStock
    {
        public const double DefaultStockMm = 12000;

        /// <summary>Шилбэнээс урт савааг хэсгүүдэд: (k−1) бүтэн шилбэ + үлдэгдэл, давхцал бүр <paramref name="lapMm"/>.</summary>
        public static List<double> Split(double lengthMm, double stockMm, double lapMm)
        {
            var res = new List<double>();
            if (lengthMm <= stockMm + 1e-6) { res.Add(lengthMm); return res; }
            lapMm = Math.Max(0, Math.Min(lapMm, stockMm / 2));
            int k = (int)Math.Ceiling((lengthMm - lapMm) / (stockMm - lapMm) - 1e-9);
            double last = lengthMm + (k - 1) * lapMm - (k - 1) * stockMm;
            for (int i = 0; i < k - 1; i++) res.Add(stockMm);
            res.Add(Math.Round(last));
            return res;
        }

        /// <param name="lapDiameters">Давхцлын урт диаметрээр (40d).</param>
        /// <param name="minReuseMm">Үүнээс урт үлдэгдлийг «дахин ашиглаж болно» гэж тооцно.</param>
        public static List<BbCutPlan> Plan(IEnumerable<BbCutItem> items, double stockMm = DefaultStockMm, double kerfMm = 0, double lapDiameters = 40, double minReuseMm = 1000)
        {
            var plans = new List<BbCutPlan>();
            if (stockMm <= 0) return plans;
            foreach (var g in (items ?? Enumerable.Empty<BbCutItem>()).Where(x => x != null && x.Dia > 0 && x.LengthMm > 0 && x.Count > 0).GroupBy(x => Math.Round(x.Dia, 1)).OrderBy(x => x.Key))
            {
                var plan = new BbCutPlan { Dia = g.Key, StockMm = stockMm };
                var pieces = new List<double>();
                foreach (BbCutItem it in g)
                {
                    double len = Math.Round(it.LengthMm);
                    List<double> parts = Split(len, stockMm, lapDiameters * it.Dia);
                    if (parts.Count > 1) plan.Spliced += it.Count;
                    for (int n = 0; n < it.Count; n++) pieces.AddRange(parts);
                }
                pieces.Sort((a, b) => b.CompareTo(a));
                plan.Pieces = pieces.Count;
                plan.NetMm = pieces.Sum();
                // Шилбэ бүр: үлдсэн урт + тайралтууд.
                var rest = new List<double>();
                var cuts = new List<List<double>>();
                foreach (double p in pieces)
                {
                    int best = -1;
                    double bestRest = double.MaxValue;
                    for (int i = 0; i < rest.Count; i++)
                    {
                        double r = rest[i] - p - (cuts[i].Count > 0 ? kerfMm : 0);
                        if (r >= -1e-6 && r < bestRest) { best = i; bestRest = r; }
                    }
                    if (best < 0) { rest.Add(stockMm - p); cuts.Add(new List<double> { p }); }
                    else { rest[best] = bestRest; cuts[best].Add(p); }
                }
                plan.StockBars = rest.Count;
                var byKey = new Dictionary<string, BbCutPattern>(StringComparer.Ordinal);
                for (int i = 0; i < rest.Count; i++)
                {
                    double waste = Math.Max(0, rest[i]);
                    plan.WasteMm += waste;
                    if (waste >= minReuseMm) plan.ReusableMm += waste;
                    string key = string.Join("|", cuts[i].Select(c => c.ToString("0", CultureInfo.InvariantCulture)));
                    if (byKey.TryGetValue(key, out BbCutPattern pt)) { pt.Repeat++; continue; }
                    pt = new BbCutPattern { WasteMm = waste };
                    pt.Cuts.AddRange(cuts[i]);
                    byKey[key] = pt;
                    plan.Patterns.Add(pt);
                }
                plan.Patterns.Sort((a, b) => b.Repeat != a.Repeat ? b.Repeat.CompareTo(a.Repeat) : a.WasteMm.CompareTo(b.WasteMm));
                plans.Add(plan);
            }
            return plans;
        }
    }
}
