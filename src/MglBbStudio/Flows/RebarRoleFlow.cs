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
        static string LastPath { get { return Path.Combine(Paths.Root, "rebar-role-last.txt"); } }

        sealed class RebarOrGroup : ISelectionFilter
        {
            public bool AllowElement(Element e) { return e is Rebar || e is Group; }
            public bool AllowReference(Reference r, XYZ p) { return true; }
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            // Хэрэглэгч 2026-11-19: «эхлээд үүргээ сонгоод дараа нь арматураа сонгодог байя» — урьдчилан сонгосон арматур байвал түүнд, үгүй бол үүрэг сонгосны дараа сонгуулна.
            List<Rebar> pre = BbRebarRoleApply.Expand(doc, uidoc.Selection.GetElementIds());
            string last = "";
            try { if (File.Exists(LastPath)) last = File.ReadAllText(LastPath).Trim(); } catch { }

            var dlg = new BbDialog(Title, "Үүргээ сонгоод «Арматур сонгох» дарж тэр үүрэгтэй болгох арматураа сонгоно (бүлэг доторх арматурыг Tab-аар, эсвэл бүхэл бүлэг)." +
                (pre.Count > 0 ? "  Урьдчилан сонгосон " + pre.Count + " арматурт шууд заана." : ""), 520);
            dlg.OkButton.Content = pre.Count > 0 ? "Сонгосон " + pre.Count + " арматурт заах" : "Арматур сонгох";
            dlg.ResultButton("Энэ үүрэгтэйг харуулах", 2).ToolTip = "Идэвхтэй харагдацад сонгосон үүрэгтэй арматурыг сонгож харуулна.";
            dlg.Section("Үүрэг");
            var lb = new ListBox { Height = 200, SelectionMode = SelectionMode.Single, Margin = new Thickness(0, 2, 0, 4) };
            Action fill = () =>
            {
                string keep = lb.SelectedItem as string;
                lb.Items.Clear();
                foreach (string r in BbRebarRoles.All(RolesPath)) lb.Items.Add(r);
                lb.SelectedItem = keep != null && lb.Items.Contains(keep) ? keep : (lb.Items.Contains(last) ? last : lb.Items[0]);
            };
            fill();
            dlg.Add(lb);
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
            dlg.Note("Үүрэг нь «" + BbRebarRoles.DefaultParam + "» параметрт (Properties → Construction) бичигдэнэ — Properties-д гараар солих боломжгүй, зөвхөн энэ товчоор.  " +
                     "Төсөлд байхгүй бол автоматаар нэмнэ.  «" + BbRebarRoles.MirrorParam + "» параметр байвал түүнд ч бичнэ — нэгдсэн түүврүүд үүгээр шүүнэ.");
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            string role = lb.SelectedItem as string;
            if (string.IsNullOrEmpty(role)) return Result.Cancelled;
            try { File.WriteAllText(LastPath, role); } catch { }

            if (dlg.ResultCode == 2)
            {
                // Идэвхтэй харагдацын энэ үүрэгтэй арматур (бүлгийн гишүүн ч) сонгоно.
                var ids = new FilteredElementCollector(doc, uidoc.ActiveView.Id).OfClass(typeof(Rebar)).Cast<Rebar>().Where(r => BbRebarRoleApply.RoleOf(r) == role).Select(r => r.Id).ToList();
                uidoc.Selection.SetElementIds(ids);
                TaskDialog.Show(Title, "«" + uidoc.ActiveView.Name + "»-д «" + role + "» үүрэгтэй " + ids.Count + " арматурыг сонгов.");
                return Result.Succeeded;
            }

            List<Rebar> rebars = pre;
            if (rebars.Count == 0)
            {
                try
                {
                    IList<Reference> refs = uidoc.Selection.PickObjects(ObjectType.Element, new RebarOrGroup(), "«" + role + "» үүрэгтэй болгох арматураа (эсвэл бүлэг) сонгоод «Finish» дарна уу — бүлэг доторх арматурыг Tab-аар");
                    rebars = BbRebarRoleApply.Expand(doc, refs.Select(r => r.ElementId));
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            }
            if (rebars.Count == 0) { TaskDialog.Show(Title, "Арматур сонгогдсонгүй."); return Result.Cancelled; }
            string param = BbRebarRoles.DefaultParam;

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
            int inGroups = rebars.Count(r => r.GroupId != ElementId.InvalidElementId);
            new TaskDialog(Title) { MainInstruction = n + " арматурт «" + role + "» үүрэг заав" + (inGroups > 0 ? " (" + inGroups + " нь бүлэгт)" : "") + ".", MainContent = string.Join(Environment.NewLine, notes) }.Show();
            return Result.Succeeded;
        }
    }
}
