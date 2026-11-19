using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>«Арматурын үүрэг» товч: арматур (бүлгийн гишүүн ч) сонгоод үүргийг (суурь, хана, багана, дамнуруу, хучилт эсвэл нэмсэн) заана.</summary>
    internal static class RebarRoleFlow
    {
        const string Title = "MGL ББ — Арматурын үүрэг";
        public static string RolesPath { get { return Path.Combine(Paths.Root, "rebar-roles.txt"); } }

        sealed class RebarOrGroup : ISelectionFilter
        {
            public bool AllowElement(Element e) { return e is Rebar || e is Group; }
            public bool AllowReference(Reference r, XYZ p) { return true; }
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<Rebar> rebars = BbRebarRoleApply.Expand(doc, uidoc.Selection.GetElementIds());
            if (rebars.Count == 0)
            {
                try
                {
                    // Бүлэг доторх арматурыг Tab-аар сонгож болно; бүлгийг сонговол түүний бүх арматур.
                    IList<Reference> refs = uidoc.Selection.PickObjects(ObjectType.Element, new RebarOrGroup(), "Арматур (эсвэл бүлэг) сонгоод «Finish» дарна уу — бүлэг доторх арматурыг Tab-аар");
                    rebars = BbRebarRoleApply.Expand(doc, refs.Select(r => r.ElementId));
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            }
            if (rebars.Count == 0) { TaskDialog.Show(Title, "Арматур сонгогдсонгүй."); return Result.Cancelled; }

            int inGroups = rebars.Count(r => r.GroupId != ElementId.InvalidElementId);
            // Санал болгох үүрэг: хостуудын ангиллын давамгай.
            string suggest = rebars.Select(r =>
            {
                Element h = doc.GetElement(r.GetHostId());
                string cat = h?.Category == null ? "" : ((BuiltInCategory)h.Category.Id.Value).ToString();
                return BbRebarRoles.Suggest(cat, r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString());
            }).Where(x => x.Length > 0).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";
            string current = string.Join(", ", rebars.Select(r => r.LookupParameter(BbRebarRoles.DefaultParam)?.AsString() ?? "").Where(x => x.Length > 0).Distinct().Take(4));

            var dlg = new BbDialog(Title, rebars.Count + " арматур сонгосон" + (inGroups > 0 ? " (" + inGroups + " нь бүлэгт)" : "") + "." +
                (current.Length > 0 ? "  Одоогийн үүрэг: " + current + "." : "  Одоогоор үүрэг заагаагүй."), 520);
            dlg.OkButton.Content = "Үүрэг заах";
            dlg.Section("Үүрэг");
            var roles = BbRebarRoles.All(RolesPath);
            var lb = new ListBox { Height = 200, SelectionMode = SelectionMode.Single, Margin = new Thickness(0, 2, 0, 4) };
            Action fill = () =>
            {
                string keep = lb.SelectedItem as string;
                lb.Items.Clear();
                foreach (string r in BbRebarRoles.All(RolesPath)) lb.Items.Add(r);
                lb.SelectedItem = keep != null && lb.Items.Contains(keep) ? keep : (lb.Items.Contains(suggest) ? suggest : lb.Items[0]);
            };
            fill();
            dlg.Add(lb);
            // Шинэ үүрэг нэмэх / нэмснийг хасах.
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
            var del = new Button { Content = "Хасах", MinWidth = 70, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Нэмсэн үүргийг жагсаалтаас хасна (үндсэн үүргийг хасахгүй)." };
            var add = new Button { Content = "Нэмэх", MinWidth = 70, Margin = new Thickness(6, 0, 0, 0) };
            DockPanel.SetDock(del, Dock.Right);
            DockPanel.SetDock(add, Dock.Right);
            var box = new TextBox { ToolTip = "Шинэ үүргийн нэр (жишээ нь «Шат», «Лифтний хана»)" };
            add.Click += (s, e) => { string r = box.Text.Trim(); if (BbRebarRoles.Add(RolesPath, r)) { fill(); lb.SelectedItem = r; box.Text = ""; } else if (lb.Items.Contains(r)) lb.SelectedItem = r; };
            del.Click += (s, e) => { if (lb.SelectedItem is string r && BbRebarRoles.Remove(RolesPath, r)) fill(); };
            row.Children.Add(del);
            row.Children.Add(add);
            row.Children.Add(box);
            dlg.Add(row);
            dlg.Note("Үүрэг нь «" + BbRebarRoles.DefaultParam + "» параметрт (Properties → Construction) бичигдэнэ; төсөлд байхгүй бол автоматаар нэмнэ.  " +
                     "«" + BbRebarRoles.MirrorParam + "» параметр байвал түүнд ч бичнэ — нэгдсэн түүврүүд үүгээр шүүнэ.");
            ComboBox pc = null;
            List<string> pars = BbRebarRoleApply.TextParams(rebars[0]);
            if (!pars.Contains(BbRebarRoles.DefaultParam)) pars.Insert(0, BbRebarRoles.DefaultParam);
            dlg.Group("Параметр");
            pc = dlg.Combo("Бичих параметр", pars, pars.IndexOf(BbRebarRoles.DefaultParam));
            dlg.EndGroup();
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            string role = lb.SelectedItem as string;
            if (string.IsNullOrEmpty(role)) return Result.Cancelled;
            string param = pc?.SelectedItem as string ?? BbRebarRoles.DefaultParam;

            var notes = new List<string>();
            int n;
            using (var t = new Transaction(doc, "MGL ББ: арматурын үүрэг «" + role + "»"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                n = BbRebarRoleApply.Apply(doc, rebars, role, param, notes);
                if (n == 0) { t.RollBack(); TaskDialog.Show(Title, "Үүрэг бичигдсэнгүй." + (notes.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, notes) : "")); return Result.Failed; }
                t.Commit();
            }
            new TaskDialog(Title) { MainInstruction = n + " арматурт «" + role + "» үүрэг заав.", MainContent = string.Join(Environment.NewLine, notes) }.Show();
            return Result.Succeeded;
        }
    }
}
