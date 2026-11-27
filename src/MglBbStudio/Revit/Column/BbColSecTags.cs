using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using RevitMcpAddin.Reinforcement;
using RevitMcpAddin.Reinforcement.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын огтлолын арматурын шошгыг ЦЭГЦТЭЙ (GATEWAY A): <see cref="BbColTagLayout"/>-ын төлөвлөгөөгөөр олон хөлтэй (multi-reference)
    /// шошго — эгнээ / позиц бүрт нэг, зүүн талд баруун ирмэгээр тэгшилсэн.  Өмнө нь хөдөлгүүр ширхэг бүрт тусдаа шошго (20+) тавьж огтлол
    /// эмх замбараагүй болдог байв.  Нээлттэй Transaction-гүй үед дуудна.
    /// </summary>
    internal static class BbColSecTags
    {
        private const double Mm = 1 / 304.8;
        /// <summary>Gate-ийн оношлогоо (hcsec) — null бол бичихгүй.</summary>
        internal static List<string> HiddenDiag;

        public static int Apply(Document doc, ViewSection view, Element host, BbMemberStandard ms, BbAnnoReport rep, string mark, bool hidden = false)
        {
            if (view == null || host == null || ms == null) return 0;
            RfSectionContext ctx;
            try { ctx = RfSectionService.Analyze(doc, view, host); } catch { return 0; }
            if (ctx == null) return 0;
            // Давхар (давхцлын) ширхгийг мөн нэгтгэнэ — доод давхрын баганын арматур энэ огтлолд харагдана.
            foreach (Element other in BbGeom.ChainHostsInView(doc, view, host))
            {
                if (other.Id == host.Id) continue;
                try
                {
                    RfSectionContext c2 = RfSectionService.Analyze(doc, view, other);
                    double tol = BbGeom.Ft(45);
                    foreach (RfLongBar b in c2.Input.Longitudinal)
                        if (!ctx.Input.Longitudinal.Any(x => Math.Abs(x.Pos.X - b.Pos.X) < tol && Math.Abs(x.Pos.Y - b.Pos.Y) < tol)) ctx.Input.Longitudinal.Add(b);
                    foreach (var kv in c2.Rebars) ctx.Rebars[kv.Key] = kv.Value;
                }
                catch { }
            }
            if (ctx.Input.Longitudinal.Count == 0) return 0;

            BbFrame f = BbFrame.Of(view);
            double paper = Math.Max(1, view.Scale) * Mm;   // цаасны мм → фут
            Func<XYZ, XYZ> loc = p => f.Local(p);
            Func<RfV3, XYZ> X = v => new XYZ(v.X, v.Y, v.Z);

            var bars = new List<BbColBar>();
            foreach (RfLongBar b in ctx.Input.Longitudinal)
            {
                XYZ m = X(ctx.AnnotFrame.ToModel(b.Pos));
                XYZ l = loc(m);
                ctx.Rebars.TryGetValue(b.Id, out Rebar rb);
                bars.Add(new BbColBar { Id = b.Id, R = l.X, U = l.Y, Key = KeyOf(rb, b) });
            }
            // Хомутын хөлийн цэг тал бүрд: тухайн талын хамгийн захын цэгүүдийн (≤ 1 мм цаас) дунд өндөр.
            var stL = new List<BbColStirrup>();
            var stR = new List<BbColStirrup>();
            foreach (RfBarSample s in ctx.Input.Stirrups.GroupBy(s => s.Id).Select(g => g.First()))
            {
                if (s.Points.Count == 0) continue;
                List<XYZ> pts = s.Points.Select(p => loc(X(p))).ToList();
                double minR = pts.Min(p => p.X), maxR = pts.Max(p => p.X), u0 = pts.Min(p => p.Y), u1 = pts.Max(p => p.Y);
                var left = pts.Where(p => p.X <= minR + paper).ToList();
                var rgt = pts.Where(p => p.X >= maxR - paper).ToList();
                ctx.Rebars.TryGetValue(s.Id, out Rebar srb);
                string sk = PosKey(srb);
                stL.Add(new BbColStirrup { Id = s.Id, Key = sk, R = minR, U = left.Count > 0 ? (left.Min(p => p.Y) + left.Max(p => p.Y)) / 2 : (u0 + u1) / 2 });
                stR.Add(new BbColStirrup { Id = s.Id, Key = sk, R = maxR, U = rgt.Count > 0 ? (rgt.Min(p => p.Y) + rgt.Max(p => p.Y)) / 2 : (u0 + u1) / 2 });
            }

            // Далд багана: хөдөлгүүр Г / Т / + огтлолын хомутыг бүрэн олдоггүй (S1-д 0) — харагдацад буй энэ гишүүний хомут / холбоосыг шууд цуглуулна:
            // ижил хэлбэр, ижил тойм нэг шошготой, хөл нь хомутын ЗҮҮН хөлийн дунд (холбоосны зүүн үзүүр).
            double uLoH = bars.Min(x => x.U), uHiH = bars.Max(x => x.U);
            var barIndex = new Dictionary<long, int>();
            var barCands = new Dictionary<long, List<int>>();   // далд баганын хомут: харагдах магадлалтай ширхгүүд (гүнээр)   // шошгонд холбох ширхгийн дугаар (огтлолын гүнд харагдах)
            if (hidden)
            {
                HiddenDiag?.Add("  engine st: " + string.Join(",", stL.Select(x => x.Id + "@" + (x.R / paper).ToString("0.0") + "/" + (x.U / paper).ToString("0.0"))));
                stL.Clear(); stR.Clear();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var ties = new Dictionary<string, BbColStirrup>(StringComparer.Ordinal);
                XYZ into = -view.ViewDirection, vo = view.Origin;
                foreach (Rebar rb in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
                {
                    try
                    {
                        if (rb.GetHostId() != host.Id) continue;
                        if (!(doc.GetElement(rb.GetShapeId()) is RebarShape shp) || shp.RebarStyle != RebarStyle.StirrupTie) continue;
                        // Огтлолын хавтгайн ЦААНА хамгийн ойр ширхэг — 0-р ширхэг харагдацын гүнээс гадна байвал шошго нь үл харагдана (S1-ийн хомут).
                        int best = -1; double bestDepth = double.MaxValue;
                        int nb = rb.NumberOfBarPositions;
                        XYZ p0 = null;
                        var depths = new List<KeyValuePair<int, double>>();
                        RebarPresentationMode pm = RebarPresentationMode.All;
                        try { pm = rb.GetPresentationMode(view); } catch { }
                        HiddenDiag?.Add("  pm " + rb.Id.Value + " " + pm + " n " + nb);
                        for (int i = 0; i < nb; i++)
                        {
                            // Харагдацын дүрслэл («эхний / сүүлийн», «дунд») харуулаагүй ширхэгт холбосон шошго харагдахгүй (S1-ийн хомут).
                            bool shown = pm == RebarPresentationMode.FirstLast ? (i == 0 || i == nb - 1)
                                : pm == RebarPresentationMode.Middle ? i == nb / 2
                                : !rb.IsBarHidden(view, i);
                            if (!shown) continue;
                            // GetCenterlineCurves(…, i) нь ширхэг бүрт ижил (0-р ширхгийн) байрлал буцаадаг — байрлалын хувиргалтаар.
                            if (p0 == null) { IList<Curve> c0 = rb.GetCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0); if (c0.Count == 0) break; p0 = c0[0].GetEndPoint(0); }
                            Transform tf = Transform.Identity;
                            try { if (rb.IsRebarShapeDriven()) tf = rb.GetShapeDrivenAccessor().GetBarPositionTransform(i); } catch { }
                            double dep = (tf.OfPoint(p0) - vo).DotProduct(into);
                            if (dep >= -BbGeom.Ft(5) && dep < bestDepth) { bestDepth = dep; best = i; }
                            depths.Add(new KeyValuePair<int, double>(i, dep));
                        }
                        HiddenDiag?.Add("  depths " + rb.Id.Value + ": " + string.Join(" ", depths.Select(x => x.Key + ":" + BbGeom.ToMm(x.Value).ToString("0"))) + " viewDir " + view.ViewDirection.Z.ToString("0.0"));
                        barCands[rb.Id.Value] = depths.OrderBy(x => Math.Abs(x.Value)).Select(x => x.Key).ToList();
                        if (best < 0) continue;
                        var pts = new List<XYZ>();
                        foreach (Curve c in rb.GetCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0))
                            foreach (XYZ q in c.Tessellate()) pts.Add(loc(q));   // хэлбэр ширхэг бүрт ижил — R, U-д нөлөөгүй
                        HiddenDiag?.Add("  pick " + rb.Id.Value + " idx " + best + " depth " + BbGeom.ToMm(bestDepth).ToString("0"));
                        if (pts.Count < 2) continue;
                        double minR = pts.Min(q => q.X), maxR = pts.Max(q => q.X), u0 = pts.Min(q => q.Y), u1 = pts.Max(q => q.Y);
                        string sk = PosKey(rb);
                        string sig = sk + "|" + Math.Round(minR / paper) + "|" + Math.Round(maxR / paper) + "|" + Math.Round(u0 / paper) + "|" + Math.Round(u1 / paper);
                        if (!seen.Add(sig)) continue;
                        var left = pts.Where(q => q.X <= minR + paper).ToList();
                        double lu = left.Count > 0 ? (left.Min(q => q.Y) + left.Max(q => q.Y)) / 2 : (u0 + u1) / 2;
                        var st = new BbColStirrup { Id = rb.Id.Value, Key = "", R = minR, U = lu };
                        barIndex[rb.Id.Value] = best;
                        // Холбоос (нимгэн — нэг хэмжээ нь ≤ 3 мм цаас): позиц бүрт НЭГ шошго (инженер «⑳ ø8x400» нэг удаа) — огтлолын төвд хамгийн ойрынх.
                        bool tie = Math.Min(maxR - minR, u1 - u0) <= 3 * paper;
                        if (tie)
                        {
                            string tk = string.IsNullOrEmpty(sk) ? "tie|" + rb.GetTypeId().Value : sk;
                            if (!ties.TryGetValue(tk, out BbColStirrup old)) ties[tk] = st;
                            else ties[tk] = new[] { old, st }.OrderBy(x => Math.Abs(x.U - (uLoH + uHiH) / 2)).First();
                            continue;
                        }
                        stL.Add(st);
                    }
                    catch (Exception ex) { HiddenDiag?.Add("  ex " + rb.Id.Value + " " + ex.Message.Split((char)10)[0]); }
                }
                stL.AddRange(ties.Values);
                foreach (BbColStirrup st in stL) HiddenDiag?.Add("  st " + st.Id + " idx " + barIndex[st.Id] + " R " + (st.R / paper).ToString("0.0") + " U " + (st.U / paper).ToString("0.0"));
            }
            BoundingBoxXYZ hb = host.get_BoundingBox(null);
            if (hb == null) return 0;
            f.Extent(hb, out XYZ ha, out XYZ hz);
            double r0 = ha.X, r1 = hz.X, uLo = ha.Y, uHi = hz.Y;
            if (BbBeamRebarGen.SolidExtent(host, f, out XYZ sa, out XYZ sz)) { r0 = sa.X; r1 = sz.X; uLo = sa.Y; uHi = sz.Y; }
            bool right = string.Equals(ms.SecTagSide, "right", StringComparison.OrdinalIgnoreCase);
            // Харагдацад ХЭВТЭЭ харагдах тэнхлэгүүдийн өндөр — шошго тэнхлэгийн шугам / дугуй тэмдэг дээр буудаг байв (Б-1, «㉔ ø10x100» ↔ X4).
            var gridU = new List<double>();
            try
            {
                foreach (Grid g in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>())
                    foreach (Curve gc in g.GetCurvesInView(DatumExtentType.ViewSpecific, view))
                    {
                        XYZ a = loc(gc.GetEndPoint(0)), b = loc(gc.GetEndPoint(1));
                        if (Math.Abs(a.Y - b.Y) < paper && Math.Abs(a.X - b.X) > 5 * paper) gridU.Add((a.Y + b.Y) / 2);
                    }
            }
            catch { }
            // «Багтах» = шошгоны багана огтлолын доод нүүрээс (доорх хэвтээ хэмжээс рүү) 3 мм-ээс илүү буухгүй.
            // Далд багана (B блок p.53–64): бүх шошго ЗҮҮН талд нэг баганад — эгнээ / позиц бүрт нэг шошго, гар бүрийн хомут ба холбоос өөрийн шошготой
            // (инженер «⑲ ø10x100», «⑳ ø8x400»).  Дээд / доод бүсийн (тэгш өнцөгт баганын алтан дүрэм) хэв Г / Т / + огтлолд тохирохгүй.
            List<BbColTag> plan = hidden
                ? BbColTagLayout.PlanSides(bars, stL, stR, paper, false, false, double.MinValue, 5.5, false, gridU)
                : ms.SecTagBands
                ? BbColTagLayout.PlanBands(bars, stL, stR, paper, r0, r1, uLo, uHi, right, ms.SecStirrupOtherSideIfTight, gridU, ms.SecTagOncePerPosition, ms.SecTagAdjacentOnly)
                : BbColTagLayout.PlanSides(bars, right ? stR : stL, right ? stL : stR, paper, right,
                    ms.SecStirrupOtherSideIfTight, ha.Y - 3 * paper, 5.5, ms.SecTagMergePositions, gridU);
            // Далд багана: шошгоны баганыг огтлолын өндрийн голд төвлөрүүлнэ (инженер: дээд ирмэгээс дээш эхэлж доод ирмэг орчимд дуусна) —
            // зөвхөн доош түлхэгдэж огтлолоос хол доош сунадаг байв.
            if (hidden && plan.Count > 1)
            {
                double mid = (plan.Max(t => t.HeadU) + plan.Min(t => t.HeadU)) / 2, want = (uLo + uHi) / 2;
                // Дээд шошго огтлолын дээд нүүрээс 2 мм-ээс дээш гарахгүй — дээрх хэмжээсийн гинжтэй давхцдаг байв (S4).
                double shift = Math.Min(want - mid, uHi + 2 * paper - plan.Max(t => t.HeadU));
                foreach (BbColTag t in plan) t.HeadU += shift;
                // Хэвтээ тэнхлэг (шугам, зүүн талын дугуй тэмдэг) дээр шошго буухгүй: тэр шошгоос доошхийг бүгдийг доош түлхэнэ.
                var ordered = plan.OrderByDescending(t => t.HeadU).ToList();
                foreach (double g in gridU.OrderByDescending(x => x))
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        double dd = ordered[i].HeadU - g;
                        if (Math.Abs(dd) >= 3.5 * paper) continue;
                        double push = dd + 3.5 * paper;   // доош 3.5 мм-ээр тэнхлэгийн доор
                        for (int j = i; j < ordered.Count; j++) ordered[j].HeadU -= push;
                        break;
                    }
            }
            // Доод бүсийн шошгоны овооны гүн — доорх хэвтээ хэмжээсийг түүний ДООР болгоно.
            double bandDepth = plan.Where(t => !double.IsNaN(t.AlignR) && t.HeadU < uLo).Select(t => uLo - t.HeadU).DefaultIfEmpty(0).Max();
            // Зүүн талын хэмжээсүүдийн (350 | 620 …) цаана — шошго хэмжээстэй давхцдаг байв (v10, 2026-11-09).
            double dimLeft = r0, dimRight = r1;
            try
            {
                foreach (Dimension d in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>())
                {
                    BoundingBoxXYZ db = d.get_BoundingBox(view);
                    if (db == null) continue;
                    f.Extent(db, out XYZ da, out XYZ dz);
                    bool beside = dz.Y >= ha.Y - 5 * paper && da.Y <= hz.Y + 5 * paper;
                    if (beside && dz.X <= r0 + paper && r0 - da.X < 60 * paper) dimLeft = Math.Min(dimLeft, da.X);
                    if (beside && da.X >= r1 - paper && dz.X - r1 < 60 * paper) dimRight = Math.Max(dimRight, dz.X);
                }
            }
            catch { }
            double edgeL = dimLeft - 2.5 * paper, edgeR = dimRight + 2.5 * paper;   // шошгоны дотор ирмэг

            ElementId mainType = BbAnnotate.TagTypeId(doc, ms.BarTagType, rep, mark);
            ElementId stType = BbAnnotate.TagTypeId(doc, string.IsNullOrEmpty(ms.StirrupTagType) ? ms.BarTagType : ms.StirrupTagType, rep, mark);
            int made = 0;
            using (var tr = new Transaction(doc, "MGL ББ: баганын огтлолын шошго " + (mark ?? "")))
            {
                tr.Start();
                FailureHandlingOptions fho = tr.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new BbSwallowWarnings());
                tr.SetFailureHandlingOptions(fho);
                if (bandDepth > 0)
                {
                    try
                    {
                        var below = new List<Dimension>();
                        double nearest = double.MinValue;
                        foreach (Dimension d in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>())
                        {
                            if (!(d.Curve is Line dl) || Math.Abs(dl.Direction.DotProduct(f.R)) < 0.9) continue;
                            BoundingBoxXYZ db = d.get_BoundingBox(view);
                            if (db == null) continue;
                            f.Extent(db, out XYZ da, out XYZ dz);
                            // Хэмжээсийн ШУГАМЫН өндрөөр (bbox биш — ажлын арматурын гинжийн туслах шугам огтлолын дотор ширхэг хүртэл хүрдэг).
                            double lineU = f.Local(dl.Origin).Y;
                            if (lineU > uLo - paper || uLo - lineU > 60 * paper || dz.X < r0 - 10 * paper || da.X > r1 + 10 * paper) continue;
                            below.Add(d);
                            nearest = Math.Max(nearest, lineU + 3 * paper);   // бичвэр шугамын дээр ≈ 3 мм
                        }
                        double limit = uLo - bandDepth - 3.5 * paper;
                        if (below.Count > 0 && nearest > limit)
                        {
                            ElementTransformUtils.MoveElements(doc, below.Select(d => d.Id).ToList(), f.U * (limit - nearest));
                            doc.Regenerate();
                        }
                    }
                    catch { }
                }
                var created = new List<KeyValuePair<IndependentTag, BbColTag>>();
                foreach (BbColTag t in plan)
                {
                    // Хөдөлгүүрийн адил: ширхгийн SUBELEMENT reference эхэлж (огтлолд элементийн reference «can not be tagged»), дараа нь элемент.
                    IndependentTag tag = null;
                    string why = "";
                    foreach (BbColTagLeader l in t.Leaders)
                    {
                        if (!(doc.GetElement(new ElementId(l.Id)) is Rebar rb)) continue;
                        // Далд баганын хомут: Revit заримд шошгыг үүсгээд харагдацад үзүүлдэггүй (S1, ширхгийн дүрслэл) — элемент, дараа нь
                        // огтлолд ойр ширхгүүдээр оролдож, харагдацын цуглуулгад орсныг л үлдээнэ.
                        bool probe = hidden && t.Stirrup && tag == null;
                        IEnumerable<Reference> refsTry = probe
                            ? new[] { new Reference(rb) }.Concat((barCands.TryGetValue(rb.Id.Value, out List<int> bc) ? bc : new List<int>())
                                .Select(k => { try { return Reference.ParseFromStableRepresentation(doc, rb.UniqueId + ":" + (2000000 + k) + ":SUBELEMENT"); } catch { return null; } })
                                .Where(r => r != null))
                            : RfRebarRefs.TagReferences(rb, barIndex.TryGetValue(rb.Id.Value, out int bix) ? bix : 0, true);
                        foreach (Reference rf in refsTry)
                        {
                            using (var st = new SubTransaction(doc))
                            {
                                st.Start();
                                try
                                {
                                    if (tag == null)
                                    {
                                        tag = IndependentTag.Create(doc, t.Stirrup ? stType : mainType, view.Id, rf, true, TagOrientation.Horizontal, f.World(l.EndR, l.EndU, 0));
                                        if (tag == null) { st.RollBack(); continue; }
                                        if (probe)
                                        {
                                            doc.Regenerate();
                                            ElementId tid = tag.Id;
                                            if (!new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).ToElementIds().Contains(tid))
                                            {
                                                HiddenDiag?.Add("  invisible " + rb.Id.Value + " " + rf.ConvertToStableRepresentation(doc).Split(':').Skip(1).FirstOrDefault());
                                                st.RollBack(); tag = null; continue;
                                            }
                                        }
                                    }
                                    else tag.AddReferences(new List<Reference> { rf });
                                    st.Commit();
                                    break;
                                }
                                catch (Exception ex) { why = (ex.Message ?? "").Split('\n')[0]; st.RollBack(); if (tag != null && !tag.IsValidObject) tag = null; }
                            }
                        }
                    }
                    if (tag == null) { HiddenDiag?.Add("  notag " + string.Join(",", t.Leaders.Select(l => l.Id)) + " " + why); if (why.Length > 0) rep?.Notes.Add(view.Name + ": баганын шошго үүссэнгүй — " + why); continue; }
                    try
                    {
                        tag.LeaderEndCondition = LeaderEndCondition.Free;
                        tag.TagHeadPosition = f.World(t.Right ? Edge(t, edgeL, edgeR) + 10 * paper : Edge(t, edgeL, edgeR) - 10 * paper, t.HeadU, 0);
                    }
                    catch { }
                    created.Add(new KeyValuePair<IndependentTag, BbColTag>(tag, t));
                    HiddenDiag?.Add("  tag " + tag.Id.Value + (t.Stirrup ? " st" : "") + " U " + (t.HeadU / paper).ToString("0.0") + " -> " + string.Join(",", tag.GetTaggedLocalElementIds().Select(x => x.Value)) + " want " + string.Join(",", t.Leaders.Select(l => l.Id)));
                }
                // Текстийн өргөнийг ХӨЛГҮЙГЭЭР хэмжинэ (хөлтэй bbox нь баганыг хамардаг тул текст огтлол дээр буудаг байв).
                foreach (var kv in created) { try { kv.Key.HasLeader = false; } catch { } }
                doc.Regenerate();
                HiddenDiag?.Add("  after regen: " + string.Join(",", created.Select(kv => kv.Key.Id.Value + (doc.GetElement(kv.Key.Id) == null ? "X" : ""))));
                var rightOff = new Dictionary<long, double>();
                var leftOff = new Dictionary<long, double>();
                foreach (var kv in created)
                {
                    try
                    {
                        BoundingBoxXYZ tb = kv.Key.get_BoundingBox(view);
                        if (tb == null) continue;
                        f.Extent(tb, out XYZ ta, out XYZ tz);
                        rightOff[kv.Key.Id.Value] = tz.X - loc(kv.Key.TagHeadPosition).X;
                        leftOff[kv.Key.Id.Value] = ta.X - loc(kv.Key.TagHeadPosition).X;
                    }
                    catch { }
                }
                // Далд баганын хомутын шошгоны bbox нь хомут хүртэл сунадаг (хөлгүй ч) — тэмдэгтийн өргөнөөр бусад шошгоос тооцно.
                if (hidden)
                {
                    var perChar = new List<double>();
                    foreach (var kv in created)
                    {
                        string tx = ""; try { tx = kv.Key.TagText ?? ""; } catch { }
                        if (!kv.Value.Stirrup && tx.Length > 0 && rightOff.TryGetValue(kv.Key.Id.Value, out double ro) && ro > 0) perChar.Add(ro / tx.Length);
                    }
                    if (perChar.Count > 0)
                    {
                        double pc = perChar.OrderBy(x => x).ElementAt(perChar.Count / 2);
                        foreach (var kv in created.Where(kv => kv.Value.Stirrup))
                        {
                            string tx = ""; try { tx = kv.Key.TagText ?? ""; } catch { }
                            if (tx.Length == 0) continue;
                            double est = pc * tx.Length;
                            if (!rightOff.TryGetValue(kv.Key.Id.Value, out double ro) || ro > est * 1.5 || ro < est * 0.5) rightOff[kv.Key.Id.Value] = est;
                        }
                    }
                }
                foreach (var kv in created)
                {
                    IndependentTag tag = kv.Key;
                    BbColTag t = kv.Value;
                    try
                    {
                        XYZ hd = loc(tag.TagHeadPosition);
                        double headR = t.Right
                            ? Edge(t, edgeL, edgeR) - (leftOff.TryGetValue(tag.Id.Value, out double ol) ? ol : -6 * paper)
                            : Edge(t, edgeL, edgeR) - (rightOff.TryGetValue(tag.Id.Value, out double o) ? o : 6 * paper);
                        tag.TagHeadPosition = f.World(headR, t.HeadU, hd.Z);
                        tag.HasLeader = true;
                        tag.LeaderEndCondition = LeaderEndCondition.Free;
                        foreach (Reference rf in tag.GetTaggedReferences())
                        {
                            BbColTagLeader l = t.Leaders.FirstOrDefault(x => x.Id == rf.ElementId.Value);
                            if (l == null) continue;
                            tag.SetLeaderEnd(rf, f.World(l.EndR, l.EndU, hd.Z));
                            tag.SetLeaderElbow(rf, f.World(l.ElbowR, t.HeadU, hd.Z));
                        }
                        made++;
                    }
                    catch (Exception ex) { rep?.Notes.Add(view.Name + ": баганын шошгыг байрлуулж чадсангүй — " + (ex.Message ?? "").Split('\n')[0]); }
                }
                // Алтан дүрэм column.SecTagOncePerPosition (хэрэглэгч 2026-11-27: «адил арматурыг давхарлаж шошго тавихгүй»): огтлолд ижил
                // позицын шошго давхар байвал (шинэ ба өмнөх шошго, хэд хэдэн бүс) НЭГ л үлдэнэ.
                if (ms.SecTagOncePerPosition)
                {
                    int gone = DedupeView(doc, view, null);
                    if (gone > 0) { made = Math.Max(0, made - created.Count(kv => !kv.Key.IsValidObject)); rep?.Notes.Add(view.Name + ": давхар шошго " + gone + " хасав (позиц бүрт нэг)."); }
                }
                BbAnnoStore.Append(view, created.Where(kv => kv.Key.IsValidObject).Select(kv => (Element)kv.Key));
                if (tr.Commit() != TransactionStatus.Committed) return 0;
                HiddenDiag?.Add("  after commit: " + string.Join(",", created.Select(kv => kv.Key.Id.Value + (doc.GetElement(kv.Key.Id) == null ? "X" : ""))));
            }
            if (rep != null) rep.SecTags += made;
            return made;
        }

        /// <summary>
        /// Огтлолд ижил позицын (шошгоны төрөл + бичвэр) арматурын шошго давхар бол хамгийн олон хөлтэйг (тэнцвэл анхныхыг) үлдээж бусдыг устгана.
        /// Нээлттэй Transaction дотор.  <paramref name="log"/> — устгах бүлгийн тайлбар (null бол бичихгүй).  Устгасан тоо.
        /// </summary>
        internal static int DedupeView(Document doc, View view, List<string> log, bool dry = false)
        {
            var groups = new Dictionary<string, List<KeyValuePair<IndependentTag, int>>>(StringComparer.Ordinal);
            foreach (IndependentTag t in new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
            {
                if (t.OwnerViewId != view.Id) continue;
                List<Rebar> tagged;
                try { tagged = t.GetTaggedLocalElementIds().Select(id => doc.GetElement(id) as Rebar).Where(r => r != null).ToList(); } catch { continue; }
                if (tagged.Count == 0) continue;
                string txt = "";
                try { txt = (t.TagText ?? "").Trim(); } catch { }
                if (txt.Length == 0) txt = KeyOf(tagged[0], new RfLongBar());
                string key = t.GetTypeId().Value + "|" + txt;
                int nref = 1;
                try { nref = t.GetTaggedReferences().Count; } catch { }
                if (!groups.TryGetValue(key, out var l)) groups[key] = l = new List<KeyValuePair<IndependentTag, int>>();
                l.Add(new KeyValuePair<IndependentTag, int>(t, nref));
            }
            int n = 0;
            foreach (var g in groups.Where(g => g.Value.Count > 1))
            {
                IndependentTag keep = g.Value.OrderByDescending(x => x.Value).ThenBy(x => x.Key.Id.Value).First().Key;
                log?.Add("  «" + view.Name + "» " + g.Key.Substring(g.Key.IndexOf('|') + 1) + " ×" + g.Value.Count);
                foreach (var x in g.Value)
                {
                    if (x.Key.Id == keep.Id) continue;
                    if (dry) { n++; continue; }
                    try { doc.Delete(x.Key.Id); n++; } catch { }
                }
            }
            return n;
        }

        /// <summary>Шошгоны бичвэрийн тэгшлэх ирмэг: бүсийн шошго өөрийн <see cref="BbColTag.AlignR"/>, хажуугийнх хэмжээсийн цаана.</summary>
        private static double Edge(BbColTag t, double edgeL, double edgeR)
        {
            return !double.IsNaN(t.AlignR) ? t.AlignR : t.Right ? edgeR : edgeL;
        }

        /// <summary>Хомутын позицын түлхүүр («Арматур поз»); позицгүй бол хоосон (нэгтгэхгүй).</summary>
        private static string PosKey(Rebar rb)
        {
            if (rb == null) return "";
            try
            {
                Parameter p = rb.LookupParameter(BbRebarPos.Param);
                string v = p == null ? "" : p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
                if (!string.IsNullOrWhiteSpace(v)) return "pos|" + v.Trim();
            }
            catch { }
            return "";
        }

        /// <summary>Позиц («Арматур поз») байвал түүгээр, эс бол төрөл + хэлбэрээр.</summary>
        private static string KeyOf(Rebar rb, RfLongBar b)
        {
            if (rb == null) return b.Group ?? "";
            try
            {
                Parameter p = rb.LookupParameter(BbRebarPos.Param);
                string v = p == null ? "" : p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
                if (!string.IsNullOrWhiteSpace(v)) return "pos|" + v.Trim();
            }
            catch { }
            return "t|" + rb.GetTypeId().Value + "|" + rb.GetShapeId().Value;
        }
    }
}
