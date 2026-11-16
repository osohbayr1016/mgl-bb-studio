using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «БАГАНА, ДАМНУРУУНЫ БАЙГУУЛАЛТ» хуудсуудын жижиг огтлол (S1 …, 1:50, «3.2 Рамын Огтлол»)-ыг загвар өөрчлөгдсөний дараа засна
    /// (хэрэглэгч 2026-11-16, GATEWAY C: гишүүн солигдоход хэмжээс устаж, тасархай шугам хуучин түвшинд үлддэг).  Эрүүл 40 огтлолоос хэмжсэн загвар:
    ///   · доор: дамнурууны өргөн — тэнхлэг дамнуруун дотор бол «хагас | хагас» (ёроолоос 300 мм доор) ба нийт (түүнээс 370 доор), үгүй бол зөвхөн нийт (270 доор);
    ///   · баруун талд: «хучилтын зузаан | доош гарсан өндөр» гинж (баруун нүүрнээс 690 мм), нийт өндөр (1040 мм);
    ///   · тасархай шугам (DET-Symbol_Break_Line) хучилтын зузааны дунд;
    ///   · хучилтын дээд нүүр түвшнээс өөр бол түвшний заалт (байгаа төрлөөр).
    /// Байгаа зөв хэмжээсийг хөндөхгүй — зөвхөн ДУТУУГ нөхнө; огтлолын гишүүнд хамааралгүй болсон (crop-оос хол / зөвхөн хучилтын үлдэгдэл) хэмжээсийг устгана.
    /// Нэг л хөндлөн огтлогдсон дамнуруутай, 7 м-ээс нарийн огтлолд; бусдыг тайланд дурдана.  ⚠️ Нээлттэй Transaction-ГҮЙ үед (өөрөө TransactionGroup нээнэ).
    /// </summary>
    internal static class BbFrameSectionFix
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public sealed class Result
        {
            public int Sections, Fixed, DimsAdded, DimsRemoved, BreaksMoved, SpotsAdded, Skipped;
            public readonly List<string> Lines = new List<string>();
        }

        sealed class Beam
        {
            public FamilyInstance E;
            public Reference Left, Right, Bottom, Top;
            public double U0 = double.MaxValue, U1 = double.MinValue, Z0 = double.MaxValue, Z1 = double.MinValue;
        }

        public static Result Run(Document doc, string sheetPrefix, bool dry)
        {
            var res = new Result();
            // Огтлол бүр тусдаа гүйлгээ (нэг огтлолын хүчингүй лавлагаа бусдыг буцаахгүй), бүгд нэг бүлэгт — Ctrl+Z нэг алхам.
            using (var tg = new TransactionGroup(doc, "MGL ББ: рамын огтлол засах"))
            {
            if (!dry) tg.Start();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Where(x => x.SheetNumber.StartsWith(sheetPrefix, StringComparison.Ordinal)).OrderBy(x => x.SheetNumber, StringComparer.Ordinal))
                foreach (ElementId id in sh.GetAllViewports())
                {
                    if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is ViewSection v)) continue;
                    if ((doc.GetElement(v.GetTypeId())?.Name ?? "").IndexOf("Рамын Огтлол", StringComparison.OrdinalIgnoreCase) < 0 || v.Scale > 50) continue;
                    res.Sections++;
                    int a0 = res.DimsAdded, r0 = res.DimsRemoved, m0 = res.BreaksMoved, s0 = res.SpotsAdded, f0 = res.Fixed;
                    using (var t = new Transaction(doc, "MGL ББ: рамын огтлол «" + v.Name + "»"))
                    {
                        if (!dry) { t.Start(); Quiet(t); }
                        try
                        {
                            string line = One(doc, v, dry, res);
                            if (!dry)
                            {
                                TransactionStatus ts = line == null ? t.RollBack() : t.Commit();
                                if (line != null && ts != TransactionStatus.Committed)
                                {
                                    res.DimsAdded = a0; res.DimsRemoved = r0; res.BreaksMoved = m0; res.SpotsAdded = s0; res.Fixed = f0; res.Skipped++;
                                    line = "БУЦААГДСАН (" + string.Join(" | ", RollBackOnError.Last.Take(2)) + ") — хийх байсан: " + line;
                                }
                            }
                            if (line != null) res.Lines.Add(sh.SheetNumber + " «" + v.Name + "»: " + line);
                        }
                        catch (Exception ex)
                        {
                            if (!dry && t.HasStarted() && !t.HasEnded()) t.RollBack();
                            res.Skipped++; res.Lines.Add(sh.SheetNumber + " «" + v.Name + "»: алдаа — " + ex.Message.Split((char)10)[0]);
                        }
                    }
                }
            if (!dry) { if (res.Fixed > 0) tg.Assimilate(); else tg.RollBack(); }
            }
            return res;
        }

        /// <summary>Анхааруулгыг арилгаж, АЛДАА гарвал цонх гаргалгүй гүйлгээг буцаана (хэрэглэгчийн Revit-д «dimension references … invalid» цонх
        /// ажлыг зогсоож байсан — 2026-11-16).</summary>
        internal sealed class RollBackOnError : IFailuresPreprocessor
        {
            [ThreadStatic] public static List<string> LastStore;
            public static List<string> Last { get { return LastStore ?? (LastStore = new List<string>()); } }
            public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
            {
                bool error = false;
                foreach (FailureMessageAccessor f in fa.GetFailureMessages())
                {
                    if (f.GetSeverity() == FailureSeverity.Warning) { fa.DeleteWarning(f); continue; }
                    error = true;
                    try { Last.Add(f.GetDescriptionText()); } catch { }
                }
                return error ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
            }
        }

        internal static void Quiet(Transaction t)
        {
            RollBackOnError.Last.Clear();
            FailureHandlingOptions fh = t.GetFailureHandlingOptions();
            fh.SetFailuresPreprocessor(new RollBackOnError());
            fh.SetClearAfterRollback(true);
            fh.SetForcedModalHandling(false);
            t.SetFailureHandlingOptions(fh);
        }

        /// <summary>
        /// Хучилтын ХЭВНИЙ БАЙГУУЛАЛТ-ын давхцуулсан огтлолууд («7.4 Хучилтын хэвний огтлол», олон дамнуруутай): хөндлөн огтлогдсон дамнуруу бүрд босоо
        /// хэмжээс (хучилтын зузаан | доош гарсан өндөр) алга болсон бол нөхнө — дамнурууны баруун талд 2.5 мм (цаас).  Гинжний үлдэгдэл (зөвхөн
        /// хучилтын зузаан, тэр дамнурууны хажууд) ба утгагүй урт хэмжээсийг (crop-оос 2 дахин урт хэсэгтэй) устгана.  Бусдыг хөндөхгүй.
        /// ⚠️ Нээлттэй Transaction-ГҮЙ үед.
        /// </summary>
        public static Result RunSlabForm(Document doc, string sheetPrefix, bool dry)
        {
            var res = new Result();
            using (var tg = new TransactionGroup(doc, "MGL ББ: хэвний огтлол засах"))
            {
                if (!dry) tg.Start();
                foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                    .Where(x => x.SheetNumber.StartsWith(sheetPrefix, StringComparison.Ordinal)).OrderBy(x => x.SheetNumber, StringComparer.Ordinal))
                    foreach (ElementId id in sh.GetAllViewports())
                    {
                        if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is ViewSection v)) continue;
                        if ((doc.GetElement(v.GetTypeId())?.Name ?? "").IndexOf("Хучилтын хэвний огтлол", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        res.Sections++;
                        int a0 = res.DimsAdded, r0 = res.DimsRemoved, f0 = res.Fixed;
                        using (var t = new Transaction(doc, "MGL ББ: хэвний огтлол «" + v.Name + "»"))
                        {
                            if (!dry) { t.Start(); Quiet(t); }
                            try
                            {
                                string line = SlabFormOne(doc, v, dry, res);
                                if (!dry)
                                {
                                    TransactionStatus ts = line == null ? t.RollBack() : t.Commit();
                                    if (line != null && ts != TransactionStatus.Committed)
                                    {
                                        res.DimsAdded = a0; res.DimsRemoved = r0; res.Fixed = f0; res.Skipped++;
                                        line = "БУЦААГДСАН (" + string.Join(" | ", RollBackOnError.Last.Take(2)) + ") — хийх байсан: " + line;
                                    }
                                }
                                if (line != null) res.Lines.Add(sh.SheetNumber + " «" + v.Name + "»: " + line);
                            }
                            catch (Exception ex)
                            {
                                if (!dry && t.HasStarted() && !t.HasEnded()) t.RollBack();
                                res.Skipped++; res.Lines.Add(sh.SheetNumber + " «" + v.Name + "»: алдаа — " + ex.Message.Split((char)10)[0]);
                            }
                        }
                    }
                if (!dry) { if (res.Fixed > 0) tg.Assimilate(); else tg.RollBack(); }
            }
            return res;
        }

        static string SlabFormOne(Document doc, ViewSection v, bool dry, Result res)
        {
            XYZ o = v.Origin, rt = v.RightDirection, vd = v.ViewDirection;
            BoundingBoxXYZ cb = v.CropBox;
            XYZ c0 = cb.Transform.OfPoint(cb.Min), c1 = cb.Transform.OfPoint(cb.Max);
            Func<XYZ, double> U = p => (p - o).DotProduct(rt);
            double cu0 = Math.Min(U(c0), U(c1)), cu1 = Math.Max(U(c0), U(c1));
            double sc = Math.Max(1, v.Scale);
            var visible = new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().Where(e => e.Category != null).ToList();
            var owned = new FilteredElementCollector(doc).OwnedByView(v.Id).WhereElementIsNotElementType().ToList();
            var dims = owned.OfType<Dimension>().Where(d => !(d is SpotDimension) && d.Curve is Line).ToList();
            Func<Dimension, List<long>> refIds = d => { try { return d.References.Cast<Reference>().Select(r => r.ElementId.Value).ToList(); } catch { return new List<long>(); } };
            Func<Dimension, double> dimU = d => U(d.NumberOfSegments > 1 ? d.Segments.get_Item(0).Origin : d.Origin);
            var floors = visible.OfType<Floor>().ToList();
            var floorIds = new HashSet<long>(floors.Select(f => f.Id.Value));

            // Утгагүй урт хэмжээс.
            var stale = new List<Dimension>();
            foreach (Dimension d in dims)
            {
                try
                {
                    double max = d.NumberOfSegments > 1 ? d.Segments.Cast<DimensionSegment>().Max(x => x.Value ?? 0) : d.Value ?? 0;
                    if (max > 2 * (cu1 - cu0) + Ft(1000)) stale.Add(d);
                }
                catch { }
            }
            var vdims = dims.Where(d => !stale.Contains(d) && Math.Abs(((Line)d.Curve).Direction.Z) > 0.9).ToList();
            var dimmed = new HashSet<long>(vdims.SelectMany(refIds));

            var todo = new List<string>();
            var add = new List<KeyValuePair<Beam, object[]>>();
            foreach (FamilyInstance fi in visible.OfType<FamilyInstance>().Where(e => e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming))
            {
                if (dimmed.Contains(fi.Id.Value)) continue;
                if (!(fi.Location is LocationCurve lc) || !(lc.Curve is Line ln)) continue;
                double along = ln.Direction.DotProduct(vd);
                if (Math.Abs(along) < 0.94) continue;
                double tt = (o - ln.GetEndPoint(0)).DotProduct(vd) / along;
                if (tt < -Ft(50) || tt > ln.Length + Ft(50)) continue;
                double uc = U(ln.GetEndPoint(0) + ln.Direction * tt);
                if (uc < cu0 + Ft(50) || uc > cu1 - Ft(50)) continue;
                Beam b = Faces(fi, v, rt, U);
                if (b.Bottom == null || b.U1 <= b.U0) continue;
                // Хучилт: дамнурууны дээд түвшинд ойр, түүний хажууд.
                Floor slab = null; double[] best = null;
                foreach (Floor f in floors)
                {
                    double[] z = SlabZ(f, o, vd, rt, b.U1 + Ft(120), b.U0 - Ft(400), b.U1 + Ft(400));
                    if (z == null || z[0] < b.Z0 + Ft(30)) continue;
                    if (best == null || z[1] > best[1]) { best = z; slab = f; }
                }
                if (slab == null) continue;
                double drop = best[0] - b.Z0;
                if (drop < Ft(30) || drop > Ft(1500)) continue;          // 1.5 м-ээс гүн = дамнуруу биш (налуу зам / хана маягийн) — гараар
                add.Add(new KeyValuePair<Beam, object[]>(b, new object[] { slab, best }));
                todo.Add(Mm(best[1] - best[0]).ToString("0") + "|" + Mm(drop).ToString("0"));
                // Тэр дамнурууны хажуу дахь гинжний үлдэгдэл (зөвхөн хучилтын зузаан).
                foreach (Dimension d in vdims)
                {
                    if (stale.Contains(d) || d.NumberOfSegments > 1) continue;
                    List<long> ids = refIds(d);
                    if (ids.Count == 0 || !ids.All(floorIds.Contains)) continue;
                    double du = dimU(d);
                    if (du > b.U0 - Ft(700) && du < b.U1 + Ft(700)) stale.Add(d);
                }
            }
            if (add.Count == 0 && stale.Count == 0) return null;
            res.Fixed++;
            string line = (add.Count > 0 ? add.Count + " дамнуруунд хэмжээс (" + string.Join(", ", todo.Take(8)) + (todo.Count > 8 ? " …" : "") + ")" : "") + (stale.Count > 0 ? (add.Count > 0 ? "; " : "") + "хуучирсан хэмжээс " + stale.Count + " устгах" : "");
            if (dry) return line;
            DimensionType dt = vdims.Select(d => d.DimensionType).FirstOrDefault(t => t != null) ?? dims.Select(d => d.DimensionType).FirstOrDefault(t => t != null);
            foreach (Dimension d in stale.Distinct()) { try { doc.Delete(d.Id); res.DimsRemoved++; } catch { } }
            int fail = 0;
            foreach (var kv in add)
            {
                Beam b = kv.Key; Floor slab = (Floor)kv.Value[0]; double[] z = (double[])kv.Value[1];
                Reference sTop = null, sBot = null;
                try { sTop = HostObjectUtils.GetTopFaces(slab).FirstOrDefault(); sBot = HostObjectUtils.GetBottomFaces(slab).FirstOrDefault(); } catch { }
                if (sTop == null || sBot == null) { fail++; continue; }
                double u = b.U1 + Ft(2.5 * sc);
                XYZ q = o + rt * u;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        var ra = new ReferenceArray(); ra.Append(sTop); ra.Append(sBot); ra.Append(b.Bottom);
                        Line ln = Line.CreateBound(new XYZ(q.X, q.Y, b.Z0 - 1), new XYZ(q.X, q.Y, z[1] + 1));
                        Dimension d = dt != null ? doc.Create.NewDimension(v, ln, ra, dt) : doc.Create.NewDimension(v, ln, ra);
                        if (d == null) { st.RollBack(); fail++; } else { st.Commit(); res.DimsAdded++; }
                    }
                    catch { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); fail++; }
                }
            }
            return line + (fail > 0 ? "  ⚠ " + fail + " нь тавигдсангүй" : "");
        }

        /// <summary>Нэг огтлол: юу хийсэн (эсвэл хийх) тайлбар; null = зүгээр.</summary>
        static string One(Document doc, ViewSection v, bool dry, Result res)
        {
            XYZ o = v.Origin, rt = v.RightDirection, vd = v.ViewDirection;
            BoundingBoxXYZ cb = v.CropBox;
            XYZ c0 = cb.Transform.OfPoint(cb.Min), c1 = cb.Transform.OfPoint(cb.Max);
            Func<XYZ, double> U = p => (p - o).DotProduct(rt);
            double cu0 = Math.Min(U(c0), U(c1)), cu1 = Math.Max(U(c0), U(c1)), cz0 = Math.Min(c0.Z, c1.Z), cz1 = Math.Max(c0.Z, c1.Z);
            if (cu1 - cu0 > Ft(7000)) { res.Skipped++; return "өргөн огтлол (" + Mm(cu1 - cu0).ToString("0") + " мм) — гараар"; }

            // ── Хөндлөн огтлогдсон дамнуруу: тэнхлэг нь харагдацын чигтэй зэрэгцээ, огтлолын хавтгайг crop дотор огтолно.
            var cands = new List<KeyValuePair<FamilyInstance, double>>();
            var visible = new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().Where(e => e.Category != null).ToList();
            foreach (FamilyInstance fi in visible.OfType<FamilyInstance>().Where(e => e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming))
            {
                if (!(fi.Location is LocationCurve lc) || !(lc.Curve is Line ln)) continue;
                XYZ d = ln.Direction;
                double along = d.DotProduct(vd);
                if (Math.Abs(along) < 0.94) continue;
                double t = (o - ln.GetEndPoint(0)).DotProduct(vd) / along;
                if (t < -Ft(50) || t > ln.Length + Ft(50)) continue;
                XYZ hit = ln.GetEndPoint(0) + d * t;
                double u = U(hit);
                if (u < cu0 - Ft(100) || u > cu1 + Ft(100)) continue;
                cands.Add(new KeyValuePair<FamilyInstance, double>(fi, u));
            }
            if (cands.Count == 0) { res.Skipped++; return "хөндлөн огтлогдсон дамнуруу олдсонгүй — гараар"; }
            // Олон бол (үндсэн + туслах зэрэгцээ) — одоо байгаа хэмжээс аль дээр байгаагаар, эс бөгөөс crop-ын голд ойрыг.
            var owned = new FilteredElementCollector(doc).OwnedByView(v.Id).WhereElementIsNotElementType().ToList();
            var dims = owned.OfType<Dimension>().Where(d => !(d is SpotDimension) && d.Curve is Line).ToList();
            Func<Dimension, List<long>> refIds = d => { try { return d.References.Cast<Reference>().Select(r => r.ElementId.Value).ToList(); } catch { return new List<long>(); } };
            var dimmed = new HashSet<long>(dims.SelectMany(refIds));
            FamilyInstance main = cands.OrderBy(c => dimmed.Contains(c.Key.Id.Value) ? 0 : 1).ThenBy(c => Math.Abs(c.Value - (cu0 + cu1) / 2)).First().Key;
            if (cands.Count > 1) { res.Skipped++; return cands.Count + " дамнуруу огтлогдсон — хөндөөгүй (гараар шалгана)"; }

            Beam b = Faces(main, v, rt, U);
            if (b.Left == null || b.Right == null || b.Bottom == null) { res.Skipped++; return "дамнурууны нүүрний лавлагаа олдсонгүй — гараар"; }
            double width = b.U1 - b.U0;

            // ── Хучилт: дээд нүүр нь дамнурууны дээд түвшинд (±30 мм), дамнуруунд тулсан / дээгүүр нь гарсан.
            double beamTop = b.Z1;
            Floor slab = null;
            double slabTop = 0, slabBot = 0;
            var floors = new List<KeyValuePair<Floor, double[]>>();
            foreach (Floor f in visible.OfType<Floor>())
            {
                double[] z = SlabZ(f, o, vd, rt, (b.U0 + b.U1) / 2, cu0, cu1);
                if (z == null) continue;
                floors.Add(new KeyValuePair<Floor, double[]>(f, z));
            }
            foreach (var kv in floors.OrderBy(k => Math.Abs(k.Value[1] - beamTop)))
            {
                if (Math.Abs(kv.Value[1] - beamTop) > Ft(30) && !(kv.Value[1] > b.Z0 + Ft(50) && kv.Value[1] <= beamTop + Ft(30))) continue;
                slab = kv.Key; slabBot = kv.Value[0]; slabTop = kv.Value[1];
                break;
            }
            if (slab != null) beamTop = Math.Max(beamTop, slabTop);
            double drop = slab != null ? slabBot - b.Z0 : 0;

            // ── Одоо байгаа хэмжээсийн ангилал.
            long bid = main.Id.Value, sid = slab?.Id.Value ?? -1;
            bool hasHalves = false, hasWidth = false, hasChain = false, hasHeight = false;
            var stale = new List<Dimension>();
            foreach (Dimension d in dims)
            {
                Line dl = (Line)d.Curve;
                bool vert = Math.Abs(dl.Direction.Z) > 0.9;
                List<long> ids = refIds(d);
                int segs = Math.Max(1, d.NumberOfSegments);
                double du = U(d.NumberOfSegments > 1 ? d.Segments.get_Item(0).Origin : d.Origin);
                bool far = du < cu0 - Ft(2500) || du > cu1 + Ft(2500);
                bool onBeam = ids.Contains(bid);
                if (far || ids.Count == 0) { stale.Add(d); continue; }
                if (!vert)
                {
                    if (!onBeam) continue;
                    if (segs >= 2) hasHalves = true;
                    else if (Math.Abs((d.Value ?? 0) - width) < Ft(3)) hasWidth = true;
                    else stale.Add(d);                                   // хуучин өргөн
                }
                else
                {
                    if (onBeam && segs >= 2 && ids.Any(i => i != bid))
                    {
                        // Гинж ӨӨР (өмнөх) хучилтад холбоотой үлдсэн бол хуучирсан — одоогийн хучилтаар дахин тавина.
                        if (slab != null && ids.Any(i => i != bid && i != sid && floors.Any(f => f.Key.Id.Value == i) || (i != bid && i != sid && doc.GetElement(new ElementId(i)) is Floor))) stale.Add(d);
                        else hasChain = true;
                    }
                    else if (onBeam && segs == 1) hasHeight = true;
                    else if (!onBeam && segs == 1 && ids.All(i => floors.Any(f => f.Key.Id.Value == i) || i == sid)) stale.Add(d);   // гинжний үлдэгдэл (зөвхөн хучилтын зузаан)
                    else if (!onBeam && ids.All(i => !visible.Any(e => e.Id.Value == i))) stale.Add(d);
                }
            }
            Grid grid = visible.OfType<Grid>().FirstOrDefault(g => g.Curve is Line gl && Math.Abs(gl.Direction.DotProduct(vd)) > 0.94 && U(gl.Origin) > b.U0 + Ft(20) && U(gl.Origin) < b.U1 - Ft(20));
            bool wantHalves = grid != null;
            bool wantChain = slab != null && drop > Ft(30);

            // ── Тасархай шугам: хучилтын зузааны дунд биш бол.
            var moves = new List<KeyValuePair<Element, double>>();
            foreach (FamilyInstance fi in owned.OfType<FamilyInstance>().Where(x => x.Symbol.FamilyName.IndexOf("Break_Line", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                BoundingBoxXYZ fb = fi.get_BoundingBox(v);
                if (fb == null) continue;
                double fu = (U(fb.Min) + U(fb.Max)) / 2, fz = (fb.Min.Z + fb.Max.Z) / 2;
                if (Math.Abs(fb.Max.Z - fb.Min.Z) > Ft(600)) continue;                     // босоо (хана / баганын) тасархай — хөндөхгүй
                double[] best = null;
                foreach (var kv in floors)
                {
                    double[] z = SlabZ(kv.Key, o, vd, rt, fu, fu - Ft(60), fu + Ft(60));
                    if (z == null) continue;
                    if (best == null || Math.Abs((z[0] + z[1]) / 2 - fz) < Math.Abs((best[0] + best[1]) / 2 - fz)) best = z;
                }
                if (best == null && slab != null) best = new[] { slabBot, slabTop };
                if (best == null) continue;
                double dz = (best[0] + best[1]) / 2 - fz;
                if (Math.Abs(dz) > Ft(60)) moves.Add(new KeyValuePair<Element, double>(fi, dz));
            }

            // ── Түвшний заалт: хучилтын дээд нүүр харагдаж буй түвшнээс өөр бөгөөд заалт алга.
            Level lv = visible.OfType<Level>().OrderBy(l => Math.Abs(l.ProjectElevation - beamTop)).FirstOrDefault();
            bool hasSpot = owned.OfType<SpotDimension>().Any();
            bool wantSpot = lv != null && Math.Abs(lv.ProjectElevation - beamTop) > Ft(20) && !hasSpot;

            var todo = new List<string>();
            if (wantHalves && !hasHalves) todo.Add("өргөний хагасууд");
            if (!hasWidth) todo.Add("нийт өргөн " + Mm(width).ToString("0"));
            if (wantChain && !hasChain) todo.Add("хучилт " + Mm(slabTop - slabBot).ToString("0") + " | доош " + Mm(drop).ToString("0"));
            if (!hasHeight) todo.Add("нийт өндөр " + Mm(beamTop - b.Z0).ToString("0"));
            if (stale.Count > 0) todo.Add("хуучирсан хэмжээс " + stale.Count + " устгах");
            if (moves.Count > 0) todo.Add("тасархай шугам " + moves.Count + " зөөх (" + string.Join(", ", moves.Select(m => Mm(m.Value).ToString("+0;-0"))) + " мм)");
            // Түвшний заалтыг зөвхөн өөр засвартай (эвдэрсэн) огтлолд нэмнэ.
            if (wantSpot && todo.Count > 0) todo.Add("түвшний заалт"); else wantSpot = false;
            if (todo.Count == 0) return null;
            res.Fixed++;
            if (dry) return string.Join("; ", todo);

            DimensionType dt = dims.Select(d => d.DimensionType).FirstOrDefault(t => t != null)
                ?? new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(x => x.Name == "Арматур хэмжээ - 2.0 / Алхам");
            foreach (Dimension d in stale) { try { doc.Delete(d.Id); res.DimsRemoved++; } catch { } }
            foreach (var m in moves) { try { ElementTransformUtils.MoveElement(doc, m.Key.Id, new XYZ(0, 0, m.Value)); res.BreaksMoved++; } catch { } }
            Func<double, double, XYZ> P = (u, z) => { XYZ q = o + rt * u; return new XYZ(q.X, q.Y, z); };
            var fails = new List<string>();
            Action<ReferenceArray, XYZ, XYZ, string> add = (ra, p, q, what) =>
            {
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        Dimension d = dt != null ? doc.Create.NewDimension(v, Line.CreateBound(p, q), ra, dt) : doc.Create.NewDimension(v, Line.CreateBound(p, q), ra);
                        if (d == null) { st.RollBack(); fails.Add(what); } else { st.Commit(); res.DimsAdded++; }
                    }
                    catch (Exception ex) { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); fails.Add(what + " (" + ex.Message.Split((char)10)[0] + ")"); }
                }
            };
            double zHalf = b.Z0 - Ft(300), zWidth = wantHalves || hasHalves ? b.Z0 - Ft(670) : b.Z0 - Ft(270);
            if (wantHalves && !hasHalves)
            {
                var ra = new ReferenceArray(); ra.Append(b.Left); ra.Append(new Reference(grid)); ra.Append(b.Right);
                add(ra, P(b.U0 - 1, zHalf), P(b.U1 + 1, zHalf), "хагасууд");
            }
            if (!hasWidth)
            {
                var ra = new ReferenceArray(); ra.Append(b.Left); ra.Append(b.Right);
                add(ra, P(b.U0 - 1, zWidth), P(b.U1 + 1, zWidth), "нийт өргөн");
            }
            double uChain = b.U1 + Ft(690), uHeight = b.U1 + Ft(1040);
            Reference sTop = null, sBot = null;
            if (slab != null)
            {
                try { sTop = HostObjectUtils.GetTopFaces(slab).FirstOrDefault(); sBot = HostObjectUtils.GetBottomFaces(slab).FirstOrDefault(); } catch { }
            }
            if (wantChain && !hasChain && sTop != null && sBot != null)
            {
                var ra = new ReferenceArray(); ra.Append(sTop); ra.Append(sBot); ra.Append(b.Bottom);
                add(ra, P(uChain, b.Z0 - 1), P(uChain, beamTop + 1), "гинж");
            }
            if (!hasHeight)
            {
                Reference top = b.Top != null && Math.Abs(b.Z1 - beamTop) < Ft(5) ? b.Top : sTop ?? b.Top;
                if (top != null)
                {
                    var ra = new ReferenceArray(); ra.Append(top); ra.Append(b.Bottom);
                    add(ra, P(uHeight, b.Z0 - 1), P(uHeight, beamTop + 1), "нийт өндөр");
                }
                else fails.Add("нийт өндөр (дээд нүүрний лавлагаа алга)");
            }
            if (wantSpot)
            {
                try
                {
                    SpotDimensionType spt = new FilteredElementCollector(doc).OfClass(typeof(SpotDimensionType)).Cast<SpotDimensionType>().FirstOrDefault(x => x.Name.IndexOf("Огтлол - Түвшний заалт", StringComparison.Ordinal) >= 0);
                    Reference rf = sTop ?? b.Top;
                    if (rf != null)
                    {
                        XYZ at = P(b.U1 + Ft(300), beamTop);
                        SpotDimension sd = doc.Create.NewSpotElevation(v, rf, at, at + rt * Ft(200) + XYZ.BasisZ * Ft(200), at + rt * Ft(600) + XYZ.BasisZ * Ft(200), at, false);
                        if (sd != null) { if (spt != null) { try { sd.ChangeTypeId(spt.Id); } catch { } } res.SpotsAdded++; }
                    }
                }
                catch (Exception ex) { fails.Add("түвшний заалт (" + ex.Message.Split((char)10)[0] + ")"); }
            }
            return string.Join("; ", todo) + (fails.Count > 0 ? "  ⚠ болоогүй: " + string.Join(", ", fails) : "");
        }

        /// <summary>Дамнурууны энэ харагдац дахь нүүрнүүд: зүүн / баруун (харагдацын баруун тэнхлэгт перпендикуляр), ёроол, дээд.</summary>
        static Beam Faces(FamilyInstance fi, View v, XYZ rt, Func<XYZ, double> U)
        {
            var b = new Beam { E = fi };
            GeometryElement ge = fi.get_Geometry(new Options { ComputeReferences = true, View = v });
            if (ge == null) return b;
            BbElevTopChain.Walk(ge, Transform.Identity, (so, tr) =>
            {
                foreach (Face face in so.Faces)
                {
                    if (!(face is PlanarFace pf) || pf.Reference == null) continue;
                    XYZ n = tr.OfVector(pf.FaceNormal), org = tr.OfPoint(pf.Origin);
                    double dr = n.DotProduct(rt);
                    if (dr < -0.99) { double u = U(org); if (u < b.U0) { b.U0 = u; b.Left = pf.Reference; } }
                    else if (dr > 0.99) { double u = U(org); if (u > b.U1) { b.U1 = u; b.Right = pf.Reference; } }
                    else if (n.Z < -0.99) { if (org.Z < b.Z0) { b.Z0 = org.Z; b.Bottom = pf.Reference; } }
                    else if (n.Z > 0.99) { if (org.Z > b.Z1) { b.Z1 = org.Z; b.Top = pf.Reference; } }
                }
            });
            if (b.Z1 == double.MinValue) { BoundingBoxXYZ bb = fi.get_BoundingBox(null); if (bb != null) b.Z1 = bb.Max.Z; }
            return b;
        }

        /// <summary>
        /// Хучилтын огтлолын хавтгай дахь z муж (доод, дээд) <paramref name="u"/>-ийн ойролцоо — хавтгай дээрх босоо шугамыг биетэй огтолж.
        /// Тэр u-д хавтан байхгүй бол u0…u1 мужид хайна; огт байхгүй бол null.
        /// </summary>
        internal static double[] SlabZ(Floor f, XYZ o, XYZ vd, XYZ rt, double u, double u0, double u1)
        {
            BoundingBoxXYZ bb = f.get_BoundingBox(null);
            if (bb == null) return null;
            var solids = new List<Solid>();
            try { BbElevTopChain.Walk(f.get_Geometry(new Options()), Transform.Identity, (so, tr) => { if (so.Volume > 1e-6) solids.Add(tr.IsIdentity ? so : SolidUtils.CreateTransformed(so, tr)); }); } catch { }
            if (solids.Count == 0) return null;
            var us = new List<double> { u };
            for (int i = 0; i <= 8; i++) us.Add(u0 + (u1 - u0) * i / 8);
            foreach (double uu in us)
            {
                XYZ p = o + rt * uu - vd * Ft(15);          // хавтгайн ард 15 мм (огтлогдсон биетийн дотор)
                Line ray = Line.CreateBound(new XYZ(p.X, p.Y, bb.Min.Z - 1), new XYZ(p.X, p.Y, bb.Max.Z + 1));
                double z0 = double.MaxValue, z1 = double.MinValue;
                foreach (Solid so in solids)
                {
                    try
                    {
                        SolidCurveIntersection ix = so.IntersectWithCurve(ray, new SolidCurveIntersectionOptions());
                        for (int i = 0; i < ix.SegmentCount; i++)
                        {
                            Curve c = ix.GetCurveSegment(i);
                            z0 = Math.Min(z0, Math.Min(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z)); z1 = Math.Max(z1, Math.Max(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z));
                        }
                    }
                    catch { }
                }
                if (z1 > z0) return new[] { z0, z1 };
            }
            return null;
        }
    }
}
