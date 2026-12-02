using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MglBb.Core;
using WLine = System.Windows.Shapes.Line;
using WRect = System.Windows.Shapes.Rectangle;
using WPolyline = System.Windows.Shapes.Polyline;
using WEllipse = System.Windows.Shapes.Ellipse;

namespace MglBb.BeamRebar
{
    /// <summary>
    /// Цонхны урьдчилсан зураг (Revit-гүй, зөвхөн Core-ийн төлөвлөгөөнөөс): дамнурууны фасад (тулгуур, туслах, ажлын / нэмэлт / голын арматур,
    /// хомут) + тулгуур дээрх огтлол; баганы огтлол + босоо зам.  Масштаб автоматаар.
    /// </summary>
    internal sealed class RebarPreview : Canvas
    {
        static readonly Brush Concrete = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)), Support = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8));
        static readonly Brush TopBar = Brushes.Firebrick, BotBar = Brushes.RoyalBlue, Minor = Brushes.DarkOrange, Tie = Brushes.SeaGreen, Bent = Brushes.Purple;

        public RebarPreview()
        {
            Background = Brushes.White;
            ClipToBounds = true;
            Height = 270;
        }

        public void Clear(string text)
        {
            Children.Clear();
            _bKx = 0;
            LastWarnings = new List<string>();
            Add(new TextBlock { Text = text, Foreground = Brushes.Gray }, 8, 8);
        }

        /// <summary>Зурах газар: null = энэ canvas; баганын огтлолыг томруулахад тайрсан дэд canvas (<see cref="ShowColumn"/>).</summary>
        Panel _into;
        Panel Target { get { return _into ?? this; } }

        void Add(UIElement e, double x, double y) { SetLeft(e, x); SetTop(e, y); Target.Children.Add(e); }

        void Line(double x0, double y0, double x1, double y1, Brush b, double w = 1)
        {
            Target.Children.Add(new WLine { X1 = x0, Y1 = y0, X2 = x1, Y2 = y1, Stroke = b, StrokeThickness = w });
        }

        void Box(double x0, double y0, double x1, double y1, Brush fill, Brush stroke)
        {
            Add(new WRect { Width = Math.Max(1, x1 - x0), Height = Math.Max(1, y1 - y0), Fill = fill, Stroke = stroke, StrokeThickness = 0.8 }, x0, y0);
        }

        void Dot(double x, double y, double r, Brush b) { Add(new WEllipse { Width = 2 * r, Height = 2 * r, Fill = b }, x - r, y - r); }

        void Label(string t, double x, double y, Brush b = null, double size = 11)
        {
            Add(new TextBlock { Text = t, FontSize = size, Foreground = b ?? Brushes.Black }, x, y);
        }

        // ── Дамнурууны схем дээр дарж алгасал сонгох (хэрэглэгч 2026-12-02 «Alpha BIM шиг хялбар»): фасадын x → тэнхлэгийн станц.
        double _bOx, _bKx, _bS0, _bElevW;
        List<BbSupport> _bSpans;
        /// <summary>Огтлолын байрлал (мм, тэнхлэгийн дагуу); NaN = анхдагч (эхний дунд тулгуурын нүүрээс 100).</summary>
        public double SectionX = double.NaN;
        /// <summary>Тодруулах алгасал (тулгуур хоорондын, 0-ээс); −1 = үгүй.</summary>
        public int SelectedSpan = -1;
        /// <summary>Фасад дээр дарсан: алгаслын дугаар (−1 = тулгуур / консол дээр) ба станц (мм).</summary>
        public event Action<int, double> SpanClick;
        /// <summary>Сүүлд зурсан дамнурууны төлөвлөгөөний анхааруулга (цонхны улаан мөрөнд).</summary>
        public List<string> LastWarnings = new List<string>();

        bool ToStation(Point pt, out double x, out int span)
        {
            x = 0; span = -1;
            if (_bKx <= 0 || pt.X > _bElevW || pt.Y < 22) return false;
            x = (pt.X - _bOx) / _bKx + _bS0;
            for (int i = 0; _bSpans != null && i < _bSpans.Count; i++)
                if (x >= _bSpans[i].Lo - 1 && x <= _bSpans[i].Hi + 1) { span = i; break; }
            return true;
        }

        /// <summary>Дамнуруу: фасад зүүн ⅔-т, огтлол (эхний дунд тулгуур эсвэл 1-р алгаслын төв) баруун ⅓-т.</summary>
        public void ShowBeam(BbBeamInput beam, BbBeamPreset p, string title, bool[] enabled = null)
        {
            Children.Clear();
            _cIn = null;
            // Унтраасан алгасалтай бол асаалттай хэсгүүдийг тус тусд нь (үүсгэхтэй адил) тооцоод нэг зурагт нэгтгэнэ.
            var parts = BbBeamRebarPlan.SplitBySpans(beam, enabled);
            BbBeamRebar r = new BbBeamRebar();
            foreach (var pt in parts)
            {
                BbBeamRebar q = BbBeamRebarPlan.Plan(pt.Item2, p);
                double dx = pt.Item1;
                foreach (BbBarRun b in q.Bars) { b.X0 += dx; b.X1 += dx; r.Bars.Add(b); }
                foreach (BbStirrupSet s in q.Stirrups) { s.X0 += dx; r.Stirrups.Add(s); }
                foreach (BbBentBar b in q.Bent) { b.X += dx; r.Bent.Add(b); }
                foreach (BbSupport s in q.Spans) r.Spans.Add(new BbSupport(s.Lo + dx, s.Hi + dx));
                r.Warnings.AddRange(q.Warnings);
                if (r.StirrupShapes.Count == 0) { r.StirrupShapes.AddRange(q.StirrupShapes); r.StirrupWidths.AddRange(q.StirrupWidths); r.StirrupD = q.StirrupD; r.S1 = q.S1; r.S2 = q.S2; r.CoverTop = q.CoverTop; r.CoverBottom = q.CoverBottom; r.TieZ = q.TieZ; }
            }
            double W = Math.Max(400, ActualWidth > 0 ? ActualWidth : 1100), H = Height;
            double elevW = W * 0.72 - 20, pad = 12;
            List<BbSupport> sup = BbBeamRebarPlan.MergeSupports(beam.Supports);
            double s0 = Math.Min(0, sup.Count > 0 ? sup.Min(s => s.Lo) : 0), s1 = Math.Max(beam.Length, sup.Count > 0 ? sup.Max(s => s.Hi) : beam.Length);
            double kx = (elevW - 2 * pad) / Math.Max(1, s1 - s0);
            bool hasGrids = beam.Grids != null && beam.Grids.Count > 0;
            double gridBand = hasGrids ? 30 : 0;                             // доор тэнхлэгийн бөмбөлөг
            double kz = Math.Min((H - 84 - gridBand) / Math.Max(1, beam.H), kx * 6);   // босоо хэмжээг томруулна (харагдахуйц)
            double ox = pad, oy = 44 + beam.H * kz;   // доод нүүр (дээр нь уртын бичвэрт зай)
            Func<double, double> X = s => ox + (s - s0) * kx;
            Func<double, double> Z = z => oy - z * kz;
            _bOx = ox; _bKx = kx; _bS0 = s0; _bElevW = elevW;
            _bSpans = BbBeamRebarPlan.InteriorSpans(beam);
            LastWarnings = r.Warnings.Distinct().ToList();

            Label(title + " — " + Math.Round(beam.B) + "×" + Math.Round(beam.H) + ", алгасал " + Math.Max(0, sup.Count - 1) + ", хомут Ø" + r.StirrupD
                + " @" + r.S1 + "/" + r.S2 + (r.Warnings.Count > 0 ? "   ⚠ " + r.Warnings.Count : ""), 8, 4, null, 12);

            // Тэнхлэг (хэрэглэгч 2026-12-01): цэг-зураас шугам + доор бөмбөлөг, хоорондох зай — бетоны дээр харагдахаар хамгийн сүүлд зурна.
            Action drawGrids = () =>
            {
                if (!hasGrids) return;
                double yb = H - 13, rb = 9;
                var gs = beam.Grids.Where(g => g.Key >= s0 - 1 && g.Key <= s1 + 1).ToList();
                if (gs.Count == 0) gs = beam.Grids.Where(g => g.Key >= s0 - 600 && g.Key <= s1 + 600).Select(g => new KeyValuePair<double, string>(Math.Max(s0, Math.Min(s1, g.Key)), g.Value)).ToList();
                for (int i = 0; i < gs.Count; i++)
                {
                    double gx = X(gs[i].Key);
                    Target.Children.Add(new WLine { X1 = gx, Y1 = 24, X2 = gx, Y2 = yb - rb, Stroke = Brushes.DimGray, StrokeThickness = 0.7, StrokeDashArray = new DoubleCollection { 10, 3, 2, 3 } });
                    Add(new WEllipse { Width = 2 * rb, Height = 2 * rb, Stroke = Brushes.DimGray, StrokeThickness = 1, Fill = Brushes.White }, gx - rb, yb - rb);
                    var tb = new TextBlock { Text = gs[i].Value, FontSize = gs[i].Value.Length > 2 ? 8 : 10, Width = 2 * rb + 16, TextAlignment = TextAlignment.Center };
                    Add(tb, gx - rb - 8, yb - (gs[i].Value.Length > 2 ? 6 : 7));
                    if (i > 0)
                    {
                        double px = X(gs[i - 1].Key), d = gs[i].Key - gs[i - 1].Key;
                        if (gx - px > 46)
                        {
                            Line(px, yb - rb - 6, gx, yb - rb - 6, Brushes.DimGray, 0.6);
                            var dt = new TextBlock { Text = Math.Round(d).ToString(), FontSize = 9, Foreground = Brushes.DimGray, Width = gx - px, TextAlignment = TextAlignment.Center };
                            Add(dt, px, yb - rb - 18);
                        }
                    }
                }
            };
            // Сонгосон алгасал — цайвар цэнхэр дэвсгэр (схемээр сонгоно).
            if (SelectedSpan >= 0 && SelectedSpan < _bSpans.Count)
                Box(X(_bSpans[SelectedSpan].Lo), Z(beam.H) - 18, X(_bSpans[SelectedSpan].Hi), Z(0) + 28, new SolidColorBrush(Color.FromRgb(0xDD, 0xEB, 0xFB)), null);
            foreach (BbSupport s in sup) Box(X(s.Lo), Z(beam.H) - 10, X(s.Hi), Z(0) + 14, Support, null);
            // Алгаслын цэвэр урт ба дугаар (Alpha BIM-ийн хэмжээсийн мөр шиг) — доод нүүрний доор.
            for (int i = 0; i < _bSpans.Count; i++)
            {
                double xa = X(_bSpans[i].Lo), xb = X(_bSpans[i].Hi);
                if (xb - xa < 30) continue;
                Add(new TextBlock
                {
                    Text = (i + 1) + ":  " + Math.Round(_bSpans[i].Hi - _bSpans[i].Lo), FontSize = 10, Width = xb - xa, TextAlignment = TextAlignment.Center,
                    Foreground = i == SelectedSpan ? Brushes.MediumBlue : Brushes.DimGray, FontWeight = i == SelectedSpan ? FontWeights.SemiBold : FontWeights.Normal, IsHitTestVisible = false,
                }, xa, Z(0) + 15);
            }
            Box(X(0), Z(beam.H), X(beam.Length), Z(0), Concrete, Brushes.Gray);
            foreach (BbLoadPoint lp in beam.LoadPoints) Box(X(lp.Lo), Z(beam.H), X(lp.Hi), Z(beam.H - lp.SoffitDepth), Support, Brushes.Gray);

            foreach (BbStirrupSet st in r.Stirrups)
                for (int i = 0; i < st.Count; i++)
                {
                    double x = st.X0 + i * st.Spacing;
                    Line(X(x), Z(beam.H - r.CoverTop), X(x), Z(r.CoverBottom), Tie, 0.6);
                }
            foreach (BbBarRun b in r.Bars)
            {
                bool top = b.Role == BbRunRole.Top || b.Role == BbRunRole.AddTop || b.Role == BbRunRole.SpanTop;
                Brush br = b.Role == BbRunRole.SpanTop || b.Role == BbRunRole.Side ? Minor : top ? TopBar : BotBar;
                double sg = top ? -1 : 1;
                var pl = new WPolyline { Stroke = br, StrokeThickness = b.Role == BbRunRole.Side ? 1 : 1.8 };
                if (b.Role == BbRunRole.Side) pl.StrokeDashArray = new DoubleCollection { 4, 3 };
                if (b.HookStart > 0) pl.Points.Add(new Point(X(b.X0), Z(b.Z + sg * b.HookStart)));
                pl.Points.Add(new Point(X(b.X0), Z(b.Z)));
                pl.Points.Add(new Point(X(b.X1), Z(b.Z)));
                if (b.HookEnd > 0) pl.Points.Add(new Point(X(b.X1), Z(b.Z + sg * b.HookEnd)));
                Children.Add(pl);
            }
            foreach (BbBentBar bb in r.Bent)
            {
                var pl = new WPolyline { Stroke = Bent, StrokeThickness = 1.5 };
                foreach (double[] q in new[]
                {
                    new[] { bb.X0, bb.ZHigh }, new[] { bb.X - bb.Flat / 2 - bb.Run, bb.ZHigh }, new[] { bb.X - bb.Flat / 2, bb.ZLow },
                    new[] { bb.X + bb.Flat / 2, bb.ZLow }, new[] { bb.X + bb.Flat / 2 + bb.Run, bb.ZHigh }, new[] { bb.X1, bb.ZHigh },
                })
                    pl.Points.Add(new Point(X(q[0]), Z(q[1])));
                Children.Add(pl);
            }

            // Унтраасан алгасал — саарал, «үүсгэхгүй».
            List<BbSupport> inner = BbBeamRebarPlan.InteriorSpans(beam);
            for (int i = 0; enabled != null && i < inner.Count && i < enabled.Length; i++)
                if (!enabled[i])
                {
                    Box(X(inner[i].Lo), Z(beam.H) - 6, X(inner[i].Hi), Z(0) + 6, new SolidColorBrush(Color.FromArgb(150, 0xFF, 0xFF, 0xFF)), Brushes.Silver);
                    Label("үүсгэхгүй", (X(inner[i].Lo) + X(inner[i].Hi)) / 2 - 24, Z(beam.H / 2) - 7, Brushes.Gray, 11);
                }

            // Арматурын урт (хэрэглэгч 2026-12-01): ширхэг бүрийн «nØd L=…» (хөл, налууг оруулсан бүтэн урт), бичвэрүүд давхцахгүй шилжинэ.
            var placed = new List<Rect>();
            Action<string, double, double, double, Brush, bool> lenLabel = (text, xa, xb, yLine, br, above) =>
            {
                double w = text.Length * 5.6 + 6, h = 12;
                double cx = (Math.Max(X(s0), xa) + Math.Min(X(s1), xb)) / 2;
                double x = Math.Max(2, Math.Min(elevW - w, cx - w / 2));
                double y0 = above ? yLine - h - 1 : yLine + 1;
                double step = above ? -h : h;
                Rect rc = new Rect(x, y0, w, h);
                for (int k = 0; k < 6 && placed.Any(q => q.IntersectsWith(rc)); k++)
                {
                    double y = y0 + (k % 2 == 0 ? 1 : -1) * ((k / 2) + 1) * step;
                    rc = new Rect(x, y, w, h);
                }
                placed.Add(rc);
                Add(new TextBlock
                {
                    Text = text, FontSize = 9, Foreground = br, Width = w, TextAlignment = TextAlignment.Center,
                    Background = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255)), IsHitTestVisible = false,
                }, rc.X, rc.Y);
            };
            foreach (BbBarRun b in r.Bars.OrderBy(b => b.Role == BbRunRole.Top || b.Role == BbRunRole.Bottom ? 0 : 1).ThenBy(b => b.X0))
            {
                bool top = b.Role == BbRunRole.Top || b.Role == BbRunRole.AddTop || b.Role == BbRunRole.SpanTop;
                Brush br = b.Role == BbRunRole.SpanTop || b.Role == BbRunRole.Side ? Minor : top ? TopBar : BotBar;
                // Үндсэн дээд — шугамын дээр, бусад дээд — доор; доод бүгд шугамын дээр (доор нь хамгаалах үе нарийн).
                bool above = b.Role == BbRunRole.Top || !top;
                lenLabel(b.N + "Ø" + b.D + " L=" + Math.Round(b.Length), X(b.X0), X(b.X1), Z(b.Z), br, above);
            }
            foreach (BbBentBar bb in r.Bent)
            {
                double slope = Math.Sqrt(bb.Run * bb.Run + Math.Pow(bb.ZHigh - bb.ZLow, 2));
                lenLabel((bb.Y != null ? bb.Y.Length : 1) + "Ø" + bb.D + " L=" + Math.Round(2 * bb.TopLen + 2 * slope + bb.Flat), X(bb.X - bb.Flat / 2), X(bb.X + bb.Flat / 2), Z(bb.ZLow), Bent, false);
            }

            drawGrids();

            // Огтлол: эхний дунд тулгуурын нүүрнээс 100 (эсвэл 1-р алгаслын төв).
            double xs = !double.IsNaN(SectionX) ? Math.Max(1, Math.Min(beam.Length - 1, SectionX))
                : SelectedSpan >= 0 && SelectedSpan < _bSpans.Count ? Math.Min(_bSpans[SelectedSpan].Mid, _bSpans[SelectedSpan].Lo + 100)
                : sup.Count > 2 ? sup[1].Hi + 100 : r.Spans.Count > 0 ? r.Spans[0].Mid : beam.Length / 2;
            Line(X(xs), Z(beam.H) - 14, X(xs), Z(0) + 14, Brushes.Black, 1.2);
            Label("1", X(xs) + 2, Z(beam.H) - 16, null, 10);
            _secAt = xs;
            DrawBeamSection(r, beam, p, xs, W * 0.72, W - 10, H);
        }

        void DrawBeamSection(BbBeamRebar r, BbBeamInput beam, BbBeamPreset p, double xs, double left, double right, double H)
        {
            double k = Math.Min((right - left - 20) / beam.B, (H - 50) / beam.H);
            double ox = left + (right - left - beam.B * k) / 2, oy = 30 + beam.H * k;
            Func<double, double> Y = y => ox + y * k;
            Func<double, double> Z = z => oy - z * k;
            Label("1–1   x = " + Math.Round(xs), left + 4, 4, null, 12);
            Box(Y(0), Z(beam.H), Y(beam.B), Z(0), Concrete, Brushes.Gray);
            foreach (BbTieShape s in r.StirrupShapes)
            {
                if (s.Pts != null)
                {
                    var pg = new Polygon { Stroke = Tie, StrokeThickness = 1.2 };
                    foreach (double[] q in s.Pts) pg.Points.Add(new Point(Y(q[0]), Z(q[1])));
                    Children.Add(pg);
                }
                else if (s.Closed) Box(Y(s.X0), Z(s.Y1), Y(s.X1), Z(s.Y0), null, Tie);
                else
                {
                    Line(Y(s.X0), Z(s.Y1), Y(s.X1), Z(s.Y0), Tie, 1.2);
                    // Дэгээний тэмдэг: C = хоёул нэг тийш, S = эсрэг.
                    double hk = 6;
                    Line(Y(s.X1), Z(s.Y1), Y(s.X1) + hk, Z(s.Y1) + hk, Tie, 1.2);
                    Line(Y(s.X0), Z(s.Y0), Y(s.X0) + (s.Opposite ? -hk : hk), Z(s.Y0) - hk, Tie, 1.2);
                }
            }
            foreach (double z in r.TieZ) Line(Y(r.StirrupShapes.Count > 0 ? r.StirrupShapes[0].X0 : 0), Z(z), Y(r.StirrupShapes.Count > 0 ? r.StirrupShapes[0].X1 : beam.B), Z(z), Tie, 0.8);
            foreach (BbBarRun b in r.Bars.Where(b => b.X0 <= xs && b.X1 >= xs))
            {
                bool top = b.Role == BbRunRole.Top || b.Role == BbRunRole.AddTop || b.Role == BbRunRole.SpanTop;
                Brush br = b.Role == BbRunRole.SpanTop || b.Role == BbRunRole.Side ? Minor : top ? TopBar : BotBar;
                foreach (double y in b.Y) Dot(Y(y), Z(b.Z), Math.Max(2, b.D / 2.0 * k), br);
            }
            var tops = r.Bars.Where(b => b.X0 <= xs && b.X1 >= xs && (b.Role == BbRunRole.Top || b.Role == BbRunRole.AddTop)).ToList();
            var bots = r.Bars.Where(b => b.X0 <= xs && b.X1 >= xs && (b.Role == BbRunRole.Bottom || b.Role == BbRunRole.AddBottom)).ToList();
            Label(string.Join(" + ", tops.Select(b => b.N + "Ø" + b.D)), Y(beam.B) + 4, Z(beam.H) - 2, TopBar, 10);
            Label(string.Join(" + ", bots.Select(b => b.N + "Ø" + b.D)), Y(beam.B) + 4, Z(0) - 12, BotBar, 10);
        }

        // ── Баганын огтлол дээрх засвар (хэрэглэгч 2026-11-24: «харагдаж байгаа нэг арматурыг сонгоод хуулбарлаад нэмж тавьдаг»).
        double _cOx, _cOy, _cK;
        BbColumnInput _cIn;
        WEllipse _ghost;
        /// <summary>Сүүлд зурсан баганын төлөвлөгөө (огтлолын саваа, хомут) — цонх сонголт / тавихад ашиглана.</summary>
        public BbColumnRebar ColumnPlan { get; private set; }
        /// <summary>Огтлол дээр дарсан: баганын локал мм (x, y), товч.  Огтлолын гадна дарвал дуудагдахгүй.</summary>
        public event Action<double, double, System.Windows.Input.MouseButton> SectionClick;
        /// <summary>Хуулсан савааны «сүүдэр»-ийн Ø (0 = харуулахгүй).</summary>
        public int GhostD;
        /// <summary>Тодруулах саваанууд {x, y} (хомут угсрах горимд сонгосон).</summary>
        public List<double[]> Highlight;

        bool ToSection(Point pt, out double x, out double y)
        {
            x = y = 0;
            if (_cIn == null || _cK <= 0) return false;
            if (_secW > 0 && !InSectionArea(pt)) return false;          // томруулсан огтлол тайрсан хүрээнээс гадуур
            x = (pt.X - _cOx) / _cK; y = (pt.Y - _cOy) / _cK;
            if (_cIn.Round) return Math.Sqrt(Math.Pow(x - _cIn.B / 2, 2) + Math.Pow(y - _cIn.H / 2, 2)) <= _cIn.B / 2;
            return x >= 0 && y >= 0 && x <= _cIn.B && y <= _cIn.H;
        }

        // ── Огтлолыг томруулах (хэрэглэгч 2026-11-25 «scroll хийж баганын огтлолд ойртож хардаг болго»): дугуй — курсорын цэгийг төв болгож ×1…×12;
        // дунд товчоор чирж шилжүүлнэ; дунд товчоор давхар дарвал бүтэн харагдана.  Өөр мөр (багана) сонговол бүтэн рүү буцна.
        double _zoom = 1, _panX, _panY, _kBase, _secW;
        BbColumnInput _zoomFor;
        Action _redraw;
        Point? _panFrom;
        double _panX0, _panY0;

        bool InSectionArea(Point pt) { return _cIn != null && pt.X >= 0 && pt.X <= _secW && pt.Y >= 22; }

        protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            Point pt = e.GetPosition(this);
            if (_redraw == null || _kBase <= 0 || !InSectionArea(pt)) return;
            double mx = (pt.X - _cOx) / _cK, my = (pt.Y - _cOy) / _cK;
            double z = Math.Max(1, Math.Min(12, _zoom * (e.Delta > 0 ? 1.25 : 0.8)));
            if (Math.Abs(z - _zoom) < 1e-9) { e.Handled = true; return; }
            _zoom = z;
            if (_zoom <= 1 + 1e-9) { _zoom = 1; _panX = _panY = 0; }
            else { double k = _kBase * _zoom; _panX = pt.X - mx * k - 20; _panY = pt.Y - my * k - 30; }
            _redraw();
            e.Handled = true;
        }

        protected override void OnMouseDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            Point pt = e.GetPosition(this);
            if (e.ChangedButton == System.Windows.Input.MouseButton.Middle && InSectionArea(pt))
            {
                if (e.ClickCount >= 2) { _zoom = 1; _panX = _panY = 0; _panFrom = null; _redraw?.Invoke(); }
                else { _panFrom = pt; _panX0 = _panX; _panY0 = _panY; CaptureMouse(); }
                e.Handled = true;
                return;
            }
            if (ToSection(pt, out double x, out double y)) { SectionClick?.Invoke(x, y, e.ChangedButton); e.Handled = true; return; }
            if (e.ChangedButton == System.Windows.Input.MouseButton.Left && ToStation(pt, out double st, out int span)) { SpanClick?.Invoke(span, st); e.Handled = true; }
        }

        /// <summary>Сүүлд зурсан огтлолын станц (мм).</summary>
        double _secAt;
        public double SectionAt { get { return _secAt; } }

        protected override void OnMouseUp(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.ChangedButton == System.Windows.Input.MouseButton.Middle && _panFrom != null) { _panFrom = null; ReleaseMouseCapture(); e.Handled = true; }
        }

        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_panFrom != null && e.MiddleButton == System.Windows.Input.MouseButtonState.Pressed && _redraw != null)
            {
                Point cur = e.GetPosition(this);
                _panX = _panX0 + cur.X - _panFrom.Value.X;
                _panY = _panY0 + cur.Y - _panFrom.Value.Y;
                if (_zoom <= 1 + 1e-9) _zoom = 1.0000001;      // бүтэн үед ч чирж болно (дараагийн дугуй бүтэн рүү буцаана)
                _redraw();
                Cursor = System.Windows.Input.Cursors.SizeAll;
                return;
            }
            bool inside = ToSection(e.GetPosition(this), out double x, out double y);
            Cursor = GhostD > 0 && inside ? System.Windows.Input.Cursors.Cross : inside || (_cIn == null && SpanClick != null && ToStation(e.GetPosition(this), out double _, out int _))
                ? System.Windows.Input.Cursors.Hand : null;
            if (_ghost == null) return;
            _ghost.Visibility = GhostD > 0 && inside ? Visibility.Visible : Visibility.Collapsed;
            if (GhostD <= 0 || !inside) return;
            double rr = Math.Max(2, GhostD / 2.0 * _cK);
            _ghost.Width = _ghost.Height = 2 * rr;
            SetLeft(_ghost, _cOx + x * _cK - rr); SetTop(_ghost, _cOy - 22 + y * _cK - rr);      // сүүдэр огтлолын дэд canvas-д (дээрээс 22)
        }

        /// <summary>Огтлол дахь (x, y)-д хамгийн ойр савааны индекс (<see cref="ColumnPlan"/>-ийн Bars), дэлгэц дээр ≤ 8 px эсвэл савааны радиус; үгүй бол −1.</summary>
        public int HitBar(double x, double y)
        {
            if (ColumnPlan == null || _cK <= 0) return -1;
            int best = -1;
            double bd = double.MaxValue;
            for (int i = 0; i < ColumnPlan.Bars.Count; i++)
            {
                BbColumnBar b = ColumnPlan.Bars[i];
                double d = Math.Sqrt(Math.Pow(b.X - x, 2) + Math.Pow(b.Y - y, 2));
                double lim = Math.Max(8 / _cK, (b.D > 0 ? b.D : ColumnPlan.D) / 2.0 + 4 / _cK);
                if (d <= lim && d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>Багана: огтлол (зүүн) + нэг булангийн ширхгийн босоо зам ба хомутын бүс (баруун).  <paramref name="selX"/>, <paramref name="selY"/> — сонгосон саваа.</summary>
        public void ShowColumn(BbColumnInput c, BbColumnPreset p, string title, double selX = double.NaN, double selY = double.NaN, string hint = null)
        {
            Children.Clear();
            _bKx = 0;
            _redraw = () => ShowColumn(c, p, title, selX, selY, hint);
            if (!ReferenceEquals(c, _zoomFor)) { _zoomFor = c; _zoom = 1; _panX = _panY = 0; }
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            ColumnPlan = r;
            _cIn = c;
            double W = Math.Max(400, ActualWidth > 0 ? ActualWidth : 900), H = Height;
            int nExtra = r.Bars.Count(b => b.Extra);
            double kBase = Math.Min((W * 0.56 - 30) / c.B, (H - 50 - (hint != null ? 34 : 0)) / c.H);
            double k = kBase * _zoom;
            double ox = 20 + _panX, oy = 30 + _panY;
            _cOx = ox; _cOy = oy; _cK = k; _kBase = kBase;
            // Огтлол тайрсан дэд canvas-д (томруулахад баруун талын босоо зураг, гарчиг дээр гарахгүй).
            _secW = W * 0.62;
            var sec = new Canvas { Width = _secW, Height = H - 22 - (hint != null ? 34 : 0), ClipToBounds = true, IsHitTestVisible = false };
            SetLeft(sec, 0); SetTop(sec, 22);
            Children.Add(sec);
            _into = sec;
            oy -= 22;                                                // дэд canvas-ын координат
            if (c.Round) Add(new WEllipse { Width = c.B * k, Height = c.B * k, Fill = Concrete, Stroke = Brushes.Gray, StrokeThickness = 1 }, ox, oy);
            else Box(ox, oy, ox + c.B * k, oy + c.H * k, Concrete, Brushes.Gray);
            foreach (BbTieShape s in r.Shapes)
            {
                if (s.Circle)
                    Add(new WEllipse { Width = 2 * s.R * k, Height = 2 * s.R * k, Stroke = Tie, StrokeThickness = 1.4, StrokeDashArray = s.Spiral ? new DoubleCollection { 5, 2 } : null },
                        ox + (s.X0 - s.R) * k, oy + (s.Y0 - s.R) * k);
                else if (s.Pts != null)
                {
                    var pg = new Polygon { Stroke = Tie, StrokeThickness = 1.2 };
                    foreach (double[] q in s.Pts) pg.Points.Add(new Point(ox + q[0] * k, oy + q[1] * k));
                    Target.Children.Add(pg);
                }
                else if (s.Closed) Box(ox + s.X0 * k, oy + s.Y0 * k, ox + s.X1 * k, oy + s.Y1 * k, null, Tie);
                else Line(ox + s.X0 * k, oy + s.Y0 * k, ox + s.X1 * k, oy + s.Y1 * k, Tie, 1.2);
            }
            foreach (BbColumnBar b in r.Bars) Dot(ox + b.X * k, oy + b.Y * k, Math.Max(2, (b.D > 0 ? b.D : r.D) / 2.0 * k), b.Extra ? Minor : b.Group == 0 ? TopBar : BotBar);
            // Томруулсан үед савааны Ø ба тэнхлэг хоорондын зай.
            if (_zoom >= 2.5)
                foreach (BbColumnBar b in r.Bars)
                    Label("Ø" + (b.D > 0 ? b.D : r.D), ox + b.X * k + (b.D > 0 ? b.D : r.D) / 2.0 * k + 2, oy + b.Y * k - 7, Brushes.DimGray, 10);
            foreach (double[] a in r.AddStarters)
            {
                double rr = Math.Max(3, r.D / 2.0 * k + 2);
                Add(new WRect { Width = 2 * rr, Height = 2 * rr, Stroke = Brushes.Gray, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 2 } }, ox + a[0] * k - rr, oy + a[1] * k - rr);
            }
            if (!double.IsNaN(selX))
            {
                double rr = Math.Max(5, r.D / 2.0 * k + 4);
                Add(new WEllipse { Width = 2 * rr, Height = 2 * rr, Stroke = Brushes.Black, StrokeThickness = 2 }, ox + selX * k - rr, oy + selY * k - rr);
            }
            // Хомут угсрах горимд сонгосон саваа — цэнхэр цагираг, дарааллаар нь шугам.
            if (Highlight != null && Highlight.Count > 0)
            {
                double rr = Math.Max(6, r.D / 2.0 * k + 5);
                var hl = new WPolyline { Stroke = Brushes.DodgerBlue, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 2 } };
                foreach (double[] h in Highlight)
                {
                    Add(new WEllipse { Width = 2 * rr, Height = 2 * rr, Stroke = Brushes.DodgerBlue, StrokeThickness = 2.5 }, ox + h[0] * k - rr, oy + h[1] * k - rr);
                    hl.Points.Add(new Point(ox + h[0] * k, oy + h[1] * k));
                }
                if (Highlight.Count >= 3) hl.Points.Add(new Point(ox + Highlight[0][0] * k, oy + Highlight[0][1] * k));
                Target.Children.Add(hl);
            }
            _ghost = new WEllipse { Fill = new SolidColorBrush(Color.FromArgb(120, 0xFF, 0x8C, 0x00)), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            Add(_ghost, 0, 0);
            _into = null;
            oy += 22;
            Label(title + " — " + (c.Round ? "Ø" + Math.Round(c.B) : Math.Round(c.B) + "×" + Math.Round(c.H)) + ", " + (r.Bars.Count - nExtra) + "Ø" + r.D
                + (nExtra > 0 ? " + " + string.Join(" + ", r.Bars.Where(b => b.Extra).GroupBy(b => b.D).Select(g => g.Count() + "Ø" + g.Key)) + " нэмсэн" : "")
                + ", хомут Ø" + r.TieD + " @" + r.S + (r.Warnings.Count > 0 ? "   ⚠ " + r.Warnings.Count : ""), 8, 4, null, 12);
            Add(new TextBlock
            {
                Text = _zoom > 1 + 1e-6 ? "×" + _zoom.ToString("0.0") + "  ·  дунд товч — чирэх, давхар дарвал бүтэн" : "Хулганы дугуй — томруулах",
                FontSize = 10, Foreground = Brushes.Gray, Background = new SolidColorBrush(Color.FromArgb(210, 255, 255, 255)), Padding = new Thickness(3, 0, 3, 0), IsHitTestVisible = false,
            }, 4, 22 + sec.Height - 15);
            if (hint != null)
                Add(new TextBlock { Text = hint, FontSize = 11, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, MaxWidth = Math.Max(160, W * 0.58 - 8) }, 8, H - 34);
            // Босоо: 0…Height + дээш; бүлэг тус бүрийн нэг ширхэг.
            double zmin = Math.Min(0, r.Bars.Concat(r.NewStarters).Min(b => b.Path.Min(q => q[2]))), zmax = Math.Max(c.Height, r.Bars.Max(b => b.Path.Max(q => q[2])));
            double left = W * 0.64, kz = (H - 40) / (zmax - zmin), kxy = Math.Min(kz, (W * 0.3) / Math.Max(c.B, c.H));
            Func<double, double> Zp = z => 26 + (zmax - z) * kz;
            Box(left, Zp(c.Height), left + c.B * kxy, Zp(0), Concrete, Brushes.Gray);
            Line(left - 20, Zp(0), left + c.B * kxy + 20, Zp(0), Brushes.Gray, 1);
            Line(left - 20, Zp(c.Height), left + c.B * kxy + 20, Zp(c.Height), Brushes.Gray, 1);
            foreach (BbTieSet t in r.Ties)
                for (int i = 0; i < t.Count; i++)
                {
                    double z = t.Z0 + i * t.Spacing;
                    Line(left + p.Cover * kxy, Zp(z), left + (c.B - p.Cover) * kxy, Zp(z), Tie, 0.5);
                }
            foreach (int g in r.Bars.Where(b => !b.Extra).Select(b => b.Group).Distinct())
                foreach (BbColumnBar b in r.Bars.Where(x => !x.Extra && x.Group == g && x.Y == r.Bars.Min(y => y.Y)).Take(2))
                {
                    var pl = new WPolyline { Stroke = g == 0 ? TopBar : BotBar, StrokeThickness = 1.6 };
                    foreach (double[] q in b.Path) pl.Points.Add(new Point(left + q[0] * kxy, Zp(q[2])));
                    Children.Add(pl);
                }
            // Нэмсэн саваа — тасархай улбар шар.
            foreach (BbColumnBar b in r.Bars.Where(x => x.Extra).GroupBy(x => Math.Round(x.X)).Select(q => q.First()))
            {
                var pl = new WPolyline { Stroke = Minor, StrokeThickness = 1.6, StrokeDashArray = new DoubleCollection { 4, 2 } };
                foreach (double[] q in b.Path) pl.Points.Add(new Point(left + q[0] * kxy, Zp(q[2])));
                Children.Add(pl);
            }
            // Шинээр үүсгэх гаргалгаа (суурь дотор) — саарал тасархай, суурийн дээд нүүр.
            if (r.NewStarters.Count > 0)
            {
                Line(left - 30, Zp(0), left + c.B * kxy + 30, Zp(0), Brushes.SaddleBrown, 1.2);
                foreach (BbColumnBar b in r.NewStarters.Where(x => !x.Extra && x.Y == r.NewStarters.Min(y => y.Y)).Take(2))
                {
                    var pl = new WPolyline { Stroke = Brushes.DimGray, StrokeThickness = 1.6, StrokeDashArray = new DoubleCollection { 3, 2 } };
                    foreach (double[] q in b.Path) pl.Points.Add(new Point(left + q[0] * kxy, Zp(q[2])));
                    Children.Add(pl);
                }
                Label("гаргалгаа (шинэ)", left + c.B * kxy + 6, Zp(0) + 4, Brushes.DimGray, 10);
            }
        }
    }
}
