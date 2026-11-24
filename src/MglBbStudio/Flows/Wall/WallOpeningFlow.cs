using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.Core;
using MglBb.Flows;
using MglBb.RevitSide;
using Grid = System.Windows.Controls.Grid;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using CheckBox = System.Windows.Controls.CheckBox;
using Line = System.Windows.Shapes.Line;
using Rectangle = System.Windows.Shapes.Rectangle;
using WColor = System.Windows.Media.Color;
using ToggleButton = System.Windows.Controls.Primitives.ToggleButton;

namespace MglBb.WallRebar
{
    /// <summary>
    /// «Нүхний арматур» — хэрэглэгч 2026-11-24: Naviate «Opening Reinforcement» шиг арматурчлах функц.  Хана, хаалга, цонх, нүх (Opening) сонгоод
    /// нээлхийн тал (1 дээд, 2 баруун, 3 доод, 4 зүүн), хийцийн П саваа, үндсэн саваа, диагональ саваагаар арматурлана.  Нэрлэсэн тохиргоонууд
    /// %APPDATA%\MGL\BbStudio\wall-opening-presets.txt-д.  Цонх «Хэрэглэх», «Арматур устгах», «Сонгох»-ийн дараа дахин нээгдэж үр дүнгээ харуулна.
    /// Тохиргоо арматурт хадгалагдаж, ханыг «Ханын арматур»-аар дахин үүсгэхэд тэр нээлхийд дахин хэрэглэгдэнэ.
    /// </summary>
    internal static class WallOpeningFlow
    {
        private const string Title = "MGL ББ — Нүхний арматур";
        /// <summary>Туршилт (gate «ui:cmd=wallopening;shot=файл»): цонх зурагдмагц PNG болгон хадгалаад хаагдана.</summary>
        internal static string ShotPath;
        static string PresetPath => System.IO.Path.Combine(Paths.Root, "wall-opening-presets.txt");

        sealed class PickFilter : ISelectionFilter
        {
            public bool AllowElement(Element e)
            {
                if (e is Wall w) return BbPlates.IsWallHost(w);
                if (e is Opening op) return op.Host is Wall;
                if (e is FamilyInstance fi) return fi.Host is Wall && (fi.Category?.Id.Value == (long)BuiltInCategory.OST_Doors || fi.Category?.Id.Value == (long)BuiltInCategory.OST_Windows || fi.Category?.Id.Value == (long)BuiltInCategory.OST_GenericModel);
                return false;
            }
            public bool AllowReference(Reference r, XYZ p) { return false; }
        }

