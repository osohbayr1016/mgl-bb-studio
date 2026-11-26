using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.Core;
using MglBb.RevitSide;
using WBinding = System.Windows.Data.Binding;
using WCombo = System.Windows.Controls.ComboBox;
using WGrid = System.Windows.Controls.Grid;
using WControl = System.Windows.Controls.Control;

namespace MglBb.BeamRebar
{
    /// <summary>
    /// «Баганын арматур»: сонгосон эсвэл бүх загварын төмөр бетон багана (давхар бүрийн элемент) → марк бүрийн мөр («4×4Ø20», хомут) →
    /// элемент бүр тусдаа transaction.  Дэвтэр нь дамнуруутай нэг (<see cref="BbRebarBook.Cols"/>).
    /// </summary>
    internal static class ColumnRebarFlow
    {
        internal const string Title = "MGL ББ — Баганын арматур";

        /// <param name="given">«Гар даалгавар»-аас: уншсан баганууд (сонголтыг асуухгүй; ижил маркаас нэгийг гэх мэт дүрмүүд дэвтрийн сонголтоор үйлчилнэ).</param>
        public static Result Run(UIDocument uidoc, List<FamilyInstance> given = null)
        {
            if (RebarJobHost.Busy) { TaskDialog.Show(Title, "Арматур үүсгэх ажил явж байна — явцын цонхонд дуусах эсвэл «Зогсоох» хүртэл хүлээнэ үү."); return Result.Cancelled; }
            Document doc = uidoc.Document;
            List<FamilyInstance> cols = given ?? uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<FamilyInstance>()
                .Where(IsColumn).ToList();
            bool explicitSelection = given == null && cols.Count > 0;
            if (cols.Count == 0)
            {
                var td = new TaskDialog(Title) { MainInstruction = "Аль баганад арматур үүсгэх вэ?" };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Загварын бүх төмөр бетон багана");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Идэвхтэй харагдацад харагдаж буй багана", "«" + (uidoc.ActiveView?.Name ?? "") + "» — план, 3D эсвэл огтлолд харагдаж буй бүх багана.");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Багана сонгох");
                td.CommonButtons = TaskDialogCommonButtons.Cancel;
                TaskDialogResult res = td.Show();
                if (res == TaskDialogResult.CommandLink1) cols = BbColumnRebarGen.AllColumns(doc).ToList();
                else if (res == TaskDialogResult.CommandLink3)
                {
                    View av = uidoc.ActiveView;
                    if (av == null || av.IsTemplate) return Result.Cancelled;
                    cols = new FilteredElementCollector(doc, av.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().ToList();
                    explicitSelection = true;
                    if (cols.Count == 0) { TaskDialog.Show(Title, "«" + av.Name + "» харагдацад багана алга."); return Result.Cancelled; }
                }
                else if (res == TaskDialogResult.CommandLink2)
                {
                    try
                    {
                        cols = uidoc.Selection.PickObjects(ObjectType.Element, new ColumnFilter(), "Багана сонгоод Finish дарна уу")
                            .Select(r => doc.GetElement(r)).OfType<FamilyInstance>().ToList();
                        explicitSelection = true;
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                }
                else return Result.Cancelled;
            }
            List<BbColumnGenItem> items = BbColumnRebarGen.Collect(doc, cols);
            if (items.Count == 0) { TaskDialog.Show(Title, "Төмөр бетон (Concrete материалтай) багана олдсонгүй."); return Result.Cancelled; }

            string path = Path.Combine(Paths.Root, "rebar", BbRebarBook.SafeName(doc.Title) + ".json");
            BbRebarBook book;
            try { book = BbRebarBook.Load(path); }
            catch { book = new BbRebarBook(); }
            book.TakePending();
            BbColumnStyle learned = BbRebarLearn.FromColumns(doc, items);
            if (!learned.Empty && (book.ColStyle == null || learned.Columns >= book.ColStyle.Columns)) book.ColStyle = learned;
            var win = new ColumnRebarWindow(book, items);
            try { new WindowInteropHelper(win).Owner = uidoc.Application.MainWindowHandle; } catch { }
            if (win.ShowDialog() != true) return Result.Cancelled;
            try { book.Save(path); } catch { }

            int made = 0, done = 0, failed = 0;
            var notes = new List<string>();
            var steps = new List<RebarJobHost.Step>();
            // Дүрмүүд: ижил тэмдэгтэй мөрүүдээс нэг, давтагдах давхар, гаргалгаа, хорогдолгүй урт (дэвтрийн сонголтоор).
            List<BbColumnGenItem> allItems = items;
            BbColumnRules.Plan rules = BbColumnRules.Prepare(doc, items.Where(x => book.Col(x.Mark).Enabled).ToList(), book, explicitSelection);
            notes.AddRange(rules.Notes);
            BbColumnRebarGen.JointCheck = book.ColJointCheck;
            items = rules.Generate;
            // Хуучин арматуртай хамт устах шошго / хэмжээс (бусдынх ч) — үүсгэхээс өмнө нэг удаа асууна.
            HashSet<string> spared = BbDeleteImpact.Confirm(doc, Title, items
                .Where(x => book.Col(x.Mark).Enabled && x.Skip == null && !(x.Foreign > 0 && !book.ReplaceForeign))
                .Select(x => new KeyValuePair<string, List<ElementId>>(x.Mark + " (" + x.Level + ")", BbColumnRebarGen.DeleteSet(doc, x, book.ReplaceForeign)))
                .Concat(rules.RemoveRebar.Count > 0 ? new[] { new KeyValuePair<string, List<ElementId>>(RemoveTag, rules.RemoveRebar) } : new KeyValuePair<string, List<ElementId>>[0]));
            if (spared == null) return Result.Cancelled;
            // Эхний алхам: group-ийг задлах (гишүүнийг нь солих боломжгүй), арматурлахгүй болсон мөр / давхрын хуучин арматурыг арилгах.
            bool removeOk = rules.RemoveRebar.Count > 0 && !spared.Contains(RemoveTag);
            if (rules.RemoveRebar.Count > 0 && !removeOk) notes.Add(RemoveTag + ": шошго / хэмжээс хамт устах байсан — хуучин арматурыг үлдээв.");
            steps.Add(new RebarJobHost.Step
            {
                Text = "Бэлтгэл",
                Run = () =>
                {
                    using (var t = new Transaction(doc, "Баганын арматур — бэлтгэл"))
                    {
                        FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                        fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                        t.SetFailureHandlingOptions(fh);
                        t.Start();
                        int ug = BbColumnRules.Ungroup(doc, allItems.Select(x => x.Column).Where(c => c.IsValidObject));
                        int rm = 0;
                        if (removeOk) { var ids = rules.RemoveRebar.Where(id => doc.GetElement(id) != null).ToList(); if (ids.Count > 0) { doc.Delete(ids); rm = ids.Count; } }
                        if (t.Commit() != TransactionStatus.Committed) return "✗ Бэлтгэл — Revit буцаалаа";
                        return "✓ Бэлтгэл" + (ug > 0 ? " — " + ug + " group задлав" : "") + (rm > 0 ? " — арматурлахгүй мөр / давхраас " + rm + " арматур авав" : "");
                    }
                },
            });
            foreach (BbColumnGenItem item in items)
            {
                BbColumnGenItem it = item;
                BbColumnRow row = book.Col(it.Mark);
                if (!row.Enabled) continue;
                string tag = it.Mark + " (" + it.Level + ")";
                if (it.Skip != null) { notes.Add(tag + ": алгаслаа — " + it.Skip + "."); continue; }
                if (it.Foreign > 0 && !book.ReplaceForeign) { notes.Add(tag + ": гараар тавьсан арматуртай — алгаслаа."); continue; }
                if (spared.Contains(tag)) { notes.Add(tag + ": шошго / хэмжээс хамт устах байсан — алгаслаа."); continue; }
                steps.Add(new RebarJobHost.Step
                {
                    Text = tag,
                    Run = () =>
                    {
                        if (!it.Column.IsValidObject) { failed++; return "✗ " + tag + " — багана устсан, алгаслаа"; }
                        BbColumnPreset p = BbColumnRebarGen.PresetFor(book, it, null);
                        using (var t = new Transaction(doc, "Арматур " + it.Mark))
                        {
                            FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                            fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                            t.SetFailureHandlingOptions(fh);
                            t.Start();
                            BbBeamRebarGen.Outcome o;
                            try { o = BbColumnRebarGen.Generate(doc, it, p, book.ReplaceForeign); }
                            catch (Exception ex) { t.RollBack(); notes.Add(tag + ": алдаа — " + ex.Message); failed++; return "✗ " + tag + " — алдаа (буцаагдсан)"; }
                            BbSwallowWarnings.LastErrors.Clear();
                            if (t.Commit() != TransactionStatus.Committed) { notes.Add(tag + ": Revit буцаалаа" + BeamRebarFlow.RolledBackWhy()); failed++; return "✗ " + tag + " — Revit буцаалаа"; }
                            made += o.Created; done++; failed += o.Failed;
                            List<string> mine = o.Notes.Distinct().ToList();
                            foreach (string n in mine) notes.Add(tag + ": " + n);
                            return (o.Failed > 0 ? "✗ " : "✓ ") + tag + " — " + o.Created + " элемент" + (o.Kept > 0 ? ", өөрчлөгдөөгүй " + o.Kept + " хэвээр" : "") + (o.Failed > 0 ? ", " + o.Failed + " бүтсэнгүй" : "")
                                + (mine.Count > 0 ? ", анхааруулга " + mine.Count : "");
                        }
                    },
                });
            }
            if (book.ColGroupByName && steps.Count > 1)
                steps.Add(new RebarJobHost.Step
                {
                    Text = "Бүлэглэлээр group",
                    Run = () =>
                    {
                        int n = BbColumnRules.GroupByName(doc, allItems.Select(x => x.Column), notes);
                        return "✓ Арматурыг «Бүлэглэл»-ийн нэрээр group болгов — " + n;
                    },
                });
            if (steps.Count <= 1)
            {
                TaskDialog.Show(Title, "Үүсгэх багана алга." + (items.Any(x => x.Skip == null && x.Foreign > 0) && !book.ReplaceForeign
                    ? "  Гараар тавьсан арматуртайг солих бол цонхны «Гараар тавьсан арматурыг устгаж солих»-ыг тэмдэглэнэ үү." : "") + (notes.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, notes.Take(20)) : ""));
                return Result.Cancelled;
            }
            RebarJobHost.Start(uidoc, Title, steps,
                (n, total) => done + " баганад " + made + " арматурын элемент үүсгэлээ" + (failed > 0 ? " (" + failed + " бүтсэнгүй)" : "") + ".  Багана бүр өөрийн Ctrl+Z-тэй.",
                () => notes.Distinct().Take(300).ToList());
            return Result.Succeeded;
        }

