using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.Flows;
using MglBb.RevitSide;

namespace MglBb.Generate
{
    /// <summary>
    /// Хучилт — хэвний байгуулалт, доод / дээд үеийн төлөвлөгөө, давхцуулсан огтлол, материалын түүврийн хуудас.  Хучилтын зургийн хөгжүүлэлт энд.
    /// Рамын байгуулалт (<see cref="FrameDrawing"/>) төлөвлөгөөний хуудсыг эндээс хуваалцана.
    /// </summary>
    internal class SlabDrawing : ElementDrawing
    {
        public override string Element { get { return BbElements.Slab; } }

        protected override BbGenResult Create(DrawCtx c, GenerateFlow.Item it) { return BbPlates.CreateSlab(c.Doc, it.Slab, c.Std, c.Opt, c.Roles); }

        protected override void Annotate(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            IList<Element> hosts = it.Slab.Floors.Cast<Element>().ToList();
            // Харагдац бүр тусдаа (2026-11-24): нэг төлөвлөгөөний алдаа бусад төлөвлөгөө, хучилтын зургийг буцаахгүй.
            foreach (View v in r.Elevations.Cast<View>().Concat(r.Sections).Concat(r.Plans))
                if (c.Roles.TryGetValue(v.Id.Value, out string role))
                    MglBb.Annotate.AnnotateFlow.ViewIsolated(c.Doc, v, c.Rep, Element, "тэмдэглэх",
                        () => BbPlates.AnnotateSlab(c.Doc, v, role, hosts, c.Std.Plate, c.Rep, it.Mark, c.Opt.NeighbourMiddle));
        }

        /// <summary>Төлөвлөгөө тус бүр өөрийн хуудсанд — хамааралгүй огтлолын тэмдгийг нуухгүй.</summary>
        protected override void Tidy(DrawCtx c, GenerateFlow.Item it, BbGenResult r, List<View> all) { }

        protected override void Sheets(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            Document doc = c.Doc; GenerateFlow.GenRun g = c.G; BbStandard std = c.Std; BbGenOptions opt = c.Opt; List<string> notes = c.Notes;
            // Хучилт: төлөвлөгөө бүр өөрийн хуудсанд (ЖИШЭЭ-1 7-10/7-11/7-12), нэр = төлөвлөгөөний нэр.
            using (var t = new Transaction(doc, "MGL ББ: хуудас " + it.Mark))
            {
                t.Start();
                FlowCommon.Swallow(t);
                BbSlabSections.Deferred = new List<KeyValuePair<string, Action>>();
                foreach (View p in r.Plans)
                {
                    List<ViewSheet> sh;
                    BbSheets.TitleBlockOverride = it.Slab?.TitleBlock;
                    try { sh = BbSheets.Place(doc, p.Name, it.Kind, new List<View> { p }, new List<View>(), std, c.Issues, notes); }
                    finally { BbSheets.TitleBlockOverride = null; }
                    g.Sheets += sh.Count;
                    g.CreatedSheets.AddRange(sh);
                    if (sh.Count > 0) g.First = sh[0];
                    // Тэмдэгтэй хучилтын хэвний байгуулалт дээр давхцуулсан огтлолууд (C блок 7-5).
                    if (it.Slab != null && (it.Slab.SlabMark.Length > 0 || opt.SlabParts == "form") && sh.Count > 0 && c.Roles.TryGetValue(p.Id.Value, out string prole) && prole == BbPlates.RoleSlabForm)
                    {
                        try { g.Secs += BbSlabSections.Build(doc, it.Slab, std, p, sh[0], notes); }
                        catch (Exception ex) { notes.Add(it.Mark + ": хэвний огтлол — " + ex.Message); }
                    }
                }
                t.Commit();
            }
            // Огтлолын хэмжээс / тасархай шугам: ажил бүр тусдаа гүйлгээнд, алдаа гарвал зөвхөн тэр нь чимээгүй буцна.
            List<KeyValuePair<string, Action>> later = BbSlabSections.Deferred;
            BbSlabSections.Deferred = null;
            foreach (var job in later ?? new List<KeyValuePair<string, Action>>())
                using (var tj = new Transaction(doc, "MGL ББ: " + job.Key))
                {
                    tj.Start();
                    BbFrameSectionFix.Quiet(tj);
                    try
                    {
                        job.Value();
                        if (tj.Commit() != TransactionStatus.Committed)
                            notes.Add(job.Key + ": Revit хүлээж аваагүй (" + string.Join(" | ", BbFrameSectionFix.RollBackOnError.Last.Take(1)) + ") — гараар тавина.");
                    }
                    catch (Exception ex)
                    {
                        if (tj.HasStarted() && !tj.HasEnded()) tj.RollBack();
                        notes.Add(job.Key + ": " + ex.Message.Split((char)10)[0]);
                    }
                }
            // Түвшний тэмдэгтэй, арматуртай хучилт: материалын түүврийн хуудас (401 / 403 / 404 / 402; хувьсах арматуртай бол алтан дүрэм
            // plate.SlabVariableSchedule-ийн хэв маягаар).  Ийм нэртэй хуудас аль хэдийн байвал зөвхөн «дахин үүсгэх» (replace) үед солино.
            if (it.Slab != null && c.Schedules && opt.SlabParts != "form" && r.Plans.Count > 0 && (it.Slab.SlabMark.Length > 0 || it.Slab.Combined) && it.Slab.Floors.Any(f => BbGeom.RebarCount(f) > 0))
            {
                try
                {
                    string stitle = it.Slab.LevelText + " ТҮВШНИЙ ХУЧИЛТЫН МАТЕРИАЛЫН ТҮҮВЭР";
                    bool have = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Any(x => x.Name == stitle);
                    if (!have || opt.Existing == "replace")
                    {
                        var ssh = new List<ViewSheet>();
                        string log = BbSlabSchedules.RunSlab(doc, it.Slab, std, false, ssh);
                        ssh.RemoveAll(x => x == null || !x.IsValidObject);
                        g.Sheets += ssh.Count; g.Schedules += ssh.Count; g.CreatedSheets.AddRange(ssh);
                        foreach (string ln in log.Split((char)10).Select(x => x.Trim()).Where(x => x.StartsWith("!", StringComparison.Ordinal))) notes.Add(it.Slab.LevelText + " түүвэр: " + ln.TrimStart('!', ' '));
                        if (ssh.Count > 0) notes.Add(stitle + ": " + ssh.Count + " хуудас (" + string.Join(", ", ssh.Select(x => x.SheetNumber)) + ").");
                    }
                }
                catch (Exception ex) { notes.Add(it.Slab.LevelText + ": түүврийн хуудас — " + ex.Message.Split((char)10)[0]); }
            }
        }
    }
}
