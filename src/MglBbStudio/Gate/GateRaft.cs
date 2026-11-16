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
