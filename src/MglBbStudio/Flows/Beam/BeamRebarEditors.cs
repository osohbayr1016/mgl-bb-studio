using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using MglBb.Core;
using WLine = System.Windows.Shapes.Line;
using WRect = System.Windows.Shapes.Rectangle;

namespace MglBb.BeamRebar
{
    /// <summary>
    /// «nØd» арматурыг шивэхгүйгээр сонгох (Alpha BIM шиг, хэрэглэгч 2026-12-02 «хялбар болго»): тоо − / + , Ø жагсаалт, кодын нүд (туршлагатай
    /// хэрэглэгчид — хоёр тийш синхрон), «↺» = анхдагч.  Хоосон мөрт анхдагч (preset) утгыг саарлаар харуулна.
    /// </summary>
    internal sealed class BarPicker : DockPanel
    {
        readonly Func<string> _get;
        readonly Action<string> _set;
        readonly Func<BbBarSpec?> _eff;
        readonly TextBlock _n = new TextBlock { Width = 26, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        readonly ComboBox _d = new ComboBox { Width = 62, Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly TextBox _code = new TextBox { Width = 70, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Код: «6Ø25», «0» = байхгүй, хоосон = анхдагч.  Дээрх сонголттой синхрон." };
        readonly TextBlock _state = new TextBlock { Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), FontSize = 11 };
        bool _busy;
        /// <summary>Утга өөрчлөгдсөн (цонх урьдчилсан зургийг шинэчилнэ).</summary>
        public event Action Changed;
        /// <summary>Тоо нь «тал бүрд эгнээ» (хажуугийн арматур).</summary>
        public string Unit = "ш";

        public BarPicker(string label, Func<string> get, Action<string> set, Func<BbBarSpec?> effective, string tip = null)
        {
            _get = get; _set = set; _eff = effective;
            Margin = new Thickness(0, 2, 0, 2);
            LastChildFill = false;
            var lb = new TextBlock { Text = label, Width = 175, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
            Add(lb);
            Add(StepButton("−", -1));
            Add(_n);
            Add(StepButton("+", 1));
            Add(new TextBlock { Text = "  Ø", VerticalAlignment = VerticalAlignment.Center });
            foreach (int d in BbRebarCode.Diameters) _d.Items.Add(d);
            _d.SelectionChanged += (s, e) => { if (!_busy && _d.SelectedItem is int) Write(CurN(), (int)_d.SelectedItem); };
            Add(_d);
            Add(_code);
            _code.LostFocus += (s, e) => FromCode();
            _code.KeyDown += (s, e) => { if (e.Key == Key.Enter) { FromCode(); e.Handled = true; } };
            var reset = new Button { Content = "↺", Width = 24, Margin = new Thickness(4, 0, 0, 0), ToolTip = "Анхдагч (preset / LIRA / сурсан хэв маяг)", Padding = new Thickness(0) };
            reset.Click += (s, e) => { _set(""); Refresh(); Changed?.Invoke(); };
            Add(reset);
            Add(_state);
            Refresh();
        }

        void Add(UIElement e) { SetDock(e, Dock.Left); Children.Add(e); }

        Button StepButton(string t, int dir)
        {
            var b = new Button { Content = t, Width = 24, Height = 24, Padding = new Thickness(0), FontWeight = FontWeights.Bold };
            b.Click += (s, e) =>
            {
                int n = Math.Max(0, Math.Min(20, CurN() + dir));
                int d = _d.SelectedItem is int ? (int)_d.SelectedItem : 16;
                Write(n, d);
            };
            return b;
        }

        int CurN() { return int.TryParse(_n.Text, out int n) ? n : 0; }

        void Write(int n, int d)
        {
            _set(n <= 0 ? "0" : n + "Ø" + d);
            Refresh();
            Changed?.Invoke();
        }

        void FromCode()
        {
            if (_busy) return;
            string t = (_code.Text ?? "").Trim();
            if (t == (_get() ?? "").Trim()) return;
            if (t.Length > 0 && !BbBarSpecs.TryParse(t, out BbBarSpec _)) { _code.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0xE0)); return; }
            _code.ClearValue(BackgroundProperty);
            _set(t);
            Refresh();
            Changed?.Invoke();
        }

        public void Refresh()
        {
            _busy = true;
            try
            {
                string code = (_get() ?? "").Trim();
                _code.Text = code;
                _code.ClearValue(BackgroundProperty);
                BbBarSpec? s = null;
                bool own = code.Length > 0 && BbBarSpecs.TryParse(code, out BbBarSpec sp) && (s = sp) != null;
                if (!own) s = _eff?.Invoke();
                bool any = s.HasValue && s.Value.Any;
                _n.Text = s.HasValue ? (any ? s.Value.N.ToString() : "0") : "—";
                _d.SelectedItem = any ? (object)s.Value.D : null;
                Brush fg = own ? Brushes.Black : Brushes.Gray;
                _n.Foreground = fg;
                _d.Foreground = fg;
                _state.Text = own ? (any ? "" : "байхгүй") : s.HasValue ? "анхдагч" + (any ? "" : " — байхгүй") : "анхдагч — автомат";
            }
            finally { _busy = false; }
        }
    }

