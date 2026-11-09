using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>Нэг өнгөний бүлэг: тухайн өнгөөр будах төрлүүд.</summary>
    internal sealed class BbColorGroup
    {
        public string Label = "";
        public byte R, G, B;
        public readonly List<ElementId> Types = new List<ElementId>();
        public readonly HashSet<ElementId> Categories = new HashSet<ElementId>();
        public int Count;
        public string Hex { get { return "#" + R.ToString("X2") + G.ToString("X2") + B.ToString("X2"); } }
    }

    /// <summary>Загварын нэг төрөл (будах нэгж).</summary>
    internal sealed class BbColorType
    {
        public ElementId TypeId;
        public ElementId CategoryId;
        public string Category = "";
        public BbColorTarget Target;
    }

    /// <summary>
    /// «Өнгөөр ялгах»: Revit-ийн төрлүүдийг бүлэглэж (хэмжээг төрлийн / элементийн параметрээс), өнгө бүрт НЭГ view filter («MGL Өнгө · …», Type = …)
    /// үүсгэж харагдацад нэмнэ.  Элемент бүрт override хийхгүй — хэрэглэгчийн өөрийн override хөндөгдөхгүй, шинэ элемент автоматаар будагдана,
    /// «Өнгө арилгах» нь зөвхөн энэ нэртэй filter-ийг авна.  Нээлттэй Transaction дотор (<see cref="Apply"/>, <see cref="Clear"/>).
    /// </summary>
    internal static class BbColorize
    {
        public const string Prefix = "MGL Өнгө · ";

        public static readonly KeyValuePair<BuiltInCategory, string>[] Kinds =
        {
            new KeyValuePair<BuiltInCategory, string>(BuiltInCategory.OST_StructuralFraming, "Дамнуруу"),
            new KeyValuePair<BuiltInCategory, string>(BuiltInCategory.OST_StructuralColumns, "Багана"),
            new KeyValuePair<BuiltInCategory, string>(BuiltInCategory.OST_Walls, "Хана"),
            new KeyValuePair<BuiltInCategory, string>(BuiltInCategory.OST_Floors, "Хучилт"),
            new KeyValuePair<BuiltInCategory, string>(BuiltInCategory.OST_StructuralFoundation, "Суурь"),
        };

        private static readonly string[][] SizeParams =
        {
            new[] { "b", "h" }, new[] { "B", "H" }, new[] { "Width", "Height" }, new[] { "Width", "Depth" }, new[] { "Ширина", "Высота" },
            new[] { "ширина", "высота" }, new[] { "Өргөн", "Өндөр" }, new[] { "bf", "d" }, new[] { "b", "d" },
        };

        /// <summary>Загварын (харагдацаас үл хамааран) ангиллын элементүүдийг төрлөөр.</summary>
        public static List<BbColorType> Collect(Document doc, IEnumerable<BuiltInCategory> cats)
        {
            var res = new Dictionary<long, BbColorType>();
            var filter = new ElementMulticategoryFilter(cats.ToList());
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(filter).WhereElementIsNotElementType())
            {
                ElementId tid = e.GetTypeId();
                if (tid == null || tid == ElementId.InvalidElementId || e.Category == null) continue;
                if (e is FamilyInstance fi && fi.SuperComponent != null) continue;     // дэд элемент
                if (!res.TryGetValue(tid.Value, out BbColorType t))
                {
                    ElementType et = doc.GetElement(tid) as ElementType;
                    if (et == null) continue;
                    string fam = et is FamilySymbol fs ? fs.FamilyName : et.FamilyName;
                    t = new BbColorType
                    {
                        TypeId = tid,
                        CategoryId = e.Category.Id,
                        Category = e.Category.Name,
                        Target = new BbColorTarget { Name = (string.IsNullOrEmpty(fam) ? "" : fam + " : ") + et.Name, SizeMm = Size(doc, et, e) },
                    };
                    res[tid.Value] = t;
                }
                t.Target.Count++;
            }
            return res.Values.OrderBy(x => x.Category, StringComparer.CurrentCulture).ThenBy(x => x.Target.Name, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>Огтлолын хэмжээ (мм): хана / хучилт — зузаан; саваа — b × h (төрөл, дараа нь элементийн параметр, эцэст нь төрлийн нэр).</summary>
        private static double[] Size(Document doc, ElementType et, Element sample)
        {
            try
            {
                if (et is WallType wt) return new[] { Mm(wt.Width) };
                if (et is FloorType ft)
                {
                    double th = ft.get_Parameter(BuiltInParameter.FLOOR_ATTR_DEFAULT_THICKNESS_PARAM)?.AsDouble() ?? 0;
                    if (th <= 0) th = ft.GetCompoundStructure()?.GetWidth() ?? 0;
                    if (th > 0) return new[] { Mm(th) };
                }
                foreach (string[] pair in SizeParams)
                {
                    double a = Len(et, pair[0]), b = Len(et, pair[1]);
                    if (a <= 0 || b <= 0) { a = a > 0 ? a : Len(sample, pair[0]); b = b > 0 ? b : Len(sample, pair[1]); }
                    if (a > 0 && b > 0) return new[] { Mm(a), Mm(b) };
                }
            }
            catch (Exception) { }
            // «400x600», «40x60» (бүгд ≤ 150 бол см гэж үзнэ).
            double[] n = BbColorTable.SizeMm(et.Name);
            if (n.Length > 0 && n.All(x => x <= 150)) n = n.Select(x => x * 10).ToArray();
            return n;
        }

        private static double Len(Element e, string name)
        {
            if (e == null) return 0;
            Parameter p = e.LookupParameter(name);
            return p != null && p.StorageType == StorageType.Double && p.HasValue ? p.AsDouble() : 0;
        }

        private static double Mm(double ft) { return Math.Round(ft * 304.8, 1); }

        /// <summary>Харагдацад өнгө тавьж болох эсэх (төлөвлөгөө, огтлол, дэлгээс, 3D, detail).</summary>
        public static bool Colorable(View v)
        {
            if (v == null || v.IsTemplate) return false;
            switch (v.ViewType)
            {
                case ViewType.FloorPlan: case ViewType.CeilingPlan: case ViewType.EngineeringPlan: case ViewType.AreaPlan:
                case ViewType.Section: case ViewType.Elevation: case ViewType.Detail: case ViewType.ThreeD:
                    try { return v.AreGraphicsOverridesAllowed(); } catch { return false; }
                default: return false;
            }
        }

        /// <summary>Filter-ийг тавих харагдац: template V/G-ийн filter-ийг удирддаг бол template (<paramref name="useTemplate"/>) эсвэл null (алгасна).</summary>
        public static View Host(Document doc, View v, bool useTemplate, out string why)
        {
            why = null;
            if (v.ViewTemplateId == ElementId.InvalidElementId) return v;
            View tpl = doc.GetElement(v.ViewTemplateId) as View;
            if (tpl == null) return v;
            bool controls;
            try { controls = !tpl.GetNonControlledTemplateParameterIds().Any(id => id.Value == (long)BuiltInParameter.VIS_GRAPHICS_FILTERS); }
            catch { controls = true; }
            if (!controls) return v;
            if (useTemplate) return tpl;
            why = "«" + v.Name + "»: «" + tpl.Name + "» template filter-ийг удирддаг — алгасав.";
            return null;
        }

        public static string FilterName(string label, string hex, ICollection<string> used)
        {
            var bad = new HashSet<char>(@"\:{}[]|;<>?`~".ToCharArray());
            string clean = new string((label ?? "").Select(c => bad.Contains(c) ? '·' : c).ToArray()).Trim();
            if (clean.Length > 90) clean = clean.Substring(0, 90);
            string name = Prefix + clean;
            if (used.Contains(name)) name += " " + hex;
            used.Add(name);
            return name;
        }

        private static FillPatternElement Solid(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .FirstOrDefault(f => { try { return f.GetFillPattern().IsSolidFill; } catch { return false; } });
        }

        /// <summary>
        /// Төрлүүдийн filter (OR).  Revit-ийн filter-т тохирох параметр ангиллаас хамаардаг (хэмжсэн: ЖИШЭЭ-1-д «Type» (ELEM_TYPE_PARAM) хүлээж аваагүй) —
        /// <c>GetFilterableParametersInCommon</c>-оос хамгийн нарийныг: Type → Family and Type → Type Name + Family Name → Type Name.  null = аль нь ч тохирохгүй.
        /// </summary>
        private static ElementFilter Rule(Document doc, BbColorGroup g, List<ElementId> cats, out string how)
        {
            how = null;
            var set = new HashSet<ElementId>(cats);
            var ok = new HashSet<long>(ParameterFilterUtilities.GetFilterableParametersInCommon(doc, cats).Select(x => x.Value));
            var types = g.Types.Select(t => doc.GetElement(t) as ElementType).Where(t => t != null).ToList();
            var tries = new List<KeyValuePair<string, Func<ElementType, FilterRule[]>>>
            {
                new KeyValuePair<string, Func<ElementType, FilterRule[]>>("Type", t => Has(ok, BuiltInParameter.ELEM_TYPE_PARAM)
                    ? new[] { ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ELEM_TYPE_PARAM), t.Id) } : null),
                new KeyValuePair<string, Func<ElementType, FilterRule[]>>("Family and Type", t => Has(ok, BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM)
                    ? new[] { ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM), t.Id) } : null),
                new KeyValuePair<string, Func<ElementType, FilterRule[]>>("Type Name + Family Name", t => Has(ok, BuiltInParameter.ALL_MODEL_TYPE_NAME) && Has(ok, BuiltInParameter.ALL_MODEL_FAMILY_NAME)
                    ? new[] { ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ALL_MODEL_TYPE_NAME), t.Name), ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ALL_MODEL_FAMILY_NAME), t.FamilyName) } : null),
                new KeyValuePair<string, Func<ElementType, FilterRule[]>>("Type Name", t => Has(ok, BuiltInParameter.ALL_MODEL_TYPE_NAME)
                    ? new[] { ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ALL_MODEL_TYPE_NAME), t.Name) } : null),
                new KeyValuePair<string, Func<ElementType, FilterRule[]>>("Type Name (SYMBOL)", t => Has(ok, BuiltInParameter.SYMBOL_NAME_PARAM)
                    ? new[] { ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.SYMBOL_NAME_PARAM), t.Name) } : null),
            };
            foreach (var tr in tries)
            {
                var parts = new List<ElementFilter>();
                foreach (ElementType t in types)
                {
                    FilterRule[] rules;
                    try { rules = tr.Value(t); } catch { rules = null; }
                    if (rules == null) { parts = null; break; }
                    parts.Add(new ElementParameterFilter(rules.ToList()));
                }
                if (parts == null || parts.Count == 0) continue;
                ElementFilter f = parts.Count == 1 ? parts[0] : new LogicalOrFilter(parts);
                bool accept;
                try { accept = ParameterFilterElement.ElementFilterIsAcceptableForParameterFilterElement(doc, set, f); } catch { accept = false; }
                if (accept) { how = tr.Key; return f; }
            }
            return null;
        }

        private static bool Has(HashSet<long> ok, BuiltInParameter p) { return ok.Contains((long)p); }

        public sealed class Report
        {
            public int Filters, Views;
            public readonly List<string> Notes = new List<string>();
            /// <summary>Filter бүрийн дүрмийн параметр (тайлан / gate).</summary>
            public readonly List<string> Rules = new List<string>();
        }

        /// <summary>
        /// Бүлэг бүрт filter (байгаа бол дүрмийг шинэчилнэ) → харагдацад нэмж өнгө (гадаргуу ба огтлол — цул будаг).  Энэ харагдацын өмнөх «MGL Өнгө»
        /// filter-ээс энэ удаа ороогүйг авна (хуучин өнгө үлдэхгүй).
        /// </summary>
        public static Report Apply(Document doc, IList<View> views, IList<BbColorGroup> groups, bool useTemplate)
        {
            var rep = new Report();
            FillPatternElement solid = Solid(doc);
            if (solid == null) rep.Notes.Add("Цул будгийн загвар (<Solid fill>) алга — зөвхөн шугамыг будна.");
            var existing = new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>()
                .GroupBy(f => f.Name).ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);
            var used = new HashSet<string>(StringComparer.Ordinal);
            var made = new List<KeyValuePair<ParameterFilterElement, BbColorGroup>>();
            foreach (BbColorGroup g in groups.Where(x => x.Types.Count > 0))
            {
                string name = FilterName(g.Label, g.Hex, used);
                var cats = g.Categories.ToList();
                ElementFilter rule = Rule(doc, g, cats, out string how);
                if (rule == null) { rep.Notes.Add("«" + g.Label + "»: Revit-ийн filter-т төрлөөр шүүх параметр алга (" + string.Join(", ", cats.Select(c => Category.GetCategory(doc, c)?.Name)) + ") — алгасав."); continue; }
                rep.Rules.Add(how);
                if (existing.TryGetValue(name, out ParameterFilterElement pf))
                {
                    pf.SetCategories(cats);
                    pf.SetElementFilter(rule);
                }
                else pf = ParameterFilterElement.Create(doc, name, cats, rule);
                made.Add(new KeyValuePair<ParameterFilterElement, BbColorGroup>(pf, g));
                rep.Filters++;
            }
            var mine = new HashSet<long>(made.Select(x => x.Key.Id.Value));
            var hosts = new HashSet<long>();
            foreach (View v in views)
            {
                View host = Host(doc, v, useTemplate, out string why);
                if (host == null) { rep.Notes.Add(why); continue; }
                if (!hosts.Add(host.Id.Value)) continue;
                foreach (ElementId fid in host.GetFilters().ToList())
                    if (!mine.Contains(fid.Value) && doc.GetElement(fid) is ParameterFilterElement old && old.Name.StartsWith(Prefix, StringComparison.Ordinal))
                        host.RemoveFilter(fid);
                foreach (var kv in made)
                {
                    var c = new Color(kv.Value.R, kv.Value.G, kv.Value.B);
                    var o = new OverrideGraphicSettings();
                    if (solid != null)
                    {
                        o.SetSurfaceForegroundPatternId(solid.Id); o.SetSurfaceForegroundPatternColor(c);
                        o.SetCutForegroundPatternId(solid.Id); o.SetCutForegroundPatternColor(c);
                    }
                    else { o.SetProjectionLineColor(c); o.SetCutLineColor(c); }
                    if (!host.IsFilterApplied(kv.Key.Id)) host.AddFilter(kv.Key.Id);
                    host.SetFilterOverrides(kv.Key.Id, o);
                    host.SetFilterVisibility(kv.Key.Id, true);
                }
                rep.Views++;
                if (host.IsTemplate) rep.Notes.Add("«" + host.Name + "» template-д нэмэв — түүнийг хэрэглэдэг бүх харагдацад өнгө гарна.");
            }
            return rep;
        }

        /// <summary>Харагдацуудаас (template-ийг нь ч) «MGL Өнгө» filter-ийг авч, аль ч харагдацад хэрэглэгдэхгүй болсныг устгана.  Арилгасан харагдацын тоо.</summary>
        public static int Clear(Document doc, IList<View> views, bool useTemplate, List<string> notes)
        {
            int n = 0;
            var hosts = new HashSet<long>();
            foreach (View v in views)
            {
                View host = Host(doc, v, useTemplate, out string why);
                if (host == null) { notes.Add(why); continue; }
                if (!hosts.Add(host.Id.Value)) continue;
                bool any = false;
                foreach (ElementId fid in host.GetFilters().ToList())
                    if (doc.GetElement(fid) is ParameterFilterElement f && f.Name.StartsWith(Prefix, StringComparison.Ordinal)) { host.RemoveFilter(fid); any = true; }
                if (any) n++;
            }
            var inUse = new HashSet<long>();
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
            {
                try { foreach (ElementId fid in v.GetFilters()) inUse.Add(fid.Value); } catch { }
            }
            var orphan = new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>()
                .Where(f => f.Name.StartsWith(Prefix, StringComparison.Ordinal) && !inUse.Contains(f.Id.Value)).Select(f => f.Id).ToList();
            if (orphan.Count > 0) doc.Delete(orphan);
            return n;
        }

        public static string Mm(double[] size)
        {
            return size == null || size.Length == 0 ? "" : string.Join("×", size.Select(x => x.ToString("0.#", CultureInfo.InvariantCulture)));
        }
    }
}
