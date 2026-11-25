using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;
using Color = System.Windows.Media.Color;
using Line = System.Windows.Shapes.Line;
using TextBox = System.Windows.Controls.TextBox;
using RadioButton = System.Windows.Controls.RadioButton;
using CheckBox = System.Windows.Controls.CheckBox;
using Grid = System.Windows.Controls.Grid;

namespace MglBb.Flows
{
    /// <summary>
    /// «Нэгтгэх» товч — Шатлахын эсрэг (хэрэглэгч 2026-11-25: «автоматаар арматурлахад 1 юмуу 3 ширхэгээр үүссэн арматур их байсан, тэдгээрийг шууд
    /// нэгтгэнэ, мөн variable сонголтоор»).  Арматур эсвэл хучилт сонгоно (хучилт бол түүний бүх арматур); урьдчилсан зурагт нэгтгэх бүлгүүд өнгөөр.
    /// </summary>
    internal static class MergeFlow
    {
        const string Title = "MGL ББ — Нэгтгэх (жижиг олонлог)";
        static string LastPath => System.IO.Path.Combine(Paths.Root, "merge-last.txt");

        sealed class RebarOrFloor : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Rebar || e is Floor;
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        static readonly Color[] Palette =
        {
            Color.FromRgb(0x1E, 0x88, 0xE5), Color.FromRgb(0xF9, 0xA8, 0x25), Color.FromRgb(0x43, 0xA0, 0x47), Color.FromRgb(0x8E, 0x24, 0xAA),
            Color.FromRgb(0x00, 0x89, 0x7B), Color.FromRgb(0xE6, 0x4A, 0x19),
        };

        /// <summary>Сонголтоос арматур: шууд сонгосон арматур + сонгосон хучилтын бүх арматур.</summary>
        internal static List<Rebar> Collect(Document doc, IEnumerable<Element> els)
        {
            var res = new Dictionary<long, Rebar>();
            foreach (Element e in els)
            {
                if (e is Rebar r) res[r.Id.Value] = r;
                else if (e is Floor f) foreach (Rebar x in BbBeamRebarGen.RebarsOf(doc, f).OfType<Rebar>()) res[x.Id.Value] = x;
            }
            return res.Values.ToList();
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<Rebar> rebars = Collect(doc, uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)));
            if (rebars.Count == 0)
            {
                try
                {
                    rebars = Collect(doc, uidoc.Selection.PickObjects(ObjectType.Element, new RebarOrFloor(), "Нэгтгэх арматурын олонлогууд эсвэл хучилт(ууд)-ыг сонгоод Finish дарна уу").Select(r => doc.GetElement(r)));
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            }
            if (rebars.Count < 2) { TaskDialog.Show(Title, "Нэгтгэхэд дор хаяж хоёр олонлог хэрэгтэй."); return Result.Cancelled; }
            List<BbRebarMergeGen.Info> infos = BbRebarMergeGen.ReadAll(doc, rebars);
            BbMergeOptions o = Load();
            if (!Make(infos, o).ShowDialog().GetValueOrDefault()) return Result.Cancelled;
            Save(o);
            var notes = new List<string>();
            string res;
            using (var t = new Transaction(doc, "MGL ББ: нэгтгэх"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                var made = new List<ElementId>();
                res = BbRebarMergeGen.Run(doc, infos, o, notes, made);
                if (made.Count == 0) { t.RollBack(); TaskDialog.Show(Title, res + "\n\n" + string.Join("\n", notes.Distinct().Take(20))); return Result.Cancelled; }
                t.Commit();
                try { uidoc.Selection.SetElementIds(made); } catch { }
            }
            // BB quiet dialogs: цэвэр дууссан бол цонхгүй.
            var warn = notes.Where(n => n.IndexOf("задлав", StringComparison.Ordinal) < 0).Distinct().ToList();
            if (warn.Count > 0) TaskDialog.Show(Title, res + "\n\n" + string.Join("\n", warn.Take(20)));
            return Result.Succeeded;
        }

        static BbMergeOptions Load()
        {
            var o = new BbMergeOptions();
            try
            {
                if (!File.Exists(LastPath)) return o;
                foreach (string l in File.ReadAllLines(LastPath))
                {
                    string[] kv = l.Split('=');
                    if (kv.Length != 2) continue;
                    switch (kv[0])
                    {
                        case "small": int.TryParse(kv[1], out o.SmallMax); break;
                        case "all": o.MergeAll = kv[1] == "1"; break;
                        case "var": o.Variable = kv[1] == "1"; break;
                        case "diff": double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out o.MaxDiff); break;
                    }
                }
            }
            catch { }
            if (o.SmallMax < 1) o.SmallMax = 3;
            if (o.MaxDiff <= 0) o.MaxDiff = 300;
            return o;
        }

