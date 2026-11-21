using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.BeamRebar;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;
using Grid = System.Windows.Controls.Grid;
using TextBox = System.Windows.Controls.TextBox;

namespace MglBb.HiddenCol
{
    /// <summary>
    /// «Далд баганын арматур» (хэрэглэгч 2026-11-21, «AI суралц» — B блок, бүрэн цутгамал): цутгамал ханын уулзвар дахь Г / Т / + хэлбэрийн баганад
    /// битүү хомут (гар бүрд нэг), булан / завсрын саваа, C хомут.  Ердийн «Баганын арматур»-аас ТУСДАА хэрэгсэл — тэр кодыг хөндөхгүй.
    /// Ижил тэмдэгтэй баганаас анхдагчаар НЭГ босоо мөрийг л арматурчилна (зурагт орох нь).
    /// </summary>
    internal static class HiddenColRebarFlow
    {
        private const string Title = "MGL ББ — Далд баганын арматур";
        /// <summary>Тест (gate ui:cmd=hiddencol;shot=…): цонхыг зураад хаана.</summary>
        internal static string ShotPath;

        sealed class Choice
        {
            public int CornerD = 22, MidD = 18, TieD = 10, PinD = 8;
            public double MaxSpacing = 220;
            public string Concrete = "B30";
            public bool OneStack = true, ReplaceManual = false, SkipRepeats = true;
            /// <summary>Диаметр солих түвшин, м («» = солихгүй) ба түүнээс дээшх диаметр (B блок: 27.80 → Ø18 + Ø16).</summary>
            public string UpFrom = "";
            public int UpCornerD = 18, UpMidD = 16;

            static string PathOf() { return Path.Combine(Paths.Root, "hidden-col-rebar.txt"); }

            public static Choice Load()
            {
                var c = new Choice();
                try
                {
                    string[] p = File.ReadAllText(PathOf()).Split('|');
                    c.CornerD = int.Parse(p[0]); c.MidD = int.Parse(p[1]); c.TieD = int.Parse(p[2]); c.PinD = int.Parse(p[3]);
                    c.MaxSpacing = double.Parse(p[4], CultureInfo.InvariantCulture); c.Concrete = p[5]; c.OneStack = p[6] == "1";
                    if (p.Length > 9) { c.UpFrom = p[7]; c.UpCornerD = int.Parse(p[8]); c.UpMidD = int.Parse(p[9]); }
                    if (p.Length > 10) c.SkipRepeats = p[10] != "0";
                }
                catch { }
                return c;
            }

            public void Save()
            {
                try { File.WriteAllText(PathOf(), string.Join("|", CornerD, MidD, TieD, PinD, MaxSpacing.ToString(CultureInfo.InvariantCulture), Concrete, OneStack ? "1" : "0", UpFrom, UpCornerD, UpMidD, SkipRepeats ? "1" : "0")); } catch { }
            }
        }

