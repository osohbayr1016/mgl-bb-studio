using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилтын хүчитгэлийн төлөвлөгөөнд нүхний байрлалын хэмжээс (B блок 7-44, «AI суралц» 2026-11-22): нүх бүрт хоёр чигт
    /// «хамгийн ойрын тэнхлэг | нүхний ирмэг | нүхний ирмэг» гинж (нүхний хэмжээ ба тэнхлэгээс зай).  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbSlabOpeningDims
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        /// <summary>Гинжний нүхнээс зай (цаасан мм).</summary>
        public static double OffsetPaperMm = 6;

        public static int Apply(Document doc, View view, IList<Element> hosts, string dimTypeName, List<string> notes)
        {
            DimensionType dt = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .FirstOrDefault(x => x.Name == dimTypeName && x.StyleType == DimensionStyleType.Linear)
                ?? new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(x => x.StyleType == DimensionStyleType.Linear);
            var grids = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line).ToList();
            double sc = Math.Max(1, view.Scale), off = Ft(OffsetPaperMm * sc);
            int made = 0;
            foreach (Floor f in hosts.OfType<Floor>())
            {
                List<double[]> rects = BbSlabOpeningGen.OpeningRects(doc, f, out XYZ ax, out XYZ ay);
                if (rects.Count == 0) continue;
                // Хучилтын босоо нүүрнүүд (лавлагаатай)
                var faces = new List<PlanarFace>();
                Action<GeometryElement> walk = null;
                walk = ge =>
                {
                    foreach (GeometryObject go in ge)
                    {
                        if (go is GeometryInstance gi) walk(gi.GetInstanceGeometry());
                        else if (go is Solid so && so.Volume > 1e-6)
                            foreach (Face fc in so.Faces) if (fc is PlanarFace pf && Math.Abs(pf.FaceNormal.Z) < 0.01 && pf.Reference != null) faces.Add(pf);
                    }
                };
                GeometryElement g0 = f.get_Geometry(new Options { ComputeReferences = true, View = view });
                if (g0 == null) continue;
                walk(g0);
                BoundingBoxXYZ fb = f.get_BoundingBox(null);
                double z = fb != null ? fb.Max.Z : 0;
                Func<double, double, XYZ> W = (lx, ly) => { XYZ w = ax * Ft(lx) + ay * Ft(ly); return new XYZ(w.X, w.Y, z); };
                foreach (double[] rc in rects)
                {
                    // чиг бүр: d = хэмжих чиг (ax эсвэл ay), e = хөндлөн
                    foreach (bool alongX in new[] { true, false })
                    {
                        XYZ d = alongX ? ax : ay, e = alongX ? ay : ax;
                        double a0 = alongX ? rc[0] : rc[1], a1 = alongX ? rc[2] : rc[3], b0 = alongX ? rc[1] : rc[0], b1 = alongX ? rc[3] : rc[2];
                        // нүхний хоёр ирмэгийн нүүр: хэвийн нь d-тэй зэрэгцээ, байрлал нь a0 / a1, хөндлөн муж нь b0..b1-тэй давхцсан
                        Reference r0 = FaceAt(faces, d, e, a0, b0, b1, W), r1 = FaceAt(faces, d, e, a1, b0, b1, W);
                        if (r0 == null || r1 == null) continue;
                        // хамгийн ойрын тэнхлэг (хэмжих чигт перпендикуляр шугам)
                        Grid best = null; double bestDist = double.MaxValue, gPos = 0;
                        XYZ mid = W((rc[0] + rc[2]) / 2, (rc[1] + rc[3]) / 2);
                        foreach (Grid g in grids)
                        {
                            Line gl = (Line)g.Curve;
                            if (Math.Abs(gl.Direction.DotProduct(d)) > 0.01) continue;
                            double pos = Mm((gl.Origin - XYZ.Zero).DotProduct(d));
                            double dist = Math.Min(Math.Abs(pos - a0), Math.Abs(pos - a1));
                            if (dist < bestDist) { bestDist = dist; best = g; gPos = pos; }
                        }
                        var ra = new ReferenceArray();
                        var pts = new List<KeyValuePair<double, Reference>>();
                        if (best != null && bestDist < 15000 && bestDist > 20) pts.Add(new KeyValuePair<double, Reference>(gPos, new Reference(best)));
                        pts.Add(new KeyValuePair<double, Reference>(a0, r0));
                        pts.Add(new KeyValuePair<double, Reference>(a1, r1));
                        foreach (var kv in pts.OrderBy(x => x.Key)) ra.Append(kv.Value);
                        double lo = pts.Min(x => x.Key), hi = pts.Max(x => x.Key);
                        // гинж нүхний хажууд (b1-ийн цаана)
                        double cpos = Mm((W(0, 0) - XYZ.Zero).DotProduct(e)) * 0 + b1 + OffsetPaperMm * sc;
                        XYZ p0 = alongX ? W(lo, cpos) : W(cpos, lo), p1 = alongX ? W(hi, cpos) : W(cpos, hi);
                        try
                        {
                            Dimension dim = doc.Create.NewDimension(view, Line.CreateBound(p0, p1), ra, dt);
                            if (dim != null) { made++; BbAnnoStore.Append(view, new Element[] { dim }); }
                        }
                        catch { }
                    }
                }
            }
            if (made > 0) notes?.Add("«" + view.Name + "»: нүхний байрлалын хэмжээс " + made + ".");
            return made;
        }

        static Reference FaceAt(List<PlanarFace> faces, XYZ d, XYZ e, double at, double b0, double b1, Func<double, double, XYZ> W)
        {
            foreach (PlanarFace pf in faces)
            {
                if (Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(d)) - 1) > 0.01) continue;
                double pos = Mm((pf.Origin - XYZ.Zero).DotProduct(d));
                if (Math.Abs(pos - at) > 2) continue;
                // хөндлөн муж
                BoundingBoxUV bb = pf.GetBoundingBox();
                XYZ q0 = pf.Evaluate(bb.Min), q1 = pf.Evaluate(bb.Max);
                double e0 = Math.Min(Mm(q0.DotProduct(e)), Mm(q1.DotProduct(e))), e1 = Math.Max(Mm(q0.DotProduct(e)), Mm(q1.DotProduct(e)));
                if (e1 < b0 + 5 || e0 > b1 - 5) continue;
                return pf.Reference;
            }
            return null;
        }
    }
}
