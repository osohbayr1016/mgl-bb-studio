using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>Урсгалуудын нийтлэг хэсэг: дүгнэлтийн цонх, Excel, анхааруулга залгих.</summary>
    internal static class FlowCommon
    {
        /// <summary>Мөрөнд анхааруулга байгаа эсэх (Revit устгасан, crop идэвхгүй, чадсангүй, олдсонгүй, алдаа, «!» …).</summary>
        public static bool HasWarning(IEnumerable<string> lines)
        {
            foreach (string l in lines ?? Enumerable.Empty<string>())
            {
                string x = (l ?? "").Trim();
                if (x.StartsWith("!", StringComparison.Ordinal) || x.StartsWith("⚠", StringComparison.Ordinal)) return true;
                foreach (string w in new[] { "устгасан", "crop идэвхгүй", "чадсангүй", "олдсонгүй", "алдаа", "бичигдсэнгүй", "бүтэлгүй" })
                    if (x.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        /// <summary>
        /// Дүнгийн цонх — хэрэглэгч 2026-11-20 («алдаа гараагүй бол энэ бичгийг харуулах хэрэггүй», «Бүгдэд адил»): шийдэх асуудал (Info-оос бусад),
        /// анхааруулгатай мөр эсвэл «0 …» (юу ч хийгдээгүй) үед л харуулна.
        /// </summary>
        public static void Summary(UIDocument uidoc, string title, string instruction, IEnumerable<string> lines, IList<BbIssue> issues)
        {
            int open0 = issues == null ? 0 : issues.Count(i => i.Severity != BbSeverity.Info);
            if (open0 == 0 && !HasWarning(lines) && !HasWarning(new[] { instruction }) && !(instruction ?? "").TrimStart().StartsWith("0 ", StringComparison.Ordinal)) return;
            Document doc = uidoc.Document;
            string path = BbStore.WriteIssues(doc, issues, out string err);
            var td = new TaskDialog("MGL ББ — " + title)
            {
                MainInstruction = instruction,
                MainContent = string.Join(Environment.NewLine, (lines ?? Enumerable.Empty<string>()).Take(14)),
            };
            int open = issues == null ? 0 : issues.Count(i => i.Severity != BbSeverity.Info);
            if (path != null)
            {
                td.FooterText = (open > 0 ? "Шийдэх асуудал " + open + " — " : "") + "«Асуудал – Шийдэл»: " + path + (err != null ? " (" + err + ")" : "");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "«Асуудал – Шийдэл» Excel нээх", "Инженер «Шийдэл / Төлөв» баганыг бөглөөд хөгжүүлэгчид илгээнэ.");
            }
            else if (err != null) td.FooterText = "Excel бичигдсэнгүй: " + err;
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Хаах");
            if (td.Show() == TaskDialogResult.CommandLink1 && path != null) Open(path);
        }

        public static void Open(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { TaskDialog.Show("MGL ББ", "Нээж чадсангүй: " + ex.Message + Environment.NewLine + path); }
        }

        /// <summary>
        /// «Зөвхөн тухайн харагдац» (хэрэглэгч 2026-11-25): идэвхтэй харагдац; хуудас идэвхтэй бол ганцаар сонгосон viewport-ын харагдац.
        /// Олон сонголт, хуудасны бүх харагдац, төслийн бүх харагдац руу ХЭЗЭЭ Ч тархахгүй.  Олдохгүй бол null.
        /// </summary>
        public static View CurrentViewOnly(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            View av = uidoc.ActiveView;
            if (av is ViewSheet)
            {
                var sel = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).ToList();
                if (sel.Count != 1 || !(sel[0] is Viewport vp)) return null;
                View inner = doc.GetElement(vp.ViewId) as View;
                return inner == null || inner.IsTemplate ? null : inner;
            }
            return av == null || av.IsTemplate ? null : av;
        }

        public static void Swallow(Transaction t)
        {
            FailureHandlingOptions fho = t.GetFailureHandlingOptions();
            fho.SetFailuresPreprocessor(new BbSwallowWarnings());
            t.SetFailureHandlingOptions(fho);
        }

        public static string Mm(double mm) { return (mm / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " м"; }

        /// <summary>Цонхонд «Зургийн загвар» сонголт (styles\*.json байвал) — өгөгдмөл нь сүүлд сонгосон; загвар байхгүй бол null.</summary>
        public static System.Windows.Controls.ComboBox StyleCombo(BbDialog dlg)
        {
            List<string> styles = BbStore.StyleNames();
            if (styles.Count == 0) return null;
            var names = new List<string> { BbStore.BaseStyle };
            names.AddRange(styles);
            return dlg.Combo("Зургийн загвар", names, Math.Max(0, names.IndexOf(BbStore.LastStyle)));
        }

        /// <summary>Цонхонд «Тохиргоо (option)» сонголт — өгөгдмөл нь энэ төсөлд идэвхтэй option.</summary>
        public static System.Windows.Controls.ComboBox OptionCombo(BbDialog dlg, Document doc, out BbOptionBook book)
        {
            book = BbStore.LoadOptions();
            var names = new List<string> { BbOptionBook.BaseName };
            names.AddRange(book.Options.Select(o => o.Name).OrderBy(n => n, StringComparer.CurrentCulture));
            return dlg.Combo("Тохиргоо (option)", names, names.IndexOf(book.ActiveFor(BbStore.ProjectKey(doc))));
        }

        /// <summary>Сурсан стандарт + сонгосон option.  Сонголт өөрчлөгдсөн бол түүнийг энэ төсөлд идэвхтэй болгож хадгална.</summary>
        public static BbStandard StandardFor(Document doc, BbOptionBook book, System.Windows.Controls.ComboBox box, out string src,
            System.Windows.Controls.ComboBox styleBox = null)
        {
            // Зургийн загвар (ЖИШЭЭ-2 / GATEWAY A …) сонгосон бол тэр стандартаар — алтан дүрэм түүний дээр хэвээр.
            string style = styleBox?.SelectedItem as string;
            if (styleBox != null) BbStore.LastStyle = style == BbStore.BaseStyle ? "" : style;
            BbStandard std = BbStore.LoadStyle(style, out src);
            string key = BbStore.ProjectKey(doc);
            string name = box?.SelectedItem as string ?? book.ActiveFor(key);
            if (book.ActiveFor(key) != (book.Find(name)?.Name ?? BbOptionBook.BaseName))
            {
                book.SetActive(key, name);
                try { BbStore.SaveOptions(book); } catch { }
            }
            std = book.Apply(std, key, out string used);
            src += " · option «" + used + "»";
            return std;
        }
    }

    internal sealed class MemberFilter : ISelectionFilter
    {
        public bool AllowElement(Element e)
        {
            long c = e?.Category?.Id.Value ?? 0;
            if (BbPlates.IsWallHost(e) || BbPlates.IsSlabHost(e)) return true;
            return e is FamilyInstance && (c == (long)BuiltInCategory.OST_StructuralFraming || c == (long)BuiltInCategory.OST_StructuralColumns);
        }

        public bool AllowReference(Reference r, XYZ p) { return false; }
    }
}

namespace MglBb.Learn
{
    using MglBb.Flows;

    /// <summary>«Стандарт сурах»: энэ төслийн дууссан ажлын зургаас (хуудсанд байрлуулсан дэлгээс/огтлол) стандартыг сурч хадгална.  Загварт юу ч бичихгүй.</summary>
    internal static class LearnFlow
    {
        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            // Сурахын суурь = standard.json өөрөө (алтан загвар биш) — сурсан утга алтан загвартай холилдож хадгалагдахгүй.
            BbStandard current = BbStore.LoadLearned(out string src);
            // Зөвхөн хэрэглэгчийн ЗААСАН харагдацаас сурна (ББ инженерийн шаардлага 2026-10-21) — Project Browser / хуудсан дээр сонгосныг урьдчилан чагтална.
            var sheetOf = new Dictionary<long, string>();
            foreach (Viewport vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
                if (doc.GetElement(vp.SheetId) is ViewSheet sh) sheetOf[vp.ViewId.Value] = sh.SheetNumber ?? "";
            List<View> views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .Where(v => !v.IsTemplate && (v.ViewType == ViewType.Detail || v.ViewType == ViewType.Section
                    || ((v.ViewType == ViewType.EngineeringPlan || v.ViewType == ViewType.FloorPlan) && sheetOf.ContainsKey(v.Id.Value))))
                .OrderBy(v => v.Name, StringComparer.CurrentCulture).ToList();
            HashSet<long> pre = PreSelectedViews(uidoc);
            views = views.Where(v => pre.Contains(v.Id.Value)).Concat(views.Where(v => !pre.Contains(v.Id.Value))).ToList();
            if (views.Count == 0)
            {
                TaskDialog.Show("MGL ББ — Стандарт сурах", "Энэ төсөлд сурах харагдац (Detail / Section) алга.");
                return Result.Cancelled;
            }

            var dlg = new BbDialog("MGL ББ — Стандарт сурах", "Зөвхөн доор СОНГОСОН харагдацаас компанийн стандартыг сурна (харагдацын төрөл, загвар, масштаб, crop, " +
                "огтлолын байрлал, хэмжээс/шошго/MRA-ийн зай, хуудасны байрлал).  Загварт ЮУ Ч өөрчлөгдөхгүй.", 640);
            dlg.Section("Харагдац (" + views.Count + ")");
            var lb = dlg.Picker(views.Select(v => v.Name + (sheetOf.TryGetValue(v.Id.Value, out string sn) ? "   · хуудас " + sn : "   · хуудасгүй")
                + (BbAnnoStore.IsGenerated(v) ? "   · MGL ББ үүсгэсэн" : "")), 360, search: true);
            for (int i = 0; i < views.Count && pre.Contains(views[i].Id.Value); i++) lb.SelectedItems.Add(lb.Items[i]);
            dlg.Note("«Хайх»-д нэрийн хэсгийг бичнэ (жишээ «ДН-1 S», «5-11») — хайлтыг сольсон ч өмнө сонгосон нь сонгогдсон хэвээр.  Ctrl / Shift дарж олныг сонгоно.  Project Browser эсвэл хуудсан дээр урьдчилан сонгосон харагдац энд сонгогдсон байна.  " +
                     "Сонгосон харагдац бүр жишээ болно — нэг ч хангалттай.");
            dlg.Note("Одоогийн стандарт: " + src);
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            var only = new HashSet<long>();
            foreach (object o in lb.SelectedItems) only.Add(views[lb.Items.IndexOf(o)].Id.Value);
            if (only.Count == 0)
            {
                TaskDialog.Show("MGL ББ — Стандарт сурах", "Харагдац сонгоогүй — стандарт өөрчлөгдсөнгүй.");
                return Result.Cancelled;
            }

            BbStandard learned = BbLearner.Learn(doc, current, 100000, out BbLearnReport rep, only);
            if (rep.ElevDump.Length > 0)
            {
                // Дамнурууны дэлгээсийн хэмжээс/шошгоны бүрэн хэмжилт — хөгжүүлэгч зургийн дүрмийг тодорхойлоход.
                string dump = Path.Combine(Paths.Root, "learn-elev-report.txt");
                try
                {
                    Directory.CreateDirectory(Paths.Root);
                    File.WriteAllText(dump, doc.Title + "  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + Environment.NewLine + rep.ElevDump,
                        new System.Text.UTF8Encoding(true));
                    rep.Notes.Add("Дэлгээсийн хэмжилтийн тайлан: " + dump);
                }
                catch (Exception ex) { rep.Notes.Add("Дэлгээсийн тайлан бичигдсэнгүй: " + ex.Message); }
            }
            var lines = new List<string>
            {
                "Шинжилсэн харагдац " + rep.ViewsScanned + ", танигдсан " + rep.Classified + " (" + string.Join(", ", rep.PerKind.Select(kv => kv.Key + " " + kv.Value)) + ")",
                "Сурсан тохиргоо " + rep.FieldsLearned + " · " + (rep.ElapsedMs / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " сек",
                "",
                "Дамнуруу: «" + learned.Beam.ElevViewType + "» 1:" + learned.Beam.ElevScale + ", огтлол 1:" + learned.Beam.SecScale + ", нэр «" + learned.Beam.ElevNamePattern + "»",
                "Дамнурууны огтлолын шошго: " + RoleSummary(learned.Beam),
                "Туслах дамнуруу: «" + learned.BeamAux.ElevViewType + "»",
                "Багана: «" + learned.Column.ElevViewType + "» 1:" + learned.Column.ElevScale + ", огтлол 1:" + learned.Column.SecScale,
                "Хана: «" + learned.Plate.WallRebarViewType + "», MRA «" + learned.Plate.WallMraType + "»",
                "Хучилт: «" + learned.Plate.SlabBottomViewType + "» 1:" + learned.Plate.SlabScale + ", MRA «" + learned.Plate.SlabMraType + "»",
                "Рамын байгуулалт: «" + learned.Plate.FrameViewType + "» 1:" + learned.Plate.FrameScale + ", нэр «" + learned.Plate.FrameName + "», марк «" + learned.Plate.FrameColumnTagType + "» / «" + learned.Plate.FrameBeamTagType + "»",
                "Хуудас: «" + learned.Sheet.TitleBlock + "», цуврал " + learned.Sheet.ColumnSheetPrefix + " / " + learned.Sheet.BeamSheetPrefix + " / " + learned.Sheet.WallSheetPrefix + " / " + learned.Sheet.SlabSheetPrefix,
            };
            lines.AddRange(rep.Notes.Take(5));
            if (rep.Classified == 0)
            {
                FlowCommon.Summary(uidoc, "Стандарт сурах", "Сонгосон харагдацаас дамнуруу / багана / хана / хучилтын зураг танигдсангүй — стандарт өөрчлөгдсөнгүй.", lines, rep.Issues);
                return Result.Cancelled;
            }
            var save = new TaskDialog("MGL ББ — Стандарт сурах")
            {
                MainInstruction = "Стандарт сурлаа — хадгалах уу?",
                MainContent = string.Join(Environment.NewLine, lines),
                CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                FooterText = "Өмнөх стандарт standard.prev.json болж нөөцлөгдөнө.",
            };
            if (save.Show() != TaskDialogResult.Yes) return Result.Cancelled;
            BbStore.SaveStandard(learned);
            FlowCommon.Summary(uidoc, "Стандарт сурах", "Стандарт хадгалагдлаа.", new[] { BbStore.StandardPath }, rep.Issues);
            return Result.Succeeded;
        }

        /// <summary>«дээд зүүн 12/+5 · доод зүүн 10/+8 · …» (тал, гаднах зай / босоо зай, цаасан мм); сураагүй үүрэг = «—».</summary>
        internal static string RoleSummary(BbMemberStandard ms)
        {
            var parts = new List<string>();
            foreach (BbBarRole r in new[] { BbBarRole.Top, BbBarRole.Bottom, BbBarRole.Side, BbBarRole.Stirrup })
            {
                ms.RoleTag(r, out string side, out double dx, out double dy);
                string name = r == BbBarRole.Top ? "дээд" : r == BbBarRole.Bottom ? "доод" : r == BbBarRole.Side ? "бөөр" : "хомут";
                parts.Add(name + " " + (string.IsNullOrEmpty(side) ? "—"
                    : (side == BbTagRoles.Right ? "баруун " : "зүүн ") + dx.ToString("0.#", CultureInfo.InvariantCulture) + "/" + (dy >= 0 ? "+" : "") + dy.ToString("0.#", CultureInfo.InvariantCulture)));
            }
            return string.Join(" · ", parts) + " мм";
        }

        /// <summary>Одоо сонгогдсон харагдац: Project Browser-ийн харагдац, хуудсан дээрх viewport, сонгосон хуудасны бүх харагдац.</summary>
        private static HashSet<long> PreSelectedViews(UIDocument uidoc)
        {
            var res = new HashSet<long>();
            Document doc = uidoc.Document;
            foreach (ElementId id in uidoc.Selection.GetElementIds())
            {
                Element e = doc.GetElement(id);
                if (e is ViewSheet sh) foreach (ElementId vp in sh.GetAllViewports()) { if (doc.GetElement(vp) is Viewport p) res.Add(p.ViewId.Value); }
                else if (e is View v) res.Add(v.Id.Value);
                else if (e is Viewport vpt) res.Add(vpt.ViewId.Value);
            }
            return res;
        }
    }
}

namespace MglBb.Generate
{
    using MglBb.Flows;

    /// <summary>
    /// «Ажлын зураг гаргах»: сонгосон дамнуруу (гинжээр) / баганы (давхруудаар) арматураас стандартаар дэлгээс + огтлол үүсгэж, тэмдэглэнэ.
    /// Бүгд НЭГ TransactionGroup → нэг Ctrl+Z.
    /// </summary>
    internal static class GenerateFlow
    {
        internal sealed class Item
        {
            public string Mark, Text;
            public BbBeamChain Beam;
            public BbColumnStack Column;
            public BbWallStack Wall;
            public BbSlabLevel Slab;
            public BbFrameLevel Frame;

            public BbMemberKind Kind
            {
                get
                {
                    if (Column != null) return BbMemberKind.Column;
                    if (Wall != null) return BbMemberKind.Wall;
                    if (Slab != null) return BbMemberKind.Slab;
                    if (Frame != null) return BbMemberKind.Frame;
                    return Beam != null && Beam.Aux ? BbMemberKind.BeamAux : BbMemberKind.Beam;
                }
            }
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            // Рамын байгуулалт, хучилтын хэвний байгуулалт — тусдаа «Хэвний зураг» товч (FormworkFlow, хэрэглэгч 2026-11-20).
            List<Element> picked = Pick(uidoc);
            if (picked == null) return Result.Cancelled;
            BbStandard std = BbStore.LoadStandard(out string src);

            int dirWas = GridDirection.Load();
            List<Item> items = BuildItems(doc, picked, dirWas);
            if (items.Count == 0)
            {
                TaskDialog.Show("MGL ББ — Ажлын зураг үүсгэх", "Дамнуруу / багана / хана / хучилт сонгоогүй.  Рамын болон хэвний байгуулалтыг «Хэвний зураг» товчоор үүсгэнэ.");
                return Result.Cancelled;
            }

            var dlg = new BbDialog("MGL ББ — Ажлын зураг үүсгэх", "Сонгосон гишүүдийн загварчилсан арматураас компанийн стандартаар арматурын зураг үүсгэнэ.  Рамын / хэвний байгуулалт — «Хэвний зураг» товч.");
            dlg.Section("Гишүүд (" + items.Count + ")");
            dlg.List(items.Select(i => i.Text), Math.Min(110, 26 + 18 * items.Count));
            dlg.Section("Юу үүсгэх");
            var cElev = dlg.Check("Дэлгээс (арматурчлал)", true);
            var cSec = dlg.Check("Огтлол", true);
            var cAnn = dlg.Check("Стандартаар тэмдэглэх (хэмжээс, шошго, MRA)", true);
            var cSheet = dlg.Check("Хуудсанд байрлуулах (A2, дэлгээс дээр, огтлол доор)", true, "Дугаар — компанийн цувралын дараагийн чөлөөт дугаар (дамнуруу 5-, багана 4-).");
            var cSched = dlg.Check("Түүврийг хувилж хуудсанд байрлуулах (арматур, бетон)", true, "Энэ төслийн өөр гишүүний түүврийг хуулж, нэр болон шүүлтүүрийн тэмдгийг солино.");
            var dirBox = items.Any(i => i.Beam != null)
                ? dlg.Combo("Дамнурууны дэлгээсийн чиглэл", new[] { "Тэнхлэг өсөх эрэмбээр (FX1 → FX4, А → Б)", "Тэнхлэг буурах эрэмбээр (FX4 → FX1, Б → А)" }, dirWas < 0 ? 1 : 0)
                : null;
            var styleBox = FlowCommon.StyleCombo(dlg);
            var optBox = FlowCommon.OptionCombo(dlg, doc, out BbOptionBook book);

            // Ховор өөрчилдөг тохиргоо — эвхэгддэг хэсэгт (цонх урт болж «Эхлүүлэх» дэлгэцээс гардаг байв, 2026-10-28).
            dlg.Group("Огтлол, хуудас, тэмдэг — нэмэлт");
            var mode = dlg.Combo("Огтлолын байрлал", new[] { "Стандарт — тулгуур + дунд, давхардалгүй", "Алгасал бүрд (тулгуур + дунд)", "Зөвхөн дунд хэсэгт", "Зөвхөн тулгуурт" }, 0);
            var cBreaks = dlg.Check("Break line (огтлолын хучилт, дэлгээсийн дамнуруу / багана)", std.Beam.SecBreakLines || std.Beam.ElevBreakLines,
                "Crop-ын ирмэгийг дайрсан хучилт, дамнуруу, баганад «" + std.Beam.BreakFamily + "».");
            var cEndSym = dlg.Check("Арматурын төгсгөлийн тэмдэг (дэлгээс)", std.Beam.ElevEndSymbols,
                string.IsNullOrEmpty(std.Beam.ElevEndSymbolType) ? "Тэмдэг сураагүй — «Стандарт сурах»-аар тэмдэгтэй дэлгээсээс сурна." : "«" + std.Beam.ElevEndSymbolType + "» — сурсан дүрмээр.");
            List<string> tbs = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Select(s => s.FamilyName + " : " + s.Name).Distinct().OrderBy(s => s, StringComparer.CurrentCulture).ToList();
            System.Windows.Controls.ComboBox tbBox = tbs.Count > 0 ? dlg.Combo("Хуудасны хүрээ (title block)", tbs, Math.Max(0, tbs.IndexOf(std.Sheet.TitleBlock))) : null;
            var exist = dlg.Combo("Ижил нэртэй харагдац байвал", new[] { "Алгасах", "Шинээр (нэрийн ард дугаар)" }, 0);
            // Хэрэглэгч (2026-11-10): баганын хуудасны байрлал сонголттой — GATEWAY A (хамт) / Жишээ-1 (тусдаа).
            var colLayout = items.Any(i => i.Column != null)
                ? dlg.Combo("Баганын хуудас", new[] { "Давхар бүрийн дэлгээсийн хажууд огтлол (GATEWAY A)", "Дэлгээс, огтлол тусдаа хуудсанд (Жишээ-1)" },
                    string.Equals(std.Sheet.ColumnLayout, "separate", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                : null;
            dlg.EndGroup();

            // Бусад гишүүн / түвшин / тэнхлэгт хүрэх алхмууд — хэрэглэгч шийднэ (workshared-д бусдын элементийг засвал Revit sync нэхдэг, 2026-10-28).
            Choices ch = Choices.Load();
            var cColA = dlg.Check("Багана: давхар бүрээр дэлгээс, A блокийн хуудасны зохиомж", ch.ColumnPerStorey, "Арматуртай давхар бүрд нэг дэлгээс + огтлол, тэр бүлэглэлийн хэсгийн тодорхойлолт ба материалын түүвэртэй; нэг хуудсанд 4 хүртэл давхар (GATEWAY A 4-2).  Давтагдах давхрыг нэг дэлгээс төлөөлнө.");
            bool syncRisk = ch.ForeignMarks == "all" || ch.NeighbourMiddle || ch.Datums;
            dlg.Group("Бусад гишүүн, түвшин, тэнхлэг" + (doc.IsWorkshared && syncRisk ? "  —  ⚠ sync нэхэж болно" : ""));
            var cHideBars = dlg.Check("Бусад гишүүний арматурыг шинэ зурагт нуух", ch.HideForeignRebar, "Зөвхөн шинэ харагдацыг засна — sync нэхэхгүй.");
            var marks = dlg.Combo("Хамааралгүй огтлолын тэмдэг", new[]
            {
                "Шинэ дэлгээсэд нуух",
                "Шинэ дэлгээс + бусад гишүүний өмнөх дэлгээсэд нуух  ⚠ sync",
                "Нуухгүй",
            }, ch.ForeignMarks == "new" ? 0 : ch.ForeignMarks == "none" ? 2 : 1);
            var cNeighbour = items.Any(i => i.Wall != null || i.Slab != null)
                ? dlg.Check("Хөрш хана / хучилтын арматурыг «Middle» болгох  ⚠ sync", ch.NeighbourMiddle, "Тэр арматурын элементийг өөрөө засдаг.")
                : null;
            var cDatums = dlg.Check("Түвшин, тэнхлэгийн шугамыг зургийн хүрээнд тайрах  ⚠ sync", ch.Datums, "Тайралт, тэнхлэгийн толгой нь түвшин/тэнхлэгийн элемент дээр хадгалагддаг.");
            if (doc.IsWorkshared)
                dlg.Note("«⚠ sync» алхам бусдын эзэмшдэг элементийг засдаг тул Revit Synchronize / Reload Latest нэхэж болно — унтраавал нэхэх нь багасна.", false);
            dlg.EndGroup();

            dlg.Note("Стандарт: " + src);
            dlg.OkButton.ToolTip = "Явцын цонх нээгдэнэ — гишүүн бүрийн хооронд Revit чөлөөлөгдөх тул загвар дээр үргэлжлүүлэн ажиллаж болно.";
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            if (GenJobHost.Busy)
            {
                TaskDialog.Show("MGL ББ — Ажлын зураг үүсгэх", "Өмнөх ажлын зураг үүсгэлт дуусаагүй байна — явцын цонхноос дуусахыг хүлээх эсвэл «Зогсоох» дарна уу.");
                return Result.Cancelled;
            }
            // Зөөлөн хязгаар (хэрэглэгч 2026-11-27): дамнуруу 10, багана 5-аас олныг нэг дор сонговол анхааруулж асууна — хориглохгүй.
            List<string> over = BbGenLimits.Over(items.Count(i => i.Beam != null), items.Count(i => i.Column != null));
            if (over.Count > 0)
            {
                var lim = new TaskDialog("MGL ББ — Ажлын зураг үүсгэх")
                {
                    MainIcon = TaskDialogIcon.TaskDialogIconWarning,
                    MainInstruction = "Нэг удаад олон гишүүн сонгогдлоо",
                    MainContent = string.Join(Environment.NewLine, over) + Environment.NewLine + Environment.NewLine +
                        "Олон гишүүнийг нэг дор үүсгэхэд удна (компьютерийн хүчин чадлаас хамаарна)" +
                        (doc.IsWorkshared ? ", мөн workshare-д бусадтай зөрчилдөх хугацаа уртасна — эхлээд Synchronize хийхийг зөвлөнө." : ".") +
                        "  Явцын цонхноос хүссэн үедээ «Зогсоох» боломжтой; дууссан гишүүдийн зураг хэвээр үлдэнэ.",
                    AllowCancellation = true,
                    DefaultButton = TaskDialogResult.CommandLink2,
                };
                lim.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Бүгдийг үүсгэх");
                lim.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Болих", "Цөөн гишүүн сонгоод дахин эхлүүлнэ.");
                if (lim.Show() != TaskDialogResult.CommandLink1) return Result.Cancelled;
            }
            string tbPicked = tbBox != null && tbBox.SelectedIndex >= 0 ? tbs[tbBox.SelectedIndex] : null;
            if (dirBox != null)
            {
                int dir = dirBox.SelectedIndex == 1 ? -1 : 1;
                GridDirection.Save(dir);
                // Сонголт өөрчлөгдсөн бол гинжийг тэр чиглэлээр дахин (дэлгээс зүүнээс баруун тийш, огтлол S1 нь зүүн захад).
                if (dir != dirWas)
                    foreach (Item it in items.Where(i => i.Beam != null && i.Beam.Members.Count > 0))
                        it.Beam = BbGeom.BeamChain(doc, it.Beam.Members[0], gridOrder: dir) ?? it.Beam;
            }
            std = FlowCommon.StandardFor(doc, book, optBox, out src, styleBox);
            if (colLayout != null) std.Sheet.ColumnLayout = colLayout.SelectedIndex == 1 ? "separate" : "blocks";

            var opt = new BbGenOptions
            {
                Elevation = cElev.IsChecked == true,
                Sections = cSec.IsChecked == true,
                SectionMode = new[] { "auto", "all", "mid", "supports" }[Math.Max(0, mode.SelectedIndex)],
                // Хучилт: зөвхөн доод / дээд үеийн арматурчлал — хэвний байгуулалтыг «Хэвний зураг» хийнэ.
                SlabParts = "rebar",
                Existing = exist.SelectedIndex == 1 ? "new" : "skip",
                HideForeignRebar = cHideBars.IsChecked == true,
                ForeignMarks = new[] { "new", "all", "none" }[Math.Max(0, marks.SelectedIndex)],
                NeighbourMiddle = cNeighbour != null ? cNeighbour.IsChecked == true : ch.NeighbourMiddle,
                Datums = cDatums.IsChecked == true,
                ColumnPerStorey = cColA.IsChecked == true,
            };
            new Choices { HideForeignRebar = opt.HideForeignRebar, ForeignMarks = opt.ForeignMarks, NeighbourMiddle = opt.NeighbourMiddle, Datums = opt.Datums, ColumnPerStorey = opt.ColumnPerStorey }.Save();
            bool annotate = cAnn.IsChecked == true;
            bool onSheet = cSheet.IsChecked == true;
            if (tbPicked != null) std.Sheet.TitleBlock = tbPicked;
            // Хэрэглэгчийн сонголт: энэ ажилд break line / төгсгөлийн тэмдэг (стандартад хадгалахгүй — зөвхөн энэ удаа).
            foreach (BbMemberStandard ms in new[] { std.Beam, std.BeamAux, std.Column })
            {
                if (cBreaks.IsChecked != true) { ms.SecBreakLines = false; ms.ElevBreakLines = false; }
                if (cEndSym.IsChecked != true) ms.ElevEndSymbols = false;
            }
            if (!opt.Elevation && !opt.Sections) return Result.Cancelled;

            GenJobHost.Start(uidoc, new GenJob(doc, items, std, opt, annotate, onSheet, cSched.IsChecked == true), src);
            return Result.Succeeded;
        }

        /// <summary>Дамнурууны дэлгээсийн чиглэлийн сүүлийн сонголт (+1 өсөх, −1 буурах) — хэрэглэгчийн компьютерт, дараагийн удаа үүнээр нээгдэнэ.</summary>
        internal static class GridDirection
        {
            static string File { get { return System.IO.Path.Combine(Paths.Root, "elev-direction.txt"); } }

            public static int Load()
            {
                try { return System.IO.File.Exists(File) && System.IO.File.ReadAllText(File).Trim() == "-1" ? -1 : 1; }
                catch { return 1; }
            }

            public static void Save(int dir)
            {
                try { System.IO.File.WriteAllText(File, dir < 0 ? "-1" : "1"); }
                catch { }
            }
        }

        /// <summary>«Бусад гишүүн, түвшин, тэнхлэг»-ийн сүүлийн сонголт — хэрэглэгчийн компьютерт (key=value), дараагийн удаа үүнээр нээгдэнэ.</summary>
        internal sealed class Choices
        {
            public bool HideForeignRebar = true, NeighbourMiddle = true, Datums = true;
            /// <summary>Багана: давхар бүрээр дэлгээс + GATEWAY A-ийн хуудасны зохиомж (хэрэглэгч 2026-11-17).</summary>
            public bool ColumnPerStorey = true;
            public string ForeignMarks = "all";

            static string File { get { return System.IO.Path.Combine(Paths.Root, "gen-choices.txt"); } }

            public static Choices Load()
            {
                var c = new Choices();
                try
                {
                    if (!System.IO.File.Exists(File)) return c;
                    foreach (string line in System.IO.File.ReadAllLines(File))
                    {
                        int i = line.IndexOf('=');
                        if (i <= 0) continue;
                        string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                        if (k == "hideRebar") c.HideForeignRebar = v != "0";
                        else if (k == "neighbourMiddle") c.NeighbourMiddle = v != "0";
                        else if (k == "datums") c.Datums = v != "0";
                        else if (k == "colPerStorey") c.ColumnPerStorey = v != "0";
                        else if (k == "marks" && (v == "new" || v == "all" || v == "none")) c.ForeignMarks = v;
                    }
                }
                catch { }
                return c;
            }

            public void Save()
            {
                try
                {
                    System.IO.File.WriteAllLines(File, new[]
                    {
                        "hideRebar=" + (HideForeignRebar ? "1" : "0"),
                        "marks=" + ForeignMarks,
                        "neighbourMiddle=" + (NeighbourMiddle ? "1" : "0"),
                        "datums=" + (Datums ? "1" : "0"),
                        "colPerStorey=" + (ColumnPerStorey ? "1" : "0"),
                    });
                }
                catch { }
            }
        }

        internal static string FrameText(BbFrameLevel fl)
        {
            return fl.LevelText + " түвшний рамын байгуулалт — багана " + fl.Columns.Count + ", дамнуруу " + fl.Beams.Count + "   (" + fl.Level?.Name + ")";
        }

        /// <summary>Дууссан ажлын дүгнэлтийн мөрүүд (явцын цонх / TaskDialog).</summary>
        internal static List<string> SummaryLines(GenRun g, bool annotate, bool onSheet)
        {
            BbAnnoReport rep = g.Rep;
            var lines = new List<string>
            {
                "Дэлгээс " + g.Elevs + ", огтлол " + g.Secs + (g.Skipped > 0 ? " (ижил арматуртай " + g.Skipped + " огтлол алгассан)" : "") + (onSheet ? ", хуудас " + g.Sheets + (g.Schedules > 0 ? ", түүвэр " + g.Schedules : "") : ""),
            };
            if (annotate)
                lines.Add("Тэмдэглэгээ: огтлолын хэмжээс " + rep.SecDims + " (+арматурын гинж " + rep.BarChains + "), шошго " + (rep.SecTags + rep.ElevTags) + ", MRA " + rep.ElevMras + ", давхцал " + rep.ElevLaps + ", break line " + rep.Breaks);
            lines.Add("Хугацаа " + (g.Watch.ElapsedMilliseconds / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " сек");
            lines.Add("");
            lines.AddRange(g.Notes.Take(8));
            return lines;
        }

        internal static List<Item> BuildItems(Document doc, IEnumerable<Element> picked, int dir = 1)
        {
            var items = new List<Item>();
            var seen = new HashSet<long>();
            foreach (Element e in picked)
            {
                if (seen.Contains(e.Id.Value)) continue;
                if (e is Wall wall)
                {
                    BbWallStack ws = BbPlates.WallStack(doc, wall);
                    foreach (Wall m in ws.Members) seen.Add(m.Id.Value);
                    items.Add(new Item { Mark = ws.Mark, Wall = ws, Text = ws.Mark + " — хана, " + ws.Members.Count + " хэсэг, " + FlowCommon.Mm(BbGeom.ToMm(ws.S1 - ws.S0)) + " × " + FlowCommon.Mm(BbGeom.ToMm(ws.Top - ws.Bottom)) + ", арматур " + ws.RebarCount + (ws.RebarCount == 0 ? "  ⚠ арматургүй" : "") });
                    continue;
                }
                if (e is Floor floor)
                {
                    BbSlabLevel sl = BbPlates.SlabOf(doc, floor);
                    foreach (Floor m in sl.Floors) seen.Add(m.Id.Value);
                    seen.Add(floor.Id.Value);
                    if (sl.SlabMark.Length == 0 && items.Any(x => x.Slab != null && x.Slab.SlabMark.Length == 0 && x.Slab.Level?.Id == sl.Level?.Id)) continue;
                    items.Add(new Item { Mark = sl.Title, Slab = sl, Text = (sl.SlabMark.Length > 0 ? "«" + sl.SlabMark + "» хучилт — " : sl.LevelText + " түвшний хучилт — ") + sl.Floors.Count + " хавтан, арматур " + sl.RebarCount + (sl.RebarCount == 0 ? "  ⚠ арматургүй" : "") });
                    continue;
                }
                if (!(e is FamilyInstance fi)) continue;
                if (fi.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns)
                {
                    BbColumnStack st = BbColumns.Stack(doc, fi);
                    foreach (FamilyInstance m in st.Members) seen.Add(m.Id.Value);
                    items.Add(new Item { Mark = st.Mark, Column = st, Text = Label(st.Mark, fi) + " — багана, " + st.Members.Count + " давхар, " + FlowCommon.Mm(BbGeom.ToMm(st.Top - st.Bottom)) + ", арматур " + st.RebarCount + (st.RebarCount == 0 ? "  ⚠ арматургүй" : "") });
                }
                else
                {
                    BbBeamChain ch = BbGeom.BeamChain(doc, fi, gridOrder: dir);
                    foreach (FamilyInstance m in ch.Members) seen.Add(m.Id.Value);
                    items.Add(new Item { Mark = ch.Mark, Beam = ch, Text = Label(ch.Mark, fi) + " — " + (ch.Aux ? "туслах дамнуруу" : "дамнуруу") + ", " + ch.Members.Count + " элемент, " + FlowCommon.Mm(BbGeom.ToMm(ch.S1 - ch.S0)) + ", тулгуур " + ch.Supports.Count + ", арматур " + ch.RebarCount + (ch.RebarCount == 0 ? "  ⚠ арматургүй" : "") });
                }
            }

            return items;
        }

        internal sealed class GenRun
        {
            public readonly List<BbIssue> Issues = new List<BbIssue>();
            public readonly List<string> Notes = new List<string>();
            public readonly BbAnnoReport Rep = new BbAnnoReport();
            public int Elevs, Secs, Skipped, Sheets, Schedules;
            public View First;
            public readonly List<ViewSheet> CreatedSheets = new List<ViewSheet>();
            public Stopwatch Watch;

            /// <summary>Гишүүн эхлэхийн өмнөх тоолуур — буцаасан гишүүний устсан харагдац / хуудсыг тоолохгүй, жагсаалтад үлдээхгүй (<see cref="Restore"/>).</summary>
            public object[] Snap() { return new object[] { Elevs, Secs, Skipped, Sheets, Schedules, First, CreatedSheets.Count }; }

            public void Restore(object[] s)
            {
                Elevs = (int)s[0]; Secs = (int)s[1]; Skipped = (int)s[2]; Sheets = (int)s[3]; Schedules = (int)s[4]; First = (View)s[5];
                int c0 = (int)s[6];
                if (CreatedSheets.Count > c0) CreatedSheets.RemoveRange(c0, CreatedSheets.Count - c0);
                // Өмнөх гишүүдийн хуудсыг ч (нөхцөлөөр устгагдсан) жагсаалтаас — устсан объект руу хандвал Revit шиднэ.
                CreatedSheets.RemoveAll(x => x == null || !x.IsValidObject);
                if (First != null && !First.IsValidObject) First = null;
            }
        }

        /// <summary>
        /// Туршилт (gate «flow:…;fault=&lt;тэмдэг&gt;:&lt;алхам&gt;»): тэр гишүүний тэр алхамд (create / annotate / tidy / sheets / view) зориуд алдаа шиднэ —
        /// буцаалт зөвхөн тэр гишүүнд (эсвэл харагдацад) хязгаарлагдаж, бусдын ажил, байсан зураг хөндөгдөхгүйг шалгана.  Ажил дээр үргэлж null.
        /// </summary>
        internal static string FaultForTest;

        internal static void Fault(string mark, string stage)
        {
            if (IsFault(mark, stage)) throw new InvalidOperationException("туршилтын алдаа (" + mark + ":" + stage + ")");
        }

        internal static bool IsFault(string mark, string stage)
        {
            return FaultForTest != null && FaultForTest.Split(',').Any(x => x.Trim() == (mark ?? "") + ":" + stage);
        }

        /// <summary>Цонхгүй гүйцэтгэл (gate-ээр ч туршигдана): НЭГ TransactionGroup — үүсгэх → тэмдэглэх → хуудас.</summary>
        internal static GenRun Execute(Document doc, IList<Item> items, BbStandard std, BbGenOptions opt, bool annotate, bool onSheet, bool schedules = true)
        {
            // Далд баганыг (Г / Т / + огтлол) дахин таних — хуудас, дэлгээсийн нэр «ДАЛД БАГАНА …».
            BbHiddenColRebarGen.ResetHiddenMarks();
            BbSheets.HiddenDoc = doc;
            var job = new GenJob(doc, items, std, opt, annotate, onSheet, schedules);
            using (var tg = new TransactionGroup(doc, "MGL ББ: ажлын зураг"))
            {
                tg.Start();
                try
                {
                    // Гишүүн бүр өөрийн дэд бүлэгт: алдаа гарвал ЗӨВХӨН тэр гишүүн буцна, бусад нь үргэлжилнэ (хэрэглэгч 2026-11-24: элемент бүр тусдаа —
                    // жижиг эвдрэл бусдыг зогсоохгүй, элементийн бүртгэлээс олдоно).  Өмнө нь нэг гишүүний алдаа бүх ажлыг буцаадаг байв.
                    foreach (Item it in items)
                    {
                        ElementDrawing d = ElementDrawing.For(it);
                        object[] snap = job.Progress.Snap();
                        using (var sub = new TransactionGroup(doc, "MGL ББ: ажлын зураг " + it.Mark))
                        {
                            sub.Start();
                            try { job.RunItem(it); sub.Assimilate(); }
                            catch (Exception ex)
                            {
                                if (sub.HasStarted() && !sub.HasEnded()) sub.RollBack();
                                // Буцсан гишүүний харагдац / хуудсыг тоолуур, жагсаалтаас (арын горим GenJobHost-той адил).
                                job.Progress.Restore(snap);
                                string msg = ex.Message.Split((char)10)[0];
                                job.Progress.Notes.Add(it.Mark + ": ажлын зураг бүтсэнгүй — буцаав (" + msg + ").");
                                job.Progress.Issues.Add(new BbIssue { Severity = BbSeverity.Error, Tool = "Ажлын зураг үүсгэх", Member = it.Mark, Problem = BbElements.Title(d.Element) + "ийн зураг бүтсэнгүй: " + msg, Proposal = "drawing-log\\" + d.Element + ".log-оос дэлгэрэнгүйг харж засна." });
                                ElementDrawing.Log(d.Element, it.Mark + " — БҮТЭЛГҮЙ: " + ex.GetType().Name + ": " + msg + " @ " + (ex.StackTrace ?? "").Split((char)10).FirstOrDefault()?.Trim());
                                continue;
                            }
                        }
                        ElementDrawing.Log(d.Element, it.Mark + " — болсон");
                    }
                    tg.Assimilate();
                }
                catch
                {
                    if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack();
                    throw;
                }
            }
            return job.Finish();
        }

        /// <summary>
        /// Ажлын зургийн гүйцэтгэгч — гишүүн бүрийг (<see cref="RunItem"/>) тусад нь ажиллуулж болно: <see cref="Execute"/> бүгдийг нэг дор, арын
        /// горим (<see cref="GenJobHost"/>) гишүүн бүрийг өөрийн ExternalEvent-д (хооронд нь хэрэглэгч Revit-д ажиллана).  Transaction-гүй үед дуудна.
        /// </summary>
        internal sealed class GenJob
        {
            public readonly Document Doc;
            public readonly IList<Item> Items;
            private readonly BbStandard _std;
            private readonly BbGenOptions _opt;
            private readonly bool _annotate, _onSheet, _schedules;
            private readonly GenRun _g = new GenRun { Watch = Stopwatch.StartNew() };
            private readonly Dictionary<BbMemberKind, List<BbSchedules.Role>> _roleCache = new Dictionary<BbMemberKind, List<BbSchedules.Role>>();
            private readonly Dictionary<long, string> _roles = new Dictionary<long, string>();
            private bool _finished;
            public readonly List<string> PreNotes = new List<string>();

            public GenJob(Document doc, IList<Item> items, BbStandard std, BbGenOptions opt, bool annotate, bool onSheet, bool schedules)
            {
                // Муфтны тэмдгийн анхны үүсгэмлийг батлагдсан family-аар (EditFamily бүлэг дотор ажилладаггүй тул ажил эхлэхээс өмнө).
                try { BbCouplerFamily.Upgrade(doc, PreNotes); } catch { }
                Doc = doc; Items = items; _std = std; _opt = opt; _annotate = annotate; _onSheet = onSheet; _schedules = schedules;
                // Үүсгэлтийн өмнөх шошгонууд — давхцал засахад эдгээрт (инженерийн, өмнөх ажлын) хүрэхгүй.
                if (onSheet && (std?.Sheet?.OverlapAutoFix ?? true)) _tagsBefore = RevitSide.BbSheetOverlap.TagIds(doc);
            }

            private readonly HashSet<long> _tagsBefore;

            public GenRun Progress { get { return _g; } }
            public bool OnSheet { get { return _onSheet; } }
            public bool Annotate { get { return _annotate; } }

            /// <summary>
            /// Нэг гишүүн — элементийн өөрийн зургийн ангиар (Flows\Drawing\<Элемент>Drawing.cs: үүсгэх → тэмдэглэх → цэгцлэх → хуудас).
            /// Алдаа гарвал шиднэ — дуудагч тэр гишүүнийг л буцаана.
            /// </summary>
            public void RunItem(Item it)
            {
                var ctx = new DrawCtx
                {
                    Doc = Doc, Std = _std, Opt = _opt, Annotate = _annotate, OnSheet = _onSheet, Schedules = _schedules, G = _g, RoleCache = _roleCache, Roles = _roles,
                };
                ElementDrawing.For(it).Run(ctx, it);
            }

            /// <summary>Тэмдэглэгээний тайлангийн асуудал/тэмдэглэлийг нэгтгэнэ (нэг удаа).</summary>
            public GenRun Finish()
            {
                if (!_finished)
                {
                    _finished = true;
                    _g.Issues.AddRange(_g.Rep.Issues);
                    _g.Notes.AddRange(_g.Rep.Notes);
                    _g.Notes.AddRange(PreNotes);
                    // Үүссэн хуудсуудын тэмдэглэгээний давхцал → «Асуудал – Шийдэл» (2026-11-25).  Загварт юу ч үлдээхгүй; алдаа нь ажлын дүнг эвдэхгүй.
                    if (_onSheet && Doc.IsValidObject && !Doc.IsModifiable && _g.CreatedSheets.Count > 0)
                    {
                        try
                        {
                            var sw = Stopwatch.StartNew();
                            var sheets = _g.CreatedSheets.Where(x => x != null && x.IsValidObject).ToList();
                            var rs = RevitSide.BbSheetOverlap.Check(Doc, sheets);
                            int found = rs.Sum(r => r.Clashes.Count), moved = 0;
                            long tCheck = sw.ElapsedMilliseconds;
                            // Энэ удаагийн шошгыг зөөж салгаад (≤6 мм) дахин шалгана — үлдсэн нь л асуудалд (хэрэглэгч 2026-11-25 «эхэл»).
                            if (found > 0 && _tagsBefore != null && (_std?.Sheet?.OverlapAutoFix ?? true))
                            {
                                try { moved = RevitSide.BbSheetOverlap.Fix(Doc, rs, _tagsBefore, _g.Notes); }
                                catch (Exception ex) { _g.Notes.Add("Давхцсан шошго зөөх — " + ex.Message.Split((char)10)[0]); }
                            }
                            int n = RevitSide.BbSheetOverlap.ToIssues(rs, _g.Issues);
                            _g.Notes.Add("Давхцал шалгах: " + rs.Count + " харагдац, давхцал " + found + (moved > 0 ? ", " + moved + " шошго зөөв → үлдсэн " + n : "") +
                                " · шалгах " + tCheck + " ms, нийт " + sw.ElapsedMilliseconds + " ms.");
                        }
                        catch (Exception ex) { _g.Notes.Add("Давхцал шалгах — " + ex.Message.Split((char)10)[0]); }
                    }
                    // Гаргасан тэмдгүүдийн гишүүн + арматурын төлөвийг бүртгэнэ — «Хуучирсан зураг» (2026-11-25).  Загварт юу ч бичихгүй (файл).
                    if (_onSheet && Doc.IsValidObject) MglBb.Flows.StaleFlow.AfterGenerate(Doc, Items.Select(i => i.Mark), _g.Notes);
                }
                return _g;
            }
        }

        /// <summary>
        /// Гишүүний түүврийг (цувралын жишээнээс хувилж) хуудасны баруун талд; багтахгүй бол тусдаа «… ТҮҮВЭР» хуудас (буцаана).  Нээлттэй Transaction дотор.
        /// </summary>
        internal static ViewSheet PlaceSchedules(Document doc, string mark, BbMemberKind kind, ViewSheet sheet, BbStandard std,
            Dictionary<BbMemberKind, List<BbSchedules.Role>> cache, List<BbIssue> issues, List<string> notes, ref int count, List<ViewSheet> moreSheets = null)
        {
            List<ViewSchedule> list = MemberSchedules(doc, mark, kind, std, cache, issues, notes);
            if (list == null || list.Count == 0) return null;
            return PlaceSchedulesList(doc, mark, kind, sheet, std, list, issues, notes, ref count, moreSheets);
        }

        /// <summary>Гишүүний түүврүүд (цувралын жишээнээс хувилсан / байгаа) — байрлуулахгүй.  Нээлттэй Transaction дотор.</summary>
        internal static List<ViewSchedule> MemberSchedules(Document doc, string mark, BbMemberKind kind, BbStandard std,
            Dictionary<BbMemberKind, List<BbSchedules.Role>> cache, List<BbIssue> issues, List<string> notes)
        {
            if (!cache.TryGetValue(kind, out List<BbSchedules.Role> roles))
            {
                BuiltInCategory cat = kind == BbMemberKind.Column ? BuiltInCategory.OST_StructuralColumns : kind == BbMemberKind.Wall ? BuiltInCategory.OST_Walls : BuiltInCategory.OST_StructuralFraming;
                var marks = new FilteredElementCollector(doc).OfCategory(cat).WhereElementIsNotElementType().Select(BbGeom.Mark).Where(m => m.Length > 0).Distinct().ToList();
                roles = BbSchedules.Roles(doc, BbSheets.Prefix(std.Sheet, kind), marks);
                // Заавал үүсгэх түүвэр (арматур, бетон, нэгдсэн, хэсгийн тодорхойлолт) цувралын хуудсанд алга бол төслийн бүх түүврээс.
                var have = new HashSet<string>(roles.Select(x => x.Pattern), StringComparer.Ordinal);
                // Зөвхөн байхгүй ТӨРЛИЙН (201 арматур, 204 бетон …) — хувилбар бүрийг биш (ЖИШЭЭ-2 ДН-4-т «, 26», «, 29», «/variable/» … 29 түүвэр болж байв).
                var fams = new HashSet<string>(roles.Select(x => BbSchedules.Family(x.Pattern)), StringComparer.OrdinalIgnoreCase);
                roles.AddRange(BbSchedules.OnePerFamily(BbSchedules.RolesAnywhere(doc, marks)
                    .Where(x => BbCompanyRules.IsRequiredSchedule(x.Pattern) && have.Add(x.Pattern) && !fams.Contains(BbSchedules.Family(x.Pattern))
                           // Дамнуруу / баганад зөвхөн рамын («…ББ.РАМ…») түүвэр — «601…» (хучилт / хана) орж ирж байв.
                           && (kind == BbMemberKind.Wall || x.Pattern.IndexOf("РАМ", StringComparison.OrdinalIgnoreCase) >= 0))));
                if (roles.Count == 0)
                {
                    // Төсөлд гишүүний түүврийн загвар алга (GATEWAY C) — «Түүврийн сан»-гаас (GATEWAY A СУРАЛЦ) оруулна.
                    List<string> lib = BbScheduleLibrary.Import(doc, notes);
                    if (lib.Count > 0)
                        roles = BbSchedules.RolesAnywhere(doc, marks.Concat(lib).ToList())
                            .Where(x => lib.Contains(x.TemplateMark) && x.Pattern.Contains("ББ.") && (kind == BbMemberKind.Column) == x.TemplateMark.StartsWith("Б", StringComparison.Ordinal)).ToList();
                }
                cache[kind] = roles;
                if (roles.Count == 0)
                    issues.Add(new BbIssue
                    {
                        Tool = "Хуудсанд байрлуулах", Severity = BbSeverity.Info, Member = BbStandard.KindName(kind),
                        Problem = BbStandard.KindName(kind) + "-ны хуудсанд байрласан гишүүний түүвэр (тэмдэгтэй, шүүлтүүрт нь тэмдэгтэй) энэ төсөлд олдсонгүй — түүвэр хувилсангүй.",
                        Proposal = "Нэг гишүүний түүврийг (арматур, бетон) гараар хийж хуудсанд байрлуулбал дараагийнхыг автоматаар хувилна.",
                        Key = "sched|roles|" + kind,
                    });
            }
            if (roles.Count == 0) return null;
            return BbSchedules.ForMember(doc, mark, roles, issues, notes, preferPlaced: kind == BbMemberKind.Beam || kind == BbMemberKind.BeamAux);
        }

        /// <summary>Өгсөн түүврүүдийг зурагтай хуудсанд (багтаагүйг «… ТҮҮВЭР» хуудсанд) — <see cref="PlaceSchedules"/>-ийн байрлуулах хэсэг.</summary>
        internal static ViewSheet PlaceSchedulesList(Document doc, string mark, BbMemberKind kind, ViewSheet sheet, BbStandard std, List<ViewSchedule> list,
            List<BbIssue> issues, List<string> notes, ref int count, List<ViewSheet> moreSheets = null)
        {
            // Багтсаныг зурагтай хуудсанд үлдээнэ (GATEWAY A: АРМАТУР, БЕТОН зурагтай хамт), багтаагүйг л дараагийн хуудсанд.
            if (BbSchedules.PlaceOn(doc, sheet, list, out int n, out List<ViewSchedule> rest, std.Sheet, true)) { count += n; return null; }
            // «АРМАТУР» түүвэр зурагтай хуудсанд багтаагүй бол «НЭГДСЭН», «БЕТОН» (нэг мөрийн дүн) түүнийг ДАГАНА — өмнө нь тэд зурагтай хуудасны
            // баруун дээд буланд дангаараа үлдэж байв (ЖИШЭЭ-1 4-28: дүнгийн мөрүүд арматурын түүврийн сүүлчийн хэсгийн яг доор; 2026-11-11).
            var follow = new List<ViewSchedule>();
            ViewSchedule mainSched = rest.FirstOrDefault(v => BbSchedules.StackOrder(v.Name) == 0);
            if (mainSched != null)
            {
                foreach (ViewSchedule f in list.Where(v => !rest.Contains(v) && (BbSchedules.StackOrder(v.Name) == 1 || BbSchedules.StackOrder(v.Name) == 2)).ToList())
                {
                    foreach (ScheduleSheetInstance q in new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>()
                                 .Where(q => q.ScheduleId == f.Id).ToList())
                    {
                        try { doc.Delete(q.Id); n--; } catch { }
                    }
                    follow.Add(f);
                }
                follow.AddRange(rest.Where(v => BbSchedules.StackOrder(v.Name) == 1 || BbSchedules.StackOrder(v.Name) == 2));
                rest = rest.Where(v => !follow.Contains(v)).ToList();
            }
            count += n;
            if (n > 0 || follow.Count > 0) list = rest;
            ViewSheet extra = BbSheets.ScheduleSheet(doc, mark, kind, std, issues);
            if (extra == null) return null;
            // Багтсаныг шууд; хуудаснаас ӨНДӨР түүврийг (18–27 давхрын баганын «АРМАТУР», «НЭГДСЭН») хэсэгчлэн хувааж зэрэгцүүлнэ.
            BbSchedules.PlaceOn(doc, extra, list, out n, out List<ViewSchedule> tall, std.Sheet, true);
            var failed = new List<ViewSchedule>();
            ViewSheet mainHome = mainSched != null && !tall.Contains(mainSched) ? extra : null;
            foreach (ViewSchedule vs in tall)
            {
                if (BbSchedules.PlaceSplit(doc, extra, vs, std.Sheet, notes)) { n++; if (vs == mainSched) mainHome = extra; continue; }
                // Энэ хуудсанд зай үлдээгүй — түүврийн ДАРААГИЙН хуудсанд.
                ViewSheet more = BbSheets.ScheduleSheet(doc, mark, kind, std, issues);
                if (more != null && BbSchedules.PlaceSplit(doc, more, vs, std.Sheet, notes)) { n++; moreSheets?.Add(more); if (vs == mainSched) mainHome = more; continue; }
                if (more != null) { try { doc.Delete(more.Id); } catch { } }
                failed.Add(vs);
            }
            if (follow.Count > 0)
            {
                List<ViewSchedule> left = mainHome != null ? BbSchedules.PlaceUnder(doc, mainHome, mainSched, follow, std.Sheet) : follow;
                n += follow.Count - left.Count;
                if (left.Count > 0)
                {
                    BbSchedules.PlaceOn(doc, mainHome ?? extra, left, out int n2, out List<ViewSchedule> lost, std.Sheet, true);
                    n += n2;
                    failed.AddRange(lost);
                }
            }
            if (failed.Count > 0)
                issues.Add(new BbIssue
                {
                    Tool = "Хуудсанд байрлуулах", Severity = BbSeverity.Warning, Member = mark,
                    Problem = "Түүвэр (" + string.Join(", ", failed.Select(x => "«" + x.Name + "»")) + ") хувааж ч хуудсанд багтсангүй — байрлуулсангүй.",
                    Proposal = "Түүврийг Revit-ийн «Split Schedule»-ээр хувааж өөр хуудсанд гараар байрлуулах.",
                    Key = "sched-tall|" + mark,
                });
            if (n == 0)
            {
                // Юу ч байрлаагүй — хоосон хуудас үлдээхгүй.
                try { doc.Delete(extra.Id); } catch { }
                return null;
            }
            count += n;
            notes.Add(mark + ": түүвэр зурагтай хуудсанд багтсангүй — «" + extra.SheetNumber + " " + extra.Name + "» хуудсанд.");
            return extra;
        }

        /// <summary>Нэг харагдацыг ангилж, стандартаар тэмдэглэнэ (Transaction-гүй үед).</summary>
        public static void AnnotateOne(Document doc, View view, BbStandard std, BbAnnoReport rep)
        {
            // Хана / хучилтын харагдацыг ЭХЛЭЭД (нэрэнд ханын тэмдэг / түвшний төлөвлөгөө) — эс бөгөөс ханын дэлгээсийг түүнийг дайрсан
            // дамнуруугаар (ДН-14) ангилж ханын MRA-г устгадаг байв (ЦХ-1, UI gate-ээр илэрсэн).
            string role = BbPlates.Classify(doc, view, std.Plate, out List<Element> hosts, out string pmark);
            if (role != null) { BbPlates.Annotate(doc, view, role, hosts, std.Plate, rep, pmark); return; }
            ViewSection v = view as ViewSection;
            BbViewSample smp = v == null ? null : BbLearner.Classify(doc, v);
            if (smp == null)
            {
                rep.Issues.Add(new BbIssue { Tool = "Тэмдэглэх", Severity = BbSeverity.Warning, View = view.Name, ViewId = view.Id.Value, Problem = "Харагдацын гишүүнийг таньсангүй (дамнуруу/багана/хана/хучилт).", Proposal = "Crop-ыг шалгах, нэрэнд тэмдэг байгаа эсэх, эсвэл гараар тэмдэглэх.", Key = "anno|" + view.Name + "|classify" });
                return;
            }
            BbMemberStandard ms = std.For(smp.Kind);
            if (smp.IsSection)
            {
                bool beam = smp.Kind == BbMemberKind.Beam || smp.Kind == BbMemberKind.BeamAux;
                HashSet<long> before = beam ? BbAnnoStore.Owned(doc, v) : null;
                // Баганын огтлол: босоо хэмжээс шошгоны ЭСРЭГ талд (хэрэглэгч 2026-11-10: хэмжээс баруун доод, шошго зүүн; сонголтоор эсрэгээр).
                bool keepSide = ms.SecRightSide;
                bool colSide = smp.Kind == BbMemberKind.Column && !ms.SecTagLong && !string.IsNullOrEmpty(ms.SecTagSide);
                if (colSide) ms.SecRightSide = !string.Equals(ms.SecTagSide, "right", StringComparison.OrdinalIgnoreCase);
                // Далд багана (Г / Т / +): инженерийн B блок хэв (p.53–64) — шошго зүүн талд нэг баганад, хэмжээс дээд ба БАРУУН талд.
                bool hidden = smp.Kind == BbMemberKind.Column && BbHiddenColRebarGen.Analyze(doc, smp.Host as FamilyInstance) != null;
                if (hidden) ms.SecRightSide = true;
                try { BbAnnotate.Section(doc, v, smp.Host, ms, rep, smp.Mark); }
                finally { ms.SecRightSide = keepSide; }
                if (beam)
                {
                    BbSecTagLayout.Apply(doc, v, smp.Host, ms, before, rep, smp.Mark, smp.Kind == BbMemberKind.BeamAux ? std.Beam : null);
                    BbBreaks.Section(doc, v, ms, rep, smp.Mark);
                }
                // Баганын огтлол: хөдөлгүүрийн ширхэг бүрийн шошгоны оронд цэгцтэй олон хөлтэй шошго (GATEWAY A; хэрэглэгч 2026-11-09).
                else if (smp.Kind == BbMemberKind.Column && !ms.SecTagLong)
                    BbColSecTags.Apply(doc, v, smp.Host, ms, rep, smp.Mark, hidden);
            }
            else
            {
                IList<Element> eh = BbAnnotate.ElevationHosts(doc, v, smp);
                BbAnnotate.Elevation(doc, v, eh, ms, rep, smp.Mark);
                // Баганын дэлгээс: позиц бүрт нэг шошго баруун талд (Жишээ-1; хэрэглэгч 2026-11-10).
                if (smp.Kind == BbMemberKind.Column && ms.ElevPosTags) BbColElevTags.Apply(doc, v, eh, ms, rep, smp.Mark);
                // Далд баганын дэлгээс: доор баганын өргөний гинж «450 | 450» (ирмэг | тэнхлэг | ирмэг, B блок p.53–54).
                if (smp.Kind == BbMemberKind.Column && smp.Host is FamilyInstance hfi && BbHiddenColRebarGen.Analyze(doc, hfi) != null)
                    using (var t = new Transaction(doc, "MGL ББ: далд баганын өргөний хэмжээс"))
                    {
                        t.Start();
                        FlowCommon.Swallow(t);
                        int wd = BbHiddenColSecDims.ElevWidth(doc, v, eh, string.IsNullOrEmpty(ms.DimType) ? "Арматур хэмжээ - 2.5 / Алхам" : ms.DimType, rep.Notes);
                        rep.SecDims += wd;
                        t.Commit();
                    }
                // Хэрэглэгчийн Б-1 гар засвар (2026-11-21): хэмжээсийн зай, түвшний шугам, давхардсан / ард далдлагдсан муфт.
                if (smp.Kind == BbMemberKind.Column && ms.ElevPosTagGroups)
                    using (var t = new Transaction(doc, "MGL ББ: баганын дэлгээс цэгцлэх"))
                    {
                        t.Start();
                        FlowCommon.Swallow(t);
                        BbColElevTidy.Apply(doc, v, eh);
                        t.Commit();
                    }
            }
        }

        private static string Label(string mark, Element e) { return string.IsNullOrEmpty(mark) ? "(тэмдэггүй #" + e.Id.Value + ")" : mark; }

        internal static List<Element> Pick(UIDocument uidoc, string prompt = "Ажлын зураг гаргах дамнуруу / багана / хана / хучилтаа сонгоно уу (Finish — дуусгах; рамын / хэвний байгуулалт — «Хэвний зураг» товч)")
        {
            Document doc = uidoc.Document;
            var filter = new MemberFilter();
            var res = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).Where(filter.AllowElement).ToList();
            if (res.Count > 0) return res;
            try
            {
                IList<Reference> refs = uidoc.Selection.PickObjects(ObjectType.Element, filter, prompt);
                return refs.Select(r => doc.GetElement(r)).Where(x => x != null).ToList();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return null; }
        }
    }
}

namespace MglBb.Annotate
{
    using MglBb.Flows;

    /// <summary>«Стандартаар тэмдэглэх»: сонгосон (Project Browser) эсвэл идэвхтэй дэлгээс/огтлолд компанийн стандартаар хэмжээс, шошго, MRA.</summary>
    internal static class AnnotateFlow
    {
        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var views = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<View>().Where(v => !v.IsTemplate && (v is ViewSection || v is ViewPlan)).ToList();
            if (views.Count == 0 && (uidoc.ActiveView is ViewSection || uidoc.ActiveView is ViewPlan) && !uidoc.ActiveView.IsTemplate) views.Add(uidoc.ActiveView);
            if (views.Count == 0)
            {
                TaskDialog.Show("MGL ББ — Стандартаар тэмдэглэх", "Дэлгээс, огтлол эсвэл хучилтын төлөвлөгөө нээх, эсвэл Project Browser-оос сонгоно уу.");
                return Result.Cancelled;
            }
            BbStandard std = BbStore.LoadStandard(out string src);
            var dlg = new BbDialog("MGL ББ — Стандартаар тэмдэглэх", "Дараах харагдацад компанийн стандартаар хэмжээс, арматурын шошго, хомутын MRA тавина.");
            dlg.List(views.Select(v => v.Name), Math.Min(160, 26 + 18 * views.Count));
            var styleBox = FlowCommon.StyleCombo(dlg);
            var optBox = FlowCommon.OptionCombo(dlg, doc, out BbOptionBook book);
            // Хэрэглэгч (2026-11-10): үүсгэхэд нэг стандарт; засахдаа энд талыг сольж болно (зөвхөн энэ удаа, стандартыг өөрчлөхгүй).
            var sideBox = dlg.Combo("Баганын огтлолын шошгоны тал", new[] { "Стандартаар", "Шошго зүүн талд, хэмжээс баруун талд", "Шошго баруун талд, хэмжээс зүүн талд" }, 0);
            dlg.Note("Энэ хэрэгслийн өмнө тавьсан тэмдэглэгээ солигдоно (давхардахгүй).  Гараар тавьсан хэмжээс, шошго хөндөгдөхгүй.");
            dlg.Note("Стандарт: " + src);
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            std = FlowCommon.StandardFor(doc, book, optBox, out src, styleBox);
            if (sideBox.SelectedIndex > 0 && std.Column != null) std.Column.SecTagSide = sideBox.SelectedIndex == 2 ? "right" : "left";
            var rep = new BbAnnoReport();
            if (!SpareForeign(doc, views, rep)) return Result.Cancelled;

            var sw = Stopwatch.StartNew();
            using (var tg = new TransactionGroup(doc, "MGL ББ: стандартаар тэмдэглэх"))
            {
                tg.Start();
                try
                {
                    // Харагдац бүр ТУСДАА (хэрэглэгч 2026-11-24 «хэт эрсдэлтэй»): нэг харагдацын алдаа зөвхөн түүнийг буцаана — бусад нь тэмдэглэгдсээр;
                    // алдааг элементийн drawing-log\<элемент>.log-д, асуудлын жагсаалтад.
                    foreach (View v in views) AnnotateIsolated(doc, v, std, rep);
                    tg.Assimilate();
                }
                catch
                {
                    if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack();
                    throw;
                }
            }
            var lines = new List<string>
            {
                "Харагдац " + rep.Views + " / " + views.Count,
                "Огтлол: хэмжээс " + rep.SecDims + " (+арматурын гинж " + rep.BarChains + "), гишүүний гинж " + rep.SecMemberDims + ", шошго " + rep.SecTags + " (үүргээр байрлуулсан " + rep.RoleTags + "), break line " + rep.Breaks,
                "Дэлгээс: шошго " + rep.ElevTags + " (дунд өндөрт " + rep.ElevSideTags + "), MRA " + rep.ElevMras + ", давхцал " + rep.ElevLaps + ", тэнхлэгийн гинж " + rep.ElevSpans,
                "Хугацаа " + (sw.ElapsedMilliseconds / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " сек",
                "",
            };
            lines.AddRange(rep.Notes.Take(8));
            FlowCommon.Summary(uidoc, "Стандартаар тэмдэглэх", "Тэмдэглэгээ дууслаа.", lines, rep.Issues);
            return Result.Succeeded;
        }

        /// <summary>
        /// Нэг харагдацыг өөрийн дэд TransactionGroup-д тэмдэглэнэ: алдаа гарвал зөвхөн тэр харагдацын өөрчлөлт буцаагдаж, Error асуудал болон
        /// элементийн бүртгэлд бичигдэнэ (Ажлын зургийн гишүүн бүрийн адил).  Цаашаа шидэхгүй.
        /// </summary>
        /// <summary>Зөвхөн gate-ийн туршилтад: энэ нэртэй харагдацыг тэмдэглэсний дараа алдаа шиднэ (буцаалтыг шалгах).</summary>
        internal static string FailViewForTest;

        internal static bool AnnotateIsolated(Document doc, View v, BbStandard std, BbAnnoReport rep)
        {
            string name = v.Name;
            using (var sub = new TransactionGroup(doc, "MGL ББ: тэмдэглэх «" + name + "»"))
            {
                sub.Start();
                try
                {
                    Generate.GenerateFlow.AnnotateOne(doc, v, std, rep);
                    if (FailViewForTest != null && name == FailViewForTest) throw new InvalidOperationException("туршилтын алдаа (gate annotflow)");
                    sub.Assimilate();
                    return true;
                }
                catch (Exception ex)
                {
                    if (sub.HasStarted() && !sub.HasEnded()) sub.RollBack();
                    string el = ElementOf(doc, v, std);
                    string msg = ex.Message.Split('\n')[0];
                    rep.Notes.Add("«" + name + "»: алдаа — буцаав (" + msg + ").");
                    rep.Issues.Add(new BbIssue
                    {
                        Tool = "Тэмдэглэх", Severity = BbSeverity.Error, View = name, ViewId = v.Id.Value,
                        Problem = "Тэмдэглэх үед алдаа: " + msg + " — энэ харагдацын өөрчлөлтийг буцаав, бусад харагдац тэмдэглэгдсэн.",
                        Proposal = "Харагдацын crop / гишүүнийг шалгаад дахин тэмдэглэх; давтагдвал drawing-log\\" + el + ".log-ийг хөгжүүлэгчид өгөх.",
                        Key = "anno|" + name + "|error",
                    });
                    Generate.ElementDrawing.Log(el, "тэмдэглэх «" + name + "» алдаа: " + ex.GetType().Name + ": " + msg);
                    return false;
                }
            }
        }

        /// <summary>
        /// Нэг харагдацын ажлыг (хана / хучилт / рамын тэмдэглэгээ, цэгцлэлт) өөрийн дэд бүлэгт: алдаа гарвал ЗӨВХӨН энэ харагдацын өөрчлөлт буцаж,
        /// асуудал бичигдэнэ — гишүүн, бусад харагдац хэвээр (2026-11-24, «нэг алдаа бусдыг буцаахгүй»).  Transaction-гүй үед дуудна.
        /// </summary>
        internal static bool ViewIsolated(Document doc, View v, BbAnnoReport rep, string element, string what, Action body)
        {
            // Нэг хэрэгжүүлэлт — BbIsolate.Run (дэд TransactionGroup, Error асуудал, drawing-log); энд зөвхөн FailViewForTest hook.
            string name = v.Name;
            return MglBb.Flows.BbIsolate.Run(doc, what + " «" + name + "»", element, rep, () =>
            {
                body();
                if (FailViewForTest != null && name == FailViewForTest) throw new InvalidOperationException("туршилтын алдаа (харагдац)");
            });
        }

        /// <summary>Харагдацын элемент (бүртгэлийн файлд): хана / хучилт / багана / дамнуруу, эс бөгөөс нийтлэг.</summary>
        static string ElementOf(Document doc, View v, BbStandard std)
        {
            try
            {
                string role = RevitSide.BbPlates.Classify(doc, v, std.Plate, out List<Element> _, out string _);
                if (role != null) return role.StartsWith("slab", StringComparison.Ordinal) ? Core.BbElements.Slab : Core.BbElements.Wall;
                if (v is ViewSection vs && RevitSide.BbLearner.Classify(doc, vs) is BbViewSample smp)
                    return smp.Kind == BbMemberKind.Column ? Core.BbElements.Column : smp.Kind == BbMemberKind.Beam || smp.Kind == BbMemberKind.BeamAux ? Core.BbElements.Beam : Core.BbElements.Common;
            }
            catch { }
            return Core.BbElements.Common;
        }

        /// <summary>
        /// Дахин тэмдэглэхэд плагины өмнөх тэмдэглэгээ солигддог.  Түүнийг өөр хүн тавьсан / зассан харагдацыг анхдагчаар алгасна — солибол тэр хүний ажил
        /// устаж, Synchronize-оор загвараас алга болно.  false = хэрэглэгч болив, эсвэл тэмдэглэх харагдац үлдсэнгүй.
        /// </summary>
        internal static bool SpareForeign(Document doc, List<View> views, BbAnnoReport rep)
        {
            var foreign = new List<KeyValuePair<View, List<string>>>();
            foreach (View v in views)
            {
                List<string> who = BbAnnoStore.ForeignHands(doc, v);
                if (who.Count > 0) foreign.Add(new KeyValuePair<View, List<string>>(v, who));
            }
            if (foreign.Count == 0) return true;
            var td = new TaskDialog("MGL ББ — Стандартаар тэмдэглэх")
            {
                MainIcon = TaskDialogIcon.TaskDialogIconWarning,
                MainInstruction = foreign.Count + " харагдацын тэмдэглэгээг өөр хүн тавьсан / зассан",
                MainContent = string.Join(Environment.NewLine, foreign.Take(10).Select(x => "«" + x.Key.Name + "»: " + string.Join(", ", x.Value))) +
                    (foreign.Count > 10 ? Environment.NewLine + "… өөр " + (foreign.Count - 10) : "") + Environment.NewLine + Environment.NewLine +
                    "Солибол тэдний засвар устаж, Synchronize хийсний дараа бүгдээс алга болно.",
                AllowCancellation = true,
                DefaultButton = TaskDialogResult.CommandLink1,
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Тэдгээр харагдацыг алгасах", "Бусдын ажил хэвээр үлдэнэ.");
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Бүгдийг нь солих", "Тэр хүнтэй ярилцсан бол.");
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Болих");
            TaskDialogResult r = td.Show();
            if (r == TaskDialogResult.CommandLink2) return true;
            if (r != TaskDialogResult.CommandLink1) return false;
            foreach (var x in foreign)
            {
                views.Remove(x.Key);
                rep.Notes.Add("«" + x.Key.Name + "»: " + string.Join(", ", x.Value) + "-ийн ажил тул алгасав.");
            }
            return views.Count > 0;
        }
    }
}
