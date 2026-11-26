using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилтын (Floor) доод / дээд үеийн торон арматур (хэрэглэгч 2026-11-15, MODERN LIFE «-0.75 /X4-X9/»): <see cref="BbSlabRebarPlan"/>-ийн
    /// олонлогуудыг Rebar set болгоно.  Partition «ХУЧИЛТ &lt;тэмдэг&gt; ДООД ҮЕ» / «… ДЭЭД ҮЕ» — компанийн template-ийн «Арматур - Доод үеээс бусад»
    /// (Partition-д «ДООД» / «ДЭЭД» агуулна) шүүлтүүрт таарна.  Дуудагчийн transaction дотор.
    /// </summary>
    internal static class BbSlabRebarGen
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        /// <summary>Нэг позицид орох саваануудын уртын зөрүү (мм) — рам-холбоост торын дугаарлалт.  500 → 1000 (хэрэглэгч 2026-11-26 «позицыг бүүр цөөл»; GATEWAY C 615 → 475 позиц).</summary>
        public const double PosTolMm = 1000;
        const double VaryTol = 130;
        const double VaryShort = 450;   // хувьсах үзүүр төлөвлөснөөс ийм хүртэл богино байж болно (зоолт багасна)
        const double VaryLong = 700;    // … ийм хүртэл урт байж болно — бетон дотроо байвал   // хувьсах урттай олонлогийн сүүлийн савааны үзүүрийн хүлцэл (мм)
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public static string Name(Floor f)
        {
            string m = BbGeom.Mark(f);
            return m.Length > 0 ? m : "#" + f.Id.Value;
        }

        public static string Partition(Floor f, bool top) { return "ХУЧИЛТ " + Name(f) + (top ? " ДЭЭД ҮЕ" : " ДООД ҮЕ"); }

        /// <summary>Зөвхөн харьцуулалтад (gate slabmesh:stairs=1, slabstairfix): шатны загварыг хуучин шигээ тулгуурт тооцно.</summary>
        internal static bool StairsAsSupport;

        /// <summary>Зөвхөн gate (харьцуулалт): ташуу консолийн зурвасыг эргүүлэхгүй (хуучин тор).</summary>
        internal static bool NoSkewZones;

        static bool InPoly(List<double[]> poly, double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i][1] > y) != (poly[j][1] > y) && x < (poly[j][0] - poly[i][0]) * (y - poly[i][1]) / (poly[j][1] - poly[i][1]) + poly[i][0]) inside = !inside;
            return inside;
        }

        /// <summary>
        /// Шатны засвар (gate slabstairfix; хэрэглэгч 2026-11-19: «тэр хэсгийн арматурыг бүх давхар зас»): тавигдсан бол GenerateMesh хучилтыг бүхэлд нь
        /// дахин үүсгэхгүй — шатыг тулгуурт тооцсон ХУУЧИН төлөвлөгөө ба шинэ төлөвлөгөөний зөрүүг л хэрэгжүүлнэ: зөвхөн хуучин төлөвлөгөөнд байсан
        /// олонлогийн арматурыг устгаж, зөвхөн шинэ төлөвлөгөөнд байгааг үүсгэнэ.  Бусад арматур (гараар зассан ч) хөндөгдөхгүй.
        /// </summary>
        internal sealed class StairDelta
        {
            public bool Dry;
            public int Removed, Added, Missing, Already;
            public bool Skipped;
            public readonly List<string> Log = new List<string>();
        }
        internal static StairDelta Delta;

        public static List<ElementId> DeleteSet(Document doc, Floor f, bool replaceForeign)
        {
            // Нээлхийн хүчитгэл («… НҮХ», хуучин «… ХҮЧИТГЭЛ») тусдаа хэрэгслийнх — торыг дахин үүсгэхэд устгахгүй (хэрэглэгч 2026-11-24 «Нүхний хүчитгэл»).
            return BbBeamRebarGen.RebarsOf(doc, f).Where(r => replaceForeign || (BbBeamRebarGen.IsOwn(r) && !BbSlabOpeningFrameGen.IsOpeningPartition(r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString()))).Select(r => r.Id).ToList();
        }

        /// <summary>Хучилтын оролт: хүрээ (sketch), зузаан, cover, тулгуур.  null = тохирохгүй (шалтгаан <paramref name="why"/>).</summary>
        public static BbSlabInput Input(Document doc, Floor f, out XYZ origin, out XYZ ax, out XYZ ay, out string why)
        {
            origin = XYZ.Zero; ax = XYZ.BasisX; ay = XYZ.BasisY; why = null;
            BoundingBoxXYZ bb = f.get_BoundingBox(null);
            Sketch sk = doc.GetElement(f.SketchId) as Sketch;
            if (bb == null || sk == null) { why = "хүрээ (sketch) уншигдсангүй"; return null; }
            double t = f.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)?.AsDouble() ?? 0;
            if (t <= 0) { why = "зузаан тодорхойгүй"; return null; }
            if (bb.Max.Z - bb.Min.Z > t + Ft(5)) { why = "налуу / шаталсан хучилт — автоматаар арматурлахгүй"; return null; }
            // Орон нутгийн X = хамгийн урт ирмэгийн чиг.
            Line longest = null;
            foreach (CurveArray loop in sk.Profile)
                foreach (Curve c in loop)
                    if (c is Line ln && (longest == null || ln.Length > longest.Length)) longest = ln;
            if (longest != null)
            {
                XYZ d = new XYZ(longest.Direction.X, longest.Direction.Y, 0).Normalize();
                // Тэнхлэгтэй бараг зэрэгцээ бол дэлхийн X / Y.
                if (Math.Abs(d.X) > 0.9999) d = XYZ.BasisX; else if (Math.Abs(d.Y) > 0.9999) d = XYZ.BasisY;
                if (d.X < -0.5 || (Math.Abs(d.X) < 0.5 && d.Y < 0)) d = d.Negate();
                if (Math.Abs(d.Y) > Math.Abs(d.X)) d = new XYZ(d.Y, -d.X, 0);   // X-д ойр чиг
                ax = d; ay = XYZ.BasisZ.CrossProduct(d).Normalize();
            }
            origin = new XYZ(0, 0, bb.Min.Z);
            XYZ o = origin, lx = ax, ly = ay;
            var p = new BbSlabInput { Thickness = Math.Round(Mm(t), 1) };
            foreach (CurveArray loop in sk.Profile)
            {
                var pts = new List<double[]>();
                foreach (Curve c in loop)
                {
                    XYZ q = c.GetEndPoint(0) - o;
                    pts.Add(new[] { Mm(q.DotProduct(lx)), Mm(q.DotProduct(ly)) });
                }
                if (pts.Count >= 3) p.Loops.Add(pts);
            }
            double ct = BbBeamRebarGen.HostCover(doc, f, BuiltInParameter.CLEAR_COVER_TOP), cb = BbBeamRebarGen.HostCover(doc, f, BuiltInParameter.CLEAR_COVER_BOTTOM),
                co = BbBeamRebarGen.HostCover(doc, f, BuiltInParameter.CLEAR_COVER_OTHER);
            if (ct > 0) p.CoverTop = ct;
            if (cb > 0) p.CoverBottom = cb;
            if (co > 0) p.CoverSide = Math.Max(co, 20);

            // Тулгуур: хучилтын өндөрт таарах дамнуруу / хана / багана — орон нутгийн тэгш өнцөгт.
            var sup = new List<double[]>();
            var ol = new Outline(new XYZ(bb.Min.X - 3, bb.Min.Y - 3, bb.Min.Z - Ft(100)), new XYZ(bb.Max.X + 3, bb.Max.Y + 3, bb.Max.Z + Ft(50)));
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(new BoundingBoxIntersectsFilter(ol)).WhereElementIsNotElementType())
            {
                long cat = e.Category?.Id.Value ?? 0;
                if (cat != (long)BuiltInCategory.OST_StructuralFraming && cat != (long)BuiltInCategory.OST_Walls && cat != (long)BuiltInCategory.OST_StructuralColumns) continue;
                if (!StairsAsSupport && BbGeom.IsStairModel(e)) continue;   // шатны загвар: тулгуур ч биш, бэхэлгээ ч биш
                BoundingBoxXYZ eb = e.get_BoundingBox(null);
                if (eb == null || eb.Max.Z < bb.Min.Z + Ft(20) || eb.Min.Z > bb.Max.Z - Ft(20)) continue;
                double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
                foreach (double wx in new[] { eb.Min.X, eb.Max.X })
                    foreach (double wy in new[] { eb.Min.Y, eb.Max.Y })
                    {
                        XYZ q = new XYZ(wx, wy, 0) - new XYZ(o.X, o.Y, 0);
                        double u = Mm(q.DotProduct(lx)), v = Mm(q.DotProduct(ly));
                        x0 = Math.Min(x0, u); x1 = Math.Max(x1, u); y0 = Math.Min(y0, v); y1 = Math.Max(y1, v);
                    }
                sup.Add(new[] { x0, x1, y0, y1 });
                // Дээд үеийн тулгуурын саваа зөвхөн ҮНДСЭН дамнуруу / хана дээр (MODERN LIFE C блок): туслах дамнуруу (ТДН-…) тулгуур биш.
                if (cat == (long)BuiltInCategory.OST_Walls || (cat == (long)BuiltInCategory.OST_StructuralFraming && !BbGeom.IsAuxMark(BbGeom.Mark(e)))) p.Supports.Add(new[] { x0, x1, y0, y1 });
            }
            p.EdgeSupport = (x, y, dx, dy) =>
            {
                double qx = x + dx * 30, qy = y + dy * 30, best = 0;
                foreach (double[] s in sup)
                {
                    if (qx < s[0] - 1 || qx > s[1] + 1 || qy < s[2] - 1 || qy > s[3] + 1) continue;
                    double far = dx > 0 ? s[1] - x : dx < 0 ? x - s[0] : dy > 0 ? s[3] - y : y - s[2];
                    best = Math.Max(best, Math.Min(far, 1000));
                }
                return best;
            };
            return p;
        }

        static IEnumerable<Solid> Solids(GeometryElement ge)
        {
            if (ge == null) yield break;
            foreach (GeometryObject go in ge)
            {
                if (go is Solid so && so.Volume > 1e-6) yield return so;
                else if (go is GeometryInstance gi) foreach (Solid x in Solids(gi.GetInstanceGeometry())) yield return x;
            }
        }

        /// <summary>
        /// Хучилтын арматурын позицийн дугаарлалт (хэрэглэгч 2026-11-18: «хучилтуудын арматур дугаарлаад түүврийг зас»; GATEWAY A: «7130 ... 7230» нэг
        /// позиц): диаметр + хэлбэр ижил, урт нь ойролцоо (<paramref name="tolMm"/> дотор) саваанууд НЭГ позиц — түүвэрт уртын хязгаараар гарна.
        /// Олонлог бүр ялимгүй өөр урттай тул урт бүрд тусдаа дугаар өгөхөд нэг давхарт 100+ позиц, 3–6 хуудас түүвэр болж байв.
        /// Partition бүрд 1-ээс; урт нь буурах дарааллаар.  Өөрчлөгдөөгүй утгыг хөндөхгүй.  Нээлттэй Transaction дотор.
        /// </summary>
        public static int NumberByLength(Document doc, Floor f, double tolMm, List<string> notes)
        {
            int set = 0;
            foreach (bool top in new[] { false, true })
            {
                string part = Partition(f, top);
                var items = new List<PosItem>();
                // Ижил тэмдэгтэй хавтангууд (4.10-ын тойрог ба жижиг хавтан) нэг Partition хуваалцдаг — дугаарлалт Partition-ий хэмжээнд нэг.
                string fm = BbGeom.Mark(f);
                var hosts = fm.Length == 0 ? new List<Floor> { f } : new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(x => BbGeom.Mark(x) == fm).ToList();
                foreach (Rebar r in hosts.SelectMany(h => BbBeamRebarGen.RebarsOf(doc, h)))
                {
                    if ((r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") != part) continue;
                    Parameter pp = r.LookupParameter(BbRebarPos.Param);
                    if (pp == null || pp.IsReadOnly) continue;
                    double lo = double.MaxValue, hi = double.MinValue;
                    try
                    {
                        int np = Math.Max(1, r.NumberOfBarPositions);
                        // Бүх саваа: нум / хугарсан ирмэгийн олонлогийн дунд саваа эхний, сүүлийнхээс урт / богино (77.70: «3070 … 12110» нэг позиц болж байв).
                        foreach (int i in Enumerable.Range(0, np))
                        {
                            double len = 0;
                            foreach (Curve c in r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, i)) len += c.Length;
                            if (len <= 0) continue;
                            lo = Math.Min(lo, len); hi = Math.Max(hi, len);
                        }
                    }
                    catch { }
                    if (lo > hi) { lo = hi = r.TotalLength / Math.Max(1, r.Quantity); }
                    double dia = (doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0;
                    items.Add(new PosItem { R = r, P = pp, Lo = Mm(lo), Hi = Mm(hi), Key = Math.Round(Mm(dia)).ToString("0") + "|" + (doc.GetElement(r.GetShapeId())?.Name ?? "") });
                }
                if (items.Count == 0) continue;
                int next = 1;
                // Диаметр буурах, хэлбэрээр, урт буурах дарааллаар; нэг позицийн хамгийн урт ба богино савааны зөрүү tolMm-ээс хэтрэхгүй.
                foreach (var g in items.GroupBy(x => x.Key).OrderByDescending(x => double.Parse(x.Key.Split('|')[0])).ThenBy(x => x.Key, StringComparer.Ordinal))
                {
                    double binHi = double.NaN;
                    foreach (PosItem it in g.OrderByDescending(x => x.Hi).ThenByDescending(x => x.Lo))
                    {
                        if (double.IsNaN(binHi)) binHi = it.Hi;
                        else if (binHi - it.Lo > tolMm) { next++; binHi = it.Hi; }
                        string want = next.ToString();
                        string have = it.P.StorageType == StorageType.String ? (it.P.AsString() ?? "") : it.P.StorageType == StorageType.Integer ? it.P.AsInteger().ToString() : Math.Round(it.P.AsDouble()).ToString("0");
                        if (have == want) continue;
                        try
                        {
                            if (it.P.StorageType == StorageType.String) it.P.Set(want);
                            else if (it.P.StorageType == StorageType.Integer) it.P.Set(next);
                            else it.P.Set((double)next);
                            set++;
                        }
                        catch (Exception ex) { notes?.Add("«" + BbRebarPos.Param + "» бичигдсэнгүй — " + ex.Message); return set; }
                    }
                    next++;
                }
                // Түүврийн «L» бичвэр (параметр төсөлд байвал) шинэ позицоор — нэгтгэх / шатлахын дараа хуучирахгүй.
                try { BbSlabLenText.Write(doc, items.Select(x => x.R), false, null); } catch { }
                notes?.Add(part + ": позиц " + (next - 1) + " (олонлог " + items.Count + ")");
            }
            return set;
        }

        private sealed class PosItem { public Rebar R; public Parameter P; public double Lo, Hi; public string Key; }

        /// <summary>
        /// «Бүлэглэл»: түвшний тоогоор тэмдэглэсэн хавтангуудад нэг давхрын бүх хавтан (уналттайг оролцуулан), хоёр үед ижил
        /// «ЦУТГАМАЛ ХУЧИЛТ /‹хамгийн дээд тэмдэг›/» (GATEWAY A: 3.80 ба 4.40 → «ЦУТГАМАЛ ХУЧИЛТ /4.40/»; хэрэглэгч 2026-11-18).  Бусад = null.
        /// </summary>
        public static string LevelGroup(Document doc, Floor f)
        {
            if (!BbPlates.IsLevelMark(BbGeom.Mark(f))) return null;
            BbSlabLevel sl = BbPlates.SlabLevelMarks(doc, f);
            string[] marks = sl.LevelText.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries);
            return marks.Length == 0 ? null : "ЦУТГАМАЛ ХУЧИЛТ /" + marks[marks.Length - 1] + "/";
        }

        /// <summary>
        /// Системээр салгана: рам-холбоост ("mesh") = GATEWAY A-ийн хэв маягийн тасралтгүй тор (<see cref="GenerateMesh"/>, зөрүүлэг Ø ≤ 16-д 800 мм);
        /// энгийн раман = тулгуурын дээд саваа + алгаслын доод саваа (<see cref="Generate"/>).
        /// </summary>
        public static BbBeamRebarGen.Outcome GenerateAuto(Document doc, Floor f, int bottomD, double bottomStep, int topD, double topStep, bool replaceForeign, string topMode, string bottomMode = "bay")
        {
            if (topMode == "mesh")
                return GenerateMesh(doc, f, bottomD, bottomStep, topD, topStep, replaceForeign, LevelGroup(doc, f), Math.Max(bottomD, topD) <= 16 ? 800 : 0);
            return Generate(doc, f, bottomD, bottomStep, topD, topStep, replaceForeign, topMode, bottomMode);
        }

        /// <summary>
        /// Рам-холбоост системийн тасралтгүй тор, GATEWAY A блокийн хэв маягаар (<see cref="BbSlabMeshPlan"/>): саваа дэлхийн X / Y чигт, ташуу
        /// дамнуруу / ирмэгийг тэнхлэгийн хэрчмээр нь тооцно.  <paramref name="group"/> = «Бүлэглэл» (нэг давхрын бүх хавтан, хоёр үед ижил).
        /// </summary>
        public static BbBeamRebarGen.Outcome GenerateMesh(Document doc, Floor f, int bottomD, double bottomStep, int topD, double topStep, bool replaceForeign, string group, double lapMm, List<string> dump = null)
        {
            var o = new BbBeamRebarGen.Outcome();
            BoundingBoxXYZ bb = f.get_BoundingBox(null);
            Sketch sk = doc.GetElement(f.SketchId) as Sketch;
            double t = f.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)?.AsDouble() ?? 0;
            string why = bb == null || sk == null ? "хүрээ (sketch) уншигдсангүй" : t <= 0 ? "зузаан тодорхойгүй" : null;
            // Дээд нүүр: хавтгай (тэгш эсвэл нэг чигт налуу — пандус, хэрэглэгч 2026-11-18).  Саваа төлөвлөгөөний X / Y чигт, өндөр нь нүүрийг дагана.
            XYZ topN = XYZ.BasisZ, topQ = bb == null ? XYZ.Zero : new XYZ(0, 0, bb.Max.Z);
            if (why == null && bb.Max.Z - bb.Min.Z > t + Ft(5))
            {
                PlanarFace best = null;
                try
                {
                    foreach (Solid so in Solids(f.get_Geometry(new Options())))
                        foreach (Face fc in so.Faces)
                            if (fc is PlanarFace pf && pf.FaceNormal.Z > 0.5 && (best == null || pf.Area > best.Area)) best = pf;
                }
                catch { }
                if (best == null) why = "муруй / шаталсан хучилт — автоматаар арматурлахгүй";
                else if (Math.Abs(best.FaceNormal.X) > 1e-3 && Math.Abs(best.FaceNormal.Y) > 1e-3) why = "хоёр чигт налуу хучилт — автоматаар арматурлахгүй";
                else { topN = best.FaceNormal; topQ = best.Origin; }
            }
            if (why != null) { o.Failed++; o.Notes.Add("Хучилт «" + Name(f) + "»: " + why + "."); return o; }
            XYZ origin = new XYZ(0, 0, bb.Min.Z), ax = XYZ.BasisX, ay = XYZ.BasisY;
            bool sloped = topN.Z < 0.99999;
            double tMm = Math.Round(Mm(t), 1);
            // (x, y) мм, zLocal = хавтангийн ёроолоос дээш (нормалийн дагуу) мм → 3D цэг.
            Func<double, double, double, XYZ> Pt = (xm, ym, zl) =>
            {
                double x = Ft(xm), y = Ft(ym);
                double zTop = topQ.Z - (topN.X * (x - topQ.X) + topN.Y * (y - topQ.Y)) / topN.Z;
                return new XYZ(x, y, zTop - Ft(tMm - zl) / topN.Z);
            };
            // Тархалтын чиг: хөндлөн чигийг хавтангийн хавтгайд буулгана; алхмыг төлөвлөгөөний алхам хэвээр байхаар томруулна.
            // Дээд үеийн савааны хөл хавтанд перпендикуляр (налуу хавтанд босоо биш) — тархалтын чигтэй перпендикуляр байх ёстой.
            XYZ legDir = sloped ? topN : XYZ.BasisZ;
            Func<XYZ, XYZ> InPlane = c => { XYZ v = c - topN * c.DotProduct(topN); return v.Normalize(); };
            var p = new BbSlabInput { Thickness = Math.Round(Mm(t), 1), BottomD = bottomD, BottomStep = bottomStep, TopD = topD, TopStep = topStep };
            foreach (CurveArray loop in sk.Profile)
            {
                var pts = new List<double[]>();
                foreach (Curve c in loop)
                {
                    // Нум ирмэгийг хэрчмүүдээр (≈ 500 мм).
                    if (c is Line) { XYZ q = c.GetEndPoint(0); pts.Add(new[] { Mm(q.X), Mm(q.Y) }); }
                    else
                    {
                        int k = Math.Max(2, (int)Math.Ceiling(Mm(c.Length) / 500));
                        for (int i = 0; i < k; i++) { XYZ q = c.Evaluate((double)i / k, true); pts.Add(new[] { Mm(q.X), Mm(q.Y), 1.0 }); }
                    }
                }
                if (pts.Count >= 3) p.Loops.Add(pts);
            }
            double ct = BbBeamRebarGen.HostCover(doc, f, BuiltInParameter.CLEAR_COVER_TOP), cb = BbBeamRebarGen.HostCover(doc, f, BuiltInParameter.CLEAR_COVER_BOTTOM),
                co = BbBeamRebarGen.HostCover(doc, f, BuiltInParameter.CLEAR_COVER_OTHER);
            if (ct > 0) p.CoverTop = ct;
            if (cb > 0) p.CoverBottom = cb;
            if (co > 0) p.CoverSide = Math.Max(co, 20);
            p.LapD = BbRebarRules.Current.SlabLapD; p.StockMm = BbRebarRules.Current.SlabStockMm;
            p.NoSingleOnBeam = BbRebarRules.Current.SlabNoSingleOnBeam;

            // Тулгуур: хучилтын өндөрт таарах дамнуруу / хана — тэнхлэгийн хэрчим + өргөн.
            var sup = new List<BbSlabSupport>();
            var supEls = new List<Element>();
            var supStair = new List<BbSlabSupport>();
            var ol = new Outline(new XYZ(bb.Min.X - 3, bb.Min.Y - 3, bb.Min.Z - Ft(1100)), new XYZ(bb.Max.X + 3, bb.Max.Y + 3, bb.Max.Z + Ft(350)));
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(new BoundingBoxIntersectsFilter(ol)).WhereElementIsNotElementType())
            {
                long cat = e.Category?.Id.Value ?? 0;
                if (cat != (long)BuiltInCategory.OST_StructuralFraming && cat != (long)BuiltInCategory.OST_Walls && !(e is Floor && e.Id != f.Id)) continue;
                bool stair = !StairsAsSupport && BbGeom.IsStairModel(e);   // шатны загвар: тулгуур ч биш, бэхэлгээ ч биш (тусад нь — засварын харьцуулалтад)
                BoundingBoxXYZ eb = e.get_BoundingBox(null);
                if (eb == null) continue;
                // Бэхэлгээний нэр дэвшигч: өндрийн зөрүүтэй (шаталсан түвшний) захын дамнуруу ч орно.
                if (!stair && eb.Max.Z > bb.Min.Z - Ft(1000) && eb.Min.Z < bb.Max.Z + Ft(300)) supEls.Add(e);
                if (e is Floor || eb.Max.Z < bb.Min.Z + Ft(20) || eb.Min.Z > bb.Max.Z - Ft(20)) continue;
                Curve lc = (e.Location as LocationCurve)?.Curve;
                if (lc == null) continue;
                XYZ a = lc.GetEndPoint(0), b = lc.GetEndPoint(1);
                if (Math.Abs(a.Z - b.Z) > Ft(300)) continue;   // налуу (шат, налуу зам)
                double w = 0;
                if (e is Wall wl) w = Mm(wl.Width);
                else if (e is FamilyInstance fi)
                {
                    Parameter wp = fi.Symbol.LookupParameter("b") ?? fi.Symbol.LookupParameter("Өргөн") ?? fi.Symbol.LookupParameter("Width");
                    if (wp != null && wp.StorageType == StorageType.Double) w = Mm(wp.AsDouble());
                }
                if (w < 50) w = 300;
                bool main = cat == (long)BuiltInCategory.OST_Walls || !BbGeom.IsAuxMark(BbGeom.Mark(e));
                // Биеийн жинхэнэ хажуугийн хязгаар (тэнхлэг шугамаасаа шилжсэн дамнуруу — GATEWAY C ДН-3-6): геометрийн оройнуудыг тэнхлэгт
                // перпендикуляр чигт проекцлоно.  Уншигдахгүй бол тэнхлэгтээ төвлөрсөн гэж үзнэ.
                XYZ ua = new XYZ(b.X - a.X, b.Y - a.Y, 0);
                if (ua.GetLength() < Ft(100)) continue;
                ua = ua.Normalize();
                XYZ un = new XYZ(-ua.Y, ua.X, 0);
                double smin = double.MaxValue, smax = double.MinValue;
                try
                {
                    foreach (Solid so in Solids(e.get_Geometry(new Options())))
                        foreach (Edge ed in so.Edges)
                            foreach (XYZ q in ed.Tessellate())
                            {
                                if (q.Z < bb.Min.Z - Ft(50) || q.Z > bb.Max.Z + Ft(50)) continue;      // хучилтын өндрийн орчмын хэсэг
                                double sv = (q - a).DotProduct(un);
                                smin = Math.Min(smin, sv); smax = Math.Max(smax, sv);
                            }
                }
                catch { }
                XYZ a2 = a, b2 = b;
                if (smax > smin && smax - smin > Ft(50) && smax - smin < Ft(3000))
                {
                    XYZ sh = un * ((smin + smax) / 2);
                    a2 = a + sh; b2 = b + sh; w = Mm(smax - smin);
                }
                (stair ? supStair : sup).Add(new BbSlabSupport { X0 = Mm(a2.X), Y0 = Mm(a2.Y), X1 = Mm(b2.X), Y1 = Mm(b2.Y), W = w, Main = main });
            }
            // Ташуу консолийн зурвасууд: үндсэн хүрээнээс хасаж (нүх мэт), тус бүрийг дамнурууны чигээр эргүүлсэн координатад тусад нь төлөвлөнө.
            var zones = BbRebarRules.Current.SlabSkewZones && !sloped && Delta == null && !NoSkewZones ? BbSlabSkew.Zones(p.Loops[0], sup) : new List<BbSlabSkewZone>();
            var holes0 = p.Loops.Skip(1).ToList();
            foreach (BbSlabSkewZone z in zones) p.Loops.Add(z.World);
            BbSlabRebar plan = BbSlabMeshPlan.Plan(p, sup, lapMm);
            o.Notes.AddRange(plan.Warnings);
            var zonePlans = new List<KeyValuePair<BbSlabSkewZone, BbSlabRebar>>();
            var zoneSups = new Dictionary<BbSlabRebar, List<BbSlabSupport>>();
            foreach (BbSlabSkewZone z in zones)
            {
                var pz = new BbSlabInput
                {
                    Thickness = p.Thickness, BottomD = p.BottomD, BottomStep = p.BottomStep, TopD = p.TopD, TopStep = p.TopStep, CoverTop = p.CoverTop, CoverBottom = p.CoverBottom,
                    CoverSide = p.CoverSide, LapD = p.LapD, StockMm = p.StockMm, NoSingleOnBeam = p.NoSingleOnBeam, OuterAlongX = plan.OuterAlongX,
                };
                pz.Loops.Add(z.Local);
                foreach (List<double[]> h in holes0)
                    if (h.All(q => InPoly(z.World, q[0], q[1]))) pz.Loops.Add(h.Select(q => { double[] t = z.ToLocal(q[0], q[1]); return q.Length > 2 ? new[] { t[0], t[1], q[2] } : t; }).ToList());
                var sz = sup.Select(x => { double[] a = z.ToLocal(x.X0, x.Y0), b = z.ToLocal(x.X1, x.Y1); return new BbSlabSupport { X0 = a[0], Y0 = a[1], X1 = b[0], Y1 = b[1], W = x.W, Main = x.Main }; }).ToList();
                BbSlabRebar pl = BbSlabMeshPlan.Plan(pz, sz, lapMm);
                zoneSups[pl] = sz;
                zonePlans.Add(new KeyValuePair<BbSlabSkewZone, BbSlabRebar>(z, pl));
            }
            // Хамгаалалт: бүстэй төлөвлөгөөний нийт саваа бүсгүй (энгийн) төлөвлөгөөнөөс 15 %-иас илүү гарвал бүсүүд давхцсан / буруу танигдсан гэж үзэж
            // бүсийг хэрэглэхгүй (GATEWAY C 8.60, 2026-11-19: давхцсан хоёр бүс саваа давхардуулсан).
            if (zones.Count > 0)
            {
                foreach (BbSlabSkewZone z in zones) p.Loops.Remove(z.World);
                BbSlabRebar plain = BbSlabMeshPlan.Plan(p, sup, lapMm);
                int nPlain = plain.Sets.Sum(x => x.Count), nZone = plan.Sets.Sum(x => x.Count) + zonePlans.Sum(zp => zp.Value.Sets.Sum(x => x.Count));
                DebugLog.Add("ZONES plain " + nPlain + " main " + plan.Sets.Sum(x => x.Count) + " outer " + string.Join(" ", p.Loops[0].Select(q => "(" + q[0].ToString("0") + "," + q[1].ToString("0") + ")")));
                foreach (var zp in zonePlans) DebugLog.Add("ZONE " + zp.Key.AngleDeg.ToString("0.0") + " bars " + zp.Value.Sets.Sum(x => x.Count) + " area " + (Math.Abs(BbSlabSkew.Area(zp.Key.World)) / 1e6).ToString("0.0") + " " + string.Join(" ", zp.Key.World.Select(q => "(" + q[0].ToString("0") + "," + q[1].ToString("0") + ")")));
                if (nZone > 1.15 * nPlain)
                {
                    o.Notes.Add("Хучилт «" + Name(f) + "»: ташуу консолийн зурвас хэрэглэсэнгүй — савааны тоо " + nPlain + " → " + nZone + " болж өссөн (бүс давхцсан байж болно).");
                    zones.Clear(); zonePlans.Clear(); zoneSups.Clear(); plan = plain;
                }
                else foreach (BbSlabSkewZone z in zones) p.Loops.Add(z.World);
            }
            if (dump != null)
            {
                var ovl = new List<string>();
                int nb = BbSlabMeshPlan.Overlaps(plan, lapMm, ovl) + zonePlans.Sum(zp => BbSlabMeshPlan.Overlaps(zp.Value, lapMm, ovl));
                DebugLog.Add("OVERLAPS " + nb + " " + string.Join("; ", ovl));
            }
            if (zones.Count > 0) o.Notes.Add("Хучилт «" + Name(f) + "»: " + zones.Count + " ташуу консолийн зурваст торыг дамнурууны чигээр эргүүлж тавив (" + string.Join(", ", zones.Select(z => z.AngleDeg.ToString("0.0") + "°")) + ").");
            List<ElementId> deltaDelete = null;
            if (Delta != null && dump == null)
            {
                StairDelta dl = Delta;
                Func<BbSlabBarSet, string> K = x => (x.Top ? "T" : "B") + (x.AlongX ? "X" : "Y") + " a " + x.A0.ToString("0") + ".." + x.A1.ToString("0") + " c " + x.Across0.ToString("0") + " n " + x.Count + " z " + x.Z.ToString("0") + " leg " + x.Leg0.ToString("0") + "/" + x.Leg1.ToString("0") + (x.Varying ? " vary " + (x.E0 != null ? "arc" : x.D0.ToString("0.#")) + " / " + (x.E1 != null ? "arc" : x.D1.ToString("0.#")) : "");
                BbSlabRebar plan0 = supStair.Count == 0 ? plan : BbSlabMeshPlan.Plan(p, sup.Concat(supStair).ToList(), lapMm);
                var k0 = new HashSet<string>(plan0.Sets.Select(K)); var k1 = new HashSet<string>(plan.Sets.Select(K));
                var removed = plan0.Sets.Where(x => !k1.Contains(K(x))).ToList();
                var added = plan.Sets.Where(x => !k0.Contains(K(x))).ToList();
                // Одоо байгаа арматурын гарын үсэг (эхний савааны тэнхлэг): чиг, эхлэл / төгсгөл, хөндлөн байрлал, өндөр, тоо.
                var have = new List<Tuple<Rebar, bool, double[]>>();
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, f))
                {
                    IList<Curve> c0;
                    try { c0 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                    if (c0.Count == 0) continue;
                    double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
                    foreach (Curve c in c0) foreach (XYZ q in new[] { c.GetEndPoint(0), c.GetEndPoint(1) })
                    { minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X); minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y); }
                    bool rx = maxX - minX > maxY - minY;
                    Curve longest = c0.OrderByDescending(c => c.Length).First();
                    XYZ mid = (longest.GetEndPoint(0) + longest.GetEndPoint(1)) / 2;
                    double zTopMid = topQ.Z - (topN.X * (mid.X - topQ.X) + topN.Y * (mid.Y - topQ.Y)) / topN.Z;
                    have.Add(Tuple.Create(r, rx, new[] { Mm(rx ? minX : minY), Mm(rx ? maxX : maxY), Mm(rx ? minY : minX), tMm - Mm(zTopMid - mid.Z) * topN.Z, (double)r.Quantity }));
                }
                Func<BbSlabBarSet, Rebar> Find = x => have.FirstOrDefault(h => h.Item2 == x.AlongX && Math.Abs(x.Across0 - h.Item3[2]) < 8 && Math.Abs(x.A0 - h.Item3[0]) < 12 && Math.Abs(x.A1 - h.Item3[1]) < 12 && Math.Abs(x.Z - h.Item3[3]) < 8 && (int)h.Item3[4] == x.Count)?.Item1;
                // Өөрчлөгдөөгүй олонлогийн арматур: хэзээ ч устгахгүй.
                var stay = new HashSet<long>(plan.Sets.Where(x => k0.Contains(K(x))).Select(Find).Where(r => r != null).Select(r => r.Id.Value));
                // Хувьсах урттай олонлог загварт өөрөөр биелсэн байж болно (үзүүр нь нүүрэнд бэхлэгдэж шилжсэн, эсвэл шаталсан жижиг олонлогуудаар
                // солигдсон): тэр олонлогийн ул мөр (үе, чиг, хөндлөн зурвас, уртын дугтуй) дотор бүхэлдээ багтах арматурууд = түүний биелэл.
                Func<BbSlabBarSet, List<Rebar>> FindAll = x =>
                {
                    Rebar one = Find(x);
                    if (one != null) return new List<Rebar> { one };
                    var res = new List<Rebar>();
                    if (!x.Varying) return res;
                    double e0 = double.MaxValue, e1 = double.MinValue;
                    for (int k = 0; k < x.Count; k++) { e0 = Math.Min(e0, x.Start(k)); e1 = Math.Max(e1, x.End(k)); }
                    double cHi = x.Across0 + (x.Count - 1) * x.Step;
                    foreach (var h in have)
                    {
                        if (h.Item2 != x.AlongX || Math.Abs(x.Z - h.Item3[3]) > 8 || stay.Contains(h.Item1.Id.Value)) continue;
                        double hc1 = h.Item3[2] + (h.Item3[4] - 1) * x.Step;
                        if (h.Item3[2] < x.Across0 - 8 || hc1 > cHi + 8) continue;
                        if (h.Item3[0] < e0 - 500 || h.Item3[1] > e1 + 500) continue;
                        res.Add(h.Item1);
                    }
                    int q = res.Sum(r => r.Quantity);
                    if (q < x.Count - 2 || q > x.Count) res.Clear();
                    return res;
                };
                deltaDelete = new List<ElementId>();
                foreach (BbSlabBarSet x in removed)
                {
                    List<Rebar> rs = FindAll(x).Where(r => !deltaDelete.Contains(r.Id)).ToList();
                    if (rs.Count == 0) { dl.Missing++; dl.Log.Add("   ? хуучин олонлог загварт олдсонгүй: " + K(x)); }
                    else { deltaDelete.AddRange(rs.Select(r => r.Id)); dl.Removed++; dl.Log.Add("   - " + string.Join(",", rs.Select(r => r.Id.Value + "×" + r.Quantity)) + " " + K(x)); }
                }
                var make = new List<BbSlabBarSet>();
                foreach (BbSlabBarSet x in added)
                {
                    Rebar r = Find(x);
                    if (r != null) { dl.Already++; dl.Log.Add("   = аль хэдийн байгаа " + r.Id.Value + " " + K(x)); }
                    else { make.Add(x); dl.Log.Add("   + " + K(x)); }
                }
                dl.Added = make.Count;
                // Хуучин олонлог олдоогүй мөртөө шинийг нэмбэл давхардана (гараар зассан байж болно) — тэр хучилтыг алгасаж мэдээлнэ.
                if (dl.Missing > 0 && make.Count > 0) { dl.Skipped = true; dl.Log.Add("   АЛГАСАВ: хуучин олонлог " + dl.Missing + " олдоогүй, шинэ " + make.Count + " нэмэх ёстой — гараар шалгана."); return o; }
                if (dl.Dry || (make.Count == 0 && deltaDelete.Count == 0)) return o;
                plan.Sets.Clear(); plan.Sets.AddRange(make);
            }
            if (dump != null)
            {
                dump.Add("   top n (" + topN.X.ToString("0.0000") + "," + topN.Y.ToString("0.0000") + "," + topN.Z.ToString("0.0000") + ") q (" + Mm(topQ.X).ToString("0") + "," + Mm(topQ.Y).ToString("0") + "," + Mm(topQ.Z).ToString("0") + ") bbox z " + Mm(bb.Min.Z).ToString("0") + ".." + Mm(bb.Max.Z).ToString("0") + " P(first) " + Mm(Pt(p.Loops[0][0][0], p.Loops[0][0][1], tMm).Z).ToString("0"));
                dump.Add("slab «" + Name(f) + "» t " + p.Thickness + " loops " + p.Loops.Count + " supports " + sup.Count + " (main " + sup.Count(x => x.Main) + ") sets " + plan.Sets.Count + " bars " + plan.Sets.Sum(x => x.Count));
                foreach (BbSlabSupport s in sup) dump.Add("   SUP " + (s.Main ? "main" : "aux") + " (" + s.X0.ToString("0") + "," + s.Y0.ToString("0") + ")-(" + s.X1.ToString("0") + "," + s.Y1.ToString("0") + ") w " + s.W.ToString("0"));
                foreach (var g in plan.Sets.GroupBy(x => (x.Top ? "top" : "bot") + (x.AlongX ? " X" : " Y")))
                    dump.Add("   " + g.Key + ": sets " + g.Count() + " bars " + g.Sum(x => x.Count) + " L " + g.Min(x => x.A1 - x.A0).ToString("0") + ".." + g.Max(x => x.A1 - x.A0).ToString("0") + " count " + g.Min(x => x.Count) + ".." + g.Max(x => x.Count));
                foreach (var zp in zonePlans)
                {
                    dump.Add("   ZONE ang " + zp.Key.AngleDeg.ToString("0.00") + " sets " + zp.Value.Sets.Count + " bars " + zp.Value.Sets.Sum(x => x.Count) + " poly " + string.Join(" ", zp.Key.World.Select(q => "(" + q[0].ToString("0") + "," + q[1].ToString("0") + ")")));
                    foreach (BbSlabBarSet x in zp.Value.Sets) dump.Add("   ZSET " + (x.Top ? "T" : "B") + (x.AlongX ? "X" : "Y") + " a " + x.A0.ToString("0") + ".." + x.A1.ToString("0") + " c " + x.Across0.ToString("0") + " n " + x.Count + " z " + x.Z.ToString("0") + " leg " + x.Leg0.ToString("0") + "/" + x.Leg1.ToString("0"));
                }
                foreach (BbSlabBarSet x in plan.Sets) dump.Add("   SET " + (x.Top ? "T" : "B") + (x.AlongX ? "X" : "Y") + " a " + x.A0.ToString("0") + ".." + x.A1.ToString("0") + " c " + x.Across0.ToString("0") + " n " + x.Count + " z " + x.Z.ToString("0") + " leg " + x.Leg0.ToString("0") + (x.Varying ? " vary " + (x.E0 != null ? "arc" : x.D0.ToString("0.#")) + " / " + (x.E1 != null ? "arc" : x.D1.ToString("0.#")) : ""));
                return o;
            }
            var varying = new List<KeyValuePair<Rebar, BbSlabBarSet>>();
            List<Solid> conc = null;   // хучилт + тулгууруудын биет (хувьсах олонлогийн үзүүр бетон дотор эсэхийг шалгахад)
            var failedVary = new List<KeyValuePair<Rebar, BbSlabBarSet>>();
            // Үүсгэх ажлууд: үндсэн төлөвлөгөө (дэлхийн X / Y) + ташуу бүс бүр (өөрийн эргүүлсэн тэнхлэгээр).
            var jobs = new List<Tuple<BbSlabRebar, XYZ, XYZ, Func<double, double, double, XYZ>>> { Tuple.Create(plan, ax, ay, Pt) };
            foreach (var zp in zonePlans)
            {
                BbSlabSkewZone z = zp.Key;
                Func<double, double, double, XYZ> zPt = (lx, ly, zl) => { double[] w = z.ToWorld(lx, ly); return Pt(w[0], w[1], zl); };
                jobs.Add(Tuple.Create(zp.Value, new XYZ(z.ExX, z.ExY, 0), new XYZ(z.EyX, z.EyY, 0), zPt));
            }
            var jobOf = new Dictionary<BbSlabBarSet, Tuple<BbSlabRebar, XYZ, XYZ, Func<double, double, double, XYZ>>>();
            foreach (var job in jobs) foreach (BbSlabBarSet x in job.Item1.Sets) jobOf[x] = job;
            // Бүлэгт байгаа арматурыг устгаж / өөрчилж болохгүй — эхлээд задална (id хэвээр), төгсгөлд дахин бүлэглэнэ.
            int ungrouped = BbSlabGroups.Ungroup(doc, new Element[] { f });
            if (ungrouped > 0) doc.Regenerate();
            var keep = new BbRebarKeep(doc, new List<Element> { f }, deltaDelete ?? DeleteSet(doc, f, replaceForeign));
            keep.Build(o, () =>
            {
                foreach (bool top in new[] { false, true })
                {
                    var bld = new BbRebarBuilder(doc, o, Partition(f, top)) { Group = string.IsNullOrEmpty(group) ? "ХУЧИЛТ " + Name(f) : group };
                    foreach (var job in jobs)
                    foreach (BbSlabBarSet s in job.Item1.Sets.Where(x => x.Top == top))
                    {
                        RebarBarType bt = bld.BarType(s.D, "main");
                        if (bt == null) continue;
                        Func<double, double, double, XYZ> PtJ = job.Item4;
                        XYZ along = s.AlongX ? job.Item2 : job.Item3, across = s.AlongX ? job.Item3 : job.Item2;
                        XYZ norm = sloped ? InPlane(across) : across;
                        // Налуугийн дагуу тархах олонлог: алхам хавтангийн хавтгайд яг s.Step (шошгонд «200»; төлөвлөгөөнд ялимгүй нягт).
                        double step3 = s.Step;
                        bool crossSlope = sloped && norm.DotProduct(across) < 0.9999;
                        Func<double, double, XYZ> P = (a, z) => s.AlongX ? PtJ(a, s.Across0, z) : PtJ(s.Across0, a, z);
                        var pts = new List<XYZ>();
                        // Ташуу ирмэг рүү харсан (урт нь хувьсах) үзүүр хөлгүй: хөлний бариулыг Revit ташуу нүүрэнд бэхэлдэггүй.
                        // Налуу хавтангийн хөндлөн чигийн дээд саваа хөлгүй: хавтанд перпендикуляр хөлтэй саваанд төлөвлөгөөн дээр MRA хэмжээс тавигддаггүй.
                        bool leg0 = !crossSlope && s.Leg0 > 0 && !s.Vary0, leg1 = !crossSlope && s.Leg1 > 0 && !s.Vary1;
                        if (leg0) pts.Add(P(s.A0, s.Z) - legDir * Ft(s.Leg0));
                        pts.Add(P(s.A0, s.Z));
                        pts.Add(P(s.A1, s.Z));
                        if (leg1) pts.Add(P(s.A1, s.Z) - legDir * Ft(s.Leg1));
                        string what = (top ? "дээд" : "доод") + " үе Ø" + s.D + (s.AlongX ? " X" : " Y");
                        Rebar r = pts.Count > 2 ? bld.CreatePath(bt, f, norm, pts, s.D, what) : bld.Create(RebarStyle.Standard, bt, null, null, f, norm, BbRebarBuilder.Poly(pts), what);
                        bld.Layout(r, s.Count, step3);
                    }
                }
            });
            // Эцсийн (хадгалагдсан / шинэ) арматурыг төлөвлөсөн хувьсах олонлогтой эхний саваагаар нь тааруулна — BbRebarKeep.Build барилтыг хоёр
            // дамжлагаар хийдэг тул тохиргоог барилтын дотор хийвэл завсрын дамжлагын арматурт очно.
            doc.Regenerate();
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, f))
            {
                if (!BbBeamRebarGen.IsOwn(r)) continue;
                IList<Curve> c0;
                try { c0 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                if (c0.Count == 0) continue;
                Curve longest = c0.OrderByDescending(c => c.Length).First();
                XYZ mid = (longest.GetEndPoint(0) + longest.GetEndPoint(1)) / 2;
                double zTopMid = topQ.Z - (topN.X * (mid.X - topQ.X) + topN.Y * (mid.Y - topQ.Y)) / topN.Z;
                double zz = tMm - Mm(zTopMid - mid.Z) * topN.Z;
                // Ажил бүрийн (үндсэн / ташуу бүс) өөрийн тэнхлэгээр: савааны хүрээ = тэнхлэг дээрх проекц.
                foreach (var job in jobs)
                {
                    double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
                    foreach (Curve c in c0) foreach (XYZ q in new[] { c.GetEndPoint(0), c.GetEndPoint(1) })
                    { double qx = q.DotProduct(job.Item2), qy = q.DotProduct(job.Item3); minX = Math.Min(minX, qx); maxX = Math.Max(maxX, qx); minY = Math.Min(minY, qy); maxY = Math.Max(maxY, qy); }
                    bool rx = maxX - minX > maxY - minY;
                    double lo = Mm(rx ? minX : minY), hi = Mm(rx ? maxX : maxY), ac = Mm(rx ? minY : minX);
                    BbSlabBarSet hit = job.Item1.Sets.FirstOrDefault(x => x.Varying && x.Count > 1 && x.AlongX == rx && Math.Abs(x.Across0 - ac) < 8 && Math.Abs(x.A0 - lo) < 12 && Math.Abs(x.A1 - hi) < 12 && Math.Abs(x.Z - zz) < 8);
                    if (hit != null) { varying.Add(new KeyValuePair<Rebar, BbSlabBarSet>(r, hit)); break; }
                }
            }
            // Ташуу ирмэгийн олонлог: урт нь хувьсах (үзүүр ирмэгийн нүүрний хамгаалалтад бэхлэгдэнэ).  Үр дүнг сүүлийн саваагаар шалгана.
            if (varying.Count > 0)
            {
                doc.Regenerate();
                int bad = 0;
                foreach (var kv in varying)
                {
                    Rebar r = kv.Key; BbSlabBarSet s = kv.Value;
                    try
                    {
                        // Эхлээд «хувьсах» горим, дараа нь бэхэлгээ (эсрэг дарааллаар Revit бэхэлгээг автоматаар дахин сонгодог).
                        if (!SetVarying(r)) { bad++; continue; }
                        doc.Regenerate();
                        DebugLog.Add("SET " + (s.Top ? "T" : "B") + (s.AlongX ? "X" : "Y") + " c " + s.Across0.ToString("0") + " n " + s.Count + " d " + (s.E0 != null ? "arc" : s.D0.ToString("0")) + "/" + (s.E1 != null ? "arc" : s.D1.ToString("0")));
                        int km = Math.Max(1, (s.Count - 1) / 2);
                        // Тогтмол (зөрүүлгийн) үзүүрийг ч саваатай перпендикуляр нүүрэнд бэхэлнэ: «хувьсах» горимд Revit тэр үзүүрийг өөрөө ташуу нүүрэнд
                        // бэхэлж, тогтмол байх ёстой үзүүр саваа бүрд шилждэг байв (GATEWAY C −0.70: 3 олонлог → 28 шаталсан жижиг олонлог).  Хөлтэй
                        // (дээд үеийн) тогтмол үзүүр хөлөөрөө бэхлэгддэг тул хамаарахгүй.
                        ConstrainToSideFaces(doc, r, f, s.Vary0 || s.Leg0 <= 0, s.Vary1 || s.Leg1 <= 0, supEls, s.D0, s.D1, s.Step, s.AlongX ? jobOf[s].Item3 : jobOf[s].Item2, s.E0 != null, s.E1 != null, km, s.Start(km), s.End(km));
                    }
                    catch { bad++; continue; }
                }
                doc.Regenerate();
                foreach (var kv in varying)
                {
                    Rebar r = kv.Key; BbSlabBarSet s = kv.Value;
                    if (!r.IsValidObject) continue;
                    try
                    {
                        int last = r.NumberOfBarPositions - 1;
                        XYZ along = s.AlongX ? jobOf[s].Item2 : jobOf[s].Item3;
                        bool fail = false, none = false;
                        // Сүүлийн ба дундын саваагаар шалгана (нум ирмэг дээр дундын саваа шулуун хуулиас хамгийн их зөрнө).  Үзүүр бетоноос гарсан
                        // (төлөвлөснөөс урт) бол нэг удаа бэхэлгээний зайг дотогш татаж дахин шалгана — шаталсан жижиг олонлогоор солихын оронд.
                        for (int pass = 0; pass < 2; pass++)
                        {
                            fail = false;
                            double max0 = 0, max1 = 0, shortTol = pass == 0 ? VaryShort : VaryShort + 400;
                            bool tooShort = false;
                            foreach (int k in new[] { last, last / 2, 0 }.Distinct())
                            {
                                var cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k);
                                if (cs.Count == 0) { none = true; break; }
                                double lo = double.MaxValue, hi = double.MinValue;
                                XYZ pLo = null, pHi = null;
                                foreach (Curve c in cs) foreach (XYZ q in new[] { c.GetEndPoint(0), c.GetEndPoint(1) })
                                {
                                    double a = Mm(q.DotProduct(along));
                                    if (a < lo) { lo = a; pLo = q; }
                                    if (a > hi) { hi = a; pHi = q; }
                                }
                                // Revit үзүүрийг бэхэлсэн нүүрнээс тогтмол зайд тооцдог: төлөвлөснөөс ялимгүй богино (зоолт багассан) эсвэл урт боловч
                                // бетон дотроо байвал зөв гэж үзнэ — өмнө нь ±130 мм-ээс зөрсөн бүрийг шаталсан жижиг олонлогоор сольж байв.
                                double long0 = s.Start(k) - lo, long1 = hi - s.End(k);
                                Func<double, XYZ, XYZ, bool> endOk = (lg, tip, outDir) =>
                                {
                                    if (lg >= -shortTol && lg <= VaryTol) return true;
                                    if (lg < -shortTol) { tooShort = true; return false; }
                                    if (lg > VaryLong) return false;
                                    if (conc == null)
                                    {
                                        conc = new List<Solid>();
                                        foreach (Element ce in new Element[] { f }.Concat(supEls)) { try { conc.AddRange(Solids(ce.get_Geometry(new Options())).Where(x => x.Volume > 1e-6)); } catch { } }
                                    }
                                    Line probe = Line.CreateBound(tip - outDir * Ft(45), tip - outDir * Ft(5));
                                    double got = 0;
                                    foreach (Solid so in conc)
                                    {
                                        try { SolidCurveIntersection ri = so.IntersectWithCurve(probe, new SolidCurveIntersectionOptions()); for (int si = 0; si < ri.SegmentCount; si++) got += ri.GetCurveSegment(si).Length; } catch { }
                                        if (got >= probe.Length * 0.8) return true;
                                    }
                                    return false;
                                };
                                bool ok0 = endOk(long0, pLo, along.Negate()), ok1 = endOk(long1, pHi, along);
                                if (!ok0) max0 = Math.Max(max0, long0);
                                if (!ok1) max1 = Math.Max(max1, long1);
                                if (!ok0 || !ok1) { fail = true; DebugLog.Add("  FAIL" + pass + " " + (s.Top ? "T" : "B") + (s.AlongX ? "X" : "Y") + " c " + s.Across0.ToString("0") + " n " + s.Count + " k " + k + " lo " + lo.ToString("0") + " want " + s.Start(k).ToString("0") + " hi " + hi.ToString("0") + " want " + s.End(k).ToString("0")); }
                            }
                            if (none || !fail || pass == 1 || tooShort || Math.Max(max0, max1) > VaryLong) break;
                            bool moved = false;
                            if (max0 > 0 && s.Vary0) { double d = GetHandleDistance(r, RebarHandleType.StartOfBar); if (!double.IsNaN(d) && SetHandleDistance(r, RebarHandleType.StartOfBar, d - Ft(max0 + 20))) moved = true; }
                            if (max1 > 0 && s.Vary1) { double d = GetHandleDistance(r, RebarHandleType.EndOfBar); if (!double.IsNaN(d) && SetHandleDistance(r, RebarHandleType.EndOfBar, d - Ft(max1 + 20))) moved = true; }
                            if (!moved) break;
                            doc.Regenerate();
                        }
                        if (none) { bad++; continue; }
                        if (fail) failedVary.Add(kv);
                    }
                    catch { bad++; }
                }
                // Хүрээг дагаагүй олонлогийг шаталсан, тогтмол урттай жижиг олонлогуудаар солино (урт = бүлгийн хамгийн богино саваа — бетоноос гарахгүй).
                foreach (var kv in failedVary)
                {
                    Rebar r = kv.Key; BbSlabBarSet s = kv.Value;
                    try
                    {
                        doc.Delete(r.Id);
                        var bld = new BbRebarBuilder(doc, o, Partition(f, s.Top)) { Group = string.IsNullOrEmpty(group) ? "ХУЧИЛТ " + Name(f) : group };
                        RebarBarType bt = bld.BarType(s.D, "main");
                        if (bt == null) continue;
                        var jb = jobOf[s];
                        Func<double, double, double, XYZ> PtJ = jb.Item4;
                        IList<BbSlabSupport> supJ = zoneSups.TryGetValue(jb.Item1, out List<BbSlabSupport> zs) ? zs : (IList<BbSlabSupport>)sup;
                        XYZ along = s.AlongX ? jb.Item2 : jb.Item3, across = s.AlongX ? jb.Item3 : jb.Item2;
                        double tol = s.E0 != null || s.E1 != null ? BbSlabMeshPlan.ArcTol : BbSlabMeshPlan.GroupTol;
                        for (int k0 = 0, cnt = 1; k0 < s.Count; k0 += cnt)
                        {
                            // Үзүүрүүд нь tol дотор байх дараалсан саваанууд нэг олонлог; урт = хамгийн дотор талынх.
                            double a0 = s.Start(k0), a1 = s.End(k0), o0 = a0, o1 = a1;
                            cnt = 1;
                            while (k0 + cnt < s.Count)
                            {
                                double n0 = s.Start(k0 + cnt), n1 = s.End(k0 + cnt);
                                if (Math.Max(a0, n0) - Math.Min(o0, n0) > tol || Math.Max(o1, n1) - Math.Min(a1, n1) > tol) break;
                                a0 = Math.Max(a0, n0); o0 = Math.Min(o0, n0); a1 = Math.Min(a1, n1); o1 = Math.Max(o1, n1);
                                cnt++;
                            }
                            if (a1 - a0 < 300) continue;
                            double c0 = s.Across0 + k0 * s.Step;
                            // Алтан дүрэм: шаталсан орлуулалтаас гарсан ганц саваа ч тэнхлэгийн дамнуруун дээр хэвтэх бол тавихгүй.
                            if (cnt == 1 && p.NoSingleOnBeam && BbSlabMeshPlan.SingleOnBeam(supJ, s.AlongX, a0, a1, c0)) continue;
                            XYZ norm = sloped ? InPlane(across) : across;
                            Func<double, double, XYZ> P = (a, z) => s.AlongX ? PtJ(a, c0, z) : PtJ(c0, a, z);
                            var pts = new List<XYZ>();
                            if (s.Leg0 > 0 && !s.Vary0) pts.Add(P(a0, s.Z) - legDir * Ft(s.Leg0));
                            pts.Add(P(a0, s.Z)); pts.Add(P(a1, s.Z));
                            if (s.Leg1 > 0 && !s.Vary1) pts.Add(P(a1, s.Z) - legDir * Ft(s.Leg1));
                            string what = (s.Top ? "дээд" : "доод") + " үе Ø" + s.D + (s.AlongX ? " X" : " Y") + " (шаталсан)";
                            Rebar nr = pts.Count > 2 ? bld.CreatePath(bt, f, norm, pts, s.D, what) : bld.Create(RebarStyle.Standard, bt, null, null, f, norm, BbRebarBuilder.Poly(pts), what);
                            bld.Layout(nr, cnt, s.Step);
                        }
                    }
                    catch { bad++; }
                }
                if (failedVary.Count > 0) o.Notes.Add("Хучилт «" + Name(f) + "»: " + failedVary.Count + " / " + varying.Count + " ташуу ирмэгийн олонлог Revit-ийн хувьсах уртаар хүрээг дагаагүй тул шаталсан жижиг олонлогоор сольсон.");
                if (bad > 0) o.Notes.Add("Хучилт «" + Name(f) + "»: " + bad + " хувьсах урттай олонлогийг шалгах шаардлагатай.");
            }
            doc.Regenerate();
            // Дээд үеийн тулгуурт шулуун зоогдсон үзүүрт 90° хөл (өмнө нь зөвхөн gate slabhook-оор дараа нь тавьдаг байв).  Шинэ арматур бүлэггүй тул шууд.
            if (BbRebarRules.Current.SlabTopEndHooks && !sloped)
            {
                var hl = new System.Text.StringBuilder();
                try
                {
                    string hr = BbSlabEndHooks.Run(doc, BbBeamRebarGen.RebarsOf(doc, f).OfType<Rebar>().Where(x => x.GroupId == ElementId.InvalidElementId), hl);
                    DebugLog.Add("hooks «" + Name(f) + "»: " + hr);
                }
                catch (Exception ex) { o.Notes.Add("Хучилт «" + Name(f) + "»: дээд үеийн үзүүрийн хөл — " + ex.Message.Split((char)10)[0]); }
            }
            NumberByLength(doc, f, PosTolMm, null);
            // Алтан дүрэм rebarRule.PlateGroupOnButton: үүсгэхэд бүлэглэхгүй — хэрэглэгч засаад «Арматур бүлэглэх» товчоор.
            if (ungrouped > 0) o.Notes.Add("Хучилт «" + Name(f) + "»: дахин үүсгэхийн тулд " + ungrouped + " арматурын бүлгийг задлав — засаж дуусаад «Арматур групп» товчийг дахин дарна.");
            return o;
        }

        /// <summary>
        /// Савааны үзүүрийн бариулыг (StartOfBar / EndOfBar) тэр үзүүрт хамгийн ойр, саваатай перпендикуляр БИШ хажуугийн нүүрэнд (ташуу ирмэг)
        /// бэхэлнэ — Revit автоматаар өөр (тэнхлэгтэй зэрэгцээ, хол) нүүр сонгосон үед урт нь хувьсахгүй үлддэг (GATEWAY C 4.40, 2026-11-18).
        /// Хөлтэй үзүүрийн (Edge бариул) бэхэлгээнд ташуу нүүр санал болгогддоггүй тул тэр үзүүрт хамаарахгүй.
        /// </summary>
        internal static readonly List<string> DebugLog = new List<string>();

        internal static int ConstrainToSideFaces(Document doc, Rebar r, Floor f, bool start = true, bool end = true, IList<Element> others = null, double d0 = double.NaN, double d1 = double.NaN, double step = 200, XYZ across = null, bool arc0 = false, bool arc1 = false, int kCheck = 0, double want0 = double.NaN, double want1 = double.NaN)
        {
            if (DebugLog.Count > 20000) DebugLog.Clear();
            int done = 0;
            RebarConstraintsManager cm = r.GetRebarConstraintsManager();
            var cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
            if (cs.Count == 0) return 0;
            XYZ p0 = cs[0].GetEndPoint(0), p1 = cs[cs.Count - 1].GetEndPoint(1);
            XYZ dir = (p1 - p0).Normalize();
            foreach (RebarConstrainedHandle h in cm.GetAllConstrainedHandles())
            {
                RebarHandleType ht = h.GetHandleType();
                if (!((ht == RebarHandleType.StartOfBar && start) || (ht == RebarHandleType.EndOfBar && end))) continue;
                XYZ tip = ht == RebarHandleType.StartOfBar ? p0 : p1;
                RebarConstraint best = null;
                bool isArc = ht == RebarHandleType.StartOfBar ? arc0 : arc1;
                double dThis = ht == RebarHandleType.StartOfBar ? d0 : d1;
                // Тогтмол үзүүр (шилжилтгүй, нум биш): саваатай перпендикуляр нүүр хол байж болно (хучилтын эсрэг талын зах).
                bool fixedEnd = !isArc && !double.IsNaN(dThis) && Math.Abs(dThis) < 0.5 && across != null;
                double bestD = fixedEnd ? Ft(300000) : Ft(1500), bestSigned = 0;
                bool bestCover = false;
                // Хучилт дамнуруутай нэгдсэн (join) үед хучилтын биет дамнурууны дотор нүүрээр тасардаг — жинхэнэ гадна ирмэг дамнуруу / ханын нүүр.
                var hosts = new List<ElementId> { f.Id };
                if (others != null)
                    foreach (Element oe in others)
                    {
                        BoundingBoxXYZ ob = oe.get_BoundingBox(null);
                        if (ob != null && tip.X > ob.Min.X - 1 && tip.X < ob.Max.X + 1 && tip.Y > ob.Min.Y - 1 && tip.Y < ob.Max.Y + 1) hosts.Add(oe.Id);
                    }
                var cands = new List<RebarConstraint>();
                foreach (ElementId hid in hosts) { try { cands.AddRange(cm.GetConstraintCandidatesForHandle(h, hid)); } catch { } }
                foreach (RebarConstraint c in cands)
                {
                    try
                    {
                        Reference rf = c.GetTargetHostFaceReference(0);
                        GeometryObject go = doc.GetElement(rf).GetGeometryObjectFromReference(rf);
                        if (ht == RebarHandleType.StartOfBar ? arc0 : arc1)
                        {
                            // Нум ирмэг: босоо тэнхлэгтэй цилиндр нүүр, үзүүрт хамгийн ойр нь.
                            CylindricalFace cf = go as CylindricalFace;
                            if (cf == null || Math.Abs(cf.Axis.Z) < 0.98) continue;
                            XYZ dv = tip - cf.Origin;
                            double sg = Math.Sqrt(dv.X * dv.X + dv.Y * dv.Y) - cf.get_Radius(0).GetLength(), dc = Math.Abs(sg);
                            bool cv = false; try { cv = c.IsToCover(); } catch { }
                            // Нүүрэнд (хамгаалалтын давхаргад биш) бэхэлнэ — зайг нь доор тодорхой өгнө.
                            if (cv) continue;
                            if (dc < bestD - Ft(2)) { best = c; bestD = dc; bestCover = cv; bestSigned = sg; }
                            continue;
                        }
                        PlanarFace pf = go as PlanarFace;
                        if (pf == null || Math.Abs(pf.FaceNormal.Z) > 0.2) continue;
                        double dEnd = ht == RebarHandleType.StartOfBar ? d0 : d1;
                        if (!double.IsNaN(dEnd) && across != null)
                        {
                            // Төлөвлөсөн ирмэг: саваа бүрд үзүүр dEnd-ээр шилжинэ → ирмэгийн чиг (dEnd, step), нормаль (step, −dEnd).  Нүүр үүнтэй параллель байх.
                            XYZ nexp = (dir * step - across * dEnd).Normalize();
                            if (Math.Abs(pf.FaceNormal.DotProduct(nexp)) < 0.9995) continue;
                        }
                        else
                        {
                            // Гадагш харсан (үзүүрийн чиг рүү) ташуу нүүр: саваатай зэрэгцээ ч биш, яг перпендикуляр ч биш.
                            double along = pf.FaceNormal.DotProduct(ht == RebarHandleType.StartOfBar ? dir.Negate() : dir);
                            if (along < 0.15 || along > 0.9995) continue;
                        }
                        double dist = Math.Abs((tip - pf.Origin).DotProduct(pf.FaceNormal));
                        bool cover = false; try { cover = c.IsToCover(); } catch { }
                        if (fixedEnd && cover) continue;
                        if (dist < bestD - Ft(2) || (Math.Abs(dist - bestD) <= Ft(2) && cover && !bestCover)) { best = c; bestD = dist; bestCover = cover; bestSigned = (tip - pf.Origin).DotProduct(pf.FaceNormal); }
                    }
                    catch (Exception ex) { DebugLog.Add(ht + ": cand " + ex.Message.Split((char)10)[0]); }
                }
                if (best == null) { DebugLog.Add(ht + ": тохирох нүүр алга (hosts " + hosts.Count + " [" + string.Join(",", hosts.Select(x => x.Value)) + "], others " + (others == null ? -1 : others.Count) + " has35604975 " + (others != null && others.Any(x => x.Id.Value == 35604975)) + ", cands " + cands.Count + ")"); continue; }
                DebugLog.Add(ht + ": dist " + Mm(bestD).ToString("0") + " cover " + bestCover);
#if REVIT2027 || REVIT2026
                try { cm.SetPreferredConstraint(best); done++; } catch (Exception ex) { DebugLog.Add(ht + ": set " + ex.Message.Split((char)10)[0]); continue; }
#else
                try { cm.SetPreferredConstraintForHandle(h, best); done++; } catch { continue; }
#endif
                // Бэхэлгээ тавихад бусад саваа нүүрнээс Revit-ийн өөрийн зайд тогтдог (нум ирмэгт зоолт алдагдана) — шалгах савааны (kCheck) үзүүр
                // төлөвлөснөөс зөрвөл нүүр хүртэлх зайг тодорхой өгнө (тэмдгийн дүрэм баримтжаагүй тул хоёр тэмдгээр оролдож, ойр болсныг үлдээнэ).
                double want = ht == RebarHandleType.StartOfBar ? want0 : want1;
                if (bestCover || double.IsNaN(want) || kCheck < 1) continue;
                try
                {
                    doc.Regenerate();
                    double off = EndOff(r, ht, kCheck, want, dir);
                    if (Math.Abs(off) > 15)
                    {
                        // Хэмжсэн (R27, GATEWAY C 77.70): зай ихсэхэд үзүүр нүүрнээс гадагш (савааны үзүүрийн чигт) холдоно.  Савааны дагуух зөрүү ба
                        // нүүрний нормалийн зай өнцгөөр ялгаатай тул хэдэн алхмаар ойртуулна.
                        double cur0 = GetHandleDistance(r, ht), val = cur0, bestOff = Math.Abs(off), bestVal = double.NaN, o = off;
                        for (int it = 0; it < 5 && !double.IsNaN(cur0); it++)
                        {
                            val += Ft(ht == RebarHandleType.StartOfBar ? o : -o);
                            if (!SetHandleDistance(r, ht, val)) break;
                            doc.Regenerate();
                            o = EndOff(r, ht, kCheck, want, dir);
                            if (Math.Abs(o) < bestOff - 1) { bestOff = Math.Abs(o); bestVal = val; }
                            else break;
                            if (Math.Abs(o) <= 10) break;
                        }
                        if (double.IsNaN(bestVal)) { if (!double.IsNaN(cur0)) SetHandleDistance(r, ht, cur0); }
                        else if (Math.Abs(val - bestVal) > 1e-9) SetHandleDistance(r, ht, bestVal);
                        doc.Regenerate();
                        DebugLog.Add(ht + ": end off " + off.ToString("0") + " -> " + bestOff.ToString("0") + " (cur " + (double.IsNaN(cur0) ? "?" : Mm(cur0).ToString("0")) + ", signed " + Mm(bestSigned).ToString("0") + ")");
                    }
                }
                catch (Exception ex) { DebugLog.Add(ht + ": dist " + ex.Message.Split((char)10)[0]); }
            }
            return done;
        }

        /// <summary>k дугаар савааны тухайн үзүүрийн дагуу координат − төлөвлөсөн (мм).</summary>
        static double EndOff(Rebar r, RebarHandleType ht, int k, double wantMm, XYZ dir)
        {
            k = Math.Min(k, r.NumberOfBarPositions - 1);
            var cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k);
            if (cs.Count == 0) return 0;
            XYZ q = ht == RebarHandleType.StartOfBar ? cs[0].GetEndPoint(0) : cs[cs.Count - 1].GetEndPoint(1);
            // Савааны өөрийн чиг (давамгай бүрэлдэхүүн нь эерэг байхаар): тэнхлэгийн чигийн саваанд = X / Y, ташуу бүсийн саваанд = бүсийн тэнхлэг.
            XYZ axis = new XYZ(dir.X, dir.Y, 0);
            if (axis.GetLength() < 1e-9) return 0;
            axis = axis.Normalize();
            if ((Math.Abs(axis.X) > Math.Abs(axis.Y) ? axis.X : axis.Y) < 0) axis = axis.Negate();
            return Mm(q.DotProduct(axis)) - wantMm;
        }

        static double GetHandleDistance(Rebar r, RebarHandleType ht)
        {
            RebarConstraintsManager cm = r.GetRebarConstraintsManager();
            foreach (RebarConstrainedHandle h in cm.GetAllConstrainedHandles())
            {
                if (h.GetHandleType() != ht) continue;
                try { return cm.GetCurrentConstraintOnHandle(h).GetDistanceToTargetHostFace(); } catch { return double.NaN; }
            }
            return double.NaN;
        }

        /// <summary>Тухайн бариулын одоогийн бэхэлгээний «нүүр хүртэлх зай»-г тавина.</summary>
        static bool SetHandleDistance(Rebar r, RebarHandleType ht, double val)
        {
            RebarConstraintsManager cm = r.GetRebarConstraintsManager();
            foreach (RebarConstrainedHandle h in cm.GetAllConstrainedHandles())
            {
                if (h.GetHandleType() != ht) continue;
                RebarConstraint cur = cm.GetCurrentConstraintOnHandle(h);
                if (cur == null) return false;
                try { cur.SetDistanceToTargetHostFace(val); }
                catch (Exception ex) { DebugLog.Add(ht + ": setdist " + ex.Message.Split((char)10)[0]); return false; }
#if REVIT2027 || REVIT2026
                try { cm.SetPreferredConstraint(cur); } catch { }
#else
                try { cm.SetPreferredConstraintForHandle(h, cur); } catch { }
#endif
                return true;
            }
            return false;
        }

        /// <summary>Олонлогийг «урт нь хувьсах» болгоно (R27: accessor-ийн шинж; өмнөх хувилбарт Rebar.DistributionType).</summary>
        /// <summary>
        /// Дэгээ тавьсны дараа хувьсах олонлогийг сэргээнэ: «хувьсах» горим + тухайн үзүүрийг ташуу (гадагш харсан) нүүрэнд бэхэлж, сүүлийн савааны
        /// үзүүрийг <paramref name="wl"/> (тэнхлэгийн дагуу, мм) рүү тааруулна.  Эхний / сүүлийн савааны үзүүр w0 / wl-ээс 25 мм дотор бол true.
        /// </summary>
        /// <summary>Дэгээ тавьсны дараа ташуу үзүүр тулгуур дотогш зөрж болох дээд хэмжээ (мм).</summary>
        const double InwardTol = 120;

        internal static bool Revary(Document doc, Rebar r, int end, double w0, double wl, IList<Element> supports, out string info, double f0Pre = double.NaN, double flPre = double.NaN, bool arc = false, double wm = double.NaN)
        {
            info = "";
            Floor f = doc.GetElement(r.GetHostId()) as Floor;
            if (f == null) { info = "хост хучилт биш"; return false; }
            if (!SetVarying(r)) { info = "varying"; return false; }
            doc.Regenerate();
            int last = r.NumberOfBarPositions - 1;
            while (last > 0 && !r.DoesBarExistAtPosition(last)) last--;   // сүүлийн саваа хасагдсан олонлог
            // Дэгээ тавихад Revit савааны чигийг эргүүлж болно — «MGL 90° хөл» дэгээтэй үзүүрийг жинхэнэ үзүүр гэж авна.
            for (int q = 0; q < 2; q++)
            {
                ElementId hk = ElementId.InvalidElementId;
                try { hk = r.GetHookTypeId(q); } catch { }
                if (hk != ElementId.InvalidElementId && (doc.GetElement(hk)?.Name ?? "").StartsWith("MGL 90° хөл", StringComparison.Ordinal) && q != end)
                {
                    ElementId hk2 = ElementId.InvalidElementId;
                    try { hk2 = r.GetHookTypeId(end); } catch { }
                    if (hk2 == ElementId.InvalidElementId || !(doc.GetElement(hk2)?.Name ?? "").StartsWith("MGL 90° хөл", StringComparison.Ordinal)) end = q;
                }
            }
            int km = Math.Min(last, Math.Max(1, last / 2));
            while (km < last && !r.DoesBarExistAtPosition(km)) km++;
            ConstrainToSideFaces(doc, r, f, end == 0, end == 1, supports, double.NaN, double.NaN, 200, null, end == 0 && arc, end == 1 && arc, arc && !double.IsNaN(wm) ? km : last,
                end == 0 ? (arc && !double.IsNaN(wm) ? wm : wl) : double.NaN, end == 1 ? (arc && !double.IsNaN(wm) ? wm : wl) : double.NaN);
            doc.Regenerate();
            var cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
            XYZ dir = (cs[cs.Count - 1].GetEndPoint(1) - cs[0].GetEndPoint(0)).Normalize();
            RebarHandleType ht = end == 0 ? RebarHandleType.StartOfBar : RebarHandleType.EndOfBar;
            double o0 = EndOff(r, ht, 0, w0, dir), ol = EndOff(r, ht, last, wl, dir);
            info = "зөрүү эхний " + o0.ToString("0") + ", сүүлийн " + ol.ToString("0");
            // Дэгээтэй үзүүр дотогш (тулгуур дотроо, богиносох тал руу) InwardTol хүртэл зөрж болно — саваа тулгуурт зоогдсон хэвээр, дэгээ анкерлана;
            // гадагш (хамгаалалт руу) 25 мм-ээс илүү болохгүй.
            double oth0 = EndCoord(r, 1 - end, 0), othL = EndCoord(r, 1 - end, last);
            Func<double, double, double, bool> fine = (off, wEnd, wOth) => Math.Abs(off) <= 25 || (Math.Sign(off) != Math.Sign(wEnd - wOth) && Math.Abs(off) <= InwardTol);
            if (!fine(o0, w0, oth0) || !fine(ol, wl, othL)) return false;
            // Нөгөө (хөлтэй, тогтмол) үзүүр саваа бүрд шилжсэн бол хөлийнх нь бариулыг саваатай перпендикуляр нүүрэнд бэхэлж эхний савааныхаар тогтооно.
            int oe = 1 - end;
            double f0 = EndCoord(r, oe, 0), fl = EndCoord(r, oe, last);
            // Нөгөө үзүүр анхнаасаа хувьсдаг байсан (хоёр үзүүр ташуу): анхны утгатай таарч байвал болно.
            if (!double.IsNaN(f0Pre) && Math.Abs(flPre - f0Pre) > 5)
            {
                bool okO = Math.Abs(f0 - f0Pre) <= 25 && Math.Abs(fl - flPre) <= 25;
                if (!okO)
                {
                    // Дэгээ тавихад нөгөө ташуу үзүүрийн бэхэлгээ ч алдагдсан (2026-11-24, хоёр үзүүр ташуу 18 олонлог) — тэр үзүүрийг ч ташуу нүүрэнд бэхэлнэ.
                    info += ", нөгөө ташуу үзүүр зөрөв " + (f0 - f0Pre).ToString("0") + "/" + (fl - flPre).ToString("0");
                    ConstrainToSideFaces(doc, r, f, oe == 0, oe == 1, supports, double.NaN, double.NaN, 200, null, false, false, last, oe == 0 ? flPre : double.NaN, oe == 1 ? flPre : double.NaN);
                    doc.Regenerate();
                    f0 = EndCoord(r, oe, 0); fl = EndCoord(r, oe, last);
                    o0 = EndOff(r, ht, 0, w0, dir); ol = EndOff(r, ht, last, wl, dir);
                    okO = Math.Abs(f0 - f0Pre) <= 25 && Math.Abs(fl - flPre) <= 25 && fine(o0, w0, f0) && fine(ol, wl, fl);
                    info += " → " + (f0 - f0Pre).ToString("0") + "/" + (fl - flPre).ToString("0") + " (энэ үзүүр " + o0.ToString("0") + "/" + ol.ToString("0") + ")";
                }
                return okO;
            }
            if (Math.Abs(fl - f0) > 5)
            {
                bool held = HoldFixed(doc, r, f, oe, f0, supports, dir);
                double g0 = EndCoord(r, oe, 0), gl = EndCoord(r, oe, last);
                info += ", тогтмол үзүүр " + (fl - f0).ToString("0") + " → " + (gl - g0).ToString("0") + (held ? "" : " (бэхэлгээ олдсонгүй)");
                if (Math.Abs(gl - g0) > 5 || Math.Abs(g0 - f0) > 25) return false;
                // Ташуу үзүүрийг дахин шалгана.
                o0 = EndOff(r, ht, 0, w0, dir); ol = EndOff(r, ht, last, wl, dir);
                if (!fine(o0, w0, g0) || !fine(ol, wl, gl)) { info += ", ташуу үзүүр дахин зөрөв " + o0.ToString("0") + "/" + ol.ToString("0"); return false; }
            }
            return true;
        }

        /// <summary>Хөлтэй үзүүрийн (Edge бариул) бэхэлгээг саваатай перпендикуляр хамгийн ойр нүүрэнд тавьж, эхний савааны үзүүрийг <paramref name="want"/> дээр тогтооно.</summary>
        static bool HoldFixed(Document doc, Rebar r, Floor f, int end, double want, IList<Element> supports, XYZ dir)
        {
            RebarConstraintsManager cm = r.GetRebarConstraintsManager();
            var cs0 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
            XYZ tip = end == 0 ? cs0[0].GetEndPoint(0) : cs0[cs0.Count - 1].GetEndPoint(1);
            var hosts = new List<ElementId> { f.Id };
            foreach (Element oe in supports ?? new List<Element>())
            {
                BoundingBoxXYZ ob = oe.get_BoundingBox(null);
                if (ob != null && tip.X > ob.Min.X - 1.5 && tip.X < ob.Max.X + 1.5 && tip.Y > ob.Min.Y - 1.5 && tip.Y < ob.Max.Y + 1.5) hosts.Add(oe.Id);
            }
            dir = new XYZ(dir.X, dir.Y, 0).Normalize();   // хөлийн босоо хэсэг чигт орохгүй (богино саваанд перпендикуляр нүүр шүүгддэг байв)
            foreach (RebarConstrainedHandle h in cm.GetAllConstrainedHandles())
            {
                if (h.GetHandleType() != RebarHandleType.Edge) continue;
                RebarConstraint best = null; double bestD = Ft(300000);   // зөрүүлгийн үзүүрт ойр нүүр байхгүй — хучилтын эсрэг талын зах ч болно
                foreach (ElementId hid in hosts)
                {
                    IList<RebarConstraint> cands;
                    try { cands = cm.GetConstraintCandidatesForHandle(h, hid); } catch { continue; }
                    foreach (RebarConstraint c in cands)
                    {
                        try
                        {
                            bool cv = false; try { cv = c.IsToCover(); } catch { }
                            if (cv) continue;
                            Reference rf = c.GetTargetHostFaceReference(0);
                            PlanarFace pf = doc.GetElement(rf).GetGeometryObjectFromReference(rf) as PlanarFace;
                            if (pf == null || Math.Abs(pf.FaceNormal.DotProduct(dir)) < 0.999) continue;
                            double dist = Math.Abs((tip - pf.Origin).DotProduct(pf.FaceNormal));
                            if (dist < bestD) { best = c; bestD = dist; }
                        }
                        catch { }
                    }
                }
                if (best == null) continue;
#if REVIT2027 || REVIT2026
                try { cm.SetPreferredConstraint(best); } catch { continue; }
#else
                try { cm.SetPreferredConstraintForHandle(h, best); } catch { continue; }
#endif
                doc.Regenerate();
                // Эхний савааны үзүүрийг want руу зайгаар тааруулна (тэмдгийг туршиж).
                for (int it = 0; it < 6; it++)
                {
                    double off = EndCoord(r, end, 0) - want;
                    if (Math.Abs(off) <= 2) break;
                    RebarConstraint cur = cm.GetCurrentConstraintOnHandle(h);
                    double d0 = cur.GetDistanceToTargetHostFace();
                    bool improved = false;
                    foreach (double sg in new[] { 1.0, -1.0 })
                    {
                        try { cur.SetDistanceToTargetHostFace(d0 + sg * Ft(off)); }
                        catch { continue; }
#if REVIT2027 || REVIT2026
                        try { cm.SetPreferredConstraint(cur); } catch { }
#else
                        try { cm.SetPreferredConstraintForHandle(h, cur); } catch { }
#endif
                        doc.Regenerate();
                        if (Math.Abs(EndCoord(r, end, 0) - want) < Math.Abs(off) - 1) { improved = true; break; }
                        try { cur.SetDistanceToTargetHostFace(d0); } catch { }
#if REVIT2027 || REVIT2026
                        try { cm.SetPreferredConstraint(cur); } catch { }
#else
                        try { cm.SetPreferredConstraintForHandle(h, cur); } catch { }
#endif
                        doc.Regenerate();
                    }
                    if (!improved) break;
                }
                return true;
            }
            return false;
        }

        /// <summary>Тухайн үзүүрийн тэнхлэгийн дагуух координат (мм; давамгай бүрэлдэхүүн эерэг тэнхлэгээр), саваа k.</summary>
        internal static double EndCoord(Rebar r, int end, int k)
        {
            var cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k);
            XYZ dir = (cs[cs.Count - 1].GetEndPoint(1) - cs[0].GetEndPoint(0)).Normalize();
            return EndOff(r, end == 0 ? RebarHandleType.StartOfBar : RebarHandleType.EndOfBar, k, 0, dir);
        }

        /// <summary>Олонлог «урт нь хувьсах» эсэх (R26/27: accessor-ийн шинж; өмнөх хувилбарт Rebar.DistributionType).</summary>
        public static bool IsVarying(Rebar r)
        {
            // «Нэгтгэх»-ийн хувьсах олонлог = free-form (саваа бүр өөрийн уртаар) — мөн хувьсах гэж тооцно.
            try { if (r.IsRebarFreeForm() && r.NumberOfBarPositions > 1) return true; } catch { }
#if REVIT2027 || REVIT2026
            try { var acc = r.GetShapeDrivenAccessor(); return acc != null && acc.UseRebarConstraintsToProduceVaryingBars; } catch { return false; }
#else
            try { return r.DistributionType == DistributionType.VaryingLength; } catch { return false; }
#endif
        }

        static bool SetVarying(Rebar r)
        {
#if REVIT2027 || REVIT2026
            RebarShapeDrivenAccessor acc = r.GetShapeDrivenAccessor();
            if (acc == null) return false;
            acc.UseRebarConstraintsToProduceVaryingBars = true;
            return true;
#else
            r.DistributionType = DistributionType.VaryingLength;
            return true;
#endif
        }

        public static BbBeamRebarGen.Outcome Generate(Document doc, Floor f, int bottomD, double bottomStep, int topD, double topStep, bool replaceForeign, string topMode = "support", string bottomMode = "bay")
        {
            var o = new BbBeamRebarGen.Outcome();
            BbSlabInput p = Input(doc, f, out XYZ origin, out XYZ ax, out XYZ ay, out string why);
            if (p == null) { o.Failed++; o.Notes.Add("Хучилт «" + Name(f) + "»: " + why + "."); return o; }
            p.BottomD = bottomD; p.BottomStep = bottomStep; p.TopD = topD; p.TopStep = topStep; p.TopMode = topMode == "mesh" ? "mesh" : "support"; p.BottomMode = bottomMode == "mesh" ? "mesh" : "bay";
            p.LapD = BbRebarRules.Current.SlabLapD; p.TopLegD = BbRebarRules.Current.SlabTopLegD; p.StockMm = BbRebarRules.Current.SlabStockMm;
            BbSlabRebar plan = BbSlabRebarPlan.Plan(p);
            o.Notes.AddRange(plan.Warnings);
            var keep = new BbRebarKeep(doc, new List<Element> { f }, DeleteSet(doc, f, replaceForeign));
            keep.Build(o, () =>
            {
                foreach (bool top in new[] { false, true })
                {
                    var bld = new BbRebarBuilder(doc, o, Partition(f, top)) { Group = "ХУЧИЛТ " + Name(f) };
                    foreach (BbSlabBarSet s in plan.Sets.Where(x => x.Top == top))
                    {
                        RebarBarType bt = bld.BarType(s.D, s.Role == "mid" ? "stirrup" : "main");
                        if (bt == null) continue;
                        XYZ along = s.AlongX ? ax : ay, across = s.AlongX ? ay : ax;
                        Func<double, double, XYZ> P = (a, z) => origin + along * Ft(a) + across * Ft(s.Across0) + XYZ.BasisZ * Ft(z);
                        var pts = new List<XYZ>();
                        if (s.Leg0 > 0) pts.Add(P(s.A0, s.Z - s.Leg0));
                        pts.Add(P(s.A0, s.Z));
                        pts.Add(P(s.A1, s.Z));
                        if (s.Leg1 > 0) pts.Add(P(s.A1, s.Z - s.Leg1));
                        string what = (top ? "дээд" : "доод") + " үе Ø" + s.D + (s.AlongX ? " X" : " Y");
                        Rebar r = pts.Count > 2 ? bld.CreatePath(bt, f, across, pts, s.D, what) : bld.Create(RebarStyle.Standard, bt, null, null, f, across, BbRebarBuilder.Poly(pts), what);
                        bld.Layout(r, s.Count, s.Step);
                    }
                }
            });
            foreach (bool top in new[] { false, true }) BbRebarPosApply.Apply(doc, Partition(f, top), o.Notes);
            return o;
        }
    }
}
