using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.Flows;
using MglBb.RevitSide;

namespace MglBb.Generate
{
    /// <summary>Рамын байгуулалт (тэнхлэг, дамнуруу, баганын төлөвлөгөө) — хуудасны алхам хучилтынхтай ижил.  Нийтлэг (common) элемент.</summary>
    internal sealed class FrameDrawing : SlabDrawing
    {
        public override string Element { get { return BbElements.Common; } }

        protected override BbGenResult Create(DrawCtx c, GenerateFlow.Item it) { return BbFramePlan.Create(c.Doc, it.Frame, c.Std, c.Opt, c.Roles); }

        protected override void Annotate(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            foreach (View v in r.Plans)
                MglBb.Annotate.AnnotateFlow.ViewIsolated(c.Doc, v, c.Rep, Element, "тэмдэглэх",
                    () => BbFramePlan.Annotate(c.Doc, v, it.Frame, c.Std.Plate, c.Rep, it.Mark, c.Opt.Datums));
        }
    }
}