    /// <summary>Тоон утга − / + алхамтай (мм, ширхэг); 0 = анхдагч (саарал).</summary>
    internal sealed class NumStepper : DockPanel
    {
        readonly Func<double> _get;
        readonly Action<double> _set;
        readonly Func<double> _eff;
        readonly double _step, _min, _max;
        readonly TextBox _box = new TextBox { Width = 56, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock _state = new TextBlock { Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), FontSize = 11 };
        bool _busy;
        public event Action Changed;

        public NumStepper(string label, string unit, Func<double> get, Action<double> set, Func<double> effective, double step, double min, double max, string tip = null)
        {
            _get = get; _set = set; _eff = effective; _step = step; _min = min; _max = max;
            Margin = new Thickness(0, 2, 0, 2);
            LastChildFill = false;
            Add(new TextBlock { Text = label, Width = 175, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip });
            Add(Btn("−", -1));
            Add(_box);
            Add(Btn("+", 1));
            Add(new TextBlock { Text = " " + unit, VerticalAlignment = VerticalAlignment.Center });
            var reset = new Button { Content = "↺", Width = 24, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Анхдагч", Padding = new Thickness(0) };
            reset.Click += (s, e) => { _set(0); Refresh(); Changed?.Invoke(); };
            Add(reset);
            Add(_state);
            _box.LostFocus += (s, e) => FromBox();
            _box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { FromBox(); e.Handled = true; } };
            Refresh();
        }

        void Add(UIElement e) { SetDock(e, Dock.Left); Children.Add(e); }

        Button Btn(string t, int dir)
        {
            var b = new Button { Content = t, Width = 24, Height = 24, Padding = new Thickness(0), FontWeight = FontWeights.Bold };
            b.Click += (s, e) =>
            {
                double cur = _get() > 0 ? _get() : _eff?.Invoke() ?? 0;
                double v = Math.Max(_min, Math.Min(_max, Math.Round((cur + dir * _step) / _step) * _step));
                _set(v);
                Refresh();
                Changed?.Invoke();
            };
            return b;
        }

        void FromBox()
        {
            if (_busy) return;
            string t = (_box.Text ?? "").Trim();
            double own = _get();
            if (t.Length == 0) { if (own > 0) { _set(0); Refresh(); Changed?.Invoke(); } return; }
            if (!double.TryParse(t.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) { Refresh(); return; }
            if (own <= 0 && Math.Abs(v - (_eff?.Invoke() ?? -1)) < 1e-9) return;   // анхдагчийг хөндөөгүй
            v = Math.Max(_min, Math.Min(_max, v));
            if (Math.Abs(v - own) < 1e-9) return;
            _set(v);
            Refresh();
            Changed?.Invoke();
        }

        public void Refresh()
        {
            _busy = true;
            try
            {
                double own = _get();
                double v = own > 0 ? own : _eff?.Invoke() ?? 0;
                _box.Text = v > 0 ? v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "";
                _box.Foreground = own > 0 ? Brushes.Black : Brushes.Gray;
                _state.Text = own > 0 ? "" : "анхдагч";
            }
            finally { _busy = false; }
        }
    }

