using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// Баганын гаргалгааг (БГ-n) хэрэглэгчийн гараар хийсэн хуудасны загвараар байрлуулах (хэрэглэгч 2026-11-25, GATEWAY B: 2-19 дээр БГ-1…4,
    /// хуудсанд 4 БГ, 2×2).  bgsheetdump:src=2-19 — эх хуудас ба БГ-ийн харагдац / түүвэр (бичихгүй).
    /// bgsheetcopy:src=2-19;from=5;to=12[;commit=1] — эх хуудсыг (хүрээ, тайлбар, зааг шугам) хуулж, БГ-k-ийн байрлалд (k = эхний 4-ийн аль нь) шинэ
    /// БГ-ийн дэлгээс, огтлол, бусад харагдац, түүврийг яг тэр газар тавина.  Эх хуудсыг ХӨНДӨХГҮЙ.  БГ бүр тусдаа SubTransaction.
    /// </summary>
    internal static class GateBgSheets
    {
        static readonly Regex RxAny = new Regex(@"БГ-(\d+)(?!\d)");

        static int BgOf(string name)
        {
            Match m = RxAny.Match(name ?? "");
            return m.Success ? int.Parse(m.Groups[1].Value) : -1;
        }

        static string Mm(double ft) { return BbGeom.ToMm(ft).ToString("0.0"); }

        /// <summary>Харагдацын үүрэг: E = дэлгээс («БАГАНЫН ГАРГАЛГАА БГ-n»), S = огтлол («БГ-n S …»), бусад нь нэрээр.</summary>
        static string Role(View v)
        {
            string nm = v.Name ?? "";
            if (Regex.IsMatch(nm, @"^БАГАНЫН ГАРГАЛГАА БГ-\d+(\s|$)")) return "E";
            if (Regex.IsMatch(nm, @"^БГ-\d+\s*S\s*\d*$")) return "S";
            return "X:" + Regex.Replace(nm, @"БГ-\d+", "БГ-#");
        }

        static string SRole(ViewSchedule s)
        {
            return Regex.Replace((s.Name ?? "").Trim(), @"БГ-\d+(?!\d)", "БГ-#");
        }

        public static string Run(Document doc, string op, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string srcNo = kv.TryGetValue("src", out string s0) ? s0 : "2-19";
            ViewSheet src = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => x.SheetNumber == srcNo);
            if (src == null) return "хуудас алга: " + srcNo;
            // redo=2-20,2-21 — өмнө энэ хэрэгслээр үүсгэсэн хуудсыг устгаад дахин (зөвхөн нэрэнд «БГ-» бүхий, эх биш).
            if (op == "bgsheetcopy" && kv.TryGetValue("redo", out string redo) && kv.TryGetValue("commit", out string rc) && rc == "1")
                using (var tr0 = new Transaction(doc, "MGL ББ: БГ хуудас дахин"))
                {
                    tr0.Start();
                    foreach (string num in redo.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0 && x != srcNo))
                    {
                        ViewSheet old = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => x.SheetNumber == num);
                        if (old != null && (old.Name ?? "").Contains("БГ-")) { doc.Delete(old.Id); sb.AppendLine("устгав " + num); }
                    }
                    tr0.Commit();
                }

            // Эх хуудасны БГ-ийн элементүүд: үүрэг → (БГ, элемент).
            var srcVps = new List<Viewport>();
            foreach (ElementId id in src.GetAllViewports()) if (doc.GetElement(id) is Viewport vp) srcVps.Add(vp);
            var srcSch = new FilteredElementCollector(doc, src.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(i => !i.IsTitleblockRevisionSchedule).ToList();

            // Бүх БГ-ийн харагдац, түүвэр.
            var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .Where(v => !v.IsTemplate && !(v is ViewSheet) && !(v is ViewSchedule) && BgOf(v.Name) > 0).ToList();
            var scheds = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                .Where(s => !s.IsTemplate && !s.IsTitleblockRevisionSchedule && BgOf(s.Name) > 0).ToList();
            var onSheet = new Dictionary<long, string>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                foreach (ElementId vid in sh.GetAllPlacedViews()) onSheet[vid.Value] = sh.SheetNumber;
                foreach (ScheduleSheetInstance i in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                    onSheet[i.ScheduleId.Value] = sh.SheetNumber;
            }

            if (op == "bgsheetdump")
            {
                sb.AppendLine("SRC " + src.SheetNumber + " «" + src.Name + "»");
                foreach (Viewport vp in srcVps)
                {
                    View v = doc.GetElement(vp.ViewId) as View;
                    Outline o = vp.GetBoxOutline();
                    sb.AppendLine("  VP «" + v?.Name + "» bg " + BgOf(v?.Name) + " role " + (v == null ? "?" : Role(v)) + " type «" + doc.GetElement(vp.GetTypeId())?.Name + "» box "
                        + Mm(o.MinimumPoint.X) + "," + Mm(o.MinimumPoint.Y) + " .. " + Mm(o.MaximumPoint.X) + "," + Mm(o.MaximumPoint.Y) + " label " + Mm(vp.LabelOffset.X) + "," + Mm(vp.LabelOffset.Y)
                        + " title «" + v?.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString() + "» no " + vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString());
                }
                foreach (ScheduleSheetInstance i in srcSch)
                {
                    var s = doc.GetElement(i.ScheduleId) as ViewSchedule;
                    sb.AppendLine("  SCH «" + s?.Name + "» bg " + BgOf(s?.Name) + " pt " + Mm(i.Point.X) + "," + Mm(i.Point.Y));
                }
                foreach (var g in new FilteredElementCollector(doc).OwnedByView(src.Id).WhereElementIsNotElementType().ToElements()
                             .Where(e => !(e is Viewport) && !(e is ScheduleSheetInstance)).GroupBy(e => e.Category?.Name ?? e.GetType().Name))
                    sb.AppendLine("  OWN " + g.Key + " ×" + g.Count());
                sb.AppendLine("VIEWS");
                foreach (View v in views.OrderBy(v => BgOf(v.Name)).ThenBy(v => v.Name))
                    sb.AppendLine("  bg " + BgOf(v.Name) + " «" + v.Name + "» " + v.ViewType + " role " + Role(v) + " sheet " + (onSheet.TryGetValue(v.Id.Value, out string sn) ? sn : "-"));
                foreach (ViewSchedule s in scheds.OrderBy(s => BgOf(s.Name)).ThenBy(s => s.Name))
                    sb.AppendLine("  bg " + BgOf(s.Name) + " SCH «" + s.Name + "» sheet " + (onSheet.TryGetValue(s.Id.Value, out string sn) ? sn : "-"));
                return sb.ToString();
            }

            // ── bgsheetcopy
            int from = int.Parse(kv.TryGetValue("from", out string f) ? f : "5"), to = int.Parse(kv.TryGetValue("to", out string t) ? t : "12");
            bool commit = kv.TryGetValue("commit", out string c) && c == "1";
            var srcBgs = srcVps.Select(vp => BgOf(doc.GetElement(vp.ViewId)?.Name)).Concat(srcSch.Select(i => BgOf(doc.GetElement(i.ScheduleId)?.Name))).Where(n => n > 0).Distinct().OrderBy(n => n).ToList();
            int per = srcBgs.Count;
            if (per == 0) return "эх хуудсанд БГ алга";
            sb.AppendLine("эх " + src.SheetNumber + ": БГ " + string.Join(",", srcBgs) + " → хуудсанд " + per);
            var targets = Enumerable.Range(from, to - from + 1).ToList();
            var groups = targets.Select((n, i) => new { n, i }).GroupBy(x => x.i / per, x => x.n).Select(g => g.ToList()).ToList();

            using (var tr = new Transaction(doc, "MGL ББ: баганын гаргалгааг хуудсанд (" + src.SheetNumber + "-ийн загвараар)"))
            {
                tr.Start();
                FailureHandlingOptions fho = tr.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new MglBb.RevitSide.BbSwallowWarnings());
                tr.SetFailureHandlingOptions(fho);
                var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(x => x.SheetNumber));
                string prevNo = src.SheetNumber;
                foreach (List<int> grp in groups)
                {
                    ElementId newId = src.Duplicate(SheetDuplicateOption.DuplicateSheetWithDetailing);
                    var sh = (ViewSheet)doc.GetElement(newId);
                    // Хуулбарт ирсэн БГ-ийн түүвэр / харагдац (легенд г.м.) — шинээр тавина, эхийнхийг давхардуулахгүй.
                    foreach (ScheduleSheetInstance oi in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(i => !i.IsTitleblockRevisionSchedule && BgOf(doc.GetElement(i.ScheduleId)?.Name) > 0).ToList()) doc.Delete(oi.Id);
                    foreach (ElementId ov in sh.GetAllViewports().ToList()) if (BgOf(doc.GetElement((doc.GetElement(ov) as Viewport)?.ViewId ?? ElementId.InvalidElementId)?.Name) > 0) doc.Delete(ov);
                    // Дугаар: эхийн дараагийн чөлөөт («2-19» → «2-20», эзэлсэн бол «2-19.1» …) — бусад хуудасны дугаарыг хөндөхгүй.
                    string no = null;
                    string[] parts = prevNo.Split('-');
                    if (parts.Length == 2 && int.TryParse(parts[1], out int k0) && !prevNo.Contains("."))
                    {
                        string cand = parts[0] + "-" + (k0 + 1);
                        if (!taken.Contains(cand)) no = cand;
                    }
                    if (no == null) { string root = prevNo.Split('.')[0]; for (int k = 1; k < 50 && no == null; k++) if (!taken.Contains(root + "." + k)) no = root + "." + k; }
                    taken.Remove(sh.SheetNumber);
                    sh.SheetNumber = no; taken.Add(no); prevNo = no;
                    string nm = Regex.Replace(src.Name, @"БГ-\d+(,\s*БГ-\d+)*", string.Join(", ", grp.Select(n => "БГ-" + n)));
                    sh.Name = nm;
                    sb.AppendLine("ХУУДАС " + no + " «" + nm + "»");
                    for (int j = 0; j < grp.Count; j++)
                    {
                        int n = grp[j], tpl = srcBgs[j];
                        using (var st = new SubTransaction(doc))
                        {
                            st.Start();
                            try
                            {
                                var log = new List<string>();
                                // Эх БГ-ийн доод хил: түүний харагдац, түүврийн хамгийн доод ирмэг.
                                double limitY = double.MaxValue;
                                double upY = double.MinValue;
                                foreach (Viewport v0 in srcVps.Where(vp => BgOf(doc.GetElement(vp.ViewId)?.Name) == tpl))
                                {
                                    limitY = Math.Min(limitY, v0.GetBoxOutline().MinimumPoint.Y);
                                    // Гарчгийн дээд хил = эх БГ-ийн гарчгуудын хамгийн дээд ирмэг (хэрэглэгч зааг шугамаас доор тавьсан).
                                    try { upY = Math.Max(upY, v0.GetLabelOutline().MaximumPoint.Y); } catch { }
                                }
                                if (upY == double.MinValue) upY = double.MaxValue;
                                foreach (ScheduleSheetInstance ss0 in srcSch.Where(i => BgOf(doc.GetElement(i.ScheduleId)?.Name) == tpl)) { BoundingBoxXYZ b0 = ss0.get_BoundingBox(src); if (b0 != null) limitY = Math.Min(limitY, b0.Min.Y); }
                                foreach (Viewport svp in srcVps.Where(vp => BgOf(doc.GetElement(vp.ViewId)?.Name) == tpl))
                                {
                                    View sv = (View)doc.GetElement(svp.ViewId);
                                    string role = Role(sv);
                                    View tv = views.FirstOrDefault(v => BgOf(v.Name) == n && Role(v) == role && v.ViewType == sv.ViewType);
                                    if (tv == null) { log.Add(role + " алга"); continue; }
                                    if (onSheet.TryGetValue(tv.Id.Value, out string ws)) { log.Add("«" + tv.Name + "» аль хэдийн " + ws + "-д"); continue; }
                                    Outline so = svp.GetBoxOutline();
                                    Viewport nvp = Viewport.Create(doc, sh.Id, tv.Id, svp.GetBoxCenter());
                                    nvp.ChangeTypeId(svp.GetTypeId());
                                    doc.Regenerate();
                                    Outline no2 = nvp.GetBoxOutline();
                                    // Дэлгээс: зүүн ДЭЭД буланг таана; өндөр нь эхийн БГ-ийн доод хилээс (харагдац / түүврийн хамгийн доод ирмэг) хэтэрвэл
                                    // дээш түлхэнэ.  Огтлол: төвөөр.
                                    XYZ d = role == "E"
                                        ? new XYZ(so.MinimumPoint.X - no2.MinimumPoint.X, so.MaximumPoint.Y - no2.MaximumPoint.Y, 0)
                                        : svp.GetBoxCenter() - nvp.GetBoxCenter();
                                    if (role == "E" && no2.MinimumPoint.Y + d.Y < limitY) d = new XYZ(d.X, limitY - no2.MinimumPoint.Y, 0);
                                    nvp.SetBoxCenter(nvp.GetBoxCenter() + new XYZ(d.X, d.Y, 0));
                                    doc.Regenerate();
                                    // Гарчиг: эхийнх шиг харагдацын ДЭЭД ирмэгээс ижил зайд; хэвтээ — дэлгээс зүүн ирмэгээс, огтлол голоос.  Revit-ийн хэмжсэн
                                    // гарчгийн хүрээгээр (GetLabelOutline) — LabelOffset-ийн лавлах цэгээс хамаарахгүй.
                                    try
                                    {
                                        Outline sLab = svp.GetLabelOutline();
                                        for (int it = 0; it < 2; it++)
                                        {
                                            Outline nb = nvp.GetBoxOutline(), nLab = nvp.GetLabelOutline();
                                            double rx = role == "E" ? so.MinimumPoint.X : (so.MinimumPoint.X + so.MaximumPoint.X) / 2;
                                            double nx = role == "E" ? nb.MinimumPoint.X : (nb.MinimumPoint.X + nb.MaximumPoint.X) / 2;
                                            XYZ want = new XYZ(nx + (sLab.MinimumPoint.X - rx), nb.MaximumPoint.Y + (sLab.MinimumPoint.Y - so.MaximumPoint.Y), 0);
                                            // Эх БГ-ийн дээд хилээс (гарчиг, харагдац, түүврийн хамгийн дээд ирмэг) хэтрэхгүй — дээрх БГ / зааг шугамтай давхцахгүй.
                                            double labH = nLab.MaximumPoint.Y - nLab.MinimumPoint.Y;
                                            if (want.Y + labH > upY) want = new XYZ(want.X, upY - labH, 0);
                                            XYZ delta = want - new XYZ(nLab.MinimumPoint.X, nLab.MinimumPoint.Y, 0);
                                            if (delta.GetLength() < 1e-4) break;
                                            nvp.LabelOffset = nvp.LabelOffset + delta;
                                            doc.Regenerate();
                                        }
                                    }
                                    catch (Exception lex) { log.Add("гарчиг: " + lex.Message.Split('\n')[0]); }
                                    try { nvp.LabelLineLength = svp.LabelLineLength; } catch { }
                                    // Дугаар (D1…, 1 / 1' / 1* / 1") — эх байрлалынхтай ижил.
                                    try { nvp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(svp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString()); } catch { }
                                    onSheet[tv.Id.Value] = no;
                                    log.Add(role + " «" + tv.Name + "»");
                                }
                                foreach (ScheduleSheetInstance si in srcSch.Where(i => BgOf(doc.GetElement(i.ScheduleId)?.Name) == tpl))
                                {
                                    string role = SRole((ViewSchedule)doc.GetElement(si.ScheduleId));
                                    ViewSchedule ts = scheds.Where(s => BgOf(s.Name) == n && SRole(s) == role).OrderBy(s => onSheet.ContainsKey(s.Id.Value) ? 1 : 0).FirstOrDefault();
                                    if (ts == null) { log.Add("түүвэр «" + role + "» алга"); continue; }
                                    ScheduleSheetInstance ni = ScheduleSheetInstance.Create(doc, sh.Id, ts.Id, si.Point);
                                    try { ni.Rotation = si.Rotation; } catch { }
                                    // «101» (материалын хүснэгт): ДООД ирмэгийг таана — мөр олон бол дээшээ ургана, доорх «106» (нийт)-тэй давхцахгүй.
                                    if (role.StartsWith("101", StringComparison.Ordinal))
                                    {
                                        doc.Regenerate();
                                        BoundingBoxXYZ sb0 = si.get_BoundingBox(src), nb0 = ni.get_BoundingBox(sh);
                                        if (sb0 != null && nb0 != null)
                                        {
                                            double up = (nb0.Max.Y - nb0.Min.Y) - (sb0.Max.Y - sb0.Min.Y);
                                            if (Math.Abs(up) > 1e-6) ElementTransformUtils.MoveElement(doc, ni.Id, new XYZ(0, up, 0));
                                        }
                                    }
                                    onSheet[ts.Id.Value] = no;
                                    log.Add("түүвэр «" + ts.Name + "»");
                                }
                                st.Commit();
                                sb.AppendLine("  БГ-" + n + " (БГ-" + tpl + "-ийн байрлалд): " + string.Join("; ", log));
                            }
                            catch (Exception ex)
                            {
                                if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                                sb.AppendLine("  БГ-" + n + ": АЛДАА — " + ex.Message.Split('\n')[0] + " (зөвхөн үүнийг буцаав)");
                            }
                        }
                    }
                }
                if (commit) { tr.Commit(); sb.AppendLine("COMMITTED"); }
                else { tr.RollBack(); sb.AppendLine("DRY (буцаав)"); }
            }
            return sb.ToString();
        }
    }

    /// <summary>Gate: гүйлгээний алдаа / анхааруулгыг бичиж авна (анхааруулгыг устгана).</summary>
    internal sealed class GateFailLog : IFailuresPreprocessor
    {
        public readonly List<string> Lines = new List<string>();
        public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
        {
            foreach (FailureMessageAccessor m in fa.GetFailureMessages())
            {
                Lines.Add(m.GetSeverity() + ": " + m.GetDescriptionText() + " [" + string.Join(",", m.GetFailingElementIds().Select(i => i.Value)) + "]");
                if (m.GetSeverity() == FailureSeverity.Warning) fa.DeleteWarning(m);
            }
            return FailureProcessingResult.Continue;
        }
    }
}