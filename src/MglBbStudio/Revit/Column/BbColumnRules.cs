using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын арматур үүсгэхийн өмнөх / дараах дүрмүүд (хэрэглэгч 2026-11-16…17, GATEWAY C; дэвтрийн сонголтоор):
    ///  • <see cref="BbRebarBook.ColOnePerMark"/> — ижил тэмдэгтэй хэд хэдэн босоо мөрөөс нэгийг л арматурлана (хэрэглэгч өөрөө сонгоогүй бол);
    ///  • <see cref="BbRebarBook.ColSkipRepeats"/> — ижил давхруудын цувааны эхний ба сүүлийн давхар л (GATEWAY A-ийн ажлын зураг);
    ///  • <see cref="BbRebarBook.ColFollowStarters"/> — суурь дээрх саваа байгаа гаргалгааны орой, тэнхлэгээс үргэлжилнэ;
    ///  • <see cref="BbRebarBook.ColStockLengths"/> — муфтэн залгаасын өндрийг ≤ 300 мм доошлуулж савааг 12 м-ийн хуваагдал болгоно;
    ///  • <see cref="BbRebarBook.ColGroupByName"/> — үүсгэсний дараа арматурыг «Бүлэглэл»-ийн нэрээр Revit Group болгоно.
    /// </summary>
    internal static class BbColumnRules
    {
        internal sealed class Plan
        {
            public List<BbColumnGenItem> Generate = new List<BbColumnGenItem>();
            /// <summary>Арматурлахгүй болсон элементүүдийн (өөр мөр, давтагдах давхар) BB-ийн үүсгэсэн арматур — устгана.</summary>
            public List<ElementId> RemoveRebar = new List<ElementId>();
            public List<string> Notes = new List<string>();
        }

        private static BbColumnGenItem Root(BbColumnGenItem it) { while (it.BelowItem != null) it = it.BelowItem; return it; }

        private static List<BbColumnGenItem> Chain(BbColumnGenItem root)
        {
            var res = new List<BbColumnGenItem>();
            for (BbColumnGenItem x = root; x != null; x = x.AboveItem) res.Add(x);
            return res;
        }

        private static IEnumerable<ElementId> OwnRebar(Document doc, BbColumnGenItem it)
        {
            return BbBeamRebarGen.RebarsOf(doc, it.Column).Where(BbBeamRebarGen.IsOwn).Select(r => r.Id);
        }

        /// <summary>
        /// Давтагдах давхрын шалгуур (2026-11-26 засвар): огтлол (дугуй эсэх орно), өндөр (50 мм), ажлын арматур (тор × Ø, булангийн Ø), маркийн хомут
        /// ба тухайн давхрын НЭМСЭН саваа, ГАР хомут — засвартай давхар цуваанаас салж өөрөө арматурлагдана.  Алгасагдсан элемент = "".
        /// </summary>
        static string RepeatSig(BbColumnGenItem x, BbRebarBook book)
        {
            if (x.Skip != null) return "";
            BbColumnRow row = book.Col(x.Mark);
            BbColumnPreset p = book.ColumnPreset(row, x.Input.B, x.Input.H, null, x.Level, x.Input.Round);
            string lv = x.Level ?? "";
            return x.Size + "|" + (x.Input.Round ? "R" : "") + "|" + Math.Round(x.Input.Height / 50) + "|" + p.Nb + "x" + p.Nh + "d" + p.D + "c" + p.CornerD
                + "|t" + p.TieD + "/" + p.S + "/" + p.SDense + "/" + p.TieLayout
                + "|e" + (row.ExtraByLevel.TryGetValue(lv, out string ex) ? ex : "") + "|h" + (row.TiesByLevel.TryGetValue(lv, out string ct) ? ct : "");
        }

        /// <summary>Нэг босоо мөрийн (доороос дээш) давтагдах цуваануудын ДУНДАХ давхрууд — арматурлахгүй (≥ 3 ижил давхрын эхний, сүүлийнх үлдэнэ).</summary>
        internal static List<BbColumnGenItem> RepeatDropped(List<BbColumnGenItem> s, BbRebarBook book)
        {
            var res = new List<BbColumnGenItem>();
            var sigs = s.Select(x => RepeatSig(x, book)).ToList();
            int i = 0;
            while (i < s.Count)
            {
                int j = i;
                while (sigs[i].Length > 0 && j + 1 < s.Count && sigs[j + 1] == sigs[i]) j++;
                if (j - i >= 2) for (int k = i + 1; k < j; k++) res.Add(s[k]);
                i = j + 1;
            }
            return res;
        }

        /// <summary>Цонхонд: <paramref name="items"/>-ийн босоо мөрүүдээс давтагдах тул арматурлахгүй элементүүд (дүрэм асаалттай үед).</summary>
        internal static HashSet<BbColumnGenItem> RepeatSkipped(IEnumerable<BbColumnGenItem> items, BbRebarBook book)
        {
            var res = new HashSet<BbColumnGenItem>();
            if (!book.ColSkipRepeats) return res;
            foreach (var g in items.GroupBy(Root))
                foreach (BbColumnGenItem x in RepeatDropped(Chain(g.Key), book)) res.Add(x);
            return res;
        }

        public static Plan Prepare(Document doc, List<BbColumnGenItem> items, BbRebarBook book, bool explicitSelection)
        {
            var plan = new Plan();
            var picked = new HashSet<long>(items.Select(x => x.Column.Id.Value));
            var stacks = items.GroupBy(x => Root(x).Column.Id.Value).Select(g => Chain(Root(g.First()))).ToList();
            var keep = new HashSet<long>(picked);

            // ── ижил тэмдэгтэй мөрүүдээс нэг
            if (book.ColOnePerMark && !explicitSelection)
                foreach (var g in stacks.Where(s => !s[0].Mark.StartsWith("#", StringComparison.Ordinal)).GroupBy(s => s[0].Mark).Where(g => g.Count() > 1))
                {
                    List<BbColumnGenItem> best = g.OrderByDescending(s => s.Sum(x => x.Own)).ThenBy(s => s[0].Column.Id.Value).First();
                    foreach (List<BbColumnGenItem> s in g.Where(s => s != best))
                        foreach (BbColumnGenItem x in s) { keep.Remove(x.Column.Id.Value); plan.RemoveRebar.AddRange(OwnRebar(doc, x)); }
                    plan.Notes.Add(g.Key + ": ижил тэмдэгтэй " + g.Count() + " босоо мөрөөс нэгийг арматурлана (бусдад шаардлагагүй).");
                }

            // ── давтагдах давхар: цувааны эхний ба сүүлийнх
            if (book.ColSkipRepeats)
                foreach (List<BbColumnGenItem> s in stacks)
                {
                    int dropped = 0;
                    foreach (BbColumnGenItem x in RepeatDropped(s, book))
                        if (keep.Remove(x.Column.Id.Value)) { plan.RemoveRebar.AddRange(OwnRebar(doc, x)); dropped++; }
                    if (dropped > 0) plan.Notes.Add(s[0].Mark + ": давтагдах " + dropped + " давхрыг арматурлахгүй (цувааны эхний ба сүүлийн давхар төлөөлнө).");
                }

            // ── гаргалгаа, хорогдолгүй урт (бүтэн босоо мөрөөр — залгаасын өндөр тасралтгүй байх ёстой)
            List<object[]> starterBars = null;
            foreach (List<BbColumnGenItem> s in stacks)
            {
                List<BbColumnGenItem> chain = s.Where(x => x.Skip == null).ToList();
                if (chain.Count == 0) continue;
                double[] st0 = null;
                if (book.ColFollowStarters && chain[0].Input.Below == BbBelow.Foundation)
                {
                    chain[0].Input.Starters = Starters(chain[0], starterBars ?? (starterBars = StarterBars(doc)));
                    if (chain[0].Input.Starters.Count > 0)
                    {
                        var tops = chain[0].Input.Starters.Select(q => Math.Round(q[2] / 10) * 10).Distinct().OrderBy(v => v).ToList();
                        if (tops.Last() > tops.First()) st0 = new[] { tops.First(), tops.Last() };
                    }
                    else chain[0].Input.Starters = null;
                }
                if (!book.ColStockLengths) continue;
                BbColumnPreset p0 = BbColumnRebarGen.PresetFor(book, chain[0], null);
                if (!p0.Couplers) continue;
                double[] hs = chain.Select(x => x.AboveItem != null ? (x.AboveItem.Z0 - x.Z0) * 304.8 : x.Input.Height).ToArray();
                double[] df = chain.Select(x => BbColumnPresets.StaggerZ(x.Input.Height, p0.StaggerByH)).ToArray();
                BbColumnStock.Chain(hs, df, out double[][] ss, out double[][] ee, out int changed, st0);
                for (int i = 0; i < chain.Count; i++)
                {
                    chain[i].Input.SpliceStart = i > 0 ? ss[i] : null;
                    chain[i].Input.SpliceEnd = chain[i].AboveItem != null ? ee[i] : null;
                }
                if (changed > 0) plan.Notes.Add(s[0].Mark + ": " + changed + " давхарт залгаасын өндрийг савааны урт 12 м-ийн хуваагдал болохоор тохируулав.");
            }
            // Хэрэглэгчийн «дээш гарах урт» (муфтын бүлгүүдийн өндөр дээд давхрын шалнаас) — сурсан / нормын / тайралтын утгаас давуу; дээд давхрын эхлэл дагана.
            foreach (List<BbColumnGenItem> s in stacks)
                foreach (BbColumnGenItem x in s.Where(q => q.Skip == null && q.AboveItem != null))
                {
                    BbColumnRow rw = book.Cols.FirstOrDefault(q => q.Mark == x.Mark);
                    bool ch = BbRebarRules.Current.ColCornerSpliceHigh;
                    if (rw == null || !rw.TrySplice(x.Level, ch, out double sa, out double sb)) continue;
                    if (!BbColumnRebarGen.PresetFor(book, x, null).Couplers) continue;      // давхцлын горимд preset.Lap-аар (PresetFor)
                    x.Input.SpliceEnd = new[] { sa, sb };
                    if (x.AboveItem.Skip == null) x.AboveItem.Input.SpliceStart = new[] { sa, sb };
                    plan.Notes.Add(x.Mark + " " + x.Level + ": дээш гарах урт хэрэглэгчийн утгаар — булангийн " + (ch ? sb : sa).ToString("0") + ", завсрын " + (ch ? sa : sb).ToString("0") + " мм.");
                }

            plan.Generate = items.Where(x => keep.Contains(x.Column.Id.Value)).ToList();
            plan.RemoveRebar = plan.RemoveRebar.Distinct().ToList();
            return plan;
        }

        /// <summary>Баганын гаргалгааны саваа бүр: босоо хэсгийн XY (дэлхийн), оройн Z (Partition-д «БАГАНЫН ГАРГАЛГАА», Ø ≥ 16).</summary>
        private static List<object[]> StarterBars(Document doc)
        {
            var res = new List<object[]>();
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                if (part.IndexOf("БАГАНЫН ГАРГАЛГАА", StringComparison.Ordinal) < 0) continue;
                var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                if (bt == null || bt.BarModelDiameter * 304.8 < 15.5) continue;
                try
                {
                    Line best = null;
                    foreach (Curve c in r.GetCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0))
                        if (c is Line l && Math.Abs(l.Direction.Z) > 0.99 && (best == null || l.Length > best.Length)) best = l;
                    if (best == null) continue;
                    XYZ a = best.GetEndPoint(0), b = best.GetEndPoint(1);
                    res.Add(new object[] { new XYZ(a.X, a.Y, 0), Math.Max(a.Z, b.Z), Math.Round(bt.BarModelDiameter * 304.8), (double)r.Id.Value });
                }
                catch { }
            }
            return res;
        }

        /// <summary>Гаргалгааны арматур (Partition-д «ГАРГАЛГАА» — БГ, ЦХГ, ЛЦХГ): баганын арматурт тооцохгүй, хөндөхгүй.</summary>
        internal static bool IsStarter(Rebar r)
        {
            try { return (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) >= 0; }
            catch { return false; }
        }

        /// <summary>Баганын доорх байгаа гаргалгааны тоо (Partition «БАГАНЫН ГАРГАЛГАА», «Гаргалгааг дагах» дүрмээс үл хамааран) — шинээр үүсгэхээс өмнө.</summary>
        internal static int ExistingStarters(Document doc, BbColumnGenItem it)
        {
            return Starters(it, StarterBars(doc)).Count;
        }

        private static List<double[]> Starters(BbColumnGenItem it, List<object[]> all)
        {
            var res = new List<double[]>();
            foreach (object[] s in all)
            {
                XYZ l = it.Frame.Local((XYZ)s[0]);
                double x = (l.X - it.X0) * 304.8, y = (l.Y - it.Y0) * 304.8, z = ((double)s[1] - it.Z0) * 304.8;
                if (x < -120 || y < -120 || x > it.Input.B + 120 || y > it.Input.H + 120 || z < 200 || z > it.Input.Height) continue;
                res.Add(new[] { x, y, z, s.Length > 2 ? (double)s[2] : 0, s.Length > 3 ? (double)s[3] : 0 });
            }
            return res;
        }

        /// <summary>
        /// Эдгээр баганын BB-ийн арматур Revit Group-т байвал задална (group-ийн гишүүнийг устгах / солих боломжгүй).  Нээлттэй Transaction дотор.
        /// </summary>
        public static int Ungroup(Document doc, IEnumerable<FamilyInstance> columns)
        {
            var groups = new HashSet<long>();
            // Зөвхөн ББ-ийн өөрийн баганын арматурын group — хэрэглэгчийн group (гаргалгаа г.м.) задлахгүй (хэрэглэгч 2026-11-27).
            foreach (FamilyInstance c in columns)
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, c))
                    if (r.GroupId != ElementId.InvalidElementId && BbBeamRebarGen.IsOwn(r) && !IsStarter(r)) groups.Add(r.GroupId.Value);
            int n = 0;
            foreach (long id in groups)
            {
                try { if (doc.GetElement(new ElementId(id)) is Group g) { g.UngroupMembers(); n++; } } catch { }
            }
            return n;
        }

        /// <summary>
        /// Эдгээр баганын BB-ийн арматурыг «Бүлэглэл» утгаар Group болгоно (нэр = утга).  Group бүр өөрийн Transaction-тэй; тэмдэглэгээ алдагдах
        /// бол тэр group-ийг буцаана.  Буцаах: үүссэн group-ийн тоо.
        /// </summary>
        public static int GroupByName(Document doc, IEnumerable<FamilyInstance> columns, List<string> notes)
        {
            var byName = new Dictionary<string, List<ElementId>>(StringComparer.Ordinal);
            foreach (FamilyInstance c in columns)
            {
                if (!c.IsValidObject) continue;
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, c))
                {
                    if (!BbBeamRebarGen.IsOwn(r) || r.GroupId != ElementId.InvalidElementId) continue;
                    string g = (r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString() ?? "").Trim();
                    if (g.Length == 0) continue;
                    if (!byName.TryGetValue(g, out List<ElementId> l)) byName[g] = l = new List<ElementId>();
                    l.Add(r.Id);
                }
            }
            Func<int> annos = () => new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).GetElementCount()
                + new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotation)).GetElementCount()
                + new FilteredElementCollector(doc).OfClass(typeof(Dimension)).GetElementCount();
            var existing = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Select(x => x.Name), StringComparer.Ordinal);
            int made = 0;
            foreach (var kv in byName.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                string name = System.Text.RegularExpressions.Regex.Replace(kv.Key, @"\s+", " ");
                foreach (char ch in new[] { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' }) name = name.Replace(ch, '_');
                using (var t = new Transaction(doc, "MGL ББ: арматурын group «" + name + "»"))
                {
                    t.Start();
                    BbFrameSectionFix.Quiet(t);
                    try
                    {
                        int before = annos();
                        Group grp = doc.Create.NewGroup(kv.Value);
                        string nm = name;
                        for (int i = 2; existing.Contains(nm); i++) nm = name + " (" + i + ")";
                        grp.GroupType.Name = nm;
                        doc.Regenerate();
                        if (annos() < before) { t.RollBack(); notes?.Add("«" + name + "»: group хийвэл тэмдэглэгээ алдагдах тул хийсэнгүй."); continue; }
                        if (t.Commit() != TransactionStatus.Committed) continue;
                        existing.Add(nm);
                        made++;
                    }
                    catch (Exception ex)
                    {
                        if (t.GetStatus() == TransactionStatus.Started) t.RollBack();
                        notes?.Add("«" + name + "»: group — " + ex.Message);
                    }
                }
            }
            return made;
        }
    }
}
