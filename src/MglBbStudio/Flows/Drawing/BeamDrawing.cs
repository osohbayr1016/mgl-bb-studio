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
    }
}
