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
                    BbPlates.AnnotateWall(c.Doc, v, role, it.Wall.ViewHosts.TryGetValue(v.Id.Value, out List<Element> vh) ? vh : hosts, c.Std.Plate, c.Rep, it.Mark, c.Opt.HideForeignRebar, c.Opt.NeighbourMiddle);
        }

        protected override void Tidy(DrawCtx c, GenerateFlow.Item it, BbGenResult r, List<View> all)
        {
            BbPlates.TidyMarks(c.Doc, all, c.Roles);
            base.Tidy(c, it, r, all);
        }

        protected override ViewSheet SchedulesHome(Document doc, List<ViewSheet> sh) { return sh.Count > 1 ? BbSheets.RoomiestSheet(doc, sh) : sh[sh.Count - 1]; }
    }
}
