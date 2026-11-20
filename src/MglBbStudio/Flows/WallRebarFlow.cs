using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Generate;
using MglBb.RevitSide;
using MglBb.BeamRebar;
using Grid = System.Windows.Controls.Grid;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;

namespace MglBb.WallRebar
{
    /// <summary>
    /// «Ханын арматур» (хэрэглэгч 2026-11-20, заавар 10: «давхар бүрийн арматурыг диаметр, алхамыг зааж өгөх боломжтой … ашиглахад цэгцтэй,
    /// ойлгомжтой»): хана (тэмдгээр эсвэл сонгосон) → босоо эгнээний давхар бүрд Ø ба алхам → доороос дээш үүсгэнэ.  Дүрмүүд
    /// <see cref="BbWallRebarGen"/>-д (баганад зоох, гаргалгаан дээр суух, Ø ≥ 18 муфт, нээлхийн хүчитгэл, П саваа, C хомут).
    /// </summary>
    internal static class WallRebarFlow
    {
        private const string Title = "MGL ББ — Ханын арматур";
        /// <summary>Туршилт (gate «ui:cmd=wallrebar;shot=файл»): цонх зурагдмагц PNG болгон хадгалаад хаагдана — юу ч үүсгэхгүй.</summary>
        internal static string ShotPath;

        sealed class Row
        {
            public Wall Wall;
            public CheckBox Pick;
            public TextBox D, S, DH, SH;      // босоо Ø / алхам, хэвтээ Ø / алхам
        }

        /// <summary>Одоо байгаа өөрийн торны Ø ба алхам чиглэлээр (<paramref name="vertical"/>: босоо / хэвтээ саваа; хамгийн олон саваатай голч); байхгүй бол 0.</summary>
        static void Existing(Document doc, Wall w, bool vertical, out int d, out double step)
        {
            d = 0; step = 0;
            try
            {
                var g = BbBeamRebarGen.RebarsOf(doc, w).Where(r =>
                    {
                        if (!BbBeamRebarGen.IsOwn(r) || !(doc.GetElement(r.GetShapeId()) is RebarShape sh) || sh.RebarStyle != RebarStyle.Standard || r.LayoutRule == RebarLayoutRule.Single || r.Quantity < 5) return false;
                        IList<Curve> cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                        Curve c = cs.OrderByDescending(x => x.Length).FirstOrDefault();
                        if (c == null) return false;
                        bool vert = Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z) > 0.7 * c.Length;
                        return vert == vertical;
                    })
                    .GroupBy(r => (int)Math.Round(BbGeom.ToMm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0)))
                    .OrderByDescending(x => x.Sum(r => r.Quantity)).FirstOrDefault();
                if (g == null) return;
                d = g.Key;
                step = Math.Round(BbGeom.ToMm(g.OrderByDescending(r => r.Quantity).First().MaxSpacing) / 10) * 10;
            }
            catch { }
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<Wall> picked = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<Wall>().Where(BbPlates.IsWallHost).ToList();
            List<Wall> marked = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>()
                .Where(x => BbPlates.IsWallHost(x) && BbGeom.Mark(x).Length > 0).ToList();
            if (picked.Count == 0 && marked.Count == 0)
            {
                TaskDialog.Show(Title, "Тэмдэг (Mark)-тэй цутгамал хана алга.  Хананд тэмдэг өгөх (жишээ нь «ЦХ-1») эсвэл ханаа сонгоод дахин ажиллуулна уу.");
                return Result.Cancelled;
            }
            // Сонголтууд: сонгосон ханын эгнээ + тэмдэг бүрийн (хамгийн доод хананаас эхэлсэн) эгнээ.
            var seeds = new List<KeyValuePair<string, Wall>>();
            foreach (Wall p in picked) seeds.Add(new KeyValuePair<string, Wall>("Сонгосон хана" + (BbGeom.Mark(p).Length > 0 ? " «" + BbGeom.Mark(p) + "»" : " #" + p.Id.Value), p));
            foreach (var g in marked.GroupBy(x => BbGeom.Mark(x)).OrderBy(x => x.Key, StringComparer.Ordinal))
                seeds.Add(new KeyValuePair<string, Wall>(g.Key, g.OrderBy(x => x.get_BoundingBox(null)?.Min.Z ?? 0).First()));

            var w = new Window { Title = Title, Width = 820, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize };
            var body = new StackPanel { Margin = new Thickness(14) };
            var combo = new ComboBox { Margin = new Thickness(0, 2, 0, 2), MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var s in seeds) combo.Items.Add(s.Key);
            body.Children.Add(BbTheme.Card("Хана (тэмдгээр — босоо эгнээг бүхэлд нь)", combo));

