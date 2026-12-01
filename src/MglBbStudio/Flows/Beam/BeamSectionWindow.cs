using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MglBb.Core;

namespace MglBb.Generate
{
    /// <summary>«Огтлол нэмэх» цонхны өгөгдөл (Revit-гүй): бүх x нь дамнурууны зүүн захаас (дэлгээсээр харсан), мм.</summary>
    internal sealed class BeamSecModel
    {
        public string Mark = "";
        /// <summary>Гинжийн урт ба өндөр, мм.</summary>
        public double Len, H;
        /// <summary>Гишүүн бүр {x0, x1, z0, z1} — z нь гинжийн доод ирмэгээс, мм.</summary>
        public readonly List<double[]> Parts = new List<double[]>();
        /// <summary>Тулгуур (багана, хана, гол дамнуруу) {x0, x1}.</summary>
        public readonly List<double[]> Supports = new List<double[]>();
        public readonly List<KeyValuePair<double, string>> Grids = new List<KeyValuePair<double, string>>();
        /// <summary>Энэ дамнуруун дахь одоо байгаа огтлолууд {x, нэр}.</summary>
        public readonly List<KeyValuePair<double, string>> Existing = new List<KeyValuePair<double, string>>();
        /// <summary>Шинэ огтлолуудыг байрлуулах хуудас (null = дэлгээс хуудсанд алга).</summary>
        public string Sheet;
    }

    /// <summary>
    /// Дамнурууны бүдүүвч дэлгээс: гишүүд, тулгуур, тэнхлэг, одоо байгаа огтлол (саарал).  Дарсан газарт шинэ огтлол (улаан, дугаартай) нэмнэ, ойролцоох
    /// шинэ огтлол дээр дарвал (эсвэл баруун товч) арилна.  Хулгана дагасан шугам x ба хамгийн ойр тэнхлэгээс зайг харуулна.
    /// </summary>
    internal sealed class BeamSectionCanvas : Canvas
    {
        internal const double CW = 1060, CH = 300;
        const double Snap = 10;
        readonly BeamSecModel _m;
        public readonly List<double> Picks = new List<double>();
        public event Action Changed;
        readonly double _kx, _kz, _ox, _oy;
        readonly Line _guide;
        readonly TextBlock _guideText;
        static readonly Brush Red = Frozen(Color.FromRgb(0xD3, 0x2F, 0x2F)), Grey = Frozen(Color.FromRgb(0x9A, 0xA4, 0xB0)),
            Beam = Frozen(Color.FromRgb(0xE3, 0xEC, 0xF7)), BeamLine = Frozen(Color.FromRgb(0x2E, 0x4A, 0x6B)), Sup = Frozen(Color.FromRgb(0xC9, 0xCF, 0xD6)),
            GridLine = Frozen(Color.FromRgb(0x6B, 0x7A, 0x8C));

