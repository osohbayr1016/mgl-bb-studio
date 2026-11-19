using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using CheckBox = System.Windows.Controls.CheckBox;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>
    /// «LIRA → Загвар»: LIRA-ийн тооцооны загварын (.fep) огтлолыг адилтгаж Revit-д багана, дамнуруу, хучилт, хана үүсгэнэ.
    /// 1) сонголт → 2) .fep сонгох → 3) урьдчилсан жагсаалт (огтлол бүр → Revit-ийн төрөл, тоо) → 4) үүсгэх (Ctrl+Z-ээр нэг алхмаар буцна).
    /// </summary>
    internal static class LiraModelFlow
    {
        private const string Title = "MGL ББ — LIRA → Загвар";
        private static string LastPath { get { return Path.Combine(Paths.Root, "lira-model-source.txt"); } }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            if (doc.IsFamilyDocument) { TaskDialog.Show(Title, "Төслийн (project) файлд ажиллана — family засварлагчид биш."); return Result.Cancelled; }
            int prev = BbLiraBuild.Previous(doc).Count;
            var dlg = new BbDialog(Title, "LIRA-ийн тооцооны загварын саваа, хавтангийн огтлолыг адилтгаж Revit-д бүтцийн элемент үүсгэнэ: босоо саваа → багана, бусад саваа → дамнуруу " +
                "(нэг шулуун дээрх ижил огтлолтой FE-г нэгтгэж, баганаар тасална), хэвтээ хавтан → хучилт, босоо хавтан → хана (давхар бүрээр).  Тэгш өнцөгт бетон огтлол — " +
                "төслийн / номын сангийн family-г «LIRA b×h» төрлөөр, ган ба бусад огтлол — LIRA-ийн хэлбэрээр шинэ family («MGL LIRA …»).", 600);
            dlg.Section("Үүсгэх");
            CheckBox cCol = dlg.Check("Багана", true), cBeam = dlg.Check("Дамнуруу, налуу саваа", true), cFloor = dlg.Check("Хучилт (хэвтээ хавтан)", true), cWall = dlg.Check("Хана (босоо хавтан)", true);
            dlg.Section("Байрлал");
            ComboBox pos = dlg.Combo("LIRA-ийн тэнхлэг / хавтгай", new[] { "Огтлолын төв (тооцооны схемтэй яг адил)", "Дамнуруу, хучилтын дээд тал" }, 0);
            TextBox off = Text(dlg, "Шилжилт X, Y, Z (мм)", "0, 0, 0", "LIRA-ийн (0,0,0) цэг Revit-ийн аль цэгт байхыг заана.  Ихэвчлэн 0, 0, 0.");
            CheckBox cLev = dlg.Check("Давхрын түвшин байхгүй бол үүсгэх («LIRA +3.250» гэх мэт)", true, "LIRA-ийн хучилт, дамнуруу олонтой өндрүүд.  5 мм-ийн дотор түвшин байвал түүнийг ашиглана.");
            CheckBox cInWall = dlg.Check("Хананы дотор загварчилсан баганыг алгасах", true, "LIRA-д хананы хавтгайд суулгасан саваа — Revit-д хана тэднийг бүрэн залгидаг.");
            CheckBox cRep = dlg.Check("Өмнө нь энэ хэрэгслээр үүсгэснийг солих" + (prev > 0 ? " (" + prev + " элемент)" : ""), true, "Comments «MGL-LIRA …»-тэй элементүүд.  Гараар хийснийг хөндөхгүй.");
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            double[] dxyz = ParseOffset(off.Text);
            if (dxyz == null) { TaskDialog.Show(Title, "Шилжилтийг «X, Y, Z» (мм) хэлбэрээр бичнэ үү."); return Result.Cancelled; }
            var o = new BbLiraBuild.Options
            {
                Columns = cCol.IsChecked == true, Beams = cBeam.IsChecked == true, Floors = cFloor.IsChecked == true, Walls = cWall.IsChecked == true,
                TopAligned = pos.SelectedIndex == 1, Dx = dxyz[0], Dy = dxyz[1], Dz = dxyz[2], CreateLevels = cLev.IsChecked == true,
                SkipInWall = cInWall.IsChecked == true, Replace = cRep.IsChecked == true,
            };
            if (!o.Columns && !o.Beams && !o.Floors && !o.Walls) { TaskDialog.Show(Title, "Үүсгэх элемент сонгоогүй байна."); return Result.Cancelled; }

            string fep = Pick();
            if (fep == null) return Result.Cancelled;
            try { File.WriteAllText(LastPath, fep, Encoding.UTF8); } catch { }
            BbLiraModel m;
            BbLiraModel.Plan plan;
            try
            {
                m = BbLiraModel.Parse(BbLiraBuild.ReadGeometry(fep));
                plan = m.Build();
            }
            catch (Exception ex) { TaskDialog.Show(Title, "LIRA-ийн загварыг уншиж чадсангүй:" + Environment.NewLine + ex.Message); return Result.Cancelled; }
            if (plan.Members.Count == 0 && plan.Panels.Count == 0) { TaskDialog.Show(Title, "«" + Path.GetFileName(fep) + "»-д саваа, хавтан олдсонгүй."); return Result.Cancelled; }

            // Урьдчилсан жагсаалт.
            var pv = new BbDialog(Title, "«" + Path.GetFileName(fep) + "»: " + m.Nodes.Count + " зангилаа, " + m.Bars.Count + " саваа, " + m.Plates.Count + " хавтангийн FE → " +
                plan.Columns + " багана, " + plan.Beams + " дамнуруу, " + plan.Floors + " хучилт, " + plan.Walls + " хана.", 820);
            pv.Note("Давхрын түвшин: " + (plan.Levels.Count == 0 ? "—" : string.Join(", ", plan.Levels.Select(z => (z / 1000).ToString("+0.000;−0.000", CultureInfo.InvariantCulture)))));
            pv.List(Preview(doc, m, plan, o), Math.Min(420, 60 + 18 * m.Sections.Count));
            if (plan.InWall.Count > 0) pv.Note(plan.InWall.Count + " багана хананы дотор байна" + (o.SkipInWall ? " — алгасна." : " — үүсгэнэ."));
            foreach (string n in plan.Notes) pv.Note(n);
            pv.OkButton.Content = "Үүсгэх";
            if (!pv.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;

            var rep = new BbLiraBuild.Report();
            using (var g = new TransactionGroup(doc, "MGL ББ: LIRA → Загвар"))
            {
                g.Start();
                try
                {
                    BbLiraBuild.TypeMap map = BbLiraBuild.PrepareTypes(doc, m, plan, o, rep);
                    using (var t = new Transaction(doc, "MGL ББ: LIRA элементүүд"))
                    {
                        t.Start();
                        FlowCommon.Swallow(t);
                        BbLiraBuild.Build(doc, m, plan, map, o, rep);
                        BbSwallowWarnings.LastErrors.Clear();
                        if (t.Commit() != TransactionStatus.Committed)
                        {
                            g.RollBack();
                            TaskDialog.Show(Title, "Revit өөрчлөлтийг буцаалаа — юу ч үүсээгүй." + Environment.NewLine + string.Join(Environment.NewLine, BbSwallowWarnings.LastErrors.Take(5)));
                            return Result.Failed;
                        }
                    }
                    g.Assimilate();
                }
                catch (Exception ex)
                {
                    if (g.HasStarted()) g.RollBack();
                    TaskDialog.Show(Title, "Үүсгэж чадсангүй — юу ч өөрчлөгдсөнгүй:" + Environment.NewLine + ex.Message);
                    return Result.Failed;
                }
            }
            var lines = new List<string>
            {
                "Багана " + rep.Columns + ", дамнуруу " + rep.Beams + ", хучилт " + rep.Floors + ", хана " + rep.Walls + (rep.Openings > 0 ? " (нүх " + rep.Openings + ")" : "") + ".",
            };
            if (rep.Families > 0 || rep.Types > 0) lines.Add("Шинэ family " + rep.Families + ", шинэ төрөл " + rep.Types + ".");
            if (rep.Levels > 0) lines.Add("Шинэ түвшин " + rep.Levels + ".");
            if (rep.Replaced > 0) lines.Add("Өмнөх " + rep.Replaced + " элементийг сольсон.");
            if (rep.InWallSkipped > 0) lines.Add("Хананы доторх " + rep.InWallSkipped + " баганыг алгасав.");
            if (rep.Failed > 0) lines.Add(rep.Failed + " элемент үүссэнгүй / устгагдсангүй.");
            lines.AddRange(rep.Notes.Take(10));
            TaskDialog.Show(Title, string.Join(Environment.NewLine, lines) + Environment.NewLine + Environment.NewLine +
                "Элемент бүрийн Comments: «MGL-LIRA | огтлол | FE дугаар».  Ctrl+Z нэг алхмаар буцаана.");
            return Result.Succeeded;
        }

        /// <summary>Огтлол бүр → Revit-д юу болох, хэдэн элемент.</summary>
        private static List<string> Preview(Document doc, BbLiraModel m, BbLiraModel.Plan plan, BbLiraBuild.Options o)
        {
            var rows = new List<string> { string.Format("{0,-34} {1,-30} {2,7} {3,8} {4,7} {5,5}", "LIRA огтлол", "Revit", "багана", "дамнуруу", "хучилт", "хана") };
            foreach (LiraSection s in m.Sections.Values.OrderBy(x => x.Index))
            {
                int c = plan.Members.Count(x => x.Section == s.Index && x.Kind == LiraMemberKind.Column && !(o.SkipInWall && plan.InWall.Contains(x)));
                int b = plan.Members.Count(x => x.Section == s.Index && x.Kind == LiraMemberKind.Beam);
                int f = plan.Panels.Count(x => x.Section == s.Index && x.Kind == LiraPanelKind.Floor), w = plan.Panels.Count(x => x.Section == s.Index && x.Kind == LiraPanelKind.Wall);
                if (c + b + f + w == 0) continue;
                string target = s.Shape == LiraShape.Plate ? "хучилт / хана «" + s.Label + "»"
                    : s.Shape == LiraShape.Rect || s.Shape == LiraShape.Round ? "бетон family «" + s.Label + "»"
                    : "шинэ family «" + s.Label + "»";
                string name = (s.Kind ?? "").Trim();
                if (name.Length > 33) name = name.Substring(0, 32) + "…";
                if (target.Length > 30) target = target.Substring(0, 29) + "…";
                rows.Add(string.Format("{0,-34} {1,-30} {2,7} {3,8} {4,7} {5,5}", name, target, c, b, f, w));
            }
            return rows;
        }

        private static TextBox Text(BbDialog dlg, string label, string value, string tip)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var l = new TextBlock { Text = label, Width = 190, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(l, Dock.Left);
            var tb = new TextBox { Text = value, ToolTip = tip };
            row.Children.Add(l);
            row.Children.Add(tb);
            dlg.Add(row);
            return tb;
        }

        internal static double[] ParseOffset(string s)
        {
            string[] p = (s ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 0) return new double[3];
            if (p.Length != 3) return null;
            var r = new double[3];
            for (int i = 0; i < 3; i++) if (!double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out r[i])) return null;
            return r;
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
