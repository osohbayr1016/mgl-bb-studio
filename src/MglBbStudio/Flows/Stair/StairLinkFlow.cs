using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using ComboBox = System.Windows.Controls.ComboBox;
using CheckBox = System.Windows.Controls.CheckBox;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>
    /// «Шат (БА link)» товч: архитектурын холбоосын шатыг дагаж бүтээцийн шатыг Structural Framing-аар үүсгэнэ.
    /// Хэрэглэгч 2026-11-19: «хэрэглэхэд хялбар байх шаардлагатай» — нэг цонх: link (өөрөө олно), шатнууд (бүгд сонгогдсон), «Үүсгэх»;
    /// эсвэл «Загвараас сонгох»-оор link доторх шатаа заана.
    /// </summary>
    internal static class StairLinkFlow
    {
        const string Title = "MGL ББ — Шат (БА link)";
        static string DzPath { get { return System.IO.Path.Combine(Paths.Root, "stair-zoffset.txt"); } }
        static string ShapePath { get { return System.IO.Path.Combine(Paths.Root, "stair-shape.txt"); } }

        sealed class LinkStairFilter : ISelectionFilter
        {
            readonly Document _doc;
            public LinkStairFilter(Document doc) { _doc = doc; }
            public bool AllowElement(Element e) { return e is RevitLinkInstance; }
            public bool AllowReference(Reference r, XYZ p)
            {
                if (!(_doc.GetElement(r.ElementId) is RevitLinkInstance li)) return false;
                Element le = li.GetLinkDocument()?.GetElement(r.LinkedElementId);
                return le is Stairs || le is StairsRun || le is StairsLanding;
            }
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<RevitLinkInstance> links = BbStairFromLink.StairLinks(doc);
            if (links.Count == 0)
            {
                TaskDialog.Show(Title, "Шат агуулсан ачаалагдсан Revit link олдсонгүй.\n\nАрхитектурын (БА) файлаа Insert → Link Revit-ээр холбоод (Loaded байх) дахин дарна уу.");
                return Result.Cancelled;
            }
            List<FamilySymbol> syms = BbStairFromLink.StairSymbols(doc, true);
            int lastShape = 0;
            try { if (System.IO.File.Exists(ShapePath)) int.TryParse(System.IO.File.ReadAllText(ShapePath).Trim(), out lastShape); } catch { }

            var cache = new Dictionary<int, List<BbLinkStair>>();
            Func<int, List<BbLinkStair>> stairsOf = i => { if (!cache.TryGetValue(i, out List<BbLinkStair> v)) cache[i] = v = BbStairFromLink.Read(links[i]); return v; };

            var dlg = new BbDialog(Title, "Архитектурын link-ийн шатыг дагаж бүтээцийн шатыг үүсгэнэ (Revit-ийн Stairs биш — бетоны түүвэр зөв гарна).", 640);
            dlg.OkButton.Content = "Үүсгэх";
            dlg.ResultButton("Загвараас сонгох", 2).ToolTip = "Цонх хаагдаад link доторх шат (марш, тавцан)-аа загвар дээр сонгоод «Finish» дарна.";
            ComboBox linkCb = dlg.Combo("Архитектурын link", links.Select(l => l.Name).ToList(), 0);
            ComboBox shapeCb = dlg.Combo("Шатны хэлбэр", new List<string>
            {
                "Марш: «" + BbStairFromLink.FamilyName + "» (Framing),  тавцан: Floor",
                "Марш ба тавцан хоёулаа Floor (гишгүүр тус бүр)",
                "Марш 1, тавцан 1 — программ үүсгэсэн гэр бүл (Framing, БА-ын хэлбэрээр яг)",
            }, syms.Count == 0 && lastShape == 0 ? 2 : Math.Max(0, Math.Min(2, lastShape)));
            ComboBox typeCb = dlg.Combo("Маршийн төрөл (Framing)", syms.Count > 0 ? syms.Select(s => s.Name).ToList() : new List<string> { "(гэр бүл төсөлд алга)" }, 0);
            dlg.Note("Framing: марш бүр нэг элемент (дамнурууны түүвэрт), тэгш өнцөгт тавцан маршийн үргэлжлэл, бусад тавцан БА-ын хэлбэрээр Floor.  " +
                     "Floor: налуу хавтан + гишгүүр бүр нэг хавтан + тавцан, бүгд хавтангийн түүвэрт; давхцлыг Join-оор хасна.  " +
                     "Гэр бүл: марш бүр нэг, тавцан бүр нэг Structural Framing элемент («ББ Шат марш …», «ББ Шат тавцан …» гэр бүлийг программ өөрөө үүсгэнэ; ижил нь дахин ашиглагдана).");
            dlg.Section("Шатнууд (өндрөөр; олон давхрын шат давхар бүрээр)");
            var lb = new ListBox { Height = 260, SelectionMode = SelectionMode.Extended, Margin = new Thickness(0, 2, 0, 4) };
            var count = dlg.Note("");
            Action fill = () =>
            {
                lb.Items.Clear();
                foreach (BbLinkStair s in stairsOf(linkCb.SelectedIndex)) lb.Items.Add(new ListBoxItem { Content = s.Label, Tag = s });
                lb.SelectAll();
            };
            lb.SelectionChanged += (s, e) => count.Text = "Сонгосон " + lb.SelectedItems.Count + " / " + lb.Items.Count + " шат  (Ctrl / Shift-ээр сонголтоо өөрчилнө)";
            linkCb.SelectionChanged += (s, e) => fill();
            fill();
            dlg.Add(lb);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var all = new Button { Content = "Бүгдийг", MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
            var none = new Button { Content = "Аль нь ч биш", MinWidth = 80 };
            all.Click += (s, e) => lb.SelectAll();
            none.Click += (s, e) => lb.UnselectAll();
            row.Children.Add(all);
            row.Children.Add(none);
            dlg.Add(row);
            double lastDz = 0;
            try { if (System.IO.File.Exists(DzPath)) double.TryParse(System.IO.File.ReadAllText(DzPath).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lastDz); } catch { }
            var dzRow = new DockPanel { Margin = new Thickness(0, 6, 0, 3) };
            var dzLabel = new TextBlock { Text = "Өндрийн шилжилт БА-аас (мм)", Width = 190, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dzLabel, Dock.Left);
            var dzHint = new TextBlock { Text = "  0 = БА-ын түвшинд яг;  50 = 50 мм дээш;  -50 = доош", Foreground = System.Windows.Media.Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dzHint, Dock.Right);
            var dzBox = new System.Windows.Controls.TextBox { Text = lastDz.ToString("0", System.Globalization.CultureInfo.InvariantCulture), Width = 70, HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "Бүх марш, тавцанг архитектурын шатнаас энэ хэмжээгээр дээш (+) эсвэл доош (−) зөөнө.  Сүүлд оруулсан утгаа санана." };
            dzRow.Children.Add(dzLabel);
            dzRow.Children.Add(dzHint);
            dzRow.Children.Add(dzBox);
            dlg.Add(dzRow);
            dlg.Note("Гараар хийсэн шат тэр байранд байвал яах вэ гэдгийг дараа нь асууна.  Дахин дарахад энэ хэрэгслээр өмнө үүсгэсэн тэр шатыг сольж шинэчилнэ." +
                     "Шулуун биш (эргэлттэй) марш алгасагдана — тайланд гарна.");
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;

            if (!double.TryParse((dzBox.Text ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double dz) || Math.Abs(dz) > 2000)
            {
                TaskDialog.Show(Title, "Өндрийн шилжилт буруу: «" + dzBox.Text + "».  Мм-ээр тоо оруулна уу (жишээ нь 0, 50, -30).");
                return Result.Cancelled;
            }
            try { System.IO.File.WriteAllText(DzPath, dz.ToString(System.Globalization.CultureInfo.InvariantCulture)); } catch { }
            var shape = shapeCb.SelectedIndex == 1 ? BbStairFromLink.StairShape.AllFloors : shapeCb.SelectedIndex == 2 ? BbStairFromLink.StairShape.Families : BbStairFromLink.StairShape.FramingFlights;
            try { System.IO.File.WriteAllText(ShapePath, shapeCb.SelectedIndex.ToString()); } catch { }
            if (shape == BbStairFromLink.StairShape.FramingFlights && syms.Count == 0)
            {
                TaskDialog.Show(Title, "«" + BbStairFromLink.FamilyName + "» гэр бүл төсөлд алга, автоматаар ачаалж чадсангүй (Revit 2027-ийн RFA).\n\nГэр бүлийг төсөлдөө ачаалах эсвэл «Марш ба тавцан хоёулаа Floor»-ыг сонгоно уу.");
                return Result.Cancelled;
            }
            int li = linkCb.SelectedIndex;
            FamilySymbol sym = syms.Count > 0 ? syms[Math.Max(0, typeCb.SelectedIndex)] : null;
            List<BbLinkStair> chosen;
            if (dlg.ResultCode == 2)
            {
                IList<Reference> refs;
                try { refs = uidoc.Selection.PickObjects(ObjectType.LinkedElement, new LinkStairFilter(doc), "Link доторх шатаа (марш эсвэл тавцан) сонгоод «Finish» дарна уу"); }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                var byLink = new Dictionary<long, HashSet<ElementId>>();
                foreach (Reference r in refs)
                {
                    var inst = doc.GetElement(r.ElementId) as RevitLinkInstance;
                    Element le = inst?.GetLinkDocument()?.GetElement(r.LinkedElementId);
                    Stairs st = le as Stairs ?? (le as StairsRun)?.GetStairs() ?? (le as StairsLanding)?.GetStairs();
                    if (st == null) continue;
                    if (!byLink.TryGetValue(inst.Id.Value, out HashSet<ElementId> set)) byLink[inst.Id.Value] = set = new HashSet<ElementId>();
                    set.Add(st.Id);
                }
                chosen = new List<BbLinkStair>();
                foreach (var kv in byLink)
                {
                    RevitLinkInstance inst = links.FirstOrDefault(l => l.Id.Value == kv.Key) ?? doc.GetElement(new ElementId(kv.Key)) as RevitLinkInstance;
                    if (inst != null) chosen.AddRange(BbStairFromLink.Read(inst, kv.Value));
                }
            }
            else chosen = lb.SelectedItems.Cast<ListBoxItem>().Select(x => (BbLinkStair)x.Tag).ToList();
            if (chosen.Count == 0) { TaskDialog.Show(Title, "Шат сонгогдсонгүй."); return Result.Cancelled; }

            // Гараар хийсэн шат байвал шууд асууна (хэрэглэгч 2026-11-19: бүгд алгасагдаад «Шат үүсгэсэнгүй» гэж гарсан нь ойлгомжгүй байв).
            var mode = BbStairFromLink.ManualMode.Skip;
            var withManual = chosen.Select(s => new { s, m = BbStairFromLink.ManualStairsIn(doc, s, dz) }).Where(x => x.m.Count > 0).ToList();
            if (withManual.Count > 0)
            {
                var td = new TaskDialog(Title)
                {
                    MainInstruction = "Сонгосон " + chosen.Count + " шатнаас " + withManual.Count + "-ийн байранд гараар хийсэн шат байна (" + withManual.Sum(x => x.m.Count) + " элемент).",
                    MainContent = "Яах вэ?  Аль ч тохиолдолд Ctrl+Z-ээр бүгдийг буцаана.",
                    CommonButtons = TaskDialogCommonButtons.Cancel,
                };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Гараар хийснийг устгаад шинээр үүсгэх", "Тэр байрны гараар хийсэн шатны framing (марш, in-place тавцан)-ыг устгаж БА-ын дагуу үүсгэнэ.  Бусдын эзэмшилд байгаа элементтэй шатыг алгасна.");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Зөвхөн гараар хийсэн шатгүй газарт үүсгэх", withManual.Count == chosen.Count ? "Энэ удаа бүх шатны байранд гараар хийсэн шат байгаа тул юу ч үүсэхгүй." : "Гараар хийснийг хөндөхгүй.");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Гараар хийснийг үлдээгээд давхцуулан үүсгэх", "Хоёулаа үлдэнэ — харьцуулж үзээд аль нэгийг нь өөрөө устгана.");
                TaskDialogResult tr = td.Show();
                if (tr == TaskDialogResult.CommandLink1) mode = BbStairFromLink.ManualMode.Replace;
                else if (tr == TaskDialogResult.CommandLink2) mode = BbStairFromLink.ManualMode.Skip;
                else if (tr == TaskDialogResult.CommandLink3) mode = BbStairFromLink.ManualMode.Overlap;
                else return Result.Cancelled;
            }

            BbStairFromLink.Result res;
            using (var t = new Transaction(doc, "MGL ББ: шат (БА link)"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                res = BbStairFromLink.Build(doc, sym, chosen, mode, dz, shape);
                if (res.Flights == 0 && res.Floors == 0 && res.Landings == 0) { t.RollBack(); }
                else t.Commit();
            }
            if (res.Created.Count > 0) try { uidoc.Selection.SetElementIds(res.Created.Where(id => doc.GetElement(id) != null).ToList()); } catch { }
            // Floor горимд марш (framing) 0 байдаг — үүссэн эсэхийг нийт элементээр шалгана.  Cancelled буцаавал Revit командын өөрчлөлтийг бүгдийг буцаадаг
            // (0.2.0.172-д Floor горимын шат ингэж устаж «Шат үүсгэсэнгүй» гэж гарсан, хэрэглэгч 2026-11-19).
            bool made = res.Flights > 0 || res.Floors > 0 || res.Landings > 0;
            string what = shape == BbStairFromLink.StairShape.AllFloors
                ? res.Floors + " хавтан (налуу марш, гишгүүр, тавцан)"
                : shape == BbStairFromLink.StairShape.Families
                ? res.Flights + " марш, " + res.Landings + " тавцан (үүсгэсэн гэр бүлээр)"
                : res.Flights + " марш" + (res.Floors > 0 ? ", " + res.Floors + " тавцангийн хавтан" : "");
            new TaskDialog(Title)
            {
                MainInstruction = made ? res.StairsDone + " шат үүсгэв: " + what + (res.Replaced > 0 ? " (өмнөх " + res.Replaced + " элементийг сольсон)" : "") + (res.ManualDeleted > 0 ? "; гараар хийсэн " + res.ManualDeleted + " элементийг устгав" : "") + "."
                                       : "Шат үүсгэсэнгүй.",
                MainContent = (made && res.Created.Count > 0 ? "Үүсгэсэн элементүүд сонгогдсон байгаа.\n\n" : "") + string.Join("\n", res.Notes.Take(40)) + (res.Notes.Count > 40 ? "\n… " + (res.Notes.Count - 40) + " мөр" : ""),
            }.Show();
            return made ? Result.Succeeded : Result.Cancelled;
        }
    }
}
