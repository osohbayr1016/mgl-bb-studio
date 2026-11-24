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
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;
using Color = System.Windows.Media.Color;
using Line = System.Windows.Shapes.Line;
using Grid = System.Windows.Controls.Grid;
using TextBox = System.Windows.Controls.TextBox;
using CheckBox = System.Windows.Controls.CheckBox;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace MglBb.Flows
{
    /// <summary>
    /// «Нүхний хүчитгэл (хучилт)» товч (хэрэглэгч 2026-11-24, ОРӨ «Армирование плит → Обрамление отверстий»): хучилт(ууд)-ын нээлхийг өөрөө танин
    /// жагсааж, урьдчилсан зурагтай; нээлхий бүрийг сонгож хүрээлэх шулуун ба П саваа тавина.  Хучилт бүр тусдаа (нэгний алдаа бусдыг буцаахгүй).
    /// </summary>
    internal static class SlabOpeningFlow
    {
        const string Title = "MGL ББ — Нүхний хүчитгэл (хучилт)";
        static string LastPath => System.IO.Path.Combine(Paths.Root, "slab-opening-last.txt");
        static string PresetDir => System.IO.Path.Combine(Paths.Root, "slab-opening");

        sealed class FloorFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Floor;
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<Floor> floors = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<Floor>().ToList();
            if (floors.Count == 0)
            {
                try
                {
                    floors = uidoc.Selection.PickObjects(ObjectType.Element, new FloorFilter(), "Нүхтэй хучилт(ууд)-ыг сонгоод Finish дарна уу")
                        .Select(r => doc.GetElement(r)).OfType<Floor>().ToList();
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            }
            if (floors.Count == 0) return Result.Cancelled;
            BbOpeningFrameSettings st = Load();
            var slabs = floors.Select(f => BbSlabOpeningFrameGen.Read(doc, f, st.MinSide)).ToList();
            if (slabs.All(s => s.Holes.Count == 0))
            {
                TaskDialog.Show(Title, "Сонгосон хучилтад хүчитгэх нээлхий олдсонгүй.\n\n" + string.Join("\n", slabs.Where(s => s.Why != null).Select(s => "«" + s.Name + "»: " + s.Why)));
                return Result.Cancelled;
            }
            if (!Ask(slabs, st)) return Result.Cancelled;
            Save(st);

            var rep = new BbAnnoReport();
            int made = 0, failed = 0;
            using (var tg = new TransactionGroup(doc, "MGL ББ: нүхний хүчитгэл"))
            {
                tg.Start();
                foreach (var s in slabs)
                {
                    var holes = s.Holes.Where(h => h.On).ToList();
                    if (holes.Count == 0 || s.Why != null) continue;
                    BbIsolate.Run(doc, "нүхний хүчитгэл «" + s.Name + "»", BbElements.Slab, rep, () =>
                    {
                        using (var t = new Transaction(doc, "MGL ББ: нүхний хүчитгэл «" + s.Name + "»"))
                        {
                            t.Start();
                            FlowCommon.Swallow(t);
                            var o = BbSlabOpeningFrameGen.Generate(doc, s, holes, st);
                            t.Commit();
                            made += o.Created; failed += o.Failed;
                            rep.Notes.AddRange(o.Notes.Where(n => n.IndexOf("үүсгэж чадсангүй", StringComparison.Ordinal) >= 0 || n.IndexOf("багтсангүй", StringComparison.Ordinal) >= 0 || n.IndexOf("алгасав", StringComparison.Ordinal) >= 0));
                        }
                    });
                }
                tg.Assimilate();
            }
            // BB quiet dialogs: цэвэр дууссан бол цонхгүй.
            if (failed > 0 || rep.Notes.Count > 0)
                TaskDialog.Show(Title, "Үүсгэсэн " + made + (failed > 0 ? ", бүтэлгүй " + failed : "") + ".\n\n" + string.Join("\n", rep.Notes.Distinct().Take(25)));
            return Result.Succeeded;
        }

        static BbOpeningFrameSettings Load()
        {
            try { if (File.Exists(LastPath)) return BbOpeningFrameSettings.Load(File.ReadAllText(LastPath)); } catch { }
            return new BbOpeningFrameSettings();
        }

        static void Save(BbOpeningFrameSettings s)
        {
            try { Directory.CreateDirectory(Paths.Root); File.WriteAllText(LastPath, s.Save()); } catch { }
        }

        static bool Ask(List<BbSlabOpeningFrameGen.Slab> slabs, BbOpeningFrameSettings st)
        {
            // «Ачаалах» дарвал цонхыг шинэ тохиргоогоор дахин нээнэ (оруулах талбарууд тохиргоонд холбоотой).
            for (int guard = 0; guard < 20; guard++)
            {
                Window w = Make(slabs, st);
                bool ok = w.ShowDialog() == true;
                if ((w.Tag as string) == "reload") continue;
                return ok;
            }
            return false;
        }

        /// <summary>Цонхыг PNG болгоно (gate slabframeui — харуулахгүйгээр шалгах).</summary>
        internal static void Snapshot(List<BbSlabOpeningFrameGen.Slab> slabs, BbOpeningFrameSettings st, string png, int hole = 0)
        {
            Window w = Make(slabs, st, hole);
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

        static Window Make(List<BbSlabOpeningFrameGen.Slab> slabs, BbOpeningFrameSettings st, int startHole = 0)
        {
            var w = new Window { Title = Title, Width = 1080, Height = 760, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = new FontFamily("Segoe UI"), FontSize = 13 };
            var root = new DockPanel { Margin = new Thickness(12) };
            Action refresh = null;
            bool loading = true;

            // ── Доод мөр: сонголтууд + товчнууд ──
            var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            var cbBoth = new CheckBox { Content = "Шулуун саваа доод ба дээд үе хоёуланд", IsChecked = st.BothLayers, Margin = new Thickness(0, 0, 0, 3) };
            var cbDel = new CheckBox { Content = "Энэ нээлхийнүүдийн өмнө үүсгэсэн хүчитгэлийг устгаж шинээр хийх", IsChecked = st.DeleteOld };
            var opts = new StackPanel(); opts.Children.Add(cbBoth); opts.Children.Add(cbDel);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            var bSave = new Button { Content = "Хадгалах…", Margin = new Thickness(0, 0, 6, 0), ToolTip = "Тохиргоог нэрлэж хадгална" };
            var bLoad = new Button { Content = "Ачаалах…", Margin = new Thickness(0, 0, 14, 0), ToolTip = "Хадгалсан тохиргоог ачаална" };
            var bRun = new Button { Content = "Хүчитгэл хийх", MinWidth = 130, Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
            var bNo = new Button { Content = "Болих", MinWidth = 80, IsCancel = true };
            foreach (Button b in new[] { bSave, bLoad, bRun, bNo }) btns.Children.Add(b);
            BbTheme.Buttons(btns, "Хүчитгэл хийх");
            DockPanel.SetDock(btns, Dock.Right);
            bottom.Children.Add(btns);
            bottom.Children.Add(opts);
            root.Children.Add(bottom);

            // ── Зүүн: хучилт, нээлхийн жагсаалт ──
            var left = new DockPanel { Width = 270, Margin = new Thickness(0, 0, 10, 0) };
            DockPanel.SetDock(left, Dock.Left);
            var slabList = new ListBox { Height = 170, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            foreach (var s in slabs)
                slabList.Items.Add(new ListBoxItem { Content = new TextBlock { Text = "«" + s.Name + "»  t " + s.Thickness.ToString("0") + "  доод " + (s.BottomElev / 1000).ToString("0.00", CultureInfo.InvariantCulture) + "  · нээлхий " + s.Holes.Count + (s.Why != null ? "  ⚠ " + s.Why : ""), TextWrapping = TextWrapping.Wrap }, Tag = s });
            ScrollViewer.SetHorizontalScrollBarVisibility(slabList, ScrollBarVisibility.Disabled);
            var slabCard = BbTheme.Card("Хучилт (" + slabs.Count + ")", slabList, Dock.Top);
            left.Children.Add(slabCard);
            var holeList = new ListBox { HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var holeTools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var bAll = new Button { Content = "Бүгд", Margin = new Thickness(0, 0, 6, 0) };
            var bNone = new Button { Content = "Аль нь ч биш" };
            BbTheme.Button(bAll, false); BbTheme.Button(bNone, false);
            holeTools.Children.Add(bAll); holeTools.Children.Add(bNone);
            var holePanel = new DockPanel();
            DockPanel.SetDock(holeTools, Dock.Bottom);
            holePanel.Children.Add(holeTools);
            holePanel.Children.Add(holeList);
            left.Children.Add(BbTheme.Card("Сонгосон хучилтын нээлхий", holePanel, null, 0));
            root.Children.Add(left);

            // ── Баруун: урьдчилсан зураг + тохиргоо ──
            var right = new DockPanel();
            var canvas = new Canvas { Height = 250, Background = Brushes.White, ClipToBounds = true };
            var info = new TextBlock { Foreground = BbTheme.Muted, FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            var pv = new StackPanel();
            pv.Children.Add(new Border { BorderBrush = BbTheme.Line, BorderThickness = new Thickness(1), Child = canvas });
            pv.Children.Add(info);
            right.Children.Add(BbTheme.Card("Урьдчилсан зураг — улаан: сонгосон нээлхий, цэнхэр: доод үе, улбар шар: дээд үе, ногоон: П саваа", pv, Dock.Top));

            var cfg = new Grid();
            cfg.ColumnDefinitions.Add(new ColumnDefinition()); cfg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) }); cfg.ColumnDefinitions.Add(new ColumnDefinition());
            cfg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); cfg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Func<string, TextBox> tb = v => new TextBox { Text = v, Width = 70, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(0, 2, 0, 2), VerticalAlignment = VerticalAlignment.Center };
            Func<string[], UIElement[], Grid> form = (labels, inputs) =>
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                for (int i = 0; i < labels.Length; i++)
                {
                    g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var l = new TextBlock { Text = labels[i], VerticalAlignment = VerticalAlignment.Center, Foreground = BbTheme.Text };
                    Grid.SetRow(l, i); g.Children.Add(l);
                    Grid.SetRow(inputs[i], i); Grid.SetColumn(inputs[i], 1); g.Children.Add(inputs[i]);
                }
                return g;
            };
            var sUi = new List<Action>();      // UI → тохиргоо уншигчид
            Action<BbOpeningStraight, string, int, int> straightCard = (o, title, row, col) =>
            {
                var cb = new CheckBox { Content = "Хийх", IsChecked = o.Create, Margin = new Thickness(0, 0, 0, 4) };
                TextBox tOff = tb(o.Offset.ToString("0")), tD = tb(o.D.ToString()), tAn = tb(o.Anchor.ToString("0")), tRows = tb(o.Rows.ToString()), tRs = tb(o.RowStep.ToString("0"));
                var bAn = new Button { Content = "Зангуур тооцох (≈40d)", Margin = new Thickness(0, 4, 0, 2), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Зангуурын урт ≈ 40·d (A500, B25; СП 63.13330) — инженер шалгана." };
                BbTheme.Button(bAn, false);
                bAn.Click += (s2, e2) => { if (int.TryParse(tD.Text, out int dd) && dd > 0) tAn.Text = BbOpeningFrameSettings.AnchorFor(dd).ToString("0"); };
                var cbSh = new CheckBox { Content = "Үндсэн торны саваатай давхцвал зайлуулах", IsChecked = o.Shift, Margin = new Thickness(0, 4, 0, 0) };
                var sp = new StackPanel();
                sp.Children.Add(cb);
                sp.Children.Add(form(new[] { "Нээлхийгээс зай, мм", "Диаметр Ø, мм", "Зангуурын урт, мм", "Мөрийн тоо", "Мөр хоорондын зай, мм" }, new UIElement[] { tOff, tD, tAn, tRows, tRs }));
                sp.Children.Add(bAn); sp.Children.Add(cbSh);
                var card = BbTheme.Card(title, sp);
                Grid.SetRow(card, row); Grid.SetColumn(card, col); cfg.Children.Add(card);
                foreach (TextBox t in new[] { tOff, tD, tAn, tRows, tRs }) t.TextChanged += (s2, e2) => refresh?.Invoke();
                foreach (CheckBox c in new[] { cb, cbSh }) { c.Checked += (s2, e2) => refresh?.Invoke(); c.Unchecked += (s2, e2) => refresh?.Invoke(); }
                sUi.Add(() =>
                {
                    o.Create = cb.IsChecked == true; o.Shift = cbSh.IsChecked == true;
                    if (double.TryParse(tOff.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v1) && v1 >= 0) o.Offset = v1;
                    if (int.TryParse(tD.Text, out int v2) && v2 > 0) o.D = v2;
                    if (double.TryParse(tAn.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v3) && v3 >= 0) o.Anchor = v3;
                    if (int.TryParse(tRows.Text, out int v4) && v4 >= 1) o.Rows = Math.Min(v4, 10);
                    if (double.TryParse(tRs.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v5) && v5 > 0) o.RowStep = v5;
                });
            };
            Action<BbOpeningU, string, int, int> uCard = (o, title, row, col) =>
            {
                var cb = new CheckBox { Content = "Хийх (тэгш өнцөгт нээлхийд)", IsChecked = o.Create, Margin = new Thickness(0, 0, 0, 4) };
                TextBox tD = tb(o.D.ToString()), tS = tb(o.Step.ToString("0")), tL = tb(o.Leg.ToString("0"));
                var sp = new StackPanel();
                sp.Children.Add(cb);
                sp.Children.Add(form(new[] { "Диаметр Ø, мм", "Алхам, мм", "Хөлийн урт, мм" }, new UIElement[] { tD, tS, tL }));
                var card = BbTheme.Card(title, sp);
                Grid.SetRow(card, row); Grid.SetColumn(card, col); cfg.Children.Add(card);
                foreach (TextBox t in new[] { tD, tS, tL }) t.TextChanged += (s2, e2) => refresh?.Invoke();
                cb.Checked += (s2, e2) => refresh?.Invoke(); cb.Unchecked += (s2, e2) => refresh?.Invoke();
                sUi.Add(() =>
                {
                    o.Create = cb.IsChecked == true;
                    if (int.TryParse(tD.Text, out int v1) && v1 > 0) o.D = v1;
                    if (double.TryParse(tS.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v2) && v2 >= 50) o.Step = v2;
                    if (double.TryParse(tL.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v3) && v3 >= 100) o.Leg = v3;
                });
            };
            straightCard(st.SX, "Шулуун саваа — X чигт (нээлхийн доод / дээд талд)", 0, 0);
            straightCard(st.SY, "Шулуун саваа — Y чигт (нээлхийн зүүн / баруун талд)", 0, 2);
            uCard(st.UX, "П саваа — X чигт (зүүн / баруун нүүрэнд)", 1, 0);
            uCard(st.UY, "П саваа — Y чигт (доод / дээд нүүрэнд)", 1, 2);
            right.Children.Add(new ScrollViewer { Content = cfg, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            root.Children.Add(right);
            cbBoth.Checked += (s2, e2) => refresh?.Invoke(); cbBoth.Unchecked += (s2, e2) => refresh?.Invoke();

            Action read = () => { foreach (Action a in sUi) a(); st.BothLayers = cbBoth.IsChecked == true; st.DeleteOld = cbDel.IsChecked == true; };

            // Нээлхийн жагсаалт.
            Action fillHoles = () =>
            {
                holeList.Items.Clear();
                if (!(slabList.SelectedItem is ListBoxItem si) || !(si.Tag is BbSlabOpeningFrameGen.Slab s)) return;
                foreach (BbSlabHole h in s.Holes)
                {
                    var cb = new CheckBox { Content = h.Name, IsChecked = h.On, Tag = h, Margin = new Thickness(2) };
                    cb.Checked += (s2, e2) => { h.On = true; refresh?.Invoke(); };
                    cb.Unchecked += (s2, e2) => { h.On = false; refresh?.Invoke(); };
                    holeList.Items.Add(new ListBoxItem { Content = cb, Tag = h });
                }
                if (holeList.Items.Count > 0) holeList.SelectedIndex = Math.Min(Math.Max(0, startHole), holeList.Items.Count - 1);
                startHole = 0;
            };
            slabList.SelectionChanged += (s2, e2) => { fillHoles(); refresh?.Invoke(); };
            holeList.SelectionChanged += (s2, e2) => refresh?.Invoke();
            bAll.Click += (s2, e2) => { foreach (ListBoxItem it in holeList.Items) ((CheckBox)it.Content).IsChecked = true; };
            bNone.Click += (s2, e2) => { foreach (ListBoxItem it in holeList.Items) ((CheckBox)it.Content).IsChecked = false; };

            refresh = () =>
            {
                if (loading) return;
                read();
                canvas.Children.Clear();
                if (!(slabList.SelectedItem is ListBoxItem si) || !(si.Tag is BbSlabOpeningFrameGen.Slab s) || s.Outers.Count == 0) { info.Text = ""; return; }
                BbSlabHole sel = (holeList.SelectedItem as ListBoxItem)?.Tag as BbSlabHole;
                var warn = new List<string>();
                var bars = s.Holes.Where(h => h.On).SelectMany(h => s.Plan(h, st, warn)).ToList();
                Draw(canvas, s, sel, bars);
                int on = s.Holes.Count(h => h.On);
                info.Text = "Сонгосон нээлхий " + on + " / " + s.Holes.Count + " · шулуун саваа " + bars.Count(b => !b.U) + " · П саваа " + bars.Where(b => b.U).Sum(b => b.Count) + " ш"
                    + (warn.Count > 0 ? "\n⚠ " + string.Join("; ", warn.Distinct().Take(3)) : "");
            };

            bSave.Click += (s2, e2) =>
            {
                read();
                Directory.CreateDirectory(PresetDir);
                var dlg = new Microsoft.Win32.SaveFileDialog { InitialDirectory = PresetDir, Filter = "Нүхний хүчитгэлийн тохиргоо (*.txt)|*.txt", FileName = "нүхний хүчитгэл.txt", Title = "Тохиргоо хадгалах" };
                if (dlg.ShowDialog(w) == true) File.WriteAllText(dlg.FileName, st.Save());
            };
            bLoad.Click += (s2, e2) =>
            {
                Directory.CreateDirectory(PresetDir);
                var dlg = new Microsoft.Win32.OpenFileDialog { InitialDirectory = PresetDir, Filter = "Нүхний хүчитгэлийн тохиргоо (*.txt)|*.txt", Title = "Тохиргоо ачаалах" };
                if (dlg.ShowDialog(w) != true) return;
                BbOpeningFrameSettings ld = BbOpeningFrameSettings.Load(File.ReadAllText(dlg.FileName));
                st.SX = ld.SX; st.SY = ld.SY; st.UX = ld.UX; st.UY = ld.UY; st.BothLayers = ld.BothLayers; st.DeleteOld = ld.DeleteOld;
                w.Tag = "reload";
                w.Close();
            };
            bRun.Click += (s2, e2) => { read(); if (slabs.Any(s => s.Holes.Any(h => h.On))) w.DialogResult = true; };

            w.Content = BbTheme.Frame(w, "Нүхний хүчитгэл (хучилт)", "Хучилтын нээлхийг (тэгш өнцөгт, дугуй, ханын дэргэдэх ховил) өөрөө танина — нээлхийгээ сонгож хүрээлэх шулуун ба П саваа тавина.", root);
            w.Loaded += (s2, e2) => { loading = false; if (slabList.Items.Count > 0) slabList.SelectedIndex = Math.Max(0, slabs.FindIndex(x => x.Holes.Count > 0)); refresh(); };
            return w;
        }

        /// <summary>Хучилтын хүрээ, нээлхийнүүд, төлөвлөсөн саваа (локал мм).</summary>
        static void Draw(Canvas cv, BbSlabOpeningFrameGen.Slab s, BbSlabHole sel, List<BbOpeningBar> bars)
        {
            double W = cv.ActualWidth > 10 ? cv.ActualWidth : 760, H = cv.Height, m = 10;
            var all = s.Outers.SelectMany(l => l).ToList();
            double x0 = all.Min(q => q[0]), x1 = all.Max(q => q[0]), y0 = all.Min(q => q[1]), y1 = all.Max(q => q[1]);
            // Сонгосон нээлхий байвал түүнийг томруулж харуулна (хүрээ = нээлхий + 2.5 м).
            if (sel != null)
            {
                double pad = 2500;
                x0 = Math.Max(x0, sel.X0 - pad); x1 = Math.Min(x1, sel.X1 + pad); y0 = Math.Max(y0, sel.Y0 - pad); y1 = Math.Min(y1, sel.Y1 + pad);
            }
            double sc = Math.Min((W - 2 * m) / Math.Max(1, x1 - x0), (H - 2 * m) / Math.Max(1, y1 - y0));
            double ox = m + ((W - 2 * m) - (x1 - x0) * sc) / 2, oy = m + ((H - 2 * m) - (y1 - y0) * sc) / 2;
            Func<double, double> X = v => ox + (v - x0) * sc;
            Func<double, double> Y = v => H - (oy + (v - y0) * sc);
            Action<List<double[]>, Brush, Brush, double> poly = (l, stroke, fill, th) =>
            {
                var pg = new Polygon { Stroke = stroke, StrokeThickness = th, Fill = fill };
                foreach (double[] q in l) pg.Points.Add(new System.Windows.Point(X(q[0]), Y(q[1])));
                cv.Children.Add(pg);
            };
            foreach (var o in s.Outers) poly(o, BbTheme.Muted, new SolidColorBrush(Color.FromRgb(0xF3, 0xF6, 0xFA)), 1);
            foreach (var h in s.HoleLoops) poly(h, BbTheme.Muted, Brushes.White, 1);
            foreach (BbSlabHole h in s.Holes.Where(x => x.Notch)) poly(h.Loop, BbTheme.Muted, Brushes.White, 1);
            var blue = new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5)); var orange = new SolidColorBrush(Color.FromRgb(0xF5, 0x7C, 0x00)); var green = new SolidColorBrush(Color.FromRgb(0x2E, 0x9D, 0x48));
            foreach (BbOpeningBar b in bars)
            {
                if (!b.U)
                {
                    double c = b.C + (b.Top ? 25 : 0) * (b.AlongX ? 1 : 1);   // дээд үеийг бага зэрэг шилжүүлж харуулна
                    Line ln = b.AlongX ? new Line { X1 = X(b.A0), X2 = X(b.A1), Y1 = Y(c), Y2 = Y(c) } : new Line { X1 = X(c), X2 = X(c), Y1 = Y(b.A0), Y2 = Y(b.A1) };
                    ln.Stroke = b.Top ? orange : blue; ln.StrokeThickness = 1.6;
                    cv.Children.Add(ln);
                }
                else
                    for (int k = 0; k < b.Count; k++)
                    {
                        double c = b.C + k * b.Step;
                        Line ln = b.AlongX ? new Line { X1 = X(b.A0), X2 = X(b.A1), Y1 = Y(c), Y2 = Y(c) } : new Line { X1 = X(c), X2 = X(c), Y1 = Y(b.A0), Y2 = Y(b.A1) };
                        ln.Stroke = green; ln.StrokeThickness = 1.2;
                        cv.Children.Add(ln);
                    }
            }
            if (sel != null)
            {
                var r = new Rectangle { Width = Math.Max(2, (sel.X1 - sel.X0) * sc), Height = Math.Max(2, (sel.Y1 - sel.Y0) * sc), Stroke = Brushes.Red, StrokeThickness = 2 };
                Canvas.SetLeft(r, X(sel.X0)); Canvas.SetTop(r, Y(sel.Y1));
                cv.Children.Add(r);
            }
        }
    }
}