    /// <summary>Хомутын хэлбэр зургаар (▭ ▭▭ ▣ …): хавтан дээр дарж сонгоно.</summary>
    internal sealed class StirrupTiles : WrapPanel
    {
        readonly Func<string> _get;
        readonly Action<string> _set;
        readonly List<Border> _tiles = new List<Border>();
        public event Action Changed;
        /// <summary>Анхдагч (preset) хэлбэрийн нэр — «(анхдагч)» хавтан дээр жижгээр.</summary>
        public Func<string> DefaultName;

        public StirrupTiles(Func<string> get, Action<string> set)
        {
            _get = get; _set = set;
            foreach (string[] it in LayoutNames.Beam)
            {
                string key = it[0];
                var cv = new Canvas { Width = 60, Height = 64 };
                Draw(cv, key);
                var label = new TextBlock { Text = Short(it[1]), FontSize = 10.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Width = 92 };
                var st = new StackPanel { Width = 96 };
                st.Children.Add(cv);
                cv.HorizontalAlignment = HorizontalAlignment.Center;
                st.Children.Add(label);
                var b = new Border
                {
                    Child = st, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(2, 4, 2, 4), CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(2), Cursor = Cursors.Hand, Tag = key, ToolTip = it[1], Background = Brushes.White,
                };
                b.MouseLeftButtonUp += (s, e) => { _set(key); Refresh(); Changed?.Invoke(); };
                _tiles.Add(b);
                Children.Add(b);
            }
            Refresh();
        }

        static string Short(string label)
        {
            int i = label.IndexOf(' ');
            return i > 0 && label[0] != '(' ? label.Substring(i + 1) : label;
        }

        public void Refresh()
        {
            string cur = _get() ?? "";
            foreach (Border b in _tiles)
            {
                bool on = (string)b.Tag == cur;
                b.BorderBrush = on ? BbTheme.Accent : new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));
                b.Background = on ? BbTheme.AccentSoft : Brushes.White;
            }
        }

