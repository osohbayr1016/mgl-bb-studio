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
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public static string Name(Floor f)
        {
            string m = BbGeom.Mark(f);
            return m.Length > 0 ? m : "#" + f.Id.Value;
        }

        public static string Partition(Floor f, bool top) { return "ХУЧИЛТ " + Name(f) + (top ? " ДЭЭД ҮЕ" : " ДООД ҮЕ"); }

        public static List<ElementId> DeleteSet(Document doc, Floor f, bool replaceForeign)
        {
            return BbBeamRebarGen.RebarsOf(doc, f).Where(r => replaceForeign || BbBeamRebarGen.IsOwn(r)).Select(r => r.Id).ToList();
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
