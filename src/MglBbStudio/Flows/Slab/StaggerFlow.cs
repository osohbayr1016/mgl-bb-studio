using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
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
using Grid = System.Windows.Controls.Grid;

namespace MglBb.Flows
{
    /// <summary>
    /// «Шатлах» товч (хэрэглэгч 2026-11-24, SOFiSTiK-ийн Stagger цонхыг үзүүлж): урт нь хувьсах арматурын олонлог(ууд)-ыг сонгоод хэсэглэх аргаа заана —
    /// урьдчилсан зурагт хуучин (саарал) ба шинэ (хэсэг бүр өөр өнгө) саваа шууд харагдана; «OK» дарахад тогтмол урттай олонлогуудаар солино.
    /// </summary>
    internal static class StaggerFlow
    {
        const string Title = "MGL ББ — Шатлах (хувьсах арматур)";
        static string LastPath => System.IO.Path.Combine(Paths.Root, "stagger-last.txt");

        sealed class VaryingFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Rebar r && BbSlabRebarGen.IsVarying(r);
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        static readonly Color[] Palette =
        {
            Color.FromRgb(0x1E, 0x88, 0xE5), Color.FromRgb(0xF9, 0xA8, 0x25), Color.FromRgb(0x43, 0xA0, 0x47), Color.FromRgb(0x8D, 0x6E, 0x63),
            Color.FromRgb(0x7E, 0x57, 0xC2), Color.FromRgb(0x00, 0x89, 0x7B),
        };

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var picked = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<Rebar>().Where(BbSlabRebarGen.IsVarying).ToList();
            if (picked.Count == 0)
            {
                try
                {
                    picked = uidoc.Selection.PickObjects(ObjectType.Element, new VaryingFilter(), "Урт нь хувьсах (variable) арматурын олонлог(ууд)-ыг сонгоод Finish дарна уу")
                        .Select(r => doc.GetElement(r)).OfType<Rebar>().ToList();
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            }
            if (picked.Count == 0) { TaskDialog.Show(Title, "Урт нь хувьсах арматурын олонлог сонгогдсонгүй."); return Result.Cancelled; }
            var bars = picked.Select(BbRebarStaggerGen.Read).ToList();
            var ok = bars.Where(b => b.Why == null).ToList();
            if (ok.Count == 0) { TaskDialog.Show(Title, string.Join("\n", bars.Select(b => "#" + b.R.Id.Value + ": " + b.Why))); return Result.Cancelled; }

            BbStaggerOptions o = Load();
            if (!Ask(ok, o)) return Result.Cancelled;
            Save(o);

            var notes = new List<string>();
            notes.AddRange(bars.Where(b => b.Why != null).Select(b => "#" + b.R.Id.Value + ": " + b.Why + "."));
            string res;
            using (var t = new Transaction(doc, "MGL ББ: шатлах"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                var made = new List<ElementId>();
                res = BbRebarStaggerGen.Run(doc, ok.Select(b => b.R), o, notes, made);
                if (made.Count == 0) { t.RollBack(); TaskDialog.Show(Title, res + "\n\n" + string.Join("\n", notes)); return Result.Cancelled; }
                t.Commit();
                try { uidoc.Selection.SetElementIds(made); } catch { }
            }
            // BB quiet dialogs: цэвэр дууссан бол цонхгүй.
            if (notes.Count > 0) TaskDialog.Show(Title, res + "\n\n" + string.Join("\n", notes.Distinct()));
            return Result.Succeeded;
        }

        static BbStaggerOptions Load()
        {
            var o = new BbStaggerOptions();
            try
            {
                if (!File.Exists(LastPath)) return o;
                foreach (string l in File.ReadAllLines(LastPath))
                {
                    string[] kv = l.Split('=');
                    if (kv.Length != 2) continue;
                    switch (kv[0])
                    {
                        case "bynumber": o.ByNumber = kv[1] == "1"; break;
                        case "number": int.TryParse(kv[1], out o.Number); break;
                        case "maxdiff": double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out o.MaxDiff); break;
                        case "fromlast": o.FromLast = kv[1] == "1"; break;
                        case "atend": o.AtEnd = kv[1] == "1"; break;
                        case "shortest": o.Shortest = kv[1] == "1"; break;
                    }
                }
            }
            catch { }
            if (o.Number < 1) o.Number = 5;
            if (o.MaxDiff <= 0) o.MaxDiff = 100;
            return o;
        }

