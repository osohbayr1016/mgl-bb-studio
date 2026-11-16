using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Рамын байгуулалт (план) ба рамын огтлол дээр дамнурууны тэмдгийн шошго (хэрэглэгч 2026-11-16: «рамын байгуулалт огтлол дамнурууны маркыг
    /// оруул … А блок дээр хэрхэн цэгцтэй тавьсан суралцаад адил хий»).  GATEWAY A (261103) дээр хэмжсэн дүрэм:
    ///  • төрөл «MNS - TAG - BEAM : В рамке», заагчтай (чөлөөт төгсгөл — цэг дамнуруун дээр), заагч нь дамнуруунд перпендикуляр шулуун;
    ///  • ПЛАН (1:100): заагчийн цэг тэнхлэг дээр, бичвэр тэнхлэгээс ≈ 6.5 мм (цаасан дээр) зайд, дамнуруутай параллель; урт гишүүн бүрд нэг;
    ///  • ОГТЛОЛ (1:200): зөвхөн рамын хавтгайд ДАГУУ харагдах гол дамнуруунд, давхар бүрд НЭГ; цэг дамнурууны биед (дээд ирмэгээс ≈ 2.5 мм),
    ///    бичвэр түүнээс доош ≈ 5.5 мм; бүх давхарт нэг босоо шугамд.  ЗҮСЭГДСЭН дамнуруунд шошго тавихгүй.
    /// </summary>
    internal static class BbBeamTags
    {
        public const string TagFamily = "MNS - TAG - BEAM", TagType = "В рамке";
        public const double PlanHeadMm = 6.5, SecEndMm = 2.5, SecHeadMm = 5.5, MinLenPaperMm = 25, TextAlongMm = 11, TextPerpMm = 3.2;

        public static bool RotateByApi = false;

        internal sealed class Result
        {
            public int Plans, Sections, PlanTags, SecTags, Cleared, Failed;
            public readonly List<string> Log = new List<string>();
        }

        private static double Ft(double mm) { return mm / 304.8; }

        public static FamilySymbol FindType(Document doc)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_StructuralFramingTags).Cast<FamilySymbol>().ToList();
            return all.FirstOrDefault(s => s.FamilyName == TagFamily && s.Name == TagType) ?? all.FirstOrDefault(s => s.FamilyName == TagFamily);
        }

        public static bool IsPlan(View v) { return v.ViewType == ViewType.EngineeringPlan && !v.IsTemplate && (v.Name ?? "").IndexOf("ДАМНУРУУНЫ БАЙГУУЛАЛТ", StringComparison.Ordinal) >= 0 && OnSheet(v); }
        public static bool IsSection(View v) { return v.ViewType == ViewType.Section && !v.IsTemplate && (v.Name ?? "").IndexOf("РАМЫН ОГТЛОЛ", StringComparison.Ordinal) >= 0 && OnSheet(v); }
        private static bool OnSheet(View v) { string n = v.get_Parameter(BuiltInParameter.VIEWER_SHEET_NUMBER)?.AsString(); return !string.IsNullOrEmpty(n) && n != "---"; }

        private static List<IndependentTag> BeamTags(Document doc, View v)
        {
            return new FilteredElementCollector(doc, v.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()
                .Where(t => t.Category != null && t.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFramingTags).ToList();
        }

        private sealed class Beam
        {
            public FamilyInstance F; public string Mark; public XYZ P0, P1; public double X0, Y0, X1, Y1, Len, Top, Bottom, Depth, HalfW; public long Level;
        }

        private static List<Beam> Beams(Document doc, View v)
        {
            XYZ R = v.RightDirection, U = v.UpDirection, N = v.ViewDirection, O = v.Origin;
            var res = new List<Beam>();
            foreach (FamilyInstance f in new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_StructuralFraming).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                if (!(f.Location is LocationCurve lc) || !(lc.Curve is Line ln)) continue;
                BoundingBoxXYZ bb = f.get_BoundingBox(null);
                if (bb == null) continue;
                var b = new Beam { F = f, Mark = BbGeom.Mark(f), P0 = ln.GetEndPoint(0), P1 = ln.GetEndPoint(1), Top = bb.Max.Z, Bottom = bb.Min.Z };
                b.X0 = (b.P0 - O).DotProduct(R); b.Y0 = (b.P0 - O).DotProduct(U); b.X1 = (b.P1 - O).DotProduct(R); b.Y1 = (b.P1 - O).DotProduct(U);
                b.Len = Math.Sqrt(Math.Pow(b.X1 - b.X0, 2) + Math.Pow(b.Y1 - b.Y0, 2));
                b.Depth = ((b.P0 + b.P1) / 2 - O).DotProduct(N);
                Parameter lp = f.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM);
                b.Level = lp == null ? 0 : lp.AsElementId().Value;
                Parameter wp = f.Symbol.LookupParameter("b") ?? f.Symbol.LookupParameter("Өргөн") ?? f.Symbol.LookupParameter("Width");
                b.HalfW = wp != null && wp.StorageType == StorageType.Double && wp.AsDouble() > 0 ? wp.AsDouble() / 2 : Ft(250);
                res.Add(b);
            }
            return res;
        }

        private static double PtSeg(double px, double py, double ax, double ay, double bx, double by)
        {
            double dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy;
            double t = l2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((px - ax) * dx + (py - ay) * dy) / l2));
            return Math.Sqrt(Math.Pow(ax + t * dx - px, 2) + Math.Pow(ay + t * dy - py, 2));
        }

        private static IndependentTag Place(Document doc, View v, FamilySymbol sym, Beam b, XYZ end, XYZ head, double angle = 0)
        {
            var rf = new Reference(b.F);
            double deg = angle * 180 / Math.PI;
            // GATEWAY A-ийн гэр бүл дамнуруугаа дагаж эргэдэг (rotate with component) — чиглэл нь Horizontal хэвээр (A блокийн бүх шошго Horizontal).
            TagOrientation or = RotateByApi ? (Math.Abs(deg) < 3 ? TagOrientation.Horizontal : Math.Abs(Math.Abs(deg) - 90) < 3 ? TagOrientation.Vertical : TagOrientation.AnyModelDirection) : TagOrientation.Horizontal;
            IndependentTag t = IndependentTag.Create(doc, sym.Id, v.Id, rf, true, or == TagOrientation.AnyModelDirection ? TagOrientation.Horizontal : or, head);
            if (t == null) return null;
            try
            {
                if (or == TagOrientation.AnyModelDirection) { t.TagOrientation = TagOrientation.AnyModelDirection; t.RotationAngle = angle; }
                t.LeaderEndCondition = LeaderEndCondition.Free;
                Reference tr = t.GetTaggedReferences().FirstOrDefault() ?? rf;
                t.SetLeaderEnd(tr, end);
                t.TagHeadPosition = head;
                try { t.SetLeaderElbow(tr, (end + head) / 2); } catch { }
                t.TagHeadPosition = head;
            }
            catch { }
            return t;
        }

        public static Result Run(Document doc, bool dry, bool clear, string only)
        {
            var res = new Result();
            FamilySymbol sym = FindType(doc);
            if (sym == null) { res.Log.Add("Шошгоны төрөл «" + TagFamily + " : " + TagType + "» төсөлд алга."); return res; }
            res.Log.Add("tag type «" + sym.FamilyName + " : " + sym.Name + "»");
            var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => (IsPlan(v) || IsSection(v)) && (string.IsNullOrEmpty(only) || (v.Name ?? "").IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(v => v.ViewType == ViewType.Section ? 1 : 0).ThenBy(v => v.Name, StringComparer.Ordinal).ToList();
            foreach (View v in views)
            {
                using (var t = new Transaction(doc, "MGL ББ: дамнурууны шошго — " + v.Name))
                {
                    t.Start();
                    BbFrameSectionFix.Quiet(t);
                    int n = 0;
                    try
                    {
                        if (!sym.IsActive) sym.Activate();
                        if (clear) { var old = BeamTags(doc, v).Select(x => x.Id).ToList(); if (old.Count > 0) { doc.Delete(old); res.Cleared += old.Count; } }
                        n = IsPlan(v) ? Plan(doc, v, sym, res) : Section(doc, v, sym, res);
                    }
                    catch (Exception ex) { res.Log.Add("«" + v.Name + "» " + ex.GetType().Name + ": " + ex.Message); res.Failed++; }
                    if (dry) t.RollBack();
                    else if (t.Commit() != TransactionStatus.Committed) { res.Log.Add("«" + v.Name + "» буцаагдсан: " + string.Join(" | ", BbFrameSectionFix.RollBackOnError.Last.Take(2))); res.Failed++; n = 0; }
                    if (IsPlan(v)) { res.Plans++; res.PlanTags += n; } else { res.Sections++; res.SecTags += n; }
                    res.Log.Add((IsPlan(v) ? "PLAN " : "SEC  ") + "«" + v.Name + "» 1:" + v.Scale + " tags " + n);
                }
            }
            return res;
        }

        // ───────────────────────────── план
        private static int Plan(Document doc, View v, FamilySymbol sym, Result res)
        {
            XYZ R = v.RightDirection, U = v.UpDirection, O = v.Origin;
            double mm = Ft(v.Scale);   // цаасны 1 мм
            var beams = Beams(doc, v);
            var tagged = new HashSet<long>();
            var heads = new List<double[]>();   // эзлэгдсэн цэгүүд (x, y, радиус)
            foreach (IndependentTag t in new FilteredElementCollector(doc, v.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
            {
                try
                {
                    XYZ h = t.TagHeadPosition;
                    heads.Add(new[] { (h - O).DotProduct(R), (h - O).DotProduct(U), 7 * mm });
                    if (t.Category != null && t.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFramingTags)
                        foreach (Element e in t.GetTaggedLocalElements()) tagged.Add(e.Id.Value);
                }
                catch { }
            }
            foreach (Dimension d in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).Cast<Dimension>())
            {
                try
                {
                    if (d.Segments != null && d.Segments.Size > 0) { foreach (DimensionSegment s in d.Segments) { XYZ p = s.TextPosition; heads.Add(new[] { (p - O).DotProduct(R), (p - O).DotProduct(U), 4.5 * mm }); } }
                    else { XYZ p = d.TextPosition; heads.Add(new[] { (p - O).DotProduct(R), (p - O).DotProduct(U), 4.5 * mm }); }
                }
                catch { }
            }
            foreach (TextNote tn in new FilteredElementCollector(doc, v.Id).OfClass(typeof(TextNote)).Cast<TextNote>())
            {
                try { XYZ p = tn.Coord; heads.Add(new[] { (p - O).DotProduct(R), (p - O).DotProduct(U), 6 * mm }); } catch { }
            }
            var cols = new List<double[]>();
            foreach (Element c in new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType())
            {
                BoundingBoxXYZ bb = c.get_BoundingBox(null);
                if (bb == null) continue;
                XYZ m = (bb.Min + bb.Max) / 2;
                cols.Add(new[] { (m - O).DotProduct(R), (m - O).DotProduct(U), Math.Max(bb.Max.X - bb.Min.X, bb.Max.Y - bb.Min.Y) / 2 });
            }

            int n = 0;
            var markCount = new Dictionary<string, int>();
            foreach (Beam b in beams.Where(x => x.Mark.Length > 0 && x.Len > 1e-6).OrderByDescending(x => x.Len))
            {
                if (tagged.Contains(b.F.Id.Value)) { markCount[b.Mark] = (markCount.TryGetValue(b.Mark, out int k0) ? k0 : 0) + 1; continue; }
                bool longEnough = b.Len >= MinLenPaperMm * mm;
                if (!longEnough && markCount.ContainsKey(b.Mark)) continue;   // богино хэсэг: тэмдэг нь өөр газар шошготой бол алгасна
                if (b.Len < 8 * mm) continue;
                double ux = (b.X1 - b.X0) / b.Len, uy = (b.Y1 - b.Y0) / b.Len;
                if (ux < -1e-6 || (Math.Abs(ux) < 1e-6 && uy < 0)) { ux = -ux; uy = -uy; }
                double px = -uy, py = ux;   // «дээш / зүүн» тал
                double best = double.MaxValue, bex = 0, bey = 0, bhx = 0, bhy = 0;
                double[] ts = { 0.5, 0.38, 0.62, 0.28, 0.72, 0.2, 0.8 };
                for (int ti = 0; ti < ts.Length; ti++)
                    foreach (int side in new[] { 1, -1 })
                    {
                        double ex = b.X0 + (b.X1 - b.X0) * ts[ti], ey = b.Y0 + (b.Y1 - b.Y0) * ts[ti];
                        // Бичвэр дэлгэцэнд хэвтээ (C блокийн гэр бүл эргэдэггүй) — хайрцаг нь дамнуруунаас гадна үлдэх зай.
                        double tl = Math.Max(6, b.Mark.Length * 1.45) * mm;
                        double off = Math.Max(PlanHeadMm * mm, b.HalfW + (Math.Abs(px) * tl + Math.Abs(py) * TextPerpMm * mm) / 2 + 1.2 * mm);
                        double hx = ex + px * side * off, hy = ey + py * side * off;
                        double score = ti * 0.6 + (side < 0 ? 0.3 : 0);
                        // бичвэрийн хайрцгийн 3 цэг (төв, хоёр үзүүр)
                        for (int k = -1; k <= 1; k++)
                        {
                            double qx = hx + k * tl / 2, qy = hy;
                            foreach (Beam o in beams)
                            {
                                if (o == b) continue;
                                if (PtSeg(qx, qy, o.X0, o.Y0, o.X1, o.Y1) < o.HalfW + (TextPerpMm / 2 + 0.5) * mm) score += 6;
                            }
                            foreach (double[] c in cols) if (Math.Abs(qx - c[0]) < c[2] + 1.5 * mm && Math.Abs(qy - c[1]) < c[2] + 1.5 * mm) score += 8;
                            foreach (double[] h in heads) if (Math.Sqrt(Math.Pow(qx - h[0], 2) + Math.Pow(qy - h[1], 2)) < h[2]) score += 4;
                        }
                        if (score < best) { best = score; bex = ex; bey = ey; bhx = hx; bhy = hy; }
                    }
                double z = (b.P0.Z + b.P1.Z) / 2;
                XYZ e3 = O + R * bex + U * bey; e3 = new XYZ(e3.X, e3.Y, z);
                XYZ h3 = O + R * bhx + U * bhy; h3 = new XYZ(h3.X, h3.Y, z);
                if (Place(doc, v, sym, b, e3, h3, Math.Atan2(uy, ux)) == null) continue;
                heads.Add(new[] { bhx, bhy, 9 * mm });
                markCount[b.Mark] = (markCount.TryGetValue(b.Mark, out int k1) ? k1 : 0) + 1;
                n++;
            }
            return n;
        }

        // ───────────────────────────── рамын огтлол
        private static int Section(Document doc, View v, FamilySymbol sym, Result res)
        {
            XYZ R = v.RightDirection, U = v.UpDirection, N = v.ViewDirection, O = v.Origin;
            double mm = Ft(v.Scale);
            var tagged = new HashSet<long>();
            foreach (IndependentTag t in BeamTags(doc, v)) { try { foreach (Element e in t.GetTaggedLocalElements()) tagged.Add(e.Id.Value); } catch { } }
            // Рамын хавтгайд ДАГУУ харагдах гол дамнуруу (зүсэгдсэн, туслах, цаана буйг хасна).
            // Рамын тэнхлэг (харагдацын нэрийн эхний үг, жишээ нь «CX1») — хугарсан тэнхлэгт рам огтлолын хавтгайгаас холддог тул гүнээр биш тэнхлэгээр танина.
            string gname = (v.Name ?? "").Trim().Split(' ')[0];
            var segs = new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Name == gname && g.Curve is Line).Select(g => (Line)g.Curve).ToList();
            Func<Beam, bool> onGrid = b => segs.Any(l =>
            {
                XYZ a0 = l.GetEndPoint(0), a1 = l.GetEndPoint(1), d = new XYZ(a1.X - a0.X, a1.Y - a0.Y, 0).Normalize();
                a0 -= d * Ft(1500); a1 += d * Ft(1500);
                return PtSeg(b.P0.X, b.P0.Y, a0.X, a0.Y, a1.X, a1.Y) < Ft(450) && PtSeg(b.P1.X, b.P1.Y, a0.X, a0.Y, a1.X, a1.Y) < Ft(450);
            });
            var cand = Beams(doc, v).Where(b => b.Mark.Length > 0 && !BbGeom.IsAuxMark(b.Mark) && !b.Mark.StartsWith("ДТ", StringComparison.Ordinal)
                && Math.Abs((b.P1 - b.P0).Normalize().DotProduct(N)) < 0.5 && (segs.Count > 0 ? onGrid(b) : Math.Abs(b.Depth) < Ft(1500)) && b.Len >= 10 * mm).ToList();
            if (cand.Count == 0) return 0;
            var byLevel = cand.GroupBy(b => b.Level).ToList();
            var mids = byLevel.Select(g => { Beam l = g.OrderByDescending(b => b.Len).First(); return (l.X0 + l.X1) / 2; }).OrderBy(x => x).ToList();
            double target = mids[mids.Count / 2];
            // Бүх давхарт нэг босоо шугам: хэмжээсийн бичвэр, босоо хэмжээсийн шугамтай хамгийн бага давхцах x (A блок: цэгцтэй нэг баганад).
            var dimPts = new List<double[]>();
            foreach (Dimension d in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).Cast<Dimension>())
            {
                try
                {
                    if (d.Segments != null && d.Segments.Size > 0) { foreach (DimensionSegment sg in d.Segments) { XYZ p = sg.TextPosition; dimPts.Add(new[] { (p - O).DotProduct(R), (p - O).DotProduct(U) }); } }
                    else { XYZ p = d.TextPosition; dimPts.Add(new[] { (p - O).DotProduct(R), (p - O).DotProduct(U) }); }
                }
                catch { }
            }
            foreach (IndependentTag ot in new FilteredElementCollector(doc, v.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
            {
                try { XYZ p = ot.TagHeadPosition; dimPts.Add(new[] { (p - O).DotProduct(R), (p - O).DotProduct(U) }); } catch { }
            }
            double xlo = cand.Min(b => Math.Min(b.X0, b.X1)), xhi = cand.Max(b => Math.Max(b.X0, b.X1)), bestScore = double.MaxValue;
            for (double x = xlo + 8 * mm; x <= xhi - 8 * mm; x += 2 * mm)
            {
                double score = Math.Abs(x - target) / (60 * mm);
                foreach (var g in byLevel)
                {
                    Beam bb = g.FirstOrDefault(q => x >= Math.Min(q.X0, q.X1) + 7 * mm && x <= Math.Max(q.X0, q.X1) - 7 * mm);
                    if (bb == null) { score += 3; continue; }
                    double ty = bb.Top - O.Z - (SecEndMm + SecHeadMm) * mm;
                    foreach (double[] dp in dimPts) if (Math.Abs(dp[0] - x) < 9 * mm && dp[1] > ty - 4.5 * mm && dp[1] < bb.Top - O.Z + 2 * mm) score += 2;
                }
                if (score < bestScore) { bestScore = score; target = x; }
            }
            int n = 0;
            foreach (var g in byLevel)
            {
                if (g.Any(b => tagged.Contains(b.F.Id.Value))) continue;
                Beam b = g.OrderBy(x => { double lo = Math.Min(x.X0, x.X1), hi = Math.Max(x.X0, x.X1); return target < lo ? lo - target : target > hi ? target - hi : 0; }).ThenByDescending(x => x.Len).First();
                double blo = Math.Min(b.X0, b.X1), bhi = Math.Max(b.X0, b.X1), pad = Math.Min((bhi - blo) * 0.25, 8 * mm);
                double ex = Math.Max(blo + pad, Math.Min(bhi - pad, target));
                double top = b.Top - O.Z;   // огтлолд U = Z
                double ey = top - Math.Min(SecEndMm * mm, (b.Top - b.Bottom) / 2);
                XYZ e3 = O + R * ex + U * ey, h3 = O + R * ex + U * (ey - SecHeadMm * mm);
                if (Place(doc, v, sym, b, e3, h3) != null) n++;
            }
            return n;
        }

        public static string Report(Result r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("plans " + r.Plans + " tags " + r.PlanTags + " · sections " + r.Sections + " tags " + r.SecTags + " · cleared " + r.Cleared + " · failed " + r.Failed);
            foreach (string s in r.Log) sb.AppendLine(s);
            return sb.ToString();
        }
    }
}
