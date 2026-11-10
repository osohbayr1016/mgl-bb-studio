using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using RevitMcpAddin.Reinforcement;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилтын MRA-г арматурын УРТЫН ДУНД (GATEWAY A 7-10: инженер MRA-г булангийн дунд тавьдаг; хөдөлгүүр ширхгийн үзүүрийн ойр тавьж
    /// MRA-ууд тэнхлэгийн дагуу бөөгнөрдөг байв — 2026-11-09 харьцуулалт).  Хэмжээсийн шугамыг арматурын чиглэлээр зөөнө — шошго дагана.
    /// ⚠️ Нээлттэй Transaction ДОТОР, <see cref="BbMraElbows"/>-оос ӨМНӨ.
    /// </summary>
    internal static class BbPlateMraMid
    {
        /// <summary>Арматурын уртын хэдэн хувьд (0.2–0.8).  0.5 биш (0.4) — хөндлөн чиглэлийн MRA-ийн шошго яг дунд өндөрт суудаг тул давхцахгүй.</summary>
        private static double At(BbPlateStandard ps) { return Math.Max(0.2, Math.Min(0.8, ps.SlabMraAlong)); }

        /// <summary>
        /// Хөдөлгүүрийн тавьж ЧАДААГҮЙ олонлогт (муруй ирмэгийн ХАЗГАЙ арматур: «references … must be perpendicular to the dimension line») MRA-г
        /// хэмжээсийн шугамыг арматурт ПЕРПЕНДИКУЛЯР болгож дахин тавина.  ⚠️ Нээлттэй Transaction ДОТОР.  Амжилттай болсон алдааны мөрийг
        /// <paramref name="failures"/>-аас хасна.  Үүсгэсэн MRA-ийн id-ууд <paramref name="created"/>-д нэмэгдэнэ.
        /// </summary>
        public static int Retry(Document doc, View view, List<string> failures, ElementId mraTypeId, DimensionType dimType, BbPlateStandard ps,
            List<ElementId> created, List<string> notes)
        {
            if (!ps.SlabMraSkewRetry || failures == null || failures.Count == 0) return 0;
            if (mraTypeId == null || !(doc.GetElement(mraTypeId) is MultiReferenceAnnotationType type)) return 0;
            double sc = Math.Max(1, view.Scale);
            XYZ vd = view.ViewDirection, rt = view.RightDirection, up = view.UpDirection;
            var dt = doc.GetElement(type.DimensionStyleId) as DimensionType;
            int made = 0;
            foreach (string f in failures.ToList())
            {
                const string head = "MRA (арматур ";
                if (!f.StartsWith(head, StringComparison.Ordinal) || f.IndexOf("perpendicular", StringComparison.OrdinalIgnoreCase) < 0) continue;
                int e = f.IndexOf(')', head.Length);
                if (e < 0 || !long.TryParse(f.Substring(head.Length, e - head.Length), out long rid)) continue;
                if (!(doc.GetElement(new ElementId(rid)) is Rebar rb)) continue;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        int k = Math.Max(0, rb.NumberOfBarPositions / 2);
                        Line bar = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k)
                            .OfType<Line>().OrderByDescending(l => l.Length).FirstOrDefault();
                        if (bar == null) { st.RollBack(); continue; }
                        // Арматурын чиглэл харагдацын хавтгайд; хэмжээсийн шугам түүнд перпендикуляр.
                        XYZ b = bar.Direction - vd * bar.Direction.DotProduct(vd);
                        if (b.GetLength() < 1e-6) { st.RollBack(); continue; }
                        b = b.Normalize();
                        XYZ dir = vd.CrossProduct(b).Normalize();
                        if (dir.DotProduct(rt) < -1e-6 || (Math.Abs(dir.DotProduct(rt)) < 1e-6 && dir.DotProduct(up) < 0)) dir = dir.Negate();
                        XYZ p0 = bar.GetEndPoint(0), p1 = bar.GetEndPoint(1);
                        XYZ origin = p0 + (p1 - p0) * At(ps);
                        XYZ tagAt = origin + up * BbGeom.Ft(Math.Max(1, ps.MraTagGapPaperMm) * sc) + rt * BbGeom.Ft(6 * sc);
                        var opt = new MultiReferenceAnnotationOptions(type)
                        {
                            DimensionStyleType = dt != null ? dt.StyleType : DimensionStyleType.Linear,
                            DimensionLineOrigin = origin,
                            DimensionLineDirection = dir,
                            DimensionPlaneNormal = vd,
                            TagHeadPosition = tagAt,
                            TagHasLeader = true,
                        };
                        opt.SetElementsToDimension(new List<ElementId> { rb.Id });
                        MultiReferenceAnnotation mra = MultiReferenceAnnotation.Create(doc, view.Id, opt);
                        if (mra == null) { st.RollBack(); continue; }
                        if (dimType != null) RfElevationService.ApplyMraDimensionType(doc, mra, dimType, rid, notes);
                        st.Commit();
                        created.Add(mra.Id);
                        failures.Remove(f);
                        made++;
                    }
                    catch { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); }
                }
            }
            return made;
        }

        /// <summary>Зөөсөн MRA-ийн тоо.</summary>
        public static int Apply(Document doc, View view, IEnumerable<ElementId> mraIds, BbPlateStandard ps)
        {
            if (!ps.SlabMraAtBarMid) return 0;
            double sc = Math.Max(1, view.Scale);
            double tol = BbGeom.Ft(2 * sc);
            XYZ vd = view.ViewDirection;
            int moved = 0;
            foreach (ElementId id in mraIds.ToList())
            {
                try
                {
                    if (!(doc.GetElement(id) is MultiReferenceAnnotation m)) continue;
                    var d = doc.GetElement(m.DimensionId) as Dimension;
                    if (d == null || !(d.Curve is Line dl)) continue;
                    // Арматурын чиглэл = харагдацын хавтгайд хэмжээсийн шугамд перпендикуляр.
                    XYZ n = vd.CrossProduct(dl.Direction);
                    if (n.GetLength() < 1e-6) continue;
                    n = n.Normalize();
                    double lo = double.MaxValue, hi = double.MinValue;
                    foreach (Reference rf in d.References)
                    {
                        if (!(doc.GetElement(rf.ElementId) is Rebar rb)) continue;
                        int k = Math.Max(0, rb.NumberOfBarPositions / 2);
                        foreach (Curve c in rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k))
                            foreach (XYZ p in c.Tessellate())
                            {
                                double v = p.DotProduct(n);
                                lo = Math.Min(lo, v); hi = Math.Max(hi, v);
                            }
                    }
                    if (hi <= lo) continue;
                    XYZ on = dl.IsBound ? dl.Evaluate(0.5, true) : dl.Origin;
                    double delta = lo + (hi - lo) * At(ps) - on.DotProduct(n);
                    if (Math.Abs(delta) < tol) continue;
                    XYZ by = n * delta;
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            ElementTransformUtils.MoveElement(doc, id, by);
                            st.Commit();
                            moved++;
                        }
                        catch { st.RollBack(); }
                    }
                }
                catch { }
            }
            if (moved > 0) doc.Regenerate();
            return moved;
        }
    }
}
