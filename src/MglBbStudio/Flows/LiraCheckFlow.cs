using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;

namespace MglBb.Flows
{
    /// <summary>
    /// «LIRA шалгалт»: инженерийн Revit загварын багана, дамнуруу, хучилт, ханыг LIRA-ийн тооцооны загвартай (.fep) тулгана — огтлол (b×h, зузаан, гангийн
    /// талбай), эргэлт (90°, тэгш хэмгүй профилийн 180°), LIRA-д байгаа ч Revit-д алга, Revit-д байгаа ч LIRA-д алга.  Загварыг өөрчлөхгүй: харагдацад өнгө, Excel.
    /// </summary>
    internal static class LiraCheckFlow
    {
        private const string Title = "MGL ББ — LIRA шалгалт";
        private static string LastPath { get { return Path.Combine(Paths.Root, "lira-model-source.txt"); } }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            View view = uidoc.ActiveView;
            bool paintable = view != null && !view.IsTemplate && (view.ViewType == ViewType.ThreeD || view.ViewType == ViewType.FloorPlan || view.ViewType == ViewType.EngineeringPlan
                || view.ViewType == ViewType.Section || view.ViewType == ViewType.Elevation || view.ViewType == ViewType.CeilingPlan);
            var dlg = new BbDialog(Title, "Revit-ийн багана, дамнуруу, хучилт, ханын огтлол LIRA-ийн тооцооны загвартай таарч байгаа эсэхийг шалгана.  Элемент бүрийг LIRA-ийн саваа / хавтантай " +
                "байрлалаар нь тулгаж b×h (LIRA-ийн Y1 / Z1 чиглэлээр), эргэлт, гангийн огтлолын талбай, хавтангийн зузааныг харьцуулна.  Revit-ийн огтлолыг family-ийн параметрээс биш " +
                "геометрээс хэмждэг тул ямар ч family-д (ган профиль ч) ажиллана.  Загвар өөрчлөгдөхгүй.", 600);
            TextBox tol = Text(dlg, "Хэмжээний хүлцэл (мм)", "5");
            CheckBox auto = dlg.Check("LIRA ба Revit-ийн координатын шилжилтийг баганаар автоматаар олох", true, "LIRA-ийн (0,0,0) Revit-д өөр цэгт байж болно.  Баганын байрлалаар олно.");
            TextBox off = Text(dlg, "Гараар шилжилт X, Y, Z (мм)", "0, 0, 0");
            CheckBox paint = dlg.Check(paintable ? "Идэвхтэй харагдац «" + view.Name + "»-д өнгөөр харуулах" : "Өнгө: идэвхтэй харагдац тохирохгүй (3D, байгуулалт, огтлол нээнэ үү)", paintable,
                "ногоон — таарсан, улаан — хэмжээ зөрсөн, улбар шар — эргэлт / талбай зөрсөн, цэнхэр — LIRA-д алга.");
            paint.IsEnabled = paintable;
            dlg.ResultButton("Өнгө арилгах", 2);
            dlg.OkButton.Content = "LIRA файл сонгох…";
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            if (dlg.ResultCode == 2)
            {
                if (!paintable) return Result.Cancelled;
                int n;
                using (var t = new Transaction(doc, "MGL ББ: LIRA шалгалтын өнгө арилгах")) { t.Start(); n = BbLiraCheckRevit.Clear(doc, view); t.Commit(); }
                TaskDialog.Show(Title, "«" + view.Name + "»-аас " + n + " элементийн өнгийг авлаа.");
                return Result.Succeeded;
            }
            var o = new BbLiraCheck.Options { AutoAlign = auto.IsChecked == true };
            if (!double.TryParse(tol.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out o.SizeTol) || o.SizeTol < 0) { TaskDialog.Show(Title, "Хүлцлийг мм-ээр бичнэ үү."); return Result.Cancelled; }
            double[] d = LiraModelFlow.ParseOffset(off.Text);
            if (d == null) { TaskDialog.Show(Title, "Шилжилтийг «X, Y, Z» (мм) хэлбэрээр бичнэ үү."); return Result.Cancelled; }
            o.Dx = d[0]; o.Dy = d[1]; o.Dz = d[2];

            string fep = Pick();
            if (fep == null) return Result.Cancelled;
            try { File.WriteAllText(LastPath, fep, Encoding.UTF8); } catch { }
            BbLiraModel m;
            BbLiraModel.Plan plan;
            try { m = BbLiraModel.Parse(BbLiraBuild.ReadGeometry(fep)); plan = m.Build(); }
            catch (Exception ex) { TaskDialog.Show(Title, "LIRA-ийн загварыг уншиж чадсангүй:" + Environment.NewLine + ex.Message); return Result.Cancelled; }
            BbLiraCheckRevit.Model rv = BbLiraCheckRevit.Collect(doc);
            if (rv.Members.Count == 0 && rv.Floors.Count == 0 && rv.Walls.Count == 0) { TaskDialog.Show(Title, "Revit-ийн загварт багана, дамнуруу, хучилт, хана алга."); return Result.Cancelled; }
            BbLiraCheck.Result r = BbLiraCheck.Check(m, plan, rv.Members, rv.Floors, rv.Walls, o);

