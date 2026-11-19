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
            if (syms.Count == 0)
            {
                TaskDialog.Show(Title, "«" + BbStairFromLink.FamilyName + "» гэр бүл төсөлд алга, автоматаар ачаалж чадсангүй (Revit 2027-ийн RFA).\n\nГэр бүлийг төсөлдөө ачаалаад дахин дарна уу.");
                return Result.Cancelled;
            }

            var cache = new Dictionary<int, List<BbLinkStair>>();
            Func<int, List<BbLinkStair>> stairsOf = i => { if (!cache.TryGetValue(i, out List<BbLinkStair> v)) cache[i] = v = BbStairFromLink.Read(links[i]); return v; };

            var dlg = new BbDialog(Title, "Архитектурын link-ийн шатыг дагаж бүтээцийн шатыг «" + BbStairFromLink.FamilyName + "» (Structural Framing) гэр бүлээр үүсгэнэ: " +
                "марш бүр нэг элемент, тавцан нь маршийн үргэлжлэл — бетоны түүвэрт ердийн дамнуруу шиг орно.", 620);
            dlg.OkButton.Content = "Үүсгэх";
            dlg.ResultButton("Загвараас сонгох", 2).ToolTip = "Цонх хаагдаад link доторх шат (марш, тавцан)-аа загвар дээр сонгоод «Finish» дарна.";
            ComboBox linkCb = dlg.Combo("Архитектурын link", links.Select(l => l.Name).ToList(), 0);
            ComboBox typeCb = dlg.Combo("Шатны төрөл", syms.Select(s => s.Name).ToList(), 0);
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
            CheckBox over = dlg.Check("Гараар хийсэн шат байгаа газарт ч үүсгэх", false,
                "Үндсэндээ тэр газарт өөр (гараар хийсэн) шатны framing байвал алгасна.  Чагталбал үүсгэнэ — гараар хийснийг устгахгүй, давхцаж болно.");
            dlg.Note("Дахин дарахад энэ хэрэгслээр өмнө үүсгэсэн тэр шатыг сольж шинэчилнэ.  Маршийн тэгш өнцөгтөд багтаагүй тавцангийн хэсэг «ББ Шатны тавцан» бүтээцийн хавтан болно.  " +
                     "Шулуун биш (эргэлттэй) марш алгасагдана — тайланд гарна.");
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;

            int li = linkCb.SelectedIndex;
            FamilySymbol sym = syms[Math.Max(0, typeCb.SelectedIndex)];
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

            BbStairFromLink.Result res;
            using (var t = new Transaction(doc, "MGL ББ: шат (БА link)"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                res = BbStairFromLink.Build(doc, sym, chosen, over.IsChecked == true);
                if (res.Flights == 0 && res.Floors == 0) { t.RollBack(); }
                else t.Commit();
            }
            if (res.Created.Count > 0) try { uidoc.Selection.SetElementIds(res.Created.Where(id => doc.GetElement(id) != null).ToList()); } catch { }
            new TaskDialog(Title)
            {
                MainInstruction = res.Flights > 0 ? res.StairsDone + " шат үүсгэв: " + res.Flights + " марш" + (res.Floors > 0 ? ", " + res.Floors + " тавцангийн хавтан" : "") + (res.Replaced > 0 ? " (өмнөх " + res.Replaced + " элементийг сольсон)" : "") + "."
                                                : "Шат үүсгэсэнгүй.",
                MainContent = (res.Created.Count > 0 ? "Үүсгэсэн элементүүд сонгогдсон байгаа.\n\n" : "") + string.Join("\n", res.Notes.Take(40)) + (res.Notes.Count > 40 ? "\n… " + (res.Notes.Count - 40) + " мөр" : ""),
            }.Show();
            return res.Flights > 0 ? Result.Succeeded : Result.Cancelled;
        }
    }
}
