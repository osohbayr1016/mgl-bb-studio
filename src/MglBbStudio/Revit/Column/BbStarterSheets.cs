using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хавтан суурийн БАГАНЫН ГАРГАЛГАА (БГ-n)-г хуудсанд GATEWAY A блокийн 2-18 … 2-23 хуудасны загвараар байрлуулна (хэрэглэгч 2026-11-16, хэмжсэн):
    /// A2 хуудсанд 3 БГ, багана бүр ≈ 189.6 мм өргөн (x0 = 20 / 209.8 / 399.4 мм, хүрээний зүүн доод булангаас):
    ///   · дэлгээс «БАГАНЫН ГАРГАЛГАА БГ-n …» (1:50) дээд хэсэгт — төв (x0 + 74, 319), viewport «Гарчиг - Доогуур зураас»;
    ///   · огтлол «БГ-n S 1» (1:25) түүний доор — төв (x0 + 62, 190), viewport «Гарчиг - Огтлол»;
    ///   · түүвэр «101 … БГ-n ГАРГАЛГАА» доод ирмэг 44.8 мм-т, «106 … НЭГДСЭН БГ-n» (x0, 46.5)-д, «105 … ХЭСГИЙН ТОДОРХОЙЛОЛТ БГ-n» 101-ийн баруун
    ///     ирмэгтэй тэгшилж, 101-ийн дээд ирмэгээс 2 мм доороос дээш;
    ///   · баганын хооронд босоо зааг шугам; хуудасны нэр «ХАВТАН СУУРИЙН БАГАНЫН ГАРГАЛГАА БГ-a, БГ-b, БГ-c».
    /// Одоо байгаа «… БАГАНЫН ГАРГАЛГАА БГ-…» хуудсуудыг дахин ашиглана (түүвэр, зааг шугамыг шинэ байрлалд), дутвал ижил хүрээтэй шинэ хуудас.
    /// ⚠️ Нээлттэй Transaction ДОТОР.
    /// </summary>
    internal static class BbStarterSheets
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public sealed class Result
        {
            public readonly List<string> Sheets = new List<string>();
            public readonly List<string> Notes = new List<string>();
            public readonly List<long> SheetIds = new List<long>();
            public int Views, Schedules;
        }

        sealed class Bg
        {
            public int N;
            public View Elev, Sec;
            public ViewSchedule S101, S105, S106;
        }

        static readonly double[] X0 = { 20, 209.8, 399.4 };

        public static Result Layout(Document doc, bool dry)
        {
            var res = new Result();
            // ── БГ-үүд.
            var bgs = new SortedDictionary<int, Bg>();
            Func<int, Bg> at = n => { if (!bgs.TryGetValue(n, out Bg b)) bgs[n] = b = new Bg { N = n }; return b; };
            var rxElev = new Regex(@"^БАГАНЫН ГАРГАЛГАА БГ-(\d+)(\s|$)");
            var rxSec = new Regex(@"^БГ-(\d+)\s*S\s*\d*$");
            var rxAny = new Regex(@"БГ-(\d+)(?!\d)");
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && !(x is ViewSheet) && !(x is ViewSchedule) && !(x is View3D)))
            {
                string nm = v.Name ?? "";
                Match m = rxElev.Match(nm);
                if (m.Success) { Bg b = at(int.Parse(m.Groups[1].Value)); if (b.Elev == null || nm.Length < b.Elev.Name.Length) b.Elev = v; continue; }
                m = rxSec.Match(nm);
                if (m.Success) { Bg b = at(int.Parse(m.Groups[1].Value)); if (b.Sec == null || string.CompareOrdinal(nm, b.Sec.Name) < 0) b.Sec = v; }
            }
            // Түүвэр: хуудсанд аль хэдийн тавигдсан нь давуу, эс бөгөөс богино нэртэй нь.
            var placedSched = new HashSet<long>(new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Select(i => i.ScheduleId.Value));
            foreach (ViewSchedule s in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(x => !x.IsTemplate && !x.IsTitleblockRevisionSchedule)
                .OrderBy(x => placedSched.Contains(x.Id.Value) ? 0 : 1).ThenBy(x => (x.Name ?? "").Length))
            {
                string nm = s.Name ?? "";
                if (nm.IndexOf("ББ.СУУРЬ", StringComparison.Ordinal) < 0) continue;
                Match m = rxAny.Match(nm);
                if (!m.Success) continue;
                int n = int.Parse(m.Groups[1].Value);
                if (!bgs.ContainsKey(n)) continue;
                Bg b = bgs[n];
                string t = nm.TrimStart();
                if (t.StartsWith("101", StringComparison.Ordinal)) { if (b.S101 == null) b.S101 = s; }
                else if (t.StartsWith("105", StringComparison.Ordinal)) { if (b.S105 == null) b.S105 = s; }
                else if (t.StartsWith("106", StringComparison.Ordinal)) { if (b.S106 == null) b.S106 = s; }
            }
            var list = bgs.Values.Where(b => b.Elev != null || b.Sec != null).ToList();
            if (list.Count == 0) { res.Notes.Add("«БАГАНЫН ГАРГАЛГАА БГ-n …» дэлгээс / «БГ-n S 1» огтлол олдсонгүй."); return res; }

            // ── Одоо байгаа БГ-ийн хуудсууд (нэрээр), дугаараар эрэмбэлсэн.
            var old = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Where(s => (s.Name ?? "").IndexOf("БАГАНЫН ГАРГАЛГАА БГ-", StringComparison.Ordinal) >= 0).OrderBy(s => SheetKey(s.SheetNumber)).ToList();
            int need = (list.Count + 2) / 3;
            for (int si = 0; si < need; si++)
            {
                var part = list.Skip(si * 3).Take(3).ToList();
                string name = "ХАВТАН СУУРИЙН БАГАНЫН ГАРГАЛГАА " + string.Join(", ", part.Select(b => "БГ-" + b.N));
                res.Sheets.Add((si < old.Count ? old[si].SheetNumber : "шинэ") + " «" + name + "»: " + string.Join("; ", part.Select(b => "БГ-" + b.N + " дэлгээс " + (b.Elev != null ? "✓" : "—") + " огтлол " + (b.Sec != null ? "✓" : "—") +
                    " түүвэр " + new[] { b.S101, b.S105, b.S106 }.Count(x => x != null) + "/3")));
            }
            if (dry) return res;

            // Эдгээр хуудаснаас БГ-ийн түүврийн тавилт, БГ-ийн харагдацын viewport, зааг шугамыг авна (шинэ байрлалд дахин тавина).
            var bgSched = new HashSet<long>(list.SelectMany(b => new[] { b.S101, b.S105, b.S106 }).Where(x => x != null).Select(x => x.Id.Value));
            var bgViews = new HashSet<long>(list.SelectMany(b => new[] { b.Elev, b.Sec }).Where(x => x != null).Select(x => x.Id.Value));
            ElementId lineStyle = null;
            var carry = new List<KeyValuePair<int, ElementId>>();      // БГ-ийн дугаар → бусад (3D) харагдац, тэр БГ-ийн хуудсанд дахин тавина
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().ToList())
            {
                bool mine = old.Any(o => o.Id == sh.Id);
                foreach (ScheduleSheetInstance i in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().ToList())
                    if (bgSched.Contains(i.ScheduleId.Value)) doc.Delete(i.Id);
                foreach (ElementId vid in sh.GetAllViewports().ToList())
                {
                    if (!(doc.GetElement(vid) is Viewport vp)) continue;
                    if (bgViews.Contains(vp.ViewId.Value)) { doc.Delete(vid); continue; }
                    if (!mine) continue;
                    Match m = rxAny.Match(doc.GetElement(vp.ViewId)?.Name ?? "");
                    if (m.Success) { carry.Add(new KeyValuePair<int, ElementId>(int.Parse(m.Groups[1].Value), vp.ViewId)); doc.Delete(vid); }
                }
                if (!mine) continue;
                foreach (CurveElement ce in new FilteredElementCollector(doc).OwnedByView(sh.Id).OfClass(typeof(CurveElement)).Cast<CurveElement>().ToList())
                {
                    if (lineStyle == null) lineStyle = ce.LineStyle?.Id;
                    doc.Delete(ce.Id);
                }
            }
            doc.Regenerate();

            ElementId vpElev = VpType(doc, "Гарчиг - Доогуур зураас"), vpSec = VpType(doc, "Гарчиг - Огтлол"), vpFree = VpType(doc, "Гарчиг - Доогуур зураас масштабгүй");
            ElementId tbId = null;
            ViewSheet proto = old.FirstOrDefault();
            if (proto != null) tbId = new FilteredElementCollector(doc, proto.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault()?.Symbol.Id;
            if (tbId == null) tbId = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().FirstOrDefault(s => s.Name.IndexOf("A2", StringComparison.Ordinal) >= 0)?.Id;
            for (int si = 0; si < need; si++)
            {
                var part = list.Skip(si * 3).Take(3).ToList();
                ViewSheet sh;
                if (si < old.Count) sh = old[si];
                else
                {
                    if (tbId == null) { res.Notes.Add("Хуудасны хүрээ олдсонгүй — БГ-" + part[0].N + "… хуудас үүсээгүй."); break; }
                    sh = ViewSheet.Create(doc, tbId);
                    doc.Regenerate();
                    BbTitleBlockApply.Apply(doc, sh, BbTitleBlockFlags.Foundation);   // алтан дүрэм rebarRule.SheetTitleBlockFlags
                    // Дугаар: сүүлийн БГ хуудасны дараагийн чөлөөт («2-22» → «2-22.1») — дараагийн хуудсуудын дугаарыг хөндөхгүй.
                    string baseNo = (si > 0 && res.SheetIds.Count > 0 ? (doc.GetElement(new ElementId(res.SheetIds[res.SheetIds.Count - 1])) as ViewSheet)?.SheetNumber : null) ?? "2-0";
                    var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => x.Id != sh.Id).Select(x => x.SheetNumber));
                    string root = baseNo.Split('.')[0];
                    for (int k = 1; k < 50; k++) { string cand = root + "." + k; if (!taken.Contains(cand)) { try { sh.SheetNumber = cand; } catch { } break; } }
                    if (proto != null)
                        foreach (Parameter q in proto.Parameters.Cast<Parameter>().Where(q => q.StorageType == StorageType.String && !q.IsReadOnly && !string.IsNullOrEmpty(q.AsString())))
                        {
                            if (q.Id.Value == (long)BuiltInParameter.SHEET_NUMBER || q.Id.Value == (long)BuiltInParameter.SHEET_NAME) continue;
                            try { Parameter t = sh.get_Parameter(q.Definition); if (t != null && !t.IsReadOnly) t.Set(q.AsString()); } catch { }
                        }
                    res.Notes.Add("Шинэ хуудас «" + sh.SheetNumber + "» үүсгэв (дараагийн хуудсуудын дугаарыг өөрчлөөгүй).");
                }
                try { sh.Name = "ХАВТАН СУУРИЙН БАГАНЫН ГАРГАЛГАА " + string.Join(", ", part.Select(b => "БГ-" + b.N)); } catch { }
                doc.Regenerate();
                FamilyInstance tb = new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault();
                BoundingBoxXYZ tbb = tb?.get_BoundingBox(sh);
                double ox = tbb?.Min.X ?? 0, oy = tbb?.Min.Y ?? 0;
                Func<double, double, XYZ> P = (x, y) => new XYZ(ox + Ft(x), oy + Ft(y), 0);
                int no = 0;
                for (int k = 0; k < part.Count; k++)
                {
                    Bg b = part[k];
                    double x0 = X0[k];
                    // Түүвэр.
                    double top101 = 98.8, right101 = x0 + 190;
                    if (b.S101 != null)
                    {
                        ScheduleSheetInstance i = ScheduleSheetInstance.Create(doc, sh.Id, b.S101.Id, P(x0, 100));
                        doc.Regenerate();
                        BoundingBoxXYZ bb = i.get_BoundingBox(sh);
                        if (bb != null)
                        {
                            // Доод ирмэг 44.8 мм-т.
                            ElementTransformUtils.MoveElement(doc, i.Id, new XYZ(0, oy + Ft(44.8) - bb.Min.Y, 0));
                            doc.Regenerate();
                            bb = i.get_BoundingBox(sh);
                            top101 = Mm(bb.Max.Y - oy); right101 = Mm(bb.Max.X - ox);
                        }
                        res.Schedules++;
                    }
                    if (b.S106 != null) { ScheduleSheetInstance.Create(doc, sh.Id, b.S106.Id, P(x0, 46.5)); res.Schedules++; }
                    if (b.S105 != null)
                    {
                        ScheduleSheetInstance i = ScheduleSheetInstance.Create(doc, sh.Id, b.S105.Id, P(x0 + 148.3, top101 + 80));
                        doc.Regenerate();
                        BoundingBoxXYZ bb = i.get_BoundingBox(sh);
                        if (bb != null) ElementTransformUtils.MoveElement(doc, i.Id, new XYZ(ox + Ft(right101) - bb.Max.X, oy + Ft(top101 - 2) - bb.Min.Y, 0));
                        res.Schedules++;
                    }
                    // Огтлол (дугаар 1, 2, 3), дэлгээс (11, 12, 13) — A блокийн дугаарлалт.  Гарчиг харагдацын ДЭЭР, голлуулж (A: crop-ын дээд ирмэгээс ≈ 16.5 мм).
                    double hE = b.Elev != null ? CropMm(b.Elev)[1] : 112, hS = b.Sec != null ? CropMm(b.Sec)[1] : 46;
                    double cyE = Math.Min(319, 383 - hE / 2);
                    double cyS = Math.Min(190, cyE - hE / 2 - 22 - hS / 2);
                    if (b.Sec != null)
                    {
                        Viewport vp = Place(doc, sh, b.Sec, P(x0 + 62, cyS), vpSec, (k + 1).ToString(), res);
                        if (vp != null) { res.Views++; Label(doc, vp, ox + Ft(x0 + 62 - 21.5), oy + Ft(cyS + hS / 2 + 17)); }
                    }
                    if (b.Elev != null)
                    {
                        Viewport vp = Place(doc, sh, b.Elev, P(x0 + 74, cyE), vpElev, (11 + k).ToString(), res);
                        if (vp != null)
                        {
                            res.Views++;
                            double len = 110;
                            try { len = Math.Min(140, Math.Max(40, Mm(vp.LabelLineLength))); } catch { }
                            Label(doc, vp, ox + Ft(Math.Max(x0 + 2, x0 + 74 - len / 2)), oy + Ft(Math.Min(399, cyE + hE / 2 + 16.5)));
                        }
                    }
                    no++;
                }
                // Энэ хуудасны БГ-д хамаарах бусад харагдац (3D «ХАРАГДАХ БАЙДАЛ»): сул баганад.
                int free = part.Count;
                foreach (var kv in carry.Where(c => part.Any(b => b.N == c.Key)).ToList())
                {
                    if (free >= 3) { res.Notes.Add("«" + doc.GetElement(kv.Value)?.Name + "» хуудсанд зайгүй — тавиагүй (Project Browser-т хэвээр)."); continue; }
                    if (doc.GetElement(kv.Value) is View cv)
                    {
                        // Сул хэсгийн голд (үлдсэн бүх баганын өргөнөөр), гарчиг доор нь голлуулж.
                        double cx = (X0[free] + 586) / 2;
                        Viewport vp = Place(doc, sh, cv, P(cx, 235), vpFree, (21 + free).ToString(), res);
                        if (vp != null)
                        {
                            res.Views++;
                            double len = 110;
                            try { len = Math.Min(160, Math.Max(40, Mm(vp.LabelLineLength))); } catch { }
                            Outline bo = vp.GetBoxOutline();
                            Label(doc, vp, ox + Ft(cx - len / 2), Math.Max(oy + Ft(62), bo.MinimumPoint.Y - Ft(6)));
                            free = 3;
                        }
                    }
                    carry.Remove(kv);
                }
                // Зааг шугам: баганын хооронд.
                for (int k = 1; k < part.Count + (free > part.Count ? 1 : 0) && k < 3; k++)
                {
                    try
                    {
                        DetailCurve dc = doc.Create.NewDetailCurve(sh, Line.CreateBound(P(X0[k] - 2.1, 38.9), P(X0[k] - 2.1, 414)));
                        if (lineStyle != null && doc.GetElement(lineStyle) is GraphicsStyle gs) dc.LineStyle = gs;
                    }
                    catch (Exception ex) { res.Notes.Add(sh.SheetNumber + ": зааг шугам — " + ex.Message.Split((char)10)[0]); }
                }
                res.SheetIds.Add(sh.Id.Value);
            }
            foreach (var kv in carry) res.Notes.Add("«" + doc.GetElement(kv.Value)?.Name + "» хуудаснаас авсан боловч дахин тавиагүй (БГ-" + kv.Key + " хуудас алга).");
            // Илүүдсэн хуучин хуудас (хоосон болсон) үлдвэл мэдэгдэнэ — устгахгүй.
            foreach (ViewSheet extra in old.Skip(need)) res.Notes.Add("Хуудас «" + extra.SheetNumber + " " + extra.Name + "» хэрэггүй болсон байж магадгүй — устгаагүй.");
            return res;
        }

        /// <summary>Crop-ын хэмжээ цаасан дээр (мм): өргөн, өндөр.</summary>
        static double[] CropMm(View v)
        {
            try { BoundingBoxXYZ cb = v.CropBox; double sc = Math.Max(1, v.Scale); return new[] { Mm(cb.Max.X - cb.Min.X) / sc, Mm(cb.Max.Y - cb.Min.Y) / sc }; }
            catch { return new[] { 60.0, 110.0 }; }
        }

        /// <summary>Viewport-ын гарчгийн зүүн үзүүрийг хуудасны (x, y) цэгт (фут).</summary>
        static void Label(Document doc, Viewport vp, double x, double y)
        {
            try
            {
                doc.Regenerate();
                Outline bo = vp.GetBoxOutline();
                vp.LabelOffset = new XYZ(x - bo.MinimumPoint.X, y - bo.MinimumPoint.Y, 0);
            }
            catch { }
        }

        /// <summary>
        /// Баганын гаргалгааны СӨРӨГ түүвэр («… БГ-k … / Нийт хэмжээ сөрөг/» — инженер нэг БГ-д хийсэн; хэрэглэгч 2026-11-16) -ийг бусад бүх БГ-д:
        /// эх түүврийг хуулбарлаж, нэр ба шүүлтүүрийн «БГ-k»-г «БГ-n» болгоно; хуудсан дээрх ижил төрлийн (101 / 106) энгийн түүврийг шинээр нь
        /// (ижил байрлалд, доод зүүн булангаар) солино.  Байгаа сөрөг түүврийг дахин үүсгэхгүй.  ⚠️ Нээлттэй Transaction ДОТОР.
        /// </summary>
        public static Result NegativeSchedules(Document doc, bool dry)
        {
            var res = new Result();
            var rxAny = new Regex(@"БГ-(\d+)(?!\d)");
            const string negMark = "сөрөг";
            var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                .Where(x => !x.IsTemplate && !x.IsTitleblockRevisionSchedule && (x.Name ?? "").IndexOf("ББ.СУУРЬ", StringComparison.Ordinal) >= 0 && rxAny.IsMatch(x.Name)).ToList();
            Func<ViewSchedule, string> kind = s => { string t = s.Name.TrimStart(); return t.Length >= 3 ? t.Substring(0, 3) : t; };
            Func<ViewSchedule, int> num = s => int.Parse(rxAny.Match(s.Name).Groups[1].Value);
            Func<ViewSchedule, bool> neg = s => s.Name.IndexOf(negMark, StringComparison.OrdinalIgnoreCase) >= 0;
            var placed = new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(i => !i.IsTitleblockRevisionSchedule).ToList();
            // Зөвхөн дэлгээсийн харагдацтай БГ (загварт template-ээс үлдсэн БГ-8 … түүврийг тооцохгүй).
            var rxElev = new Regex(@"^БАГАНЫН ГАРГАЛГАА БГ-(\d+)(\s|$)");
            var elevOf = new Dictionary<int, View>();
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && !(x is ViewSheet) && !(x is ViewSchedule) && !(x is View3D)))
            {
                Match m = rxElev.Match(v.Name ?? "");
                if (m.Success && !elevOf.ContainsKey(int.Parse(m.Groups[1].Value))) elevOf[int.Parse(m.Groups[1].Value)] = v;
            }
            var bgNums = new SortedSet<int>(elevOf.Keys);
            // БГ бүрийн хуудас ба багана (дэлгээсийн viewport-ын байрлалаар).
            var where = new Dictionary<int, KeyValuePair<ViewSheet, int>>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                var onSheet = new List<KeyValuePair<int, double>>();
                foreach (ElementId vid in sh.GetAllViewports())
                    if (doc.GetElement(vid) is Viewport vp)
                        foreach (var kv in elevOf) if (kv.Value.Id == vp.ViewId) onSheet.Add(new KeyValuePair<int, double>(kv.Key, vp.GetBoxCenter().X));
                int col = 0;
                foreach (var kv in onSheet.OrderBy(x => x.Value)) where[kv.Key] = new KeyValuePair<ViewSheet, int>(sh, Math.Min(2, col++));
            }
            foreach (var st in placed.Where(i => doc.GetElement(i.ScheduleId) is ViewSchedule q && (q.Name ?? "").IndexOf("ББ.СУУРЬ", StringComparison.Ordinal) >= 0 && rxAny.IsMatch(q.Name)).GroupBy(i => (doc.GetElement(i.OwnerViewId) as ViewSheet)?.SheetNumber ?? "?").OrderBy(x => x.Key))
                res.Sheets.Add("хуудас " + st.Key + " дээр одоо: " + string.Join(" | ", st.Select(i => doc.GetElement(i.ScheduleId).Name)));
            foreach (var g in all.Where(neg).GroupBy(kind).OrderBy(g => g.Key))
            {
                // Эх: хуудсанд тавигдсан сөрөг түүвэр давуу, эс бөгөөс хамгийн бага дугаартай.
                ViewSchedule src = g.OrderBy(s => placed.Any(i => i.ScheduleId == s.Id) ? 0 : 1).ThenBy(num).First();
                int k = num(src);
                var srcFilters = new List<string>();
                ScheduleDefinition sd = src.Definition;
                bool hasToken = false;
                for (int i = 0; i < sd.GetFilterCount(); i++)
                {
                    ScheduleFilter f = sd.GetFilter(i);
                    string fname = ""; try { fname = sd.GetField(f.FieldId).GetName(); } catch { }
                    srcFilters.Add(fname + " " + f.FilterType + " " + (f.IsStringValue ? "«" + f.GetStringValue() + "»" : f.IsIntegerValue ? f.GetIntegerValue().ToString() : "?"));
                    if (f.IsStringValue && rxAny.IsMatch(f.GetStringValue() ?? "")) hasToken = true;
                }
                res.Sheets.Add("эх " + g.Key + ": «" + src.Name + "»  шүүлтүүр: " + string.Join("; ", srcFilters));
                if (!hasToken) { res.Notes.Add("«" + src.Name + "»: шүүлтүүрт «БГ-" + k + "» алга — бусад БГ-д автоматаар хувиргаж чадахгүй."); continue; }
                foreach (int n in bgNums)
                {
                    ViewSchedule have = g.FirstOrDefault(s => num(s) == n);
                    string what = "БГ-" + n + " " + g.Key + ": ";
                    if (have == null)
                    {
                        string newName = rxAny.Replace(src.Name, "БГ-" + n, 1);
                        what += "үүсгэх «" + newName + "»";
                        if (!dry)
                        {
                            have = doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSchedule;
                            try { have.Name = BbGeom.UniqueViewName(doc, newName); } catch { }
                            ScheduleDefinition nd = have.Definition;
                            for (int i = 0; i < nd.GetFilterCount(); i++)
                            {
                                ScheduleFilter f = nd.GetFilter(i);
                                if (!f.IsStringValue) continue;
                                string val = f.GetStringValue() ?? "";
                                if (!rxAny.IsMatch(val)) continue;
                                f.SetValue(rxAny.Replace(val, "БГ-" + n));
                                nd.SetFilter(i, f);
                            }
                            res.Views++;
                        }
                    }
                    else what += "байгаа «" + have.Name + "»";
                    // Хуудсан дээрх ижил төрөл, ижил БГ-ийн ЭНГИЙН түүврийг солино.
                    foreach (ScheduleSheetInstance inst in placed.ToList())
                    {
                        if (!(doc.GetElement(inst.ScheduleId) is ViewSchedule ps) || neg(ps) || !rxAny.IsMatch(ps.Name ?? "") || ps.Name.IndexOf("ББ.СУУРЬ", StringComparison.Ordinal) < 0) continue;
                        if (kind(ps) != g.Key || num(ps) != n) continue;
                        ViewSheet sh = doc.GetElement(inst.OwnerViewId) as ViewSheet;
                        what += "; хуудас " + sh?.SheetNumber + "-д «" + ps.Name + "»-ийн оронд тавих";
                        if (dry || have == null || sh == null) continue;
                        BoundingBoxXYZ ob = inst.get_BoundingBox(sh);
                        XYZ pt = inst.Point;
                        doc.Delete(inst.Id);
                        placed.Remove(inst);
                        ScheduleSheetInstance ni = ScheduleSheetInstance.Create(doc, sh.Id, have.Id, pt);
                        doc.Regenerate();
                        BoundingBoxXYZ nb = ni.get_BoundingBox(sh);
                        if (ob != null && nb != null) ElementTransformUtils.MoveElement(doc, ni.Id, new XYZ(ob.Min.X - nb.Min.X, ob.Min.Y - nb.Min.Y, 0));
                        res.Schedules++;
                        if (!res.SheetIds.Contains(sh.Id.Value)) res.SheetIds.Add(sh.Id.Value);
                    }
                    // Хуудсан дээр энэ БГ-ийн энэ төрлийн түүвэр огт байхгүй бол: эх түүврийн тавилттай ижил байрлалд, өөрийн баганад.
                    bool onAnySheet = placed.Any(i => doc.GetElement(i.ScheduleId) is ViewSchedule q && q.Name.IndexOf("ББ.СУУРЬ", StringComparison.Ordinal) >= 0 && rxAny.IsMatch(q.Name) && kind(q) == g.Key && num(q) == n)
                        || (have != null && new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Any(i => i.ScheduleId == have.Id));
                    if (!onAnySheet && where.TryGetValue(n, out KeyValuePair<ViewSheet, int> at))
                    {
                        ScheduleSheetInstance srcInst = placed.FirstOrDefault(i => i.ScheduleId == src.Id);
                        what += "; хуудас " + at.Key.SheetNumber + "-ийн " + (at.Value + 1) + "-р баганад тавих";
                        if (!dry && have != null)
                        {
                            FamilyInstance tb = new FilteredElementCollector(doc, at.Key.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault();
                            BoundingBoxXYZ tbb = tb?.get_BoundingBox(at.Key);
                            double ox = tbb?.Min.X ?? 0, oy = tbb?.Min.Y ?? 0;
                            // Эхийн доод зүүн булан өөрийн хүрээ ба баганаас хэдэн мм-т байгааг авна; байхгүй бол A блокийн утга (x0; 101 доод ирмэг 44.8, 106 нь 38.9).
                            double relX = 0 - 2.1, botY = g.Key == "106" ? 38.9 : 44.8;
                            if (srcInst != null && doc.GetElement(srcInst.OwnerViewId) is ViewSheet ssh && where.TryGetValue(k, out KeyValuePair<ViewSheet, int> sat))
                            {
                                FamilyInstance stb = new FilteredElementCollector(doc, ssh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault();
                                BoundingBoxXYZ stbb = stb?.get_BoundingBox(ssh), sb = srcInst.get_BoundingBox(ssh);
                                if (stbb != null && sb != null) { relX = Mm(sb.Min.X - stbb.Min.X) - X0[sat.Value]; botY = Mm(sb.Min.Y - stbb.Min.Y); }
                            }
                            ScheduleSheetInstance ni = ScheduleSheetInstance.Create(doc, at.Key.Id, have.Id, new XYZ(ox + Ft(X0[at.Value] + relX), oy + Ft(botY + 60), 0));
                            doc.Regenerate();
                            BoundingBoxXYZ nb = ni.get_BoundingBox(at.Key);
                            if (nb != null) ElementTransformUtils.MoveElement(doc, ni.Id, new XYZ(ox + Ft(X0[at.Value] + relX) - nb.Min.X, oy + Ft(botY) - nb.Min.Y, 0));
                            res.Schedules++;
                            if (!res.SheetIds.Contains(at.Key.Id.Value)) res.SheetIds.Add(at.Key.Id.Value);
                        }
                    }
                    res.Sheets.Add(what);
                }
            }
            if (!all.Any(neg)) res.Notes.Add("«… БГ-n … сөрөг» нэртэй түүвэр олдсонгүй.");
            return res;
        }

        /// <summary>
        /// Сөрөг түүврийн тоо хэмжээ: «#Тоо ширхэг багц» (сөрөг түүврийн хуваагч — БГ-ийн тоо) хоосон БГ-ийн арматурт «# Тоо ширхэг»-ийн утгыг бичнэ
        /// (хэрэглэгч 2026-11-16: «тоо хэмжээг 2 аргаар өгсөн»; БГ-1-д хоёулаа 5).  Бөглөгдсөн утгыг хөндөхгүй.  ⚠️ Нээлттэй Transaction ДОТОР.
        /// </summary>
        public static Result FillSetCount(Document doc, bool dry)
        {
            var res = new Result();
            const string target = "#Тоо ширхэг багц", source = "# Тоо ширхэг";
            foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>()
                .GroupBy(r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").Where(x => x.Key.IndexOf("БАГАНЫН ГАРГАЛГАА БГ-", StringComparison.Ordinal) >= 0).OrderBy(x => x.Key))
            {
                int set = 0, had = 0, nosrc = 0;
                var vals = new SortedSet<string>();
                foreach (var r in g)
                {
                    Parameter t = r.LookupParameter(target), s = r.LookupParameter(source);
                    if (t == null || s == null) { nosrc++; continue; }
                    bool empty = !t.HasValue || (t.StorageType == StorageType.String ? string.IsNullOrEmpty(t.AsString()) : t.StorageType == StorageType.Integer ? t.AsInteger() == 0 : t.StorageType == StorageType.Double && Math.Abs(t.AsDouble()) < 1e-9);
                    if (!empty) { had++; continue; }
                    double sv = s.StorageType == StorageType.Integer ? s.AsInteger() : s.StorageType == StorageType.Double ? s.AsDouble() : double.TryParse((s.AsString() ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pv) ? pv : 0;
                    if (sv <= 0) { nosrc++; continue; }
                    vals.Add(sv.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
                    if (!dry && !t.IsReadOnly)
                    {
                        try
                        {
                            if (t.StorageType == StorageType.Integer) t.Set((int)Math.Round(sv));
                            else if (t.StorageType == StorageType.Double) t.Set(sv);
                            else t.Set(sv.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
                        }
                        catch { nosrc++; continue; }
                    }
                    set++;
                }
                res.Views += set;
                res.Sheets.Add(g.Key.Replace("БАГАНЫН ГАРГАЛГАА ", "").Replace(" АРМАТУРЧЛАЛ", "") + ": бичсэн " + set + " (утга " + string.Join("/", vals) + "), өмнө бөглөгдсөн " + had + (nosrc > 0 ? ", эх утгагүй " + nosrc : ""));
            }
            return res;
        }

        /// <summary>
        /// БГ-ийн хуудсыг яг тэнцүү гурван баганад: багана = (хүрээний өргөн − 25) / 3, зүүн хүрээнээс 20 мм-ээс.  101 / 106 түүврийн зүүн ирмэг баганын зүүн
        /// ирмэгт, 105 нь баганын баруун ирмэгт; босоо байрлал, 105–101-ийн зай = эхний БГ (инженерийн тавьсан)-ийнхээр; зааг шугам баганын хил дээр.
        /// Харагдацуудыг (дэлгээс, огтлол) хөндөхгүй.  ⚠️ Нээлттэй Transaction ДОТОР.
        /// </summary>
        public static Result AlignColumns(Document doc, bool dry)
        {
            var res = new Result();
            var rxAny = new Regex(@"БГ-(\d+)(?!\d)");
            var rxElev = new Regex(@"^БАГАНЫН ГАРГАЛГАА БГ-(\d+)(\s|$)");
            Func<string, string> kind = nm => { string t = nm.TrimStart(); return t.Length >= 3 ? t.Substring(0, 3) : t; };
            // Жишиг босоо байрлал: хамгийн бага дугаартай БГ-ийн тавилт (доод ирмэгүүд, мм, хүрээний доод ирмэгээс).
            double ref101 = double.NaN, ref106 = double.NaN, refGap = double.NaN;
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => (s.Name ?? "").IndexOf("БАГАНЫН ГАРГАЛГАА БГ-", StringComparison.Ordinal) >= 0).OrderBy(s => SheetKey(s.SheetNumber)).ToList();
            var plan = new List<object[]>();      // sheet, ox, oy, w, col->bg, instances
            foreach (ViewSheet sh in sheets)
            {
                FamilyInstance tb = new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault();
                BoundingBoxXYZ tbb = tb?.get_BoundingBox(sh);
                if (tbb == null) continue;
                double ox = tbb.Min.X, oy = tbb.Min.Y, w = (Mm(tbb.Max.X - tbb.Min.X) - 25) / 3;
                var cols = new List<KeyValuePair<int, double>>();
                foreach (ElementId vid in sh.GetAllViewports())
                    if (doc.GetElement(vid) is Viewport vp && doc.GetElement(vp.ViewId) is View vv && !(vv is View3D))
                    {
                        Match m = rxElev.Match(vv.Name ?? "");
                        if (m.Success) cols.Add(new KeyValuePair<int, double>(int.Parse(m.Groups[1].Value), vp.GetBoxCenter().X));
                    }
                var colOf = new Dictionary<int, int>();
                int ci = 0;
                foreach (var kv in cols.OrderBy(x => x.Value)) colOf[kv.Key] = Math.Min(2, ci++);
                var insts = new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>()
                    .Where(i => !i.IsTitleblockRevisionSchedule && doc.GetElement(i.ScheduleId) is ViewSchedule q && (q.Name ?? "").IndexOf("ББ.СУУРЬ", StringComparison.Ordinal) >= 0 && rxAny.IsMatch(q.Name)).ToList();
                plan.Add(new object[] { sh, ox, oy, w, colOf, insts });
                if (double.IsNaN(ref101) && colOf.Count > 0)
                {
                    int first = colOf.Keys.Min();
                    foreach (ScheduleSheetInstance i in insts)
                    {
                        string nm = doc.GetElement(i.ScheduleId).Name;
                        if (int.Parse(rxAny.Match(nm).Groups[1].Value) != first) continue;
                        BoundingBoxXYZ b = i.get_BoundingBox(sh);
                        if (b == null) continue;
                        if (kind(nm) == "101") ref101 = Mm(b.Min.Y - oy);
                        else if (kind(nm) == "106") ref106 = Mm(b.Min.Y - oy);
                    }
                    ScheduleSheetInstance a = insts.FirstOrDefault(i => kind(doc.GetElement(i.ScheduleId).Name) == "101" && int.Parse(rxAny.Match(doc.GetElement(i.ScheduleId).Name).Groups[1].Value) == first);
                    ScheduleSheetInstance c = insts.FirstOrDefault(i => kind(doc.GetElement(i.ScheduleId).Name) == "105" && int.Parse(rxAny.Match(doc.GetElement(i.ScheduleId).Name).Groups[1].Value) == first);
                    if (a != null && c != null && a.get_BoundingBox(sh) != null && c.get_BoundingBox(sh) != null) refGap = Mm(c.get_BoundingBox(sh).Min.Y - a.get_BoundingBox(sh).Max.Y);
                }
            }
            if (double.IsNaN(ref101)) ref101 = 44.8;
            if (double.IsNaN(ref106)) ref106 = 38.9;
            if (double.IsNaN(refGap)) refGap = -2;
            res.Notes.Add("жишиг: 101 доод ирмэг " + ref101.ToString("0.#") + " мм, 106 доод ирмэг " + ref106.ToString("0.#") + " мм, 105–101 зай " + refGap.ToString("0.#") + " мм");
            foreach (object[] it in plan)
            {
                var sh = (ViewSheet)it[0]; double ox = (double)it[1], oy = (double)it[2], w = (double)it[3];
                var colOf = (Dictionary<int, int>)it[4]; var insts = (List<ScheduleSheetInstance>)it[5];
                int moved = 0;
                var top101 = new Dictionary<int, double>();
                Action<ScheduleSheetInstance, double?, double?, double?> put = (i, left, right, bottom) =>
                {
                    BoundingBoxXYZ b = i.get_BoundingBox(sh);
                    if (b == null) return;
                    double dx = left.HasValue ? ox + Ft(left.Value) - b.Min.X : right.HasValue ? ox + Ft(right.Value) - b.Max.X : 0, dy = bottom.HasValue ? oy + Ft(bottom.Value) - b.Min.Y : 0;
                    if (Math.Abs(dx) < Ft(0.05) && Math.Abs(dy) < Ft(0.05)) return;
                    moved++;
                    if (!dry) { ElementTransformUtils.MoveElement(doc, i.Id, new XYZ(dx, dy, 0)); }
                };
                foreach (string kd in new[] { "101", "106", "105" })
                    foreach (ScheduleSheetInstance i in insts)
                    {
                        string nm = doc.GetElement(i.ScheduleId).Name;
                        if (kind(nm) != kd) continue;
                        int n = int.Parse(rxAny.Match(nm).Groups[1].Value);
                        if (!colOf.TryGetValue(n, out int k)) continue;
                        double colL = 20 + k * w, colR = 20 + (k + 1) * w;
                        if (kd == "101")
                        {
                            put(i, colL, null, ref101);
                            if (!dry) doc.Regenerate();
                            BoundingBoxXYZ b = i.get_BoundingBox(sh);
                            if (b != null) top101[n] = Mm(b.Max.Y - oy) + (dry ? ref101 - Mm(b.Min.Y - oy) : 0);
                        }
                        else if (kd == "106") put(i, colL, null, ref106);
                        else put(i, null, colR, top101.TryGetValue(n, out double tp) ? tp + refGap : (double?)null);
                    }
                // Зааг шугам: босоо шугамуудыг баганын хил рүү.
                var lines = new FilteredElementCollector(doc).OwnedByView(sh.Id).OfClass(typeof(CurveElement)).Cast<CurveElement>()
                    .Where(c => c.GeometryCurve is Line l && Math.Abs(l.Direction.Y) > 0.99 && l.Length > Ft(150)).OrderBy(c => c.GeometryCurve.GetEndPoint(0).X).ToList();
                int lm = 0;
                for (int j = 0; j < lines.Count && j < 2; j++)
                {
                    double want = ox + Ft(20 + (j + 1) * w), have = lines[j].GeometryCurve.GetEndPoint(0).X;
                    if (Math.Abs(want - have) < Ft(0.05)) continue;
                    lm++;
                    if (!dry) ElementTransformUtils.MoveElement(doc, lines[j].Id, new XYZ(want - have, 0, 0));
                }
                res.Schedules += moved;
                res.Sheets.Add(sh.SheetNumber + ": багана " + w.ToString("0.00") + " мм × 3; түүвэр " + moved + " зөөх, зааг шугам " + lm + " зөөх");
                res.SheetIds.Add(sh.Id.Value);
            }
            return res;
        }

        static Viewport Place(Document doc, ViewSheet sh, View v, XYZ centre, ElementId type, string number, Result res)
        {
            try
            {
                if (!Viewport.CanAddViewToSheet(doc, sh.Id, v.Id)) { res.Notes.Add("«" + v.Name + "» өөр хуудсанд байгаа тул тавьж чадсангүй."); return null; }
                Viewport vp = Viewport.Create(doc, sh.Id, v.Id, centre);
                if (vp == null) return null;
                if (type != null && type != ElementId.InvalidElementId) { try { vp.ChangeTypeId(type); } catch { } }
                doc.Regenerate();
                // Төвийг crop-ын (загварын хүрээ) төвөөр тааруулна — viewport-ын хүрээ тэмдэглэгээнээс болж тэгш бус.
                try
                {
                    IList<TransformWithBoundary> ts = v.GetModelToProjectionTransforms();
                    if (ts != null && ts.Count > 0 && v.CropBoxActive)
                    {
                        BoundingBoxXYZ cb = v.CropBox;
                        XYZ mid = cb.Transform.OfPoint((cb.Min + cb.Max) / 2);
                        XYZ pr = ts[0].GetModelToProjectionTransform().OfPoint(mid);
                        XYZ on = vp.GetProjectionToSheetTransform().OfPoint(new XYZ(pr.X, pr.Y, 0));
                        XYZ bc = vp.GetBoxCenter();
                        vp.SetBoxCenter(new XYZ(bc.X + centre.X - on.X, bc.Y + centre.Y - on.Y, bc.Z));
                    }
                }
                catch { }
                // Дугаар давхцвал Revit өөрөө өгсөн дугаараа үлдээнэ.
                try { vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(number); } catch { }
                return vp;
            }
            catch (Exception ex) { res.Notes.Add("«" + v.Name + "»: " + ex.Message.Split((char)10)[0]); return null; }
        }

        static ElementId VpType(Document doc, string name)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(ElementType)).Cast<ElementType>().FirstOrDefault(e => e.FamilyName == "Viewport" && e.Name == name)?.Id;
        }

        static double SheetKey(string number)
        {
            Match m = Regex.Match(number ?? "", @"(\d+)\D+(\d+)(?:\.(\d+))?");
            return m.Success ? int.Parse(m.Groups[1].Value) * 10000 + int.Parse(m.Groups[2].Value) + (m.Groups[3].Success ? int.Parse(m.Groups[3].Value) / 100.0 : 0) : 1e9;
        }
    }
}
