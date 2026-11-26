using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хувьсах урттай хучилтын 401 түүврийн «L» баганын бичвэр (хэрэглэгч 2026-11-26: «1 арга», алхам 100 мм, мөр нэмэгдэхгүй → «Мөрөнд алхмаар
    /// бичих»): позиц бүрийн бүх савааны уртаас <see cref="BbLengthText"/> — «3100÷12100 Δ1300» / «10100» / «6800 … 8300».  Утга нь арматур бүрийн
    /// текст параметрт (позицийн бүх олонлогт ижил тул түүврийн мөрөнд «varies» гарахгүй); түүвэрт «Арматурын урт»-ыг нууж оронд нь харуулна.
    /// </summary>
    internal static class BbSlabLenText
    {
        public const string ParamName = "Арматурын урт (хувьсах)";
        public static readonly Guid ParamGuid = new Guid("8a4d1f63-2b7e-4c90-a5d8-3f6e9b1c7e24");
        const string LenField = "Арматурын урт";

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
                Definition def = app.OpenSharedParameterFile().Groups.Create("MGL ББ").Definitions.Create(new ExternalDefinitionCreationOptions(ParamName, SpecTypeId.String.Text)
                {
                    GUID = ParamGuid, Visible = true, UserModifiable = false,
                    Description = "Хувьсах урттай позицийн урт: «эхний÷сүүлийн Δалхам» эсвэл «мин … макс», 100 мм-ээр — MGL ББ Студи (хучилтын түүвэр)",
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

        /// <summary>Саваа бүрийн урт, мм (дэгээ, нугаралттай төв шугам).</summary>
        public static List<double> BarLengths(Rebar r)
        {
            var res = new List<double>();
            try
            {
                int np = Math.Max(1, r.NumberOfBarPositions);
                for (int i = 0; i < np; i++)
                {
                    try { if (np > 1 && !r.IncludeFirstBar && i == 0) continue; if (np > 1 && !r.IncludeLastBar && i == np - 1) continue; } catch { }
                    double len = 0;
                    foreach (Curve c in r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, i)) len += c.Length;
                    if (len > 0) res.Add(len * 304.8);
                }
            }
            catch { }
            if (res.Count == 0 && r.Quantity > 0) res.AddRange(Enumerable.Repeat(r.TotalLength * 304.8 / r.Quantity, r.Quantity));
            return res;
        }

        static string Str(Element e, string name)
        {
            Parameter p = e.LookupParameter(name);
            if (p == null) return "";
            return p.StorageType == StorageType.String ? (p.AsString() ?? "") : p.StorageType == StorageType.Integer ? p.AsInteger().ToString() : (p.AsValueString() ?? "");
        }

        /// <summary>
        /// Арматурууд дээр позиц бүрийн (Partition + позиц + төрөл + хэлбэр — түүврийн мөр) бичвэрийг бичнэ; бичсэн тоо.  Параметр байхгүй бол
        /// <paramref name="create"/> үед нэмнэ.  Нээлттэй Transaction дотор.
        /// </summary>
        public static int Write(Document doc, IEnumerable<Rebar> rebars, bool create, List<string> notes)
        {
            if (SharedParameterElement.Lookup(doc, ParamGuid) == null && (!create || !EnsureParam(doc, notes))) return 0;
            int set = 0;
            foreach (var g in rebars.GroupBy(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + "|" + Str(r, BbRebarPos.Param) + "|" + r.GetTypeId().Value + "|" + r.GetShapeId().Value))
            {
                var list = g.ToList();
                string text = BbLengthText.Format(list.SelectMany(BarLengths), BbSlabVarSchedule.LengthClassStepMm);
                foreach (Rebar r in list)
                {
                    Parameter p = r.get_Parameter(ParamGuid);
                    if (p == null || (p.AsString() ?? "") == text) continue;
                    try { p.Set(text); set++; } catch { }
                }
            }
            return set;
        }

        /// <summary>
        /// 401 хувьсах түүвэр: шүүлтүүрт (Бүлэглэл …) тохирох хучилтын арматурт бичвэрийг бичиж, «Арматурын урт»-ын оронд (ижил өргөн, толгой) бичвэрийн
        /// баганыг харуулна.  Нээлттэй Transaction дотор.
        /// </summary>
        public static string Apply(Document doc, ViewSchedule vs, List<string> notes)
        {
            if (!EnsureParam(doc, notes)) return "параметр алга";
            ScheduleDefinition d = vs.Definition;
            var filters = new List<Tuple<string, string>>();
            for (int i = 0; i < d.GetFilterCount(); i++)
            {
                ScheduleFilter f = d.GetFilter(i);
                if (f.FilterType != ScheduleFilterType.Equal || !f.IsStringValue) continue;
                filters.Add(Tuple.Create(d.GetField(f.FieldId).GetName(), f.GetStringValue()));
            }
            if (filters.Count == 0) return "шүүлтүүр алга";
            var rb = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                .Where(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").StartsWith("ХУЧИЛТ ", StringComparison.Ordinal) && filters.All(f => Str(r, f.Item1) == f.Item2)).ToList();
            int n = Write(doc, rb, false, notes);
            ScheduleField len = null, mine = null;
            ElementId pid = SharedParameterElement.Lookup(doc, ParamGuid)?.Id;
            for (int i = 0; i < d.GetFieldCount(); i++)
            {
                ScheduleField f = d.GetField(i);
                if (f.ParameterId == pid) mine = f;
                else if (f.GetName() == LenField) len = f;
            }
            if (len == null) return "«" + LenField + "» багана алга — бичсэн " + n;
            if (mine == null)
            {
                SchedulableField sf = d.GetSchedulableFields().FirstOrDefault(x => x.ParameterId == pid);
                if (sf == null) return "баганад параметр олдсонгүй";
                int at = d.GetFieldOrder().ToList().FindIndex(id => id == len.FieldId);
                mine = at >= 0 ? d.InsertField(sf, at + 1) : d.AddField(sf);
            }
            try
            {
                mine.IsHidden = false;
                mine.ColumnHeading = len.ColumnHeading;
                mine.GridColumnWidth = len.GridColumnWidth;
                mine.SheetColumnWidth = len.SheetColumnWidth;
                mine.HorizontalAlignment = len.HorizontalAlignment;
                len.IsHidden = true;
            }
            catch (Exception ex) { return "багана — " + ex.Message.Split((char)10)[0]; }
            return "уртын бичвэр: арматур " + rb.Count + ", бичсэн " + n;
        }
    }
}
