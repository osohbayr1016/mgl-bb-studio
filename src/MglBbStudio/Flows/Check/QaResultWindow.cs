using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Infra;
using Binding = System.Windows.Data.Binding;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using View = Autodesk.Revit.DB.View;

namespace MglBb.Flows
{
    /// <summary>
    /// «Зураг шалгах»-ын дүнгийн цонх (хэрэглэгч 2026-11-27: «заавал Excel рүү хөрвүүлэлгүй тусдаа цонх гарч ирдэг болоод хэрэглэгч хүсвэл Excel
    /// болгоё»): олдсон асуудлыг жагсаалтаар харуулна, НЭЭЛТТЭЙ (modeless) — мөр дээр хоёр товшиход тэр хуудас нээгдэж элемент нь сонгогдоно, хэрэглэгч
    /// засаад дараагийн мөр рүү шилжинэ.  «Excel болгох» дарсан үед л «Асуудал – Шийдэл» Excel-д бичнэ.  Revit API-ийн үйлдэл ExternalEvent-ээр.
    /// </summary>
    internal sealed class QaResultWindow : Window
    {
        public sealed class Row
        {
            public string Sev { get; set; }
            public string Sheet { get; set; }
            public string View { get; set; }
            public string Member { get; set; }
            public string Problem { get; set; }
            public string Proposal { get; set; }
            /// <summary>Автомат засвар («Зөөх», «Шошго салгах», «Тэмдэглэх»); байхгүй бол хоосон.</summary>
            public string Fix { get; set; }
            public BbIssue Src;
        }

        private static QaResultWindow _open;

        private readonly QaResultHost _host;
        private readonly ExternalEvent _ev;
        private readonly List<BbIssue> _issues;
        private readonly DataGrid _grid;
        private readonly CheckBox _info;
        private readonly TextBlock _status;
        private readonly TextBlock _kinds;

        public string DocTitle { get; private set; }
        public IList<BbIssue> Issues { get { return _issues; } }

        /// <summary>Командаас (API context): өмнөх дүнгийн цонхыг хааж шинийг нээнэ.</summary>
        public static void Open(UIDocument uidoc, List<BbIssue> issues, string head, IEnumerable<string> notes)
        {
            try { _open?.Close(); } catch { }
            FillSheets(uidoc.Document, issues);
            var host = new QaResultHost();
            ExternalEvent ev = ExternalEvent.Create(host);
            var w = new QaResultWindow(host, ev, uidoc.Document.Title ?? "", issues, head, notes, CheckCommon.Owner(uidoc));
            host.Window = w;
            w.Closed += (s, e) => { try { ev.Dispose(); } catch { } if (_open == w) _open = null; };
            _open = w;
            w.Show();
        }

        /// <summary>Хуудасны дугаар хоосон асуудалд (харагдацын түвшний олдвор) харагдац нь байрласан хуудсын дугаарыг тавина (API context).</summary>
        public static void FillSheets(Document doc, IEnumerable<BbIssue> issues)
        {
            Dictionary<long, string> at = null;
            foreach (BbIssue i in issues)
            {
                if (!string.IsNullOrEmpty(i.Sheet) || i.ViewId <= 0) continue;
                if (at == null)
                {
                    at = new Dictionary<long, string>();
                    foreach (Viewport vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
                        if (!at.ContainsKey(vp.ViewId.Value) && doc.GetElement(vp.SheetId) is ViewSheet sh) at[vp.ViewId.Value] = sh.SheetNumber ?? "";
                }
                if (at.TryGetValue(i.ViewId, out string n)) i.Sheet = n;
                else if (doc.GetElement(new ElementId(i.ViewId)) is ViewSheet own) i.Sheet = own.SheetNumber ?? "";
            }
        }

        public static string SevName(BbSeverity s)
        {
            return s == BbSeverity.Error ? "Алдаа" : s == BbSeverity.Warning ? "Анхааруулга" : "Мэдээлэл";
        }

        private QaResultWindow(QaResultHost host, ExternalEvent ev, string docTitle, List<BbIssue> issues, string head, IEnumerable<string> notes, IntPtr owner)
        {
            _host = host;
            _ev = ev;
            _issues = issues;
            DocTitle = docTitle;
            Title = "MGL ББ — Зураг шалгах: дүн";
            Width = 980;
            Height = 560;
            MinWidth = 640;
            MinHeight = 320;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            try { if (owner != IntPtr.Zero) new WindowInteropHelper(this).Owner = owner; } catch { }

            var root = new DockPanel { Margin = new Thickness(12) };

            var buttons = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(right, Dock.Right);
            var fix = new Button { Content = "Сонгосныг засах", Margin = new Thickness(0, 0, 8, 0), ToolTip = "Сонгосон мөрүүдийн (Ctrl / Shift-ээр олныг) асуудлыг засна: юу өөрчлөгдөхийг эхлээд харуулна, дараа нь тэр хуудсыг дахин шалгана." };
            var fixAll = new Button { Content = "Бүгдийг засах", Margin = new Thickness(0, 0, 8, 0), ToolTip = "Жагсаалтын «Засвар» баганад тэмдэглэгээтэй бүх мөрийг засна (эхлээд урьдчилж харуулна)." };
            var go = new Button { Content = "Хуудас руу очих", Margin = new Thickness(0, 0, 8, 0) };
            var xl = new Button { Content = "Excel болгох", Margin = new Thickness(0, 0, 8, 0), ToolTip = "Жагсаалтыг «Асуудал – Шийдэл» Excel-д нэмж бичээд нээнэ (инженер «Шийдэл / Төлөв» баганыг бөглөнө)." };
            var close = new Button { Content = "Хаах", IsCancel = true };
            right.Children.Add(fix);
            right.Children.Add(fixAll);
            right.Children.Add(go);
            right.Children.Add(xl);
            right.Children.Add(close);
            buttons.Children.Add(right);
            _status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = BbTheme.Muted, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0) };
            buttons.Children.Add(_status);
            BbTheme.Buttons(right, "Хуудас руу очих");
            root.Children.Add(buttons);

