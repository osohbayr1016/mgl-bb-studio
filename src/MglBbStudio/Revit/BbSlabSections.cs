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
            public double At, A0, A1;    // фут
            public ViewSection View;
        }

        public static int Build(Document doc, BbSlabLevel sl, BbStandard std, View plan, ViewSheet sheet, List<string> notes)
        {
            if (sl.Floors.Count != 1 || plan == null || sheet == null) return 0;
            Floor f = sl.Floors[0];
            BoundingBoxXYZ fb = f.get_BoundingBox(null);
            Sketch sk = doc.GetElement(f.SketchId) as Sketch;
            if (fb == null || sk == null) return 0;
            var loops = new List<List<XYZ>>();
            foreach (CurveArray loop in sk.Profile) loops.Add(loop.Cast<Curve>().Select(c => c.GetEndPoint(0)).ToList());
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
                    if (hits.Count < 2 || hits.Max() - hits.Min() < Ft(2000)) continue;
                    cuts.Add(new Cut { AlongX = alongX, At = at, A0 = hits.Min() - Ft(700), A1 = hits.Max() + Ft(700) });
                }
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
                    bool hit = c.AlongX ? b.Min.Y < c.At && b.Max.Y > c.At - Ft(600) : b.Min.X < c.At + Ft(600) && b.Max.X > c.At;
                    if (hit) bottom = Math.Min(bottom, Math.Max(b.Min.Z, top - Ft(1500)));
                }
                XYZ R = c.AlongX ? XYZ.BasisX : XYZ.BasisY, U = XYZ.BasisZ, V = R.CrossProduct(U);
                double mid = (c.A0 + c.A1) / 2, half = (c.A1 - c.A0) / 2, zm = (top + bottom) / 2, hh = (top - bottom) / 2 + Ft(150);
                XYZ o = c.AlongX ? new XYZ(mid, c.At, zm) : new XYZ(c.At, mid, zm);
                Transform t = Transform.Identity;
                t.Origin = o; t.BasisX = R; t.BasisY = U; t.BasisZ = V;
                var box = new BoundingBoxXYZ { Transform = t, Min = new XYZ(-half, -hh, -Ft(600)), Max = new XYZ(half, hh, 0) };
                ViewSection v;
                try { v = ViewSection.CreateSection(doc, vft.Id, box); }
                catch (Exception ex) { notes.Add(sl.Title + ": хэвний огтлол үүссэнгүй — " + ex.Message.Split('\n')[0]); continue; }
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
                try { Dimensions(doc, c, f, beams, top, dt, notes); }
                catch (Exception ex) { notes.Add("«" + c.View.Name + "»: хэмжээс — " + ex.Message.Split('\n')[0]); }
                try { BbCrop.AnnotationCropOff(c.View); } catch { }
            }
            Overlay(doc, sheet, plan, cuts.Where(x => x.View != null).ToList(), top, notes);
            return made;
        }

        /// <summary>Огтлолд: дамнурууны хажуу нүүрүүдийн нэг гинж (хамгийн гүн дамнурууны доор) ба дамнуруу бүрийн баруун талд «хучилт + доош гарсан өндөр».</summary>
        static void Dimensions(Document doc, Cut c, Floor f, List<KeyValuePair<Element, BoundingBoxXYZ>> beams, double top, DimensionType dt, List<string> notes)
        {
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
                // Босоо: хучилтын дээд, доод нүүр, дамнурууны ёроол — дамнурууны баруун талд 2.5 мм (цаас).
                if (bottom != null && fTop != null && fBot != null && bz < slabBot - Ft(20) && rx > double.MinValue)
                {
                    var ra = new ReferenceArray();
                    ra.Append(fTop); ra.Append(fBot); ra.Append(bottom);
                    XYZ p = v.Origin + R * (rx + Ft(2.5 * sc) - v.Origin.DotProduct(R));
                    p = new XYZ(p.X, p.Y, top);
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            Line ln = Line.CreateBound(new XYZ(p.X, p.Y, bz - 1), new XYZ(p.X, p.Y, top + 1));
                            Dimension d = dt != null ? doc.Create.NewDimension(v, ln, ra, dt) : doc.Create.NewDimension(v, ln, ra);
                            if (d == null) st.RollBack(); else st.Commit();
                        }
                        catch { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); }
                    }
                }
            }
            // Гинж: ижил байрлалтай нүүрийг нэг удаа.
            var chain = new List<KeyValuePair<double, Reference>>();
            foreach (var s in sides.OrderBy(x => x.Key)) if (chain.Count == 0 || s.Key - chain[chain.Count - 1].Key > Ft(5)) chain.Add(s);
            if (chain.Count >= 2)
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
                    if (!c.AlongX) { try { vp.Rotation = ViewportRotation.Counterclockwise; } catch { } }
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
