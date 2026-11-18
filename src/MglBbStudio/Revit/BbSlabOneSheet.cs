using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Тэмдэгтэй жижиг хучилтын (пандус г.м.) арматурчлалын доод, дээд үеийн байгуулалтыг түүврүүдтэй нь НЭГ хуудсанд багтаана (хэрэглэгч 2026-11-18:
    /// «пандусны хучилтын ажлын зургийг 1 хуудсанд түүвэрлэн нь багтаа»).  Байгуулалтууд зүүнээс зэрэгцэн, баруун талд дээрээс доош: материалын
    /// түүвэр (401), хэсгийн тодорхойлолт (403), бетон (402) — төслийн «40x.ББ.ХУЧИЛТ…» загвараас хуулж шүүлтүүрийг энэ хучилтын «Бүлэглэл» / Mark-д тааруулна.
    /// Илүү гарсан хуудсыг устгана.  Өөрийн Transaction.
    /// </summary>
    internal static class BbSlabOneSheet
    {
        static double Mm(double mm) { return BbGeom.Ft(mm); }

        public static string Run(Document doc, string mark, string group, bool dry)
        {
            var sb = new StringBuilder();
            if (string.IsNullOrEmpty(mark)) return "mark?";
            string zone = "/" + mark + "/";
            var plans = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                .Where(v => !v.IsTemplate && (v.Name ?? "").EndsWith(zone, StringComparison.Ordinal) && v.Name.IndexOf("АРМАТУРЧЛАЛ", StringComparison.Ordinal) >= 0)
                .OrderBy(v => v.Name.IndexOf("ДООД", StringComparison.Ordinal) >= 0 ? 0 : 1).ToList();
            if (plans.Count == 0) return mark + ": арматурчлалын байгуулалт олдсонгүй";
            var vps = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Where(x => plans.Any(p => p.Id == x.ViewId)).ToList();
            if (vps.Count == 0) return mark + ": байгуулалт хуудсанд байрлаагүй";
            ViewSheet sheet = vps.Select(x => doc.GetElement(x.SheetId) as ViewSheet).Where(x => x != null).OrderBy(x => x.SheetNumber, StringComparer.Ordinal).First();
            Floor floor = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().FirstOrDefault(f => BbGeom.Mark(f) == mark);
            if (group == null)
                group = floor == null ? "ХУЧИЛТ " + mark : (BbBeamRebarGen.RebarsOf(doc, floor).Select(r => r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString()).FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? "ХУЧИЛТ " + mark);
            sb.AppendLine("хуудас " + sheet.SheetNumber + ", байгуулалт " + plans.Count + ", бүлэглэл «" + group + "»");

            using (var t = new Transaction(doc, "MGL ББ: хучилтын зураг нэг хуудсанд"))
            {
                t.Start();
                BbFrameSectionFix.Quiet(t);
                // 1) Түүврүүд
                var scheds = new List<ViewSchedule>();
                foreach (string pre in new[] { "401.", "403.", "402." })
                {
                    ViewSchedule src = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                        .Where(v => !v.IsTemplate && (v.Name ?? "").StartsWith(pre, StringComparison.Ordinal) && v.Name.IndexOf("ХУЧИЛТ", StringComparison.Ordinal) >= 0 && v.Name.IndexOf('/') < 0)
                        .OrderBy(v => v.Name.Length).FirstOrDefault();
                    if (src == null) { sb.AppendLine("  ! «" + pre + "…ХУЧИЛТ…» загвар алга"); continue; }
                    string name = src.Name + " " + zone;
                    ViewSchedule vs = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == name);
                    if (vs == null)
                    {
                        vs = doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSchedule;
                        try { vs.Name = name; } catch { }
                    }
                    ScheduleDefinition d = vs.Definition;
                    for (int i = 0; i < d.GetFilterCount(); i++)
                    {
                        ScheduleFilter f = d.GetFilter(i);
                        if (!f.IsStringValue) continue;
                        string fn = d.GetField(f.FieldId).GetName();
                        string want = fn == BbRebarBuilder.GroupParam ? group : fn == "Mark" ? mark : null;
                        if (want == null || f.GetStringValue() == want) continue;
                        f.SetValue(want);
                        d.SetFilter(i, f);
                    }
                    scheds.Add(vs);
                    sb.AppendLine("  түүвэр «" + vs.Name + "»");
                }
                doc.Regenerate();

                // 2) Байгуулалтуудыг нэг хуудсанд: бусад хуудсан дахь viewport-ыг устгаж энэ хуудсанд дахин байрлуулна.
                var onSheet = new List<Viewport>();
                var emptied = new HashSet<long>();
                foreach (ViewPlan p in plans)
                {
                    Viewport vp = vps.FirstOrDefault(x => x.ViewId == p.Id);
                    if (vp == null) continue;
                    if (vp.SheetId != sheet.Id)
                    {
                        ElementId type = vp.GetTypeId();
                        emptied.Add(vp.SheetId.Value);
                        doc.Delete(vp.Id);
                        doc.Regenerate();
                        vp = Viewport.Create(doc, sheet.Id, p.Id, XYZ.Zero);
                        try { vp.ChangeTypeId(type); } catch { }
                    }
                    onSheet.Add(vp);
                }
                doc.Regenerate();
                BoundingBoxUV ol = sheet.Outline;
                double left = ol.Min.U + Mm(20), top = ol.Max.V - Mm(12), right = ol.Max.U - Mm(8), x = left, planRight = left;
                foreach (Viewport vp in onSheet)
                {
                    Outline bo = vp.GetBoxOutline();
                    double w = bo.MaximumPoint.X - bo.MinimumPoint.X, h = bo.MaximumPoint.Y - bo.MinimumPoint.Y;
                    XYZ c = vp.GetBoxCenter();
                    double x0 = x;
                    // Хайрцгийн зүүн дээд буланг (x, top − 8 мм: гарчгийн зай) руу.
                    vp.SetBoxCenter(new XYZ(x + (c.X - bo.MinimumPoint.X), top - Mm(8) - (bo.MaximumPoint.Y - c.Y), 0));
                    // Гарчиг (доогуур зураастай) байгуулалтаас урт бол дараагийнх нь гарчгийн төгсгөлөөс цааш.
                    double label = 0; try { label = vp.LabelLineLength; } catch { }
                    x += Math.Max(w, label + Mm(6)) + Mm(8);
                    planRight = Math.Max(planRight, bo.MinimumPoint.X - (bo.MinimumPoint.X - (x0)) + w);
                    sb.AppendLine("  байгуулалт «" + doc.GetElement(vp.ViewId).Name + "» " + BbGeom.ToMm(w).ToString("0") + "×" + BbGeom.ToMm(h).ToString("0") + " мм");
                }
                // Дахин байрлуулсан viewport-ын гарчиг анхны байрлалдаа (доор) очдог — эхний байгуулалтынхтай ижил (дээд талд) болгоно.
                doc.Regenerate();
                for (int i = 1; i < onSheet.Count; i++)
                {
                    try
                    {
                        // Гарчгийн бодит байрлалыг хэмжиж, эхний байгуулалтын «хайрцаг ↔ гарчиг» харьцаатай ижил болгоно.
                        onSheet[i].LabelLineLength = onSheet[0].LabelLineLength;
                        Outline b0 = onSheet[0].GetBoxOutline(), l0 = onSheet[0].GetLabelOutline(), bi = onSheet[i].GetBoxOutline(), li = onSheet[i].GetLabelOutline();
                        double dx = (l0.MinimumPoint.X - b0.MinimumPoint.X) - (li.MinimumPoint.X - bi.MinimumPoint.X);
                        double dy = (l0.MinimumPoint.Y - b0.MaximumPoint.Y) - (li.MinimumPoint.Y - bi.MaximumPoint.Y);
                        XYZ lo = onSheet[i].LabelOffset;
                        onSheet[i].LabelOffset = new XYZ(lo.X + dx, lo.Y + dy, 0);
                    }
                    catch (Exception ex) { sb.AppendLine("  ! гарчиг: " + ex.Message.Split((char)10)[0]); }
                }
                // Гарчгууд давхцвал дараагийн байгуулалтыг баруун тийш шилжүүлнэ (гарчиг байгуулалтаас урт үед).
                doc.Regenerate();
                for (int i = 1; i < onSheet.Count; i++)
                {
                    try
                    {
                        double need = onSheet[i - 1].GetLabelOutline().MaximumPoint.X + Mm(8) - onSheet[i].GetLabelOutline().MinimumPoint.X;
                        if (need <= 0) continue;
                        for (int k = i; k < onSheet.Count; k++) { XYZ c = onSheet[k].GetBoxCenter(); onSheet[k].SetBoxCenter(new XYZ(c.X + need, c.Y, 0)); }
                        planRight += need;
                        doc.Regenerate();
                        sb.AppendLine("  гарчиг давхцсан — байгуулалт " + (i + 1) + " баруун тийш " + BbGeom.ToMm(need).ToString("0") + " мм");
                    }
                    catch (Exception ex) { sb.AppendLine("  ! гарчгийн зай: " + ex.Message.Split((char)10)[0]); }
                }
                // 3) Түүврүүд баруун талд дээрээс доош (баруун ирмэгт тулгаж).
                foreach (ScheduleSheetInstance old in new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(i => !i.IsTitleblockRevisionSchedule).ToList())
                    doc.Delete(old.Id);
                double y = top - Mm(16);
                x = planRight + Mm(8);
                foreach (ViewSchedule vs in scheds)
                {
                    ScheduleSheetInstance si = ScheduleSheetInstance.Create(doc, sheet.Id, vs.Id, new XYZ(x, y, 0));
                    doc.Regenerate();
                    BoundingBoxXYZ bb = si.get_BoundingBox(sheet);
                    if (bb == null) continue;
                    double w = bb.Max.X - bb.Min.X, h = bb.Max.Y - bb.Min.Y;
                    double px = Math.Max(x, right - w);
                    si.Point = new XYZ(px + (si.Point.X - bb.Min.X), y + (si.Point.Y - bb.Max.Y), 0);
                    y -= h + Mm(6);
                    sb.AppendLine("  байрлуулав «" + vs.Name + "» " + BbGeom.ToMm(w).ToString("0") + "×" + BbGeom.ToMm(h).ToString("0") + " мм" + (px < x + Mm(1) && x + w > right ? " — хуудасны ирмэгээс гарч байна" : ""));
                }
                // 4) Хуудасны нэр ба хоосон хуудас
                try
                {
                    string n = plans[0].Name;
                    sheet.Name = n.Replace("ДООД ҮЕИЙН", "ДООД, ДЭЭД ҮЕИЙН");
                }
                catch { }
                foreach (long sid in emptied)
                {
                    ViewSheet es = doc.GetElement(new ElementId(sid)) as ViewSheet;
                    if (es != null && es.GetAllViewports().Count == 0) { sb.AppendLine("  хоосон хуудас " + es.SheetNumber + " устгав"); doc.Delete(es.Id); }
                }
                sb.AppendLine(dry ? "dry " + t.RollBack() : "commit " + t.Commit());
            }
            return sb.ToString();
        }
    }
}
