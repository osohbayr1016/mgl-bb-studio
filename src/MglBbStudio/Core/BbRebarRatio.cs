using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Нэг бүтээцийн элементийн бетон ба арматур.</summary>
    public sealed class BbRatioRow
    {
        public long Id;
        public string Category = "", Mark = "", Level = "", Type = "";
        /// <summary>Тэмдгийн ажлын зургийн хуудасны дугаар (хуудасны нэрэнд тэмдэг орсон эхний хуудас); олдоогүй бол "".</summary>
        public string Sheet = "";
        /// <summary>Бетоны эзлэхүүн, м³.</summary>
        public double VolumeM3;
        /// <summary>Арматурын жин, кг; ширхэг; олонлог.</summary>
        public double SteelKg;
        public int Bars, Sets;
        /// <summary>Арматурын эзлэхүүн, м³ (μ-д).</summary>
        public double SteelM3;
        public double KgPerM3 { get { return VolumeM3 > 1e-9 ? SteelKg / VolumeM3 : 0; } }
        /// <summary>Арматуржилтын коэффициент μ = арматурын эзлэхүүн / бетоны эзлэхүүн, %.</summary>
        public double MuPct { get { return VolumeM3 > 1e-9 ? 100 * SteelM3 / VolumeM3 : 0; } }
        /// <summary>Ангиллын медианаас хэд дахин (харьцуулалт); тэмдгийн дунджаас зөрүү, %.</summary>
        public double VsCategory, VsMarkPct;
        public string Flag = "";
    }

    /// <summary>Ангилал / тэмдгийн нэгтгэл.</summary>
    public sealed class BbRatioGroup
    {
        public string Key = "";
        public int Count, NoRebar;
        public double VolumeM3, SteelKg, Min, Median, Max;
        /// <summary>Арматуртай элементүүдийн бетон, м³ — дундаж кг/м³ үүгээр (арматургүй давтагдах давхар / ижил тэмдгийн элемент дунджийг бууруулахгүй).</summary>
        public double VolumeWithSteel;
        public double KgPerM3 { get { return VolumeWithSteel > 1e-9 ? SteelKg / VolumeWithSteel : 0; } }
        public int Flagged;
    }

    /// <summary>
    /// Элемент бүрийн бетон ба арматурын харьцаа (хэрэглэгч 2026-11-19: «бетон болон арматурын харьцааг элемент бүр дээр харьцуулж тооцдог tool»):
    /// кг/м³ ба μ %; ижил ангиллын элементүүдийн медиантай (≥ 2× эсвэл ≤ 0.5× бол тэмдэглэнэ), ижил тэмдэгтэй элементүүдийн дунджтай (± 25 %-иас их бол)
    /// харьцуулна; арматургүй элементийг тусад нь.  Босго нь миний сонгосон статистик харьцуулалт — норм биш.
    /// </summary>
    public static class BbRebarRatio
    {
        public const double SteelDensity = 7850;   // кг/м³
        public const double HighFactor = 2.0, LowFactor = 0.5, MarkTolPct = 25;

        /// <summary>Нэрлэсэн диаметр d (мм) ба нийт урт (м)-аас жин, кг.</summary>
        public static double Kg(double dMm, double lengthM) { return SteelDensity * Math.PI * dMm * dMm / 4e6 * lengthM; }
        public static double M3(double dMm, double lengthM) { return Math.PI * dMm * dMm / 4e6 * lengthM; }

        public static double Median(IEnumerable<double> v)
        {
            var a = v.OrderBy(x => x).ToList();
            if (a.Count == 0) return 0;
            return a.Count % 2 == 1 ? a[a.Count / 2] : (a[a.Count / 2 - 1] + a[a.Count / 2]) / 2;
        }

        /// <summary>Харьцуулж тэмдэглэнэ; ангиллын нэгтгэлийг буцаана.</summary>
        public static List<BbRatioGroup> Analyse(IList<BbRatioRow> rows)
        {
            var res = new List<BbRatioGroup>();
            foreach (var g in rows.GroupBy(r => r.Category).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var withSteel = g.Where(r => r.SteelKg > 0).ToList();
                double med = Median(withSteel.Select(r => r.KgPerM3));
                foreach (BbRatioRow r in g)
                {
                    var flags = new List<string>();
                    if (r.SteelKg <= 0)
                    {
                        // Ижил тэмдэгтэй арматуртай элемент байвал (нэг тэмдгийн нэг л элементийг арматурладаг) — тэр тухай.
                        int same = r.Mark.Length == 0 ? 0 : withSteel.Count(x => x.Mark == r.Mark);
                        flags.Add(same > 0 ? "арматургүй (ижил «" + r.Mark + "» тэмдэгтэй " + same + " элемент арматуртай)" : "арматургүй");
                    }
                    else if (med > 0)
                    {
                        r.VsCategory = r.KgPerM3 / med;
                        if (r.VsCategory >= HighFactor) flags.Add("ангиллын медианаас " + r.VsCategory.ToString("0.0", CultureInfo.InvariantCulture) + "× их");
                        else if (r.VsCategory <= LowFactor) flags.Add("ангиллын медианаас " + (1 / r.VsCategory).ToString("0.0", CultureInfo.InvariantCulture) + "× бага");
                    }
                    r.Flag = string.Join("; ", flags);
                }
                // Ижил тэмдэгтэй (≥ 2) элементүүдийн дунджтай харьцуулна.
                foreach (var m in withSteel.Where(r => r.Mark.Length > 0).GroupBy(r => r.Mark).Where(m => m.Count() >= 2))
                {
                    double avg = m.Sum(r => r.SteelKg) / Math.Max(1e-9, m.Sum(r => r.VolumeM3));
                    foreach (BbRatioRow r in m)
                    {
                        r.VsMarkPct = avg > 0 ? 100 * (r.KgPerM3 - avg) / avg : 0;
                        if (Math.Abs(r.VsMarkPct) > MarkTolPct)
                            r.Flag = (r.Flag.Length > 0 ? r.Flag + "; " : "") + "«" + r.Mark + "» дунджаас " + (r.VsMarkPct > 0 ? "+" : "") + r.VsMarkPct.ToString("0", CultureInfo.InvariantCulture) + " %";
                    }
                }
                res.Add(new BbRatioGroup
                {
                    Key = g.Key, Count = g.Count(), NoRebar = g.Count(r => r.SteelKg <= 0), VolumeM3 = g.Sum(r => r.VolumeM3), VolumeWithSteel = g.Where(r => r.SteelKg > 0).Sum(r => r.VolumeM3), SteelKg = g.Sum(r => r.SteelKg),
                    Min = withSteel.Count > 0 ? withSteel.Min(r => r.KgPerM3) : 0, Median = med, Max = withSteel.Count > 0 ? withSteel.Max(r => r.KgPerM3) : 0,
                    Flagged = g.Count(r => r.Flag.Length > 0 && r.SteelKg > 0),
                });
            }
            return res;
        }

        /// <summary>Тэмдгийн нэгтгэл (ангилал / тэмдэг).</summary>
        public static List<BbRatioGroup> ByMark(IList<BbRatioRow> rows)
        {
            return rows.Where(r => r.Mark.Length > 0).GroupBy(r => r.Category + " / " + r.Mark).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
            {
                var ws = g.Where(r => r.SteelKg > 0).ToList();
                return new BbRatioGroup
                {
                    Key = g.Key, Count = g.Count(), NoRebar = g.Count(r => r.SteelKg <= 0), VolumeM3 = g.Sum(r => r.VolumeM3), VolumeWithSteel = g.Where(r => r.SteelKg > 0).Sum(r => r.VolumeM3), SteelKg = g.Sum(r => r.SteelKg),
                    Min = ws.Count > 0 ? ws.Min(r => r.KgPerM3) : 0, Median = Median(ws.Select(r => r.KgPerM3)), Max = ws.Count > 0 ? ws.Max(r => r.KgPerM3) : 0,
                    Flagged = g.Count(r => r.Flag.Length > 0 && r.SteelKg > 0),
                };
            }).ToList();
        }

        /// <summary>Нэгдсэн түүврийн нэг мөр: тэмдэг (ангилал + тэмдэг) бүрээр.</summary>
        public sealed class SummaryRow
        {
            public string Sheet = "", Name = "", Category = "", Mark = "";
            public int Count, Reinforced;
            public double VolumeM3, SteelKg;
            /// <summary>Арматургүй ижил тэмдгийн элементийн жинг ижил кг/м³-ээр тооцсон эсэх.</summary>
            public bool Estimated;
            public double UnitM3 { get { return Count > 0 ? VolumeM3 / Count : 0; } }
            public double UnitKg { get { return Count > 0 ? SteelKg / Count : 0; } }
        }

        /// <summary>Ангиллын нэр → түүврийн нэрийн угтвар («БАГАНА Б-7», «ЦУТГАМАЛ ХАНА ЦХ-2» …).</summary>
        public static string ItemName(string category, string mark)
        {
            string m = mark ?? "";
            switch (category)
            {
                case "Багана": return "БАГАНА " + m;
                case "Дамнуруу": return "ДАМНУРУУ " + m;
                case "Хана": return "ЦУТГАМАЛ ХАНА " + m;
                case "Хучилт": return LevelLike(m) ? m + " ТҮВШНИЙ ХУЧИЛТ" : m.ToUpperInvariant();
                case "Суурь": return m.ToUpperInvariant().Contains("СУУРЬ") ? m.ToUpperInvariant() : "СУУРЬ " + m;
                default: return (category + " " + m).ToUpperInvariant();
            }
        }

        /// <summary>Түвшний тэмдэг мэт («-4.60», «17.90÷64.70», «+4.50»): эхний тэмдэгт нь тоо, «-», «+».</summary>
        public static bool LevelLike(string m)
        {
            return !string.IsNullOrEmpty(m) && (char.IsDigit(m[0]) || ((m[0] == '-' || m[0] == '+') && m.Length > 1 && char.IsDigit(m[1])));
        }

        /// <summary>
        /// Тэмдгийн арматургүй элементийн жинг тооцох эсэх: зөвхөн зургийн дүрмээр нэг л элементийг арматурладаг тэмдэгт — багана (нэг тэмдгийн нэг багана /
        /// давтагдах давхар), түвшний тэмдэгтэй хучилт (давтагдах давхар).  Суурь, хана, бусад хучилтын арматургүй хэсгийг тооцохгүй (бодит загвараар).
        /// </summary>
        public static bool EstimateMissing(string category, string mark)
        {
            return category == "Багана" || (category == "Хучилт" && LevelLike(mark));
        }

        /// <summary>
        /// Хэрэглэгчийн «… ЦУТГАМАЛ ТӨМӨР БЕТОН ЭЛЕМЕНТИЙН НЭГДСЭН ТҮҮВЭР» загвар (2026-11-19): тэмдэг бүр нэг мөр — хуудас, нэр, тоо, бетон (нэгж, нийт), ган (нэгж, нийт).
        /// Арматуртай тэмдгүүд л.  Нэг тэмдгийн зарим элементэд л арматур загварчлагдсан бол (давтагдах давхар, нэг тэмдгийн нэг багана) нийт ганг
        /// арматуртай элементүүдийн кг/м³ × бүх элементийн бетоноор тооцно (Estimated).
        /// </summary>
        public static List<SummaryRow> Summary(IList<BbRatioRow> rows)
        {
            var res = new List<SummaryRow>();
            foreach (var g in rows.GroupBy(r => r.Category + "\u0001" + (r.Mark.Length > 0 ? r.Mark : "(" + r.Type + ")")))
            {
                var ws = g.Where(r => r.SteelKg > 0).ToList();
                if (ws.Count == 0) continue;
                BbRatioRow f = g.First();
                double vAll = g.Sum(r => r.VolumeM3), vS = ws.Sum(r => r.VolumeM3), s = ws.Sum(r => r.SteelKg);
                string mark = f.Mark.Length > 0 ? f.Mark : "(" + f.Type + ")";
                bool est = ws.Count < g.Count() && f.Mark.Length > 0 && EstimateMissing(f.Category, f.Mark);
                res.Add(new SummaryRow
                {
                    Sheet = ws.Select(r => r.Sheet).Concat(g.Select(r => r.Sheet)).FirstOrDefault(x => x.Length > 0) ?? "", Name = ItemName(f.Category, mark), Category = f.Category, Mark = mark,
                    Count = g.Count(), Reinforced = ws.Count, VolumeM3 = vAll, SteelKg = est && vS > 1e-9 ? s * vAll / vS : s, Estimated = est,
                });
            }
            return res.OrderBy(r => SheetKey(r.Sheet), StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();
        }

        /// <summary>«7-12» → «0007-0012» (хуудасны дугаараар зөв эрэмбэлэх); хоосон бол хамгийн сүүлд.</summary>
        static string SheetKey(string sheet)
        {
            if (string.IsNullOrEmpty(sheet)) return "~";
            return string.Join("-", sheet.Split('-', '.').Select(p => int.TryParse(p, out int n) ? n.ToString("D4") : p));
        }

        /// <summary>Нэгдсэн түүврийн Excel хуудас (хэрэглэгчийн загвараар).</summary>
        public static BbXlsx.Sheet SummarySheet(IList<SummaryRow> sum, string title)
        {
            Func<double, string, string> N = (v, f) => v.ToString(f, CultureInfo.InvariantCulture);
            var sh = new BbXlsx.Sheet { Name = "Нэгдсэн түүвэр", Title = title, BoldLast = true };
            sh.Header.AddRange(new[] { "№", "", "НЭР", "Тоо/ш", "Бетон эзлэхүүн /м3/", "", "Гангийн жин", "" });
            sh.Header2.AddRange(new[] { "", "", "", "", "Нэгж/м3/", "Нийт/м3/", "Нэгж жин /кг/", "Нийт жин /кг/" });
            sh.Widths.AddRange(new double[] { 5, 13, 46, 8, 11, 11, 13, 13 });
            // «№» ба хуудасны багана толгойд нэгтгэгдэнэ (загварт «№» хоёр баганыг хамарна); бетон, гангийн толгой хоёр баганаар.
            sh.Merges.Add(new[] { 1, 0, 2, 1 });
            sh.Merges.Add(new[] { 1, 4, 1, 5 });
            sh.Merges.Add(new[] { 1, 6, 1, 7 });
            foreach (int c in new[] { 3, 4, 5, 6, 7 }) sh.Numeric.Add(c);
            sh.Left.Add(1); sh.Left.Add(2);
            int i = 0;
            foreach (SummaryRow r in sum)
                sh.Rows.Add(new List<string> { (++i).ToString(), r.Sheet.Length > 0 ? "Хуудас " + r.Sheet : "", r.Name + (r.Estimated ? " *" : ""), r.Count.ToString(),
                    N(r.UnitM3, "0.00"), N(r.VolumeM3, "0.00"), N(r.UnitKg, "0.00"), N(r.SteelKg, "0.00") });
            if (sum.Any(r => r.Estimated))
                sh.Rows.Add(new List<string> { "", "", "* арматур тэмдгийн зарим элементэд л загварчлагдсан — бусдын жинг ижил кг/м³-ээр тооцов", "", "", "", "", "" });
            sh.Rows.Add(new List<string> { "", "", "НИЙТ", sum.Sum(r => r.Count).ToString(), "", N(sum.Sum(r => r.VolumeM3), "0.00"), "", N(sum.Sum(r => r.SteelKg), "0.00") });
            return sh;
        }

        /// <summary>Excel-ийн хуудсууд: элементүүд, ангилал, тэмдэг.</summary>
        public static List<BbXlsx.Sheet> Sheets(IList<BbRatioRow> rows, IList<BbRatioGroup> cats, IList<BbRatioGroup> marks)
        {
            Func<double, string, string> N = (v, f) => v.ToString(f, CultureInfo.InvariantCulture);
            var s1 = new BbXlsx.Sheet { Name = "Элементүүд" };
            s1.Header.AddRange(new[] { "Id", "Ангилал", "Тэмдэг", "Түвшин", "Төрөл", "Бетон, м³", "Арматур, кг", "кг/м³", "μ, %", "Ангиллын медианаас, ×", "Тэмдгийн дунджаас, %", "Олонлог", "Саваа", "Тэмдэглэл" });
            s1.Widths.AddRange(new double[] { 11, 18, 14, 14, 26, 11, 12, 9, 8, 12, 12, 9, 9, 46 });
            foreach (BbRatioRow r in rows.OrderBy(r => r.Category, StringComparer.Ordinal).ThenBy(r => r.Mark, StringComparer.Ordinal).ThenBy(r => r.Level, StringComparer.Ordinal))
                s1.Rows.Add(new List<string> { r.Id.ToString(), r.Category, r.Mark, r.Level, r.Type, N(r.VolumeM3, "0.00"), N(r.SteelKg, "0.0"), N(r.KgPerM3, "0"), N(r.MuPct, "0.00"),
                    r.SteelKg > 0 ? N(r.VsCategory, "0.00") : "", r.SteelKg > 0 && Math.Abs(r.VsMarkPct) > 1e-9 ? N(r.VsMarkPct, "0") : "", r.Sets.ToString(), r.Bars.ToString(), r.Flag });
            Func<string, IList<BbRatioGroup>, BbXlsx.Sheet> G = (name, gs) =>
            {
                var s = new BbXlsx.Sheet { Name = name };
                s.Header.AddRange(new[] { name == "Ангилал" ? "Ангилал" : "Ангилал / тэмдэг", "Элемент", "Арматургүй", "Бетон, м³", "Арматур, т", "Дундаж кг/м³", "Хамгийн бага", "Медиан", "Хамгийн их", "Тэмдэглэсэн" });
                s.Widths.AddRange(new double[] { 30, 9, 11, 11, 11, 12, 12, 10, 12, 12 });
                foreach (BbRatioGroup g in gs)
                    s.Rows.Add(new List<string> { g.Key, g.Count.ToString(), g.NoRebar.ToString(), N(g.VolumeM3, "0.0"), N(g.SteelKg / 1000, "0.00"), N(g.KgPerM3, "0"), N(g.Min, "0"), N(g.Median, "0"), N(g.Max, "0"), g.Flagged.ToString() });
                return s;
            };
            return new List<BbXlsx.Sheet> { s1, G("Ангилал", cats), G("Тэмдэг", marks) };
        }
    }
}
