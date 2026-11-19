using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>Link доторх нэг төрлийн элементүүд (нэг мөр — хэрэглэгчийн файлын аль төрлөөр үүсгэхийг сонгоно).</summary>
    internal sealed class BbLinkTypeRow
    {
        public BbLinkKind Kind;
        public ElementId LinkTypeId;
        public BbTypeSize Size;
        public List<Element> Elems = new List<Element>();
        public bool Structural;     // нэг ч элемент нь Structural / бетон гэсэн төрөлтэй
        public bool ArchColumn;     // архитектурын (OST_Columns) багана
        public string Label;
    }

    internal enum BbChoiceMode { Skip, Host, NewSized, CopyLink }

    /// <summary>Мөрийн сонголт: алгасах / миний төрөл / миний төрлөөс шинэ хэмжээ / link-ийн төрлийг хуулах.</summary>
    internal sealed class BbLinkChoice
    {
        public BbChoiceMode Mode;
        public ElementId TypeId = ElementId.InvalidElementId;   // Host: тэр төрөл; NewSized: эх төрөл
        public string Label;
        public override string ToString() { return Label; }
    }

    /// <summary>
    /// «Link-ээс загвар»: Revit link (архитектур эсвэл өөр байгууллагын бүтээц)-ийн багана, дам нуруу, хана (нүхтэй нь), хавтан, суурийг
    /// ХЭРЭГЛЭГЧИЙН файлын төрөл, түвшингээр яг тэр байранд үүсгэнэ.  Хэрэглэгч 2026-11-19: «Revit link файлыг оруулаад түүн дээр шууд миний ашиглах
    /// файлын өгөгдлийг ашиглаад модель үүсгэх plug».
    /// Comments = «BB-LINK|‹link›|‹UniqueId›» — дахин ажиллуулахад өмнө үүсгэснийг алгасна (эсвэл сонголтоор шинэчилнэ; арматур хостлогдсон байж болно).
    /// </summary>
    internal static class BbLinkModel
    {
        public const string Tag = "BB-LINK";
        const double Mm = 304.8;

        // ───────────────────────── link ─────────────────────────

        public static List<RevitLinkInstance> Links(Document doc)
        {
            var res = new List<RevitLinkInstance>();
            foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            {
                Document ld = null;
                try { ld = li.GetLinkDocument(); } catch { }
                if (ld != null) res.Add(li);
            }
            return res.OrderBy(l => l.Name).ToList();
        }

        /// <summary>Revit файлыг origin-to-origin холбоно (өөрийн transaction).  Алдаа бол мессеж буцаана.</summary>
        public static RevitLinkInstance AddLink(Document doc, string path, out string error)
        {
            error = null;
            using (var t = new Transaction(doc, "MGL ББ: Revit link нэмэх"))
            {
                try
                {
                    t.Start();
                    LinkLoadResult lr = RevitLinkType.Create(doc, ModelPathUtils.ConvertUserVisiblePathToModelPath(path), new RevitLinkOptions(false));
                    if (lr == null || !(doc.GetElement(lr.ElementId) is RevitLinkType))
                    {
                        t.RollBack();
                        error = "холбож чадсангүй (" + lr?.LoadResult + ").  Энэ файлын хуулбарыг өөр дотор нь холбож болохгүй — Revit үүнийг ижил загвар гэж үздэг.";
                        return null;
                    }
                    RevitLinkInstance li = RevitLinkInstance.Create(doc, lr.ElementId);
                    t.Commit();
                    return li;
                }
                catch (Exception ex)
                {
                    if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                    error = ex.Message;
                    return null;
                }
            }
        }

        // ───────────────────────── унших ─────────────────────────

        static readonly string[] BNames = { "b", "width", "ширина", "ширина сечения", "өргөн", "bf" };
        static readonly string[] HNames = { "h", "depth", "height", "высота", "высота сечения", "өндөр", "гүн" };
        static readonly string[] LNames = { "length", "длина", "урт", "l" };
        static readonly string[] DNames = { "d", "diameter", "диаметр", "ø" };
        static readonly string[] TNames = { "foundation thickness", "thickness", "толщина", "зузаан", "t" };

        static double LenParam(Element e, string[] names)
        {
            if (e == null) return 0;
            foreach (string n in names)
                foreach (Parameter p in e.Parameters)
                {
                    if (p?.Definition == null || p.StorageType != StorageType.Double) continue;
                    if (!string.Equals(p.Definition.Name.Trim(), n, StringComparison.OrdinalIgnoreCase)) continue;
                    try { if (p.Definition.GetDataType() != SpecTypeId.Length) continue; } catch { }
                    double v = p.AsDouble() * Mm;
                    if (v > 1) return v;
                }
            return 0;
        }

        static Parameter LenParamRef(Element e, string[] names)
        {
            foreach (string n in names)
                foreach (Parameter p in e.Parameters)
                {
                    if (p?.Definition == null || p.StorageType != StorageType.Double || p.IsReadOnly) continue;
                    if (!string.Equals(p.Definition.Name.Trim(), n, StringComparison.OrdinalIgnoreCase)) continue;
                    try { if (p.Definition.GetDataType() != SpecTypeId.Length) continue; } catch { }
                    return p;
                }
            return null;
        }

        static double LayeredThick(HostObjAttributes ht)
        {
            try { CompoundStructure cs = ht.GetCompoundStructure(); if (cs != null) return cs.GetWidth() * Mm; } catch { }
            if (ht is WallType wt) return wt.Width * Mm;
            return 0;
        }

        static string MaterialName(Document d, Element et)
        {
            ElementId mid = et?.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)?.AsElementId();
            if ((mid == null || mid == ElementId.InvalidElementId) && et is HostObjAttributes ht)
                try { CompoundStructure cs = ht.GetCompoundStructure(); if (cs != null && cs.LayerCount > 0) mid = cs.GetMaterialId(Math.Max(0, cs.StructuralMaterialIndex)); } catch { }
            return mid == null || mid == ElementId.InvalidElementId ? "" : d.GetElement(mid)?.Name ?? "";
        }

        /// <summary>Төрлийн хэмжээ (мм): параметрээс, үгүй бол нэрнээс.</summary>
        public static BbTypeSize SizeOf(BbLinkKind kind, Element et)
        {
            var s = new BbTypeSize { Name = et?.Name ?? "" };
            if (et == null) return s;
            if (et is FamilySymbol fs) s.Family = fs.FamilyName ?? "";
            if (et is HostObjAttributes ht) s.Thick = LayeredThick(ht);
            else
            {
                s.D = LenParam(et, DNames);
                if (s.D <= 0)
                {
                    s.B = LenParam(et, BNames);
                    s.H = kind == BbLinkKind.Footing ? LenParam(et, LNames) : LenParam(et, HNames);
                    if (kind == BbLinkKind.Footing) s.Thick = LenParam(et, TNames);
                }
                if (s.D <= 0 && (s.B <= 0 || s.H <= 0) && BbLinkModelPlan.ParseSize(s.Name, out double b, out double h, out double d))
                { if (d > 0) s.D = d; else { s.B = b; s.H = h; } }
            }
            s.Concrete = BbLinkModelPlan.HasConcreteWord(s.Name + " " + s.Family + " " + MaterialName(et.Document, et));
            return s;
        }

        static BbLinkKind? KindOf(Element e)
        {
            if (e?.Category == null || e is ElementType) return null;
            long c = e.Category.Id.Value;
            if (e is FamilyInstance fi)
            {
                if (fi.SuperComponent != null) return null;
                if (c == (long)BuiltInCategory.OST_StructuralColumns || c == (long)BuiltInCategory.OST_Columns) return BbLinkKind.Column;
                if (c == (long)BuiltInCategory.OST_StructuralFraming) return fi.Location is LocationCurve ? BbLinkKind.Beam : (BbLinkKind?)null;
                if (c == (long)BuiltInCategory.OST_StructuralFoundation) return fi.Location is LocationPoint ? BbLinkKind.Footing : (BbLinkKind?)null;
                return null;
            }
            if (e is Wall w)
            {
                if (c != (long)BuiltInCategory.OST_Walls || w.IsStackedWallMember) return null;
                if (!(w.WallType is WallType wt) || wt.Kind != WallKind.Basic || !(w.Location is LocationCurve)) return null;
                return BbLinkKind.Wall;
            }
            if (e is Floor)
            {
                if (c == (long)BuiltInCategory.OST_Floors) return BbLinkKind.Floor;
                if (c == (long)BuiltInCategory.OST_StructuralFoundation) return BbLinkKind.FoundationSlab;
            }
            return null;
        }

        static bool IsStructural(Element e)
        {
            if (e is Wall) return e.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)?.AsInteger() == 1;
            if (e is Floor) return e.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1;
            return true;
        }

        /// <summary>Link-ийн загварчлах элементүүд төрлөөр (ангилал → нэр).  <paramref name="only"/> = link доторх id (хоосон бол бүгд).</summary>
        public static List<BbLinkTypeRow> ReadRows(RevitLinkInstance li, ICollection<ElementId> only = null)
        {
            Document ld = li.GetLinkDocument();
            var rows = new Dictionary<string, BbLinkTypeRow>();
            if (ld == null) return new List<BbLinkTypeRow>();
            var cats = new List<BuiltInCategory> { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralFraming,
                                                    BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation };
            foreach (Element e in new FilteredElementCollector(ld).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType())
            {
                if (only != null && only.Count > 0 && !only.Contains(e.Id)) continue;
                BbLinkKind? k = KindOf(e);
                if (k == null) continue;
                ElementId tid = e.GetTypeId();
                if (tid == null || tid == ElementId.InvalidElementId) continue;
                bool arch = e.Category.Id.Value == (long)BuiltInCategory.OST_Columns;
                string key = (int)k.Value + "|" + tid.Value + (arch ? "|a" : "");
                if (!rows.TryGetValue(key, out BbLinkTypeRow r))
                {
                    Element et = ld.GetElement(tid);
                    rows[key] = r = new BbLinkTypeRow { Kind = k.Value, LinkTypeId = tid, Size = SizeOf(k.Value, et), ArchColumn = arch };
                }
                r.Elems.Add(e);
                if (IsStructural(e) && !arch) r.Structural = true;
            }
            foreach (BbLinkTypeRow r in rows.Values)
            {
                if (r.Size.Concrete) r.Structural = true;
                r.Label = BbLinkModelPlan.KindName(r.Kind) + (r.ArchColumn ? " (арх.)" : "") + " · «" + (string.IsNullOrEmpty(r.Size.Family) ? "" : r.Size.Family + " : ") + r.Size.Name + "» × " + r.Elems.Count
                          + "  [" + BbLinkModelPlan.SizeText(r.Kind, r.Size) + "]";
            }
            return rows.Values.OrderBy(r => (int)r.Kind).ThenBy(r => r.Size.Name, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>Хэрэглэгчийн файлын тухайн төрлийн бүх төрөл.</summary>
        public static List<ElementType> HostTypes(Document doc, BbLinkKind kind)
        {
            IEnumerable<ElementType> q;
            switch (kind)
            {
                case BbLinkKind.Column: q = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_StructuralColumns).Cast<ElementType>(); break;
                case BbLinkKind.Beam: q = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_StructuralFraming).Cast<ElementType>(); break;
                case BbLinkKind.Footing: q = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_StructuralFoundation).Cast<ElementType>(); break;
                case BbLinkKind.Wall: q = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().Where(w => w.Kind == WallKind.Basic); break;
                case BbLinkKind.Floor: q = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().Where(f => !f.IsFoundationSlab); break;
                default: q = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().Where(f => f.IsFoundationSlab); break;
            }
            return q.Where(t => !(t is FamilySymbol fs) || (fs.Family != null && !fs.Family.IsInPlace && (fs.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased
                        || fs.Family.FamilyPlacementType == FamilyPlacementType.TwoLevelsBased || fs.Family.FamilyPlacementType == FamilyPlacementType.CurveDrivenStructural
                        || fs.Family.FamilyPlacementType == FamilyPlacementType.CurveBased || fs.Family.FamilyPlacementType == FamilyPlacementType.WorkPlaneBased)))
                    .OrderBy(t => (t as FamilySymbol)?.FamilyName ?? "", StringComparer.CurrentCulture).ThenBy(t => t.Name, StringComparer.CurrentCulture).ToList();
        }

        static string TypeLabel(ElementType t) { return t is FamilySymbol fs ? fs.FamilyName + " : " + fs.Name : t.Name; }

        /// <summary>Мөрийн сонголтууд (эхнийх нь анхдагч биш — <paramref name="defaultIndex"/>).</summary>
        public static List<BbLinkChoice> Choices(Document doc, BbLinkTypeRow row, List<ElementType> hostTypes, out int defaultIndex)
        {
            var sizes = hostTypes.Select(t => SizeOf(row.Kind, t)).ToList();
            int match = BbLinkModelPlan.Match(row.Kind, row.Size, sizes);
            int donor = BbLinkModelPlan.Donor(row.Kind, row.Size, sizes);
            var list = new List<BbLinkChoice> { new BbLinkChoice { Mode = BbChoiceMode.Skip, Label = "— Алгасах" } };
            if (match >= 0) list.Add(new BbLinkChoice { Mode = BbChoiceMode.Host, TypeId = hostTypes[match].Id, Label = "✓ " + TypeLabel(hostTypes[match]) + "  [" + BbLinkModelPlan.SizeText(row.Kind, sizes[match]) + "]" });
            bool sizeKnown = row.Kind == BbLinkKind.Wall || row.Kind == BbLinkKind.Floor || row.Kind == BbLinkKind.FoundationSlab ? row.Size.Thick > 0 : row.Size.D > 0 || (row.Size.B > 0 && row.Size.H > 0);
            if (match < 0 && donor >= 0 && sizeKnown)
            {
                string nm = BbLinkModelPlan.SizedName(row.Kind, hostTypes[donor].Name, sizes[donor], row.Size);
                list.Add(new BbLinkChoice { Mode = BbChoiceMode.NewSized, TypeId = hostTypes[donor].Id, Label = "＋ Шинэ: «" + nm + "» («" + TypeLabel(hostTypes[donor]) + "»-ээс)" });
            }
            list.Add(new BbLinkChoice { Mode = BbChoiceMode.CopyLink, Label = "⇩ Link-ийн төрлийг хуулж авах" });
            for (int i = 0; i < hostTypes.Count; i++)
                if (i != match) list.Add(new BbLinkChoice { Mode = BbChoiceMode.Host, TypeId = hostTypes[i].Id, Label = TypeLabel(hostTypes[i]) + "  [" + BbLinkModelPlan.SizeText(row.Kind, sizes[i]) + "]" });
            if (!row.Structural) defaultIndex = 0;
            else defaultIndex = 1;   // таарсан төрөл, эсвэл шинэ хэмжээ, эсвэл link-ийн хуулбар
            return list;
        }

        // ───────────────────────── үүсгэх ─────────────────────────

        public sealed class Options
        {
            public double DzMm;
            public bool Refresh;        // өмнө үүсгэснийг устгаад дахин
            public bool SkipOccupied = true;
            public bool Levels = true, Grids = true, LevelPlans = true;   // link-ийн түвшин, тэнхлэг; шинэ түвшинд бүтээцийн план
            public double SameLevelTolMm = 100;                            // таны түвшинтэй ийм ойр бол шинээр үүсгэхгүй
            public bool NoGeometryJoins, NoEndJoins;   // gate шалгалтад
        }

        public sealed class Result
        {
            public Dictionary<BbLinkKind, int> Made = new Dictionary<BbLinkKind, int>();
            public int Openings, FloorOpenings, KeptOld, Replaced, Occupied, Failed, Joins, Unjoined;
            public int LevelsMade, LevelsSame, GridsMade, GridsSame, PlansMade;
            public List<ElementId> Created = new List<ElementId>();
            public List<string> Notes = new List<string>();
            public int Total { get { return Made.Values.Sum() + LevelsMade + GridsMade; } }
            public void Count(BbLinkKind k) { Made[k] = (Made.TryGetValue(k, out int n) ? n : 0) + 1; }
        }

        sealed class UseDestTypes : IDuplicateTypeNamesHandler
        {
            public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args) { return DuplicateTypeAction.UseDestinationTypes; }
        }

        static string KeyOf(Element e) { return e?.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? ""; }

        static double[] BoxOf(BoundingBoxXYZ b, Transform t)
        {
            if (b == null) return null;
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            for (int i = 0; i < 8; i++)
            {
                XYZ p = new XYZ((i & 1) == 0 ? b.Min.X : b.Max.X, (i & 2) == 0 ? b.Min.Y : b.Max.Y, (i & 4) == 0 ? b.Min.Z : b.Max.Z);
                if (b.Transform != null && !b.Transform.IsIdentity) p = b.Transform.OfPoint(p);
                if (t != null) p = t.OfPoint(p);
                x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
            }
            return new[] { x0 * Mm, y0 * Mm, z0 * Mm, x1 * Mm, y1 * Mm, z1 * Mm };
        }

        static BuiltInCategory[] HostCats(BbLinkKind k)
        {
            switch (k)
            {
                case BbLinkKind.Column: return new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns };
                case BbLinkKind.Beam: return new[] { BuiltInCategory.OST_StructuralFraming };
                case BbLinkKind.Wall: return new[] { BuiltInCategory.OST_Walls };
                case BbLinkKind.Floor: return new[] { BuiltInCategory.OST_Floors };
                default: return new[] { BuiltInCategory.OST_StructuralFoundation };
            }
        }

        sealed class Ctx
        {
            public Document Doc, Ld;
            public RevitLinkInstance Li;
            public Transform T;           // link → хост (+ dz)
            public List<Level> Levels;
            public List<double> LevelMm;
            public Options Opt;
            public Result Res;
            public Dictionary<string, ElementId> TypeCache = new Dictionary<string, ElementId>();
            public Dictionary<ElementId, Element> Made = new Dictionary<ElementId, Element>();   // link id → шинэ
            public HashSet<string> ProjectParams = new HashSet<string>();                         // таны файлын project / shared параметр (хуулахгүй)
            public double Z(double linkZft) { return T.OfPoint(new XYZ(0, 0, linkZft)).Z; }
            public Level Lvl(double zFt, double tolMm = 500)
            {
                int i = BbLinkModelPlan.PickLevel(LevelMm, zFt * Mm, tolMm);
                return i < 0 ? null : Levels[i];
            }
        }

        /// <summary>Сонгосон мөрүүдийн элементийг үүсгэнэ.  Нээлттэй Transaction дотор (элемент бүр SubTransaction).</summary>
        public static Result Build(Document doc, RevitLinkInstance li, IList<Tuple<BbLinkTypeRow, BbLinkChoice>> plan, Options opt)
        {
            var res = new Result();
            Document ld = li.GetLinkDocument();
            if (ld == null) { res.Notes.Add("link ачаалагдаагүй"); return res; }
            var c = new Ctx
            {
                Doc = doc, Ld = ld, Li = li, Opt = opt ?? new Options(), Res = res,
                T = Transform.CreateTranslation(new XYZ(0, 0, (opt?.DzMm ?? 0) / Mm)).Multiply(li.GetTotalTransform()),
                Levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList(),
            };
            c.LevelMm = c.Levels.Select(l => l.Elevation * Mm).ToList();
            // Түвшин, тэнхлэг эхэнд — элементүүд шинэ түвшиндээ шууд холбогдоно.
            if (c.Opt.Levels) MakeLevels(c);
            if (c.Opt.Grids) MakeGrids(c);
            if (c.Levels.Count == 0) { res.Notes.Add("таны файлд түвшин (Level) алга"); return res; }
            string prefix = Tag + "|" + ld.Title + "|";

            // Өмнө үүсгэсэн (түлхүүрээр) ба таны элементүүдийн хүрээ (ижил байр шалгах).
            var mine = new Dictionary<string, Element>();
            var occupied = new Dictionary<BbLinkKind, List<double[]>>();
            var kinds = plan.Select(p => p.Item1.Kind).Distinct().ToList();
            foreach (BbLinkKind k in kinds)
            {
                var boxes = new List<double[]>();
                foreach (Element e in new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(HostCats(k))).WhereElementIsNotElementType())
                {
                    string key = KeyOf(e);
                    if (key.StartsWith(prefix, StringComparison.Ordinal)) { mine[key] = e; continue; }
                    if (c.Opt.SkipOccupied) { double[] b = BoxOf(e.get_BoundingBox(null), null); if (b != null) boxes.Add(b); }
                }
                occupied[k] = boxes;
            }

            var walls = new List<Tuple<Wall, Wall>>();
            var beams = new List<Tuple<FamilyInstance, FamilyInstance>>();
            var made = c.Made;
            try
            {
                var it = doc.ParameterBindings.ForwardIterator();
                while (it.MoveNext()) if (it.Key?.Name != null) c.ProjectParams.Add(it.Key.Name);
            }
            catch { }
            // Хостлогддог суурь (хавтан дээрх лифтний худаг) хостоо үүссэний дараа.
            plan = plan.OrderBy(p => p.Item1.Kind == BbLinkKind.Footing ? 1 : 0).ToList();
            foreach (var p in plan)
            {
                BbLinkTypeRow row = p.Item1;
                BbLinkChoice ch = p.Item2;
                if (ch == null || ch.Mode == BbChoiceMode.Skip) continue;
                ElementId typeId;
                bool inPlace = (c.Ld.GetElement(row.LinkTypeId) as FamilySymbol)?.Family?.IsInPlace == true;
                if (inPlace) typeId = row.LinkTypeId;   // Place → CopyInstance, төрөл хэрэглэхгүй
                else using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try { typeId = ResolveType(c, row, ch); st.Commit(); }
                    catch (Exception ex) { st.RollBack(); typeId = null; res.Notes.Add(row.Label + ": төрөл бэлдэж чадсангүй — " + ex.Message); }
                }
                if (typeId == null || typeId == ElementId.InvalidElementId) { res.Failed += row.Elems.Count; continue; }
                foreach (Element le in row.Elems)
                {
                    string key = prefix + le.UniqueId;
                    if (mine.TryGetValue(key, out Element old) && old.IsValidObject)
                    {
                        if (!c.Opt.Refresh) { res.KeptOld++; continue; }
                        try { doc.Delete(old.Id); res.Replaced++; }
                        catch { res.KeptOld++; res.Notes.Add("#" + old.Id.Value + " устгаж чадсангүй (бусдын эзэмшилд?) — хэвээр"); continue; }
                    }
                    else if (c.Opt.SkipOccupied)
                    {
                        double[] lb = BoxOf(le.get_BoundingBox(null), c.T);
                        if (lb != null && occupied[row.Kind].Any(b => BbLinkModelPlan.SameBox(lb, b))) { res.Occupied++; continue; }
                    }
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            Element ne = Place(c, row.Kind, le, typeId);
                            if (ne == null) { st.RollBack(); res.Failed++; continue; }
                            ne.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(key);
                            st.Commit();
                            res.Created.Add(ne.Id);
                            made[le.Id] = ne;
                            if (ne is Wall nwall && le is Wall lwall) walls.Add(Tuple.Create(nwall, lwall));
                            if (row.Kind == BbLinkKind.Beam && ne is FamilyInstance nbeam) beams.Add(Tuple.Create(nbeam, (FamilyInstance)le));
                            res.Count(row.Kind);
                        }
                        catch (Exception ex)
                        {
                            if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                            res.Failed++;
                            if (res.Notes.Count < 60) res.Notes.Add(BbLinkModelPlan.KindName(row.Kind) + " #" + le.Id.Value + " (link): " + ex.Message);
                        }
                    }
                }
            }
            RejoinWalls(doc, walls, res);
            if (!c.Opt.NoEndJoins) RejoinBeams(c, beams);
            if (plan.Any(p => p.Item1.Kind == BbLinkKind.Floor || p.Item1.Kind == BbLinkKind.FoundationSlab)) FloorOpenings(c, prefix, mine);
            if (!c.Opt.NoGeometryJoins) JoinLikeLink(c, made);
            return res;
        }

        /// <summary>
        /// Link-ийн хавтангийн нүх (Opening by face — хавтанд хостлогдсон) ба Shaft (түвшнээс түвшин) — тусдаа элемент тул хавтангийн sketch-д байдаггүй
        /// (MODERN LIFE: хавтан бүр ≈ 16 м² их гарсан).  Хостлогдсон нүх: шинэ хавтан үүссэн бол; Shaft: үргэлж (түлхүүрээр давхардуулахгүй).
        /// </summary>
        /// <summary>
        /// Link-ийн түвшин: таны түвшинтэй <see cref="Options.SameLevelTolMm"/>-ээс ойр бол тэрийг хэрэглэнэ (ББ-ийн хавтангийн дээд тал БА-ын түвшнээс 50 мм
        /// дээр байх нь ердийн), үгүй бол link-ийн нэрээр шинэ түвшин + бүтээцийн план (таны бусад бүтээцийн планы төрлөөр).
        /// </summary>
        static void MakeLevels(Ctx c)
        {
            Document doc = c.Doc;
            var names = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(Level)).Select(e => e.Name));
            var viewNames = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(v => !v.IsTemplate).Select(v => v.Name));
            ViewFamilyType vft = null;
            if (c.Opt.LevelPlans)
            {
                var plans = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(v => !v.IsTemplate && v.ViewType == ViewType.EngineeringPlan).ToList();
                ElementId common = plans.GroupBy(v => v.GetTypeId()).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
                var vfts = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
                vft = (common != null ? doc.GetElement(common) as ViewFamilyType : null)
                      ?? vfts.FirstOrDefault(v => v.ViewFamily == ViewFamily.StructuralPlan) ?? vfts.FirstOrDefault(v => v.ViewFamily == ViewFamily.FloorPlan);
            }
            foreach (Level ll in new FilteredElementCollector(c.Ld).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation))
            {
                double z = c.Z(ll.Elevation);
                int same = BbLinkModelPlan.SameLevel(c.LevelMm, z * Mm, c.Opt.SameLevelTolMm);
                if (same >= 0) { c.Res.LevelsSame++; continue; }
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        Level nl = Level.Create(doc, z);
                        string nm = BbLinkModelPlan.UniqueName(ll.Name, names);
                        nl.Name = nm;
                        names.Add(nm);
                        if (nm != ll.Name) c.Res.Notes.Add("түвшин «" + ll.Name + "» нэр таны файлд өөр өндөрт байгаа тул «" + nm + "» болов");
                        if (vft != null)
                        {
                            ViewPlan vp = ViewPlan.Create(doc, vft.Id, nl.Id);
                            string vn = BbLinkModelPlan.UniqueName(nm, viewNames);
                            try { vp.Name = vn; viewNames.Add(vn); } catch { }
                            c.Res.PlansMade++;
                        }
                        st.Commit();
                        c.Res.Created.Add(nl.Id);
                        c.Res.LevelsMade++;
                        int at = c.LevelMm.FindIndex(v => v > z * Mm);
                        if (at < 0) at = c.LevelMm.Count;
                        c.Levels.Insert(at, nl);
                        c.LevelMm.Insert(at, z * Mm);
                    }
                    catch (Exception ex)
                    {
                        if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                        c.Res.Notes.Add("түвшин «" + ll.Name + "»: " + ex.Message);
                    }
                }
            }
        }

        /// <summary>
        /// Link-ийн тэнхлэг: таны тэнхлэг тэр шугам дээр (урт нь өөр ч) байвал алгасна, үгүй бол link-ийн нэрээр (давхцвал «… (link)»), босоо хязгаар нь бүх түвшинг хамарна.
        /// Олон хэсэгтэй тэнхлэг (Multi-Segment) — тайланд, гараар.
        /// </summary>
        static void MakeGrids(Ctx c)
        {
            Document doc = c.Doc;
            var hostLines = new List<double[]>();
            var hostArcs = new List<double[]>();
            var names = new HashSet<string>();
            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
            {
                names.Add(g.Name);
                if (g.Curve is Line hl) hostLines.Add(Seg(hl));
                else if (g.Curve is Arc ha) hostArcs.Add(new[] { ha.Center.X * Mm, ha.Center.Y * Mm, ha.Radius * Mm });
            }
            var gridTypes = new FilteredElementCollector(doc).OfClass(typeof(GridType)).Cast<GridType>().ToList();
            double zLo = (c.LevelMm.Count > 0 ? c.LevelMm.Min() : 0) - 2000, zHi = (c.LevelMm.Count > 0 ? c.LevelMm.Max() : 3000) + 2000;
            int multi = 0;
            foreach (Grid lg in new FilteredElementCollector(c.Ld).OfClass(typeof(Grid)).Cast<Grid>())
            {
                try { if (MultiSegmentGrid.GetMultiSegementGridId(lg) != ElementId.InvalidElementId) { multi++; continue; } } catch { }
                Curve cv;
                try { cv = lg.Curve.CreateTransformed(c.T); } catch { continue; }
                if (cv is Line ln) { double[] s = Seg(ln); if (hostLines.Any(h => BbLinkModelPlan.Collinear(h, s))) { c.Res.GridsSame++; continue; } }
                else if (cv is Arc ar) { if (hostArcs.Any(h => Math.Abs(h[0] - ar.Center.X * Mm) < 5 && Math.Abs(h[1] - ar.Center.Y * Mm) < 5 && Math.Abs(h[2] - ar.Radius * Mm) < 5)) { c.Res.GridsSame++; continue; } }
                else continue;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        Grid ng = cv is Line l2 ? Grid.Create(doc, l2) : Grid.Create(doc, (Arc)cv);
                        string nm = BbLinkModelPlan.UniqueName(lg.Name, names);
                        ng.Name = nm;
                        names.Add(nm);
                        if (nm != lg.Name) c.Res.Notes.Add("тэнхлэг «" + lg.Name + "» нэр таны файлд өөр байранд байгаа тул «" + nm + "» болов");
                        string tn = c.Ld.GetElement(lg.GetTypeId())?.Name;
                        GridType gt = gridTypes.FirstOrDefault(t => t.Name == tn);
                        if (gt != null && gt.Id != ng.GetTypeId()) ng.ChangeTypeId(gt.Id);
                        double lo = zLo, hi = zHi;
                        try { Outline ext = lg.GetExtents(); lo = Math.Min(lo, c.Z(ext.MinimumPoint.Z) * Mm); hi = Math.Max(hi, c.Z(ext.MaximumPoint.Z) * Mm); } catch { }
                        try { ng.SetVerticalExtents(lo / Mm, hi / Mm); } catch { }
                        st.Commit();
                        c.Res.Created.Add(ng.Id);
                        c.Res.GridsMade++;
                        if (cv is Line l3) hostLines.Add(Seg(l3));
                    }
                    catch (Exception ex)
                    {
                        if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                        c.Res.Notes.Add("тэнхлэг «" + lg.Name + "»: " + ex.Message);
                    }
                }
            }
            if (multi > 0) c.Res.Notes.Add("олон хэсэгтэй тэнхлэг (Multi-Segment) " + multi + " хэсэг — API-аар үүсгэхгүй, гараар зурна уу");
        }

        static double[] Seg(Line l) { XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1); return new[] { a.X * Mm, a.Y * Mm, b.X * Mm, b.Y * Mm }; }

        static void FloorOpenings(Ctx c, string prefix, Dictionary<string, Element> mine)
        {
            Document doc = c.Doc;
            int n = 0;
            foreach (Opening op in new FilteredElementCollector(c.Ld).OfClass(typeof(Opening)).Cast<Opening>())
            {
                if (op.Host is Wall) continue;   // ханын нүхийг хана үүсгэхдээ хийсэн
                string key = prefix + op.UniqueId;
                if (mine.ContainsKey(key)) continue;
                Element newHost = null;
                if (op.Host != null && !c.Made.TryGetValue(op.Host.Id, out newHost)) continue;
                var prof = new CurveArray();
                try { foreach (Curve cv in op.BoundaryCurves) prof.Append(cv.CreateTransformed(c.T)); } catch { continue; }
                if (prof.Size == 0) continue;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        // Shaft нь өөрийн өндөрт байгаа БҮХ хавтанг (таны group доторх хавтанг ч) огтолж тэднийг өөрчилдөг тул (commit буцаагдсан) —
                        // shaft-ын оронд түүний өндөрт орсон ШИНЭ хавтан бүрт ижил хүрээтэй нүх.
                        var hosts = new List<Element>();
                        if (newHost != null) hosts.Add(newHost);
                        else
                        {
                            BoundingBoxXYZ bb = op.get_BoundingBox(null);
                            if (bb == null) { st.RollBack(); continue; }
                            double z0 = c.Z(bb.Min.Z), z1 = c.Z(bb.Max.Z);
                            double[] ob = BoxOf(bb, c.T);
                            foreach (Element f in c.Made.Values.Where(x => x is Floor && x.IsValidObject))
                            {
                                double[] fb = BoxOf(f.get_BoundingBox(null), null);
                                if (fb == null || fb[5] < z0 * Mm - 1 || fb[2] > z1 * Mm + 1) continue;
                                if (fb[3] < ob[0] || fb[0] > ob[3] || fb[4] < ob[1] || fb[1] > ob[4]) continue;
                                hosts.Add(f);
                            }
                        }
                        var made = new List<Opening>();
                        foreach (Element h in hosts)
                        {
                            var pa = new CurveArray();
                            foreach (Curve cv in prof) pa.Append(cv);
                            Opening no = doc.Create.NewOpening(h, pa, true);
                            no?.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(key);
                            if (no != null) made.Add(no);
                        }
                        st.Commit();
                        foreach (Opening no in made) { n++; c.Res.Created.Add(no.Id); }
                    }
                    catch (Exception ex)
                    {
                        if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                        if (c.Res.Notes.Count < 60) c.Res.Notes.Add("хавтангийн нүх #" + op.Id.Value + " (link): " + ex.Message);
                    }
                }
            }
            c.Res.FloorOpenings = n;
        }

        /// <summary>
        /// Link дахь Join Geometry (хавтан ↔ хана, багана ↔ хана …)-г шинэ элементүүдэд ижил дарааллаар (аль нь огтлох) давтана —
        /// үгүй бол хавтан хана, баганатай давхцаж эзлэхүүн давхар тоологдоно (MODERN LIFE: хавтан бүр ≈ 2.4 м² их байсан).
        /// </summary>
        static void JoinLikeLink(Ctx c, Dictionary<ElementId, Element> made)
        {
            if (made.Count < 2) return;
            Document doc = c.Doc;
            int joined = 0, failed = 0;
            var done = new HashSet<string>();
            foreach (var kv in made)
            {
                Element le = c.Ld.GetElement(kv.Key);
                if (le == null) continue;
                ICollection<ElementId> partners;
                try { partners = JoinGeometryUtils.GetJoinedElements(c.Ld, le); } catch { continue; }
                foreach (ElementId pid in partners)
                {
                    if (!made.TryGetValue(pid, out Element pe)) continue;
                    string pair = Math.Min(kv.Key.Value, pid.Value) + "|" + Math.Max(kv.Key.Value, pid.Value);
                    if (!done.Add(pair)) continue;
                    Element a = kv.Value, b = pe;
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            if (!JoinGeometryUtils.AreElementsJoined(doc, a, b)) JoinGeometryUtils.JoinGeometry(doc, a, b);
                            bool linkACuts = JoinGeometryUtils.IsCuttingElementInJoin(c.Ld, le, c.Ld.GetElement(pid));
                            if (JoinGeometryUtils.IsCuttingElementInJoin(doc, a, b) != linkACuts) JoinGeometryUtils.SwitchJoinOrder(doc, a, b);
                            st.Commit();
                            joined++;
                        }
                        catch { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); failed++; }
                    }
                }
            }
            if (joined > 0) try { doc.Regenerate(); } catch { }
            // Шалгалт: огтлох дараалал regenerate-ийн дараа link-тэй ижил үү (үгүй бол дахин сэлгэнэ).
            int fixedOrder = 0, wrongOrder = 0;
            foreach (string pair in done)
            {
                string[] ab = pair.Split('|');
                ElementId ia = new ElementId(long.Parse(ab[0])), ib = new ElementId(long.Parse(ab[1]));
                if (!made.TryGetValue(ia, out Element na) || !made.TryGetValue(ib, out Element nb)) continue;
                try
                {
                    if (!JoinGeometryUtils.AreElementsJoined(doc, na, nb)) continue;
                    bool want = JoinGeometryUtils.IsCuttingElementInJoin(c.Ld, c.Ld.GetElement(ia), c.Ld.GetElement(ib));
                    if (JoinGeometryUtils.IsCuttingElementInJoin(doc, na, nb) == want) continue;
                    JoinGeometryUtils.SwitchJoinOrder(doc, na, nb);
                    fixedOrder++;
                }
                catch { wrongOrder++; }
            }
            if (fixedOrder > 0) try { doc.Regenerate(); } catch { }
            if (fixedOrder > 0 || wrongOrder > 0) c.Res.Notes.Add("Join-ийн дараалал: дахин сэлгэсэн " + fixedOrder + ", сэлгэж чадаагүй " + wrongOrder);
            c.Res.Joins = joined;
            if (failed > 0) c.Res.Notes.Add("link-ийн " + failed + " Join-ийг давтаж чадсангүй (элементүүд хүрэлцэхгүй болсон?)");
        }

        /// <summary>Гэр бүлийн өөрийн instance параметрүүд (лифтний худгийн хэмжээ гэх мэт) — ижил нэр, төрөлтэй бол.</summary>
        static void CopyFamilyParams(Ctx c, Element src, Element dst)
        {
            foreach (Parameter p in src.Parameters)
            {
                try
                {
                    if (p?.Definition == null || p.IsReadOnly || !p.HasValue) continue;   // лифтний худгийн «Height» нь төслийн параметртэй ижил нэртэй байсан — бүгдийг хуулна (builtin биш)
                    if (p.Definition is InternalDefinition idf && idf.BuiltInParameter != BuiltInParameter.INVALID) continue;
                    Parameter q = dst.LookupParameter(p.Definition.Name);
                    if (q == null || q.IsReadOnly || q.StorageType != p.StorageType) continue;
                    switch (p.StorageType)
                    {
                        case StorageType.Double: if (Math.Abs(q.AsDouble() - p.AsDouble()) > 1e-9) q.Set(p.AsDouble()); break;
                        case StorageType.Integer: if (q.AsInteger() != p.AsInteger()) q.Set(p.AsInteger()); break;
                        case StorageType.String: if (q.AsString() != p.AsString()) q.Set(p.AsString() ?? ""); break;
                    }
                }
                catch { }
            }
        }

        /// <summary>Link-д холбоотой байсан дам нурууны төгсгөлийг холбоод шугамыг link-ийнх руу буцаана (холболт шугамыг хөдөлгөсөн бол).</summary>
        /// <summary>Link-д энэ төгсгөлд холбоотой элементүүд бүгд энэ удаа үүссэн үү (тийм бол л холбоно — таны элементийг хөндөхгүй).</summary>
        static bool EndPartnersAllMade(Element linkEl, int end, ICollection<ElementId> made)
        {
            if (!(linkEl.Location is LocationCurve lc)) return false;
            int n = 0;
            try
            {
                foreach (Element x in lc.get_ElementsAtJoin(end))
                {
                    if (x == null || x.Id == linkEl.Id) continue;
                    if (!made.Contains(x.Id)) return false;
                    n++;
                }
            }
            catch { return false; }
            return n > 0;
        }

        static void RejoinBeams(Ctx c, List<Tuple<FamilyInstance, FamilyInstance>> beams)
        {
            if (beams.Count == 0) return;
            Document doc = c.Doc;
            var madeIds = new HashSet<ElementId>(c.Made.Keys);
            var newIds = new HashSet<ElementId>(c.Made.Values.Where(x => x.IsValidObject).Select(x => x.Id));
            var cats = new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns,
                                                              BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation });
            int guarded = 0;
            foreach (var b in beams)
                for (int end = 0; end < 2; end++)
                    try
                    {
                        if (!EndPartnersAllMade(b.Item2, end, madeIds) || !StructuralFramingUtils.IsJoinAllowedAtEnd(b.Item2, end)) continue;
                        // Холболт таны элемент (group доторх ч) рүү орвол тэр нь «өөрчлөгдөж» хуваалцсан файлд commit бүхэлдээ буцаагддаг
                        // (ElementsAtJoin-д харагдахгүй ч — хэмжигдсэн): төгсгөлийн 300 мм-т таны элемент байвал холбохгүй.
                        XYZ pt = ((LocationCurve)b.Item1.Location).Curve.GetEndPoint(end);
                        bool foreign = new FilteredElementCollector(doc).WherePasses(cats).WhereElementIsNotElementType()
                            .WherePasses(new BoundingBoxContainsPointFilter(pt, 300 / Mm)).ToElementIds().Any(id => !newIds.Contains(id));
                        if (foreign) { guarded++; continue; }
                        StructuralFramingUtils.AllowJoinAtEnd(b.Item1, end);
                    }
                    catch { }
            if (guarded > 0) c.Res.Notes.Add("дам нурууны " + guarded + " төгсгөлийг таны элементийн дэргэд байгаа тул холбоогүй (таных хөндөгдөхгүй)");
            try { doc.Regenerate(); } catch { }
            // Тэр байранд таны (group доторх) элемент байвал холболт түүнд ч орно — тийм төгсгөлийг буцааж хориглоно.
            var mineNow = new HashSet<ElementId>(c.Made.Values.Where(x => x.IsValidObject).Select(x => x.Id));
            int back = 0;
            foreach (var b in beams)
                for (int end = 0; end < 2; end++)
                    try
                    {
                        if (!StructuralFramingUtils.IsJoinAllowedAtEnd(b.Item1, end)) continue;
                        foreach (Element x in ((LocationCurve)b.Item1.Location).get_ElementsAtJoin(end))
                            if (x != null && x.Id != b.Item1.Id && !mineNow.Contains(x.Id)) { StructuralFramingUtils.DisallowJoinAtEnd(b.Item1, end); back++; break; }
                    }
                    catch { }
            if (back > 0) try { doc.Regenerate(); } catch { }
            int moved = 0;
            foreach (var b in beams)
            {
                try
                {
                    Curve want = ((LocationCurve)b.Item2.Location).Curve.CreateTransformed(c.T);
                    if (!(b.Item1.Location is LocationCurve nl)) continue;
                    if (nl.Curve.GetEndPoint(0).DistanceTo(want.GetEndPoint(0)) > 1 / Mm || nl.Curve.GetEndPoint(1).DistanceTo(want.GetEndPoint(1)) > 1 / Mm) { nl.Curve = want; moved++; }
                }
                catch { }
            }
            if (moved > 0) try { doc.Regenerate(); } catch { }
        }

        /// <summary>
        /// Ханын төгсгөлийн холболтыг link-ийнх шиг: link-д холбоотой төгсгөлийг дахин холбоно (хана нэг нэгээр үүссэн тул булангийн цэвэрлэгээ
        /// дутуу үлддэг — 100 мм-ийн зөрүү хэмжигдсэн), link-д хориглосныг хориглоно.
        /// </summary>
        static void RejoinWalls(Document doc, List<Tuple<Wall, Wall>> walls, Result res)
        {
            if (walls.Count == 0) return;
            var madeIds = new HashSet<ElementId>(walls.Select(w => w.Item2.Id));
            foreach (var w in walls)
                for (int end = 0; end < 2; end++)
                    try { if (EndPartnersAllMade(w.Item2, end, madeIds) && WallUtils.IsWallJoinAllowedAtEnd(w.Item2, end)) WallUtils.AllowWallJoinAtEnd(w.Item1, end); } catch { }
            try { doc.Regenerate(); } catch { }
            var newIds = new HashSet<ElementId>(walls.Select(w => w.Item1.Id));
            foreach (var w in walls)
                for (int end = 0; end < 2; end++)
                    try
                    {
                        if (!WallUtils.IsWallJoinAllowedAtEnd(w.Item1, end)) continue;
                        foreach (Element x in ((LocationCurve)w.Item1.Location).get_ElementsAtJoin(end))
                            if (x != null && x.Id != w.Item1.Id && !newIds.Contains(x.Id)) { WallUtils.DisallowWallJoinAtEnd(w.Item1, end); break; }
                    }
                    catch { }
            try { doc.Regenerate(); } catch (Exception ex) { res.Notes.Add("ханын холболт: " + ex.Message); }
            foreach (var w in walls)
                for (int end = 0; end < 2; end++)
                    try
                    {
                        var ll = (LocationCurve)w.Item2.Location; var nl = (LocationCurve)w.Item1.Location;
                        JoinType jt = ll.get_JoinType(end);
                        if (nl.get_JoinType(end) != jt) nl.set_JoinType(end, jt);
                    }
                    catch { }
        }

        // ───────────────────────── төрөл ─────────────────────────

        static ElementId ResolveType(Ctx c, BbLinkTypeRow row, BbLinkChoice ch)
        {
            Document doc = c.Doc;
            string ck = (int)ch.Mode + "|" + ch.TypeId.Value + "|" + row.LinkTypeId.Value + "|" + BbLinkModelPlan.SizeText(row.Kind, row.Size);
            if (c.TypeCache.TryGetValue(ck, out ElementId cached)) return cached;
            ElementId id;
            if (ch.Mode == BbChoiceMode.Host) id = ch.TypeId;
            else if (ch.Mode == BbChoiceMode.CopyLink)
            {
                Element srcT = c.Ld.GetElement(row.LinkTypeId);
                if (HostTypes(doc, row.Kind).Any(t => t.Name == srcT?.Name && ((t as FamilySymbol)?.FamilyName ?? "") == ((srcT as FamilySymbol)?.FamilyName ?? "")))
                    c.Res.Notes.Add("«" + TypeLabel((ElementType)srcT) + "» нэртэй төрөл таны файлд аль хэдийн байгаа — таных хэрэглэгдэв (хэмжээ нь link-ийнхээс өөр байж болно)");
                var o = new CopyPasteOptions();
                o.SetDuplicateTypeNamesHandler(new UseDestTypes());
                ICollection<ElementId> ids = ElementTransformUtils.CopyElements(c.Ld, new List<ElementId> { row.LinkTypeId }, doc, null, o);
                id = ids.FirstOrDefault() ?? ElementId.InvalidElementId;
                if (id == ElementId.InvalidElementId)
                {
                    // Ижил нэртэй төрөл таны файлд аль хэдийн байвал Revit шинээр хуулахгүй — тэр нэрээр олно.
                    Element src = c.Ld.GetElement(row.LinkTypeId);
                    id = HostTypes(doc, row.Kind).FirstOrDefault(t => t.Name == src?.Name && ((t as FamilySymbol)?.FamilyName ?? "") == ((src as FamilySymbol)?.FamilyName ?? ""))?.Id ?? ElementId.InvalidElementId;
                }
            }
            else id = NewSized(c, row, ch.TypeId);
            if (doc.GetElement(id) is FamilySymbol fs && !fs.IsActive) { fs.Activate(); doc.Regenerate(); }
            c.TypeCache[ck] = id;
            return id;
        }

        static ElementId NewSized(Ctx c, BbLinkTypeRow row, ElementId donorId)
        {
            Document doc = c.Doc;
            ElementType donor = doc.GetElement(donorId) as ElementType;
            if (donor == null) return ElementId.InvalidElementId;
            BbTypeSize ds = SizeOf(row.Kind, donor);
            var siblings = HostTypes(doc, row.Kind).Where(t => ((t as FamilySymbol)?.FamilyName ?? "") == ((donor as FamilySymbol)?.FamilyName ?? "")).ToList();
            string nm = BbLinkModelPlan.SizedName(row.Kind, donor.Name, ds, row.Size);
            ElementType same = siblings.FirstOrDefault(t => t.Name == nm);
            if (same != null && BbLinkModelPlan.SameSize(row.Kind, SizeOf(row.Kind, same), row.Size)) return same.Id;
            nm = BbLinkModelPlan.SizedName(row.Kind, donor.Name, ds, row.Size, new HashSet<string>(siblings.Select(t => t.Name)));
            ElementType nt = donor.Duplicate(nm);
            if (nt is HostObjAttributes ht)
            {
                if (!SetThickness(ht, row.Size.Thick)) throw new InvalidOperationException("«" + donor.Name + "»-ийн давхаргын зузааныг " + row.Size.Thick.ToString("0") + " болгож чадсангүй");
            }
            else
            {
                var miss = new List<string>();
                if (row.Size.D > 0) { if (!SetLen(nt, DNames, row.Size.D)) miss.Add("D"); }
                else
                {
                    if (!SetLen(nt, BNames, row.Size.B)) miss.Add("b");
                    if (!SetLen(nt, row.Kind == BbLinkKind.Footing ? LNames : HNames, row.Size.H)) miss.Add("h");
                    if (row.Kind == BbLinkKind.Footing && row.Size.Thick > 0) SetLen(nt, TNames, row.Size.Thick);
                }
                if (miss.Count > 0) throw new InvalidOperationException("«" + TypeLabel(donor) + "»-д хэмжээний параметр (" + string.Join(", ", miss) + ") олдсонгүй — «Link-ийн төрлийг хуулж авах»-ыг сонгоно уу");
            }
            c.Res.Notes.Add("шинэ төрөл «" + TypeLabel(nt) + "»");
            return nt.Id;
        }

        static bool SetLen(Element e, string[] names, double mm)
        {
            Parameter p = LenParamRef(e, names);
            if (p == null) return false;
            try { return p.Set(mm / Mm); } catch { return false; }
        }

        static bool SetThickness(HostObjAttributes ht, double mm)
        {
            CompoundStructure cs = ht.GetCompoundStructure();
            if (cs == null || cs.LayerCount == 0 || mm <= 0) return false;
            double delta = mm / Mm - cs.GetWidth();
            int idx = cs.StructuralMaterialIndex;
            if (idx < 0 || idx >= cs.LayerCount)
            {
                idx = 0;
                for (int i = 0; i < cs.LayerCount; i++)
                {
                    bool st = cs.GetLayerFunction(i) == MaterialFunctionAssignment.Structure, bst = cs.GetLayerFunction(idx) == MaterialFunctionAssignment.Structure;
                    if ((st && !bst) || (st == bst && cs.GetLayerWidth(i) > cs.GetLayerWidth(idx))) idx = i;
                }
            }
            double nw = cs.GetLayerWidth(idx) + delta;
            if (nw * Mm < 5) return false;
            cs.SetLayerWidth(idx, nw);
            ht.SetCompoundStructure(cs);
            return Math.Abs(ht.GetCompoundStructure().GetWidth() * Mm - mm) < 0.5;
        }

        // ───────────────────────── байрлуулах ─────────────────────────

        /// <summary>In-place (гараар загварчилсан) элементийг төрлөөр нь байрлуулж болохгүй (CopyLink буруу геометр өгсөн) — элементийг өөрийг нь хуулна.</summary>
        static Element CopyInstance(Ctx c, Element le)
        {
            var o = new CopyPasteOptions();
            o.SetDuplicateTypeNamesHandler(new UseDestTypes());
            // Таны файлд ижил нэртэй in-place гэр бүл байвал Revit ТАНЫХЫГ хэрэглэдэг (өөр геометр — MODERN LIFE-д хэмжигдсэн), харин таныхыг түр
            // нэрлэх нь түүнийг (group доторх бол group-ийг) өөрчилж хуваалцсан файлд commit-ийг буцаадаг — тийм элементийг алгасна.
            string fam = (le as FamilyInstance)?.Symbol?.Family?.Name ?? "";
            if (new FilteredElementCollector(c.Doc).OfClass(typeof(Family)).Cast<Family>().Any(f => f.Name == fam))
            {
                c.Res.Notes.Add("in-place «" + fam + "» (link #" + le.Id.Value + "): таны файлд ижил нэртэй in-place гэр бүл байгаа тул алгасав — link-ээс гараар хуулна уу (Copy / Paste Aligned)");
                return null;
            }
            ICollection<ElementId> ids = ElementTransformUtils.CopyElements(c.Ld, new List<ElementId> { le.Id }, c.Doc, c.T, o);
            return ids.Select(id => c.Doc.GetElement(id)).FirstOrDefault(e => e != null && e.Category != null && e.Category.Id == le.Category.Id);
        }

        static Element Place(Ctx c, BbLinkKind kind, Element le, ElementId typeId)
        {
            if (le is FamilyInstance ip && ip.Symbol?.Family != null && ip.Symbol.Family.IsInPlace) return CopyInstance(c, le);
            switch (kind)
            {
                case BbLinkKind.Column: return PlaceColumn(c, (FamilyInstance)le, (FamilySymbol)c.Doc.GetElement(typeId));
                case BbLinkKind.Beam: return PlaceBeam(c, (FamilyInstance)le, (FamilySymbol)c.Doc.GetElement(typeId));
                case BbLinkKind.Footing: return PlaceFooting(c, (FamilyInstance)le, (FamilySymbol)c.Doc.GetElement(typeId));
                case BbLinkKind.Wall: return PlaceWall(c, (Wall)le, typeId);
                default: return PlaceFloor(c, (Floor)le, typeId);
            }
        }

        static double LevelElev(Document d, ElementId id) { return (d.GetElement(id ?? ElementId.InvalidElementId) as Level)?.Elevation ?? 0; }
        static double Dbl(Element e, BuiltInParameter bip) { return e.get_Parameter(bip)?.AsDouble() ?? 0; }
        static double Angle(Transform t) { return Math.Atan2(t.BasisX.Y, t.BasisX.X); }

        static void SetD(Element e, BuiltInParameter bip, double v) { Parameter p = e.get_Parameter(bip); if (p != null && !p.IsReadOnly) p.Set(v); }

        static void CopyInt(Element src, Element dst, BuiltInParameter bip)
        {
            try { Parameter a = src.get_Parameter(bip), b = dst.get_Parameter(bip); if (a != null && b != null && !b.IsReadOnly && a.HasValue) b.Set(a.AsInteger()); } catch { }
        }

        static void CopyDbl(Element src, Element dst, BuiltInParameter bip)
        {
            try { Parameter a = src.get_Parameter(bip), b = dst.get_Parameter(bip); if (a != null && b != null && !b.IsReadOnly && a.HasValue) b.Set(a.AsDouble()); } catch { }
        }

        static Element PlaceColumn(Ctx c, FamilyInstance fi, FamilySymbol sym)
        {
            Document doc = c.Doc, ld = c.Ld;
            double baseZ = c.Z(LevelElev(ld, fi.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM)?.AsElementId()) + Dbl(fi, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM));
            double topZ = c.Z(LevelElev(ld, fi.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM)?.AsElementId()) + Dbl(fi, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM));
            Level bl = c.Lvl(baseZ), tl = c.Lvl(topZ);
            int slant = fi.get_Parameter(BuiltInParameter.SLANTED_COLUMN_TYPE_PARAM)?.AsInteger() ?? 0;
            if (slant != 0 && fi.Location is LocationCurve lc)
            {
                Curve cv = lc.Curve.CreateTransformed(c.T);
                return doc.Create.NewFamilyInstance(cv, sym, bl, StructuralType.Column);
            }
            if (!(fi.Location is LocationPoint lp)) return null;
            XYZ p = c.T.OfPoint(lp.Point);
            FamilyInstance nc = doc.Create.NewFamilyInstance(new XYZ(p.X, p.Y, bl.Elevation), sym, bl, StructuralType.Column);
            CopyFamilyParams(c, fi, nc);
            SetD(nc, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, baseZ - bl.Elevation);
            nc.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM)?.Set(tl.Id);
            SetD(nc, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM, topZ - tl.Elevation);
            double ang = lp.Rotation + Angle(c.T);
            if (Math.Abs(ang) > 1e-6) ElementTransformUtils.RotateElement(doc, nc.Id, Line.CreateBound(new XYZ(p.X, p.Y, 0), new XYZ(p.X, p.Y, 1)), ang);
            if (fi.Mirrored) c.Res.Notes.Add("багана #" + fi.Id.Value + " (link) толин тусгалтай — эргэлтийг шалгана уу");
            return nc;
        }

        static Element PlaceFooting(Ctx c, FamilyInstance fi, FamilySymbol sym)
        {
            Document doc = c.Doc;
            if (!(fi.Location is LocationPoint lp)) return null;
            XYZ p = c.T.OfPoint(lp.Point);
            ElementId llid = fi.LevelId != null && fi.LevelId != ElementId.InvalidElementId ? fi.LevelId : fi.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM)?.AsElementId();
            Level lvl = llid != null && llid != ElementId.InvalidElementId ? c.Lvl(c.Z(LevelElev(c.Ld, llid))) : c.Lvl(p.Z, 3000);
            FamilyInstance nf;
            if (fi.Host != null && c.Made.TryGetValue(fi.Host.Id, out Element newHost) && newHost.IsValidObject)
                nf = doc.Create.NewFamilyInstance(p, sym, newHost, lvl, StructuralType.Footing);   // хавтан дээр хостлогддог (лифтний худаг)
            else if (fi.Host != null && !(fi.Host is Level))
            {
                // Хостгүй тавибал хэлбэр, өндөр нь буруу (лифтний худаг 4100 мм дээш гарсан); таны хавтанд хостлох нь таны хавтанг өөрчилнө.
                c.Res.Notes.Add("суурь #" + fi.Id.Value + " (link): хост «" + fi.Host.Name + "» энэ удаа үүсээгүй (таны хавтан тэр байранд байгаа?) — алгасав");
                return null;
            }
            else nf = doc.Create.NewFamilyInstance(new XYZ(p.X, p.Y, lvl.Elevation), sym, lvl, StructuralType.Footing);
            CopyFamilyParams(c, fi, nf);
            double ang = lp.Rotation + Angle(c.T);
            if (Math.Abs(ang) > 1e-6) ElementTransformUtils.RotateElement(doc, nf.Id, Line.CreateBound(new XYZ(p.X, p.Y, 0), new XYZ(p.X, p.Y, 1)), ang);
            // Түвшнээс өндрийн зөрүүг параметрээр (MoveElement босоо чиглэлд түвшинд түгжигдсэн суурийг хөдөлгөдөггүй — хэмжигдсэн).
            bool hosted = nf.Host != null && !(nf.Host is Level);
            if (!hosted)
                foreach (BuiltInParameter b in new[] { BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM, BuiltInParameter.INSTANCE_ELEVATION_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM })
                {
                    Parameter op = nf.get_Parameter(b);
                    if (op != null && !op.IsReadOnly) { op.Set(p.Z - lvl.Elevation); break; }
                }
            doc.Regenerate();
            XYZ q = (nf.Location as LocationPoint)?.Point;
            if (q != null)
            {
                XYZ d = hosted ? new XYZ(p.X - q.X, p.Y - q.Y, 0) : p - q;
                if (d.GetLength() > 0.5 / Mm) ElementTransformUtils.MoveElement(doc, nf.Id, d);
                doc.Regenerate();
                XYZ q2 = (nf.Location as LocationPoint)?.Point;
                if (q2 != null && Math.Abs(q2.Z - p.Z) * Mm > 2) c.Res.Notes.Add("суурь #" + fi.Id.Value + " (link): өндөр " + (q2.Z * Mm).ToString("0") + " ≠ " + (p.Z * Mm).ToString("0"));
            }
            return nf;
        }

        static Element PlaceBeam(Ctx c, FamilyInstance fi, FamilySymbol sym)
        {
            Document doc = c.Doc;
            Curve cv = ((LocationCurve)fi.Location).Curve.CreateTransformed(c.T);
            ElementId rl = fi.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsElementId();
            double refZ = rl != null && rl != ElementId.InvalidElementId ? c.Z(LevelElev(c.Ld, rl)) : Math.Min(cv.GetEndPoint(0).Z, cv.GetEndPoint(1).Z);
            Level lvl = c.Lvl(refZ);
            // Шууд байранд нь үүсгэвэл Revit үүсэх агшинд таны хана / group-тэй холбогдож тэднийг өөрчилдөг (холболтыг дараа нь хориглосон ч
            // хана «өөрчлөгдсөн» болж хуваалцсан файлд commit буцаагдсан) — хол (2 км) үүсгэж, холболтыг хориглоод байранд нь зөөнө.
            XYZ away = new XYZ(2000000 / Mm, 2000000 / Mm, 0);
            FamilyInstance nb = doc.Create.NewFamilyInstance(cv.CreateTransformed(Transform.CreateTranslation(away)), sym, lvl, StructuralType.Beam);
            // Үүсэнгүүт хана / баганад наалдаж шугам нь уртсдаг (75 мм хэмжигдсэн) — эхлээд холболтгүй, бүгд үүссэний дараа RejoinBeams.
            for (int end = 0; end < 2; end++) try { StructuralFramingUtils.DisallowJoinAtEnd(nb, end); } catch { }
            CopyFamilyParams(c, fi, nb);
            ((LocationCurve)nb.Location).Curve = cv;
            foreach (BuiltInParameter b in new[] { BuiltInParameter.YZ_JUSTIFICATION, BuiltInParameter.Y_JUSTIFICATION, BuiltInParameter.Z_JUSTIFICATION })
                CopyInt(fi, nb, b);
            foreach (BuiltInParameter b in new[] { BuiltInParameter.Y_OFFSET_VALUE, BuiltInParameter.Z_OFFSET_VALUE, BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE,
                                                   BuiltInParameter.START_EXTENSION, BuiltInParameter.END_EXTENSION })
                CopyDbl(fi, nb, b);
            doc.Regenerate();
            UnjoinForeign(c, nb);
            if (nb.Location is LocationCurve nl)
            {
                Curve now = nl.Curve;
                if (now.GetEndPoint(0).DistanceTo(cv.GetEndPoint(0)) > 1 / Mm || now.GetEndPoint(1).DistanceTo(cv.GetEndPoint(1)) > 1 / Mm) nl.Curve = cv;
            }
            return nb;
        }

        /// <summary>Revit шинэ элементийг таны байсан элементтэй (хана, group доторх) автоматаар Join хийдэг — тэрийг салгана (таных хөндөгдөхгүй).</summary>
        static void UnjoinForeign(Ctx c, Element ne)
        {
            ICollection<ElementId> js;
            try { js = JoinGeometryUtils.GetJoinedElements(c.Doc, ne); } catch { return; }
            if (js == null || js.Count == 0) return;
            var mineNow = new HashSet<ElementId>(c.Made.Values.Where(x => x.IsValidObject).Select(x => x.Id));
            foreach (ElementId id in js)
            {
                if (mineNow.Contains(id)) continue;
                Element o = c.Doc.GetElement(id);
                if (o == null) continue;
                try { JoinGeometryUtils.UnjoinGeometry(c.Doc, ne, o); c.Res.Unjoined++; } catch { }
            }
        }

        static Element PlaceWall(Ctx c, Wall w, ElementId typeId)
        {
            Document doc = c.Doc, ld = c.Ld;
            Curve cv = ((LocationCurve)w.Location).Curve.CreateTransformed(c.T);
            double baseZ = c.Z(LevelElev(ld, w.LevelId) + Dbl(w, BuiltInParameter.WALL_BASE_OFFSET));
            double h = Dbl(w, BuiltInParameter.WALL_USER_HEIGHT_PARAM);
            if (h <= 0) { BoundingBoxXYZ bb = w.get_BoundingBox(null); h = bb == null ? 0 : bb.Max.Z - bb.Min.Z; }
            if (h <= 0) return null;
            double topZ = baseZ + h;
            Level bl = c.Lvl(baseZ);
            Curve onLevel = cv.CreateTransformed(Transform.CreateTranslation(new XYZ(0, 0, bl.Elevation - cv.GetEndPoint(0).Z)));
            Wall nw = Wall.Create(doc, onLevel, typeId, bl.Id, h, baseZ - bl.Elevation, false, true);
            // Таны байсан хана / group руу автоматаар холбогдож тэднийг өөрчлөхгүй (хуваалцсан файлд бусдын элемент → commit бүхэлдээ буцаагдсан).
            for (int end = 0; end < 2; end++) try { WallUtils.DisallowWallJoinAtEnd(nw, end); } catch { }
            Level tl = c.Lvl(topZ, 50);
            if (tl != null && Math.Abs(tl.Elevation - topZ) * Mm <= 50 && tl.Elevation > bl.Elevation + 1e-6)
            {
                nw.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE)?.Set(tl.Id);
                SetD(nw, BuiltInParameter.WALL_TOP_OFFSET, topZ - tl.Elevation);
            }
            if (w.Flipped) nw.Flip();
            CopyInt(w, nw, BuiltInParameter.WALL_KEY_REF_PARAM);
            ((LocationCurve)nw.Location).Curve = onLevel;
            doc.Regenerate();
            WallOpenings(c, w, nw, onLevel);
            return nw;
        }

        static double FirstLen(Element inst, params BuiltInParameter[] bips)
        {
            foreach (BuiltInParameter b in bips)
            {
                foreach (Element e in new[] { inst, inst.Document.GetElement(inst.GetTypeId()) })
                {
                    Parameter p = e?.get_Parameter(b);
                    if (p != null && p.StorageType == StorageType.Double && p.AsDouble() > 1e-3) return p.AsDouble();
                }
            }
            return 0;
        }

        static void WallOpenings(Ctx c, Wall w, Wall nw, Curve onLevel)
        {
            IList<ElementId> ins;
            try { ins = w.FindInserts(true, false, false, false); } catch { return; }
            if (ins == null || ins.Count == 0) return;
            if (!(onLevel is Line line)) { c.Res.Notes.Add("муруй хана #" + w.Id.Value + " (link): " + ins.Count + " нүх хийгдсэнгүй"); return; }
            XYZ s = line.GetEndPoint(0), dir = line.Direction;
            double len = line.Length;
            foreach (ElementId id in ins)
            {
                Element e = c.Ld.GetElement(id);
                try
                {
                    double u0, u1, z0, z1;
                    if (e is Opening op)
                    {
                        if (!op.IsRectBoundary || op.BoundaryRect == null || op.BoundaryRect.Count < 2) continue;
                        XYZ a = c.T.OfPoint(op.BoundaryRect[0]), b = c.T.OfPoint(op.BoundaryRect[1]);
                        u0 = (a - s).DotProduct(dir); u1 = (b - s).DotProduct(dir); z0 = Math.Min(a.Z, b.Z); z1 = Math.Max(a.Z, b.Z);
                    }
                    else if (e is FamilyInstance fi && fi.Location is LocationPoint lp)
                    {
                        double wd = FirstLen(fi, BuiltInParameter.FAMILY_ROUGH_WIDTH_PARAM, BuiltInParameter.FAMILY_WIDTH_PARAM, BuiltInParameter.DOOR_WIDTH, BuiltInParameter.WINDOW_WIDTH);
                        double ht = FirstLen(fi, BuiltInParameter.FAMILY_ROUGH_HEIGHT_PARAM, BuiltInParameter.FAMILY_HEIGHT_PARAM, BuiltInParameter.DOOR_HEIGHT, BuiltInParameter.WINDOW_HEIGHT);
                        if (wd > 0 && ht > 0)
                        {
                            double uc = (c.T.OfPoint(lp.Point) - s).DotProduct(dir);
                            u0 = uc - wd / 2; u1 = uc + wd / 2;
                            z0 = c.Z(LevelElev(c.Ld, fi.LevelId) + Dbl(fi, BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM));
                            z1 = z0 + ht;
                        }
                        else
                        {
                            double[] bx = BoxOf(fi.get_BoundingBox(null), c.T);
                            if (bx == null) continue;
                            u0 = double.MaxValue; u1 = double.MinValue;
                            foreach (double x in new[] { bx[0], bx[3] }) foreach (double y in new[] { bx[1], bx[4] })
                                { double u = (new XYZ(x / Mm, y / Mm, 0) - new XYZ(s.X, s.Y, 0)).DotProduct(dir); u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); }
                            z0 = bx[2] / Mm; z1 = bx[5] / Mm;
                        }
                    }
                    else continue;
                    if (!BbLinkModelPlan.ClipOpening(u0 * Mm, u1 * Mm, len * Mm, out double a0, out double a1)) continue;
                    XYZ p0 = s + dir * (a0 / Mm), p1 = s + dir * (a1 / Mm);
                    c.Doc.Create.NewOpening(nw, new XYZ(p0.X, p0.Y, z0), new XYZ(p1.X, p1.Y, z1));
                    c.Res.Openings++;
                }
                catch (Exception ex) { if (c.Res.Notes.Count < 60) c.Res.Notes.Add("хана #" + w.Id.Value + " нүх #" + id.Value + ": " + ex.Message); }
            }
        }

        /// <summary>Эмх замбараагүй хэрчмүүдийг төгсгөлөөр нь холбож битүү хүрээ болгоно (sketch-ийн профайл эрэмбэгүй байж болно).</summary>
        static List<CurveLoop> Chain(IEnumerable<Curve> curves)
        {
            var left = curves.ToList();
            var loops = new List<CurveLoop>();
            const double tol = 0.5 / Mm;
            while (left.Count > 0)
            {
                var loop = new List<Curve> { left[0] };
                left.RemoveAt(0);
                bool grew = true;
                while (grew && loop.Last().GetEndPoint(1).DistanceTo(loop[0].GetEndPoint(0)) > tol)
                {
                    grew = false;
                    XYZ end = loop.Last().GetEndPoint(1);
                    for (int i = 0; i < left.Count; i++)
                    {
                        if (left[i].GetEndPoint(0).DistanceTo(end) < tol) { loop.Add(left[i]); left.RemoveAt(i); grew = true; break; }
                        if (left[i].GetEndPoint(1).DistanceTo(end) < tol) { loop.Add(left[i].CreateReversed()); left.RemoveAt(i); grew = true; break; }
                    }
                }
                loops.Add(CurveLoop.Create(loop));
            }
            return loops;
        }

        static Element PlaceFloor(Ctx c, Floor f, ElementId typeId)
        {
            Document doc = c.Doc, ld = c.Ld;
            Sketch sk = ld.GetElement(f.SketchId) as Sketch;
            if (sk == null) return null;
            double topZ = c.Z(LevelElev(ld, f.LevelId) + Dbl(f, BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM));
            Level lvl = c.Lvl(topZ);
            var loops = new List<CurveLoop>();
            foreach (CurveArray arr in sk.Profile)
            {
                var cs = new List<Curve>();
                foreach (Curve cv in arr)
                {
                    Curve t = cv.CreateTransformed(c.T);
                    double dz = lvl.Elevation - t.GetEndPoint(0).Z;
                    cs.Add(Math.Abs(dz) > 1e-9 ? t.CreateTransformed(Transform.CreateTranslation(new XYZ(0, 0, dz))) : t);
                }
                loops.AddRange(Chain(cs));
            }
            if (loops.Count == 0) return null;
            Floor nf = Floor.Create(doc, loops, typeId, lvl.Id, true, null, 0);
            SetD(nf, BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, topZ - lvl.Elevation);
            BoundingBoxXYZ lb = f.get_BoundingBox(null);
            double th = LayeredThick(ld.GetElement(f.GetTypeId()) as HostObjAttributes);
            if (lb != null && th > 0 && (lb.Max.Z - lb.Min.Z) * Mm > th + 20)
                c.Res.Notes.Add("хавтан #" + f.Id.Value + " (link) налуу / хэлбэр засварласан — тэгш хавтан болж үүсэв");
            return nf;
        }
    }
}