        enum Act { Close, Apply, Delete, Pick }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var notes = new List<string>();
            List<BbWallOpeningRebar.Target> targets = BbWallOpeningRebar.Resolve(doc, uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).Where(x => x != null), notes);
            List<BbWallOpeningSettings> presets = BbWallOpeningSettings.LoadPresets(PresetPath, out string last);
            BbWallOpeningSettings cur = presets.FirstOrDefault(x => x.Name == last) ?? presets[0];
            string status = targets.Count > 0 ? targets.Count + " нээлхий сонгогдсон." : "Хана, хаалга, цонх эсвэл нүх (Opening) сонгоно уу — «Сонгох».";
            if (notes.Count > 0) status += "  " + string.Join("  ", notes.Distinct().Take(3));
            bool any = false;
            for (int guard = 0; guard < 200; guard++)
            {
                Act act = Show(uidoc, presets, ref cur, targets, status);
                BbWallOpeningSettings.SavePresets(PresetPath, presets, cur.Name);
                if (act == Act.Close) break;
                if (act == Act.Pick)
                {
                    try
                    {
                        IList<Reference> refs = uidoc.Selection.PickObjects(ObjectType.Element, new PickFilter(), "Нээлхийтэй хана, хаалга, цонх эсвэл нүх сонгоод «Finish» дарна уу");
                        notes.Clear();
                        targets = BbWallOpeningRebar.Resolve(doc, refs.Select(r => doc.GetElement(r)).Where(x => x != null), notes);
                        status = targets.Count + " нээлхий сонгогдсон." + (notes.Count > 0 ? "  " + string.Join("  ", notes.Distinct().Take(3)) : "");
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { status = "Сонголт цуцлагдсан — өмнөх " + targets.Count + " нээлхий хэвээр."; }
                    continue;
                }
                if (targets.Count == 0) { status = "Нээлхий сонгоогүй байна — «Сонгох»."; continue; }
                var o = new BbBeamRebarGen.Outcome();
                List<string> lines;
                using (var t = new Transaction(doc, act == Act.Apply ? "MGL ББ: нүхний арматур" : "MGL ББ: нүхний арматур устгах"))
                {
                    t.Start();
                    FlowCommon.Swallow(t);
                    try { lines = BbWallOpeningRebar.Apply(doc, targets, act == Act.Apply ? cur : null, o); }
                    catch (Exception ex) { t.RollBack(); status = "Алдаа: " + ex.Message; continue; }
                    TransactionStatus st = t.Commit();
                    if (st != TransactionStatus.Committed) { status = "Хадгалагдсангүй (" + st + ") — өөр хэрэглэгч эзэмшиж байж магадгүй."; continue; }
                }
                any = true;
                // Ажлын хуудасны (ханын тэмдэг) Partition-ын нууцлал / дугаар хэвээр.  Тэмдэглэлүүдээс дугаарлалтын мөрийг хасна.
                status = (act == Act.Apply ? "Хэрэглэв: " : "Устгав: ") + o.Created + " олонлог үүсгэв, " + o.Deleted + " устгав" + (o.Failed > 0 ? ", " + o.Failed + " бүтэлгүй" : "") + ".\n"
                         + string.Join("\n", lines.Take(8)) + (o.Notes.Count > 0 ? "\n" + string.Join("\n", o.Notes.Where(x => x.IndexOf("позиц ", StringComparison.Ordinal) < 0).Distinct().Take(6)) : "");
            }
            return any ? Result.Succeeded : Result.Cancelled;
        }

        // ---------- Цонх ----------

        static readonly string[] Dias = { "Авто", "8", "10", "12", "14", "16", "18", "20", "22", "25", "28", "32" };
        static readonly string[] Hooks = { "Байхгүй", "90°", "135°", "180°" };
        static readonly int[] HookDeg = { 0, 90, 135, 180 };

