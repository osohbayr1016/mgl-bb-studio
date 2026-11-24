using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.Core;
using MglBb.RevitSide;
using WBinding = System.Windows.Data.Binding;
using WCombo = System.Windows.Controls.ComboBox;

namespace MglBb.BeamRebar
{
    /// <summary>
    /// «Баганын арматур»: сонгосон эсвэл бүх загварын төмөр бетон багана (давхар бүрийн элемент) → марк бүрийн мөр («4×4Ø20», хомут) →
    /// элемент бүр тусдаа transaction.  Дэвтэр нь дамнуруутай нэг (<see cref="BbRebarBook.Cols"/>).
    /// </summary>
    internal static class ColumnRebarFlow
    {
        internal const string Title = "MGL ББ — Баганын арматур";

        public static Result Run(UIDocument uidoc)
        {
            if (RebarJobHost.Busy) { TaskDialog.Show(Title, "Арматур үүсгэх ажил явж байна — явцын цонхонд дуусах эсвэл «Зогсоох» хүртэл хүлээнэ үү."); return Result.Cancelled; }
            Document doc = uidoc.Document;
            List<FamilyInstance> cols = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<FamilyInstance>()
                .Where(IsColumn).ToList();
            bool explicitSelection = cols.Count > 0;
            if (cols.Count == 0)
            {
                var td = new TaskDialog(Title) { MainInstruction = "Аль баганад арматур үүсгэх вэ?" };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Загварын бүх төмөр бетон багана");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Багана сонгох");
                td.CommonButtons = TaskDialogCommonButtons.Cancel;
                TaskDialogResult res = td.Show();
                if (res == TaskDialogResult.CommandLink1) cols = BbColumnRebarGen.AllColumns(doc).ToList();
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
                BbColumnPreset p = Book.ColumnPreset(null, Item.Input.B, Item.Input.H);
                return p.Nb + "×" + p.Nh + "Ø" + p.D;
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
        public string Layout { get { return LayoutNames.Label(LayoutNames.Column, Row.TieLayout); } set { Row.TieLayout = LayoutNames.Key(LayoutNames.Column, value); } }
        public string Cover { get { return Item.Cover > 0 ? Item.Cover.ToString("0") : "—"; } }
        public string TieD { get { return Row.TieD > 0 ? Row.TieD.ToString() : ""; } set { int v; Row.TieD = int.TryParse(value, out v) ? v : 0; } }
        public string S { get { return Row.S > 0 ? Row.S.ToString("0") : ""; } set { double v; Row.S = double.TryParse(value, out v) ? v : 0; } }
        public string SDense { get { return Row.SDense > 0 ? Row.SDense.ToString("0") : ""; } set { double v; Row.SDense = double.TryParse(value, out v) ? v : 0; } }
        public string Status
        {
            get
            {
                if (Item.Skip != null) return "алгасна: " + Item.Skip;
                var s = new List<string>();
                if (Item.Input.OnFoundation) s.Add("суурь дээр");
                if (!Item.Input.ContinuesAbove) s.Add("дээд давхар");
                if (Item.Own > 0) s.Add("өмнө үүсгэсэн " + Item.Own);
                if (Item.Foreign > 0) s.Add("гараар " + Item.Foreign);
                return string.Join(", ", s);
            }
        }
    }

    internal sealed class ColumnRebarWindow : Window
    {
        private readonly BbRebarBook _book;
        private readonly List<ColumnRebarRowVm> _rows;
        private readonly DataGrid _grid;
        private readonly RadioButton _company;
        private readonly WCombo _concrete = new WCombo { Width = 80 };
        private readonly CheckBox _replace, _hostCover;

