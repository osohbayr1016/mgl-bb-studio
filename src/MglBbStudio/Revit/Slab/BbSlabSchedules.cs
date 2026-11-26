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
        public static List<ViewSchedule> Ensure(Document doc, string group, IList<string> marks, string suffix, StringBuilder sb, bool variable = false)
        {
            var res = new List<ViewSchedule>();
            var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate).ToList();
            // Хувьсах арматуртай хучилт (алтан дүрэм plate.SlabVariableSchedule): 401, 404 нэгдсэн, 402, эцэст нь 403 «variable» — хуудсан дээрх дараалал.
            foreach (string pre in variable ? new[] { "401.", "404.", "402.", "403." } : new[] { "401.", "403.", "402." })
            {
                ViewSchedule src = all.Where(v => (v.Name ?? "").StartsWith(pre, StringComparison.Ordinal) && v.Name.IndexOf("ХУЧИЛТ", StringComparison.Ordinal) >= 0 && v.Name.IndexOf('/') < 0)
                    .OrderBy(v => v.Name.Length).FirstOrDefault();
                if (src == null) { sb.AppendLine("  ! «" + pre + "…ХУЧИЛТ…» загвар алга"); continue; }
                foreach (string key in pre == "402." ? marks.Distinct().ToList() : new List<string> { suffix })
                {
                    string baseName = src.Name;
                    // «… Copy 1» мэт хуулбараас авсан загварын нэрийн сүүлийг хаяна (404: төсөлд цэвэр нэртэй загвар байхгүй байж болно).
                    int cp = baseName.IndexOf(" Copy ", StringComparison.Ordinal);
                    if (cp > 0) baseName = baseName.Substring(0, cp);
                    bool detail = variable && pre == "403.";
                    string name = baseName + " /" + key + "/" + (detail ? BbSlabVarSchedule.Suffix : "");
                    ViewSchedule vs = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == name);
                    if (vs != null && detail && ForceBuild) { doc.Delete(vs.Id); vs = null; }
                    if (vs == null)
                    {
                        // 403 variable: төсөлд аль хэдийн «… variable» түүвэр байвал (хэрэглэгчийн гараар зассан) түүнийг хувилна; үгүй бол кодоор байгуулна.
                        ViewSchedule from = src;
                        bool build = detail;
                        if (detail && !ForceBuild)
                        {
                            ViewSchedule have = all.Where(v => v.IsValidObject && (v.Name ?? "").StartsWith(pre, StringComparison.Ordinal) && v.Name.IndexOf("ХУЧИЛТ", StringComparison.Ordinal) >= 0 && v.Name.EndsWith(BbSlabVarSchedule.Suffix, StringComparison.Ordinal) && HasCustomField(v))
                                .OrderBy(v => v.Name.Length).FirstOrDefault();
                            if (have != null) { from = have; build = false; }
                        }
                        vs = doc.GetElement(from.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSchedule;
                        try { vs.Name = name; } catch { }
                        if (build) MakeDetailVariable(doc, vs, sb);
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
                    if (pre == "401.") SortByPosition(doc, vs, sb, lengthClassMm: variable ? BbSlabVarSchedule.LengthClassMm : 0);
                    if (variable) StyleVariable(doc, vs, pre, sb);
                    // «L» багана: «3100÷12100 Δ1300» (хэрэглэгч 2026-11-26 «Мөрөнд алхмаар бичих») — мөрийн тоо хэвээр.
                    if (variable && pre == "401.")
                    {
                        var ln = new List<string>();
                        try { sb.AppendLine("  «" + vs.Name + "» " + RevitSide.BbSlabLenText.Apply(doc, vs, ln)); } catch (Exception ex) { sb.AppendLine("  ! уртын бичвэр — " + ex.Message.Split((char)10)[0]); }
                        foreach (string x in ln) sb.AppendLine("  " + x);
                    }
                    res.Add(vs);
                }
            }
            return res;
        }

        /// <summary>Нэгдсэн түүврийн (404) «Арматур нийт = нийт жин × тоо»-ны тоо: ижил хийцийн тоо.</summary>
        public const string CountParam = "# Тоо ширхэг";

        /// <summary>
        /// Хучилтын арматурын «# Тоо ширхэг»-ийг ХООСОН бол бөглөнө (хэрэглэгч 2026-11-19, 7-18: 1-р давхрын арматурт 1 — үгүй бол 404-ийн «Арматур нийт» 0 гарна):
        /// тэр тэмдэгтэй хучилт хэдэн давхарт байгаагийн тоо (давтагдах давхрын арматурыг нэг давхарт л хийдэг — «17.90÷64.70» = 14), ганц бол 1.
        /// Инженерийн оруулсан утгыг хөндөхгүй.
        /// </summary>
        static int FillCount(Document doc, IList<Floor> floors)
        {
            int n = 0;
            var all = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().ToList();
            foreach (Floor f in floors)
            {
                string m = (BbGeom.Mark(f) ?? "").Trim();
                int cnt = m.Length == 0 ? 1 : Math.Max(1, all.Where(x => (BbGeom.Mark(x) ?? "").Trim() == m).Select(x => x.LevelId.Value).Distinct().Count());
                foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, f))
                {
                    Parameter p = r.LookupParameter(CountParam);
                    if (p == null || p.IsReadOnly) continue;
                    try
                    {
                        if (p.StorageType == StorageType.Integer) { if (p.HasValue && p.AsInteger() != 0) continue; p.Set(cnt); n++; }
                        else if (p.StorageType == StorageType.Double) { if (p.HasValue && Math.Abs(p.AsDouble()) > 1e-9) continue; p.Set((double)cnt); n++; }
                        else if (p.StorageType == StorageType.String) { if (!string.IsNullOrEmpty(p.AsString())) continue; p.Set(cnt.ToString()); n++; }
                    }
                    catch { }
                }
            }
            return n;
        }

        /// <summary>Зөвхөн gate (туршилт): төсөлд «… variable» түүвэр байсан ч 403-ыг кодоор байгуулна.</summary>
        internal static bool ForceBuild;

        /// <summary>Хучилтуудын арматурт урт нь хувьсах (variable) олонлог байгаа эсэх.</summary>
        public static bool HasVarying(Document doc, IEnumerable<Floor> floors)
        {
            foreach (Floor f in floors)
                foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, f))
                {
                    if (BbSlabRebarGen.IsVarying(r)) return true;   // free-form («Нэгтгэх»-ийн хувьсах) орно
#if REVIT2027 || REVIT2026
                    try { var acc = r.GetShapeDrivenAccessor(); if (acc != null && acc.UseRebarConstraintsToProduceVaryingBars) return true; } catch { }
#else
                    try { if (r.DistributionType == Autodesk.Revit.DB.Structure.DistributionType.VaryingLength) return true; } catch { }
#endif
                }
            return false;
        }

        static ScheduleFieldType? CustomType()
        {
            return Enum.TryParse("CustomField", out ScheduleFieldType t) ? t : (ScheduleFieldType?)null;
        }

        static bool HasCustomField(ViewSchedule vs)
        {
            ScheduleFieldType? ct = CustomType();
            if (ct == null) return false;
            try { ScheduleDefinition d = vs.Definition; for (int i = 0; i < d.GetFieldCount(); i++) if (d.GetField(i).FieldType == ct.Value && !d.GetField(i).IsHidden) return true; } catch { }
            return false;
        }

        static void SetWidths(ScheduleDefinition d, Dictionary<string, double> widths)
        {
            for (int i = 0; i < d.GetFieldCount(); i++)
            {
                ScheduleField f = d.GetField(i);
                if (f.IsHidden || !widths.TryGetValue(f.GetName(), out double w)) continue;
                try { if (Math.Abs(f.GridColumnWidth * 304.8 - w) > 0.05) f.GridColumnWidth = w / 304.8; } catch { }
                try { if (Math.Abs(f.SheetColumnWidth * 304.8 - w) > 0.05) f.SheetColumnWidth = w / 304.8; } catch { }
            }
        }

        /// <summary>Хувьсах арматуртай хучилтын түүврийн хэв маяг (<see cref="BbSlabVarSchedule"/>): баганын өргөн, нэгж жин нэг утгаар, эзлэхүүн голлосон.</summary>
        static void StyleVariable(Document doc, ViewSchedule vs, string pre, StringBuilder sb)
        {
            try
            {
                ScheduleDefinition d = vs.Definition;
                if (pre == "401.")
                {
                    SetWidths(d, BbSlabVarSchedule.RebarWidths);
                    for (int i = 0; i < d.GetFieldCount(); i++)
                    {
                        ScheduleField f = d.GetField(i);
                        if (f.GetName() != BbSlabVarSchedule.UnitWeightField) continue;
                        try { if (f.DisplayType != ScheduleFieldDisplayType.Max) f.DisplayType = ScheduleFieldDisplayType.Max; } catch { }
                        try
                        {
                            FormatOptions fo = f.GetFormatOptions();
                            if (fo == null || fo.UseDefault || Math.Abs(fo.Accuracy - BbSlabVarSchedule.UnitWeightAccuracy) > 1e-6)
                            {
                                foreach (ForgeTypeId u in new[] { fo != null && !fo.UseDefault ? fo.GetUnitTypeId() : UnitTypeId.Fixed, UnitTypeId.Fixed, UnitTypeId.General })
                                {
                                    try { var nf = new FormatOptions(u) { Accuracy = BbSlabVarSchedule.UnitWeightAccuracy }; f.SetFormatOptions(nf); break; } catch { }
                                }
                            }
                        }
                        catch { }
                    }
                }
                else if (pre == "404.") SetWidths(d, BbSlabVarSchedule.SummaryWidths);
                else if (pre == "402.")
                {
                    SetWidths(d, BbSlabVarSchedule.ConcreteWidths);
                    for (int i = 0; i < d.GetFieldCount(); i++)
                    {
                        ScheduleField f = d.GetField(i);
                        if (f.GetName() == BbSlabVarSchedule.ConcreteCentered) { try { if (f.HorizontalAlignment != ScheduleHorizontalAlignment.Center) f.HorizontalAlignment = ScheduleHorizontalAlignment.Center; } catch { } }
                    }
                }
            }
            catch (Exception ex) { sb.AppendLine("  ! «" + vs.Name + "»: хэв маяг — " + ex.Message.Split((char)10)[0]); }
        }

        /// <summary>
        /// 403 «variable»-ыг төслийн энгийн «403 … ХЭСГИЙН ТОДОРХОЙЛОЛТ» загвараас кодоор байгуулна (төсөлд бэлэн «… variable» түүвэр байхгүй үед — өөр төсөл,
        /// өөр компьютер): хэлбэрийн зураг ба «A=… B=…» нийлмэл баганыг нууж, Revit-ийн «Bending Detail» (нугалалтын зураг, хувьсах хэрчимд хамгийн бага …
        /// их) баганыг нэмнэ.  Bending Detail-ийн API-г тусгалаар (reflection) дуудна — байхгүй хувилбарт энгийн 403 хэвээр үлдэнэ.
        /// </summary>
        /// <summary>Түүвэрт харагдах Bending Detail багана байгаа эсэх.</summary>
        internal static bool HasBendingField(ViewSchedule vs)
        {
            try
            {
                ScheduleFieldType? ct = CustomType();
                ScheduleDefinition d = vs.Definition;
                for (int i = 0; i < d.GetFieldCount(); i++)
                    if (ct != null && d.GetField(i).FieldType == ct.Value && !d.GetField(i).IsHidden) return true;
            }
            catch { }
            return false;
        }

        /// <summary>Түүврийн их биед «varies» / «variable» нүд байгаа эсэх (Bending Detail-д аль хэдийн шилжсэн бол false).</summary>
        internal static bool HasVariesCells(ViewSchedule vs)
        {
            try
            {
                ScheduleFieldType? ct = CustomType();
                ScheduleDefinition d = vs.Definition;
                for (int i = 0; i < d.GetFieldCount(); i++)
                    if (ct != null && d.GetField(i).FieldType == ct.Value && !d.GetField(i).IsHidden) return false;
                TableSectionData body = vs.GetTableData().GetSectionData(SectionType.Body);
                for (int r = 0; r < body.NumberOfRows; r++)
                    for (int c = 0; c < body.NumberOfColumns; c++)
                    {
                        string t = vs.GetCellText(SectionType.Body, r, c) ?? "";
                        if (t.IndexOf("varies", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("variable", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Bending Detail баганын өргөн (<paramref name="widthMm"/> &gt; 0), хэрчмийн хэмжээсийн төрөл (<paramref name="dimType"/>), хэмжээсийн зай
        /// (<paramref name="offsetMm"/> ≥ 0) — байгаа түүвэрт.  Тайлбар мөр буцаана.
        /// </summary>
        internal static string FormatDetail(Document doc, ViewSchedule vs, double widthMm, string dimType, double offsetMm)
        {
            ScheduleFieldType? ct = CustomType();
            ScheduleDefinition d = vs.Definition;
            ScheduleField nf = null;
            for (int i = 0; i < d.GetFieldCount(); i++)
                if (ct != null && d.GetField(i).FieldType == ct.Value && !d.GetField(i).IsHidden) nf = d.GetField(i);
            if (nf == null) return "Bending Detail багана алга";
            var res = new List<string>();
            if (widthMm > 0) { try { nf.GridColumnWidth = widthMm / 304.8; nf.SheetColumnWidth = widthMm / 304.8; res.Add("w " + widthMm); } catch (Exception ex) { res.Add("w ! " + ex.Message); } }
            if (dimType != null || offsetMm >= 0)
            {
                try
                {
                    object cd = nf.GetType().GetMethod("GetCustomFieldData").Invoke(nf, null);
                    object cp = cd.GetType().GetMethod("GetCustomFieldProperties").Invoke(cd, null);
                    Type pt = cp.GetType();
                    if (dimType != null)
                    {
                        DimensionType dt = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(x => x.Name == dimType);
                        if (dt != null) { pt.GetProperty("SegmentLengthDimensionTypeId")?.SetValue(cp, dt.Id, null); res.Add("dim «" + dimType + "»"); }
                        else res.Add("dim «" + dimType + "» алга");
                    }
                    if (offsetMm >= 0) { pt.GetProperty("SegmentLengthDimensionsOffset")?.SetValue(cp, offsetMm / 304.8, null); res.Add("off " + offsetMm); }
                    cd.GetType().GetMethod("SetCustomFieldProperties").Invoke(cd, new[] { cp });
                }
                catch (Exception ex) { res.Add("props ! " + (ex.InnerException ?? ex).Message.Split((char)10)[0]); }
            }
            return string.Join(", ", res);
        }

        internal static void MakeDetailVariable(Document doc, ViewSchedule vs, StringBuilder sb)
        {
            try
            {
                ScheduleFieldType? ct = CustomType();
                ScheduleDefinition d = vs.Definition;
                SchedulableField bend = ct == null ? null : d.GetSchedulableFields().Where(x => x.FieldType == ct.Value)
                    .OrderByDescending(x => { try { return (x.GetName(doc) ?? "").IndexOf("Bending", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0; } catch { return 0; } }).FirstOrDefault();
                if (bend == null) { sb.AppendLine("  ! «" + vs.Name + "»: энэ Revit-д «Bending Detail» түүврийн багана алга — энгийн хэсгийн тодорхойлолт хэвээр."); return; }
                ScheduleField pos = null;
                for (int i = 0; i < d.GetFieldCount(); i++)
                {
                    ScheduleField f = d.GetField(i);
                    string n = f.GetName();
                    if (n == BbRebarPos.Param) { pos = f; continue; }
                    if (f.IsHidden) continue;
                    // Позицоос бусад харагдах багана (хэлбэрийн зураг, «A=… B=…» нийлмэл) нуугдана.
                    try { f.IsHidden = true; } catch { }
                }
                if (pos != null)
                {
                    try { pos.IsHidden = false; pos.ColumnHeading = BbSlabVarSchedule.PosHeading; pos.GridColumnWidth = BbSlabVarSchedule.PosWidthMm / 304.8; pos.SheetColumnWidth = BbSlabVarSchedule.PosWidthMm / 304.8; pos.HorizontalAlignment = ScheduleHorizontalAlignment.Center; } catch { }
                }
                ScheduleField nf = d.AddField(bend);
                try { nf.ColumnHeading = BbSlabVarSchedule.DetailHeading; nf.GridColumnWidth = BbSlabVarSchedule.DetailWidthMm / 304.8; nf.SheetColumnWidth = BbSlabVarSchedule.DetailWidthMm / 304.8; nf.HorizontalAlignment = ScheduleHorizontalAlignment.Center; } catch { }
                // Bending Detail-ийн тохиргоо.
                try
                {
                    object cd = nf.GetType().GetMethod("GetCustomFieldData").Invoke(nf, null);
                    Type pt = typeof(Autodesk.Revit.DB.Structure.Rebar).Assembly.GetType("Autodesk.Revit.DB.Structure.BendingDetailCustomFieldProperties");
                    // Одоогийн (өгөгдмөл) тохиргоог авч өөрчилнө; авч чадахгүй бол шинээр үүсгэнэ.
                    object cp = null;
                    try { cp = cd.GetType().GetMethod("GetCustomFieldProperties").Invoke(cd, null); } catch { }
                    if (cp == null || !pt.IsInstanceOfType(cp))
                    {
                        System.Reflection.ConstructorInfo ci = pt.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 1);
                        cp = ci.Invoke(new object[] { doc });
                    }
                    foreach (KeyValuePair<string, string> kv in BbSlabVarSchedule.DetailProps)
                    {
                        System.Reflection.PropertyInfo pi = pt.GetProperty(kv.Key);
                        if (pi == null || !pi.CanWrite) continue;
                        try
                        {
                            object v = pi.PropertyType.IsEnum ? Enum.Parse(pi.PropertyType, kv.Value) : pi.PropertyType == typeof(bool) ? (object)bool.Parse(kv.Value)
                                : pi.PropertyType == typeof(double) ? (object)(double.Parse(kv.Value, System.Globalization.CultureInfo.InvariantCulture) / 304.8) : null;
                            if (v != null) pi.SetValue(cp, v, null);
                        }
                        catch { }
                    }
                    DimensionType dt = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(x => x.Name == BbSlabVarSchedule.DetailDimType);
                    if (dt != null) { try { pt.GetProperty("SegmentLengthDimensionTypeId")?.SetValue(cp, dt.Id, null); } catch { } }
                    cd.GetType().GetMethod("SetCustomFieldProperties").Invoke(cd, new[] { cp });
                }
                catch (Exception ex) { sb.AppendLine("  ! «" + vs.Name + "»: Bending Detail тохиргоо — " + (ex.InnerException ?? ex).Message.Split((char)10)[0]); }
                doc.Regenerate();
                // Баганын толгойн бүлэг «ХЭСГИЙН ТОДОРХОЙЛОЛТ» хоёр баганыг хамарна.
                try
                {
                    if (vs.CanUngroupHeaders(0, 0, 0, 0)) vs.UngroupHeaders(0, 0, 0, 0);
                    doc.Regenerate();
                    if (vs.CanGroupHeaders(0, 0, 0, 1)) vs.GroupHeaders(0, 0, 0, 1, BbSlabVarSchedule.DetailGroupTitle);
                }
                catch (Exception ex) { sb.AppendLine("  ! «" + vs.Name + "»: толгойн бүлэг — " + ex.Message.Split((char)10)[0]); }
            }
            catch (Exception ex) { sb.AppendLine("  ! «" + vs.Name + "»: variable хэсгийн тодорхойлолт — " + ex.Message.Split((char)10)[0]); }
        }

        /// <summary>
        /// Арматурын түүврийг GATEWAY A-ийн «701 … /variable/» шиг позицийн дугаараар бүлэглэнэ: Partition (толгойтой) → «Арматур поз» → диаметр → Shape.
        /// Төслийн «401» загвар уртаар эрэмбэлдэг тул ташуу ирмэгийн хувьсах урттай олонлогийн саваа бүр тусдаа мөр болж (77.70-д 362 мөр), бүгд
        /// нэг позицийн дугаартай гардаг байв (хэрэглэгч 2026-11-18: «хучилтуудыг дугаарлаад түүврийг зас»).
        /// </summary>
        /// <param name="minMax">false (цутгамал хана, 2026-11-26): позиц нэг урттай тул «мин … макс» биш энгийн утга — өмнө тавьсан MinMax-ыг буцаана.</param>
        /// <param name="lengthClassMm">&gt; 0: хувьсах позицийн уртын ангилал (хучилт, одоогоор унтраалттай — <see cref="BbSlabVarSchedule.LengthClassMm"/>).</param>
        internal static void SortByPosition(Document doc, ViewSchedule vs, StringBuilder sb, bool minMax = true, double lengthClassMm = 0)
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
                foreach (string nm in lengthClassMm > 0 ? new[] { "Нэгж жин, кг" } : new[] { "Арматурын урт", "Нэгж жин, кг" })
                {
                    for (int i = 0; i < d.GetFieldCount(); i++)
                    {
                        ScheduleField sf0 = d.GetField(i);
                        if (sf0.GetName() != nm) continue;
                        ScheduleFieldDisplayType disp = minMax ? ScheduleFieldDisplayType.MinMax : ScheduleFieldDisplayType.Standard;
                        try { if (sf0.DisplayType != disp && (minMax || sf0.DisplayType == ScheduleFieldDisplayType.MinMax)) sf0.DisplayType = disp; } catch { }
                    }
                }
                ScheduleField part = F("Partition"), pos = F(BbRebarPos.Param), dia = F("Арматурын Диаметр") ?? F("Bar Diameter"), shape = F("Shape");
                if (part == null || pos == null) { sb.AppendLine("  ! «" + vs.Name + "»: Partition / позицийн талбар алга — эрэмбэ хэвээр"); return; }
                var want = new List<ScheduleField> { part, pos };
                if (dia != null) want.Add(dia);
                // Хувьсах урттай позицийн уртын ангилал (хэрэглэгч 2026-11-26 «1 арга»): нэг позицийн доор урт нь lengthClassMm алхмаар тоймлогдсон
                // мөр бүр (тайрах урт + тоо + жин) — «7130 … 7230» ганц мөр тайрагчид саваа бүрийн уртыг хэлдэггүй.  Зөвхөн харуулах тоймлолт; арматур хөндөгдөхгүй.
                // Revit: түүврийн талбарын тоймлолт зөвхөн Nearest (Up-ыг татгалзана), эрэмбийн талбар ≤ 4 — Shape-ийг орхино (позиц нь хэлбэрийг аль хэдийн ялгадаг).
                if (lengthClassMm <= 0 && shape != null) want.Add(shape);
                if (lengthClassMm > 0)
                {
                    ScheduleField len = null;
                    for (int i = 0; i < d.GetFieldCount() && len == null; i++) if (d.GetField(i).GetName() == "Арматурын урт") len = d.GetField(i);
                    if (len == null) sb.AppendLine("  ! «" + vs.Name + "»: «Арматурын урт» талбар алга — уртын ангилалгүй");
                    else
                    {
                        try
                        {
                            FormatOptions fo = len.GetFormatOptions();
                            bool ok = fo != null && !fo.UseDefault && Math.Abs(fo.Accuracy - lengthClassMm) < 1e-6;
                            if (!ok) len.SetFormatOptions(new FormatOptions(UnitTypeId.Millimeters) { Accuracy = lengthClassMm });
                            // Мөр бүр нэг ангилал — «10700 … 10700» биш ганц утга.
                            if (len.DisplayType != ScheduleFieldDisplayType.Standard) len.DisplayType = ScheduleFieldDisplayType.Standard;
                        }
                        catch (Exception ex) { sb.AppendLine("  ! «" + vs.Name + "»: уртын тоймлолт — " + ex.Message.Split((char)10)[0]); }
                        want.Add(len);
                    }
                }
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
            return RunSlab(doc, BbPlates.SlabLevelMarks(doc, seed), std, dry, null).Insert(0, sb.ToString());
        }

        /// <summary>Нэг түвшний (тэмдгүүдээр нэгтгэсэн) хучилтын түүврийн хуудас.  Өөрийн Transaction.  <paramref name="madeSheets"/>: үүссэн хуудсууд.</summary>
        public static string RunSlab(Document doc, BbSlabLevel sl, BbStandard std, bool dry, List<ViewSheet> madeSheets)
        {
            var sb = new StringBuilder();
            Floor seed = sl.Floors.OrderByDescending(BbGeom.RebarCount).First();
            bool variable = std.Plate.SlabVariableSchedule && HasVarying(doc, sl.Floors);
            List<string> marks = sl.Floors.Select(f => BbGeom.Mark(f).Trim()).Distinct().ToList();
            // Бүлэглэл: арматурт бодитоор байгаа утга (үгүй бол дүрмийн нэр).
            string group = sl.Floors.SelectMany(f => BbBeamRebarGen.RebarsOf(doc, f)).Select(r => r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString()).Where(x => !string.IsNullOrEmpty(x))
                .GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? BbSlabRebarGen.LevelGroup(doc, seed);
            string title = sl.LevelText + " ТҮВШНИЙ ХУЧИЛТЫН МАТЕРИАЛЫН ТҮҮВЭР";
            sb.AppendLine(title + " — бүлэглэл «" + group + "», тэмдэг " + string.Join(", ", marks) + (variable ? " · хувьсах арматуртай хучилтын түүвэр (алтан дүрэм)" : ""));
            var issues = new List<BbIssue>(); var notes = new List<string>();
            using (var t = new Transaction(doc, "MGL ББ: хучилтын түүврийн хуудас"))
            {
                t.Start();
                BbFrameSectionFix.Quiet(t);
                // Хуучин хуудсуудын дугаарыг шинэ хуудсуудад дарааллаар нь буцааж өгнө (дахин үүсгэхэд дугаарлалт эвдрэхгүй).
                var oldNums = new List<string>();
                foreach (ViewSheet old in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => s.Name == title).OrderBy(s => s.SheetNumber.Length).ThenBy(s => s.SheetNumber, StringComparer.Ordinal).ToList())
                {
                    sb.AppendLine("  хуучин хуудас " + old.SheetNumber + " устгав");
                    oldNums.Add(old.SheetNumber);
                    doc.Delete(old.Id);
                }
                string key = marks.OrderBy(m => m, StringComparer.Ordinal).Last();
                int gi = (group ?? "").IndexOf('/');
                if (gi >= 0) key = group.Substring(gi).Trim('/');
                int filled = FillCount(doc, sl.Floors);
                if (filled > 0) sb.AppendLine("  арматурын «" + CountParam + "» " + filled + " олонлогт бөглөв");
                List<ViewSchedule> scheds = Ensure(doc, group, marks, key, sb, variable);
                doc.Regenerate();
                // Хуудаснууд дамжин зүүнээс баруун тийш: өндөр түүврийг (арматур, хэсгийн тодорхойлолт) хуудасны өндрөөр хэсэглэж, багтахгүй болмогц
                // дараагийн хуудас.  Жижиг (бетон) түүврүүд сүүлийн баганад дээрээс доош.
                var sheets = new List<ViewSheet>();
                double mm = 1 / 304.8, left = 0, right = 0, top = 0, avail = 0, cursor = 0, colY = 0, colW = 0;
                // Хувьсах хэв маяг: хэсгүүд шүргэлцэнэ, жижиг түүврүүд өндөр түүврийн сүүлийн (богино) хэсгийн доор залгана.
                double segGap = variable ? BbSlabVarSchedule.SegmentGapMm * mm : 4 * mm, stackGap = variable ? BbSlabVarSchedule.StackGapMm * mm : 4 * mm, schedGap = variable ? BbSlabVarSchedule.ScheduleGapMm * mm : 4 * mm;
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
                        if (colY - h < top - avail - mm) { cursor += colW + schedGap; colY = top; colW = 0; }
                        if (cursor + w > right) { doc.Delete(whole.Id); if (!NewSheet()) break; whole = ScheduleSheetInstance.Create(doc, sheets[sheets.Count - 1].Id, vs.Id, new XYZ(left, top, 0)); doc.Regenerate(); wb = whole.get_BoundingBox(sheets[sheets.Count - 1]); }
                        whole.Point = new XYZ(whole.Point.X + (cursor - wb.Min.X), whole.Point.Y + (colY - wb.Max.Y), 0);
                        colY -= h + stackGap; colW = Math.Max(colW, w);
                        n++;
                        continue;
                    }
                    doc.Delete(whole.Id);
                    if (colW > 0) { cursor += colW + schedGap; colY = top; colW = 0; }
                    bool ok = false;
                    // Хувьсах хэв маяг: хэсэг бүр тогтмол өндөртэй (401: 268, 403: 264 мм), үлдэгдэл нь сүүлийн хэсэгт.
                    double segH = !variable ? 0 : Math.Min(avail - 24 * mm, (vs.Name.StartsWith("403.", StringComparison.Ordinal) ? BbSlabVarSchedule.DetailSegmentMm : BbSlabVarSchedule.RebarSegmentMm) * mm);
                    double lastX = 0, lastW = 0, lastBottom = 0;
                    for (int parts = Math.Max(2, (int)Math.Ceiling(h / (variable ? segH : avail * 0.9))); parts <= 40 && !ok; parts++)
                    {
                        try { for (int guard = 0; guard < 60 && vs.IsSplit() && vs.GetSegmentCount() > 1; guard++) vs.MergeSegments(0, 1); } catch { }
                        vs.Split(parts);
                        if (variable) for (int k = 0; k < parts - 1; k++) { try { vs.SetSegmentHeight(k, segH); } catch { } }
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
                            lastX = cursor; lastW = sw; lastBottom = top - sh;
                            cursor += sw + segGap;
                            made.Add(si);
                        }
                        if (!tooTall)
                        {
                            ok = true; n++; sb.AppendLine("  «" + vs.Name + "» " + segs + " хэсэг");
                            // Дараагийн жижиг түүврүүд сүүлийн хэсгийн доор залгана.
                            if (variable) { cursor = lastX; colW = lastW; colY = lastBottom - stackGap; }
                            break;
                        }
                        // Дахин оролдоно: энэ оролдлогын хэсгүүд ба шинээр нээсэн хуудсуудыг буцаана.
                        foreach (ScheduleSheetInstance q in made) { try { doc.Delete(q.Id); } catch { } }
                        while (sheets.Count > sheet0) { try { doc.Delete(sheets[sheets.Count - 1].Id); } catch { } sheets.RemoveAt(sheets.Count - 1); }
                        cursor = cur0;
                    }
                    if (!ok) sb.AppendLine("  ! «" + vs.Name + "» хуудсанд багтсангүй");
                }
                for (int i = 0; i < sheets.Count && i < oldNums.Count; i++)
                {
                    if (sheets[i].SheetNumber == oldNums[i]) continue;
                    try { sheets[i].SheetNumber = oldNums[i]; } catch (Exception ex) { sb.AppendLine("  ! дугаар " + oldNums[i] + ": " + ex.Message.Split((char)10)[0]); }
                }
                foreach (ViewSheet sx in sheets) sb.AppendLine("  sheet " + sx.SheetNumber + " «" + sx.Name + "»");
                if (madeSheets != null && !dry) madeSheets.AddRange(sheets);
                sb.AppendLine("  түүвэр " + n + " / " + scheds.Count);
                foreach (string nn in notes) sb.AppendLine("  note " + nn);
                sb.AppendLine(dry ? "dry " + t.RollBack() : "commit " + t.Commit());
            }
            return sb.ToString();
        }
    }
}