        static void Save(BbMergeOptions o)
        {
            try
            {
                Directory.CreateDirectory(Paths.Root);
                File.WriteAllLines(LastPath, new[] { "small=" + o.SmallMax, "all=" + (o.MergeAll ? 1 : 0), "var=" + (o.Variable ? 1 : 0), "diff=" + o.MaxDiff.ToString(CultureInfo.InvariantCulture) });
            }
            catch { }
        }

        /// <summary>Цонхыг PNG болгоно (gate mergeui — харуулахгүйгээр шалгах).</summary>
        internal static void Snapshot(List<BbRebarMergeGen.Info> infos, BbMergeOptions o, string png)
        {
            Window w = Make(infos, o);
            w.Left = -6000; w.Top = -6000; w.ShowActivated = false; w.ShowInTaskbar = false;
            w.Show();
            w.UpdateLayout();
            var fe = (FrameworkElement)w.Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(fe.ActualWidth), (int)Math.Ceiling(fe.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(fe);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (var fs = File.Create(png)) enc.Save(fs);
            w.Close();
        }

        static Window Make(List<BbRebarMergeGen.Info> infos, BbMergeOptions o)
        {
            var w = new Window { Title = Title, Width = 760, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize, FontFamily = new FontFamily("Segoe UI"), FontSize = 13 };
            var body = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
            var ok = infos.Where(x => x.Why == null).ToList();

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
            // Зүүн: юуг нэгтгэх.
            var tbSmall = new TextBox { Text = o.SmallMax.ToString(), Width = 50, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            var rowSmall = new StackPanel { Orientation = Orientation.Horizontal };
            rowSmall.Children.Add(new TextBlock { Text = "Жижиг олонлог: ≤", VerticalAlignment = VerticalAlignment.Center });
            rowSmall.Children.Add(tbSmall);
            rowSmall.Children.Add(new TextBlock { Text = "ширхэг саваатай", VerticalAlignment = VerticalAlignment.Center });
            var cbAll = new CheckBox { Content = "Жижиг биш зэргэлдээ олонлогуудыг ч нэгтгэх", IsChecked = o.MergeAll, Margin = new Thickness(0, 8, 0, 0) };
            var leftP = new StackPanel(); leftP.Children.Add(rowSmall); leftP.Children.Add(cbAll);
            var leftCard = BbTheme.Card("Юуг нэгтгэх", leftP);
            Grid.SetColumn(leftCard, 0); grid.Children.Add(leftCard);
            // Баруун: урт.
            var rbConst = new RadioButton { Content = "Тогтмол урт (хамгийн богиноор)", GroupName = "len", ToolTip = "Бүх саваа хамгийн богиногийн уртаар — бетоноос гарахгүй.", IsChecked = !o.Variable, Margin = new Thickness(0, 0, 0, 4) };
            var tbDiff = new TextBox { Text = o.MaxDiff.ToString("0", CultureInfo.InvariantCulture), Width = 60, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            var rowDiff = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 0, 0, 6) };
            rowDiff.Children.Add(new TextBlock { Text = "уртын зөрүү ≤", VerticalAlignment = VerticalAlignment.Center, Foreground = BbTheme.Muted });
            rowDiff.Children.Add(tbDiff);
            rowDiff.Children.Add(new TextBlock { Text = "мм", VerticalAlignment = VerticalAlignment.Center, Foreground = BbTheme.Muted });
            var rbVar = new RadioButton { Content = "Урт нь хувьсах (variable) — саваа бүр өөрийн уртаар", GroupName = "len", IsChecked = o.Variable, ToolTip = "Revit-ийн free-form олонлог: нум, хугарсан ирмэгт ч саваа бүр өөрийн уртаар. Өөр хэлбэртэйг хамгийн олон саваатай олонлогийн хэлбэрт оруулна." };
            var rightP = new StackPanel(); rightP.Children.Add(rbConst); rightP.Children.Add(rowDiff); rightP.Children.Add(rbVar);
            var rightCard = BbTheme.Card("Нэгтгэсэн олонлогийн урт", rightP);
            Grid.SetColumn(rightCard, 2); grid.Children.Add(rightCard);
            body.Children.Add(grid);

            var canvas = new Canvas { Width = 704, Height = 300, Background = Brushes.White, ClipToBounds = true };
            var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = BbTheme.Text };
            var pv = new StackPanel();
            pv.Children.Add(new Border { BorderBrush = BbTheme.Line, BorderThickness = new Thickness(1), Child = canvas });
            pv.Children.Add(info);
            body.Children.Add(BbTheme.Card("Урьдчилсан зураг (план) — саарал: хэвээр, өнгөт: нэгтгэх бүлэг", pv));

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var okB = new Button { Content = "Нэгтгэх", MinWidth = 100, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var noB = new Button { Content = "Болих", MinWidth = 90, IsCancel = true };
            btns.Children.Add(okB); btns.Children.Add(noB);
            BbTheme.Buttons(btns, "Нэгтгэх");
            body.Children.Add(btns);

            Func<bool> read = () =>
            {
                bool good = true;
                if (int.TryParse(tbSmall.Text.Trim(), out int sm) && sm >= 1) o.SmallMax = sm; else good = false;
                if (double.TryParse(tbDiff.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0) o.MaxDiff = d; else if (rbConst.IsChecked == true) good = false;
                o.MergeAll = cbAll.IsChecked == true;
                o.Variable = rbVar.IsChecked == true;
                tbDiff.IsEnabled = !o.Variable;
                return good;
            };
            Action draw = () =>
            {
                bool good = read();
                canvas.Children.Clear();
                if (!good) { okB.IsEnabled = false; info.Text = "Тоо буруу байна."; return; }
                List<BbMergeGroup> groups = BbRebarMerge.Plan(ok.Select(x => x.M).ToList(), o);
                okB.IsEnabled = groups.Count > 0;
                Draw(canvas, ok, groups);
                int small = ok.Count(x => x.M.Count <= o.SmallMax), from = groups.Sum(g => g.Sets.Count);
                int smallLeft = ok.Where((x, i) => x.M.Count <= o.SmallMax && !groups.Any(g => g.Sets.Contains(i))).Count();
                info.Text = ok.Count + " олонлог (жижиг " + small + ")" + (infos.Count > ok.Count ? ", уншиж болоогүй " + (infos.Count - ok.Count) : "") + ".  "
                    + (groups.Count == 0 ? "Нэгтгэх бүлэг алга." : from + " олонлог → " + groups.Count + " (" + groups.Count(g => g.Varying) + " хувьсах).  Нэгтгэгдээгүй жижиг олонлог " + smallLeft + "."
                    + (!o.Variable && groups.Any(g => g.Shorten > 0.5) ? "  Саваа хамгийн ихдээ " + groups.Max(g => g.Shorten).ToString("0") + " мм богиносно." : ""));
            };
            foreach (RadioButton rb in new[] { rbConst, rbVar }) rb.Checked += (s, e) => draw();
            cbAll.Checked += (s, e) => draw(); cbAll.Unchecked += (s, e) => draw();
            tbSmall.TextChanged += (s, e) => draw(); tbDiff.TextChanged += (s, e) => draw();
            okB.Click += (s, e) => { if (read()) w.DialogResult = true; };

            w.Content = BbTheme.Frame(w, "Нэгтгэх", "Шатлахын эсрэг: 1–3 ширхэгтэй олонлогуудыг зэргэлдээтэй нь нэг олонлог болгоно.", body);
            w.Loaded += (s, e) => draw();
            return w;
        }

        /// <summary>Саваа бүрийг (дэлхийн XY) зурна: саарал = хэвээр, өнгө = нэгтгэх бүлэг.</summary>
        static void Draw(Canvas cv, List<BbRebarMergeGen.Info> ok, List<BbMergeGroup> groups)
        {
            if (ok.Count == 0) return;
            var segs = new List<double[]>();   // x0, y0, x1, y1, бүлэг (−1 = хэвээр)
            var gOf = new Dictionary<int, int>();
            for (int gi = 0; gi < groups.Count; gi++) foreach (int i in groups[gi].Sets) gOf[i] = gi;
            for (int i = 0; i < ok.Count; i++)
                foreach (List<XYZ> p in ok[i].Pts)
                {
                    XYZ a = p[0], b = p[p.Count - 1];
                    segs.Add(new[] { a.X, a.Y, b.X, b.Y, gOf.TryGetValue(i, out int g) ? g : -1 });
                }
            double x0 = segs.Min(s => Math.Min(s[0], s[2])), x1 = segs.Max(s => Math.Max(s[0], s[2])), y0 = segs.Min(s => Math.Min(s[1], s[3])), y1 = segs.Max(s => Math.Max(s[1], s[3]));
            double m = 10, W = cv.Width - 2 * m, H = cv.Height - 2 * m;
            double sc = Math.Min(W / Math.Max(1e-6, x1 - x0), H / Math.Max(1e-6, y1 - y0));
            double ox = m + (W - (x1 - x0) * sc) / 2, oy = m + (H - (y1 - y0) * sc) / 2;
            Func<double, double> X = v => ox + (v - x0) * sc;
            Func<double, double> Y = v => cv.Height - (oy + (v - y0) * sc);
            var grey = new SolidColorBrush(Color.FromRgb(0xC9, 0xD1, 0xDB));
            foreach (double[] s in segs.OrderBy(s => s[4]))
                cv.Children.Add(new Line { X1 = X(s[0]), Y1 = Y(s[1]), X2 = X(s[2]), Y2 = Y(s[3]), Stroke = s[4] < 0 ? grey : new SolidColorBrush(Palette[(int)s[4] % Palette.Length]), StrokeThickness = s[4] < 0 ? 0.8 : 1.6 });
        }
    }
}
