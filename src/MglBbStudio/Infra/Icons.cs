using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MglBb.Infra
{
    /// <summary>
    /// Ribbon-ы дүрс (файлгүй — DLL дотор вектороор зурна).  Товч бүр өөрийн утгатай зурагтай (зураг, хэмжээс, арматур, шат …), арын өнгө нь
    /// ribbon-ы бүлгийн өнгө: ажлын зураг — хөх, арматур — улаан хүрэн, загвар — ногоон, LIRA — нил ягаан, шүүлт — усан ногоон, стандарт — шар хүрэн.
    /// Мэдэгдэхгүй түлхүүр бол хуучнаараа нэг үсэг.
    /// </summary>
    internal static class Icons
    {
        public static readonly Color Drawings = Color.FromRgb(0x1F, 0x4E, 0x8C);
        public static readonly Color Rebar = Color.FromRgb(0x9A, 0x3B, 0x24);
        public static readonly Color Model = Color.FromRgb(0x2E, 0x6B, 0x3A);
        public static readonly Color Lira = Color.FromRgb(0x5B, 0x3A, 0x8C);
        public static readonly Color Check = Color.FromRgb(0x1F, 0x6B, 0x73);
        public static readonly Color Standard = Color.FromRgb(0x80, 0x5C, 0x10);
        private static readonly Color Back = Color.FromRgb(0x1F, 0x38, 0x64);
        private static readonly Color Accent = Color.FromRgb(0xF2, 0xA5, 0x3A);

        /// <summary>Нэг үсэгтэй хуучин дүрс (нөөц).</summary>
        public static BitmapSource Glyph(string text, int size) => Glyph(text, size, Back);

        public static BitmapSource Glyph(string text, int size, Color back)
        {
            return Render(size, back, (dc, s) =>
            {
                var ft = new FormattedText(text ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), s * 0.58, Brushes.White, 1.0);
                dc.DrawText(ft, new Point((s - ft.Width) / 2, (s - ft.Height) / 2));
            });
        }

        /// <summary>Товчны утгатай дүрс.  <paramref name="key"/> — <see cref="Keys"/>-ийн нэг.</summary>
        public static BitmapSource Draw(string key, int size, Color back, string fallback = null)
        {
            if (key == null || !Painters.TryGetValue(key, out Action<P> paint)) return Glyph(fallback ?? "?", size, back);
            return Render(size, back, (dc, s) => paint(new P(dc, s)));
        }

        public static IEnumerable<string> Keys => Painters.Keys;

        private static BitmapSource Render(int size, Color back, Action<DrawingContext, double> body)
        {
            try
            {
                var dv = new DrawingVisual();
                using (DrawingContext dc = dv.RenderOpen())
                {
                    double r = size * 0.2;
                    var g = new LinearGradientBrush(Lighten(back, 0.18), back, 90);
                    dc.DrawRoundedRectangle(g, null, new Rect(0, 0, size, size), r, r);
                    body(dc, size);
                }
                var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(dv);
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private static Color Lighten(Color c, double k) =>
            Color.FromRgb((byte)(c.R + (255 - c.R) * k), (byte)(c.G + (255 - c.G) * k), (byte)(c.B + (255 - c.B) * k));

        /// <summary>0..1 координатаар (дүрсний доторх 12%-ийн захтай) зурах туслах.</summary>
        private sealed class P
        {
            private readonly DrawingContext dc;
            private readonly double s, pad, k;
            public readonly Pen Pen, Thin, Accent, Dash;
            public readonly Brush White = Brushes.White, Orange;

            public P(DrawingContext dc, double size)
            {
                this.dc = dc; s = size; pad = size * 0.14; k = size - 2 * pad;
                double w = Math.Max(1.15, size / 16.0 * 1.25);
                Pen = Mk(Colors.White, w);
                Thin = Mk(Colors.White, Math.Max(0.9, w * 0.6));
                Orange = new SolidColorBrush(Icons.Accent);
                Accent = Mk(Icons.Accent, w);
                Dash = Mk(Colors.White, Math.Max(0.9, w * 0.7));
                Dash.DashStyle = new DashStyle(new double[] { 1.6, 1.4 }, 0);
            }

            private static Pen Mk(Color c, double w) => new Pen(new SolidColorBrush(c), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            public Point T(double x, double y) => new Point(pad + x * k, pad + y * k);
            public double L(double v) => v * k;

            public void Line(Pen p, double x1, double y1, double x2, double y2) => dc.DrawLine(p, T(x1, y1), T(x2, y2));
            public void Rect(Pen p, double x, double y, double w, double h, Brush fill = null) => dc.DrawRectangle(fill, p, new Rect(T(x, y), T(x + w, y + h)));
            public void Fill(Brush b, double x, double y, double w, double h) => dc.DrawRectangle(b, null, new Rect(T(x, y), T(x + w, y + h)));
            public void Circle(Pen p, double x, double y, double r, Brush fill = null) => dc.DrawEllipse(fill, p, T(x, y), L(r), L(r));

            public void Poly(Pen p, bool closed, Brush fill, params double[] xy)
            {
                var g = new StreamGeometry();
                using (StreamGeometryContext c = g.Open())
                {
                    c.BeginFigure(T(xy[0], xy[1]), fill != null, closed);
                    for (int i = 2; i + 1 < xy.Length; i += 2) c.LineTo(T(xy[i], xy[i + 1]), true, true);
                }
                g.Freeze();
                dc.DrawGeometry(fill, p, g);
            }

            public void Path(Pen p, Brush fill, string data)
            {
                // «M x y L x y A …» гэх мэт 0..1 координаттай зам: дүрсний хэмжээнд хувиргана.
                Geometry g = Geometry.Parse(data).Clone();
                g.Transform = new MatrixTransform(k, 0, 0, k, pad, pad);
                dc.DrawGeometry(fill, p, g);
            }

            /// <summary>Хуудас: нугалсан булантай тэгш өнцөгт.</summary>
            public void Sheet(double x, double y, double w, double h)
            {
                double f = Math.Min(w, h) * 0.3;
                Poly(Pen, true, null, x, y, x + w - f, y, x + w, y + f, x + w, y + h, x, y + h);
                Poly(Thin, false, null, x + w - f, y, x + w - f, y + f, x + w, y + f);
            }

            public void Arrow(Pen p, double x1, double y1, double x2, double y2, double head = 0.16)
            {
                Line(p, x1, y1, x2, y2);
                double a = Math.Atan2(y2 - y1, x2 - x1);
                for (int sgn = -1; sgn <= 1; sgn += 2)
                {
                    double b = a + Math.PI + sgn * 0.5;
                    Line(p, x2, y2, x2 + head * Math.Cos(b), y2 + head * Math.Sin(b));
                }
            }

            /// <summary>Баруун доод буланд жижиг тэмдэг (+, ✓ …) — улбар шар дугуй.</summary>
            public void BadgePlus()
            {
                Circle(null, 0.84, 0.84, 0.2, Orange);
                Line(Pen, 0.84, 0.74, 0.84, 0.94);
                Line(Pen, 0.74, 0.84, 0.94, 0.84);
            }

            public void BadgeCheck()
            {
                Circle(null, 0.82, 0.82, 0.22, Orange);
                Poly(Pen, false, null, 0.71, 0.82, 0.79, 0.9, 0.93, 0.74);
            }

            public void Steps(double x, double y, double w, double h, int n)
            {
                var xy = new List<double> { x, y + h };
                for (int i = 0; i < n; i++)
                {
                    double yy = y + h - h * (i + 1) / n;
                    xy.Add(x + w * i / n); xy.Add(yy);
                    xy.Add(x + w * (i + 1) / n); xy.Add(yy);
                }
                xy.Add(x + w); xy.Add(y + h);
                Poly(Pen, true, null, xy.ToArray());
            }
        }

        private static readonly Dictionary<string, Action<P>> Painters = new Dictionary<string, Action<P>>
        {
            // ── Ажлын зураг ──
            ["generate"] = p =>
            {
                p.Sheet(0.02, 0.0, 0.7, 0.9);
                p.Line(p.Thin, 0.14, 0.42, 0.56, 0.42);
                p.Line(p.Thin, 0.14, 0.58, 0.56, 0.58);
                p.Line(p.Thin, 0.14, 0.74, 0.4, 0.74);
                p.BadgePlus();
            },
            ["formwork"] = p =>
            {
                p.Line(p.Thin, 0.0, 0.2, 1.0, 0.2); p.Line(p.Thin, 0.0, 0.8, 1.0, 0.8);
                p.Line(p.Thin, 0.2, 0.0, 0.2, 1.0); p.Line(p.Thin, 0.8, 0.0, 0.8, 1.0);
                p.Line(p.Pen, 0.2, 0.2, 0.8, 0.2); p.Line(p.Pen, 0.2, 0.8, 0.8, 0.8);
                p.Line(p.Pen, 0.2, 0.2, 0.2, 0.8); p.Line(p.Pen, 0.8, 0.2, 0.8, 0.8);
                foreach (double x in new[] { 0.2, 0.8 }) foreach (double y in new[] { 0.2, 0.8 }) p.Fill(p.Orange, x - 0.11, y - 0.11, 0.22, 0.22);
            },
            ["annotate"] = p =>
            {
                p.Line(p.Thin, 0.05, 0.08, 0.05, 0.42); p.Line(p.Thin, 0.95, 0.08, 0.95, 0.42);
                p.Line(p.Pen, 0.05, 0.25, 0.95, 0.25);
                p.Line(p.Pen, 0.0, 0.33, 0.1, 0.17); p.Line(p.Pen, 0.9, 0.33, 1.0, 0.17);
                p.Rect(p.Pen, 0.38, 0.6, 0.58, 0.32, p.Orange);
                p.Line(p.Pen, 0.38, 0.76, 0.1, 0.92);
                p.Circle(null, 0.1, 0.92, 0.06, p.White);
            },
            ["fix"] = p =>
            {
                p.Sheet(0.0, 0.0, 0.66, 0.86);
                p.Line(p.Thin, 0.12, 0.42, 0.5, 0.42);
                p.Line(p.Thin, 0.12, 0.6, 0.36, 0.6);
                p.Poly(null, true, p.Orange, 0.52, 0.98, 0.56, 0.78, 0.9, 0.44, 1.0, 0.54, 0.66, 0.88);
                p.Poly(p.Thin, true, null, 0.52, 0.98, 0.56, 0.78, 0.9, 0.44, 1.0, 0.54, 0.66, 0.88);
            },
            ["break"] = p =>
            {
                p.Poly(p.Pen, false, null, 0.0, 0.5, 0.38, 0.5, 0.46, 0.18, 0.56, 0.82, 0.64, 0.5, 1.0, 0.5);
                p.Line(p.Thin, 0.0, 0.18, 0.3, 0.18); p.Line(p.Thin, 0.0, 0.82, 0.3, 0.82);
                p.Line(p.Thin, 0.72, 0.18, 1.0, 0.18); p.Line(p.Thin, 0.72, 0.82, 1.0, 0.82);
            },
            ["hide"] = p =>
            {
                p.Path(p.Pen, null, "M 0,0.5 Q 0.5,0.05 1,0.5 Q 0.5,0.95 0,0.5 Z");
                p.Circle(null, 0.5, 0.5, 0.15, p.White);
                p.Line(p.Accent, 0.12, 0.92, 0.88, 0.08);
            },
            ["titletop"] = p =>
            {
                p.Rect(p.Pen, 0.0, 0.36, 0.7, 0.62);
                p.Fill(p.Orange, 0.0, 0.14, 0.5, 0.14);
                p.Arrow(p.Pen, 0.88, 0.95, 0.88, 0.08, 0.18);
            },
            ["sheetfollow"] = p =>
            {
                p.Rect(p.Pen, 0.0, 0.0, 0.55, 0.7);
                p.Fill(p.Orange, 0.08, 0.1, 0.18, 0.2);
                p.Rect(p.Pen, 0.45, 0.3, 0.55, 0.7);
                p.Fill(p.Orange, 0.53, 0.4, 0.18, 0.2);
            },
            ["sketchtask"] = p =>
            {
                // Хуудас дээрх өнгөт гар зураас.
                p.Rect(p.Pen, 0.08, 0.04, 0.7, 0.92);
                p.Line(p.Accent, 0.28, 0.2, 0.28, 0.82);
                p.Fill(p.Orange, 0.48, 0.2, 0.08, 0.4);
                p.Line(p.Pen, 0.62, 0.95, 0.95, 0.5);
            },
            ["colnum"] = p =>
            {
                // Хоёр ижил багана (нэг марк) ба гуравдахь өөр.
                p.Rect(p.Pen, 0.04, 0.3, 0.22, 0.66);
                p.Rect(p.Pen, 0.38, 0.3, 0.22, 0.66);
                p.Fill(p.Orange, 0.72, 0.3, 0.24, 0.66);
                p.Line(p.Accent, 0.04, 0.14, 0.6, 0.14);
            },
            ["endsym"] = p =>
            {
                p.Line(p.Pen, 0.18, 0.5, 0.82, 0.5);
                p.Circle(null, 0.12, 0.5, 0.12, p.Orange);
                p.Poly(p.Pen, false, null, 0.82, 0.5, 0.95, 0.5, 0.95, 0.2);
                p.Line(p.Thin, 0.36, 0.3, 0.36, 0.7); p.Line(p.Thin, 0.6, 0.3, 0.6, 0.7);
            },
            ["usersec"] = p =>
            {
                // Дамнурууны дэлгээс, дундуур нь огтлолын шугам (сумтай), баруун дээд буланд огтлол.
                p.Rect(p.Pen, 0.0, 0.42, 0.62, 0.3);
                p.Line(p.Accent, 0.31, 0.3, 0.31, 0.84);
                p.Poly(p.Pen, false, null, 0.31, 0.3, 0.2, 0.3);
                p.Poly(p.Pen, false, null, 0.31, 0.84, 0.2, 0.84);
                p.Fill(p.Orange, 0.72, 0.08, 0.26, 0.36);
                p.Rect(p.Pen, 0.72, 0.08, 0.26, 0.36);
            },
            ["dimline"] = p =>
            {
                p.Line(p.Pen, 0.0, 0.5, 1.0, 0.5);
                foreach (double x in new[] { 0.0, 0.4, 1.0 })
                {
                    p.Line(p.Thin, x, 0.25, x, 0.75);
                    p.Line(p.Pen, x - 0.08, 0.6, x + 0.08, 0.4);
                }
                p.Fill(p.Orange, 0.12, 0.22, 0.16, 0.12); p.Fill(p.Orange, 0.6, 0.22, 0.2, 0.12);
            },
            ["schedule"] = p =>
            {
                p.Rect(p.Pen, 0.0, 0.05, 1.0, 0.9);
                p.Fill(p.Orange, 0.0, 0.05, 1.0, 0.22);
                p.Rect(p.Pen, 0.0, 0.05, 1.0, 0.9);
                p.Line(p.Thin, 0.0, 0.5, 1.0, 0.5); p.Line(p.Thin, 0.0, 0.72, 1.0, 0.72);
                p.Line(p.Thin, 0.36, 0.05, 0.36, 0.95); p.Line(p.Thin, 0.68, 0.05, 0.68, 0.95);
            },
            ["partition"] = p =>
            {
                p.Poly(p.Pen, true, null, 0.5, 0.42, 1.0, 0.64, 0.5, 0.86, 0.0, 0.64);
                p.Poly(p.Pen, true, p.Orange, 0.5, 0.12, 1.0, 0.34, 0.5, 0.56, 0.0, 0.34);
            },

            // ── Арматур ──
            ["beam"] = p =>
            {
                p.Rect(p.Pen, 0.0, 0.25, 1.0, 0.5);
                p.Line(p.Accent, 0.06, 0.36, 0.94, 0.36); p.Line(p.Accent, 0.06, 0.64, 0.94, 0.64);
                foreach (double x in new[] { 0.18, 0.34, 0.5, 0.66, 0.82 }) p.Line(p.Thin, x, 0.3, x, 0.7);
            },
            ["column"] = p =>
            {
                p.Rect(p.Pen, 0.25, 0.0, 0.5, 1.0);
                p.Line(p.Accent, 0.36, 0.05, 0.36, 0.95); p.Line(p.Accent, 0.64, 0.05, 0.64, 0.95);
                foreach (double y in new[] { 0.16, 0.32, 0.5, 0.68, 0.84 }) p.Line(p.Thin, 0.3, y, 0.7, y);
            },
            ["hiddencol"] = p =>
            {
                p.Poly(p.Pen, true, null, 0.0, 0.0, 0.42, 0.0, 0.42, 0.58, 1.0, 0.58, 1.0, 1.0, 0.0, 1.0);
                p.Poly(p.Thin, true, null, 0.12, 0.12, 0.3, 0.12, 0.3, 0.7, 0.88, 0.7, 0.88, 0.88, 0.12, 0.88);
                foreach (var c in new[] { (0.12, 0.12), (0.3, 0.12), (0.12, 0.5), (0.12, 0.88), (0.3, 0.7), (0.6, 0.7), (0.88, 0.7), (0.6, 0.88), (0.88, 0.88), (0.3, 0.88) })
                    p.Circle(null, c.Item1, c.Item2, 0.07, p.Orange);
            },
            ["slab"] = p =>
            {
                p.Poly(p.Pen, true, null, 0.25, 0.1, 1.0, 0.1, 0.75, 0.9, 0.0, 0.9);
                for (int i = 1; i <= 2; i++)
                {
                    double t = i / 3.0;
                    p.Line(p.Accent, 0.25 - 0.25 * t, 0.1 + 0.8 * t, 1.0 - 0.25 * t, 0.1 + 0.8 * t);
                    p.Line(p.Accent, 0.25 + 0.75 * t, 0.1, 0.75 * t, 0.9);
                }
            },
            ["wall"] = p =>
            {
                p.Rect(p.Pen, 0.1, 0.0, 0.8, 1.0);
                foreach (double x in new[] { 0.3, 0.7 }) p.Line(p.Accent, x, 0.04, x, 0.96);
                foreach (double y in new[] { 0.2, 0.4, 0.8 }) p.Line(p.Accent, 0.14, y, 0.86, y);
                p.Rect(p.Pen, 0.42, 0.5, 0.2, 0.22, new SolidColorBrush(Color.FromRgb(0x9A, 0x3B, 0x24)));
            },
            ["wallopen"] = p =>
            {
                p.Rect(p.Pen, 0.0, 0.0, 1.0, 1.0);
                p.Rect(p.Pen, 0.32, 0.3, 0.36, 0.4);
                p.Line(p.Accent, 0.06, 0.22, 0.94, 0.22); p.Line(p.Accent, 0.06, 0.78, 0.94, 0.78);
                p.Line(p.Accent, 0.24, 0.06, 0.24, 0.94); p.Line(p.Accent, 0.76, 0.06, 0.76, 0.94);
                p.Line(p.Thin, 0.06, 0.34, 0.2, 0.12); p.Line(p.Thin, 0.8, 0.12, 0.94, 0.34);
            },
            ["role"] = p =>
            {
                p.Poly(p.Pen, true, p.Orange, 0.05, 0.45, 0.45, 0.05, 0.95, 0.05, 0.95, 0.55, 0.55, 0.95);
                p.Circle(p.Pen, 0.74, 0.26, 0.08, new SolidColorBrush(Color.FromRgb(0x9A, 0x3B, 0x24)));
            },
            ["group"] = p =>
            {
                p.Rect(p.Dash, 0.0, 0.0, 1.0, 1.0);
                foreach (double y in new[] { 0.3, 0.5, 0.7 }) p.Line(p.Accent, 0.18, y, 0.82, y);
            },
            ["wallgroup"] = p =>
            {
                // Хоёр давхрын хана (босоо саваа), давхар бүр тасархай хүрээтэй групп.
                p.Rect(p.Dash, 0.05, 0.02, 0.9, 0.44);
                p.Rect(p.Dash, 0.05, 0.54, 0.9, 0.44);
                foreach (double x in new[] { 0.25, 0.5, 0.75 }) { p.Line(p.Accent, x, 0.08, x, 0.40); p.Line(p.Accent, x, 0.60, x, 0.92); }
            },
            ["slabopen"] = p =>
            {
                // Хавтан, нээлхий, түүнийг хүрээлэх саваа.
                p.Rect(p.Pen, 0.0, 0.0, 1.0, 1.0);
                p.Rect(p.Pen, 0.34, 0.34, 0.32, 0.32, Brushes.White);
                p.Line(p.Accent, 0.12, 0.26, 0.88, 0.26); p.Line(p.Accent, 0.12, 0.74, 0.88, 0.74);
                p.Line(p.Accent, 0.26, 0.12, 0.26, 0.88); p.Line(p.Accent, 0.74, 0.12, 0.74, 0.88);
            },
            ["merge"] = p =>
            {
                // Тасархай (жижиг олонлог) саваанууд нэг хаалтанд нэгдэнэ.
                double[] xs = { 0.12, 0.3, 0.48, 0.66, 0.84 };
                for (int i = 0; i < xs.Length; i++) p.Line(i % 2 == 0 ? p.Pen : p.Accent, xs[i], 0.08, xs[i], 0.66);
                p.Line(p.Accent, 0.12, 0.84, 0.84, 0.84);
                p.Line(p.Accent, 0.12, 0.84, 0.12, 0.74); p.Line(p.Accent, 0.84, 0.84, 0.84, 0.74);
            },
            ["stagger"] = p =>
            {
                // Ташуу ирмэг (тасархай) ба түүний доор шаталсан урттай саваанууд.
                p.Line(p.Dash, 0.06, 0.08, 0.94, 0.4);
                double[] ends = { 0.2, 0.2, 0.45, 0.45, 0.7, 0.7 };
                for (int i = 0; i < ends.Length; i++) { double x = 0.1 + i * 0.16; p.Line(i / 2 % 2 == 0 ? p.Accent : p.Pen, x, 0.96, x, 0.12 + ends[i] * 0.35 + 0.05); }
            },
            ["hostfix"] = p =>
            {
                p.Rect(p.Pen, 0.0, 0.0, 0.42, 0.42);
                p.Rect(p.Pen, 0.58, 0.58, 0.42, 0.42, p.Orange);
                p.Arrow(p.Pen, 0.28, 0.6, 0.48, 0.8, 0.14);
                p.Path(p.Pen, null, "M 0.21,0.48 Q 0.2,0.8 0.48,0.8");
                p.Line(p.Accent, 0.08, 0.21, 0.34, 0.21);
            },

            // ── Загвар ──
            ["stairlink"] = p =>
            {
                p.Steps(0.0, 0.25, 0.75, 0.75, 4);
                p.Path(p.Accent, null, "M 0.62,0.22 L 0.78,0.06 A 0.08,0.08 0 0 1 0.94,0.22 L 0.86,0.3");
                p.Path(p.Accent, null, "M 0.74,0.14 L 0.86,0.02");
            },
            ["stairfollow"] = p =>
            {
                p.Steps(0.0, 0.25, 0.75, 0.75, 4);
                p.Path(p.Accent, null, "M 0.45,0.16 Q 0.7,-0.04 0.9,0.2");
                p.Line(p.Accent, 0.9, 0.2, 0.92, 0.04); p.Line(p.Accent, 0.9, 0.2, 0.76, 0.18);
            },
            ["linkmodel"] = p =>
            {
                p.Rect(p.Dash, 0.0, 0.0, 0.6, 0.6);
                p.Rect(p.Pen, 0.4, 0.4, 0.6, 0.6, p.Orange);
                p.Arrow(p.Pen, 0.14, 0.3, 0.14, 0.86, 0.12);
                p.Line(p.Pen, 0.14, 0.86, 0.3, 0.86);
            },

            // ── LIRA ──
            ["liramodel"] = p =>
            {
                foreach (double x in new[] { 0.05, 0.5, 0.95 }) p.Line(p.Pen, x, 0.08, x, 1.0);
                foreach (double y in new[] { 0.08, 0.54 }) p.Line(p.Pen, 0.05, y, 0.95, y);
                p.Line(p.Thin, 0.05, 0.54, 0.5, 0.08); p.Line(p.Thin, 0.5, 0.54, 0.95, 0.08);
                foreach (double x in new[] { 0.05, 0.5, 0.95 }) foreach (double y in new[] { 0.08, 0.54 }) p.Circle(null, x, y, 0.07, p.Orange);
            },
            ["liracheck"] = p =>
            {
                foreach (double x in new[] { 0.05, 0.6 }) p.Line(p.Pen, x, 0.08, x, 0.95);
                p.Line(p.Pen, 0.05, 0.08, 0.6, 0.08); p.Line(p.Pen, 0.05, 0.5, 0.6, 0.5);
                p.Line(p.Thin, 0.05, 0.5, 0.6, 0.08);
                p.BadgeCheck();
            },
            ["task"] = p =>
            {
                p.Rect(p.Pen, 0.08, 0.1, 0.62, 0.88);
                p.Rect(p.Pen, 0.24, 0.0, 0.3, 0.16, p.Orange);
                p.Line(p.Thin, 0.2, 0.38, 0.58, 0.38); p.Line(p.Thin, 0.2, 0.54, 0.58, 0.54); p.Line(p.Thin, 0.2, 0.7, 0.44, 0.7);
                p.Arrow(p.Accent, 0.62, 0.86, 0.98, 0.86, 0.14);
            },

            // ── Шүүлт ──
            // ── Шалгалт / тооцооны хэрэгслүүд (2026-11-25) ──
            ["qa"] = p =>
            {
                // Хуудас + зөв тэмдэг.
                p.Sheet(0.12, 0.0, 0.76, 1.0);
                p.Poly(p.Accent, false, null, 0.3, 0.56, 0.45, 0.74, 0.72, 0.36);
            },
            ["clash"] = p =>
            {
                // Огтлолцсон хоёр саваа, уулзвар нь тэмдэглэгдсэн.
                p.Line(p.Pen, 0.04, 0.5, 0.96, 0.5);
                p.Line(p.Pen, 0.5, 0.04, 0.5, 0.96);
                p.Circle(p.Accent, 0.5, 0.5, 0.22);
            },
            ["ascheck"] = p =>
            {
                // Огтлол: дээд саваа цагаан, доод саваа улбар (шаардлагатай ↔ тавигдсан).
                p.Rect(p.Pen, 0.16, 0.04, 0.68, 0.92);
                foreach (double x in new[] { 0.32, 0.5, 0.68 }) p.Circle(null, x, 0.24, 0.07, p.White);
                foreach (double x in new[] { 0.36, 0.64 }) p.Circle(null, x, 0.76, 0.08, p.Orange);
            },
            ["quantity"] = p =>
            {
                // Өөр урттай саваанууд, тайрах тэмдэгтэй.
                p.Line(p.Pen, 0.04, 0.2, 0.96, 0.2);
                p.Line(p.Pen, 0.04, 0.5, 0.72, 0.5);
                p.Line(p.Pen, 0.04, 0.8, 0.46, 0.8);
                p.Line(p.Accent, 0.6, 0.08, 0.6, 0.32);
                p.Line(p.Accent, 0.36, 0.38, 0.36, 0.62);
            },
            ["stale"] = p =>
            {
                // Хуудас + дахин гаргах сум.
                p.Sheet(0.02, 0.0, 0.6, 0.8);
                p.Path(p.Accent, null, "M 0.56 0.62 A 0.2 0.2 0 1 0 0.76 0.82");
                p.Poly(p.Accent, false, null, 0.46, 0.5, 0.56, 0.62, 0.68, 0.52);
            },
            ["snapshot"] = p =>
            {
                // Хоёр хуудас, хооронд нь «=».
                p.Sheet(0.0, 0.1, 0.38, 0.8);
                p.Sheet(0.62, 0.1, 0.38, 0.8);
                p.Line(p.Accent, 0.44, 0.42, 0.56, 0.42);
                p.Line(p.Accent, 0.44, 0.58, 0.56, 0.58);
            },
            ["guide"] = p =>
            {
                p.Circle(p.Pen, 0.5, 0.5, 0.48);
                p.Path(p.Accent, null, "M 0.36 0.38 A 0.14 0.14 0 1 1 0.5 0.52 L 0.5 0.62");
                p.Circle(null, 0.5, 0.76, 0.05, p.Orange);
            },
            ["footing"] = p =>
            {
                // Багана + суурийн дэвсгэр, доод тор.
                p.Rect(p.Pen, 0.38, 0.0, 0.24, 0.55);
                p.Rect(p.Pen, 0.04, 0.55, 0.92, 0.38);
                p.Line(p.Accent, 0.12, 0.82, 0.88, 0.82);
                foreach (double x in new[] { 0.2, 0.4, 0.6, 0.8 }) p.Circle(null, x, 0.74, 0.04, p.Orange);
            },
            ["print"] = p =>
            {
                // Хэвлэгч: дээрээс хуудас орж, доороос гарна.
                p.Rect(p.Pen, 0.24, 0.0, 0.52, 0.3);
                p.Rect(p.Pen, 0.04, 0.3, 0.92, 0.4);
                p.Rect(p.Accent, 0.24, 0.58, 0.52, 0.42);
                p.Line(p.Thin, 0.34, 0.74, 0.66, 0.74); p.Line(p.Thin, 0.34, 0.86, 0.66, 0.86);
            },
            ["ifc"] = p =>
            {
                // Шоо (загвар) + доош сум (гаргах).
                p.Rect(p.Pen, 0.08, 0.3, 0.5, 0.5);
                p.Line(p.Pen, 0.08, 0.3, 0.3, 0.1); p.Line(p.Pen, 0.58, 0.3, 0.8, 0.1); p.Line(p.Pen, 0.3, 0.1, 0.8, 0.1);
                p.Line(p.Pen, 0.8, 0.1, 0.8, 0.6); p.Line(p.Pen, 0.58, 0.8, 0.8, 0.6);
                p.Line(p.Accent, 0.33, 0.42, 0.33, 0.7); p.Line(p.Accent, 0.22, 0.6, 0.33, 0.7); p.Line(p.Accent, 0.44, 0.6, 0.33, 0.7);
            },
            ["sheetlist"] = p =>
            {
                p.Sheet(0.12, 0.0, 0.76, 1.0);
                foreach (double y in new[] { 0.4, 0.58, 0.76 }) { p.Circle(null, 0.28, y, 0.04, p.Orange); p.Line(p.Thin, 0.4, y, 0.74, y); }
            },
            ["joint3d"] = p =>
            {
                // Багана + дамнурууны зангилаа, изометр.
                p.Rect(p.Pen, 0.36, 0.0, 0.28, 1.0);
                p.Poly(p.Pen, true, null, 0.0, 0.3, 0.36, 0.3, 0.36, 0.56, 0.0, 0.56);
                p.Poly(p.Pen, true, null, 0.64, 0.3, 1.0, 0.3, 1.0, 0.56, 0.64, 0.56);
                p.Circle(p.Accent, 0.5, 0.43, 0.17);
            },
            ["norm"] = p =>
            {
                // Огтлол + хэмжих тэмдэг (цэвэр зай).
                p.Rect(p.Pen, 0.1, 0.1, 0.8, 0.8);
                foreach (double x in new[] { 0.3, 0.5, 0.7 }) p.Circle(null, x, 0.72, 0.07, p.White);
                p.Line(p.Accent, 0.37, 0.5, 0.43, 0.5); p.Line(p.Accent, 0.37, 0.42, 0.37, 0.58); p.Line(p.Accent, 0.43, 0.42, 0.43, 0.58);
                p.Poly(p.Accent, false, null, 0.56, 0.3, 0.66, 0.4, 0.84, 0.2);
            },
            ["pack"] = p =>
            {
                // Хайрцаг + дээш / доош сум.
                p.Rect(p.Pen, 0.08, 0.42, 0.84, 0.54);
                p.Line(p.Thin, 0.08, 0.6, 0.92, 0.6);
                p.Line(p.Accent, 0.36, 0.02, 0.36, 0.34); p.Poly(p.Accent, false, null, 0.24, 0.14, 0.36, 0.02, 0.48, 0.14);
                p.Line(p.Accent, 0.66, 0.02, 0.66, 0.34); p.Poly(p.Accent, false, null, 0.54, 0.22, 0.66, 0.34, 0.78, 0.22);
            },
            ["ratio"] = p =>
            {
                p.Circle(p.Pen, 0.22, 0.22, 0.16);
                p.Circle(p.Pen, 0.78, 0.78, 0.16);
                p.Line(p.Accent, 0.9, 0.06, 0.1, 0.94);
            },
            ["filter"] = p =>
            {
                p.Poly(p.Pen, true, null, 0.0, 0.05, 1.0, 0.05, 0.62, 0.5, 0.62, 0.95, 0.38, 0.8, 0.38, 0.5);
                p.Fill(p.Orange, 0.12, 0.13, 0.76, 0.08);
            },
            ["color"] = p =>
            {
                p.Circle(p.Thin, 0.35, 0.36, 0.28, new SolidColorBrush(Color.FromArgb(230, 0xE5, 0x4B, 0x4B)));
                p.Circle(p.Thin, 0.65, 0.36, 0.28, new SolidColorBrush(Color.FromArgb(200, 0xF2, 0xC1, 0x3A)));
                p.Circle(p.Thin, 0.5, 0.64, 0.28, new SolidColorBrush(Color.FromArgb(200, 0x4F, 0xA3, 0xE0)));
            },

            // ── Стандарт ──
            ["learn"] = p =>
            {
                p.Poly(p.Pen, true, p.White, 0.5, 0.1, 1.0, 0.34, 0.5, 0.58, 0.0, 0.34);
                p.Path(p.Pen, null, "M 0.2,0.46 L 0.2,0.74 Q 0.5,0.96 0.8,0.74 L 0.8,0.46");
                p.Line(p.Accent, 0.94, 0.37, 0.94, 0.78);
                p.Circle(null, 0.94, 0.82, 0.07, p.Orange);
            },
            ["golden"] = p =>
            {
                var xy = new List<double>();
                for (int i = 0; i < 10; i++)
                {
                    double a = -Math.PI / 2 + i * Math.PI / 5, r = i % 2 == 0 ? 0.52 : 0.22;
                    xy.Add(0.5 + r * Math.Cos(a)); xy.Add(0.54 + r * Math.Sin(a));
                }
                p.Poly(p.Thin, true, p.Orange, xy.ToArray());
            },
            ["album"] = p =>
            {
                p.Path(p.Pen, null, "M 0.5,0.22 Q 0.25,0.06 0,0.14 L 0,0.86 Q 0.25,0.78 0.5,0.94 Q 0.75,0.78 1,0.86 L 1,0.14 Q 0.75,0.06 0.5,0.22 Z");
                p.Line(p.Pen, 0.5, 0.22, 0.5, 0.94);
                p.Line(p.Accent, 0.12, 0.36, 0.38, 0.42); p.Line(p.Accent, 0.12, 0.56, 0.38, 0.62);
                p.Line(p.Thin, 0.62, 0.42, 0.88, 0.36); p.Line(p.Thin, 0.62, 0.62, 0.88, 0.56);
            },
            ["issues"] = p =>
            {
                p.Poly(p.Pen, true, p.Orange, 0.5, 0.02, 1.0, 0.94, 0.0, 0.94);
                p.Line(p.Pen, 0.5, 0.34, 0.5, 0.64);
                p.Circle(null, 0.5, 0.79, 0.06, p.White);
            },
            ["settings"] = p =>
            {
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    p.Line(p.Pen, 0.5 + 0.3 * Math.Cos(a), 0.5 + 0.3 * Math.Sin(a), 0.5 + 0.47 * Math.Cos(a), 0.5 + 0.47 * Math.Sin(a));
                }
                p.Circle(p.Pen, 0.5, 0.5, 0.3);
                p.Circle(null, 0.5, 0.5, 0.12, p.Orange);
            },
            ["ai"] = p =>
            {
                p.Path(p.Pen, p.White, "M 0.42,0.1 Q 0.46,0.5 0.82,0.54 Q 0.46,0.58 0.42,0.98 Q 0.38,0.58 0.02,0.54 Q 0.38,0.5 0.42,0.1 Z");
                p.Path(null, p.Orange, "M 0.82,0.0 Q 0.84,0.18 1.0,0.2 Q 0.84,0.22 0.82,0.4 Q 0.8,0.22 0.64,0.2 Q 0.8,0.18 0.82,0.0 Z");
            },
        };
    }
}
