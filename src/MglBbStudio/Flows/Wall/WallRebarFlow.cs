using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
            /// <summary>Дээш гарах урт (муфт: «нүүр 1 / нүүр 2», зөрүүлэг: нэг тоо) ба одоо санал болгож буй утга (хэрэглэгч засаагүй бол Ø солигдоход дагана).</summary>
            public TextBox P;
            public string PDefault;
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

        /// <summary>Мөрийн нэг ажил: хана, босоо Ø / алхам, хэвтээ Ø / алхам, муфтын гарах урт (нүүр бүр) эсвэл зөрүүлгийн урт.</summary>
        sealed class Job
        {
            public Wall Wall;
            public int D, DH;
            public double Step, StepH, ProjA, ProjB, Lap;
        }

        /// <summary>Санал болгох «дээш гарах урт»: босоо Ø ≥ муфтын голч бол «нүүр 1 / нүүр 2» (гаргалгаанаас уншсан шатлал), эс бөгөөс зөрүүлгийн урт.</summary>
        static string ProjDefault(string dText, string dAboveText, double[] pj)
        {
            return CouplerRow(dText, dAboveText) ? pj[0].ToString("0") + " / " + pj[1].ToString("0") : BbWallRebarGen.LapUp.ToString("0");
        }

        /// <summary>
        /// Энэ давхрын орой муфтээр залгагдах эсэх: энэ ба ДЭЭД давхрын босоо Ø хоёулаа муфтын голчтой.  Дээд давхар Ø16 ба доош бол шилжилт зөрүүлгээр —
        /// «Дээш гарах» нь нэг тоо (өмнө нь тэр мөрөнд «нүүр 1 / нүүр 2» бичүүлээд утгыг нь хэрэглэдэггүй байв; хөндлөнгийн хяналт 2026-11-20).
        /// </summary>
        static bool CouplerRow(string dText, string dAboveText)
        {
            int.TryParse((dText ?? "").Trim(), out int d);
            int da = d;
            if (dAboveText != null) int.TryParse(dAboveText.Trim(), out da);
            return d >= BbWallRebarGen.CouplerMinD && da >= BbWallRebarGen.CouplerMinD;
        }

        static bool Num(string t, out double v)
        {
            return double.TryParse((t ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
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

            var w = new Window { Title = Title, Width = 980, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize };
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
            var qP = new TextBox { Width = 95, Text = "", Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 12, 0), ToolTip = "Муфт: «2000 / 1000» (нүүр 1 = дэлгээсэд харагдах тал / нүүр 2 = ар тал); зөрүүлэг: «1000».  Хоосон бол гарах уртыг хөндөхгүй." };
            quick.Children.Add(ql("Дээш гарах")); quick.Children.Add(qP);
            quick.Children.Add(qApply); quick.Children.Add(qAll);

            var table = new StackPanel();
            var rows = new List<Row>();
            var tablePanel = new StackPanel();
            tablePanel.Children.Add(quick);
            var head = new Grid { Margin = new Thickness(0, 10, 0, 2) };
            double[] widths = { 30, 215, 90, 70, 75, 95, 75, 95, 135 };
            string[] heads = { "", "Давхар (түвшин, м)", "Тэмдэг", "Зузаан", "Босоо Ø", "Босоо алхам", "Хэвтээ Ø", "Хэвтээ алхам", "Дээш гарах, мм" };
            for (int i = 0; i < widths.Length; i++)
            {
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[i]) });
                var tb = new TextBlock { Text = heads[i], FontWeight = FontWeights.SemiBold };
                Grid.SetColumn(tb, i); head.Children.Add(tb);
            }
            tablePanel.Children.Add(head);
            tablePanel.Children.Add(new ScrollViewer { Content = table, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            body.Children.Add(BbTheme.Card("Давхар бүрийн арматур — босоо ба хэвтээ торыг тус тусад нь (хоёр нүүрт ижил)", tablePanel));
            var projHint = new TextBlock { Foreground = BbTheme.Muted, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            tablePanel.Children.Add(projHint);

            XYZ face1 = null;      // нүүр 1-ийн гадагш чиглэл (дэлгээсэд харагдах тал)
            double[] projNow = { 2000, 1000 };
            // Мөрүүд дээрээс доош жагссан: i-р мөрийн ДЭЭД давхар = i − 1 (хамгийн дээд мөрөнд дээд давхар байхгүй бол эгнээний дээр хана алга).
            Action refreshProj = () =>
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    string nd = ProjDefault(rows[i].D.Text, i > 0 ? rows[i - 1].D.Text : null, projNow);
                    if (rows[i].PDefault == null || rows[i].P.Text.Trim() == rows[i].PDefault) rows[i].P.Text = nd;
                    rows[i].PDefault = nd;
                }
            };
            Action fill = () =>
            {
                table.Children.Clear(); rows.Clear();
                if (combo.SelectedIndex < 0) return;
                List<Wall> stack = BbWallRebarGen.Stack(doc, seeds[combo.SelectedIndex].Value);
                // Дээш гарах уртын санал: муфтын шатлал суурийн гаргалгаанаас (эгнээнд нэг), зөрүүлэг одоогийн анхдагч.
                face1 = BbWallRebarGen.ViewerDir(doc, seeds[combo.SelectedIndex].Value);
                double[] pj = BbWallRebarGen.DetectProj(doc, seeds[combo.SelectedIndex].Value, face1, out bool det);
                projHint.Text = "«Дээш гарах» — тухайн давхрын босоо саваа дээд давхар руу гарах урт (давхар бүрд өөр байж болно).  Муфт (босоо Ø18 ба дээш): «нүүр 1 / нүүр 2» — нүүр 1 = ажлын зургийн дэлгээсэд харагдаж буй тал, нүүр 2 = ар тал; зөрүүлэг (Ø16 ба доош): нэг тоо.  "
                    + (det ? "Муфтын саналыг суурийн гаргалгаанаас уншлаа: " : "Гаргалгаа олдсонгүй — анхдагч санал: ") + pj[0].ToString("0") + " / " + pj[1].ToString("0") + ".";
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
                        P = new TextBox { Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(3, 1, 3, 1) },
                    };
                    // Босоо Ø (энэ эсвэл дээд давхрын) солигдоход хэрэглэгч засаагүй гарах урт саналаа дагана (муфт ↔ зөрүүлэг).
                    row.D.TextChanged += (s3, e3) => refreshProj();
                    string lvl = ((doc.GetElement(x.LevelId) as Level)?.Name ?? "") + "   /" + BbNames.LevelText(b.Min.Z * 304.8) + " ÷ " + BbNames.LevelText(b.Max.Z * 304.8) + "/";
                    var els = new UIElement[]
                    {
                        row.Pick,
                        new TextBlock { Text = lvl, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = BbGeom.Mark(x) + (manual ? "  (гар арматуртай)" : ""), VerticalAlignment = VerticalAlignment.Center, Foreground = manual ? BbTheme.Muted : null },
                        new TextBlock { Text = Math.Round(BbGeom.ToMm(x.Width)) + " мм", VerticalAlignment = VerticalAlignment.Center },
                        row.D, row.S, row.DH, row.SH, row.P,
                    };
                    for (int i = 0; i < els.Length; i++) { Grid.SetColumn(els[i], i); g.Children.Add(els[i]); }
                    table.Children.Add(g);
                    rows.Add(row);
                }
                projNow = pj;
                foreach (Row r in rows) r.PDefault = null;
                refreshProj();
            };
            combo.SelectionChanged += (s, e) => fill();
            combo.SelectedIndex = 0;
            qApply.Click += (s, e) => { foreach (Row r in rows.Where(x => x.Pick.IsChecked == true)) { r.D.Text = qD.Text.Trim(); r.S.Text = qS.Text.Trim(); r.DH.Text = qDH.Text.Trim(); r.SH.Text = qSH.Text.Trim(); if (qP.Text.Trim().Length > 0) r.P.Text = qP.Text.Trim(); } };
            qAll.Click += (s, e) => { bool any = rows.Any(x => x.Pick.IsChecked != true); foreach (Row r in rows) r.Pick.IsChecked = any; };

            var opts = new StackPanel();
            var tieRow = new StackPanel { Orientation = Orientation.Horizontal };
            var tD = new TextBox { Width = 50, Text = BbWallRebarGen.TieD.ToString(), Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 12, 0) };
            var tS = new TextBox { Width = 60, Text = BbWallRebarGen.TieStep.ToString(CultureInfo.InvariantCulture), Padding = new Thickness(3, 2, 3, 2) };
            tieRow.Children.Add(ql("C хомут Ø, мм")); tieRow.Children.Add(tD); tieRow.Children.Add(ql("алхам (дагуу ба өндрөөр), мм")); tieRow.Children.Add(tS);
            opts.Children.Add(tieRow);
            var stock = new CheckBox
            {
                Content = new TextBlock { Text = "Босоо савааг тайралтаар тооцох — уртыг 12 м-ийн бүхэл хуваагдал (6, 4, 3 м …) болгож залгаасыг ≤ 300 мм доошлуулна", TextWrapping = TextWrapping.Wrap },
                Margin = new Thickness(0, 8, 0, 0),
            };
            opts.Children.Add(stock);
            // Барилгын систем ба зузаан өөрчлөгдөх — өөр төслийн хэрэглэгч сонгоно (хэрэглэгч 2026-11-22).  Сүүлийн сонголтыг санана.
            string[] sysKeys = { "auto", "cast", "frame" };
            string sysSaved = "auto"; bool jogSaved = true, huSaved = true, snapSaved = true;
            string puSaved = BbWallRebarGen.PierUMax.ToString(CultureInfo.InvariantCulture), c1Saved = "", c2Saved = "";
            try
            {
                string[] sv = File.ReadAllText(Path.Combine(Paths.Root, "wall-rebar-opts.txt")).Split('|');
                sysSaved = sv[0]; jogSaved = sv[1] != "0";
                if (sv.Length >= 7) { huSaved = sv[2] != "0"; puSaved = sv[3]; snapSaved = sv[4] != "0"; c1Saved = sv[5]; c2Saved = sv[6]; }
            }
            catch { }
            var sysRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var sysBox = new ComboBox { Width = 430 };
            sysBox.Items.Add("Автомат — Г, Т, + далд баганыг дайрна, тэгш өнцөгт баганад зоолтоор");
            sysBox.Items.Add("Бүрэн цутгамал — хэвтээ саваа баганыг дайрч хөрш хана руу үргэлжилнэ");
            sysBox.Items.Add("Каркас — хэвтээ саваа баганад зоолтоор (lan) төгсөнө");
            sysBox.SelectedIndex = Math.Max(0, Array.IndexOf(sysKeys, sysSaved));
            sysRow.Children.Add(ql("Барилгын систем")); sysRow.Children.Add(sysBox);
            opts.Children.Add(sysRow);
            var jog = new CheckBox
            {
                Content = new TextBlock { Text = "Хана нимгэрэх давхарт доод савааг тахирлах (≤ 100 мм, оройгоос 300 доор) — эс бөгөөс дээд ханын саваа доош зөрүүлнэ", TextWrapping = TextWrapping.Wrap },
                IsChecked = jogSaved, Margin = new Thickness(0, 8, 0, 0),
            };
            opts.Children.Add(jog);
            // Хэрэглэгч 2026-11-23: «саяны нөхцөлүүдийг нэм, илүү чөлөөтэй үүсгэх боломжтой болго» — П саваа, гаргалгаатай уялдуулах, хамгаалалт.
            var hu = new CheckBox { IsChecked = huSaved, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            var puBox = new TextBox { Width = 60, Text = puSaved, Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            var huRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            huRow.Children.Add(hu);
            huRow.Children.Add(new TextBlock { Text = "Хэвтээ П саваа: багана ба нээлхийн хоорондох хэсэг ≤", VerticalAlignment = VerticalAlignment.Center });
            huRow.Children.Add(puBox);
            huRow.Children.Add(new TextBlock { Text = "мм бол шулуун биш, баганад зоогдсон 1 П саваа; урт бол нээлхийн ирмэгт нэмэлт П саваа", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            opts.Children.Add(huRow);
            var snap = new CheckBox
            {
                Content = new TextBlock { Text = "Гаргалгаа / доод давхрын саваатай уялдуулах — босоо саваа түүний байрлал, нүүрээс зайд сууна, хамгаалалтыг түүнээс авна (унтраавал тор өөрийн жигд алхмаар)", TextWrapping = TextWrapping.Wrap },
                IsChecked = snapSaved, Margin = new Thickness(0, 8, 0, 0),
            };
            opts.Children.Add(snap);
            var covRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var c1Box = new TextBox { Width = 50, Text = c1Saved, Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 6, 0), ToolTip = "Хоосон = гаргалгаа / доод ханын савааных, олдохгүй бол " + BbWallRebarGen.Cover };
            var c2Box = new TextBox { Width = 50, Text = c2Saved, Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 6, 0), ToolTip = c1Box.ToolTip };
            covRow.Children.Add(ql("Хамгаалалтын үе, мм: нүүр 1 (дэлгээсэд харагдах)")); covRow.Children.Add(c1Box);
            covRow.Children.Add(ql("нүүр 2")); covRow.Children.Add(c2Box);
            covRow.Children.Add(new TextBlock { Text = "(хоосон = автомат)", Foreground = BbTheme.Muted, VerticalAlignment = VerticalAlignment.Center });
            opts.Children.Add(covRow);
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

            var jobs = new List<Job>();
            int tieD = BbWallRebarGen.TieD;
            double tieS = BbWallRebarGen.TieStep;
            bool go = false, stockCut = false, jogOn = true, huOn = true, snapOn = true;
            double puMm = 0, cov1 = 0, cov2 = 0;
            string sysKey = "auto";
            ok.Click += (s, e) =>
            {
                jobs.Clear();
                foreach (Row r in rows.Where(x => x.Pick.IsChecked == true))
                {
                    int ri = rows.IndexOf(r);
                    if (!int.TryParse(r.D.Text.Trim(), out int d) || !double.TryParse(r.S.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double st)
                        || !int.TryParse(r.DH.Text.Trim(), out int dh) || !double.TryParse(r.SH.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double sth)
                        || d < 8 || d > 40 || st < 50 || st > 600 || dh < 8 || dh > 40 || sth < 50 || sth > 600)
                    { MessageBox.Show(w, "Диаметр 8…40 мм, алхам 50…600 мм байна (босоо, хэвтээ хоёуланд).", Title); return; }
                    var job = new Job { Wall = r.Wall, D = d, Step = st, DH = dh, StepH = sth };
                    // Дээш гарах урт: муфт — «нүүр 1 / нүүр 2» (500…4000), зөрүүлэг — нэг тоо (300…3000).
                    string[] pp = r.P.Text.Split(new[] { '/', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
                    string lv = (doc.GetElement(r.Wall.LevelId) as Level)?.Name ?? "";
                    if (BbWallRebarGen.Above(doc, r.Wall) == null) { }      // хамгийн дээд давхар: дээш гарахгүй — утгыг шалгахгүй
                    else if (CouplerRow(r.D.Text, ri > 0 ? rows[ri - 1].D.Text : null))
                    {
                        if (pp.Length != 2 || !Num(pp[0], out job.ProjA) || !Num(pp[1], out job.ProjB) || job.ProjA < 500 || job.ProjA > 4000 || job.ProjB < 500 || job.ProjB > 4000)
                        { MessageBox.Show(w, lv + ": муфтын «Дээш гарах» нь «нүүр 1 / нүүр 2» хэлбэртэй, тус бүр 500…4000 мм байна (жишээ нь 2000 / 1000).", Title); return; }
                    }
                    else if (pp.Length != 1 || !Num(pp[0], out job.Lap) || job.Lap < 300 || job.Lap > 3000)
                    { MessageBox.Show(w, lv + ": энэ давхрын орой зөрүүлгээр залгагдана (энэ эсвэл дээд давхрын босоо Ø нь 16 ба доош) — «Дээш гарах» нь 300…3000 мм-ийн НЭГ тоо байна (жишээ нь 1000).", Title); return; }
                    jobs.Add(job);
                }
                if (jobs.Count == 0) { MessageBox.Show(w, "Дор хаяж нэг давхар тэмдэглэнэ үү.", Title); return; }
                if (!int.TryParse(tD.Text.Trim(), out tieD) || !double.TryParse(tS.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out tieS) || tieD < 0 || tieD > 16 || (tieD > 0 && (tieS < 100 || tieS > 1000)))
                { MessageBox.Show(w, "C хомут: Ø 6…16 мм (0 = хомутгүй), алхам 100…1000 мм байна.", Title); return; }
                stockCut = stock.IsChecked == true;
                sysKey = sysKeys[Math.Max(0, sysBox.SelectedIndex)]; jogOn = jog.IsChecked == true;
                huOn = hu.IsChecked == true; snapOn = snap.IsChecked == true;
                if (huOn && (!Num(puBox.Text, out puMm) || puMm < 300 || puMm > 5000)) { MessageBox.Show(w, "П савааны хэсгийн өргөн 300…5000 мм байна.", Title); return; }
                cov1 = cov2 = 0;
                if ((c1Box.Text.Trim().Length > 0 && (!Num(c1Box.Text, out cov1) || cov1 < 15 || cov1 > 100)) || (c2Box.Text.Trim().Length > 0 && (!Num(c2Box.Text, out cov2) || cov2 < 15 || cov2 > 100)))
                { MessageBox.Show(w, "Хамгаалалтын үе 15…100 мм байна (хоосон = автомат).", Title); return; }
                try { File.WriteAllText(Path.Combine(Paths.Root, "wall-rebar-opts.txt"), sysKey + "|" + (jogOn ? "1" : "0") + "|" + (huOn ? "1" : "0") + "|" + puBox.Text.Trim() + "|" + (snapOn ? "1" : "0") + "|" + c1Box.Text.Trim() + "|" + c2Box.Text.Trim()); } catch { }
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
            var dOf = jobs.ToDictionary(j => j.Wall.Id.Value, j => j.D);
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
            foreach (Job j in jobs.OrderBy(x => x.Wall.get_BoundingBox(null)?.Min.Z ?? 0))
            {
                Wall x = j.Wall;
                int d = j.D;
                double st = j.Step;
                var o = new BbWallRebarGen.Opts { DAbove = DiaOf(BbWallRebarGen.Above(doc, x)), DBelow = DiaOf(BbWallRebarGen.Below(doc, x)), StockCut = stockCut, DH = j.DH, StepH = j.StepH, ProjA = j.ProjA, ProjB = j.ProjB, LapUpMm = j.Lap, Face1Dir = face1, System = sysKey, Jog = jogOn, HorizU = huOn, PierU = puMm, SnapProj = snapOn, Cover1 = cov1, Cover2 = cov2 };
                string tag = (BbGeom.Mark(x).Length > 0 ? BbGeom.Mark(x) : "#" + x.Id.Value) + " " + ((doc.GetElement(x.LevelId) as Level)?.Name ?? "");
                lines.Add(TaskDrawFlow.Step(doc, "MGL ББ: ханын арматур " + tag, tag, dd => BbWallRebarGen.Generate(dd, x, d, st, tieD, tieS, tieS, null, o), ref made, ref failed, ref kept, notes));
            }
            FlowCommon.Summary(uidoc, "Ханын арматур", made + " арматурын олонлог үүсгэв" + (kept > 0 ? ", " + kept + " хэвээр" : "") + (failed > 0 ? ", " + failed + " бүтэлгүй" : "") + ".",
                lines.Concat(notes.Where(n => n.IndexOf("позиц ", StringComparison.Ordinal) < 0).Distinct().Take(30)), null);
            return made + kept > 0 ? Result.Succeeded : Result.Cancelled;
        }
    }
}
