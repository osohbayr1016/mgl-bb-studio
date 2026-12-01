using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.Flows;
using MglBb.RevitSide;

namespace MglBb.Generate
{
    /// <summary>Дамнуруу (туслах дамнуруу) — дэлгээс, огтлол, хуудас, түүвэр.  Дамнурууны зургийн хөгжүүлэлт энд.</summary>
    internal sealed class BeamDrawing : ElementDrawing
    {
        public override string Element { get { return BbElements.Beam; } }

        protected override BbGenResult Create(DrawCtx c, GenerateFlow.Item it) { return BbViews.CreateBeam(c.Doc, it.Beam, c.Std, c.Opt); }

        /// <summary>Тэнхлэгийн бөмбөлөг ба хамгийн доод хэмжээсийн шугамын хоорондох зай (цаасны мм).</summary>
        private const double GridFootGapPaperMm = 3;

        protected override void Tidy(DrawCtx c, GenerateFlow.Item it, BbGenResult r, List<View> all)
        {
            base.Tidy(c, it, r, all);
            if (!c.Opt.Datums) return;
            // Дэлгээсийн доорх гинжүүд (хомутын бүс, алгасал, тэнхлэг, нийт) crop-оос доош гардаг — тэнхлэгийн бөмбөлгийг тэдгээрийн доор
            // (B блок ТДН-1 5-1, GATEWAY A 5-1; өмнө нь бөмбөлөг гинжний дунд «100x20»-тай давхцаж байв).
            foreach (View e in r.Elevations)
            {
                try
                {
                    double? low = LowestHorizontalDim(c.Doc, e);
                    if (low.HasValue) BbDatums.SetGridFoot(e, low.Value - GridFootGapPaperMm / 304.8 * Math.Max(1, e.Scale));
                }
                catch { }
            }
        }

        /// <summary>
        /// Хэрэглэгчийн хуудасны бүтэц (GATEWAY B 5-7…5-11, «Огтлол нэмэх»-ээр хийсэн; хэрэглэгч 2026-12-01 «түүнээс суралцаад дамнурууны ажлын
        /// зургийг сайжруул»): дэлгээс дээр, огтлол бүтэн өргөнөөр мөр мөрөөр (зүүнээс баруун), түүвэр доод баруун буланд сул зайд доороос дээш.
        /// Хуучин (баруун талд түүврийн зурвас) байрлалаас ОЛОН хуудас гарвал хуучныг үлдээнэ.  <see cref="BbSheetStandard.BeamFullWidth"/> = false → хуучин.
        /// </summary>
        protected override void Sheets(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { SheetsCore(c, it, r); }
            finally { ElementDrawing.Log(Element, it.Mark + " — хуудас " + sw.ElapsedMilliseconds + " ms" + (c.Std.Sheet.BeamFullWidth ? " (бүтэн өргөн)" : "")); }
        }

