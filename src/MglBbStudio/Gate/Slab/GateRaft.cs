using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>Gate: хавтан суурийн БОСОО НЭМЭЛТ арматур — одоо байгаа олонлог (хуудсын харагдацаар) ба LIRA даалгаврын бүсүүдийн хамрагдалт (юу ч өөрчлөхгүй).</summary>
    internal static class GateRaft
    {
        private const double M = 0.3048;
        private static string F(double ft) { return (ft * 304.8).ToString("0", CultureInfo.InvariantCulture); }

        /// <summary>sheetdump:like=ГАРГАЛГАА[;out=файл] — нэрэндээ like агуулсан харагдацтай хуудсууд (хүрээ, viewport, түүвэр, тэмдэглэл; мм, хүрээний зүүн доод булангаас) ба хуудсанд ороогүй ийм харагдацууд.</summary>
        public static string SheetDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv.TryGetValue("like", out string lk) ? lk : "ГАРГАЛГАА";
            Func<double, string> N = v => (v * 304.8).ToString("0.#", CultureInfo.InvariantCulture);
            sb.AppendLine("DOC " + doc.Title);
            var placed = new HashSet<long>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().OrderBy(x => x.SheetNumber, StringComparer.Ordinal))
            {
                var vps = sh.GetAllViewports().Select(id => doc.GetElement(id) as Viewport).Where(x => x != null).ToList();
                foreach (Viewport vp in vps) placed.Add(vp.ViewId.Value);
                if (!vps.Any(vp => (doc.GetElement(vp.ViewId)?.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0) && sh.Name.IndexOf(like, StringComparison.OrdinalIgnoreCase) < 0) continue;
                FamilyInstance tb = new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault();
                BoundingBoxXYZ tbb = tb?.get_BoundingBox(sh);
                double ox = tbb?.Min.X ?? 0, oy = tbb?.Min.Y ?? 0;
                sb.AppendLine("SHEET " + sh.SheetNumber + " | " + sh.Name + " | tb " + tb?.Symbol.FamilyName + " : " + tb?.Symbol.Name + " | size " + (tbb == null ? "?" : N(tbb.Max.X - tbb.Min.X) + " x " + N(tbb.Max.Y - tbb.Min.Y)));
                foreach (Parameter q in sh.Parameters.Cast<Parameter>().Where(q => q.StorageType == StorageType.String && !string.IsNullOrEmpty(q.AsString()) && (q.Definition.Name.StartsWith("*") || q.Definition.Name.Contains("By") || q.Definition.Name.Contains("Date"))).OrderBy(q => q.Definition.Name))
                    sb.AppendLine("  PARAM " + q.Definition.Name + " = " + q.AsString());
                foreach (Viewport vp in vps)
                {
                    View v = doc.GetElement(vp.ViewId) as View;
                    XYZ c = vp.GetBoxCenter();
                    Outline bo = vp.GetBoxOutline();
                    string lab = "";
                    try { lab = " label (" + N(vp.LabelOffset.X) + "," + N(vp.LabelOffset.Y) + ") len " + N(vp.LabelLineLength); } catch { }
                    sb.AppendLine("  VP «" + v?.Name + "» " + v?.ViewType + " 1:" + v?.Scale + " vft «" + doc.GetElement(v?.GetTypeId() ?? ElementId.InvalidElementId)?.Name + "» tpl «" + doc.GetElement(v?.ViewTemplateId ?? ElementId.InvalidElementId)?.Name + "» vptype «" + doc.GetElement(vp.GetTypeId())?.Name +
                        "» centre (" + N(c.X - ox) + "," + N(c.Y - oy) + ") box " + N(bo.MinimumPoint.X - ox) + ".." + N(bo.MaximumPoint.X - ox) + " / " + N(bo.MinimumPoint.Y - oy) + ".." + N(bo.MaximumPoint.Y - oy) + " rot " + vp.Rotation + " no " + (vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString() ?? "") +
                        " title «" + (v?.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString() ?? "") + "»" + lab);
                }
                foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                {
                    if (si.IsTitleblockRevisionSchedule) continue;
                    BoundingBoxXYZ b2 = si.get_BoundingBox(sh);
                    sb.AppendLine("  SCHED «" + doc.GetElement(si.ScheduleId)?.Name + "» point (" + N(si.Point.X - ox) + "," + N(si.Point.Y - oy) + ")" + (b2 == null ? "" : " box " + N(b2.Min.X - ox) + ".." + N(b2.Max.X - ox) + " / " + N(b2.Min.Y - oy) + ".." + N(b2.Max.Y - oy)));
                }
                foreach (var g in new FilteredElementCollector(doc).OwnedByView(sh.Id).WhereElementIsNotElementType().Where(e => !(e is Viewport) && !(e is ScheduleSheetInstance) && e.Category != null && e.Category.Id.Value != (long)BuiltInCategory.OST_TitleBlocks).GroupBy(e => e.Category.Name + " | " + (doc.GetElement(e.GetTypeId())?.Name ?? "")))
                    sb.AppendLine("  OTHER " + g.Key + " ×" + g.Count() + (g.First() is TextNote tn ? " «" + tn.Text.Trim().Replace((char)13, (char)47) + "»" : ""));
            }
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && !(x is ViewSheet) && (x.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                string size = "";
                try { BoundingBoxXYZ cb = v.CropBox; if (v.CropBoxActive) size = " crop " + N(cb.Max.X - cb.Min.X) + " x " + N(cb.Max.Y - cb.Min.Y); } catch { }
                sb.AppendLine((placed.Contains(v.Id.Value) ? "VIEW on-sheet " : "VIEW FREE     ") + "«" + v.Name + "» " + v.ViewType + " 1:" + v.Scale + " vft «" + doc.GetElement(v.GetTypeId())?.Name + "» tpl «" + doc.GetElement(v.ViewTemplateId)?.Name + "»" + size + " sheet " + (v.get_Parameter(BuiltInParameter.VIEWPORT_SHEET_NUMBER)?.AsString() ?? "-"));
            }
            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(x => !x.IsTemplate && ((x.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0 || (x.Name ?? "").IndexOf("БГ", StringComparison.Ordinal) >= 0)).Take(60))
                sb.AppendLine("SCHEDULE «" + vs.Name + "»");
            if (kv.TryGetValue("out", out string op)) System.IO.File.WriteAllText(op, sb.ToString(), new UTF8Encoding(false));
            return sb.ToString();
        }

        /// <summary>frsec:prefix=3-[;out=файл] — рамын байгуулалтын хуудсуудын огтлол бүр: crop, харагдах гишүүд (харагдацын u/z, мм), эзэмшдэг тэмдэглэгээ.</summary>
        public static string FrameSections(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string prefix = kv.TryGetValue("prefix", out string px) ? px : "3-";
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => x.SheetNumber.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(x => x.SheetNumber, StringComparer.Ordinal))
            {
                sb.AppendLine("SHEET " + sh.SheetNumber + " | " + sh.Name);
                foreach (ElementId id in sh.GetAllViewports())
                {
                    if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is ViewSection v)) continue;
                    XYZ o = v.Origin, rt = v.RightDirection, vd = v.ViewDirection;
                    BoundingBoxXYZ cb = v.CropBox;
                    XYZ c0 = cb.Transform.OfPoint(cb.Min), c1 = cb.Transform.OfPoint(cb.Max);
                    double cu0 = Math.Min((c0 - o).DotProduct(rt), (c1 - o).DotProduct(rt)), cu1 = Math.Max((c0 - o).DotProduct(rt), (c1 - o).DotProduct(rt));
                    Func<XYZ, string> P = q => "(" + F((q - o).DotProduct(rt) - cu0) + "," + F(q.Z - Math.Min(c0.Z, c1.Z)) + ")";
                    sb.AppendLine(" SEC «" + v.Name + "» 1:" + v.Scale + " tpl «" + doc.GetElement(v.ViewTemplateId)?.Name + "» crop " + F(cu1 - cu0) + " x " + F(Math.Abs(c1.Z - c0.Z)) + " z " + F(Math.Min(c0.Z, c1.Z)) + ".." + F(Math.Max(c0.Z, c1.Z)) + " right (" + rt.X.ToString("0.##") + "," + rt.Y.ToString("0.##") + ") far " + F(cb.Max.Z - cb.Min.Z) + " no " + (vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString() ?? ""));
                    try
                    {
                        foreach (Element e in new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().Where(x => x.Category != null))
                        {
                            long cat = e.Category.Id.Value;
                            if (cat == (long)BuiltInCategory.OST_StructuralFraming || cat == (long)BuiltInCategory.OST_Floors || cat == (long)BuiltInCategory.OST_Walls || cat == (long)BuiltInCategory.OST_StructuralColumns)
                            {
                                BoundingBoxXYZ eb = e.get_BoundingBox(null);
                                if (eb == null) continue;
                                var us = new[] { eb.Min, eb.Max, new XYZ(eb.Min.X, eb.Max.Y, 0), new XYZ(eb.Max.X, eb.Min.Y, 0) }.Select(q => (q - o).DotProduct(rt) - cu0).ToList();
                                var ds = new[] { eb.Min, eb.Max, new XYZ(eb.Min.X, eb.Max.Y, 0), new XYZ(eb.Max.X, eb.Min.Y, 0) }.Select(q => (q - o).DotProduct(vd)).ToList();
                                sb.AppendLine("   EL " + e.Category.Name + " " + e.Id.Value + " «" + BbGeom.Mark(e) + "» «" + doc.GetElement(e.GetTypeId())?.Name + "» u " + F(us.Min()) + ".." + F(us.Max()) + " z " + F(eb.Min.Z - Math.Min(c0.Z, c1.Z)) + ".." + F(eb.Max.Z - Math.Min(c0.Z, c1.Z)) + " depth " + F(ds.Min()) + ".." + F(ds.Max()));
                            }
                            else if (e is Grid g && g.Curve is Line gl) sb.AppendLine("   GRID «" + g.Name + "» u " + F((gl.Origin - o).DotProduct(rt) - cu0) + " par " + Math.Abs(gl.Direction.DotProduct(vd)).ToString("0.##"));
                            else if (e is Level lv) sb.AppendLine("   LEVEL «" + lv.Name + "» z " + F(lv.ProjectElevation - Math.Min(c0.Z, c1.Z)));
                        }
                    }
                    catch (Exception ex) { sb.AppendLine("   ERR " + ex.Message); }
                    foreach (Element e in new FilteredElementCollector(doc).OwnedByView(v.Id).WhereElementIsNotElementType())
                    {
                        if (e is SpotDimension sd)
                        {
                            string val = ""; try { val = sd.get_Parameter(BuiltInParameter.SPOT_ELEV_SINGLE_OR_UPPER_VALUE)?.AsValueString() ?? ""; } catch { }
                            string rf = ""; try { rf = string.Join("/", sd.References.Cast<Reference>().Select(r => doc.GetElement(r.ElementId)?.Category?.Name + " " + r.ElementId.Value)); } catch { }
                            XYZ so = null; try { so = sd.Origin; } catch { }
                            sb.AppendLine("   SPOT «" + sd.Name + "» " + val + (so != null ? " at " + P(so) : "") + " ref " + rf);
                        }
                        else if (e is Dimension d)
                        {
                            Line dl = d.Curve as Line;
                            string segs = "?", rf = "?";
                            try { segs = d.NumberOfSegments == 0 ? F(d.Value ?? 0) + "@" + P(d.Origin) : string.Join(" ", d.Segments.Cast<DimensionSegment>().Select(x => F(x.Value ?? 0) + "@" + P(x.Origin))); } catch { }
                            try { rf = string.Join("/", d.References.Cast<Reference>().Select(r => (doc.GetElement(r.ElementId)?.Category?.Name ?? "?") + " " + r.ElementId.Value)); } catch { }
                            sb.AppendLine("   DIM «" + d.DimensionType?.Name + "» " + (dl == null ? "?" : Math.Abs(dl.Direction.Z) > 0.9 ? "V" : "H") + " " + segs + " refs " + rf);
                        }
                        else if (e is FamilyInstance fi)
                        {
                            XYZ lp = (fi.Location as LocationPoint)?.Point;
                            sb.AppendLine("   FI «" + fi.Symbol.FamilyName + " : " + fi.Name + "» " + fi.Category?.Name + (lp != null ? " at " + P(lp) : "") + " bbox " + (fi.get_BoundingBox(v) is BoundingBoxXYZ fb ? P(fb.Min) + ".." + P(fb.Max) : "-"));
                        }
                        else if (e is TextNote tn) sb.AppendLine("   TEXT «" + tn.Text.Trim() + "» " + P(tn.Coord));
                        else if (e is IndependentTag tg) sb.AppendLine("   TAG «" + tg.Name + "» " + tg.TagText);
                        else if (e is CurveElement ce) sb.AppendLine("   LINE " + (ce.LineStyle?.Name ?? ""));
                        else if (e.Category != null && !(e is View) && e.Category.Name != "Sun Path") sb.AppendLine("   OWN " + e.GetType().Name + " " + e.Category.Name + " «" + e.Name + "»");
                    }
                }
            }
            if (kv.TryGetValue("out", out string op)) System.IO.File.WriteAllText(op, sb.ToString(), new UTF8Encoding(false));
            return sb.ToString();
        }

        /// <summary>frfix:prefix=3-[;dry=1] — рамын байгуулалтын жижиг огтлолуудын дутуу хэмжээс, тасархай шугамыг засна.</summary>
        public static string FrameFix(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            BbFrameSectionFix.Result r = kv.ContainsKey("slab")
                ? BbFrameSectionFix.RunSlabForm(doc, kv.TryGetValue("prefix", out string px7) ? px7 : "7-", kv.ContainsKey("dry"))
                : BbFrameSectionFix.Run(doc, kv.TryGetValue("prefix", out string px) ? px : "3-", kv.ContainsKey("dry"));
            sb.AppendLine("sections " + r.Sections + " fixed " + r.Fixed + " skipped " + r.Skipped + " dims + " + r.DimsAdded + " − " + r.DimsRemoved + " breaks moved " + r.BreaksMoved + " spots " + r.SpotsAdded);
            foreach (string s in r.Lines) sb.AppendLine("  " + s);
            return sb.ToString();
        }

        /// <summary>beamprobe: — дамнурууны тэмдэглэгээний байдал (юу ч өөрчлөхгүй): түвшин × төрөл, одоо байгаа Mark, шошго, нэрэнд ДН/РАМ орсон харагдац, хуудас.</summary>
        public static string BeamProbe(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var beams = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().ToList();
            sb.AppendLine("FRAMING " + beams.Count);
            Func<FamilyInstance, string> lvl = f => { Parameter p = f.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM); Element l = p == null ? null : doc.GetElement(p.AsElementId()); return l?.Name ?? "?"; };
            Func<FamilyInstance, double> lz = f => { Parameter p = f.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM); Level l = p == null ? null : doc.GetElement(p.AsElementId()) as Level; return l?.Elevation ?? 0; };
            foreach (var g in beams.GroupBy(f => lvl(f)).OrderBy(g => lz(g.First())))
            {
                sb.AppendLine("LEVEL «" + g.Key + "» z " + F(lz(g.First())) + " n " + g.Count() + " marked " + g.Count(f => BbGeom.Mark(f).Length > 0));
                foreach (var t in g.GroupBy(f => doc.GetElement(f.GetTypeId())?.Name ?? "?").OrderByDescending(t => t.Count()))
                    sb.AppendLine("     " + t.Count() + " × «" + t.Key + "» fam «" + t.First().Symbol.FamilyName + "» usage " + t.First().StructuralUsage + " material " + t.First().StructuralMaterialType);
            }
            foreach (var g in beams.Where(f => BbGeom.Mark(f).Length > 0).GroupBy(f => BbGeom.Mark(f)).OrderBy(g => g.Key).Take(80))
                sb.AppendLine("MARK «" + g.Key + "» " + g.Count() + " " + string.Join(",", g.Select(f => lvl(f)).Distinct().Take(4)));
            // Тэмдэг байж болох бусад параметр (утга бөглөгдсөн текст параметр).
            var pc = new Dictionary<string, HashSet<string>>();
            foreach (FamilyInstance f in beams.Take(400))
                foreach (Parameter q in f.Parameters)
                {
                    if (q.Definition == null || q.StorageType != StorageType.String) continue;
                    string v = q.AsString();
                    if (string.IsNullOrEmpty(v)) continue;
                    if (!pc.TryGetValue(q.Definition.Name, out HashSet<string> hs)) pc[q.Definition.Name] = hs = new HashSet<string>();
                    if (hs.Count < 8) hs.Add(v);
                }
            foreach (var p in pc.OrderBy(p => p.Key)) sb.AppendLine("PARAM «" + p.Key + "»: " + string.Join(" | ", p.Value.Select(x => x.Length > 40 ? x.Substring(0, 40) : x)));
            // Шошго
            foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).Cast<IndependentTag>().Where(t => t.Category != null && t.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFramingTags)
                .GroupBy(t => (doc.GetElement(t.GetTypeId()) as FamilySymbol)?.FamilyName + " : " + doc.GetElement(t.GetTypeId())?.Name))
            {
                var texts = new List<string>();
                foreach (IndependentTag t in g.Take(6)) { try { texts.Add(t.TagText); } catch { } }
                sb.AppendLine("TAG «" + g.Key + "» " + g.Count() + " text: " + string.Join(" | ", texts) + " views: " + string.Join(", ", g.Select(t => doc.GetElement(t.OwnerViewId)?.Name).Distinct().Take(5)));
            }
            // Харагдац, хуудас
            string[] keys = { "ДН", "ДАМНУРУУ", "РАМ", "Рам" };
            var vs = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && !(v is ViewSheet) && keys.Any(k => (v.Name ?? "").IndexOf(k, StringComparison.Ordinal) >= 0)).OrderBy(v => v.Name, StringComparer.Ordinal).ToList();
            sb.AppendLine("VIEWS " + vs.Count);
            foreach (View v in vs.Take(int.TryParse(kv.TryGetValue("views", out string vn) ? vn : "70", out int n) ? n : 70))
                sb.AppendLine("   " + v.ViewType + " «" + v.Name + "» sheet " + (v.get_Parameter(BuiltInParameter.VIEWER_SHEET_NUMBER)?.AsString() ?? ""));
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => keys.Any(k => (s.Name ?? "").IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)).OrderBy(s => s.SheetNumber, StringComparer.Ordinal).Take(60))
                sb.AppendLine("SHEET " + sh.SheetNumber + " «" + sh.Name + "»");
            foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().GroupBy(r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").Where(g => g.Key.IndexOf("ДН", StringComparison.Ordinal) >= 0 || g.Key.IndexOf("ДАМНУРУУ", StringComparison.Ordinal) >= 0).OrderBy(g => g.Key).Take(40))
                sb.AppendLine("PARTITION «" + g.Key + "» " + g.Count());
            return sb.ToString();
        }

        /// <summary>beamprobe2: — баганын тэмдэг, байгуулалтын планы шошго/бичвэр, дамнурууны түүврийн талбар/шүүлтүүр (юу ч өөрчлөхгүй).</summary>
        public static string BeamProbe2(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var cols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().ToList();
            sb.AppendLine("COLUMNS " + cols.Count + " marked " + cols.Count(c => BbGeom.Mark(c).Length > 0));
            foreach (var g in cols.GroupBy(c => BbGeom.Mark(c)).OrderBy(g => g.Key, StringComparer.Ordinal).Take(60))
                sb.AppendLine("  CMARK «" + g.Key + "» " + g.Count() + " types " + string.Join(", ", g.Select(c => doc.GetElement(c.GetTypeId())?.Name).Distinct().Take(5)));
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && (v.Name ?? "").IndexOf("ДАМНУРУУНЫ БАЙГУУЛАЛТ", StringComparison.Ordinal) >= 0 && v.ViewType == ViewType.EngineeringPlan).OrderBy(v => v.Name, StringComparer.Ordinal))
            {
                sb.AppendLine("PLAN «" + v.Name + "» scale " + v.Scale + " template «" + (doc.GetElement(v.ViewTemplateId)?.Name ?? "") + "»");
                foreach (var g in new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().Where(e => e.Category != null && (e is IndependentTag || e is TextNote || e is Dimension || e.Category.CategoryType == CategoryType.Annotation))
                    .GroupBy(e => e.Category.Name + " / " + (doc.GetElement(e.GetTypeId())?.Name ?? "")).OrderByDescending(g => g.Count()).Take(14))
                {
                    var texts = new List<string>();
                    foreach (Element e in g.Take(8)) { try { if (e is IndependentTag t) texts.Add(t.TagText); else if (e is TextNote tn) texts.Add(tn.Text.Trim().Replace((char)13, ' ').Replace((char)10, ' ')); } catch { } }
                    sb.AppendLine("     " + g.Count() + " × " + g.Key + (texts.Count > 0 ? "  : " + string.Join(" | ", texts.Select(x => x.Length > 30 ? x.Substring(0, 30) : x)) : ""));
                }
            }
            foreach (ViewSchedule s in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(x => !x.IsTemplate && ((x.Name ?? "").StartsWith("204.") || (x.Name ?? "").StartsWith("201.") || (x.Name ?? "").StartsWith("202.ББ.РАМ.АРМАТУР НЭГДСЭН ДН"))).OrderBy(x => x.Name))
            {
                ScheduleDefinition d = s.Definition;
                sb.AppendLine("SCHEDULE «" + s.Name + "» cat " + Category.GetCategory(doc, d.CategoryId)?.Name);
                sb.AppendLine("   fields " + string.Join(" ; ", Enumerable.Range(0, d.GetFieldCount()).Select(i => d.GetField(i).GetName())));
                for (int i = 0; i < d.GetFilterCount(); i++)
                {
                    ScheduleFilter f = d.GetFilter(i);
                    sb.AppendLine("   filter «" + d.GetField(f.FieldId).GetName() + "» " + f.FilterType + " " + (f.IsStringValue ? f.GetStringValue() : f.IsIntegerValue ? f.GetIntegerValue().ToString() : f.IsDoubleValue ? f.GetDoubleValue().ToString() : "?"));
                }
            }
            return sb.ToString();
        }

        /// <summary>beammark:[dry=1][;full=1][;main=ДН-][;aux=ТДН-] — тэмдэггүй ТБ дамнуруунд гинжээр нь Mark өгнө (BbBeamMarks).</summary>
        public static string BeamMark(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            bool dry = kv.ContainsKey("dry");
            BbBeamMarks.Result r = BbBeamMarks.Plan(doc, kv.TryGetValue("main", out string mp) ? mp : "ДН-", kv.TryGetValue("aux", out string ap) ? ap : "ТДН-");
            if (kv.TryGetValue("dbg", out string dbg))
            {
                foreach (string ids in dbg.Split(','))
                {
                    BbBeamMarks.Chain c = r.Chains.FirstOrDefault(x => x.Members.Any(m => m.Id.Value.ToString() == ids.Trim()));
                    if (c == null) { sb.AppendLine("dbg " + ids + " not found"); continue; }
                    sb.AppendLine("DBG " + c.Mark + " z " + F(c.Z) + " A " + F(c.A.X) + "," + F(c.A.Y) + " B " + F(c.B.X) + "," + F(c.B.Y) + " members " + string.Join(",", c.Members.Select(m => m.Id.Value)));
                    XYZ a = c.A, b = c.B;
                    Func<XYZ, double> d = p => { double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy, t = Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2)); return Math.Sqrt(Math.Pow(a.X + t * dx - p.X, 2) + Math.Pow(a.Y + t * dy - p.Y, 2)); };
                    foreach (var x in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                        .Select(col => new { col, bb = col.get_BoundingBox(null) }).Where(x => x.bb != null).Select(x => new { x.col, x.bb, dist = d(new XYZ((x.bb.Min.X + x.bb.Max.X) / 2, (x.bb.Min.Y + x.bb.Max.Y) / 2, 0)) })
                        .Where(x => x.dist < 5).OrderBy(x => Math.Abs((x.bb.Min.Z + x.bb.Max.Z) / 2 - c.Z)).ThenBy(x => x.dist).Take(6))
                        sb.AppendLine("   col #" + x.col.Id.Value + " dist " + F(x.dist) + " half " + F(Math.Min(x.bb.Max.X - x.bb.Min.X, x.bb.Max.Y - x.bb.Min.Y) / 2) + " z " + F(x.bb.Min.Z) + ".." + F(x.bb.Max.Z) + " cat " + x.col.Category.Name);
                    foreach (var x in new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().Select(w => new { w, bb = w.get_BoundingBox(null) }).Where(x => x.bb != null && x.bb.Min.Z - 2 < c.Z && x.bb.Max.Z + 2 > c.Z)
                        .Select(x => new { x.w, x.bb, dist = d(new XYZ((x.bb.Min.X + x.bb.Max.X) / 2, (x.bb.Min.Y + x.bb.Max.Y) / 2, 0)) }).OrderBy(x => x.dist).Take(4))
                        sb.AppendLine("   wall #" + x.w.Id.Value + " middist " + F(x.dist) + " z " + F(x.bb.Min.Z) + ".." + F(x.bb.Max.Z) + " struct " + x.w.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)?.AsInteger() + " w " + F(x.w.Width));
                }
                return sb.ToString();
            }
            if (!dry)
                using (var t = new Transaction(doc, "MGL ББ: дамнурууны марк"))
                {
                    t.Start();
                    BbFrameSectionFix.Quiet(t);
                    BbBeamMarks.Apply(doc, r);
                    sb.AppendLine("commit " + t.Commit() + (BbFrameSectionFix.RollBackOnError.Last.Count > 0 ? " errors: " + string.Join(" | ", BbFrameSectionFix.RollBackOnError.Last.Take(3)) : ""));
                }
            sb.Append(BbBeamMarks.Report(r, kv.ContainsKey("full")));
            return sb.ToString();
        }

        /// <summary>beamdump:out=файл — framing бүр: id, Mark, давхар, төрөл, материал, z, төгсгөлүүд (мм), ойр параллель тэнхлэг; мөн тэнхлэгүүд (юу ч өөрчлөхгүй).</summary>
        public static string BeamDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var grids = new List<Tuple<string, XYZ, XYZ>>();
            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
                if (g.Curve is Line gl) { grids.Add(Tuple.Create(g.Name, gl.GetEndPoint(0), gl.GetEndPoint(1))); sb.AppendLine("G\t" + g.Name + "\t" + F(gl.GetEndPoint(0).X) + "\t" + F(gl.GetEndPoint(0).Y) + "\t" + F(gl.GetEndPoint(1).X) + "\t" + F(gl.GetEndPoint(1).Y)); }
            foreach (FamilyInstance f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                if (!(f.Location is LocationCurve lc) || lc.Curve == null || !lc.Curve.IsBound) continue;
                XYZ p0 = lc.Curve.GetEndPoint(0), p1 = lc.Curve.GetEndPoint(1);
                Parameter lp = f.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM);
                Level lv = lp == null ? null : doc.GetElement(lp.AsElementId()) as Level;
                string grid = "";
                XYZ d = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0);
                if (d.GetLength() > 1e-6)
                {
                    d = d.Normalize(); XYZ mid = (p0 + p1) / 2; double best = 300 / 304.8;
                    foreach (var g in grids)
                    {
                        XYZ gd = new XYZ(g.Item3.X - g.Item2.X, g.Item3.Y - g.Item2.Y, 0).Normalize();
                        if (Math.Abs(gd.DotProduct(d)) < 0.9994) continue;
                        double dist = Math.Abs((mid - g.Item2).DotProduct(new XYZ(-gd.Y, gd.X, 0)));
                        if (dist < best) { best = dist; grid = g.Item1; }
                    }
                }
                string cm = "";
                try { cm = f.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? ""; } catch { }
                sb.AppendLine("B\t" + f.Id.Value + "\t" + BbGeom.Mark(f) + "\t" + (lv?.Name ?? "?") + "\t" + F(lv?.Elevation ?? 0) + "\t" + (doc.GetElement(f.GetTypeId())?.Name ?? "?") + "\t" + f.Symbol.FamilyName + "\t" + f.StructuralMaterialType
                    + "\t" + F((p0.Z + p1.Z) / 2) + "\t" + F(p0.X) + "\t" + F(p0.Y) + "\t" + F(p1.X) + "\t" + F(p1.Y) + "\t" + (lc.Curve is Line ? "L" : "C") + "\t" + grid + "\t" + cm.Replace((char)10, ' ').Replace((char)13, ' '));
            }
            if (kv.TryGetValue("out", out string o)) { System.IO.File.WriteAllText(o, sb.ToString(), new UTF8Encoding(false)); return "written " + o + " lines " + sb.ToString().Split((char)10).Length; }
            return sb.ToString();
        }

        /// <summary>setmarks:file=id-TAB-mark файл[;dry=1] — жагсаалтын дагуу framing элементийн Mark-ийг бичнэ (бусдын эзэмшлийнхийг алгасна).</summary>
        public static string SetMarks(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            if (!kv.TryGetValue("file", out string file) || !System.IO.File.Exists(file)) return "file?";
            int set = 0, same = 0, others = 0, missing = 0, bad = 0;
            using (var t = new Transaction(doc, "MGL ББ: дамнурууны марк (A блокийн дүрэм)"))
            {
                t.Start();
                BbFrameSectionFix.Quiet(t);
                foreach (string line in System.IO.File.ReadAllLines(file, Encoding.UTF8))
                {
                    string[] p = line.Split((char)9);
                    if (p.Length < 2 || !long.TryParse(p[0], out long id)) continue;
                    Element e = doc.GetElement(new ElementId(id));
                    if (e == null || e.Category == null || (e.Category.Id.Value != (long)BuiltInCategory.OST_StructuralFraming && e.Category.Id.Value != (long)BuiltInCategory.OST_StructuralColumns)) { missing++; continue; }
                    if (BbGeom.Mark(e) == p[1].Trim()) { same++; continue; }
                    if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, e.Id) == CheckoutStatus.OwnedByOtherUser) { others++; continue; }
                    Parameter q = e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                    if (q == null || q.IsReadOnly) { bad++; continue; }
                    try { q.Set(p[1].Trim()); set++; } catch { bad++; }
                }
                if (kv.ContainsKey("dry")) { t.RollBack(); sb.AppendLine("dry"); }
                else sb.AppendLine("commit " + t.Commit() + (BbFrameSectionFix.RollBackOnError.Last.Count > 0 ? " errors: " + string.Join(" | ", BbFrameSectionFix.RollBackOnError.Last.Take(3)) : ""));
            }
            sb.AppendLine("set " + set + " unchanged " + same + " owned-by-others " + others + " missing " + missing + " failed " + bad);
            return sb.ToString();
        }

        /// <summary>tagdump:out=файл[;like=нэрийн хэсэг] — дамнурууны шошго бүр: харагдац, төрөл, толгойн байрлал (харагдацын R/U тэнхлэгээр, мм), leader,
        /// чиглэл, шошголсон дамнурууны төгсгөлүүд (R/U), харагдацад зүсэгдсэн эсэх; харагдац бүрийн шошгогүй дамнуруу (юу ч өөрчлөхгүй).</summary>
        public static string TagDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv.TryGetValue("like", out string lk) ? lk : "";
            var byView = new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()
                .Where(t => t.Category != null && t.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFramingTags).GroupBy(t => t.OwnerViewId.Value);
            foreach (var g in byView)
            {
                View v = doc.GetElement(new ElementId(g.Key)) as View;
                if (v == null || (like.Length > 0 && (v.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                XYZ R = v.RightDirection, U = v.UpDirection, N = v.ViewDirection, O = v.Origin;
                Func<XYZ, string> P = p => F((p - O).DotProduct(R)) + "\t" + F((p - O).DotProduct(U));
                string tmpl = doc.GetElement(v.ViewTemplateId)?.Name ?? "";
                sb.AppendLine("V\t" + v.Id.Value + "\t" + v.ViewType + "\t" + v.Name + "\t" + v.Scale + "\t" + (v.get_Parameter(BuiltInParameter.VIEWER_SHEET_NUMBER)?.AsString() ?? "") + "\t" + tmpl + "\t" + g.Count());
                var tagged = new HashSet<long>();
                foreach (IndependentTag t in g)
                {
                    try
                    {
                        Element host = t.GetTaggedLocalElements().FirstOrDefault();
                        if (host == null) continue;
                        tagged.Add(host.Id.Value);
                        XYZ p0 = null, p1 = null;
                        if (host.Location is LocationCurve lc && lc.Curve != null && lc.Curve.IsBound) { p0 = lc.Curve.GetEndPoint(0); p1 = lc.Curve.GetEndPoint(1); }
                        BoundingBoxXYZ hb = host.get_BoundingBox(null);
                        bool cut = p0 != null && Math.Abs((p1 - p0).Normalize().DotProduct(N)) > 0.7;
                        string text = ""; try { text = t.TagText; } catch { }
                        BoundingBoxXYZ tb = t.get_BoundingBox(v);
                        string elbow = "";
                        try { if (t.HasLeader) { Reference rf = t.GetTaggedReferences().FirstOrDefault(); if (rf != null && t.LeaderEndCondition == LeaderEndCondition.Free) elbow = P(t.GetLeaderEnd(rf)).Replace("\t", ","); } } catch { }
                        sb.AppendLine("T\t" + t.Id.Value + "\t" + (doc.GetElement(t.GetTypeId()) as FamilySymbol)?.FamilyName + " : " + doc.GetElement(t.GetTypeId())?.Name + "\t" + text + "\t" + P(t.TagHeadPosition) + "\t" + t.HasLeader + "\t" + t.TagOrientation
                            + "\t" + host.Id.Value + "\t" + (doc.GetElement(host.GetTypeId())?.Name ?? "") + "\t" + (p0 == null ? "\t\t\t" : P(p0) + "\t" + P(p1)) + "\t" + (cut ? "CUT" : "ALONG")
                            + "\t" + (hb == null ? "\t" : F(hb.Min.Z) + "\t" + F(hb.Max.Z)) + "\t" + (tb == null ? "" : P(tb.Min).Replace("\t", ",") + ";" + P(tb.Max).Replace("\t", ",")) + "\t" + elbow + "\t" + (host.Category?.Name ?? ""));
                    }
                    catch (Exception ex) { sb.AppendLine("E\t" + t.Id.Value + "\t" + ex.Message); }
                }
                // Шошгогүй дамнуруу (харагдацад харагдаж буй)
                foreach (FamilyInstance f in new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_StructuralFraming).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                {
                    if (tagged.Contains(f.Id.Value) || !(f.Location is LocationCurve lc) || lc.Curve == null || !lc.Curve.IsBound) continue;
                    XYZ p0 = lc.Curve.GetEndPoint(0), p1 = lc.Curve.GetEndPoint(1);
                    bool cut = Math.Abs((p1 - p0).Normalize().DotProduct(N)) > 0.7;
                    sb.AppendLine("U\t" + f.Id.Value + "\t" + BbGeom.Mark(f) + "\t" + (doc.GetElement(f.GetTypeId())?.Name ?? "") + "\t" + P(p0) + "\t" + P(p1) + "\t" + (cut ? "CUT" : "ALONG") + "\t" + F(((p0 + p1) / 2 - O).DotProduct(N)));
                }
            }
            if (kv.TryGetValue("out", out string o)) { System.IO.File.WriteAllText(o, sb.ToString(), new UTF8Encoding(false)); return "written " + o + " lines " + sb.ToString().Split((char)10).Length; }
            return sb.ToString();
        }

        private sealed class OverwriteFamily : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues) { overwriteParameterValues = true; return true; }
            public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues) { source = FamilySource.Family; overwriteParameterValues = true; return true; }
        }

        /// <summary>beamtags:[dry=1][;clear=1][;only=нэрийн хэсэг] — рамын байгуулалт, рамын огтлол дээр дамнурууны тэмдгийн шошго (BbBeamTags, A блокийн дүрэм).
        /// famsave=файл.rfa → шошгоны гэр бүлийг файл болгон хадгална (A блокоос);  famload=файл.rfa → төсөлд ачаална.</summary>
        public static string BeamTags(Document doc, Dictionary<string, string> kv)
        {
            if (kv.TryGetValue("famsave", out string fs))
            {
                FamilySymbol s0 = BbBeamTags.FindType(doc);
                if (s0 == null) return "no tag family";
                Document fd = doc.EditFamily(s0.Family);
                fd.SaveAs(fs, new SaveAsOptions { OverwriteExistingFile = true });
                fd.Close(false);
                return "saved " + fs + " types " + string.Join(", ", s0.Family.GetFamilySymbolIds().Select(i => doc.GetElement(i).Name));
            }
            if (kv.TryGetValue("famload", out string fl))
            {
                using (var t = new Transaction(doc, "MGL ББ: дамнурууны шошгоны гэр бүл"))
                {
                    t.Start();
                    bool ok = doc.LoadFamily(fl, new OverwriteFamily(), out Family fam);
                    t.Commit();
                    return "load " + ok + " " + (fam == null ? "" : fam.Name + ": " + string.Join(", ", fam.GetFamilySymbolIds().Select(i => doc.GetElement(i).Name)));
                }
            }
            if (kv.ContainsKey("list"))
            {
                var sb = new StringBuilder();
                foreach (FamilySymbol s in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_StructuralFramingTags).Cast<FamilySymbol>()) sb.AppendLine("TYPE «" + s.FamilyName + " : " + s.Name + "»");
                foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => BbBeamTags.IsPlan(v) || BbBeamTags.IsSection(v)).OrderBy(v => v.Name, StringComparer.Ordinal))
                    sb.AppendLine(v.ViewType + " «" + v.Name + "» 1:" + v.Scale + " sheet " + v.get_Parameter(BuiltInParameter.VIEWER_SHEET_NUMBER)?.AsString() + " template «" + (doc.GetElement(v.ViewTemplateId)?.Name ?? "") + "»");
                return sb.ToString();
            }
            BbBeamTags.RotateByApi = kv.ContainsKey("rot");
            return BbBeamTags.Report(BbBeamTags.Run(doc, kv.ContainsKey("dry"), kv.ContainsKey("clear"), kv.TryGetValue("only", out string on) ? on : ""));
        }

        /// <summary>coldump:out=файл — багана бүр: id, Mark, суурь түвшин, төрөл, төв XY, zmin, zmax, арматурын тоо, Partition-ууд (юу ч өөрчлөхгүй).</summary>
        public static string ColDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
                if (g.Curve is Line gl) sb.AppendLine("G\t" + g.Name + "\t" + F(gl.GetEndPoint(0).X) + "\t" + F(gl.GetEndPoint(0).Y) + "\t" + F(gl.GetEndPoint(1).X) + "\t" + F(gl.GetEndPoint(1).Y));
            foreach (Level l in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(x => x.Elevation)) sb.AppendLine("L\t" + l.Name + "\t" + F(l.Elevation));
            foreach (FamilyInstance c in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                BoundingBoxXYZ bb = c.get_BoundingBox(null);
                if (bb == null) continue;
                XYZ p = c.Location is LocationPoint lp ? lp.Point : (bb.Min + bb.Max) / 2;
                Level lv = doc.GetElement(c.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId) as Level;
                var parts = new HashSet<string>(); int nr = 0;
                try
                {
                    if (RebarHostData.IsValidHost(c))
                        foreach (Rebar r in RebarHostData.GetRebarHostData(c).GetRebarsInHost()) { nr++; parts.Add(r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? ""); }
                }
                catch { }
                double rot = c.Location is LocationPoint lp2 ? lp2.Rotation * 180 / Math.PI : 0;
                sb.AppendLine("C\t" + c.Id.Value + "\t" + BbGeom.Mark(c) + "\t" + (lv?.Name ?? "?") + "\t" + (doc.GetElement(c.GetTypeId())?.Name ?? "") + "\t" + F(p.X) + "\t" + F(p.Y) + "\t" + F(bb.Min.Z) + "\t" + F(bb.Max.Z)
                    + "\t" + nr + "\t" + string.Join("|", parts) + "\t" + rot.ToString("0.#", CultureInfo.InvariantCulture) + "\t" + c.Symbol.FamilyName);
            }
            if (kv.TryGetValue("out", out string o)) { System.IO.File.WriteAllText(o, sb.ToString(), new UTF8Encoding(false)); return "written " + o; }
            return sb.ToString();
        }

        /// <summary>bgparams:[like=сөрөг] — БГ-ийн түүврийн талбарууд ба БГ бүрийн (Partition-оор) арматурын параметрийн утгууд (юу ч өөрчлөхгүй).</summary>
        public static string BgParams(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv.TryGetValue("like", out string lk) ? lk : "сөрөг";
            foreach (ViewSchedule s in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(x => !x.IsTemplate && (x.Name ?? "").IndexOf("ББ.СУУРЬ", StringComparison.Ordinal) >= 0 && (x.Name ?? "").Contains("БГ-1 ") || (x.Name ?? "").EndsWith("БГ-1")).OrderBy(x => x.Name))
            {
                ScheduleDefinition d = s.Definition;
                sb.AppendLine("SCHEDULE «" + s.Name + "» cat " + Category.GetCategory(doc, d.CategoryId)?.Name + " itemized " + d.IsItemized);
                for (int i = 0; i < d.GetFieldCount(); i++)
                {
                    ScheduleField f = d.GetField(i);
                    string pn = "";
                    try { pn = f.ParameterId.Value < 0 ? ((BuiltInParameter)f.ParameterId.Value).ToString() : (doc.GetElement(f.ParameterId)?.Name ?? f.ParameterId.Value.ToString()); } catch { }
                    sb.AppendLine("   field " + i + " «" + f.GetName() + "» heading «" + f.ColumnHeading + "» type " + f.FieldType + " calc " + f.IsCalculatedField + " hidden " + f.IsHidden + " param " + pn + " total " + f.DisplayType);
                }
                for (int i = 0; i < d.GetFilterCount(); i++)
                {
                    ScheduleFilter f = d.GetFilter(i);
                    sb.AppendLine("   filter «" + d.GetField(f.FieldId).GetName() + "» " + f.FilterType + " " + (f.IsStringValue ? f.GetStringValue() : f.IsIntegerValue ? f.GetIntegerValue().ToString() : f.IsDoubleValue ? f.GetDoubleValue().ToString() : "?"));
                }
            }
            // БГ бүрийн арматурын параметр: утга нь БГ хооронд ялгаатай, эсвэл зөвхөн заримд нь бөглөгдсөн.
            var byPart = new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>()
                .GroupBy(r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").Where(g => g.Key.IndexOf("БАГАНЫН ГАРГАЛГАА БГ-", StringComparison.Ordinal) >= 0).OrderBy(g => g.Key).ToList();
            var table = new Dictionary<string, Dictionary<string, string>>();
            foreach (var g in byPart)
            {
                foreach (var r in g)
                    foreach (Parameter q in r.Parameters)
                    {
                        if (q.Definition == null) continue;
                        string name = q.Definition.Name;
                        string val = q.StorageType == StorageType.String ? q.AsString() : q.StorageType == StorageType.ElementId ? null : q.AsValueString();
                        if (val == null) val = "";
                        if (!table.TryGetValue(name, out Dictionary<string, string> row)) table[name] = row = new Dictionary<string, string>();
                        row[g.Key] = row.TryGetValue(g.Key, out string old) ? (old.Split('|').Contains(val) || old.Length > 60 ? old : old + "|" + val) : val;
                    }
                sb.AppendLine("PART «" + g.Key + "» sets " + g.Count() + " bars " + g.Sum(r => r.Quantity));
            }
            string first = byPart.FirstOrDefault()?.Key ?? "";
            foreach (var kvp in table.OrderBy(k => k.Key))
            {
                var row = kvp.Value;
                string v1 = row.TryGetValue(first, out string a1) ? a1 : "";
                bool onlyFirst = v1.Length > 0 && byPart.Skip(1).All(g => !row.TryGetValue(g.Key, out string o) || o.Length == 0);
                bool perBg = byPart.All(g => row.TryGetValue(g.Key, out string o) && !o.Contains("|")) && byPart.Select(g => row[g.Key]).Distinct().Count() > 1 && byPart.Select(g => row[g.Key]).Distinct().Count() <= byPart.Count;
                if (onlyFirst || (perBg && kvp.Key.IndexOf("Partition", StringComparison.Ordinal) < 0 && row.Values.All(x => x.Length < 25)))
                    sb.AppendLine((onlyFirst ? "ONLY-FIRST " : "PER-BG     ") + "«" + kvp.Key + "»: " + string.Join("  ", byPart.Select(g => g.Key.Replace("БАГАНЫН ГАРГАЛГАА ", "").Replace(" АРМАТУРЧЛАЛ", "") + "=" + (row.TryGetValue(g.Key, out string o) ? o : "—"))));
            }
            return sb.ToString();
        }

        /// <summary>bgqty:[dry=1] — «#Тоо ширхэг багц»-ыг «# Тоо ширхэг»-ээр бөглөнө;  bgalign:[dry=1] — БГ-ийн хуудсыг тэнцүү гурав хувааж түүвэр, зааг шугамыг тэгшилнэ.</summary>
        public static string BgFix(Document doc, Dictionary<string, string> kv, bool align)
        {
            var sb = new StringBuilder();
            BbStarterSheets.Result r;
            using (var t = new Transaction(doc, align ? "MGL ББ: БГ хуудсыг тэнцүү хуваах" : "MGL ББ: сөрөг түүврийн тоо хэмжээ"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                r = align ? BbStarterSheets.AlignColumns(doc, kv.ContainsKey("dry")) : BbStarterSheets.FillSetCount(doc, kv.ContainsKey("dry"));
                if (kv.ContainsKey("dry")) t.RollBack(); else sb.AppendLine("commit " + t.Commit());
            }
            sb.AppendLine("changed " + (align ? r.Schedules : r.Views));
            foreach (string s in r.Sheets) sb.AppendLine("  " + s);
            foreach (string s in r.Notes) sb.AppendLine("  note " + s);
            return sb.ToString();
        }

        /// <summary>bgneg:[dry=1] — баганын гаргалгааны сөрөг түүврийг бүх БГ-д.</summary>
        public static string BgNegative(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            BbStarterSheets.Result r;
            using (var t = new Transaction(doc, "MGL ББ: баганын гаргалгааны сөрөг түүвэр"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                r = BbStarterSheets.NegativeSchedules(doc, kv.ContainsKey("dry"));
                if (kv.ContainsKey("dry")) t.RollBack(); else sb.AppendLine("commit " + t.Commit());
            }
            sb.AppendLine("created " + r.Views + " placed " + r.Schedules);
            foreach (string s in r.Sheets) sb.AppendLine("  " + s);
            foreach (string s in r.Notes) sb.AppendLine("  note " + s);
            return sb.ToString();
        }

        /// <summary>bgsheets:[dry=1] — баганын гаргалгааг (БГ-n) A блокийн загвараар хуудсанд байрлуулна.</summary>
        public static string BgSheets(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            BbStarterSheets.Result r;
            using (var t = new Transaction(doc, "MGL ББ: баганын гаргалгааг хуудсанд"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                r = BbStarterSheets.Layout(doc, kv.ContainsKey("dry"));
                if (kv.ContainsKey("dry")) t.RollBack(); else sb.AppendLine("commit " + t.Commit());
            }
            sb.AppendLine("views " + r.Views + " schedules " + r.Schedules + " sheets " + string.Join(",", r.SheetIds));
            foreach (string s in r.Sheets) sb.AppendLine("  " + s);
            foreach (string s in r.Notes) sb.AppendLine("  note " + s);
            return sb.ToString();
        }

        /// <summary>raftfill:sheet=2-15[;d=12;step=200][;dry=1] — тасархай хүрээн доторх хоосон талбайг босоо ширхгээр дүүргэнэ.</summary>
        public static string Fill(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string num = kv.TryGetValue("sheet", out string n) ? n : "2-15";
            ViewSheet sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => x.SheetNumber == num);
            View plan = sh?.GetAllViewports().Select(id => doc.GetElement((doc.GetElement(id) as Viewport)?.ViewId ?? ElementId.InvalidElementId)).OfType<ViewPlan>().FirstOrDefault();
            if (plan == null) return "sheet " + num + ": төлөвлөгөө алга";
            int d = kv.TryGetValue("d", out string ds) ? int.Parse(ds) : 12;
            double step = kv.TryGetValue("step", out string ss) ? double.Parse(ss, CultureInfo.InvariantCulture) : 200;
            bool dry = kv.ContainsKey("dry");
            var o = new BbBeamRebarGen.Outcome();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            BbRaftVertGen.Result r;
            using (var t = new Transaction(doc, "MGL ББ: суурийн босоо нэмэлт арматур"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                if (kv.ContainsKey("fixview")) { sb.AppendLine("unobscured " + BbRaftVertGen.Unobscure(doc, plan) + " " + t.Commit()); return sb.ToString(); }
                r = BbRaftVertGen.Fill(doc, plan, d, step, dry, o);
                if (dry) t.RollBack(); else sb.AppendLine("commit " + t.Commit());
            }
            sb.AppendLine("view «" + plan.Name + "» loops " + r.Loops + " open " + r.OpenChains + " existing bars " + r.ExistingBars + " removed own " + r.RemovedSets + "/" + r.RemovedBars + " → points " + r.Points + " sets " + r.Sets + " bars " + r.Bars + " failed " + r.Failed +
                " | skipped: existing " + r.SkippedExisting + " support " + r.SkippedSupport + " no concrete " + r.SkippedNoConcrete + " | type «" + r.BarType + "» part «" + r.Partition + "» · " + sw.ElapsedMilliseconds + " ms");
            foreach (string z in r.Zones) sb.AppendLine("  " + z);
            foreach (string z in r.Notes.Concat(o.Notes).Distinct().Take(20)) sb.AppendLine("  note " + z);
            return sb.ToString();
        }

        /// <summary>raftprobe:sheet=2-15;dir=даалгаврын хавтас[;title=Босоо нэмэлт][;sets=1]</summary>
        public static string Probe(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string num = kv.TryGetValue("sheet", out string n) ? n : "2-15";
            ViewSheet sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => x.SheetNumber == num);
            if (sh == null) return "sheet " + num + " алга";
            View plan = null;
            foreach (ElementId id in sh.GetAllViewports())
            {
                if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is View v)) continue;
                sb.AppendLine("VP «" + v.Name + "» " + v.ViewType + " 1:" + v.Scale + " tpl «" + doc.GetElement(v.ViewTemplateId)?.Name + "» right (" + v.RightDirection.X.ToString("0.##") + "," + v.RightDirection.Y.ToString("0.##") + ") level «" + (v as ViewPlan)?.GenLevel?.Name + "»");
                if (v is ViewPlan && plan == null) plan = v;
            }
            if (plan == null) return sb + "no plan";
            // Тэмдэглэгээ / бүс: харагдацын эзэмшдэг зүйлс.
            foreach (var g in new FilteredElementCollector(doc).OwnedByView(plan.Id).WhereElementIsNotElementType().GroupBy(e => (e.Category?.Name ?? e.GetType().Name) + " | " + (doc.GetElement(e.GetTypeId())?.Name ?? "")).OrderByDescending(g => g.Count()).Take(30))
                sb.AppendLine("  OWNED " + g.Key + " ×" + g.Count());
            var bars = new List<Rebar>(new FilteredElementCollector(doc, plan.Id).OfClass(typeof(Rebar)).Cast<Rebar>());
            sb.AppendLine("REBAR visible in plan " + bars.Count);
            // Босоо олонлог: эхний ширхгийн хамгийн урт шулуун хэсэг Z дагуу.
            var vert = new List<Rebar>();
            foreach (Rebar r in bars)
            {
                try
                {
                    Line ln = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).OfType<Line>().OrderByDescending(l => l.Length).FirstOrDefault();
                    if (ln != null && Math.Abs(ln.Direction.Z) > 0.9) vert.Add(r);
                }
                catch { }
            }
            sb.AppendLine("VERTICAL sets " + vert.Count + " bars " + vert.Sum(r => r.Quantity));
            Func<Rebar, string> key = r =>
            {
                Element host = doc.GetElement(r.GetHostId());
                return "host " + host?.Category?.Name + " " + r.GetHostId().Value + " «" + BbGeom.Mark(host) + "» | " + doc.GetElement(r.GetTypeId())?.Name + " | shape " + (doc.GetElement(r.GetShapeId())?.Name ?? "?") +
                    " | hooks " + (doc.GetElement(r.GetHookTypeId(0))?.Name ?? "-") + "/" + (doc.GetElement(r.GetHookTypeId(1))?.Name ?? "-") + " | part «" + (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") +
                    "» | L " + F(r.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0) + " | rule " + r.LayoutRule + " s " + F(r.MaxSpacing) + " | workset " + doc.GetWorksetTable().GetWorkset(r.WorksetId)?.Name;
            };
            foreach (var g in vert.GroupBy(key).OrderByDescending(g => g.Count()))
                sb.AppendLine("  GROUP " + g.Key + " : sets " + g.Count() + " bars " + g.Sum(r => r.Quantity) + " e.g. " + g.First().Id.Value);
            foreach (var g in bars.Except(vert).GroupBy(r => doc.GetElement(r.GetHostId())?.Category?.Name + " | " + doc.GetElement(r.GetTypeId())?.Name + " | part «" + (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + "»").OrderByDescending(g => g.Count()).Take(12))
                sb.AppendLine("  OTHER " + g.Key + " : sets " + g.Count());
            // Босоо ширхэг бүрийн XY (мм) ба диаметр.
            var pts = new List<double[]>();
            foreach (Rebar r in vert)
            {
                double d = (doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarNominalDiameter * 304.8 ?? 0;
                int cnt = r.NumberOfBarPositions;
                var first = new List<string>();
                for (int i = 0; i < cnt; i++)
                {
                    try
                    {
                        if (!r.DoesBarExistAtPosition(i)) continue;
                        Line ln = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i).OfType<Line>().OrderByDescending(l => l.Length).FirstOrDefault();
                        if (ln == null) continue;
                        XYZ p = ln.GetEndPoint(0), q = ln.GetEndPoint(1);
                        pts.Add(new[] { p.X, p.Y, d, Math.Min(p.Z, q.Z), Math.Max(p.Z, q.Z), r.Id.Value });
                        if (i == 0 || i == cnt - 1) first.Add("(" + F(p.X) + "," + F(p.Y) + " z " + F(Math.Min(p.Z, q.Z)) + ".." + F(Math.Max(p.Z, q.Z)) + ")");
                    }
                    catch { }
                }
                if (kv.ContainsKey("sets"))
                {
                    var cs = r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    sb.AppendLine("  SET " + r.Id.Value + " Ø" + d.ToString("0") + " n " + r.Quantity + " s " + F(r.MaxSpacing) + " " + string.Join(" → ", first) + " curves " + string.Join(" ", cs.Select(c => c.GetType().Name[0] + F(c.Length))));
                }
            }
            // Хост: суурийн хавтан.
            foreach (var g in vert.GroupBy(r => r.GetHostId().Value))
            {
                Element host = doc.GetElement(new ElementId(g.Key));
                BoundingBoxXYZ hb = host?.get_BoundingBox(null);
                sb.AppendLine("HOST " + g.Key + " " + host?.Category?.Name + " «" + host?.Name + "» type «" + doc.GetElement(host?.GetTypeId() ?? ElementId.InvalidElementId)?.Name + "» bbox x " + F(hb.Min.X) + ".." + F(hb.Max.X) + " y " + F(hb.Min.Y) + ".." + F(hb.Max.Y) + " z " + F(hb.Min.Z) + ".." + F(hb.Max.Z) + " sets " + g.Count());
            }
            // Зураг давхарлах өгөгдөл: ширхгүүд, харагдацын шугамууд, хавтангийн хүрээ, баганууд.
            if (kv.TryGetValue("dump", out string dumpPath))
            {
                var o = new StringBuilder();
                foreach (double[] p in pts) o.AppendLine("P " + F(p[0]) + " " + F(p[1]) + " " + p[2].ToString("0") + " " + F(p[3]) + " " + F(p[4]) + " " + p[5].ToString("0"));
                foreach (CurveElement ce in new FilteredElementCollector(doc).OwnedByView(plan.Id).OfClass(typeof(CurveElement)).Cast<CurveElement>())
                {
                    Curve c = ce.GeometryCurve;
                    if (c == null) continue;
                    o.AppendLine("L " + F(c.GetEndPoint(0).X) + " " + F(c.GetEndPoint(0).Y) + " " + F(c.GetEndPoint(1).X) + " " + F(c.GetEndPoint(1).Y) + " " + (ce.LineStyle?.Name ?? "").Replace(' ', '_'));
                }
                foreach (long hid in vert.Select(r => r.GetHostId().Value).Distinct())
                {
                    if (!(doc.GetElement(new ElementId(hid)) is Floor fl) || !(doc.GetElement(fl.SketchId) is Sketch sk)) continue;
                    foreach (CurveArray loop in sk.Profile) foreach (Curve c in loop) o.AppendLine("F " + F(c.GetEndPoint(0).X) + " " + F(c.GetEndPoint(0).Y) + " " + F(c.GetEndPoint(1).X) + " " + F(c.GetEndPoint(1).Y) + " " + hid);
                }
                BoundingBoxXYZ pb = plan.CropBox;
                foreach (Element e in new FilteredElementCollector(doc, plan.Id).WhereElementIsNotElementType().Where(x => x.Category != null && (x.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns || x.Category.Id.Value == (long)BuiltInCategory.OST_Walls)))
                {
                    BoundingBoxXYZ eb = e.get_BoundingBox(null);
                    if (eb != null) o.AppendLine("C " + F(eb.Min.X) + " " + F(eb.Min.Y) + " " + F(eb.Max.X) + " " + F(eb.Max.Y) + " " + (e is Wall ? "W" : "K") + " " + F(eb.Min.Z) + " " + F(eb.Max.Z));
                }
                foreach (Grid g in new FilteredElementCollector(doc, plan.Id).OfClass(typeof(Grid)).Cast<Grid>())
                    if (g.Curve is Line gl) o.AppendLine("G " + F(gl.GetEndPoint(0).X) + " " + F(gl.GetEndPoint(0).Y) + " " + F(gl.GetEndPoint(1).X) + " " + F(gl.GetEndPoint(1).Y) + " " + g.Name);
                System.IO.File.WriteAllText(dumpPath, o.ToString(), new UTF8Encoding(false));
                sb.AppendLine("dump " + dumpPath);
            }
            if (!kv.TryGetValue("dir", out string dir)) return sb.ToString();
            BbLiraTask task = BbLiraTask.Load(dir);
            BbLiraLink link = BbLiraLink.Build(doc, task);
            sb.AppendLine("LINK " + link.Describe());
            string title = kv.TryGetValue("title", out string tt) ? tt : "Босоо нэмэлт";
            LiraSheet ls = task.Sheets.FirstOrDefault(s => s.Title == title);
            if (ls == null) return sb + "task sheet «" + title + "» алга: " + string.Join(", ", task.Sheets.Select(s => s.Title).Take(8));
            int zi = 0;
            foreach (LiraMark m in ls.Marks)
            {
                LiraSpec sp = ls.Spec(m.SpecId);
                double x0 = (m.Xs.Min() + link.Dx) / M, x1 = (m.Xs.Max() + link.Dx) / M, y0 = (m.Ys.Min() + link.Dy) / M, y1 = (m.Ys.Max() + link.Dy) / M;
                var inside = pts.Where(p => p[0] > x0 - 0.05 && p[0] < x1 + 0.05 && p[1] > y0 - 0.05 && p[1] < y1 + 0.05).ToList();
                double want = Math.Max(1, Math.Round((x1 - x0) * 304.8 / Math.Max(50, sp?.Step ?? 200)) + 1) * Math.Max(1, Math.Round((y1 - y0) * 304.8 / Math.Max(50, sp?.Step ?? 200)) + 1);
                if (kv.ContainsKey("dump")) System.IO.File.AppendAllText(kv["dump"], "Z " + F(x0) + " " + F(y0) + " " + F(x1) + " " + F(y1) + " " + sp?.D + " " + zi + Environment.NewLine);
                sb.AppendLine("ZONE " + (zi++) + " Ø" + sp?.D + " a" + sp?.Step + " shape " + m.Shape + " n" + m.Xs.Length + " revit x " + F(x0) + ".." + F(x1) + " y " + F(y0) + ".." + F(y1) + " | bars inside " + inside.Count + " of ≈" + want +
                    " | Ø " + string.Join(",", inside.GroupBy(p => p[2].ToString("0")).Select(g => g.Key + "×" + g.Count())));
            }
            // Бүсийн гадна байгаа босоо ширхэг.
            int outside = pts.Count(p => !ls.Marks.Any(m => p[0] > (m.Xs.Min() + link.Dx) / M - 0.05 && p[0] < (m.Xs.Max() + link.Dx) / M + 0.05 && p[1] > (m.Ys.Min() + link.Dy) / M - 0.05 && p[1] < (m.Ys.Max() + link.Dy) / M + 0.05));
            sb.AppendLine("bars outside all zones " + outside + " of " + pts.Count);
            return sb.ToString();
        }
    }
}
