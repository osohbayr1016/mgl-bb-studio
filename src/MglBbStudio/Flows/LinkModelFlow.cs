using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using ComboBox = System.Windows.Controls.ComboBox;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using Visibility = System.Windows.Visibility;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>
    /// «Link-ээс загвар» товч: Revit link (байгаа эсвэл «Link нэмэх…»-ээр шинээр) доторх багана, дам нуруу, хана, хавтан, суурийг
    /// хэрэглэгчийн файлын төрөл, түвшингээр үүсгэнэ.  Link-ийн төрөл бүр нэг мөр: таарсан төрөл (✓), шинэ хэмжээ (＋), link-ийн төрөл (⇩), алгасах.
    /// Мөрийн сонголтыг санана (%APPDATA%\MGL\BbStudio\linkmodel-map.txt) — дараагийн удаа ижил нэртэй төрөлд өмнөх сонголт.
    /// </summary>
    internal static class LinkModelFlow
    {
        const string Title = "MGL ББ — Link-ээс загвар";
        static string DzPath { get { return Path.Combine(Paths.Root, "linkmodel-dz.txt"); } }
        static string MapPath { get { return Path.Combine(Paths.Root, "linkmodel-map.txt"); } }

        static readonly BbLinkKind[] AllKinds = { BbLinkKind.Column, BbLinkKind.Beam, BbLinkKind.Wall, BbLinkKind.Floor, BbLinkKind.Footing, BbLinkKind.FoundationSlab };

        sealed class LinkElemFilter : ISelectionFilter
        {
            readonly Document _doc; readonly ElementId _link;
            public LinkElemFilter(Document doc, ElementId link) { _doc = doc; _link = link; }
            public bool AllowElement(Element e) { return e is RevitLinkInstance && e.Id == _link; }
            public bool AllowReference(Reference r, XYZ p) { return r.ElementId == _link; }
        }

        static Dictionary<string, string> LoadMap()
        {
            var m = new Dictionary<string, string>();
            try
            {
                if (File.Exists(MapPath))
                    foreach (string line in File.ReadAllLines(MapPath))
                    {
                        int i = line.IndexOf('\t');
                        if (i > 0) m[line.Substring(0, i)] = line.Substring(i + 1);
                    }
            }
            catch { }
            return m;
        }

        static string MapKey(BbLinkTypeRow r) { return (int)r.Kind + "|" + r.Size.Family + "|" + r.Size.Name; }

        sealed class RowUi { public BbLinkTypeRow Row; public ComboBox Cb; public List<BbLinkChoice> Choices; public FrameworkElement Panel; }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<RevitLinkInstance> links = BbLinkModel.Links(doc);
            var map = LoadMap();
            var hostTypes = AllKinds.ToDictionary(k => k, k => BbLinkModel.HostTypes(doc, k));
            var cache = new Dictionary<long, List<BbLinkTypeRow>>();

            var dlg = new BbDialog(Title, "Revit link доторх багана, дам нуруу, хана (хаалга, цонхны нүхтэй), хавтан, суурийг ТАНЫ файлын төрөл, түвшингээр яг тэр байранд үүсгэнэ.  " +
                                          "Link-ийн төрөл бүрд аль төрлөөр үүсгэхийг доор сонгоно — өөрөө тааруулсан байгаа.", 860);
            dlg.OkButton.Content = "Үүсгэх";
            dlg.ResultButton("Загвараас сонгох", 2).ToolTip = "Цонх хаагдаад link доторх элементүүдээ сонгоод «Finish» дарна — зөвхөн тэдгээрийг (доорх төрлийн сонголтоор) үүсгэнэ.";

            var linkRow = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var linkLabel = new TextBlock { Text = "Revit link", Width = 190, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(linkLabel, Dock.Left);
            var addBtn = new Button { Content = "Link нэмэх…", MinWidth = 110, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Revit (.rvt) файлыг origin-to-origin холбоно (Insert → Link Revit-тэй адил)." };
            DockPanel.SetDock(addBtn, Dock.Right);
            var linkCb = new ComboBox();
            foreach (RevitLinkInstance l in links) linkCb.Items.Add(l.Name);
            linkRow.Children.Add(linkLabel);
            linkRow.Children.Add(addBtn);
            linkRow.Children.Add(linkCb);
            dlg.Add(linkRow);

            var kindRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
            var lvlCheck = new CheckBox { Content = "Түвшин", IsChecked = true, Margin = new Thickness(0, 0, 14, 0),
                ToolTip = "Link-ийн түвшин таны түвшнээс 100 мм-ээс илүү зөрвөл link-ийн нэрээр шинэ түвшин + бүтээцийн план.  Ойр бол таных хэрэглэгдэнэ." };
            var gridCheck = new CheckBox { Content = "Тэнхлэг", IsChecked = true, Margin = new Thickness(0, 0, 14, 0),
                ToolTip = "Link-ийн тэнхлэг таны тэнхлэгтэй нэг шугам дээр байвал алгасна, үгүй бол link-ийн нэрээр шинэ тэнхлэг (бүх түвшинг хамарна)." };
            kindRow.Children.Add(lvlCheck);
            kindRow.Children.Add(gridCheck);
            var kindChecks = new Dictionary<BbLinkKind, CheckBox>();
            foreach (BbLinkKind k in AllKinds)
            {
                var cb = new CheckBox { Content = BbLinkModelPlan.KindName(k), IsChecked = true, Margin = new Thickness(0, 0, 14, 0) };
                kindChecks[k] = cb;
                kindRow.Children.Add(cb);
            }
            dlg.Add(kindRow);

            dlg.Section("Link-ийн төрөл  →  таны файлын төрөл");
            var rowsPanel = new StackPanel();
            dlg.Add(new ScrollViewer { Content = rowsPanel, Height = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 4) });
            var summary = dlg.Note("");
            dlg.Note("✓ = таны файлд ижил нэр / хэмжээтэй төрөл;  ＋ = таны төрлийг хуулж хэмжээг нь өөрчилнө;  ⇩ = link-ийн төрлийг таны файлд хуулна;  — = үүсгэхгүй.  " +
                     "Бүтээцийн бус (Structural биш, бетон биш) хана, хавтан, архитектурын багана анхдагчаар «Алгасах».");

            var uis = new List<RowUi>();
            Action updateSummary = () =>
            {
                int n = 0, t = 0;
                foreach (RowUi u in uis)
                {
                    bool on = kindChecks[u.Row.Kind].IsChecked == true;
                    u.Panel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                    if (!on) continue;
                    t++;
                    if (u.Cb.SelectedItem is BbLinkChoice ch && ch.Mode != BbChoiceMode.Skip) n += u.Row.Elems.Count;
                }
                summary.Text = uis.Count == 0 ? (links.Count == 0 ? "Link алга — «Link нэмэх…»-ээр Revit файлаа холбоно уу." : "Энэ link-д багана, дам нуруу, хана, хавтан, суурь алга.")
                                              : t + " төрөл, үүсгэх " + n + " элемент.";
            };
            Action fill = () =>
            {
                rowsPanel.Children.Clear();
                uis.Clear();
                if (linkCb.SelectedIndex < 0 || linkCb.SelectedIndex >= links.Count) { updateSummary(); return; }
                RevitLinkInstance li = links[linkCb.SelectedIndex];
                if (!cache.TryGetValue(li.Id.Value, out List<BbLinkTypeRow> rows)) cache[li.Id.Value] = rows = BbLinkModel.ReadRows(li);
                foreach (BbLinkTypeRow r in rows)
                {
                    List<BbLinkChoice> ch = BbLinkModel.Choices(doc, r, hostTypes[r.Kind], out int def);
                    if (map.TryGetValue(MapKey(r), out string remembered))
                    {
                        int j = ch.FindIndex(x => x.Label == remembered || x.Label.TrimStart('✓', ' ') == remembered.TrimStart('✓', ' '));
                        if (j >= 0) def = j;
                    }
                    var p = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                    var lab = new TextBlock { Text = r.Label, Width = 400, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, ToolTip = r.Label };
                    if (!r.Structural) lab.Foreground = System.Windows.Media.Brushes.DimGray;
                    DockPanel.SetDock(lab, Dock.Left);
                    var cb = new ComboBox { Margin = new Thickness(6, 0, 0, 0) };
                    foreach (BbLinkChoice x in ch) cb.Items.Add(x);
                    cb.SelectedIndex = Math.Max(0, Math.Min(ch.Count - 1, def));
                    cb.SelectionChanged += (s, e) => updateSummary();
                    p.Children.Add(lab);
                    p.Children.Add(cb);
                    rowsPanel.Children.Add(p);
                    uis.Add(new RowUi { Row = r, Cb = cb, Choices = ch, Panel = p });
                }
                updateSummary();
            };
            foreach (CheckBox kc in kindChecks.Values) { kc.Checked += (s, e) => updateSummary(); kc.Unchecked += (s, e) => updateSummary(); }
            linkCb.SelectionChanged += (s, e) => fill();
            addBtn.Click += (s, e) =>
            {
                var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "Revit project (*.rvt)|*.rvt", Title = "Холбох Revit файл" };
                if (ofd.ShowDialog() != true) return;
                RevitLinkInstance li = BbLinkModel.AddLink(doc, ofd.FileName, out string err);
                if (li == null || li.GetLinkDocument() == null) { TaskDialog.Show(Title, "Link нэмж чадсангүй: " + (err ?? "файл ачаалагдсангүй")); return; }
                links.Add(li);
                linkCb.Items.Add(li.Name);
                linkCb.SelectedIndex = links.Count - 1;
            };

            double lastDz = 0;
            try { if (File.Exists(DzPath)) double.TryParse(File.ReadAllText(DzPath).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out lastDz); } catch { }
            dlg.Group("Нэмэлт тохиргоо", false);
            var dzRow = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var dzLabel = new TextBlock { Text = "Өндрийн шилжилт link-ээс (мм)", Width = 190, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dzLabel, Dock.Left);
            var dzBox = new TextBox { Text = lastDz.ToString("0", CultureInfo.InvariantCulture), Width = 70, HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "Бүх элементийг link-ээс энэ хэмжээгээр дээш (+) / доош (−) зөөнө.  Жишээ нь БА-ын түвшин ББ-ийн хавтангийн дээд талаас 50 мм доор бол 50." };
            dzRow.Children.Add(dzLabel);
            dzRow.Children.Add(dzBox);
            dlg.Add(dzRow);
            CheckBox plans = dlg.Check("Шинэ түвшин бүрд бүтээцийн план үүсгэх", true, "Таны файлын бусад бүтээцийн планы төрлөөр (view template нь тэр төрлийнх).");
            CheckBox occ = dlg.Check("Таны файлд яг тэр байранд ижил ангиллын элемент байвал алгасах", true, "Гараар хийсэн багана, ханыг давхардуулахгүй (хүрээ нь 30 мм-ийн дотор таарвал).");
            CheckBox refresh = dlg.Check("Энэ хэрэгслээр өмнө үүсгэснийг устгаад дахин үүсгэх", false,
                "Анхдагчаар өмнө үүсгэсэн элемент хэвээр үлдэнэ (арматур, шошго нь хадгалагдана) — зөвхөн шинэ элементүүд нэмэгдэнэ.  Link өөрчлөгдсөн бол үүнийг сонгоно.");
            dlg.EndGroup();

            if (links.Count > 0) linkCb.SelectedIndex = 0; else updateSummary();
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            if (linkCb.SelectedIndex < 0 || linkCb.SelectedIndex >= links.Count) { TaskDialog.Show(Title, "Link сонгогдоогүй."); return Result.Cancelled; }

            if (!double.TryParse((dzBox.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double dz) || Math.Abs(dz) > 5000)
            {
                TaskDialog.Show(Title, "Өндрийн шилжилт буруу: «" + dzBox.Text + "».  Мм-ээр тоо оруулна уу (жишээ нь 0, 50, -30).");
                return Result.Cancelled;
            }
            try { File.WriteAllText(DzPath, dz.ToString(CultureInfo.InvariantCulture)); } catch { }
            try
            {
                foreach (RowUi u in uis) if (u.Cb.SelectedItem is BbLinkChoice ch) map[MapKey(u.Row)] = ch.Label;
                Directory.CreateDirectory(Paths.Root);
                File.WriteAllLines(MapPath, map.Select(kv => kv.Key + "\t" + kv.Value));
            }
            catch { }

            RevitLinkInstance link = links[linkCb.SelectedIndex];
            var plan = uis.Where(u => kindChecks[u.Row.Kind].IsChecked == true && u.Cb.SelectedItem is BbLinkChoice c && c.Mode != BbChoiceMode.Skip)
                          .Select(u => Tuple.Create(u.Row, (BbLinkChoice)u.Cb.SelectedItem)).ToList();
            if (dlg.ResultCode == 2)
            {
                IList<Reference> refs;
                try { refs = uidoc.Selection.PickObjects(ObjectType.LinkedElement, new LinkElemFilter(doc, link.Id), "«" + link.Name + "» доторх элементүүдээ сонгоод «Finish» дарна уу"); }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                var picked = new HashSet<ElementId>(refs.Select(r => r.LinkedElementId));
                plan = plan.Select(p => Tuple.Create(new BbLinkTypeRow { Kind = p.Item1.Kind, LinkTypeId = p.Item1.LinkTypeId, Size = p.Item1.Size, Label = p.Item1.Label, Structural = p.Item1.Structural, ArchColumn = p.Item1.ArchColumn,
                                                                         Elems = p.Item1.Elems.Where(e => picked.Contains(e.Id)).ToList() }, p.Item2))
                           .Where(p => p.Item1.Elems.Count > 0).ToList();
            }
            bool doLevels = lvlCheck.IsChecked == true, doGrids = gridCheck.IsChecked == true && dlg.ResultCode != 2;
            if (plan.Count == 0 && !doLevels && !doGrids) { TaskDialog.Show(Title, "Үүсгэх элемент сонгогдсонгүй (бүх мөр «Алгасах» эсвэл сонгосон элемент жагсаалтад алга)."); return Result.Cancelled; }

            BbLinkModel.Result res;
            using (var t = new Transaction(doc, "MGL ББ: link-ээс загвар"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                res = BbLinkModel.Build(doc, link, plan, new BbLinkModel.Options
                {
                    DzMm = dz, Refresh = refresh.IsChecked == true, SkipOccupied = occ.IsChecked == true,
                    Levels = doLevels, Grids = doGrids, LevelPlans = plans.IsChecked == true,
                });
                if (res.Total == 0 && res.Replaced == 0) t.RollBack(); else t.Commit();
            }
            if (res.Created.Count > 0) try { uidoc.Selection.SetElementIds(res.Created.Where(id => doc.GetElement(id) != null).ToList()); } catch { }
            var madeParts = new List<string>();
            if (res.LevelsMade > 0) madeParts.Add("түвшин " + res.LevelsMade);
            if (res.GridsMade > 0) madeParts.Add("тэнхлэг " + res.GridsMade);
            madeParts.AddRange(res.Made.Where(kv => kv.Value > 0).Select(kv => BbLinkModelPlan.KindName(kv.Key).ToLowerInvariant() + " " + kv.Value));
            string made = string.Join(", ", madeParts);
            var lines = new List<string>();
            if (res.PlansMade > 0) lines.Add("Шинэ түвшинд " + res.PlansMade + " бүтээцийн план.");
            if (res.LevelsSame > 0 || res.GridsSame > 0) lines.Add("Таны файлд аль хэдийн байсан: түвшин " + res.LevelsSame + ", тэнхлэг " + res.GridsSame + " — хөндөөгүй.");
            if (res.Openings > 0) lines.Add("Хананд " + res.Openings + " нүх (хаалга, цонх, нүх).");
            if (res.FloorOpenings > 0) lines.Add("Хавтангийн нүх, shaft: " + res.FloorOpenings + ".");
            if (res.Joins > 0) lines.Add("Link-ийнх шиг " + res.Joins + " Join (хавтан ↔ хана, багана …).");
            if (res.KeptOld > 0) lines.Add("Өмнө үүсгэсэн " + res.KeptOld + " элемент хэвээр үлдэв.");
            if (res.Replaced > 0) lines.Add("Өмнө үүсгэсэн " + res.Replaced + " элементийг сольсон.");
            if (res.Occupied > 0) lines.Add("Таны элемент байсан " + res.Occupied + " байрыг алгасав.");
            if (res.Failed > 0) lines.Add("Үүсгэж чадаагүй: " + res.Failed + ".");
            lines.AddRange(res.Notes.Take(40));
            if (res.Notes.Count > 40) lines.Add("… " + (res.Notes.Count - 40) + " мөр");
            new TaskDialog(Title)
            {
                MainInstruction = res.Total > 0 ? "Үүсгэв: " + made + "." : "Шинэ элемент үүсгэсэнгүй.",
                MainContent = (res.Created.Count > 0 ? "Үүсгэсэн элементүүд сонгогдсон байгаа.  Ctrl+Z-ээр бүгдийг буцаана.\n\n" : "") + string.Join("\n", lines),
            }.Show();
            return res.Total > 0 ? Result.Succeeded : Result.Cancelled;
        }
    }
}
