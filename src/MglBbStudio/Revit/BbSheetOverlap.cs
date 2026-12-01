using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хуудсан дээрх тэмдэглэгээний давхцал (2026-11-25): шошго, хэмжээсийн бичвэр, TextNote, тэнхлэгийн бөмбөлгийн хайрцгийг харагдац бүрд цаасны мм-ээр
    /// гаргаж <see cref="BbOverlap.Find"/>-аар шалгана.  Загварт юу ч ҮЛДЭЭХГҮЙ: хөтлөгчтэй шошгоны толгойн хайрцгийг хэмжихийн тулд хөтлөгчийг түр
    /// унтраах гүйлгээ үргэлж RollBack хийгдэнэ, бусдын эзэмшсэн шошгонд хүрэхгүй (workshare-д checkout хүсэхгүй) — тэдгээрт тооцоолсон хайрцаг.
    /// Transaction-гүй үед дуудна.
    /// </summary>
    internal static class BbSheetOverlap
    {
        /// <summary>Бөмбөлгийн диаметрийг хэмжиж чадаагүй үеийн утга (цаасан мм).</summary>
        internal static double BubbleMm = 6;   // B блок / ЖИШЭЭ-ийн тэнхлэгийн толгой ≈ 6 мм (хуудасны зураг дээр хэмжсэн 2026-11-25)
        internal static double DefaultTextMm = 2.5;
        /// <summary>Туршилт: хэмжээсийн бичвэрийн тооцооны мөрүүд (gate overlaps dbg=1); ажил дээр null.</summary>
        internal static List<string> Debug;

        internal sealed class ViewResult
        {
            public View View;
            public ViewSheet Sheet;
            public List<BbInkBox> Boxes = new List<BbInkBox>();
            public List<BbInkClash> Clashes = new List<BbInkClash>();
        }

        /// <summary>Хуудсуудын бүх харагдац (хуудасгүй бол <paramref name="views"/>).</summary>
        public static List<ViewResult> Check(Document doc, IEnumerable<ViewSheet> sheets, IEnumerable<View> views = null)
        {
            var targets = new List<KeyValuePair<View, ViewSheet>>();
            foreach (ViewSheet sh in (sheets ?? Enumerable.Empty<ViewSheet>()).Where(s => s != null && s.IsValidObject))
                foreach (ElementId vpId in sh.GetAllViewports())
                    if (doc.GetElement(vpId) is Viewport vp && doc.GetElement(vp.ViewId) is View v && !(v is ViewSchedule) && v.ViewType != ViewType.Legend && v.ViewType != ViewType.DraftingView)
                        targets.Add(new KeyValuePair<View, ViewSheet>(v, sh));
            foreach (View v in (views ?? Enumerable.Empty<View>()).Where(x => x != null && x.IsValidObject))
                if (!targets.Any(t => t.Key.Id == v.Id)) targets.Add(new KeyValuePair<View, ViewSheet>(v, null));
            var res = new List<ViewResult>();
            if (targets.Count == 0) return res;

            var want = new HashSet<long>(targets.Select(t => t.Key.Id.Value));
            // Харагдацаар шүүсэн collector харагдацыг дахин тооцдог тул (CLAUDE.md урхи) баримтын түвшнээс OwnerViewId-аар бүлэглэнэ.
            var byView = new Dictionary<long, List<Element>>();
            foreach (Type t in new[] { typeof(IndependentTag), typeof(TextNote), typeof(Dimension), typeof(MultiReferenceAnnotation) })
                foreach (Element e in new FilteredElementCollector(doc).OfClass(t).WhereElementIsNotElementType())
                {
                    long ov;
                    try { ov = e.OwnerViewId.Value; } catch { continue; }
                    if (!want.Contains(ov)) continue;
                    if (!byView.TryGetValue(ov, out List<Element> l)) byView[ov] = l = new List<Element>();
                    l.Add(e);
                }
            Dictionary<long, Box2> heads = HeadBoxes(doc, targets.Select(t => t.Key).ToList(), byView);
            foreach (var t in targets)
            {
                var r = new ViewResult { View = t.Key, Sheet = t.Value };
                try
                {
                    Collect(doc, t.Key, byView.TryGetValue(t.Key.Id.Value, out List<Element> els) ? els : new List<Element>(), heads, r.Boxes);
                    r.Clashes = BbOverlap.Find(r.Boxes).Where(c => !(c.A.Kind == "bubble" && c.B.Kind == "bubble")).ToList();
                }
                catch (Exception ex) { r.Boxes.Clear(); r.Clashes.Clear(); BbSheetOverlapLog.Last = t.Key.Name + ": " + ex.Message; }
                res.Add(r);
            }
            return res;
        }

        internal struct Box2 { public double U0, V0, U1, V1; }

        /// <summary>Харагдацын цаасан координат (мм): view.Origin-оос Right / Up чигт, масштабаар хуваана.</summary>
        private static void Paper(View v, XYZ p, out double u, out double w)
        {
            double k = 304.8 / Math.Max(1, v.Scale);
            XYZ d = p - v.Origin;
            u = d.DotProduct(v.RightDirection) * k;
            w = d.DotProduct(v.UpDirection) * k;
        }

        private static bool PaperBox(View v, BoundingBoxXYZ bb, out Box2 b)
        {
            b = new Box2 { U0 = double.MaxValue, V0 = double.MaxValue, U1 = double.MinValue, V1 = double.MinValue };
            if (bb == null) return false;
            foreach (double x in new[] { bb.Min.X, bb.Max.X }) foreach (double y in new[] { bb.Min.Y, bb.Max.Y }) foreach (double z in new[] { bb.Min.Z, bb.Max.Z })
            {
                Paper(v, bb.Transform.OfPoint(new XYZ(x, y, z)), out double u, out double w);
                b.U0 = Math.Min(b.U0, u); b.U1 = Math.Max(b.U1, u); b.V0 = Math.Min(b.V0, w); b.V1 = Math.Max(b.V1, w);
            }
            return b.U1 > b.U0 && b.V1 > b.V0;
        }

        /// <summary>
        /// Хөтлөгчтэй шошгоны ТОЛГОЙН хайрцаг: нэг гүйлгээнд өөрийн / эзэнгүй шошгонуудын хөтлөгчийг унтрааж, хайрцгийг уншаад RollBack.
        /// </summary>
        private static Dictionary<long, Box2> HeadBoxes(Document doc, List<View> views, Dictionary<long, List<Element>> byView)
        {
            var res = new Dictionary<long, Box2>();
            var tags = new List<KeyValuePair<IndependentTag, View>>();
            foreach (View v in views)
                if (byView.TryGetValue(v.Id.Value, out List<Element> els))
                    foreach (IndependentTag tg in els.OfType<IndependentTag>())
                    {
                        try
                        {
                            if (!tg.HasLeader) continue;
                            if (doc.IsWorkshared)
                            {
                                CheckoutStatus cs = WorksharingUtils.GetCheckoutStatus(doc, tg.Id);
                                if (cs != CheckoutStatus.OwnedByCurrentUser) continue;   // эзэнгүй ч бай — checkout хүсэлт сервер рүү явдаг тул хүрэхгүй
                            }
                            tags.Add(new KeyValuePair<IndependentTag, View>(tg, v));
                        }
                        catch { }
                    }
            if (tags.Count == 0 || doc.IsReadOnly || doc.IsModifiable) return res;
            using (var t = new Transaction(doc, "MGL ББ: давхцал шалгах (буцаана)"))
            {
                try
                {
                    t.Start();
                    FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                    fho.SetClearAfterRollback(true);
                    t.SetFailureHandlingOptions(fho);
                    foreach (var kv in tags) { try { kv.Key.HasLeader = false; } catch { } }
                    doc.Regenerate();
                    foreach (var kv in tags)
                        try { if (PaperBox(kv.Value, kv.Key.get_BoundingBox(kv.Value), out Box2 b)) res[kv.Key.Id.Value] = b; } catch { }
                }
                catch { }
                finally { if (t.HasStarted() && !t.HasEnded()) t.RollBack(); }
            }
            return res;
        }

        private static void Collect(Document doc, View v, List<Element> els, Dictionary<long, Box2> heads, List<BbInkBox> outp)
        {
            // MRA-ийн хэмжээс нь бичвэргүй (зөвхөн зураасууд) — бичвэрийн хайрцаг гаргахгүй; MRA-ийн шошго ердийн шошгоор орно.
            var mraDims = new HashSet<long>();
            foreach (MultiReferenceAnnotation m in els.OfType<MultiReferenceAnnotation>())
                try { mraDims.Add(m.DimensionId.Value); } catch { }
            foreach (Element e in els)
            {
                try
                {
                    if (e is MultiReferenceAnnotation) continue;
                    if (e.IsHidden(v)) continue;
                    if (e is IndependentTag tg)
                    {
                        Box2 b;
                        if (tg.HasLeader)
                        {
                            if (!heads.TryGetValue(tg.Id.Value, out b) && !EstimateHead(v, tg, out b)) continue;
                        }
                        else if (!PaperBox(v, tg.get_BoundingBox(v), out b)) continue;
                        outp.Add(new BbInkBox("tag", Safe(() => tg.TagText), tg.Id.Value, b.U0, b.V0, b.U1, b.V1));
                    }
                    else if (e is TextNote tn)
                    {
                        if (PaperBox(v, tn.get_BoundingBox(v), out Box2 b))
                            outp.Add(new BbInkBox("text", Safe(() => tn.Text), tn.Id.Value, b.U0, b.V0, b.U1, b.V1));
                    }
                    else if (e is Dimension d && !mraDims.Contains(d.Id.Value))
                        DimTexts(doc, v, d, outp);
                }
                catch { }
            }
            Bubbles(doc, v, outp);
        }

        /// <summary>Шошгоны толгойг хэмжиж чадаагүй (бусдын эзэмшилд) үед: TagHeadPosition төвтэй, бичвэрийн уртаар.</summary>
        private static bool EstimateHead(View v, IndependentTag tg, out Box2 b)
        {
            b = default(Box2);
            string s = Safe(() => tg.TagText);
            if (string.IsNullOrEmpty(s)) return false;
            Paper(v, tg.TagHeadPosition, out double u, out double w);
            double h = DefaultTextMm, wd = BbOverlap.TextWidth(s, h) + 1;
            b = new Box2 { U0 = u - wd / 2, U1 = u + wd / 2, V0 = w - h * 0.7, V1 = w + h * 0.7 };
            return true;
        }

        /// <summary>Хэмжээсийн сегмент бүрийн бичвэр: TextPosition төвтэй, хэмжээсийн шугамын дагуу өргөнтэй.  Нэг хэмжээсийн сегментүүд нэг эзэнтэй.</summary>
        private static void DimTexts(Document doc, View v, Dimension d, List<BbInkBox> outp)
        {
            if (!(d.Curve is Line l)) return;
            DimensionType dt = doc.GetElement(d.GetTypeId()) as DimensionType;
            double h = DefaultTextMm, wf = 1;
            try { double x = dt?.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0; if (x > 0) h = x * 304.8; } catch { }
            try { double x = dt?.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE)?.AsDouble() ?? 0; if (x > 0) wf = x; } catch { }
            double off = 0.4 * h;
            try { double x = dt?.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE)?.AsDouble() ?? -1; if (x >= 0) off = x * 304.8; } catch { }
            bool vert = Math.Abs(l.Direction.DotProduct(v.UpDirection)) > Math.Abs(l.Direction.DotProduct(v.RightDirection));
            var parts = new List<Tuple<XYZ, string, int>>();
            if (d.NumberOfSegments == 0) parts.Add(Tuple.Create(Safe(() => d.TextPosition), Shown(d.Prefix, d.ValueOverride, d.ValueString, d.Suffix), -1));
            else
            {
                int si = 0;
                foreach (DimensionSegment s in d.Segments)
                    parts.Add(Tuple.Create(Safe(() => s.TextPosition), Shown(s.Prefix, s.ValueOverride, s.ValueString, s.Suffix), si++));
            }
            Paper(v, l.Origin, out double lu, out double lw);
            foreach (var p in parts)
            {
                if (p.Item1 == null || string.IsNullOrWhiteSpace(p.Item2)) continue;
                Paper(v, p.Item1, out double u, out double w);
                if (Debug != null && Debug.Count < 400)
                    Debug.Add(d.Id.Value + "\t" + p.Item2 + "\t" + (dt?.Name ?? "-") + "\th " + h.ToString("0.00") + "\toff " + off.ToString("0.00") + "\twf " + wf.ToString("0.00") + "\tvert " + vert + "\ttp-line " + (vert ? u - lu : w - lw).ToString("0.00"));
                double len = BbOverlap.TextWidth(p.Item2, h, wf);
                // TextPosition = бичвэрийн доод ирмэгийн дунд: шугамаас яг «Text Offset»-ын зайд (227 хэмжээсээр батлагдсан, 2026-11-25), бичвэрийг
                // зөөсөн үед ч.  Үсэг нь TextPosition-оос «дээш» (хэвтээд +v, доороос дээш уншдаг босоод −u): хэвтээ «1935» 0.42h…1.40h,
                // босоо «280» 0.13h…1.32h (хуудасны зураг дээр хэмжсэн).
                if (vert) outp.Add(new BbInkBox("dim", p.Item2, d.Id.Value, u - 1.32 * h, w - len / 2, u - 0.13 * h, w + len / 2, d.Id.Value) { Seg = p.Item3 });
                else outp.Add(new BbInkBox("dim", p.Item2, d.Id.Value, u - len / 2, w + 0.42 * h, u + len / 2, w + 1.40 * h, d.Id.Value) { Seg = p.Item3 });
            }
        }

        private static string Shown(string pre, string ovr, string val, string suf)
        {
            string core = !string.IsNullOrEmpty(ovr) ? ovr : val;
            if (string.IsNullOrEmpty(core)) return null;
            return (pre ?? "") + core + (suf ?? "");
        }

        /// <summary>Харагдах бөмбөлөг бүр: тэнхлэгийн үзүүрээс гадагш радиусын зайд төвтэй тойргийн хайрцаг.</summary>
        private static void Bubbles(Document doc, View v, List<BbInkBox> outp)
        {
            if (!(v is ViewPlan || v is ViewSection)) return;
            List<Grid> grids;
            try { grids = new FilteredElementCollector(doc, v.Id).OfClass(typeof(Grid)).Cast<Grid>().ToList(); } catch { return; }
            foreach (Grid g in grids)
            {
                try
                {
                    IList<Curve> cs = g.GetCurvesInView(DatumExtentType.ViewSpecific, v);
                    if (cs.Count == 0 || !(cs[0] is Line ln)) continue;
                    double dia = BubbleMm;
                    foreach (DatumEnds end in new[] { DatumEnds.End0, DatumEnds.End1 })
                    {
                        if (!g.IsBubbleVisibleInView(end, v)) continue;
                        XYZ p = ln.GetEndPoint(end == DatumEnds.End0 ? 0 : 1), q = ln.GetEndPoint(end == DatumEnds.End0 ? 1 : 0);
                        Paper(v, p, out double pu, out double pv);
                        Paper(v, q, out double qu, out double qv);
                        double du = pu - qu, dv = pv - qv, n = Math.Sqrt(du * du + dv * dv);
                        if (n < 1e-6) continue;
                        double cu = pu + du / n * dia / 2, cv = pv + dv / n * dia / 2, r = dia / 2;
                        outp.Add(new BbInkBox("bubble", g.Name, g.Id.Value * 10 + (end == DatumEnds.End0 ? 0 : 1), cu - r, cv - r, cu + r, cv + r));
                    }
                }
                catch { }
            }
        }

        private static T Safe<T>(Func<T> f) { try { return f(); } catch { return default(T); } }

        /// <summary>Баримтын бүх шошгоны id (үүсгэлтийн ӨМНӨ) — энэ удаагийн шинэ шошгыг ялгахад.</summary>
        public static HashSet<long> TagIds(Document doc)
        {
            var s = new HashSet<long>();
            try { foreach (ElementId id in new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).ToElementIds()) s.Add(id.Value); } catch { }
            return s;
        }

        /// <summary>
        /// Давхцсан ШИНЭ шошгыг (<paramref name="before"/>-д байгаагүй, өөрийн эзэмшилд) <see cref="BbOverlap.PlanMoves"/>-ын шилжилтээр зөөнө (хэрэглэгч
        /// 2026-11-25 «эхэл»).  Нэг Transaction, шошго бүр SubTransaction — алдсан нэг нь зөвхөн өөрөө буцна.  Хэмжээс, бичвэр, бөмбөлөг, инженерийн шошго
        /// хөдлөхгүй.  Зөөсөн шошгоны тоо.  Transaction-гүй үед дуудна.
        /// </summary>
        public static int Fix(Document doc, List<ViewResult> rs, HashSet<long> before, List<string> notes)
        {
            if (doc.IsReadOnly || doc.IsModifiable || before == null) return 0;
            return Apply(doc, Plan(doc, rs, before), rs, notes);
        }

        /// <summary>
        /// Давхцсан шошгыг салгах төлөвлөгөө (харагдац, шошго, шилжилт).  <paramref name="before"/> байвал зөвхөн түүнд БАЙГААГҮЙ (шинэ), одоогийн
        /// хэрэглэгчийн эзэмшлийн шошго; null бол («Зураг шалгах» → «Засах», хэрэглэгч өөрөө хүссэн) хадаагүй, өөр хүн эзэмшээгүй БҮХ шошго.
        /// Хайрцгийн координатыг ӨӨРЧИЛНӨ (<see cref="BbOverlap.PlanMoves"/>) — нэг л удаа дуудна.
        /// </summary>
        public static List<Tuple<View, IndependentTag, BbInkMove>> Plan(Document doc, List<ViewResult> rs, HashSet<long> before, double maxShift = 6, double minDepth = BbOverlap.MinDepthMm)
        {
            var plan = new List<Tuple<View, IndependentTag, BbInkMove>>();
            foreach (ViewResult r in rs.Where(x => x.Clashes.Count > 0))
            {
                var tags = new Dictionary<long, IndependentTag>();
                foreach (BbInkBox b in r.Boxes.Where(x => x.Kind == "tag" && (before == null || !before.Contains(x.Id))))
                {
                    try
                    {
                        if (!(doc.GetElement(new ElementId(b.Id)) is IndependentTag tg) || tg.Pinned) continue;
                        if (doc.IsWorkshared)
                        {
                            CheckoutStatus cs = WorksharingUtils.GetCheckoutStatus(doc, tg.Id);
                            if (before != null ? cs != CheckoutStatus.OwnedByCurrentUser : cs == CheckoutStatus.OwnedByOtherUser) continue;
                        }
                        tags[b.Id] = tg;
                    }
                    catch { }
                }
                if (tags.Count == 0) continue;
                foreach (BbInkMove m in BbOverlap.PlanMoves(r.Boxes, x => x.Kind == "tag" && tags.ContainsKey(x.Id), maxShift, 0.6, minDepth))
                    plan.Add(Tuple.Create(r.View, tags[m.Box.Id], m));
            }
            return plan;
        }

        /// <summary><see cref="Plan"/>-ын шилжилтийг хийнэ (нэг Transaction, шошго бүр SubTransaction).  Зөөсөн шошгоны тоо.  Transaction-гүй үед дуудна.</summary>
        public static int Apply(Document doc, List<Tuple<View, IndependentTag, BbInkMove>> plan, List<ViewResult> rs, List<string> notes)
        {
            if (plan == null || plan.Count == 0 || doc.IsReadOnly || doc.IsModifiable) return 0;
            int n = 0, bad = 0;
            using (var t = new Transaction(doc, "MGL ББ: давхцсан шошго зөөх"))
            {
                t.Start();
                FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new BbSwallowWarnings());
                t.SetFailureHandlingOptions(fho);
                foreach (var p in plan)
                {
                    using (var st = new SubTransaction(doc))
                    {
                        try
                        {
                            st.Start();
                            View v = p.Item1;
                            double k = Math.Max(1, v.Scale) / 304.8;
                            XYZ d = (v.RightDirection * p.Item3.DU + v.UpDirection * p.Item3.DV) * k;
                            p.Item2.TagHeadPosition = p.Item2.TagHeadPosition + d;
                            st.Commit(); n++;
                            Debug?.Add("MOVED\t" + p.Item2.Id.Value + "\t" + v.Name + "\tdu " + p.Item3.DU.ToString("0.00") + "\tdv " + p.Item3.DV.ToString("0.00"));
                        }
                        catch { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); bad++; Unshift(p.Item3); }
                    }
                }
                if (t.Commit() != TransactionStatus.Committed)
                {
                    foreach (var p in plan) Unshift(p.Item3);
                    n = 0; notes?.Add("Давхцсан шошго зөөх — гүйлгээ бүтсэнгүй.");
                }
            }
            if (bad > 0) notes?.Add("Давхцсан шошго зөөх: " + bad + " шошго зөөгдсөнгүй (буцаав).");
            // Хайрцгууд PlanMoves-оор аль хэдийн шилжсэн (бүтэлгүйг нь буцаасан) — Revit-ээс дахин хэмжилгүй давхцлыг шинэчилнэ (13 с → мс).
            foreach (ViewResult r in rs) r.Clashes = BbOverlap.Find(r.Boxes).Where(c => !(c.A.Kind == "bubble" && c.B.Kind == "bubble")).ToList();
            return n;
        }

        /// <summary>
        /// Шошго зөөсний ДАРАА үлдсэн давхцлыг хэмжээсийн БИЧВЭР зөөж салгах төлөвлөгөө (хэрэглэгч 2026-12-01: «Зураг шалгах» → «Засах»; GATEWAY B-ийн
        /// дамнурууны хуудсуудад 19 давхцлаас 15 нь хэмжээс × хэмжээс байв).  Зөвхөн бичвэр хөдөлнө — хэмжээсийн шугам, лавлагаа, утга хэвээр.  Хадсан,
        /// өөр хүний эзэмшлийн хэмжээс хөдлөхгүй.  <see cref="Plan"/>-ын дараа дуудна (хайрцгууд тэр байрлалаас үргэлжилнэ).
        /// </summary>
        public static List<Tuple<View, Dimension, BbInkMove>> PlanDims(Document doc, List<ViewResult> rs, double maxShift = 8, double minDepth = BbOverlap.MinDepthMm)
        {
            var plan = new List<Tuple<View, Dimension, BbInkMove>>();
            foreach (ViewResult r in rs)
            {
                if (BbOverlap.Find(r.Boxes).Count(c => !(c.A.Kind == "bubble" && c.B.Kind == "bubble")) == 0) continue;
                var dims = new Dictionary<long, Dimension>();
                foreach (BbInkBox b in r.Boxes.Where(x => x.Kind == "dim"))
                {
                    if (dims.ContainsKey(b.Id)) continue;
                    try
                    {
                        if (!(doc.GetElement(new ElementId(b.Id)) is Dimension d) || d.Pinned) continue;
                        if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, d.Id) == CheckoutStatus.OwnedByOtherUser) continue;
                        dims[b.Id] = d;
                    }
                    catch { }
                }
                if (dims.Count == 0) continue;
                HashSet<BbInkBox> twins = BbOverlap.Twins(r.Boxes);   // давхардсан хэмжээсийн бичвэрийг салгахгүй
                foreach (BbInkMove m in BbOverlap.PlanMoves(r.Boxes, x => x.Kind == "dim" && dims.ContainsKey(x.Id) && !twins.Contains(x), maxShift, 0.6, minDepth))
                    plan.Add(Tuple.Create(r.View, dims[m.Box.Id], m));
            }
            return plan;
        }

        /// <summary><see cref="PlanDims"/>-ын шилжилтийг хийнэ: сегментийн (эсвэл хэмжээсийн) TextPosition-ыг зөөнө.  Зөөсөн бичвэрийн тоо.</summary>
        public static int ApplyDims(Document doc, List<Tuple<View, Dimension, BbInkMove>> plan, List<string> notes)
        {
            if (plan == null || plan.Count == 0 || doc.IsReadOnly || doc.IsModifiable) return 0;
            int n = 0, bad = 0;
            using (var t = new Transaction(doc, "MGL ББ: давхцсан хэмжээсийн бичвэр зөөх"))
            {
                t.Start();
                FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new BbSwallowWarnings());
                t.SetFailureHandlingOptions(fho);
                foreach (var p in plan)
                {
                    using (var st = new SubTransaction(doc))
                    {
                        try
                        {
                            st.Start();
                            View v = p.Item1;
                            Dimension d = p.Item2;
                            double k = Math.Max(1, v.Scale) / 304.8;
                            XYZ dd = (v.RightDirection * p.Item3.DU + v.UpDirection * p.Item3.DV) * k;
                            int seg = p.Item3.Box.Seg;
                            if (seg < 0 || d.NumberOfSegments == 0) d.TextPosition = d.TextPosition + dd;
                            else
                            {
                                DimensionSegment s = d.Segments.get_Item(seg);
                                s.TextPosition = s.TextPosition + dd;
                            }
                            st.Commit(); n++;
                            Debug?.Add("DIMMOVED\t" + d.Id.Value + "\tseg " + seg + "\t" + v.Name + "\tdu " + p.Item3.DU.ToString("0.00") + "\tdv " + p.Item3.DV.ToString("0.00"));
                        }
                        catch { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); bad++; Unshift(p.Item3); }
                    }
                }
                if (t.Commit() != TransactionStatus.Committed)
                {
                    foreach (var p in plan) Unshift(p.Item3);
                    n = 0; notes?.Add("Хэмжээсийн бичвэр зөөх — гүйлгээ бүтсэнгүй.");
                }
            }
            if (bad > 0) notes?.Add("Хэмжээсийн бичвэр зөөх: " + bad + " бичвэр зөөгдсөнгүй (буцаав).");
            return n;
        }

        private static void Unshift(BbInkMove m)
        {
            if (m == null || m.Box == null) return;
            m.Box.U0 -= m.DU; m.Box.U1 -= m.DU; m.Box.V0 -= m.DV; m.Box.V1 -= m.DV;
            m.DU = m.DV = 0;
        }

        /// <summary>Асуудлын жагсаалтад: харагдац бүрд нэг Warning (давхцлын тоо + эхний 4 жишээ).</summary>
        public static int ToIssues(List<ViewResult> rs, List<BbIssue> issues)
        {
            int n = 0;
            foreach (ViewResult r in rs.Where(x => x.Clashes.Count > 0))
            {
                n += r.Clashes.Count;
                var top = r.Clashes.OrderByDescending(c => c.Depth).Take(4).Select(BbOverlap.Describe);
                issues.Add(new BbIssue
                {
                    Tool = "Давхцал шалгах", Severity = BbSeverity.Warning, View = r.View.Name, ViewId = r.View.Id.Value,
                    Problem = "Тэмдэглэгээ давхцсан " + r.Clashes.Count + (r.Sheet != null ? " (хуудас " + r.Sheet.SheetNumber + ")" : "") + ": " + string.Join("; ", top),
                    Proposal = "Шошго / хэмжээсийн бичвэрийг зөөж салгах (уншигдахгүй болсон).",
                    Key = "overlap|" + r.View.Name,
                });
            }
            return n;
        }
    }

    internal static class BbSheetOverlapLog { internal static string Last = ""; }
}
