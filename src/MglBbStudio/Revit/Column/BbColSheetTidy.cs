using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын арматурчлалын хуудсыг цэгцлэх (хэрэглэгчийн Б-1 гар засвараас сурсан, 2026-11-21).  Хуудас = хүрээний дотор блокууд
    /// (хэвтээ / босоо нимгэн шугамаар хуваасан).  Дүрэм (цаасны мм):
    ///  • Дундын зураас хүрээний дотор ирмэг хүртэл (зүүн 20, баруун W−5, дээд H−5, доод = BottomMm); доод захын хуучин хэвтээ шугамыг устгана.
    ///  • Блок бүрт: «205 … ХЭСГИЙН ТОДОРХОЙЛОЛТ» баруун дээд буланд, «201 …» + доорх «202 …» баруун доод буланд (ирмэгээс 2 мм гадагш — хүснэгтийн хүрээ шугамтай давхцана).
    ///  • Шилжвэрийн огтлол (нэр «… S &lt;үсэг&gt;») — зүсэлтийн тэмдэг нь дээд хагаст харагдах дэлгээсийн блокт, тэр блокийн огтлолын баруун талд
    ///    доод ирмэгийг тэгшилж; гарчиг нь бусад огтлолынх шиг дээр.  Багтахгүй бол байранд нь үлдээнэ.
    /// Дуудагчийн transaction дотор.
    /// </summary>
    internal static class BbColSheetTidy
    {
        private const double Mm = 1 / 304.8;
        public static double BottomMm = 41;

        public sealed class Result { public int Lines, Schedules, Moved, Labels; public List<string> Notes = new List<string>(); }

        private sealed class Block { public double L, R, B, T; public bool Has(double x, double y) { return x > L && x < R && y > B && y < T; } }

        public static Result Apply(Document doc, ViewSheet sh, IList<ViewSheet> others)
        {
            var res = new Result();
            BoundingBoxXYZ tb = null;
            foreach (Element e in new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
            { tb = e.get_BoundingBox(sh); if (tb != null) break; }
            if (tb == null) return res;
            XYZ o = tb.Min;
            double W = (tb.Max.X - tb.Min.X), H = (tb.Max.Y - tb.Min.Y);
            double fL = o.X + 20 * Mm, fR = o.X + W - 5 * Mm, fT = o.Y + H - 5 * Mm, fB = o.Y + BottomMm * Mm;

            // 1) Дундын зураас.
            var hs = new List<DetailLine>(); var vs = new List<DetailLine>();
            foreach (DetailLine dl in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(CurveElement)).OfType<DetailLine>())
            {
                if (!(dl.GeometryCurve is Line ln) || Busy(doc, dl.Id)) continue;
                XYZ d = ln.Direction;
                if (Math.Abs(d.Y) < 1e-6 && ln.Length > 0.5 * W) hs.Add(dl);
                else if (Math.Abs(d.X) < 1e-6) vs.Add(dl);
            }
            var hy = new List<double>();
            foreach (DetailLine dl in hs.ToList())
            {
                double y = dl.GeometryCurve.GetEndPoint(0).Y;
                if (y < fB + 25 * Mm) { doc.Delete(dl.Id); hs.Remove(dl); res.Lines++; continue; }   // доод захын хуучин шугам
                hy.Add(y);
                Line want = Line.CreateBound(new XYZ(fL, y, 0), new XYZ(fR, y, 0));
                if (!Same(dl.GeometryCurve, want)) { dl.SetGeometryCurve(want, true); res.Lines++; }
            }
            hy.Sort();
            Func<double, (double lo, double hi)> RowOf = y =>
            {
                double lo = fB, hi = fT;
                foreach (double h in hy) { if (h <= y + 1e-6) lo = Math.Max(lo, h); else { hi = Math.Min(hi, h); break; } }
                return (lo, hi);
            };
            var vx = new List<(double x, double lo, double hi)>();
            foreach (DetailLine dl in vs)
            {
                Curve c = dl.GeometryCurve;
                double x = c.GetEndPoint(0).X, ym = (c.GetEndPoint(0).Y + c.GetEndPoint(1).Y) / 2;
                var row = RowOf(ym);
                vx.Add((x, row.lo, row.hi));
                Line want = Line.CreateBound(new XYZ(x, row.lo, 0), new XYZ(x, row.hi, 0));
                if (!Same(c, want)) { dl.SetGeometryCurve(want, true); res.Lines++; }
            }
            // Блокууд.
            var blocks = new List<Block>();
            var bounds = new List<double> { fB }; bounds.AddRange(hy); bounds.Add(fT);
            for (int i = 0; i + 1 < bounds.Count; i++)
            {
                double lo = bounds[i], hi = bounds[i + 1];
                var xs = new List<double> { fL };
                xs.AddRange(vx.Where(v => Math.Abs(v.lo - lo) < 1e-3 && Math.Abs(v.hi - hi) < 1e-3).Select(v => v.x).OrderBy(x => x));
                xs.Add(fR);
                for (int j = 0; j + 1 < xs.Count; j++) blocks.Add(new Block { L = xs[j], R = xs[j + 1], B = lo, T = hi });
            }
            doc.Regenerate();

            // 2) Хүснэгтүүд.
            var sis = new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(s => !s.IsTitleblockRevisionSchedule).ToList();
            Func<ScheduleSheetInstance, string> Nm = s => doc.GetElement(s.ScheduleId)?.Name ?? "";
            // Блок нь 205 / 201-ийн төвөөр; 202 нь 201-тэйгээ нэрийн давхрын мужаар («/…/») хосолно (хил дээр байж болно).
            Func<string, string> Rng = n => { int i = n.IndexOf('/'); return i < 0 ? n : n.Substring(i).Trim(); };
            var all = sis.Select(s => (s, b: s.get_BoundingBox(sh), n: Nm(s))).Where(t => t.b != null).ToList();
            Func<BoundingBoxXYZ, Block> BlockOf = b => blocks.FirstOrDefault(x => x.Has((b.Min.X + b.Max.X) / 2, (b.Min.Y + b.Max.Y) / 2));
            var placed201 = new List<(Block bl, double x0, double y0, double x1, double y1)>();
            foreach (var t in all.Where(t => t.n.StartsWith("201", StringComparison.Ordinal)))
            {
                Block bl = BlockOf(t.b); if (bl == null) continue;
                var s202 = all.Where(x => x.n.StartsWith("202", StringComparison.Ordinal) && Rng(x.n) == Rng(t.n)).ToList();
                // 202-г 201-ийн доор шууд (зүүн ирмэгээр).  201-ийн доод 4 мм хоосон (хэрэглэгч 202-г 4 мм давхцуулсан).
                double y = t.b.Min.Y + 4 * Mm;
                for (int k = 0; k < s202.Count; k++)
                {
                    var x = s202[k];
                    XYZ dd = new XYZ(t.b.Min.X - x.b.Min.X, y - x.b.Max.Y, 0);
                    res.Schedules += Move(doc, x.s.Id, dd);
                    double h = x.b.Max.Y - x.b.Min.Y;
                    s202[k] = (x.s, new BoundingBoxXYZ { Min = new XYZ(x.b.Min.X + dd.X, y - h, 0), Max = new XYZ(x.b.Max.X + dd.X, y, 0) }, x.n);
                    y -= h;
                }
                double bottom = s202.Count > 0 ? s202.Min(x => x.b.Min.Y) : t.b.Min.Y;
                var d = new XYZ(bl.R + 2 * Mm - t.b.Max.X, bl.B - 2 * Mm - bottom, 0);
                res.Schedules += Move(doc, t.s.Id, d);
                foreach (var x in s202) res.Schedules += Move(doc, x.s.Id, d);
                placed201.Add((bl, t.b.Min.X + d.X, bottom + d.Y, t.b.Max.X + d.X, t.b.Max.Y + d.Y));
            }
            // 205: баруун дээд буланд; 201-тэй давхцвал 201-ийн зүүн талд доод ирмэгээр (хэрэглэгч 4-2).
            foreach (var t in all.Where(t => t.n.StartsWith("205", StringComparison.Ordinal)))
            {
                Block bl = BlockOf(t.b); if (bl == null) continue;
                double w = t.b.Max.X - t.b.Min.X, h = t.b.Max.Y - t.b.Min.Y;
                double x1 = bl.R + 2 * Mm, y1 = bl.T + 2 * Mm;
                foreach (var p in placed201.Where(p => p.bl == bl))
                    if (y1 - h < p.y1 && x1 - w < p.x1 && x1 > p.x0) { x1 = p.x0 + 2 * Mm; y1 = bl.B - 2 * Mm + h; }
                res.Schedules += Move(doc, t.s.Id, new XYZ(x1 - t.b.Max.X, y1 - t.b.Max.Y, 0));
            }
            doc.Regenerate();

            // 3) Шилжвэрийн огтлолууд.
            var vps = sh.GetAllViewports().Select(id => doc.GetElement(id) as Viewport).Where(v => v != null).ToList();
            var elevs = vps.Where(v => (doc.GetElement(v.ViewId)?.Name ?? "").Contains("АРМАТУРЧЛАЛ")).ToList();
            var cranks = new List<Viewport>();
            foreach (ViewSheet os in new[] { sh }.Concat(others ?? new List<ViewSheet>()))
                foreach (ElementId id in os.GetAllViewports())
                    if (doc.GetElement(id) is Viewport v && IsCrank(doc.GetElement(v.ViewId)?.Name)) cranks.Add(v);
            foreach (Viewport cv in cranks)
            {
                View cview = doc.GetElement(cv.ViewId) as View;
                if (cview == null || Busy(doc, cv.Id)) continue;
                // Аль дэлгээсийн дээд хагаст зүсэлтийн тэмдэг нь харагдана.
                Viewport host = null; double best = -1;
                foreach (Viewport ev in elevs)
                {
                    View e = doc.GetElement(ev.ViewId) as View;
                    double r = CutRatio(doc, e, cview.Name);
                    if (r > best) { best = r; host = ev; }
                }
                if (host == null || best < 0.5) continue;
                XYZ hc = host.GetBoxCenter();
                Block bl = blocks.FirstOrDefault(b => b.Has(hc.X, hc.Y));
                if (bl == null) continue;
                // Блокийн энгийн огтлол (шилжвэрийнхээс бусад) — хамгийн баруун талынх.
                var secs = vps.Where(v => v.Id != cv.Id && v.Id != host.Id && !IsCrank(doc.GetElement(v.ViewId)?.Name) && !(doc.GetElement(v.ViewId)?.Name ?? "").Contains("АРМАТУРЧЛАЛ"))
                              .Where(v => { XYZ c = v.GetBoxCenter(); return bl.Has(c.X, c.Y); }).ToList();
                if (secs.Count == 0) continue;
                Viewport reg = secs.OrderByDescending(v => v.GetBoxOutline().MaximumPoint.X).First();
                BbSheets.Rect rr = BbSheets.Content(doc, reg, doc.GetElement(reg.ViewId) as View);
                Viewport moved = cv;
                BbSheets.Rect c0 = Own(doc, cv, cview);
                XYZ spot = Spot(doc, sh, c0, rr, bl, sis, vps, cv.Id);   // шинэ зүүн доод булан
                if (spot == null) { res.Notes.Add(cview.Name + ": багтсангүй" + (cv.SheetId != sh.Id ? " — хуучин хуудсандаа" : "") + " (" + LastWhy + ")"); continue; }
                if (cv.SheetId != sh.Id)
                {
                    // Өөр хуудаснаас (Ерөнхий мэдээлэл) энд — багтах нь тогтоогдсон тул л шилжүүлнэ.
                    ElementId type = cv.GetTypeId();
                    doc.Delete(cv.Id);
                    moved = Viewport.Create(doc, sh.Id, cview.Id, new XYZ(spot.X + c0.W / 2, spot.Y + c0.H / 2, 0));
                    try { moved.ChangeTypeId(type); } catch { }
                    doc.Regenerate();
                }
                BbSheets.Rect c1 = Own(doc, moved, cview);
                Move(doc, moved.Id, new XYZ(spot.X - c1.X0, spot.Y - c1.Y0, 0));
                res.Moved++;
                // Огтлолын дугаар = нэрийн үсэг (Viewport.Create дараагийн тоог өгдөг).
                try
                {
                    string letter = cview.Name.Substring(cview.Name.LastIndexOf(" S ", StringComparison.Ordinal) + 3).Trim();
                    Parameter pn = moved.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER);
                    if (pn != null && pn.AsString() != letter) pn.Set(letter);
                }
                catch { }
                // Гарчиг: энгийн огтлолынх шиг дээр.
                try
                {
                    Outline ro = reg.GetBoxOutline(), mo = moved.GetBoxOutline();
                    XYZ lo = reg.LabelOffset;
                    double dyTop = lo.Y - (ro.MaximumPoint.Y - ro.MinimumPoint.Y);
                    moved.LabelOffset = new XYZ(lo.X, (mo.MaximumPoint.Y - mo.MinimumPoint.Y) + dyTop, 0);
                    res.Labels++;
                }
                catch { }
            }
            return res;
        }

        /// <summary>Энгийн огтлолын баруун талд доод ирмэгийг тэгшилж (зай 15 → 3 мм) — блок дотор, юутай ч давхцахгүй бол байрлуулна.</summary>
        public static string LastWhy = "";

        /// <summary>Өөрийн хэмжээ = viewport-ийн хүрээ ба агуулгын огтлолцол (Content нь гүний crop-оор томордог).</summary>
        private static BbSheets.Rect Own(Document doc, Viewport vp, View v)
        {
            BbSheets.Rect c = BbSheets.Content(doc, vp, v);
            Outline bo = vp.GetBoxOutline();
            c.X0 = Math.Max(c.X0, bo.MinimumPoint.X); c.Y0 = Math.Max(c.Y0, bo.MinimumPoint.Y);
            c.X1 = Math.Min(c.X1, bo.MaximumPoint.X); c.Y1 = Math.Min(c.Y1, bo.MaximumPoint.Y);
            return c;
        }

        /// <summary>Энгийн огтлолын баруун талд доод ирмэгийг тэгшилж (зай 15 → 3 мм) — блок дотор, юутай ч давхцахгүй зүүн доод булан; үгүй бол null.</summary>
        private static XYZ Spot(Document doc, ViewSheet sh, BbSheets.Rect c, BbSheets.Rect rr, Block bl, List<ScheduleSheetInstance> sis, List<Viewport> vps, ElementId self)
        {
            Func<double, string> M = ft => (ft / Mm).ToString("0");
            LastWhy = "";
            foreach (double gap in new[] { 15, 10, 6, 3 })
            {
                var d = new XYZ(rr.X1 + gap * Mm - c.X0, rr.Y0 - c.Y0, 0);
                double x0 = c.X0 + d.X, x1 = c.X1 + d.X, y0 = c.Y0 + d.Y, y1 = c.Y1 + d.Y;
                string at = " [" + M(x0) + "," + M(y0) + " " + M(x1) + "," + M(y1) + "] block [" + M(bl.L) + "," + M(bl.B) + " " + M(bl.R) + "," + M(bl.T) + "]";
                if (x1 > bl.R - 1 * Mm || y1 > bl.T - 1 * Mm || y0 < bl.B + 1 * Mm) { LastWhy = "outside" + at; continue; }
                bool hit = false;
                foreach (ScheduleSheetInstance s in sis)
                {
                    BoundingBoxXYZ b = s.get_BoundingBox(sh);
                    if (b != null && x0 < b.Max.X && x1 > b.Min.X && y0 < b.Max.Y && y1 > b.Min.Y) { hit = true; LastWhy = "schedule " + doc.GetElement(s.ScheduleId)?.Name + at; break; }
                }
                if (!hit)
                    foreach (Viewport o in vps.Where(o => o.IsValidObject && o.Id != self && o.SheetId == sh.Id))
                    {
                        BbSheets.Rect r = BbSheets.Content(doc, o, doc.GetElement(o.ViewId) as View);
                        if (x0 < r.X1 && x1 > r.X0 && y0 < r.Y1 && y1 > r.Y0) { hit = true; LastWhy = "view " + doc.GetElement(o.ViewId)?.Name + " [" + M(r.X0) + "," + M(r.Y0) + " " + M(r.X1) + "," + M(r.Y1) + "]" + at; break; }
                    }
                if (hit) continue;
                return new XYZ(x0, y0, 0);
            }
            return null;
        }

        private static bool IsCrank(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            int i = name.LastIndexOf(" S ", StringComparison.Ordinal);
            if (i < 0) return false;
            string t = name.Substring(i + 3).Trim();
            return t.Length == 1 && char.IsLetter(t[0]);
        }

        /// <summary>Огтлолын зүсэлтийн тэмдэг дэлгээсийн crop-ийн аль өндөрт (0 доод … 1 дээд); харагдахгүй бол −1.</summary>
        private static double CutRatio(Document doc, View elev, string secName)
        {
            if (elev == null) return -1;
            try
            {
                BbFrame f = BbFrame.Of(elev);
                BoundingBoxXYZ cb = elev.CropBox;
                double u0 = cb.Min.Y, u1 = cb.Max.Y;
                foreach (Element e in new FilteredElementCollector(doc, elev.Id).OfCategory(BuiltInCategory.OST_Viewers))
                {
                    if (e.Name != secName) continue;
                    BoundingBoxXYZ b = e.get_BoundingBox(elev);
                    if (b == null) continue;
                    f.Extent(b, out XYZ a, out XYZ c);
                    double u = (a.Y + c.Y) / 2;
                    return (u - u0) / Math.Max(1e-6, u1 - u0);
                }
            }
            catch { }
            return -1;
        }

        internal static bool Busy(Document doc, ElementId id)
        {
            try { return doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, id) == CheckoutStatus.OwnedByOtherUser; } catch { return false; }
        }

        private static int Move(Document doc, ElementId id, XYZ d)
        {
            if (d.GetLength() < 0.2 * Mm || Busy(doc, id)) return 0;
            ElementTransformUtils.MoveElement(doc, id, d);
            return 1;
        }

        private static bool Same(Curve a, Curve b)
        {
            return a.GetEndPoint(0).IsAlmostEqualTo(b.GetEndPoint(0), 1e-4) && a.GetEndPoint(1).IsAlmostEqualTo(b.GetEndPoint(1), 1e-4)
                || a.GetEndPoint(0).IsAlmostEqualTo(b.GetEndPoint(1), 1e-4) && a.GetEndPoint(1).IsAlmostEqualTo(b.GetEndPoint(0), 1e-4);
        }
    }
}
