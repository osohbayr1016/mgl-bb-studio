using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын огтлолд (хэвтээ 1-1, босоо 2-2 …) ЗУЗААНЫ гинж «нүүр | савааны төвүүд | нүүр» — B блок ЦХ-1 6-1 («25|125|125|25», «25|150|150|25»;
    /// dalai-23 2026-11-24), Мандала «40|170|40».  Хэвтээ огтлолд гинж ханын баруун үзүүрийн цаана босоо, босоо огтлолд доор хэвтээ.  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbWallSecDims
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }
        public static double OffsetPaperMm = 8;
        /// <summary>Захын хэсэгт цэвэр хамгаалалт (савааны гадаргуу хүртэл) бичих — B блок 6-1 «25».</summary>
        public static bool ClearCover = true;

        public static int Thickness(Document doc, ViewSection view, IList<Element> hosts, DimensionType dt, List<string> notes)
        {
            Wall w0 = hosts.OfType<Wall>().FirstOrDefault();
            if (w0 == null || !((w0.Location as LocationCurve)?.Curve is Line wl)) return 0;
            XYZ n = new XYZ(-wl.Direction.Y, wl.Direction.X, 0).Normalize();
            XYZ R = view.RightDirection, U = view.UpDirection, vd = view.ViewDirection, o = view.Origin;
            // Зузааны чиг харагдацад: R эсвэл U-тэй зэрэгцээ.
            XYZ d = Math.Abs(R.DotProduct(n)) > 0.99 ? R : Math.Abs(U.DotProduct(n)) > 0.99 ? U : null;
            if (d == null) return 0;
            XYZ across = d.IsAlmostEqualTo(R) ? U : R;
            bool plan = Math.Abs(vd.Z) > 0.9;
            // Огтлолын хавтгайг дайрсан, хэвийн нь d-тэй зэрэгцээ ханын нүүрүүд (тогтвортой лавлагаагаар).
            var faces = new SortedDictionary<double, string>();
            double acrossLo = double.MaxValue, acrossHi = double.MinValue;
            foreach (Wall w in hosts.OfType<Wall>())
            {
                GeometryElement ge;
                try { ge = w.get_Geometry(new Options { ComputeReferences = true, View = view }); } catch { continue; }
                if (ge == null) continue;
                foreach (GeometryObject go in ge)
                {
                    if (!(go is Solid so) || so.Volume < 1e-6) continue;
                    foreach (Face fc in so.Faces)
                    {
                        if (!(fc is PlanarFace pf) || pf.Reference == null || Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(d)) - 1) > 0.01) continue;
                        BoundingBoxUV bb = pf.GetBoundingBox();
                        XYZ a = pf.Evaluate(bb.Min), b = pf.Evaluate(bb.Max);
                        double s0 = (a - o).DotProduct(vd), s1 = (b - o).DotProduct(vd);
                        if (Math.Min(s0, s1) > 1e-3 || Math.Max(s0, s1) < -1e-3) continue;       // огтлолын хавтгайг дайрахгүй
                        double pos = Math.Round(Mm((pf.Origin - o).DotProduct(d)), 1);
                        string stab;
                        try { stab = pf.Reference.ConvertToStableRepresentation(doc); } catch { continue; }
                        if (!faces.Keys.Any(k => Math.Abs(k - pos) < 1)) faces[pos] = stab;
                        foreach (XYZ q in new[] { a, b }) { double t = (q - o).DotProduct(across); acrossLo = Math.Min(acrossLo, t); acrossHi = Math.Max(acrossHi, t); }
                    }
                }
            }
            if (faces.Count < 2) return 0;
            double lo = faces.Keys.First(), hi = faces.Keys.Last();
            if (hi - lo > 1000) { lo = faces.Keys.First(); hi = faces.Keys.Where(k => k - lo <= 1000).Last(); }      // нэг ханын зузаан
            var bars = new SortedDictionary<double, Reference>();
            foreach (Element h in hosts)
                try
                {
                    foreach (var kv in BbBarChain.ProjectedBarRefs(doc, view, h, d))
                    {
                        double pm = Mm(kv.Key - o.DotProduct(d));
                        if (pm > lo + 5 && pm < hi - 5 && !bars.Keys.Any(k => Math.Abs(k - pm) < 15)) bars[pm] = kv.Value;
                    }
                }
                catch { }
            if (bars.Count == 0) { notes?.Add("«" + view.Name + "»: зузааны гинж — огтлолд тасарсан саваа олдсонгүй."); return 0; }
            var pos2 = new List<double> { lo };
            pos2.AddRange(bars.Keys);
            pos2.Add(hi);
            var ra = new ReferenceArray();
            ra.Append(Reference.ParseFromStableRepresentation(doc, faces[lo]));
            foreach (Reference r in bars.Values) ra.Append(r);
            ra.Append(Reference.ParseFromStableRepresentation(doc, faces[hi]));
            double sc = Math.Max(1, view.Scale);
            // Байрлал: хэвтээ огтлолд ханын баруун (across их) захаас цааш, босоо огтлолд доод (across бага) захаас доош.
            double at = plan ? acrossHi + Ft(OffsetPaperMm * sc) : acrossLo - Ft(OffsetPaperMm * sc);
            XYZ p0 = o + d * Ft(lo) + across * at, p1 = o + d * Ft(hi) + across * at;
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    Dimension dm = dt != null ? doc.Create.NewDimension(view, Line.CreateBound(p0, p1), ra, dt) : doc.Create.NewDimension(view, Line.CreateBound(p0, p1), ra);
                    doc.Regenerate();
                    double total = Mm(dm.Segments != null && dm.Segments.Size > 0 ? Enumerable.Range(0, dm.Segments.Size).Sum(i => dm.Segments.get_Item(i).Value ?? 0) : dm.Value ?? 0);
                    if (dm == null || Math.Abs(total - (hi - lo)) > 2) { st.RollBack(); notes?.Add("«" + view.Name + "»: зузааны гинжийн утга таарсангүй (" + total.ToString("0") + " ≠ " + (hi - lo).ToString("0") + ")."); return 0; }
                    st.Commit();
                    // Захын хэсэг = цэвэр хамгаалалт (нүүр ↔ савааны гадаргуу): инженер «25|150|150|25» гэж бичдэг (B блок 6-1; хэмжээс тэнхлэгт «31|238|31»).
                    // Дунд хэсгүүд нийлбэрээ хадгална (захын d/2-ыг дотор талын хэсэгт нэмнэ).
                    if (ClearCover && dm.Segments != null && dm.Segments.Size >= 2)
                    {
                        try
                        {
                            var ds = bars.Values.Select(r => BbGeom.ToMm((doc.GetElement(r.ElementId) as Autodesk.Revit.DB.Structure.Rebar) is Autodesk.Revit.DB.Structure.Rebar rb
                                ? ((doc.GetElement(rb.GetTypeId()) as Autodesk.Revit.DB.Structure.RebarBarType)?.BarModelDiameter ?? 0) : 0)).ToList();
                            int nseg = dm.Segments.Size;
                            var vals = Enumerable.Range(0, nseg).Select(i => Mm(dm.Segments.get_Item(i).Value ?? 0)).ToList();
                            double h0 = ds.First() / 2, h1 = ds.Last() / 2;
                            if (h0 > 0 && h1 > 0)
                            {
                                vals[0] -= h0; vals[nseg - 1] -= h1;
                                if (nseg == 2) { }     // ганц саваа: хоёр тал хамгаалалт л
                                else { vals[1] += h0; vals[nseg - 2] += h1; }
                                for (int i = 0; i < nseg; i++) dm.Segments.get_Item(i).ValueOverride = Math.Round(vals[i]).ToString("0");
                            }
                        }
                        catch { }
                    }
                    return 1;
                }
                catch (Exception ex) { st.RollBack(); notes?.Add("«" + view.Name + "»: зузааны гинж — " + ex.Message.Split('\n')[0]); return 0; }
            }
        }
    }
}