            // Хурдан бөглөлт: тэмдэглэсэн давхруудад Ø, алхам.
            var quick = new StackPanel { Orientation = Orientation.Horizontal };
            Func<string, UIElement> ql = t => new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            var qD = new TextBox { Width = 40, Text = "16", Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 6, 0) };
            var qS = new TextBox { Width = 48, Text = "200", Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 12, 0) };
            var qDH = new TextBox { Width = 40, Text = "16", Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 6, 0) };
            var qSH = new TextBox { Width = 48, Text = "200", Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 12, 0) };
            var qApply = new Button { Content = "Тэмдэглэсэн давхарт тавих", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            var qAll = new Button { Content = "Бүгдийг тэмдэглэх / болих", Padding = new Thickness(10, 3, 10, 3) };
            quick.Children.Add(ql("Босоо Ø")); quick.Children.Add(qD); quick.Children.Add(ql("а")); quick.Children.Add(qS);
            quick.Children.Add(ql("Хэвтээ Ø")); quick.Children.Add(qDH); quick.Children.Add(ql("а")); quick.Children.Add(qSH);
            quick.Children.Add(qApply); quick.Children.Add(qAll);

            var table = new StackPanel();
            var rows = new List<Row>();
            var tablePanel = new StackPanel();
            tablePanel.Children.Add(quick);
            var head = new Grid { Margin = new Thickness(0, 10, 0, 2) };
            double[] widths = { 30, 215, 90, 70, 75, 95, 75, 95 };
            string[] heads = { "", "Давхар (түвшин, м)", "Тэмдэг", "Зузаан", "Босоо Ø", "Босоо алхам", "Хэвтээ Ø", "Хэвтээ алхам" };
            for (int i = 0; i < widths.Length; i++)
            {
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[i]) });
                var tb = new TextBlock { Text = heads[i], FontWeight = FontWeights.SemiBold };
                Grid.SetColumn(tb, i); head.Children.Add(tb);
            }
            tablePanel.Children.Add(head);
            tablePanel.Children.Add(new ScrollViewer { Content = table, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            body.Children.Add(BbTheme.Card("Давхар бүрийн арматур — босоо ба хэвтээ торыг тус тусад нь (хоёр нүүрт ижил)", tablePanel));

            Action fill = () =>
            {
                table.Children.Clear(); rows.Clear();
                if (combo.SelectedIndex < 0) return;
                List<Wall> stack = BbWallRebarGen.Stack(doc, seeds[combo.SelectedIndex].Value);
                // Дээд давхар дээр, доод давхар доор (зурагтай ижил).
                foreach (Wall x in Enumerable.Reverse(stack))
                {
                    BoundingBoxXYZ b = x.get_BoundingBox(null);
                    Existing(doc, x, true, out int ed, out double es);
                    Existing(doc, x, false, out int edh, out double esh);
                    if (edh == 0) { edh = ed; esh = es; }
                    if (ed == 0) { ed = edh; es = esh; }
                    bool manual = BbBeamRebarGen.RebarsOf(doc, x).Any(r => !BbBeamRebarGen.IsOwn(r));
                    var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                    for (int i = 0; i < widths.Length; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[i]) });
                    var row = new Row
                    {
                        Wall = x,
                        Pick = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center },
                        D = new TextBox { Text = (ed > 0 ? ed : 16).ToString(), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(3, 1, 3, 1) },
                        S = new TextBox { Text = (es > 0 ? es : 200).ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(3, 1, 3, 1) },
                        DH = new TextBox { Text = (edh > 0 ? edh : 16).ToString(), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(3, 1, 3, 1) },
                        SH = new TextBox { Text = (esh > 0 ? esh : 200).ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(3, 1, 3, 1) },
                    };
                    string lvl = ((doc.GetElement(x.LevelId) as Level)?.Name ?? "") + "   /" + BbNames.LevelText(b.Min.Z * 304.8) + " ÷ " + BbNames.LevelText(b.Max.Z * 304.8) + "/";
                    var els = new UIElement[]
                    {
                        row.Pick,
                        new TextBlock { Text = lvl, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = BbGeom.Mark(x) + (manual ? "  (гар арматуртай)" : ""), VerticalAlignment = VerticalAlignment.Center, Foreground = manual ? BbTheme.Muted : null },
                        new TextBlock { Text = Math.Round(BbGeom.ToMm(x.Width)) + " мм", VerticalAlignment = VerticalAlignment.Center },
                        row.D, row.S, row.DH, row.SH,
                    };
                    for (int i = 0; i < els.Length; i++) { Grid.SetColumn(els[i], i); g.Children.Add(els[i]); }
                    table.Children.Add(g);
                    rows.Add(row);
                }
            };
            combo.SelectionChanged += (s, e) => fill();
            combo.SelectedIndex = 0;
            qApply.Click += (s, e) => { foreach (Row r in rows.Where(x => x.Pick.IsChecked == true)) { r.D.Text = qD.Text.Trim(); r.S.Text = qS.Text.Trim(); r.DH.Text = qDH.Text.Trim(); r.SH.Text = qSH.Text.Trim(); } };
            qAll.Click += (s, e) => { bool any = rows.Any(x => x.Pick.IsChecked != true); foreach (Row r in rows) r.Pick.IsChecked = any; };

            var opts = new StackPanel();
            var tieRow = new StackPanel { Orientation = Orientation.Horizontal };
            var tD = new TextBox { Width = 50, Text = BbWallRebarGen.TieD.ToString(), Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 12, 0) };
            var tS = new TextBox { Width = 60, Text = BbWallRebarGen.TieStep.ToString(CultureInfo.InvariantCulture), Padding = new Thickness(3, 2, 3, 2) };
            tieRow.Children.Add(ql("C хомут Ø, мм")); tieRow.Children.Add(tD); tieRow.Children.Add(ql("алхам (дагуу ба өндрөөр), мм")); tieRow.Children.Add(tS);
            opts.Children.Add(tieRow);
            // Дээш гарах урт — эхлээд сурсан (гаргалгаанаас уншсан) / одоогийн анхдагч утгыг санал болгоно; хэрэглэгч засна.
            var projRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var pA = new TextBox { Width = 55, Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 6, 0) };
            var pB = new TextBox { Width = 55, Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 14, 0) };
            var pL = new TextBox { Width = 55, Padding = new Thickness(3, 2, 3, 2), Text = BbWallRebarGen.LapUp.ToString(CultureInfo.InvariantCulture) };
            projRow.Children.Add(ql("Дээш гарах урт, мм — муфт (Ø18 ба дээш): нэг нүүрт")); projRow.Children.Add(pA); projRow.Children.Add(ql("нөгөө нүүрт")); projRow.Children.Add(pB);
            projRow.Children.Add(ql("зөрүүлэг (Ø16 ба доош)")); projRow.Children.Add(pL);
            opts.Children.Add(projRow);
            var projHint = new TextBlock { Foreground = BbTheme.Muted, Margin = new Thickness(0, 2, 0, 0) };
            opts.Children.Add(projHint);
            Action fillProj = () =>
            {
                if (combo.SelectedIndex < 0) return;
                double[] pj = BbWallRebarGen.DetectProj(doc, seeds[combo.SelectedIndex].Value, out bool det);
                pA.Text = pj[0].ToString("0"); pB.Text = pj[1].ToString("0");
                projHint.Text = det ? "Муфтын гарах уртыг суурийн гаргалгаанаас уншлаа (шатлал хэвээр үргэлжилнэ)." : "Гаргалгаа олдсонгүй — анхдагч шатлал 2000 / 1000.";
            };
            combo.SelectionChanged += (s2, e2) => fillProj();
            fillProj();
            var stock = new CheckBox
            {
                Content = new TextBlock { Text = "Босоо савааг тайралтаар тооцох — уртыг 12 м-ийн бүхэл хуваагдал (6, 4, 3 м …) болгож залгаасыг ≤ 300 мм доошлуулна", TextWrapping = TextWrapping.Wrap },
                Margin = new Thickness(0, 8, 0, 0),
            };
            opts.Children.Add(stock);
            opts.Children.Add(new TextBlock
            {
                Text = "Дүрэм: босоо Ø18 ба дээш — муфтээр (гаргалгааны шатлалаар), Ø16 ба доош — зөрүүлгээр, доод давхрын оройгоос 0 зайтай.  Хэвтээ саваа баганад шулуун "
                     + "(урт хүрэхгүй бол матаж), хөндлөн хананд матаж зоогдоно.  Нээлхийд нэг шат том голчийн 2 саваа (50 мм алхамтай) ба П саваа.  Зөвхөн хучилттай нийлсэн "
                     + "орой / ёроолд саваа хучилт руу матагдана.  Тэмдэглээгүй давхрыг хөндөхгүй; гараар тавьсан арматурыг хөндөхгүй.",
                TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Muted, Margin = new Thickness(0, 8, 0, 0),
            });
            body.Children.Add(BbTheme.Card("Сонголт", opts));

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "Үүсгэх", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Болих", IsCancel = true };
            btns.Children.Add(ok); btns.Children.Add(cancel);
            BbTheme.Buttons(btns, "Үүсгэх");
            body.Children.Add(btns);
            w.Content = BbTheme.Frame(w, "Ханын арматур", "Цутгамал ханын хоёр нүүрний тор — давхар бүрд диаметр, алхмаар", body);
            try { new System.Windows.Interop.WindowInteropHelper(w).Owner = uidoc.Application.MainWindowHandle; } catch { }

            var jobs = new List<Tuple<Wall, int, double, int, double>>();
            int tieD = BbWallRebarGen.TieD;
            double tieS = BbWallRebarGen.TieStep;
            bool go = false, stockCut = false;
            double projA = 0, projB = 0, lapUp = 0;
            ok.Click += (s, e) =>
            {
                jobs.Clear();
                foreach (Row r in rows.Where(x => x.Pick.IsChecked == true))
                {
                    if (!int.TryParse(r.D.Text.Trim(), out int d) || !double.TryParse(r.S.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double st)
                        || !int.TryParse(r.DH.Text.Trim(), out int dh) || !double.TryParse(r.SH.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double sth)
                        || d < 8 || d > 40 || st < 50 || st > 600 || dh < 8 || dh > 40 || sth < 50 || sth > 600)
                    { MessageBox.Show(w, "Диаметр 8…40 мм, алхам 50…600 мм байна (босоо, хэвтээ хоёуланд).", Title); return; }
                    jobs.Add(Tuple.Create(r.Wall, d, st, dh, sth));
                }
                if (jobs.Count == 0) { MessageBox.Show(w, "Дор хаяж нэг давхар тэмдэглэнэ үү.", Title); return; }
                if (!int.TryParse(tD.Text.Trim(), out tieD) || !double.TryParse(tS.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out tieS) || tieD < 0 || tieD > 16 || (tieD > 0 && (tieS < 100 || tieS > 1000)))
                { MessageBox.Show(w, "C хомут: Ø 6…16 мм (0 = хомутгүй), алхам 100…1000 мм байна.", Title); return; }
                if (!double.TryParse(pA.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out projA) || !double.TryParse(pB.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out projB)
                    || !double.TryParse(pL.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out lapUp) || projA < 500 || projA > 4000 || projB < 500 || projB > 4000 || lapUp < 300 || lapUp > 3000)
                { MessageBox.Show(w, "Дээш гарах урт: муфт 500…4000 мм, зөрүүлэг 300…3000 мм байна.", Title); return; }
                stockCut = stock.IsChecked == true;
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
                        using (var fs = System.IO.File.Create(shot)) enc.Save(fs);
                    }
                    catch { }
                    w.Close();
                };
            }
            w.ShowDialog();
            if (!go) return Result.Cancelled;

            // Доороос дээш: дээд / доод давхрын голчийг хүснэгтээс (тэмдэглээгүй бол одоо байгаа арматураас) — муфт / зөрүүлгийн шилжилтэд.
            var dOf = jobs.ToDictionary(j => j.Item1.Id.Value, j => j.Item2);
            Func<Wall, int> DiaOf = x =>
            {
                if (x == null) return 0;
                if (dOf.TryGetValue(x.Id.Value, out int v)) return v;
                Existing(doc, x, true, out int ed, out double _);
                return ed;
            };
            var notes = new List<string>();
            var lines = new List<string>();
            int made = 0, failed = 0, kept = 0;
            foreach (var j in jobs.OrderBy(x => x.Item1.get_BoundingBox(null)?.Min.Z ?? 0))
            {
                Wall x = j.Item1;
                int d = j.Item2;
                double st = j.Item3;
                var o = new BbWallRebarGen.Opts { DAbove = DiaOf(BbWallRebarGen.Above(doc, x)), DBelow = DiaOf(BbWallRebarGen.Below(doc, x)), StockCut = stockCut, DH = j.Item4, StepH = j.Item5, ProjA = projA, ProjB = projB, LapUpMm = lapUp };
                string tag = (BbGeom.Mark(x).Length > 0 ? BbGeom.Mark(x) : "#" + x.Id.Value) + " " + ((doc.GetElement(x.LevelId) as Level)?.Name ?? "");
                lines.Add(TaskDrawFlow.Step(doc, "MGL ББ: ханын арматур " + tag, tag, dd => BbWallRebarGen.Generate(dd, x, d, st, tieD, tieS, tieS, null, o), ref made, ref failed, ref kept, notes));
            }
            FlowCommon.Summary(uidoc, "Ханын арматур", made + " арматурын олонлог үүсгэв" + (kept > 0 ? ", " + kept + " хэвээр" : "") + (failed > 0 ? ", " + failed + " бүтэлгүй" : "") + ".",
                lines.Concat(notes.Where(n => n.IndexOf("позиц ", StringComparison.Ordinal) < 0).Distinct().Take(30)), null);
            return made + kept > 0 ? Result.Succeeded : Result.Cancelled;
        }
    }
}