        /// <summary>Нэг босоо мөрийн түлхүүр: төвийн XY (100 мм-ээр).</summary>
        static string StackKey(BbHiddenColItem it)
        {
            BoundingBoxXYZ b = it.Column.get_BoundingBox(null);
            if (b == null) return it.Column.Id.Value.ToString();
            return Math.Round(BbGeom.ToMm((b.Min.X + b.Max.X) / 2) / 100) + "," + Math.Round(BbGeom.ToMm((b.Min.Y + b.Max.Y) / 2) / 100);
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var pickedIds = new HashSet<long>(uidoc.Selection.GetElementIds().Select(id => id.Value));
            List<BbHiddenColItem> all = BbHiddenColRebarGen.Collect(doc,
                new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>());
            if (all.Count == 0)
            {
                TaskDialog.Show(Title, "Далд багана (Г, Т, + хэлбэрийн огтлолтой бетон багана) алга.  Тэгш өнцөгт баганыг «Баганын арматур» товчоор арматурчилна.");
                return Result.Cancelled;
            }
            Choice ch = Choice.Load();
            var w = new Window { Title = Title, Width = 660, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize };
            var body = new StackPanel { Margin = new Thickness(14) };

            var list = new StackPanel();
            var boxes = new List<KeyValuePair<CheckBox, string>>();
            foreach (var g in all.GroupBy(x => x.Mark).OrderBy(g => g.Key, StringComparer.CurrentCulture))
            {
                int stacks = g.Select(StackKey).Distinct().Count();
                int own = g.Sum(x => x.Own), foreign = g.Sum(x => x.Foreign);
                string skip = g.Where(x => x.Skip != null).Select(x => x.Skip).FirstOrDefault();
                var cb = new CheckBox
                {
                    Content = "«" + g.Key + "»   " + string.Join(" / ", g.Select(x => x.Shape).Distinct()) + " хэлбэр, " + g.Count() + " элемент, " + stacks + " босоо мөр" +
                              (own > 0 ? "   — үүсгэсэн арматур " + own : "") + (foreign > 0 ? "   — гараар тавьсан " + foreign : "") + (skip != null ? "   — " + skip : ""),
                    IsChecked = g.Any(x => pickedIds.Contains(x.Column.Id.Value)), Margin = new Thickness(0, 2, 0, 2),
                };
                boxes.Add(new KeyValuePair<CheckBox, string>(cb, g.Key));
                list.Children.Add(cb);
            }
            body.Children.Add(BbTheme.Card("Далд багана (тэмдгээр)", new ScrollViewer { Content = list, MaxHeight = 230, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }));

            var g2 = new Grid();
            for (int i = 0; i < 4; i++) g2.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 0 ? new GridLength(215) : new GridLength(88) });
            for (int i = 0; i < 5; i++) g2.RowDefinitions.Add(new RowDefinition());
            Action<int, int, string> lab = (r, c, s) => { var tb = new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 6, 3) }; Grid.SetRow(tb, r); Grid.SetColumn(tb, c); g2.Children.Add(tb); };
            Func<int, int, string, TextBox> box = (r, c, s) => { var tb = new TextBox { Text = s, Margin = new Thickness(0, 3, 12, 3), Padding = new Thickness(3, 2, 3, 2) }; Grid.SetRow(tb, r); Grid.SetColumn(tb, c); g2.Children.Add(tb); return tb; };
            lab(0, 0, "Булангийн саваа Ø, мм"); TextBox tC = box(0, 1, ch.CornerD.ToString());
            lab(0, 2, "Завсрын саваа Ø, мм"); TextBox tM = box(0, 3, ch.MidD.ToString());
            lab(1, 0, "Хомут Ø, мм (төгсгөлд 100, дунд 200)"); TextBox tT = box(1, 1, ch.TieD.ToString());
            lab(1, 2, "C хомут Ø, мм (алхам 400)"); TextBox tP = box(1, 3, ch.PinD.ToString());
            lab(2, 0, "Савааны хамгийн их зай, мм"); TextBox tS = box(2, 1, ch.MaxSpacing.ToString(CultureInfo.InvariantCulture));
            lab(2, 2, "Бетоны анги"); TextBox tB = box(2, 3, ch.Concrete);
            lab(3, 0, "Диаметр солих түвшин, м (хоосон = үгүй)"); TextBox tU = box(3, 1, ch.UpFrom);
            lab(4, 0, "Түүнээс дээш: булангийн Ø, мм"); TextBox tUC = box(4, 1, ch.UpCornerD.ToString());
            lab(4, 2, "завсрын Ø, мм"); TextBox tUM = box(4, 3, ch.UpMidD.ToString());
            body.Children.Add(BbTheme.Card("Арматур", g2));
            body.Children.Add(new TextBlock
            {
                Text = "Гар бүрд нэг битүү хомут; хомутын булан ба гаруудын уулзварт булангийн саваа, урт талын завсарт завсрын саваа, завсрын хос саваанд C хомут.  " +
                       "Завсрын саваа шалнаас, булангийн саваа дээр нь залгагдана; зөрүүлгийн урт албомын хүснэгтээр (бетоны ангиар).  Дээш гарах хэсэг дотогш тахирлагдана.",
                TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Muted, Margin = new Thickness(2, 0, 2, 8),
            });
            var one = new CheckBox { Content = "Ижил тэмдэгтэй баганаас НЭГ босоо мөрийг л арматурчлах (сонгосон багана байвал түүний мөр)", IsChecked = ch.OneStack, Margin = new Thickness(2, 2, 0, 4) };
            var repl = new CheckBox { Content = "Гараар тавьсан далд баганын арматурыг солих (ханын арматурт хүрэхгүй)", IsChecked = false, Margin = new Thickness(2, 2, 0, 10) };
            var rep = new CheckBox { Content = "Давтагдах давхрыг алгасах (огтлол, өндөр, диаметр ижил бол эхний давхар л — инженерийн загварын адил)", IsChecked = ch.SkipRepeats, Margin = new Thickness(2, 2, 0, 4) };
            body.Children.Add(one); body.Children.Add(rep); body.Children.Add(repl);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "Үүсгэх", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Болих", IsCancel = true };
            btns.Children.Add(ok); btns.Children.Add(cancel);
            BbTheme.Buttons(btns, "Үүсгэх");
            body.Children.Add(btns);
            w.Content = BbTheme.Frame(w, "Далд баганын арматур", "Цутгамал ханын уулзвар дахь Г, Т, + хэлбэрийн багана — «Баганын арматур»-аас тусдаа", body);
            try { new System.Windows.Interop.WindowInteropHelper(w).Owner = uidoc.Application.MainWindowHandle; } catch { }

            bool go = false;
            ok.Click += (s, e) =>
            {
                int a, b, c, d; double sp;
                if (!int.TryParse(tC.Text.Trim(), out a) || !int.TryParse(tM.Text.Trim(), out b) || !int.TryParse(tT.Text.Trim(), out c) || !int.TryParse(tP.Text.Trim(), out d) ||
                    !double.TryParse(tS.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out sp) ||
                    a < 10 || a > 40 || b < 10 || b > 40 || c < 6 || c > 16 || d < 6 || d > 16 || sp < 80 || sp > 400)
                { MessageBox.Show(w, "Саваа Ø 10…40 мм, хомут Ø 6…16 мм, хамгийн их зай 80…400 мм байна.", Title); return; }
                try { BbRebarCode.Lap(a, BbSteel.A400, tB.Text.Trim()); }
                catch { MessageBox.Show(w, "Бетоны анги танигдсангүй (жишээ нь B30).", Title); return; }
                int uc = ch.UpCornerD, um = ch.UpMidD; double ul;
                string ut = tU.Text.Trim().Replace(',', '.');
                if (ut.Length > 0 && (!double.TryParse(ut, NumberStyles.Float, CultureInfo.InvariantCulture, out ul) || !int.TryParse(tUC.Text.Trim(), out uc) || !int.TryParse(tUM.Text.Trim(), out um) || uc < 10 || uc > 40 || um < 10 || um > 40))
                { MessageBox.Show(w, "Диаметр солих түвшин тоо (жишээ нь 27.80), түүнээс дээшх Ø 10…40 мм байна.", Title); return; }
                ch.UpFrom = ut; ch.UpCornerD = uc; ch.UpMidD = um;
                if (!boxes.Any(x => x.Key.IsChecked == true)) { MessageBox.Show(w, "Дор хаяж нэг тэмдэг сонгоно уу.", Title); return; }
                ch.CornerD = a; ch.MidD = b; ch.TieD = c; ch.PinD = d; ch.MaxSpacing = sp; ch.Concrete = tB.Text.Trim();
                ch.OneStack = one.IsChecked == true; ch.ReplaceManual = repl.IsChecked == true; ch.SkipRepeats = rep.IsChecked == true;
                go = true;
                w.Close();
            };
            if (ShotPath != null)
            {
                string shot = ShotPath;
                w.ContentRendered += (s, e) =>
                {
                    try
                    {
                        var fe = (FrameworkElement)w.Content;
                        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(fe.ActualWidth * 1.5), (int)Math.Ceiling(fe.ActualHeight * 1.5), 144, 144, System.Windows.Media.PixelFormats.Pbgra32);
                        rtb.Render(fe);
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                        using (var fs = File.Create(shot)) enc.Save(fs);
                    }
                    catch { }
                    w.Close();
                };
            }
            w.ShowDialog();
            if (!go) return Result.Cancelled;
            ch.Save();

            var marks = new HashSet<string>(boxes.Where(x => x.Key.IsChecked == true).Select(x => x.Value), StringComparer.Ordinal);
            var todo = new List<BbHiddenColItem>();
            foreach (var g in all.Where(x => marks.Contains(x.Mark)).GroupBy(x => x.Mark))
            {
                if (!ch.OneStack) { todo.AddRange(g); continue; }
                var stacks = g.GroupBy(StackKey).ToList();
                // Сонгосон баганын мөр; үгүй бол аль хэдийн арматуртай мөр (өмнө зурсан нь); үгүй бол хамгийн олон давхартай нь.
                var pick = stacks.FirstOrDefault(s => s.Any(x => pickedIds.Contains(x.Column.Id.Value)))
                    ?? stacks.OrderByDescending(s => s.Sum(x => x.Own + x.Foreign)).ThenByDescending(s => s.Count()).ThenBy(s => s.Key, StringComparer.Ordinal).First();
                todo.AddRange(pick);
            }
            var preset = new BbHiddenColPreset { CornerD = ch.CornerD, MidD = ch.MidD, TieD = ch.TieD, PinD = ch.PinD, MaxSpacing = ch.MaxSpacing };
            double upFrom = ch.UpFrom.Length > 0 ? double.Parse(ch.UpFrom, CultureInfo.InvariantCulture) : double.NaN;
            var notes = new List<string>();
            var lines = new List<string>();
            int made = 0, failed = 0, kept = 0;
            Func<BbHiddenColItem, BbHiddenColPreset> pOf = it2 => BbHiddenColRebarGen.PresetFor(preset, upFrom, ch.UpCornerD, ch.UpMidD, it2);
            var skipRep = new HashSet<long>();
            if (ch.SkipRepeats) foreach (var g in todo.GroupBy(x => x.Mark + "|" + StackKey(x))) skipRep.UnionWith(BbHiddenColRebarGen.Repeats(g, pOf));
            if (skipRep.Count > 0)
                using (var t0 = new Transaction(doc, "MGL ББ: далд багана — давтагдах давхар"))
                {
                    t0.Start();
                    foreach (BbHiddenColItem it2 in todo.Where(x => skipRep.Contains(x.Column.Id.Value))) BbHiddenColRebarGen.ClearOwn(doc, it2);
                    t0.Commit();
                }
            foreach (BbHiddenColItem it in todo.Where(x => !skipRep.Contains(x.Column.Id.Value)).OrderBy(x => x.Mark, StringComparer.CurrentCulture).ThenBy(x => x.ZBase))
            {
                BbHiddenColItem x = it;
                string tag = it.Mark + " " + it.Level;
                lines.Add(TaskDrawFlow.Step(doc, "MGL ББ: далд баганын арматур " + tag, tag, d => BbHiddenColRebarGen.Generate(d, x, pOf(x), ch.Concrete, ch.ReplaceManual), ref made, ref failed, ref kept, notes));
            }
            // Алдаа, анхааруулгагүй бол цонхгүй (хэрэглэгч: хэрэгсэл цэвэр дуусвал үр дүнгийн цонх хэрэггүй).
            List<string> warn = notes.Where(n => n.IndexOf("үүсгэж чадсангүй", StringComparison.Ordinal) >= 0 || n.IndexOf("алдаа", StringComparison.Ordinal) >= 0 || n.IndexOf("алгас", StringComparison.Ordinal) >= 0 ||
                                                 n.IndexOf("багтахгүй", StringComparison.Ordinal) >= 0 || n.IndexOf("буцаа", StringComparison.Ordinal) >= 0 || n.IndexOf("алга", StringComparison.Ordinal) >= 0).Distinct().ToList();
            if (failed > 0 || warn.Count > 0 || made + kept == 0)
                new TaskDialog(Title)
                {
                    MainInstruction = todo.Count + " далд багана: " + made + " арматурын олонлог үүсгэв" + (kept > 0 ? ", " + kept + " хэвээр" : "") + (failed > 0 ? "; алдаа " + failed : "") + ".",
                    MainContent = string.Join(Environment.NewLine, lines.Where(l => l.StartsWith("✗", StringComparison.Ordinal)).Concat(warn).Take(18)),
                }.Show();
            return made + kept > 0 ? Result.Succeeded : Result.Cancelled;
        }
    }
}
