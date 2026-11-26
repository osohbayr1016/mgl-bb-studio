using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>«Арматурын харьцаа» товч: сонгосон (эсвэл бүх) бүтээцийн элементийн бетон ба арматурын харьцаа, харьцуулалт, Excel.</summary>
    internal static class RatioFlow
    {
        public sealed class Result
        {
            public List<BbRatioRow> Rows;
            public List<BbRatioGroup> Cats, Marks;
            public string Path = "", Error = "";
            public string Summary = "";
            public List<ElementId> Flagged = new List<ElementId>();
        }

        public static Result Compute(Document doc, ICollection<ElementId> ids, bool writeExcel)
        {
            var res = new Result { Rows = BbRebarRatioCollect.Collect(doc, ids) };
            // Тэмдгийн ажлын зургийн хуудас: нэрэнд тэмдэг (үгийн хилтэй) орсон, хамгийн бага дугаартай хуудас.
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !x.IsPlaceholder)
                .OrderBy(x => string.Join("-", (x.SheetNumber ?? "").Split('-', '.').Select(p => int.TryParse(p, out int n) ? n.ToString("D4") : p)), StringComparer.Ordinal).ToList();
            var cache = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (BbRatioRow row in res.Rows)
            {
                if (row.Mark.Length == 0) continue;
                if (!cache.TryGetValue(row.Mark, out string num))
                    cache[row.Mark] = num = sheets.FirstOrDefault(x => BbSchedules.TokenIndex(x.Name ?? "", row.Mark) >= 0)?.SheetNumber ?? "";
                row.Sheet = num;
            }
            res.Cats = BbRebarRatio.Analyse(res.Rows);
            res.Marks = BbRebarRatio.ByMark(res.Rows);
            res.Flagged = res.Rows.Where(r => r.Flag.Length > 0 && r.SteelKg > 0).Select(r => new ElementId(r.Id)).ToList();
            var sb = new StringBuilder();
            Func<double, string, string> N = (v, f) => v.ToString(f, CultureInfo.InvariantCulture);
            foreach (BbRatioGroup g in res.Cats)
                sb.AppendLine(g.Key + ": " + g.Count + " элемент" + (g.NoRebar > 0 ? " (" + g.NoRebar + " арматургүй)" : "") + ", бетон " + N(g.VolumeM3, "0.0") + " м³, арматур " + N(g.SteelKg / 1000, "0.00") + " т, дундаж " +
                    N(g.KgPerM3, "0") + " кг/м³ (" + N(g.Min, "0") + " … " + N(g.Max, "0") + ", медиан " + N(g.Median, "0") + "), тэмдэглэсэн " + g.Flagged);
            double v = res.Rows.Sum(r => r.VolumeM3), vs = res.Rows.Where(r => r.SteelKg > 0).Sum(r => r.VolumeM3), s = res.Rows.Sum(r => r.SteelKg);
            sb.AppendLine("Нийт: " + res.Rows.Count + " элемент, бетон " + N(v, "0.0") + " м³, арматур " + N(s / 1000, "0.00") + " т, арматуртай элементүүдэд " + N(vs > 0 ? s / vs : 0, "0") + " кг/м³.");
            res.Summary = sb.ToString();
            if (writeExcel)
            {
                try
                {
                    string name = string.Concat((doc.Title ?? "model").Select(ch => System.IO.Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
                    res.Path = System.IO.Path.Combine(Paths.Root, "ratio", name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".xlsx");
                    BbXlsx.Write(res.Path, SheetsOf(res));
                }
                catch (Exception ex) { res.Error = ex.Message; res.Path = ""; }
            }
            return res;
        }

        /// <summary>Харьцааны Excel-ийн хуудсууд: нэгдсэн түүвэр, давхраар, давхрын задаргаа, элемент, ангилал, тэмдэг («Зарцуулалт»-тай нэг файлд орно).</summary>
        public static List<BbXlsx.Sheet> SheetsOf(Result res)
        {
            var cats = res.Rows.Select(r => r.Category).Distinct().ToList();
            string pre = cats.Count == 1 ? (cats[0] == "Суурь" ? "СУУРИЙН " : cats[0] == "Багана" ? "БАГАНЫН " : cats[0] == "Хучилт" ? "ХУЧИЛТЫН " : cats[0] == "Хана" ? "ХАНЫН " : cats[0] == "Дамнуруу" ? "ДАМНУРУУНЫ " : "") : "";
            var sheetsOut = new List<BbXlsx.Sheet> { BbRebarRatio.SummarySheet(BbRebarRatio.Summary(res.Rows), pre + "ЦУТГАМАЛ ТӨМӨР БЕТОН ЭЛЕМЕНТИЙН НЭГДСЭН ТҮҮВЭР"),
                BbRebarRatio.StoreySheet(BbRebarRatio.Storeys(res.Rows), "ДАВХАР БҮРИЙН " + pre + "ЦУТГАМАЛ ТӨМӨР БЕТОНЫ НЭГДСЭН ТҮҮВЭР"),
                BbRebarRatio.StoreyDetailSheet(res.Rows, "ДАВХРЫН ЗАДАРГАА — ЭЛЕМЕНТ БҮРЭЭР") };
            sheetsOut.AddRange(BbRebarRatio.Sheets(res.Rows, res.Cats, res.Marks));
            return sheetsOut;
        }

        public static Autodesk.Revit.UI.Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            ICollection<ElementId> sel = uidoc.Selection.GetElementIds();
            Result r = Compute(doc, sel, true);
            if (r.Rows.Count == 0) { TaskDialog.Show("MGL ББ — Арматурын харьцаа", "Бетон эзлэхүүнтэй бүтээцийн элемент олдсонгүй."); return Autodesk.Revit.UI.Result.Cancelled; }
            var td = new TaskDialog("MGL ББ — Арматурын харьцаа")
            {
                MainInstruction = (sel.Count > 0 ? "Сонгосон " : "Бүх загварын ") + r.Rows.Count + " элементийн бетон ба арматурын харьцаа",
                MainContent = r.Summary + (r.Flagged.Count > 0 ? "\nАнгиллын медианаас 2 дахин их / бага, эсвэл ижил тэмдгийн дунджаас ±25 %-иас зөрсөн " + r.Flagged.Count + " элементийг сонгов." : ""),
                ExpandedContent = r.Path.Length > 0 ? "Excel: " + r.Path : "Excel бичиж чадсангүй: " + r.Error,
            };
            if (r.Path.Length > 0) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Excel нээх");
            td.CommonButtons = TaskDialogCommonButtons.Close;
            if (r.Flagged.Count > 0) { try { uidoc.Selection.SetElementIds(r.Flagged); } catch { } }
            if (td.Show() == TaskDialogResult.CommandLink1)
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(r.Path) { UseShellExecute = true }); } catch { }
            }
            return Autodesk.Revit.UI.Result.Succeeded;
        }
    }
}
