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

        public static int Apply(Document doc, ViewSection view, Element host, BbMemberStandard ms, BbAnnoReport rep, string mark)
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
            List<BbColTag> plan = ms.SecTagBands
                ? BbColTagLayout.PlanBands(bars, stL, stR, paper, r0, r1, uLo, uHi, right, ms.SecStirrupOtherSideIfTight, gridU, ms.SecTagOncePerPosition, ms.SecTagAdjacentOnly)
                : BbColTagLayout.PlanSides(bars, right ? stR : stL, right ? stL : stR, paper, right,
                    ms.SecStirrupOtherSideIfTight, ha.Y - 3 * paper, 5.5, ms.SecTagMergePositions, gridU);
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
                        foreach (Reference rf in RfRebarRefs.TagReferences(rb, 0, true))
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
                                    }
                                    else tag.AddReferences(new List<Reference> { rf });
                                    st.Commit();
                                    break;
                                }
                                catch (Exception ex) { why = (ex.Message ?? "").Split('\n')[0]; st.RollBack(); if (tag != null && !tag.IsValidObject) tag = null; }
                            }
                        }
                    }
                    if (tag == null) { if (why.Length > 0) rep?.Notes.Add(view.Name + ": баганын шошго үүссэнгүй — " + why); continue; }
                    try
                    {
                        tag.LeaderEndCondition = LeaderEndCondition.Free;
                        tag.TagHeadPosition = f.World(t.Right ? Edge(t, edgeL, edgeR) + 10 * paper : Edge(t, edgeL, edgeR) - 10 * paper, t.HeadU, 0);
                    }
                    catch { }
                    created.Add(new KeyValuePair<IndependentTag, BbColTag>(tag, t));
                }
                // Текстийн өргөнийг ХӨЛГҮЙГЭЭР хэмжинэ (хөлтэй bbox нь баганыг хамардаг тул текст огтлол дээр буудаг байв).
                foreach (var kv in created) { try { kv.Key.HasLeader = false; } catch { } }
                doc.Regenerate();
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
                BbAnnoStore.Append(view, created.Select(kv => (Element)kv.Key));
                if (tr.Commit() != TransactionStatus.Committed) return 0;
            }
            if (rep != null) rep.SecTags += made;
            return made;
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