        private void SheetsCore(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            if (!c.Std.Sheet.BeamFullWidth || !c.Schedules || string.IsNullOrEmpty(it.Mark) || r.Elevations.Count + r.Sections.Count == 0) { base.Sheets(c, it, r); return; }
            Document doc = c.Doc; GenerateFlow.GenRun g = c.G;
            using (var t = new Transaction(doc, "MGL ББ: хуудас " + it.Mark))
            {
                t.Start();
                FlowCommon.Swallow(t);
                var had = new HashSet<BbMemberKind>(c.RoleCache.Keys);
                // 1) Хэрэглэгчийн бүтэц.
                Try full;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    full = Layout(c, it, r, true);
                    if (full.Count == 1) { st.Commit(); Finish(c, g, full); t.Commit(); return; }
                    st.RollBack();
                    Forget(c, had);
                }
                // 2) Хуучин — цөөн хуудастай бол л тэр.
                Try old;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    old = Layout(c, it, r, false);
                    if (old.Count < full.Count) { st.Commit(); Finish(c, g, old); t.Commit(); return; }
                    st.RollBack();
                    Forget(c, had);
                }
                full = Layout(c, it, r, true);
                Finish(c, g, full);
                t.Commit();
            }
        }

        /// <summary>Буцаасан оролдлогын үеэр (түүврийн сангаас оруулсан — буцаагдсан) кэшлэгдсэн түүврийн дүрийг мартана.</summary>
        private static void Forget(DrawCtx c, HashSet<BbMemberKind> had)
        {
            foreach (BbMemberKind k in c.RoleCache.Keys.Where(k => !had.Contains(k)).ToList()) c.RoleCache.Remove(k);
        }

        private sealed class Try
        {
            public List<ViewSheet> Sheets = new List<ViewSheet>();
            public List<BbIssue> Issues = new List<BbIssue>();
            public List<string> Notes = new List<string>();
            public int Schedules;
            public int Count { get { return Sheets.Count; } }
        }

        private static Try Layout(DrawCtx c, GenerateFlow.Item it, BbGenResult r, bool fullWidth)
        {
            var res = new Try();
            bool fromBottom = c.Std.Sheet.SchedFromBottom;
            BbSheets.FullWidth = fullWidth;
            BbSchedules.AboveBand = fullWidth;
            if (fullWidth) c.Std.Sheet.SchedFromBottom = true;
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                List<ViewSheet> sh = BbSheets.Place(c.Doc, it.Mark, it.Kind, r.Elevations.Cast<View>().ToList(), r.Sections.Cast<View>().ToList(), c.Std, res.Issues, res.Notes);
                long tPlace = sw.ElapsedMilliseconds;
                if (sh.Count > 0)
                {
                    var more = new List<ViewSheet>();
                    ViewSheet home = sh[sh.Count - 1];
                    ViewSheet extra = null;
                    bool done = false;
                    long tSched = sw.ElapsedMilliseconds;
                    if (fullWidth)
                    {
                        // Хэрэглэгчийн 5-8 бүтэц: гишүүний түүврийг шууд нэг блокоор (хуучин аргаар байрлуулж, буцааж арилгахгүй — 8–17 с хэмнэнэ).
                        List<ViewSchedule> list = GenerateFlow.MemberSchedules(c.Doc, it.Mark, it.Kind, c.Std, c.RoleCache, res.Issues, res.Notes);
                        if (list != null && list.Count > 0)
                            using (var st = new SubTransaction(c.Doc))
                            {
                                st.Start();
                                var n2 = new List<string>();
                                bool ok = false;
                                try { ok = BbSchedules.ArrangeBottom(c.Doc, home, list, StackOverlapMm, n2); } catch { ok = false; }
                                if (ok) { st.Commit(); res.Notes.AddRange(n2); res.Schedules += list.Count; done = true; }
                                else st.RollBack();
                            }
                        if (!done && list != null && list.Count > 0)
                        {
                            extra = GenerateFlow.PlaceSchedulesList(c.Doc, it.Mark, it.Kind, home, c.Std, list, res.Issues, res.Notes, ref res.Schedules, more);
                            Restack(c.Doc, home);
                            // Түүврийн тусдаа хуудсанд гарсныг зурагтай хуудасны сул зайд хувааж — бүгд багтвал түүврийн хуудсыг устгана.
                            if (extra != null && more.Count == 0 && extra.GetAllViewports().Count == 0 && PullBack(c.Doc, extra, home, c.Std.Sheet, res.Notes))
                            {
                                res.Notes.RemoveAll(n => n.IndexOf("«" + extra.SheetNumber + " ", StringComparison.Ordinal) >= 0);
                                try { c.Doc.Delete(extra.Id); } catch { }
                                extra = null;
                            }
                        }
                    }
                    else extra = GenerateFlow.PlaceSchedules(c.Doc, it.Mark, it.Kind, home, c.Std, c.RoleCache, res.Issues, res.Notes, ref res.Schedules, more);
                    try { ElementDrawing.Log(BbElements.Beam, it.Mark + " — layout " + (fullWidth ? "full" : "old") + ": place " + tPlace + " ms, schedules " + (sw.ElapsedMilliseconds - tSched) + " ms" + (fullWidth ? (done ? " (блок)" : " (блок бүтсэнгүй)") : "")); } catch { }
                    if (extra != null) sh.Add(extra);
                    sh.AddRange(more.Where(x => x != null && x.IsValidObject));
                }
                res.Sheets = sh;
            }
            finally { BbSheets.FullWidth = false; BbSchedules.AboveBand = false; c.Std.Sheet.SchedFromBottom = fromBottom; }
            return res;
        }

        /// <summary>Хэрэглэгчийн 5-8: АРМАТУР / НЭГДСЭН / БЕТОН нэг хүснэгт шиг нийлнэ — хайрцаг нь 4.3 мм давхцана (хүрээний дотоод зай).</summary>
        internal const double StackOverlapMm = 4.3;

        /// <summary>
        /// Доороос өрсөн АРМАТУР (0), НЭГДСЭН (1), БЕТОН (2)-ыг нэг баганад (баруун ирмэг ижил) хэрэглэгчийнх шиг зайгүй нийлүүлнэ: БЕТОН байрандаа,
        /// НЭГДСЭН түүний дээр, АРМАТУР түүний дээр — зөвхөн ДООШ шилжинэ (чөлөөтэй зай).
        /// </summary>
        private static void Restack(Document doc, ViewSheet sheet)
        {
            try
            {
                doc.Regenerate();
                var inst = new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>()
                    .Where(q => !q.IsTitleblockRevisionSchedule && q.SegmentIndex < 0).ToList();
                ScheduleSheetInstance Pick(int order) => inst.FirstOrDefault(q => BbSchedules.StackOrder(q.Name) == order);
                ScheduleSheetInstance a = Pick(0), n = Pick(1), b = Pick(2);
                var stack = new[] { b, n, a }.Where(x => x != null).ToList();
                if (stack.Count < 2) return;
                double ov = StackOverlapMm / 304.8;
                BoundingBoxXYZ prev = stack[0].get_BoundingBox(sheet);
                for (int i = 1; i < stack.Count && prev != null; i++)
                {
                    BoundingBoxXYZ cur = stack[i].get_BoundingBox(sheet);
                    if (cur == null || Math.Abs(cur.Max.X - prev.Max.X) > 2 / 304.8) break;   // өөр баганад — хөндөхгүй
                    double dy = (prev.Max.Y - ov) - cur.Min.Y;
                    if (dy < 0)
                    {
                        XYZ p = stack[i].Point;
                        stack[i].Point = new XYZ(p.X, p.Y + dy, p.Z);
                        doc.Regenerate();
                        cur = stack[i].get_BoundingBox(sheet);
                    }
                    prev = cur;
                }
            }
            catch { }
        }

        /// <summary>Түүврийн хуудасны бүх түүврийг зурагтай хуудсанд (хувааж) — бүгд багтвал true; эс бөгөөс юу ч хөдөлгөхгүй (SubTransaction-аар буцаана).</summary>
        private static bool PullBack(Document doc, ViewSheet extra, ViewSheet home, BbSheetStandard ss, List<string> notes)
        {
            var inst = new FilteredElementCollector(doc, extra.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(q => !q.IsTitleblockRevisionSchedule).ToList();
            if (inst.Count == 0) return false;
            var scheds = inst.Select(q => doc.GetElement(q.ScheduleId) as ViewSchedule).Where(v => v != null).Distinct().ToList();
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                foreach (ScheduleSheetInstance q in inst) { try { doc.Delete(q.Id); } catch { } }
                var n2 = new List<string>();
                foreach (ViewSchedule vs in scheds)
                    if (!BbSchedules.PlaceSplitFree(doc, home, vs, ss, n2)) { st.RollBack(); return false; }
                st.Commit();
                notes.AddRange(n2);
                return true;
            }
        }

        private static void Finish(DrawCtx c, GenerateFlow.GenRun g, Try x)
        {
            c.Issues.AddRange(x.Issues);
            c.Notes.AddRange(x.Notes);
            g.Schedules += x.Schedules;
            g.Sheets += x.Sheets.Count;
            g.CreatedSheets.AddRange(x.Sheets);
            if (x.Sheets.Count > 0) g.First = x.Sheets[0];
        }

        /// <summary>Харагдацын хэвтээ (RightDirection-ий дагуу) хэмжээсийн шугамуудын хамгийн доод нь (p · UpDirection), байхгүй бол null.</summary>
        private static double? LowestHorizontalDim(Document doc, View v)
        {
            XYZ rt = v.RightDirection, up = v.UpDirection;
            double? low = null;
            foreach (Dimension d in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).Cast<Dimension>())
            {
                if (d.OwnerViewId != v.Id || !(d.Curve is Line ln)) continue;
                if (Math.Abs(ln.Direction.DotProduct(rt)) < 0.999) continue;
                double u = ln.Origin.DotProduct(up);
                if (!low.HasValue || u < low.Value) low = u;
            }
            return low;
        }
    }
}
