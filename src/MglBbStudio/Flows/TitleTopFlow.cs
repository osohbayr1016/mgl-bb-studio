using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Flows;

namespace MglBb.TitleTop
{
    /// <summary>«Гарчиг дээр»: хуудсан дээрх харагдацын ДООР байгаа гарчгийг (view title) харагдацын зүүн ДЭЭД буланд, зургийн дээр байрлуулна.
    /// Сонгосон viewport-ууд; сонгоогүй бол идэвхтэй хуудасны бүх viewport; Project Browser-оос сонгосон хуудсууд.</summary>
    internal static class TitleTopFlow
    {
        private const string Title = "MGL ББ — Гарчиг дээр";
        private const double GapMm = 2;

        internal sealed class Outcome
        {
            public int Moved, Already, NoTitle, Failed;
            public readonly List<string> Errors = new List<string>();
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var sel = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).Where(e => e != null).ToList();
            var vps = sel.OfType<Viewport>().ToList();
            int sheets = 0;
            if (vps.Count == 0)
            {
                var picked = sel.OfType<ViewSheet>().ToList();
                if (picked.Count == 0 && uidoc.ActiveView is ViewSheet active) picked.Add(active);
                sheets = picked.Count;
                foreach (ViewSheet s in picked)
                    vps.AddRange(s.GetAllViewports().Select(id => doc.GetElement(id)).OfType<Viewport>());
            }
            if (vps.Count == 0)
            {
                TaskDialog.Show(Title, "Хуудас (sheet) нээгээд ажиллуулна уу.  Зөвхөн зарим харагдацад бол хуудсан дээр тэдгээр viewport-ыг сонгоно; " +
                                       "олон хуудсанд бол Project Browser-оос хуудсуудыг сонгоно.");
                return Result.Cancelled;
            }

            Outcome o;
            using (var t = new Transaction(doc, "MGL ББ: гарчиг дээр"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                o = Apply(doc, vps);
                if (o.Moved > 0) t.Commit(); else t.RollBack();
            }

            var lines = new List<string>();
            if (o.Already > 0) lines.Add("Аль хэдийн дээр байсан: " + o.Already);
            if (o.NoTitle > 0) lines.Add("Гарчиггүй viewport (No Title төрөл): " + o.NoTitle);
            if (o.Failed > 0)
            {
                lines.Add("Зөөж чадаагүй: " + o.Failed + " (өөр хэрэглэгч эзэмшиж байгаа байж болно)");
                lines.AddRange(o.Errors.Take(6).Select(e => "   " + e));
            }
            new TaskDialog(Title)
            {
                MainInstruction = (sheets > 1 ? sheets + " хуудасны " : "") + o.Moved + " харагдацын гарчгийг дээр нь гаргав.",
                MainContent = string.Join(Environment.NewLine, lines),
            }.Show();
            return o.Moved > 0 ? Result.Succeeded : Result.Cancelled;
        }

        /// <summary>Гарчгийн зүүн доод буланг viewport-ын хүрээний (гарчиггүй) зүүн дээд булангаас 2 мм дээр тавина.  Транзакц дотор дуудна.</summary>
        internal static Outcome Apply(Document doc, IEnumerable<Viewport> viewports)
        {
            var o = new Outcome();
            double gap = GapMm / 304.8, tol = 0.5 / 304.8;
            foreach (Viewport vp in viewports)
            {
                try
                {
                    Outline lo = vp.GetLabelOutline();
                    if (lo == null || lo.IsEmpty || lo.MaximumPoint.X - lo.MinimumPoint.X < tol) { o.NoTitle++; continue; }
                    Outline box = vp.GetBoxOutline();
                    double dx = box.MinimumPoint.X - lo.MinimumPoint.X;
                    double dy = box.MaximumPoint.Y + gap - lo.MinimumPoint.Y;
                    // Гарчиг аль хэдийн хүрээний дээд хагаст (инженер гараар зургийн дээр байрлуулсан) бол хөндөхгүй — зөвхөн доор байгааг зөөнө.
                    if (lo.MinimumPoint.Y > (box.MinimumPoint.Y + box.MaximumPoint.Y) / 2) { o.Already++; continue; }
                    vp.LabelOffset = vp.LabelOffset + new XYZ(dx, dy, 0);
                    o.Moved++;
                }
                catch (Exception ex)
                {
                    o.Failed++;
                    string name = null;
                    try { name = doc.GetElement(vp.ViewId)?.Name; } catch { }
                    o.Errors.Add("«" + name + "»: " + ex.Message);
                }
            }
            return o;
        }
    }
}
