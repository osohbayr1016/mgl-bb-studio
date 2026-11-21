using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>Нэг давхрын далд багана — арматур үүсгэх оролт.  Локал XY = family instance-ийн хүрээ, z = ёроолоос дээш.</summary>
    internal sealed class BbHiddenColItem
    {
        public FamilyInstance Column;
        public Transform Tr;
        /// <summary>Ёроол / оройн дэлхийн Z (фут).</summary>
        public double ZBase, ZTop;
        public BbHiddenColInput Input = new BbHiddenColInput();
        public string Mark = "", Level = "", Skip, Shape = "";
        public int Foreign, Own;
        /// <summary>Давтагдах давхрын мөрийн сүүлийн элемент (энэ давхар түүнийг хүртэл төлөөлнө) — «Бүлэглэл»-ийн дээд түвшин; null = өөрөө.</summary>
        public FamilyInstance RunTop;
    }

    /// <summary>
    /// «Далд баганын арматур» — цутгамал ханын уулзвар дахь Г / Т / + хэлбэрийн багана (B блок, бүрэн цутгамал систем; «AI суралц» 2026-11-21).
    /// Ердийн баганын <see cref="BbColumnRebarGen"/>-ээс БҮРЭН ТУСДАА: тэр код, түүний дэвтэр, дүрмийг хөндөхгүй (хэрэглэгч: «өмнө нь хийсэн баганын
    /// арматурчлалыг эвдэх эрсдэлтэй, тусдаа байлгаарай»).  Зөвхөн нийтлэг үүсгэгчийг (<see cref="BbRebarBuilder"/>, <see cref="BbRebarKeep"/>) дуудна.
    /// Тэгш өнцөгт баганыг ЭНД авахгүй — тэр нь «Баганын арматур».
    /// </summary>
    internal static class BbHiddenColRebarGen
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }
        public const string PartitionHead = "ДАЛД БАГАНА ";

        /// <summary>Огтлолын контур: хамгийн доод, доош харсан хавтгай нүүрний гадна гогцоо (локал мм, шулуун дээрх илүү оройгүй).</summary>
        public static List<double[]> Outline(FamilyInstance fi, out Transform tr, out double zBase, out double zTop)
        {
            tr = fi.GetTransform();
            zBase = zTop = 0;
            PlanarFace low = null;
            double top = double.MinValue;
            Action<GeometryElement> walk = null;
            walk = ge =>
            {
                foreach (GeometryObject go in ge)
                {
                    if (go is GeometryInstance gi) walk(gi.GetInstanceGeometry());
                    else if (go is Solid so && so.Volume > 1e-6)
                        foreach (Face fc in so.Faces)
                        {
                            if (!(fc is PlanarFace pf)) continue;
                            if (pf.FaceNormal.Z < -0.99 && (low == null || pf.Origin.Z < low.Origin.Z - 1e-6 || (Math.Abs(pf.Origin.Z - low.Origin.Z) < 1e-6 && pf.Area > low.Area))) low = pf;
                            if (pf.FaceNormal.Z > 0.99) top = Math.Max(top, pf.Origin.Z);
                        }
                }
            };
            GeometryElement g = fi.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
            if (g == null) return null;
            walk(g);
            if (low == null || top <= low.Origin.Z) return null;
            zBase = low.Origin.Z; zTop = top;
            Transform inv = tr.Inverse;
            CurveLoop best = null; double bestLen = 0;
            foreach (CurveLoop cl in low.GetEdgesAsCurveLoops()) { double l = cl.GetExactLength(); if (l > bestLen) { bestLen = l; best = cl; } }
            if (best == null) return null;
            var pts = new List<double[]>();
            foreach (Curve c in best)
            {
                if (!(c is Line)) return null;                           // муруй талтай — далд багана биш
                XYZ l = inv.OfPoint(c.GetEndPoint(0));
                pts.Add(new[] { Math.Round(Mm(l.X)), Math.Round(Mm(l.Y)) });
            }
            // шулуун дээрх завсрын оройг хасна
            for (int i = pts.Count - 1; i >= 0 && pts.Count > 4; i--)
            {
                double[] a = pts[(i + pts.Count - 1) % pts.Count], b = pts[i], c2 = pts[(i + 1) % pts.Count];
                if (Math.Abs((b[0] - a[0]) * (c2[1] - b[1]) - (b[1] - a[1]) * (c2[0] - b[0])) < 1) pts.RemoveAt(i);
            }
            return pts;
        }

        public static string ShapeName(int arms, int vertices)
        {
            return vertices == 6 ? "Г" : vertices == 8 ? "Т" : vertices == 12 ? "+" : arms + " хэсэг";
        }

        /// <summary>Далд багана уу: бетон, босоо, огтлол нь тэгш өнцөгт БИШ тэгш өнцөгт эвдэрсэн шугам (≥ 6 орой, ≥ 2 гар).</summary>
        public static BbHiddenColItem Analyze(Document doc, FamilyInstance fi)
        {
            if (fi == null || (fi.Category?.Id.Value ?? 0) != (long)BuiltInCategory.OST_StructuralColumns) return null;
            if (fi.StructuralMaterialType != StructuralMaterialType.Concrete && fi.StructuralMaterialType != StructuralMaterialType.PrecastConcrete) return null;
            List<double[]> o;
            Transform tr; double z0, z1;
            try { o = Outline(fi, out tr, out z0, out z1); } catch { return null; }
            if (o == null || o.Count < 6 || !BbHiddenColPlan.IsRectilinear(o)) return null;
            List<BbHcRect> arms = BbHiddenColPlan.Arms(o);
            if (arms.Count < 2) return null;
            var it = new BbHiddenColItem { Column = fi, Tr = tr, ZBase = z0, ZTop = z1, Mark = BbGeom.Mark(fi), Shape = ShapeName(arms.Count, o.Count) };
            if (string.IsNullOrEmpty(it.Mark)) it.Mark = "#" + fi.Id.Value;
            try { it.Level = doc.GetElement(fi.LevelId)?.Name ?? ""; } catch { }
            it.Input.Outline = o;
            it.Input.Height = Math.Round(Mm(z1 - z0));
            if (fi.IsSlantedColumn) it.Skip = "налуу багана";
            else if (Math.Abs(tr.BasisZ.Z) < 0.999) it.Skip = "хазайсан family";
            else if (it.Input.Height < 600) it.Skip = "хэт намхан (" + it.Input.Height + " мм)";
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, fi)) { if (BbBeamRebarGen.IsOwn(r)) it.Own++; else it.Foreign++; }
            return it;
        }

        public static List<BbHiddenColItem> Collect(Document doc, IEnumerable<FamilyInstance> columns)
        {
            var res = new List<BbHiddenColItem>();
            foreach (FamilyInstance fi in columns)
            {
                BbHiddenColItem it = Analyze(doc, fi);
                if (it != null) res.Add(it);
            }
            // Дээд / доод хөрш: XY давхцсан, ёроол нь энэ оройд (± 100 мм) тулсан бетон багана (ямар ч хэлбэр).
            var all = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Select(f => new { F = f, B = f.get_BoundingBox(null) }).Where(x => x.B != null).ToList();
            var floors = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).WhereElementIsNotElementType().Select(e => e.get_BoundingBox(null)).Where(b => b != null).ToList();
            foreach (BbHiddenColItem it in res)
            {
                BoundingBoxXYZ b = it.Column.get_BoundingBox(null);
                if (b == null) continue;
                double cx = (b.Min.X + b.Max.X) / 2, cy = (b.Min.Y + b.Max.Y) / 2;
                foreach (var o in all)
                {
                    if (o.F.Id == it.Column.Id || cx < o.B.Min.X || cx > o.B.Max.X || cy < o.B.Min.Y || cy > o.B.Max.Y) continue;
                    if (Math.Abs(o.B.Min.Z - it.ZTop) < Ft(100) && o.B.Max.Z > it.ZTop + Ft(500)) it.Input.ContinuesAbove = true;
                    if (Math.Abs(o.B.Max.Z - it.ZBase) < Ft(100)) it.Input.HasBelow = true;
                }
                double joint = 0;
                foreach (BoundingBoxXYZ f in floors)
                {
                    if (Math.Abs(f.Max.Z - it.ZTop) > Ft(150) || f.Max.X < b.Min.X || f.Min.X > b.Max.X || f.Max.Y < b.Min.Y || f.Min.Y > b.Max.Y) continue;
                    double t = Mm(it.ZTop - f.Min.Z);
                    if (t >= 100 && t <= 600) joint = Math.Max(joint, t);
                }
                it.Input.Joint = joint > 0 ? Math.Round(joint) : 200;
                // Доор нь хавтан суурь / суурь (дээд нүүр нь баганын ёроолд ± 100): гаргалгаа суурийн ёроол + 130 хүртэл бууна (B блок ДБГ).
                if (!it.Input.HasBelow)
                    foreach (Element fe in new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_Floors), new ElementCategoryFilter(BuiltInCategory.OST_StructuralFoundation))).WhereElementIsNotElementType())
                    {
                        BoundingBoxXYZ f = fe.get_BoundingBox(null);
                        if (f == null || Math.Abs(f.Max.Z - it.ZBase) > Ft(100) || f.Max.X < b.Min.X || f.Min.X > b.Max.X || f.Max.Y < b.Min.Y || f.Min.Y > b.Max.Y) continue;
                        double depth = Mm(it.ZBase - f.Min.Z) - 130;
                        if (depth >= 300 && depth <= 4000) it.Input.FootDepth = Math.Max(it.Input.FootDepth, Math.Round(depth));
                    }
            }
            return res.OrderBy(x => x.Mark, StringComparer.CurrentCulture).ThenBy(x => x.ZBase).ToList();
        }

        public static string Partition(BbHiddenColItem it) { return PartitionHead + it.Mark; }

        /// <summary>
        /// Давтагдах давхар (B блок: ДБ-6 8.00 ÷ 24.50 ба 27.80 ÷ 67.40-ийг инженер НЭГ давхраар загварчилж түүвэрт олшруулсан): нэг босоо мөрийн
        /// доороос дээш дараалсан давхруудаас огтлол, өндөр, диаметр (зөрүүлгийн диаметр ч), дээд / доод хөрш ижил бол эхнийх нь л арматурчлагдана.
        /// Буцаах: алгасах элементүүд.  <paramref name="presetOf"/> = тухайн давхрын тохиргоо.
        /// </summary>
        public static HashSet<long> Repeats(IEnumerable<BbHiddenColItem> stack, Func<BbHiddenColItem, BbHiddenColPreset> presetOf)
        {
            var skip = new HashSet<long>();
            string prev = null;
            BbHiddenColItem keeper = null;
            foreach (BbHiddenColItem it in stack.OrderBy(x => x.ZBase))
            {
                BbHiddenColPreset p = presetOf(it);
                string sig = string.Join(";", it.Input.Outline.Select(q => q[0] + "," + q[1])) + "|" + it.Input.Height + "|" + it.Input.Joint + "|" + it.Input.ContinuesAbove + "|" + it.Input.HasBelow +
                             "|" + p.CornerD + "|" + p.MidD + "|" + p.LapCornerD + "|" + p.LapMidD + "|" + p.TieD;
                if (sig == prev && it.Skip == null) { skip.Add(it.Column.Id.Value); if (keeper != null) keeper.RunTop = it.Column; }
                else keeper = it;
                prev = sig;
            }
            return skip;
        }

        /// <summary>Алгассан (давтагдах) давхарт өмнө ББ-ийн үүсгэсэн далд баганын арматурыг устгана (гараар тавьсныг хөндөхгүй).</summary>
        public static int ClearOwn(Document doc, BbHiddenColItem it)
        {
            var ids = DeleteSet(doc, it, false);
            if (ids.Count > 0) doc.Delete(ids);
            return ids.Count;
        }

        /// <summary>Далд баганын тэмдгүүд (тухайн баримтад) — ажлын зургийн нэр, хуудас, түүвэрт «ДАЛД БАГАНА» болгоход.  Нэг удаа тооцоод хадгална.</summary>
        static readonly Dictionary<string, HashSet<string>> hiddenMarks = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        public static bool IsHiddenMark(Document doc, string mark)
        {
            if (doc == null || string.IsNullOrEmpty(mark)) return false;
            string key = doc.PathName + "|" + doc.Title;
            if (!hiddenMarks.TryGetValue(key, out HashSet<string> set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (FamilyInstance f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                {
                    string m = BbGeom.Mark(f);
                    if (m.Length == 0 || !seen.Add(m + "|" + f.Symbol?.Id.Value)) continue;   // төрөл бүрээс нэг
                    if (!set.Contains(m) && Analyze(doc, f) != null) set.Add(m);
                }
                hiddenMarks[key] = set;
            }
            return set.Contains(mark);
        }

        /// <summary>Шинэ далд багана нэмэгдсэн / хэлбэр өөрчлөгдсөн бол дахин тооцуулна.</summary>
        public static void ResetHiddenMarks() { hiddenMarks.Clear(); }

        /// <summary>«БАГАНА …» → «ДАЛД БАГАНА …» (аль хэдийн «ДАЛД» бол хэвээр).</summary>
        public static string HiddenName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.StartsWith("ДАЛД ", StringComparison.Ordinal)) return name;
            return name.StartsWith("БАГАНА ", StringComparison.Ordinal) ? "ДАЛД " + name : name;
        }

        /// <summary>«Бүлэглэл»: «ДАЛД БАГАНА ДБ-6 /-0.10 ÷ 4.10/» (ёроол / оройн төслийн түвшин, м).</summary>
        public static string GroupName(Document doc, BbHiddenColItem it)
        {
            // Инженер шиг ТҮВШНЭЭР («ДАЛД БАГАНА ДБ-1 /-0.10 ÷ 4.10/»), давтагдах давхарт мөрийн оройн түвшин хүртэл («/8.00 ÷ 24.50/»).
            double lo = LevelOf(doc, it.Column, BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, it.ZBase);
            FamilyInstance top = it.RunTop ?? it.Column;
            double hi = LevelOf(doc, top, BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, top.get_BoundingBox(null)?.Max.Z ?? it.ZTop);
            return Partition(it) + " /" + BbNames.LevelText(Mm(lo)) + " ÷ " + BbNames.LevelText(Mm(hi)) + "/";
        }

        static double LevelOf(Document doc, FamilyInstance m, BuiltInParameter bip, double fallback)
        {
            // Түвшний ХАРАГДАХ утга (тэмдэг, инженерийн бичвэр «8.00»); ProjectElevation нь суурь цэгийн зөрүүтэй байж болно (B блок: 8.18).
            try { if (doc.GetElement(m.get_Parameter(bip)?.AsElementId() ?? ElementId.InvalidElementId) is Level l) return l.Elevation; } catch { }
            // Түвшин холбогдоогүй (дээд түвшингүй багана г.м.): өндөрт хамгийн ойр түвшний харагдах утга — дотоод өндрийг шууд бичвэл «75.58» гэж гарч байв.
            Level nl = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => Math.Abs(l.ProjectElevation - fallback)).FirstOrDefault();
            if (nl != null && Math.Abs(nl.ProjectElevation - fallback) < BbGeom.Ft(500)) return nl.Elevation;
            return fallback;
        }

        /// <summary>
        /// Өндрөөр диаметр солих (B блок: +27.80-аас дээш Ø18 + Ø16): ёроол нь <paramref name="upFromM"/> түвшнээс (м, төслийн; NaN = солихгүй) дээш
        /// багана дээд диаметрээр; түүний доорх давхрын саваа дээд (жижиг) диаметрийн зөрүүлгийн уртаар гарна.  Түвшин ба баганын ёроол хучилтын
        /// зузаанаар зөрдөг тул 500 мм-ийн хүлцэлтэй.
        /// </summary>
        public static BbHiddenColPreset PresetFor(BbHiddenColPreset low, double upFromM, int upCornerD, int upMidD, BbHiddenColItem it)
        {
            var q = new BbHiddenColPreset
            {
                CornerD = low.CornerD, MidD = low.MidD, TieD = low.TieD, PinD = low.PinD, Cover = low.Cover, MaxSpacing = low.MaxSpacing, DenseStep = low.DenseStep, NormalStep = low.NormalStep,
                PinStep = low.PinStep, FirstTie = low.FirstTie, Stagger = low.Stagger, CrankLen = low.CrankLen, TopCover = low.TopCover, LapCorner = low.LapCorner, LapMid = low.LapMid,
            };
            if (double.IsNaN(upFromM) || upCornerD <= 0 || upMidD <= 0) return q;
            double lim = upFromM * 1000 - 500;
            if (Mm(it.ZBase) >= lim) { q.CornerD = upCornerD; q.MidD = upMidD; }
            else if (Mm(it.ZTop) >= lim) { q.LapCornerD = upCornerD; q.LapMidD = upMidD; }
            return q;
        }

        static BbSteel SteelOf(RebarBarType t)
        {
            string n = t?.Name ?? "";
            return n.Contains("500") ? BbSteel.A500 : n.Contains("240") ? BbSteel.A240 : BbSteel.A400;
        }

        /// <summary>Устгагдах арматур: өөрийн үүсгэсэн; <paramref name="replaceForeign"/> бол гараар тавьсан ч — ГЭХДЭЭ өөр гишүүний Partition-тайг (хана г.м.) хэзээ ч үгүй.</summary>
        public static List<ElementId> DeleteSet(Document doc, BbHiddenColItem it, bool replaceForeign)
        {
            var res = new List<ElementId>();
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, it.Column))
            {
                if (BbBeamRebarGen.IsOwn(r)) { res.Add(r.Id); continue; }
                if (!replaceForeign) continue;
                string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                if (part.Length == 0 || part.StartsWith(PartitionHead, StringComparison.Ordinal)) res.Add(r.Id);
            }
            return res;
        }

        static XYZ[] TieLoop(Func<double, double, double, XYZ> P, BbHcRect h, double z)
        {
            // Эхний тал = урт тал, цагийн зүүний эсрэг (51 хэлбэрт A / B тогтвортой).
            return h.W > h.H + 1e-6
                ? new[] { P(h.X0, h.Y0, z), P(h.X1, h.Y0, z), P(h.X1, h.Y1, z), P(h.X0, h.Y1, z) }
                : new[] { P(h.X0, h.Y1, z), P(h.X0, h.Y0, z), P(h.X1, h.Y0, z), P(h.X1, h.Y1, z) };
        }

        /// <param name="concrete">Бетоны анги (зөрүүлгийн урт албомын хүснэгтээр) — жишээ нь «B30».</param>
        public static BbBeamRebarGen.Outcome Generate(Document doc, BbHiddenColItem it, BbHiddenColPreset p, string concrete, bool replaceForeign)
        {
            var o = new BbBeamRebarGen.Outcome();
            if (it.Skip != null) { o.Notes.Add(it.Mark + ": " + it.Skip + " — алгаслаа."); return o; }
            var keep = new BbRebarKeep(doc, new List<Element> { it.Column }, DeleteSet(doc, it, replaceForeign));
            keep.Build(o, () =>
            {
                var bld = new BbRebarBuilder(doc, o, Partition(it)) { Group = GroupName(doc, it) };
                RebarBarType ct = bld.BarType(p.CornerD, "main"), mt = bld.BarType(p.MidD, "main");
                // Зөрүүлгийн урт: албомын хүснэгтээр, тухайн савааны ган, бетоны ангиар (хэрэглэгч 2026-11-21: «Альбомоор үлдээ»).
                var q = new BbHiddenColPreset
                {
                    CornerD = p.CornerD, MidD = p.MidD, TieD = p.TieD, PinD = p.PinD, Cover = p.Cover, MaxSpacing = p.MaxSpacing, DenseStep = p.DenseStep, NormalStep = p.NormalStep,
                    PinStep = p.PinStep, FirstTie = p.FirstTie, Stagger = p.Stagger, CrankLen = p.CrankLen, TopCover = p.TopCover, LapCorner = p.LapCorner, LapMid = p.LapMid,
                    LapCornerD = p.LapCornerD, LapMidD = p.LapMidD,
                };
                try
                {
                    if (ct != null) q.LapCorner = BbRebarCode.Lap(p.LapCornerD > 0 ? Math.Min(p.LapCornerD, p.CornerD) : p.CornerD, SteelOf(ct), concrete);
                    if (mt != null) q.LapMid = BbRebarCode.Lap(p.LapMidD > 0 ? Math.Min(p.LapMidD, p.MidD) : p.MidD, SteelOf(mt), concrete);
                }
                catch (Exception ex) { o.Notes.Add("Зөрүүлгийн урт (албом): " + ex.Message + " — анхны утгаар."); }
                BbHiddenColRebar plan = BbHiddenColPlan.Plan(it.Input, q);
                o.Notes.AddRange(plan.Warnings);
                Transform tr = it.Tr;
                Func<double, double, double, XYZ> P = (x, y, z) =>
                {
                    XYZ w = tr.OfPoint(new XYZ(Ft(x), Ft(y), 0));
                    return new XYZ(w.X, w.Y, it.ZBase + Ft(z));
                };
                foreach (BbHcBar b in plan.Bars)
                {
                    RebarBarType bt = b.Corner ? ct : mt;
                    if (bt == null) continue;
                    List<XYZ> pts = b.Path.Select(v => P(v[0], v[1], v[2])).ToList();
                    XYZ norm = tr.BasisY;
                    for (int i = 1; i < pts.Count; i++)
                    {
                        XYZ d = pts[i] - pts[i - 1];
                        var h = new XYZ(d.X, d.Y, 0);
                        if (h.GetLength() > Ft(1)) { norm = h.Normalize().CrossProduct(XYZ.BasisZ).Normalize(); break; }
                    }
                    bld.Create(RebarStyle.Standard, bt, null, null, it.Column, norm, BbRebarBuilder.Poly(pts), (b.Corner ? "булангийн Ø" : "завсрын Ø") + b.D);
                }
                RebarBarType tt = bld.BarType(p.TieD, "stirrup");
                if (tt != null)
                {
                    RebarHookType h135 = bld.HookType(RebarStyle.StirrupTie, 135, "Seismic");
                    foreach (BbHcZone zn in plan.Zones)
                        foreach (BbHcRect h in plan.Hoops)
                        {
                            Rebar r = bld.CreateLoop(tt, h135, it.Column, XYZ.BasisZ, TieLoop(P, h, zn.Z0), p.TieD, "хомут z=" + Math.Round(zn.Z0));
                            bld.Layout(r, zn.Count, zn.Spacing);
                        }
                }
                RebarBarType pt = bld.BarType(p.PinD, "tie");
                if (pt != null && plan.PinZone != null)
                    foreach (BbHcPin pin in plan.Pins)
                    {
                        Rebar r = bld.CreateTie(pt, it.Column, XYZ.BasisZ, BbRebarBuilder.Poly(new[] { P(pin.X0, pin.Y0, plan.PinZone.Z0), P(pin.X1, pin.Y1, plan.PinZone.Z0) }), "C-хомут");
                        bld.Layout(r, plan.PinZone.Count, plan.PinZone.Spacing);
                    }
                o.Notes.Add(it.Mark + " (" + it.Shape + ", H " + it.Input.Height + "): булан " + plan.Bars.Count(b => b.Corner) + "Ø" + p.CornerD + ", завсар " + plan.Bars.Count(b => !b.Corner) + "Ø" + p.MidD +
                    ", хомут " + plan.Hoops.Count + " × " + plan.Zones.Sum(z => z.Count) + ", C хомут " + plan.Pins.Count + " × " + (plan.PinZone?.Count ?? 0) +
                    ", зөрүүлэг " + Math.Round(q.LapMid) + " / " + Math.Round(q.LapCorner) + (it.Input.ContinuesAbove ? "" : ", дээд давхаргүй") + (it.Input.HasBelow ? "" : ", доод элементгүй"));
            });
            BbRebarPosApply.Apply(doc, Partition(it), o.Notes);
            return o;
        }
    }
}
