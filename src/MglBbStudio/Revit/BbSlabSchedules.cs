using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилтын материалын түүврийн хуудас (GATEWAY A 7-4, 7-8, 7-12 …: «‹түвшин› ТҮВШНИЙ ХУЧИЛТЫН МАТЕРИАЛЫН ТҮҮВЭР»; хэрэглэгч 2026-11-18:
    /// «хучилтуудыг дугаарлаад түүврийг зас»).  Төслийн «401.ББ.ХУЧИЛТ.АРМАТУР», «403 … ХЭСГИЙН ТОДОРХОЙЛОЛТ», «402 … БЕТОН» загвараас хуулж,
    /// шүүлтүүрийг давхрын «Бүлэглэл» (арматур) ба хавтан бүрийн Mark (бетон)-д тааруулна.  Өндөр түүврийг хэсэглэж зэрэгцүүлнэ.
    /// </summary>
    internal static class BbSlabSchedules
    {
        /// <summary>Нэг давхрын (эсвэл нэг тэмдэгтэй хавтангийн) түүврүүд: 401, 403 (бүлэглэлээр), 402 (тэмдэг бүрээр).</summary>
        public static List<ViewSchedule> Ensure(Document doc, string group, IList<string> marks, string suffix, StringBuilder sb)
        {
            var res = new List<ViewSchedule>();
            var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate).ToList();
            foreach (string pre in new[] { "401.", "403.", "402." })
            {
                ViewSchedule src = all.Where(v => (v.Name ?? "").StartsWith(pre, StringComparison.Ordinal) && v.Name.IndexOf("ХУЧИЛТ", StringComparison.Ordinal) >= 0 && v.Name.IndexOf('/') < 0)
                    .OrderBy(v => v.Name.Length).FirstOrDefault();
                if (src == null) { sb.AppendLine("  ! «" + pre + "…ХУЧИЛТ…» загвар алга"); continue; }
                foreach (string key in pre == "402." ? marks.Distinct().ToList() : new List<string> { suffix })
                {
                    string name = src.Name + " /" + key + "/";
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
                        string want = fn == BbRebarBuilder.GroupParam ? group : fn == "Mark" ? key : null;
                        if (want == null || f.GetStringValue() == want) continue;
                        f.SetValue(want);
                        d.SetFilter(i, f);
                    }
                    if (pre == "401.") SortByPosition(doc, vs, sb);
                    res.Add(vs);
                }
            }
            return res;
        }

        /// <summary>
        /// Арматурын түүврийг GATEWAY A-ийн «701 … /variable/» шиг позицийн дугаараар бүлэглэнэ: Partition (толгойтой) → «Арматур поз» → диаметр → Shape.
        /// Төслийн «401» загвар уртаар эрэмбэлдэг тул ташуу ирмэгийн хувьсах урттай олонлогийн саваа бүр тусдаа мөр болж (77.70-д 362 мөр), бүгд
        /// нэг позицийн дугаартай гардаг байв (хэрэглэгч 2026-11-18: «хучилтуудыг дугаарлаад түүврийг зас»).
        /// </summary>
        static void SortByPosition(Document doc, ViewSchedule vs, StringBuilder sb)
        {
            try
            {
                ScheduleDefinition d = vs.Definition;
                Func<string, ScheduleField> F = name =>
                {
                    for (int i = 0; i < d.GetFieldCount(); i++) if (d.GetField(i).GetName() == name) return d.GetField(i);
                    SchedulableField sf = d.GetSchedulableFields().FirstOrDefault(x => x.GetName(doc) == name);
                    if (sf == null) return null;
                    ScheduleField nf = d.AddField(sf);
                    nf.IsHidden = true;
                    return nf;
                };
                // Нэг позицид хэд хэдэн урт (хувьсах урттай олонлог) байвал «7130 ... 7230» гэж хязгаараар (GATEWAY A-ийн талбарын тохиргоо) — «<varies>» биш.
                foreach (string nm in new[] { "Арматурын урт", "Нэгж жин, кг" })
                {
                    for (int i = 0; i < d.GetFieldCount(); i++)
                    {
                        ScheduleField sf0 = d.GetField(i);
                        if (sf0.GetName() != nm) continue;
                        try { if (sf0.DisplayType != ScheduleFieldDisplayType.MinMax) sf0.DisplayType = ScheduleFieldDisplayType.MinMax; } catch { }
                    }
                }
                ScheduleField part = F("Partition"), pos = F(BbRebarPos.Param), dia = F("Арматурын Диаметр") ?? F("Bar Diameter"), shape = F("Shape");
                if (part == null || pos == null) { sb.AppendLine("  ! «" + vs.Name + "»: Partition / позицийн талбар алга — эрэмбэ хэвээр"); return; }
                var want = new List<ScheduleField> { part, pos };
                if (dia != null) want.Add(dia);
                if (shape != null) want.Add(shape);
                bool same = d.GetSortGroupFieldCount() == want.Count;
                for (int i = 0; same && i < want.Count; i++) if (d.GetSortGroupField(i).FieldId != want[i].FieldId) same = false;
                if (same) return;
                d.ClearSortGroupFields();
                for (int i = 0; i < want.Count; i++)
                {
                    var g = new ScheduleSortGroupField(want[i].FieldId, ScheduleSortOrder.Ascending);
                    if (i == 0) g.ShowHeader = true;
                    d.AddSortGroupField(g);
                }
            }
            catch (Exception ex) { sb.AppendLine("  ! «" + vs.Name + "»: эрэмбэ — " + ex.Message.Split((char)10)[0]); }
        }

        /// <summary>Түвшний тэмдэгтэй хавтангуудын давхрын түүврийн хуудас.  Өөрийн Transaction.</summary>
        public static string RunLevel(Document doc, string levelName, BbStandard std, bool dry)
        {
            var sb = new StringBuilder();
            Floor seed = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>()
                .Where(f => (doc.GetElement(f.LevelId) as Level)?.Name == levelName && BbPlates.IsLevelMark(BbGeom.Mark(f))).OrderByDescending(BbGeom.RebarCount).FirstOrDefault();
            if (seed == null) return levelName + ": түвшний тэмдэгтэй хучилт алга";
            BbSlabLevel sl = BbPlates.SlabLevelMarks(doc, seed);
            List<string> marks = sl.Floors.Select(f => BbGeom.Mark(f).Trim()).Distinct().ToList();
            // Бүлэглэл: арматурт бодитоор байгаа утга (үгүй бол дүрмийн нэр).
            string group = sl.Floors.SelectMany(f => BbBeamRebarGen.RebarsOf(doc, f)).Select(r => r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString()).Where(x => !string.IsNullOrEmpty(x))
                .GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? BbSlabRebarGen.LevelGroup(doc, seed);
            string title = sl.LevelText + " ТҮВШНИЙ ХУЧИЛТЫН МАТЕРИАЛЫН ТҮҮВЭР";
            sb.AppendLine(title + " — бүлэглэл «" + group + "», тэмдэг " + string.Join(", ", marks));
            var issues = new List<BbIssue>(); var notes = new List<string>();
            using (var t = new Transaction(doc, "MGL ББ: хучилтын түүврийн хуудас"))
            {
                t.Start();
                BbFrameSectionFix.Quiet(t);
                foreach (ViewSheet old in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => s.Name == title).ToList())
                {
                    sb.AppendLine("  хуучин хуудас " + old.SheetNumber + " устгав");
                    doc.Delete(old.Id);
                }
                string key = marks.OrderBy(m => m, StringComparer.Ordinal).Last();
                int gi = (group ?? "").IndexOf('/');
                if (gi >= 0) key = group.Substring(gi).Trim('/');
                List<ViewSchedule> scheds = Ensure(doc, group, marks, key, sb);
                doc.Regenerate();
                // Хуудаснууд дамжин зүүнээс баруун тийш: өндөр түүврийг (арматур, хэсгийн тодорхойлолт) хуудасны өндрөөр хэсэглэж, багтахгүй болмогц
                // дараагийн хуудас.  Жижиг (бетон) түүврүүд сүүлийн баганад дээрээс доош.
                var sheets = new List<ViewSheet>();
                double mm = 1 / 304.8, left = 0, right = 0, top = 0, avail = 0, cursor = 0, colY = 0, colW = 0;
                Func<bool> NewSheet = () =>
                {
                    ViewSheet ns = BbSheets.ScheduleSheet(doc, sl.LevelText, BbMemberKind.Slab, std, issues);
                    if (ns == null) return false;
                    try { ns.Name = title; } catch { }
                    sheets.Add(ns);
                    doc.Regenerate();
                    BoundingBoxXYZ tb = null;
                    foreach (Element e in new FilteredElementCollector(doc, ns.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType()) { tb = e.get_BoundingBox(ns); if (tb != null) break; }
                    double x0 = tb != null ? tb.Min.X : -594 * mm, x1 = tb != null ? tb.Max.X : 0, y0 = tb != null ? tb.Min.Y : 0, y1 = tb != null ? tb.Max.Y : 420 * mm;
                    left = x0 + 25 * mm; right = x1 - 10 * mm; top = y1 - 15 * mm; avail = top - (y0 + 54 * mm);
                    cursor = left; colY = top; colW = 0;
                    return true;
                };
                if (!NewSheet()) { t.RollBack(); return sb.AppendLine("  ! хуудас үүссэнгүй: " + string.Join(" | ", issues.Select(q => q.Problem))).ToString(); }
                int n = 0;
                double gap = 4 * mm;
                foreach (ViewSchedule vs in scheds)
                {
                    try { for (int guard = 0; guard < 60 && vs.IsSplit() && vs.GetSegmentCount() > 1; guard++) vs.MergeSegments(0, 1); } catch { }
                    foreach (ScheduleSheetInstance old in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(q => q.ScheduleId == vs.Id).ToList()) doc.Delete(old.Id);
                    ScheduleSheetInstance whole = ScheduleSheetInstance.Create(doc, sheets[sheets.Count - 1].Id, vs.Id, new XYZ(left, top, 0));
                    doc.Regenerate();
                    BoundingBoxXYZ wb = whole.get_BoundingBox(sheets[sheets.Count - 1]);
                    if (wb == null) { doc.Delete(whole.Id); sb.AppendLine("  ! «" + vs.Name + "» хэмжээ уншигдсангүй"); continue; }
                    double w = wb.Max.X - wb.Min.X, h = wb.Max.Y - wb.Min.Y;
                    if (h <= avail)
                    {
                        // Жижиг: одоогийн баганад дээрээс доош; багана дүүрвэл / өргөн нь багтахгүй бол дараагийн багана, хуудас.
                        if (colY - h < top - avail - mm) { cursor += colW + gap; colY = top; colW = 0; }
                        if (cursor + w > right) { doc.Delete(whole.Id); if (!NewSheet()) break; whole = ScheduleSheetInstance.Create(doc, sheets[sheets.Count - 1].Id, vs.Id, new XYZ(left, top, 0)); doc.Regenerate(); wb = whole.get_BoundingBox(sheets[sheets.Count - 1]); }
                        whole.Point = new XYZ(whole.Point.X + (cursor - wb.Min.X), whole.Point.Y + (colY - wb.Max.Y), 0);
                        colY -= h + gap; colW = Math.Max(colW, w);
                        n++;
                        continue;
                    }
                    doc.Delete(whole.Id);
                    if (colW > 0) { cursor += colW + gap; colY = top; colW = 0; }
                    bool ok = false;
                    for (int parts = Math.Max(2, (int)Math.Ceiling(h / (avail * 0.9))); parts <= 40 && !ok; parts++)
                    {
                        try { for (int guard = 0; guard < 60 && vs.IsSplit() && vs.GetSegmentCount() > 1; guard++) vs.MergeSegments(0, 1); } catch { }
                        vs.Split(parts);
                        doc.Regenerate();
                        int segs = vs.GetSegmentCount();
                        var made = new List<ScheduleSheetInstance>();
                        int sheet0 = sheets.Count;
                        double cur0 = cursor;
                        bool tooTall = false;
                        for (int k = 0; k < segs && !tooTall; k++)
                        {
                            ScheduleSheetInstance si = ScheduleSheetInstance.Create(doc, sheets[sheets.Count - 1].Id, vs.Id, new XYZ(left, top, 0), k);
                            doc.Regenerate();
                            BoundingBoxXYZ bx = si.get_BoundingBox(sheets[sheets.Count - 1]);
                            double sw = bx.Max.X - bx.Min.X, sh = bx.Max.Y - bx.Min.Y;
                            if (sh > avail + mm) { doc.Delete(si.Id); tooTall = true; break; }
                            if (cursor + sw > right)
                            {
                                doc.Delete(si.Id);
                                if (!NewSheet()) { tooTall = true; break; }
                                si = ScheduleSheetInstance.Create(doc, sheets[sheets.Count - 1].Id, vs.Id, new XYZ(left, top, 0), k);
                                doc.Regenerate();
                                bx = si.get_BoundingBox(sheets[sheets.Count - 1]);
                            }
                            si.Point = new XYZ(si.Point.X + (cursor - bx.Min.X), si.Point.Y + (top - bx.Max.Y), 0);
                            cursor += sw + gap;
                            made.Add(si);
                        }
                        if (!tooTall) { ok = true; n++; sb.AppendLine("  «" + vs.Name + "» " + segs + " хэсэг"); break; }
                        // Дахин оролдоно: энэ оролдлогын хэсгүүд ба шинээр нээсэн хуудсуудыг буцаана.
                        foreach (ScheduleSheetInstance q in made) { try { doc.Delete(q.Id); } catch { } }
                        while (sheets.Count > sheet0) { try { doc.Delete(sheets[sheets.Count - 1].Id); } catch { } sheets.RemoveAt(sheets.Count - 1); }
                        cursor = cur0;
                    }
                    if (!ok) sb.AppendLine("  ! «" + vs.Name + "» хуудсанд багтсангүй");
                }
                foreach (ViewSheet sx in sheets) sb.AppendLine("  sheet " + sx.SheetNumber + " «" + sx.Name + "»");
                sb.AppendLine("  түүвэр " + n + " / " + scheds.Count);
                foreach (string nn in notes) sb.AppendLine("  note " + nn);
                sb.AppendLine(dry ? "dry " + t.RollBack() : "commit " + t.Commit());
            }
            return sb.ToString();
        }
    }
}
