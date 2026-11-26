using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.BeamRebar;
using MglBb.Core;
using MglBb.Core.Sketch;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>«Багана дугаарлах»: даалгавар / загварын арматур / огтлолоор ижил баганад нэг марк (Б-1, Б-2 … тэнхлэгийн эрэмбээр).</summary>
    internal static class ColumnNumberFlow
    {
        private const string Title = "MGL ББ — Багана дугаарлах";

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var dlg = new BbDialog(Title, "Баганын босоо мөр бүрийн давхар бүрийн огтлол ба ажлын арматур ижил бол нэг марк өгнө.  Дугаар тэнхлэгийн өсөх эрэмбээр " +
                                   "(эхлээд хэвтээ тэнхлэг, дотроо босоо).  Зөвхөн баганын Mark параметр бичигдэнэ.", 620);
            dlg.OkButton.Content = "Үргэлжлүүлэх";
            var sk = BbSketchStore.Load(SketchTaskFlow.StorePath(doc));
            var src = dlg.Combo("Үндэслэл", new[] { "«MGL Лира даалгавар»-ын даалгавар (хавтас сонгоно)", "Загварт байгаа баганын арматур", "Зөвхөн огтлол", "Гар даалгавар (PDF-ээс уншсан, " + sk.Bars.Count + " элемент)" }, sk.Bars.Count > 0 ? 3 : 0);
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var l = new TextBlock { Text = "Тэмдгийн эхлэл", Width = 190, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(l, Dock.Left);
            var pre = new System.Windows.Controls.TextBox { Text = "Б-" };
            row.Children.Add(l); row.Children.Add(pre);
            dlg.Add(row);
            var vFirst = dlg.Check("Эхлээд босоо тэнхлэгээр эрэмбэлэх (X1, X2 …)", false);
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;

            var want = src.SelectedIndex == 0 ? BbColumnNumbering.Source.Task : src.SelectedIndex == 1 ? BbColumnNumbering.Source.Model : src.SelectedIndex == 2 ? BbColumnNumbering.Source.Section : BbColumnNumbering.Source.Sketch;
            BbLiraTask task = null;
            if (want == BbColumnNumbering.Source.Task)
            {
                task = LiraTaskFill.Pick(null, out string err);
                if (task == null) { if (err != null) TaskDialog.Show(Title, err); return Result.Cancelled; }
            }
            string prefix = string.IsNullOrWhiteSpace(pre.Text) ? "Б-" : pre.Text.Trim();
            BbColumnNumbering.Plan plan = BbColumnNumbering.Build(doc, prefix, want, task, 1, vFirst.IsChecked != true, sk.Bars, sk.Starters);
            return Confirm(uidoc, plan, want);
        }

        /// <summary>Урьдчилсан жагсаалт → батлавал Mark бичнэ (гар даалгаврын цонх ч үүнийг дуудна).</summary>
        public static Result Confirm(UIDocument uidoc, BbColumnNumbering.Plan plan, BbColumnNumbering.Source want)
        {
            Document doc = uidoc.Document;
            if (plan.Stacks.Count == 0) { TaskDialog.Show(Title, "Бетон багана олдсонгүй."); return Result.Cancelled; }

            int change = plan.Groups.Sum(g => g.Stacks.Sum(s => plan.Members[s.Key].Count(f => BbGeom.Mark(f) != g.Mark)));
            var d2 = new BbDialog(Title, plan.Stacks.Count + " босоо мөр (" + plan.Storeys + " элемент) → " + plan.Groups.Count + " марк; Mark өөрчлөгдөх элемент " + change + "." +
                                  (plan.NoBars > 0 && want != BbColumnNumbering.Source.Section ? "  ⚠ " + plan.NoBars + " давхарт арматурын мэдээлэл алга — тэнд огтлолоор л ялгана." : ""), 900);
            d2.OkButton.Content = "Дугаарлах";
            d2.List(BbColumnNumbering.Report(plan).Split(new[] { "\r\n", "\n" }, StringSplitOptions.None), 420);
            d2.Note("Бусдын эзэмшсэн элементийг алгасна.  Буцаах бол Ctrl+Z.");
            if (!d2.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;

            int done, skipped; List<string> notes;
            using (var t = new Transaction(doc, "MGL ББ: багана дугаарлах"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                done = BbColumnNumbering.Apply(doc, plan, out skipped, out notes);
                t.Commit();
            }
            if (skipped == 0) return Result.Succeeded;   // асуудалгүй — дүнгийн цонхгүй
            new TaskDialog(Title)
            {
                MainInstruction = done + " элементийн Mark шинэчлэгдсэн, " + skipped + " алгассан.",
                MainContent = string.Join(Environment.NewLine, notes.Take(18)) + (notes.Count > 18 ? Environment.NewLine + "…" : ""),
            }.Show();
            return Result.Succeeded;
        }
    }
}