        private const string RemoveTag = "Арматурлахгүй мөр / давтагдах давхрын хуучин арматур";

        static bool IsColumn(Element e) { return e?.Category != null && e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns; }

        private sealed class ColumnFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) { return IsColumn(e); }
            public bool AllowReference(Reference r, XYZ p) { return false; }
        }
    }

    public sealed class ColumnRebarRowVm
    {
        internal BbColumnGenItem Item;
        internal BbColumnRow Row;
        internal BbRebarBook Book;
        public bool On { get { return Row.Enabled; } set { Row.Enabled = value; } }
        public string Mark { get { return Item.Mark; } }
        public string Level { get { return Item.Level; } }
        public string Size { get { return Item.Size; } }
        public string Default
        {
            get
            {
                BbColumnPreset p = Book.ColumnPreset(null, Item.Input.B, Item.Input.H, null, null, Item.Input.Round);
                return Item.Input.Round ? p.Nb + "Ø" + p.D + " (дугуй)" : p.Nb + "×" + p.Nh + "Ø" + p.D;
            }
        }
        public string Bars { get { return Row.Bars; } set { Row.Bars = value ?? ""; } }
        /// <summary>Энэ мөр муфтын горимтой эсэх (үгүй бол давхцал).</summary>
        bool Couplers { get { return Book.ColumnPreset(Row, Item.Input.B, Item.Input.H, null, Item.Level).Couplers; } }
        /// <summary>
        /// Сурсан / нормын «дээш гарах урт» дээд давхрын шалнаас: муфт — «булангийн / завсрын» савааных, давхцал — урт; дээд давхаргүй бол хоосон.
        /// </summary>
        string SpliceDefault
        {
            get
            {
                if (Item.AboveItem == null || Item.Skip != null) return "";
                BbColumnPreset p = Book.ColumnPreset(Row, Item.Input.B, Item.Input.H, null, Item.Level);
                if (p.Couplers)
                {
                    double z = BbColumnPresets.StaggerZ(Item.Input.AboveHeight > 0 ? Item.Input.AboveHeight : Item.Input.Height, p.StaggerByH);
                    return BbColumnRow.SpliceText(z, 2 * z, BbRebarRules.Current.ColCornerSpliceHigh);
                }
                double codeLap = BbRebarCode.Lap(p.D, p.Steel, p.Concrete);
                return (p.Lap > 0 ? Math.Max(p.Lap, p.EnforceCode ? codeLap : 0) : codeLap).ToString("0");
            }
        }
        /// <summary>
        /// «Дээш гарах» багана: муфт — «булангийн / завсрын» савааны гарах урт, давхцал — давхцлын урт.  Хэрэглэгчийн засвар байвал тэр, үгүй бол сурсан / нормын утга
        /// (санал).  Хоослох, саналтай ижил бичих эсвэл буруу (хоёр уртын зөрүү &lt; 400) бичвэл засвар арилна.
        /// </summary>
        public string Splice
        {
            get { return Row.SpliceByLevel.TryGetValue(Item.Level ?? "", out string v) && !string.IsNullOrWhiteSpace(v) ? v : SpliceDefault; }
            set
            {
                string t = (value ?? "").Trim(), key = Item.Level ?? "";
                bool ok = t.Length > 0 && Item.AboveItem != null && t != SpliceDefault;
                if (ok)
                {
                    if (Couplers)
                    {
                        ok = BbColumnRow.ParseSplice(t, BbRebarRules.Current.ColCornerSpliceHigh, out double c, out double i);
                        if (ok) t = c.ToString("0") + " / " + i.ToString("0");      // нэг тоо бичсэн бол хоёр утга болгож харуулна
                        ok = ok && t != SpliceDefault;
                    }
                    else { ok = double.TryParse(t.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lap) && lap > 0; }
                }
                if (ok) Row.SpliceByLevel[key] = t; else Row.SpliceByLevel.Remove(key);
            }
        }
        /// <summary>«Тооцооны даалгавар»-аас энэ давхарт (мөрийн «Ажлын арматур» хоосон үед хэрэглэгдэнэ).</summary>
        /// <summary>Засвар: энэ давхрын ажлын арматур («4×4Ø25» эсвэл нийтээр «8Ø16»; хоосон = арилгана) — PDF / LIRA-ийн давхар бүрийн утга (2026-11-24).</summary>
        public string Task
        {
            get { return Row.ByLevel.TryGetValue(Item.Level ?? "", out string v) ? (string.IsNullOrWhiteSpace(Row.Bars) ? v : v + " (марк давуу)") : ""; }
            set
            {
                string t = (value ?? "").Replace("(марк давуу)", "").Trim();
                if (t.Length == 0) Row.ByLevel.Remove(Item.Level ?? "");
                else Row.ByLevel[Item.Level ?? ""] = t;
            }
        }
        /// <summary>Энэ давхарт нэмсэн саваа («+2Ø28»).</summary>
        public string Extra
        {
            get
            {
                if (!Row.ExtraByLevel.TryGetValue(Item.Level ?? "", out string t)) return "";
                List<double[]> l = BbColumnExtra.Parse(t);
                return l.Count == 0 ? "" : "+" + string.Join(" +", l.GroupBy(e => (int)Math.Round(e[2])).Select(g => g.Count() + "Ø" + g.Key));
            }
        }
        public string Layout { get { return LayoutNames.Label(ColumnRebarWindow.Layouts, Row.TieLayout); } set { Row.TieLayout = LayoutNames.Key(ColumnRebarWindow.Layouts, value); } }
        public string Cover { get { return Item.Cover > 0 ? Item.Cover.ToString("0") : "—"; } }
        public string TieD { get { return Row.TieD > 0 ? Row.TieD.ToString() : ""; } set { int v; Row.TieD = int.TryParse(value, out v) ? v : 0; } }
        public string S { get { return Row.S > 0 ? Row.S.ToString("0") : ""; } set { double v; Row.S = double.TryParse(value, out v) ? v : 0; } }
        public string SDense { get { return Row.SDense > 0 ? Row.SDense.ToString("0") : ""; } set { double v; Row.SDense = double.TryParse(value, out v) ? v : 0; } }
        /// <summary>Бүлгийн толгойн тайлбар («· 5 давхар · 1000×1000»).</summary>
        public string GroupInfo { get; internal set; }
        public bool Skipped { get { return Item.Skip != null; } }

        // Үр дүнгийн төлөвлөгөө — цонх RefreshAll-аар хүчингүй болгоно.
        BbColumnRebar _plan;
        bool _planDone;
        internal void Invalidate() { _planDone = false; _plan = null; }
        BbColumnRebar PlanNow()
        {
            if (_planDone) return _plan;
            _planDone = true;
            if (Item.Skip != null) return null;
            try { _plan = BbColumnRebarPlan.Plan(Item.Input, BbColumnRebarGen.PresetFor(Book, Item, null)); }
            catch { _plan = null; }
            return _plan;
        }
        /// <summary>Үүсэх арматур: «24Ø28 + 1Ø28 · Ø10@100».</summary>
        public string Result
        {
            get
            {
                if (Item.Skip != null) return "—";
                BbColumnRebar r = PlanNow();
                if (r == null) return "?";
                string s = r.Bars.Count(b => !b.Extra) + "Ø" + r.D;
                foreach (var g in r.Bars.Where(b => b.Extra).GroupBy(b => b.D)) s += " + " + g.Count() + "Ø" + g.Key;
                return s;
            }
        }
        /// <summary>Шаардлага: «58.9 см² ✓» / «58.9 см² ✗» (даалгавар / LIRA-ийн As-тай тулгасан, 2026-11-26); мэдэгдэхгүй бол хоосон.</summary>
        public string Need
        {
            get
            {
                if (Item.Skip != null) return "";
                BbColumnRebar r = PlanNow();
                double need = Item.Input.RequiredAs;
                if (r == null || need <= 0) return "";
                return (need / 100).ToString("0.0") + " см²  " + (r.AreaProvided >= need - 1 ? "✓" : "✗ " + (r.AreaProvided / 100).ToString("0.0"));
            }
        }
        public string NeedText
        {
            get
            {
                BbColumnRebar r = PlanNow();
                string cap = r == null ? "" : "Төвийн шахалтын даац ≈ " + BbColumnRebarPlan.AxialCapacity(Item.Input, r, Book.Concrete, Book.Steel).ToString("0") + " кН (Rb·A + Rsc·As, φ-гүй — LIRA-ийн N-тэй тулгана уу).";
                return string.IsNullOrEmpty(Item.Input.RequiredSrc) ? cap : Item.Input.RequiredSrc + Environment.NewLine + cap;
            }
        }
        /// <summary>
        /// Давхрын өндөр, м (хэрэглэгч 2026-11-26 «кг оронд давхрын өндрийг метрээр»): баганын элементийн өндөр; олон давхар дамжсан элементэд хэсэг бүрийнх
        /// («3.90 + 4.50 + 4.50»).
        /// </summary>
        public string HeightM
        {
            get
            {
                Func<double, string> m = mm => (mm / 1000).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                if (Item.Segments != null && Item.Segments.Count > 1) return string.Join(" + ", Item.Segments.Select(s => m(s.Input.Height)));
                return m(Item.Input.Height);
            }
        }
        /// <summary>Тайлбар: өндөр ба арматурын ойролцоо жин.</summary>
        public string HeightText
        {
            get
            {
                string s = "Баганын элементийн өндөр " + (Item.Input.Height / 1000).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " м";
                BbColumnRebar r = Item.Skip == null ? PlanNow() : null;
                if (r == null) return s + ".";
                BbColumnRebarPlan.Quantity(r, out double mk, out double tk, out double w);
                return s + ".  Арматур ≈ " + (mk + tk).ToString("0") + " кг (ажлын " + mk.ToString("0") + ", хомут " + tk.ToString("0") + "), 12 м савааны хорогдол ≈ " + w.ToString("0") + " %.";
            }
        }
        /// <summary>«Давтагдах давхрыг алгасах» дүрмээр арматурлахгүй (цувааны дундах давхар) — цонх <c>MarkRepeats</c>-аар тавина.</summary>
        public bool Repeat { get; internal set; }
        /// <summary>Үүсэх арматур шаардлагаас бага.</summary>
        public bool Short { get { BbColumnRebar r = PlanNow(); return r != null && Item.Input.RequiredAs > 0 && r.AreaProvided < Item.Input.RequiredAs - 1; } }
        public string Warn { get { BbColumnRebar r = PlanNow(); return r != null && r.Warnings.Count > 0 ? r.Warnings.Count.ToString() : ""; } }
        public string WarnText { get { BbColumnRebar r = PlanNow(); return r != null && r.Warnings.Count > 0 ? string.Join("\n", r.Warnings) : null; } }
        public string Status
        {
            get
            {
                if (Item.Skip != null) return "алгасна: " + Item.Skip;
                var s = new List<string>();
                if (Repeat) s.Add("давтагдах — арматурлахгүй");
                if (Item.Input.OnFoundation) s.Add("суурь дээр" + (!string.IsNullOrWhiteSpace(Row.Starter) ? " (гаргалгаа " + Row.Starter.Trim() + ")" : ""));
                if (!Item.Input.ContinuesAbove) s.Add("дээд давхар");
                if (Item.Own > 0) s.Add("өмнө үүсгэсэн " + Item.Own);
                if (Item.Foreign > 0) s.Add("гараар " + Item.Foreign);
                return string.Join(", ", s);
            }
        }
    }

    /// <summary>
    /// «Баганын арматур» цонх (хэрэглэгч 2026-11-24 «илүү ойлгомжтой, цэгцтэй»): дээр — систем, бетон, эвхэгддэг дүрмүүд; зүүн — маркаар бүлэглэсэн
    /// давхрын хүснэгт (үр дүн, энэ давхрын арматур, дээш гарах урт); баруун — сонгосон маркийн тохиргоо (бүх давхарт), урьдчилсан зураг (савааг
    /// хуулж нэмэх), анхааруулгын жагсаалт; доор — даалгавар, албом, Үүсгэх.
    /// </summary>
    internal sealed class ColumnRebarWindow : Window
    {
        /// <summary>Хомутын хэлбэрийн сонголт (баганын): <see cref="BbColumnTieLayout"/>-ийн нэр ↔ шошго.  Дугуй баганад зөвхөн цагираг / спираль үйлчилнэ.</summary>
        internal static readonly string[][] Layouts =
        {
            new[] { "", "(анхдагч)" },
            new[] { "Outer", "□ Зөвхөн гадна" },
            new[] { "Pairs", "□▯ Хосын тэгш өнцөгт (ЖИШЭЭ-1)" },
            new[] { "CEvery", "□┼ Ширхэг бүрд C" },
            new[] { "CAlternate", "□+ Ээлжлэн C" },
            new[] { "OuterInner", "▣ Гадна + дотоод битүү" },
            new[] { "Diamond", "◇ Гадна + 45° ромбо (дунд саваа)" },
            new[] { "Hoop", "○ Цагираг (дугуй багана)" },
            new[] { "Spiral", "◎ Спираль (дугуй багана)" },
        };

        /// <summary>Схемийн хавтас (%APPDATA%\MGL\BbStudio\colschemes).</summary>
        static string SchemeDir { get { return System.IO.Path.Combine(Paths.Root, "colschemes"); } }

        private readonly BbRebarBook _book;
        private readonly List<ColumnRebarRowVm> _rows;
        private readonly DataGrid _grid;
        private readonly RadioButton _company;
        private readonly WCombo _concrete = new WCombo { Width = 80 };
        private readonly CheckBox _replace, _hostCover;
        private readonly RebarPreview _preview;
        private readonly Expander _rulesExp;
        private readonly List<CheckBox> _ruleBoxes = new List<CheckBox>();
        // Сонгосон маркийн самбар.
        private readonly TextBlock _selTitle, _selDefault;
        private readonly System.Windows.Controls.TextBox _mBars, _mTieD, _mS, _mSDense, _mDense;
        private readonly WCombo _mLayout;
        private readonly WCombo _mTop = new WCombo { Width = 118, Margin = new Thickness(0, 0, 10, 0), ToolTip = "Дээд давхрын савааны орой: дотогш L (анхдагч), гадагш L (хавтан / дамнуруу гадна үргэлжлэх үед), шулуун (зангилаа ≥ l_an бол)." };
        internal static readonly string[][] TopAnchors = { new[] { "", "дотогш L" }, new[] { "Outward", "гадагш L" }, new[] { "Straight", "шулуун" } };
        private readonly List<Button> _schemeBtns = new List<Button>();
        private readonly StackPanel _warnList;
        private readonly Border _warnCard;
        private bool _loadingMark;

        static TextBlock Lbl(string t, double left = 0, double right = 6)
        {
            return new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, right, 0), Foreground = BbTheme.Muted };
        }

        static System.Windows.Controls.TextBox Box(double w, string tip)
        {
            return new System.Windows.Controls.TextBox { Width = w, Padding = new Thickness(3, 2, 3, 2), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = tip, Margin = new Thickness(0, 0, 10, 0) };
        }

        Button Btn(string text, string tip, Action act, System.Windows.Controls.Panel into, bool primary = false)
        {
            var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(0, 0, 6, 0) };
            BbTheme.Button(b, primary);
            b.Padding = new Thickness(10, 3, 10, 3);
            b.Click += (s, e) => act();
            into.Children.Add(b);
            return b;
        }

        public ColumnRebarWindow(BbRebarBook book, List<BbColumnGenItem> items)
        {
            _book = book;
            _rows = items.Select(it => new ColumnRebarRowVm { Item = it, Row = book.Col(it.Mark), Book = book }).ToList();
            foreach (var g in _rows.GroupBy(r => r.Mark))
            {
                var sizes = g.Select(r => r.Size).Distinct().ToList();
                string info = "  ·  " + g.Count() + " давхар  ·  " + (sizes.Count == 1 ? sizes[0] : sizes.First() + " … " + sizes.Last());
                foreach (ColumnRebarRowVm r in g) r.GroupInfo = info;
            }
            Title = ColumnRebarFlow.Title + (book.System == BbFrameSystem.Simple ? " — энгийн рам" : " — раман холбоост");
            Width = Math.Min(1320, SystemParameters.WorkArea.Width - 40);
            Height = Math.Min(900, SystemParameters.WorkArea.Height - 20);
            MinWidth = 1100;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;

            var root = new DockPanel { Margin = new Thickness(14, 12, 14, 12) };

            // ── 1. Систем, бетон, дүрэм (эвхэгддэг).
            var sys = new WrapPanel();
            sys.Children.Add(Lbl("Каркасын систем:", 0, 10));
            _company = new RadioButton { Content = "Раман холбоост (муфт)", IsChecked = book.Company, Margin = new Thickness(0, 4, 14, 4), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Механик залгаас (муфт), хоёр бүлэг ээлжилнэ, хосоор тэврэх дотоод хомут." };
            var code = new RadioButton { Content = "Энгийн рам (давхцал)", IsChecked = !book.Company, Margin = new Thickness(0, 4, 22, 4), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Муфтгүй, давхцалтай залгаас (ээлжилсэн), хомутын нягт бүстэй." };
            _company.Checked += (s, e) => { _book.Company = true; Title = ColumnRebarFlow.Title + " — раман холбоост"; RefreshAll(); };
            code.Checked += (s, e) => { _book.Company = false; Title = ColumnRebarFlow.Title + " — энгийн рам"; RefreshAll(); };
            sys.Children.Add(_company);
            sys.Children.Add(code);
            sys.Children.Add(Lbl("Бетон:"));
            foreach (string c in new[] { "B15", "B20", "B25", "B30", "B35", "B40", "B45", "B50" }) _concrete.Items.Add(c);
            _concrete.SelectedItem = _concrete.Items.Contains(book.Concrete) ? book.Concrete : "B25";
            _concrete.SelectionChanged += (s, e) => { _book.Concrete = _concrete.SelectedItem as string ?? "B25"; RefreshAll(); };
            sys.Children.Add(_concrete);

            var rulesPanel = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Action<string, string, bool, Action<bool>> rule = (text, tip, on, set) =>
            {
                var cb = new CheckBox { Content = text, ToolTip = tip, IsChecked = on, Margin = new Thickness(0, 3, 18, 3) };
                cb.Checked += (s, e) => { set(true); RulesHeader(); RefreshAll(); };
                cb.Unchecked += (s, e) => { set(false); RulesHeader(); RefreshAll(); };
                rulesPanel.Children.Add(cb);
                _ruleBoxes.Add(cb);
            };
            rule("Ижил тэмдэгтэй баганаас нэгийг л арматурлах", "Нэг тэмдэг хэд хэдэн босоо мөртэй бол нэгийг нь (арматуртай байгааг эсвэл эхнийхийг).  Багануудыг өөрөө сонгосон үед үйлчлэхгүй.", book.ColOnePerMark, v => _book.ColOnePerMark = v);
            rule("Давтагдах давхрыг алгасах", "Огтлол, өндөр, арматур ижил дараалсан давхруудын эхний ба сүүлийнхийг л арматурлана (GATEWAY A-ийн ажлын зураг).", book.ColSkipRepeats, v => _book.ColSkipRepeats = v);
            rule("Гаргалгааг дагах", "Суурь дээрх баганын саваа байгаа гаргалгааны орой, тэнхлэгээс үргэлжилнэ.", book.ColFollowStarters, v => _book.ColFollowStarters = v);
            rule("Дутуу гаргалгааг хуулж нэмэх", "Суурь дээрх баганын саваанд гаргалгаа байхгүй бол хамгийн ойрын гаргалгааг тэр байрлалд хуулна (суурийн арматурт); үгүй бол зөвхөн анхааруулна.", book.ColFillStarters, v => _book.ColFillStarters = v);
            rule("Хорогдолгүй урт (12 м)", "Муфтэн залгаасын өндрийг 300 мм хүртэл доошлуулж савааг 6 / 4 / 3 / 2.4 / 2 м болгоно.", book.ColStockLengths, v => _book.ColStockLengths = v);
            rule("«Бүлэглэл»-ээр group хийх", "Үүсгэсний дараа арматурыг Бүлэглэлийн нэртэй Revit Group болгоно.", book.ColGroupByName, v => _book.ColGroupByName = v);
            rule("Сууринд гаргалгаа үүсгэх", "Суурь дээрх баганын доор гаргалгаа ОГТ байхгүй бол суурийн (хавтан / тулгуур) ёроол хүртэл L хөлтэй гаргалгаа үүсгэнэ — «БАГАНЫН ГАРГАЛГАА марк» Partition-той.  Байгаа гаргалгаанд хүрэхгүй.",
                book.ColMakeStarters, v => _book.ColMakeStarters = v);
            rule("3D муфт (Revit Coupler)", "Раман (муфтэн) горимд залгаас бүрт Revit-ийн Structural Rebar Coupler тавина (төсөлд coupler төрөл ачаалсан байх ёстой).  Зураг дээрх «MGL_Муфт» тэмдэгээс тусдаа.",
                book.ColCouplers3D, v => _book.ColCouplers3D = v);
            rule("Зангилааны мөргөлдөөн шалгах", "Үүсгэсний дараа баганын арматур дамнуруу, хавтан, суурийн арматуртай нэвтэрч байгааг шалгаж үр дүнд зангилаа бүрээр бичнэ («Мөргөлдөөн» хэрэгслийн аргаар).  Загварт юу ч өөрчлөхгүй.",
                book.ColJointCheck, v => _book.ColJointCheck = v);
            rule("Сейсмийн шалгалт (EN 1998)", "EN 1998-1 5.4.3.2.2 (DCM): нягт бүсийн хомутын алхам ≤ min(b₀/2, 175, 8d), нягт бүсийн урт ≥ max(h, l/6, 450), хомут Ø ≥ max(6, d/4), зангилаанд хомут.  Анхааруулга л — арматурыг өөрчлөхгүй.",
                book.ColSeismic, v => _book.ColSeismic = v);
            var optPanel = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            _replace = new CheckBox { Content = "Гараар тавьсан арматурыг устгаж солих", IsChecked = book.ReplaceForeign, Margin = new Thickness(0, 3, 18, 3),
                ToolTip = "Тэмдэглэвэл багана дахь бусдын (гараар) тавьсан арматурыг устгаад шинээр үүсгэнэ.  Үгүй бол тийм багануудыг алгасна." };
            _hostCover = new CheckBox { Content = "Хамгаалах үе = элементийн Rebar Cover", IsChecked = book.UseHostCover, Margin = new Thickness(0, 3, 18, 3) };
            _hostCover.Checked += (s, e) => { _book.UseHostCover = true; RefreshAll(); };
            _hostCover.Unchecked += (s, e) => { _book.UseHostCover = false; RefreshAll(); };
            optPanel.Children.Add(_replace);
            optPanel.Children.Add(_hostCover);
            if (book.ColStyle != null && !book.ColStyle.Empty)
            {
                var learn = new CheckBox
                {
                    Content = "Загварын гар арматураас сурсан хэв маяг", IsChecked = book.LearnStyle, Margin = new Thickness(0, 3, 18, 3),
                    ToolTip = book.ColStyle.Describe() + "\nКомпанийн анхдагчийн оронд энэ төслийн хамгаалах үе, хомут, залгаас, давхцал, дотоод хосыг авна.  Хүснэгтэд бичсэн утга ба элементийн cover давуу.",
                };
                learn.Checked += (s, e) => { _book.LearnStyle = true; RefreshAll(); };
                learn.Unchecked += (s, e) => { _book.LearnStyle = false; RefreshAll(); };
                optPanel.Children.Add(learn);
            }
            var expBody = new StackPanel();
            expBody.Children.Add(rulesPanel);
            expBody.Children.Add(new Border { Height = 1, Background = BbTheme.Line, Margin = new Thickness(0, 4, 0, 2) });
            expBody.Children.Add(optPanel);
            _rulesExp = new Expander { Content = expBody, IsExpanded = false, Margin = new Thickness(0, 8, 0, 0) };
            RulesHeader();
            var topBody = new StackPanel();
            topBody.Children.Add(sys);
            topBody.Children.Add(_rulesExp);
            root.Children.Add(BbTheme.Card(null, topBody, Dock.Top));

            // ── 2. Доод мөр.
            var bar = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            DockPanel.SetDock(bar, Dock.Bottom);
            var leftBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Btn("Тооцооны даалгавар…", "«MGL Лира даалгавар»-ын тэнхлэгийн зүсэлтэд зурсан арматураас (эсвэл LIRA-ийн As-аас) давхар бүрийн ажлын арматурыг «Энэ давхарт» баганад бөглөнө.", LoadTask, leftBtns);
            Btn("Албом", "Г1.000-1Г албомын баганын дүрэм (хомут, завсрын арматур, холбоос, суурь …).",
                () => MglBb.Album.AlbumWindow.Show(new WindowInteropHelper(this).Handle, "багана хомут давхцал"), leftBtns);
            Btn("Ижил маркууд", "Бүх давхрын огтлол, үүсэх арматур, хомут ижил гарсан маркуудыг жагсаана — «Багана дугаарлах»-аар нэг марк болгож болно.", SameMarks, leftBtns);
            DockPanel.SetDock(leftBtns, Dock.Left);
            bar.Children.Add(leftBtns);
            var buttons = MglBb.DimLines.DimLineWindow.Buttons("Үүсгэх", Go, 10);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            BbTheme.Buttons(buttons, "Үүсгэх");
            bar.Children.Add(buttons);
            root.Children.Add(bar);

            // ── 3. Гол хэсэг: зүүн — хүснэгт, баруун — сонгосон марк.
            var main = new WGrid();
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star), MinWidth = 560 });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 420 });
            root.Children.Add(main);

            // Хүснэгт — маркаар бүлэглэсэн, мөр бүр нэг давхар.
            ICollectionView view = CollectionViewSource.GetDefaultView(_rows);
            view.GroupDescriptions.Add(new PropertyGroupDescription("Mark"));
            _grid = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false, ItemsSource = view,
                HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, RowHeight = 26,
                SelectionMode = DataGridSelectionMode.Extended,
            };
            BbTheme.Grid(_grid);
            _grid.GroupStyle.Add(MarkGroupStyle());
            var rowStyle = new Style(typeof(DataGridRow));
            var skipTrig = new DataTrigger { Binding = new WBinding("Skipped"), Value = true };
            skipTrig.Setters.Add(new Setter(WControl.ForegroundProperty, Brushes.Gray));
            rowStyle.Triggers.Add(skipTrig);
            var offTrig = new DataTrigger { Binding = new WBinding("On"), Value = false };
            offTrig.Setters.Add(new Setter(WControl.ForegroundProperty, Brushes.Gray));
            rowStyle.Triggers.Add(offTrig);
            // Давтагдах давхар (арматурлахгүй) — саарал, налуу.
            var repTrig = new DataTrigger { Binding = new WBinding("Repeat"), Value = true };
            repTrig.Setters.Add(new Setter(WControl.ForegroundProperty, Brushes.Gray));
            repTrig.Setters.Add(new Setter(WControl.FontStyleProperty, FontStyles.Italic));
            rowStyle.Triggers.Add(repTrig);
            // As дутуу (даалгавар / LIRA-аас бага) — мөр ягаан дэвсгэртэй.
            var shortTrig = new DataTrigger { Binding = new WBinding("Short"), Value = true };
            shortTrig.Setters.Add(new Setter(WControl.BackgroundProperty, new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFD, 0xE2, 0xE2))));
            rowStyle.Triggers.Add(shortTrig);
            _grid.RowStyle = rowStyle;
            Col("Түвшин", "Level", true, 108, "Баганын элементийн түвшин (давхар).");
            Col("Огтлол", "Size", true, 84, "B × H, мм.");
            Col("Үр дүн", "Result", true, 120, "Үүсэх ажлын арматур (+ нэмсэн) — бүх тохиргоо, дүрмийг тооцсон.  Хомутыг баруун талын зурагт.", bold: true);
            Col("Шаардлага", "Need", true, 132, "Даалгавар (PDF / LIRA даалгаврын арматур) ба LIRA-ийн As-ийн их нь, см².  ✓ = үүсэх арматур хүрнэ, ✗ = дутуу (мөр ягаан).  Хулганаа барихад эх сурвалж.");
            Col("Энэ давхарт", "Task", false, 96,
                "Зөвхөн энэ давхрын ажлын арматур: «4×4Ø25» (тал бүрээр) эсвэл нийтээр «12Ø20».  Хоосон = маркийн утга / анхдагч.  «Тооцооны даалгавар» үүнийг бөглөнө.");
            Col("Нэмсэн", "Extra", true, 64, "Урьдчилсан зураг дээр хуулж нэмсэн саваа.");
            Col("Дээш гарах", "Splice", false, 98,
                "Дээд давхрын шалнаас дээш гарах урт.  Муфт: «булангийн / завсрын» (жишээ нь 2500 / 1250); давхцал: нэг тоо.  Хоосон = сурсан / нормын утга.");
            Col("H, м", "HeightM", true, 70, "Давхрын (баганын элементийн) өндөр, метрээр.  Олон давхар дамжсан элементэд хэсэг бүрийнх.  Хулганаа барихад арматурын ойролцоо жин.");
            Col("⚠", "Warn", true, 34, "Анхааруулгын тоо — мөрийг сонговол баруун доор жагсаана.");
            Col("Төлөв", "Status", true, 0, "Суурь дээр, дээд давхар, өмнө үүсгэсэн / гараар тавьсан арматур, алгасах шалтгаан.");
            var leftDock = new DockPanel();
            var bulk = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(bulk, Dock.Bottom);
            bulk.Children.Add(Lbl("Сонгосон мөрүүдийн «Дээш гарах»:"));
            var spBox = Box(100, "Муфт: «булангийн / завсрын» (жишээ нь 2500 / 1250); давхцал: давхцлын урт.  Хоосон = сурсан / нормын утга руу буцаана.");
            bulk.Children.Add(spBox);
            Btn("Тавих", "Хүснэгтэд сонгосон (Ctrl / Shift-ээр олон) мөр бүрд утгыг тавина.", () =>
            {
                _grid.CommitEdit(DataGridEditingUnit.Row, true);
                foreach (ColumnRebarRowVm vm in _grid.SelectedItems.OfType<ColumnRebarRowVm>().ToList()) vm.Splice = spBox.Text;
                RefreshAll();
            }, bulk);
            leftDock.Children.Add(bulk);
            leftDock.Children.Add(_grid);
            Border leftCard = BbTheme.Card("Баганууд — давхар бүрээр", leftDock, null, 0);
            WGrid.SetColumn(leftCard, 0);
            main.Children.Add(leftCard);

            // Баруун: сонгосон марк (бүх давхарт), урьдчилсан зураг, анхааруулга.
            var right = new DockPanel();
            WGrid.SetColumn(right, 2);
            main.Children.Add(right);
            var mark = new StackPanel();
            _selTitle = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
            mark.Children.Add(_selTitle);
            var m1 = new WrapPanel();
            m1.Children.Add(Lbl("Ажлын арматур:"));
            _mBars = Box(90, "Маркийн бүх давхарт: «4×4Ø25» эсвэл нийтээр «12Ø20».  Хоосон = давхар бүрийнх («Энэ давхарт») эсвэл анхдагч.");
            m1.Children.Add(_mBars);
            _selDefault = new TextBlock { Foreground = BbTheme.Muted, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            m1.Children.Add(_selDefault);
            mark.Children.Add(m1);
            var m2 = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            m2.Children.Add(Lbl("Хомут:"));
            _mLayout = new WCombo { Width = 200, Margin = new Thickness(0, 0, 10, 0), ItemsSource = Layouts.Select(x => x[1]).ToList(), ToolTip = "Хомутын хэлбэр.  Дугуй баганад — цагираг эсвэл спираль." };
            m2.Children.Add(_mLayout);
            m2.Children.Add(Lbl("Ø"));
            _mTieD = Box(38, "Хомутын голч, мм (хоосон = анхдагч).");
            m2.Children.Add(_mTieD);
            m2.Children.Add(Lbl("s"));
            _mS = Box(46, "Хомутын алхам, мм (хоосон = анхдагч).");
            m2.Children.Add(_mS);
            m2.Children.Add(Lbl("s нягт"));
            _mSDense = Box(46, "Нягт бүсийн алхам, мм (хоосон = анхдагч).");
            m2.Children.Add(_mSDense);
            m2.Children.Add(Lbl("нягт бүс"));
            _mDense = Box(52, "Хомутын нягт бүсийн урт, мм — давхрын доод ба дээд талд (маркийн бүх давхарт).  Хоосон / 0 = анхдагч (компани: бүх өндөрт нэг алхам; энгийн рам: H/3), −1 = нягт бүсгүй.");
            m2.Children.Add(_mDense);
            m2.Children.Add(Lbl("орой"));
            foreach (string[] ta in TopAnchors) _mTop.Items.Add(ta[1]);
            m2.Children.Add(_mTop);
            mark.Children.Add(m2);
            mark.Children.Add(new TextBlock { Text = "Эдгээр нь маркийн БҮХ давхарт үйлчилнэ.  Хоосон = анхдагч.", Foreground = BbTheme.Muted, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) });
            var m3 = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            _schemeBtns.Add(Btn("Схем хадгалах…", "Энэ маркийн ажлын арматур, хомутын схем (ба энэ давхрын нэмсэн саваа) — файлд.  Өөр марк / төсөлд «Схем ачаалах»-аар.", SaveScheme, m3));
            _schemeBtns.Add(Btn("Схем ачаалах…", "Хадгалсан схемийг энэ маркт (ба хүснэгтэд сонгосон бусад маркт) тавина.  Нэмсэн саваа — зөвхөн ижил огтлолд.", LoadScheme, m3));
            _schemeBtns.Add(Btn("Ижил огтлолтой маркт", "Энэ маркийн тохиргоог огтлол нь ижил (B × H эсвэл дугуй голч) бүх маркт хуулна — бүлэг бүрт нэг тохиргоо.", ToSameSection, m3));
            mark.Children.Add(m3);
            _mBars.TextChanged += (s, e) => MarkEdit(r => r.Row.Bars = _mBars.Text.Trim());
            _mTieD.TextChanged += (s, e) => MarkEdit(r => r.TieD = _mTieD.Text);
            _mS.TextChanged += (s, e) => MarkEdit(r => r.S = _mS.Text);
            _mSDense.TextChanged += (s, e) => MarkEdit(r => r.SDense = _mSDense.Text);
            _mTop.SelectionChanged += (s, e) => MarkEdit(r => r.Row.TopAnchor = LayoutNames.Key(TopAnchors, _mTop.SelectedItem as string));
            _mDense.TextChanged += (s, e) => MarkEdit(r => r.Row.DenseLen = double.TryParse(_mDense.Text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double dl) ? dl : 0);
            _mLayout.SelectionChanged += (s, e) => MarkEdit(r => r.Layout = _mLayout.SelectedItem as string);
            right.Children.Add(BbTheme.Card("Сонгосон марк", mark, Dock.Top));

            _warnList = new StackPanel();
            _warnCard = BbTheme.Card("Анхааруулга", new ScrollViewer { Content = _warnList, MaxHeight = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Dock.Bottom, 0);
            right.Children.Add(_warnCard);

            _preview = new RebarPreview { Margin = new Thickness(0, 6, 0, 0), Height = 270 };
            _preview.SectionClick += OnSectionClick;
            var pvPanel = new DockPanel();
            var pvBar = new WrapPanel();
            DockPanel.SetDock(pvBar, Dock.Top);
            Btn("Хуулах (Ctrl+C)", "Сонгосон савааг хуулна — дараа нь огтлол дээр тавих цэгээ дарна (олон удаа).  Esc — болих.", CopySel, pvBar);
            Btn("Устгах (Del)", "Сонгосон НЭМСЭН савааг устгана (баруун товчоор ч болно).", DeleteSel, pvBar);
            Btn("Бүгдийг арилгах", "Энэ давхрын бүх НЭМСЭН савааг арилгана.", ClearExtras, pvBar);
            Btn("Бусад мөрөнд", "Энэ давхрын нэмсэн саваа ба гар хомутыг хүснэгтэд сонгосон (Ctrl / Shift) ижил огтлолтой мөрүүдэд хуулна.", ExtrasToSelectedRows, pvBar);
            _tieBtn = Btn("Хомут угсрах", "Тэврэх саваануудыг дарж сонгоод Enter (эсвэл «Хомут болгох»): 2 саваа — C хомут, 3-аас олон — битүү хомут.  Энэ давхарт.  Esc — болих.", ToggleTieMode, pvBar);
            Btn("Гар хомут арилгах", "Энэ давхарт гараар угсарсан бүх хомутыг арилгана.", ClearTies, pvBar);
            pvPanel.Children.Add(pvBar);
            pvPanel.Children.Add(_preview);
            _preview.VerticalAlignment = VerticalAlignment.Top;
            pvPanel.SizeChanged += (s, e) =>
            {
                double h = Math.Max(220, pvPanel.ActualHeight - pvBar.ActualHeight - 8);
                if (Math.Abs(h - _preview.Height) > 4) { _preview.Height = h; Dispatcher.BeginInvoke(new Action(Preview), System.Windows.Threading.DispatcherPriority.Background); }
            };
            right.Children.Add(BbTheme.Card("Урьдчилсан зураг", pvPanel, null, 8));

            Content = BbTheme.Frame(this, "Баганын арматур", "Систем ба бетоноо сонгоод, мөр (давхар) бүрийн үр дүнг шалгаж «Үүсгэх» дарна уу.  Мөрийг сонговол баруун талд харагдана.", root);
            PreviewKeyDown += OnPreviewKey;
            _grid.SelectionChanged += (s, e) => { _sel = null; _selExtra = -1; _clip = null; _tiePick.Clear(); LoadMark(); Preview(); };
            _grid.CellEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(RefreshAll), System.Windows.Threading.DispatcherPriority.Background);
            Loaded += (s, e) => { MarkRepeats(); _grid.Items.Refresh(); if (_rows.Count > 0) _grid.SelectedItem = _rows.FirstOrDefault(r => r.Item.Skip == null) ?? _rows[0]; LoadMark(); Preview(); };
        }

        /// <summary>Маркийн бүлгийн толгой: «☑ Б-1 · 5 давхар · 1000×1000» — чагт = маркийг арматурлах эсэх.</summary>
        static GroupStyle MarkGroupStyle()
        {
            var sp = new FrameworkElementFactory(typeof(StackPanel));
            sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            sp.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 6, 0, 3));
            var cb = new FrameworkElementFactory(typeof(CheckBox));
            cb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new WBinding("Items[0].On") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            cb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cb.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
            cb.SetValue(FrameworkElement.ToolTipProperty, "Энэ маркийг арматурлах");
            sp.AppendChild(cb);
            var name = new FrameworkElementFactory(typeof(TextBlock));
            name.SetBinding(TextBlock.TextProperty, new WBinding("Name"));
            name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            name.SetValue(TextBlock.ForegroundProperty, BbTheme.AccentDark);
            name.SetValue(TextBlock.FontSizeProperty, 13.5);
            sp.AppendChild(name);
            var info = new FrameworkElementFactory(typeof(TextBlock));
            info.SetBinding(TextBlock.TextProperty, new WBinding("Items[0].GroupInfo"));
            info.SetValue(TextBlock.ForegroundProperty, BbTheme.Muted);
            info.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            sp.AppendChild(info);
            return new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = sp } };
        }

        void RulesHeader()
        {
            int on = _ruleBoxes.Count(c => c.IsChecked == true);
            _rulesExp.Header = new TextBlock { Text = "Дүрэм ба сонголт — " + on + " / " + _ruleBoxes.Count + " дүрэм асаалттай", Foreground = BbTheme.AccentDark, FontWeight = FontWeights.SemiBold };
        }

        /// <summary>Сонгосон мөрийн маркийн утгыг баруун самбарт ачаална.</summary>
        void LoadMark()
        {
            ColumnRebarRowVm r = Cur;
            _loadingMark = true;
            try
            {
                bool has = r != null;
                foreach (WControl c in new WControl[] { _mBars, _mTieD, _mS, _mSDense, _mDense, _mTop, _mLayout }.Concat(_schemeBtns)) c.IsEnabled = has && r.Item.Skip == null;
                _selTitle.Text = has ? r.Mark + "   ·   " + r.Level + "   ·   " + r.Size : "Мөр сонгоно уу";
                _selDefault.Text = has ? "анхдагч " + r.Default : "";
                _mBars.Text = has ? r.Row.Bars : "";
                _mTieD.Text = has ? r.TieD : "";
                _mS.Text = has ? r.S : "";
                _mSDense.Text = has ? r.SDense : "";
                _mTop.SelectedItem = has ? LayoutNames.Label(TopAnchors, r.Row.TopAnchor) : null;
                _mDense.Text = has && Math.Abs(r.Row.DenseLen) > 1e-9 ? r.Row.DenseLen.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : "";
                _mLayout.SelectedItem = has ? r.Layout : null;
            }
            finally { _loadingMark = false; }
        }

        void MarkEdit(Action<ColumnRebarRowVm> set)
        {
            if (_loadingMark || Cur == null) return;
            set(Cur);
            RefreshAll();
        }

        void Preview()
        {
            var r = Cur;
            if (_preview == null) return;
            _warnList.Children.Clear();
            if (r == null) { _preview.Clear("Мөр сонговол огтлол ба босоо зам энд харагдана."); return; }
            if (r.Item.Skip != null) { _preview.Clear(r.Mark + ": " + r.Item.Skip); return; }
            _preview.Highlight = _tieMode ? _tiePick : null;
            string hint = _tieMode ? "Хомут угсрах: тэврэх савааг дарна уу (" + _tiePick.Count + " сонгосон; дахин дарвал хасна).  Enter — хомут болгох, Esc — болих."
                : _clip != null ? "Хуулсан Ø" + (int)_clip[2] + ": тавих цэгээ дарна уу (олон удаа).  Esc / баруун товч — болих."
                : _sel != null ? "Сонгосон Ø" + (int)_sel[2] + (_selExtra >= 0 ? " (нэмсэн)" : "") + ":  Ctrl+C — хуулах" + (_selExtra >= 0 ? ",  Del — устгах." : ".")
                : "Саваа дээр дарж сонгоод Ctrl+C — хуулж огтлолд нэмнэ.";
            _preview.GhostD = _clip != null ? (int)_clip[2] : 0;
            try
            {
                _preview.ShowColumn(r.Item.Input, BbColumnRebarGen.PresetFor(_book, r.Item, null), r.Mark + " " + r.Level,
                    _sel != null ? _sel[0] : double.NaN, _sel != null ? _sel[1] : double.NaN, hint);
                List<string> w = _preview.ColumnPlan?.Warnings ?? new List<string>();
                foreach (string s in w)
                {
                    bool bad = s.StartsWith(BbColumnRebarPlan.StarterMismatch, StringComparison.Ordinal) || s.StartsWith(BbColumnRebarPlan.AsShort, StringComparison.Ordinal) || s.Contains("багтахгүй");
                    _warnList.Children.Add(new TextBlock { Text = "•  " + s, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1), FontSize = 12,
                        Foreground = bad ? Brushes.Firebrick : BbTheme.Text });
                }
                if (w.Count == 0) _warnList.Children.Add(new TextBlock { Text = "Анхааруулга алга.", Foreground = BbTheme.Muted, FontSize = 12 });
            }
            catch (Exception ex) { _preview.Clear("Зураг: " + ex.Message); }
        }

        // ── Савааг хуулж нэмэх (хэрэглэгч 2026-11-24).
        /// <summary>Сонгосон / хуулсан саваа {x, y, Ø, sx, sy}; <see cref="_selExtra"/> = нэмсэн савааны индекс (−1 = ердийн).</summary>
        double[] _sel, _clip;
        int _selExtra = -1;

        ColumnRebarRowVm Cur { get { return _grid?.SelectedItem as ColumnRebarRowVm; } }

        static List<double[]> ExtrasOf(ColumnRebarRowVm r)
        {
            return r.Row.ExtraByLevel.TryGetValue(r.Item.Level ?? "", out string t) ? BbColumnExtra.Parse(t) : new List<double[]>();
        }

        static void SetExtras(ColumnRebarRowVm r, List<double[]> l)
        {
            if (l.Count == 0) r.Row.ExtraByLevel.Remove(r.Item.Level ?? "");
            else r.Row.ExtraByLevel[r.Item.Level ?? ""] = BbColumnExtra.Format(l);
        }

        void RefreshAll()
        {
            if (_grid == null) return;
            foreach (ColumnRebarRowVm r in _rows) r.Invalidate();
            MarkRepeats();
            _grid.Items.Refresh();
            Preview();
        }

        void OnSectionClick(double x, double y, System.Windows.Input.MouseButton btn)
        {
            ColumnRebarRowVm r = Cur;
            BbColumnRebar plan = _preview.ColumnPlan;
            if (r == null || plan == null) return;
            List<double[]> ex = ExtrasOf(r);
            int hit = _preview.HitBar(x, y);
            // Хомут угсрах: саваа дарж сонгох / хасах; баруун товч — болих.
            if (_tieMode)
            {
                if (btn == System.Windows.Input.MouseButton.Right) { ToggleTieMode(); return; }
                if (btn != System.Windows.Input.MouseButton.Left || hit < 0) return;
                BbColumnBar tb = plan.Bars[hit];
                int at = _tiePick.FindIndex(q => Math.Abs(q[0] - tb.X) < 1 && Math.Abs(q[1] - tb.Y) < 1);
                if (at >= 0) _tiePick.RemoveAt(at); else _tiePick.Add(new[] { tb.X, tb.Y });
                Preview();
                return;
            }
            if (btn == System.Windows.Input.MouseButton.Right)
            {
                if (_clip != null) { _clip = null; Preview(); return; }
                if (hit >= 0 && plan.Bars[hit].Extra)
                {
                    int ei = BbColumnExtra.Near(ex, plan.Bars[hit].X, plan.Bars[hit].Y, 2);
                    if (ei >= 0) { ex.RemoveAt(ei); SetExtras(r, ex); _sel = null; _selExtra = -1; RefreshAll(); }
                }
                return;
            }
            if (btn != System.Windows.Input.MouseButton.Left) return;
            if (_clip != null && hit < 0)
            {
                int d = (int)_clip[2];
                double lim = (plan.Shapes.Count > 0 ? plan.Shapes[0].X0 : 30) + plan.TieD + d / 2.0;
                var others = plan.Bars.Select(b => new[] { b.X, b.Y, (double)(b.D > 0 ? b.D : plan.D) });
                // Дурын зайд (хэрэглэгч 2026-11-25) — зөвхөн биет давхцлыг хориглоно; нормын цэвэр зай хүрэхгүйг анхааруулга мэдэгдэнэ.
                if (!BbColumnExtra.Snap(x, y, d, others, r.Item.Input.B, r.Item.Input.H, lim, 0, out double sx, out double sy))
                {
                    System.Media.SystemSounds.Beep.Play();
                    return;
                }
                ex.Add(new[] { sx, sy, d, _clip[3], _clip[4] });
                SetExtras(r, ex);
                RefreshAll();
                return;
            }
            if (hit < 0) { _sel = null; _selExtra = -1; _clip = null; Preview(); return; }
            BbColumnBar hb = plan.Bars[hit];
            _selExtra = hb.Extra ? BbColumnExtra.Near(ex, hb.X, hb.Y, 2) : -1;
            int hd = hb.D > 0 ? hb.D : plan.D;
            _sel = _selExtra >= 0 ? new[] { hb.X, hb.Y, hd, ex[_selExtra][3], ex[_selExtra][4] } : new[] { hb.X, hb.Y, hd, hb.X, hb.Y };
            _clip = null;
            Preview();
        }

        void CopySel() { if (_sel == null) return; _clip = (double[])_sel.Clone(); Preview(); }

        void DeleteSel()
        {
            ColumnRebarRowVm r = Cur;
            if (r == null || _sel == null || _selExtra < 0) return;
            List<double[]> ex = ExtrasOf(r);
            int ei = BbColumnExtra.Near(ex, _sel[0], _sel[1], 2);
            if (ei < 0) return;
            ex.RemoveAt(ei);
            SetExtras(r, ex);
            _sel = null; _selExtra = -1;
            RefreshAll();
        }

        void ClearExtras()
        {
            ColumnRebarRowVm r = Cur;
            if (r == null) return;
            SetExtras(r, new List<double[]>());
            _sel = null; _selExtra = -1; _clip = null;
            RefreshAll();
        }

        void ExtrasToSelectedRows()
        {
            ColumnRebarRowVm r = Cur;
            if (r == null) return;
            List<double[]> ex = ExtrasOf(r);
            int n = 0;
            foreach (ColumnRebarRowVm o in _grid.SelectedItems.OfType<ColumnRebarRowVm>().Where(o => o != r).ToList())
            {
                if (o.Size != r.Size) continue;
                SetExtras(o, ex.Select(e => (double[])e.Clone()).ToList());
                if (r.Row.TiesByLevel.TryGetValue(r.Item.Level ?? "", out string ct)) o.Row.TiesByLevel[o.Item.Level ?? ""] = ct;
                else o.Row.TiesByLevel.Remove(o.Item.Level ?? "");
                n++;
            }
            RefreshAll();
            MessageBox.Show(this, n > 0 ? n + " мөрөнд хуулав." : "Ижил огтлолтой өөр мөр сонгоогүй байна (Ctrl / Shift-ээр олныг сонгоно).", Title);
        }

        void OnPreviewKey(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox) return;
            bool ctrl = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
            if (_tieMode)
            {
                if (e.Key == System.Windows.Input.Key.Enter) { CommitTie(); e.Handled = true; }
                else if (e.Key == System.Windows.Input.Key.Escape) { ToggleTieMode(); e.Handled = true; }
                return;
            }
            if (e.Key == System.Windows.Input.Key.C && ctrl && _sel != null) { CopySel(); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Delete && _sel != null && _selExtra >= 0) { DeleteSel(); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Escape && (_clip != null || _sel != null)) { _clip = null; _sel = null; _selExtra = -1; Preview(); e.Handled = true; }
        }

        /// <summary>«Давтагдах давхрыг алгасах» дүрмээр арматурлахгүй мөрүүд (үүсгэхтэй ижил шалгуур — <see cref="BbColumnRules.RepeatSkipped"/>).</summary>
        void MarkRepeats()
        {
            HashSet<BbColumnGenItem> rep;
            try { rep = BbColumnRules.RepeatSkipped(_rows.Select(r => r.Item), _book); }
            catch { rep = new HashSet<BbColumnGenItem>(); }
            foreach (ColumnRebarRowVm r in _rows) r.Repeat = rep.Contains(r.Item);
        }

        /// <summary>
        /// Ижил маркууд (2026-11-26, «Багана дугаарлах»-тай уялдсан): марк бүрийн давхруудын «огтлол | үр дүн | хомут» дарааллыг харьцуулж, бүрэн ижил
        /// маркуудыг бүлэглэн харуулна.  Юу ч өөрчлөхгүй.
        /// </summary>
        void SameMarks()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            var sig = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var g in _rows.Where(r => r.Item.Skip == null).GroupBy(r => r.Mark))
            {
                string s = string.Join(" / ", g.OrderBy(r => r.Item.Z0).Select(r => r.Size + " " + r.Result + " " + r.Layout + " Ø" + (r.TieD.Length > 0 ? r.TieD : "-")));
                if (!sig.TryGetValue(s, out List<string> l)) sig[s] = l = new List<string>();
                l.Add(g.Key);
            }
            var same = sig.Where(kv => kv.Value.Count > 1).ToList();
            MessageBox.Show(this, same.Count == 0 ? "Бүх давхрын үр дүн нь бүрэн ижил марк алга."
                : "Бүх давхрын огтлол, арматур, хомут ижил маркууд:\n\n" + string.Join("\n", same.Select(kv => "  " + string.Join(" = ", kv.Value) + "   (" + kv.Key.Split('/').Length + " давхар)"))
                  + "\n\n«Багана дугаарлах» хэрэгслээр нэг марк болгож болно (зураг, түүвэр цөөрнө).", Title);
        }

        // ── Хомут угсрах (2026-11-26): огтлол дээр саваа сонгож C / битүү хомут — BbColumnRow.TiesByLevel.
        bool _tieMode;
        readonly List<double[]> _tiePick = new List<double[]>();
        Button _tieBtn;

        void ToggleTieMode()
        {
            if (_tieMode && _tiePick.Count >= 2) { CommitTie(); return; }       // «Хомут болгох» — сонгосон бол хадгална
            _tieMode = !_tieMode;
            _tiePick.Clear();
            _sel = null; _selExtra = -1; _clip = null;
            if (_tieBtn != null) _tieBtn.Content = _tieMode ? "Хомут болгох (Enter)" : "Хомут угсрах";
            Preview();
        }

        void CommitTie()
        {
            ColumnRebarRowVm r = Cur;
            if (r == null) return;
            if (_tiePick.Count < 2) { System.Media.SystemSounds.Beep.Play(); return; }
            List<double[][]> ties = r.Row.TiesByLevel.TryGetValue(r.Item.Level ?? "", out string t) ? BbColumnTies.Parse(t) : new List<double[][]>();
            ties.Add(_tiePick.Select(q => (double[])q.Clone()).ToArray());
            r.Row.TiesByLevel[r.Item.Level ?? ""] = BbColumnTies.Format(ties);
            _tiePick.Clear();
            _tieMode = false;
            if (_tieBtn != null) _tieBtn.Content = "Хомут угсрах";
            RefreshAll();
        }

        void ClearTies()
        {
            ColumnRebarRowVm r = Cur;
            if (r == null) return;
            r.Row.TiesByLevel.Remove(r.Item.Level ?? "");
            _tiePick.Clear();
            RefreshAll();
        }

        // ── Схем (хэрэглэгч 2026-11-24 «хөндлөн арматурын схемийг экспорт, импорт»).
        void SaveScheme()
        {
            ColumnRebarRowVm r = Cur;
            if (r == null) return;
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            System.IO.Directory.CreateDirectory(SchemeDir);
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Баганын арматурын схем хадгалах", Filter = "Баганын схем (*.json)|*.json", InitialDirectory = SchemeDir,
                FileName = BbRebarBook.SafeName(r.Mark + " " + r.Size) + ".json",
            };
            if (dlg.ShowDialog(this) != true) return;
            string ex = r.Row.ExtraByLevel.TryGetValue(r.Item.Level ?? "", out string t) ? t : "";
            BbColumnScheme s = BbColumnScheme.From(r.Row, r.Mark, r.Item.Input.B, r.Item.Input.H, r.Item.Input.Round, ex);
            try { s.Save(dlg.FileName); }
            catch (Exception e) { MessageBox.Show(this, "Хадгалж чадсангүй: " + e.Message, Title); return; }
            MessageBox.Show(this, "Хадгаллаа: " + s.Describe(), Title);
        }

        void LoadScheme()
        {
            ColumnRebarRowVm r = Cur;
            if (r == null) return;
            System.IO.Directory.CreateDirectory(SchemeDir);
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Баганын арматурын схем ачаалах", Filter = "Баганын схем (*.json)|*.json", InitialDirectory = SchemeDir };
            if (dlg.ShowDialog(this) != true) return;
            BbColumnScheme s = BbColumnScheme.Load(dlg.FileName, out string err);
            if (s == null) { MessageBox.Show(this, "Уншиж чадсангүй: " + err, Title); return; }
            // Энэ мөр + хүснэгтэд сонгосон бусад мөрийн маркууд (марк бүрт нэг удаа).
            var targets = new[] { r }.Concat(_grid.SelectedItems.OfType<ColumnRebarRowVm>()).GroupBy(x => x.Mark).Select(g => g.First()).ToList();
            int extras = 0;
            foreach (ColumnRebarRowVm x in targets) extras += s.Apply(x.Row, x == r ? x.Item.Level : null, x.Item.Input.B, x.Item.Input.H, x.Item.Input.Round);
            LoadMark();
            RefreshAll();
            MessageBox.Show(this, targets.Count + " маркт тавив: " + s.Describe() + (extras > 0 ? "\nНэмсэн " + extras + " саваа — " + r.Mark + " " + r.Level + "." : "")
                + (!string.IsNullOrWhiteSpace(s.Extra) && extras == 0 ? "\nНэмсэн саваа өөр огтлолынх тул тавьсангүй." : ""), Title);
        }

        void ToSameSection()
        {
            ColumnRebarRowVm r = Cur;
            if (r == null) return;
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            BbColumnScheme s = BbColumnScheme.From(r.Row, r.Mark, r.Item.Input.B, r.Item.Input.H, r.Item.Input.Round, null);
            List<string> marks = _rows.Where(x => x.Mark != r.Mark && x.Item.Skip == null && x.Item.Input.Round == r.Item.Input.Round
                    && Math.Abs(x.Item.Input.B - r.Item.Input.B) <= 2 && Math.Abs(x.Item.Input.H - r.Item.Input.H) <= 2)
                .Select(x => x.Mark).Distinct().ToList();
            if (marks.Count == 0) { MessageBox.Show(this, r.Size + " огтлолтой өөр марк алга.", Title); return; }
            if (MessageBox.Show(this, r.Mark + "-ийн тохиргоог (" + s.Describe() + ") " + r.Size + " огтлолтой " + marks.Count + " маркт хуулах уу?\n" + string.Join(", ", marks.Take(30)),
                    Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            foreach (string m in marks) s.Apply(_book.Col(m), null, 0, 0, false);
            RefreshAll();
        }

        void LoadTask()
        {
            BbLiraTask t = LiraTaskFill.Pick(this, out string err);
            if (t == null) { if (err != null) MessageBox.Show(this, "Уншиж чадсангүй: " + err, Title); return; }
            string msg;
            try
            {
                Document doc = _rows.Count > 0 ? _rows[0].Item.Column.Document : null;
                if (doc == null) return;
                msg = LiraTaskFill.FillColumns(doc, t, _rows.Select(r => new KeyValuePair<BbColumnGenItem, BbColumnRow>(r.Item, r.Row)).ToList(), _book);
            }
            catch (Exception ex) { MessageBox.Show(this, "Тооцооны даалгавар: " + ex.Message, Title); return; }
            RefreshAll();
            MessageBox.Show(this, msg, Title);
        }

        void Col(string header, string path, bool ro, double w, string tip, bool bold = false)
        {
            var col = new DataGridTextColumn
            {
                Header = new TextBlock { Text = header, ToolTip = tip }, IsReadOnly = ro,
                Width = w > 0 ? new DataGridLength(w) : new DataGridLength(1, DataGridLengthUnitType.Star),
                Binding = new WBinding(path) { Mode = ro ? BindingMode.OneWay : BindingMode.TwoWay },
            };
            var cs = new Style(typeof(TextBlock));
            cs.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            cs.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(4, 0, 4, 0)));
            if (bold) cs.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
            if (w <= 0) col.MinWidth = 110;
            if (path == "Warn")
            {
                cs.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.DarkOrange));
                cs.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new WBinding("WarnText")));
            }
            if (path == "Result") cs.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new WBinding("NeedText")));
            if (path == "Need") cs.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new WBinding("NeedText")));
            if (path == "HeightM") cs.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new WBinding("HeightText")));
            col.ElementStyle = cs;
            _grid.Columns.Add(col);
        }

        void Go()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            _book.Company = _company.IsChecked == true;
            _book.Concrete = _concrete.SelectedItem as string ?? "B25";
            _book.ReplaceForeign = _replace.IsChecked == true;
            _book.UseHostCover = _hostCover.IsChecked == true;
            var errors = new List<string>();
            foreach (ColumnRebarRowVm r in _rows.Where(x => x.On)) BbColumnRebarGen.PresetFor(_book, r.Item, errors);
            if (errors.Count > 0) { MessageBox.Show(this, string.Join(Environment.NewLine, errors.Distinct().Take(15)), Title); return; }
            if (!_rows.Any(x => x.On)) { MessageBox.Show(this, "Нэг ч мөр сонгоогүй байна.", Title); return; }
            // Даалгавар / LIRA-аас бага арматуртай давхар — анхааруулж асууна.
            var shortRows = _rows.Where(x => x.On && x.Short).ToList();
            if (shortRows.Count > 0 && MessageBox.Show(this, shortRows.Count + " давхарт үүсэх арматур даалгавар / LIRA-ийн As-аас бага байна:\n"
                    + string.Join("\n", shortRows.Take(10).Select(x => "  " + x.Mark + " " + x.Level + " — " + x.Result + " (" + x.Need + ")"))
                    + "\n\nҮргэлжлүүлэх үү?  (Үгүй — буцаж засна.)", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            DialogResult = true;
        }
    }
}
