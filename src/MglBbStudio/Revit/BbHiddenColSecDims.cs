using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.Infra;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Далд баганын (Г / Т / + огтлол) хөндлөн огтлолын хэмжээс — хөдөлгүүр ийм огтлолд «ManyStirrups, HostFaceAmbiguous» гэж хоосон төлөвлөгөө
    /// буцаадаг (B блок, «AI суралц» 2026-11-22).  Дээд ба баруун талд бетоны бүх ирмэг (гарын хил) + огтлолыг дайрсан тэнхлэгийн гинж (инженерийн
    /// «ОГТЛОЛ 1-1» шиг), гадна талд нийт хэмжээ.  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbHiddenColSecDims
    {
        sealed class FaceInfo { public XYZ N, O, A, B; public Reference Ref; }

        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        /// <summary>Эхний гинж огтлолоос (цаасан мм), гинж хоорондын зай.</summary>
        public static double FirstPaperMm = 8, PitchPaperMm = 7;

        public static int Apply(Document doc, View view, Element host, string dimTypeName, List<string> notes, bool? preferRight = null)
        {
            if (!(host is FamilyInstance fi) || Math.Abs(view.ViewDirection.Z) < 0.9) return 0;
            DimensionType dt = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .FirstOrDefault(x => x.Name == dimTypeName && x.StyleType == DimensionStyleType.Linear)
                ?? new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(x => x.StyleType == DimensionStyleType.Linear);
            XYZ R = view.RightDirection, U = view.UpDirection;
            double z = view.Origin.Z;
            // Огтлолын хавтгайг дайрсан босоо нүүрүүд (лавлагаатай)
            var faces = new List<FaceInfo>();
            Action<GeometryElement> walk = null;
            walk = ge =>
            {
                foreach (GeometryObject go in ge)
                {
                    if (go is GeometryInstance gi) walk(gi.GetInstanceGeometry());
                    else if (go is Solid so && so.Volume > 1e-6)
                        foreach (Face fc in so.Faces)
                            if (fc is PlanarFace pf && Math.Abs(pf.FaceNormal.Z) < 0.01 && pf.Reference != null)
                            {
                                BoundingBoxUV bb = pf.GetBoundingBox();
                                double z0 = Math.Min(pf.Evaluate(bb.Min).Z, pf.Evaluate(bb.Max).Z), z1 = Math.Max(pf.Evaluate(bb.Min).Z, pf.Evaluate(bb.Max).Z);
                                // Хэмжээс үүсгэсний дараа загвар шинэчлэгдэж PlanarFace хүчингүй болдог (SEHException — Revit унах эрсдэлтэй) — өгөгдлийг одоо хуулна.
                                if (z0 <= z + 1e-6 && z1 >= z - 1e-6) faces.Add(new FaceInfo { N = pf.FaceNormal, O = pf.Origin, A = pf.Evaluate(bb.Min), B = pf.Evaluate(bb.Max), Ref = pf.Reference });
                            }
                }
            };
            GeometryElement g = fi.get_Geometry(new Options { ComputeReferences = true, View = view });
            if (g == null) return 0;
            walk(g);
            if (faces.Count < 4) return 0;
            double sc = Math.Max(1, view.Scale);
            int made = 0;
            var created = new List<Element>();
            // нүүрийн хүрээ (R, U) — гинжний байрлалд
            double rMax = double.MinValue, uMax = double.MinValue, rMin = double.MaxValue, uMin = double.MaxValue;
            foreach (FaceInfo pf in faces)
                foreach (XYZ q in new[] { pf.A, pf.B })
                {
                    rMax = Math.Max(rMax, q.DotProduct(R)); rMin = Math.Min(rMin, q.DotProduct(R));
                    uMax = Math.Max(uMax, q.DotProduct(U)); uMin = Math.Min(uMin, q.DotProduct(U));
                }
            var grids = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>().Where(gg => gg.Curve is Line).ToList();
            // Шошго цөөн тал руу хэмжээс (инженер: хэмжээс дээд / баруун, шошго зүүн) — шошготой давхцахгүй.
            var heads = new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>().Select(t => { try { return t.TagHeadPosition; } catch { return null; } }).Where(q => q != null).ToList();
            int rightTags = heads.Count(q => q.DotProduct(R) > rMax), leftTags = heads.Count(q => q.DotProduct(R) < rMin);
            int upTags = heads.Count(q => q.DotProduct(U) > uMax), downTags = heads.Count(q => q.DotProduct(U) < uMin);
            bool vRight = heads.Count == 0 && preferRight.HasValue ? preferRight.Value : rightTags <= leftTags, hTop = upTags <= downTags;
            foreach (bool horiz in new[] { true, false })
            {
                XYZ d = horiz ? R : U;           // хэмжих чиг
                // нүүр: хэвийн нь d-тэй зэрэгцээ; байрлалаар нэг нэгээр (давхардлыг хасна)
                var refs = new SortedDictionary<double, Reference>();
                foreach (FaceInfo pf in faces)
                {
                    if (Math.Abs(Math.Abs(pf.N.DotProduct(d)) - 1) > 0.01) continue;
                    double pos = Math.Round(Mm(pf.O.DotProduct(d)), 1);
                    if (!refs.Keys.Any(k => Math.Abs(k - pos) < 1)) refs[pos] = pf.Ref;
                }
                if (refs.Count < 2) continue;
                double lo = refs.Keys.First(), hi = refs.Keys.Last();
                // огтлолыг дайрсан тэнхлэг (d-д перпендикуляр, бетоны хүрээнд)
                var gref = new SortedDictionary<double, Reference>();
                foreach (Grid gr in grids)
                {
                    Line gl = (Line)gr.Curve;
                    if (Math.Abs(gl.Direction.DotProduct(d)) > 0.01) continue;
                    double pos = Math.Round(Mm(gl.Origin.DotProduct(d)), 1);
                    if (pos > lo - 1 && pos < hi + 1 && !refs.Keys.Any(k => Math.Abs(k - pos) < 1)) gref[pos] = new Reference(gr);
                }
                XYZ across = horiz ? U : R;
                double sgn = horiz ? (hTop ? 1 : -1) : (vRight ? 1 : -1);
                double edge = horiz ? (hTop ? uMax : uMin) : (vRight ? rMax : rMin);
                Func<double, double, XYZ> W = (alongFt, acrossFt) => { XYZ q = d * alongFt + across * acrossFt; return new XYZ(q.X, q.Y, z); };
                int level = 0;
                Func<double> Off = () => Ft((FirstPaperMm + PitchPaperMm * level++) * sc);
                // 0) Огтлолд хамгийн ойр: «ирмэг | савааны төвүүд | ирмэг» (B блок p.54: «30 | 190 | 50 | 150 | 120 | 30»).  Утгыг шалгана — буруу бол буцаана.
                bool barChain = false;
                if (view is ViewSection vs)
                {
                    try
                    {
                        var bars = BbBarChain.ProjectedBarRefs(doc, vs, host, d).Where(kv => Mm(kv.Key) > lo + 1 && Mm(kv.Key) < hi - 1).ToList();
                        if (bars.Count > 0)
                        {
                            var pts = new List<KeyValuePair<double, Reference>> { new KeyValuePair<double, Reference>(Ft(lo), refs[lo]) };
                            pts.AddRange(bars);
                            pts.Add(new KeyValuePair<double, Reference>(Ft(hi), refs[hi]));
                            var rb = new ReferenceArray();
                            foreach (var kv in pts) rb.Append(kv.Value);
                            using (var st = new SubTransaction(doc))
                            {
                                st.Start();
                                double o0 = Ft(FirstPaperMm * sc);
                                Dimension db = doc.Create.NewDimension(view, Line.CreateBound(W(Ft(lo), edge + sgn * o0), W(Ft(hi), edge + sgn * o0)), rb, dt);
                                bool ok = db != null;
                                if (ok)
                                {
                                    doc.Regenerate();
                                    ok = db.Segments != null && db.Segments.Size == pts.Count - 1;
                                    for (int i = 0; ok && i < pts.Count - 1; i++)
                                        ok = Math.Abs((db.Segments.get_Item(i).Value ?? 0) - (pts[i + 1].Key - pts[i].Key)) < Ft(1);
                                }
                                if (ok) { st.Commit(); created.Add(db); made++; barChain = true; level++; }
                                else { st.RollBack(); notes?.Add("«" + view.Name + "»: савааны гинжийн утга таарсангүй — бетоны гинж л."); }
                            }
                        }
                    }
                    catch (Exception ex) { notes?.Add("«" + view.Name + "»: савааны гинж — " + ex.Message.Split('\n')[0]); }
                }
                try
                {
                    // 1) бетоны ирмэг + тэнхлэгийн гинж (хоёр л цэгтэй бол энэ нь нийт хэмжээ)
                    var ra = new ReferenceArray();
                    foreach (var kv in refs.Concat(gref).OrderBy(x => x.Key)) ra.Append(kv.Value);
                    double o1 = Off();
                    Dimension dm = doc.Create.NewDimension(view, Line.CreateBound(W(Ft(lo), edge + sgn * o1), W(Ft(hi), edge + sgn * o1)), ra, dt);
                    if (dm != null) { created.Add(dm); made++; }
                    // 2) нийт хэмжээ — савааны гинжгүй, бетоны гинж олон хэсэгтэй үед (инженерийн хоёр гинжээс илүүг нэмэхгүй)
                    if (!barChain && refs.Count + gref.Count > 2)
                    {
                        var ro = new ReferenceArray();
                        ro.Append(refs[lo]); ro.Append(refs[hi]);
                        double o2 = Off();
                        Dimension dt2 = doc.Create.NewDimension(view, Line.CreateBound(W(Ft(lo), edge + sgn * o2), W(Ft(hi), edge + sgn * o2)), ro, dt);
                        if (dt2 != null) { created.Add(dt2); made++; }
                    }
                }
                catch (Exception ex) { notes?.Add("«" + view.Name + "»: хэмжээс — " + ex.Message); }
            }
            if (created.Count > 0) BbAnnoStore.Append(view, created);
            return made;
        }
    }
}
