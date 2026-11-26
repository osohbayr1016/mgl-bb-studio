using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Шилжвэрийн огтлол («Б-n S &lt;үсэг&gt;») хуудсан дээр бусад viewport, түүвэр, хүрээний доод зурвастай давхцвал хамгийн ойр сул зайд зөөнө;
    /// сул зай алга бол (info=true) тэмдгийн «БАГАНА Б-n ЕРӨНХИЙ МЭДЭЭЛЭЛ» хуудсанд, схем / түүврийн доор шилжүүлнэ.  GATEWAY C (2026-11-20) ба
    /// GATEWAY B Б-4 (2026-11-26) дээр хэрэглэгчийн «шахаж багтаа» засвараас — шинэ хуудас нэмэхгүй, алтан дүрэм SecTagBands-ыг хөндөхгүй.
    /// Дуудагчийн transaction дотор (Viewport зөөх / дахин үүсгэх).
    /// </summary>
    internal static class BbColCrankPlace
    {
        private const double Mm = 1 / 304.8;
        public static readonly Regex Name = new Regex(@"^(Б-[\d-]+) S [А-Я]$");

        public sealed class Result { public int Ok, Moved, ToInfo, NoFit; public readonly List<string> Lines = new List<string>(); }

        /// <param name="sheetIds">null = бүх хуудас; эс бөгөөс зөвхөн эдгээр хуудсан дээрх шилжвэрийн огтлол.</param>
        public static Result Place(Document doc, ICollection<long> sheetIds, bool info, bool dry, bool datums = false)
        {
            var res = new Result();
            var vps = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().ToList();
            foreach (Viewport vp in vps.Where(v => (sheetIds == null || sheetIds.Contains(v.SheetId.Value)) && doc.GetElement(v.ViewId) is ViewSection s && Name.IsMatch(s.Name)).ToList())
            {
                if (!vp.IsValidObject) continue;
                var sh = doc.GetElement(vp.SheetId) as ViewSheet;
                BoundingBoxXYZ tb = TitleBox(doc, sh);
                if (tb == null) continue;
                List<double[]> occ = Occupied(doc, sh, vp.Id, datums);
                // Хүрээ: зүүн 20, бусад 5 мм; доод тайлбар / булангийн хүснэгтийн зурвас 50 мм.
                double fx0 = tb.Min.X + 22 * Mm, fx1 = tb.Max.X - 7 * Mm, fy0 = tb.Min.Y + 52 * Mm, fy1 = tb.Max.Y - 7 * Mm;
                // Ерөнхий мэдээллийн хуудсанд огтлолын тэнхлэгийн шугам хүрээнээс гарахгүй — дээд талд 40 мм.
                if ((sh.Name ?? "").EndsWith("ЕРӨНХИЙ МЭДЭЭЛЭЛ")) fy1 = tb.Max.Y - 40 * Mm;
                double[] me = RectOf(doc, vp, datums);
                double w = me[2] - me[0], h = me[3] - me[1];
                if (me[0] >= fx0 && me[2] <= fx1 && me[1] >= fy0 && me[3] <= fy1 && !occ.Any(o => Hit(me, o))) { res.Ok++; continue; }
                XYZ c0 = vp.GetBoxCenter();
                double[] best = null; double bd = double.MaxValue;
                for (double x = fx0; x + w <= fx1; x += 5 * Mm)
                    for (double y = fy0; y + h <= fy1; y += 5 * Mm)
                    {
                        var r = new[] { x, y, x + w, y + h };
                        if (occ.Any(o => Hit(r, o))) continue;
                        double d = Math.Pow(x + w / 2 - c0.X, 2) + Math.Pow(y + h / 2 - c0.Y, 2);
                        if (d < bd) { bd = d; best = r; }
                    }
                string nm = doc.GetElement(vp.ViewId).Name;
                if (best == null && info)
                {
                    string mkn = Name.Match(nm).Groups[1].Value;
                    ViewSheet infoSh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => s.Name == "БАГАНА " + mkn + " ЕРӨНХИЙ МЭДЭЭЛЭЛ");
                    if (infoSh != null && infoSh.Id != sh.Id)
                    {
                        if (!dry) MoveToInfo(doc, vp, infoSh, datums, res, nm, sh.SheetNumber);
                        else res.Lines.Add("«" + nm + "» " + sh.SheetNumber + " → " + infoSh.SheetNumber);
                        res.ToInfo++;
                        continue;
                    }
                }
                if (best == null) { res.NoFit++; res.Lines.Add("«" + nm + "» " + sh.SheetNumber + ": сул зай алга"); continue; }
                XYZ shift = new XYZ(best[0] - me[0], best[1] - me[1], 0);
                if (!dry) vp.SetBoxCenter(vp.GetBoxCenter() + shift);
                res.Moved++;
                res.Lines.Add("«" + nm + "» " + sh.SheetNumber + ": зөөв (" + Math.Round(shift.X * 304.8) + ", " + Math.Round(shift.Y * 304.8) + " мм)");
            }
            return res;
        }

        private static void MoveToInfo(Document doc, Viewport vp, ViewSheet info, bool datums, Result res, string nm, string fromSheet)
        {
            ElementId vid = vp.ViewId, vtype = vp.GetTypeId();
            string det = vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString();
            doc.Delete(vp.Id);
            BoundingBoxXYZ itb = TitleBox(doc, info);
            Viewport nvp = Viewport.Create(doc, info.Id, vid, new XYZ((itb.Min.X + itb.Max.X) / 2, (itb.Min.Y + itb.Max.Y) / 2, 0));
            try { nvp.ChangeTypeId(vtype); } catch { }
            try { if (!string.IsNullOrEmpty(det)) nvp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(det); } catch { }
            doc.Regenerate();
            // Мэдээллийн хуудасны сул зай: схем, түүврийн ДООР мөр мөрөөр, зүүнээс баруун (хуудасны дээд ирмэгт наалдахгүй).
            List<double[]> occ2 = Occupied(doc, info, nvp.Id, datums);
            double[] m2 = RectOf(doc, nvp, datums);
            double w2 = m2[2] - m2[0], h2 = m2[3] - m2[1];
            double gx0 = itb.Min.X + 22 * Mm, gx1 = itb.Max.X - 7 * Mm, gy0 = itb.Min.Y + 52 * Mm, gy1 = itb.Max.Y - 7 * Mm;
            double[] pick = null;
            double startY = occ2.Count > 0 ? Math.Min(gy1, occ2.Max(o => o[3])) - h2 : gy1 - h2;
            double lowTop = occ2.Where(o => o[1] < gy1 - 150 * Mm).Select(o => o[1]).DefaultIfEmpty(double.NaN).Min();
            if (!double.IsNaN(lowTop)) startY = Math.Min(startY, lowTop - 3 * Mm - h2);
            for (double y = startY; y >= gy0 && pick == null; y -= 5 * Mm)
                for (double x = gx0; x + w2 <= gx1; x += 5 * Mm)
                {
                    var r = new[] { x, y, x + w2, y + h2 };
                    if (!occ2.Any(o => Hit(r, o))) { pick = r; break; }
                }
            if (pick != null) nvp.SetBoxCenter(nvp.GetBoxCenter() + new XYZ(pick[0] - m2[0], pick[1] - m2[1], 0));
            res.Lines.Add("«" + nm + "» " + fromSheet + " → " + info.SheetNumber + (pick == null ? " (⚠ сул зай алга)" : ""));
        }

        private static bool Hit(double[] a, double[] b)
        {
            double gap = 3 * Mm;
            return a[0] < b[2] + gap && b[0] < a[2] + gap && a[1] < b[3] + gap && b[1] < a[3] + gap;
        }

        private static BoundingBoxXYZ TitleBox(Document doc, ViewSheet sh)
        {
            if (sh == null) return null;
            return new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Select(e => e.get_BoundingBox(sh)).FirstOrDefault(b => b != null);
        }

        private static List<double[]> Occupied(Document doc, ViewSheet sh, ElementId self, bool datums)
        {
            var occ = new List<double[]>();
            foreach (Viewport o in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Where(v => v.SheetId == sh.Id && v.Id != self)) occ.Add(RectOf(doc, o, datums));
            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                if (si.IsTitleblockRevisionSchedule) continue;
                BoundingBoxXYZ b = si.get_BoundingBox(sh);
                if (b != null) occ.Add(new[] { b.Min.X, b.Min.Y, b.Max.X, b.Max.Y });
            }
            return occ;
        }

        /// <summary>
        /// Бодит агуулга (хуудасны координат): crop + харагдацын тэмдэглэгээ (хэмжээс, шошго, MRA, бичвэр) + гарчиг.  Viewport-ын хүрээ (annotation crop)
        /// хэт том тул сул зай олдохгүй байв.  Тэнхлэг / түвшний шугамыг огтлолд тооцохгүй (урт шугам хүрээг хуудас дамжуулан томруулдаг); төлөвлөгөөнд
        /// (байршлын схем) тэнхлэгийн бөмбөлөг хүрээний нэг хэсэг.
        /// </summary>
        public static double[] RectOf(Document doc, Viewport v, bool datums)
        {
            View vv = doc.GetElement(v.ViewId) as View;
            double ax0 = double.MaxValue, ay0 = double.MaxValue, ax1 = double.MinValue, ay1 = double.MinValue;
            try
            {
                Transform mp = Transform.Identity;
                var tws = vv.GetModelToProjectionTransforms();
                if (tws != null && tws.Count > 0) mp = tws[0].GetModelToProjectionTransform();
                Transform ps = v.GetProjectionToSheetTransform();
                Action<XYZ> add = p => { XYZ q = ps.OfPoint(mp.OfPoint(p)); ax0 = Math.Min(ax0, q.X); ax1 = Math.Max(ax1, q.X); ay0 = Math.Min(ay0, q.Y); ay1 = Math.Max(ay1, q.Y); };
                BoundingBoxXYZ cb2 = vv.CropBox; Transform ct = cb2.Transform ?? Transform.Identity;
                foreach (double x in new[] { cb2.Min.X, cb2.Max.X }) foreach (double y in new[] { cb2.Min.Y, cb2.Max.Y }) add(ct.OfPoint(new XYZ(x, y, cb2.Max.Z)));
                foreach (Element e in new FilteredElementCollector(doc, vv.Id).OwnedByView(vv.Id).WhereElementIsNotElementType())
                {
                    if (!(e is Dimension || e is IndependentTag || e is MultiReferenceAnnotation || e is TextNote)) continue;
                    BoundingBoxXYZ b2; try { b2 = e.get_BoundingBox(vv); } catch { continue; }
                    if (b2 == null) continue;
                    Transform bt = b2.Transform ?? Transform.Identity;
                    foreach (double x in new[] { b2.Min.X, b2.Max.X }) foreach (double y in new[] { b2.Min.Y, b2.Max.Y }) foreach (double z in new[] { b2.Min.Z, b2.Max.Z }) add(bt.OfPoint(new XYZ(x, y, z)));
                }
                if (datums || vv is ViewPlan)
                {
                    BbDatums.AddExtents(doc, vv, add);
                    if (vv is ViewPlan) { ax0 -= 6 * Mm; ay0 -= 8 * Mm; ax1 += 6 * Mm; }   // бөмбөлгийн радиус
                }
            }
            catch { }
            if (ax0 > ax1) { Outline b = v.GetBoxOutline(); ax0 = b.MinimumPoint.X; ay0 = b.MinimumPoint.Y; ax1 = b.MaximumPoint.X; ay1 = b.MaximumPoint.Y; }
            try { Outline l = v.GetLabelOutline(); if (l != null && !l.IsEmpty) { ax0 = Math.Min(ax0, l.MinimumPoint.X); ay0 = Math.Min(ay0, l.MinimumPoint.Y); ax1 = Math.Max(ax1, l.MaximumPoint.X); ay1 = Math.Max(ay1, l.MaximumPoint.Y); } } catch { }
            return new[] { ax0, ay0, ax1, ay1 };
        }
    }
}
