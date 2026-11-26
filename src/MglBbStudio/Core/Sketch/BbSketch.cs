using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MglBb.Core.Sketch
{
    /// <summary>Зургийн пиксел (ARGB) — Revit-гүй, тест эмхэтгэнэ.</summary>
    public sealed class BbRaster
    {
        public readonly int W, H;
        public readonly int[] Px;
        public BbRaster(int w, int h, int[] px) { W = w; H = h; Px = px; }

        public static void Hsv(int c, out double h, out double s, out double v)
        {
            double r = ((c >> 16) & 255) / 255.0, g = ((c >> 8) & 255) / 255.0, b = (c & 255) / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            v = max; s = max <= 0 ? 0 : d / max;
            if (d <= 1e-9) { h = 0; return; }
            if (max == r) h = 60 * (((g - b) / d) % 6); else if (max == g) h = 60 * ((b - r) / d + 2); else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }

        /// <summary>Тод өнгө (үзгийн өнгө): саарал, цагаан, хар биш.</summary>
        public static bool Saturated(int c) { Hsv(c, out _, out double s, out double v); return s > 0.38 && v > 0.28; }
    }

    /// <summary>Үзгийн нэг өнгө (HSV) ба инженерийн бичсэн арматур.</summary>
    public sealed class BbPen
    {
        public double H, S, V;
        public int Pixels;
        public string Text = "";
        public int Argb
        {
            get
            {
                double c = V * S, x = c * (1 - Math.Abs(H / 60 % 2 - 1)), m = V - c, r = 0, g = 0, b = 0;
                if (H < 60) { r = c; g = x; } else if (H < 120) { r = x; g = c; } else if (H < 180) { g = c; b = x; } else if (H < 240) { g = x; b = c; } else if (H < 300) { r = x; b = c; } else { r = c; b = x; }
                return unchecked((int)0xFF000000) | ((int)Math.Round((r + m) * 255) << 16) | ((int)Math.Round((g + m) * 255) << 8) | (int)Math.Round((b + m) * 255);
            }
        }
        public bool Match(double h, double s, double v)
        {
            double dh = Math.Abs(h - H); if (dh > 180) dh = 360 - dh;
            // Ханалт (s) антиалиасаар их хэлбэлздэг (голд 0.94, захад 0.5) — өнгө (hue) ба тод байдлаар (v) л: бор (v0.56) ≠ улбар шар (v0.98).
            return s > 0.3 && v > 0.25 && dh <= 12 && Math.Abs(v - V) <= 0.3;
        }
        public override string ToString() { return "h" + H.ToString("0") + " s" + S.ToString("0.00") + " v" + V.ToString("0.00") + (Text.Length > 0 ? " «" + Text + "»" : ""); }
    }

    /// <summary>Босоо гар зураас (пиксел): X төв, Y0 &lt; Y1, зузаан.</summary>
    public struct BbStroke { public double X, Y0, Y1, Width, XStd; public int Pen; public double Length { get { return Y1 - Y0; } } }

    /// <summary>
    /// Гараар зурсан даалгаврын хуудас (Revit-ийн өргөлт / план дээр өнгөт үзгээр): үзгийн өнгө, босоо зураас.  Revit-ийн өнгөт дүүргэлт (баганын
    /// огтлолоор будсан), тэнхлэг, хүрээ үзэг биш — (1) өргөн (тухайн өнгийн үзгийн зузаанаас 1.5 дахин их), (2) нимгэн (1 px шугам), (3) хажуудаа өөр
    /// тод өнгөтэй (дүүргэлтийн зах) бол хасна.  Хэмжсэн: GATEWAY B «Багана арматурын даалгавар.pdf» 200 dpi — үзэг 3–4 px, дүүргэлт 6–9 px.
    /// </summary>
    public static class BbSketch
    {
        /// <summary>Туршилтын тайлбар (null бол юу ч бичихгүй).</summary>
        public static Action<string> Debug;
        /// <summary>Мөр бүрийн тод пикселийн хэвтээ гүйлтийн урт (тухайн пиксел аль гүйлтэд) — 0 = тод биш.</summary>
        static int[] RunWidths(BbRaster r, bool[] sat)
        {
            var w = new int[sat.Length];
            for (int y = 0; y < r.H; y++)
            {
                int x = 0, row = y * r.W;
                while (x < r.W)
                {
                    if (!sat[row + x]) { x++; continue; }
                    int a = x; while (x < r.W && sat[row + x]) x++;
                    for (int k = a; k < x; k++) w[row + k] = x - a;
                }
            }
            return w;
        }

        static bool[] SatMask(BbRaster r, out double[] hh, out double[] ss, out double[] vv)
        {
            int n = r.Px.Length;
            var m = new bool[n]; hh = new double[n]; ss = new double[n]; vv = new double[n];
            for (int i = 0; i < n; i++)
            {
                BbRaster.Hsv(r.Px[i], out hh[i], out ss[i], out vv[i]);
                m[i] = ss[i] > 0.38 && vv[i] > 0.28;
            }
            return m;
        }

        /// <summary>
        /// Хуудсан дахь үзгийн өнгөнүүд: цагаан дэвсгэр дээрх нимгэн (2–6 px) тод гүйлт — Revit-ийн өргөн дүүргэлт орохгүй.  Өнгөөр (hue ±10, s, v)
        /// бүлэглэж, пиксел их нь эхэнд.  Домгийн бичвэр ба зураас нэг үзгээр тул хоёулаа энд орно.
        /// </summary>
        public static List<BbPen> Pens(BbRaster r, int minPixels = 400)
        {
            bool[] sat = SatMask(r, out double[] hh, out double[] ss, out double[] vv);
            int[] rw = RunWidths(r, sat);
            var pens = new List<BbPen>();
            var acc = new List<double[]>();   // h, s, v, n
            for (int i = 0; i < sat.Length; i += 2)
            {
                if (!sat[i] || rw[i] < 2 || rw[i] > 6) continue;
                // Гүйлтийн хоёр талд тод биш (цагаан / саарал) — дүүргэлтийн хажуу биш.
                int x = i % r.W, y = i / r.W, row = y * r.W;
                int a = x; while (a > 0 && sat[row + a - 1]) a--;
                int b = x; while (b < r.W - 1 && sat[row + b + 1]) b++;
                if (a >= 2 && sat[row + a - 2]) continue;
                if (b <= r.W - 3 && sat[row + b + 2]) continue;
                double h = hh[i], s = ss[i], v = vv[i];
                int best = -1;
                for (int k = 0; k < acc.Count; k++)
                {
                    double dh = Math.Abs(acc[k][0] - h); if (dh > 180) dh = 360 - dh;
                    if (dh <= 10 && Math.Abs(acc[k][1] - s) <= 0.22 && Math.Abs(acc[k][2] - v) <= 0.22) { best = k; break; }
                }
                if (best < 0) acc.Add(new[] { h, s, v, 1 });
                else
                {
                    double[] c = acc[best]; c[3]++;
                    double dh = h - c[0]; if (dh > 180) dh -= 360; if (dh < -180) dh += 360;
                    c[0] = (c[0] + dh / c[3] + 360) % 360; c[1] += (s - c[1]) / c[3]; c[2] += (v - c[2]) / c[3];
                }
            }
            foreach (double[] c in acc.OrderByDescending(q => q[3]))
            {
                if (c[3] * 2 < minPixels) continue;
                // Ойрын өнгийг (антиалиас) томд нь нэгтгэнэ.
                // Нэг үзгийн антиалиас зах цайвар (s бага) — өнгө (hue) ба тод байдлаар (v) л ялгана: бор (h25 v0.56) ≠ улбар шар (h40 v0.98).
                BbPen host = pens.FirstOrDefault(p => { double dh = Math.Abs(p.H - c[0]); if (dh > 180) dh = 360 - dh; return dh <= 14 && Math.Abs(p.V - c[2]) <= 0.25; });
                if (host != null) { host.Pixels += (int)c[3] * 2; continue; }
                pens.Add(new BbPen { H = c[0], S = c[1], V = c[2], Pixels = (int)c[3] * 2 });
            }
            return pens;
        }

        /// <summary>Нэг пикселийн өнгөөр үзэг (хэрэглэгч домгийн өнгөн дээр дарсан) — 5×5 орчмын тод пикселийн дундаж.</summary>
        public static BbPen PenAt(BbRaster r, int x, int y)
        {
            var hs = new List<double>(); var sv = new List<double[]>();
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int px = x + dx, py = y + dy;
                    if (px < 0 || py < 0 || px >= r.W || py >= r.H) continue;
                    BbRaster.Hsv(r.Px[py * r.W + px], out double h, out double s, out double v);
                    if (s > 0.38 && v > 0.28) { hs.Add(h); sv.Add(new[] { s, v }); }
                }
            if (hs.Count == 0) return null;
            // Давамгайлах өнгө (6°-ийн бүлэг, ханалтаар жигнэсэн) — дундаж биш: хоёр өнгө шүргэлцсэн газар (ногоон + цэнхэр) дундаж нь өөр өнгө (хөх ногоон,
            // GATEWAY B BY2 20Ø25 h141) болж ямар ч зураастай таардаггүй байсан (хэрэглэгч 2026-11-26).
            var bins = new double[60];
            for (int i = 0; i < hs.Count; i++) bins[(int)(hs[i] / 6) % 60] += sv[i][0];
            int bi = 0; double bw = -1;
            for (int b = 0; b < 60; b++) { double w = bins[b] + 0.5 * (bins[(b + 59) % 60] + bins[(b + 1) % 60]); if (w > bw) { bw = w; bi = b; } }
            double c0 = bi * 6 + 3;
            var keep = Enumerable.Range(0, hs.Count).Where(i => { double d = Math.Abs(hs[i] - c0); if (d > 180) d = 360 - d; return d <= 10; }).ToList();
            double ang = Math.Atan2(keep.Average(i => Math.Sin(hs[i] * Math.PI / 180)), keep.Average(i => Math.Cos(hs[i] * Math.PI / 180))) * 180 / Math.PI;
            // Голын (хамгийн ханасан) пикселүүдийн тод байдал — антиалиас захын цайвар биш.
            var core = keep.OrderByDescending(i => sv[i][0]).Take(Math.Max(1, keep.Count / 2)).ToList();
            return new BbPen { H = (ang + 360) % 360, S = core.Average(i => sv[i][0]), V = core.Average(i => sv[i][1]), Pixels = keep.Count };
        }

        /// <summary>
        /// Үзэг бүрийн босоо зураас (<paramref name="minLen"/> px-ээс урт).  <paramref name="area"/> = зөвхөн энэ тэгш өнцөгтөд (x0, y0, x1, y1; null = бүх
        /// хуудас) — домог, гарчгийг хасахад.
        /// </summary>
        public static List<BbStroke> VerticalStrokes(BbRaster r, IList<BbPen> pens, double minLen, int[] area = null, int maxGap = 16)
        {
            bool[] sat = SatMask(r, out double[] hh, out double[] ss, out double[] vv);
            int[] rw = RunWidths(r, sat);
            int x0 = area != null ? Math.Max(0, area[0]) : 0, y0 = area != null ? Math.Max(0, area[1]) : 0;
            int x1 = area != null ? Math.Min(r.W - 1, area[2]) : r.W - 1, y1 = area != null ? Math.Min(r.H - 1, area[3]) : r.H - 1;
            var all = new List<BbStroke>();
            for (int pi = 0; pi < pens.Count; pi++)
            {
                BbPen pen = pens[pi];
                // 1) Энэ өнгийн нимгэн гүйлт (≤ 9 px), хажуу нь өөр тод өнгө биш — гүйлтийн төв x-ийг мөр бүрт.
                var centers = new Dictionary<int, List<double[]>>();   // y → (x, width)
                for (int y = y0; y <= y1; y++)
                {
                    int row = y * r.W, x = x0;
                    while (x <= x1)
                    {
                        int i = row + x;
                        if (!(sat[i] && pen.Match(hh[i], ss[i], vv[i]))) { x++; continue; }
                        int a = x; while (x <= x1 && sat[row + x] && pen.Match(hh[row + x], ss[row + x], vv[row + x])) x++;
                        int b = x - 1, w = b - a + 1;
                        if (w > 9) continue;
                        // Дүүргэлтийн зах: тод гүйлт (өөр өнгөөр) үргэлжилж өргөн болсон.  Тэнхлэгийн 2 px шугамд шүргэсэн үзэг (GATEWAY B Bx2) үлдэнэ.
                        //    Зөвхөн хөрш нь ойролцоо өнгө (hue ±25°) бол — улбар шар дүүргэлтийн бор зах; ягаан үзэг улаан тэнхлэг, чидун дүүргэлтэд наалдсан нь үлдэнэ.
                        if (rw[row + a] > w + 3)
                        {
                            // Үзгийн антиалиас (hue ±40°) 2 px-ийг алгасаад цаад тод пиксел: ижил өнгөний бүл (±25°) бол дүүргэлтийн зах.
                            bool edge = false;
                            foreach (int dir in new[] { -1, 1 })
                            {
                                int j = dir < 0 ? row + a - 1 : row + b + 1, k2 = 0;
                                Func<int, double> dhOf = q => { double d0 = Math.Abs(hh[q] - pen.H); return d0 > 180 ? 360 - d0 : d0; };
                                while (k2 < 2 && j >= row && j < row + r.W && sat[j] && dhOf(j) <= 40) { j += dir; k2++; }
                                if (j < row || j >= row + r.W || !sat[j]) continue;
                                if (dhOf(j) <= 25) edge = true;
                            }
                            if (edge) continue;
                        }
                        if (!centers.TryGetValue(y, out List<double[]> l)) centers[y] = l = new List<double[]>();
                        l.Add(new double[] { (a + b) / 2.0, w });
                    }
                }
                // 2) Босоо гинж: дараалсан мөрөнд x ±3 px, <c>MaxGap</c> px хүртэлх завсар (дам нуруу / хучилтын хар шугам ≈ 10 px @200 dpi, тоо).
                var open = new List<List<double[]>>();   // (x, y, w)
                var done = new List<List<double[]>>();
                for (int y = y0; y <= y1; y++)
                {
                    var here = centers.TryGetValue(y, out List<double[]> l) ? l : null;
                    var used = new bool[here?.Count ?? 0];
                    foreach (var ch in open.ToList())
                    {
                        double[] last = ch[ch.Count - 1];
                        int k = -1; double bd = 3.5;
                        if (here != null) for (int j = 0; j < here.Count; j++) if (!used[j] && Math.Abs(here[j][0] - last[0]) < bd) { bd = Math.Abs(here[j][0] - last[0]); k = j; }
                        if (k >= 0) { used[k] = true; ch.Add(new[] { here[k][0], y, here[k][1] }); }
                        else if (y - last[1] > maxGap) { open.Remove(ch); done.Add(ch); }
                    }
                    if (here != null) for (int j = 0; j < here.Count; j++) if (!used[j]) open.Add(new List<double[]> { new[] { here[j][0], y, here[j][1] } });
                }
                done.AddRange(open);
                var strokes = done.Where(ch => ch[ch.Count - 1][1] - ch[0][1] >= minLen)
                    .Select(ch => { double mx = ch.Average(q => q[0]); return new BbStroke { X = mx, Y0 = ch[0][1], Y1 = ch[ch.Count - 1][1], Width = Median(ch.Select(q => q[2])), Pen = pi, XStd = Math.Sqrt(ch.Average(q => (q[0] - mx) * (q[0] - mx))) }; })
                    .ToList();
                Debug?.Invoke("pen " + pen + " chains " + strokes.Count + ": " + string.Join(" ", strokes.Select(s => "x" + Math.Round(s.X) + ":" + s.Y0 + "-" + s.Y1 + "w" + s.Width + "sd" + s.XStd.ToString("0.00"))));
                strokes = DropDashed(strokes);
                // Машины зурсан нимгэн шугам (тэнхлэг, хүрээ — яг шулуун, x-ийн хазайлт ≤ 0.15 px); гар зураас дайвалздаг.
                strokes = strokes.Where(s => !(s.Width <= 2.5 && s.XStd <= 0.15)).ToList();
                Debug?.Invoke("  after dashed " + strokes.Count);
                strokes = DropFrame(strokes, y1 - y0);
                Debug?.Invoke("  after frame " + strokes.Count);
                if (strokes.Count == 0) continue;
                // 3) Тухайн өнгийн үзгийн зузаан = уртаар жигнэсэн их давтамжтай (≤ 6 px); түүнээс нимгэн (хүрээ, 1 px шугам) ба өргөн (дүүргэлт) хасна.
                //    Үзэг антиалиасаар 2–4 px хэлбэлздэг (GATEWAY B улаан үзэг) тул дээд тал нь өргөн.
                var byW = strokes.Where(s => s.Width >= 1.5 && s.Width <= 5.5).GroupBy(s => Math.Round(s.Width)).Select(g => new { w = g.Key, len = g.Sum(s => s.Length) }).OrderByDescending(g => g.len).FirstOrDefault();
                if (byW == null) continue;
                // Үзэг антиалиасаар 1 px болж нимгэрч болно (ягаан, бор GATEWAY B BY2) — гэхдээ 1 px хэрчим нь дүүргэлтийн зах ч байдаг (богино, ≈ 1 давхар),
                // тиймээс 1 px-ийг зөвхөн урт (≥ 2 × хамгийн бага урт) бол.
                strokes = strokes.Where(s => s.Width >= 1.5 || s.Length >= 2 * minLen).ToList();
                double pw = byW.w, lo = Math.Max(1, pw - 2), hi = Math.Min(5, Math.Max(pw + 2, 1.5 * pw));   // үзэг ≤ 5 px, Revit-ийн дүүргэлт ≥ 6 px (GATEWAY B BY2 ягаан)
                all.AddRange(strokes.Where(s => s.Width >= lo - 1e-9 && s.Width <= hi + 1e-9));
            }
            return all;
        }

        /// <summary>Нэг өнгийн гар тэмдгийн бүлэг (суурийн план — баганыг тойруулсан дугуй): хүрээ (px), пиксел, үзэг.</summary>
        public struct BbMark { public double X0, Y0, X1, Y1; public int Pixels, Pen; public double Cx { get { return (X0 + X1) / 2; } } public double Cy { get { return (Y0 + Y1) / 2; } } }

        /// <summary>
        /// Суурийн план: үзэг бүрийн нимгэн (≤ 9 px, дүүргэлтийн зах биш) пикселийг 3 px тэлж нэгтгэсэн холбоот бүлгүүд — баганыг тойруулсан дугуй, домгийн
        /// үсэг гэх мэт.  Хэмжээгээр шүүх нь дуудагчийнх (дэлхийн масштабаар).
        /// </summary>
        public static List<BbMark> Marks(BbRaster r, IList<BbPen> pens, int[] area = null, int minPixels = 30)
        {
            bool[] sat = SatMask(r, out double[] hh, out double[] ss, out double[] vv);
            int[] rw = RunWidths(r, sat);
            // Босоо гүйлтийн урт — дугуйн хэвтээ нум (хэвтээ гүйлт урт) нимгэн хэвээр (GATEWAY B: том баганын дугуй хоёр нум болж хуваагдаж байсан).
            var rv = new int[sat.Length];
            for (int x = 0; x < r.W; x++)
            {
                int y = 0;
                while (y < r.H)
                {
                    if (!sat[y * r.W + x]) { y++; continue; }
                    int a = y; while (y < r.H && sat[y * r.W + x]) y++;
                    for (int k = a; k < y; k++) rv[k * r.W + x] = y - a;
                }
            }
            int x0 = area != null ? Math.Max(0, area[0]) : 0, y0 = area != null ? Math.Max(0, area[1]) : 0;
            int x1 = area != null ? Math.Min(r.W - 1, area[2]) : r.W - 1, y1 = area != null ? Math.Min(r.H - 1, area[3]) : r.H - 1;
            var res = new List<BbMark>();
            for (int pi = 0; pi < pens.Count; pi++)
            {
                BbPen pen = pens[pi];
                var m = new bool[r.Px.Length];
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int i = y * r.W + x;
                        if (sat[i] && (rw[i] <= 9 || rv[i] <= 9) && pen.Match(hh[i], ss[i], vv[i])) m[i] = true;
                    }
                // 3 px тэлэлт (гар дугуйн тасархай) — хэвтээ, дараа нь босоо.
                const int d = 3;
                var mh = new bool[m.Length];
                for (int y = y0; y <= y1; y++) { int run = -1; for (int x = x0; x <= x1; x++) { if (m[y * r.W + x]) run = x; if (run >= 0 && x - run <= d) mh[y * r.W + x] = true; } run = -1; for (int x = x1; x >= x0; x--) { if (m[y * r.W + x]) run = x; if (run >= 0 && run - x <= d) mh[y * r.W + x] = true; } }
                var md = new bool[m.Length];
                for (int x = x0; x <= x1; x++) { int run = -1; for (int y = y0; y <= y1; y++) { if (mh[y * r.W + x]) run = y; if (run >= 0 && y - run <= d) md[y * r.W + x] = true; } run = -1; for (int y = y1; y >= y0; y--) { if (mh[y * r.W + x]) run = y; if (run >= 0 && run - y <= d) md[y * r.W + x] = true; } }
                var seen = new bool[m.Length];
                var st = new Stack<int>();
                for (int s0 = 0; s0 < m.Length; s0++)
                {
                    if (!md[s0] || seen[s0]) continue;
                    var mk = new BbMark { X0 = double.MaxValue, Y0 = double.MaxValue, X1 = double.MinValue, Y1 = double.MinValue, Pen = pi };
                    seen[s0] = true; st.Push(s0);
                    while (st.Count > 0)
                    {
                        int i = st.Pop(), x = i % r.W, y = i / r.W;
                        if (m[i]) { mk.Pixels++; mk.X0 = Math.Min(mk.X0, x); mk.X1 = Math.Max(mk.X1, x); mk.Y0 = Math.Min(mk.Y0, y); mk.Y1 = Math.Max(mk.Y1, y); }
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = x + dx, ny = y + dy;
                                if (nx < x0 || ny < y0 || nx > x1 || ny > y1) continue;
                                int j = ny * r.W + nx;
                                if (md[j] && !seen[j]) { seen[j] = true; st.Push(j); }
                            }
                    }
                    if (mk.Pixels >= minPixels) res.Add(mk);
                }
            }
            return res;
        }

        /// <summary>
        /// Revit-ийн тэнхлэг (улаан цэг-зураас): нэг x дээр (±2 px) ≥ 4 ижил урттай (±30%), тогтмол завсартай хэрчим — хасна.  Гар зураас тоо, хар
        /// шугамаар тасарсан ч хэсгүүд нь ийм тогтмол биш.
        /// </summary>
        public static List<BbStroke> DropDashed(List<BbStroke> strokes)
        {
            var drop = new HashSet<int>();
            var idx = Enumerable.Range(0, strokes.Count).OrderBy(i => strokes[i].X).ToList();
            for (int a = 0; a < idx.Count; a++)
            {
                var col = idx.Where(i => Math.Abs(strokes[i].X - strokes[idx[a]].X) <= 2).OrderBy(i => strokes[i].Y0).ToList();
                // Яг шулуун, нимгэн, ижил урттай ≥ 3 хэрчим = тэнхлэг (нэг тасархай нь үзэгт далдлагдсан ч).
                var straight = col.Where(i => strokes[i].XStd < 0.45 && strokes[i].Width <= 2.5).ToList();
                if (straight.Count >= 3)
                {
                    double m0 = straight.Average(i => strokes[i].Length);
                    var eq = straight.Where(i => Math.Abs(strokes[i].Length - m0) <= 0.3 * m0).ToList();
                    if (eq.Count >= 3) { foreach (int i in eq) drop.Add(i); continue; }
                }
                // Үзэг давхар бүрийн дам нурууг дайрахдаа тогтмол завсартай хэсгүүдэд хуваагддаг — тиймээс зөвхөн нимгэн, шулуун хэрчмийг.
                col = straight;
                if (col.Count < 4) continue;
                double mean = col.Average(i => strokes[i].Length);
                var similar = col.Where(i => Math.Abs(strokes[i].Length - mean) <= 0.3 * mean).ToList();
                if (similar.Count < 4) continue;
                var gaps = new List<double>();
                for (int k = 1; k < similar.Count; k++) gaps.Add(strokes[similar[k]].Y0 - strokes[similar[k - 1]].Y1);
                double gm = gaps.Average();
                if (gaps.Count(g => Math.Abs(g - gm) <= Math.Max(4, 0.35 * gm)) >= 0.7 * gaps.Count) foreach (int i in similar) drop.Add(i);
            }
            return strokes.Where((s, i) => !drop.Contains(i)).ToList();
        }

        /// <summary>
        /// Харагдацын хүрээ (crop box): нэг x дээрх (±1.5 px) хэрчмүүд нийлээд мужийн өндрийн 60%-аас их, бүгд яг шулуун (x-ийн хазайлт &lt; 0.45 px) — хасна.
        /// Гар зураас бага зэрэг дайвалздаг.
        /// </summary>
        public static List<BbStroke> DropFrame(List<BbStroke> strokes, double areaH)
        {
            var drop = new HashSet<int>();
            for (int a = 0; a < strokes.Count; a++)
            {
                var col = Enumerable.Range(0, strokes.Count).Where(i => Math.Abs(strokes[i].X - strokes[a].X) <= 1.5).ToList();
                if (col.Sum(i => strokes[i].Length) >= 0.6 * areaH && col.All(i => strokes[i].XStd < 0.45)) foreach (int i in col) drop.Add(i);
            }
            return strokes.Where((s, i) => !drop.Contains(i)).ToList();
        }

        static double Median(IEnumerable<double> v) { var l = v.OrderBy(q => q).ToList(); return l.Count == 0 ? 0 : l[l.Count / 2]; }

        /// <summary>Хоёр (пиксел, дэлхий) хосоор шугаман хувиргалт: дэлхий = a·px + b.</summary>
        public static double[] Linear(double p1, double w1, double p2, double w2)
        {
            if (Math.Abs(p2 - p1) < 1e-6) throw new ArgumentException("Тулгах хоёр цэг давхцаж байна");
            double a = (w2 - w1) / (p2 - p1);
            return new[] { a, w1 - a * p1 };
        }

        static readonly Regex Term = new Regex(@"(\d{1,3})\s*[øØфФ⌀dд]\s*(\d{1,2})", RegexOptions.IgnoreCase);

        /// <summary>«16Ø25», «16Ø25 + 16Ø12», «16ф25+16d12 нэмэлт» → «16Ø25+16Ø12»; ширхэг 1…120, Ø 6…40-өөс гадуур бол хоосон.</summary>
        public static string ParseBars(string text)
        {
            var parts = new List<string>();
            foreach (Match m in Term.Matches(text ?? ""))
            {
                int n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), d = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                if (n < 1 || n > 120 || d < 6 || d > 40) return "";
                parts.Add(n + "Ø" + d);
            }
            return string.Join("+", parts);
        }
    }

    /// <summary>Нэг баганын элемент (дэлхийн мм): тэнхлэгийн дагуух байрлал u, Z муж.</summary>
    public sealed class BbSketchTarget { public long Id; public double U, Z0, Z1; public string Bars = "", Note = "", Grid = ""; public int Votes; }

    /// <summary>Зураас → багана: u-д хамгийн ойр (≤ <c>uTol</c>), Z мужийн тэн хагасаас их давхцал; олон бол урт давхцалтай нь, зөрвөл тэмдэглэнэ.</summary>
    public static class BbSketchAssign
    {
        public sealed class Line { public double U, Z0, Z1; public string Bars = ""; }

        /// <summary>Гараар зурсан зураасны үзүүр түвшний шугамд яг хүрдэггүй: хамгийн ойр түвшинд (тэр давхрын өндрийн 40%-иас ойр бол) татна.</summary>
        public static double SnapLevel(double z, IList<double> levels)
        {
            if (levels == null || levels.Count < 2) return z;
            var l = levels.OrderBy(q => q).ToList();
            int k = 0; double bd = double.MaxValue;
            for (int i = 0; i < l.Count; i++) if (Math.Abs(l[i] - z) < bd) { bd = Math.Abs(l[i] - z); k = i; }
            double gap = z >= l[k] ? (k + 1 < l.Count ? l[k + 1] - l[k] : l[k] - l[k - 1]) : (k > 0 ? l[k] - l[k - 1] : l[1] - l[0]);
            return bd <= 0.4 * gap ? l[k] : z;
        }

        public static void Assign(IList<BbSketchTarget> targets, IEnumerable<Line> lines, double uTol)
        {
            var best = new Dictionary<BbSketchTarget, Tuple<double, Line>>();
            foreach (Line l in lines)
            {
                if (string.IsNullOrEmpty(l.Bars)) continue;
                // Энэ зураасны багана: u-д хамгийн ойр байрлал (ижил u-тай олон давхрын элемент).
                var near = targets.Where(t => Math.Abs(t.U - l.U) <= uTol).ToList();
                if (near.Count == 0) continue;
                double u0 = near.Min(t => Math.Abs(t.U - l.U));
                foreach (BbSketchTarget t in near.Where(t => Math.Abs(t.U - l.U) <= u0 + 300))
                {
                    double ov = Math.Min(t.Z1, Math.Max(l.Z0, l.Z1)) - Math.Max(t.Z0, Math.Min(l.Z0, l.Z1));
                    if (ov < 0.5 * (t.Z1 - t.Z0)) continue;
                    // Давхцвал: доод үзүүр нь (бичвэр нь) энэ давхарт хамгийн ойр — дээр эхэлсэн шугам доорх шугамыг дарна (инженер шинэ арматурыг шугамын
                    // доод үзүүрт бичээд дээш татдаг, хуучин шугам заримдаа дээш үргэлжилдэг — GATEWAY B BY2).
                    // Ижил түвшинд эхэлсэн бол богино (дээд үзүүр нь доор) нь давуу — урт шугам дээш үргэлжилж, богино нь тэр мужийн арматур (GATEWAY B BY2 Bx2).
                    double start = Math.Min(l.Z0, l.Z1), end = Math.Max(l.Z0, l.Z1);
                    if (best.TryGetValue(t, out var b))
                    {
                        double bs = Math.Min(b.Item2.Z0, b.Item2.Z1), be = Math.Max(b.Item2.Z0, b.Item2.Z1);
                        bool wins = start > bs + 1 || (Math.Abs(start - bs) <= 1 && end < be - 1);
                        if (b.Item2.Bars != l.Bars) t.Note = "давхцал: " + b.Item2.Bars + " / " + l.Bars;
                        if (!wins) continue;
                    }
                    best[t] = Tuple.Create(start, l);
                }
            }
            foreach (var kv in best) { kv.Key.Bars = kv.Value.Item2.Bars; kv.Key.Votes++; }
        }
    }
}
