using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.Flows;
using MglBb.RevitSide;

namespace MglBb.Generate
{
    /// <summary>Багана — дэлгээс, огтлол, хуудас; давхар бүрээр горимд GATEWAY A-ийн хуудасны зохиомж ба сүүлд сурсан дуусгалт.  Баганын зургийн хөгжүүлэлт энд.</summary>
    internal sealed class ColumnDrawing : ElementDrawing
    {
        public override string Element { get { return BbElements.Column; } }

        protected override BbGenResult Create(DrawCtx c, GenerateFlow.Item it) { return BbColumns.Create(c.Doc, it.Column, c.Std, c.Opt); }

        protected override void Sheets(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            base.Sheets(c, it, r);
            if (r.Elevations.Count + r.Sections.Count == 0) return;
            Document doc = c.Doc; GenerateFlow.GenRun g = c.G; BbStandard std = c.Std; List<string> notes = c.Notes;
            // Багана: GATEWAY A-ийн хуудасны зохиомж (давхар бүрээр горимд) — хуудсуудыг дахин байрлуулна, бүлэглэл бүрийн түүвэртэй.
            if (c.Opt.ColumnPerStorey && c.Schedules && !string.IsNullOrEmpty(it.Mark))
            {
                try
                {
                    var before = new HashSet<ElementId>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).ToElementIds());
                    string log = BbColumnSheetsA.Run(doc, it.Mark, false, false, BbHiddenColRebarGen.IsHiddenMark(doc, it.Mark) ? BbHiddenColRebarGen.HiddenName(std.Column.ElevName(it.Mark, 1)) : std.Column.ElevName(it.Mark, 1), std.Sheet.ElevViewportType, std.Sheet.SecViewportType);
                    g.CreatedSheets.RemoveAll(x => x == null || !x.IsValidObject);
                    // Зохиомж хуудсыг шинээр үүсгэж / устгадаг — жагсаалт ба хуучин түүврийн хуудасны тэмдэглэлийг шинэчилнэ.
                    foreach (ViewSheet ns in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !before.Contains(x.Id)).OrderBy(x => x.SheetNumber, StringComparer.Ordinal))
                        if (!g.CreatedSheets.Any(x => x.Id == ns.Id)) g.CreatedSheets.Add(ns);
                    string mk = it.Mark;
                    notes.RemoveAll(x => x != null && x.IndexOf("үүвэр", StringComparison.Ordinal) >= 0 && (x.Contains(" " + mk + "»") || x.StartsWith(mk + ":", StringComparison.Ordinal)));
                    notes.Add(mk + ": GATEWAY A-ийн хуудасны зохиомж — бүлэглэл бүрийн хэсгийн тодорхойлолт, материалын түүвэртэй.");
                    if (g.First != null && !g.First.IsValidObject) g.First = g.CreatedSheets.FirstOrDefault();
                    foreach (string ln in log.Split((char)10).Where(l => l.Contains("!"))) notes.Add(it.Mark + ": " + ln.Trim());
                }
                catch (Exception ex) { notes.Add(it.Mark + ": A блокийн хуудасны зохиомж — " + ex.Message); }
            }
            // Сүүлд сурсан баганын зураг эхнээсээ (алтан дүрэм): шилжвэрийн огтлол, ерөнхий мэдээллийн хуудас, хуудасны цэгцлэлт.
            if (c.Opt.ColumnPerStorey && c.Schedules && !string.IsNullOrEmpty(it.Mark) && !BbHiddenColRebarGen.IsHiddenMark(doc, it.Mark))
                BbColumnFinish.Run(doc, it.Mark, notes);
        }
    }
}
