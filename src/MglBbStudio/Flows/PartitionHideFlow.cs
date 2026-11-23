using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using MglBb.Flows;
using MglBb.RevitSide;

namespace MglBb.PartitionHide
{
    /// <summary>
    /// «Partition-аар нуух»: идэвхтэй харагдац, идэвхтэй хуудасны харагдацууд, эсвэл Project Browser-оос сонгосон харагдац / хуудсууд —
    /// хамааралгүй арматурыг хостоор биш Partition-аар нуудаг болгоно (хэрэглэгч 2026-11-20).  Зөвхөн эдгээр харагдацыг засна.
    /// </summary>
    internal static class PartitionHideFlow
    {
        private const string Title = "MGL ББ — Арматурыг Partition-аар нуух";

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var views = new List<View>();
            void AddView(View v)
            {
                if (v == null || v.IsTemplate) return;
                if (v is ViewSheet s) { foreach (ElementId id in s.GetAllPlacedViews()) AddView(doc.GetElement(id) as View); return; }
                if (!views.Any(x => x.Id == v.Id)) views.Add(v);
            }
            foreach (ElementId id in uidoc.Selection.GetElementIds()) AddView(doc.GetElement(id) as View);
            if (views.Count == 0) AddView(uidoc.ActiveView);
            views = views.Where(v => v.ViewType == ViewType.Section || v.ViewType == ViewType.Detail || v.ViewType == ViewType.FloorPlan
                                     || v.ViewType == ViewType.EngineeringPlan || v.ViewType == ViewType.Elevation || v.ViewType == ViewType.ThreeD).ToList();
            if (views.Count == 0)
            {
                TaskDialog.Show(Title, "Арматурын харагдац (огтлол, дэлгээс, төлөвлөгөө) нээх эсвэл хуудас / харагдацаа Project Browser-оос сонгоно уу.");
                return Result.Cancelled;
            }

            var ask = new TaskDialog(Title)
            {
                MainInstruction = views.Count + " харагдацыг Partition-аар нуудаг болгох уу?",
                MainContent = "Харагдацын нэрэн дэх гишүүний тэмдгээр (ДН-1, Б-2, ЦХ-3, хучилтын тэмдэг …) тухайн гишүүний Partition-тай арматур л харагдана.  " +
                              "Бусад арматур filter-ээр нуугдана — хост солигдсон ч харагдах байдал өөрчлөгдөхгүй.  Хуучин дүрмээр хост өөр учраас нуугдсан, " +
                              "Partition нь энэ гишүүнийх арматурыг дахин харуулна; таны гараар нуусан гишүүний арматурыг хөндөхгүй.  Partition хоосон арматур нуугдана.  " +
                              "Зөвхөн эдгээр харагдац өөрчлөгдөнө.",
                CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                DefaultButton = TaskDialogResult.Yes,
            };
            if (ask.Show() != TaskDialogResult.Yes) return Result.Cancelled;

            var lines = new List<string>();
            int done = 0, skipped = 0;
            // Workshared: харагдацыг эхлээд эзэмшинэ — өөр хэрэглэгч / таны өөр local эзэмшиж байвал нуух нь чимээгүй бүтэлгүйтдэг байв (хэрэглэгч 2026-11-23).
            var locked = new HashSet<long>();
            if (doc.IsWorkshared)
            {
                foreach (View v in views)
                {
                    try
                    {
                        if (WorksharingUtils.GetCheckoutStatus(doc, v.Id) == CheckoutStatus.OwnedByOtherUser) { locked.Add(v.Id.Value); continue; }
                        ICollection<ElementId> got = WorksharingUtils.CheckoutElements(doc, new List<ElementId> { v.Id });
                        if (!got.Contains(v.Id)) locked.Add(v.Id.Value);
                    }
                    catch { }   // төвгүй (detached) файл — шалгах шаардлагагүй
                }
            }
            using (var t = new Transaction(doc, "MGL ББ: арматурыг Partition-аар нуух"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                var marks = BbPartitionHide.MarkIndex(doc);
                var bars = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().ToList();
                foreach (View v in views)
                {
                    if (locked.Contains(v.Id.Value))
                    {
                        string who = "";
                        try { who = WorksharingUtils.GetWorksharingTooltipInfo(doc, v.Id).Owner; } catch { }
                        lines.Add("«" + v.Name + "»: харагдацыг " + (who.Length > 0 ? "«" + who + "»" : "өөр хэрэглэгч / өөр local") + " эзэмшиж байна — засах эрхгүй, алгасав.");
                        skipped++;
                        continue;
                    }
                    string r = null;
                    var problems = new List<string>();
                    try { r = BbPartitionHide.ConvertView(doc, v, marks, bars, problems); }
                    catch (Exception ex) { r = "«" + v.Name + "»: алдаа — " + ex.Message.Split('\n')[0]; skipped++; }
                    if (r == null) { lines.Add("«" + v.Name + "»: нэрэнд гишүүний тэмдэг олдсонгүй — алгасав."); skipped++; }
                    else
                    {
                        lines.Add(r);
                        lines.AddRange(problems.Select(p => "   ⚠ " + p));
                        if (r.Contains("алдаа")) { }
                        else if (problems.Count > 0) skipped++;
                        else done++;
                    }
                }
                if (t.Commit() != TransactionStatus.Committed)
                {
                    TaskDialog.Show(Title, "Буцаагдлаа — загвар өөрчлөгдөөгүй.");
                    return Result.Failed;
                }
            }
            if (skipped == 0) return Result.Succeeded;   // асуудалгүй — дүнгийн цонх харуулахгүй (хэрэглэгч 2026-11-20)
            new TaskDialog(Title)
            {
                MainInstruction = done + " харагдацыг Partition-аар нуудаг болгов" + (skipped > 0 ? ", " + skipped + " алгасав." : "."),
                MainContent = string.Join(Environment.NewLine, lines.Take(16)) + (lines.Count > 16 ? Environment.NewLine + "… +" + (lines.Count - 16) : ""),
            }.Show();
            return Result.Succeeded;
        }
    }
}
