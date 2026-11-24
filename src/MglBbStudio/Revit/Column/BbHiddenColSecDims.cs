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
        sealed class FaceInfo { public XYZ N, O, A, B; public string Stable; }

        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }
        static string Stab(Document doc, Reference r) { try { return r.ConvertToStableRepresentation(doc); } catch { return null; } }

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
                                if (z0 <= z + 1e-6 && z1 >= z - 1e-6) faces.Add(new FaceInfo { N = pf.FaceNormal, O = pf.Origin, A = pf.Evaluate(bb.Min), B = pf.Evaluate(bb.Max), Stable = Stab(doc, pf.Reference) });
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
                // Нүүр бүрийн лавлагааг ТОГТВОРТОЙ мөрөөр хадгална: хэмжээс үүсгэж Regenerate хийсний дараа хуучин Reference заримдаа хүчингүй болж
                // «Invalid number of references» / нэг хэсэг дутуу гинж гардаг (B блок ДБ-6 S 1, S 2, 2026-11-24).  Байрлал бүрт хэд хэдэн нүүр байж болно (нэмэх хэлбэрийн гар).
                var cand = new SortedDictionary<double, List<string>>();
                foreach (FaceInfo pf in faces)
                {
                    if (Math.Abs(Math.Abs(pf.N.DotProduct(d)) - 1) > 0.01 || string.IsNullOrEmpty(pf.Stable)) continue;
                    double pos = Math.Round(Mm(pf.O.DotProduct(d)), 1);
                    double key = cand.Keys.Where(k => Math.Abs(k - pos) < 1).Select(k => (double?)k).FirstOrDefault() ?? pos;
                    if (!cand.TryGetValue(key, out List<string> l)) cand[key] = l = new List<string>();
                    l.Add(pf.Stable);
                }
                if (cand.Count < 2) continue;
                double lo = cand.Keys.First(), hi = cand.Keys.Last();
                Func<double, int, Reference> FaceRef = (pos, alt) => { List<string> l = cand[pos]; return Reference.ParseFromStableRepresentation(doc, l[alt % l.Count]); };
                int maxAlt = cand.Values.Max(l => l.Count);
                // огтлолыг дайрсан тэнхлэг (d-д перпендикуляр, бетоны хүрээнд)
                var gpos = new SortedDictionary<double, Grid>();
                foreach (Grid gr in grids)
                {
                    Line gl = (Line)gr.Curve;
                    if (Math.Abs(gl.Direction.DotProduct(d)) > 0.01) continue;
                    double pos = Math.Round(Mm(gl.Origin.DotProduct(d)), 1);
                    if (pos > lo - 1 && pos < hi + 1 && !cand.Keys.Any(k => Math.Abs(k - pos) < 1)) gpos[pos] = gr;
                }
                XYZ across = horiz ? U : R;
                double sgn = horiz ? (hTop ? 1 : -1) : (vRight ? 1 : -1);
                double edge = horiz ? (hTop ? uMax : uMin) : (vRight ? rMax : rMin);
                Func<double, double, XYZ> W = (alongFt, acrossFt) => { XYZ q = d * alongFt + across * acrossFt; return new XYZ(q.X, q.Y, z); };
                int level = 0;
                // Нэг гинжийг дэд гүйлгээнд үүсгэж утгыг шалгана (хэсгийн тоо ба урт); буруу бол буцааж, нүүрний өөр лавлагаагаар дахин оролдоно.
                Func<List<double>, Func<int, ReferenceArray>, string, bool> Try = (posMm, build, what) =>
                {
                    string last = "";
                    double offFt = Ft((FirstPaperMm + PitchPaperMm * level) * sc);
                    for (int alt = 0; alt < Math.Max(1, maxAlt); alt++)
                    {
                        using (var st = new SubTransaction(doc))
                        {
                            st.Start();
                            Dimension dm = null;
                            try { dm = doc.Create.NewDimension(view, Line.CreateBound(W(Ft(posMm.First()), edge + sgn * offFt), W(Ft(posMm.Last()), edge + sgn * offFt)), build(alt), dt); }
                            catch (Exception ex) { last = ex.Message.Split('\n')[0]; }
                            bool ok = dm != null;
                            if (ok)
                            {
                                doc.Regenerate();
                                int n = posMm.Count - 1;
                                if (n == 1) ok = Math.Abs((dm.Value ?? 0) - Ft(posMm[1] - posMm[0])) < Ft(1);
                                else
                                {
                                    ok = dm.Segments != null && dm.Segments.Size == n;
                                    for (int i = 0; ok && i < n; i++) ok = Math.Abs((dm.Segments.get_Item(i).Value ?? 0) - Ft(posMm[i + 1] - posMm[i])) < Ft(1);
                                }
                                if (!ok)
                                    last = (dm.Segments == null || dm.Segments.Size == 0 ? Mm(dm.Value ?? 0).ToString("0")
                                               : string.Join("|", Enumerable.Range(0, dm.Segments.Size).Select(i => Mm(dm.Segments.get_Item(i).Value ?? 0).ToString("0"))))
                                           + " ≠ " + string.Join("|", Enumerable.Range(0, n).Select(i => (posMm[i + 1] - posMm[i]).ToString("0")));
                            }
                            if (ok) { st.Commit(); created.Add(dm); made++; level++; return true; }
                            st.RollBack();
                        }
                    }
                    notes?.Add("«" + view.Name + "»: " + what + " тавигдсангүй (" + last + ").");
                    return false;
                };
                // 0) Огтлолд хамгийн ойр: «ирмэг | савааны төвүүд | ирмэг» (B блок p.54: «30 | 190 | 50 | 150 | 120 | 30»).
                bool barChain = false;
                if (view is ViewSection vs)
                {
                    try
                    {
                        var bars = BbBarChain.ProjectedBarRefs(doc, vs, host, d).Where(kv => Mm(kv.Key) > lo + 1 && Mm(kv.Key) < hi - 1)
                            .Select(kv => new KeyValuePair<double, string>(Mm(kv.Key), Stab(doc, kv.Value))).Where(kv => kv.Value != null).ToList();
                        if (bars.Count > 0)
                        {
                            var pos = new List<double> { lo };
                            pos.AddRange(bars.Select(b => b.Key));
                            pos.Add(hi);
                            barChain = Try(pos, alt =>
                            {
                                var rb = new ReferenceArray();
                                rb.Append(FaceRef(lo, alt));
                                foreach (var b in bars) rb.Append(Reference.ParseFromStableRepresentation(doc, b.Value));
                                rb.Append(FaceRef(hi, alt));
                                return rb;
                            }, "савааны гинж");
                        }
                    }
                    catch (Exception ex) { notes?.Add("«" + view.Name + "»: савааны гинж — " + ex.Message.Split('\n')[0]); }
                }
                try
                {
                    // 1) бетоны ирмэг + тэнхлэгийн гинж (хоёр л цэгтэй бол энэ нь нийт хэмжээ)
                    var all = cand.Keys.Select(k => new KeyValuePair<double, Grid>(k, null)).Concat(gpos).OrderBy(x => x.Key).ToList();
                    Try(all.Select(x => x.Key).ToList(), alt =>
                    {
                        var ra = new ReferenceArray();
                        foreach (var x in all) ra.Append(x.Value != null ? new Reference(x.Value) : FaceRef(x.Key, alt));
                        return ra;
                    }, "бетоны гинж");
                    // 2) нийт хэмжээ — савааны гинжгүй, бетоны гинж олон хэсэгтэй үед (инженерийн хоёр гинжээс илүүг нэмэхгүй)
                    if (!barChain && all.Count > 2)
                        Try(new List<double> { lo, hi }, alt => { var ro = new ReferenceArray(); ro.Append(FaceRef(lo, alt)); ro.Append(FaceRef(hi, alt)); return ro; }, "нийт хэмжээ");
                }
                catch (Exception ex) { notes?.Add("«" + view.Name + "»: хэмжээс — " + ex.Message); }
            }
            if (created.Count > 0) BbAnnoStore.Append(view, created);
            return made;
        }

        /// <summary>
        /// Далд баганын дэлгээсийн ДООД талд өргөний гинж: харагдацын хавтгайд перпендикуляр захын хоёр нүүр + тэдгээрийн хооронд харагдацад буй
        /// тэнхлэг (B блок p.53–54 «450 | 450»).  Харагдацын доод crop-оос 5 мм (цаас) доор.  Нээлттэй Transaction дотор.
        /// </summary>
        public static int ElevWidth(Document doc, View view, IList<Element> hosts, string dimTypeName, List<string> notes)
        {
            if (!(view is ViewSection) || hosts == null || hosts.Count == 0 || Math.Abs(view.ViewDirection.Z) > 0.1) return 0;
            DimensionType dt = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .FirstOrDefault(x => x.Name == dimTypeName && x.StyleType == DimensionStyleType.Linear)
                ?? new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(x => x.StyleType == DimensionStyleType.Linear);
            XYZ R = view.RightDirection, U = view.UpDirection, O = view.Origin;
            BoundingBoxXYZ crop = view.CropBox;
            if (crop == null) return 0;
            double cropBotU = crop.Min.Y, cropTopU = crop.Max.Y;   // харагдацын координатад
            double sc = Math.Max(1, view.Scale);
            // Доод талын гишүүн (харагдацын доод хэсэгт байгаа) — нүүрийг түүнээс.
            Element host = hosts.OfType<FamilyInstance>().OrderBy(h => { BoundingBoxXYZ b = h.get_BoundingBox(null); return b == null ? double.MaxValue : Math.Abs((b.Min - O).DotProduct(U) - cropBotU); }).FirstOrDefault();
            if (host == null) return 0;
            var cand = new SortedDictionary<double, string>();
            GeometryElement g = host.get_Geometry(new Options { ComputeReferences = true, View = view });
            if (g == null) return 0;
            Action<GeometryElement> walk = null;
            walk = ge =>
            {
                foreach (GeometryObject go in ge)
                {
                    if (go is GeometryInstance gi) walk(gi.GetInstanceGeometry());
                    else if (go is Solid so && so.Volume > 1e-6)
                        foreach (Face fc in so.Faces)
                            if (fc is PlanarFace pf && Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(R)) - 1) < 0.01 && pf.Reference != null)
                            {
                                double pos = Math.Round(Mm((pf.Origin - O).DotProduct(R)), 1);
                                if (!cand.Keys.Any(k => Math.Abs(k - pos) < 1)) { string st = Stab(doc, pf.Reference); if (st != null) cand[pos] = st; }
                            }
                }
            };
            walk(g);
            if (cand.Count < 2) return 0;
            double lo = cand.Keys.First(), hi = cand.Keys.Last();
            var pts = new List<KeyValuePair<double, Reference>>
            {
                new KeyValuePair<double, Reference>(lo, Reference.ParseFromStableRepresentation(doc, cand[lo])),
                new KeyValuePair<double, Reference>(hi, Reference.ParseFromStableRepresentation(doc, cand[hi])),
            };
            foreach (Grid gr in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>())
            {
                if (!(gr.Curve is Line gl) || Math.Abs(gl.Direction.Z) > 0.01 || Math.Abs(gl.Direction.DotProduct(R)) > 0.01) continue;
                double pos = Math.Round(Mm((gl.Origin - O).DotProduct(R)), 1);
                if (pos > lo + 1 && pos < hi - 1) pts.Add(new KeyValuePair<double, Reference>(pos, new Reference(gr)));
            }
            pts = pts.OrderBy(p => p.Key).ToList();
            var ra = new ReferenceArray();
            foreach (var p in pts) ra.Append(p.Value);
            // Баганын ДООР (crop-ын доод ирмэг ба тэнхлэгийн дугуйн хооронд — инженер p.53): crop дотор бол залгаасны огтлолын тэмдэг (A-A) дээр буудаг байв.
            double u = cropBotU - Ft(5 * sc);
            XYZ a = O + R * Ft(lo) + U * u, b = O + R * Ft(hi) + U * u;
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                Dimension dm = null;
                try { dm = doc.Create.NewDimension(view, Line.CreateBound(a, b), ra, dt); } catch (Exception ex) { notes?.Add("«" + view.Name + "»: өргөний хэмжээс — " + ex.Message.Split((char)10)[0]); }
                if (dm == null) { st.RollBack(); return 0; }
                st.Commit();
                BbAnnoStore.Append(view, new List<Element> { dm });
            }
            return 1;
        }
    }
}