        static void Save(BbStaggerOptions o)
        {
            try
            {
                Directory.CreateDirectory(Paths.Root);
                File.WriteAllLines(LastPath, new[]
                {
                    "bynumber=" + (o.ByNumber ? 1 : 0), "number=" + o.Number, "maxdiff=" + o.MaxDiff.ToString(CultureInfo.InvariantCulture),
                    "fromlast=" + (o.FromLast ? 1 : 0), "atend=" + (o.AtEnd ? 1 : 0), "shortest=" + (o.Shortest ? 1 : 0),
                });
            }
            catch { }
        }

        static bool Ask(List<BbRebarStaggerGen.Bars> sets, BbStaggerOptions o) => Make(sets, o).ShowDialog() == true;

        /// <summary>Цонхыг PNG болгож хадгална (gate staggerui — харуулахгүйгээр шалгах).</summary>
        internal static void Snapshot(List<BbRebarStaggerGen.Bars> sets, BbStaggerOptions o, string png)
        {
            Window w = Make(sets, o);
            w.Left = -5000; w.Top = -5000; w.ShowActivated = false; w.ShowInTaskbar = false;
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

        static Window Make(List<BbRebarStaggerGen.Bars> sets, BbStaggerOptions o)
        {
            var w = new Window { Title = Title, Width = 640, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize, FontFamily = new FontFamily("Segoe UI"), FontSize = 13 };
            var body = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };

            // Сонголтууд: хоёр баганат (Хэсэглэх арга | Эхлэх тал + Хэсгийн урт).
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            var rbNum = new RadioButton { Content = "Хэсгийн тоо", GroupName = "mode", IsChecked = o.ByNumber, Margin = new Thickness(0, 2, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            var rbDiff = new RadioButton { Content = "Уртын зөрүү ≤", GroupName = "mode", IsChecked = !o.ByNumber, Margin = new Thickness(0, 2, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            var tbNum = new TextBox { Text = o.Number.ToString(), Width = 70, Padding = new Thickness(3, 2, 3, 2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
            var tbDiff = new TextBox { Text = o.MaxDiff.ToString("0", CultureInfo.InvariantCulture), Width = 70, Padding = new Thickness(3, 2, 3, 2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
            var mode = new Grid();
            mode.ColumnDefinitions.Add(new ColumnDefinition());
            mode.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mode.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            mode.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); mode.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Action<UIElement, int, int> put = (e, r, c) => { Grid.SetRow(e, r); Grid.SetColumn(e, c); mode.Children.Add(e); };
            put(rbNum, 0, 0); put(tbNum, 0, 1); put(new TextBlock { Text = "ш", Foreground = BbTheme.Muted, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, 0, 2);
            put(rbDiff, 1, 0); put(tbDiff, 1, 1); put(new TextBlock { Text = "мм", Foreground = BbTheme.Muted, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, 1, 2);
            var modeCard = BbTheme.Card("Хэсэглэх арга", mode);
            Grid.SetColumn(modeCard, 0);
            grid.Children.Add(modeCard);

            var right = new StackPanel();
            var rbFirst = new RadioButton { Content = "Эхний савааноос", GroupName = "from", IsChecked = !o.FromLast, Margin = new Thickness(0, 2, 14, 2) };
            var rbLast = new RadioButton { Content = "Сүүлийн савааноос", GroupName = "from", IsChecked = o.FromLast, Margin = new Thickness(0, 2, 0, 2) };
            var fromP = new WrapPanel(); fromP.Children.Add(rbFirst); fromP.Children.Add(rbLast);
            right.Children.Add(BbTheme.Card("Хэсэглэл эхлэх", fromP));
            var rbShort = new RadioButton { Content = "Хамгийн богино", GroupName = "len", IsChecked = o.Shortest, Margin = new Thickness(0, 2, 10, 2), ToolTip = "Хэсгийн бүх саваа хамгийн богиноор — бетоноос / тулгуураас гарахгүй (зөвлөмж)." };
            var rbStart = new RadioButton { Content = "Хэсгийн эхэнд", GroupName = "len", IsChecked = !o.Shortest && !o.AtEnd, Margin = new Thickness(0, 2, 10, 2), ToolTip = "Хэсгийн эхний савааны урт (хэсэглэлийн чигээр)." };
            var rbEnd = new RadioButton { Content = "Хэсгийн төгсгөлд", GroupName = "len", IsChecked = !o.Shortest && o.AtEnd, Margin = new Thickness(0, 2, 0, 2), ToolTip = "Хэсгийн сүүлийн савааны урт (хэсэглэлийн чигээр)." };
            var lenP = new WrapPanel(); lenP.Children.Add(rbShort); lenP.Children.Add(rbStart); lenP.Children.Add(rbEnd);
            right.Children.Add(BbTheme.Card("Хэсгийн урт", lenP, null, 0));
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
            body.Children.Add(grid);

            // Урьдчилсан зураг (эхний олонлог): саарал = одоогийн, өнгөт = шинэ хэсгүүд.
            var canvas = new Canvas { Width = 584, Height = 260, Background = Brushes.White, ClipToBounds = true };
            var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = BbTheme.Text };
            var pv = new StackPanel();
            pv.Children.Add(new Border { BorderBrush = BbTheme.Line, BorderThickness = new Thickness(1), Child = canvas });
            pv.Children.Add(info);
            body.Children.Add(BbTheme.Card("Урьдчилсан зураг" + (sets.Count > 1 ? " (эхний олонлог; нийт " + sets.Count + ")" : ""), pv));

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
            var okB = new Button { Content = "OK", MinWidth = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var noB = new Button { Content = "Болих", MinWidth = 90, IsCancel = true };
            btns.Children.Add(okB); btns.Children.Add(noB);
            BbTheme.Buttons(btns, "OK");
            body.Children.Add(btns);

            Func<bool> read = () =>
            {
                o.ByNumber = rbNum.IsChecked == true;
                o.FromLast = rbLast.IsChecked == true;
                o.Shortest = rbShort.IsChecked == true;
                o.AtEnd = rbEnd.IsChecked == true;
                bool good = true;
                if (int.TryParse(tbNum.Text.Trim(), out int n) && n >= 1) o.Number = n; else if (o.ByNumber) good = false;
                if (double.TryParse(tbDiff.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0) o.MaxDiff = d; else if (!o.ByNumber) good = false;
                tbNum.IsEnabled = o.ByNumber; tbDiff.IsEnabled = !o.ByNumber;
                return good;
            };
            Action draw = () =>
            {
                bool good = read();
                okB.IsEnabled = good;
                canvas.Children.Clear();
                if (!good) { info.Text = "Тоо буруу байна."; return; }
                Draw(canvas, sets[0], o);
                int before = sets.Sum(b => 1), after = 0;
                double maxShort = 0, maxGrow = 0;
                foreach (var b in sets)
                {
                    var segs = BbRebarStagger.Segments(b.S, b.E, o);
                    after += segs.Count;
                    double[] loss = BbRebarStagger.Loss(b.S, b.E, segs);
                    maxShort = Math.Max(maxShort, loss[1]); maxGrow = Math.Max(maxGrow, loss[2]);
                }
                info.Text = before + " хувьсах олонлог → " + after + " тогтмол урттай олонлог.  Саваа хамгийн ихдээ " + maxShort.ToString("0") + " мм богиносно"
                    + (maxGrow > 0.5 ? ";  " + maxGrow.ToString("0") + " мм уртсана — тулгуур / бетоноос гарч болзошгүй (улаан)." : ".");
                info.Foreground = maxGrow > 0.5 ? Brushes.Firebrick : BbTheme.Text;
            };
            foreach (RadioButton rb in new[] { rbNum, rbDiff, rbFirst, rbLast, rbShort, rbStart, rbEnd }) rb.Checked += (s, e) => draw();
            tbNum.TextChanged += (s, e) => draw();
            tbDiff.TextChanged += (s, e) => draw();
            okB.Click += (s, e) => { if (read()) w.DialogResult = true; };

            w.Content = BbTheme.Frame(w, "Шатлах", "Урт нь хувьсах олонлогийг тогтмол урттай хэсгүүдэд хуваана — түүвэрт мөр цөөрч, бэлтгэл хялбарна.", body);
            w.Loaded += (s, e) => draw();
            return w;
        }

        /// <summary>Олонлогийн саваа: x = гол чигийн дагуу, y = хуваарилалтын чигийн дагуу (мм).</summary>
        static void Draw(Canvas cv, BbRebarStaggerGen.Bars b, BbStaggerOptions o)
        {
            int n = b.S.Length;
            var ys = new double[n];
            for (int k = 0; k < n; k++) ys[k] = b.Pts[k] == null ? double.NaN : b.Pts[k][0].DotProduct(b.Norm) * 304.8;
            var idx = Enumerable.Range(0, n).Where(k => !double.IsNaN(b.S[k])).ToList();
            if (idx.Count == 0) return;
            double x0 = idx.Min(k => b.S[k]), x1 = idx.Max(k => b.E[k]), y0 = idx.Min(k => ys[k]), y1 = idx.Max(k => ys[k]);
            double m = 18, W = cv.Width - 2 * m, H = cv.Height - 2 * m;
            double sc = Math.Min(W / Math.Max(1, x1 - x0), H / Math.Max(1, y1 - y0));
            double ox = m + (W - (x1 - x0) * sc) / 2, oy = m + (H - (y1 - y0) * sc) / 2;
            Func<double, double> X = v => ox + (v - x0) * sc;
            Func<double, double> Y = v => cv.Height - (oy + (v - y0) * sc);
            double thin = Math.Max(1, Math.Min(3, 200 * sc * 0.35));
            var grey = new SolidColorBrush(Color.FromRgb(0xC9, 0xD1, 0xDB));
            foreach (int k in idx)
                cv.Children.Add(new Line { X1 = X(b.S[k]), X2 = X(b.E[k]), Y1 = Y(ys[k]), Y2 = Y(ys[k]), Stroke = grey, StrokeThickness = thin + 3 });
            List<BbStaggerSegment> segs = BbRebarStagger.Segments(b.S, b.E, o);
            for (int gi = 0; gi < segs.Count; gi++)
            {
                BbStaggerSegment g = segs[gi];
                var br = new SolidColorBrush(Palette[gi % Palette.Length]);
                for (int k = g.First; k <= g.Last; k++)
                {
                    if (double.IsNaN(ys[k])) continue;
                    cv.Children.Add(new Line { X1 = X(g.S), X2 = X(g.E), Y1 = Y(ys[k]), Y2 = Y(ys[k]), Stroke = br, StrokeThickness = thin });
                    // Анхныхаас уртсаж байгаа хэсэг — улаан.
                    if (g.S < b.S[k] - 0.5) cv.Children.Add(new Line { X1 = X(g.S), X2 = X(b.S[k]), Y1 = Y(ys[k]), Y2 = Y(ys[k]), Stroke = Brushes.Red, StrokeThickness = thin + 1 });
                    if (g.E > b.E[k] + 0.5) cv.Children.Add(new Line { X1 = X(b.E[k]), X2 = X(g.E), Y1 = Y(ys[k]), Y2 = Y(ys[k]), Stroke = Brushes.Red, StrokeThickness = thin + 1 });
                }
                // Хэсгийн шошго: савааны тоо ба урт.
                double yl = (Y(ys[g.First]) + Y(ys[g.Last])) / 2;
                var lbl = new TextBlock { Text = g.Count + "×" + (g.E - g.S).ToString("0"), FontSize = 10, Foreground = br, Background = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)) };
                Canvas.SetLeft(lbl, Math.Min(cv.Width - 60, X(g.E) + 4 > cv.Width - 60 ? X(g.S) - 60 : X(g.E) + 4));
                Canvas.SetTop(lbl, yl - 7);
                cv.Children.Add(lbl);
            }
        }
    }
}
