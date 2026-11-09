using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Colorize
{
    /// <summary>
    /// «Өнгөөр ялгах»: ижил төстэй элементүүдийг (төрлөөр) байгуулалт, огтлол, 3D харагдацад өнгөөр ялгана.  Өнгө: LIRA-ийн загвар (.fep — огтлол бүрийн өнгө),
    /// Excel / CSV (нэр ↔ өнгө: hex, R G B эсвэл нүдний будаг), эсвэл автомат.  Тааруулалт: нэр, дараа нь огтлолын хэмжээ.  Харагдацад view filter-ээр
    /// («MGL Өнгө · …»), элементийг өөрийг нь өөрчлөхгүй.
    /// </summary>
    internal static class ColorFlow
    {
        private const string Title = "MGL ББ — Өнгөөр ялгах";
        private static string LastPath { get { return Path.Combine(Paths.Root, "color-source.txt"); } }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<View> views = TargetViews(uidoc);

            var dlg = new BbDialog(Title, "Ижил төрлийн элементийг (дамнуруу, багана, хана, хучилт, суурь) харагдац дээр нэг өнгөөр будна.  Загварт элемент өөрчлөгдөхгүй — " +
                "харагдацад «" + BbColorize.Prefix.Trim() + " …» нэртэй filter нэмэгдэнэ (V/G → Filters), «Өнгө арилгах»-аар авна.", 560);
            var src = dlg.Combo("Өнгөний эх", new[] { "LIRA загвар (.fep) — огтлолын өнгө", "Excel / CSV файл (нэр ↔ өнгө)", "Автомат — төрөл бүрт өөр өнгө" }, 0);
            dlg.Note(views.Count == 0
                ? "⚠ Идэвхтэй харагдац өнгө тавьж болох төрлийн биш — Project Browser-оос байгуулалт, огтлол, 3D харагдацаа сонгоно уу."
                : "Харагдац (" + views.Count + "): " + string.Join(", ", views.Take(4).Select(v => "«" + v.Name + "»")) + (views.Count > 4 ? " …" : "") +
                  "  — өөрийг сонгох бол Project Browser-оос сонгоод дахин дарна.");
            dlg.Section("Ангилал");
            var checks = BbColorize.Kinds.Select(k => dlg.Check(k.Value, true)).ToList();
            var bySize = dlg.Check("Нэр таарахгүй бол огтлолын хэмжээгээр тааруулах (b×h, зузаан)", true, "LIRA «Rectangular Bar (40x75)» ↔ Revit-ийн b = 400, h = 750 мм төрөл.  1 мм-ийн дотор.");
            dlg.Group("Template");
            var useTpl = dlg.Check("Харагдацын template filter-ийг удирддаг бол template-д нь нэмэх", false, "Тэр template-ийг хэрэглэдэг БҮХ харагдацад өнгө гарна.  Унтраалттай бол тийм харагдацыг алгасна.");
            dlg.EndGroup();
            dlg.ResultButton("Өнгө арилгах", 2);
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            if (views.Count == 0) { TaskDialog.Show(Title, "Өнгө тавих харагдац алга — байгуулалт, огтлол, дэлгээс эсвэл 3D харагдац нээх / сонгоно уу."); return Result.Cancelled; }
            bool tpl = useTpl.IsChecked == true;

            if (dlg.ResultCode == 2)
            {
                var notes = new List<string>();
                int n;
                using (var t = new Transaction(doc, "MGL ББ: өнгө арилгах"))
                {
                    t.Start();
                    FlowCommon.Swallow(t);
                    n = BbColorize.Clear(doc, views, tpl, notes);
                    t.Commit();
                }
                TaskDialog.Show(Title, n + " харагдацаас өнгийг (MGL Өнгө filter) авлаа." + (notes.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, notes.Take(8)) : ""));
                return Result.Succeeded;
            }

            var cats = BbColorize.Kinds.Where((k, i) => checks[i].IsChecked == true).Select(k => k.Key).ToList();
            if (cats.Count == 0) { TaskDialog.Show(Title, "Ангилал сонгоогүй байна."); return Result.Cancelled; }
            List<BbColorType> types = BbColorize.Collect(doc, cats);
            if (types.Count == 0) { TaskDialog.Show(Title, "Сонгосон ангилалд элемент алга."); return Result.Cancelled; }

            // Өнгөний хүснэгт.
            List<BbColorRow> rows = null;
            string source = null;
            if (src.SelectedIndex == 2) source = "автомат";
            else
            {
                string path = Pick(src.SelectedIndex == 0);
                if (path == null) return Result.Cancelled;
                try { rows = src.SelectedIndex == 0 ? FromLira(path, out source) : BbColorTable.Load(path); }
                catch (Exception ex) { TaskDialog.Show(Title, "Өнгө уншиж чадсангүй:" + Environment.NewLine + ex.Message); return Result.Cancelled; }
                if (src.SelectedIndex == 1) source = Path.GetFileName(path);
                else source = source ?? Path.GetFileName(path);
                if (rows.Count == 0)
                {
                    TaskDialog.Show(Title, "«" + Path.GetFileName(path) + "»-д өнгө олдсонгүй." + Environment.NewLine +
                        "Excel / CSV: толгойн мөрөнд «Нэр» ба «Өнгө» (#RRGGBB эсвэл R,G,B), эсвэл «R», «G», «B» багана; өнгөний оронд нэрийн нүдийг будаж болно.");
                    return Result.Cancelled;
                }
                try { File.WriteAllText(LastPath, path, Encoding.UTF8); } catch { }
            }

            List<BbColorGroup> groups = Groups(types, rows, bySize.IsChecked == true, out List<string> preview, out int unmatched);
            var pv = new BbDialog(Title, "Эх: " + source + " · бүлэг " + groups.Count + " · төрөл " + types.Count + (unmatched > 0 ? " (өнгөгүй " + unmatched + ")" : ""), 720);
            pv.List(preview, 320);
            pv.Note(rows == null ? "Автомат өнгө.  Тогтмол өнгө хэрэгтэй бол «Excel-д гаргах» → өнгийг засаад «Excel / CSV»-оор оруулна."
                : "Тааруулалтыг засах: «Excel-д гаргах» → «Өнгө» баганыг (эсвэл нүдний будгийг) засаад «Excel / CSV»-оор дахин оруулна (нэр яг таарна).");
            pv.OkButton.Content = "Өнгө тавих";
            pv.ResultButton("Excel-д гаргах", 3);
            if (!pv.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            if (pv.ResultCode == 3)
            {
                string x = Export(doc, types, groups);
                if (x != null) FlowCommon.Open(x);
                return Result.Succeeded;
            }
            if (groups.Count == 0) { TaskDialog.Show(Title, "Өнгөтэй бүлэг алга — юу ч өөрчлөгдсөнгүй."); return Result.Cancelled; }

            BbColorize.Report rep;
            using (var t = new Transaction(doc, "MGL ББ: өнгөөр ялгах"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                rep = BbColorize.Apply(doc, views, groups, tpl);
                BbSwallowWarnings.LastErrors.Clear();
                if (t.Commit() != TransactionStatus.Committed)
                {
                    TaskDialog.Show(Title, "Revit өөрчлөлтийг буцаалаа — юу ч өөрчлөгдсөнгүй." + Environment.NewLine + string.Join(Environment.NewLine, BbSwallowWarnings.LastErrors.Take(5)));
                    return Result.Failed;
                }
            }
            TaskDialog.Show(Title, rep.Views + " харагдацад " + rep.Filters + " өнгө тавилаа (V/G → Filters → «" + BbColorize.Prefix.Trim() + " …»)." +
                (unmatched > 0 ? Environment.NewLine + unmatched + " төрөлд өнгө тааруулж чадсангүй — хэвээр." : "") +
                (rep.Notes.Count > 0 ? Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, rep.Notes.Take(10)) : ""));
            return Result.Succeeded;
        }

        /// <summary>Project Browser-т сонгосон харагдацууд, эсвэл идэвхтэй харагдац.</summary>
        private static List<View> TargetViews(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var sel = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<View>().Where(BbColorize.Colorable).ToList();
            if (sel.Count > 0) return sel;
            return BbColorize.Colorable(uidoc.ActiveView) ? new List<View> { uidoc.ActiveView } : new List<View>();
        }

        private static string Pick(bool lira)
        {
            string last = null;
            try { last = File.Exists(LastPath) ? File.ReadAllText(LastPath, Encoding.UTF8).Trim() : null; } catch { }
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = lira ? "LIRA-ийн загвар (.fep)" : "Өнгөний хүснэгт (Excel / CSV)",
                Filter = lira ? "LIRA загвар (*.fep)|*.fep" : "Excel / CSV / TSV (*.xlsx;*.csv;*.tsv;*.txt)|*.xlsx;*.csv;*.tsv;*.txt|Бүх файл|*.*",
            };
            if (!string.IsNullOrEmpty(last) && Directory.Exists(Path.GetDirectoryName(last))) d.InitialDirectory = Path.GetDirectoryName(last);
            return d.ShowDialog() == true ? d.FileName : null;
        }

        /// <summary>
        /// LIRA-ийн загварыг ХУУЛБАРААС уншина (Windows-ийн «Controlled Folder Access» LIRA-гийн санг Documents / Desktop-д бичүүлдэггүй; эх файлд хүрэхгүй) — тусдаа
        /// процесс (MglLiraSections.exe): LIRA-гийн сан Revit 2025+-ийн .NET-д ачаалагдахгүй.
        /// </summary>
        private static List<BbColorRow> FromLira(string fep, out string source)
        {
            string exe = Path.Combine(Path.GetDirectoryName(App.AssemblyPath), "MglLiraSections.exe");
            if (!File.Exists(exe)) throw new FileNotFoundException("MglLiraSections.exe нэмэлтийн хавтсанд алга — суулгалтыг шинэчилнэ үү.", exe);
            string dir = Path.Combine(Path.GetTempPath(), "MGL", "lira-colors", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(dir);
            string copy = Path.Combine(dir, Path.GetFileName(fep)), tsv = Path.Combine(dir, "sections.tsv");
            File.Copy(fep, copy, true);
            var psi = new ProcessStartInfo(exe, "\"" + copy + "\" \"" + tsv + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8,
            };
            string err;
            using (Process p = Process.Start(psi))
            {
                var errTask = p.StandardError.ReadToEndAsync();
                p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(10 * 60 * 1000)) { try { p.Kill(); } catch { } throw new TimeoutException("LIRA-ийн загвар 10 минутад уншигдсангүй."); }
                err = errTask.Result.Trim();
                if (p.ExitCode == 2) throw new InvalidOperationException("Энэ компьютерт LIRA 10 суугаагүй байна.  LIRA-аас огтлолын хүснэгтийг Excel-ээр гаргаад «Excel / CSV»-оор оруулж болно.");
                if (p.ExitCode != 0 || !File.Exists(tsv)) throw new InvalidOperationException("LIRA-ийн загварыг уншиж чадсангүй (код " + p.ExitCode + ").  " + err);
            }
            source = "LIRA «" + Path.GetFileName(fep) + "»";
            List<BbColorRow> rows = BbColorTable.Load(tsv);
            try { Directory.Delete(dir, true); } catch { }
            return rows;
        }

        internal static List<BbColorGroup> Groups(List<BbColorType> types, List<BbColorRow> rows, bool bySize, out List<string> preview, out int unmatched)
        {
            var groups = new List<BbColorGroup>();
            preview = new List<string>();
            unmatched = 0;
            if (rows == null)
            {
                List<byte[]> pal = BbColorTable.Palette(types.Count);
                for (int i = 0; i < types.Count; i++)
                {
                    var g = new BbColorGroup { Label = types[i].Target.Name, R = pal[i][0], G = pal[i][1], B = pal[i][2], Count = types[i].Target.Count };
                    g.Types.Add(types[i].TypeId);
                    g.Categories.Add(types[i].CategoryId);
                    groups.Add(g);
                    preview.Add("■ " + g.Hex + "  " + types[i].Category + " · " + types[i].Target.Name + "  (" + types[i].Target.Count + ")");
                }
                return groups;
            }
            Dictionary<int, int> m = BbColorTable.Match(types.Select(t => t.Target).ToList(), rows, bySize);
            var byRow = new Dictionary<int, BbColorGroup>();
            for (int i = 0; i < types.Count; i++)
            {
                if (!m.TryGetValue(i, out int r)) continue;
                if (!byRow.TryGetValue(r, out BbColorGroup g))
                {
                    g = new BbColorGroup { Label = rows[r].Key, R = rows[r].R, G = rows[r].G, B = rows[r].B };
                    byRow[r] = g;
                    groups.Add(g);
                }
                g.Types.Add(types[i].TypeId);
                g.Categories.Add(types[i].CategoryId);
                g.Count += types[i].Target.Count;
            }
            foreach (var kv in byRow.OrderBy(x => x.Key))
            {
                BbColorRow row = rows[kv.Key];
                preview.Add("■ " + row.Hex + "  " + row.Key + (row.SizeMm.Length > 0 ? "  [" + BbColorize.Mm(row.SizeMm) + " мм]" : "") + (row.Count > 0 ? "  · LIRA " + row.Count + " эл." : ""));
                for (int i = 0; i < types.Count; i++)
                    if (m.TryGetValue(i, out int r) && r == kv.Key)
                        preview.Add("      ← " + types[i].Category + " · " + types[i].Target.Name + (types[i].Target.SizeMm.Length > 0 ? " [" + BbColorize.Mm(types[i].Target.SizeMm) + "]" : "") + "  (" + types[i].Target.Count + ")");
            }
            var miss = Enumerable.Range(0, types.Count).Where(i => !m.ContainsKey(i)).ToList();
            unmatched = miss.Count;
            if (miss.Count > 0)
            {
                preview.Add("");
                preview.Add("Өнгө тааруулж чадаагүй төрөл (хэвээр үлдэнэ):");
                foreach (int i in miss) preview.Add("   — " + types[i].Category + " · " + types[i].Target.Name + (types[i].Target.SizeMm.Length > 0 ? " [" + BbColorize.Mm(types[i].Target.SizeMm) + "]" : "") + "  (" + types[i].Target.Count + ")");
            }
            int unusedRows = rows.Count - byRow.Count;
            if (unusedRows > 0) { preview.Add(""); preview.Add("Хүснэгтийн " + unusedRows + " мөр Revit-ийн төрөлд таараагүй."); }
            return groups;
        }

        /// <summary>Төрөл бүр (нэр, хэмжээ, тоо) ба одоогийн өнгө — засаад «Excel / CSV»-оор буцааж оруулна.</summary>
        private static string Export(Document doc, List<BbColorType> types, List<BbColorGroup> groups)
        {
            var color = new Dictionary<long, BbColorGroup>();
            foreach (BbColorGroup g in groups) foreach (ElementId t in g.Types) color[t.Value] = g;
            var sheet = new BbXlsx.Sheet { Name = "Өнгө" };
            sheet.Header.AddRange(new[] { "Нэр", "Өнгө", "Ангилал", "Хэмжээ (мм)", "Тоо", "Эх (LIRA / автомат)" });
            sheet.Widths.AddRange(new double[] { 48, 12, 14, 14, 8, 36 });
            foreach (BbColorType t in types)
            {
                color.TryGetValue(t.TypeId.Value, out BbColorGroup g);
                sheet.Rows.Add(new List<string> { t.Target.Name, g?.Hex ?? "", t.Category, BbColorize.Mm(t.Target.SizeMm), t.Target.Count.ToString(), g?.Label ?? "" });
            }
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string title = new string((string.IsNullOrEmpty(doc.Title) ? "Төсөл" : doc.Title).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
            string path = Path.Combine(docs, "MGL ББ", title, "Өнгө.xlsx");
            try { BbXlsx.Write(path, new[] { sheet }); return path; }
            catch (Exception ex) { TaskDialog.Show(Title, "Excel бичигдсэнгүй: " + ex.Message + Environment.NewLine + path); return null; }
        }
    }
}