        static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        public BeamSectionCanvas(BeamSecModel m)
        {
            _m = m;
            Width = CW; Height = CH;
            Background = Brushes.White;
            ClipToBounds = true;
            double pad = 400;
            _kx = (CW - 40) / Math.Max(1000, m.Len + 2 * pad);
            _ox = 20 + pad * _kx;
            double grid = m.Grids.Count > 0 ? 34 : 0;
            _kz = Math.Min((CH - 60 - 46 - grid) / Math.Max(100, m.H), _kx * 6);
            _oy = 60 + m.H * _kz;
            _guide = new Line { Stroke = BbTheme.Accent, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 }, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _guideText = new TextBlock { Foreground = BbTheme.Accent, FontSize = 11, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            Cursor = Cursors.Cross;
            MouseMove += (s, e) => Hover(e.GetPosition(this).X);
            MouseLeave += (s, e) => { _guide.Visibility = Visibility.Collapsed; _guideText.Visibility = Visibility.Collapsed; };
            MouseLeftButtonDown += (s, e) => Click(e.GetPosition(this).X, false);
            MouseRightButtonDown += (s, e) => Click(e.GetPosition(this).X, true);
            Redraw();
        }

        double Px(double x) { return _ox + x * _kx; }
        double Py(double z) { return _oy - z * _kz; }
        double X(double px) { return Math.Max(0, Math.Min(_m.Len, Math.Round((px - _ox) / _kx / Snap) * Snap)); }

        void Hover(double px)
        {
            double x = X(px);
            _guide.X1 = _guide.X2 = Px(x); _guide.Y1 = 18; _guide.Y2 = _oy + 40;
            string near = "";
            if (_m.Grids.Count > 0)
            {
                var g = _m.Grids.OrderBy(k => Math.Abs(k.Key - x)).First();
                near = "   ·   «" + g.Value + "» тэнхлэгээс " + Math.Abs(x - g.Key).ToString("0") + " мм";
            }
            _guideText.Text = "x = " + x.ToString("0") + " мм" + near;
            _guideText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            SetLeft(_guideText, Math.Max(4, Math.Min(CW - _guideText.DesiredSize.Width - 4, Px(x) + 6)));
            SetTop(_guideText, 2);
            _guide.Visibility = Visibility.Visible; _guideText.Visibility = Visibility.Visible;
        }

        void Click(double px, bool remove)
        {
            double x = X(px);
            int near = -1;
            double nd = remove ? 14 : 8;
            for (int i = 0; i < Picks.Count; i++)
                if (Math.Abs(Px(Picks[i]) - px) < nd) { nd = Math.Abs(Px(Picks[i]) - px); near = i; }
            if (near >= 0) Picks.RemoveAt(near);
            else if (!remove) Picks.Add(x);
            else return;
            Picks.Sort();
            Redraw();
            Changed?.Invoke();
        }

        public void SetPicks(IEnumerable<double> xs)
        {
            Picks.Clear();
            foreach (double x in xs.Select(v => Math.Max(0, Math.Min(_m.Len, Math.Round(v)))).Distinct().OrderBy(v => v)) Picks.Add(x);
            Redraw();
        }

        TextBlock Text(string s, double x, double y, Brush b, double size, bool center = true, FontWeight? w = null)
        {
            var t = new TextBlock { Text = s, Foreground = b, FontSize = size, IsHitTestVisible = false };
            if (w.HasValue) t.FontWeight = w.Value;
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            SetLeft(t, center ? x - t.DesiredSize.Width / 2 : x);
            SetTop(t, y);
            Children.Add(t);
            return t;
        }

        void L(double x1, double y1, double x2, double y2, Brush b, double th, DoubleCollection dash = null)
        {
            Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = b, StrokeThickness = th, StrokeDashArray = dash, IsHitTestVisible = false });
        }