        public ColumnRebarWindow(BbRebarBook book, List<BbColumnGenItem> items)
        {
            _book = book;
            _rows = items.Select(it => new ColumnRebarRowVm { Item = it, Row = book.Col(it.Mark), Book = book }).ToList();
            Title = ColumnRebarFlow.Title + (book.System == BbFrameSystem.Simple ? " — энгийн рам" : " — раман холбоост");
            Width = 980;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;

            var root = new DockPanel { Margin = new Thickness(14) };
            var opts = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(opts, Dock.Top);
            _company = new RadioButton { Content = "Раман холбоост систем (муфт)", IsChecked = book.Company, Margin = new Thickness(0, 4, 14, 4) };
            var code = new RadioButton { Content = "Энгийн рам (давхцал)", IsChecked = !book.Company, Margin = new Thickness(0, 4, 18, 4) };
            _company.Checked += (s, e) => { _book.Company = true; Title = ColumnRebarFlow.Title + " — раман холбоост"; _grid?.Items.Refresh(); };
            code.Checked += (s, e) => { _book.Company = false; Title = ColumnRebarFlow.Title + " — энгийн рам"; _grid?.Items.Refresh(); Preview(); };
            opts.Children.Add(_company);
            opts.Children.Add(code);
            opts.Children.Add(new TextBlock { Text = "Бетон:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            foreach (string c in new[] { "B15", "B20", "B25", "B30", "B35", "B40", "B45", "B50" }) _concrete.Items.Add(c);
            _concrete.SelectedItem = _concrete.Items.Contains(book.Concrete) ? book.Concrete : "B25";
            opts.Children.Add(_concrete);
            _replace = new CheckBox { Content = "Гараар тавьсан арматурыг устгаж солих", IsChecked = book.ReplaceForeign, Margin = new Thickness(18, 4, 0, 4) };
            opts.Children.Add(_replace);
            _hostCover = new CheckBox { Content = "Хамгаалах үе = элементийн Rebar Cover", IsChecked = book.UseHostCover, Margin = new Thickness(18, 4, 0, 4) };
            _hostCover.Checked += (s, e) => { _book.UseHostCover = true; Preview(); };
            _hostCover.Unchecked += (s, e) => { _book.UseHostCover = false; Preview(); };
            opts.Children.Add(_hostCover);
            // Баганын дүрмүүд (хэрэглэгч 2026-11-16…17) — дэвтэрт хадгалагдана.
            var rulesPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(rulesPanel, Dock.Top);
            Action<string, string, bool, Action<bool>> rule = (text, tip, on, set) =>
            {
                var cb = new CheckBox { Content = text, ToolTip = tip, IsChecked = on, Margin = new Thickness(0, 4, 18, 4) };
                cb.Checked += (s, e) => set(true);
                cb.Unchecked += (s, e) => set(false);
                rulesPanel.Children.Add(cb);
            };
            rule("Ижил тэмдэгтэй баганаас нэгийг л арматурлах", "Нэг тэмдэг хэд хэдэн босоо мөртэй бол нэгийг нь (арматуртай байгааг эсвэл эхнийхийг).  Багануудыг өөрөө сонгосон үед үйлчлэхгүй.", book.ColOnePerMark, v => _book.ColOnePerMark = v);
            rule("Давтагдах давхрыг алгасах", "Огтлол, өндөр, арматур ижил дараалсан давхруудын эхний ба сүүлийнхийг л арматурлана (GATEWAY A-ийн ажлын зураг).", book.ColSkipRepeats, v => _book.ColSkipRepeats = v);
            rule("Гаргалгааг дагах", "Суурь дээрх баганын саваа байгаа гаргалгааны орой, тэнхлэгээс үргэлжилнэ.", book.ColFollowStarters, v => _book.ColFollowStarters = v);
            rule("Хорогдолгүй урт (12 м)", "Муфтэн залгаасын өндрийг 300 мм хүртэл доошлуулж савааг 6 / 4 / 3 / 2.4 / 2 м болгоно.", book.ColStockLengths, v => _book.ColStockLengths = v);
            rule("Дутуу гаргалгааг хуулж нэмэх", "Суурь дээрх баганын саваанд гаргалгаа байхгүй бол хамгийн ойрын гаргалгааг тэр байрлалд хуулна (суурийн арматурт); үгүй бол зөвхөн анхааруулна.", book.ColFillStarters, v => _book.ColFillStarters = v);
            rule("«Бүлэглэл»-ээр group хийх", "Үүсгэсний дараа арматурыг Бүлэглэлийн нэртэй Revit Group болгоно.", book.ColGroupByName, v => _book.ColGroupByName = v);
            root.Children.Add(BbTheme.Card("Систем ба материал", opts, Dock.Top));
            root.Children.Add(BbTheme.Card("Дүрэм", rulesPanel, Dock.Top));
            if (book.ColStyle != null && !book.ColStyle.Empty)
            {
                var learn = new CheckBox
                {
                    Content = "Загварын гар арматураас сурсан хэв маяг: " + book.ColStyle.Describe(), IsChecked = book.LearnStyle, Margin = new Thickness(0, 0, 0, 6),
                    ToolTip = "«Рамын холбоост систем»-д компанийн анхдагчийн оронд энэ төслийн баганын хамгаалах үе, хомутын Ø / алхам / эхний ба сүүлийн, " +
                        "залгаасын өндөр, дотоод хосын тоог авна.  Мөрт бичсэн утга ба элементийн cover давуу.",
                };
                learn.Checked += (s, e) => { _book.LearnStyle = true; Preview(); };
                learn.Unchecked += (s, e) => { _book.LearnStyle = false; Preview(); };
                DockPanel.SetDock(learn, Dock.Top);
                root.Children.Add(learn);
            }

            var hint = new TextBlock
            {
                Text = "Хоосон нүд = анхдагч (баганаар: тал бүр ≤ 200 алхам).  «4×4Ø20» = B тал 4, H тал 4 ширхэг (булан орно), «12Ø20» = нийт 12 (тор өөрөө).  Дээд давхар ижил огтлолтой бол " +
                    "ажлын арматур дээд нүүрээс дээш давхцалтай гарна; үгүй бол зангилаанд L хөлтэй.",
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 6),
            };
            DockPanel.SetDock(hint, Dock.Top);
            root.Children.Add(hint);

            var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(bar, Dock.Bottom);
            var task = new Button
            {
                Content = "Тооцооны даалгавар…", Padding = new Thickness(10, 4, 10, 4),
                ToolTip = "«MGL Лира даалгавар»-ын тэнхлэгийн зүсэлтэд зурсан арматураас (эсвэл LIRA-ийн As-аас) давхар бүрийн ажлын арматур — «Даалгавар» баганад.  " +
                          "Мөрийн «Ажлын арматур» хоосон бол тэр нь хэрэглэгдэнэ.",
            };
            task.Click += (s, e) => LoadTask();
            DockPanel.SetDock(task, Dock.Left);
            bar.Children.Add(task);
            // «Дээш гарах»-ыг сонгосон (Ctrl / Shift-ээр олон) мөрүүдэд нэг дор — аль давхруудад үйлчлэхийг хэрэглэгч сонгоно (2026-11-20).
            var spBox = new System.Windows.Controls.TextBox { Width = 110, Margin = new Thickness(14, 0, 6, 0), Padding = new Thickness(3, 2, 3, 2), VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Муфт: «булангийн / завсрын» савааны гарах урт дээд давхрын шалнаас (жишээ нь 2500 / 1250); давхцал: давхцлын урт.  Хоосон = сурсан / нормын утга руу буцаана." };
            var spBtn = new Button { Content = "«Дээш гарах»-ыг сонгосон мөрөнд", Padding = new Thickness(10, 4, 10, 4),
                ToolTip = "Хүснэгтэд сонгосон мөр (давхар) бүрд зүүн талын утгыг тавина.  Олон мөрийг Ctrl / Shift-ээр сонгоно." };
            spBtn.Click += (s, e) =>
            {
                foreach (ColumnRebarRowVm vm in _grid.SelectedItems.OfType<ColumnRebarRowVm>().ToList()) vm.Splice = spBox.Text;
                _grid.Items.Refresh();
                Preview();
            };
            DockPanel.SetDock(spBox, Dock.Left);
            bar.Children.Add(spBox);
            DockPanel.SetDock(spBtn, Dock.Left);
            bar.Children.Add(spBtn);
            var album = new Button { Content = "Албом", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0),
                ToolTip = "Г1.000-1Г албомын баганын дүрэм (хомут, завсрын арматур, холбоос, суурь …)." };
            album.Click += (s, e) => MglBb.Album.AlbumWindow.Show(new System.Windows.Interop.WindowInteropHelper(this).Handle, "багана хомут давхцал");
            DockPanel.SetDock(album, Dock.Left);
            bar.Children.Add(album);
            var buttons = MglBb.DimLines.DimLineWindow.Buttons("Үүсгэх", Go, 10);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            BbTheme.Buttons(buttons, "Үүсгэх");
            bar.Children.Add(buttons);
            root.Children.Add(bar);

            _grid = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, ItemsSource = _rows, HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, RowHeight = 24,
            };
            BbTheme.Grid(_grid);
            _grid.Columns.Add(new DataGridCheckBoxColumn { Header = "✓", Binding = new WBinding("On") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged } });
            Col("Марк", "Mark", true, 80);
            Col("Түвшин", "Level", true, 130);
            Col("Огтлол", "Size", true, 80);
            Col("Анхдагч", "Default", true, 80);
            Col("Cover", "Cover", true, 55);
            Col("Ажлын арматур", "Bars", false, 110);
            // Муфт: «булангийн / завсрын» савааны гарах урт дээд давхрын шалнаас; давхцал: давхцлын урт.
            Col("Дээш гарах: булан / завсар", "Splice", false, 170);
            Col("Давхрын арматур", "Task", false, 130);
            Col("Нэмсэн", "Extra", true, 70);
            _grid.Columns.Add(new DataGridComboBoxColumn
            {
                Header = "Хомутын хэлбэр", Width = new DataGridLength(220), ItemsSource = LayoutNames.Column.Select(x => x[1]).ToList(),
                SelectedItemBinding = new WBinding("Layout") { Mode = System.Windows.Data.BindingMode.TwoWay, UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged },
            });
            Col("Хомут Ø", "TieD", false, 65);
            Col("s", "S", false, 55);
            Col("s нягт", "SDense", false, 60);
            Col("Төлөв", "Status", true, 220);
            _preview = new RebarPreview { Margin = new Thickness(0, 8, 0, 0), Height = 260 };
            _preview.SectionClick += OnSectionClick;
            var pvPanel = new DockPanel();
            var pvBar = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            DockPanel.SetDock(pvBar, Dock.Top);
            Action<string, string, Action> pvBtn = (text, tip, act) =>
            {
                var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
                b.Click += (s, e) => act();
                pvBar.Children.Add(b);
            };
            pvBtn("Хуулах (Ctrl+C)", "Сонгосон савааг хуулна — дараа нь огтлол дээр тавих цэгээ дарна (олон удаа).  Esc — болих.", CopySel);
            pvBtn("Устгах (Del)", "Сонгосон НЭМСЭН савааг устгана (баруун товчоор ч болно).", DeleteSel);
            pvBtn("Энэ давхрын нэмсэнг арилгах", "Сонгосон мөрийн (давхрын) бүх нэмсэн савааг арилгана.", ClearExtras);
            pvBtn("Нэмсэнг сонгосон мөрүүдэд", "Энэ давхрын нэмсэн савааг хүснэгтэд сонгосон (Ctrl / Shift) ижил огтлолтой мөрүүдэд хуулна.", ExtrasToSelectedRows);
            pvPanel.Children.Add(pvBar);
            pvPanel.Children.Add(_preview);
            DockPanel.SetDock(pvPanel, Dock.Bottom);
            root.Children.Add(BbTheme.Card("Урьдчилсан зураг", pvPanel, Dock.Bottom, 0));
            PreviewKeyDown += OnPreviewKey;
            root.Children.Add(BbTheme.Card("Баганууд (давхар бүрээр)", _grid));
            Content = BbTheme.Frame(this, "Баганын арматур", "Систем сонгож, мөр бүрийн арматурыг шалгаад «Үүсгэх».", root);
            Height = Math.Min(960, SystemParameters.WorkArea.Height - 20);
            _grid.SelectionChanged += (s, e) => { _sel = null; _selExtra = -1; Preview(); };
            _grid.CellEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(Preview), System.Windows.Threading.DispatcherPriority.Background);
            _company.Checked += (s, e) => Preview();
            Loaded += (s, e) => { if (_rows.Count > 0) _grid.SelectedIndex = 0; Preview(); };
        }