            int painted = 0;
            if (paint.IsChecked == true && paintable)
                using (var t = new Transaction(doc, "MGL ББ: LIRA шалгалтын өнгө")) { t.Start(); BbLiraCheckRevit.Clear(doc, view); painted = BbLiraCheckRevit.Paint(doc, view, r.Rows); t.Commit(); }

            var bad = r.Rows.Where(x => x.Status != LiraCheckStatus.Ok).ToList();
            string head = "«" + Path.GetFileName(fep) + "» ↔ Revit: таарсан " + r.Count(LiraCheckStatus.Ok) + ", хэмжээ зөрсөн " + r.Count(LiraCheckStatus.Size) + ", эргэлт " + r.Count(LiraCheckStatus.Rotated) +
                ", гангийн талбай " + r.Count(LiraCheckStatus.Area) + ", Revit-д алга " + r.Count(LiraCheckStatus.NoRevit) + ", LIRA-д алга " + r.Count(LiraCheckStatus.NoLira) + ".";
            var pv = new BbDialog(Title, head, 1000);
            pv.Note((o.AutoAlign ? "Шилжилт (автомат, " + r.AlignNote + "): " : "Шилжилт: ") + r.Dx.ToString("0") + ", " + r.Dy.ToString("0") + ", " + r.Dz.ToString("0") + " мм." +
                (painted > 0 ? "  «" + view.Name + "»-д " + painted + " элемент будагдсан." : ""));
            var lines = new List<string> { string.Format("{0,-15} {1,-9} {2,-10} {3,-22} {4,-26} {5,-14} {6}", "Төлөв", "Төрөл", "Revit Id", "Revit хэмжээ", "LIRA огтлол / хэмжээ", "LIRA FE", "Тайлбар") };
            foreach (LiraCheckRow x in bad.OrderBy(x => x.Status).ThenBy(x => x.Kind).Take(500))
                lines.Add(string.Format("{0,-15} {1,-9} {2,-10} {3,-22} {4,-26} {5,-14} {6}", x.StatusText, x.Kind, x.RevitId >= 0 ? x.RevitId.ToString(CultureInfo.InvariantCulture) : "—",
                    Cut(x.RevitSize, 22), Cut(x.LiraSection + " " + x.LiraSize, 26), Cut(x.Fe, 14), x.Note));
            if (bad.Count == 0) lines.Add("Бүх элемент LIRA-тай таарч байна.");
            pv.List(lines, 420);
            pv.ResultButton("Excel", 3);
            if (bad.Any(x => x.RevitId >= 0)) pv.ResultButton("Зөрсөнийг сонгох", 4);
            pv.OkButton.Content = "Хаах";
            pv.Show(uidoc.Application.MainWindowHandle);
            if (pv.ResultCode == 3)
            {
                try { FlowCommon.Open(BbLiraCheckRevit.Excel(doc, r, fep)); }
                catch (Exception ex) { TaskDialog.Show(Title, "Excel бичигдсэнгүй: " + ex.Message); }
            }
            else if (pv.ResultCode == 4)
            {
                var ids = bad.Where(x => x.RevitId >= 0).Select(x => new ElementId(x.RevitId)).Distinct().Where(id => doc.GetElement(id) != null).ToList();
                uidoc.Selection.SetElementIds(ids);
                try { uidoc.ShowElements(ids); } catch { }
            }
            return Result.Succeeded;
        }

        private static string Cut(string s, int n) { s = s ?? ""; return s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        private static TextBox Text(BbDialog dlg, string label, string value)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var l = new TextBlock { Text = label, Width = 190, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(l, Dock.Left);
            var tb = new TextBox { Text = value };
            row.Children.Add(l);
            row.Children.Add(tb);
            dlg.Add(row);
            return tb;
        }

        private static string Pick()
        {
            string last = null;
            try { last = File.Exists(LastPath) ? File.ReadAllText(LastPath, Encoding.UTF8).Trim() : null; } catch { }
            var d = new Microsoft.Win32.OpenFileDialog { Title = "LIRA-ийн загвар (.fep)", Filter = "LIRA загвар (*.fep)|*.fep" };
            if (!string.IsNullOrEmpty(last) && Directory.Exists(Path.GetDirectoryName(last))) d.InitialDirectory = Path.GetDirectoryName(last);
            return d.ShowDialog() == true ? d.FileName : null;
        }
    }
}
