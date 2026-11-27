using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.Infra;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын ажлын зургийн хуудсыг GATEWAY A (261103, хуудас 4-2, 4-3)-ийн зохиомжоор дахин байрлуулна (хэрэглэгч 2026-11-17: «А блокын
    /// байрлуулсантай адил цэгцтэй хийгээрэй»): нэг хуудсанд 4 давхар (2 × 2 нүд, хооронд нь шугам); нүд бүрд зүүнээс — давхрын дэлгээс, түүний
    /// огтлолууд, баруун дээд буланд тэр БҮЛЭГЛЭЛИЙН «Хэсгийн тодорхойлолт», доор нь материалын түүвэр.  Бүлэглэл бүрийн түүвэр = тэмдгийн
    /// түүврийн хуулбар + «Бүлэглэл» шүүлтүүр.  Харагдац, тэмдэглэгээг хөндөхгүй — зөвхөн хуудас, viewport, түүврийн хуулбар.
    /// </summary>
    internal static class BbColumnSheetsA
    {
        private static double Mm(double mm) { return mm / 304.8; }

        public static string Run(Document doc, string mark, bool dry, bool dropStarter = false, string elevName = null, string elevVpType = null, string secVpType = null)
        {
            var sb = new StringBuilder();
            string elevPrefix = string.IsNullOrWhiteSpace(elevName) ? "БАГАНА " + mark + " АРМАТУРЧЛАЛ" : elevName.Trim();
            // ── дэлгээс (давхар бүрийн) ба огтлол: одоогийн хуудсуудаас
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Where(s => (s.Name ?? "").StartsWith(elevPrefix, StringComparison.Ordinal)).OrderBy(s => SheetOrder(s.SheetNumber)).ToList();
            // Зөвхөн ББ-ийн ҮҮСГЭСЭН дэлгээс / огтлол ба тэдгээрийг агуулсан хуудас (B блок, 2026-11-22: инженерийн гараар хийсэн «ДАЛД БАГАНА ДБ-6 АРМАТУРЧЛАЛ …»
            // хуудас, дэлгээс энэ зохиомжид холилдож, хуудас нь хоослогдох эрсдэлтэй байв).  «… ТҮҮВЭР» хуудас — ББ-ийн дэлгээсээс хойш үүссэн (Id их) бол л.
            sheets = sheets.Where(s => s.GetAllPlacedViews().Any(id => doc.GetElement(id) is View pv && !(pv is ViewSchedule) && BbAnnoStore.IsGenerated(pv))).ToList()
                .Concat(sheets.Where(s => s.GetAllPlacedViews().Count == 0 && (s.Name ?? "").IndexOf("ТҮҮВЭР", StringComparison.Ordinal) >= 0)).ToList();
            {
                long firstGen = sheets.SelectMany(s => s.GetAllPlacedViews()).Select(id => doc.GetElement(id) as View).Where(v => v != null && BbAnnoStore.IsGenerated(v)).Select(v => v.Id.Value).DefaultIfEmpty(long.MaxValue).Min();
                sheets = sheets.Where(s => s.GetAllPlacedViews().Count > 0 || s.Id.Value > firstGen).OrderBy(s => SheetOrder(s.SheetNumber)).ToList();
            }
            if (sheets.Count == 0) return mark + ": хуудас алга";
            var elevs = new List<View>();
            var secs = new List<View>();
            foreach (ViewSheet s in sheets)
                foreach (ElementId vid in s.GetAllPlacedViews())
                {
                    View v = doc.GetElement(vid) as View;
                    if (v == null || v is ViewSchedule || !BbAnnoStore.IsGenerated(v)) continue;
                    if ((v.Name ?? "").StartsWith(elevPrefix, StringComparison.Ordinal)) elevs.Add(v);
                    else if (v is ViewSection && Math.Abs(v.ViewDirection.Z) > 0.9) secs.Add(v);
                }
            elevs = elevs.OrderBy(v => v.Origin.Z).ToList();
            if (elevs.Count == 0) return mark + ": дэлгээс алга";

            // ── бүлэглэл (арматурын «Бүлэглэл» утга) — эзэн баганын ёроолын өндрөөр
            var groups = new List<KeyValuePair<double, string>>();
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string rp = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                if (rp != "БАГАНА " + mark && rp != BbHiddenColRebarGen.PartitionHead + mark) continue;     // далд багана: «ДАЛД БАГАНА …»
                string g = r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString() ?? "";
                if (g.Length == 0 || groups.Any(x => x.Value == g)) continue;
                Element host = doc.GetElement(r.GetHostId());
                BoundingBoxXYZ hb = host?.get_BoundingBox(null);
                // сууринд суулгасан багана: дэлгээс суурийн дээд нүүрээс эхэлдэг (BbColumns.EmbeddedBottom) — бүлэглэлийг мөн тэр өндрөөр тааруулна (GATEWAY B Б-8 B2).
                if (hb != null) groups.Add(new KeyValuePair<double, string>(host is FamilyInstance hfi ? BbColumns.EmbeddedBottom(doc, hfi, hb) : hb.Min.Z, g));
            }
            groups = groups.OrderBy(x => x.Key).ToList();
            sb.AppendLine(mark + ": дэлгээс " + elevs.Count + ", огтлол " + secs.Count + ", бүлэглэл " + groups.Count + ", хуудас " + sheets.Count);

            // дэлгээс k ↔ бүлэглэл: дэлгээсийн доод ирмэгт хамгийн ойр ёроолтой бүлэглэл
            var groupOf = new Dictionary<long, string>();
            foreach (View e in elevs)
            {
                BoundingBoxXYZ cb = e.CropBox;
                double zb = cb.Transform.OfPoint(cb.Min).Z;
                var best = groups.OrderBy(x => Math.Abs(x.Key - (zb + Mm(100)))).FirstOrDefault();
                if (best.Value != null && Math.Abs(best.Key - (zb + Mm(100))) < Mm(700)) groupOf[e.Id.Value] = best.Value;
            }
            // огтлол → дэлгээс (өндрөөр)
            var secsOf = elevs.ToDictionary(e => e.Id.Value, e => new List<View>());
            foreach (View s in secs)
            {
                double z = s.Origin.Z;
                View e = elevs.OrderBy(x => { BoundingBoxXYZ cb = x.CropBox; double a = cb.Transform.OfPoint(cb.Min).Z, b = cb.Transform.OfPoint(cb.Max).Z; return z < a ? a - z : z > b ? z - b : 0; })
                    .ThenBy(x => x.Origin.Z).First();
                // хоёр дэлгээсийн давхцсан бүсэд (дээд давхрын залгаас) байвал доод ёроол нь огтлолоос доош хамгийн ойр дэлгээс
                View lower = elevs.Where(x => x.CropBox.Transform.OfPoint(x.CropBox.Min).Z <= z).OrderByDescending(x => x.CropBox.Transform.OfPoint(x.CropBox.Min).Z).FirstOrDefault();
                secsOf[(lower ?? e).Id.Value].Add(s);
            }

            // ── тэмдгийн түүврүүд: арматур (201), хэсгийн тодорхойлолт (205)
            var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(x => !x.IsTemplate && BbSchedules.TokenIndex(x.Name ?? "", mark) >= 0).ToList();
            ViewSchedule sRebar = all.FirstOrDefault(x => x.Name.StartsWith("201.", StringComparison.Ordinal) && x.Name.IndexOf("/", StringComparison.Ordinal) < 0);
            ViewSchedule sShape = all.FirstOrDefault(x => x.Name.StartsWith("205.", StringComparison.Ordinal) && x.Name.IndexOf("/", StringComparison.Ordinal) < 0);
            sb.AppendLine("  түүвэр: " + (sRebar?.Name ?? "201 алга") + " · " + (sShape?.Name ?? "205 алга"));
            if (dry)
            {
                foreach (View e in elevs) sb.AppendLine("  " + e.Name + " → «" + (groupOf.TryGetValue(e.Id.Value, out string g) ? g : "?") + "» огтлол " + secsOf[e.Id.Value].Count);
                return sb.ToString();
            }

            using (var t = new Transaction(doc, "MGL ББ: баганын хуудас — A блокийн зохиомж " + mark))
            {
                t.Start();
                BbFrameSectionFix.Quiet(t);
                // 0) гаргалгааны огтлол (эхний дэлгээсийн хамгийн доод огтлол, хоёр ба түүнээс олон байвал) — хэрэглэгч 2026-11-17: шаардлагагүй
                if (dropStarter && secsOf[elevs[0].Id.Value].Count >= 2)
                {
                    View st = secsOf[elevs[0].Id.Value].OrderBy(v => v.Origin.Z).First();
                    secsOf[elevs[0].Id.Value].Remove(st);
                    secs.Remove(st);
                    sb.AppendLine("  гаргалгааны огтлол «" + st.Name + "» устлаа");
                    doc.Delete(st.Id);
                }
                // 1) хуудсуудыг хоослох (viewport, түүврийн тавилт, өмнөх хуваах шугам)
                var vpTypes = new Dictionary<long, ElementId>();
                foreach (ViewSheet s0 in sheets)
                    foreach (ElementId vpid in s0.GetAllViewports())
                        if (doc.GetElement(vpid) is Viewport vp0) vpTypes[vp0.ViewId.Value] = vp0.GetTypeId();
                foreach (ViewSheet s in sheets)
                {
                    var del = new List<ElementId>();
                    del.AddRange(s.GetAllViewports());
                    del.AddRange(new FilteredElementCollector(doc, s.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(x => !x.IsTitleblockRevisionSchedule).Select(x => x.Id));
                    del.AddRange(new FilteredElementCollector(doc, s.Id).OfClass(typeof(CurveElement)).Select(x => x.Id));
                    if (del.Count > 0) doc.Delete(del);
                }
                // 2) хуудсууд: зургийн хуудсуудыг дахин ашиглана (дутвал хоосон хуулбар), «ТҮҮВЭР» хуудсууд хэрэггүй болно.
                var draw = sheets.Where(s => s.Name.IndexOf("ТҮҮВЭР", StringComparison.Ordinal) < 0).ToList();
                var schedSheets = sheets.Where(s => s.Name.IndexOf("ТҮҮВЭР", StringComparison.Ordinal) >= 0).ToList();
                if (draw.Count == 0) { t.RollBack(); return sb.AppendLine("  зургийн хуудас алга").ToString(); }
                // булангийн хүснэгтийн төрлийг сүүлийн (шинэ) хуудасныхаар жигдэлнэ
                Func<ViewSheet, FamilyInstance> tbOf = sh => new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().FirstOrDefault();
                ElementId tbType = tbOf(draw.Last())?.GetTypeId();
                foreach (ViewSheet sh in draw) { FamilyInstance tb0 = tbOf(sh); if (tb0 != null && tbType != null && tb0.GetTypeId() != tbType) { try { tb0.ChangeTypeId(tbType); } catch { } } }
                doc.Regenerate();
                Func<int, ViewSheet> sheetAt = idx =>
                {
                    while (draw.Count <= idx) draw.Add(doc.GetElement(draw.Last().Duplicate(SheetDuplicateOption.DuplicateEmptySheet)) as ViewSheet);
                    return draw[idx];
                };
                ElementId vtElev = VpType(doc, string.IsNullOrEmpty(elevVpType) ? "Гарчиг - Доогуур зураас" : elevVpType), vtSec = VpType(doc, string.IsNullOrEmpty(secVpType) ? "Гарчиг - Огтлол" : secVpType) ?? vtElev;
                double pad = Mm(3), gap = Mm(4);
                bool kvDebug = false;
                int slot = 0, made = 0, wideCount = 0;
                var onSheet = new Dictionary<int, List<View>>();
                var rowWide = new Dictionary<int, bool>();   // sheet * 2 + row → бүтэн мөр
                foreach (View e in elevs)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        int si = slot / 4, row = (slot % 4) / 2, half = slot % 2;
                        ViewSheet sheet = sheetAt(si);
                        BoundingBoxXYZ tbb = tbOf(sheet)?.get_BoundingBox(sheet);
                        if (tbb == null) { sb.AppendLine("  ! " + sheet.SheetNumber + ": булангийн хүснэгт алга"); break; }
                        double X0 = tbb.Min.X + Mm(22), X1 = tbb.Max.X - Mm(7), Top = tbb.Max.Y - Mm(7), Y0 = tbb.Min.Y + Mm(62);
                        double cw = (X1 - X0) / 2, chh = (Top - Y0) / 2;
                        double ctop = Top - row * chh, cy0 = ctop - chh;
                        var created = new List<ElementId>();
                        // ── үүсгэж хэмжинэ
                        Viewport evp = null; BbSheets.Rect er = default(BbSheets.Rect);
                        if (Viewport.CanAddViewToSheet(doc, sheet.Id, e.Id))
                        {
                            evp = Viewport.Create(doc, sheet.Id, e.Id, XYZ.Zero);
                            if (vtElev != null) { try { evp.ChangeTypeId(vtElev); } catch { } }
                            created.Add(evp.Id);
                        }
                        var svps = new List<KeyValuePair<Viewport, View>>();
                        foreach (View sv in secsOf[e.Id.Value].OrderBy(v => v.Origin.Z))
                        {
                            if (!Viewport.CanAddViewToSheet(doc, sheet.Id, sv.Id)) continue;
                            Viewport vp = Viewport.Create(doc, sheet.Id, sv.Id, XYZ.Zero);
                            if (vtSec != null) { try { vp.ChangeTypeId(vtSec); } catch { } }
                            created.Add(vp.Id);
                            svps.Add(new KeyValuePair<Viewport, View>(vp, sv));
                        }
                        ScheduleSheetInstance im = null, ib = null;
                        if (groupOf.TryGetValue(e.Id.Value, out string grp))
                        {
                            ViewSchedule gm = sRebar == null ? null : ForGroup(doc, sRebar, mark, grp, sb);
                            ViewSchedule gb = sShape == null ? null : ForGroup(doc, sShape, mark, grp, sb);
                            if (gm != null) { im = ScheduleSheetInstance.Create(doc, sheet.Id, gm.Id, new XYZ(X0 + cw, cy0 + Mm(60), 0)); created.Add(im.Id); }
                            if (gb != null) { ib = ScheduleSheetInstance.Create(doc, sheet.Id, gb.Id, new XYZ(X0 + cw, ctop - Mm(5), 0)); created.Add(ib.Id); }
                        }
                        doc.Regenerate();
                        if (evp != null) er = BbSheets.Content(doc, evp, e);
                        var srs = svps.Select(x => BbSheets.Content(doc, x.Key, x.Value)).ToList();
                        BoundingBoxXYZ mb = im?.get_BoundingBox(sheet), bb = ib?.get_BoundingBox(sheet);
                        double mW = mb == null ? 0 : mb.Max.X - mb.Min.X - Mm(4.2), mH = mb == null ? 0 : mb.Max.Y - mb.Min.Y - Mm(4.2);
                        double bW = bb == null ? 0 : bb.Max.X - bb.Min.X - Mm(4.2), bH = bb == null ? 0 : bb.Max.Y - bb.Min.Y - Mm(4.2);
                        // огтлолын баганууд: материалын түүврийн дээрх өндөрт
                        double zoneH = chh - 2 * pad - mH - Mm(6);
                        var cols = new List<List<int>>();
                        double used = 0;
                        for (int q = 0; q < srs.Count; q++)
                        {
                            if (cols.Count == 0 || (used + srs[q].H > zoneH && cols.Last().Count > 0)) { cols.Add(new List<int>()); used = 0; }
                            cols.Last().Add(q);
                            used += srs[q].H + gap;
                        }
                        double secW = cols.Sum(c => c.Max(q => srs[q].W)) + Math.Max(0, cols.Count - 1) * gap;
                        double needW = pad + er.W + gap + secW + (bW > 0 ? gap + bW : 0) + pad;
                        bool tall = bH + mH + Mm(3) > chh - Mm(2);
                        bool wide = needW > cw + Mm(10) || tall;
                        if (kvDebug) sb.AppendLine("    · " + e.Name + ": needW " + Math.Round(needW * 304.8) + " cw " + Math.Round(cw * 304.8) + " elev " + Math.Round(er.W * 304.8) + " sec " + Math.Round(secW * 304.8) + " bend " + Math.Round(bW * 304.8) + "x" + Math.Round(bH * 304.8) + " mat " + Math.Round(mW * 304.8) + "x" + Math.Round(mH * 304.8) + " chh " + Math.Round(chh * 304.8) + (wide ? " WIDE" : ""));
                        if (wide && half == 1)
                        {
                            // баруун хагаст багтахгүй — дараагийн мөрийн эхэнд бүтэн мөрөөр
                            doc.Delete(created);
                            slot++;
                            continue;
                        }
                        double cx0 = wide ? X0 : X0 + half * cw, cx1 = wide ? X1 : cx0 + cw;
                        // ── байрлуулна
                        double x = cx0 + pad;
                        if (evp != null) { Move(evp, er, x, ctop - pad); x += er.W + gap; }
                        double bLeft = cx1;
                        if (ib != null && bb != null)
                        {
                            double dx = (cx1 - Mm(1)) - (bb.Max.X - Mm(2.1)), dy = (ctop - Mm(1)) - (bb.Max.Y - Mm(2.1));
                            ib.Point = new XYZ(ib.Point.X + dx, ib.Point.Y + dy, 0);
                            bLeft = cx1 - Mm(1) - bW;
                        }
                        double mTop = cy0;
                        if (im != null && mb != null)
                        {
                            // хэсгийн тодорхойлолт өндөр бол материалын түүврийг түүний зүүн талд
                            double right = tall ? bLeft - Mm(3) : cx1 - Mm(1);
                            double dx = right - (mb.Max.X - Mm(2.1)), dy = (cy0 + Mm(1)) - (mb.Min.Y + Mm(2.1));
                            im.Point = new XYZ(im.Point.X + dx, im.Point.Y + dy, 0);
                            mTop = cy0 + Mm(1) + mH;
                            if (right - mW < x - Mm(1)) sb.AppendLine("  ⚠ " + sheet.SheetNumber + " «" + e.Name + "»: материалын түүвэр дэлгээстэй давхцаж магадгүй");
                        }
                        double zoneBottom = mTop + Mm(6);
                        foreach (List<int> c in cols)
                        {
                            double sy = ctop - pad;
                            foreach (int q in c)
                            {
                                Move(svps[q].Key, srs[q], x, sy);
                                if (sy - srs[q].H < zoneBottom - Mm(1)) sb.AppendLine("  ⚠ " + sheet.SheetNumber + " «" + svps[q].Value.Name + "»: огтлол материалын түүвэртэй давхцаж магадгүй");
                                sy -= srs[q].H + gap;
                            }
                            x += c.Max(q => srs[q].W) + gap;
                        }
                        if (x - gap > bLeft - Mm(1)) sb.AppendLine("  ⚠ " + sheet.SheetNumber + " «" + e.Name + "»: огтлол хэсгийн тодорхойлолттой давхцаж магадгүй");
                        if (!onSheet.TryGetValue(si, out List<View> lst)) onSheet[si] = lst = new List<View>();
                        lst.Add(e);
                        rowWide[si * 2 + row] = wide;
                        if (wide) { wideCount++; slot += 2 - half; } else slot++;
                        made++;
                        break;
                    }
                }
                // 3) хуваах шугам, хуудасны нэр, илүү хуудас
                int usedSheets = onSheet.Count == 0 ? 1 : onSheet.Keys.Max() + 1;
                for (int si = 0; si < usedSheets && si < draw.Count; si++)
                {
                    ViewSheet sheet = draw[si];
                    BoundingBoxXYZ tbb = tbOf(sheet)?.get_BoundingBox(sheet);
                    if (tbb == null) continue;
                    double X0 = tbb.Min.X + Mm(22), X1 = tbb.Max.X - Mm(7), Top = tbb.Max.Y - Mm(7), Y0 = tbb.Min.Y + Mm(62);
                    double cw = (X1 - X0) / 2, chh = (Top - Y0) / 2;
                    try
                    {
                        doc.Create.NewDetailCurve(sheet, Line.CreateBound(new XYZ(X0, Y0 + chh, 0), new XYZ(X1, Y0 + chh, 0)));
                        doc.Create.NewDetailCurve(sheet, Line.CreateBound(new XYZ(X0, Y0, 0), new XYZ(X1, Y0, 0)));
                        for (int row = 0; row < 2; row++)
                            if (rowWide.TryGetValue(si * 2 + row, out bool w) && !w)
                                doc.Create.NewDetailCurve(sheet, Line.CreateBound(new XYZ(X0 + cw, Top - row * chh - chh, 0), new XYZ(X0 + cw, Top - row * chh, 0)));
                    }
                    catch { }
                    if (onSheet.TryGetValue(si, out List<View> four) && four.Count > 0)
                    {
                        try
                        {
                            string a = Range(four.First().Name, 0), b = Range(four.Last().Name, 1);
                            if (a.Length > 0 && b.Length > 0) sheet.Name = elevPrefix + " /" + a + " ÷ " + b + "/";
                        }
                        catch { }
                    }
                }
                var extra = draw.Skip(usedSheets).Select(s => s.Id).Concat(schedSheets.Select(s => s.Id)).ToList();
                draw = draw.Take(usedSheets).ToList();
                if (extra.Count > 0) doc.Delete(extra);
                // огтлолын дугаар ба нэр: тэмдгийн хэмжээнд доороос дээш 1, 2, 3 … («ОГТЛОЛ n - n», харагдац «Б-1 S n»)
                try
                {
                    var ordered = elevs.SelectMany(ev => secsOf[ev.Id.Value].OrderBy(v => v.Origin.Z)).ToList();
                    var vpOf = new Dictionary<long, Viewport>();
                    foreach (ViewSheet sh in draw)
                        foreach (ElementId vpid in sh.GetAllViewports())
                            if (doc.GetElement(vpid) is Viewport vp1) vpOf[vp1.ViewId.Value] = vp1;
                    int tmp = 0;
                    foreach (Viewport vp1 in vpOf.Values) { try { vp1.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set("~" + (++tmp)); } catch { } }
                    for (int q = 0; q < ordered.Count; q++) { try { ordered[q].Name = "~colA-" + mark + "-" + q; } catch { } }
                    for (int q = 0; q < ordered.Count; q++)
                    {
                        if (vpOf.TryGetValue(ordered[q].Id.Value, out Viewport vp1)) { try { vp1.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set((q + 1).ToString()); } catch { } }
                        try { ordered[q].Name = BbGeom.UniqueViewName(doc, mark + " S " + (q + 1)); } catch { }
                    }
                    int en = 100;
                    foreach (View ev in elevs) if (vpOf.TryGetValue(ev.Id.Value, out Viewport vp1)) { try { vp1.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set((++en).ToString()); } catch { } }
                }
                catch (Exception ex) { sb.AppendLine("  ! огтлолын дугаарлалт: " + ex.Message); }
                // хуудасны дугаар: эхний хуудасны дугаараас дараалуулна (хуулбар хуудас «4-4 (1)» гэх мэт нэр авдаг)
                try
                {
                    string first = draw[0].SheetNumber; int dash = first.LastIndexOf('-');
                    if (dash > 0 && int.TryParse(first.Substring(dash + 1), out int n0))
                    {
                        string pre = first.Substring(0, dash + 1);
                        var others = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !draw.Any(dd => dd.Id == x.Id)).Select(x => x.SheetNumber), StringComparer.Ordinal);
                        for (int q = 0; q < draw.Count; q++) draw[q].SheetNumber = "tmp-colA-" + mark + "-" + q;
                        int nn = n0;
                        foreach (ViewSheet sh in draw) { while (others.Contains(pre + nn)) nn++; sh.SheetNumber = pre + nn; others.Add(pre + nn); }
                    }
                }
                catch { }
                if (wideCount > 0) sb.AppendLine("  бүтэн мөр авсан давхар " + wideCount);
                sb.AppendLine("  нүд " + made + ", хуудас " + draw.Count + (extra.Count > 0 ? " (илүү " + extra.Count + " хуудас устсан)" : "") + " commit " + t.Commit()
                    + (BbFrameSectionFix.RollBackOnError.Last.Count > 0 ? " errors: " + string.Join(" | ", BbFrameSectionFix.RollBackOnError.Last.Take(3)) : ""));
            }
            return sb.ToString();
        }

        /// <summary>
        /// «Хэсгийн тодорхойлолт» (205) түүвэрт шулуун арматур (хэлбэр «00») харагдахгүй — Shape ≠ 00 шүүлтүүр (хэрэглэгч 2026-11-17:
        /// «Хэсгийн тодорхойлолтонд 00 буюу шулуун арматурыг харагдуулахгүй, filter дээр shape 00 харагдахгүй болго»).
        /// </summary>
        private static void HideStraight(Document doc, ViewSchedule vs, StringBuilder sb)
        {
            if (!(vs.Name ?? "").StartsWith("205.", StringComparison.Ordinal)) return;
            try
            {
                Element shape = new FilteredElementCollector(doc).OfClass(typeof(RebarShape)).FirstOrDefault(x => x.Name == "00");
                if (shape == null) return;
                ScheduleDefinition d = vs.Definition;
                ScheduleFieldId fid = null;
                for (int i = 0; i < d.GetFieldCount(); i++) if (d.GetField(i).ParameterId.Value == (long)BuiltInParameter.REBAR_SHAPE) fid = d.GetField(i).FieldId;
                if (fid == null)
                {
                    SchedulableField sf = d.GetSchedulableFields().FirstOrDefault(x => x.ParameterId.Value == (long)BuiltInParameter.REBAR_SHAPE);
                    if (sf == null) return;
                    ScheduleField f = d.AddField(sf);
                    f.IsHidden = true;
                    fid = f.FieldId;
                }
                for (int i = 0; i < d.GetFilterCount(); i++)
                {
                    ScheduleFilter f0 = d.GetFilter(i);
                    if (f0.FieldId == fid && f0.FilterType == ScheduleFilterType.NotEqual) return;   // аль хэдийн байгаа
                }
                d.AddFilter(new ScheduleFilter(fid, ScheduleFilterType.NotEqual, shape.Id));
            }
            catch (Exception ex) { sb.AppendLine("  ! «" + vs.Name + "»: шулуун арматурын шүүлтүүр — " + ex.Message); }
        }

        private static int SheetOrder(string no) { int i = no.LastIndexOf('-'); return int.TryParse(no.Substring(i + 1), out int k) ? k : int.MaxValue; }

        /// <summary>Дэлгээсийн нэрийн «/a ÷ b/»-ийн a (0) эсвэл b (1).</summary>
        private static string Range(string name, int part)
        {
            int i = name.IndexOf('/'), j = name.LastIndexOf('/');
            if (i < 0 || j <= i) return "";
            string[] p = name.Substring(i + 1, j - i - 1).Split('÷');
            return p.Length == 2 ? p[part].Trim() : "";
        }

        private static void Move(Viewport vp, BbSheets.Rect r, double x0, double top)
        {
            XYZ c = vp.GetBoxCenter();
            vp.SetBoxCenter(new XYZ(c.X + (x0 - r.X0), c.Y + (top - r.Y1), c.Z));
        }

        private static ElementId VpType(Document doc, string name)
        {
            Element e = new FilteredElementCollector(doc).OfClass(typeof(ElementType)).Cast<ElementType>().FirstOrDefault(x => x.FamilyName == "Viewport" && x.Name == name);
            return e?.Id;
        }

        /// <summary>Тэмдгийн түүврийн хуулбар + «Бүлэглэл» = <paramref name="group"/> шүүлтүүр; байгаа бол түүнийг.</summary>
        private static ViewSchedule ForGroup(Document doc, ViewSchedule src, string mark, string group, StringBuilder sb)
        {
            string tail = System.Text.RegularExpressions.Regex.Replace(group, @"\s+", " ");
            int k = tail.IndexOf('/');
            string name = src.Name + " " + (k >= 0 ? tail.Substring(k) : tail);
            ViewSchedule have = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(x => x.Name == name);
            if (have != null) { RetargetPartition(doc, have, group, sb); HideStraight(doc, have, sb); return have; }
            ViewSchedule vs = doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSchedule;
            try { vs.Name = name; } catch { }
            ScheduleDefinition d = vs.Definition;
            ScheduleFieldId fid = null;
            for (int i = 0; i < d.GetFieldCount(); i++) if (d.GetField(i).GetName() == BbRebarBuilder.GroupParam) fid = d.GetField(i).FieldId;
            if (fid == null)
            {
                SchedulableField sf = d.GetSchedulableFields().FirstOrDefault(x => x.GetName(doc) == BbRebarBuilder.GroupParam);
                if (sf == null) { sb.AppendLine("  ! «" + src.Name + "»: «Бүлэглэл» талбар нэмэгдэхгүй"); doc.Delete(vs.Id); return null; }
                ScheduleField f = d.AddField(sf);
                f.IsHidden = true;
                fid = f.FieldId;
            }
            d.AddFilter(new ScheduleFilter(fid, ScheduleFilterType.Equal, group));
            RetargetPartition(doc, vs, group, sb);
            HideStraight(doc, vs, sb);
            return vs;
        }

        /// <summary>
        /// Инженерийн түүврийг хуулахад Partition шүүлтүүр инженерийн нэрээр («БАГАНА Б-1-1 АРМАТУРЧЛАЛ») үлддэг — ББ-ийн Partition-д «АРМАТУРЧЛАЛ»
        /// үг ордоггүй тул түүвэр хоосон гарч байв (MODERN LIFE C, 2026-11-24).  Тухайн бүлэглэлийн ББ арматурын Partition руу солино.
        /// </summary>
        private static void RetargetPartition(Document doc, ViewSchedule vs, string group, StringBuilder sb)
        {
            try
            {
                string actual = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                    .Where(r => (r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString() ?? "").Trim() == group.Trim())
                    .Select(r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").FirstOrDefault(x => x.Length > 0);
                if (string.IsNullOrEmpty(actual)) return;
                ScheduleDefinition d = vs.Definition;
                ElementId pid = new ElementId(BuiltInParameter.NUMBER_PARTITION_PARAM);
                for (int i = 0; i < d.GetFilterCount(); i++)
                {
                    ScheduleFilter f = d.GetFilter(i);
                    ScheduleField fld = d.GetField(f.FieldId);
                    if (fld == null || fld.ParameterId != pid || !f.IsStringValue) continue;
                    string was = f.GetStringValue();
                    if (was == actual) continue;
                    f.SetValue(actual);
                    d.SetFilter(i, f);
                    sb.AppendLine("  «" + vs.Name + "»: Partition шүүлтүүр «" + was + "» → «" + actual + "»");
                }
            }
            catch (Exception ex) { sb.AppendLine("  ! «" + vs.Name + "»: Partition шүүлтүүр — " + ex.Message.Split((char)10)[0]); }
        }
    }
}
