using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.HostFix
{
    /// <summary>
    /// «Хост засах»: сонгосон арматур / гишүүд (эсвэл идэвхтэй огтлол, дэлгээсийн гишүүд; аль нь ч үгүй бол бүх загвар) — хост буруу арматурыг зөв гишүүнд шилжүүлнэ.
    /// Аюулгүй байдал (2026-11-20, хэрэглэгч: «ойлгомжтой мөн аюулгүй болго», «аль зураг гэмтэхийг заа»):
    ///   • зөвхөн хостоосоо гадуурх арматур урьдчилан сонгогдоно, хоёр гишүүнд хуваагдсаныг инженер өөрөө сонгоно;
    ///   • өөр хүн эзэмшсэн / төвд өөрчлөгдсөн арматурыг хөндөхгүй;
    ///   • дэлгээс Partition-аар шүүдэг тул хост засвар ямар ч зургийг өөрчлөхгүй гэдгийг цонхонд хэлнэ;
    ///   • засварын дараа аль нэг арматур байрлалаа өөрчилсөн эсвэл шошго / хэмжээс устсан бол бүгдийг буцаана.
    /// </summary>
    internal static class HostFixFlow
    {
        private const string Title = "MGL ББ — Арматурын хост засах";

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            BbStandard std = BbStore.LoadForProject(doc, out string _, out string _);

            var scope = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).Where(e => e != null && !(e is View)).ToList();
            string where;
            if (scope.Count > 0) where = "Сонгосон " + scope.Count + " элемент";
            else if (uidoc.ActiveView is ViewSection av && !av.IsTemplate)
            {
                // Огтлол / дэлгээс: харагдах дамнуруу, баганын хүрээ (нуусан арматур ч орно — загварын collector-оор).
                scope = new FilteredElementCollector(doc, av.Id).WherePasses(new ElementMulticategoryFilter(new List<BuiltInCategory>
                    { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns })).WhereElementIsNotElementType().ToList();
                where = "«" + av.Name + "»-ийн " + scope.Count + " гишүүн";
            }
            else where = "Бүх загвар";

            List<BbHostFix> all = BbRebarHost.Find(doc, scope, out int checkedCount, out int unclear);
            if (all.Count == 0)
            {
                // Хэрэглэгч 2026-11-20: юу ч буруу болоогүй бол дүнгийн цонх харуулахгүй — шийдэж чадаагүй арматур байвал л мэдэгдэнэ.
                if (unclear > 0)
                    TaskDialog.Show(Title, where + ": " + checkedCount + " арматур шалгав — хост буруу арматур олдсонгүй.  " +
                        unclear + " арматур аль ч гишүүнд хагасаас илүү багтаагүй тул хөндсөнгүй.");
                return Result.Succeeded;
            }

            var blocked = new List<string>();
            var fixes = new List<BbHostFix>();
            foreach (BbHostFix f in all)
            {
                string why = BbRebarHost.Blocked(doc, f.Bar);
                if (why == null) fixes.Add(f);
                else blocked.Add(Line(f) + "  —  " + why);
            }
            var clear = fixes.Where(f => BbHostPick.IsClear(f.FromShare)).ToList();
            var split = fixes.Where(f => !BbHostPick.IsClear(f.FromShare)).ToList();

            var dlg = new BbDialog(Title,
                where + ": " + checkedCount + " арматур шалгав.  " + all.Count + " арматур буруу гишүүнд харьяалагдсан (хост буруу) байна.\n" +
                "Хост засах нь арматурыг ЗӨӨХГҮЙ, хэлбэр, байрлалыг нь өөрчлөхгүй — зөвхөн аль гишүүнд харьяалагдахыг солино.  " +
                "Хост буруу арматур тухайн гишүүний зурагт харагдахгүй, тоо хэмжээнд буруу гишүүнд орно.", 820);
            dlg.OkButton.Content = "Хост засах";

            ListBox lbClear = null, lbSplit = null;
            if (clear.Count > 0)
            {
                dlg.Section("1. Хостоосоо гадуур байгаа — засах нь зөв (" + clear.Count + ")");
                dlg.Note("Арматур одоогийн гишүүнийхээ бетон дотор бараг байхгүй.  Бүгд урьдчилан сонгогдсон.");
                lbClear = dlg.Picker(clear.Select(Line), Math.Min(220, 30 + 22 * clear.Count), clear.Count > 8);
                lbClear.SelectAll();
            }
            if (split.Count > 0)
            {
                dlg.Section("2. Хоёр гишүүнд хуваагдсан — шалгаад өөрөө сонгоно уу (" + split.Count + ")");
                dlg.Note("Жишээ нь суурийн гарц арматур, тулгуурын арматур.  Аль гишүүний зурагт харагдах ёстойг та шийднэ.  Урьдчилан сонгоогүй.");
                lbSplit = dlg.Picker(split.Select(Line), Math.Min(180, 30 + 22 * split.Count), split.Count > 8);
            }
            if (blocked.Count > 0)
            {
                dlg.Section("Засах боломжгүй (" + blocked.Count + ") — хөндөхгүй");
                dlg.List(blocked, Math.Min(100, 24 + 16 * blocked.Count));
            }

            dlg.Section("Өөрчлөгдөх зураг: байхгүй");
            dlg.Note("Ажлын зургийн дэлгээс, огтлол арматурыг хостоор биш Partition-аар шүүдэг тул хост солигдсон ч ямар ч хуудас, дэлгээс, шошго, хэмжээс өөрчлөгдөхгүй.  " +
                     "Засварын дараа аль нэг шошго, хэмжээс устсан эсвэл арматур байрлалаа өөрчилсөн бол бүгдийг автоматаар буцаана.  " +
                     "Амжилттай бол дүнгийн цонх гарахгүй.", false);
            Func<List<BbHostFix>> chosenOf = () =>
            {
                var r = new List<BbHostFix>();
                if (lbClear != null) r.AddRange(lbClear.SelectedItems.Cast<object>().Select(o => clear[lbClear.Items.IndexOf(o)]));
                if (lbSplit != null) r.AddRange(lbSplit.SelectedItems.Cast<object>().Select(o => split[lbSplit.Items.IndexOf(o)]));
                return r;
            };
            Action refresh = () =>
            {
                List<BbHostFix> ch = chosenOf();
                dlg.OkButton.Content = ch.Count > 0 ? ch.Count + " арматурын хост засах" : "Хост засах";
                dlg.OkButton.IsEnabled = ch.Count > 0;
            };
            if (lbClear != null) lbClear.SelectionChanged += (s, e) => refresh();
            if (lbSplit != null) lbSplit.SelectionChanged += (s, e) => refresh();
            refresh();
            dlg.Note("Хувь = арматурын тэнхлэгийн хэдэн хувь нь тухайн гишүүний бетон дотор байгаа.  Дараа нь буцаах бол Ctrl+Z.");
            dlg.ResultButton("Сонгосныг Revit-д харах", 1);

            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            List<BbHostFix> chosen = chosenOf();
            if (chosen.Count == 0) return Result.Cancelled;
            if (dlg.ResultCode == 1)
            {
                var ids = chosen.Select(f => f.Bar.Id).ToList();
                uidoc.Selection.SetElementIds(ids);
                try { uidoc.ShowElements(ids); } catch { }
                return Result.Succeeded;
            }

            // Засахаас өмнөх байрлал — засварын дараа арматур хөдөлсөн бол буцаана.
            var before = new Dictionary<long, BoundingBoxXYZ>();
            foreach (BbHostFix f in chosen) before[f.Bar.Id.Value] = f.Bar.get_BoundingBox(null);
            int annosBefore = BbRebarHost.AnnotationCount(doc);

            var errors = new List<string>();
            int done, shown, hidden;
            using (var t = new Transaction(doc, "MGL ББ: арматурын хост засах"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                done = BbRebarHost.Apply(doc, chosen, std, errors, out shown, out hidden);
                var moved = chosen.Where(f => Moved(before[f.Bar.Id.Value], f.Bar.get_BoundingBox(null))).ToList();
                if (moved.Count > 0)
                {
                    t.RollBack();
                    TaskDialog.Show(Title, "Хост засах буцаагдлаа — " + moved.Count + " арматур хостоо солиход байрлалаа өөрчилсөн.  Загвар өөрчлөгдөөгүй." + Environment.NewLine +
                        string.Join(Environment.NewLine, moved.Take(8).Select(f => "  " + Line(f))));
                    return Result.Failed;
                }
                int lost = annosBefore - BbRebarHost.AnnotationCount(doc);
                if (lost > 0)
                {
                    t.RollBack();
                    TaskDialog.Show(Title, "Хост засах буцаагдлаа — засвар " + lost + " шошго / хэмжээс устгах байсан.  Загвар өөрчлөгдөөгүй.");
                    return Result.Failed;
                }
                BbSwallowWarnings.LastErrors.Clear();
                if (t.Commit() != TransactionStatus.Committed)
                {
                    TaskDialog.Show(Title, "Хост засах буцаагдлаа — Revit-ийн алдааг шийдвэл хэмжээс, шошго устах байсан.  Загвар өөрчлөгдөөгүй." + Environment.NewLine + string.Join(Environment.NewLine, BbSwallowWarnings.LastErrors.Take(5)));
                    return Result.Failed;
                }
            }
            // Бүгд амжилттай бол дүнгийн цонх харуулахгүй (хэрэглэгч 2026-11-20); засаж чадаагүй арматур байвал л жагсаана.
            if (errors.Count > 0)
            {
                var lines = new List<string> { done + " арматурын хостыг засав, " + errors.Count + " арматурыг засаж чадсангүй:" };
                lines.AddRange(errors.Take(12).Select(e => "  " + e));
                new TaskDialog(Title) { MainInstruction = errors.Count + " арматурын хостыг засаж чадсангүй.", MainContent = string.Join(Environment.NewLine, lines) }.Show();
            }
            return Result.Succeeded;
        }

        private static bool Moved(BoundingBoxXYZ a, BoundingBoxXYZ b)
        {
            if (a == null || b == null) return false;
            double tol = BbGeom.Ft(1);
            return a.Min.DistanceTo(b.Min) > tol || a.Max.DistanceTo(b.Max) > tol;
        }

        private static string Line(BbHostFix f)
        {
            string type = f.Bar.Document.GetElement(f.Bar.GetTypeId())?.Name ?? "";
            int q = 1;
            try { q = f.Bar.Quantity; } catch { }
            return type + (q > 1 ? " ×" + q : "") + "    одоо: " + BbRebarHost.Plain(f.From) + " (дотор нь " + Pct(f.FromShare) + ")    →    шинэ: " +
                   BbRebarHost.Plain(f.To) + " (дотор нь " + Pct(f.Share) + ")    [Id " + f.Bar.Id.Value + "]";
        }

        private static string Pct(double s) { return Math.Round(s * 100) + "%"; }
    }
}
