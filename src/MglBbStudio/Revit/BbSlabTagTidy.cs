using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Энгийн каркасын хучилтын арматурчлалын төлөвлөгөөнд MRA шошгыг цэгцлэх (<see cref="BbTagTidy"/>): саад = энэ харагдацад ЗУРАГДСАН арматурын
    /// ширхэг, бүх MRA-ийн хэмжээсийн шугам, тэнхлэг.  ⚠️ Нээлттэй Transaction ДОТОР, <see cref="BbMraElbows"/>-ийн ДАРАА.
    /// </summary>
    internal static class BbSlabTagTidy
    {
        public static int Apply(Document doc, View view, IEnumerable<ElementId> mraIds, BbPlateStandard ps, out int clash)
        {
            clash = 0;
            double sc = Math.Max(1, view.Scale), k = 304.8 / sc;
            XYZ o = view.Origin, rt = view.RightDirection, up = view.UpDirection;
            Func<XYZ, double> U = p => (p - o).DotProduct(rt) * k, V = p => (p - o).DotProduct(up) * k;
            var tags = new List<BbTidyTag>();
            var its = new List<IndependentTag>();
            var obstacles = new List<BbTidySeg>();
            foreach (ElementId id in mraIds.Distinct())
            {
                try
                {
                    if (!(doc.GetElement(id) is MultiReferenceAnnotation m)) continue;
                    var t = doc.GetElement(m.TagId) as IndependentTag;
                    var d = doc.GetElement(m.DimensionId) as Dimension;
                    if (t == null || d == null || !(d.Curve is Line dl)) continue;
                    XYZ dir = dl.Direction;
                    XYZ a, b;
                    if (d.NumberOfSegments == 0) { double h = (d.Value ?? 0) / 2; a = d.Origin - dir * h; b = d.Origin + dir * h; }
                    else
                    {
                        DimensionSegment s0 = d.Segments.get_Item(0), s1 = d.Segments.get_Item(d.NumberOfSegments - 1);
                        a = s0.Origin - dir * ((s0.Value ?? 0) / 2); b = s1.Origin + dir * ((s1.Value ?? 0) / 2);
                    }
                    bool horiz = Math.Abs(dir.DotProduct(rt)) > 0.99, vert = Math.Abs(dir.DotProduct(up)) > 0.99;
                    // Хэмжээсийн шугам (хазгай ч гэсэн) бусдад саад.
                    obstacles.Add(new BbTidySeg { X0 = U(a), Y0 = V(a), X1 = U(b), Y1 = V(b), Weight = 40, Owner = horiz || vert ? tags.Count : -1 });
                    if (!horiz && !vert) continue;
                    tags.Add(vert ? new BbTidyTag { Vertical = true, C = U(a), A = V(a), B = V(b) } : new BbTidyTag { Vertical = false, C = V(a), A = U(a), B = U(b) });
                    its.Add(t);
                }
                catch { }
            }
            if (tags.Count == 0) return 0;

            // Бичвэрийн хайрцаг: хөтлөгчийг түр унтрааж хэмжинэ.
            foreach (IndependentTag t in its) { try { t.HasLeader = false; } catch { } }
            doc.Regenerate();
            for (int i = 0; i < its.Count; i++)
            {
                try
                {
                    BoundingBoxXYZ bb = its[i].get_BoundingBox(view);
                    if (bb == null) continue;
                    double u0 = double.MaxValue, u1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
                    foreach (XYZ p in new[] { bb.Min, bb.Max, new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z) })
                    {
                        XYZ w = bb.Transform == null ? p : bb.Transform.OfPoint(p);
                        u0 = Math.Min(u0, U(w)); u1 = Math.Max(u1, U(w)); v0 = Math.Min(v0, V(w)); v1 = Math.Max(v1, V(w));
                    }
                    XYZ head = its[i].TagHeadPosition;
                    tags[i].W = u1 - u0; tags[i].H = v1 - v0; tags[i].Hx = U(head) - u0; tags[i].Hy = V(head) - v0;
                    // Хөтлөгчийг унтраасан ч хүрээ хуучин хөтлөгчийн уртыг агуулж үлддэг (хэмжсэн: толгойноос зүүн тийш 12 мм) — шошгоны бодит эхлэл
                    // толгойноос ≈ 1.5 мм зүүн (дугуйн ирмэг), төгсгөл найдвартай.
                    if (tags[i].Hx > 1.5) { tags[i].W -= tags[i].Hx - 1.5; tags[i].Hx = 1.5; }
                }
                catch { }
            }
            foreach (IndependentTag t in its) { try { t.HasLeader = true; } catch { } }
            doc.Regenerate();

            // Зурагдсан арматур: нуугдаагүй ширхгүүд (Middle = нэг).
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    int n = r.NumberOfBarPositions;
                    // Аль ширхэг зурагдсан: Middle = дунд (тэгш тоонд хоёр дундыг хоёуланг нь саад гэж авна), First / Last, бусад = эхний 3 нуугдаагүй.
                    var idx = new List<int>();
                    RebarPresentationMode pm = RebarPresentationMode.All;
                    try { pm = r.GetPresentationMode(view); } catch { }
                    if (n < 2) idx.Add(0);
                    else if (pm == RebarPresentationMode.Middle) { idx.Add(n / 2); if (n % 2 == 0) idx.Add(n / 2 - 1); }
                    else if (pm == RebarPresentationMode.FirstLast) { idx.Add(0); idx.Add(n - 1); }
                    else for (int i = 0; i < n && idx.Count < 3; i++) { if (!r.IsBarHidden(view, i)) idx.Add(i); }
                    foreach (int i in idx)
                    {
                        foreach (Curve c in r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i))
                        {
                            XYZ p = c.GetEndPoint(0), q = c.GetEndPoint(1);
                            if (Math.Abs(U(p) - U(q)) + Math.Abs(V(p) - V(q)) < 0.3) continue;      // босоо хөл
                            obstacles.Add(new BbTidySeg { X0 = U(p), Y0 = V(p), X1 = U(q), Y1 = V(q), Weight = 100 });
                        }
                    }
                }
                catch { }
            }
            foreach (Grid g in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>())
            {
                try
                {
                    if (!(g.Curve is Line gl)) continue;
                    XYZ p = gl.GetEndPoint(0), q = gl.GetEndPoint(1);
                    obstacles.Add(new BbTidySeg { X0 = U(p), Y0 = V(p), X1 = U(q), Y1 = V(q), Weight = 12 });
                }
                catch { }
            }

            var use = Enumerable.Range(0, tags.Count).Where(i => tags[i].W > 0 && tags[i].H > 0).ToList();
            var sub = use.Select(i => tags[i]).ToList();
            // Саадын эзэмшигчийн индексийг дэд жагсаалтын индекс рүү.
            var map = new Dictionary<int, int>();
            for (int j = 0; j < use.Count; j++) map[use[j]] = j;
            foreach (BbTidySeg s in obstacles) if (s.Owner >= 0) s.Owner = map.TryGetValue(s.Owner, out int j2) ? j2 : -1;
            clash = BbTagTidy.Solve(sub, obstacles, ps.FrameSlabTagGapPaperMm, ps.FrameSlabTagRisePaperMm, ps.MraElbowLeftPaperMm);
            int done = 0;
            for (int j = 0; j < use.Count; j++)
            {
                IndependentTag t = its[use[j]];
                BbTidyTag g = sub[j];
                try
                {
                    XYZ cur = t.TagHeadPosition;
                    XYZ head = cur + rt * ((g.HeadU - U(cur)) / k) + up * ((g.HeadV - V(cur)) / k);
                    t.TagHeadPosition = head;
                    if (g.HasElbow)
                    {
                        IList<Reference> refs = t.GetTaggedReferences();
                        if (refs != null && refs.Count > 0) t.SetLeaderElbow(refs[0], head + rt * ((g.ElbowU - g.HeadU) / k) + up * ((g.ElbowV - g.HeadV) / k));
                    }
                    done++;
                }
                catch { }
            }
            if (done > 0) doc.Regenerate();
            return done;
        }
    }
}