        /// <summary>Огтлолын бяцхан зураг: бетон, булангийн 4 + дунд саваа, хомутын хэлбэр.</summary>
        static void Draw(Canvas cv, string key)
        {
            Brush tie = Brushes.SeaGreen, bar = Brushes.Firebrick;
            double x0 = 8, y0 = 4, w = 44, h = 56;
            Action<double, double, double, double> rect = (a, b, c, d) =>
            {
                var r = new WRect { Width = c - a, Height = d - b, Stroke = tie, StrokeThickness = 1.6 };
                Canvas.SetLeft(r, a); Canvas.SetTop(r, b); cv.Children.Add(r);
            };
            Action<double, double, double, double> line = (a, b, c, d) => cv.Children.Add(new WLine { X1 = a, Y1 = b, X2 = c, Y2 = d, Stroke = tie, StrokeThickness = 1.6 });
            var conc = new WRect { Width = w, Height = h, Fill = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)), Stroke = Brushes.Gray, StrokeThickness = 0.8 };
            Canvas.SetLeft(conc, x0); Canvas.SetTop(conc, y0); cv.Children.Add(conc);
            double l = x0 + 5, r2 = x0 + w - 5, t = y0 + 5, bt = y0 + h - 5;
            double[] xs = { l + 3, l + (r2 - l) / 3, l + 2 * (r2 - l) / 3, r2 - 3 };
            if (key == "") { var q = new TextBlock { Text = "?", FontSize = 22, Foreground = Brushes.Gray }; Canvas.SetLeft(q, x0 + 16); Canvas.SetTop(q, y0 + 12); cv.Children.Add(q); return; }
            rect(l, t, r2, bt);
            switch (key)
            {
                case "Pair": rect(l + 2, t + 2, xs[2] + 3, bt - 2); rect(xs[1] - 3, t + 2, r2 - 2, bt - 2); break;
                case "OuterInner": rect(xs[1] - 3, t + 2, xs[2] + 3, bt - 2); break;
                case "OuterC": line((l + r2) / 2, t, (l + r2) / 2, bt); line((l + r2) / 2, t, (l + r2) / 2 + 5, t + 5); line((l + r2) / 2, bt, (l + r2) / 2 + 5, bt - 5); break;
                case "OuterS": line((l + r2) / 2, t, (l + r2) / 2, bt); line((l + r2) / 2, t, (l + r2) / 2 + 5, t + 5); line((l + r2) / 2, bt, (l + r2) / 2 - 5, bt - 5); break;
                case "OuterTri": line(l, bt, (l + r2) / 2, t); line((l + r2) / 2, t, r2, bt); break;
            }
            foreach (double x in xs)
                foreach (double y in new[] { t + 3, bt - 3 })
                {
                    var e = new Ellipse { Width = 5, Height = 5, Fill = bar };
                    Canvas.SetLeft(e, x - 2.5); Canvas.SetTop(e, y - 2.5); cv.Children.Add(e);
                }
        }
    }

    /// <summary>Туслах дамнурууны муруй арматурын зураг (L1 доод, L2 налуу, L3 дээд) — Alpha BIM-ийн «Bent up hanger».</summary>
    internal static class BentPicture
    {
        public static Canvas Make(double l1, double l3, int n, int d)
        {
            var cv = new Canvas { Width = 300, Height = 92, Background = Brushes.White };
            Brush b = Brushes.Purple;
            var pl = new Polyline { Stroke = b, StrokeThickness = 2.4 };
            foreach (Point p in new[] { new Point(10, 22), new Point(90, 22), new Point(125, 70), new Point(175, 70), new Point(210, 22), new Point(290, 22) }) pl.Points.Add(p);
            cv.Children.Add(pl);
            var sec = new WRect { Width = 50, Height = 26, Fill = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)) };   // туслах дамнуруу
            Canvas.SetLeft(sec, 125); Canvas.SetTop(sec, 4); cv.Children.Add(sec);
            Action<string, double, double> txt = (s, x, y) => { var t = new TextBlock { Text = s, FontSize = 11 }; Canvas.SetLeft(t, x); Canvas.SetTop(t, y); cv.Children.Add(t); };
            txt("L3 = " + (l3 > 0 ? Math.Round(l3).ToString() : "—"), 22, 26);
            txt("L3", 232, 26);
            txt("L2 (налуу)", 58, 50);
            txt("L1 = туслах + " + Math.Round(l1), 108, 74);
            txt(n > 0 ? n + "Ø" + d : "муруйгүй", 230, 60);
            return cv;
        }
    }

    /// <summary>
    /// «Тохиргоо» (Alpha BIM «Setting»-ийн оронд): сонгосон маркийн одоо ажиллаж буй дүрмүүд нэрээр нь, утгатай; хэрэглэгчийн баталсан алтан дүрэм
    /// 🔒 — зөвхөн хэрэглэгчийн үгээр («Алтан дүрэм» цонхонд) өөрчлөгдөнө.  Мөрийн утгыг цонхны табуудаар засна.
    /// </summary>
    internal static class BeamRulesWindow
    {
        static readonly string[][] Rules =
        {
            new[] { "Хамгаалах үе ба анкер", "Cover", "Хажуу / ерөнхий хамгаалах үе (мм)" },
            new[] { "Хамгаалах үе ба анкер", "CoverTop", "Дээд хамгаалах үе (мм; 0 = ерөнхий)" },
            new[] { "Хамгаалах үе ба анкер", "CoverBottom", "Доод хамгаалах үе (мм; 0 = ерөнхий)" },
            new[] { "Хамгаалах үе ба анкер", "BendEnds", "Захын тулгуурт үргэлж L хөл" },
            new[] { "Хамгаалах үе ба анкер", "FullEndHooks", "Захын хөл бүтэн өндрөөр" },
            new[] { "Хамгаалах үе ба анкер", "TopHookIntoColumn", "Дээд хөл баганад доош" },
            new[] { "Хамгаалах үе ба анкер", "TipHookClear", "Консолын үзүүрийн хөлийн зай (мм)" },
            new[] { "Үндсэн арматур", "SupportTop", "Дээд арматур зөвхөн тулгуур дээр (+ голын дээд)" },
            new[] { "Үндсэн арматур", "SupportTopFrac", "Тулгуурын дээд — алгаслын хэсэг (l-ийн)" },
            new[] { "Үндсэн арматур", "SpanTopLap", "Голын дээд ба тулгуурын дээдийн давхцал (мм)" },
            new[] { "Үндсэн арматур", "MaxBarLength", "Савааны дээд урт (мм; урт бол давхцуулна)" },
            new[] { "Үндсэн арматур", "AddSecondRow", "Нэмэлт арматур 2-р эгнээнд" },
            new[] { "Хомут", "FirstStirrup", "Тулгуурын нүүрээс эхний хомут (мм)" },
            new[] { "Хомут", "S1", "Тулгуурын бүсийн алхам (мм)" },
            new[] { "Хомут", "S2", "Голын алхам (мм)" },
            new[] { "Хомут", "ZoneFrac", "Нягт бүсийн урт (l-ийн хэсэг)" },
            new[] { "Хомут", "Legs", "Салааны тоо" },
            new[] { "Хомут", "SpacingStep", "Алхмыг бүхэлдэх (мм)" },
            new[] { "Туслах дамнуруу (эмээл)", "LoadPointStirrups", "Туслахын хоёр талд нэмэлт хомутын тоо" },
            new[] { "Туслах дамнуруу (эмээл)", "LoadPointPitch", "Нэмэлт хомутын алхам (мм)" },
            new[] { "Туслах дамнуруу (эмээл)", "LoadPointBand", "Огтлолцлын хажуугийн нягт зурвас (мм)" },
            new[] { "Туслах дамнуруу (эмээл)", "Bent", "Муруй (эмээлний) арматур" },
            new[] { "Туслах дамнуруу (эмээл)", "BentTop", "Муруйн дээд хэвтээ L3 (мм)" },
            new[] { "Туслах дамнуруу (эмээл)", "BentAngle", "Налуугийн өнцөг (°)" },
            new[] { "Туслах дамнуруу (эмээл)", "BentFlatExtra", "Доод хэвтээ L1 = туслахын өргөн + (мм)" },
            new[] { "Хажуугийн арматур ба C хомут", "SideD", "Хажуугийн арматурын Ø" },
            new[] { "Хажуугийн арматур ба C хомут", "SideMinH", "Хажуугийн арматур тавих өндөр ≥ (мм)" },
            new[] { "Хажуугийн арматур ба C хомут", "SidePitch", "Хажуугийн арматурын босоо алхам (мм)" },
            new[] { "Хажуугийн арматур ба C хомут", "SideTies", "Бөөрийг C хомутаар барих" },
            new[] { "Хажуугийн арматур ба C хомут", "TieHookDeg", "C хомутын дэгээ (°)" },
        };

        public static void Show(Window owner, BbBeamPreset p, string mark)
        {
            Dictionary<string, string> golden;
            try
            {
                golden = BbGoldenRules.Load(MglBb.Infra.BbStore.GoldenPath, new BbStandard())
                    .Where(r => r.Approved && r.Key.StartsWith("beamRebar.", StringComparison.Ordinal))
                    .GroupBy(r => r.Key.Substring("beamRebar.".Length)).ToDictionary(g => g.Key, g => g.Last().Value);
            }
            catch { golden = new Dictionary<string, string>(); }
            var sp = new StackPanel { Margin = new Thickness(14) };
            sp.Children.Add(new TextBlock
            {
                Text = mark + " — одоо ажиллаж буй дүрмүүд (систем + сурсан хэв маяг + 🔒 алтан дүрэм + мөрийн утга).  🔒 = хэрэглэгчийн баталсан, зөвхөн таны үгээр «Алтан дүрэм»-ээр өөрчлөгдөнө.  " +
                       "Мөрийн утгыг (арматур, хомут, алгасал, туслах дамнуруу) цонхны табуудаар засна.",
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8),
            });
            foreach (var g in Rules.GroupBy(r => r[0]))
            {
                sp.Children.Add(new TextBlock { Text = g.Key, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2), Foreground = BbTheme.AccentDark });
                foreach (string[] r in g)
                {
                    bool locked = golden.ContainsKey(r[1]);
                    var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                    var lk = new TextBlock { Text = locked ? "🔒" : "", Width = 22 };
                    DockPanel.SetDock(lk, Dock.Left);
                    row.Children.Add(lk);
                    var name = new TextBlock { Text = r[2], Width = 360, ToolTip = r[1] };
                    DockPanel.SetDock(name, Dock.Left);
                    row.Children.Add(name);
                    row.Children.Add(new TextBlock { Text = Value(p, r[1]), FontWeight = locked ? FontWeights.SemiBold : FontWeights.Normal });
                    sp.Children.Add(row);
                }
            }
            sp.Children.Add(new TextBlock { Text = "Шаталсан залгаас (тулгуургүй)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2), Foreground = BbTheme.AccentDark });
            sp.Children.Add(new TextBlock
            {
                Text = "Хөрш хэсгийн дээд нүүр 10 мм-ээс их доогуур / доод нүүр дээгүүр бол тэр арматур энэ хэсэгт бүтэн өндрийн хөлтэй зогсож, хөршийнх энэ гүн хэсэг рүү " +
                       "анкерлах уртаар шулуун орно.  Тулгуур (багана) дээрх шат — хоёр тал тус тусдаа баганад анкерлана.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 0, 0, 0),
            });
            var w = new Window
            {
                Title = "Дамнурууны арматур — тохиргоо (дүрмүүд)", Width = 640, Height = 720, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 13,
                Content = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            };
            w.ShowDialog();
        }

        static string Value(BbBeamPreset p, string field)
        {
            try
            {
                var f = typeof(BbBeamPreset).GetField(field);
                object v = f != null ? f.GetValue(p) : typeof(BbBeamPreset).GetProperty(field)?.GetValue(p);
                if (v == null) return "—";
                if (v is bool bv) return bv ? "тийм" : "үгүй";
                if (v is double dv) return field.EndsWith("Frac") ? (dv > 0 ? "l × " + dv.ToString("0.###") : "—") : dv > 0 ? dv.ToString("0.#") : "автомат";
                if (v is BbBarSpec bs) return bs.ToString();
                return v.ToString();
            }
            catch { return "?"; }
        }
    }

    /// <summary>Хэрэглэгчийн гарын авлага (суулгацад шингэсэн HTML-ийг түр файлд бичиж хөтчөөр нээнэ).</summary>
    internal static class BeamRebarGuide
    {
        public static void Open()
        {
            try
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MGL-BB-damnuruu-armatur-zaavar.html");
                using (Stream s = typeof(BeamRebarGuide).Assembly.GetManifestResourceStream("MglBb.beam-rebar-guide.html"))
                using (var fs = File.Create(path)) s.CopyTo(fs);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show("Гарын авлага нээгдсэнгүй: " + ex.Message, BeamRebarFlow.Title); }
        }
    }
}
