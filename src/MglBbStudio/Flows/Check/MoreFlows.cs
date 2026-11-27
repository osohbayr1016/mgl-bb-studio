using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>Урт ажлын явцын жижиг цонх (Revit-ийн API дуудлагын дотор): мөр, зураас, «Зогсоох».  Алхам бүрд цонхыг шинэчилнэ.</summary>
    internal sealed class CheckProgress : IDisposable
    {
        readonly Window _w;
        readonly TextBlock _text;
        readonly ProgressBar _bar;
        bool _stop;
        readonly System.Diagnostics.Stopwatch _sw = System.Diagnostics.Stopwatch.StartNew();

        public CheckProgress(string title, IntPtr owner)
        {
            _text = new TextBlock { Margin = new Thickness(0, 0, 0, 8), TextTrimming = TextTrimming.CharacterEllipsis };
            _bar = new ProgressBar { Height = 14, Minimum = 0, Maximum = 1 };
            var stop = new Button { Content = "Зогсоох", MinWidth = 90, Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            stop.Click += (s, e) => { _stop = true; stop.IsEnabled = false; stop.Content = "Зогсож байна…"; };
            var sp = new StackPanel { Margin = new Thickness(14) };
            sp.Children.Add(_text); sp.Children.Add(_bar); sp.Children.Add(stop);
            _w = new Window { Title = title, Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = sp, ShowInTaskbar = false, Topmost = true };
            try { if (owner != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(_w).Owner = owner; } catch { }
            _w.Closing += (s, e) => { _stop = true; };
            _w.Show();
            Pump();
        }

        static void Pump() { try { Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { })); } catch { } }

        /// <summary>false = хэрэглэгч зогсоосон.</summary>
        public bool Step(int index, int total, string text)
        {
            try
            {
                _bar.Maximum = Math.Max(1, total); _bar.Value = Math.Max(0, index - 1);
                double per = index > 1 ? _sw.Elapsed.TotalSeconds / (index - 1) : 0;
                string eta = per > 0 ? " · үлдсэн ≈ " + TimeSpan.FromSeconds(per * (total - index + 1)).ToString(per * (total - index + 1) >= 3600 ? @"h\:mm\:ss" : @"m\:ss") : "";
                _text.Text = index + " / " + total + eta + " — " + text;
            }
            catch { }
            Pump();
            return !_stop;
        }

        public void Dispose() { try { _w.Close(); } catch { } }
    }

    /// <summary>Хуудас сонгох цонхны нийтлэг хэсэг: «Төрлөөр сонгох» + хайлттай жагсаалт (хэрэглэгч 2026-11-25).</summary>
    internal sealed class SheetPicker
    {
        readonly List<ViewSheet> all;
        readonly ListBox list;
        public System.Windows.Controls.ComboBox Scope;

        public SheetPicker(BbDialog dlg, List<ViewSheet> all, List<ViewSheet> picked, double height = 230, int typeForTest = -1)
        {
            this.all = all;
            // Төрөл = Project Browser-ийн хуудасны бүлэглэл (ажлын зургийн бүлэглэлтэй ижил); бүлэглэлгүй загварт дугаарын цувралаар.
            List<BbSheetType> types = BbSheetType.GroupByFolder(BrowserFolders(all)) ??
                BbSheetType.Group(all.Select(x => new KeyValuePair<string, string>(x.SheetNumber ?? "", x.Name ?? "")).ToList());
            var typeItems = new List<string> { "(гараар сонгоно)", picked != null ? "Сонгосон / идэвхтэй " + picked.Count + " хуудас" : "(Revit-д хуудас сонгоогүй)", "Бүх " + all.Count + " хуудас" };
            typeItems.AddRange(types.Select(t => t.Label));
            Scope = dlg.Combo("Төрлөөр сонгох", typeItems, picked != null ? 1 : 0);
            list = dlg.Picker(all.Select(x => x.SheetNumber + " — " + x.Name), height, true);
            Action apply = () =>
            {
                int k = Scope.SelectedIndex;
                if (k <= 0) return;
                var want = new HashSet<int>();
                if (k == 1) { if (picked != null) foreach (ViewSheet ps in picked) { int ix = all.FindIndex(x => x.Id == ps.Id); if (ix >= 0) want.Add(ix); } }
                else if (k == 2) for (int q = 0; q < all.Count; q++) want.Add(q);
                else foreach (int q in types[k - 3].Indexes) want.Add(q);
                list.SelectedItems.Clear();
                foreach (int q in want) list.SelectedItems.Add(list.Items[q]);
                if (want.Count > 0) list.ScrollIntoView(list.Items[want.Min()]);
            };
            Scope.SelectionChanged += (s0, e0) => apply();
            apply();
            if (typeForTest >= 0 && typeForTest < typeItems.Count) Scope.SelectedIndex = typeForTest;
        }

        /// <summary>Хуудас бүрийн Project Browser дахь хавтасны зам («4 - БАГАНА», олон түвшинтэй бол « / »-аар).</summary>
        public static List<string> BrowserFolders(List<ViewSheet> sheets)
        {
            var res = new List<string>();
            BrowserOrganization org = null;
            try { if (sheets.Count > 0) org = BrowserOrganization.GetCurrentBrowserOrganizationForSheets(sheets[0].Document); } catch { }
            foreach (ViewSheet s in sheets)
            {
                string f = "";
                try { if (org != null) f = string.Join(" / ", org.GetFolderItems(s.Id).Select(x => (x.Name ?? "").Trim()).Where(x => x.Length > 0)); } catch { }
                res.Add(f);
            }
            return res;
        }

        public List<ViewSheet> Selected()
        {
            var res = new List<ViewSheet>();
            for (int q = 0; q < all.Count; q++) if (list.SelectedItems.Contains(list.Items[q])) res.Add(all[q]);
            return res;
        }
    }

    // ── Хэвлэх (PDF / DWG) ────────────────────────────────────────────────────────
    internal static class PrintFlow
    {
        internal static int TypeForTest = -1;
        internal static string FolderForTest;

        static string SafeName(string s) { return string.Concat((s ?? "").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim(); }

        public static string DefaultFolder(Document doc)
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string dir = Path.Combine(root, "MGL ББ", "Хэвлэлт", BbSnapScan.ModelKey(doc) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm"));
            try { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, ".w"), ""); File.Delete(Path.Combine(dir, ".w")); }
            catch { dir = Path.Combine(Paths.Root, "print", BbSnapScan.ModelKey(doc) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm")); Directory.CreateDirectory(dir); }
            return dir;
        }

        /// <summary>PDF: нэг файл (альбом) эсвэл хуудас бүр «дугаар нэр.pdf»; DWG: хуудас бүр.  Буцаах: үүссэн файлын тоо.</summary>
        public static int Export(Document doc, IList<ViewSheet> sheets, string folder, bool pdf, bool combine, bool dwg, List<string> notes, Func<int, int, string, bool> progress = null)
        {
            Directory.CreateDirectory(folder);
            int before = Directory.GetFiles(folder).Length;
            var ordered = sheets.OrderBy(s => string.Join("-", (s.SheetNumber ?? "").Split('-', '.').Select(p => int.TryParse(p, out int n) ? n.ToString("D5") : p)), StringComparer.Ordinal).ToList();
            if (pdf)
            {
                if (combine)
                {
                    progress?.Invoke(1, dwg ? 2 : 1, "PDF альбом — " + ordered.Count + " хуудас (Revit хуудас бүрийг зурна)");
                    try
                    {
                        var o = new PDFExportOptions { Combine = true, FileName = SafeName(BbSnapScan.ModelKey(doc) + " " + ordered.First().SheetNumber + "…" + ordered.Last().SheetNumber), HideCropBoundaries = true, HideScopeBoxes = true, HideReferencePlane = true, HideUnreferencedViewTags = true };
                        if (!doc.Export(folder, ordered.Select(s => s.Id).ToList(), o)) notes.Add("PDF альбом үүссэнгүй (Revit false буцаав).");
                    }
                    catch (Exception ex) { notes.Add("PDF — " + ex.Message.Split('\n')[0]); }
                }
                else
                {
                    int i = 0;
                    foreach (ViewSheet s in ordered)
                    {
                        if (progress != null && !progress(++i, ordered.Count, "PDF " + s.SheetNumber + " — " + s.Name)) { notes.Add("Зогсоосон — PDF " + (i - 1) + " / " + ordered.Count + "."); return Directory.GetFiles(folder).Length - before; }
                        try
                        {
                            var o = new PDFExportOptions { Combine = true, FileName = SafeName(s.SheetNumber + " " + s.Name), HideCropBoundaries = true, HideScopeBoxes = true, HideReferencePlane = true, HideUnreferencedViewTags = true };
                            if (!doc.Export(folder, new List<ElementId> { s.Id }, o)) notes.Add("PDF " + s.SheetNumber + " үүссэнгүй.");
                        }
                        catch (Exception ex) { notes.Add("PDF " + s.SheetNumber + " — " + ex.Message.Split('\n')[0]); }
                    }
                }
            }
            if (dwg)
            {
                string dir = Path.Combine(folder, "DWG");
                Directory.CreateDirectory(dir);
                int i = 0;
                foreach (ViewSheet s in ordered)
                {
                    if (progress != null && !progress(++i, ordered.Count, "DWG " + s.SheetNumber + " — " + s.Name)) { notes.Add("Зогсоосон — DWG " + (i - 1) + " / " + ordered.Count + "."); break; }
                    try
                    {
                        var o = new DWGExportOptions { MergedViews = true };
                        if (!doc.Export(dir, SafeName(s.SheetNumber + " " + s.Name), new List<ElementId> { s.Id }, o)) notes.Add("DWG " + s.SheetNumber + " үүссэнгүй.");
                    }
                    catch (Exception ex) { notes.Add("DWG " + s.SheetNumber + " — " + ex.Message.Split('\n')[0]); }
                }
                before -= 0;
                return Directory.GetFiles(folder).Length - before + Directory.GetFiles(dir, "*.dwg").Length;
            }
            return Directory.GetFiles(folder).Length - before;
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<ViewSheet> all = CheckCommon.AllSheets(doc);
            if (all.Count == 0) { TaskDialog.Show("MGL ББ — Хэвлэх", "Төсөлд хуудас алга."); return Result.Cancelled; }
            var dlg = new BbDialog("MGL ББ — Хэвлэх", "Сонгосон хуудсуудыг PDF (альбом эсвэл хуудас бүрээр), DWG болгоно. Файлын нэр = хуудасны дугаар + нэр, дугаарын дарааллаар. Загварт юу ч өөрчлөхгүй.", 640);
            var pick = new SheetPicker(dlg, all, CheckCommon.PickedSheets(uidoc), 230, TypeForTest);
            var cPdf = dlg.Check("PDF", true);
            var cOne = dlg.Check("Нэг PDF файл (альбом)", true, "Унтраавал хуудас бүр тусдаа PDF.");
            var cDwg = dlg.Check("DWG (хуудас бүр, харагдацууд нэгтгэсэн)", false);
            dlg.Note("Хавтас: Documents\\MGL ББ\\Хэвлэлт\\<загвар>_<огноо>. Хуудас бүрд хэдэн секунд орно.");
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            List<ViewSheet> sheets = pick.Selected();
            if (sheets.Count == 0) { TaskDialog.Show("MGL ББ — Хэвлэх", "Хуудас сонгоогүй байна."); return Result.Cancelled; }
            if (cPdf.IsChecked != true && cDwg.IsChecked != true) return Result.Cancelled;
            string folder = FolderForTest ?? DefaultFolder(doc);
            var notes = new List<string>();
            int n;
            using (var pr = new CheckProgress("MGL ББ — Хэвлэх", CheckCommon.Owner(uidoc)))
                n = Export(doc, sheets, folder, cPdf.IsChecked == true, cOne.IsChecked == true, cDwg.IsChecked == true, notes, pr.Step);
            var td = new TaskDialog("MGL ББ — Хэвлэх") { MainInstruction = n + " файл үүслээ — " + sheets.Count + " хуудас.", MainContent = folder + (notes.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, notes.Take(12)) : ""), CommonButtons = TaskDialogCommonButtons.Close };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Хавтас нээх");
            if (td.Show() == TaskDialogResult.CommandLink1) FlowCommon.Open(folder);
            return Result.Succeeded;
        }
    }

    // ── Зургийн жагсаалт ──────────────────────────────────────────────────────────
    internal static class SheetListFlow
    {
        public const string Name = "MGL Зургийн жагсаалт";

        /// <summary>Хуудасны жагсаалтын түүвэр (дугаар, нэр, сүүлийн Revision, огноо) — байвал түүнийг буцаана.  Дуудагчийн transaction дотор.</summary>
        public static ViewSchedule Ensure(Document doc, out bool created)
        {
            created = false;
            ViewSchedule vs = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(x => !x.IsTemplate && x.Name == Name);
            if (vs != null) return vs;
            vs = ViewSchedule.CreateSheetList(doc);
            vs.Name = Name;
            ScheduleDefinition d = vs.Definition;
            IList<SchedulableField> fields = d.GetSchedulableFields();
            ScheduleField num = null;
            foreach (BuiltInParameter bip in new[] { BuiltInParameter.SHEET_NUMBER, BuiltInParameter.SHEET_NAME, BuiltInParameter.SHEET_CURRENT_REVISION, BuiltInParameter.SHEET_CURRENT_REVISION_DATE })
            {
                SchedulableField sf = fields.FirstOrDefault(f => f.ParameterId.Value == (long)bip);
                if (sf == null) continue;
                ScheduleField f2 = d.AddField(sf);
                if (bip == BuiltInParameter.SHEET_NUMBER) { num = f2; f2.ColumnHeading = "Хуудас"; }
                else if (bip == BuiltInParameter.SHEET_NAME) f2.ColumnHeading = "Зургийн нэр";
                else if (bip == BuiltInParameter.SHEET_CURRENT_REVISION) f2.ColumnHeading = "Өөрчлөлт";
                else f2.ColumnHeading = "Огноо";
            }
            if (num != null) d.AddSortGroupField(new ScheduleSortGroupField(num.FieldId));
            created = true;
            return vs;
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            ViewSchedule vs;
            bool created;
            using (var t = new Transaction(doc, "MGL ББ: зургийн жагсаалт"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                vs = Ensure(doc, out created);
                if (created) t.Commit(); else t.RollBack();
            }
            try { uidoc.ActiveView = vs; } catch { }
            if (created) TaskDialog.Show("MGL ББ — Зургийн жагсаалт", "«" + Name + "» түүвэр үүслээ: хуудасны дугаар, нэр, сүүлийн өөрчлөлт, огноо. Гарчгийн хуудсанд чирж байрлуулна; хуудас нэмэгдэхэд өөрөө шинэчлэгдэнэ.");
            return Result.Succeeded;
        }
    }

    // ── Зангилааны 3D харагдац ────────────────────────────────────────────────────
    internal static class JointViewFlow
    {
        public sealed class Joint { public XYZ Center; public string Name = ""; }

        /// <summary>Сонгосон багана бүрийн дамнуруутай уулзсан зангилаанууд (баганын тэнхлэг × дамнурууны өндрийн дунд).</summary>
        public static List<Joint> Find(Document doc, ICollection<ElementId> ids)
        {
            var res = new List<Joint>();
            foreach (ElementId id in ids)
            {
                Element c = doc.GetElement(id);
                if (c?.Category == null || c.Category.Id.Value != (long)BuiltInCategory.OST_StructuralColumns) continue;
                BoundingBoxXYZ cb = c.get_BoundingBox(null);
                if (cb == null) continue;
                var f = new BoundingBoxIntersectsFilter(new Outline(cb.Min, cb.Max), 0.05);
                var beams = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().WherePasses(f).ToList();
                var zs = new List<double>();
                foreach (Element b in beams)
                {
                    BoundingBoxXYZ bb = b.get_BoundingBox(null);
                    if (bb == null) continue;
                    double z = (bb.Min.Z + bb.Max.Z) / 2;
                    if (!zs.Any(x => Math.Abs(x - z) < 1.0)) zs.Add(z);
                }
                string mark = (BbGeom.Mark(c) ?? "").Trim();
                foreach (double z in zs.OrderBy(x => x))
                    res.Add(new Joint { Center = new XYZ((cb.Min.X + cb.Max.X) / 2, (cb.Min.Y + cb.Max.Y) / 2, z), Name = (mark.Length > 0 ? mark : "Id " + c.Id.Value) + " " + (z * 0.3048).ToString("+0.00;-0.00", CultureInfo.InvariantCulture) });
            }
            return res;
        }

        public static View3D Make(Document doc, Joint j, double halfMm = 1100)
        {
            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional);
            if (vft == null) return null;
            View3D v = View3D.CreateIsometric(doc, vft.Id);
            try { v.Name = BbGeom.UniqueViewName(doc, "MGL Зангилаа " + j.Name); } catch { }
            double h = halfMm / 304.8;
            v.SetSectionBox(new BoundingBoxXYZ { Min = j.Center - new XYZ(h, h, h), Max = j.Center + new XYZ(h, h, h) });
            try { v.DetailLevel = ViewDetailLevel.Fine; v.DisplayStyle = DisplayStyle.Shading; } catch { }
            try
            {
                var ogs = new OverrideGraphicSettings();
                ogs.SetSurfaceTransparency(75);
                foreach (BuiltInCategory bc in new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation })
                    v.SetCategoryOverrides(new ElementId(bc), ogs);
            }
            catch { }
            // Түвшин, тэнхлэгийн шугам 3D деталд илүү (GATEWAY C Б-2-ийн зураг дээр «Давхар B1» шугам зангилааг дайрч байв).
            foreach (BuiltInCategory bc in new[] { BuiltInCategory.OST_Levels, BuiltInCategory.OST_Grids })
                try { ElementId cid = new ElementId(bc); if (v.CanCategoryBeHidden(cid)) v.SetCategoryHidden(cid, true); } catch { }
            return v;
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<Joint> joints = Find(doc, uidoc.Selection.GetElementIds());
            if (joints.Count == 0) { TaskDialog.Show("MGL ББ — Зангилааны 3D", "Эхлээд багана (нэг эсвэл хэд хэдэн) сонгоно уу. Дамнуруутай уулзсан түвшин бүрд арматур харагдах 3D харагдац үүснэ."); return Result.Cancelled; }
            var dlg = new BbDialog("MGL ББ — Зангилааны 3D", "Сонгосон баганын " + joints.Count + " зангилаа. Сонгосон бүрд бетон тунгалаг, арматур харагдах 3D харагдац («MGL Зангилаа …») үүснэ — хуудсанд чирж байрлуулна.");
            var pick = dlg.Picker(joints.Select(j => j.Name), 200);
            for (int i = 0; i < Math.Min(6, pick.Items.Count); i++) pick.SelectedItems.Add(pick.Items[i]);
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            var chosen = joints.Where((j, i) => pick.SelectedItems.Contains(pick.Items[i])).Take(24).ToList();
            if (chosen.Count == 0) return Result.Cancelled;
            View3D first = null;
            using (var t = new Transaction(doc, "MGL ББ: зангилааны 3D харагдац"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                foreach (Joint j in chosen) { View3D v = Make(doc, j); if (first == null) first = v; }
                t.Commit();
            }
            if (first != null && first.IsValidObject) { try { uidoc.ActiveView = first; } catch { } }
            return Result.Succeeded;
        }
    }

    // ── Нормын шалгалт ────────────────────────────────────────────────────────────
    internal static class NormFlow
    {
        /// <summary>Хамгаалалтын үе: тэмдэгтэй, арматуртай гишүүд (хугацааны хязгаартай).</summary>
        public static List<BbIssue> Cover(Document doc, IEnumerable<Element> hosts, double budgetSec, List<string> notes, Func<int, int, string, bool> progress = null)
        {
            var res = new List<BbIssue>();
            var cache = new Dictionary<long, List<Solid>>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var list = hosts.Where(h => BbGeom.RebarCount(h) > 0).ToList();
            int i = 0;
            foreach (Element h in list)
            {
                i++;
                if (sw.Elapsed.TotalSeconds > budgetSec) { notes?.Add("Хамгаалалтын үе: хугацаа хэтэрсэн — " + (i - 1) + " / " + list.Count + " гишүүн шалгагдсан."); break; }
                string mark = (BbGeom.Mark(h) ?? "").Trim();
                if (progress != null && !progress(i, list.Count, "Хамгаалалтын үе — " + (mark.Length > 0 ? mark : h.Id.Value.ToString()))) { notes?.Add("Зогсоосон."); break; }
                foreach (double[] x in BbCoverScan.Thin(doc, h, cache))
                {
                    BbIssue iss = BbQa.ThinCover(mark, (long)x[0], x[1], x[2], BbCoverScan.MinCover);
                    if (iss != null) { iss.Tool = "Нормын шалгалт"; res.Add(iss); }
                }
            }
            return res;
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            ICollection<ElementId> sel = uidoc.Selection.GetElementIds();
            var dlg = new BbDialog("MGL ББ — Нормын шалгалт", (sel.Count > 0 ? "Сонгосон " + sel.Count + " элементээс" : "Бүх загвараас") + " арматуртай дамнуруу, баганыг СП 63.13330-аар шалгана. Загварт юу ч өөрчлөхгүй; «Асуудал – Шийдэл» Excel-д бичнэ.");
            var cMu = dlg.Check("Арматурын хувь μ (хамгийн бага, их), савааны цэвэр зай", true);
            cMu.IsEnabled = false;
            var cCover = dlg.Check("Хамгаалалтын үе (15 мм-ээс бага; удаан)", sel.Count > 0, "Гадна гадаргуу хүртэлх зай. Хөрш гишүүнд зоогдсон хэсгийг тоохгүй.");
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            var notes = new List<string>();
            List<BbIssue> issues = BbNormScan.Run(doc, sel, out int n);
            if (cCover.IsChecked == true)
            {
                IEnumerable<Element> hosts = sel.Count > 0 ? sel.Select(i => doc.GetElement(i)).Where(e => e != null && !(e is Rebar)) : BbRebarScan.Hosts(doc);
                using (var pr = new CheckProgress("MGL ББ — Нормын шалгалт", CheckCommon.Owner(uidoc)))
                    issues.AddRange(Cover(doc, hosts, 1800, notes, pr.Step));
            }
            string path = BbStore.WriteIssues(doc, issues, out string err);
            var sb = new StringBuilder("Шалгасан дамнуруу / багана: " + n + "." + Environment.NewLine);
            foreach (BbIssue i in issues.OrderBy(x => (int)x.Severity).Take(12)) sb.AppendLine("• " + i.Problem);
            foreach (string s in notes) sb.AppendLine(s);
            if (issues.Count > 0) { try { uidoc.Selection.SetElementIds(issues.Where(i => i.ElementId > 0).Select(i => new ElementId(i.ElementId)).Distinct().Take(2000).ToList()); } catch { } }
            CheckCommon.Report("Нормын шалгалт", issues.Count == 0 ? "Зөрчил олдсонгүй." : "Алдаа " + issues.Count(i => i.Severity == BbSeverity.Error) + ", анхааруулга " + issues.Count(i => i.Severity == BbSeverity.Warning) + " — элементүүд сонгогдлоо.",
                sb.ToString(), path, err != null ? "Excel: " + err : null);
            return Result.Succeeded;
        }
    }

    // ── Тохиргоо зөөх ─────────────────────────────────────────────────────────────
    internal static class SettingsPackFlow
    {
        /// <summary>Багцад орох файл / хавтсууд (%APPDATA%\MGL\BbStudio дотор): стандарт, алтан дүрэм, загвар, сонголт.</summary>
        /// <remarks>installer\settings-items.txt-тэй ИЖИЛ байлгана (суулгах багц тэр жагсаалтаар тохиргоог авдаг).  2026-11-27: батлагдсан family,
        /// түүврийн сан, төслийн сурсан арматур, хэрэгслүүдийн тохиргоо нэмэгдсэн — эдгээргүйгээр өөр компьютерт үр дүн зөрдөг байв.</remarks>
        static readonly string[] Items =
        {
            "standard.json", "standard", "golden-rules.json", "golden-rules", "golden", "styles", "options.json", "element-styles.txt", "golden-style.txt",
            "bar-layout-approved.json", "gen-style.txt", "gen-choices.txt", "elev-direction.txt", "wall-opening-presets.txt", "wall-rebar-opts.txt", "slab-rebar.txt",
            "hidden-col-rebar.txt", "rebar-roles.txt", "dimlines.json", "stair-shape.txt", "stair-zoffset.txt", "families", "templates", "shapes",
            "schedule-library.rvt", "schedule-library.txt", "rebar", "colschemes", "filters.json", "sketch", "linkmodel-map.txt", "linkmodel-dz.txt",
        };

        static IEnumerable<string> Files(string root)
        {
            foreach (string it in Items)
            {
                string p = Path.Combine(root, it);
                if (File.Exists(p)) yield return p;
                else if (Directory.Exists(p)) foreach (string f in Directory.GetFiles(p, "*", SearchOption.AllDirectories)) yield return f;
            }
        }

        public static int Export(string root, string zipPath)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            int n = 0;
            using (var fs = new FileStream(zipPath, FileMode.Create))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                foreach (string f in Files(root))
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    ZipArchiveEntry e = zip.CreateEntry(rel, CompressionLevel.Optimal);
                    using (Stream es = e.Open()) using (var src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) src.CopyTo(es);
                    n++;
                }
            return n;
        }

        /// <summary>Одоогийн тохиргоог эхлээд нөөцөлж (backup zip), дараа нь багцаас задлана.  Зөвхөн <see cref="Items"/>-д багтах замуудыг авна.</summary>
        public static int Import(string root, string zipPath, out string backup)
        {
            backup = Path.Combine(root, "settings-backup", "before-import-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
            Directory.CreateDirectory(Path.GetDirectoryName(backup));
            Export(root, backup);
            int n = 0;
            string full = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            using (var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name)) continue;
                    string top = e.FullName.Split('/')[0];
                    if (!Items.Contains(top)) continue;
                    string dst = Path.GetFullPath(Path.Combine(root, e.FullName.Replace('/', '\\')));
                    if (!dst.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    using (Stream es = e.Open()) using (var o = new FileStream(dst, FileMode.Create)) es.CopyTo(o);
                    n++;
                }
            return n;
        }

        public static Result Run(UIDocument uidoc)
        {
            var dlg = new BbDialog("MGL ББ — Тохиргоо зөөх", "Сурсан стандарт, алтан дүрэм, зургийн загвар, сонголтуудыг нэг файлд багцалж өөр компьютерт зөөнө. Импортлохын өмнө одоогийн тохиргоо автоматаар нөөцлөгдөнө.");
            dlg.OkButton.Content = "Экспорт…";
            dlg.ResultButton("Импорт…", 2);
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            string root = Paths.Root;
            if (dlg.ResultCode == 2)
            {
                var od = new Microsoft.Win32.OpenFileDialog { Title = "MGL ББ тохиргооны багц", Filter = "MGL ББ тохиргоо (*.mglbb.zip)|*.mglbb.zip|Zip|*.zip" };
                if (od.ShowDialog() != true) return Result.Cancelled;
                int n = Import(root, od.FileName, out string backup);
                TaskDialog.Show("MGL ББ — Тохиргоо зөөх", n + " файл орлоо. Өмнөх тохиргооны нөөц: " + backup + Environment.NewLine + "Шинэ тохиргоо дараагийн командаас үйлчилнэ.");
                return Result.Succeeded;
            }
            var sd = new Microsoft.Win32.SaveFileDialog { Title = "MGL ББ тохиргооны багц", Filter = "MGL ББ тохиргоо (*.mglbb.zip)|*.mglbb.zip", FileName = "MGL-BB-тохиргоо-" + DateTime.Now.ToString("yyyyMMdd") + ".mglbb.zip" };
            if (sd.ShowDialog() != true) return Result.Cancelled;
            int m = Export(root, sd.FileName);
            TaskDialog.Show("MGL ББ — Тохиргоо зөөх", m + " файл багцлагдлаа:" + Environment.NewLine + sd.FileName);
            return Result.Succeeded;
        }
    }

    /// <summary>Хэрэгсэл алдаатай зогсоход тайлангийн файл (хувилбар, загвар, алдаа, дуудлагын мөр) — хөгжүүлэгчид дамжуулахад.</summary>
    internal static class ErrorReport
    {
        public static string Write(string tool, Exception ex, string model)
        {
            try
            {
                string dir = Path.Combine(Paths.Root, "errors");
                Directory.CreateDirectory(dir);
                string p = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + string.Concat((tool ?? "tool").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch == ' ' ? '_' : ch)) + ".txt");
                File.WriteAllText(p, "MGL ББ Студи " + BbSnapScan.Version + Environment.NewLine + "Хэрэгсэл: " + tool + Environment.NewLine + "Загвар: " + model + Environment.NewLine +
                    "Огноо: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + "Хэрэглэгч: " + Environment.UserName + " @ " + Environment.MachineName + Environment.NewLine + Environment.NewLine + ex, new UTF8Encoding(true));
                return p;
            }
            catch { return null; }
        }
    }
}
