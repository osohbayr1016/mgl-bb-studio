using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын нээлхийн арматурын хэмжээс (хэрэглэгч 2026-11-20: «нүхний арматурчлалыг харуулсан огтлол … хийж цэгцэл»):
    /// <list type="bullet">
    /// <item>ДЭЛГЭЭС: нээлхийн хүчитгэлийн хос саваа (2 ширхэг, 50 мм алхамтай) нээлхийн ирмэгээс цааш гарсан зоолтын урт — нээлхийн ирмэг ↔ савааны үзүүр;</item>
    /// <item>ОГТЛОЛ: П саваа (нээлхийн ирмэгийг битүүлсэн) хөлийн урт — хөлийн хоёр үзүүрийн хооронд.</item>
    /// </list>
    /// Нээлхий, тал, чиглэл бүрд нэг хэмжээс (хоёр нүүр, хос савааг давтахгүй).  ⚠️ Нээлттэй Transaction ДОТОР.  Тавьсан тоо.
    /// </summary>
    internal static class BbWallOpeningDims
    {
        /// <summary>Дээд давхар руу гарах уртын (муфтын шатлал / зөрүүлэг) хэмжээс: ханын дээд нүүр (эсвэл дээд ханын доод нүүр / хучилтын дээд нүүр) ↔ савааны орой; утга хүлээсэн гаралттай таарвал л үлдэнэ.</summary>
        internal static bool ProjectionDims = true;

        public static int Place(Document doc, View view, IList<Element> hosts, bool elevation, DimensionType dt, List<string> notes, bool chains = true)
        {
            int made = 0;
            XYZ rt = view.RightDirection, up = view.UpDirection, vd = view.ViewDirection;
            double sc = Math.Max(1, view.Scale), off = BbGeom.Ft(4 * sc), near = BbGeom.Ft(150), minExt = BbGeom.Ft(250);
            var done = new HashSet<string>();
            var errs = new List<string>();
            int[] stat = new int[6];      // нэр дэвшигч, П, шугамгүй, үзүүр олдоогүй, ирмэг олдоогүй
            if (elevation && SpacingChains && chains)
            {
                try
                {
                    int ch = Chains(doc, view, hosts, dt);
                    if (ch > 0) { made += ch; notes?.Add("«" + view.Name + "»: торны алхмын гинж («алхам x тоо = нийт») " + ch + "."); }
                }
                catch (Exception ex) { notes?.Add("«" + view.Name + "»: алхмын гинж — " + ex.Message.Split('\n')[0]); }
            }
            foreach (Wall w in hosts.OfType<Wall>())
            {
                List<Edge> edges = elevation ? Edges(w, view) : new List<Edge>();
                // Дээд давхар руу гарах урт (муфтын шатлал / зөрүүлэг): ханын дээд ирмэг ↔ босоо савааны орой — ялгаатай урт бүрд нэг хэмжээс
                // («Хана ББ» жишээ зургийн залгаасын хэмжээс; хэрэглэгч 2026-11-20 «жишээ зурагт ойртох»).
                                if (elevation && ProjectionDims) made += Projections(doc, view, w, edges, dt, off, done);
                List<double[]> opens;
                XYZ a, u;
                try { opens = BbWallRebarGen.Openings(w, out a, out u); } catch { continue; }
                if (opens.Count == 0 || a == null) continue;
                foreach (Rebar rb in BbBeamRebarGen.RebarsOf(doc, w).Where(BbBeamRebarGen.IsOwn))
                {
                    string step = "start";
                    try
                    {
                        if (rb.IsHidden(view)) continue;
                        step = "curves";
                        IList<Curve> cs = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                        if (cs.Count == 0 || cs.Any(c => !(c is Line))) continue;
                        bool pair = cs.Count == 1 && rb.Quantity == 2 && rb.LayoutRule != RebarLayoutRule.Single && rb.MaxSpacing < BbGeom.Ft(60);
                        bool uBar = cs.Count == 3;
                        if (!(pair && elevation) && !(uBar && !elevation)) continue;
                        step = "work";
                        stat[0]++; if (uBar) stat[1]++;
                        if (uBar)
                        {
                            // Харагдацын хавтгайд хэвтэх хөл (эхний хэрчим): үзүүр (савааны эхлэл) ↔ П-ийн ар тал (дунд хэрчим).
                            Line leg = (Line)cs[0], back = (Line)cs[1];
                            if (Math.Abs(leg.Direction.DotProduct(vd)) > 0.05 || leg.Length < BbGeom.Ft(300)) { stat[2]++; continue; }
                            XYZ m = (leg.GetEndPoint(0) + leg.GetEndPoint(1)) / 2;
                            string key = "U|" + Math.Round(m.DotProduct(rt) * 304.8 / 300) + "|" + Math.Round(m.DotProduct(up) * 304.8 / 300) + "|" + (Math.Abs(leg.Direction.DotProduct(up)) > 0.7 ? "V" : "H");
                            if (done.Contains(key)) continue;
                            XYZ perp = vd.CrossProduct(leg.Direction).Normalize();
                            // Хөлөөс гадагш: П-ийн нөгөө хөлөөс холдох тал руу.
                            if ((back.GetEndPoint(1) - back.GetEndPoint(0)).DotProduct(perp) > 0) perp = perp.Negate();
                            Line dl = Line.CreateBound(leg.GetEndPoint(0) + perp * off * 2, leg.GetEndPoint(1) + perp * off * 2);
                            step = "u-dim";
                            bool ok = false;
                            for (int pos = 0; pos < Math.Min(3, Math.Max(1, rb.NumberOfBarPositions)) && !ok; pos++)
                                foreach (string backCode in new[] { "1100001", "1051001", "1100002" })
                                {
                                    Reference r0 = Stable(doc, rb, pos, "1003000"), r1 = Stable(doc, rb, pos, backCode);
                                    if (r0 == null || r1 == null) continue;
                                    var ra = new ReferenceArray();
                                    ra.Append(r0); ra.Append(r1);
                                    if (New(doc, view, dl, ra, dt) != null) { ok = true; break; }
                                }
                            if (ok) { made++; done.Add(key); } else stat[3]++;
                            continue;
                        }
                        // Хүчитгэлийн хос: аль нээлхийн аль ирмэгийн дагуу вэ, үзүүр нь ирмэгээс цааш хэр гарсан бэ.
                        Line c0 = (Line)cs[0];
                        bool horiz = Math.Abs(c0.Direction.Z) < 0.1;
                        foreach (int ei in new[] { 0, 1 })
                        {
                            XYZ e = c0.GetEndPoint(ei);
                            double t = (new XYZ(e.X, e.Y, 0) - a).DotProduct(u), z = e.Z;
                            foreach (double[] o in opens)
                            {
                                double edgeAt;
                                XYZ onEdge;
                                string key;
                                if (horiz)
                                {
                                    // Нээлхийн дээд / доод ирмэгийн дэргэдэх хэвтээ хос; үзүүр хажуугийн ирмэгээс цааш.
                                    if (!(Math.Abs(z - o[3]) < near || Math.Abs(z - o[2]) < near)) continue;
                                    if (t < o[0] - minExt) edgeAt = o[0]; else if (t > o[1] + minExt) edgeAt = o[1]; else continue;
                                    onEdge = e + new XYZ(u.X, u.Y, 0) * (edgeAt - t);
                                    key = "H|" + Math.Round(edgeAt * 304.8 / 50) + "|" + Math.Round((Math.Abs(z - o[3]) < near ? o[3] : o[2]) * 304.8 / 50) + "|" + (t < edgeAt);
                                }
                                else
                                {
                                    if (!(Math.Abs(t - o[0]) < near || Math.Abs(t - o[1]) < near)) continue;
                                    if (z > o[3] + minExt) edgeAt = o[3]; else if (z < o[2] - minExt) edgeAt = o[2]; else continue;
                                    onEdge = new XYZ(e.X, e.Y, edgeAt);
                                    key = "V|" + Math.Round(edgeAt * 304.8 / 50) + "|" + Math.Round((Math.Abs(t - o[0]) < near ? o[0] : o[1]) * 304.8 / 50) + "|" + (z < edgeAt);
                                }
                                if (done.Contains(key)) continue;
                                // Харагдацад зурагдсан савааны (хосын аль нэг) тэр үзүүрийн лавлагаа.
                                step = "endref";
                                XYZ endPt = e;
                                step = "edge";
                                // Нээлхийн ирмэг: ханын биеийн тэр байрлал дахь ирмэгийн шугам (хэвтээ хост босоо ирмэг, босоо хост хэвтээ ирмэг).
                                Edge ed = edges.FirstOrDefault(x =>
                                {
                                    Line l = x.AsCurve() as Line;
                                    if (l == null) return false;
                                    XYZ p0 = l.GetEndPoint(0), p1 = l.GetEndPoint(1);
                                    if (horiz)
                                    {
                                        if (Math.Abs(l.Direction.Z) < 0.99) return false;
                                        double et = (new XYZ(p0.X, p0.Y, 0) - a).DotProduct(u);
                                        return Math.Abs(et - edgeAt) < BbGeom.Ft(30) && Math.Min(p0.Z, p1.Z) < o[3] + 0.1 && Math.Max(p0.Z, p1.Z) > o[2] - 0.1;
                                    }
                                    if (Math.Abs(l.Direction.Z) > 0.01) return false;
                                    double t0 = (new XYZ(p0.X, p0.Y, 0) - a).DotProduct(u), t1 = (new XYZ(p1.X, p1.Y, 0) - a).DotProduct(u);
                                    return Math.Abs(p0.Z - edgeAt) < BbGeom.Ft(30) && Math.Min(t0, t1) < o[1] + 0.1 && Math.Max(t0, t1) > o[0] - 0.1;
                                });
                                if (ed?.Reference == null) { stat[4]++; continue; }
                                step = "dim";
                                XYZ perp = horiz ? up : rt;
                                XYZ p = endPt + perp * off, q2 = endPt + (onEdge - e) + perp * off;
                                if (p.DistanceTo(q2) < BbGeom.Ft(50)) continue;
                                // Зоолтын урт биш (саваа давхрын орой хүртэл үргэлжилсэн, жишээ нь «3900») бол хэмжээс тавихгүй — дээш гарах уртыг тусдаа хэмжээс заана.
                                if (p.DistanceTo(q2) > BbGeom.Ft(1600)) continue;
                                // Савааны үзүүрийн тогтвортой лавлагаа (эхлэл 1003000 / төгсгөл 1004000); харагдацад зурагдсан ширхгийг (0 эсвэл 1) олно.
                                bool ok = false;
                                for (int pos = 0; pos < 2 && !ok; pos++)
                                {
                                    Reference endRef = Stable(doc, rb, pos, ei == 0 ? "1003000" : "1004000");
                                    if (endRef == null) continue;
                                    var ra = new ReferenceArray();
                                    ra.Append(endRef); ra.Append(ed.Reference);
                                    Dimension nd = New(doc, view, Line.CreateBound(p, q2), ra, dt);
                                    // Утга нь үзүүрээс ирмэг хүртэлх бодит зайтай таарах ёстой — өөр ирмэгийн лавлагаа авсан бол (жишээ нь ≈ 4900) устгана.
                                    if (nd != null && Math.Abs((nd.Value ?? 0) - p.DistanceTo(q2)) > BbGeom.Ft(15)) { try { doc.Delete(nd.Id); } catch { } nd = null; }
                                    if (nd != null) ok = true;
                                }
                                if (ok) { made++; done.Add(key); } else stat[3]++;
                            }
                        }
                    }
                    catch (Exception ex) { errs.Add(step + ": " + ex.Message.Split((char)10)[0]); }
                }
            }
            if (errs.Count > 0)
                notes?.Add(view.Name + ": нээлхийн хэмжээс " + made + " (нэр дэвшигч " + stat[0] + ", П " + stat[1] + ", шугамгүй " + stat[2] + ", үзүүргүй " + stat[3] + ", ирмэггүй " + stat[4] + ")"
                    + (errs.Count > 0 ? " — " + string.Join("; ", errs.GroupBy(x => x).Select(g => g.Key + " ×" + g.Count()).Take(4)) : ""));
            return made;
        }

        private static int Projections(Document doc, View view, Wall w, List<Edge> edges, DimensionType dt, double off, HashSet<string> done, List<string> log = null)
        {
            int made = 0;
            try
            {
                if (BbWallRebarGen.Above(doc, w) == null) return 0;
                BoundingBoxXYZ wb = w.get_BoundingBox(null);
                if (wb == null) return 0;
                double top = wb.Max.Z;
                // Ханын дээд нүүр (дээш харсан хавтгай нүүр, оройн өндөрт) — баганын зангилааны хэмжээстэй ижил арга (BbColJointDims.Faces).
                Reference topRef = null;
                try
                {
                    foreach (GeometryObject go in w.get_Geometry(new Options { ComputeReferences = true, View = view }))
                    {
                        var sols = new List<Solid>();
                        if (go is Solid s0 && s0.Volume > 1e-6) sols.Add(s0);
                        else if (go is GeometryInstance gi) foreach (GeometryObject g2 in gi.GetInstanceGeometry()) if (g2 is Solid s1 && s1.Volume > 1e-6) sols.Add(s1);
                        foreach (Solid so in sols) foreach (Face f in so.Faces)
                            if (topRef == null && f is PlanarFace pf && pf.Reference != null && pf.FaceNormal.Z > 0.999 && Math.Abs(pf.Origin.Z - top) < BbGeom.Ft(5)) topRef = pf.Reference;
                    }
                }
                catch { }
                // Оройг дамнуруу эзэлсэн (ханын дээд нүүр алга): дээд давхрын ханын ДООД нүүр, эс бөгөөс тэр өндөр дэх хучилтын дээд нүүр.
                if (topRef == null)
                {
                    var cands = new List<KeyValuePair<Element, bool>> { new KeyValuePair<Element, bool>(BbWallRebarGen.Above(doc, w), false) };
                    foreach (Floor fl in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Floor)).Cast<Floor>()) cands.Add(new KeyValuePair<Element, bool>(fl, true));
                    foreach (var cd in cands)
                    {
                        if (cd.Key == null || topRef != null) continue;
                        try
                        {
                            foreach (GeometryObject go in cd.Key.get_Geometry(new Options { ComputeReferences = true, View = view }))
                            {
                                var sols = new List<Solid>();
                                if (go is Solid s0 && s0.Volume > 1e-6) sols.Add(s0);
                                else if (go is GeometryInstance gi) foreach (GeometryObject g2 in gi.GetInstanceGeometry()) if (g2 is Solid s1 && s1.Volume > 1e-6) sols.Add(s1);
                                foreach (Solid so in sols) foreach (Face f in so.Faces)
                                    if (topRef == null && f is PlanarFace pf && pf.Reference != null && (cd.Value ? pf.FaceNormal.Z > 0.999 : pf.FaceNormal.Z < -0.999) && Math.Abs(pf.Origin.Z - top) < BbGeom.Ft(5)) topRef = pf.Reference;
                            }
                        }
                        catch { }
                    }
                }
                log?.Add("wall " + w.Id.Value + " top face " + (topRef != null));
                if (topRef == null) return 0;
                XYZ rt = view.RightDirection;
                foreach (Rebar rb in BbBeamRebarGen.RebarsOf(doc, w).Where(BbBeamRebarGen.IsOwn).OrderBy(r => r.Id.Value))
                {
                    try
                    {
                        if (rb.IsHidden(view) || rb.Quantity < 5) continue;
                        IList<Curve> cs = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                        if (cs.Count != 1 || !(cs[0] is Line c) || Math.Abs(c.Direction.Z) < 0.99) continue;
                        bool endIsTop = c.GetEndPoint(1).Z > c.GetEndPoint(0).Z;
                        XYZ tp = endIsTop ? c.GetEndPoint(1) : c.GetEndPoint(0);
                        double proj = tp.Z - top;
                        if (proj < BbGeom.Ft(300)) continue;
                        string key = "P|" + w.Id.Value + "|" + Math.Round(proj * 304.8 / 10);
                        if (done.Contains(key)) continue;
                        XYZ p0 = new XYZ(tp.X, tp.Y, top) + rt * off, p1 = tp + rt * off;
                        bool ok = false;
                        int np = Math.Max(1, rb.NumberOfBarPositions);
                        foreach (int pos in new[] { np / 2, 0, np - 1 }.Distinct())
                        {
                            Reference r1 = Stable(doc, rb, pos, endIsTop ? "1004000" : "1003000");
                            if (r1 == null) continue;
                            var ra = new ReferenceArray();
                            ra.Append(topRef); ra.Append(r1);
                            Dimension nd = New(doc, view, Line.CreateBound(p0, p1), ra, dt);
                            // Утга хүлээсэн гаралттай таарах ёстой (өмнө нь өөр газрын лавлагаа авч ≈ 4900 гэж гардаг байв) — таарахгүй бол устгана.
                            if (nd != null && Math.Abs((nd.Value ?? 0) - proj) > BbGeom.Ft(15)) { log?.Add("  rb " + rb.Id.Value + " pos " + pos + " value " + Math.Round((nd.Value ?? 0) * 304.8) + " ≠ " + Math.Round(proj * 304.8)); try { doc.Delete(nd.Id); } catch { } nd = null; }
                            if (nd != null) { ok = true; break; }
                        }
                        log?.Add("  rb " + rb.Id.Value + " proj " + Math.Round(proj * 304.8) + " → " + ok);
                        if (ok) { made++; done.Add(key); }
                    }
                    catch (Exception ex) { log?.Add("  rb " + rb.Id.Value + " " + ex.Message.Split((char)10)[0]); }
                }
            }
            catch (Exception ex) { log?.Add("wall " + w.Id.Value + " " + ex.Message.Split((char)10)[0]); }
            return made;
        }

        /// <summary>Оношлогоо (gate «wallproj»): харагдацын ханууд дээр дээш гарах уртын хэмжээсийг тавьж алхам бүрийг бичнэ.  ⚠️ Нээлттэй Transaction дотор.</summary>
        internal static string ProjDebug(Document doc, View view)
        {
            var log = new List<string>();
            int made = 0;
            double off = BbGeom.Ft(4 * Math.Max(1, view.Scale));
            var done = new HashSet<string>();
            foreach (Wall w in new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Where(BbPlates.IsWallHost))
            {
                if (BbBeamRebarGen.RebarsOf(doc, w).Count() == 0) continue;
                made += Projections(doc, view, w, new List<Edge>(), null, off, done, log);
            }
            return "made " + made + Environment.NewLine + string.Join(Environment.NewLine, log.Take(60));
        }

        /// <summary>Торны алхмын гинж («150x14=2100») — «Хана ББ» (Мандала) жишээ зургийн дагуу (хэрэглэгч 2026-11-20 «өгсөн загвартай адил болох хүртэл»).</summary>
        internal static bool SpacingChains = true;
        /// <summary>Гинжийн шугам ханын ирмэгээс, цаасан мм; дараагийн эгнээ хүртэл.</summary>
        internal static double ChainTopPaperMm = 9, ChainLeftPaperMm = 18, ChainLanePaperMm = 6, ChainBottomPaperMm = 5;

        private sealed class Chain { public Rebar Rb; public bool Vert, Bottom; public int I0, I1; public double Lo, Hi, Base; }

        /// <summary>
        /// Дэлгээсэд торны олонлог бүрд эхний ↔ сүүлийн савааны хоорондох нэг хэмжээс, бичвэр нь «алхам x завсрын тоо = нийт»: босоо саваа — харагдацын хамгийн
        /// дээд ханын оройн дээр хэвтээ гинж; хэвтээ саваа — хана бүрийн зүүн талд босоо гинж.  Хоёр нүүрний ижил олонлогт нэг гинж; давхцвал дараагийн эгнээ.
        /// </summary>
        private static int Chains(Document doc, View view, IList<Element> hosts, DimensionType dt)
        {
            XYZ rt = view.RightDirection, up = view.UpDirection, o = view.Origin;
            double sc = Math.Max(1, view.Scale);
            var walls = hosts.OfType<Wall>().ToList();
            double left = double.MaxValue, top = double.MinValue, bottom = double.MaxValue;
            Wall topWall = null, bottomWall = null;
            foreach (Wall w in walls)
            {
                BoundingBoxXYZ b = w.get_BoundingBox(null);
                if (b == null) continue;
                foreach (double x in new[] { b.Min.X, b.Max.X }) foreach (double y in new[] { b.Min.Y, b.Max.Y })
                    left = Math.Min(left, (new XYZ(x, y, b.Min.Z) - o).DotProduct(rt));
                double t = (new XYZ(b.Min.X, b.Min.Y, b.Max.Z) - o).DotProduct(up);
                if (t > top) { top = t; topWall = w; }
                double bt = (new XYZ(b.Min.X, b.Min.Y, b.Min.Z) - o).DotProduct(up);
                if (bt < bottom) { bottom = bt; bottomWall = w; }
            }
            if (topWall == null) return 0;
            // Доод гинж харагдацын доод хүрээний (crop) ГАДНА — Мандала «доод таслах шугамаас 5.1 мм доор»; ханын ёроолоос доош суурь зурагдсан бол
            // гинж суурийн дотор тэнхлэгийн гинжтэй давхцдаг байв (ЦХ-11 B2, 2026-11-24).
            double cropBottom = CropBottom(view);
            if (!double.IsNaN(cropBottom)) bottom = Math.Min(bottom, cropBottom);
            var seen = new HashSet<string>();
            var list = new List<Chain>();
            foreach (Wall w in walls)
                foreach (Rebar rb in BbBeamRebarGen.RebarsOf(doc, w).Where(BbBeamRebarGen.IsOwn).OrderBy(r => r.Id.Value))
                {
                    try
                    {
                        if (rb.IsHidden(view)) continue;
                        int np = rb.NumberOfBarPositions;
                        if (np < 3) continue;
                        int i0 = 0, i1 = np - 1;
                        while (i0 < i1 && !rb.DoesBarExistAtPosition(i0)) i0++;
                        while (i1 > i0 && !rb.DoesBarExistAtPosition(i1)) i1--;
                        if (i1 - i0 < 2) continue;
                        IList<Curve> c0 = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i0);
                        IList<Curve> c1 = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i1);
                        if (c0.Count != 1 || c1.Count != 1 || !(c0[0] is Line l0) || !(c1[0] is Line l1)) continue;
                        bool vert = Math.Abs(l0.Direction.DotProduct(up)) > 0.99, horiz = Math.Abs(l0.Direction.DotProduct(rt)) > 0.99;
                        if (!vert && !horiz) continue;
                        // Босоо: дээд давхрынх дээд гинжинд, доод давхрынх (дээдээс өөр хана бол) доод гинжинд — Мандала «Хана ББ» 3.4 «дээд ба доод».
                        bool atTop = vert && w.Id == topWall.Id, atBottom = vert && bottomWall != null && w.Id == bottomWall.Id && bottomWall.Id != topWall.Id;
                        if (vert && !atTop && !atBottom) continue;
                        XYZ ax = vert ? rt : up;
                        double a0 = (l0.Evaluate(0.5, true) - o).DotProduct(ax), a1 = (l1.Evaluate(0.5, true) - o).DotProduct(ax);
                        double lo = Math.Min(a0, a1), hi = Math.Max(a0, a1);
                        if (hi - lo < BbGeom.Ft(250)) continue;
                        string key = (vert ? (atBottom ? "B" : "V") : "H") + "|" + Math.Round(lo * 304.8 / 30) + "|" + Math.Round(hi * 304.8 / 30);
                        if (!seen.Add(key)) continue;
                        list.Add(new Chain { Rb = rb, Vert = vert, Bottom = atBottom, I0 = i0, I1 = i1, Lo = lo, Hi = hi });
                    }
                    catch { }
                }
            // Олонлог бүрийн MRA-ийн хэмжээсийн лавлагаанууд.
            var mraRefs = new Dictionary<ElementId, List<Reference>>();
            foreach (MultiReferenceAnnotation mra in new FilteredElementCollector(doc, view.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>())
            {
                try
                {
                    if (!(doc.GetElement(mra.DimensionId) is Dimension md)) continue;
                    var rl = md.References.Cast<Reference>().ToList();
                    if (rl.Count < 2) continue;
                    ElementId rid = rl[0].ElementId;
                    if (!mraRefs.ContainsKey(rid) || mraRefs[rid].Count < rl.Count) mraRefs[rid] = rl;
                }
                catch { }
            }
            int made = 0;
            // 0 = дээд (босоо саваа), 1 = доод (босоо саваа; тэнхлэгийн гинж 12 мм-т тул нэг эгнээ), 2 = зүүн (хэвтээ саваа).
            foreach (int grp in new[] { 0, 1, 2 })
            {
                bool vert = grp < 2;
                var lanes = new List<double>();
                foreach (Chain c in list.Where(x => x.Vert == vert && x.Bottom == (grp == 1)).OrderBy(x => x.Lo).ThenByDescending(x => x.Hi))
                {
                    int lane = lanes.FindIndex(e => c.Lo >= e + BbGeom.Ft(20));
                    if (lane < 0) { lane = lanes.Count; lanes.Add(0); }
                    if (lane > (grp == 1 ? 0 : 2)) continue;
                    double at = grp == 0 ? top + BbGeom.Ft((ChainTopPaperMm + lane * ChainLanePaperMm) * sc)
                              : grp == 1 ? bottom - BbGeom.Ft(ChainBottomPaperMm * sc)
                              : left - BbGeom.Ft((ChainLeftPaperMm + lane * ChainLanePaperMm) * sc);
                    XYZ p0 = vert ? o + rt * c.Lo + up * at : o + rt * at + up * c.Lo, p1 = vert ? o + rt * c.Hi + up * at : o + rt * at + up * c.Hi;
                    // Лавлагаа: савааны хэрчим (шугам); болохгүй бол савааны эхлэл / төгсгөлийн цэг.
                    Dimension d = null;
                    // Лавлагаа: энэ олонлогийн MRA-ийн хэмжээсийн лавлагаанууд (хэмжээсийн шугам савааг хөндлөн огтолдог нь батлагдсан).  Савааны төгсгөлийн
                    // тогтвортой лавлагаа («…:1003000») энд тохирохгүй — хэмжээсийн шугам савааны дагуу эргэж үүсдэг (хэмжилт 2026-11-20).
                    // Дараалал тодорхойгүй тул хэд хэдэн хосоос утга нь эхний ↔ сүүлийн савааны зайтай таарахыг авна.
                    double want = c.Hi - c.Lo;
                    if (!mraRefs.TryGetValue(c.Rb.Id, out List<Reference> rs) || rs.Count < 2) { ChainStat[0]++; continue; }
                    int m = rs.Count - 1;
                    foreach (int[] pr in new[] { new[] { 0, m }, new[] { 0, 1 }, new[] { m - 1, m }, new[] { 1, m }, new[] { 0, m - 1 } })
                    {
                        if (pr[0] == pr[1] || pr[0] < 0 || pr[1] > m) continue;
                        var ra = new ReferenceArray();
                        ra.Append(rs[pr[0]]); ra.Append(rs[pr[1]]);
                        d = New(doc, view, Line.CreateBound(p0, p1), ra, dt);
                        if (d == null) { ChainStat[1]++; continue; }
                        if (Math.Abs((d.Value ?? 0) - want) > BbGeom.Ft(20))
                        {
                            ChainStat[2]++;
                            if (ChainDbg.Length < 600) ChainDbg += " [" + pr[0] + "," + pr[1] + "/" + m + " got " + Math.Round((d.Value ?? 0) * 304.8) + " want " + Math.Round(want * 304.8) + "]";
                            try { doc.Delete(d.Id); } catch { }
                            d = null; continue;
                        }
                        break;
                    }
                    if (d == null) continue;
                    lanes[lane] = c.Hi;
                    made++;
                    int n = c.I1 - c.I0;
                    double total = Math.Round(want * 304.8 / 5) * 5, step = total / n;
                    if (Math.Abs(step - Math.Round(step)) < 0.05)
                        try { d.ValueOverride = Math.Round(step).ToString("0") + "x" + n + "=" + total.ToString("0"); } catch { }
                }
            }
            ChainStat[3] += list.Count;
            return made;
        }
        /// <summary>Харагдацын crop-ын доод ирмэг (view.Origin-оос UpDirection чигт, фут); crop идэвхгүй бол NaN.</summary>
        internal static double CropBottom(View view)
        {
            try
            {
                if (!view.CropBoxActive) return double.NaN;
                BoundingBoxXYZ cb = view.CropBox;
                double lo = double.MaxValue;
                foreach (double x in new[] { cb.Min.X, cb.Max.X }) foreach (double y in new[] { cb.Min.Y, cb.Max.Y })
                    lo = Math.Min(lo, (cb.Transform.OfPoint(new XYZ(x, y, cb.Min.Z)) - view.Origin).DotProduct(view.UpDirection));
                return lo;
            }
            catch { return double.NaN; }
        }

        /// <summary>Оношлогоо: лавлагаа олдоогүй, хэмжээс үүсээгүй, утга таараагүй, нэр дэвшигч.</summary>
        internal static readonly int[] ChainStat = new int[4];
        internal static string ChainDbg = "", ChainOk = "";

        private static Reference Stable(Document doc, Rebar rb, int pos, string code)
        {
            try { return Reference.ParseFromStableRepresentation(doc, rb.UniqueId + ":" + (2000000 + pos) + ":" + code); }
            catch { return null; }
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

        /// <summary>Арматурын харагдацад зурагдсан шулуун хэрчмүүд (лавлагаатай).</summary>
        private static List<Line> Lines(Rebar rb, View view)
        {
            var res = new List<Line>();
            GeometryElement ge;
            try { ge = rb.get_Geometry(new Options { ComputeReferences = true, View = view }); } catch { return res; }
            Walk(ge, res);
            return res;
        }

        private static void Walk(GeometryElement ge, List<Line> res)
        {
            if (ge == null) return;
            foreach (GeometryObject g in ge)
            {
                if (g is Line l && l.Reference != null && l.Length > BbGeom.Ft(100)) res.Add(l);
                else if (g is GeometryInstance gi) Walk(gi.GetInstanceGeometry(), res);
            }
        }

        private static List<Edge> Edges(Wall w, View view)
        {
            var res = new List<Edge>();
            try
            {
                foreach (GeometryObject go in w.get_Geometry(new Options { ComputeReferences = true, View = view }))
                {
                    var sols = new List<Solid>();
                    if (go is Solid s0 && s0.Volume > 1e-6) sols.Add(s0);
                    else if (go is GeometryInstance gi) foreach (GeometryObject g2 in gi.GetInstanceGeometry()) if (g2 is Solid s1 && s1.Volume > 1e-6) sols.Add(s1);
                    foreach (Solid so in sols) foreach (Edge e in so.Edges) if (e.Reference != null) res.Add(e);
                }
            }
            catch { }
            return res;
        }
    }
}
