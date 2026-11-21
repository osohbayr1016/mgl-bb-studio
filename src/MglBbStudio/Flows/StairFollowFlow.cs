using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using ComboBox = System.Windows.Controls.ComboBox;
using CheckBox = System.Windows.Controls.CheckBox;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>
    /// «Шат (Stair-аас)» товч — хэрэглэгч 2026-11-21: «ББ зурагт Revit stair зохимжгүй … бетон түүвэр төвөгтэй, бусад элементтэй join хийж болдоггүй»,
    /// B замыг сонгосон: шатаа Revit-ийн Stair-аар зурна, энэ товч тэр Stair-ийг дагасан ББ элемент (framing / floor) үүсгэж, орчны бетонтой Join хийнэ.
    /// Дараа нь Stair-аа засахад дагагч өөрөө шинэчлэгдэнэ (<see cref="BbStairFollow"/>).
    /// </summary>
    internal static class StairFollowFlow
    {
        const string Title = "MGL ББ — Шат (Stair-аас)";

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<BbLinkStair> stairs = BbStairFollow.ReadHost(doc);
            if (stairs.Count == 0)
            {
                TaskDialog.Show(Title, "Энэ загварт Revit-ийн Stair алга.\n\nШатаа Architecture → Stair-аар ердийнхөөрөө зураад энэ товчийг дахин дарна уу — ББ элемент (бетоны түүвэрт ордог, Join болдог) түүнийг дагаж үүснэ.");
                return Result.Cancelled;
            }
            var followed = BbStairFollow.Followers(doc);
            BbStairFollow.Prefs prefs = BbStairFollow.Prefs.Load();
            List<FamilySymbol> syms = BbStairFromLink.StairSymbols(doc, true);

            // Revit-д сонгосон шат (Stairs / марш / тавцан) байвал зөвхөн тэр нь сонгогдсон гарна
            var picked = new HashSet<long>();
            foreach (ElementId id in uidoc.Selection.GetElementIds())
            {
                Element el = doc.GetElement(id);
                Stairs sx = el as Stairs;
                try { sx = sx ?? (el as StairsRun)?.GetStairs() ?? (el as StairsLanding)?.GetStairs(); } catch { }
                if (sx != null) picked.Add(sx.Id.Value);
            }

            var dlg = new BbDialog(Title, "Revit-ийн Stair-ийг дагасан ББ шат үүсгэнэ: бетоны түүвэрт дам нуруу / хавтан шиг орно, орчны бетонтой Join болно.  Шатаа цаашид Stair дээрээ засна.", 640);
            dlg.OkButton.Content = "Үүсгэх / шинэчлэх";
            ComboBox shapeCb = dlg.Combo("Шатны хэлбэр", new List<string>
            {
                "Марш: «" + BbStairFromLink.FamilyName + "» (Framing),  тавцан: Floor",
                "Марш ба тавцан хоёулаа Floor (гишгүүр тус бүр)",
                "Марш 1, тавцан 1 — программ үүсгэсэн гэр бүл (Framing, Stair-ийн хэлбэрээр яг)",
            }, syms.Count == 0 && prefs.Shape == 0 ? 2 : Math.Max(0, Math.Min(2, prefs.Shape)));
            ComboBox typeCb = dlg.Combo("Маршийн төрөл (эхний хэлбэрт)", syms.Count > 0 ? syms.Select(s => s.Name).ToList() : new List<string> { "(гэр бүл төсөлд алга)" }, 0);
            dlg.Section("Шатнууд (өндрөөр; олон давхрын шат давхар бүрээр)");
            var lb = new ListBox { Height = 220, SelectionMode = SelectionMode.Extended, Margin = new Thickness(0, 2, 0, 4) };
            foreach (BbLinkStair s in stairs)
            {
                bool has = followed.TryGetValue(s.Stairs.UniqueId, out var byCopy) && byCopy.ContainsKey(s.Copy);
                var it = new ListBoxItem { Content = s.Label + (has ? "   ✓ дагагчтай" : ""), Tag = s };
                lb.Items.Add(it);
                if (picked.Count == 0 || picked.Contains(s.Stairs.Id.Value)) it.IsSelected = true;
            }
            var count = dlg.Note("");
            Action upd = () => count.Text = "Сонгосон " + lb.SelectedItems.Count + " / " + lb.Items.Count + " шат  (Ctrl / Shift-ээр сонголтоо өөрчилнө)";
            lb.SelectionChanged += (s, e) => upd();
            upd();
            dlg.Add(lb);
            var dzRow = new DockPanel { Margin = new Thickness(0, 6, 0, 3) };
            var dzLabel = new TextBlock { Text = "Өндрийн шилжилт Stair-аас (мм)", Width = 210, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dzLabel, Dock.Left);
            var dzBox = new System.Windows.Controls.TextBox { Text = prefs.Dz.ToString("0", CultureInfo.InvariantCulture), Width = 70, HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "ББ шатыг Stair-аас энэ хэмжээгээр дээш (+) / доош (−) зөөнө.  0 = Stair-ийн түвшинд яг." };
            dzRow.Children.Add(dzLabel);
            dzRow.Children.Add(dzBox);
            dlg.Add(dzRow);
            CheckBox joinCk = dlg.Check("Шүргэсэн / давхцсан бетон хавтан, дам нуруу, багана, ханатай Join хийх", prefs.Join,
                "Орчны элемент шатыг огтолно: тэдний эзлэхүүн өөрчлөгдөхгүй, давхцсан бетон шатнаас хасагдана (хоёр удаа тоологдохгүй).");
            CheckBox autoCk = dlg.Check("Stair-аа засахад ББ шатыг автоматаар шинэчлэх", prefs.Auto,
                "Stair-ийн хэмжээ, байрлал өөрчлөгдөх бүрд дагагчийг дахин үүсгэнэ (өөрчлөгдөөгүй шатыг хөндөхгүй).  Унтраавал энэ товчийг дарж шинэчилнэ.");
            CheckBox hideCk = dlg.Check("Revit-ийн Stair-ийг хуудсан дээрх харагдацуудад нуух", prefs.Hide,
                "Ажлын зурагт зөвхөн ББ шат харагдана.  Хуудсанд байхгүй (ажлын) харагдацад Stair харагдсаар — тэндээс засна.");
            dlg.Note("Stair-ийг устгавал дагагч нь устна.  Дагагч шинэчлэгдэхэд түүн дээрх арматур, шошго дахин тавигдах шаардлагатай — тиймээс хэлбэр нь өөрчлөгдөөгүй шатыг хөндөхгүй.  " +
                     "Шулуун биш (эргэлттэй) марш алгасагдана.");
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;

            if (!double.TryParse((dzBox.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double dz) || Math.Abs(dz) > 2000)
            {
                TaskDialog.Show(Title, "Өндрийн шилжилт буруу: «" + dzBox.Text + "».  Мм-ээр тоо оруулна уу (жишээ нь 0, 50, -30).");
                return Result.Cancelled;
            }
            prefs.Shape = shapeCb.SelectedIndex; prefs.Dz = dz; prefs.Join = joinCk.IsChecked == true; prefs.Auto = autoCk.IsChecked == true; prefs.Hide = hideCk.IsChecked == true;
            prefs.Save();
            if (prefs.Shape == 0 && syms.Count == 0)
            {
                TaskDialog.Show(Title, "«" + BbStairFromLink.FamilyName + "» гэр бүл төсөлд алга, автоматаар ачаалж чадсангүй.\n\nГэр бүлийг төсөлдөө ачаалах эсвэл өөр хэлбэр сонгоно уу.");
                return Result.Cancelled;
            }
            var chosen = lb.SelectedItems.Cast<ListBoxItem>().Select(x => (BbLinkStair)x.Tag).ToList();
            if (chosen.Count == 0) { TaskDialog.Show(Title, "Шат сонгогдсонгүй."); return Result.Cancelled; }
            var st = new BbStairFollow.Settings { Shape = prefs.Shape, Dz = dz, Join = prefs.Join, TypeName = syms.Count > 0 ? syms[Math.Max(0, typeCb.SelectedIndex)].Name : null };

            // Олон давхрын шатны нэг хуулбарыг л сонгосон байж болно — Prepare шатаар (бүх хуулбар) ажилладаг тул сонгоогүй хуулбарыг хасна.
            var want = new HashSet<string>(chosen.Select(c => c.Stairs.UniqueId + "|" + c.Copy));
            BbStairFollow.Plan plan = BbStairFollow.Prepare(doc, chosen.Select(c => c.Stairs.Id).Distinct().ToList(), st, false, true);
            plan.Build.RemoveAll(b => !want.Contains(b.Item1.Stairs.UniqueId + "|" + b.Item1.Copy));
            if (!plan.Any && !prefs.Hide)
            {
                TaskDialog.Show(Title, "Сонгосон " + chosen.Count + " шатны ББ элемент шинэчлэгдсэн байна — өөрчлөлт алга." + (plan.Notes.Count > 0 ? "\n\n" + string.Join("\n", plan.Notes.Take(20)) : ""));
                return Result.Cancelled;
            }
            if (plan.Drivers.Count == 0) plan.Drivers.AddRange(chosen.Select(c => c.Stairs.Id).Distinct());

            BbStairFromLink.Result res;
            using (var t = new Transaction(doc, "MGL ББ: шат (Stair-аас)"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                res = BbStairFollow.Apply(doc, plan, prefs.Hide);
                t.Commit();
            }
            if (res.Created.Count > 0) try { uidoc.Selection.SetElementIds(res.Created.Where(id => doc.GetElement(id) != null).ToList()); } catch { }
            // Цэвэр дууссан бол цонх гаргахгүй (хэрэглэгч: чимээгүй) — зөвхөн анхааруулга байвал эсвэл юу ч үүсээгүй бол.
            bool built = plan.Build.Count == 0 || res.Created.Count > 0;
            if (res.Notes.Count > 0 || !built)
                new TaskDialog(Title)
                {
                    MainInstruction = res.Created.Count > 0
                        ? res.StairsDone + " шат: " + res.Created.Count + " элемент үүсгэв" + (res.NeighborJoins > 0 ? ", орчны бетонтой " + res.NeighborJoins + " Join" : "") + (res.Unchanged > 0 ? "; өөрчлөгдөөгүй " + res.Unchanged : "") + "."
                        : plan.Build.Count == 0 ? "Өөрчлөгдсөн шат алга." : "Шат үүсгэсэнгүй.",
                    MainContent = string.Join("\n", res.Notes.Take(40)) + (res.Notes.Count > 40 ? "\n… " + (res.Notes.Count - 40) + " мөр" : ""),
                }.Show();
            return Result.Succeeded;
        }
    }
}
