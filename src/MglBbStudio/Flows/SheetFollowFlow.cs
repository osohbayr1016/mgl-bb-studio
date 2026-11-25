using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.SheetFollow
{
    /// <summary>«Хуудас дагах»: нээлттэй (эсвэл Project Browser-оос сонгосон нэг) хуудсыг загвар болгож, сонгосон тэмдгүүдийг ижил байрлалаар шинэ хуудсанд.</summary>
    internal static class SheetFollowFlow
    {
        private const string Title = "MGL ББ — Хуудас дагах";

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            ViewSheet src = uidoc.ActiveView as ViewSheet;
            if (src == null)
            {
                var sel = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<ViewSheet>().ToList();
                if (sel.Count == 1) src = sel[0];
            }
            if (src == null)
            {
                TaskDialog.Show(Title, "Гараар байршуулсан загвар хуудсаа нээгээд (эсвэл Project Browser-оос нэгийг сонгоод) дахин дарна уу.");
                return Result.Cancelled;
            }
            BbSheetFollow.Plan plan = BbSheetFollow.Analyze(doc, src);
            if (plan.Problem != null) { TaskDialog.Show(Title, plan.Problem); return Result.Cancelled; }
            if (plan.Candidates.Count == 0)
            {
                TaskDialog.Show(Title, "«" + src.SheetNumber + "» загварын харагдацтай ижил нэртэй өөр тэмдгийн (" + plan.Prefix + "-…) харагдац / түүвэр олдсонгүй.");
                return Result.Cancelled;
            }

            var dlg = new BbDialog(Title, "Загвар: «" + src.SheetNumber + " " + src.Name + "» — хуудсанд " + plan.SrcMarks.Count + " тэмдэг (" + string.Join(", ", plan.SrcMarks) +
                "), тэмдэг бүрт " + plan.TemplateRoles + " харагдац / түүвэр.  Сонгосон тэмдгүүдийг яг ижил байрлалаар шинэ хуудсанд тавина.", 680);
            dlg.OkButton.Content = "Байршуулах";
            var rows = plan.Candidates.Select(g => g.Mark + "   · " + g.Roles + "/" + plan.TemplateRoles + (g.OnSheet != null ? "   (аль хэдийн " + g.OnSheet + "-д)" : "")).ToList();
            var lb = dlg.Picker(rows, Math.Min(340, 40 + 22 * rows.Count), rows.Count > 10);
            for (int i = 0; i < plan.Candidates.Count; i++) if (plan.Candidates[i].OnSheet == null) lb.SelectedItems.Add(lb.Items[i]);
            dlg.Note("Хуудас = загварын хуулбар (хүрээ, тайлбар, зааг шугам), нэр / дугаарыг дараалуулна.  Загвар хуудсыг хөндөхгүй.  " +
                     "«n/" + plan.TemplateRoles + "» — загварын хэдэн харагдац / түүвэр тэр тэмдэгт олдсон.  Буцаах бол Ctrl+Z.");
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            var marks = lb.SelectedItems.Cast<object>().Select(o => plan.Candidates[lb.Items.IndexOf(o)].Mark).ToList();
            if (marks.Count == 0) return Result.Cancelled;

            BbSheetFollow.Result res;
            using (var t = new Transaction(doc, "MGL ББ: хуудас дагах (" + src.SheetNumber + ")"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                res = BbSheetFollow.Place(doc, plan, marks);
                t.Commit();
            }
            if (res.Notes.Count == 0 && res.Failed == 0) return Result.Succeeded;   // асуудалгүй — дүнгийн цонхгүй
            new TaskDialog(Title)
            {
                MainInstruction = res.Placed + " тэмдэг " + res.Sheets.Count + " хуудсанд" + (res.Failed > 0 ? ", " + res.Failed + " алдаа (зөвхөн тэдгээрийг буцаав)." : "."),
                MainContent = string.Join(Environment.NewLine, res.Sheets.Concat(res.Notes).Take(18)) + (res.Sheets.Count + res.Notes.Count > 18 ? Environment.NewLine + "…" : ""),
            }.Show();
            return Result.Succeeded;
        }
    }
}