            var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(top, Dock.Top);
            _kinds = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            top.Children.Add(_kinds);
            foreach (string n in notes ?? Enumerable.Empty<string>())
                top.Children.Add(new TextBlock { Text = n, TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Muted });
            _info = new CheckBox { Content = "Мэдээллийн мөрийг харуулах (" + issues.Count(i => i.Severity == BbSeverity.Info) + ")", Margin = new Thickness(0, 6, 0, 0), IsChecked = false };
            if (issues.Any(i => i.Severity == BbSeverity.Info)) top.Children.Add(_info);
            _info.Checked += (s, e) => Fill();
            _info.Unchecked += (s, e) => Fill();
            root.Children.Add(top);

            _grid = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Extended,
                HeadersVisibility = DataGridHeadersVisibility.Column, CanUserResizeRows = false, RowHeaderWidth = 0,
            };
            BbTheme.Grid(_grid);
            _grid.Columns.Add(Col("Ноцтой", "Sev", 96, false));
            _grid.Columns.Add(Col("Хуудас", "Sheet", 70, false));
            _grid.Columns.Add(Col("Харагдац", "View", 170, true));
            _grid.Columns.Add(Col("Гишүүн", "Member", 80, false));
            _grid.Columns.Add(Col("Асуудал", "Problem", 1.2, true, true));
            _grid.Columns.Add(Col("Санал болгох шийдэл", "Proposal", 1.0, true, true));
            _grid.Columns.Add(Col("Засвар", "Fix", 104, false));
            var rs = new Style(typeof(DataGridRow));
            var err = new DataTrigger { Binding = new Binding("Sev"), Value = "Алдаа" };
            err.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18))));
            rs.Triggers.Add(err);
            var inf = new DataTrigger { Binding = new Binding("Sev"), Value = "Мэдээлэл" };
            inf.Setters.Add(new Setter(Control.ForegroundProperty, BbTheme.Muted));
            rs.Triggers.Add(inf);
            _grid.RowStyle = rs;
            _grid.MouseDoubleClick += (s, e) => Go();
            _grid.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } };
            root.Children.Add(_grid);

            go.Click += (s, e) => Go();
            fix.Click += (s, e) =>
            {
                var sel = _grid.SelectedItems.OfType<Row>().Select(r => r.Src).ToList();
                if (sel.Count == 0) { Say("Засах мөрөө сонгоно уу."); return; }
                AskFix(sel);
            };
            fixAll.Click += (s, e) =>
            {
                var l = (_grid.ItemsSource as List<Row> ?? new List<Row>()).Where(r => r.Fix.Length > 0).Select(r => r.Src).ToList();
                if (l.Count == 0) { Say("Автоматаар засагдах мөр алга."); return; }
                AskFix(l);
            };
            xl.Click += (s, e) => { _host.Ask(QaResultHost.Op.Excel, null); _ev.Raise(); };
            close.Click += (s, e) => Close();

            Content = BbTheme.Frame(this, "Зураг шалгах — дүн", head + "   Мөр дээр хоёр товшвол хуудас нь нээгдэж, элемент нь сонгогдоно.", root);
            Fill();
        }

        private static DataGridTextColumn Col(string header, string path, double width, bool wrap, bool star = false)
        {
            var c = new DataGridTextColumn
            {
                Header = header, Binding = new Binding(path),
                Width = star ? new DataGridLength(width, DataGridLengthUnitType.Star) : new DataGridLength(width),
            };
            var st = new Style(typeof(TextBlock));
            st.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(6, 3, 6, 3)));
            if (wrap) st.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
            c.ElementStyle = st;
            return c;
        }

        /// <summary>Жагсаалтын мөрүүд: алдаа, анхааруулга, (сонговол) мэдээлэл; дотроо хуудасны дугаараар.</summary>
        public static List<Row> Rows(IEnumerable<BbIssue> issues, bool info)
        {
            return issues.Where(i => info || i.Severity != BbSeverity.Info)
                .OrderBy(i => i.Severity == BbSeverity.Error ? 0 : i.Severity == BbSeverity.Warning ? 1 : 2)
                .ThenBy(i => i.Sheet ?? "", new BbNaturalComparer()).ThenBy(i => i.View ?? "", StringComparer.Ordinal)
                .Select(i => new Row { Sev = SevName(i.Severity), Sheet = i.Sheet ?? "", View = i.View ?? "", Member = i.Member ?? "", Problem = i.Problem ?? "", Proposal = i.Proposal ?? "", Fix = BbQaFix.Label(i.Key), Src = i })
                .ToList();
        }

        private void Fill()
        {
            List<Row> rows = Rows(_issues, _info.IsChecked == true);
            // Төрлөөр тоо — засварын дараа шинэчлэгдэнэ.
            var kinds = _issues.Where(i => i.Severity != BbSeverity.Info).GroupBy(i => QaFlow.Kind(i.Key)).OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count()).ToList();
            _kinds.Text = kinds.Count > 0 ? "Одоо: " + string.Join("   ·   ", kinds) : "Одоо: асуудал үлдсэнгүй.";
            _grid.ItemsSource = rows;
            if (rows.Count > 0) _grid.SelectedIndex = 0;
            Say(rows.Count + " мөр");
        }

        private void Go()
        {
            if (!(_grid.SelectedItem is Row r)) { Say("Мөрөө сонгоно уу."); return; }
            _host.Ask(QaResultHost.Op.Go, r.Src);
            _ev.Raise();
        }

        private void AskFix(List<BbIssue> issues)
        {
            Say("Засварыг төлөвлөж байна…");
            _host.Ask(QaResultHost.Op.Fix, null, issues);
            _ev.Raise();
        }

        /// <summary>Засварын дараа: жагсаалтыг шинэчилнэ (олдворын жагсаалт аль хэдийн солигдсон).</summary>
        public void Refill() { Fill(); }

        /// <summary>Олдворын жагсаалт (засварын дараах дахин шалгалт үүнийг шинэчилнэ).</summary>
        internal List<BbIssue> Live { get { return _issues; } }

        public void Say(string text) { _status.Text = text ?? ""; _status.ToolTip = string.IsNullOrEmpty(text) ? null : text; }
    }

    /// <summary>Хуудасны дугаарыг тоон дарааллаар («4-2» нь «4-10»-ын өмнө).</summary>
    internal sealed class BbNaturalComparer : IComparer<string>
    {
        public int Compare(string a, string b)
        {
            a = a ?? ""; b = b ?? "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int i0 = i, j0 = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string x = a.Substring(i0, i - i0).TrimStart('0'), y = b.Substring(j0, j - j0).TrimStart('0');
                    if (x.Length != y.Length) return x.Length.CompareTo(y.Length);
                    int c = string.CompareOrdinal(x, y);
                    if (c != 0) return c;
                }
                else
                {
                    if (a[i] != b[j]) return a[i].CompareTo(b[j]);
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }

    internal sealed class QaResultHost : IExternalEventHandler
    {
        public enum Op { Go, Excel, Fix }

        public QaResultWindow Window;
        private Op _op;
        private BbIssue _issue;
        private List<BbIssue> _list;

        public void Ask(Op op, BbIssue issue, List<BbIssue> list = null) { _op = op; _issue = issue; _list = list; }

        public string GetName() { return "MGL ББ — Зураг шалгах: дүн"; }

        public void Execute(UIApplication app)
        {
            string msg = null;
            try
            {
                UIDocument uidoc = app.ActiveUIDocument;
                if (uidoc == null || Window == null) { msg = "Revit-д төсөл нээгээгүй байна."; return; }
                Document doc = uidoc.Document;
                if (!string.Equals(doc.Title ?? "", Window.DocTitle, StringComparison.Ordinal)) { msg = "Энэ дүн «" + Window.DocTitle + "» төслийнх — тэр төслөө идэвхжүүлнэ үү."; return; }
                if (_op == Op.Excel)
                {
                    string path = BbStore.WriteIssues(doc, Window.Issues, out string err);
                    if (path == null) { msg = "Бичих асуудал алга."; return; }
                    msg = "Excel: " + path + (err != null ? " (" + err + ")" : "");
                    FlowCommon.Open(path);
                    return;
                }
                if (_op == Op.Fix)
                {
                    msg = Fix(uidoc, Window.Live, _list);
                    Window.Refill();
                    return;
                }
                msg = Go(uidoc, _issue);
            }
            catch (Exception ex) { msg = "Алдаа: " + ex.Message; }
            finally { try { Window?.Say(msg); } catch { } }
        }

        /// <summary>
        /// Сонгосон олдворуудыг засна: төлөвлөх → урьдчилж харуулах → нэг undo-гоор хийх → тэр хуудсуудыг дахин шалгаж <paramref name="all"/>-ыг
        /// шинэчлэх.  Буцаах = төлөвийн мөр.
        /// </summary>
        internal static string Fix(UIDocument uidoc, List<BbIssue> all, List<BbIssue> issues)
        {
            Document doc = uidoc.Document;
            if (doc.IsReadOnly) return "Загвар зөвхөн уншихаар нээгдсэн.";
            if (doc.IsModifiable) return "Өөр үйлдэл явж байна — дуусаад дахин дарна уу.";
            QaFix.Plan p = QaFix.Make(doc, issues);
            LastPlan = p;
            if (p.Asked.Count == 0) return LastFix = "Сонгосон " + p.Other + " мөр автоматаар засагдахгүй: " + p.OtherWhy + ".";
            if (p.Empty) return LastFix = "Засах боломжтой өөрчлөлт олдсонгүй — " + (p.Skipped.Count > 0 ? p.Skipped[0] : "гараар засна уу.");
            if (!QaFix.Confirm(p, CheckCommon.Owner(uidoc))) return LastFix = "Засвар цуцлагдлаа.";
            QaFix.Outcome o;
            int left, fresh;
            using (var pr = QaFix.AutoConfirm ? null : new CheckProgress("MGL ББ — Шалгалтын засвар", CheckCommon.Owner(uidoc)))
            {
                pr?.Step(0, 1, "Засаж байна…");
                o = QaFix.Apply(doc, p);
                left = QaFix.Recheck(doc, p, all, QaFlow.LastOverlaps, out fresh, pr != null ? (Func<int, int, string, bool>)((i, n, t) => { pr.Step(i, n, "Дахин шалгаж байна: " + t); return true; }) : null);
            }
            return LastFix = BbQaFix.Summary(p.Asked.Count, left, p.Other) + (fresh > 0 ? "  Шинээр илэрсэн " + fresh + "." : "") +
                (o.Notes.Count > 0 ? "  ⚠ " + o.Notes[0] : p.Skipped.Count > 0 ? "  ⚠ " + p.Skipped[0] : "");
        }

        /// <summary>Сүүлийн засварын төлөвийн мөр ба төлөвлөгөө (gate / туршилт).</summary>
        internal static string LastFix = "";
        internal static QaFix.Plan LastPlan;

        /// <summary>Асуудлын хуудсыг (байхгүй бол харагдацыг) нээж, элементийг нь (байхгүй бол харагдацын viewport-ыг) сонгоно.</summary>
        internal static string Go(UIDocument uidoc, BbIssue i)
        {
            if (i == null) return "Мөрөө сонгоно уу.";
            Document doc = uidoc.Document;
            View view = i.ViewId > 0 ? doc.GetElement(new ElementId(i.ViewId)) as View : null;
            ViewSheet sheet = view as ViewSheet;
            if (sheet == null && !string.IsNullOrEmpty(i.Sheet))
                sheet = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => !s.IsPlaceholder && s.SheetNumber == i.Sheet);
            View target = (View)sheet ?? view;
            if (target == null || target.IsTemplate) return "Хуудас / харагдац олдсонгүй (устсан эсвэл дугаар нь өөрчлөгдсөн).";
            if (uidoc.ActiveView == null || uidoc.ActiveView.Id != target.Id)
            {
                try { uidoc.ActiveView = target; }
                catch { uidoc.RequestViewChange(target); }
            }
            var sel = new List<ElementId>();
            Element e = i.ElementId > 0 ? doc.GetElement(new ElementId(i.ElementId)) : null;
            if (e != null && e.IsValidObject && !(e is View)) sel.Add(e.Id);
            else if (sheet != null && view != null && !(view is ViewSheet))
                foreach (ElementId id in sheet.GetAllViewports())
                    if (doc.GetElement(id) is Viewport vp && vp.ViewId == view.Id) sel.Add(id);
            try { uidoc.Selection.SetElementIds(sel); } catch { }
            return (sheet != null ? "Хуудас " + sheet.SheetNumber : "«" + target.Name + "»") + (sel.Count > 0 ? " — элемент сонгогдлоо." : " нээгдлээ.");
        }
    }
}
