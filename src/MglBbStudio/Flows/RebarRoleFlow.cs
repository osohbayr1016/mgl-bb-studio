using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;
using TextBox = System.Windows.Controls.TextBox;
using Color = System.Windows.Media.Color;

namespace MglBb.Flows
{
    /// <summary>
    /// «Арматурын үүрэг» товч (хэрэглэгч 2026-11-19): эхлээд үүргээ сонгоод дараа нь арматураа (бүлгийн гишүүн ч) сонгож заана.  Цонх нь бусад хэрэгслийн
    /// (Хучилтын арматур, Алтан дүрэм) загвартай — цэнхэр толгой, цагаан картууд («илүү загвар функцтэй, бусад tool ижил»).  Нэмэлт: үүрэг бүрийн арматурын тоо
    /// (идэвхтэй харагдацад), «Хостоор автоматаар» (арматур бүрд хостын ангиллаар), үүрэгтэй / үүрэггүй арматурыг харуулах, үүрэг арилгах.
    /// </summary>
    internal static class RebarRoleFlow
    {
        const string Title = "MGL ББ — Арматурын үүрэг";
        public static string RolesPath { get { return Path.Combine(Paths.Root, "rebar-roles.txt"); } }
        static string LastPath { get { return Path.Combine(Paths.Root, "rebar-role-last.txt"); } }
        /// <summary>Хостын ангиллаар үүрэг тус бүрд санал болгосноор заах сонголт.</summary>
        public const string Auto = "Хостоор автоматаар";

        enum Act { Cancel, Assign, Show, ShowNone, Clear }

        sealed class RebarOrGroup : ISelectionFilter
        {
            public bool AllowElement(Element e) { return e is Rebar || e is Group; }
            public bool AllowReference(Reference r, XYZ p) { return true; }
        }

        static readonly Color[] Palette =
        {
            Color.FromRgb(0x8D, 0x6E, 0x63), Color.FromRgb(0x7E, 0x57, 0xC2), Color.FromRgb(0xE5, 0x39, 0x35), Color.FromRgb(0x1E, 0x88, 0xE5), Color.FromRgb(0x43, 0xA0, 0x47),
            Color.FromRgb(0xF4, 0x51, 0x1E), Color.FromRgb(0x00, 0x89, 0x7B), Color.FromRgb(0x6D, 0x4C, 0x41), Color.FromRgb(0x54, 0x6E, 0x7A),
        };

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<Rebar> pre = BbRebarRoleApply.Expand(doc, uidoc.Selection.GetElementIds());
            string last = "";
            try { if (File.Exists(LastPath)) last = File.ReadAllText(LastPath).Trim(); } catch { }
            View av = uidoc.ActiveView;
            List<Rebar> inView;
            try { inView = new FilteredElementCollector(doc, av.Id).OfClass(typeof(Rebar)).Cast<Rebar>().ToList(); } catch { inView = new List<Rebar>(); }
            var counts = inView.GroupBy(BbRebarRoleApply.RoleOf).ToDictionary(g => g.Key ?? "", g => g.Count());

            Act act = Act.Cancel;
            string role = null;
            var w = new Window { Title = Title, Width = 560, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize, FontFamily = new FontFamily("Segoe UI"), FontSize = 13 };
            var body = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };

