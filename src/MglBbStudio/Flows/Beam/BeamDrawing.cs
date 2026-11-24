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
