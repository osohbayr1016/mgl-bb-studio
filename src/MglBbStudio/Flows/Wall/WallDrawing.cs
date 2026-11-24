using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.Flows;
using MglBb.RevitSide;

namespace MglBb.Generate
{
    /// <summary>Цутгамал хана — хэв, арматурчлал (давхраар хэсэглэсэн), огтлол, хуудас, түүвэр.  Ханын зургийн хөгжүүлэлт энд.</summary>
    internal sealed class WallDrawing : ElementDrawing
    {
        public override string Element { get { return BbElements.Wall; } }

        protected override BbGenResult Create(DrawCtx c, GenerateFlow.Item it) { return BbPlates.CreateWall(c.Doc, it.Wall, c.Std, c.Opt, c.Roles); }

        protected override void Annotate(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            IList<Element> hosts = it.Wall.Members.Cast<Element>().ToList();
            foreach (View v in r.Elevations.Cast<View>().Concat(r.Sections).Concat(r.Plans))
                if (c.Roles.TryGetValue(v.Id.Value, out string role))
                {
                    IList<Element> vhosts = it.Wall.ViewHosts.TryGetValue(v.Id.Value, out List<Element> vh) ? vh : hosts;
                    // Харагдац бүр тусдаа: нэг харагдацын алдаа зөвхөн тэр харагдацыг буцаана (хэрэглэгч 2026-11-24; dalai-23 AnnotateFlow.ViewIsolated).
                    MglBb.Annotate.AnnotateFlow.ViewIsolated(c.Doc, v, c.Rep, Element, "тэмдэглэх",
                        () => BbPlates.AnnotateWall(c.Doc, v, role, vhosts, c.Std.Plate, c.Rep, it.Mark, c.Opt.HideForeignRebar, c.Opt.NeighbourMiddle));
                }
        }

        protected override void Tidy(DrawCtx c, GenerateFlow.Item it, BbGenResult r, List<View> all)
        {
            BbPlates.TidyMarks(c.Doc, all, c.Roles);
            base.Tidy(c, it, r, all);
        }

        protected override void Sheets(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            // Давтагдах давхрын «a=3.3м» тэмдгийг crop-оор тайрсан (BbDatums.Trim — Tidy-гийн ДАРАА) түвшний толгой руу (B блок ЦХ-1 6-58).
            try
            {
                using (var t = new Transaction(c.Doc, "MGL ББ: давтагдах давхрын тэмдэг " + it.Mark))
                {
                    t.Start();
                    FlowCommon.Swallow(t);
                    int n = 0;
                    foreach (View v in r.Elevations.Cast<View>()) n += BbWallRepeatMark.Align(c.Doc, v, c.Std.Plate);
                    if (n > 0) t.Commit(); else t.RollBack();
                }
            }
            catch { }
            base.Sheets(c, it, r);
            // Ханын түүвэр (хэрэглэгч 2026-11-24 «аль алийг нь»): Мандала хэв маягт босоо / хэвтээ тусдаа; муфтын тоо түүврийн доор.
            BbPlateStandard ps = c.Std.Plate;
            if (!ps.WallScheduleSplit && !ps.WallCouplerCount) return;
            try
            {
                using (var t = new Transaction(c.Doc, "MGL ББ: ханын түүвэр " + it.Mark))
                {
                    t.Start();
                    FlowCommon.Swallow(t);
                    ViewSchedule hor = ps.WallScheduleSplit ? BbWallSchedules.SplitVerticalHorizontal(c.Doc, it.Mark, c.Notes) : null;
                    BbWallSchedules.Place(c.Doc, it.Mark, hor, ps.WallCouplerCount, c.Notes);
                    t.Commit();
                }
            }
            catch (Exception ex) { c.Notes.Add(it.Mark + ": ханын түүвэр — " + ex.Message.Split('\n')[0]); }
        }

        protected override ViewSheet SchedulesHome(Document doc, List<ViewSheet> sh) { return sh.Count > 1 ? BbSheets.RoomiestSheet(doc, sh) : sh[sh.Count - 1]; }
    }
}
