using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Breaks
{
    /// <summary>
    /// «Break line»: сонгосон (Project Browser / хуудас) эсвэл идэвхтэй огтлол / дэлгээсэд crop-ын ирмэгийг дайрсан бүтээцэд break line тавина.
    /// Дамнурууных — сурсан дүрмээр (<see cref="BbBreaks.Section"/> / <see cref="BbBreaks.Elevation"/>), бусад бүх огтлол, дэлгээс (багана, хана, хучилт,
    /// ангилалгүй) — <see cref="BbBreaks.General"/> (хэрэглэгч 2026-11-20: «багана болон бусад ямар огтлол дэлгээс ажиллахаар болго»).
    /// </summary>
    internal static class BreakFlow
    {
        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var views = new List<ViewSection>();
            foreach (ElementId id in uidoc.Selection.GetElementIds())
            {
                Element e = doc.GetElement(id);
                if (e is ViewSheet sh)
                {
                    foreach (ElementId vp in sh.GetAllViewports())
                        if (doc.GetElement(vp) is Viewport p && doc.GetElement(p.ViewId) is ViewSection vs) views.Add(vs);
                }
                else if (e is Viewport vpt && doc.GetElement(vpt.ViewId) is ViewSection vs2) views.Add(vs2);
                else if (e is ViewSection vs3) views.Add(vs3);
            }
            if (views.Count == 0 && uidoc.ActiveView is ViewSection av) views.Add(av);
            if (views.Count == 0 && uidoc.ActiveView is ViewSheet ash)
                foreach (ElementId vp in ash.GetAllViewports())
                    if (doc.GetElement(vp) is Viewport p && doc.GetElement(p.ViewId) is ViewSection vs) views.Add(vs);
            views = views.Where(v => !v.IsTemplate).GroupBy(v => v.Id.Value).Select(g => g.First()).ToList();

            // Бүх огтлол / дэлгээс: дамнурууных — сурсан (батлагдсан) дүрмээр, бусад (багана, хана, хучилт, ангилалгүй) — ерөнхий дүрмээр.
            var beamSecs = new List<KeyValuePair<ViewSection, BbViewSample>>();
            foreach (ViewSection v in views)
            {
                BbViewSample smp = null;
                try { smp = BbLearner.Classify(doc, v); } catch { }
                beamSecs.Add(new KeyValuePair<ViewSection, BbViewSample>(v, smp));
            }
            Func<BbViewSample, bool> isBeam = s => s != null && (s.Kind == BbMemberKind.Beam || s.Kind == BbMemberKind.BeamAux);
            if (beamSecs.Count == 0)
            {
                TaskDialog.Show("MGL ББ — Break line", "Огтлол / дэлгээс нээх, эсвэл Project Browser / хуудаснаас харагдац (эсвэл хуудас) сонгоно уу.");
                return Result.Cancelled;
            }

            var dlg = new BbDialog("MGL ББ — Break line", "Crop-ын ирмэгийг дайрсан бүтээцэд break line тавина.  Дамнурууны огтлол: зүүн/баруун ирмэгийг дайрсан хучилтад; " +
                "дамнурууны дэлгээс: зүүн/баруун ирмэгт дамнуруу, дээд/доод ирмэгт багана.  Бусад огтлол, дэлгээс (багана, хана, хучилт …): аль ч ирмэгийг дайрсан " +
                "дамнуруу, багана, хана, хучилт, суурь бүрд.  Энэ хэрэгслийн өмнө тавьсан нь солигдоно, гараар тавьсан break line хөндөгдөхгүй.", 600);
            dlg.Section("Харагдац (" + beamSecs.Count + ")");
            dlg.List(beamSecs.Select(x => x.Key.Name + "   — " + KindName(x.Value)), Math.Min(200, 26 + 18 * beamSecs.Count));
            var optBox = FlowCommon.OptionCombo(dlg, doc, out BbOptionBook book);
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            BbStandard std = FlowCommon.StandardFor(doc, book, optBox, out string src);

            var rep = new BbAnnoReport();
            using (var tg = new TransactionGroup(doc, "MGL ББ: break line"))
            {
                tg.Start();
                try
                {
                    // Харагдац бүр тусдаа (BbIsolate): нэгийн алдаа бусдыг буцаахгүй.
                    foreach (var x in beamSecs)
                        BbIsolate.Run(doc, "break line «" + x.Key.Name + "»", BbIsolate.ElementOf(x.Value), rep, () =>
                        {
                            if (isBeam(x.Value))
                            {
                                if (x.Value.IsSection) BbBreaks.Section(doc, x.Key, std.For(x.Value.Kind), rep, x.Value.Mark);
                                else BbBreaks.Elevation(doc, x.Key, std.For(x.Value.Kind), rep, x.Value.Mark);
                            }
                            else
                            {
                                BbMemberStandard ms = x.Value != null ? std.For(x.Value.Kind) : std.Beam;
                                if (string.IsNullOrWhiteSpace(ms?.BreakFamily)) ms = std.Beam;
                                BbBreaks.General(doc, x.Key, ms, rep, x.Value?.Mark ?? "");
                            }
                        });
                    tg.Assimilate();
                }
                catch
                {
                    if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack();
                    throw;
                }
            }
            var lines = new List<string> { "Дамнуруу " + beamSecs.Count(x => isBeam(x.Value)) + ", бусад огтлол / дэлгээс " + beamSecs.Count(x => !isBeam(x.Value)) + ", break line " + rep.Breaks, "Стандарт: " + src, "" };
            lines.AddRange(rep.Notes.Take(8));
            // Алдаа, анхааруулга гараагүй бол FlowCommon.Summary цонх харуулахгүй (хэрэглэгч 2026-11-20); 0 тавигдвал «0 break line …» → харуулна.
            FlowCommon.Summary(uidoc, "Break line", rep.Breaks + " break line тавилаа.", lines, rep.Issues);
            return Result.Succeeded;
        }

        private static string KindName(BbViewSample s)
        {
            if (s == null) return "огтлол / дэлгээс";
            string k = s.Kind == BbMemberKind.Beam || s.Kind == BbMemberKind.BeamAux ? "дамнуруу" : s.Kind == BbMemberKind.Column ? "багана"
                : s.Kind == BbMemberKind.Wall ? "хана" : s.Kind == BbMemberKind.Slab ? "хучилт" : "хүрээ";
            return k + (s.IsSection ? " огтлол" : " дэлгээс");
        }
    }
}
