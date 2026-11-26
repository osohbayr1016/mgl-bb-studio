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
                var xs = res.Strokes.Select(st => st.X).ToList();
                Func<double[], int> score = m => us.Count == 0 ? 0 : xs.Count(x => us.Min(u => Math.Abs(u - (m[0] * x + m[1]))) <= 1500);
                int best = -1; double bestDev = 1; string bestTxt = null;
                foreach (var a in crossU)
                    foreach (var b in crossU)
                    {
                        if (a.Name == b.Name) continue;
                        double[] m2;
                        try { m2 = BbSketch.Linear(s.X1, a.U, s.X2, b.U); } catch { continue; }
                        double dev = Math.Abs(Math.Abs(m2[0]) / Math.Abs(mz[0]) - 1);
                        if (dev > 0.03) continue;
                        int sc = score(m2);
                        if (sc > best || (sc == best && dev < bestDev)) { best = sc; bestDev = dev; bestTxt = "Тэнхлэг 1 = «" + a.Name + "», Тэнхлэг 2 = «" + b.Name + "»"; }
                    }
                if (bestTxt != null) res.CalWarning += "  Санал: " + bestTxt + " (масштаб " + Math.Round(bestDev * 100, 1).ToString(CultureInfo.InvariantCulture) + "% зөрүүтэй).";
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
