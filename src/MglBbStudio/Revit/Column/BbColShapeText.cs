using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Алтан дүрэм rebarRule.ColVariableDetail (хэрэглэгч 2026-11-20): баганын «205 … ХЭСГИЙН ТОДОРХОЙЛОЛТ»-д нэг позицын A…F хувьсах бол хэлбэрийн
    /// зураг хэвээр, «A=… B=…» нийлмэл баганын оронд «A=800…1800 B=810 C=1000…2100» бичвэр (позиц бүрийн мин…макс) — нарийн баганад мөр шилжиж
    /// «800…» дээр, «1800» доор гарна.  Bending Detail (мин … макс) хувилбар хэт шахуу байв.  Утгыг арматур бүрт текст параметрт бичнэ
    /// (позицын бүх арматурт ижил утга тул түүвэрт «varies» гарахгүй).
    /// </summary>
    internal static class BbColShapeText
    {
        public const string ParamName = "Хэлбэрийн хэмжээ (мин…макс)";
        public static readonly Guid ParamGuid = new Guid("5c2e8a17-3d4b-4f9a-9b61-7e0d2c4a8f35");
        public const string Title = "Хэсгийн тодорхойлолт";
        /// <summary>Бичвэрийн баганын өргөн, мм — «A=800… 1800» нэг мөрөнд (хэрэглэгчийн засвар 2026-11-20: 16.1 → 21.3).</summary>
        public const double TextWidthMm = 21.3;

        /// <summary>Төсөлд текст параметр (Structural Rebar, instance, засагдахгүй) байхгүй бол нэмнэ.  Нээлттэй Transaction дотор.</summary>
        public static bool EnsureParam(Document doc, List<string> notes)
        {
            if (SharedParameterElement.Lookup(doc, ParamGuid) != null) return true;
            var app = doc.Application;
            string old = app.SharedParametersFilename;
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mgl-bb-shared-params-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                System.IO.File.WriteAllText(tmp, "");
                app.SharedParametersFilename = tmp;
                DefinitionFile df = app.OpenSharedParameterFile();
                DefinitionGroup g = df.Groups.Create("MGL ББ");
                Definition def = g.Definitions.Create(new ExternalDefinitionCreationOptions(ParamName, SpecTypeId.String.Text)
                {
                    GUID = ParamGuid, Visible = true, UserModifiable = false,
                    Description = "Позицын хэлбэрийн хэмжээ A…F, хувьсах бол мин…макс — MGL ББ Студи (баганын хэсгийн тодорхойлолт)",
                });
                CategorySet cs = app.Create.NewCategorySet();
                cs.Insert(Category.GetCategory(doc, BuiltInCategory.OST_Rebar));
                if (!doc.ParameterBindings.Insert(def, app.Create.NewInstanceBinding(cs), GroupTypeId.Construction))
                    doc.ParameterBindings.ReInsert(def, app.Create.NewInstanceBinding(cs), GroupTypeId.Construction);
                doc.Regenerate();
                try { SharedParameterElement.Lookup(doc, ParamGuid)?.GetDefinition()?.SetAllowVaryBetweenGroups(doc, true); } catch { }
                notes?.Add("Төсөлд «" + ParamName + "» параметрийг нэмэв.");
            }
            catch (Exception ex) { notes?.Add("«" + ParamName + "» параметр нэмж чадсангүй: " + ex.Message.Split((char)10)[0]); }
            finally
            {
                try { app.SharedParametersFilename = old ?? ""; } catch { }
                try { System.IO.File.Delete(tmp); } catch { }
            }
            return SharedParameterElement.Lookup(doc, ParamGuid) != null;
        }

        private static string Mm10(double ft) { return (Math.Round(ft * 304.8 / 10.0, MidpointRounding.AwayFromZero) * 10).ToString("0", CultureInfo.InvariantCulture); }

        /// <summary>Нийлмэл баганын нэг параметр (дундын эсвэл суурь) энэ арматурт.</summary>
        private static Parameter ParamOf(Document doc, Rebar r, ElementId pid)
        {
            try
            {
                if (pid.Value < 0) return r.get_Parameter((BuiltInParameter)(int)pid.Value);
                if (doc.GetElement(pid) is SharedParameterElement spe) return r.get_Parameter(spe.GuidValue);
                if (doc.GetElement(pid) is ParameterElement pe) return r.get_Parameter(pe.GetDefinition());
            }
            catch { }
            return null;
        }

        /// <summary>Арматурын хэлбэрийн параметрүүд (нэр → мм), хэлбэрийн тодорхойлолтын дарааллаар.</summary>
        private static List<KeyValuePair<string, double>> ShapeValues(Document doc, Rebar r)
        {
            var res = new List<KeyValuePair<string, double>>();
            try
            {
                var shape = doc.GetElement(r.GetShapeId()) as RebarShape;
                foreach (ElementId pid in shape.GetRebarShapeDefinition().GetParameters())
                {
                    if (!(doc.GetElement(pid) is SharedParameterElement spe)) continue;
                    Parameter p = r.get_Parameter(spe.GuidValue);
                    if (p == null || !p.HasValue || p.StorageType != StorageType.Double) continue;
                    res.Add(new KeyValuePair<string, double>(spe.Name, p.AsDouble() * 304.8));
                }
            }
            catch { }
            return res;
        }

        private static string Str(Element e, string name)
        {
            Parameter p = e.LookupParameter(name);
            if (p == null) return "";
            return p.StorageType == StorageType.String ? (p.AsString() ?? "") : p.StorageType == StorageType.Integer ? p.AsInteger().ToString() : (p.AsValueString() ?? "");
        }

        /// <summary>
        /// Түүврийн шүүлтүүрт (Partition, Бүлэглэл) тохирох арматурт позиц бүрийн «A=…» бичвэрийг бичиж, түүврийг хэлбэрийн зураг + бичвэр баганатай
        /// болгоно (өмнө Bending Detail болгосон бол буцаана).  Нээлттэй Transaction дотор.  Тайлбар буцаана.
        /// </summary>
        public static string Apply(Document doc, ViewSchedule vs, List<string> notes)
        {
            if (!EnsureParam(doc, notes)) return "параметр алга";
            ScheduleDefinition d = vs.Definition;
            // Шүүлтүүрийн мөрийн утгууд (Partition, Бүлэглэл …) — бүгд таарах арматур.
            var filters = new List<Tuple<string, string>>();
            for (int i = 0; i < d.GetFilterCount(); i++)
            {
                ScheduleFilter f = d.GetFilter(i);
                if (f.FilterType != ScheduleFilterType.Equal || !f.IsStringValue) continue;
                filters.Add(Tuple.Create(d.GetField(f.FieldId).GetName(), f.GetStringValue()));
            }
            if (filters.Count == 0) return "шүүлтүүр алга";
            var groups = new Dictionary<string, List<Rebar>>(StringComparer.Ordinal);
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                if (!filters.All(f => Str(r, f.Item1) == f.Item2)) continue;
                string key = Str(r, BbRebarPos.Param) + "|" + r.GetShapeId().Value + "|" + r.GetTypeId().Value;
                if (!groups.TryGetValue(key, out List<Rebar> l)) groups[key] = l = new List<Rebar>();
                l.Add(r);
            }
            // Анхны «A=… B=…» нийлмэл баганын параметрийн жагсаалт (угтвар, дагавар) — яг тэр хэмжээсүүд, тэр дарааллаар.
            ScheduleField combined = null;
            for (int i = 0; i < d.GetFieldCount(); i++) if (d.GetField(i).FieldType == ScheduleFieldType.CombinedParameter) combined = d.GetField(i);
            IList<TableCellCombinedParameterData> items = combined?.GetCombinedParameters();
            if (items == null || items.Count == 0) return "«A=… B=…» нийлмэл багана алга";
            Units units = doc.GetUnits();
            // Анхны баганын тоон хэлбэр (GATEWAY C: 10 мм-ээр бөөрөнхийлсөн — «B=180 C=100»).
            var fvo = new FormatValueOptions();
            try { FormatOptions fo = combined.GetFormatOptions(); if (fo != null && !fo.UseDefault) fvo.SetFormatOptions(fo); } catch { }
            int set = 0, failed = 0, varying = 0;
            foreach (var g in groups.Values)
            {
                var parts = new List<string>();
                foreach (TableCellCombinedParameterData it in items)
                {
                    var vals = new List<double>();
                    foreach (Rebar r in g)
                    {
                        Parameter p = ParamOf(doc, r, it.ParamId);
                        if (p != null && p.HasValue && p.StorageType == StorageType.Double) vals.Add(p.AsDouble());
                    }
                    if (vals.Count == 0) continue;
                    // Анхны нийлмэл багана 10 мм-ээр бөөрөнхийлж харуулдаг (172 → «170», 96 → «100», хэмжсэн) — ижил.
                    string lo = Mm10(vals.Min()), hi = Mm10(vals.Max());
                    // «…»-ийн араас зай — нарийн баганад «A=800…» дээр, «1800» доор шилжинэ (хэрэглэгчийн зураг 2026-11-20).
                    if (lo == hi) parts.Add((it.Prefix ?? "") + lo + (it.Suffix ?? ""));
                    else { parts.Add((it.Prefix ?? "") + lo + "… " + hi + (it.Suffix ?? "")); varying++; }
                }
                string text = string.Join(" ", parts.Select(x => x.Trim()));
                foreach (Rebar r in g)
                {
                    Parameter p = r.get_Parameter(ParamGuid);
                    if (p == null || (p.AsString() ?? "") == text) continue;
                    try { p.Set(text); set++; } catch { failed++; }
                }
            }
            string layout = Layout(doc, vs);
            return "позиц " + groups.Count + ", хувьсах хэмжээ " + varying + ", бичсэн " + set + (failed > 0 ? ", бичигдээгүй " + failed : "") + "; " + layout;
        }

        /// <summary>Багана: Bending Detail-ийг хасаж, хэлбэрийн зургийг харуулж, нийлмэл «A=…»-ийн оронд бичвэрийн баганыг (ижил өргөн) нэмнэ; толгой.</summary>
        private static string Layout(Document doc, ViewSchedule vs)
        {
            ScheduleDefinition d = vs.Definition;
            ScheduleField combined = null, image = null, mine = null;
            var remove = new List<ScheduleFieldId>();
            for (int i = 0; i < d.GetFieldCount(); i++)
            {
                ScheduleField f = d.GetField(i);
                if (f.FieldType == ScheduleFieldType.CombinedParameter) combined = f;
                else if (f.GetName() == "Shape Image") image = f;
                else if (f.ParameterId == SharedParameterElement.Lookup(doc, ParamGuid)?.Id) mine = f;
                else if (f.FieldType.ToString().IndexOf("Custom", StringComparison.OrdinalIgnoreCase) >= 0) remove.Add(f.FieldId);
            }
            foreach (ScheduleFieldId id in remove) { try { d.RemoveField(id); } catch { } }
            doc.Regenerate();
            UngroupAll(vs);
            if (image != null) { try { image.IsHidden = false; } catch { } }
            double w = TextWidthMm / 304.8;
            if (combined != null) { try { combined.IsHidden = true; } catch { } }
            if (mine == null)
            {
                SchedulableField sf = d.GetSchedulableFields().FirstOrDefault(x => x.ParameterId == SharedParameterElement.Lookup(doc, ParamGuid)?.Id);
                if (sf == null) return "баганад параметр олдсонгүй";
                int at = d.GetFieldOrder().ToList().FindIndex(id => image != null && id == image.FieldId);
                mine = at >= 0 ? d.InsertField(sf, at + 1) : d.AddField(sf);
            }
            try { mine.IsHidden = false; mine.ColumnHeading = ""; mine.GridColumnWidth = w; mine.SheetColumnWidth = w; mine.HorizontalAlignment = ScheduleHorizontalAlignment.Left; } catch { }
            doc.Regenerate();
            UngroupAll(vs);
            doc.Regenerate();
            int imgCol = -1, vis = 0;
            foreach (ScheduleFieldId id in d.GetFieldOrder())
            {
                ScheduleField f = d.GetField(id);
                if (f.IsHidden) continue;
                if (image != null && id == image.FieldId) imgCol = vis;
                vis++;
            }
            try { if (vis >= 2 && vs.CanGroupHeaders(0, 0, 0, vis - 1)) vs.GroupHeaders(0, 0, 0, vis - 1, Title); } catch { }
            doc.Regenerate();
            // «Загвар» гарчиг зураг + бичвэр хоёр баганыг хамарна: хоорондох хүрээг арилгана (хэрэглэгчийн засвар 2026-11-20).
            try
            {
                TableSectionData body = vs.GetTableData().GetSectionData(SectionType.Body);
                for (int r = 0; r < Math.Min(4, body.NumberOfRows) && imgCol >= 0 && imgCol + 1 < body.NumberOfColumns; r++)
                {
                    if ((vs.GetCellText(SectionType.Body, r, imgCol) ?? "").Trim() != (image?.ColumnHeading ?? "Загвар").Trim()) continue;
                    NoBorder(body, r, imgCol, right: true);
                    NoBorder(body, r, imgCol + 1, right: false);
                    break;
                }
            }
            catch { }
            return "хэлбэрийн зураг + бичвэр";
        }

        /// <summary>Түүвэрт «мин…макс» бичвэрийн багана аль хэдийн байгаа эсэх.</summary>
        public static bool HasField(Document doc, ViewSchedule vs)
        {
            ElementId pid = SharedParameterElement.Lookup(doc, ParamGuid)?.Id;
            if (pid == null) return false;
            ScheduleDefinition d = vs.Definition;
            for (int i = 0; i < d.GetFieldCount(); i++) if (d.GetField(i).ParameterId == pid) return true;
            return false;
        }

        /// <summary>Нүдний нэг талын хүрээг арилгана (бусад тал нь 0.13 нимгэн шугам хэвээр — хэрэглэгчийн засвартай ижил).</summary>
        private static void NoBorder(TableSectionData body, int r, int c, bool right)
        {
            TableCellStyle st = body.GetTableCellStyle(r, c);
            TableCellStyleOverrideOptions o = st.GetCellStyleOverrideOptions();
            o.BorderLeftLineStyle = o.BorderTopLineStyle = o.BorderRightLineStyle = o.BorderBottomLineStyle = true;
            st.SetCellStyleOverrideOptions(o);
            ElementId keep = st.BorderTopLineStyle;
            if (keep == null || keep == ElementId.InvalidElementId) keep = st.BorderBottomLineStyle;
            if (right) { st.BorderRightLineStyle = ElementId.InvalidElementId; if (st.BorderLeftLineStyle == ElementId.InvalidElementId) st.BorderLeftLineStyle = keep; }
            else { st.BorderLeftLineStyle = ElementId.InvalidElementId; if (st.BorderRightLineStyle == ElementId.InvalidElementId) st.BorderRightLineStyle = keep; }
            if (st.BorderTopLineStyle == ElementId.InvalidElementId) st.BorderTopLineStyle = keep;
            if (st.BorderBottomLineStyle == ElementId.InvalidElementId) st.BorderBottomLineStyle = keep;
            body.SetCellStyle(r, c, st);
        }

        /// <summary>Баганын толгойн бүх бүлгийг задална (Bending Detail хувилбарын нэмсэн «ХЭСГИЙН ТОДОРХОЙЛОЛТ» мөр ч).</summary>
        private static void UngroupAll(ViewSchedule vs)
        {
            for (int pass = 0; pass < 6; pass++)
            {
                bool any = false;
                int cols = 0;
                try { cols = vs.GetTableData().GetSectionData(SectionType.Body).NumberOfColumns; } catch { }
                for (int r = 0; r < 4; r++)
                    for (int c0 = 0; c0 < cols; c0++)
                        for (int c1 = cols - 1; c1 >= c0; c1--)
                        {
                            try { if (vs.CanUngroupHeaders(r, c0, r, c1)) { vs.UngroupHeaders(r, c0, r, c1); any = true; } } catch { }
                        }
                if (!any) break;
            }
        }
    }
}
