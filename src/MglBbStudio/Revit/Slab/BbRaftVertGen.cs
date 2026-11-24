using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хавтан суурийн БОСОО НЭМЭЛТ арматурыг гүйцээх (хэрэглэгч 2026-11-16, GATEWAY C 2-15: «Тасархай хүрээг Ø12-оор»): төлөвлөгөөн дээр инженерийн зурсан
    /// шугамуудын (detail line) битүү хүрээ доторх, босоо ширхэггүй талбайг <c>d</c> диаметр, <c>step</c>×<c>step</c> тороор дүүргэнэ.
    ///   · одоо байгаа босоо ширхгээс 0.75·step-ээс ойр цэгт тавихгүй (байгааг хөндөхгүй, давхардуулахгүй);
    ///   · суурийн дээд нүүрээс эхэлсэн багана / ханын мөрөнд тавихгүй;
    ///   · ширхгийн урт = тэр цэг дэх бетоны бодит зузаан − хоёр талын 50 мм (хавтангийн биетэй босоо шугамын огтлолцлоор — нүх, гүнзгийрсэн хэсэгт зөв);
    ///   · торны фаз = хүрээн доторх одоо байгаа ширхгүүдийн давамгай фаз (тэдэнтэй нэг эгнээнд орно);
    ///   · нэг эгнээний дараалсан цэгүүд = нэг олонлог (NumberWithSpacing), одоо байгаатай ижил Partition, ижил арматурын төрөл.
    /// ⚠️ Нээлттэй Transaction ДОТОР (dry = true бол юу ч үүсгэхгүй, зөвхөн тоолно).
    /// </summary>
    internal static class BbRaftVertGen
    {
        public const string Tag = "MGL-BB-RAFT-V";
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public sealed class Result
        {
            public int RemovedSets, RemovedBars, Loops, OpenChains, Points, SkippedExisting, SkippedSupport, SkippedNoConcrete, Sets, Bars, Failed, ExistingBars;
            public string BarType = "", Partition = "";
            public readonly List<string> Notes = new List<string>();
            public readonly List<string> Zones = new List<string>();
        }

        sealed class Pt { public double X, Y, Z0, Z1; public long Host; }

        public static Result Fill(Document doc, View plan, int d, double stepMm, bool dry, BbBeamRebarGen.Outcome o, bool sync = true)
        {
            var res = new Result();
            double step = Ft(stepMm), snap = Ft(30);
            // ── 1. Хүрээнүүд: харагдацын эзэмшдэг шугамууд → битүү олон өнцөгт (үзүүр 30 мм дотор нийлнэ).
            var segs = new List<XYZ[]>();
            foreach (CurveElement ce in new FilteredElementCollector(doc).OwnedByView(plan.Id).OfClass(typeof(CurveElement)).Cast<CurveElement>())
            {
                if (!(ce.GeometryCurve is Line ln) || ln.Length < Ft(50)) continue;
                segs.Add(new[] { ln.GetEndPoint(0), ln.GetEndPoint(1) });
            }
            var loops = Chain(segs, snap, out int open);
            res.Loops = loops.Count; res.OpenChains = open;
            if (loops.Count == 0) { res.Notes.Add("Харагдацад битүү хүрээ (detail line) олдсонгүй."); return res; }

            // ── 2. Одоо байгаа босоо ширхгүүд (энэ харагдацад харагдаж буй) + хост хавтангууд.
            var exist = new List<double[]>();       // x, y, z0, z1
            var hostCount = new Dictionary<long, int>();
            var typeCount = new Dictionary<string, int>();
            var partCount = new Dictionary<string, int>();
            // Хүрээг зассаны дараа дахин ажиллуулахад (sync): ЭНЭ хэрэгслийн өмнө үүсгэсэн олонлогийн аль нэг ширхэг одоо хүрээнээс гадуур бол тэр
            // олонлогийг устгана (доторх цэгүүд нь доор дахин үүснэ).  Инженерийн гараар тавьсан ширхгийг хэзээ ч хөндөхгүй.
            var drop = new HashSet<long>();
            if (sync)
                foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
                {
                    try
                    {
                        if (r.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() != Tag) continue;
                        int n = r.NumberOfBarPositions;
                        for (int i = 0; i < n; i++)
                        {
                            if (!r.DoesBarExistAtPosition(i)) continue;
                            Line ln = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i).OfType<Line>().FirstOrDefault();
                            if (ln == null) continue;
                            XYZ p = ln.GetEndPoint(0);
                            if (!loops.Any(l => Inside(l, p.X, p.Y, Ft(10)))) { drop.Add(r.Id.Value); res.RemovedSets++; res.RemovedBars += r.Quantity; break; }
                        }
                    }
                    catch { }
                }
            foreach (Rebar r in new FilteredElementCollector(doc, plan.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (drop.Contains(r.Id.Value)) continue;
                    int n = r.NumberOfBarPositions;
                    bool vertical = false;
                    for (int i = 0; i < n; i++)
                    {
                        if (!r.DoesBarExistAtPosition(i)) continue;
                        Line ln = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i).OfType<Line>().OrderByDescending(l => l.Length).FirstOrDefault();
                        if (ln == null || Math.Abs(ln.Direction.Z) < 0.9) break;
                        vertical = true;
                        XYZ p = ln.GetEndPoint(0), q = ln.GetEndPoint(1);
                        exist.Add(new[] { p.X, p.Y, Math.Min(p.Z, q.Z), Math.Max(p.Z, q.Z) });
                    }
                    if (!vertical) continue;
                    long h = r.GetHostId().Value;
                    hostCount[h] = (hostCount.TryGetValue(h, out int hc) ? hc : 0) + 1;
                    var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                    if (bt != null && Math.Abs(Mm(bt.BarNominalDiameter) - d) < 0.6) typeCount[bt.Name] = (typeCount.TryGetValue(bt.Name, out int tc) ? tc : 0) + 1;
                    string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                    if (part.Length > 0) partCount[part] = (partCount.TryGetValue(part, out int pc) ? pc : 0) + 1;
                }
                catch { }
            }
            res.ExistingBars = exist.Count;
            res.Partition = partCount.OrderByDescending(k => k.Value).Select(k => k.Key).FirstOrDefault() ?? "ХАВТАН СУУРИЙН БОСОО НЭМЭЛТ";
            string typeName = typeCount.OrderByDescending(k => k.Value).Select(k => k.Key).FirstOrDefault();

            // ── 3. Бетон: хүрээний мужтай огтлолцох бүх хавтан (Floor) — босоо шугам ∩ биет.
            double bx0 = loops.Min(l => l.Min(p => p.X)), bx1 = loops.Max(l => l.Max(p => p.X)), by0 = loops.Min(l => l.Min(p => p.Y)), by1 = loops.Max(l => l.Max(p => p.Y));
            var hostFloors = hostCount.Keys.Select(k => doc.GetElement(new ElementId(k))).OfType<Floor>().ToList();
            if (hostFloors.Count == 0) { res.Notes.Add("Одоо байгаа босоо арматурын хост хавтан олдсонгүй — аль хавтанд тавихыг тодорхойлж чадсангүй."); return res; }
            double zTop = hostFloors.Max(f => f.get_BoundingBox(null).Max.Z), zBot = Math.Min(hostFloors.Min(f => f.get_BoundingBox(null).Min.Z), exist.Count > 0 ? exist.Min(e => e[2]) : double.MaxValue) - Ft(200);
            var slabs = new List<KeyValuePair<Floor, List<Solid>>>();
            var ol = new Outline(new XYZ(bx0, by0, zBot), new XYZ(bx1, by1, zTop + Ft(10)));
            foreach (Floor f in new FilteredElementCollector(doc).OfClass(typeof(Floor)).WherePasses(new BoundingBoxIntersectsFilter(ol)).Cast<Floor>())
            {
                BoundingBoxXYZ fb = f.get_BoundingBox(null);
                if (fb == null || fb.Max.Z > zTop + Ft(20)) continue;                      // суурийн дээд нүүрээс дээш гарсан (дээд давхрын) хавтан биш
                var sl = new List<Solid>();
                try { BbElevTopChain.Walk(f.get_Geometry(new Options()), Transform.Identity, (so, tr) => { if (so.Volume > 1e-6) sl.Add(tr.IsIdentity ? so : SolidUtils.CreateTransformed(so, tr)); }); } catch { }
                if (sl.Count > 0) slabs.Add(new KeyValuePair<Floor, List<Solid>>(f, sl));
            }
            // Суурийн дээрээс эхэлсэн багана / хана (мөр).
            var supports = new List<double[]>();
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(new BoundingBoxIntersectsFilter(new Outline(new XYZ(bx0, by0, zTop - Ft(100)), new XYZ(bx1, by1, zTop + Ft(300))))).WhereElementIsNotElementType())
            {
                long cat = e.Category?.Id.Value ?? 0;
                if (cat != (long)BuiltInCategory.OST_StructuralColumns && cat != (long)BuiltInCategory.OST_Walls) continue;
                BoundingBoxXYZ eb = e.get_BoundingBox(null);
                if (eb == null || eb.Min.Z < zTop - Ft(60) || eb.Min.Z > zTop + Ft(60)) continue;
                if (e is Wall w && w.Location is LocationCurve wl && wl.Curve is Line wline)
                {
                    // Хазгай хана: тэнхлэг + өргөнөөр (bbox биш).
                    XYZ a = wline.GetEndPoint(0), b = wline.GetEndPoint(1);
                    supports.Add(new[] { a.X, a.Y, b.X, b.Y, w.Width / 2 + Ft(30), 1 });
                }
                else supports.Add(new[] { eb.Min.X - Ft(30), eb.Min.Y - Ft(30), eb.Max.X + Ft(30), eb.Max.Y + Ft(30), 0, 0 });
            }

            // ── 4. Торны цэгүүд.
            var grid = new Dictionary<long, List<double[]>>();        // одоо байгаа ширхгийн хайлт (0.5 м нүд)
            double cell = Ft(500);
            Func<double, double, long> ck = (x, y) => ((long)Math.Floor(x / cell)) * 1000003L + (long)Math.Floor(y / cell);
            foreach (double[] e in exist) { long k = ck(e[0], e[1]); if (!grid.TryGetValue(k, out List<double[]> l)) grid[k] = l = new List<double[]>(); l.Add(e); }
            double near = 0.75 * step;
            var pts = new List<Pt>();
            int zi = 0;
            foreach (List<XYZ> loop in loops)
            {
                zi++;
                double x0 = loop.Min(p => p.X), x1 = loop.Max(p => p.X), y0 = loop.Min(p => p.Y), y1 = loop.Max(p => p.Y);
                // Фаз: хүрээн доторх одоо байгаа ширхгүүдийн давамгай (10 мм-ийн нарийвчлалаар).
                var inside = exist.Where(e => e[0] > x0 - 1e-6 && e[0] < x1 + 1e-6 && e[1] > y0 - 1e-6 && e[1] < y1 + 1e-6 && Inside(loop, e[0], e[1], Ft(20))).ToList();
                double px = Phase(inside.Select(e => e[0]), step, x0 + step / 2), py = Phase(inside.Select(e => e[1]), step, y0 + step / 2);
                int made = 0, skE = 0, skS = 0, skC = 0;
                for (double x = px + Math.Ceiling((x0 - px) / step) * step; x <= x1 + 1e-6; x += step)
                    for (double y = py + Math.Ceiling((y0 - py) / step) * step; y <= y1 + 1e-6; y += step)
                    {
                        if (!Inside(loop, x, y, Ft(10))) continue;
                        if (supports.Any(s => s[5] > 0.5 ? DistSeg(x, y, s[0], s[1], s[2], s[3]) < s[4] : x > s[0] && x < s[2] && y > s[1] && y < s[3])) { skS++; continue; }
                        // Бетон.
                        var parts = new List<double[]>();      // z0, z1, host
                        Line ray = Line.CreateBound(new XYZ(x, y, zBot - 1), new XYZ(x, y, zTop + 1));
                        foreach (var kv in slabs)
                            foreach (Solid so in kv.Value)
                            {
                                try
                                {
                                    SolidCurveIntersection ix = so.IntersectWithCurve(ray, new SolidCurveIntersectionOptions());
                                    for (int i = 0; i < ix.SegmentCount; i++)
                                    {
                                        Curve c = ix.GetCurveSegment(i);
                                        parts.Add(new[] { Math.Min(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z), Math.Max(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z), kv.Key.Id.Value });
                                    }
                                }
                                catch { }
                            }
                        if (parts.Count == 0) { skC++; continue; }
                        // Залгаа хэсгүүдийг нийлүүлнэ; хамгийн урт үргэлжилсэн бетон.
                        parts.Sort((a, b) => a[0].CompareTo(b[0]));
                        var runs = new List<double[]>();
                        foreach (double[] p in parts)
                        {
                            if (runs.Count > 0 && p[0] <= runs[runs.Count - 1][1] + Ft(5)) { double[] l = runs[runs.Count - 1]; if (p[1] - p[0] > l[3]) { l[2] = p[2]; l[3] = p[1] - p[0]; } l[1] = Math.Max(l[1], p[1]); }
                            else runs.Add(new[] { p[0], p[1], p[2], p[1] - p[0] });
                        }
                        bool any = false;
                        foreach (double[] run in runs)
                        {
                            if (run[1] - run[0] < Ft(400)) continue;
                            double z0 = run[0] + Ft(50), z1 = run[1] - Ft(50);
                            // Одоо байгаа ширхэг ойр (z давхцсан) бол алгасна.
                            bool taken = false;
                            for (int gx = -1; gx <= 1 && !taken; gx++)
                                for (int gy = -1; gy <= 1 && !taken; gy++)
                                    if (grid.TryGetValue(ck(x + gx * cell, y + gy * cell), out List<double[]> l))
                                        foreach (double[] e in l)
                                            if (Math.Abs(e[0] - x) < near && Math.Abs(e[1] - y) < near && (e[0] - x) * (e[0] - x) + (e[1] - y) * (e[1] - y) < near * near && e[3] > z0 + Ft(100) && e[2] < z1 - Ft(100)) { taken = true; break; }
                            if (taken) { skE++; continue; }
                            pts.Add(new Pt { X = x, Y = y, Z0 = z0, Z1 = z1, Host = (long)run[2] });
                            any = true; made++;
                        }
                        if (!any && runs.All(r => r[1] - r[0] < Ft(400))) skC++;
                    }
                res.SkippedExisting += skE; res.SkippedSupport += skS; res.SkippedNoConcrete += skC;
                res.Zones.Add("хүрээ " + zi + ": " + Mm(x1 - x0).ToString("0") + " × " + Mm(y1 - y0).ToString("0") + " мм — шинэ " + made + ", байгаатай давхцсан " + skE + ", багана/ханын мөр " + skS + ", бетонгүй " + skC);
            }
            res.Points = pts.Count;

            // ── 5. Эгнээ → олонлог: X дагуу эсвэл Y дагуу, аль цөөн олонлог гарахаар.
            List<List<Pt>> rows = new[] { true, false }.Select(alongX => Rows(pts, alongX, step)).OrderBy(r => r.Count).First();
            res.Sets = rows.Count; res.Bars = pts.Count;
            if (dry) return res;
            foreach (long id in drop) { try { doc.Delete(new ElementId(id)); } catch (Exception ex) { res.Notes.Add("Устгаж чадсангүй " + id + ": " + ex.Message.Split((char)10)[0]); } }
            if (drop.Count > 0) doc.Regenerate();
            if (pts.Count == 0) return res;

            var bld = new BbRebarBuilder(doc, o, res.Partition, Tag);
            RebarBarType btype = bld.BarType(d, "main", typeName != null ? new Dictionary<string, string> { { "main:" + d, typeName } } : null);
            if (btype == null) { res.Notes.Add("Ø" + d + " арматурын төрөл загварт алга."); res.Sets = res.Bars = 0; return res; }
            res.BarType = btype.Name;
            int sets = 0, bars = 0;
            foreach (List<Pt> row in rows)
            {
                Pt a = row[0];
                Element host = doc.GetElement(new ElementId(a.Host));
                XYZ norm = row.Count > 1 ? new XYZ(row[1].X - a.X, row[1].Y - a.Y, 0).Normalize() : XYZ.BasisX;
                var curve = new List<Curve> { Line.CreateBound(new XYZ(a.X, a.Y, a.Z0), new XYZ(a.X, a.Y, a.Z1)) };
                Rebar r = bld.Create(RebarStyle.Standard, btype, null, null, host, norm, curve, "босоо нэмэлт Ø" + d);
                if (r == null) { res.Failed++; continue; }
                if (row.Count > 1) bld.Layout(r, row.Count, stepMm);
                sets++; bars += row.Count;
            }
            res.Sets = sets; res.Bars = bars;
            Unobscure(doc, plan);
            return res;
        }

        /// <summary>
        /// Энэ үүсгэгчийн ширхгүүдийг төлөвлөгөөнд «View unobscured» болгоно — эс бөгөөс хавтангийн бетон дотор нуугдаж цэг болж харагдахгүй
        /// (инженерийн тавьсан ширхгүүд тийм тохиргоотой).  Нээлттэй Transaction дотор.  Тохируулсан олонлогийн тоо.
        /// </summary>
        public static int Unobscure(Document doc, View plan)
        {
            int n = 0;
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (r.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() != Tag) continue;
                    if (!r.IsUnobscuredInView(plan)) { r.SetUnobscuredInView(plan, true); n++; }
                }
                catch { }
            }
            return n;
        }

        /// <summary>Шугамуудыг үзүүрээр нь холбож битүү олон өнцөгтүүд; нээлттэй гинжний тоо <paramref name="open"/>.</summary>
        static List<List<XYZ>> Chain(List<XYZ[]> segs, double snap, out int open)
        {
            open = 0;
            var res = new List<List<XYZ>>();
            var used = new bool[segs.Count];
            Func<XYZ, XYZ, bool> same = (p, q) => Math.Abs(p.X - q.X) < snap && Math.Abs(p.Y - q.Y) < snap;
            for (int i = 0; i < segs.Count; i++)
            {
                if (used[i]) continue;
                used[i] = true;
                var path = new List<XYZ> { segs[i][0], segs[i][1] };
                for (int pass = 0; pass < 2; pass++)
                {
                    bool grew = true;
                    while (grew)
                    {
                        grew = false;
                        XYZ cur = path[path.Count - 1];
                        for (int j = 0; j < segs.Count; j++)
                        {
                            if (used[j]) continue;
                            if (same(segs[j][0], cur)) { path.Add(segs[j][1]); used[j] = true; grew = true; break; }
                            if (same(segs[j][1], cur)) { path.Add(segs[j][0]); used[j] = true; grew = true; break; }
                        }
                    }
                    path.Reverse();
                }
                if (path.Count >= 4 && same(path[0], path[path.Count - 1])) { path.RemoveAt(path.Count - 1); res.Add(path); }
                else open++;
            }
            return res;
        }

        /// <summary>Цэг олон өнцөгтийн дотор (эсвэл ирмэгээс <paramref name="tol"/> дотор) эсэх.</summary>
        static bool Inside(List<XYZ> loop, double x, double y, double tol)
        {
            bool c = false;
            for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
            {
                XYZ a = loop[i], b = loop[j];
                if (DistSeg(x, y, a.X, a.Y, b.X, b.Y) < tol) return true;
                if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) c = !c;
            }
            return c;
        }

        static double DistSeg(double x, double y, double x0, double y0, double x1, double y1)
        {
            double dx = x1 - x0, dy = y1 - y0, l2 = dx * dx + dy * dy;
            double t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((x - x0) * dx + (y - y0) * dy) / l2));
            double px = x0 + t * dx - x, py = y0 + t * dy - y;
            return Math.Sqrt(px * px + py * py);
        }

        /// <summary>Координатуудын step-ээр авсан үлдэгдлийн давамгай утга (10 мм-ийн сав); хоосон бол <paramref name="fallback"/>.</summary>
        static double Phase(IEnumerable<double> vals, double step, double fallback)
        {
            double bin = Ft(10);
            var best = vals.Select(v => (long)Math.Round((v - Math.Floor(v / step) * step) / bin)).GroupBy(k => k).OrderByDescending(g => g.Count()).FirstOrDefault();
            return best == null ? fallback : best.Key * bin;
        }

        static List<List<Pt>> Rows(List<Pt> pts, bool alongX, double step)
        {
            var res = new List<List<Pt>>();
            double tol = Ft(2);
            foreach (var g in pts.GroupBy(p => (long)Math.Round((alongX ? p.Y : p.X) / tol)).OrderBy(g => g.Key))
            {
                List<Pt> cur = null;
                foreach (Pt p in g.OrderBy(q => alongX ? q.X : q.Y))
                {
                    Pt last = cur?[cur.Count - 1];
                    if (last != null && Math.Abs((alongX ? p.X - last.X : p.Y - last.Y) - step) < tol && p.Host == last.Host && Math.Abs(p.Z0 - last.Z0) < tol && Math.Abs(p.Z1 - last.Z1) < tol) cur.Add(p);
                    else res.Add(cur = new List<Pt> { p });
                }
            }
            return res;
        }
    }
}
