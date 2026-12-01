using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>2026-11-25-ны шалгалт / тооцооны хэрэгслүүдийн нийтлэг туслахууд.</summary>
    internal static class CheckCommon
    {
        public static IntPtr Owner(UIDocument uidoc) { try { return uidoc.Application.MainWindowHandle; } catch { return IntPtr.Zero; } }

        public static string OutPath(Document doc, string folder, string ext = ".xlsx")
        {
            string dir = Path.Combine(Paths.Root, folder);
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, BbSnapScan.ModelKey(doc) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ext);
        }

        /// <summary>Дүнгийн цонх: Excel нээх холбоостой.  true = Excel нээхийг сонгосон.</summary>
        public static void Report(string title, string instruction, string content, string path, string footer = null)
        {
            var td = new TaskDialog("MGL ББ — " + title) { MainInstruction = instruction, MainContent = content, CommonButtons = TaskDialogCommonButtons.Close };
            if (!string.IsNullOrEmpty(footer)) td.FooterText = footer;
            if (!string.IsNullOrEmpty(path)) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Excel нээх", path);
            if (td.Show() == TaskDialogResult.CommandLink1) FlowCommon.Open(path);
        }

        /// <summary>Сонгосон хуудсууд; сонгоогүй бол идэвхтэй хуудас; тэр ч биш бол null (дуудагч бүгдийг авна).</summary>
        public static List<ViewSheet> PickedSheets(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var res = uidoc.Selection.GetElementIds().Select(i => doc.GetElement(i)).OfType<ViewSheet>().ToList();
            if (res.Count == 0 && uidoc.ActiveView is ViewSheet a) res.Add(a);
            return res.Count > 0 ? res : null;
        }

        public static List<ViewSheet> AllSheets(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => !s.IsPlaceholder).OrderBy(s => s.SheetNumber, StringComparer.Ordinal).ToList();
        }
    }

    // ── 1. Зураг шалгах ────────────────────────────────────────────────────────────
    internal static class QaFlow
    {
        /// <summary>Туршилт (gate checkui type=N): цонх нээгдэхэд «Төрлөөр сонгох»-ын N-р мөрийг сонгоно; ажил дээр −1.</summary>
        internal static int TypeForTest = -1;
        /// <summary>Сүүлийн шалгалтын толгой мөр (gate / туршилт).</summary>
        internal static string LastHead = "";
        /// <summary>Сүүлийн шалгалтад тэмдэглэгээний давхцлыг шалгасан эсэх — засварын дараах дахин шалгалт ижил хүрээтэй байна.</summary>
        internal static bool LastOverlaps = true;

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<ViewSheet> picked = CheckCommon.PickedSheets(uidoc);
            List<ViewSheet> all = CheckCommon.AllSheets(doc);
            if (all.Count == 0) { TaskDialog.Show("MGL ББ — Зураг шалгах", "Төсөлд хуудас алга."); return Result.Cancelled; }
            var dlg = new BbDialog("MGL ББ — Зураг шалгах", "Хэвлэхийн өмнөх шалгалт. Загварт юу ч өөрчлөхгүй; олдсон бүхэн дүнгийн цонхонд жагсаагдана — хүсвэл тэндээс Excel болгоно.", 640);
            var pick = new SheetPicker(dlg, all, picked, 230, TypeForTest);
            var cLayout = dlg.Check("Харагдацын байрлал, хоосон түүвэр, хэмжээсгүй огтлол", true, "Хуудаснаас гарсан, булангийн хүснэгт дээр эсвэл хоорондоо давхцсан харагдац; хоосон түүвэр; хэмжээс, шошгогүй огтлол.");
            cLayout.IsEnabled = false;
            var cOver = dlg.Check("Шошго, хэмжээсийн бичвэрийн давхцал", true, "Шошго, хэмжээсийн бичвэр, тэмдэглэл, тэнхлэгийн дугуй хоорондоо давхцсан эсэх.");
            var cRebar = dlg.Check("Арматур: шошгогүй, түүвэрт ороогүй, бетоноос гарсан (удаан)", picked != null);
            var cAgain = dlg.Check("Өөрчлөгдөөгүй хуудсыг ч дахин шалгах", false, "Анхдагчаар: өмнө шалгаснаас хойш харагдац, тэмдэглэгээ, арматур нь өөрчлөгдөөгүй хуудсын үр дүнг дахин ашиглана.");
            dlg.Note("Нэг давхарт ижил тэмдэгтэй өөр огтлолтой багана, ханыг үргэлж шалгана.  Шинээр шалгах хуудас бүрд 2–5 секунд; явцын цонхноос зогсоож болно.");
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            List<ViewSheet> sheets = pick.Selected();
            if (sheets.Count == 0) { TaskDialog.Show("MGL ББ — Зураг шалгах", "Шалгах хуудас сонгоогүй байна."); return Result.Cancelled; }
            BbQaCache cache = cAgain.IsChecked == true ? new BbQaCache() : BbCheckStore.LoadQa(doc);
            if (cAgain.IsChecked == true) { BbQaCache keep = BbCheckStore.LoadQa(doc); foreach (var kv in keep.Sheets) if (!sheets.Any(x => x.SheetNumber == kv.Key)) cache.Sheets[kv.Key] = kv.Value; }
            BbQaScan.Result r;
            using (var pr = new CheckProgress("MGL ББ — Зураг шалгах", CheckCommon.Owner(uidoc)))
                r = BbQaScan.Run(doc, sheets, cRebar.IsChecked == true, cOver.IsChecked == true, 86400, pr.Step, cache);
            LastOverlaps = cOver.IsChecked == true;
            BbCheckStore.SaveQa(doc, cache);
            // Дүн = тусдаа (нээлттэй) цонх; Excel-д зөвхөн хэрэглэгч «Excel болгох» дарсан үед бичнэ (хэрэглэгч 2026-11-27).
            int e = r.Issues.Count(i => i.Severity == BbSeverity.Error), w = r.Issues.Count(i => i.Severity == BbSeverity.Warning), inf = r.Issues.Count(i => i.Severity == BbSeverity.Info);
            string head = e + w == 0 ? "Асуудал олдсонгүй — " + r.Sheets + " хуудас." : "Алдаа " + e + ", анхааруулга " + w + (inf > 0 ? ", мэдээлэл " + inf : "") + " — " + r.Sheets + " хуудас.";
            LastHead = head;
            if (r.Issues.Count == 0) { TaskDialog.Show("MGL ББ — Зураг шалгах", head + (r.Notes.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, r.Notes) : "")); return Result.Succeeded; }
            QaResultWindow.Open(uidoc, r.Issues, head, r.Notes);
            return Result.Succeeded;
        }

        internal static string Kind(string key)
        {
            string[] p = (key ?? "").Split('|');
            string c = p.Length > 1 && p[0] == "qa" ? p[1] : p[0];
            switch (c)
            {
                case "off": return "Хуудаснаас гарсан";
                case "stamp": return "Булангийн хүснэгт дээр";
                case "vpover": return "Харагдац давхцсан";
                case "nosched": return "Хоосон түүвэр";
                case "nodim": return "Хэмжээсгүй огтлол";
                case "notag": return "Шошгогүй арматур";
                case "notagview": return "Шошгогүй огтлол";
                case "bind": return "Үдээсийн зайд орсон";
                case "dupmark": return "Нэг давхарт ижил тэмдэг, өөр огтлол";
                case "sched": return "Түүвэрт ороогүй арматур";
                case "outside": return "Бетоноос гарсан арматур";
                case "overlap": return "Тэмдэглэгээний давхцал";
                case "empty": return "Хоосон хуудас";
                case "tagcount": return "Тоо харуулдаггүй шошго";
                default: return c;
            }
        }
    }

    // ── 3. Арматурын зарцуулалт, тайралт ──────────────────────────────────────────
    internal static class QuantityFlow
    {
        public sealed class Res
        {
            public List<BbBarItem> Items;
            public List<BbCutPlan> Plans;
            public string Path = "", Error = "", Summary = "";
        }

        public static Res Compute(Document doc, ICollection<ElementId> ids, double stockMm, bool write, string path = null, BbQuantity.Scope scope = null)
        {
            return Compute(doc, BbQuantity.Filter(BbRebarScan.Items(doc, BbRebarScan.Rebars(doc, ids)), scope), stockMm, write, path, scope);
        }

        /// <summary>Аль хэдийн уншиж, шүүсэн олонлогуудаас (цонх нэг удаа уншаад сонголтын дараа дахин уншихгүй).</summary>
        public static Res Compute(Document doc, List<BbBarItem> items, double stockMm, bool write, string path, BbQuantity.Scope scope)
        {
            var r = new Res { Items = items };
            r.Plans = BbStock.Plan(BbQuantity.CutItems(r.Items), stockMm);
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            foreach (BbQuantity.DiaRow d in BbQuantity.ByDiameter(r.Items))
            {
                BbCutPlan p = r.Plans.FirstOrDefault(x => Math.Abs(x.Dia - d.Dia) < 0.05);
                sb.AppendLine("Ø" + d.Dia.ToString("0.#", ci) + ": " + d.Bars + " ш, " + d.LengthM.ToString("0.0", ci) + " м, " + d.Kg.ToString("0.0", ci) + " кг" +
                    (p != null ? " → шилбэ " + p.StockBars + " ш, хаягдал " + p.WastePct.ToString("0.0", ci) + " %" : ""));
            }
            double net = r.Items.Sum(x => x.Kg), order = r.Plans.Sum(p => p.OrderKg);
            sb.AppendLine("Нийт: " + (net / 1000).ToString("0.000", ci) + " т цэвэр, захиалах " + (order / 1000).ToString("0.000", ci) + " т (" + (stockMm / 1000).ToString("0.##", ci) + " м шилбэ).");
            r.Summary = sb.ToString();
            if (write && r.Items.Count > 0)
            {
                try { r.Path = path ?? CheckCommon.OutPath(doc, "quantity"); BbXlsx.Write(r.Path, BbQuantity.Sheets(r.Items, r.Plans, (doc.Title ?? "") + (scope != null && scope.Any ? " — " + scope.Text : ""))); }
                catch (Exception ex) { r.Error = ex.Message; r.Path = ""; }
            }
            return r;
        }

        static string Row(KeyValuePair<string, double> kv) { return kv.Key + "  —  " + (kv.Value / 1000).ToString("0.00", CultureInfo.InvariantCulture) + " т"; }

        static HashSet<string> Picked(System.Windows.Controls.ListBox lb, List<KeyValuePair<string, double>> vals)
        {
            var res = new HashSet<string>(StringComparer.Ordinal);
            for (int q = 0; q < vals.Count; q++) if (lb.SelectedItems.Contains(lb.Items[q])) res.Add(vals[q].Key);
            return res;
        }

        /// <param name="test">Туршилтад: «cats=Багана|Хана» маягаар урьдчилан сонгоно (gate checkui).</param>
        public static Result Run(UIDocument uidoc, string test = null)
        {
            Document doc = uidoc.Document;
            const string title = "Арматурын зарцуулалт";
            ICollection<ElementId> sel = uidoc.Selection.GetElementIds();
            List<BbBarItem> all = BbRebarScan.Items(doc, BbRebarScan.Rebars(doc, sel));
            if (all.Count == 0) { TaskDialog.Show("MGL ББ — " + title, "Арматур олдсонгүй."); return Result.Cancelled; }
            var dlg = new BbDialog("MGL ББ — " + title, (sel.Count > 0 ? "Сонгосон " + sel.Count + " элементийн" : "Бүх загварын") +
                " арматур: диаметр, давхар, ангилал, тэмдгээр жин; гулзайлтын хүснэгт; шилбэнээс тайрах схем ба захиалга. Excel-д гарна, загварт юу ч өөрчлөхгүй.");
            string[] stocks = { "12.0", "11.7", "9.0", "6.0" };
            var st = dlg.Combo("Шилбэний урт, м", stocks, 0);
            dlg.Note("Шилбэнээс урт савааг 40d давхцалтай хэсгүүдэд хувааж тооцно.");

            // Хэсэгчилсэн түүвэр: бүтээцийн элемент, Partition, арматурын үүргээр.
            dlg.Section("Хэсэгчилсэн түүвэр");
            dlg.Note("Юу ч сонгоогүй жагсаалт = бүгд. Гурван нөхцөл хамт үйлчилнэ (жишээ нь Багана + «Хомут» үүрэг). Тоо = тухайн хэсгийн арматурын жин.");
            List<KeyValuePair<string, double>> cats = BbQuantity.Values(all, BbQuantity.CategoryKey), parts = BbQuantity.Values(all, BbQuantity.PartitionKey), roles = BbQuantity.Values(all, BbQuantity.RoleKey);
            dlg.Group("Бүтээцийн элемент (" + cats.Count + ")", true);
            var catBoxes = cats.Select(c => dlg.Check(Row(c), true)).ToList();
            dlg.EndGroup();
            dlg.Group("Partition (" + parts.Count + ")");
            var partList = dlg.Picker(parts.Select(Row), 150, parts.Count > 8);
            dlg.EndGroup();
            dlg.Group("Арматурын үүрэг (" + roles.Count + ")");
            var roleList = dlg.Picker(roles.Select(Row), 130, roles.Count > 8);
            dlg.EndGroup();
            if (test != null)
                foreach (string kvp in test.Split('&'))
                {
                    string[] p = kvp.Split('=');
                    if (p.Length != 2) continue;
                    var want = new HashSet<string>(p[1].Split('|'), StringComparer.Ordinal);
                    if (p[0] == "cats") for (int q = 0; q < cats.Count; q++) catBoxes[q].IsChecked = want.Contains(cats[q].Key);
                    if (p[0] == "parts") for (int q = 0; q < parts.Count; q++) if (want.Contains(parts[q].Key)) partList.SelectedItems.Add(partList.Items[q]);
                    if (p[0] == "roles") for (int q = 0; q < roles.Count; q++) if (want.Contains(roles[q].Key)) roleList.SelectedItems.Add(roleList.Items[q]);
                }
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            double stock = double.Parse(stocks[Math.Max(0, st.SelectedIndex)], CultureInfo.InvariantCulture) * 1000;
            var scope = new BbQuantity.Scope { Partitions = Picked(partList, parts), Roles = Picked(roleList, roles) };
            var picked = new HashSet<string>(cats.Where((c, q) => catBoxes[q].IsChecked == true).Select(c => c.Key), StringComparer.Ordinal);
            if (picked.Count == 0) { TaskDialog.Show("MGL ББ — " + title, "Бүтээцийн элементээс ядаж нэгийг сонгоно уу."); return Result.Cancelled; }
            // Бүх ангилал чагттай = хязгаарлахгүй (гарчигт бичихгүй).
            if (picked.Count < cats.Count) scope.Categories = picked;
            Res r = Compute(doc, BbQuantity.Filter(all, scope), stock, true, null, scope);
            if (r.Items.Count == 0) { TaskDialog.Show("MGL ББ — " + title, "Сонгосон нөхцөлд тохирох арматур алга: " + scope.Text); return Result.Cancelled; }
            CheckCommon.Report(title, r.Items.Count + " олонлог, " + r.Items.Sum(x => x.Count) + " саваа" + (scope.Any ? "  ·  " + scope.Text : ""), r.Summary, r.Path,
                r.Error.Length > 0 ? "Excel бичиж чадсангүй: " + r.Error : null);
            return Result.Succeeded;
        }
    }

    // ── 4. Арматурын мөргөлдөөн ───────────────────────────────────────────────────
    internal static class ClashFlow
    {
        public sealed class Res
        {
            public List<BbBarClash> Clashes = new List<BbBarClash>();
            public List<BbClashSpot> Spots = new List<BbClashSpot>();
            public int Sets, Segs;
            /// <summary>Шүүлтүүрээр хасагдсан хос ба инженерийн зөвшөөрсөн зангилааны тоо.</summary>
            public int Filtered, ApprovedSpots;
            public double Seconds;
        }

        public static Res Compute(Document doc, ICollection<ElementId> ids, bool crossHostOnly, BbClashFilter filter = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            List<Rebar> rebars = BbRebarScan.Rebars(doc, ids);
            // Сонгосон гишүүний зангилаанд орж ирсэн хөрш гишүүний арматурыг ч авна (хайрцгаар шүргэсэн гишүүд).
            if (ids != null && ids.Count > 0)
            {
                var have = new HashSet<long>(rebars.Select(r => r.Id.Value));
                foreach (ElementId id in ids)
                {
                    Element e = doc.GetElement(id);
                    BoundingBoxXYZ bb = e is Rebar ? null : e?.get_BoundingBox(null);
                    if (bb == null) continue;
                    var f = new BoundingBoxIntersectsFilter(new Outline(bb.Min, bb.Max), 0.05);
                    foreach (Element n in new FilteredElementCollector(doc).WherePasses(f).WhereElementIsNotElementType())
                    {
                        if (n.Id == id || n.Category == null) continue;
                        try { if (!RebarHostData.IsValidHost(n)) continue; } catch { continue; }
                        foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, n)) if (have.Add(r.Id.Value)) rebars.Add(r);
                    }
                }
            }
            List<BbBarSeg> segs = BbRebarScan.Segs(doc, rebars);
            var res = new Res { Sets = rebars.Count, Segs = segs.Count };
            res.Clashes = BbClash.Find(segs, !crossHostOnly);
            if (filter != null) { int n0 = res.Clashes.Count; res.Clashes = filter.Apply(res.Clashes); res.Filtered = n0 - res.Clashes.Count; }
            res.Spots = BbClash.Spots(res.Clashes);
            if (filter != null && filter.Approved.Count > 0)
            {
                res.Spots = filter.Open(res.Spots, out res.ApprovedSpots);
                var keep = new HashSet<BbBarClash>(res.Spots.SelectMany(x => x.Clashes));
                res.Clashes = res.Clashes.Where(keep.Contains).ToList();
            }
            res.Seconds = sw.Elapsed.TotalSeconds;
            return res;
        }

        public static List<BbIssue> Issues(Res r)
        {
            var ci = CultureInfo.InvariantCulture;
            return r.Spots.Select(s => new BbIssue
            {
                Tool = "Арматурын мөргөлдөөн", Severity = s.MaxDepth >= 10 ? BbSeverity.Error : BbSeverity.Warning, Member = s.Marks, ElementId = s.Clashes[0].A.Id,
                Problem = "Арматур мөргөлдсөн " + s.Clashes.Count + " хос (X " + (s.X / 1000).ToString("0.00", ci) + ", Y " + (s.Y / 1000).ToString("0.00", ci) + ", Z " + (s.Z / 1000).ToString("0.00", ci) + " м): " +
                    string.Join("; ", s.Clashes.OrderByDescending(c => c.Depth).Take(3).Select(BbClash.Describe)),
                Proposal = "Нэг савааг диаметрээр нь хажуу тийш шилжүүлэх эсвэл давхаргыг солих (зангилааны 3D харагдацаар шалгах).",
                Key = "clash|" + Math.Round(s.X / 500) + "|" + Math.Round(s.Y / 500) + "|" + Math.Round(s.Z / 500),
            }).ToList();
        }

        /// <summary>Хамгийн их мөргөлдөөнтэй зангилааны 3D харагдац (section box ±<paramref name="halfMm"/>).  Дуудагчийн transaction дотор.</summary>
        public static View3D SpotView(Document doc, BbClashSpot s, int index, double halfMm = 900)
        {
            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional);
            if (vft == null) return null;
            View3D v = View3D.CreateIsometric(doc, vft.Id);
            try { v.Name = BbGeom.UniqueViewName(doc, "MGL Мөргөлдөөн " + index + (s.Marks.Length > 0 ? " · " + s.Marks : "")); } catch { }
            double h = halfMm / 304.8;
            var c = new XYZ(s.X / 304.8, s.Y / 304.8, s.Z / 304.8);
            v.SetSectionBox(new BoundingBoxXYZ { Min = c - new XYZ(h, h, h), Max = c + new XYZ(h, h, h) });
            try { v.DetailLevel = ViewDetailLevel.Fine; v.DisplayStyle = DisplayStyle.Shading; } catch { }
            try
            {
                // Бетоныг тунгалаг болгож арматурыг харагдуулна.
                var ogs = new OverrideGraphicSettings();
                ogs.SetSurfaceTransparency(75);
                foreach (BuiltInCategory bc in new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation })
                    v.SetCategoryOverrides(new ElementId(bc), ogs);
            }
            catch { }
            return v;
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            ICollection<ElementId> sel = uidoc.Selection.GetElementIds();
            var dlg = new BbDialog("MGL ББ — Арматурын мөргөлдөөн", (sel.Count > 0 ? "Сонгосон " + sel.Count + " элемент ба тэдгээрт шүргэсэн гишүүдийн" : "Бүх загварын") +
                " арматурын саваанууд бие биеэ нэвтэрсэн эсэхийг шалгана (шүргэлт мөргөлдөөн биш).");
            var cross = dlg.Check("Зөвхөн өөр гишүүний арматурууд хооронд (зангилаа)", true, "Унтраавал нэг гишүүн доторх арматурууд хоорондоо ч шалгагдана.");
            string[] depths = { "3", "5", "10", "15" };
            var dep = dlg.Combo("Хамгийн бага нэвтрэлт, мм", depths, 1);
            string[] dias = { "бүгд", "12", "16", "20", "25" };
            var dia = dlg.Combo("Аль нэг саваа ≥ Ø", dias, 0);
            var noFn = dlg.Check("Суурийн (хавтан суурийн) арматуртай мөргөлдөөнийг тоохгүй", true, "Баганын гаргалгаа суурийн тортой давхцах нь загварт түгээмэл; талбайд саваа зайлуулж тавьдаг.");
            HashSet<string> okSpots = BbCheckStore.LoadClashOk(doc);
            var useOk = dlg.Check("Өмнө «зөвшөөрсөн» " + okSpots.Count + " зангилааг алгасах", okSpots.Count > 0);
            var addOk = dlg.Check("Энэ удаа олдсон бүх зангилааг «зөвшөөрсөн» гэж тэмдэглэх", false, "Шалгаж үзээд асуудалгүй гэж шийдсэн бол: дараагийн удаа эдгээр зангилаа жагсаалтад гарахгүй.");
            var mk = dlg.Check("Хамгийн муу 3 зангилааны 3D харагдац үүсгэх", true);
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            var filter = new BbClashFilter { MinDepth = double.Parse(depths[Math.Max(0, dep.SelectedIndex)], CultureInfo.InvariantCulture), MinDia = dia.SelectedIndex <= 0 ? 0 : double.Parse(dias[dia.SelectedIndex], CultureInfo.InvariantCulture), SkipFoundation = noFn.IsChecked == true };
            if (useOk.IsChecked == true) foreach (string k in okSpots) filter.Approved.Add(k);
            Res r = Compute(doc, sel, cross.IsChecked == true, filter);
            int marked = addOk.IsChecked == true ? BbCheckStore.AddClashOk(doc, r.Spots) : 0;
            List<BbIssue> issues = Issues(r);
            string path = BbStore.WriteIssues(doc, issues, out string err);
            var sb = new StringBuilder();
            sb.AppendLine("Шалгасан: " + r.Sets + " олонлог, " + r.Segs + " хэрчим · " + r.Seconds.ToString("0.0") + " с.");
            if (r.Filtered > 0 || r.ApprovedSpots > 0) sb.AppendLine("Шүүлтүүрээр хасагдсан: " + r.Filtered + " хос; зөвшөөрсөн тул алгассан зангилаа: " + r.ApprovedSpots + ".");
            if (marked > 0) sb.AppendLine(marked + " зангилааг «зөвшөөрсөн» гэж тэмдэглэлээ (" + BbCheckStore.ClashOkPath(doc) + ").");
            foreach (BbClashSpot s in r.Spots.Take(10)) sb.AppendLine("• " + (s.Marks.Length > 0 ? s.Marks : "(тэмдэггүй)") + ": " + s.Clashes.Count + " хос, " + s.MaxDepth.ToString("0") + " мм хүртэл нэвтэрсэн");
            View3D first = null;
            if (r.Spots.Count > 0 && mk.IsChecked == true)
            {
                using (var t = new Transaction(doc, "MGL ББ: мөргөлдөөний 3D харагдац"))
                {
                    try
                    {
                        t.Start();
                        FlowCommon.Swallow(t);
                        int i = 0;
                        foreach (BbClashSpot s in r.Spots.Take(3)) { View3D v = SpotView(doc, s, ++i); if (first == null) first = v; }
                        t.Commit();
                    }
                    catch (Exception ex) { if (t.HasStarted() && !t.HasEnded()) t.RollBack(); first = null; sb.AppendLine("3D харагдац үүссэнгүй — " + ex.Message.Split('\n')[0]); }
                }
            }
            if (r.Clashes.Count > 0)
            {
                try { uidoc.Selection.SetElementIds(r.Clashes.SelectMany(c => new[] { c.A.Id, c.B.Id }).Distinct().Take(2000).Select(i => new ElementId(i)).ToList()); } catch { }
            }
            CheckCommon.Report("Арматурын мөргөлдөөн", r.Clashes.Count == 0 ? "Мөргөлдөөн олдсонгүй." : "Мөргөлдөөн " + r.Clashes.Count + " хос, " + r.Spots.Count + " зангилаанд — арматурууд сонгогдлоо.",
                sb.ToString(), path, err != null ? "Excel: " + err : null);
            if (first != null && first.IsValidObject) { try { uidoc.ActiveView = first; } catch { } }
            return Result.Succeeded;
        }
    }

    // ── 5. LIRA-ийн As ↔ тавигдсан арматур ────────────────────────────────────────
    internal static class AsCheckFlow
    {
        public static string Summary(IList<BbAsRow> rows)
        {
            int low = rows.Count(x => x.Status == BbAsStatus.Low), none = rows.Count(x => x.Status == BbAsStatus.NoRebar), high = rows.Count(x => x.Status == BbAsStatus.High), ok = rows.Count(x => x.Status == BbAsStatus.Ok);
            return "Хангасан " + ok + ", ДУТУУ " + low + ", арматургүй " + none + ", хэт илүү (×" + BbAsCheck.HighFactor.ToString("0.#", CultureInfo.InvariantCulture) + "-аас их) " + high + ".";
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            BbLiraTask task = MglBb.BeamRebar.LiraTaskFill.Pick(null, out string error);
            if (task == null)
            {
                if (error != null) TaskDialog.Show("MGL ББ — As тулгалт", "Даалгавар уншигдсангүй: " + error);
                return Result.Cancelled;
            }
            ICollection<ElementId> sel = uidoc.Selection.GetElementIds();
            List<BbAsRow> rows = BbAsScan.Run(doc, task, out string note, sel);
            if (rows.Count == 0) { TaskDialog.Show("MGL ББ — As тулгалт", "LIRA-ийн элементтэй таарсан дамнуруу / багана олдсонгүй.\n" + note); return Result.Cancelled; }
            string path = "", err = null;
            try { path = CheckCommon.OutPath(doc, "as-check"); BbXlsx.Write(path, new List<BbXlsx.Sheet> { BbAsCheck.Sheet(rows, "LIRA-ийн ШААРДЛАГАТАЙ ба ТАВИГДСАН АРМАТУР — " + task.ModelName) }); }
            catch (Exception ex) { err = ex.Message; path = ""; }
            var bad = rows.Where(x => x.Status == BbAsStatus.Low || x.Status == BbAsStatus.NoRebar).ToList();
            var sb = new StringBuilder(note + Environment.NewLine);
            foreach (BbAsRow x in bad.OrderBy(x => x.Ratio).Take(10))
                sb.AppendLine("• " + x.Kind + " " + (x.Mark.Length > 0 ? x.Mark : "Id " + x.Id) + " " + x.Where + ": " + (x.Provided / 100).ToString("0.00") + " < " + (x.Required / 100).ToString("0.00") + " см²" + (x.Bars.Length > 0 ? " (" + x.Bars + ")" : ""));
            if (bad.Count > 0) { try { uidoc.Selection.SetElementIds(bad.Select(x => new ElementId(x.Id)).Distinct().ToList()); } catch { } }
            CheckCommon.Report("As тулгалт", Summary(rows) + (bad.Count > 0 ? "  Дутуу гишүүд сонгогдлоо." : ""), sb.ToString(), path, err != null ? "Excel бичиж чадсангүй: " + err : null);
            return Result.Succeeded;
        }
    }

    // ── 2. Эталон (регресс) ───────────────────────────────────────────────────────
    internal static class SnapshotFlow
    {
        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            string path = BbSnapScan.BaselinePath(doc);
            bool has = File.Exists(path);
            BbSnapshot was = null;
            if (has) { try { was = BbSnapScan.Load(path); } catch { has = false; } }
            List<ViewSheet> picked = CheckCommon.PickedSheets(uidoc);
            List<ViewSheet> all = CheckCommon.AllSheets(doc);
            var dlg = new BbDialog("MGL ББ — Эталон", "Загварын арматур (тэмдэг бүрийн олонлог, саваа, жин) ба хуудсуудын зохиомжийг (харагдац, масштаб, шошго / хэмжээсийн тоо, байрлал) " +
                "хадгалж, дараа нь одоогийн төлөвтэй тулгана. Юу өөрчлөгдсөнийг жагсаана; загварт юу ч өөрчлөхгүй." + Environment.NewLine +
                (has ? "Эталон: " + was.When + " · хувилбар " + was.Version + " · " + was.Members.Count + " тэмдэг, " + was.Sheets.Count + " хуудас." : "Эталон хадгалаагүй байна."));
            var scope = dlg.Combo("Шинэ эталоны хуудсууд", new[] { picked != null ? "Сонгосон / идэвхтэй " + picked.Count + " хуудас" : "Хуудасгүй (зөвхөн арматур)", "Бүх " + all.Count + " хуудас (хуудас бүрд 2–5 с)" }, 0);
            var over = dlg.Check("Тэмдэглэгээний давхцлыг ч тоолох (удаан)", false);
            dlg.Note("Тулгахад эталонд орсон хуудсууд л шалгагдана; арматур үргэлж бүх загвараар.");
            dlg.OkButton.Content = has ? "Эталонтой тулгах" : "Эталон хадгалах";
            if (has) dlg.ResultButton("Эталон шинээр хадгалах", 2);
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            if (!has || dlg.ResultCode == 2)
            {
                // Хуудасгүй эталон: байхгүй дугаараар шүүж хуудсыг алгасна.
                ICollection<string> nums = scope.SelectedIndex == 1 ? null : picked != null ? picked.Select(x => x.SheetNumber).ToList() : new List<string> { "\u0001" };
                BbSnapshot snap = BbSnapScan.Capture(doc, over.IsChecked == true, nums);
                BbSnapScan.Save(snap, path);
                TaskDialog.Show("MGL ББ — Эталон", "Эталон хадгалагдлаа: " + snap.Members.Count + " тэмдэг, " + snap.Sheets.Count + " хуудас." + Environment.NewLine + path);
                return Result.Succeeded;
            }
            BbSnapshot now = BbSnapScan.Capture(doc, over.IsChecked == true, was.Sheets.Count > 0 ? was.Sheets.Select(x => x.Number).ToList() : new List<string> { "\u0001" });
            List<BbSnapDiff> d = BbSnapshot.Compare(was, now);
            string rep = Path.Combine(Path.GetDirectoryName(path), BbSnapScan.ModelKey(doc) + "_зөрүү_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".txt");
            try { File.WriteAllLines(rep, new[] { "Эталон " + was.When + " (" + was.Version + ") ↔ одоо " + now.When + " (" + now.Version + ")" }.Concat(d.Select(x => x.ToString())), new UTF8Encoding(true)); } catch { rep = null; }
            int e = d.Count(x => x.Severity == 2), w = d.Count(x => x.Severity == 1), i = d.Count(x => x.Severity == 0);
            var td = new TaskDialog("MGL ББ — Эталон")
            {
                MainInstruction = d.Count == 0 ? "Эталонтой яг таарч байна." : "Зөрүү: алдаа " + e + ", анхааруулга " + w + ", шинэ " + i + ".",
                MainContent = string.Join(Environment.NewLine, d.Take(16).Select(x => "• " + x.Where + ": " + x.Text)) + (d.Count > 16 ? Environment.NewLine + "… нийт " + d.Count : ""),
                FooterText = "Эталон: " + was.When + " · хувилбар " + was.Version, CommonButtons = TaskDialogCommonButtons.Close,
            };
            if (rep != null && d.Count > 0) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Бүтэн жагсаалт нээх", rep);
            if (td.Show() == TaskDialogResult.CommandLink1) FlowCommon.Open(rep);
            return Result.Succeeded;
        }
    }

    // ── 6. Хуучирсан зураг ───────────────────────────────────────────────────────
    internal static class StaleFlow
    {
        /// <summary>«Ажлын зураг үүсгэх» дууссаны дараа: гаргасан тэмдгүүдийн төлөвийг бүртгэнэ (алдаа гарвал чимээгүй).</summary>
        public static void AfterGenerate(Document doc, IEnumerable<string> marks, List<string> notes)
        {
            try
            {
                var m = (marks ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList();
                if (m.Count == 0 || !doc.IsValidObject) return;
                int n = BbSnapScan.Record(doc, m);
                if (n > 0 && notes != null) notes.Add("Зургийн төлөв бүртгэгдлээ: " + n + " тэмдэг («Хуучирсан зураг»-аар шалгана).");
            }
            catch { }
        }

        public static List<BbStaleRow> Find(Document doc, out BbStaleBook book, out Dictionary<string, Element> first)
        {
            book = BbSnapScan.LoadStale(doc);
            var marks = book.Entries.Select(e => e.Mark).Distinct().ToList();
            Dictionary<string, string> cur = BbSnapScan.Prints(doc, marks, out first);
            return BbStale.Find(book, cur);
        }

        /// <summary>Хуучирсан хуудсуудад шинэ Revision нэмнэ.  Нэмсэн хуудасны тоо.</summary>
        public static int AddRevision(Document doc, IList<string> sheetNumbers, string description, List<string> notes)
        {
            var sheets = CheckCommon.AllSheets(doc).Where(s => sheetNumbers.Contains(s.SheetNumber)).ToList();
            if (sheets.Count == 0) return 0;
            int n = 0;
            using (var t = new Transaction(doc, "MGL ББ: хуучирсан зурагт Revision"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                Revision rev = Revision.Create(doc);
                rev.Description = description;
                rev.RevisionDate = DateTime.Now.ToString("yyyy.MM.dd");
                foreach (ViewSheet s in sheets)
                {
                    try
                    {
                        if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, s.Id) == CheckoutStatus.OwnedByOtherUser) { notes?.Add("Хуудас " + s.SheetNumber + " өөр хүний эзэмшилд — алгаслаа."); continue; }
                        ICollection<ElementId> ids = s.GetAdditionalRevisionIds();
                        ids.Add(rev.Id);
                        s.SetAdditionalRevisionIds(ids);
                        n++;
                    }
                    catch (Exception ex) { notes?.Add("Хуудас " + s.SheetNumber + " — " + ex.Message.Split('\n')[0]); }
                }
                if (n == 0) t.RollBack(); else t.Commit();
            }
            return n;
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<BbStaleRow> rows = Find(doc, out BbStaleBook book, out Dictionary<string, Element> first);
            if (book.Entries.Count == 0)
            {
                var td0 = new TaskDialog("MGL ББ — Хуучирсан зураг")
                {
                    MainInstruction = "Энэ загварын зургийн төлөв бүртгэгдээгүй байна.",
                    MainContent = "«Ажлын зураг үүсгэх» бүрд гаргасан тэмдгийн төлөв автоматаар бүртгэгдэнэ. Одоо байгаа зургуудыг «шинэ» гэж бүртгэвэл үүнээс хойших өөрчлөлтийг мөрдөнө.",
                    CommonButtons = TaskDialogCommonButtons.Close,
                };
                td0.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Одоогийн төлөвийг бүртгэх", "Хуудастай бүх тэмдэг (нэрэнд нь тэмдэг орсон хуудас).");
                if (td0.Show() != TaskDialogResult.CommandLink1) return Result.Cancelled;
                int n = BbSnapScan.Record(doc, null);
                TaskDialog.Show("MGL ББ — Хуучирсан зураг", n + " тэмдгийн төлөв бүртгэгдлээ.");
                return Result.Succeeded;
            }
            if (rows.Count == 0) { TaskDialog.Show("MGL ББ — Хуучирсан зураг", "Бүртгэлтэй " + book.Entries.Count + " тэмдгийн зураг бүгд шинэ — гишүүн, арматур өөрчлөгдөөгүй."); return Result.Succeeded; }
            List<string> sheets = BbStale.Sheets(rows);
            var dlg = new BbDialog("MGL ББ — Хуучирсан зураг", "Зураг гаргаснаас хойш гишүүн эсвэл арматур нь өөрчлөгдсөн " + rows.Count + " тэмдэг, " + sheets.Count + " хуудас:", 620);
            dlg.List(rows.Select(r => r.Entry.Kind + " " + r.Entry.Mark + " — " + r.Reason + " · хуудас " + (r.Entry.Sheets.Count > 0 ? string.Join(", ", r.Entry.Sheets) : "-") + " · гаргасан " + r.Entry.When), 220);
            var cRev = dlg.Check("Эдгээр хуудсанд Revision нэмэх", false, "«Арматур өөрчлөгдсөн: …» тайлбартай шинэ Revision.");
            dlg.Note("«Дахин гаргах» — гишүүдийг сонгоод «Ажлын зураг үүсгэх»-ийг нээнэ. «Шинэ гэж тэмдэглэх» — зургийг гараар зассан бол бүртгэлийг шинэчилнэ.");
            dlg.OkButton.Content = "Дахин гаргах";
            dlg.ResultButton("Шинэ гэж тэмдэглэх", 2);
            dlg.ResultButton("Зөвхөн сонгох", 3);
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            var notes = new List<string>();
            if (cRev.IsChecked == true && sheets.Count > 0)
            {
                try { int n = AddRevision(doc, sheets, "Арматур өөрчлөгдсөн: " + string.Join(", ", rows.Select(r => r.Entry.Mark).Take(12)), notes); notes.Insert(0, "Revision нэмсэн хуудас: " + n + "."); }
                catch (Exception ex) { notes.Add("Revision нэмэгдсэнгүй — " + ex.Message.Split('\n')[0]); }
            }
            var ids = rows.Where(r => !r.Gone && first.ContainsKey(r.Entry.Key)).Select(r => first[r.Entry.Key].Id).ToList();
            if (dlg.ResultCode == 2)
            {
                int n = BbSnapScan.Record(doc, rows.Select(r => r.Entry.Mark).ToList(), false);
                foreach (BbStaleRow r in rows.Where(r => r.Gone)) book.Entries.RemoveAll(e => e.Key == r.Entry.Key);
                if (rows.Any(r => r.Gone)) { BbStaleBook b2 = BbSnapScan.LoadStale(doc); b2.Entries.RemoveAll(e => rows.Any(r => r.Gone && r.Entry.Key == e.Key)); BbSnapScan.SaveStale(doc, b2); }
                notes.Add(n + " тэмдгийг шинэ гэж бүртгэлээ.");
            }
            try { if (ids.Count > 0) uidoc.Selection.SetElementIds(ids); } catch { }
            if (notes.Count > 0) TaskDialog.Show("MGL ББ — Хуучирсан зураг", string.Join(Environment.NewLine, notes));
            if (dlg.ResultCode == 0 && ids.Count > 0) return MglBb.Generate.GenerateFlow.Run(uidoc);
            return Result.Succeeded;
        }
    }

    // ── 7. Тусдаа суурь ──────────────────────────────────────────────────────────
    internal static class FootingFlow
    {
        static readonly string[] Dias = { "10", "12", "14", "16", "18", "20", "22", "25" };
        static readonly string[] Steps = { "100", "125", "150", "200" };
        static readonly string[] Legs = { "0 (шулуун)", "150", "200", "250", "300", "400" };

        public static string Execute(Document doc, IList<BbFootingGen.Footing> foots, BbFootingSpec spec, bool auto, out int created)
        {
            var notes = new List<string>();
            created = 0;
            using (var tg = new TransactionGroup(doc, "MGL ББ: суурийн арматур"))
            {
                tg.Start();
                foreach (BbFootingGen.Footing f in foots)
                {
                    using (var t = new Transaction(doc, "MGL ББ: суурь " + f.Text))
                    {
                        try
                        {
                            t.Start();
                            FlowCommon.Swallow(t);
                            BbBeamRebarGen.Outcome o = BbFootingGen.Generate(doc, f, spec, auto);
                            notes.AddRange(o.Notes);
                            if (o.Created == 0) { t.RollBack(); continue; }
                            t.Commit();
                            created += o.Created;
                        }
                        catch (Exception ex) { if (t.HasStarted() && !t.HasEnded()) t.RollBack(); notes.Add(f.Text + ": алдаа — " + ex.Message.Split('\n')[0]); }
                    }
                }
                tg.Assimilate();
            }
            return string.Join(Environment.NewLine, notes);
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<BbFootingGen.Footing> foots = BbFootingGen.Find(doc, uidoc.Selection.GetElementIds());
            bool all = false;
            if (foots.Count == 0) { foots = BbFootingGen.Find(doc, null); all = true; }
            if (foots.Count == 0) { TaskDialog.Show("MGL ББ — Суурийн арматур", "Тусдаа суурь (Structural Foundation family) олдсонгүй."); return Result.Cancelled; }
            var dlg = new BbDialog("MGL ББ — Суурийн арматур", (all ? "Загварын бүх " : "Сонгосон ") + foots.Count + " тусдаа суурь / ростверкт доод тор (X саваа доор, Y саваа дээр), сонголтоор үзүүрийн хөл ба дээд тор. " +
                "Гараар арматурласан суурьт хүрэхгүй; өмнө энэ хэрэгслээр үүсгэснээ солино.", 560);
            var pick = dlg.Picker(foots.Select(f => f.Text + (f.Own > 0 ? " · өмнө үүсгэсэн " + f.Own : f.Existing > 0 ? " · гараар " + f.Existing + " (алгасна)" : "")), 180);
            pick.SelectAll();
            var auto = dlg.Check("Диаметрийг суурийн өндрөөс автоматаар", true, "h ≤ 600: Ø12, ≤ 1000: Ø14, түүнээс дээш Ø16 + дээд тор Ø12 @200.");
            var dx = dlg.Combo("X чигийн саваа Ø", Dias, 1);
            var sx = dlg.Combo("X чигийн алхам, мм", Steps, 3);
            var dy = dlg.Combo("Y чигийн саваа Ø", Dias, 1);
            var sy = dlg.Combo("Y чигийн алхам, мм", Steps, 3);
            var leg = dlg.Combo("Үзүүрийн дээш хөл, мм", Legs, 0);
            var top = dlg.Check("Дээд тор (Ø12 @200)", false);
            var prep = dlg.Check("Бэлтгэл бетонтой (доод үе 40 мм; үгүй бол 70 мм)", true);
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            var chosen = foots.Where((f, i) => pick.SelectedItems.Contains(pick.Items[i])).ToList();
            if (chosen.Count == 0) return Result.Cancelled;
            var ci = CultureInfo.InvariantCulture;
            var spec = new BbFootingSpec
            {
                DiaX = double.Parse(Dias[dx.SelectedIndex], ci), StepX = double.Parse(Steps[sx.SelectedIndex], ci), DiaY = double.Parse(Dias[dy.SelectedIndex], ci), StepY = double.Parse(Steps[sy.SelectedIndex], ci),
                Leg = leg.SelectedIndex <= 0 ? 0 : double.Parse(Legs[leg.SelectedIndex], ci), Top = top.IsChecked == true, CoverBottom = prep.IsChecked == true ? 40 : 70,
            };
            string notes = Execute(doc, chosen, spec, auto.IsChecked == true, out int created);
            if (created == 0 || FlowCommon.HasWarning(notes.Split('\n')) || notes.Contains("алгаслаа") || notes.Contains("бага") || notes.Contains("их"))
                TaskDialog.Show("MGL ББ — Суурийн арматур", "Үүсгэсэн олонлог: " + created + Environment.NewLine + notes);
            return Result.Succeeded;
        }
    }

    // ── 8. Заавар ────────────────────────────────────────────────────────────────
    internal static class GuideFlow
    {
        static string H(string s) { return System.Net.WebUtility.HtmlEncode(s ?? ""); }

        /// <summary>Ribbon-ы бүтэц + баталсан алтан дүрмээс зааврыг үүсгэнэ (үргэлж одоогийн хувилбартай таарна).</summary>
        public static string Html(IList<BbGoldenRule> golden)
        {
            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang='mn'><head><meta charset='utf-8'><title>MGL ББ Студи — заавар</title><style>" +
                "body{font-family:Segoe UI,Arial,sans-serif;max-width:980px;margin:24px auto;padding:0 16px;color:#1c2430;line-height:1.5}" +
                "h1{font-size:24px}h2{font-size:18px;margin-top:28px;padding:6px 10px;color:#fff;border-radius:4px}h3{font-size:15px;margin:16px 0 4px}" +
                "p{margin:4px 0 10px}table{border-collapse:collapse;width:100%;font-size:13px}td,th{border:1px solid #cfd6de;padding:4px 8px;text-align:left;vertical-align:top}" +
                "th{background:#eef2f6}.muted{color:#5b6672;font-size:13px}nav a{margin-right:12px}.ok{color:#1f6b3a}</style></head><body>");
            sb.Append("<h1>MGL ББ Студи — хэрэглэгчийн заавар</h1><p class='muted'>Хувилбар " + H(BbSnapScan.Version) + " · " + DateTime.Now.ToString("yyyy-MM-dd") +
                ". Товчнууд ribbon дээрх дарааллаар: загвар → LIRA → арматур → ажлын зураг → шүүлт → стандарт.</p><nav>");
            List<RibbonLayout.Panel> panels = RibbonLayout.Build();
            foreach (RibbonLayout.Panel p in panels) sb.Append("<a href='#" + H(p.Title) + "'>" + H(p.Title) + "</a>");
            sb.Append("<a href='#golden'>Алтан дүрэм</a><a href='#flow'>Ажлын дараалал</a></nav>");
            sb.Append("<h2 id='flow' style='background:#3a4654'>Ажлын дараалал</h2><ol>" +
                "<li><b>Загвар:</b> гишүүдэд тэмдэг (Mark) өгсөн байх — ижил огтлол, ижил арматуртай гишүүд нэг тэмдэгтэй.</li>" +
                "<li><b>Арматур:</b> LIRA-ийн даалгавраас эсвэл гараар бөглөж «Дамнуруу / Багана / Хана / Хучилт» товчоор үүсгэнэ.</li>" +
                "<li><b>Ажлын зураг:</b> «Ажлын зураг үүсгэх» — дэлгээс, огтлол, түүвэр, хуудас. «Хэвний зураг» — арматургүй байгуулалт.</li>" +
                "<li><b>Шалгалт:</b> «Зураг шалгах», «Мөргөлдөөн», «As тулгалт» — олдсон бүхэн «Асуудал – Шийдэл» Excel-д.</li>" +
                "<li><b>Өөрчлөлт:</b> арматур, гишүүн өөрчлөгдвөл «Хуучирсан зураг» аль хуудсыг дахин гаргахыг заана.</li>" +
                "<li><b>Тоо хэмжээ:</b> «Зарцуулалт» — жин, гулзайлтын хүснэгт, шилбэнээс тайрах схем.</li></ol>");
            foreach (RibbonLayout.Panel p in panels)
            {
                sb.Append("<h2 id='" + H(p.Title) + "' style='background:rgb(" + p.Color.R + "," + p.Color.G + "," + p.Color.B + ")'>" + H(p.Title) + "</h2>");
                foreach (RibbonLayout.Item it in p.Items)
                    foreach (RibbonLayout.Btn b in it.Buttons)
                        sb.Append("<h3>" + H(b.Short) + (it.Split ? " <span class='muted'>(" + H(it.SplitText) + " — доош нээгддэг)</span>" : "") + "</h3><p>" + H(b.Tip) + "</p>");
            }
            sb.Append("<h2 id='golden' style='background:#805c10'>Алтан дүрэм</h2><p class='muted'>«Баталсан» дүрэм түгжигдэж, шинээр сурахад өөрчлөгдөхгүй. Засах бол «Стандарт → Алтан дүрэм».</p>");
            var rules = (golden ?? new List<BbGoldenRule>()).ToList();
            if (rules.Count == 0) sb.Append("<p>Алтан дүрэм уншигдсангүй.</p>");
            foreach (var g in rules.GroupBy(r => r.Group))
            {
                sb.Append("<h3>" + H(g.Key) + "</h3><table><tr><th style='width:52%'>Дүрэм</th><th>Утга</th><th style='width:18%'>Төлөв</th></tr>");
                foreach (BbGoldenRule r in g)
                    sb.Append("<tr><td>" + H(r.Title) + "<br><span class='muted'>" + H(r.Key) + "</span></td><td>" + H(r.Value) + "</td><td>" + (r.Approved ? "<span class='ok'>Баталсан " + H(r.ApprovedAt) + "</span>" : "сурсан") + "</td></tr>");
                sb.Append("</table>");
            }
            sb.Append("<p class='muted'>Энэ хуудас «Заавар» товч дарах бүрд ribbon-ы тайлбар ба алтан дүрмээс шинээр үүснэ.</p></body></html>");
            return sb.ToString();
        }

        public static string Write(string path = null)
        {
            List<BbGoldenRule> rules = null;
            try { rules = BbGoldenRules.Load(BbStore.GoldenPath, BbStore.Golden(BbStore.LoadStandard(out string _))); } catch { }
            path = path ?? Path.Combine(Paths.Root, "guide.html");
            File.WriteAllText(path, Html(rules), new UTF8Encoding(true));
            return path;
        }

        public static Result Run(UIDocument uidoc)
        {
            FlowCommon.Open(Write());
            return Result.Succeeded;
        }
    }
}