        private readonly RebarPreview _preview;

        void Preview()
        {
            var r = _grid?.SelectedItem as ColumnRebarRowVm;
            if (_preview == null) return;
            if (r == null) { _preview.Clear("Мөр сонговол огтлол ба босоо зам энд харагдана."); return; }
            if (r.Item.Skip != null) { _preview.Clear(r.Mark + ": " + r.Item.Skip); return; }
            string hint = _clip != null ? "Хуулсан Ø" + (int)_clip[2] + ": тавих цэгээ дарна уу (олон удаа), Esc / баруун товч — болих."
                : _sel != null ? "Сонгосон Ø" + (int)_sel[2] + (_selExtra >= 0 ? " (нэмсэн)" : "") + ": Ctrl+C — хуулах" + (_selExtra >= 0 ? ", Del — устгах." : ".")
                : "Саваа дээр дарж сонгоод Ctrl+C — хуулж нэмэх.";
            _preview.GhostD = _clip != null ? (int)_clip[2] : 0;
            try
            {
                _preview.ShowColumn(r.Item.Input, BbColumnRebarGen.PresetFor(_book, r.Item, null), r.Mark + " " + r.Level,
                    _sel != null ? _sel[0] : double.NaN, _sel != null ? _sel[1] : double.NaN, hint);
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

        void RefreshAll() { _grid.Items.Refresh(); Preview(); }

        void OnSectionClick(double x, double y, System.Windows.Input.MouseButton btn)
        {
            ColumnRebarRowVm r = Cur;
            BbColumnRebar plan = _preview.ColumnPlan;
            if (r == null || plan == null) return;
            List<double[]> ex = ExtrasOf(r);
            int hit = _preview.HitBar(x, y);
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
                if (!BbColumnExtra.Snap(x, y, d, others, r.Item.Input.B, r.Item.Input.H, lim, BbRebarCode.MinClearInLayer(Math.Max(d, plan.D), false), out double sx, out double sy))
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
                n++;
            }
            _grid.Items.Refresh();
            MessageBox.Show(this, n > 0 ? n + " мөрөнд хуулав." : "Ижил огтлолтой өөр мөр сонгоогүй байна (Ctrl / Shift-ээр олныг сонгоно).", Title);
        }

        void OnPreviewKey(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox) return;
            bool ctrl = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
            if (e.Key == System.Windows.Input.Key.C && ctrl && _sel != null) { CopySel(); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Delete && _sel != null && _selExtra >= 0) { DeleteSel(); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Escape && (_clip != null || _sel != null)) { _clip = null; _sel = null; _selExtra = -1; Preview(); e.Handled = true; }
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
            _grid.Items.Refresh();
            Preview();
            MessageBox.Show(this, msg, Title);
        }

        void Col(string header, string path, bool ro, double w)
        {
            _grid.Columns.Add(new DataGridTextColumn
            {
                Header = header, IsReadOnly = ro, Width = new DataGridLength(w),
                Binding = new WBinding(path) { Mode = ro ? System.Windows.Data.BindingMode.OneWay : System.Windows.Data.BindingMode.TwoWay },
            });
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
            DialogResult = true;
        }
    }
}