        static TextBox Box(string text, double width = 56) { return new TextBox { Text = text, Width = width, Padding = new Thickness(3, 2, 3, 2), VerticalAlignment = VerticalAlignment.Center }; }
        static ComboBox Combo(IEnumerable<string> items, int sel, double width = 110)
        {
            var c = new ComboBox { Width = width, VerticalAlignment = VerticalAlignment.Center };
            foreach (string s in items) c.Items.Add(s);
            c.SelectedIndex = Math.Max(0, Math.Min(c.Items.Count - 1, sel));
            return c;
        }
        static int DiaIndex(int d) { int i = Array.IndexOf(Dias, d.ToString()); return d <= 0 || i < 0 ? 0 : i; }
        static int DiaOf(ComboBox c) { return c.SelectedIndex <= 0 ? 0 : int.Parse(Dias[c.SelectedIndex]); }
        static string F(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        static bool Num(TextBox t, out double v) { return double.TryParse((t.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v); }

        /// <summary>Шошго + удирдлагуудын мөр.</summary>
        static Grid Rows(params Tuple<string, UIElement>[] rows)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < rows.Length; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = new TextBlock { Text = rows[i].Item1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 8, 3) };
                Grid.SetRow(l, i); g.Children.Add(l);
                var e = rows[i].Item2 as FrameworkElement;
                if (e != null) { e.Margin = new Thickness(0, 3, 0, 3); e.HorizontalAlignment = HorizontalAlignment.Left; }
                Grid.SetRow(rows[i].Item2, i); Grid.SetColumn(rows[i].Item2, 1); g.Children.Add(rows[i].Item2);
            }
            return g;
        }
        static Tuple<string, UIElement> R(string label, params UIElement[] els)
        {
            if (els.Length == 1) return Tuple.Create(label, els[0]);
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (UIElement e in els) { if (e is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 6, 0); sp.Children.Add(e); }
            return Tuple.Create(label, (UIElement)sp);
        }
        static TextBlock T(string s, bool muted = false) { return new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center, Foreground = muted ? BbTheme.Muted : BbTheme.Text }; }

        /// <summary>Жижиг тайлбар зураг: нээлхий (саарал хүрээ) + саваанууд.</summary>
        static Canvas Sketch(string kind)
        {
            var cv = new Canvas { Width = 110, Height = 84, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
            var wall = new Rectangle { Width = 110, Height = 84, Fill = new SolidColorBrush(WColor.FromRgb(0xF1, 0xF4, 0xF8)), Stroke = BbTheme.Line };
            cv.Children.Add(wall);
            var hole = new Rectangle { Width = 40, Height = 30, Fill = Brushes.White, Stroke = BbTheme.Muted, StrokeThickness = 1.2 };
            Canvas.SetLeft(hole, 35); Canvas.SetTop(hole, 27); cv.Children.Add(hole);
            var red = new SolidColorBrush(WColor.FromRgb(0xC6, 0x28, 0x28));
            Action<double, double, double, double> L = (x0, y0, x1, y1) => cv.Children.Add(new Line { X1 = x0, Y1 = y0, X2 = x1, Y2 = y1, Stroke = red, StrokeThickness = 1.6 });
            if (kind == "main")
            {
                L(10, 22, 100, 22); L(10, 18, 100, 18); L(10, 62, 100, 62); L(10, 66, 100, 66);
                L(30, 6, 30, 78); L(26, 6, 26, 78); L(80, 6, 80, 78); L(84, 6, 84, 78);
            }
            else if (kind == "diag")
            {
                L(18, 30, 38, 10); L(72, 10, 92, 30); L(18, 54, 38, 74); L(72, 74, 92, 54);
            }
            else
            {
                // П саваа: хажуу ба дээд / доод ирмэгт.
                foreach (double y in new[] { 34.0, 44, 54 }) { L(12, y - 2, 32, y - 2); L(32, y - 2, 32, y + 2); L(32, y + 2, 12, y + 2); L(98, y - 2, 78, y - 2); L(78, y - 2, 78, y + 2); L(78, y + 2, 98, y + 2); }
                foreach (double x in new[] { 45.0, 55, 65 }) { L(x - 2, 8, x - 2, 24); L(x - 2, 24, x + 2, 24); L(x + 2, 24, x + 2, 8); L(x - 2, 76, x - 2, 60); L(x - 2, 60, x + 2, 60); L(x + 2, 60, x + 2, 76); }
            }
            return cv;
        }

        static Act Show(UIDocument uidoc, List<BbWallOpeningSettings> presets, ref BbWallOpeningSettings cur, List<BbWallOpeningRebar.Target> targets, string status)
        {
            var w = new Window { Title = Title, Width = 880, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize };
            var body = new StackPanel { Margin = new Thickness(14) };

            // Тохиргооны мөр.
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            var setBox = new ComboBox { Width = 240, IsEditable = true, VerticalAlignment = VerticalAlignment.Center };
            foreach (var p in presets) setBox.Items.Add(p.Name);
            setBox.Text = cur.Name;
            var bSave = new Button { Content = "Хадгалах", Margin = new Thickness(8, 0, 0, 0) };
            var bDel = new Button { Content = "Тохиргоо устгах", Margin = new Thickness(6, 0, 0, 0) };
            top.Children.Add(T("Тохиргоо")); top.Children.Add(new Border { Width = 8 }); top.Children.Add(setBox); top.Children.Add(bSave); top.Children.Add(bDel);
            body.Children.Add(BbTheme.Card(null, top));

            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new StackPanel(); var right = new StackPanel();
            Grid.SetColumn(left, 0); Grid.SetColumn(right, 2);
            cols.Children.Add(left); cols.Children.Add(right);
            body.Children.Add(cols);

            // Нээлхийн тал: 1 дээд, 2 баруун, 3 доод, 4 зүүн; голын товч = бүгдийг асаах / унтраах.
            var side = new ToggleButton[4];
            var sg = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
            for (int i = 0; i < 3; i++) { sg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) }); sg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) }); }
            int[][] at = { new[] { 0, 1 }, new[] { 1, 2 }, new[] { 2, 1 }, new[] { 1, 0 } };     // {мөр, багана}
            for (int i = 0; i < 4; i++)
            {
                side[i] = new ToggleButton { Content = (i + 1).ToString(), Margin = new Thickness(3), FontWeight = FontWeights.SemiBold, ToolTip = new[] { "Дээд ирмэг", "Баруун ирмэг (ханын төгсгөлийн тал)", "Доод ирмэг (хаалганд алгасна)", "Зүүн ирмэг (ханын эхлэлийн тал)" }[i] };
                var ti = side[i];
                ti.Checked += (s, e) => { ti.Background = BbTheme.AccentSoft; ti.BorderBrush = BbTheme.Accent; };
                ti.Unchecked += (s, e) => { ti.Background = Brushes.White; ti.BorderBrush = BbTheme.Line; };
                ti.IsChecked = !cur.Sides[i]; ti.IsChecked = cur.Sides[i];
                Grid.SetRow(ti, at[i][0]); Grid.SetColumn(ti, at[i][1]); sg.Children.Add(ti);
            }
            var allBtn = new Button { Content = "⇄", Margin = new Thickness(3), ToolTip = "Бүх талыг асаах / унтраах" };
            allBtn.Click += (s, e) => { bool on = side.Any(x => x.IsChecked != true); foreach (var x in side) x.IsChecked = on; };
            Grid.SetRow(allBtn, 1); Grid.SetColumn(allBtn, 1); sg.Children.Add(allBtn);
            left.Children.Add(BbTheme.Card("Нээлхийн тал", sg));

            // Хийцийн саваа.
            var cOn = new CheckBox { Content = "Хийцийн (П) саваа тавих", IsChecked = cur.ConsOn, Margin = new Thickness(0, 0, 0, 4) };
            var cL = Box(F(cur.ConsL)); var cD = Combo(Dias, DiaIndex(cur.ConsD), 80);
            var cShape = Combo(new[] { "П (U)", "C (дэгээтэй)" }, cur.ConsShape == "C" ? 1 : 0, 130);
            var cH0 = Combo(Hooks, Array.IndexOf(HookDeg, cur.HookStart), 90); var cH1 = Combo(Hooks, Array.IndexOf(HookDeg, cur.HookEnd), 90);
            var cS = Box(F(cur.ConsStep));
            var consPanel = new StackPanel();
            consPanel.Children.Add(Sketch("cons"));
            consPanel.Children.Add(cOn);
            consPanel.Children.Add(Rows(R("Хөлийн урт L", cL, T("мм (0 = зоолтын урт lan)", true)), R("Диаметр", cD, T("Авто = торны Ø, ≤ 16", true)), R("Хэлбэр", cShape), R("Дэгээ: эхлэл", cH0),
                                        R("Дэгээ: төгсгөл", cH1), R("Алхам", cS, T("мм", true))));
            left.Children.Add(BbTheme.Card("Хийцийн саваа (ирмэг битүүлэх)", consPanel));

            // Үндсэн саваа.
            var mOn = new CheckBox { Content = "Үндсэн саваа тавих", IsChecked = cur.MainOn, Margin = new Thickness(0, 0, 0, 4) };
            var mD = Combo(Dias, DiaIndex(cur.MainD), 80); var mL1 = Box(F(cur.MainL1)); var mL2 = Box(F(cur.MainL2));
            var mEq = new CheckBox { Content = "=", IsChecked = Math.Abs(cur.MainL1 - cur.MainL2) < 1e-6, ToolTip = "L2 = L1", VerticalAlignment = VerticalAlignment.Center };
            var mN = Box(cur.MainCount.ToString(), 40); var mS = Box(F(cur.MainStep));
            mL1.TextChanged += (s, e) => { if (mEq.IsChecked == true) mL2.Text = mL1.Text; };
            mEq.Checked += (s, e) => { mL2.Text = mL1.Text; mL2.IsEnabled = false; }; mEq.Unchecked += (s, e) => mL2.IsEnabled = true;
            mL2.IsEnabled = mEq.IsChecked != true;
            var mainPanel = new StackPanel();
            mainPanel.Children.Add(Sketch("main"));
            mainPanel.Children.Add(mOn);
            mainPanel.Children.Add(Rows(R("Диаметр", mD, T("Авто = торноос +1 шат", true)), R("L1", mL1, T("× Φ", true), mEq), R("L2", mL2, T("× Φ", true)), R("Ширхэг (нүүр бүрд)", mN), R("Алхам", mS, T("мм", true))));
            right.Children.Add(BbTheme.Card("Үндсэн саваа (ирмэгийн дагуу, булангаас L1 / L2)", mainPanel));

            // Диагональ саваа.
            var dOn = new CheckBox { Content = "Диагональ саваа тавих (булан бүрд 45°)", IsChecked = cur.DiagOn, Margin = new Thickness(0, 0, 0, 4) };
            var dD = Combo(Dias, DiaIndex(cur.DiagD), 80); var dL1 = Box(F(cur.DiagL1)); var dL2 = Box(F(cur.DiagL2));
            var dEq = new CheckBox { Content = "=", IsChecked = Math.Abs(cur.DiagL1 - cur.DiagL2) < 1e-6, ToolTip = "L2 = L1", VerticalAlignment = VerticalAlignment.Center };
            var dN = Box(cur.DiagCount.ToString(), 40); var dS = Box(F(cur.DiagStep));
            dL1.TextChanged += (s, e) => { if (dEq.IsChecked == true) dL2.Text = dL1.Text; };
            dEq.Checked += (s, e) => { dL2.Text = dL1.Text; dL2.IsEnabled = false; }; dEq.Unchecked += (s, e) => dL2.IsEnabled = true;
            dL2.IsEnabled = dEq.IsChecked != true;
            var diagPanel = new StackPanel();
            diagPanel.Children.Add(Sketch("diag"));
            diagPanel.Children.Add(dOn);
            diagPanel.Children.Add(Rows(R("Диаметр", dD, T("Авто = торноос +1 шат", true)), R("L1", dL1, T("× Φ", true), dEq), R("L2", dL2, T("× Φ", true)), R("Ширхэг (булан бүрд)", dN), R("Алхам", dS, T("мм", true))));
            right.Children.Add(BbTheme.Card("Диагональ саваа", diagPanel));

            // Төлөв + товчнууд.
            var stText = new TextBlock { Text = status, TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Text };
            var tgt = new TextBlock { Text = targets.Count == 0 ? "" : string.Join("\n", targets.Take(6).Select(x => "• " + x.Label)) + (targets.Count > 6 ? "\n… +" + (targets.Count - 6) : ""), Foreground = BbTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            var stPanel = new StackPanel(); stPanel.Children.Add(stText); stPanel.Children.Add(tgt);
            body.Children.Add(BbTheme.Card("Төлөв", stPanel));
            var btns = new DockPanel { LastChildFill = false };
            var bPick = new Button { Content = "Сонгох", Margin = new Thickness(0, 0, 6, 0) };
            var bRemove = new Button { Content = "Арматур устгах", Margin = new Thickness(0, 0, 6, 0), IsEnabled = targets.Count > 0 };
            var bApply = new Button { Content = "Хэрэглэх", IsDefault = true, Margin = new Thickness(0, 0, 6, 0), IsEnabled = targets.Count > 0 };
            var bClose = new Button { Content = "Хаах", IsCancel = true };
            DockPanel.SetDock(bPick, Dock.Left); DockPanel.SetDock(bRemove, Dock.Left);
            DockPanel.SetDock(bClose, Dock.Right); DockPanel.SetDock(bApply, Dock.Right);
            btns.Children.Add(bPick); btns.Children.Add(bRemove); btns.Children.Add(bClose); btns.Children.Add(bApply);
            foreach (Button b in new[] { bPick, bRemove, bApply, bClose, bSave, bDel }) BbTheme.Button(b, b == bApply);
            body.Children.Add(btns);
            body.Children.Add(new TextBlock
            {
                Text = "Хэрэглэх: сонгосон нээлхий бүрийн өмнөх хүчитгэлийг (автомат ба гарын) сольж тавина, тохиргоо арматурт хадгалагдаж ханыг дахин үүсгэхэд хэрэглэгдэнэ.  "
                     + "Тал 1 дээд, 2 баруун, 3 доод, 4 зүүн — ханын тэнхлэгийн чигээр.  Хаалганы доод ирмэг алгасна.  Багана ба нээлхийн хоорондох нарийн хэсэгт П савааны хөл баганад зоогдоно.",
                TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Muted, Margin = new Thickness(0, 8, 0, 0), FontSize = 11,
            });
            w.Content = BbTheme.Frame(w, "Нүхний арматур", "Хаалга, цонх, нүхний хүчитгэл — тал, хийцийн П, үндсэн ба диагональ саваа", body);
            try { new System.Windows.Interop.WindowInteropHelper(w).Owner = uidoc.Application.MainWindowHandle; } catch { }

            // Тохиргоог удирдлагуудаас уншина; алдаатай бол мессеж, null.
            Func<string, BbWallOpeningSettings> Read = name =>
            {
                var s = new BbWallOpeningSettings { Name = (name ?? "").Trim().Length > 0 ? name.Trim() : "Тохиргоо" };
                for (int i = 0; i < 4; i++) s.Sides[i] = side[i].IsChecked == true;
                s.ConsOn = cOn.IsChecked == true; s.ConsD = DiaOf(cD); s.ConsShape = cShape.SelectedIndex == 1 ? "C" : "U";
                s.HookStart = HookDeg[Math.Max(0, cH0.SelectedIndex)]; s.HookEnd = HookDeg[Math.Max(0, cH1.SelectedIndex)];
                s.MainOn = mOn.IsChecked == true; s.MainD = DiaOf(mD);
                s.DiagOn = dOn.IsChecked == true; s.DiagD = DiaOf(dD);
                if (!Num(cL, out s.ConsL) || !Num(cS, out s.ConsStep) || !Num(mL1, out s.MainL1) || !Num(mL2, out s.MainL2) || !Num(mS, out s.MainStep)
                    || !Num(dL1, out s.DiagL1) || !Num(dL2, out s.DiagL2) || !Num(dS, out s.DiagStep) || !int.TryParse(mN.Text.Trim(), out s.MainCount) || !int.TryParse(dN.Text.Trim(), out s.DiagCount))
                { MessageBox.Show(w, "Тоон утга буруу байна.", Title); return null; }
                string err = s.Validate();
                if (err != null) { MessageBox.Show(w, err, Title); return null; }
                return s;
            };
            Action<BbWallOpeningSettings> Load = s =>
            {
                for (int i = 0; i < 4; i++) side[i].IsChecked = s.Sides[i];
                cOn.IsChecked = s.ConsOn; cL.Text = F(s.ConsL); cD.SelectedIndex = DiaIndex(s.ConsD); cShape.SelectedIndex = s.ConsShape == "C" ? 1 : 0;
                cH0.SelectedIndex = Math.Max(0, Array.IndexOf(HookDeg, s.HookStart)); cH1.SelectedIndex = Math.Max(0, Array.IndexOf(HookDeg, s.HookEnd)); cS.Text = F(s.ConsStep);
                mOn.IsChecked = s.MainOn; mD.SelectedIndex = DiaIndex(s.MainD); mEq.IsChecked = Math.Abs(s.MainL1 - s.MainL2) < 1e-6; mL1.Text = F(s.MainL1); mL2.Text = F(s.MainL2); mN.Text = s.MainCount.ToString(); mS.Text = F(s.MainStep);
                dOn.IsChecked = s.DiagOn; dD.SelectedIndex = DiaIndex(s.DiagD); dEq.IsChecked = Math.Abs(s.DiagL1 - s.DiagL2) < 1e-6; dL1.Text = F(s.DiagL1); dL2.Text = F(s.DiagL2); dN.Text = s.DiagCount.ToString(); dS.Text = F(s.DiagStep);
            };
            setBox.SelectionChanged += (s, e) =>
            {
                if (setBox.SelectedIndex >= 0 && setBox.SelectedIndex < presets.Count) Load(presets[setBox.SelectedIndex]);
            };
            BbWallOpeningSettings result = cur;
            bSave.Click += (s, e) =>
            {
                BbWallOpeningSettings x = Read(setBox.Text);
                if (x == null) return;
                int i = presets.FindIndex(p => p.Name == x.Name);
                if (i >= 0) presets[i] = x; else { presets.Add(x); setBox.Items.Add(x.Name); }
                result = x;
                BbWallOpeningSettings.SavePresets(PresetPath, presets, x.Name);
            };
            bDel.Click += (s, e) =>
            {
                string nm = (setBox.Text ?? "").Trim();
                int i = presets.FindIndex(p => p.Name == nm);
                if (i < 0 || presets.Count <= 1) { MessageBox.Show(w, presets.Count <= 1 ? "Сүүлийн тохиргоог устгахгүй." : "«" + nm + "» тохиргоо алга.", Title); return; }
                presets.RemoveAt(i); setBox.Items.RemoveAt(i);
                setBox.SelectedIndex = 0;
                result = presets[0];
            };
            Act act = Act.Close;
            Action<Act> Done = a =>
            {
                if (a == Act.Apply)
                {
                    BbWallOpeningSettings x = Read(setBox.Text);
                    if (x == null) return;
                    // Нэрлэсэн тохиргоог шинэчилнэ (одоогийн утгаар).
                    int i = presets.FindIndex(p => p.Name == x.Name);
                    if (i >= 0) presets[i] = x; else presets.Add(x);
                    result = x;
                }
                act = a;
                w.Close();
            };
            bApply.Click += (s, e) => Done(Act.Apply);
            bRemove.Click += (s, e) =>
            {
                if (MessageBox.Show(w, targets.Count + " нээлхийн хүчитгэлийг (автомат ба гарын) устгах уу?  Ханыг «Ханын арматур»-аар дахин үүсгэвэл автомат хүчитгэл буцаж үүснэ.", Title, MessageBoxButton.OKCancel) == MessageBoxResult.OK)
                    Done(Act.Delete);
            };
            bPick.Click += (s, e) => { BbWallOpeningSettings x = Read(setBox.Text); if (x != null) result = x; act = Act.Pick; w.Close(); };
            if (ShotPath != null)
            {
                string shot = ShotPath;
                w.ContentRendered += (s, e) =>
                {
                    try
                    {
                        var fe = (FrameworkElement)w.Content;
                        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(fe.ActualWidth * 1.5), (int)Math.Ceiling(fe.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
                        rtb.Render(fe);
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                        using (var fs = File.Create(shot)) enc.Save(fs);
                    }
                    catch { }
                    w.Close();
                };
            }
            w.ShowDialog();
            cur = result;
            return ShotPath != null ? Act.Close : act;
        }
    }
}
