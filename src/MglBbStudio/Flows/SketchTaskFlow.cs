using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.BeamRebar;
using MglBb.Core;
using MglBb.Core.Sketch;
using MglBb.Infra;
using MglBb.RevitSide;
using WGrid = System.Windows.Controls.Grid;
using WLine = System.Windows.Shapes.Line;
using WColor = System.Windows.Media.Color;
using WTextBox = System.Windows.Controls.TextBox;
using WComboBox = System.Windows.Controls.ComboBox;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using Line = System.Windows.Shapes.Line;
using Grid = System.Windows.Controls.Grid;
using Level = Autodesk.Revit.DB.Level;
using Image = System.Windows.Controls.Image;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace MglBb.Flows
{
    /// <summary>
    /// «Гар даалгавар»: хэвлэсэн / PDF дээр гараар (өнгөт үзгээр) зурсан баганын арматурын даалгаврыг LIRA-гүйгээр уншина (хэрэглэгч 2026-11-26).
    /// Хуудас бүр = нэг тэнхлэгийн өргөлт: хоёр тэнхлэг, хоёр түвшинд дарж тааруулна, өнгө бүрт арматурыг бичнэ (домгийг нэг удаа — дараагийн хуудсанд
    /// ижил өнгө автоматаар).  Үр дүн төслийн файлд хадгалагдаж «Багана дугаарлах», баганын дэвтэрт ашиглагдана.
    /// </summary>
    internal static class SketchTaskFlow
    {
        public const string Title = "MGL ББ — Гар даалгавар унших";

        public static string StorePath(Document doc) { return System.IO.Path.Combine(Paths.Root, "sketch", BbRebarBook.SafeName(doc.Title) + ".json"); }

        public static Result Run(UIDocument uidoc)
        {
            var w = new SketchTaskWindow(uidoc);
            try { new System.Windows.Interop.WindowInteropHelper(w).Owner = uidoc.Application.MainWindowHandle; } catch { }
            w.ShowDialog();
            if (w.RebarAfter) return Rebar(uidoc, w.Store, w.ChosenIds);
            if (w.NumberAfter) return ColumnNumber(uidoc, w.Store);
            return Result.Succeeded;
        }

        /// <summary>
        /// «Арматурчлах» (хэрэглэгч 2026-11-26 «гар даалгавраас шууд баганын арматурчлалын даалгавар өгмөөр»): уншсан арматурыг баганын дэвтэрт
        /// (давхар бүрийн «Энэ давхарт») ДАРЖ бичээд «Баганын арматур» цонхыг уншсан багануудаар нээнэ — тэнд шалгаад «Үүсгэх».  Ижил марктай баганын
        /// арматур зөрвөл эсвэл маркгүй бол эхлээд дугаарлахыг санал болгоно (дэвтэр маркаар хадгалдаг).
        /// </summary>
        /// <param name="chosen">Хэрэглэгчийн чагталсан баганын элементүүд (хоосон / null = бүх уншсан).</param>
        public static Result Rebar(UIDocument uidoc, BbSketchStore all, ICollection<long> chosen)
        {
            Document doc = uidoc.Document;
            // Дугаарлалт бүх уншсанаар (барилга даяар нэг марк), дэвтэр ба арматур — зөвхөн сонгосноор.
            var store = new BbSketchStore();
            foreach (var kv in all.Bars)
                if (chosen == null || chosen.Count == 0 || chosen.Contains(kv.Key)) { store.Bars[kv.Key] = kv.Value; if (all.Where.TryGetValue(kv.Key, out string w)) store.Where[kv.Key] = w; }
            foreach (var kv in all.Starters)
                if (chosen == null || chosen.Count == 0 || chosen.Contains(kv.Key)) store.Starters[kv.Key] = kv.Value;
            if (store.Bars.Count == 0) { TaskDialog.Show(Title, "Уншсан арматур алга — эхлээд хуудсаа уншина уу."); return Result.Cancelled; }
            // Сонгоогүй ч уншсан ижил марктай багана өөр арматуртай бол мөн (дэвтэр маркаар — хожим тэр баганыг арматурчлахад буруу утга авна).
            int clash = MarkClashes(doc, all, out string example, store.Bars.Keys);
            if (clash > 0)
            {
                var td = new TaskDialog(Title)
                {
                    MainInstruction = "Баганын маркийг эхлээд шинэчлэх үү?",
                    MainContent = clash + " давхарт ижил марктай баганууд даалгавраар өөр арматуртай эсвэл маркгүй (" + example + ").  Арматурын дэвтэр маркаар хадгалдаг тул " +
                                  "ялгаатай баганууд өөр марктай байх ёстой.",
                };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Дугаарлаад арматурчлах", "Уншсан арматураар «Багана дугаарлах» — жагсаалтыг харуулаад баталгаажуулна.");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Маркийг хэвээр үлдээх", "Ижил марк, давхарт эхний уншсан арматур л бичигдэнэ.");
                td.CommonButtons = TaskDialogCommonButtons.Cancel;
                TaskDialogResult r = td.Show();
                if (r == TaskDialogResult.CommandLink1) { if (ColumnNumber(uidoc, all) != Result.Succeeded) return Result.Cancelled; }
                else if (r != TaskDialogResult.CommandLink2) return Result.Cancelled;
            }
            string msg = FillBook(doc, store, true, out bool notable);
            if (notable) TaskDialog.Show(Title, msg);
            var cols = store.Bars.Keys.Select(id => doc.GetElement(new ElementId(id)) as FamilyInstance).Where(f => f != null && f.IsValidObject).ToList();
            return ColumnRebarFlow.Run(uidoc, cols);
        }

        /// <summary>Ижил (марк, давхар)-т өөр арматур эсвэл маркгүй уншсан элементийн тоо.</summary>
        /// <param name="mine">Сонгосон элементүүд: зөрүүний аль нэг тал нь эдгээрийн маркт байвал л тоолно.</param>
        static int MarkClashes(Document doc, BbSketchStore store, out string example, ICollection<long> mine)
        {
            example = "";
            var byKey = new Dictionary<string, List<KeyValuePair<long, string>>>(StringComparer.Ordinal);
            int n = 0;
            var mineMarks = new HashSet<string>(StringComparer.Ordinal);
            foreach (long id in mine) { var f = doc.GetElement(new ElementId(id)) as FamilyInstance; if (f != null) mineMarks.Add(BbGeom.Mark(f)); }
            foreach (var kv in store.Bars)
            {
                var fi = doc.GetElement(new ElementId(kv.Key)) as FamilyInstance;
                if (fi == null) continue;
                string mark = BbGeom.Mark(fi), lv = (doc.GetElement(fi.LevelId) as Level)?.Name ?? "";
                if (mark.Length == 0) { if (mine.Contains(kv.Key)) { n++; if (example.Length == 0) example = "#" + kv.Key + " маркгүй"; } continue; }
                if (!mineMarks.Contains(mark)) continue;
                string key = mark + "|" + lv;
                if (!byKey.TryGetValue(key, out var l)) byKey[key] = l = new List<KeyValuePair<long, string>>();
                l.Add(new KeyValuePair<long, string>(kv.Key, kv.Value));
            }
            foreach (var g in byKey)
            {
                var vals = g.Value.Select(q => q.Value).Distinct().ToList();
                if (vals.Count < 2) continue;
                n++;
                if (example.Length == 0) example = g.Key.Replace("|", " ") + ": " + string.Join(" / ", vals.Take(3));
            }
            return n;
        }

        static Result ColumnNumber(UIDocument uidoc, BbSketchStore store)
        {
            BbColumnNumbering.Plan plan = BbColumnNumbering.Build(uidoc.Document, "Б-", BbColumnNumbering.Source.Sketch, null, 1, true, store.Bars, store.Starters);
            return ColumnNumberFlow.Confirm(uidoc, plan, BbColumnNumbering.Source.Sketch);
        }

        /// <summary>Баганын дэвтэрт (марк → давхар → «nb×nhØd»): уншсан арматурыг хоосон нүдэнд л.  Нэмэлттэй («16Ø25+16Ø12») бол үндсэнийг, нэмэлтийг тайлбарт.</summary>
        public static string FillBook(Document doc, BbSketchStore store) { return FillBook(doc, store, false, out _); }

        /// <param name="overwrite">«Арматурчлах»: тэр марк, давхрын «Энэ давхарт»-ыг уншсанаар солино (энэ ажиллуулалтад эхэлж бичсэнийг л — ижил марк, давхарт
        /// өөр утга ирвэл эхнийх үлдэж тэмдэглэнэ).</param>
        /// <param name="notable">Хэрэглэгчид харуулах зүйл (хэлбэрт багтаагүй, нэмэлт арматур, маркгүй, зөрүү) байгаа эсэх.</param>
        public static string FillBook(Document doc, BbSketchStore store, bool overwrite, out bool notable)
        {
            string path = TaskDrawFlow.BookPath(doc);
            BbRebarBook book;
            try { book = BbRebarBook.Load(path); } catch { book = new BbRebarBook(); }
            int put = 0, kept = 0, noMark = 0, bad = 0, clash = 0;
            var extra = new List<string>();
            var badList = new List<string>();
            var written = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in store.Bars)
            {
                var fi = doc.GetElement(new ElementId(kv.Key)) as FamilyInstance;
                if (fi == null) continue;
                string mark = BbGeom.Mark(fi);
                if (mark.Length == 0) { noMark++; continue; }
                string lv = (doc.GetElement(fi.LevelId) as Level)?.Name ?? "";
                string[] parts = kv.Value.Split('+');
                // BbBarSpecs нь дамнурууных (≤ 20 ширхэг) — баганын 44Ø28-ыг энд задлана.
                string[] nd = parts[0].Split('Ø');
                BbBarSpec main = nd.Length == 2 && int.TryParse(nd[0], out int n0) && int.TryParse(nd[1], out int d0) ? new BbBarSpec(n0, d0) : new BbBarSpec(0, 0);
                if (!main.Any) { bad++; badList.Add(mark + " " + lv + " «" + kv.Value + "»"); continue; }
                BbColumnNumbering.Section(fi, out double b, out double h);
                string cell = BbLiraTask.ColumnBars(main, b, h > 0 ? h : b);
                if (cell.Length == 0) { bad++; badList.Add(mark + " " + lv + " " + main + " " + Math.Round(b) + "×" + Math.Round(h)); continue; }
                BbColumnRow row = book.Col(mark);
                string key = mark + "|" + lv;
                if (written.TryGetValue(key, out string was)) { if (was != cell) clash++; continue; }
                if (!overwrite && row.ByLevel.ContainsKey(lv)) { kept++; continue; }
                row.ByLevel[lv] = cell;
                written[key] = cell;
                put++;
                if (parts.Length > 1) extra.Add(mark + " " + lv + ": +" + string.Join("+", parts.Skip(1)));
            }
            // Суурийн гаргалгаа (суурийн планаас) — маркаар.
            int st = 0;
            var stWritten = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in store.Starters)
            {
                var fi = doc.GetElement(new ElementId(kv.Key)) as FamilyInstance;
                if (fi == null) continue;
                string mark = BbGeom.Mark(fi);
                if (mark.Length == 0) { noMark++; continue; }
                if (stWritten.TryGetValue(mark, out string was)) { if (was != kv.Value) clash++; continue; }
                BbColumnRow row = book.Col(mark);
                if (!overwrite && row.Starter.Length > 0) { kept++; continue; }
                row.Starter = kv.Value; stWritten[mark] = kv.Value; st++;
            }
            book.Save(path);
            notable = bad > 0 || noMark > 0 || clash > 0 || extra.Count > 0;
            if (st > 0) extra.Insert(0, "гаргалгаа " + st + " маркт");
            return "Дэвтэрт бичсэн " + put + " нүд" + (kept > 0 ? ", аль хэдийн бичсэн " + kept + " (хөндөөгүй)" : "") + (noMark > 0 ? ", маркгүй " + noMark + " (эхлээд «Дугаарлах»)" : "") +
                   (clash > 0 ? ", ижил марк, давхарт өөр арматур " + clash + " (эхнийх нь бичигдсэн)" : "") +
                   (bad > 0 ? ", хэлбэрт багтаагүй " + bad + " (" + string.Join("; ", badList.Take(6)) + (badList.Count > 6 ? " …" : "") + ")" : "") + "." + (extra.Count > 0 ? Environment.NewLine + "Нэмэлт арматур (дэвтэрт үндсэн нь л, нэмэлтийг баганын цонхонд нэмнэ): " +
                   string.Join("; ", extra.Distinct().Take(12)) + (extra.Distinct().Count() > 12 ? " …" : "") : "");
        }
    }

    /// <summary>«Заавар»: даалгаврыг хэрхэн зурвал алдаагүй уншигдах — суулгацад шингэсэн HTML-ийг түр файлд бичиж хөтчөөр нээнэ.</summary>
    internal static class SketchGuide
    {
        public static void Open()
        {
            try
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MGL-BB-gar-daalgavar-zaavar.html");
                using (Stream s = typeof(SketchGuide).Assembly.GetManifestResourceStream("MglBb.sketch-guide.html"))
                using (var fs = File.Create(path)) s.CopyTo(fs);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show("Заавар нээгдсэнгүй: " + ex.Message, SketchTaskFlow.Title); }
        }
    }

    /// <summary>Гар даалгаврын цонх: зүүн талд хуудасны зураг (Ctrl+дугуй — томруулах), баруун талд алхмууд.</summary>
    internal sealed class SketchTaskWindow : Window
    {
        readonly UIDocument _uidoc;
        readonly Document _doc;
        public readonly BbSketchStore Store;
        public bool NumberAfter, RebarAfter;
        readonly string _storePath;
        readonly List<string> _gridNames, _levelNames;

        string _file = "";
        int _page = 1;
        BbRaster _raster;
        BitmapSource _image;
        BbSketchPage _cur;
        List<BbPen> _autoPens = new List<BbPen>();
        BbSketchRevit.PageResult _result;

        // UI
        readonly Image _img = new Image { Stretch = Stretch.Fill };
        readonly Canvas _overlay = new Canvas { IsHitTestVisible = false };
        readonly Canvas _stage = new Canvas();
        readonly ScaleTransform _zoom = new ScaleTransform(1, 1);
        readonly ScrollViewer _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Brushes.Gainsboro };
        readonly TextBlock _fileLabel = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray };
        readonly TextBlock _pageLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        readonly WComboBox _axis = new WComboBox();
        readonly WComboBox _g1 = new WComboBox(), _g2 = new WComboBox(), _l1 = new WComboBox(), _l2 = new WComboBox();
        readonly TextBlock _v1 = new TextBlock(), _v2 = new TextBlock(), _v3 = new TextBlock(), _v4 = new TextBlock();
        readonly StackPanel _pensPanel = new StackPanel();
        readonly TextBlock _hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkBlue, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 6) };
        readonly WTextBox _report = new WTextBox { IsReadOnly = true, Height = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas, Segoe UI"), FontSize = 11 };
        readonly Button _applySug = new Button { Visibility = System.Windows.Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(8, 3, 8, 3), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Left };
        readonly TextBlock _total = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };

        enum Pick { None, G1, G2, L1, L2, Pen, Area1, Area2 }
        Pick _pick = Pick.None;
        Point _areaA;

        public SketchTaskWindow(UIDocument uidoc)
        {
            _uidoc = uidoc; _doc = uidoc.Document;
            _storePath = SketchTaskFlow.StorePath(_doc);
            Store = BbSketchStore.Load(_storePath);
            _gridNames = BbSketchRevit.Grids(_doc).Select(g => g.Name).OrderBy(n => n, Comparer<string>.Create(SheetKeys.NaturalCompare)).ToList();
            _levelNames = BbSketchRevit.Levels(_doc).Select(l => l.Name).ToList();
            Title = SketchTaskFlow.Title;
            Width = 1380; Height = 900; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Build();
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Escape || _pick == Pick.None) return;
                _pick = Pick.None; _rePick = null; _stage.Cursor = null; SetHint("Болив."); e.Handled = true;
            };
            string last = Store.Pages.LastOrDefault()?.File;
            if (!string.IsNullOrEmpty(last) && File.Exists(last)) { _file = last; LoadPage(Store.Pages.Last().Page); }
            else SetHint("1) «PDF / зураг нээх» — баганын даалгаврын файлаа сонгоно.");
        }

        /// <summary>Туршилт (gate sketchui): файл, хуудсыг нээж (хадгалсан тааруулгаар) уншина.</summary>
        internal void Test(string file, int page, bool read)
        {
            _file = file;
            LoadPage(page);
            if (read) Read();
        }

        /// <summary>Туршилт: зураг дээр өнгө сонгосонтой ижил (x, y пиксел) + арматур бичих.</summary>
        internal void TestPick(int x, int y, string text)
        {
            StartPick(Pick.Pen);
            BbPen pen = BbSketch.PenAt(_raster, x, y);
            if (pen == null) return;
            BbPen t = _cur.Pens.FirstOrDefault(q => Same(q, pen));
            if (t == null) { t = pen; _cur.Pens.Add(pen); }
            t.Text = text;
            _pick = Pick.None;
            ShowPens(t);
        }

        /// <summary>Туршилт: axis, G1, x1, G2, x2, L1, y1, L2, y2.</summary>
        internal void TestCal(string[] a)
        {
            // a[0] = «plan» — суурийн план (тэнхлэггүй).
            if (a[0] == "plan") { _cur.Kind = "plan"; ApplyKind(); a[0] = ""; }
            _axis.SelectedItem = a[0];
            _cur.Axis = a[0];
            _g1.SelectedItem = _cur.G1 = a[1]; _cur.X1 = double.Parse(a[2], CultureInfo.InvariantCulture);
            _g2.SelectedItem = _cur.G2 = a[3]; _cur.X2 = double.Parse(a[4], CultureInfo.InvariantCulture);
            _l1.SelectedItem = _cur.L1 = a[5]; _cur.Y1 = double.Parse(a[6], CultureInfo.InvariantCulture);
            _l2.SelectedItem = _cur.L2 = a[7]; _cur.Y2 = double.Parse(a[8], CultureInfo.InvariantCulture);
            ShowCalibration();
        }

        internal void TestRead() { Read(); }

        /// <summary>Туршилт: «Саналыг хэрэглэх» товчийг дарсантай ижил.</summary>
        internal string TestApply()
        {
            string label = _applySug.Visibility == System.Windows.Visibility.Visible ? _applySug.Content as string : "(товч алга)";
            _applySug.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return label;
        }

        internal string TestState()
        {
            return "page " + _page + " calibrated " + (_cur?.Calibrated ?? false) + " pens " + (_cur?.Pens.Count ?? 0) + " (" + string.Join(", ", (_cur?.Pens ?? new List<BbPen>()).Select(p => p.ToString())) + ")" +
                   Environment.NewLine + "hint: " + _hint.Text + Environment.NewLine + _report.Text + Environment.NewLine + _total.Text;
        }

        void Build()
        {
            var root = new WGrid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });
            _stage.Children.Add(_img);
            _stage.Children.Add(_overlay);
            _stage.LayoutTransform = _zoom;
            _stage.MouseLeftButtonDown += StageClick;
            _scroll.Content = _stage;
            _scroll.PreviewMouseWheel += (s, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                double f = e.Delta > 0 ? 1.2 : 1 / 1.2;
                _zoom.ScaleX = _zoom.ScaleY = Math.Max(0.1, Math.Min(6, _zoom.ScaleX * f));
                e.Handled = true;
            };
            root.Children.Add(_scroll);

            var side = new StackPanel { Margin = new Thickness(10) };
            var sideScroll = new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            WGrid.SetColumn(sideScroll, 1);
            root.Children.Add(sideScroll);

            side.Children.Add(Head("1. Файл, хуудас"));
            var rowF = new StackPanel { Orientation = Orientation.Horizontal };
            rowF.Children.Add(Btn("PDF / зураг нээх…", OpenFile));
            rowF.Children.Add(Btn("Заавар", (s, e) => SketchGuide.Open()));
            side.Children.Add(rowF);
            side.Children.Add(_fileLabel);
            var rowP = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            rowP.Children.Add(Btn("◀", (s, e) => { if (_page > 1) LoadPage(_page - 1); }));
            rowP.Children.Add(_pageLabel);
            rowP.Children.Add(Btn("▶", (s, e) => LoadPage(_page + 1)));
            rowP.Children.Add(Btn("Багтаах", (s, e) => Fit()));
            side.Children.Add(rowP);

            side.Children.Add(Head("2. Хуудасны төрөл ба тэнхлэг"));
            _kind.Items.Add("Баганын тэнхлэгийн өргөлт");
            _kind.Items.Add("Суурийн план — баганын гаргалгаа (дугуйлсан)");
            _kind.SelectedIndex = 0;
            _kind.SelectionChanged += (s, e) => { if (_cur != null) _cur.Kind = _kind.SelectedIndex == 1 ? "plan" : "elev"; ApplyKind(); };
            side.Children.Add(_kind);
            foreach (string g in _gridNames) _axis.Items.Add(g);
            // Тааруулах тэнхлэгийн жагсаалтад зөвхөн хуудасны тэнхлэгтэй огтлолцох (зураг дээр босоо харагдах) тэнхлэгүүд — хуудасны тэнхлэгийг өөрийг нь
            // андуурч сонгодог байсан (хэрэглэгч 2026-11-26: BY2 / X3').
            _axis.SelectionChanged += (s, e) => CrossGrids(_axis.SelectedItem as string);
            side.Children.Add(_axis);

            side.Children.Add(Head("3. Тааруулах — зурагт харагдах (доор дугуйтай) хоёр босоо тэнхлэг, хоёр түвшин: нэрийг сонгоод «Заах», зураг дээр тэр шугам дээр дарна"));
            side.Children.Add(CalRow("Тэнхлэг 1", _g1, _gridNames, _v1, Pick.G1));
            side.Children.Add(CalRow("Тэнхлэг 2", _g2, _gridNames, _v2, Pick.G2));
            side.Children.Add(CalRow("Түвшин 1", _l1, _levelNames, _v3, Pick.L1));
            side.Children.Add(CalRow("Түвшин 2", _l2, _levelNames, _v4, Pick.L2));
            side.Children.Add(_hint);
            // Буруу тааруулгад санал болгосон тэнхлэгийн хосыг нэг товчоор (хэрэглэгч 2026-11-26: BX0/Bx4-ийг дахин сонгосон) — дарсан цэгүүд хэвээр, нэр л солигдоно.
            _applySug.Click += (s, e) =>
            {
                if (_result == null || _result.SuggestG1.Length == 0) return;
                _g1.SelectedItem = _result.SuggestG1; _g2.SelectedItem = _result.SuggestG2;
                _cur.G1 = _result.SuggestG1; _cur.G2 = _result.SuggestG2;
                ShowCalibration();
                Read();
            };
            side.Children.Add(_applySug);

            side.Children.Add(Head("4. Өнгө → арматур: «＋ Өнгө сонгох» дараад зураг дээрх өнгөн дээр (домгийн үсэг эсвэл шугам) дарна, ард нь арматурыг бичээд Enter"));
            side.Children.Add(_pensPanel);
            var rowA = new StackPanel { Orientation = Orientation.Horizontal };
            rowA.Children.Add(Btn("＋ Өнгө сонгох", (s, e) => StartPick(Pick.Pen)));
            rowA.Children.Add(Btn("Зургийн муж", (s, e) => StartPick(Pick.Area1)));
            side.Children.Add(rowA);

            side.Children.Add(Head("5. Унших"));
            var rowR = new StackPanel { Orientation = Orientation.Horizontal };
            rowR.Children.Add(Btn("Унших", (s, e) => Read()));
            rowR.Children.Add(Btn("Хадгалаад дараагийн хуудас", (s, e) => { if (Read()) LoadPage(_page + 1); }));
            side.Children.Add(rowR);
            side.Children.Add(_report);
            side.Children.Add(_total);

            side.Children.Add(Head("6. Арматурчлах баганууд — нэг эсвэл хэдийг чагтална (Revit-д сонгосон багана өөрөө чагтлагдана)"));
            var rowC = new StackPanel { Orientation = Orientation.Horizontal };
            rowC.Children.Add(Btn("Бүгд", (s, e) => { foreach (var c in Store.Columns()) _chosen.Add(c.Key); ShowColumns(); }));
            rowC.Children.Add(Btn("Алийг ч", (s, e) => { _chosen.Clear(); ShowColumns(); }));
            side.Children.Add(rowC);
            side.Children.Add(new ScrollViewer { Content = _colsPanel, MaxHeight = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            side.Children.Add(Head("7. Дуусгах"));
            var rowE = new StackPanel { Orientation = Orientation.Horizontal };
            var go = Btn("Арматурчлах…", (s, e) =>
            {
                SaveStore();
                ChosenIds = Store.Columns().Where(c => _chosen.Contains(c.Key)).SelectMany(c => c.Value).ToList();
                if (ChosenIds.Count == 0) { SetHint("6) Арматурчлах баганаа чагтална уу."); return; }
                RebarAfter = true; Close();
            });
            go.FontWeight = FontWeights.SemiBold;
            go.ToolTip = "Уншсан арматурыг баганын дэвтэрт бичээд «Баганын арматур» цонхыг эдгээр баганаар нээнэ — шалгаад «Үүсгэх».  Марк зөрвөл эхлээд дугаарлахыг санал болгоно.";
            rowE.Children.Add(go);
            rowE.Children.Add(Btn("Багана дугаарлах…", (s, e) => { SaveStore(); NumberAfter = true; Close(); }));
            rowE.Children.Add(Btn("Дэвтэрт бичих", (s, e) => { SaveStore(); MessageBox.Show(this, SketchTaskFlow.FillBook(_doc, Store), SketchTaskFlow.Title); }));
            rowE.Children.Add(Btn("Хаах", (s, e) => { SaveStore(); Close(); }));
            side.Children.Add(rowE);
            Content = root;
            UpdateTotal();
        }

        static TextBlock Head(string t) { return new TextBlock { Text = t, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4), TextWrapping = TextWrapping.Wrap }; }
        static Button Btn(string t, RoutedEventHandler h) { var b = new Button { Content = t, Margin = new Thickness(0, 2, 6, 2), Padding = new Thickness(8, 3, 8, 3) }; b.Click += h; return b; }

        UIElement CalRow(string label, WComboBox cb, List<string> items, TextBlock val, Pick p)
        {
            var g = new WGrid { Margin = new Thickness(0, 2, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
            _calLabels.Add(l);
            foreach (string s in items) cb.Items.Add(s);
            WGrid.SetColumn(cb, 1);
            var b = Btn("Заах", (s, e) => StartPick(p)); WGrid.SetColumn(b, 2);
            val.VerticalAlignment = VerticalAlignment.Center; val.Foreground = Brushes.DimGray; WGrid.SetColumn(val, 3);
            g.Children.Add(l); g.Children.Add(cb); g.Children.Add(b); g.Children.Add(val);
            return g;
        }

        void SetHint(string t) { _hint.Text = t; }

        readonly WComboBox _kind = new WComboBox { Margin = new Thickness(0, 0, 0, 4) };
        readonly List<TextBlock> _calLabels = new List<TextBlock>();
        string _shownKind = "elev";
        BbSketchRevit.PlanResult _plan;

        /// <summary>Хуудасны төрлөөр тааруулгын мөрүүд: өргөлт — 2 тэнхлэг + 2 түвшин; план — зураг дээр босоо 2 тэнхлэг + хэвтээ 2 тэнхлэг.</summary>
        void ApplyKind()
        {
            bool plan = _cur != null && _cur.IsPlan;
            _kind.SelectedIndex = plan ? 1 : 0;
            _axis.IsEnabled = !plan;
            if (_calLabels.Count == 4)
            {
                _calLabels[0].Text = plan ? "Босоо тэнхлэг 1" : "Тэнхлэг 1";
                _calLabels[1].Text = plan ? "Босоо тэнхлэг 2" : "Тэнхлэг 2";
                _calLabels[2].Text = plan ? "Хэвтээ тэнхлэг 1" : "Түвшин 1";
                _calLabels[3].Text = plan ? "Хэвтээ тэнхлэг 2" : "Түвшин 2";
            }
            string k = plan ? "plan" : "elev";
            if (k == _shownKind) return;
            _shownKind = k;
            foreach (WComboBox cb in new[] { _l1, _l2 })
            {
                cb.Items.Clear();
                foreach (string n in plan ? _gridNames : _levelNames) cb.Items.Add(n);
            }
            if (plan) foreach (WComboBox cb in new[] { _g1, _g2 }) { cb.Items.Clear(); foreach (string n in _gridNames) cb.Items.Add(n); }
            else CrossGrids(_axis.SelectedItem as string);
        }

        void CrossGrids(string axis)
        {
            if (_cur != null && _cur.IsPlan) return;   // планд бүх тэнхлэг (ApplyKind)
            List<BbSketchRevit.GridLine> all = BbSketchRevit.Grids(_doc);
            BbSketchRevit.GridLine ax = all.FirstOrDefault(g => g.Name == axis);
            List<string> names = ax == null ? _gridNames
                : _gridNames.Where(n => { var g = all.FirstOrDefault(q => q.Name == n); return g != null && Math.Abs(g.D.X * ax.D.Y - g.D.Y * ax.D.X) > 0.5; }).ToList();
            foreach (WComboBox cb in new[] { _g1, _g2 })
            {
                object keep = cb.SelectedItem;
                cb.Items.Clear();
                foreach (string n in names) cb.Items.Add(n);
                if (keep is string k && names.Contains(k)) cb.SelectedItem = k;
            }
        }

        void StartPick(Pick p)
        {
            if (_raster == null) { SetHint("Эхлээд файл нээнэ үү."); return; }
            _pick = p;
            _stage.Cursor = Cursors.Cross;
            switch (p)
            {
                case Pick.G1: case Pick.G2: SetHint("Зураг дээр «" + ((p == Pick.G1 ? _g1 : _g2).SelectedItem ?? "сонгосон тэнхлэг") + "» тэнхлэгийн босоо шугам (дугуйн төв) дээр дарна."); break;
                case Pick.L1: case Pick.L2: SetHint("Зураг дээр «" + ((p == Pick.L1 ? _l1 : _l2).SelectedItem ?? "сонгосон түвшин") + "» түвшний хэвтээ шугам дээр дарна."); break;
                case Pick.Pen: SetHint(_rePick != null ? "Энэ мөрийн шинэ өнгө: зураг дээрх өнгөн дээр дарна (Esc — болих)." : "Зураг дээрх өнгөн дээр дарна — домгийн үсэг («24Ø28») эсвэл тэр өнгийн шугам (Esc — болих)."); break;
                case Pick.Area1: SetHint("Зураасыг хайх мужийн зүүн дээд булан дээр дарна (домог, гарчгийг хасна)."); break;
            }
        }

        void StageClick(object sender, MouseButtonEventArgs e)
        {
            if (_pick == Pick.None || _raster == null || _cur == null) return;
            Point p = e.GetPosition(_img);
            int x = (int)Math.Round(p.X), y = (int)Math.Round(p.Y);
            switch (_pick)
            {
                case Pick.G1: _cur.X1 = p.X; _cur.G1 = _g1.SelectedItem as string ?? ""; break;
                case Pick.G2: _cur.X2 = p.X; _cur.G2 = _g2.SelectedItem as string ?? ""; break;
                case Pick.L1: _cur.Y1 = p.Y; _cur.L1 = _l1.SelectedItem as string ?? ""; break;
                case Pick.L2: _cur.Y2 = p.Y; _cur.L2 = _l2.SelectedItem as string ?? ""; break;
                case Pick.Pen:
                    {
                        BbPen pen = BbSketch.PenAt(_raster, x, y);
                        if (pen == null) { SetHint("Тэнд өнгө алга (хар, саарал, цагаан) — өнгөт үсэг эсвэл шугамын яг дээр дарна уу."); return; }
                        BbPen target;
                        if (_rePick != null) { target = _rePick; target.H = pen.H; target.S = pen.S; target.V = pen.V; _rePick = null; }
                        else
                        {
                            target = _cur.Pens.FirstOrDefault(q => Same(q, pen));
                            if (target == null) { target = pen; _cur.Pens.Add(pen); }
                        }
                        _pick = Pick.None;
                        _stage.Cursor = null;
                        ShowPens(target);
                        SetHint(target.Text.Length > 0 ? "Энэ өнгө аль хэдийн «" + target.Text + "» — засах бол бичнэ." : "Өнгө сонгогдлоо — ард нь арматурыг бичээд Enter (дараагийн өнгө сонгоно).");
                        DrawOverlay();
                        return;
                    }
                case Pick.Area1: _areaA = p; _pick = Pick.Area2; SetHint("Одоо мужийн баруун доод булан дээр дарна."); return;
                case Pick.Area2:
                    _cur.Area = new[] { (int)Math.Min(_areaA.X, p.X), (int)Math.Min(_areaA.Y, p.Y), (int)Math.Max(_areaA.X, p.X), (int)Math.Max(_areaA.Y, p.Y) };
                    break;
            }
            _pick = Pick.None;
            _stage.Cursor = null;
            SetHint(_cur.Calibrated ? "Тааруулсан.  Өнгө бүрт арматурыг бичээд «Унших»." : "Үлдсэн тэнхлэг / түвшнийг заана.");
            ShowCalibration();
            DrawOverlay();
        }

        BbPen _rePick;
        string _autoFixed = "";

        static bool Same(BbPen a, BbPen b) { double dh = Math.Abs(a.H - b.H); if (dh > 180) dh = 360 - dh; return dh <= 12 && Math.Abs(a.V - b.V) <= 0.25; }

        void OpenFile(object s, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Баганын арматурын даалгавар (PDF, зураг)", Filter = "Даалгавар (*.pdf;*.png;*.jpg)|*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|Бүх файл|*.*" };
            if (dlg.ShowDialog(this) != true) return;
            _file = dlg.FileName;
            LoadPage(1);
        }

        void LoadPage(int page)
        {
            if (string.IsNullOrEmpty(_file)) return;
            if (_cur != null) Store.Put(_cur);
            BbRaster r; BitmapSource img;
            try
            {
                Cursor = Cursors.Wait;
                r = BbSketchRevit.Render(_doc, _file, page, 200, out img);
            }
            catch (Exception ex)
            {
                Cursor = null;
                SetHint(page > 1 ? "Хуудас " + page + " алга (файлын төгсгөл)." : "Файлыг уншиж чадсангүй: " + ex.Message);
                return;
            }
            finally { Cursor = null; }
            BbSketchPage prev = _cur;
            _page = page; _raster = r; _image = img; _result = null;
            _img.Source = img; _img.Width = img.PixelWidth; _img.Height = img.PixelHeight;
            _stage.Width = img.PixelWidth; _stage.Height = img.PixelHeight;
            _fileLabel.Text = System.IO.Path.GetFileName(_file);
            _pageLabel.Text = "хуудас " + page;
            _autoPens = BbSketch.Pens(r);
            _cur = Store.Page(_file, page);
            if (_cur == null)
            {
                // Шинэ хуудас: өмнөх хуудасны тааруулах нэрс, өнгө → арматурыг (ижил өнгөөр) авна — домгийг дахин бичих хэрэггүй.
                _cur = new BbSketchPage { File = _file, Page = page };
                BbSketchPage like = prev ?? Store.Pages.LastOrDefault(q => q.File.Equals(_file, StringComparison.OrdinalIgnoreCase));
                if (like != null) { _cur.G1 = like.G1; _cur.G2 = like.G2; _cur.L1 = like.L1; _cur.L2 = like.L2; }
                // Өнгийг хэрэглэгч зургаас сонгоно (хэрэглэгч 2026-11-26: «өнгийг зургаас сонгож … ард нь арматур бичдэг»); өмнөх хуудсанд сонгосон өнгө
                // энэ хуудсанд байвал арматуртай нь хамт автоматаар нэмнэ.
            }
            // Бусад хуудсанд сонгосон өнгө энэ хуудсанд байгаа ч энд сонгоогүй бол нэмнэ — хадгалсан хуудсанд ч (хэрэглэгч 2026-11-26 GATEWAY B BY3, BY5: ногоон
            // 20Ø25-ыг сонгоогүйгээс 9–11-р давхар хоосон).  Ижил арматур энд өөр өнгөөр бичигдсэн бөгөөд тэр өнгө хуудсанд байвал нэмэхгүй.
            foreach (BbPen k in Store.Pages.Where(q => q.Key != _cur.Key).SelectMany(q => q.Pens).Where(q => BbSketch.ParseBars(q.Text).Length > 0).Reverse().ToList())
            {
                if (_cur.Pens.Any(q => Same(q, k))) continue;
                if (!_autoPens.Any(ap => Same(ap, k))) continue;
                string bars = BbSketch.ParseBars(k.Text);
                if (_cur.Pens.Any(q => BbSketch.ParseBars(q.Text) == bars && _autoPens.Any(ap => Same(ap, q)))) continue;
                _cur.Pens.Add(new BbPen { H = k.H, S = k.S, V = k.V, Text = k.Text });
            }
            Fit();
            ShowCalibration();
            ShowPens();
            DrawOverlay();
            _report.Text = "";
            _applySug.Visibility = System.Windows.Visibility.Collapsed;
            SetHint(_cur.Calibrated ? "Тааруулга хадгалагдсан — «Унших»." : "2) Тэнхлэгийг сонгоно.  3) Хоёр тэнхлэг, хоёр түвшинг зааж тааруулна.");
        }

        void Fit()
        {
            if (_image == null) return;
            double w = Math.Max(200, _scroll.ActualWidth > 0 ? _scroll.ActualWidth - 20 : 950), h = Math.Max(200, _scroll.ActualHeight > 0 ? _scroll.ActualHeight - 20 : 820);
            double f = Math.Min(w / _image.PixelWidth, h / _image.PixelHeight);
            _zoom.ScaleX = _zoom.ScaleY = f;
        }

        void ShowCalibration()
        {
            if (_cur == null) return;
            ApplyKind();
            if (_cur.Axis.Length > 0) _axis.SelectedItem = _cur.Axis;
            if (_cur.G1.Length > 0) _g1.SelectedItem = _cur.G1;
            if (_cur.G2.Length > 0) _g2.SelectedItem = _cur.G2;
            if (_cur.L1.Length > 0) _l1.SelectedItem = _cur.L1;
            if (_cur.L2.Length > 0) _l2.SelectedItem = _cur.L2;
            Func<double, string> f = v => double.IsNaN(v) ? "—" : "x " + Math.Round(v);
            Func<double, string> g = v => double.IsNaN(v) ? "—" : "y " + Math.Round(v);
            _v1.Text = f(_cur.X1); _v2.Text = f(_cur.X2); _v3.Text = g(_cur.Y1); _v4.Text = g(_cur.Y2);
        }

        void ShowPens(BbPen focus = null)
        {
            _pensPanel.Children.Clear();
            if (_cur == null) return;
            foreach (BbPen pen in _cur.Pens.ToList())
            {
                BbPen p = pen;
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                int c = p.Argb;
                var sw = new Border { Width = 28, Height = 18, Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(WColor.FromRgb((byte)((c >> 16) & 255), (byte)((c >> 8) & 255), (byte)(c & 255))), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
                DockPanel.SetDock(sw, Dock.Left);
                var del = new Button { Content = "×", Width = 22, Margin = new Thickness(4, 0, 0, 0), ToolTip = "Энэ өнгийг хасах" };
                del.Click += (s, e) => { _cur.Pens.Remove(p); ShowPens(); };
                DockPanel.SetDock(del, Dock.Right);
                var re = new Button { Content = "◎", Width = 24, Margin = new Thickness(4, 0, 0, 0), ToolTip = "Өнгийг зургаас дахин сонгох" };
                re.Click += (s, e) => { _rePick = p; StartPick(Pick.Pen); };
                DockPanel.SetDock(re, Dock.Right);
                var tb = new WTextBox { Text = p.Text };
                tb.TextChanged += (s, e) =>
                {
                    p.Text = tb.Text;
                    string parsed = BbSketch.ParseBars(tb.Text);
                    tb.Background = tb.Text.Trim().Length == 0 ? Brushes.White : parsed.Length > 0 ? new SolidColorBrush(WColor.FromRgb(230, 250, 230)) : new SolidColorBrush(WColor.FromRgb(255, 225, 225));
                    tb.ToolTip = parsed.Length > 0 ? "→ " + parsed : "Ширхэг Ø диаметр: 24Ø28, 16Ø25+16Ø12";
                };
                tb.Text = p.Text;
                // Enter — дараагийн өнгийг сонгоно (домгийг дараалан: өнгө дарах → бичих → Enter …).
                tb.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; StartPick(Pick.Pen); } };
                row.Children.Add(sw); row.Children.Add(del); row.Children.Add(re); row.Children.Add(tb);
                _pensPanel.Children.Add(row);
                if (focus == p) Dispatcher.BeginInvoke(new Action(() => { tb.Focus(); tb.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
            }
        }

        bool Read()
        {
            if (_cur == null || _raster == null) { SetHint("Эхлээд файл нээнэ үү."); return false; }
            _cur.Axis = _axis.SelectedItem as string ?? "";
            // Нэрийг заасны дараа сольсон бол
            if (_g1.SelectedItem is string a) _cur.G1 = a; if (_g2.SelectedItem is string b) _cur.G2 = b;
            if (_l1.SelectedItem is string c) _cur.L1 = c; if (_l2.SelectedItem is string d) _cur.L2 = d;
            if (_cur.IsPlan) return ReadPlan();
            _plan = null;
            if (_cur.Axis.Length == 0) { SetHint("2) Энэ хуудас аль тэнхлэгийн өргөлт болохыг сонгоно уу."); return false; }
            if (!_cur.Calibrated) { SetHint("3) Хоёр өөр тэнхлэг, хоёр өөр түвшинг зураг дээр заана уу."); return false; }
            if (!_cur.Pens.Any(p => BbSketch.ParseBars(p.Text).Length > 0)) { SetHint("4) Ядаж нэг өнгөнд арматурыг бичнэ үү (жишээ нь 24Ø28)."); return false; }
            try
            {
                Cursor = Cursors.Wait;
                _result = BbSketchRevit.ReadElevation(_doc, _raster, _cur);
                // Тэнхлэгийн НЭРИЙГ андуурсан нь илт (масштаб ≤ 3% таарах, ижил чиглэл, зураасны ≥ 80% баганын хажууд) бол өөрөө засаж дахин уншина
                // (хэрэглэгч 2026-11-26 «Багана арматурын даалгавар … зөв унших боломжтой болгож зас»: зургийн X2' дугуйд «BX0»-ыг дахин дахин сонгосон).
                _autoFixed = "";
                if (_result.CalWarning.Length > 0 && _result.SuggestG1.Length > 0 && _result.SuggestScore >= 0.8 && _result.SuggestDev <= 0.03)
                {
                    _autoFixed = "Тэнхлэгийн нэрийг засав: «" + _cur.G1 + "» → «" + _result.SuggestG1 + "», «" + _cur.G2 + "» → «" + _result.SuggestG2 + "» (зураг дээрх дугуйн байрлалд таарсан).  ";
                    _cur.G1 = _result.SuggestG1; _cur.G2 = _result.SuggestG2;
                    _g1.SelectedItem = _cur.G1; _g2.SelectedItem = _cur.G2;
                    ShowCalibration();
                    _result = BbSketchRevit.ReadElevation(_doc, _raster, _cur);
                }
                else if (_result.CalWarning.Length > 0 && _result.AutoG1.Length > 0)
                {
                    // Дарсан цэг тэнхлэг дээр биш — зурагт ил тэнхлэгийн шугамаар олсон тааруулга (нэр + байрлал).
                    _autoFixed = "Тэнхлэгийн тааруулгыг зурагт ил тэнхлэгийн шугамаар засав: «" + _result.AutoG1 + "» x " + Math.Round(_result.AutoX1) + ", «" + _result.AutoG2 + "» x " + Math.Round(_result.AutoX2) + ".  ";
                    _cur.G1 = _result.AutoG1; _cur.X1 = _result.AutoX1; _cur.G2 = _result.AutoG2; _cur.X2 = _result.AutoX2;
                    _g1.SelectedItem = _cur.G1; _g2.SelectedItem = _cur.G2;
                    ShowCalibration();
                    _result = BbSketchRevit.ReadElevation(_doc, _raster, _cur);
                }
            }
            catch (Exception ex) { SetHint("Уншиж чадсангүй: " + ex.Message); return false; }
            finally { Cursor = null; }
            Store.Put(_cur);
            Store.SetResult(_cur, _result.Targets);
            SaveStore();
            _report.Text = Summary(_result);
            DrawOverlay();
            UpdateTotal();
            int got = _result.Targets.Count(t => t.Bars.Length > 0), all = _result.Targets.Count;
            // Баганын дунд уншигдаагүй давхар (доор, дээр нь уншигдсан) — тэр өнгийг сонгоогүй байж магадгүй (хэрэглэгч 2026-11-26 GATEWAY B BY3: 20Ø25 ногоон).
            var holes = new List<string>();
            foreach (var g in _result.Targets.GroupBy(t => Math.Round(t.U / 300)))
            {
                var l = g.OrderBy(t => t.Z0).ToList();
                int first = l.FindIndex(t => t.Bars.Length > 0), last = l.FindLastIndex(t => t.Bars.Length > 0);
                for (int i = first + 1; first >= 0 && i < last; i++)
                    if (l[i].Bars.Length == 0) { var fi = _doc.GetElement(new ElementId(l[i].Id)) as FamilyInstance; holes.Add((g.First().Grid ?? "") + " " + ((fi != null ? (_doc.GetElement(fi.LevelId) as Level)?.Name : "") ?? "")); }
            }
            string holeTxt = holes.Count == 0 ? "" : "  ⚠ Баганын дунд зураасгүй давхар " + holes.Count + " (" + string.Join(", ", holes.Take(4)) + (holes.Count > 4 ? " …" : "") +
                                                     ") — тэнд зурсан өнгийг 4-р хэсэгт сонгосон эсэхийг шалгана уу.";
            SetHint(_result.Notes.Count > 0 ? string.Join("; ", _result.Notes)
                : _result.CalWarning.Length > 0 ? "⚠ " + _result.CalWarning
                : holes.Count > 0 ? got + " / " + all + " давхрын элементэд арматур." + holeTxt
                : got + " / " + all + " давхрын элементэд арматур.  Саарал тасархай (Revit-ийн багана) зурсан баганатай давхцаж, өнгөт шугам тод болсон эсэхийг шалгана уу.");
            if (_autoFixed.Length > 0) SetHint(_autoFixed + _hint.Text);
            _hint.Foreground = _result.CalWarning.Length > 0 || holes.Count > 0 ? Brushes.Firebrick : _autoFixed.Length > 0 ? Brushes.DarkGreen : Brushes.DarkBlue;
            bool sug = _result.CalWarning.Length > 0 && _result.SuggestG1.Length > 0;
            _applySug.Content = sug ? "Саналыг хэрэглэх: Тэнхлэг 1 = " + _result.SuggestG1 + ", Тэнхлэг 2 = " + _result.SuggestG2 + " → дахин унших" : "";
            _applySug.Visibility = sug ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            return _result.Notes.Count == 0;
        }

        /// <summary>Суурийн план: дугуйлсан баганын гаргалгаа (хэрэглэгч 2026-11-26: 1-р хуудас «СУУРИЙН БАГАНЫН ГАРГАЛГАА»).</summary>
        bool ReadPlan()
        {
            if (!_cur.Calibrated) { SetHint("3) Зураг дээр босоо харагдах хоёр тэнхлэг, хэвтээ харагдах хоёр тэнхлэгийг заана уу."); return false; }
            if (!_cur.Pens.Any(p => BbSketch.ParseBars(p.Text).Length > 0)) { SetHint("4) Ядаж нэг өнгөнд гаргалгааг бичнэ үү (жишээ нь 52Ø28)."); return false; }
            try { Cursor = Cursors.Wait; _plan = BbSketchRevit.ReadPlan(_doc, _raster, _cur); }
            catch (Exception ex) { SetHint("Уншиж чадсангүй: " + ex.Message); return false; }
            finally { Cursor = null; }
            _result = null;
            Store.Put(_cur);
            Store.SetStarters(_cur, _plan.Starters, _plan.Where);
            SaveStore();
            var sb = new StringBuilder();
            foreach (var kv in _plan.Starters.OrderBy(q => _plan.Where.TryGetValue(q.Key, out string w) ? w : "", Comparer<string>.Create(SheetKeys.NaturalCompare)))
                sb.AppendLine((_plan.Where.TryGetValue(kv.Key, out string w2) ? w2 : "#" + kv.Key) + ": гаргалгаа " + kv.Value);
            foreach (string n in _plan.Notes) sb.AppendLine("⚠ " + n);
            _report.Text = sb.ToString();
            _applySug.Visibility = System.Windows.Visibility.Collapsed;
            int none = _plan.Shown.Count(q => q.Item3 == "—");
            SetHint(_plan.Notes.Count > 0 && _plan.Starters.Count == 0 ? string.Join("; ", _plan.Notes)
                : _plan.CalWarning.Length > 0 ? "⚠ " + _plan.CalWarning
                : _plan.Starters.Count + " / " + _plan.Columns + " суурь дээрх баганад гаргалгаа (" + none + " нь дугуйгүй).  Зураг дээр: ногоон тойрог = танигдсан, саарал дөрвөлжин = Revit-ийн багана.");
            _hint.Foreground = _plan.CalWarning.Length > 0 ? Brushes.Firebrick : Brushes.DarkBlue;
            DrawOverlay();
            UpdateTotal();
            return _plan.CalWarning.Length == 0;
        }

        string Summary(BbSketchRevit.PageResult pr)
        {
            var sb = new StringBuilder();
            var lvOf = new Dictionary<long, string>();
            foreach (BbSketchTarget t in pr.Targets) { var fi = _doc.GetElement(new ElementId(t.Id)) as FamilyInstance; lvOf[t.Id] = fi != null ? (_doc.GetElement(fi.LevelId) as Level)?.Name ?? "" : ""; }
            foreach (var g in pr.Targets.GroupBy(t => Math.Round(t.U / 1000)).OrderBy(g => g.Key))
            {
                sb.AppendLine("u≈" + g.Key + " м:");
                // Дараалсан ижил арматурыг нэг мөрөнд: «Давхар B2 – Давхар B1: 36Ø28».
                var list = g.OrderBy(t => t.Z0).ToList();
                int i = 0;
                while (i < list.Count)
                {
                    int j = i;
                    while (j + 1 < list.Count && list[j + 1].Bars == list[i].Bars) j++;
                    sb.AppendLine("   " + lvOf[list[i].Id] + (j > i ? " – " + lvOf[list[j].Id] : "") + ": " + (list[i].Bars.Length > 0 ? list[i].Bars : "— (зураас алга)"));
                    i = j + 1;
                }
                foreach (BbSketchTarget t in list.Where(t => t.Note.Length > 0)) sb.AppendLine("   ⚠ " + lvOf[t.Id] + ": " + t.Note);
            }
            return sb.ToString();
        }

        void UpdateTotal()
        {
            _total.Text = "Нийт уншсан: " + Store.Bars.Count + " элемент, " + Store.Pages.Count(p => Store.From.ContainsValue(p.Key)) + " хуудаснаас.";
            ShowColumns();
        }

        /// <summary>«Арматурчлах» баганууд (хэрэглэгч 2026-11-26: «бүх баганын даалгаврыг зэрэг биш 1 эсвэл хэдэн баганын»).</summary>
        public List<long> ChosenIds = new List<long>();
        readonly HashSet<string> _chosen = new HashSet<string>(StringComparer.Ordinal);
        readonly StackPanel _colsPanel = new StackPanel();
        bool _chosenInit;

        void ShowColumns()
        {
            List<KeyValuePair<string, List<long>>> cols = Store.Columns();
            if (!_chosenInit)
            {
                // Анх: Revit-д сонгосон багана байвал тэдгээрийг л, үгүй бол юуг ч (хэрэглэгч өөрөө чагтална).
                _chosenInit = true;
                var sel = new HashSet<long>(_uidoc.Selection.GetElementIds().Select(i => i.Value));
                foreach (var c in cols) if (c.Value.Any(sel.Contains)) _chosen.Add(c.Key);
            }
            _colsPanel.Children.Clear();
            var lvOf = new Func<long, string>(id => { var fi = _doc.GetElement(new ElementId(id)) as FamilyInstance; return fi != null ? (_doc.GetElement(fi.LevelId) as Level)?.Name ?? "" : ""; });
            var zOf = new Func<long, double>(id => { var fi = _doc.GetElement(new ElementId(id)) as FamilyInstance; return fi?.get_BoundingBox(null)?.Min.Z ?? 0; });
            foreach (var c in cols)
            {
                string key = c.Key;
                // Доороос дээш: «B2–B1 44Ø28 · 1–2 36Ø28 …».
                var list = c.Value.OrderBy(zOf).ToList();
                var parts = new List<string>();
                int i = 0;
                while (i < list.Count)
                {
                    int j = i;
                    while (j + 1 < list.Count && Store.Bars[list[j + 1]] == Store.Bars[list[i]]) j++;
                    parts.Add(Short(lvOf(list[i])) + (j > i ? "–" + Short(lvOf(list[j])) : "") + " " + Store.Bars[list[i]]);
                    i = j + 1;
                }
                var cb = new CheckBox { IsChecked = _chosen.Contains(key), Margin = new Thickness(0, 1, 0, 1), ToolTip = string.Join("\n", parts) };
                cb.Content = new TextBlock { Text = key + "   " + string.Join(" · ", parts), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 340 };
                cb.Checked += (s, e) => _chosen.Add(key);
                cb.Unchecked += (s, e) => _chosen.Remove(key);
                _colsPanel.Children.Add(cb);
            }
            if (cols.Count == 0) _colsPanel.Children.Add(new TextBlock { Text = "Уншсан багана алга — хуудсаа уншина уу.", Foreground = Brushes.DimGray });
        }

        static string Short(string level) { return (level ?? "").Replace("Давхар ", "").Replace("ДАВХАР ", ""); }

        void SaveStore()
        {
            try { if (_cur != null) Store.Put(_cur); Store.Save(_storePath); } catch (Exception ex) { SetHint("Хадгалж чадсангүй: " + ex.Message); }
        }

        void DrawOverlay()
        {
            _overlay.Children.Clear();
            if (_cur == null || _image == null) return;
            double W = _image.PixelWidth, H = _image.PixelHeight;
            Action<double, double, double, double, Brush, double, string> line = (x1, y1, x2, y2, br, th, label) =>
            {
                _overlay.Children.Add(new WLine { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = br, StrokeThickness = th, StrokeDashArray = th < 3 ? new DoubleCollection { 6, 4 } : null, Opacity = 0.85 });
                if (!string.IsNullOrEmpty(label))
                {
                    var t = new TextBlock { Text = label, Foreground = br, Background = new SolidColorBrush(WColor.FromArgb(220, 255, 255, 255)), FontSize = 16, FontWeight = FontWeights.Bold };
                    Canvas.SetLeft(t, Math.Min(x1, x2) + 4); Canvas.SetTop(t, Math.Min(y1, y2) + 2);
                    _overlay.Children.Add(t);
                }
            };
            var blue = Brushes.RoyalBlue;
            if (!double.IsNaN(_cur.X1)) line(_cur.X1, 0, _cur.X1, H, blue, 2, _cur.G1);
            if (!double.IsNaN(_cur.X2)) line(_cur.X2, 0, _cur.X2, H, blue, 2, _cur.G2);
            if (!double.IsNaN(_cur.Y1)) line(0, _cur.Y1, W, _cur.Y1, blue, 2, _cur.L1);
            if (!double.IsNaN(_cur.Y2)) line(0, _cur.Y2, W, _cur.Y2, blue, 2, _cur.L2);
            if (_cur.Area != null)
            {
                var r = new Rectangle { Width = _cur.Area[2] - _cur.Area[0], Height = _cur.Area[3] - _cur.Area[1], Stroke = Brushes.DarkOrange, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 8, 4 } };
                Canvas.SetLeft(r, _cur.Area[0]); Canvas.SetTop(r, _cur.Area[1]);
                _overlay.Children.Add(r);
            }
            if (_plan != null && _cur.IsPlan)
            {
                foreach (var q in _plan.Shown)
                {
                    bool col = q.Item3 != "?";
                    if (col)
                    {
                        // Revit-ийн суурь дээрх багана: саарал дөрвөлжин; гаргалгаатай бол ногоон тойрог + бичвэр.
                        var sq = new Rectangle { Width = 16, Height = 16, Stroke = Brushes.DimGray, StrokeThickness = 2 };
                        Canvas.SetLeft(sq, q.Item1 - 8); Canvas.SetTop(sq, q.Item2 - 8);
                        _overlay.Children.Add(sq);
                        if (q.Item4)
                        {
                            var el = new Ellipse { Width = 54, Height = 54, Stroke = Brushes.ForestGreen, StrokeThickness = 4 };
                            Canvas.SetLeft(el, q.Item1 - 27); Canvas.SetTop(el, q.Item2 - 27);
                            _overlay.Children.Add(el);
                            var t = new TextBlock { Text = q.Item3, Foreground = Brushes.ForestGreen, FontWeight = FontWeights.Bold, FontSize = 16, Background = new SolidColorBrush(WColor.FromArgb(220, 255, 255, 255)) };
                            Canvas.SetLeft(t, q.Item1 + 24); Canvas.SetTop(t, q.Item2 - 30);
                            _overlay.Children.Add(t);
                        }
                    }
                }
                return;
            }
            if (_result == null) return;
            // Revit-ийн баганын байрлал (тааруулгаар) — зурсан баганатай давхцах ёстой; зөрвөл тэнхлэгийн нэрийг буруу сонгосон.
            if (_result.Mu != null && Math.Abs(_result.Mu[0]) > 1e-9)
                foreach (var g in _result.Targets.GroupBy(t => Math.Round(t.U / 300)))
                {
                    double px = (g.First().U - _result.Mu[1]) / _result.Mu[0];
                    if (px < 0 || px > W) continue;
                    string nm = g.First().Grid ?? ""; int sl = nm.IndexOf('/');
                    _overlay.Children.Add(new WLine { X1 = px, Y1 = 0, X2 = px, Y2 = H, Stroke = Brushes.Gray, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 3 }, Opacity = 0.9 });
                    var t9 = new TextBlock { Text = sl >= 0 ? nm.Substring(sl + 1) : nm, Foreground = Brushes.DimGray, FontSize = 14, Background = new SolidColorBrush(WColor.FromArgb(200, 255, 255, 255)) };
                    Canvas.SetLeft(t9, px + 2); Canvas.SetTop(t9, H - 40);
                    _overlay.Children.Add(t9);
                }
            var pens = _cur.Pens.Where(p => BbSketch.ParseBars(p.Text).Length > 0).ToList();
            for (int i = 0; i < _result.Strokes.Count; i++)
            {
                BbStroke st = _result.Strokes[i];
                if (st.Pen < 0 || st.Pen >= pens.Count) continue;
                // Баганад хамаарах (тэнхлэг дээрх баганаас ≤ 2 м) шугамыг л — домгийн үсэг, тэнхлэгийн хэсэг зурагт тэмдэглэгдэхгүй.
                if (i < _result.Lines.Count && !_result.Targets.Any(t => Math.Abs(t.U - _result.Lines[i].U) <= 2000)) continue;
                // Танигдсан зураасыг хар хүрээтэй тод шугамаар (өнгө нь үзгийнх) — танигдаагүй нь зургийн нимгэн шугам хэвээр харагдана.
                line(st.X + 6, st.Y0, st.X + 6, st.Y1, Brushes.Black, 7, null);
                int c = pens[st.Pen].Argb;
                line(st.X + 6, st.Y0, st.X + 6, st.Y1, new SolidColorBrush(WColor.FromRgb((byte)((c >> 16) & 255), (byte)((c >> 8) & 255), (byte)(c & 255))), 4, BbSketch.ParseBars(pens[st.Pen].Text));
            }
        }
    }
}
