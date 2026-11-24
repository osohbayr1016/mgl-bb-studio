using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилтын нээлхийн хүчитгэл (B блок, «AI суралц» 2026-11-21): нээлхийн тал бүрд Ø16, 3 ш, а=50, булангаас 700 гаргана — тусдаа Partition
    /// «ХУЧИЛТ … ХҮЧИТГЭЛ».  Нээлхийг хучилтын БИЕИЙН дээд нүүрнээс уншина (sketch-ийн нүх, Shaft Opening, void family бүгд орно).
    /// Хучилтын үндсэн торны үүсгэгчээс (<see cref="BbSlabRebarGen"/>) тусдаа; түүний доод / дээд үеийн арматурт хүрэхгүй.
    /// </summary>
    internal static class BbSlabOpeningGen
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public static string Partition(Floor f) { return "ХУЧИЛТ " + BbSlabRebarGen.Name(f) + " ХҮЧИТГЭЛ"; }

        /// <summary>Дээд нүүрний гогцоонууд: гадна (цагийн зүүний эсрэг) ба нээлхий, локал мм (ax / ay тэнхлэгээр).</summary>
        public static void Loops(Floor f, XYZ ax, XYZ ay, out List<List<double[]>> outers, out List<List<double[]>> holes)
        {
            outers = new List<List<double[]>>(); holes = new List<List<double[]>>();
            var faces = new List<PlanarFace>();
            Action<GeometryElement> walk = null;
            walk = ge =>
            {
                foreach (GeometryObject go in ge)
                {
                    if (go is GeometryInstance gi) walk(gi.GetInstanceGeometry());
                    else if (go is Solid so && so.Volume > 1e-6)
                        foreach (Face fc in so.Faces) if (fc is PlanarFace pf && pf.FaceNormal.Z > 0.99) faces.Add(pf);
                }
            };
            GeometryElement g = f.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
            if (g == null) return;
            walk(g);
            if (faces.Count == 0) return;
            double top = faces.Max(x => x.Origin.Z);
            foreach (PlanarFace pf in faces.Where(x => x.Origin.Z > top - Ft(5)))
                foreach (CurveLoop cl in pf.GetEdgesAsCurveLoops())
                {
                    var pts = new List<double[]>();
                    foreach (Curve c in cl) { XYZ q = c.GetEndPoint(0); pts.Add(new[] { Math.Round(Mm(q.DotProduct(ax)), 1), Math.Round(Mm(q.DotProduct(ay)), 1) }); }
                    if (pts.Count < 3) continue;
                    bool ccw; try { ccw = cl.IsCounterclockwise(XYZ.BasisZ); } catch { continue; }
                    (ccw ? outers : holes).Add(pts);
                }
        }

        static bool In(List<double[]> poly, double x, double y)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i][1] > y) != (poly[j][1] > y) && x < (poly[j][0] - poly[i][0]) * (y - poly[i][1]) / (poly[j][1] - poly[i][1]) + poly[i][0]) c = !c;
            return c;
        }

        static double Area(List<double[]> l)
        {
            double a = 0;
            for (int i = 0, j = l.Count - 1; i < l.Count; j = i++) a += (l[j][0] + l[i][0]) * (l[j][1] - l[i][1]);
            return a / 2;
        }

        public static List<ElementId> DeleteSet(Document doc, Floor f)
        {
            string part = Partition(f);
            // «Нүхний хүчитгэл» хэрэгслийн «… НҮХ» олонлогийг ч солино — хоёулаа нэг нээлхийд давхардахгүй.
            return BbBeamRebarGen.RebarsOf(doc, f).Where(r => BbBeamRebarGen.IsOwn(r) && BbSlabOpeningFrameGen.IsOpeningPartition(r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString())).Select(r => r.Id).ToList();
        }

        /// <param name="bottomD">Доод торны диаметр — хүчитгэлийн саваа доод торны хоёр үеийн дээр сууна.</param>
        /// <summary>Хүчитгэх нүхнүүдийн тэгш өнцөгт (локал мм {x0, y0, x1, y1}): дотор нүх ба хананы дэргэдэх ховил (багана / ханаар дүүрээгүй), MinSide-аас том.</summary>
        public static List<double[]> OpeningRects(Document doc, Floor f, out XYZ ax, out XYZ ay, double minSide = 200)
        {
            var res = new List<double[]>();
            BbSlabInput inp = BbSlabRebarGen.Input(doc, f, out XYZ origin, out ax, out ay, out string why);
            if (inp == null) return res;
            Loops(f, ax, ay, out List<List<double[]>> outers, out List<List<double[]>> holes);
            BoundingBoxXYZ fb = f.get_BoundingBox(null);
            var solids = new List<BoundingBoxXYZ>();
            if (fb != null)
                foreach (Element e in new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralColumns), new ElementCategoryFilter(BuiltInCategory.OST_Walls))).WhereElementIsNotElementType())
                {
                    BoundingBoxXYZ b = e.get_BoundingBox(null);
                    if (b != null && b.Max.Z > fb.Min.Z && b.Min.Z < fb.Max.Z + Ft(50) && b.Max.X > fb.Min.X && b.Min.X < fb.Max.X && b.Max.Y > fb.Min.Y && b.Min.Y < fb.Max.Y) solids.Add(b);
                }
            XYZ axx = ax, ayy = ay;
            Func<double, double, bool> Filled = (lx, ly) => { XYZ w = axx * Ft(lx) + ayy * Ft(ly); double t = Ft(10); return solids.Any(b => w.X > b.Min.X + t && w.X < b.Max.X - t && w.Y > b.Min.Y + t && w.Y < b.Max.Y - t); };
            Func<List<double[]>, double[]> Box = l => new[] { l.Min(q => q[0]), l.Min(q => q[1]), l.Max(q => q[0]), l.Max(q => q[1]) };
            foreach (List<double[]> h in holes) { double[] b = Box(h); if (b[2] - b[0] >= minSide || b[3] - b[1] >= minSide) res.Add(b); }
            foreach (List<double[]> outer in outers)
                foreach (var nt in BbSlabOpeningPlan.Notches(outer).Where(nt => !Filled(nt.Average(q => q[0]), nt.Average(q => q[1]))))
                    res.Add(Box(nt));
            return res;
        }

        public static BbBeamRebarGen.Outcome Generate(Document doc, Floor f, BbSlabOpeningPreset p, int bottomD)
        {
            var o = new BbBeamRebarGen.Outcome();
            BbSlabInput inp = BbSlabRebarGen.Input(doc, f, out XYZ origin, out XYZ ax, out XYZ ay, out string why);
            if (inp == null) { o.Notes.Add("Нээлхийн хүчитгэл: " + why); return o; }
            Loops(f, ax, ay, out List<List<double[]>> outers, out List<List<double[]>> holes);
            if (outers.Count == 0) { o.Notes.Add("Нээлхийн хүчитгэл: хучилтын дээд нүүр уншигдсангүй."); return o; }
            var sets = new List<BbSlabOpeningSet>();
            int nNotch = 0;
            // Хучилтын өндөрт таарах багана, ханын хайрцаг (ховил дүүрсэн эсэхийг шалгахад).
            BoundingBoxXYZ fb = f.get_BoundingBox(null);
            var solids = new List<BoundingBoxXYZ>();
            if (fb != null)
                foreach (Element e in new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralColumns), new ElementCategoryFilter(BuiltInCategory.OST_Walls))).WhereElementIsNotElementType())
                {
                    BoundingBoxXYZ b = e.get_BoundingBox(null);
                    if (b != null && b.Max.Z > fb.Min.Z && b.Min.Z < fb.Max.Z + Ft(50) && b.Max.X > fb.Min.X && b.Min.X < fb.Max.X && b.Max.Y > fb.Min.Y && b.Min.Y < fb.Max.Y) solids.Add(b);
                }
            Func<double, double, bool> Filled = (lx, ly) =>
            {
                XYZ w = ax * Ft(lx) + ay * Ft(ly);
                double t = Ft(10);
                return solids.Any(b => w.X > b.Min.X + t && w.X < b.Max.X - t && w.Y > b.Min.Y + t && w.Y < b.Max.Y - t);
            };
            // Хучилтын sketch-ийн гадна хүрээ (хамгийн том гогцоо) — гаралтыг тасалдаг хил.
            List<double[]> clip = inp.Loops.OrderByDescending(l => Math.Abs(Area(l))).FirstOrDefault();
            var warn = new List<string>();
            foreach (List<double[]> outer in outers)
            {
                var mine = holes.Where(h => In(outer, h.Average(q => q[0]), h.Average(q => q[1]))).ToList();
                sets.AddRange(BbSlabOpeningPlan.Plan(outer, mine, p, warn, null, clip, holes));
                // Хананы дэргэдэх нүх (ховил): тал бүр — хананы нүүрэн дээрх тал нь хавтангийн гадна тул өөрөө алгасагдана.
                // Багана / хана дүүргэсэн ховил (Г, Т баганын далавчийг тойрсон шат) нүх биш — төв нь тэдгээрийн дотор.
                var notches = BbSlabOpeningPlan.Notches(outer).Where(nt => !Filled(nt.Average(q => q[0]), nt.Average(q => q[1]))).ToList();
                nNotch += notches.Count;
                foreach (var nt in notches) sets.AddRange(BbSlabOpeningPlan.Plan(outer, mine, p, warn, nt, clip, holes));
            }
            o.Notes.AddRange(warn.Distinct());
            var keep = new BbRebarKeep(doc, new List<Element> { f }, DeleteSet(doc, f));
            keep.Build(o, () =>
            {
                var bld = new BbRebarBuilder(doc, o, Partition(f)) { Group = BbSlabRebarGen.LevelGroup(doc, f) };
                RebarBarType bt = bld.BarType(p.D, "main");
                if (bt == null) return;
                // Доод торны хоёр үеийн дээр: X чигийн саваа доор, Y чигийнх түүний дээр (буланд огтлолцоно).
                double zx = inp.CoverBottom + 2 * bottomD + p.D / 2.0, zy = zx + p.D;
                // Хоёр үед (B блок): дээд — дээд торны хоёр үеийн доор.
                double tx = inp.Thickness - (inp.CoverTop + 2 * bottomD + p.D / 2.0), ty = tx - p.D;
                foreach (BbSlabOpeningSet s in sets)
                foreach (double zl in (p.BothLayers && ty > zy + p.D ? new[] { s.AlongX ? zx : zy, s.AlongX ? tx : ty } : new[] { s.AlongX ? zx : zy }))
                {
                    double z = origin.Z + Ft(zl);
                    XYZ a = ax * Ft(s.X0) + ay * Ft(s.Y0), b = ax * Ft(s.X1) + ay * Ft(s.Y1);
                    var pts = new List<XYZ> { new XYZ(a.X, a.Y, z), new XYZ(b.X, b.Y, z) };
                    XYZ norm = (ax * s.NX + ay * s.NY).Normalize();
                    Rebar r = bld.Create(RebarStyle.Standard, bt, null, null, f, norm, BbRebarBuilder.Poly(pts), "нээлхийн хүчитгэл Ø" + p.D);
                    bld.Layout(r, s.Count, s.Step);
                }
            });
            if (sets.Count > 0) BbRebarPosApply.Apply(doc, Partition(f), o.Notes);
            o.Notes.Add("Нээлхий " + holes.Count + ", ханын дэргэдэх нүх (ховил) " + nNotch + ", хүчитгэлийн олонлог " + sets.Count + (p.BothLayers ? " × 2 үе" : "") + " (Ø" + p.D + ", " + p.Count + " ш, а=" + p.Step + ", гаргалт " + p.Extend + ")");
            return o;
        }
    }
}
