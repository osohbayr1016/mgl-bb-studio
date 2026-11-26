using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.Core.Sketch;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Гараар зурсан / хэвлэсэн даалгаврын хуудсыг (PDF, PNG, JPG) зураг болгож уншина.  PDF-ийг Revit өөрөө зураг болгоно (ImageType, түр гүйлгээ —
    /// буцаана), тиймээс гадны PDF сан хэрэггүй.  Тэнхлэгийн өргөлт: хоёр тэнхлэг, хоёр түвшингээр тааруулж, өнгө бүрийн босоо зураасыг тэр тэнхлэг
    /// дээрх баганын давхаруудад өгнө.
    /// </summary>
    internal static class BbSketchRevit
    {
        public const double Ft = 304.8;

        /// <summary>PDF-ийн хуудасны тоо (/Type /Page); олдохгүй бол 0.</summary>
        public static int PdfPages(string path)
        {
            try
            {
                string s = Encoding.ASCII.GetString(File.ReadAllBytes(path));
                return Regex.Matches(s, @"/Type\s*/Page(?![s\w])").Count;
            }
            catch { return 0; }
        }

        /// <summary>Хуудсыг (1-ээс) зураг болгоно.  PDF бол Revit-ийн ImageType-аар (<paramref name="dpi"/>), бусад нь WPF-ээр.</summary>
        public static BbRaster Render(Document doc, string path, int page, int dpi, out BitmapSource image)
        {
            byte[] png = null;
            if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                using (var t = new Transaction(doc, "MGL ББ: даалгаврын хуудас унших (түр)"))
                {
                    t.Start();
                    try
                    {
                        var o = new ImageTypeOptions(path, false, ImageTypeSource.Import) { PageNumber = page, Resolution = dpi };
                        ImageType it = ImageType.Create(doc, o);
                        // GetImage → System.Drawing.Bitmap: тусгалаар (R25/R26-д System.Drawing.Common-ийг холбохгүй).
                        object bmp = typeof(ImageType).GetMethod("GetImage", Type.EmptyTypes).Invoke(it, null);
                        png = ToPng(bmp);
                        (bmp as IDisposable)?.Dispose();
                    }
                    finally { t.RollBack(); }
                }
            }
            else png = File.ReadAllBytes(path);
            image = Decode(png);
            return ToRaster(image);
        }

        /// <summary>System.Drawing.Bitmap → PNG (тусгалаар — энэ төсөл System.Drawing-ийг шууд холбохгүй).</summary>
        static byte[] ToPng(object bmp)
        {
            Type fmtT = bmp.GetType().Assembly.GetType("System.Drawing.Imaging.ImageFormat") ?? Type.GetType("System.Drawing.Imaging.ImageFormat, System.Drawing");
            object pngFmt = fmtT.GetProperty("Png").GetValue(null);
            using (var ms = new MemoryStream())
            {
                bmp.GetType().GetMethod("Save", new[] { typeof(Stream), fmtT }).Invoke(bmp, new[] { ms, pngFmt });
                return ms.ToArray();
            }
        }

        public static BitmapSource Decode(byte[] bytes)
        {
            using (var ms = new MemoryStream(bytes))
            {
                BitmapDecoder dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource f = new FormatConvertedBitmap(dec.Frames[0], PixelFormats.Bgra32, null, 0);
                f.Freeze();
                return f;
            }
        }

        public static BbRaster ToRaster(BitmapSource f)
        {
            int w = f.PixelWidth, h = f.PixelHeight;
            var px = new int[w * h];
            f.CopyPixels(px, w * 4, 0);
            // Тунгалаг дэвсгэр → цагаан.
            for (int i = 0; i < px.Length; i++) if (((px[i] >> 24) & 255) < 128) px[i] = unchecked((int)0xFFFFFFFF);
            return new BbRaster(w, h, px);
        }

        public static void SavePng(BitmapSource f, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(f));
            using (var fs = File.Create(path)) enc.Save(fs);
        }

        public sealed class GridLine { public string Name; public XYZ P, D; }

        public static List<GridLine> Grids(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line)
                .Select(g => { var l = (Line)g.Curve; return new GridLine { Name = g.Name, P = new XYZ(l.Origin.X, l.Origin.Y, 0), D = new XYZ(l.Direction.X, l.Direction.Y, 0).Normalize() }; })
                .GroupBy(g => g.Name).Select(g => g.First()).ToList();
        }

        public static List<Level> Levels(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
        }

        /// <summary>Тэнхлэгийн шугамын дагуух байрлал (мм): <paramref name="other"/> тэнхлэгтэй огтлолцох цэгийн <paramref name="axis"/>-ийн чиглэл дэх проекц.</summary>
        public static double Along(GridLine axis, GridLine other)
        {
            XYZ p = axis.P, d = axis.D, q = other.P, e = other.D;
            double den = d.X * e.Y - d.Y * e.X;
            if (Math.Abs(den) < 1e-6) throw new ArgumentException("«" + axis.Name + "» ба «" + other.Name + "» зэрэгцээ");
            double t = ((q.X - p.X) * e.Y - (q.Y - p.Y) * e.X) / den;
            return t * Ft;
        }

        /// <summary>Тэнхлэг дээрх (төв нь ≤ <paramref name="offMm"/>) бетон баганын элементүүд: u = тэнхлэгийн дагуу (мм), Z = bbox (мм).</summary>
        public static List<BbSketchTarget> Targets(Document doc, GridLine axis, double offMm = 800)
        {
            var res = new List<BbSketchTarget>();
            var n = new XYZ(-axis.D.Y, axis.D.X, 0);
            foreach (FamilyInstance c in BbColumnRebarGen.AllColumns(doc))
            {
                BoundingBoxXYZ bb = c.get_BoundingBox(null);
                if (bb == null) continue;
                var m = new XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, 0);
                XYZ v = m - axis.P;
                if (Math.Abs(v.DotProduct(n)) * Ft > offMm) continue;
                res.Add(new BbSketchTarget { Id = c.Id.Value, U = v.DotProduct(axis.D) * Ft, Z0 = bb.Min.Z * Ft, Z1 = bb.Max.Z * Ft });
            }
            return res;
        }

        public sealed class PageResult
        {
            public List<BbStroke> Strokes = new List<BbStroke>();
            public List<BbSketchTarget> Targets = new List<BbSketchTarget>();
            public List<BbSketchAssign.Line> Lines = new List<BbSketchAssign.Line>();
            public List<string> Notes = new List<string>();
            /// <summary>u = Mu[0]·x + Mu[1] (мм) — зураг дээр Revit-ийн баганын байрлалыг харуулахад (x = (u − Mu[1]) / Mu[0]).</summary>
            public double[] Mu;
            /// <summary>Тааруулга буруу байж болзошгүй (зураасууд баганаас хол) — хэрэглэгчид.</summary>
            public string CalWarning = "";
            /// <summary>Хэвтээ / босоо масштабын харьцаа (зөв тааруулгад ≈ 1).</summary>
            public double ScaleRatio = 1;
            /// <summary>Санал болгосон тэнхлэгийн хос (буруу тааруулгад) — цонхонд нэг товчоор хэрэглэнэ.</summary>
            public string SuggestG1 = "", SuggestG2 = "";
            /// <summary>Саналаар баганын хажууд буух зураасны хувь (0…1), масштабын зөрүү.</summary>
            public double SuggestScore, SuggestDev = 1;
            /// <summary>Зурагт ил тэнхлэгийн шугамаар олсон бүтэн хэвтээ тааруулга (нэр + пиксел) — дарсан цэг буруу үед.</summary>
            public string AutoG1 = "", AutoG2 = "";
            public double AutoX1, AutoX2;
        }

        /// <summary>Тааруулсан хуудасны зураасыг уншиж тэнхлэгийн баганын давхаруудад арматур өгнө.</summary>
        public static PageResult ReadElevation(Document doc, BbRaster r, BbSketchPage s)
        {
            var res = new PageResult();
            List<GridLine> grids = Grids(doc);
            GridLine ax = grids.FirstOrDefault(g => g.Name == s.Axis), g1 = grids.FirstOrDefault(g => g.Name == s.G1), g2 = grids.FirstOrDefault(g => g.Name == s.G2);
            Level l1 = Levels(doc).FirstOrDefault(l => l.Name == s.L1), l2 = Levels(doc).FirstOrDefault(l => l.Name == s.L2);
            if (ax == null || g1 == null || g2 == null || l1 == null || l2 == null) { res.Notes.Add("тэнхлэг / түвшин олдсонгүй"); return res; }
            double[] mu = BbSketch.Linear(s.X1, Along(ax, g1), s.X2, Along(ax, g2));
            double[] mz = BbSketch.Linear(s.Y1, l1.Elevation * Ft, s.Y2, l2.Elevation * Ft);
            var pens = s.Pens.Where(p => BbSketch.ParseBars(p.Text).Length > 0).ToList();
            if (pens.Count == 0) { res.Notes.Add("өнгөнд арматур бичээгүй"); return res; }
            // Хамгийн богино зураас ≈ давхрын өндрийн 0.6 (тоо, үсгийн босоо зураас ≈ 0.4 давхар).
            // Хамгийн богино зураас ≈ давхрын 0.75 (тоо, үсгийн босоо зураас ≈ 0.4–0.6 давхар).
            double storeyPx = 3000 / Math.Abs(mz[0]);
            res.Strokes = BbSketch.VerticalStrokes(r, pens, Math.Max(20, 0.75 * storeyPx), s.Area, (int)Math.Max(12, 0.3 * storeyPx));
            res.Targets = Targets(doc, ax);
            // Багана бүрийн нэр = хуудасны тэнхлэг / огтлолцох ойрын тэнхлэг («BY1/X3'») — хэрэглэгч аль баганыг арматурчлахаа сонгоно.
            var cross = grids.Where(g => Math.Abs(g.D.X * ax.D.Y - g.D.Y * ax.D.X) > 0.5).Select(g => new { g.Name, U = Along(ax, g) }).ToList();
            foreach (BbSketchTarget t in res.Targets)
            {
                var near = cross.OrderBy(c => Math.Abs(c.U - t.U)).FirstOrDefault();
                t.Grid = ax.Name + "/" + (near != null && Math.Abs(near.U - t.U) <= 1500 ? near.Name : "u" + Math.Round(t.U / 1000.0, 1).ToString(CultureInfo.InvariantCulture));
            }
            List<double> lv = Levels(doc).Select(l => l.Elevation * Ft).ToList();
            foreach (BbStroke st in res.Strokes)
            {
                double za = mz[0] * st.Y1 + mz[1], zb = mz[0] * st.Y0 + mz[1];
                res.Lines.Add(new BbSketchAssign.Line { U = mu[0] * st.X + mu[1], Z0 = BbSketchAssign.SnapLevel(Math.Min(za, zb), lv), Z1 = BbSketchAssign.SnapLevel(Math.Max(za, zb), lv), Bars = BbSketch.ParseBars(pens[st.Pen].Text) });
            }
            BbSketchAssign.Assign(res.Targets, res.Lines, 2000);
            res.Mu = mu;
            // Тааруулгын шалгалт (хэрэглэгч 2026-11-26 GATEWAY B: зураг дээрх X2' дугуйд Revit-ийн «BX0»-ыг сонгосон — 5 м зөрж, зураас хөрш баганад / хоосон
            // унаж марк салсан): үзэг баганын хажууд (≤ ~1 м) зурагддаг, тиймээс зураасны ихэнх нь ойрын баганаас хол бол анхааруулна.
            // Өргөлтийн зураг хэвтээ, босоо ижил масштабтай: тэнхлэг хоорондын (мм/px) ≈ түвшин хоорондын.  Нэрийг буруу сонговол (GATEWAY B: зураг дээрх
            // X2' дугуйд Revit-ийн «BX0» — 5 м зөрүүтэй өөр тэнхлэг) энэ харьцаа 1-ээс холдоно.
            double ratio = Math.Abs(mu[0]) / Math.Max(1e-9, Math.Abs(mz[0]));
            res.ScaleRatio = ratio;
            if (Math.Abs(ratio - 1) > 0.05)
            {
                res.CalWarning = "Тааруулга буруу: тэнхлэг хоорондын масштаб түвшин хоорондынхоос " + Math.Round(Math.Abs(ratio - 1) * 100) + "% зөрж байна (өргөлтийн зураг хоёр тийшээ ижил масштабтай).  " +
                                 "«Тэнхлэг 1 / 2»-ын нэр зураг дээрх ДУГУЙН нэртэй яг ижил эсэхийг шалгана уу — саарал тасархай (Revit-ийн багана) зурсан баганатай давхцах ёстой.";
                // Санал: масштаб таарах (≤ 3%) тэнхлэгийн хосуудаас зураас баганын хажууд (≤ 1.5 м) хамгийн олон буух нь.
                var us = res.Targets.Select(t => t.U).Distinct().ToList();
                var crossU = grids.Where(g => Math.Abs(g.D.X * ax.D.Y - g.D.Y * ax.D.X) > 0.5).Select(g => new { g.Name, U = Along(ax, g) }).ToList();
                // Зөвхөн заасан хоёр тэнхлэгийн хоорондох (±3 м) зураас — домгийн үсэг, гарчиг тооцохгүй (хэрэглэгч хамгийн захын хоёр тэнхлэгийг заадаг).
                double xl = Math.Min(s.X1, s.X2), xr = Math.Max(s.X1, s.X2), pad = 3000 / Math.Abs(mz[0]);
                var xs = res.Strokes.Select(st => st.X).Where(x => x >= xl - pad && x <= xr + pad && (s.Area == null || (x >= s.Area[0] && x <= s.Area[2]))).ToList();
                // Үнэлгээ = зураг дээрх улаан тэнхлэгийн шугамууд (Revit-ийн тэнхлэг, өндрийн ≥ 45%-ийг хамарсан нимгэн улаан) тухайн хосоор тооцсон
                // тэнхлэгийн байрлалд (±5 px) хэд нь таарч байна.  Зураас-баганын ойролцоогоор үнэлэхэд GATEWAY B BY5 (баганууд дугуйтай тэнхлэгийн
                // хооронд) буруу хос (X4/Bx4) давуу гарч байсан.
                List<double> lines = GridLinesX(r, Math.Min(s.Y1, s.Y2), Math.Max(s.Y1, s.Y2));
                BbSketch.Debug?.Invoke("grid lines x: " + string.Join(", ", lines.Select(v => Math.Round(v))));
                Func<double[], int> score = m => crossU.Count(c => { double px = (c.U - m[1]) / m[0]; return px >= 0 && px < r.W && lines.Any(l => Math.Abs(l - px) <= 5); });
                int best = -1; double bestDev = 1; string bestTxt = null;
                foreach (var a in crossU)
                    foreach (var b in crossU)
                    {
                        if (a.Name == b.Name) continue;
                        double[] m2;
                        try { m2 = BbSketch.Linear(s.X1, a.U, s.X2, b.U); } catch { continue; }
                        double dev = Math.Abs(Math.Abs(m2[0]) / Math.Abs(mz[0]) - 1);
                        if (dev > 0.03) continue;
                        // Чиглэл хэрэглэгчийнхтэй ижил (зүүн / баруун дугуйг зөв дарсан, нэрийг л андуурсан) — толин тусгал хос багануудын тэгш хэмээс болж
                        // мөн таардаг ч баганууд солигдоно (GATEWAY B BY5: X6'/X2' урвуу санал болж байсан).
                        if (Math.Sign(m2[0]) != Math.Sign(mu[0])) continue;
                        int sc = score(m2);
                        BbSketch.Debug?.Invoke("cand " + a.Name + "/" + b.Name + " dev " + dev.ToString("0.000") + " score " + sc + "/" + xs.Count);
                        if (sc > best || (sc == best && dev < bestDev)) { best = sc; bestDev = dev; bestTxt = "Тэнхлэг 1 = «" + a.Name + "», Тэнхлэг 2 = «" + b.Name + "»"; res.SuggestG1 = a.Name; res.SuggestG2 = b.Name; }
                    }
                // Дарсан цэг тэнхлэг дээр биш бол (GATEWAY B BY4: x 504 хоосон газар) нэрийг солих нь хангалтгүй — зурагт ил тэнхлэгийн шугамууд ба
                // түвшний масштабаар (хэвтээ = босоо) хэвтээ тааруулгыг бүхэлд нь олно: шугам i ↔ тэнхлэг j бүрээр шилжилт, хамгийн олон таарсан нь.
                bool nameOk = false;
                if (bestTxt != null)
                {
                    int now0 = score(mu);
                    nameOk = best > now0 && (best >= 3 || (best >= 2 && bestDev <= 0.005));
                }
                if (!nameOk)
                {
                    // Чиглэл: хоёуланг нь (хэрэглэгч хоёр цэгийг урвуу дарж болно — BY4), ижил бол хэрэглэгчийнх.
                    int bestN = 0; double bestB = 0, sc0 = 0;
                    foreach (double sg in new[] { mu[0] < 0 ? -1.0 : 1.0, mu[0] < 0 ? 1.0 : -1.0 })
                    {
                        double sc = sg * Math.Abs(mz[0]);
                        foreach (double lx in lines)
                            foreach (var c in crossU)
                            {
                                double b0 = c.U - sc * lx;
                                int n = crossU.Count(q => { double px = (q.U - b0) / sc; return px >= 0 && px < r.W && lines.Any(l => Math.Abs(l - px) <= 5); });
                                if (n > bestN) { bestN = n; bestB = b0; sc0 = sc; }
                            }
                    }
                    if (bestN >= 3)
                    {
                        var hit = crossU.Select(q => new { q.Name, Px = (q.U - bestB) / sc0 }).Where(q => q.Px >= 0 && q.Px < r.W && lines.Any(l => Math.Abs(l - q.Px) <= 5))
                            .OrderBy(q => q.Px).ToList();
                        var lft = hit.First(); var rgt = hit.Last();
                        res.AutoG1 = lft.Name; res.AutoX1 = lines.OrderBy(l => Math.Abs(l - lft.Px)).First();
                        res.AutoG2 = rgt.Name; res.AutoX2 = lines.OrderBy(l => Math.Abs(l - rgt.Px)).First();
                        res.CalWarning += "  Зурагт ил " + bestN + " тэнхлэгийн шугамаар тааруулгыг өөрөө олов: «" + lft.Name + "» x " + Math.Round(res.AutoX1) + ", «" + rgt.Name + "» x " + Math.Round(res.AutoX2) + ".";
                        bestTxt = null;
                    }
                }
                if (bestTxt != null)
                {
                    int now = score(mu);
                    res.CalWarning += "  Санал: " + bestTxt + " (масштаб " + Math.Round(bestDev * 100, 1).ToString(CultureInfo.InvariantCulture) + "% зөрүүтэй, зургийн " + best + " тэнхлэгийн шугамтай таарна).";
                    // Итгэл: ≥ 3 тэнхлэгийн шугам таарч, одоогийнхоос ≥ 2-оор илүү — өөрөө засна.
                    // Тэнхлэгийн шугам баганын дүүргэлтэд далдлагдсан хуудсанд (BY3) 2 л харагдана — масштаб маш нарийн (≤ 0.5%) таарвал хангалттай.
                    res.SuggestScore = best > now && (best >= 3 || (best >= 2 && bestDev <= 0.005)) ? 1 : 0;
                    BbSketch.Debug?.Invoke("suggest best " + best + " now " + now);
                    res.SuggestDev = bestDev;
                }
            }
            return res;
        }

        /// <summary>Суурийн планы уншилт: гаргалгаа (суурь дээрх баганын элемент → «52Ø28»), харуулах тэмдэг.</summary>
        public sealed class PlanResult
        {
            public List<BbSketch.BbMark> Marks = new List<BbSketch.BbMark>();
            public Dictionary<long, string> Starters = new Dictionary<long, string>();
            public Dictionary<long, string> Where = new Dictionary<long, string>();
            /// <summary>Зураг дээр харуулах: (x, y, бичвэр, таарсан эсэх) — танигдсан дугуй ба Revit-ийн суурь дээрх багана.</summary>
            public List<Tuple<double, double, string, bool>> Shown = new List<Tuple<double, double, string, bool>>();
            public List<string> Notes = new List<string>();
            public string CalWarning = "";
            public int Columns;
            /// <summary>Эцсийн хувиргалт (засварын дараа): dA = Ka[0]·x + Ka[1], dB = Kb[0]·y + Kb[1].</summary>
            public double[] Ka, Kb;
        }

        /// <summary>Зургийг эргүүлж (x ↔ y) — хэвтээ шугамыг босоо мэт хайхад.</summary>
        static BbRaster Transpose(BbRaster r)
        {
            var px = new int[r.Px.Length];
            for (int y = 0; y < r.H; y++) for (int x = 0; x < r.W; x++) px[x * r.H + y] = r.Px[y * r.W + x];
            return new BbRaster(r.H, r.W, px);
        }

        /// <summary>
        /// Суурийн план (1-р хуудас «СУУРИЙН БАГАНЫН ГАРГАЛГАА», хэрэглэгч 2026-11-26): баганыг өнгөт үзгээр тойруулсан дугуй → тэр дугуйн төвд ойр
        /// (≤ 1.5 м) суурь дээрх баганын элемент (босоо мөрийн доод) → гаргалгааны арматур.  Тааруулга: зураг дээр босоо харагдах хоёр тэнхлэг (x) ба
        /// хэвтээ харагдах хоёр тэнхлэг (y) — план эргэсэн байж болно (GATEWAY B: BY тэнхлэгүүд зураг дээр босоо).
        /// </summary>
        public static PlanResult ReadPlan(Document doc, BbRaster r, BbSketchPage s)
        {
            var res = new PlanResult();
            List<GridLine> grids = Grids(doc);
            GridLine a1 = grids.FirstOrDefault(g => g.Name == s.G1), a2 = grids.FirstOrDefault(g => g.Name == s.G2);
            GridLine b1 = grids.FirstOrDefault(g => g.Name == s.L1), b2 = grids.FirstOrDefault(g => g.Name == s.L2);
            if (a1 == null || a2 == null || b1 == null || b2 == null) { res.Notes.Add("тэнхлэг олдсонгүй"); return res; }
            Func<GridLine, GridLine, bool> par = (p, q) => Math.Abs(p.D.X * q.D.Y - p.D.Y * q.D.X) < 0.1;
            if (!par(a1, a2) || !par(b1, b2) || par(a1, b1)) { res.Notes.Add("«Тэнхлэг 1, 2» нэг чиглэлийн (зураг дээр босоо), «Хэвтээ тэнхлэг 1, 2» нөгөө чиглэлийн байх ёстой"); return res; }
            var nA = new XYZ(-a1.D.Y, a1.D.X, 0); var nB = new XYZ(-b1.D.Y, b1.D.X, 0);
            Func<XYZ, GridLine, double> dist = (n, g) => n.DotProduct(g.P) * Ft;
            double[] ka = BbSketch.Linear(s.X1, dist(nA, a1), s.X2, dist(nA, a2));
            double[] kb = BbSketch.Linear(s.Y1, dist(nB, b1), s.Y2, dist(nB, b2));
            double ratio = Math.Abs(ka[0]) / Math.Max(1e-9, Math.Abs(kb[0]));
            // Зурагт ил улаан тэнхлэгийн шугамаар шалгаж засна (хэрэглэгч ойролцоох өөр шугам дээр дарж болно — GATEWAY B X2' 25 px, масштаб 3.3%).
            var famA = grids.Where(g => par(g, a1)).Select(g => new { g.Name, D = dist(nA, g) }).ToList();
            var famB = grids.Where(g => par(g, b1)).Select(g => new { g.Name, D = dist(nB, g) }).ToList();
            double yLo = Math.Min(s.Y1, s.Y2), yHi = Math.Max(s.Y1, s.Y2), xLo = Math.Min(s.X1, s.X2), xHi = Math.Max(s.X1, s.X2);
            List<double> linesX = RedVertical(r, yLo, yHi, 0.25), linesY = RedVertical(Transpose(r), xLo, xHi, 0.25);
            Func<double[], IEnumerable<double>, IEnumerable<double>, int> fit = (k, fam, lines) => fam.Count(d => { double px = (d - k[1]) / k[0]; return lines.Any(l => Math.Abs(l - px) <= 4); });
            Func<double[], List<double>, IEnumerable<double>, double, double[]> best1 = (k, lines, fam, scale) =>
            {
                double sc = Math.Sign(k[0]) * scale; int bn = fit(k, fam, lines); double[] bk = k;
                foreach (double lx in lines) foreach (double d in fam) { var c = new[] { sc, d - sc * lx }; int n = fit(c, fam, lines); if (n > bn) { bn = n; bk = c; } }
                return bk;
            };
            if (Math.Abs(ratio - 1) > 0.012)
            {
                // Нэг чиглэлийн масштабыг үнэн гэж нөгөөг нь шугамаар тааруулна — хоёр хувилбараас олон шугам таарсныг.
                double[] kbFix = best1(kb, linesY, famB.Select(q => q.D), Math.Abs(ka[0]));
                double[] kaFix = best1(ka, linesX, famA.Select(q => q.D), Math.Abs(kb[0]));
                int nB0 = fit(kb, famB.Select(q => q.D), linesY), nB1 = fit(kbFix, famB.Select(q => q.D), linesY);
                int nA0 = fit(ka, famA.Select(q => q.D), linesX), nA1 = fit(kaFix, famA.Select(q => q.D), linesX);
                if (nB1 - nB0 >= nA1 - nA0 && nB1 > nB0 && nB1 >= 3) { kb = kbFix; res.Notes.Add("Хэвтээ тэнхлэгийн тааруулгыг зурагт ил " + nB1 + " шугамаар засав"); }
                else if (nA1 > nA0 && nA1 >= 3) { ka = kaFix; res.Notes.Add("Босоо тэнхлэгийн тааруулгыг зурагт ил " + nA1 + " шугамаар засав"); }
                ratio = Math.Abs(ka[0]) / Math.Max(1e-9, Math.Abs(kb[0]));
            }
            res.Ka = ka; res.Kb = kb;
            if (Math.Abs(ratio - 1) > 0.03)
                res.CalWarning = "Тааруулга буруу: хоёр чиглэлийн масштаб " + Math.Round(Math.Abs(ratio - 1) * 100) + "% зөрж байна (план хоёр тийшээ ижил масштабтай) — тэнхлэгийн нэр зураг дээрх дугуйн нэртэй ижил, шугам дээр нь дарсан эсэхийг шалгана уу.";
            // Пиксел ↔ загвар (мм): nA·P = dA, nB·P = dB.
            double det = nA.X * nB.Y - nA.Y * nB.X;
            Func<double, double, double[]> toModel = (x, y) =>
            {
                double dA = ka[0] * x + ka[1], dB = kb[0] * y + kb[1];
                return new[] { (dA * nB.Y - dB * nA.Y) / det, (nA.X * dB - nB.X * dA) / det };
            };
            Func<double, double, double[]> toPx = (mx, my) => new[] { (nA.X * mx + nA.Y * my - ka[1]) / ka[0], (nB.X * mx + nB.Y * my - kb[1]) / kb[0] };
            // Суурь дээрх баганууд: доороо ойр (≤ 1.2 м планд) багана байхгүй элемент.
            var cols = BbColumnRebarGen.AllColumns(doc).Select(c => new { c, bb = c.get_BoundingBox(null) }).Where(q => q.bb != null).ToList();
            var bottoms = cols.Where(q => !cols.Any(o => o.c.Id != q.c.Id && o.bb.Max.Z <= q.bb.Min.Z + 0.5 / 0.3048 && o.bb.Max.Z > q.bb.Min.Z - 1.5 / 0.3048
                                                       && Math.Abs((o.bb.Min.X + o.bb.Max.X) / 2 - (q.bb.Min.X + q.bb.Max.X) / 2) < 1.2 / 0.3048 && Math.Abs((o.bb.Min.Y + o.bb.Max.Y) / 2 - (q.bb.Min.Y + q.bb.Max.Y) / 2) < 1.2 / 0.3048))
                .Select(q => new { q.c, X = (q.bb.Min.X + q.bb.Max.X) / 2 * Ft, Y = (q.bb.Min.Y + q.bb.Max.Y) / 2 * Ft, Z = q.bb.Min.Z }).ToList();
            // Дээд давхраас эхэлсэн (дамнуруун дээр тулсан) баганыг хасна — суурь дээрх нь хамгийн доод түвшнээс ≤ 5 м.
            BbSketch.Debug?.Invoke("bottoms: " + string.Join(" ", bottoms.Select(q => q.c.Id.Value + "@" + Math.Round(q.X) + "," + Math.Round(q.Y) + ",z" + Math.Round(q.Z * Ft))));
            if (bottoms.Count > 0) { var zs = bottoms.Select(q => q.Z).OrderBy(v => v).ToList(); double zMed = zs[zs.Count / 2]; bottoms = bottoms.Where(q => q.Z <= zMed + 6 / 0.3048).ToList(); }
            res.Columns = bottoms.Count;
            var pens = s.Pens.Where(p => BbSketch.ParseBars(p.Text).Length > 0).ToList();
            if (pens.Count == 0) { res.Notes.Add("өнгөнд арматур бичээгүй"); return res; }
            double mmPerPx = Math.Abs(ka[0]);
            var all = BbSketch.Marks(r, pens, s.Area);
            var best = new Dictionary<long, Tuple<int, string>>();
            foreach (var mk in all)
            {
                BbSketch.Debug?.Invoke("mark pen " + mk.Pen + " box " + mk.X0 + "," + mk.Y0 + "–" + mk.X1 + "," + mk.Y1 + " px " + mk.Pixels);
                double w = mk.X1 - mk.X0 + 1, h = mk.Y1 - mk.Y0 + 1, size = Math.Max(w, h) * mmPerPx;
                if (size < 400 || size > 5500) continue;   // үсэг, тоо (жижиг) ба том зураас биш — баганыг тойруулсан дугуй
                if (Math.Max(w, h) / Math.Min(w, h) > 2.5) continue;   // тэнхлэгийн цэг-зураасны хэсэг (урт нарийн) — дугуй биш
                double[] p = toModel(mk.Cx, mk.Cy);
                var near = bottoms.OrderBy(b => Math.Pow(b.X - p[0], 2) + Math.Pow(b.Y - p[1], 2)).FirstOrDefault();
                double nd = near == null ? double.MaxValue : Math.Sqrt(Math.Pow(near.X - p[0], 2) + Math.Pow(near.Y - p[1], 2));
                // Гар дугуй баганыг төвлөрүүлж биш, хажуу тийш нь («C» хэлбэр) зурагддаг — 2.5 м (багана хоорондын зай ≥ 6 м).
                if (nd > 2500)
                {
                    res.Shown.Add(Tuple.Create(mk.Cx, mk.Cy, "?", false));
                    if (nd < 4000) res.Notes.Add("дугуй (x " + Math.Round(mk.Cx) + ", y " + Math.Round(mk.Cy) + ") — суурь дээрх багана " + (near == null ? "алга" : Math.Round(nd / 1000, 1).ToString(CultureInfo.InvariantCulture) + " м зайтай"));
                    continue;
                }
                res.Marks.Add(mk);
                string bars = BbSketch.ParseBars(pens[mk.Pen].Text);
                long id = near.c.Id.Value;
                if (best.TryGetValue(id, out var was))
                {
                    if (was.Item2 != bars && Math.Min(was.Item1, mk.Pixels) >= 0.4 * Math.Max(was.Item1, mk.Pixels)) res.Notes.Add((res.Where.TryGetValue(id, out string wn) ? wn : "#" + id) + ": хоёр өнгө (" + was.Item2 + " / " + bars + ") — их бүлэгтэй нь");
                    if (mk.Pixels <= was.Item1) continue;
                }
                best[id] = Tuple.Create(mk.Pixels, bars);
            }
            foreach (var kv in best) res.Starters[kv.Key] = kv.Value.Item2;
            // Нэр: хоёр чиглэлийн хамгийн ойр тэнхлэг («BY1/X3'»).
            foreach (var b in bottoms)
            {
                var P = new XYZ(b.X / Ft, b.Y / Ft, 0);
                string na = grids.Where(g => par(g, a1)).OrderBy(g => Math.Abs(new XYZ(-g.D.Y, g.D.X, 0).DotProduct(P - g.P))).FirstOrDefault()?.Name ?? "";
                string nb = grids.Where(g => par(g, b1)).OrderBy(g => Math.Abs(new XYZ(-g.D.Y, g.D.X, 0).DotProduct(P - g.P))).FirstOrDefault()?.Name ?? "";
                // Өргөлтийн хуудасны нэртэй ижил хэлбэр: хэвтээ (Y) тэнхлэг эхэнд.
                bool aIsY = Math.Abs(a1.D.X) > Math.Abs(a1.D.Y);
                res.Where[b.c.Id.Value] = aIsY ? na + "/" + nb : nb + "/" + na;
                double[] px = toPx(b.X, b.Y);
                BbSketch.Debug?.Invoke("col " + res.Where[b.c.Id.Value] + " #" + b.c.Id.Value + " model " + Math.Round(b.X) + "," + Math.Round(b.Y) + " px " + Math.Round(px[0]) + "," + Math.Round(px[1]));
                res.Shown.Add(Tuple.Create(px[0], px[1], best.TryGetValue(b.c.Id.Value, out var v) ? v.Item2 : "—", best.ContainsKey(b.c.Id.Value)));
            }
            return res;
        }

        /// <summary>
        /// Зураг дээрх Revit-ийн тэнхлэгийн шугамууд (x, пиксел): улаан (hue ≤ 15° / ≥ 345°), нимгэн (≤ 3 px), <paramref name="y0"/>…<paramref name="y1"/>
        /// өндрийн ≥ 45%-д байгаа багана (цэг-зураас).  Хөрш баганыг нэгтгэнэ.
        /// </summary>
        public static List<double> GridLinesX(BbRaster r, double y0, double y1)
        {
            // Баганын дүүргэлт тэнхлэгийн шугамыг далдалдаг (GATEWAY B BY1…BY3) — барилгын доорх (суурийн доод — дугуй) зурваст тэнхлэг үргэлж ил.
            var all = RedVertical(r, y0, y1, 0.25);
            double h = Math.Abs(y1 - y0);
            foreach (double x in RedVertical(r, y1, Math.Min(r.H - 1, y1 + 0.12 * h), 0.12))
                if (!all.Any(q => Math.Abs(q - x) <= 3)) all.Add(x);
            return all.OrderBy(v => v).ToList();
        }

        static List<double> RedVertical(BbRaster r, double y0, double y1, double frac)
        {
            int a = Math.Max(0, (int)y0), b = Math.Min(r.H - 1, (int)y1);
            if (b <= a) return new List<double>();
            var cnt = new int[r.W];
            for (int y = a; y <= b; y++)
            {
                int row = y * r.W, x = 0;
                while (x < r.W)
                {
                    BbRaster.Hsv(r.Px[row + x], out double h, out double s, out double v);
                    bool red = s > 0.35 && v > 0.45 && (h <= 15 || h >= 345);
                    if (!red) { x++; continue; }
                    int x0 = x;
                    while (x < r.W) { BbRaster.Hsv(r.Px[row + x], out h, out s, out v); if (!(s > 0.35 && v > 0.45 && (h <= 15 || h >= 345))) break; x++; }
                    if (x - x0 <= 3) for (int k = x0; k < x; k++) cnt[k]++;
                }
            }
            // Цэг-зураас нь зарим хуудсанд сийрэг (GATEWAY B BY0…BY3 ≈ 30%) — 25%; улаан үзэг ихэвчлэн хэдхэн давхарт.
            int need = Math.Max(5, (int)(frac * (b - a + 1)));
            var res = new List<double>();
            for (int x = 0; x < r.W; x++)
            {
                if (cnt[x] < need) continue;
                int x0 = x; double sw = 0, sx = 0;
                while (x < r.W && cnt[x] >= need) { sw += cnt[x]; sx += cnt[x] * x; x++; }
                res.Add(sx / sw);
            }
            return res;
        }

        public static string Report(Document doc, PageResult pr)
        {
            var sb = new StringBuilder();
            sb.AppendLine("strokes " + pr.Strokes.Count + " targets " + pr.Targets.Count + " assigned " + pr.Targets.Count(t => t.Bars.Length > 0));
            foreach (var l in pr.Lines.OrderBy(q => q.U).ThenBy(q => q.Z0))
                sb.AppendLine("  line u " + Math.Round(l.U) + " z " + Math.Round(l.Z0) + "…" + Math.Round(l.Z1) + " " + l.Bars);
            foreach (var g in pr.Targets.GroupBy(t => Math.Round(t.U / 500) * 500).OrderBy(g => g.Key))
            {
                sb.AppendLine("  COLUMN u≈" + g.Key);
                foreach (BbSketchTarget t in g.OrderBy(q => q.Z0))
                {
                    var fi = doc.GetElement(new ElementId(t.Id)) as FamilyInstance;
                    string lv = fi != null ? (doc.GetElement(fi.LevelId) as Level)?.Name ?? "" : "";
                    sb.AppendLine("     " + lv + " #" + t.Id + " " + (t.Bars.Length > 0 ? t.Bars : "—") + (t.Note.Length > 0 ? "  ⚠ " + t.Note : ""));
                }
            }
            foreach (string n in pr.Notes) sb.AppendLine("NOTE " + n);
            return sb.ToString();
        }
    }
}