        void Redraw()
        {
            Children.Clear();
            double top = Py(_m.H), bot = _oy;
            // Тулгуур — дамнурууны доор 36 px үргэлжилсэн саарал тэгш өнцөгт.
            foreach (double[] s in _m.Supports)
            {
                var r = new Rectangle { Width = Math.Max(2, (s[1] - s[0]) * _kx), Height = bot + 36 - top, Fill = Sup, Stroke = Grey, StrokeThickness = 0.8, IsHitTestVisible = false };
                SetLeft(r, Px(s[0])); SetTop(r, top);
                Children.Add(r);
            }
            foreach (double[] p in _m.Parts)
            {
                var r = new Rectangle { Width = Math.Max(2, (p[1] - p[0]) * _kx), Height = Math.Max(2, (p[3] - p[2]) * _kz), Fill = Beam, Stroke = BeamLine, StrokeThickness = 1.3, IsHitTestVisible = false };
                SetLeft(r, Px(p[0])); SetTop(r, Py(p[3]));
                Children.Add(r);
            }
            // Тэнхлэг — доод талд бөмбөлөг, хоорондын зай.
            if (_m.Grids.Count > 0)
            {
                double by = CH - 16;
                var gs = _m.Grids.OrderBy(g => g.Key).ToList();
                foreach (var g in gs)
                {
                    double gx = Px(g.Key);
                    L(gx, top - 22, gx, by - 10, GridLine, 0.8, new DoubleCollection { 10, 3, 2, 3 });
                    var c = new Ellipse { Width = 20, Height = 20, Stroke = GridLine, StrokeThickness = 1, Fill = Brushes.White, IsHitTestVisible = false };
                    SetLeft(c, gx - 10); SetTop(c, by - 10);
                    Children.Add(c);
                    Text(g.Value, gx, by - 8, BbTheme.Text, 10.5);
                }
                for (int i = 1; i < gs.Count; i++)
                {
                    double a = Px(gs[i - 1].Key), b = Px(gs[i].Key);
                    if (b - a > 50) Text((gs[i].Key - gs[i - 1].Key).ToString("0"), (a + b) / 2, by - 24, BbTheme.Muted, 10);
                }
            }
            // Одоо байгаа огтлол — саарал тасархай, нэрийн сүүлчийн хэсэг.
            foreach (var e in _m.Existing)
            {
                double ex = Px(e.Key);
                L(ex, top - 14, ex, bot + 14, Grey, 1.4, new DoubleCollection { 4, 2 });
                string nm = e.Value ?? "";
                if (!string.IsNullOrEmpty(_m.Mark) && nm.StartsWith(_m.Mark, StringComparison.Ordinal)) nm = nm.Substring(_m.Mark.Length).Trim();
                var t = Text(nm, ex, top - 30, Grey, 10);
                t.ToolTip = e.Value;
            }
            // Шинэ огтлол — улаан зузаан шугам, харах чиглэлийн сум (баруун тийш), дугаар.
            for (int i = 0; i < Picks.Count; i++)
            {
                double x = Px(Picks[i]);
                L(x, top - 16, x, bot + 16, Red, 2.2);
                foreach (double y in new[] { top - 16, bot + 16 })
                {
                    L(x, y, x + 9, y, Red, 2.2);
                    Children.Add(new Polygon { Points = new PointCollection { new Point(x + 13, y), new Point(x + 7, y - 3.5), new Point(x + 7, y + 3.5) }, Fill = Red, IsHitTestVisible = false });
                }
                Text((i + 1).ToString(), x, top - 34, Red, 12, true, FontWeights.Bold);
            }
            Children.Add(_guide);
            Children.Add(_guideText);
        }
    }

    internal static class BeamSectionWindow
    {
        /// <summary>
        /// Цонх: сонгосон байрлалууд (мм, зүүн захаас, өсөхөөр) эсвэл болиход null.  <paramref name="shot"/> өгвөл (gate тест) <paramref name="preset"/>-ийг
        /// тавьж зургийг PNG болгон хадгалаад шууд «үүсгэх»-тэй адил буцаана.
        /// </summary>
        internal static List<double> Show(BeamSecModel m, IntPtr owner, string shot = null, IEnumerable<double> preset = null)
        {
            var w = new Window { Title = BeamSectionFlow.Title, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize };
            var body = new StackPanel { Margin = new Thickness(14) };
            var cv = new BeamSectionCanvas(m);
            if (preset != null) cv.SetPicks(preset);
            body.Children.Add(BbTheme.Card("Огтлол хийх газраа дамнуруун дээр дарна уу — дахин дарвал (эсвэл баруун товч) арилна", cv));

            var row = new DockPanel { Margin = new Thickness(2, 0, 2, 8), LastChildFill = true };
            var lab = new TextBlock { Text = "Байрлал, мм (зүүн захаас):", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(lab, Dock.Left);
            var mid = new Button { Content = "Алгаслын дунд", Margin = new Thickness(8, 0, 0, 0), ToolTip = "Тулгуур хоорондын алгасал бүрийн дунд огтлол нэмнэ" };
            var clr = new Button { Content = "Арилгах", Margin = new Thickness(6, 0, 0, 0), ToolTip = "Шинэ огтлолуудыг бүгдийг арилгана" };
            BbTheme.Button(mid, false); BbTheme.Button(clr, false);
            DockPanel.SetDock(clr, Dock.Right); DockPanel.SetDock(mid, Dock.Right);
            var tb = new TextBox { Padding = new Thickness(3, 2, 3, 2), VerticalContentAlignment = VerticalAlignment.Center };
            row.Children.Add(lab); row.Children.Add(clr); row.Children.Add(mid); row.Children.Add(tb);
            body.Children.Add(row);

            string where = m.Sheet != null ? "Шинэ огтлолууд дэлгээсийн хуудас «" + m.Sheet + "»-д, огтлолуудын хажууд сул зайд байрлана."
                : "Дамнурууны дэлгээс хуудсанд олдсонгүй — огтлолууд Project Browser-т үүснэ.";
            body.Children.Add(new TextBlock
            {
                Text = where + "  Огтлол бүр «Ажлын зураг үүсгэх»-ийнхтэй ижил загвар, масштаб, тэмдэглэгээтэй; нэр нь хуудасны огтлолуудын дугаарлалтыг үргэлжлүүлнэ.  " +
                       "Саарал — одоо байгаа огтлол.",
                TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Muted, Margin = new Thickness(2, 0, 2, 10), MaxWidth = BeamSectionCanvas.CW + 20,
            });

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "Огтлол үүсгэх", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Болих", IsCancel = true };
            btns.Children.Add(ok); btns.Children.Add(cancel);
            BbTheme.Buttons(btns, "Огтлол үүсгэх");
            body.Children.Add(btns);
            w.Content = BbTheme.Frame(w, "Огтлол нэмэх — «" + m.Mark + "»", "Урт " + m.Len.ToString("0") + " мм, өндөр " + m.H.ToString("0") + " мм — дурын газарт олон огтлолыг нэг дор", body);
            if (owner != IntPtr.Zero) { try { new System.Windows.Interop.WindowInteropHelper(w).Owner = owner; } catch { } }

            bool sync = false;
            Action fromPicks = () =>
            {
                sync = true;
                tb.Text = string.Join("; ", cv.Picks.Select(x => x.ToString("0", CultureInfo.InvariantCulture)));
                sync = false;
                ok.Content = cv.Picks.Count > 0 ? "Огтлол үүсгэх (" + cv.Picks.Count + ")" : "Огтлол үүсгэх";
                ok.IsEnabled = cv.Picks.Count > 0;
            };
            Action fromText = () =>
            {
                if (sync) return;
                cv.SetPicks(ParseList(tb.Text));
                fromPicks();
            };
            cv.Changed += fromPicks;
            tb.LostFocus += (s, e) => fromText();
            tb.KeyDown += (s, e) => { if (e.Key == Key.Enter) { fromText(); e.Handled = true; } };
            mid.Click += (s, e) => { cv.SetPicks(cv.Picks.Concat(MidSpans(m))); fromPicks(); };
            clr.Click += (s, e) => { cv.SetPicks(new double[0]); fromPicks(); };
            fromPicks();

            bool go = false;
            ok.Click += (s, e) => { fromText(); if (cv.Picks.Count == 0) return; go = true; w.Close(); };
            if (shot != null)
            {
                w.ContentRendered += (s, e) =>
                {
                    try
                    {
                        var fe = (FrameworkElement)w.Content;
                        var rtb = new RenderTargetBitmap((int)Math.Ceiling(fe.ActualWidth * 1.5), (int)Math.Ceiling(fe.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
                        rtb.Render(fe);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using (var fs = File.Create(shot)) enc.Save(fs);
                    }
                    catch { }
                    go = true;
                    w.Close();
                };
            }
            w.ShowDialog();
            return go && cv.Picks.Count > 0 ? cv.Picks.ToList() : null;
        }

        /// <summary>«1200; 3450, 5000» → тоонууд (буруу хэсгийг алгасна).</summary>
        internal static List<double> ParseList(string s)
        {
            var res = new List<double>();
            foreach (string part in (s ?? "").Split(new[] { ';', ' ', '\t', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = part.Trim().TrimEnd(',');
                if (p.Length == 0) continue;
                // «1200,5» → 1200.5;  «1200,3400» (таслалаар тусгаарласан) → хоёр тоо.
                foreach (string q in p.Contains(",") && p.Split(',').All(x => x.Length != 1 && x.Length != 2) ? p.Split(',') : new[] { p.Replace(',', '.') })
                    if (double.TryParse(q, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) res.Add(v);
            }
            return res;
        }

        /// <summary>Тулгуур хоорондын цэвэр алгасал бүрийн дунд (10 мм-ээр).</summary>
        internal static List<double> MidSpans(BeamSecModel m)
        {
            return BbLayoutMath.ClearSpans(new BbSpan(0, m.Len), m.Supports.Select(s => new BbSpan(s[0], s[1])))
                .Select(sp => Math.Round(sp.Mid / 10) * 10).ToList();
        }
    }
}
