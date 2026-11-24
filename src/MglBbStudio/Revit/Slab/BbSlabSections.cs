using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилтын ХЭВНИЙ БАЙГУУЛАЛТ дээр давхцуулсан огтлолууд (хэрэглэгч 2026-11-15; MODERN LIFE C блок 7-5): үндсэн дамнуруунуудын хоорондох булан бүрд
    /// хучилтыг бүтэн хөндлөн огтолсон нарийн огтлол («7.4 Хучилтын хэвний огтлол», төлөвлөгөөний масштабаар, гарчиггүй), хуудсан дээр огтлолын шугам дээрээ
    /// (хучилтын дээд нүүр = огтлолын шугам) давхцана; Y чигийн огтлол 90° эргэнэ.  Дотор нь дамнурууны өргөн / цэвэр зайн гинж, дамнуруу бүрд
    /// «хучилт + дамнурууны доош гарсан өндөр».  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbSlabSections
    {
        const string VftName = "Хучилтын хэвний огтлол", TemplateName = "Огтлол ББ - Хучилтын хэв - Огтлол", DimName = "Арматур хэмжээ - 2.0 / Алхам";
        static double Ft(double mm) { return BbGeom.Ft(mm); }

        sealed class Cut
        {
            public bool AlongX;          // огтлолын шугам X дагуу (y = At)
            public bool Rot;             // хуудсанд 90° (CCW) эргэнэ: огтлолын шугам төлөвлөгөөний «дээш» тэнхлэгийн дагуу
            public XYZ R;                // огтлолын харагдацын баруун чиг (төлөвлөгөөний баруун эсвэл дээш чигтэй давхцана)
            public double At, A0, A1;    // фут
            public double S0, S1;        // хучилтын доторх хэрчим (зах нэмээгүй)
            public ViewSection View;
        }

        /// <summary>
        /// Тавигдсан бол огтлолын хэмжээс / тасархай шугамыг ЭНД хойшлуулна (нэр → ажил) — дуудагч гол гүйлгээгээ батласны дараа ажил бүрийг ТУСДАА,
        /// алдаа гарвал чимээгүй буцдаг гүйлгээнд ажиллуулна; ингэснээр нэг огтлолын хүчингүй лавлагаа хуудас, төлөвлөгөөг буцаахгүй (GATEWAY C дээвэр).
        /// </summary>
        [ThreadStatic] internal static List<KeyValuePair<string, Action>> Deferred;

        public static int Build(Document doc, BbSlabLevel sl, BbStandard std, View plan, ViewSheet sheet, List<string> notes)
        {
            if (sl.Floors.Count == 0 || plan == null || sheet == null) return 0;
            BbPlateStandard ps = std.Plate;
            // Бүтэн түвшин (олон хавтан) байж болно: хүрээ = бүх хавтангийн нийлбэр, огтлолын хэмжээсэнд дамнуруу бүрийн дэргэдэх хавтан.
            List<Floor> floors = sl.Floors.Where(x => x.get_BoundingBox(null) != null && doc.GetElement(x.SketchId) is Sketch).ToList();
            if (floors.Count == 0) return 0;
            Floor f = floors[0];
            BoundingBoxXYZ fb = new BoundingBoxXYZ
            {
                Min = new XYZ(floors.Min(x => x.get_BoundingBox(null).Min.X), floors.Min(x => x.get_BoundingBox(null).Min.Y), floors.Min(x => x.get_BoundingBox(null).Min.Z)),
                Max = new XYZ(floors.Max(x => x.get_BoundingBox(null).Max.X), floors.Max(x => x.get_BoundingBox(null).Max.Y), floors.Max(x => x.get_BoundingBox(null).Max.Z)),
            };
            var loops = new List<List<XYZ>>();
            foreach (Floor fl in floors)
                foreach (CurveArray loop in ((Sketch)doc.GetElement(fl.SketchId)).Profile) loops.Add(loop.Cast<Curve>().Select(c => c.GetEndPoint(0)).ToList());
            // Хучилтын доорх дамнуруу / хана (bbox).
            var ol = new Outline(new XYZ(fb.Min.X - 3, fb.Min.Y - 3, fb.Min.Z - Ft(100)), new XYZ(fb.Max.X + 3, fb.Max.Y + 3, fb.Max.Z + Ft(50)));
            var beams = new List<KeyValuePair<Element, BoundingBoxXYZ>>();
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(new BoundingBoxIntersectsFilter(ol)).WhereElementIsNotElementType())
            {
                long cat = e.Category?.Id.Value ?? 0;
                if (cat != (long)BuiltInCategory.OST_StructuralFraming && cat != (long)BuiltInCategory.OST_Walls) continue;
                BoundingBoxXYZ eb = e.get_BoundingBox(null);
                if (eb == null || eb.Max.Z < fb.Min.Z + Ft(20) || eb.Min.Z > fb.Max.Z - Ft(20)) continue;
                beams.Add(new KeyValuePair<Element, BoundingBoxXYZ>(e, eb));
            }
            var cuts = new List<Cut>();
            foreach (bool alongX in new[] { true, false })
            {
                // c = огтлолын шугамд перпендикуляр координат; шугамтай зэрэгцээ (a чигт сунасан) элементүүд.
                Func<BoundingBoxXYZ, double[]> C = b => alongX ? new[] { b.Min.Y, b.Max.Y, b.Min.X, b.Max.X } : new[] { b.Min.X, b.Max.X, b.Min.Y, b.Max.Y };
                var par = beams.Select(k => new { k.Key, R = C(k.Value) }).Where(x => x.R[3] - x.R[2] > 2 * (x.R[1] - x.R[0])).ToList();
                // Үндсэн шугамууд (туслах биш): булангийн хил.
                List<double> main = par.Where(x => x.Key is Wall || !BbGeom.IsAuxMark(BbGeom.Mark(x.Key))).Select(x => (x.R[0] + x.R[1]) / 2).OrderBy(v => v).ToList();
                var lines = new List<double>();
                foreach (double v in main) if (lines.Count == 0 || v - lines[lines.Count - 1] > Ft(500)) lines.Add(v);
                for (int i = 0; i + 1 < lines.Count; i++)
                {
                    double lo = lines[i], hi = lines[i + 1];
                    if (hi - lo < Ft(2500)) continue;
                    // Булан дотор зэрэгцээ элементгүй хамгийн өргөн завсар → дунд нь.
                    var occ = par.Select(x => x.R).Where(r => r[1] > lo && r[0] < hi).OrderBy(r => r[0]).ToList();
                    double best0 = lo, best1 = lo, cur = lo;
                    foreach (double[] r in occ)
                    {
                        if (r[0] - cur > best1 - best0) { best0 = cur; best1 = r[0]; }
                        cur = Math.Max(cur, r[1]);
                    }
                    if (hi - cur > best1 - best0) { best0 = cur; best1 = hi; }
                    if (best1 - best0 < Ft(900)) continue;
                    double at = (best0 + best1) / 2;
                    // Хучилт тэр шугам дээр хаанаас хаа хүртэл.
                    var hits = new List<double>();
                    foreach (List<XYZ> l in loops)
                        for (int k = 0; k < l.Count; k++)
                        {
                            XYZ u = l[k], w = l[(k + 1) % l.Count];
                            double cu = alongX ? u.Y : u.X, cw = alongX ? w.Y : w.X, au = alongX ? u.X : u.Y, aw = alongX ? w.X : w.Y;
                            if ((cu <= at) == (cw <= at)) continue;
                            hits.Add(au + (aw - au) * (at - cu) / (cw - cu));
                        }
                    if (hits.Count < 2) continue;
                    // Хучилтын ДОТОРХ хамгийн урт хэрчим (нүх / өөр хавтангийн хэсгийг алгасна — хэрэглэгч 2-2 огтлолыг X7-оос эхлүүлсэн).
                    hits.Sort();
                    double s0 = hits[0], s1 = hits[hits.Count - 1];
                    if (hits.Count >= 4)
                    {
                        double bl = 0;
                        for (int k = 0; k + 1 < hits.Count; k += 2)
                            if (hits[k + 1] - hits[k] > bl) { bl = hits[k + 1] - hits[k]; s0 = hits[k]; s1 = hits[k + 1]; }
                    }
                    if (s1 - s0 < Ft(2000)) continue;
                    cuts.Add(new Cut { AlongX = alongX, At = at, A0 = s0 - Ft(700), A1 = s1 + Ft(700), S0 = s0, S1 = s1 });
                }
            }
            // Тэнхлэг хоорондын алгасал бүрд нэг л огтлол (хэрэглэгч X4–X6 алгаслын илүү 3 огтлолыг устгасан).
            if (ps.SlabSecOnePerGridBay)
            {
                var keep = new List<Cut>();
                foreach (bool alongX in new[] { true, false })
                {
                    var gs = new List<double>();
                    foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
                    {
                        if (!(g.Curve is Line gl)) continue;
                        XYZ gd = gl.Direction;
                        if (alongX ? Math.Abs(gd.X) > 0.99 : Math.Abs(gd.Y) > 0.99) gs.Add(alongX ? gl.Origin.Y : gl.Origin.X);
                    }
                    gs.Sort();
                    var seen = new HashSet<int>();
                    foreach (Cut c in cuts.Where(x => x.AlongX == alongX).OrderBy(x => x.At))
                    {
                        int bay = gs.Count(v => v < c.At);
                        if (gs.Count >= 2 && !seen.Add(bay)) continue;
                        keep.Add(c);
                    }
                }
                cuts = keep;
            }
            if (cuts.Count == 0) return 0;

            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().Where(t => t.ViewFamily == ViewFamily.Section)
                .OrderBy(t => t.Name.IndexOf(VftName, StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : t.Name.IndexOf("Хучилт", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 2).FirstOrDefault();
            if (vft == null) { notes.Add(sl.Title + ": «Section» төрөл төсөлд алга — хэвний огтлол үүсгээгүй."); return 0; }
            View tpl = BbGeom.FindTemplate(doc, TemplateName);
            if (tpl == null) notes.Add(sl.Title + ": харагдацын загвар «" + TemplateName + "» алга — хэвний огтлолыг загваргүй үүсгэв.");
            double top = fb.Max.Z;
            int made = 0, n = 0;
            foreach (Cut c in cuts)
            {
                n++;
                // Огтлогдох дамнурууны хамгийн гүн ёроол.
                double bottom = top - Ft(300);
                foreach (var k in beams)
                {
                    BoundingBoxXYZ b = k.Value;
                    if (k.Key.Category?.Id.Value != (long)BuiltInCategory.OST_StructuralFraming) continue;
                    // Огтлолын хавтгайг хөндлөн огтолсон, огтлолын мужид байгаа дамнуруу л.
                    bool hit = c.AlongX ? b.Min.Y < c.At && b.Max.Y > c.At && b.Max.X > c.A0 && b.Min.X < c.A1 : b.Min.X < c.At && b.Max.X > c.At && b.Max.Y > c.A0 && b.Min.Y < c.A1;
                    if (hit) bottom = Math.Min(bottom, Math.Max(b.Min.Z, top - Ft(1500)));
                }
                // Харагдацын баруун = +X (X чигийн огтлол) / +Y (Y чигийн, хуудсанд 90° эргэнэ) — төлөвлөгөөтэй ижил чиг (хэрэглэгч 2026-11-15:
                // «огтлолыг эсрэг тал руу харуул»; өмнө нь толин тусгалаар гарч байв).  Revit аль чигээр үүсгэснийг шалгаж, буруу бол эсрэгээр дахин.
                // Төлөвлөгөө эргүүлсэн байж болно: огтлолын баруун чиг = шугамын тэнхлэг, төлөвлөгөөний баруун (эргэхгүй) эсвэл дээш (CCW эргэнэ) чигээр.
                XYZ axisDir = c.AlongX ? XYZ.BasisX : XYZ.BasisY, U = XYZ.BasisZ;
                double dr = axisDir.DotProduct(plan.RightDirection), du = axisDir.DotProduct(plan.UpDirection);
                c.Rot = Math.Abs(dr) < Math.Abs(du);
                XYZ R = axisDir * (c.Rot ? (du >= 0 ? 1 : -1) : (dr >= 0 ? 1 : -1));
                c.R = R;
                double mid = (c.A0 + c.A1) / 2, half = (c.A1 - c.A0) / 2, zm = (top + bottom) / 2 - Ft(100), hh = (top - bottom) / 2 + Ft(100) + Ft(150);
                XYZ o = c.AlongX ? new XYZ(mid, c.At, zm) : new XYZ(c.At, mid, zm);
                double far = Ft(Math.Max(20, ps.SlabSecFarClipMm));
                ViewSection v = null;
                foreach (double sign in new[] { 1.0, -1.0 })
                {
                    XYZ rx = R * sign;
                    Transform t = Transform.Identity;
                    t.Origin = o; t.BasisX = rx; t.BasisY = U; t.BasisZ = rx.CrossProduct(U);
                    var box = new BoundingBoxXYZ { Transform = t, Min = new XYZ(-half, -hh, -far), Max = new XYZ(half, hh, 0) };
                    try { v = ViewSection.CreateSection(doc, vft.Id, box); }
                    catch (Exception ex) { notes.Add(sl.Title + ": хэвний огтлол үүссэнгүй — " + ex.Message.Split('\n')[0]); v = null; break; }
                    doc.Regenerate();
                    if (v.RightDirection.DotProduct(R) > 0.9) break;
                    try { doc.Delete(v.Id); } catch { }
                    v = null;
                }
                if (v == null) continue;
                BbAnnoStore.MarkGenerated(v);
                try { v.Name = BbGeom.UniqueViewName(doc, sl.LevelText + " ХУЧИЛТЫН ХЭВНИЙ ОГТЛОЛ" + (sl.Zone.Length > 0 ? " " + sl.Zone : "") + " " + n); } catch { }
                if (tpl != null) { try { v.ViewTemplateId = tpl.Id; } catch { } }
                try { if (v.Scale != plan.Scale) v.Scale = plan.Scale; } catch { }
                foreach (var kv in new[] { new[] { "* Standard and Building Code (Default)", "Хучилт Хэв" }, new[] { "* Classification", "Ажлын зураг" }, new[] { "* Sub-Discipline", "Төмөр бетон бүтээц" }, new[] { "* Sub-Classification", "07 - ХУЧИЛТ" }, new[] { "* Type Designator", "3 - Огтлол" } })
                {
                    try { Parameter q = v.LookupParameter(kv[0]); if (q != null && !q.IsReadOnly && q.StorageType == StorageType.String && string.IsNullOrEmpty(q.AsString())) q.Set(kv[1]); } catch { }
                }
                try { v.CropBoxVisible = false; } catch { }
                c.View = v;
                made++;
            }
            doc.Regenerate();
            foreach (Cut c in cuts.Where(x => x.View != null)) BbPlates.HideLinks(doc, c.View);
            DimensionType dt = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(x => x.Name == DimName)
                ?? new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(x => x.Name == std.Plate.SlabGridDimType);
            foreach (Cut c in cuts.Where(x => x.View != null))
            {
                DimensionType dty = !c.Rot ? dt : new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(x => x.Name == DimName + " 2") ?? dt;
                if (Deferred != null)
                {
                    Cut cc = c; DimensionType dd = dty;
                    Deferred.Add(new KeyValuePair<string, Action>("«" + c.View.Name + "» хэмжээс", () => Dimensions(doc, cc, floors, beams, top, dd, notes, !ps.SlabSecDropDimsOnly)));
                    try { BbCrop.AnnotationCropOff(c.View); } catch { }
                    continue;
                }
                try { Dimensions(doc, c, floors, beams, top, dty, notes, !ps.SlabSecDropDimsOnly); }
                catch (Exception ex) { notes.Add("«" + c.View.Name + "»: хэмжээс — " + ex.Message.Split('\n')[0]); }
                try { BbCrop.AnnotationCropOff(c.View); } catch { }
            }
            Overlay(doc, sheet, plan, cuts.Where(x => x.View != null).ToList(), top, notes);
            if (ps.SlabSecBreakLines && Deferred != null)
            {
                var live = cuts.Where(x => x.View != null).ToList();
                Deferred.Add(new KeyValuePair<string, Action>(sl.Title + " тасархай шугам", () => BreakLines(doc, live, floors, ps, notes)));
            }
            else if (ps.SlabSecBreakLines)
            {
                try { BreakLines(doc, cuts.Where(x => x.View != null).ToList(), floors, ps, notes); }
                catch (Exception ex) { notes.Add(sl.Title + ": тасархай шугам — " + ex.Message.Split('\n')[0]); }
            }
            return made;
        }

        /// <summary>Огтлолд: дамнурууны хажуу нүүрүүдийн нэг гинж (хамгийн гүн дамнурууны доор) ба дамнуруу бүрийн баруун талд «хучилт + доош гарсан өндөр».</summary>
        /// <summary>
        /// Хуудсан дээр Y чигийн (босоо) огтлолын хучилтын зурвас X чигийн (хэвтээ) огтлолыг огтлох газарт хэвтээ огтлолын хучилтыг тасархай шугамаар
        /// таслана (хэрэглэгчийн засвар 7-21: «DET-Symbol_Break_Line»).  Босоо зурвас = огтлолын шугамаас баруун тийш хучилтын зузаан.
        /// </summary>
        static void BreakLines(Document doc, List<Cut> cuts, List<Floor> floors, BbPlateStandard ps, List<string> notes)
        {
            FamilySymbol sym = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Where(s => s.FamilyName == ps.SlabSecBreakFamily).OrderBy(s => s.Name == "1=50" ? 0 : 1).FirstOrDefault();
            if (sym == null) { notes.Add("Тасархай шугамын family «" + ps.SlabSecBreakFamily + "» төсөлд алга — огтлолын огтлолцолд тавиагүй."); return; }
            if (!sym.IsActive) sym.Activate();
            BoundingBoxXYZ fb = floors[0].get_BoundingBox(null);
            double t0 = fb.Max.Z - fb.Min.Z, zmid0 = (fb.Max.Z + fb.Min.Z) / 2;
            foreach (Cut h in cuts.Where(x => !x.Rot))
                foreach (Cut y in cuts.Where(x => x.Rot))
                {
                    if (h.AlongX == y.AlongX) continue;
                    // Огтлолцлын цэг (загварт) ба хэвтээ огтлолын баруун чиг.
                    XYZ cross = h.AlongX ? new XYZ(y.At, h.At, 0) : new XYZ(h.At, y.At, 0);
                    XYZ hr = h.R ?? h.View.RightDirection;
                    double t = t0, zmid = zmid0;
                    if (floors.Count > 1)
                    {
                        // Огтлолцлын цэг дэх хавтан.
                        View hv = h.View;
                        double ur = (cross - hv.Origin).DotProduct(hv.RightDirection);
                        double[] zr = null;
                        foreach (Floor fl in floors)
                        {
                            double[] z = BbFrameSectionFix.SlabZ(fl, hv.Origin, hv.ViewDirection, hv.RightDirection, ur, ur - Ft(300), ur + Ft(300));
                            if (z != null && (zr == null || z[1] > zr[1])) zr = z;
                        }
                        if (zr == null) continue;
                        t = zr[1] - zr[0]; zmid = (zr[0] + zr[1]) / 2;
                    }
                    // Огтлолцох уу: босоо огтлолын x нь хэвтээгийн мужид, хэвтээгийн y нь босоогийн мужид.
                    if (y.At < h.S0 - Ft(50) || y.At > h.S1 + Ft(50) || h.At < y.S0 - Ft(50) || h.At > y.S1 + Ft(50)) continue;
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            View v = h.View;
                            // Эргэсэн (босоо) зурвасын хучилт: огтлолын шугамаас төлөвлөгөөний баруун тийш зузаанаараа.
                            XYZ want = new XYZ(cross.X + hr.X * t / 2, cross.Y + hr.Y * t / 2, zmid);
                            FamilyInstance fi = doc.Create.NewFamilyInstance(want, sym, v);
                            doc.Regenerate();
                            BoundingBoxXYZ bb = fi.get_BoundingBox(v);
                            if (bb != null)
                            {
                                XYZ c = (bb.Min + bb.Max) / 2;
                                XYZ by = v.RightDirection * (want - c).DotProduct(v.RightDirection) + v.UpDirection * (want - c).DotProduct(v.UpDirection);
                                if (by.GetLength() > 1e-6) ElementTransformUtils.MoveElement(doc, fi.Id, by);
                            }
                            st.Commit();
                        }
                        catch { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); }
                    }
                }
        }

        static void Dimensions(Document doc, Cut c, List<Floor> floors, List<KeyValuePair<Element, BoundingBoxXYZ>> beams, double top, DimensionType dt, List<string> notes, bool widthChain)
        {
            Floor f = floors[0];
            ViewSection v = c.View;
            XYZ R = v.RightDirection;
            double sc = Math.Max(1, v.Scale);
            Reference fTop = HostObjectUtils.GetTopFaces(f).FirstOrDefault(), fBot = HostObjectUtils.GetBottomFaces(f).FirstOrDefault();
            double slabBot = f.get_BoundingBox(null).Min.Z;
            var sides = new List<KeyValuePair<double, Reference>>();
            double deepest = slabBot;
            // Огтлолын хавтгай: шугам дээрх цэг.
            double planeAt = c.At;
            foreach (var k in beams)
            {
                BoundingBoxXYZ b = k.Value;
                double b0 = c.AlongX ? b.Min.Y : b.Min.X, b1 = c.AlongX ? b.Max.Y : b.Max.X;        // шугамд перпендикуляр хүрээ
                double r0 = c.AlongX ? b.Min.X : b.Min.Y, r1 = c.AlongX ? b.Max.X : b.Max.Y;        // шугамын дагуух хүрээ
                if (b0 > planeAt - Ft(5) || b1 < planeAt + Ft(5)) continue;                            // огтлогдоогүй
                if (r1 - r0 > Ft(1500) || r0 < c.A0 || r1 > c.A1) continue;                            // хөндлөн огтлогдсон (нарийн) дамнуруу / хана л
                Reference left = null, right = null, bottom = null;
                double lx = double.MaxValue, rx = double.MinValue, bz = double.MaxValue;
                GeometryElement ge = k.Key.get_Geometry(new Options { ComputeReferences = true, View = v });
                if (ge == null) continue;
                BbElevTopChain.Walk(ge, Transform.Identity, (so, tr) =>
                {
                    foreach (Face face in so.Faces)
                    {
                        if (!(face is PlanarFace pf) || pf.Reference == null) continue;
                        XYZ nrm = tr.OfVector(pf.FaceNormal), org = tr.OfPoint(pf.Origin);
                        double along = org.DotProduct(R);
                        if (nrm.DotProduct(R) < -0.99 && along < lx) { lx = along; left = pf.Reference; }
                        else if (nrm.DotProduct(R) > 0.99 && along > rx) { rx = along; right = pf.Reference; }
                        else if (nrm.Z < -0.99 && org.Z < bz) { bz = org.Z; bottom = pf.Reference; }
                    }
                });
                if (left != null) sides.Add(new KeyValuePair<double, Reference>(lx, left));
                if (right != null) sides.Add(new KeyValuePair<double, Reference>(rx, right));
                if (bz < double.MaxValue) deepest = Math.Min(deepest, bz);
                // Олон хавтантай түвшинд: энэ дамнурууны дэргэдэх хавтан (дээд нүүр нь хамгийн өндөр, ёроол нь дамнурууны ёроолоос дээш).
                Reference bTop = fTop, bBot = fBot;
                double bSlabBot = slabBot, bTopZ = top;
                if (floors.Count > 1 && lx < double.MaxValue && rx > double.MinValue && bz < double.MaxValue)
                {
                    double uo = v.Origin.DotProduct(R);
                    Floor pick = null; double[] pz = null;
                    foreach (Floor fl in floors)
                    {
                        double[] z = BbFrameSectionFix.SlabZ(fl, v.Origin, v.ViewDirection, R, rx - uo + Ft(120), lx - uo - Ft(400), rx - uo + Ft(400));
                        if (z == null || z[0] < bz + Ft(20)) continue;
                        if (pz == null || z[1] > pz[1]) { pz = z; pick = fl; }
                    }
                    if (pick == null) continue;
                    bTop = HostObjectUtils.GetTopFaces(pick).FirstOrDefault(); bBot = HostObjectUtils.GetBottomFaces(pick).FirstOrDefault();
                    bSlabBot = pz[0]; bTopZ = pz[1];
                }
                // Босоо: хучилтын дээд, доод нүүр, дамнурууны ёроол — дамнурууны баруун талд 2.5 мм (цаас).
                if (bottom != null && bTop != null && bBot != null && bz < bSlabBot - Ft(20) && lx < double.MaxValue)
                {
                    var ra = new ReferenceArray();
                    ra.Append(bTop); ra.Append(bBot); ra.Append(bottom);
                    // Дамнурууны зүүн талд 2.5 мм (цаас) — хэрэглэгчийн 7-21.
                    XYZ p = v.Origin + R * (lx - Ft(2.5 * sc) - v.Origin.DotProduct(R));
                    p = new XYZ(p.X, p.Y, bTopZ);
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            Line ln = Line.CreateBound(new XYZ(p.X, p.Y, bz - 1), new XYZ(p.X, p.Y, bTopZ + 1));
                            Dimension d = dt != null ? doc.Create.NewDimension(v, ln, ra, dt) : doc.Create.NewDimension(v, ln, ra);
                            if (d == null) st.RollBack();
                            else
                            {
                                // Тоог хэрэглэгчийн 7-21 шиг: хучилтын зузаан дээд нүүрний ДЭЭР (1.75 мм цаас), богино (< 3.5 мм) доош гарсан өндөр ёроолын ДООР (1.9 мм).
                                try
                                {
                                    doc.Regenerate();
                                    double slabT = bTopZ - bSlabBot;
                                    XYZ up = v.UpDirection;
                                    foreach (DimensionSegment sg in d.Segments)
                                    {
                                        double val = sg.Value ?? 0;
                                        XYZ tp = sg.TextPosition;
                                        double cur = tp.DotProduct(up), mid = sg.Origin.DotProduct(up);
                                        if (Math.Abs(val - slabT) < Ft(1) && mid > bSlabBot) sg.TextPosition = tp + up * (mid + val / 2 + Ft(1.75 * sc) - cur);
                                        else if (val < Ft(3.5 * sc)) sg.TextPosition = tp + up * (mid - val / 2 - Ft(1.9 * sc) - cur);
                                    }
                                }
                                catch { }
                                st.Commit();
                            }
                        }
                        catch { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); }
                    }
                }
            }
            // Гинж: ижил байрлалтай нүүрийг нэг удаа.
            var chain = new List<KeyValuePair<double, Reference>>();
            foreach (var s in sides.OrderBy(x => x.Key)) if (chain.Count == 0 || s.Key - chain[chain.Count - 1].Key > Ft(5)) chain.Add(s);
            if (widthChain && chain.Count >= 2)
            {
                var ra = new ReferenceArray();
                foreach (var s in chain) ra.Append(s.Value);
                double z = deepest - Ft(4 * sc);
                XYZ a = v.Origin + R * (chain[0].Key - 1 - v.Origin.DotProduct(R)), b2 = v.Origin + R * (chain[chain.Count - 1].Key + 1 - v.Origin.DotProduct(R));
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        Line ln = Line.CreateBound(new XYZ(a.X, a.Y, z), new XYZ(b2.X, b2.Y, z));
                        Dimension d = dt != null ? doc.Create.NewDimension(v, ln, ra, dt) : doc.Create.NewDimension(v, ln, ra);
                        if (d == null) st.RollBack(); else st.Commit();
                    }
                    catch (Exception ex) { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); notes.Add("«" + v.Name + "»: өргөний гинж — " + ex.Message.Split('\n')[0]); }
                }
            }
        }

        /// <summary>Огтлолын viewport-ыг төлөвлөгөөний viewport дээр: огтлолын шугам дээрх хучилтын дээд нүүрийн цэг хоёр харагдацад хуудасны нэг цэгт.</summary>
        static void Overlay(Document doc, ViewSheet sheet, View plan, List<Cut> cuts, double top, List<string> notes)
        {
            Viewport pv = sheet.GetAllViewports().Select(id => doc.GetElement(id) as Viewport).FirstOrDefault(x => x != null && x.ViewId == plan.Id);
            if (pv == null) return;
            ElementId empty = BbSheets.EmptyTitleViewportType(doc);
            foreach (Cut c in cuts)
            {
                try
                {
                    if (!Viewport.CanAddViewToSheet(doc, sheet.Id, c.View.Id)) continue;
                    Viewport vp = Viewport.Create(doc, sheet.Id, c.View.Id, pv.GetBoxCenter());
                    if (vp == null) continue;
                    if (empty != null && empty != ElementId.InvalidElementId) { try { vp.ChangeTypeId(empty); } catch { } }
                    if (c.Rot) { try { vp.Rotation = ViewportRotation.Counterclockwise; } catch { } }
                    doc.Regenerate();
                    double mid = (c.A0 + c.A1) / 2;
                    XYZ q = c.AlongX ? new XYZ(mid, c.At, top) : new XYZ(c.At, mid, top);
                    XYZ want = OnSheet(pv, plan, q), have = OnSheet(vp, c.View, q);
                    if (want == null || have == null) { notes.Add("«" + c.View.Name + "»: хуудсан дээр давхцуулж чадсангүй (проекцийн хувиргалт алга)."); continue; }
                    XYZ bc = vp.GetBoxCenter();
                    vp.SetBoxCenter(new XYZ(bc.X + want.X - have.X, bc.Y + want.Y - have.Y, bc.Z));
                }
                catch (Exception ex) { notes.Add("«" + c.View.Name + "»: хуудсанд тавигдсангүй — " + ex.Message.Split('\n')[0]); }
            }
        }

        static XYZ OnSheet(Viewport vp, View v, XYZ model)
        {
            try
            {
                IList<TransformWithBoundary> ts = v.GetModelToProjectionTransforms();
                if (ts == null || ts.Count == 0) return null;
                XYZ pr = ts[0].GetModelToProjectionTransform().OfPoint(model);
                XYZ s = vp.GetProjectionToSheetTransform().OfPoint(new XYZ(pr.X, pr.Y, 0));
                return s;
            }
            catch { return null; }
        }
    }
}
