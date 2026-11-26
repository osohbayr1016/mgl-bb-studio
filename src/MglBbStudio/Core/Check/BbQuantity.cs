using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Загвараас уншсан нэг арматурын олонлог (Revit-гүй).</summary>
    public sealed class BbBarItem
    {
        public long Id, HostId;
        public string Category = "", Mark = "", Level = "", Partition = "", Shape = "", Pos = "", Segs = "", Role = "";
        public double LevelZ, Dia;
        /// <summary>Нэг савааны урт (мм); урт нь хувьсах олонлогт дундаж.</summary>
        public double LengthMm;
        public int Count;
        /// <summary>Олонлогийн нийт урт (мм) — 0 бол LengthMm × Count.</summary>
        public double TotalMm;
        /// <summary>Урт нь хувьсах олонлогийн саваа бүрийн урт (тайралтад); хоосон бол бүгд LengthMm.</summary>
        public List<double> Lengths;
        /// <summary>Эхний савааны тэнхлэгийн цэгүүд (мм, 3D; 4 дэх утга = ирж буй хэрчмийн бичих урт, BbShapeSketch.Flatten) — гулзайлтын хүснэгтийн дүрсэнд.</summary>
        public List<double[]> Path;
        public double SumMm { get { return TotalMm > 0 ? TotalMm : LengthMm * Count; } }
        public double Kg { get { return BbRebarRatio.Kg(Dia, SumMm / 1000); } }
    }

    /// <summary>Арматурын зарцуулалт: диаметр, давхар, ангиллаар жин; гулзайлтын хүснэгт; тайралтын төлөвлөгөө; Excel.</summary>
    public static class BbQuantity
    {
        public sealed class DiaRow { public double Dia, LengthM, Kg; public int Bars; }

        public sealed class BendRow
        {
            public string Pos = "", Shape = "", Segs = "", Marks = "", Partition = "";
            public List<double[]> Path;
            public double Dia, LengthMm, TotalM, Kg;
            public int Count;
        }

        static string N(double v, string f) { return v.ToString(f, CultureInfo.InvariantCulture); }

        public static List<DiaRow> ByDiameter(IEnumerable<BbBarItem> items)
        {
            return (items ?? Enumerable.Empty<BbBarItem>()).Where(x => x.Dia > 0).GroupBy(x => Math.Round(x.Dia, 1)).OrderBy(g => g.Key)
                .Select(g => new DiaRow { Dia = g.Key, Bars = g.Sum(x => x.Count), LengthM = g.Sum(x => x.SumMm) / 1000, Kg = g.Sum(x => x.Kg) }).ToList();
        }

        /// <summary>Мөр = түлхүүр (давхар / ангилал / тэмдэг), багана = диаметр, утга = кг.  Мөрийн дараалал — анх тааралдсанаар.</summary>
        public static List<KeyValuePair<string, Dictionary<double, double>>> Pivot(IEnumerable<BbBarItem> items, Func<BbBarItem, string> key)
        {
            var res = new List<KeyValuePair<string, Dictionary<double, double>>>();
            var index = new Dictionary<string, Dictionary<double, double>>(StringComparer.Ordinal);
            foreach (BbBarItem it in (items ?? Enumerable.Empty<BbBarItem>()).Where(x => x.Dia > 0))
            {
                string k = key(it) ?? "";
                if (!index.TryGetValue(k, out Dictionary<double, double> row))
                {
                    index[k] = row = new Dictionary<double, double>();
                    res.Add(new KeyValuePair<string, Dictionary<double, double>>(k, row));
                }
                double d = Math.Round(it.Dia, 1);
                row[d] = (row.TryGetValue(d, out double v) ? v : 0) + it.Kg;
            }
            return res;
        }

        /// <summary>Гулзайлтын хүснэгт: ижил диаметр, хэлбэр, хэсгийн хэмжээ, урттай саваануудыг нэг мөрт нэгтгэнэ.</summary>
        public static List<BendRow> Bending(IEnumerable<BbBarItem> items)
        {
            var res = new List<BendRow>();
            foreach (var g in (items ?? Enumerable.Empty<BbBarItem>()).Where(x => x.Dia > 0 && x.Count > 0)
                .GroupBy(x => (x.Partition ?? "") + "|" + N(x.Dia, "0.#") + "|" + x.Shape + "|" + x.Segs + "|" + N(Math.Round(x.LengthMm / 5) * 5, "0") + "|" + (x.Lengths != null && x.Lengths.Count > 0 ? "v" + x.Id : "")))
            {
                BbBarItem f = g.First();
                var marks = g.Select(x => x.Mark).Where(m => !string.IsNullOrEmpty(m)).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList();
                res.Add(new BendRow
                {
                    Partition = f.Partition ?? "", Path = g.Select(x => x.Path).FirstOrDefault(p => p != null && p.Count > 1),
                    Pos = string.Join(", ", g.Select(x => x.Pos).Where(p => !string.IsNullOrEmpty(p)).Distinct().Take(6)),
                    Dia = Math.Round(f.Dia, 1), Shape = f.Shape, Segs = f.Segs, LengthMm = Math.Round(f.LengthMm / 5) * 5,
                    Count = g.Sum(x => x.Count), TotalM = g.Sum(x => x.SumMm) / 1000, Kg = g.Sum(x => x.Kg),
                    Marks = string.Join(", ", marks.Take(8)) + (marks.Count > 8 ? " …" : ""),
                });
            }
            return res.OrderBy(r => r.Partition.Length == 0 ? 1 : 0).ThenBy(r => Natural(r.Partition), StringComparer.Ordinal)
                .ThenBy(r => r.Dia).ThenBy(r => r.Shape, StringComparer.Ordinal).ThenByDescending(r => r.LengthMm).ToList();
        }

        public const string NoPartition = "(Partition-гүй)";
        public const string NoRole = "(үүрэггүй)";

        /// <summary>
        /// Хэсэгчилсэн түүврийн хүрээ: бүтээцийн элементийн ангилал, Partition, арматурын үүрэг.  null / хоосон олонлог = хязгаарлахгүй;
        /// нөхцөлүүд хамт үйлчилнэ (БА).  Хоосон Partition / үүрэг нь <see cref="NoPartition"/> / <see cref="NoRole"/> нэрээр.
        /// </summary>
        public sealed class Scope
        {
            public HashSet<string> Categories, Partitions, Roles;
            public bool Any { get { return (Categories?.Count ?? 0) + (Partitions?.Count ?? 0) + (Roles?.Count ?? 0) > 0; } }
            static string Part(string head, HashSet<string> v)
            {
                if (v == null || v.Count == 0) return "";
                var l = v.OrderBy(x => x, StringComparer.Ordinal).ToList();
                return head + ": " + string.Join(", ", l.Take(6)) + (l.Count > 6 ? " … (" + l.Count + ")" : "");
            }
            /// <summary>Тайлангийн гарчигт: «Элемент: Багана, Хана; Үүрэг: Хомут».  Хязгааргүй бол хоосон.</summary>
            public string Text { get { return string.Join("; ", new[] { Part("Элемент", Categories), Part("Partition", Partitions), Part("Үүрэг", Roles) }.Where(x => x.Length > 0)); } }
        }

        /// <summary>Natural sort key: digit runs padded, so "B-2" comes before "B-10".</summary>
        public static string Natural(string v) { return System.Text.RegularExpressions.Regex.Replace(v ?? "", "[0-9]+", m => m.Value.PadLeft(8, '0')); }

        static string Named(string v, string empty) { v = (v ?? "").Trim(); return v.Length > 0 ? v : empty; }
        public static string CategoryKey(BbBarItem x) { return Named(x.Category, "(тодорхойгүй)"); }
        public static string PartitionKey(BbBarItem x) { return Named(x.Partition, NoPartition); }
        public static string RoleKey(BbBarItem x) { return Named(x.Role, NoRole); }

        public static List<BbBarItem> Filter(IEnumerable<BbBarItem> items, Scope sc)
        {
            var all = (items ?? Enumerable.Empty<BbBarItem>()).ToList();
            if (sc == null || !sc.Any) return all;
            Func<HashSet<string>, string, bool> ok = (set, v) => set == null || set.Count == 0 || set.Contains(v);
            return all.Where(x => ok(sc.Categories, CategoryKey(x)) && ok(sc.Partitions, PartitionKey(x)) && ok(sc.Roles, RoleKey(x))).ToList();
        }

        /// <summary>Сонгох жагсаалтад: утга бүр ба түүний жин (кг), нэрээр эрэмбэлсэн; хоосон нэртэй нь төгсгөлд.</summary>
        public static List<KeyValuePair<string, double>> Values(IEnumerable<BbBarItem> items, Func<BbBarItem, string> key)
        {
            return (items ?? Enumerable.Empty<BbBarItem>()).GroupBy(key).Select(g => new KeyValuePair<string, double>(g.Key, g.Sum(x => x.Kg)))
                .OrderBy(kv => kv.Key.StartsWith("(", StringComparison.Ordinal) ? 1 : 0).ThenBy(kv => Natural(kv.Key), StringComparer.Ordinal).ToList();
        }
        /// <summary>Дүрсний баганын өргөн (тэмдэгт) ба пиксел; мөрийн өндөр (pt) — нугалаастай / шулуун саваа.</summary>
        const double SketchChars = 32, SketchPx = 7 * SketchChars + 5, BentPt = 66, StraightPt = 30;

        /// <summary>
        /// Гулзайлтын хүснэгт: Partition бүр тусдаа бүлэг (гарчиг мөр, дүн), мөр бүрд савааны дүрс (хэрчмийн уртуудтай).
        /// </summary>
        public static BbXlsx.Sheet BendingSheet(IList<BbBarItem> items)
        {
            List<BendRow> br = Bending(items);
            bool pos = br.Any(r => r.Pos.Length > 0);
            var bs = new BbXlsx.Sheet { Name = "Гулзайлт", Title = "ГУЛЗАЙЛТЫН ХҮСНЭГТ (Partition-аар)", BoldLast = true };
            bs.Header.AddRange(new[] { "№", "Дүрс", "Диаметр", "Хэлбэр", "Хэсгийн хэмжээ, мм", "Нэгжийн урт, мм", "Тоо, ш", "Нийт урт, м", "Жин, кг", "Элемент" });
            bs.Widths.AddRange(new double[] { 5, SketchChars, 9, 12, 46, 13, 9, 12, 11, 40 });
            if (pos) { bs.Header.Add("Байрлал"); bs.Widths.Add(14); }
            int cols = bs.Header.Count;
            foreach (int c in new[] { 5, 6, 7, 8 }) bs.Numeric.Add(c);
            bs.Left.Add(4); bs.Left.Add(9);
            Func<string[], List<string>> row = v => { var l = v.ToList(); while (l.Count < cols) l.Add(""); return l; };
            int i = 0;
            foreach (var g in br.GroupBy(r => r.Partition))
            {
                string name = g.Key.Length > 0 ? g.Key : NoPartition;
                int at = bs.Rows.Count;
                bs.Rows.Add(row(new[] { name }));
                bs.Bold.Add(at);
                bs.Merges.Add(new[] { bs.HeadRows + at, 0, bs.HeadRows + at, cols - 1 });
                foreach (BendRow r in g)
                {
                    int ri = bs.Rows.Count;
                    var cells = row(new[] { (++i).ToString(), "", "Ø" + N(r.Dia, "0.#"), r.Shape, r.Segs, N(r.LengthMm, "0"), r.Count.ToString(), N(r.TotalM, "0.0"), N(r.Kg, "0.0"), r.Marks });
                    if (pos) cells[10] = r.Pos;
                    bs.Rows.Add(cells);
                    if (r.Path == null) continue;
                    bool bent = BbShapeSketch.Flatten(r.Path).Any(p => Math.Abs(p[1]) > 1);
                    double pt = bent ? BentPt : StraightPt;
                    BbShapeSketch.Sketch sk = BbShapeSketch.Build(r.Path, SketchPx, pt * 96 / 72);
                    if (sk.Line.Count < 2) continue;
                    bs.RowHeights[ri] = pt;
                    bs.Sketches.Add(new BbXlsx.Sketch { Row = ri, Col = 1, Line = sk.Line, Labels = sk.Labels.Select(l => new KeyValuePair<double[], string>(new[] { l.X, l.Y }, l.Text)).ToList() });
                }
                int sub = bs.Rows.Count;
                bs.Rows.Add(row(new[] { "", "Дүн: " + name, "", "", "", "", g.Sum(r => r.Count).ToString(), N(g.Sum(r => r.TotalM), "0.0"), N(g.Sum(r => r.Kg), "0.0"), "" }));
                bs.Bold.Add(sub);
            }
            bs.Rows.Add(row(new[] { "", "НИЙТ", "", "", "", "", br.Sum(r => r.Count).ToString(), N(br.Sum(r => r.TotalM), "0.0"), N(br.Sum(r => r.Kg), "0.0"), "" }));
            return bs;
        }

        /// <summary>Тайралтын жагсаалт: олонлог бүрийн саваа (урт нь хувьсах бол саваа бүрийн уртаар), 10 мм-ээр дээш бүхэлтгэнэ.</summary>
        public static List<BbCutItem> CutItems(IEnumerable<BbBarItem> items)
        {
            var acc = new Dictionary<string, BbCutItem>(StringComparer.Ordinal);
            Action<double, double, int> add = (d, len, n) =>
            {
                if (d <= 0 || len <= 0 || n <= 0) return;
                double l = Math.Ceiling(len / 10 - 1e-9) * 10;
                string k = N(Math.Round(d, 1), "0.#") + "|" + N(l, "0");
                if (acc.TryGetValue(k, out BbCutItem c)) c.Count += n; else acc[k] = new BbCutItem(Math.Round(d, 1), l, n);
            };
            foreach (BbBarItem it in items ?? Enumerable.Empty<BbBarItem>())
            {
                if (it.Lengths != null && it.Lengths.Count > 0) foreach (double l in it.Lengths) add(it.Dia, l, 1);
                else add(it.Dia, it.LengthMm, it.Count);
            }
            return acc.Values.ToList();
        }

        static BbXlsx.Sheet PivotSheet(string name, string title, string keyHeader, List<KeyValuePair<string, Dictionary<double, double>>> pv)
        {
            var dias = pv.SelectMany(r => r.Value.Keys).Distinct().OrderBy(d => d).ToList();
            var sh = new BbXlsx.Sheet { Name = name, Title = title, BoldLast = true };
            sh.Header.Add(keyHeader); sh.Widths.Add(30); sh.Left.Add(0);
            foreach (double d in dias) { sh.Header.Add("Ø" + N(d, "0.#") + ", кг"); sh.Widths.Add(11); }
            sh.Header.Add("Нийт, кг"); sh.Widths.Add(13);
            for (int c = 1; c <= dias.Count + 1; c++) sh.Numeric.Add(c);
            foreach (var r in pv)
            {
                var row = new List<string> { r.Key.Length > 0 ? r.Key : "(тодорхойгүй)" };
                foreach (double d in dias) row.Add(r.Value.TryGetValue(d, out double v) ? N(v, "0.0") : "");
                row.Add(N(r.Value.Values.Sum(), "0.0"));
                sh.Rows.Add(row);
            }
            var tot = new List<string> { "НИЙТ" };
            foreach (double d in dias) tot.Add(N(pv.Sum(r => r.Value.TryGetValue(d, out double v) ? v : 0), "0.0"));
            tot.Add(N(pv.Sum(r => r.Value.Values.Sum()), "0.0"));
            sh.Rows.Add(tot);
            return sh;
        }

        /// <summary>Үе шатаар захиалга: давхар бүрийн арматурыг тусад нь тайрахад хэрэгтэй шилбэ (давхар × диаметр) — цутгалтын дарааллаар авахад.</summary>
        public static BbXlsx.Sheet LevelOrderSheet(IList<BbBarItem> items, double stockMm)
        {
            var sh = new BbXlsx.Sheet { Name = "Захиалга давхраар", Title = "ДАВХАР БҮРИЙН ЗАХИАЛГА — " + N(stockMm / 1000, "0.##") + " м шилбэ (давхар бүрийг тусад нь тайрахад)", BoldLast = true };
            sh.Header.AddRange(new[] { "Давхар", "Диаметр", "Тайрах саваа, ш", "Шилбэ, ш", "Захиалах жин, кг", "Цэвэр жин, кг", "Хаягдал, %" });
            sh.Widths.AddRange(new double[] { 26, 10, 14, 10, 15, 13, 11 });
            foreach (int c in new[] { 2, 3, 4, 5, 6 }) sh.Numeric.Add(c);
            sh.Left.Add(0);
            double ok = 0, nk = 0; int bars = 0, pcs = 0;
            foreach (var g in items.OrderBy(x => x.LevelZ).GroupBy(x => x.Level))
                foreach (BbCutPlan p in BbStock.Plan(CutItems(g), stockMm))
                {
                    sh.Rows.Add(new List<string> { g.Key.Length > 0 ? g.Key : "(тодорхойгүй)", "Ø" + N(p.Dia, "0.#"), p.Pieces.ToString(), p.StockBars.ToString(), N(p.OrderKg, "0.0"), N(p.NetKg, "0.0"), N(p.WastePct, "0.0") });
                    ok += p.OrderKg; nk += p.NetKg; bars += p.StockBars; pcs += p.Pieces;
                }
            sh.Rows.Add(new List<string> { "НИЙТ", "", pcs.ToString(), bars.ToString(), N(ok, "0.0"), N(nk, "0.0"), N(ok > 0 ? 100 * (ok - nk) / ok : 0, "0.0") });
            return sh;
        }

        /// <summary>Excel-ийн хуудсууд: диаметрээр, давхраар, ангиллаар, тэмдгээр, гулзайлтын хүснэгт, захиалга, тайралтын схем.</summary>
        public static List<BbXlsx.Sheet> Sheets(IList<BbBarItem> items, IList<BbCutPlan> plans, string model)
        {
            var res = new List<BbXlsx.Sheet>();
            var d1 = new BbXlsx.Sheet { Name = "Диаметрээр", Title = "АРМАТУРЫН ЗАРЦУУЛАЛТ — " + model, BoldLast = true };
            d1.Header.AddRange(new[] { "Диаметр", "Саваа, ш", "Нийт урт, м", "Жин, кг" });
            d1.Widths.AddRange(new double[] { 12, 12, 14, 14 });
            foreach (int c in new[] { 1, 2, 3 }) d1.Numeric.Add(c);
            List<DiaRow> dr = ByDiameter(items);
            foreach (DiaRow r in dr) d1.Rows.Add(new List<string> { "Ø" + N(r.Dia, "0.#"), r.Bars.ToString(), N(r.LengthM, "0.0"), N(r.Kg, "0.0") });
            d1.Rows.Add(new List<string> { "НИЙТ", dr.Sum(r => r.Bars).ToString(), N(dr.Sum(r => r.LengthM), "0.0"), N(dr.Sum(r => r.Kg), "0.0") });
            res.Add(d1);

            var byLevel = items.OrderBy(x => x.LevelZ).ToList();
            res.Add(PivotSheet("Давхраар", "ДАВХАР БҮРИЙН АРМАТУР, кг", "Давхар", Pivot(byLevel, x => x.Level)));
            res.Add(PivotSheet("Ангиллаар", "ЭЛЕМЕНТИЙН АНГИЛЛААР АРМАТУР, кг", "Ангилал", Pivot(items, x => x.Category)));
            res.Add(PivotSheet("Тэмдгээр", "ЭЛЕМЕНТИЙН ТЭМДГЭЭР АРМАТУР, кг", "Тэмдэг",
                Pivot(items.OrderBy(x => x.Category, StringComparer.Ordinal).ThenBy(x => x.Mark, StringComparer.Ordinal), x => (x.Category + " " + x.Mark).Trim())));

            res.Add(BendingSheet(items));

            if (plans != null && plans.Count > 0)
            {
                double stock = plans[0].StockMm;
                var os = new BbXlsx.Sheet { Name = "Захиалга", Title = "АРМАТУРЫН ЗАХИАЛГА — " + N(stock / 1000, "0.##") + " м шилбэ", BoldLast = true };
                os.Header.AddRange(new[] { "Диаметр", "Тайрах саваа, ш", "Шилбэ, ш", "Захиалах жин, кг", "Цэвэр жин, кг", "Хаягдал, %", "Дахин ашиглах үлдэгдэл, м", "Залгасан саваа, ш" });
                os.Widths.AddRange(new double[] { 10, 14, 10, 15, 13, 11, 22, 15 });
                foreach (int c in new[] { 1, 2, 3, 4, 5, 6, 7 }) os.Numeric.Add(c);
                foreach (BbCutPlan p in plans)
                    os.Rows.Add(new List<string> { "Ø" + N(p.Dia, "0.#"), p.Pieces.ToString(), p.StockBars.ToString(), N(p.OrderKg, "0.0"), N(p.NetKg, "0.0"), N(p.WastePct, "0.0"), N(p.ReusableMm / 1000, "0.0"), p.Spliced.ToString() });
                double ok = plans.Sum(p => p.OrderKg), nk = plans.Sum(p => p.NetKg);
                os.Rows.Add(new List<string> { "НИЙТ", plans.Sum(p => p.Pieces).ToString(), plans.Sum(p => p.StockBars).ToString(), N(ok, "0.0"), N(nk, "0.0"), N(ok > 0 ? 100 * (ok - nk) / ok : 0, "0.0"), N(plans.Sum(p => p.ReusableMm) / 1000, "0.0"), plans.Sum(p => p.Spliced).ToString() });
                res.Add(os);

                res.Add(LevelOrderSheet(items, stock));

                var cs = new BbXlsx.Sheet { Name = "Тайралт", Title = "ТАЙРАЛТЫН СХЕМ — " + N(stock / 1000, "0.##") + " м шилбэ" };
                cs.Header.AddRange(new[] { "Диаметр", "Шилбэ, ш", "Нэг шилбэнээс тайрах, мм", "Үлдэгдэл, мм" });
                cs.Widths.AddRange(new double[] { 10, 10, 70, 13 });
                cs.Numeric.Add(1); cs.Numeric.Add(3); cs.Left.Add(2);
                foreach (BbCutPlan p in plans)
                    foreach (BbCutPattern pt in p.Patterns)
                        cs.Rows.Add(new List<string> { "Ø" + N(p.Dia, "0.#"), pt.Repeat.ToString(), pt.Text, N(pt.WasteMm, "0") });
                res.Add(cs);
            }
            return res;
        }
    }
}