            // Үүргүүд: өнгөт тэмдэгтэй мөр + энэ харагдацад байгаа арматурын тоо.
            var list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxHeight = 280, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            Action fill = () =>
            {
                string keep = (list.SelectedItem as ListBoxItem)?.Tag as string;
                list.Items.Clear();
                var all = new List<string> { Auto };
                all.AddRange(BbRebarRoles.All(RolesPath));
                for (int i = 0; i < all.Count; i++)
                {
                    string r = all[i];
                    var dock = new DockPanel { Margin = new Thickness(2, 3, 2, 3) };
                    var dot = new Border
                    {
                        Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 10, 0),
                        Background = r == Auto ? BbTheme.Accent : new SolidColorBrush(Palette[(i - 1 + Palette.Length) % Palette.Length]),
                        Child = new TextBlock { Text = r == Auto ? "A" : r.Substring(0, 1), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    };
                    DockPanel.SetDock(dot, Dock.Left);
                    int n = r == Auto ? 0 : (counts.TryGetValue(r, out int c) ? c : 0);
                    var cnt = new TextBlock { Text = r == Auto ? "" : (n > 0 ? n + " олонлог" : "—"), Foreground = BbTheme.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                    DockPanel.SetDock(cnt, Dock.Right);
                    var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    txt.Children.Add(new TextBlock { Text = r, FontWeight = FontWeights.SemiBold, Foreground = BbTheme.Text });
                    if (r == Auto) txt.Children.Add(new TextBlock { Text = "арматур бүрд хостын ангиллаар (суурь, багана, дамнуруу, хана, хучилт)", FontSize = 11, Foreground = BbTheme.Muted });
                    else if (!BbRebarRoles.Base.Contains(r)) txt.Children.Add(new TextBlock { Text = "нэмсэн үүрэг", FontSize = 11, Foreground = BbTheme.Muted });
                    dock.Children.Add(dot);
                    dock.Children.Add(cnt);
                    dock.Children.Add(txt);
                    list.Items.Add(new ListBoxItem { Content = dock, Tag = r, Padding = new Thickness(4, 2, 4, 2) });
                }
                string want = keep ?? (all.Contains(last) ? last : all[1]);
                list.SelectedItem = list.Items.Cast<ListBoxItem>().FirstOrDefault(x => (string)x.Tag == want) ?? list.Items[1];
            };
            fill();
            int none = counts.TryGetValue("", out int nn) ? nn : 0;
            var roleCard = new StackPanel();
            roleCard.Children.Add(list);
            roleCard.Children.Add(new TextBlock { Text = "Тоо = «" + av.Name + "» харагдацад тухайн үүрэгтэй арматурын олонлог.  Үүрэггүй: " + none + ".", FontSize = 11, Foreground = BbTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            body.Children.Add(BbTheme.Card("1. Үүрэг сонгох", roleCard));

            // Шинэ үүрэг.
            var addRow = new DockPanel();
            var addB = new Button { Content = "Нэмэх", Margin = new Thickness(6, 0, 0, 0) };
            var delB = new Button { Content = "Хасах", Margin = new Thickness(6, 0, 0, 0), ToolTip = "Сонгосон нэмсэн үүргийг жагсаалтаас хасна (үндсэн үүргийг хасахгүй, арматурын утга хэвээр)." };
            DockPanel.SetDock(delB, Dock.Right);
            DockPanel.SetDock(addB, Dock.Right);
            var box = new TextBox { Padding = new Thickness(4, 3, 4, 3), ToolTip = "Шинэ үүргийн нэр (жишээ нь «Шат», «Лифтний хана»)" };
            addB.Click += (s, e) => { string r = box.Text.Trim(); if (BbRebarRoles.Add(RolesPath, r)) { last = r; list.SelectedItem = null; fill(); box.Text = ""; } };
            delB.Click += (s, e) => { if ((list.SelectedItem as ListBoxItem)?.Tag is string r && BbRebarRoles.Remove(RolesPath, r)) { list.SelectedItem = null; fill(); } };
            BbTheme.Button(addB, false);
            BbTheme.Button(delB, false);
            addRow.Children.Add(delB);
            addRow.Children.Add(addB);
            addRow.Children.Add(box);
            body.Children.Add(BbTheme.Card("Шинэ үүрэг", addRow));

            // Сонголт ба харах.
            string how = pre.Count > 0 ? "Урьдчилан сонгосон " + pre.Count + " арматурт шууд заана." : "«Арматур сонгох» дарсны дараа Revit дээр арматураа сонгоод «Finish» — бүлэг доторх арматурыг Tab-аар, бүхэл бүлгийг сонговол түүний бүх арматур.";
            var tools = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Action<string, string, Act> TB = (t, tip, a) =>
            {
                var b = new Button { Content = t, ToolTip = tip, Margin = new Thickness(0, 0, 6, 0) };
                BbTheme.Button(b, false);
                b.Click += (s, e) => { act = a; role = (list.SelectedItem as ListBoxItem)?.Tag as string; w.DialogResult = true; };
                tools.Children.Add(b);
            };
            TB("Энэ үүрэгтэйг харуулах", "Идэвхтэй харагдацад сонгосон үүрэгтэй арматурыг (бүлгийн гишүүн ч) сонгож харуулна.", Act.Show);
            TB("Үүрэггүйг харуулах", "Идэвхтэй харагдацад үүрэг заагаагүй арматурыг сонгож харуулна.", Act.ShowNone);
            TB("Үүрэг арилгах", "Сонгох арматурын үүргийг хоосолно.", Act.Clear);
            var armCard = new StackPanel();
            armCard.Children.Add(new TextBlock { Text = how, TextWrapping = TextWrapping.Wrap });
            armCard.Children.Add(tools);
            body.Children.Add(BbTheme.Card("2. Арматур", armCard));
            body.Children.Add(new TextBlock
            {
                Text = "Үүрэг «" + BbRebarRoles.DefaultParam + "» параметрт (Properties → Construction) бичигдэнэ — гараар солих боломжгүй, зөвхөн энэ товчоор; төсөлд байхгүй бол автоматаар нэмнэ.  " +
                       "«" + BbRebarRoles.MirrorParam + "» параметр байвал түүнд ч бичнэ (нэгдсэн түүврүүд үүгээр шүүнэ).",
                TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = BbTheme.Muted, Margin = new Thickness(2, 2, 2, 8),
            });

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            string okText = pre.Count > 0 ? "Сонгосон " + pre.Count + " арматурт заах" : "Арматур сонгох";
            var ok = new Button { Content = okText, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Болих", IsCancel = true };
            ok.Click += (s, e) => { act = Act.Assign; role = (list.SelectedItem as ListBoxItem)?.Tag as string; w.DialogResult = true; };
            list.MouseDoubleClick += (s, e) => { if (list.SelectedItem != null) { act = Act.Assign; role = (list.SelectedItem as ListBoxItem)?.Tag as string; w.DialogResult = true; } };
            btns.Children.Add(ok);
            btns.Children.Add(cancel);
            BbTheme.Buttons(btns, okText);
            body.Children.Add(btns);
            w.Content = BbTheme.Frame(w, "Арматурын үүрэг", "Эхлээд үүргээ сонгоод дараа нь арматураа — суурь, хана, багана, дамнуруу, хучилт", body);
            try { new System.Windows.Interop.WindowInteropHelper(w).Owner = uidoc.Application.MainWindowHandle; } catch { }
            w.ShowDialog();
            if (act == Act.Cancel) return Result.Cancelled;
            if (string.IsNullOrEmpty(role) && act != Act.ShowNone && act != Act.Clear) return Result.Cancelled;
            if (!string.IsNullOrEmpty(role)) { try { File.WriteAllText(LastPath, role); } catch { } }

            if (act == Act.Show || act == Act.ShowNone)
            {
                var ids = inView.Where(r => act == Act.ShowNone ? BbRebarRoleApply.RoleOf(r).Length == 0 : (role == Auto ? BbRebarRoleApply.RoleOf(r).Length > 0 : BbRebarRoleApply.RoleOf(r) == role)).Select(r => r.Id).ToList();
                uidoc.Selection.SetElementIds(ids);
                TaskDialog.Show(Title, "«" + av.Name + "»-д " + (act == Act.ShowNone ? "үүрэггүй" : role == Auto ? "үүрэгтэй" : "«" + role + "» үүрэгтэй") + " " + ids.Count + " арматурыг сонгов.");
                return Result.Succeeded;
            }

            List<Rebar> rebars = pre;
            if (rebars.Count == 0)
            {
                string what = act == Act.Clear ? "Үүргийг нь арилгах" : role == Auto ? "Хостоор үүрэг заах" : "«" + role + "» үүрэгтэй болгох";
                try
                {
                    IList<Reference> refs = uidoc.Selection.PickObjects(ObjectType.Element, new RebarOrGroup(), what + " арматураа (эсвэл бүлэг) сонгоод «Finish» дарна уу — бүлэг доторх арматурыг Tab-аар");
                    rebars = BbRebarRoleApply.Expand(doc, refs.Select(r => r.ElementId));
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            }
            if (rebars.Count == 0) { TaskDialog.Show(Title, "Арматур сонгогдсонгүй."); return Result.Cancelled; }

            var notes = new List<string>();
            var summary = new List<string>();
            int done = 0;
            using (var t = new Transaction(doc, "MGL ББ: арматурын үүрэг" + (act == Act.Clear ? " арилгах" : " «" + role + "»")))
            {
                t.Start();
                FlowCommon.Swallow(t);
                if (act == Act.Clear) done = BbRebarRoleApply.Apply(doc, rebars, "", BbRebarRoles.DefaultParam, notes);
                else if (role == Auto)
                {
                    foreach (var g in rebars.GroupBy(r => Suggest(doc, r)))
                    {
                        if (g.Key.Length == 0) { summary.Add(g.Count() + " арматурын хостоос үүрэг тодорхойлогдсонгүй — хөндсөнгүй."); continue; }
                        int k = BbRebarRoleApply.Apply(doc, g.ToList(), g.Key, BbRebarRoles.DefaultParam, notes);
                        done += k;
                        summary.Add("«" + g.Key + "»: " + k);
                    }
                }
                else done = BbRebarRoleApply.Apply(doc, rebars, role, BbRebarRoles.DefaultParam, notes);
                if (done == 0) { t.RollBack(); TaskDialog.Show(Title, "Үүрэг бичигдсэнгүй." + (notes.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, notes.Distinct()) : "")); return Result.Failed; }
                t.Commit();
            }
            int inGroups = rebars.Count(r => r.GroupId != ElementId.InvalidElementId);
            string head = act == Act.Clear ? done + " арматурын үүргийг арилгав" : role == Auto ? done + " арматурт хостоор үүрэг заав" : done + " арматурт «" + role + "» үүрэг заав";
            new TaskDialog(Title) { MainInstruction = head + (inGroups > 0 ? " (" + inGroups + " нь бүлэгт)" : "") + ".", MainContent = string.Join(Environment.NewLine, summary.Concat(notes.Distinct())) }.Show();
            return Result.Succeeded;
        }

        static string Suggest(Document doc, Rebar r)
        {
            Element h = doc.GetElement(r.GetHostId());
            string cat = h?.Category == null ? "" : ((BuiltInCategory)h.Category.Id.Value).ToString();
            return BbRebarRoles.Suggest(cat, r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString());
        }
    }
}
