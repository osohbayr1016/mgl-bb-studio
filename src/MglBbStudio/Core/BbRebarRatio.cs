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
        /// <summary>Байрлал (мм, төлөвлөгөөнд) — багануудын «ширхэг» (нэг тэнхлэгийн огтлолцол дээрх давхаруудын багц).</summary>
        public double X, Y;
        /// <summary>Түвшний өндөр (мм) — давхраар эрэмбэлэх, давтагдах давхрын төлөөлөгчийг олох.</summary>
        public double LevelZ;
        /// <summary>Хучилт / хавтан суурийн талбай, м² (давхрын талбай).</summary>
        public double AreaM2;
        /// <summary>Хучилтын бүх талбай (шүүлтгүй) ба талбайд оруулаагүй шалтгаан.</summary>
        public double RawAreaM2;
        public string AreaNote = "";
        /// <summary>Олонлог бүрийн {жин кг, хэрэглэгчийн «# Тоо ширхэг» (0 = тавиагүй)} — нэгдсэн түүврийн тоо, нийт жинд.</summary>
        public readonly List<double[]> SteelCounts = new List<double[]>();
        /// <summary>Арматурын Partition бүрийн олонлогууд {жин, «# Тоо ширхэг»} — хостын арматурын задаргаа (хавтан суурийн гаргалгаа, босоо нэмэлт …).</summary>
        public readonly Dictionary<string, List<double[]>> Parts = new Dictionary<string, List<double[]>>(StringComparer.Ordinal);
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
            /// <summary>Тоо хэрэглэгчийн «# Тоо ширхэг»-ээс (эсвэл тэмдгийн ширхгээр тоолсон).</summary>
            public bool UserCount;
            /// <summary>Дээрх элементийн арматурын хэсэг (Partition) — бетон «-», нийтэд дахин нэмэгдэхгүй.</summary>
            public bool IsPart;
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
        /// Хэрэглэгчийн «… ЦУТГАМАЛ ТӨМӨР БЕТОН ЭЛЕМЕНТИЙН НЭГДСЭН ТҮҮВЭР» загвар (2026-11-19): тэмдэг бүр нэг мөр — хуудас, нэр, тоо, бетон (нэгж, нийт), ган (нэгж, нийт).
        /// Хэрэглэгч 2026-11-19: «тоо ширхэгийг хэрэглэгчийн тавьсан эсвэл нэгдсэн түүвэр дээрх тоогоор, нэгж хэмжээгээр … Б-1 3 ширхэг (CX1-CY1, CY2, CY3),
        /// арматурчлахдаа аль нэгийг сонгож хийгээд тооцож байгаагаар нь»: тоо = арматурын «# Тоо ширхэг» (тавиагүй бол баганын ширхэг / тэмдгийн элемент),
        /// нэгж = арматурласан ширхэг(ийн) бетон ба ган, нийт = нэгж × тоо.  Арматуртай тэмдгүүд л.
        /// </summary>
        public static List<SummaryRow> Summary(IList<BbRatioRow> rows)
        {
            var res = new List<SummaryRow>();
            foreach (var g in rows.GroupBy(r => r.Category + "\u0001" + (r.Mark.Length > 0 ? r.Mark : "(" + r.Type + ")")))
            {
                var ws = g.Where(r => r.SteelKg > 0).ToList();
                if (ws.Count == 0) continue;
                BbRatioRow f = g.First();
                string mark = f.Mark.Length > 0 ? f.Mark : "(" + f.Type + ")";
                // Тоо: хэрэглэгчийн «# Тоо ширхэг» (арматурт; нэгдсэн түүврийн тоо) — олонлогуудын давамгай утга.  Тавиагүй бол: багана — тэмдгийн
                // ширхэг (тэнхлэгийн огтлолцол дээрх баганын багц), бусад — тэмдгийн элементийн тоо ÷ арматуртай элементийн тоо (дор хаяж 1).
                var set = ws.SelectMany(r => r.SteelCounts).Where(x => x[1] > 0).GroupBy(x => (int)Math.Round(x[1])).OrderByDescending(x => x.Count()).ThenByDescending(x => x.Key).FirstOrDefault();
                double unitM3;
                int count;
                if (f.Category == "Багана")
                {
                    // Ширхэг = төлөвлөгөөнд ойролцоо (≤ StackReach) баганын багц (давхар бүрд огтлол / байрлал бага зэрэг өөрчлөгддөг тул нэгтгэнэ);
                    // нэгж = арматуртай багц(ууд)-ын бүх давхрын бетон (дундаж).
                    var stacks = Stacks(g.ToList());
                    var done = stacks.Where(st => st.Any(r => r.SteelKg > 0)).ToList();
                    unitM3 = done.Sum(st => st.Sum(r => r.VolumeM3)) / Math.Max(1, done.Count);
                    count = set != null ? set.Key : stacks.Count;
                    // Хэд хэдэн ширхэгийг арматурласан бол тоо = нийт ширхэг, нэгж = нэг ширхэгийн дундаж.
                    double steel = ws.Sum(r => r.SteelKg) / Math.Max(1, done.Count);
                    res.Add(Make(f, mark, g, ws, count, unitM3, steel, set != null));
                    continue;
                }
                double vS = ws.Sum(r => r.VolumeM3);
                count = set != null ? set.Key : Math.Max(1, (int)Math.Round((double)g.Count() / ws.Count));
                // Нэгж = арматуртай элемент(үүд)-ийн бетон ба ган (нэг ширхэг); олон элемент арматуртай бол тэдгээрийн нийлбэр нэг ширхэг (хучилтын хоёр хавтан г.м.).
                unitM3 = set != null ? vS : vS / ws.Count;
                double unitKg = set != null ? ws.Sum(r => r.SteelKg) : ws.Sum(r => r.SteelKg) / ws.Count;
                res.Add(Make(f, mark, g, ws, count, unitM3, unitKg, set != null));
            }
            var ordered = res.OrderBy(r => SheetKey(r.Sheet), StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();
            // Хостын арматур хэд хэдэн хэсэгтэй бол (хавтан суурь: доод, дээд үе, босоо нэмэлт, баганын гаргалгаа, хөндийрүүлэгч …) мөр бүрийн доор задаргаа.
            var withParts = new List<SummaryRow>();
            foreach (SummaryRow p in ordered)
            {
                withParts.Add(p);
                var ws = rows.Where(r => r.SteelKg > 0 && r.Category == p.Category && (r.Mark.Length > 0 ? r.Mark : "(" + r.Type + ")") == p.Mark).ToList();
                var parts = ws.SelectMany(r => r.Parts).GroupBy(kv => kv.Key).ToList();
                if (parts.Count < 2) continue;
                foreach (var pg in parts.OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    var sets = pg.SelectMany(x => x.Value).ToList();
                    var uc = sets.Where(x => x[1] > 0).GroupBy(x => (int)Math.Round(x[1])).OrderByDescending(x => x.Count()).FirstOrDefault();
                    int cnt = uc != null ? uc.Key : p.Count;
                    double total = sets.Sum(x => x[0] * (x[1] > 0 ? x[1] : p.Count));
                    withParts.Add(new SummaryRow { Name = pg.Key.Length > 0 ? pg.Key : "(хэсэггүй арматур)", Category = p.Category, Mark = p.Mark, Count = cnt, SteelKg = total, IsPart = true, UserCount = uc != null });
                }
            }
            return withParts;
        }

        /// <summary>Нэг тэнхлэгийн огтлолцол дээрх баганын давхрууд нэг багц гэж үзэх төлөвлөгөөний зай, мм.</summary>
        public const double StackReach = 1500;

        /// <summary>Багануудыг төлөвлөгөөний ойролцоогоор (нэг холбоост бүрэлдэхүүн, ≤ StackReach) багцлана.</summary>
        public static List<List<BbRatioRow>> Stacks(List<BbRatioRow> cols)
        {
            int n = cols.Count;
            var parent = Enumerable.Range(0, n).ToArray();
            Func<int, int> Find = null;
            Find = i => parent[i] == i ? i : (parent[i] = Find(parent[i]));
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    double dx = cols[i].X - cols[j].X, dy = cols[i].Y - cols[j].Y;
                    if (dx * dx + dy * dy <= StackReach * StackReach) parent[Find(i)] = Find(j);
                }
            return Enumerable.Range(0, n).GroupBy(Find).Select(gr => gr.Select(i => cols[i]).ToList()).ToList();
        }

        static SummaryRow Make(BbRatioRow f, string mark, IEnumerable<BbRatioRow> g, List<BbRatioRow> ws, int count, double unitM3, double unitKg, bool userCount)
        {
            // Тоо өөр олонлогууд (суурийн гаргалгаа ×5 г.м.) өөрийн тоогоор: нийт жин = Σ жин × (өөрийн тоо эсвэл мөрийн тоо).
            double total = 0, raw = 0;
            foreach (double[] x in ws.SelectMany(r => r.SteelCounts)) { raw += x[0]; total += x[0] * (x[1] > 0 ? x[1] : count); }
            // Олон ширхэгийн дундаж нэгжтэй (багана, давтагдсан элемент) мөрөнд Σ-ийг нэгжээр масштаблана.
            double scale = raw > 1e-9 ? unitKg / raw : 0;
            double totalKg = userCount || scale >= 0.999 ? total : unitKg * count;
            return new SummaryRow
            {
                Sheet = ws.Select(r => r.Sheet).Concat(g.Select(r => r.Sheet)).FirstOrDefault(x => x.Length > 0) ?? "", Name = ItemName(f.Category, mark), Category = f.Category, Mark = mark,
                Count = count, Reinforced = ws.Count, VolumeM3 = unitM3 * count, SteelKg = totalKg, UserCount = userCount,
            };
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
            {
                if (r.IsPart)
                {
                    // Задаргааны мөр: бетон «-», ган өөрийн тоогоор (нийтэд дахин нэмэхгүй).
                    sh.Rows.Add(new List<string> { "", "", "     " + r.Name, r.Count.ToString(), "-", "-", N(r.UnitKg, "0.00"), N(r.SteelKg, "0.00") });
                    continue;
                }
                sh.Bold.Add(sh.Rows.Count);
                sh.Rows.Add(new List<string> { (++i).ToString(), r.Sheet.Length > 0 ? "Хуудас " + r.Sheet : "", r.Name, r.Count.ToString(),
                    N(r.UnitM3, "0.00"), N(r.VolumeM3, "0.00"), N(r.UnitKg, "0.00"), N(r.SteelKg, "0.00") });
            }
            // Задаргаатай мөрүүд л тод (бусад нь энгийн).
            foreach (int bi in sh.Bold.ToList()) if (bi + 1 >= sh.Rows.Count || !sh.Rows[bi + 1][2].StartsWith("     ", StringComparison.Ordinal)) sh.Bold.Remove(bi);
            var top = sum.Where(r => !r.IsPart).ToList();
            sh.Rows.Add(new List<string> { "", "", "НИЙТ", top.Sum(r => r.Count).ToString(), "", N(top.Sum(r => r.VolumeM3), "0.00"), "", N(top.Sum(r => r.SteelKg), "0.00") });
            return sh;
        }

        /// <summary>Давхрын түүврийн нэг мөр.</summary>
        public sealed class LevelRow
        {
            public string Level = "", Name = "", Category = "", Note = "";
            public double LevelZ, VolumeM3, SteelKg, AreaM2;
            public int Count, Estimated;
        }

        static readonly string[] CatOrder = { "Суурь", "Багана", "Хана", "Дамнуруу", "Хучилт" };

        /// <summary>
        /// Давхар бүрийн элементийн бетон ба арматур (хэрэглэгч 2026-11-19: «давхарт байгаа элементийн бетон арматурын түүвэртэй байлгая»): давхар × (ангилал, тэмдэг)
        /// бүр нэг мөр — тоо, бетон, ган.  Арматур загварчлаагүй элемент (нэг тэмдгийн нэг л баганыг / давтагдах давхрыг нэг давхарт арматурладаг) нь
        /// ижил тэмдэг, төрлийн арматуртай элементийн кг/м³-ээр тооцогдоно: эхлээд ижил давхрынх, үгүй бол доод талын хамгийн ойр давхрынх; тайлбарт бичнэ.
        /// Арматургүй тэмдгийн (дамнуруу, хана одоогоор) бетон л.
        /// </summary>
        /// <summary>Элемент бүрийн (нөхсөн) ган ба тайлбар — давхрын түүвэр, задаргаанд.</summary>
        public static void FillSteel(IList<BbRatioRow> rows, Dictionary<long, double> steelOf, Dictionary<long, string> noteOf)
        {
            var reinforced = rows.Where(r => r.SteelKg > 0).ToList();
            foreach (BbRatioRow r in rows)
            {
                // Нөхөх нь зөвхөн зургийн дүрмээр нэг л элементийг арматурладаг тэмдэгт: багана, түвшний тэмдэгтэй хучилт (давтагдах давхар).  Суурь, бэлтгэл,
                // хана г.м. бусдын арматургүй хэсгийг нөхөхгүй (хэрэглэгч 2026-11-19: бэлтгэл бетон, «Суурь» түвшний хавтан нөхөгдөж байв).
                if (r.SteelKg > 0 || r.Mark.Length == 0 || !(r.Category == "Багана" || (r.Category == "Хучилт" && LevelLike(r.Mark)))) { steelOf[r.Id] = r.SteelKg; continue; }
                var cand = reinforced.Where(x => x.Category == r.Category && x.Mark == r.Mark).ToList();
                if (cand.Count == 0) { steelOf[r.Id] = 0; continue; }
                var sameType = cand.Where(x => x.Type == r.Type).ToList();
                if (sameType.Count > 0) cand = sameType;
                BbRatioRow rep = cand.Where(x => x.Level == r.Level).OrderBy(x => Math.Abs(x.VolumeM3 - r.VolumeM3)).FirstOrDefault()
                    ?? cand.Where(x => x.LevelZ <= r.LevelZ).OrderByDescending(x => x.LevelZ).FirstOrDefault()
                    ?? cand.OrderBy(x => Math.Abs(x.LevelZ - r.LevelZ)).First();
                steelOf[r.Id] = rep.KgPerM3 * r.VolumeM3;
                noteOf[r.Id] = rep.Level == r.Level ? "ижил давхрын «" + r.Mark + "»-тэй адил" : rep.Level + "-тай адил";
            }
        }

        public static List<LevelRow> PerLevel(IList<BbRatioRow> rows)
        {
            var res = new List<LevelRow>();
            var steelOf = new Dictionary<long, double>();
            var noteOf = new Dictionary<long, string>();
            FillSteel(rows, steelOf, noteOf);
            foreach (var g in rows.GroupBy(r => r.Level + "\u0001" + r.Category + "\u0001" + (r.Mark.Length > 0 ? r.Mark : "(" + r.Type + ")")))
            {
                BbRatioRow f = g.First();
                string mark = f.Mark.Length > 0 ? f.Mark : "(" + f.Type + ")";
                var notes = g.Where(r => noteOf.ContainsKey(r.Id)).Select(r => noteOf[r.Id]).Distinct().ToList();
                int est = g.Count(r => noteOf.ContainsKey(r.Id));
                res.Add(new LevelRow
                {
                    Level = f.Level.Length > 0 ? f.Level : "(давхар тодорхойгүй)", LevelZ = f.Level.Length > 0 ? f.LevelZ : double.MaxValue, Category = f.Category, Name = ItemName(f.Category, mark), Count = g.Count(),
                    VolumeM3 = g.Sum(r => r.VolumeM3), SteelKg = g.Sum(r => steelOf[r.Id]), AreaM2 = g.Sum(r => r.AreaM2), Estimated = est,
                    Note = est == 0 ? "" : (est < g.Count() ? est + " нь " : "") + string.Join(", ", notes.Take(2)),
                });
            }
            Func<string, int> CO = c => { int i = Array.IndexOf(CatOrder, c); return i < 0 ? 99 : i; };
            return res.OrderBy(r => r.LevelZ).ThenBy(r => r.Level, StringComparer.Ordinal).ThenBy(r => CO(r.Category)).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();
        }

        /// <summary>Давхрын нэгтгэл: талбай, бетон, ган ба харьцаанууд.</summary>
        public sealed class StoreyRow
        {
            public string Level = "", Note = "";
            public double LevelZ, AreaM2, VolumeM3, SteelKg;
            public double M3PerM2 { get { return AreaM2 > 1e-9 ? VolumeM3 / AreaM2 : 0; } }
            public double KgPerM2 { get { return AreaM2 > 1e-9 ? SteelKg / AreaM2 : 0; } }
            public double KgPerM3 { get { return VolumeM3 > 1e-9 ? SteelKg / VolumeM3 : 0; } }
            /// <summary>Давхруудын кг/м² медианаас зөрүү, %.</summary>
            public double VsMedianPct;
        }

        /// <summary>
        /// Давхар бүрийн нэгдсэн түүвэр (хэрэглэгч 2026-11-19: «давхарын түүврээс тухайн давхарын түүвэр байхад хангалттай, мөн м² талбайтай, харьцуулсан
        /// түүвэр»): давхар бүр нэг мөр — талбай (хучилт / хавтан суурийн талбай), бетон, ган (<see cref="PerLevel"/>-ийн нөхөлттэй), м³/м², кг/м², кг/м³,
        /// давхруудын кг/м²-ийн медиантай харьцуулалт.
        /// </summary>
        public static List<StoreyRow> Storeys(IList<BbRatioRow> rows)
        {
            var areaRows = rows.Select(r => new BbRatioRow { Id = r.Id, Category = r.Category, Mark = r.Mark, Level = r.Level, Type = r.Type, LevelZ = r.LevelZ, VolumeM3 = r.VolumeM3, SteelKg = r.SteelKg, SteelM3 = r.SteelM3, X = r.X, Y = r.Y,
                AreaM2 = AreaUsed(rows, r, out string _) }).ToList();
            var res = PerLevel(areaRows).GroupBy(r => r.Level).Select(g =>
            {
                int est = g.Sum(r => r.Estimated);
                return new StoreyRow
                {
                    Level = g.Key, LevelZ = g.First().LevelZ, AreaM2 = g.Sum(r => r.AreaM2), VolumeM3 = g.Sum(r => r.VolumeM3), SteelKg = g.Sum(r => r.SteelKg),
                    Note = est > 0 ? est + " элементийн ганг ижил тэмдгийн арматуртай элементээр" : "",
                };
            }).OrderBy(r => r.LevelZ).ToList();
            double med = Median(res.Where(r => r.AreaM2 > 1e-9 && r.SteelKg > 0).Select(r => r.KgPerM2));
            foreach (StoreyRow r in res) r.VsMedianPct = med > 0 && r.AreaM2 > 1e-9 ? 100 * (r.KgPerM2 - med) / med : 0;
            return res;
        }

        /// <summary>
        /// Давхрын талбайд орох талбай: бүтээцийн хучилт / хавтан суурь, арматуртай эсвэл ижил тэмдэг нь арматуртай (давтагдах давхар); бусдыг шалтгаантай нь 0.
        /// </summary>
        public static double AreaUsed(IList<BbRatioRow> rows, BbRatioRow r, out string reason)
        {
            reason = "";
            if (r.RawAreaM2 <= 0 && r.AreaM2 <= 0) return 0;
            if (r.AreaNote.Length > 0) { reason = r.AreaNote; return 0; }
            if (r.SteelKg > 0) { reason = "арматуртай"; return r.AreaM2; }
            if (r.Mark.Length > 0 && rows.Any(x => x.SteelKg > 0 && x.Category == r.Category && x.Mark == r.Mark)) { reason = "ижил тэмдэг «" + r.Mark + "» арматуртай"; return r.AreaM2; }
            reason = r.Mark.Length == 0 ? "тэмдэггүй, арматургүй" : "арматургүй тэмдэг";
            return 0;
        }

        /// <summary>Давхрын задаргаа: давхар бүрийн элемент тус бүр — талбай (орсон / ороогүй, шалтгаан), бетон, ган (загварт / нөхсөн).</summary>
        public static BbXlsx.Sheet StoreyDetailSheet(IList<BbRatioRow> rows, string title)
        {
            Func<double, string, string> N = (v, f) => v.ToString(f, CultureInfo.InvariantCulture);
            var steelOf = new Dictionary<long, double>();
            var noteOf = new Dictionary<long, string>();
            FillSteel(rows, steelOf, noteOf);
            var sh = new BbXlsx.Sheet { Name = "Давхрын задаргаа", Title = title, BoldLast = true };
            sh.Header.AddRange(new[] { "Давхар", "Id", "Ангилал", "Тэмдэг", "Төрөл", "Талбай /м2/", "", "", "Бетон /м3/", "Гангийн жин /кг/", "" });
            sh.Header2.AddRange(new[] { "", "", "", "", "", "Хучилтын", "Тооцсон", "Тайлбар", "", "Тооцсон", "Эх үүсвэр" });
            sh.Widths.AddRange(new double[] { 16, 11, 11, 16, 26, 11, 11, 30, 11, 13, 30 });
            sh.Merges.Add(new[] { 1, 5, 1, 7 });
            sh.Merges.Add(new[] { 1, 9, 1, 10 });
            foreach (int c in new[] { 1, 5, 6, 8, 9 }) sh.Numeric.Add(c);
            foreach (int c in new[] { 0, 2, 3, 4, 7, 10 }) sh.Left.Add(c);
            string[] order = { "Суурь", "Багана", "Хана", "Дамнуруу", "Хучилт" };
            Func<string, int> CO = c => { int i = Array.IndexOf(order, c); return i < 0 ? 99 : i; };
            foreach (var g in rows.GroupBy(r => r.Level.Length > 0 ? r.Level : "(давхар тодорхойгүй)").OrderBy(g => g.First().Level.Length > 0 ? g.Min(r => r.LevelZ) : double.MaxValue))
            {
                double a = 0, v = 0, st = 0;
                foreach (BbRatioRow r in g.OrderBy(r => CO(r.Category)).ThenBy(r => r.Mark, StringComparer.Ordinal).ThenBy(r => r.Id))
                {
                    double au = AreaUsed(rows, r, out string why);
                    double kg = steelOf.TryGetValue(r.Id, out double k) ? k : r.SteelKg;
                    string src = r.SteelKg > 0 ? "загварт" : noteOf.TryGetValue(r.Id, out string nt) ? nt : (kg > 0 ? "" : "арматургүй");
                    sh.Rows.Add(new List<string> { g.Key, r.Id.ToString(), r.Category, r.Mark, r.Type, r.RawAreaM2 > 0 ? N(r.RawAreaM2, "0.0") : "", r.RawAreaM2 > 0 ? N(au, "0.0") : "", why,
                        N(r.VolumeM3, "0.00"), N(kg, "0.0"), src });
                    a += au; v += r.VolumeM3; st += kg;
                    if (r.Parts.Count >= 2)
                        foreach (var pk in r.Parts.OrderBy(x => x.Key, StringComparer.Ordinal))
                            sh.Rows.Add(new List<string> { g.Key, "", "", "     " + (pk.Key.Length > 0 ? pk.Key : "(хэсэггүй арматур)"), "", "", "", "", "-", N(pk.Value.Sum(x => x[0]), "0.0"),
                                pk.Value.Any(x => x[1] > 0) ? "«# Тоо ширхэг» " + string.Join("/", pk.Value.Where(x => x[1] > 0).Select(x => x[1].ToString("0", CultureInfo.InvariantCulture)).Distinct()) + " (энд 1 ширхгийн жин)" : "загварт" });
                }
                sh.Bold.Add(sh.Rows.Count);
                sh.Rows.Add(new List<string> { g.Key, "", "", "ДАВХРЫН НИЙТ", "", "", N(a, "0.0"), "", N(v, "0.00"), N(st, "0.0"), "" });
            }
            sh.Bold.Remove(sh.Rows.Count - 1);
            return sh;
        }

        /// <summary>Давхрын нэгдсэн түүврийн Excel хуудас.</summary>
        public static BbXlsx.Sheet StoreySheet(IList<StoreyRow> st, string title)
        {
            Func<double, string, string> N = (v, f) => v.ToString(f, CultureInfo.InvariantCulture);
            var sh = new BbXlsx.Sheet { Name = "Давхраар", Title = title, BoldLast = true };
            sh.Header.AddRange(new[] { "№", "Давхар", "Талбай /м2/", "Бетон /м3/", "Гангийн жин /кг/", "Харьцаа", "", "", "Давхруудын медианаас /кг/м2, %/", "Тайлбар" });
            sh.Header2.AddRange(new[] { "", "", "", "", "", "Бетон /м3/м2/", "Ган /кг/м2/", "Ган /кг/м3/", "", "" });
            sh.Widths.AddRange(new double[] { 5, 18, 12, 12, 15, 12, 12, 12, 16, 44 });
            sh.Merges.Add(new[] { 1, 5, 1, 7 });
            foreach (int c in new[] { 2, 3, 4, 5, 6, 7, 8 }) sh.Numeric.Add(c);
            sh.Left.Add(1); sh.Left.Add(9);
            int i = 0;
            foreach (StoreyRow r in st)
                sh.Rows.Add(new List<string> { (++i).ToString(), r.Level, N(r.AreaM2, "0.0"), N(r.VolumeM3, "0.00"), N(r.SteelKg, "0.0"),
                    r.AreaM2 > 1e-9 ? N(r.M3PerM2, "0.000") : "", r.AreaM2 > 1e-9 ? N(r.KgPerM2, "0.0") : "", N(r.KgPerM3, "0"),
                    r.AreaM2 > 1e-9 && r.SteelKg > 0 ? N(r.VsMedianPct, "0") : "", r.Note });
            double a = st.Sum(r => r.AreaM2), v = st.Sum(r => r.VolumeM3), s = st.Sum(r => r.SteelKg);
            sh.Rows.Add(new List<string> { "", "НИЙТ", N(a, "0.0"), N(v, "0.00"), N(s, "0.0"), a > 1e-9 ? N(v / a, "0.000") : "", a > 1e-9 ? N(s / a, "0.0") : "", v > 1e-9 ? N(s / v, "0") : "", "", "" });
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
