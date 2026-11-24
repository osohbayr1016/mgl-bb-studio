using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын дэлгээсийг цэгцлэх (хэрэглэгчийн Б-1 гар засвараас сурсан, 2026-11-21).  Цаасны мм, гадна (баруун) ширхгээс:
    /// муфт/зангилааны гинж +20, давхрын нийт (зөвхөн түвшний лавлагаатай) хэмжээс +27, түвшний шугамын баруун үзүүр нийт хэмжээснээс +6.
    /// Муфт (MGL_Муфт detail): давхардсаныг, мөн тухайн R дээрх урд талын ширхгийн төгсгөлд таарахгүйг (ард далдлагдсан ширхгийнх) устгана.
    /// Дуудагчийн transaction дотор.
    /// </summary>
    internal static class BbColElevTidy
    {
        private const double Mm = 1 / 304.8;

        public sealed class Result { public int Dims, Levels, Couplers; }

        public static Result Apply(Document doc, View view, IList<Element> hosts, bool couplers = true)
        {
            var res = new Result();
            if (view == null || hosts == null || hosts.Count == 0) return res;
            BbFrame f = BbFrame.Of(view);
            double paper = Math.Max(1, view.Scale) * Mm;
            double face = double.MinValue, left = double.MaxValue;
            foreach (Element h in hosts)
            {
                if (BbBeamRebarGen.SolidExtent(h, f, out XYZ a, out XYZ b)) { face = Math.Max(face, b.X); left = Math.Min(left, a.X); }
            }
            if (face == double.MinValue) return res;

            // Харагдах гол ширхгүүд (урд талынх R бүрт) — төгсгөлүүдтэй.
            var legs = new List<(double R, double V, double Bot, double Top)>();
            foreach (Rebar rb in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (rb.IsHidden(view)) continue;
                    if (doc.GetElement(rb.GetShapeId()) is RebarShape rs && rs.RebarStyle == RebarStyle.StirrupTie) continue;
                    int n = Math.Max(1, rb.NumberOfBarPositions);
                    for (int i = 0; i < n; i++)
                    {
                        try { if (n > 1 && rb.IsBarHidden(view, i)) continue; } catch { }
                        IList<Curve> cl = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i);
                        Curve best = cl.Where(c => c is Line).OrderByDescending(c => c.Length).FirstOrDefault();
                        if (best == null) continue;
                        XYZ a = f.Local(best.GetEndPoint(0)), b = f.Local(best.GetEndPoint(1));
                        if (Math.Abs(a.X - b.X) > 2 * paper) continue;
                        legs.Add(((a.X + b.X) / 2, (a.Z + b.Z) / 2, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y)));
                    }
                }
                catch { }
            }
            var inCol = legs.Where(l => l.R > left - 1e-6 && l.R < face + 1e-6).ToList();
            double barR = inCol.Count > 0 ? inCol.Max(l => l.R) : face - 1 * paper;
            double chainR = barR + 20 * paper, totalR = barR + 27 * paper, levelEnd = totalR + 6 * paper;

            // Хэмжээс: баганын баруун талын босоо хэмжээсүүд.
            foreach (Dimension d in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>().ToList())
            {
                try
                {
                    if (d is SpotDimension || !(d.Curve is Line l) || Math.Abs(l.Direction.DotProduct(f.U)) < 0.99) continue;
                    if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, d.Id) == CheckoutStatus.OwnedByOtherUser) continue;
                    double r = f.Local(l.Origin).X;
                    if (r < face) continue;
                    bool levelsOnly = true;
                    foreach (Reference rf in d.References) if (!(doc.GetElement(rf.ElementId) is Level)) { levelsOnly = false; break; }
                    double want = levelsOnly ? totalR : chainR;
                    if (Math.Abs(want - r) < 0.3 * paper) continue;
                    ElementTransformUtils.MoveElement(doc, d.Id, f.R * (want - r));
                    res.Dims++;
                }
                catch { }
            }

            // Түвшний шугамын баруун үзүүр.
            foreach (Level lv in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Level)).Cast<Level>().ToList())
            {
                try
                {
                    // Хамтын загварт түвшинг өөр хүн эзэмшиж байвал (жишээ нь sync хийгээгүй засвар) хөндөхгүй.
                    if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, lv.Id) == CheckoutStatus.OwnedByOtherUser) continue;
                    IList<Curve> cs = lv.GetCurvesInView(DatumExtentType.ViewSpecific, view);
                    if (cs.Count == 0 || !(cs[0] is Line ln)) continue;
                    XYZ p0 = ln.GetEndPoint(0), p1 = ln.GetEndPoint(1);
                    double r0 = f.Local(p0).X, r1 = f.Local(p1).X;
                    bool firstRight = r0 > r1;
                    double rr = firstRight ? r0 : r1;
                    if (Math.Abs(rr - levelEnd) < 0.3 * paper || rr < face) continue;
                    XYZ np = (firstRight ? p0 : p1) + f.R * (levelEnd - rr);
                    Line nl = firstRight ? Line.CreateBound(np, p1) : Line.CreateBound(p0, np);
                    if (lv.GetDatumExtentTypeInView(DatumEnds.End0, view) != DatumExtentType.ViewSpecific) lv.SetDatumExtentType(DatumEnds.End0, view, DatumExtentType.ViewSpecific);
                    if (lv.GetDatumExtentTypeInView(DatumEnds.End1, view) != DatumExtentType.ViewSpecific) lv.SetDatumExtentType(DatumEnds.End1, view, DatumExtentType.ViewSpecific);
                    lv.SetCurveInView(DatumExtentType.ViewSpecific, view, nl);
                    res.Levels++;
                }
                catch { }
            }

            if (couplers)
            {
                var kept = new List<XYZ>();
                var del = new List<ElementId>();
                foreach (FamilyInstance fi in new FilteredElementCollector(doc, view.Id).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                             .Where(x => x.ViewSpecific && (x.Symbol?.FamilyName ?? "").IndexOf("Муфт", StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(x => x.Id.Value))
                {
                    if (!(fi.Location is LocationPoint lp)) continue;
                    if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, fi.Id) == CheckoutStatus.OwnedByOtherUser) { kept.Add(f.Local(lp.Point)); continue; }
                    XYZ q = f.Local(lp.Point);
                    if (kept.Any(k => Math.Abs(k.X - q.X) < 0.5 * paper && Math.Abs(k.Y - q.Y) < 0.5 * paper)) { del.Add(fi.Id); continue; }
                    // Энэ өндрийг бүрхэх, тухайн R дээрх ширхгүүдээс хамгийн урд талынх — түүний төгсгөл муфттай таарах ёстой.
                    var at = legs.Where(l => Math.Abs(l.R - q.X) < 1 * paper && q.Y > l.Bot - 2 * paper && q.Y < l.Top + 2 * paper).ToList();
                    if (at.Count > 0)
                    {
                        double vMax = at.Max(l => l.V);
                        var fr = at.Where(l => l.V > vMax - 100 * Mm).ToList();   // ижил нүүрний ширхгүүд (дээд/доод үе)
                        if (!fr.Any(l => Math.Abs(l.Bot - q.Y) < 2 * paper || Math.Abs(l.Top - q.Y) < 2 * paper)) { del.Add(fi.Id); continue; }
                    }
                    kept.Add(q);
                }
                if (del.Count > 0) { doc.Delete(del); res.Couplers = del.Count; }
            }
            return res;
        }
    }
}
