using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилтын доод / дээд үеийн төлөвлөгөөнд торны алхмын гинж «150x24=3600» — B блокийн инженерийн 7-2 / 7-3 (p.154, p.155): харагдацад босоо
    /// саваа — хучилтын ДООД ирмэгийн доор, хэвтээ саваа — тэнхлэгийн гинжтэй нэг талд (зүүн), алгасал бүрээр нэг олонлог.  Тэнхлэгийн гинжийн
    /// (12 / 20 мм) ДОТОР, хучилтын ирмэгээс <see cref="EdgePaperMm"/> мм.  Хэв маягийн сонголт <c>plate.SlabSpacingChains</c> (анхдагч унтраалттай).
    /// Лавлагаа: олонлогийн MRA-ийн хэмжээсийн лавлагаа (савааны тогтвортой лавлагаа хэмжээсийг савааны дагуу эргүүлдэг — ханын
    /// <see cref="BbWallOpeningDims"/>-д хэмжсэн), утга нь эхний ↔ сүүлийн савааны зайтай таарсан хосыг авна.  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbSlabSpacingChains
    {
        internal static double EdgePaperMm = 5;

        private sealed class Set { public Rebar Rb; public bool Vert; public int N; public double Lo, Hi, Z; }

        public static int Apply(Document doc, View view, IList<Element> hosts, DimensionType dt, List<string> notes)
        {
            XYZ rt = view.RightDirection, up = view.UpDirection, o = view.Origin;
            double sc = Math.Max(1, view.Scale);
            double r0 = double.MaxValue, u0 = double.MaxValue;
            foreach (Element h in hosts)
            {
                BoundingBoxXYZ b = h.get_BoundingBox(null);
                if (b == null) continue;
                foreach (double x in new[] { b.Min.X, b.Max.X }) foreach (double y in new[] { b.Min.Y, b.Max.Y })
                {
                    XYZ p = new XYZ(x, y, b.Min.Z) - o;
                    r0 = Math.Min(r0, p.DotProduct(rt)); u0 = Math.Min(u0, p.DotProduct(up));
                }
            }
            if (r0 == double.MaxValue) return 0;
            var hostIds = new HashSet<long>(hosts.Select(h => h.Id.Value));
            var sets = new List<Set>();
            foreach (Rebar rb in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (!hostIds.Contains(rb.GetHostId().Value) || rb.IsHidden(view)) continue;
                    int np = rb.NumberOfBarPositions;
                    if (np < 3) continue;
                    int i0 = 0, i1 = np - 1;
                    while (i0 < i1 && !rb.DoesBarExistAtPosition(i0)) i0++;
                    while (i1 > i0 && !rb.DoesBarExistAtPosition(i1)) i1--;
                    if (i1 - i0 < 2) continue;
                    Line l0 = Longest(rb, i0), l1 = Longest(rb, i1);
                    if (l0 == null || l1 == null) continue;
                    bool vert = Math.Abs(l0.Direction.DotProduct(up)) > 0.99, horiz = Math.Abs(l0.Direction.DotProduct(rt)) > 0.99;
                    if (!vert && !horiz) continue;
                    XYZ ax = vert ? rt : up;
                    XYZ m0 = l0.Evaluate(0.5, true), m1 = l1.Evaluate(0.5, true);
                    double a0 = (m0 - o).DotProduct(ax), a1 = (m1 - o).DotProduct(ax);
                    if (Math.Abs(a1 - a0) < BbGeom.Ft(250)) continue;
                    sets.Add(new Set { Rb = rb, Vert = vert, N = i1 - i0, Lo = Math.Min(a0, a1), Hi = Math.Max(a0, a1), Z = m0.Z });
                }
                catch { }
            }
            if (sets.Count == 0) return 0;
            // Олонлог бүрийн MRA-ийн хэмжээсийн лавлагаанууд.
            var mraRefs = new Dictionary<long, List<Reference>>();
            foreach (MultiReferenceAnnotation mra in new FilteredElementCollector(doc, view.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>())
            {
                try
                {
                    if (!(doc.GetElement(mra.DimensionId) is Dimension md)) continue;
                    var rl = md.References.Cast<Reference>().ToList();
                    if (rl.Count < 2) continue;
                    long rid = rl[0].ElementId.Value;
                    if (!mraRefs.ContainsKey(rid) || mraRefs[rid].Count < rl.Count) mraRefs[rid] = rl;
                }
                catch { }
            }
            int made = 0, noRef = 0, bad = 0;
            double line0 = EdgePaperMm * sc / 304.8;
            foreach (bool vert in new[] { true, false })
            {
                // Нэг эгнээ: ирмэгийн дагуу давхцалгүй олонлогууд (алгасал бүрд нэг) — урт нь эхэлж.
                double last = double.MinValue;
                foreach (Set s in sets.Where(x => x.Vert == vert).OrderBy(x => x.Lo).ThenByDescending(x => x.Hi - x.Lo))
                {
                    if (s.Lo < last + BbGeom.Ft(20)) continue;
                    if (!mraRefs.TryGetValue(s.Rb.Id.Value, out List<Reference> rs)) { noRef++; continue; }
                    double at = vert ? u0 - line0 : r0 - line0;
                    XYZ p0 = vert ? o + rt * s.Lo + up * at : o + rt * at + up * s.Lo, p1 = vert ? o + rt * s.Hi + up * at : o + rt * at + up * s.Hi;
                    p0 = new XYZ(p0.X, p0.Y, s.Z); p1 = new XYZ(p1.X, p1.Y, s.Z);
                    double want = s.Hi - s.Lo;
                    Dimension d = null;
                    int m = rs.Count - 1;
                    foreach (int[] pr in new[] { new[] { 0, m }, new[] { 0, 1 }, new[] { m - 1, m }, new[] { 1, m }, new[] { 0, m - 1 } })
                    {
                        if (pr[0] == pr[1] || pr[0] < 0 || pr[1] > m) continue;
                        var ra = new ReferenceArray();
                        ra.Append(rs[pr[0]]); ra.Append(rs[pr[1]]);
                        d = New(doc, view, Line.CreateBound(p0, p1), ra, dt);
                        if (d == null) continue;
                        if (Math.Abs((d.Value ?? 0) - want) > BbGeom.Ft(20)) { try { doc.Delete(d.Id); } catch { } d = null; continue; }
                        break;
                    }
                    if (d == null) { bad++; continue; }
                    last = s.Hi;
                    made++;
                    double total = Math.Round(want * 304.8 / 5) * 5, step = total / s.N;
                    if (Math.Abs(step - Math.Round(step)) < 0.05)
                        try { d.ValueOverride = Math.Round(step).ToString("0") + "x" + s.N + "=" + total.ToString("0"); } catch { }
                }
            }
            notes?.Add("«" + view.Name + "»: торны алхмын гинж " + made + (noRef + bad > 0 ? " (MRA-гүй " + noRef + ", тохироогүй " + bad + ")" : "") + ".");
            return made;
        }

        /// <summary>Савааны төвийн шугамын хамгийн урт шулуун хэрчим (нугалаатай савааны ч).</summary>
        private static Line Longest(Rebar rb, int i)
        {
            IList<Curve> cs = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i);
            return cs.OfType<Line>().OrderByDescending(l => l.Length).FirstOrDefault();
        }

        private static Dimension New(Document doc, View view, Line l, ReferenceArray ra, DimensionType dt)
        {
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    Dimension d = dt != null ? doc.Create.NewDimension(view, l, ra, dt) : doc.Create.NewDimension(view, l, ra);
                    if (d == null || (d.Value ?? 0) < BbGeom.Ft(20)) { st.RollBack(); return null; }
                    st.Commit();
                    return d;
                }
                catch { st.RollBack(); return null; }
            }
        }
    }
}
