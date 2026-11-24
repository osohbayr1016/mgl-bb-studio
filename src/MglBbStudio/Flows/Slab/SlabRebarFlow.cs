using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Flows;
using MglBb.Generate;
using MglBb.Infra;
using MglBb.RevitSide;
using MglBb.BeamRebar;
using MglBb.Core;
using Grid = System.Windows.Controls.Grid;
using TextBox = System.Windows.Controls.TextBox;
using Visibility = System.Windows.Visibility;

namespace MglBb.SlabRebar
{
    /// <summary>
    /// «Хучилтын арматур» (хэрэглэгч 2026-11-15): тэмдэгтэй хучилтад доод / дээд үеийн арматур.  Дээд үеийн хэлбэрийг БҮТЭЭЦИЙН СИСТЕМээр сонгоно —
    /// хэрэглэгчид ойлгомжтой байхаар систем бүрийн дор юу үүсэхийг бичсэн:
    ///   «Энгийн раман систем» → дээд үе зөвхөн үндсэн дамнуруу / ханын дээгүүр, тал бүрд алгаслын 1/4 (+ алгаслын дунд Ø10 а=300);
    ///   «Рам-холбоост систем» → дээд үе бүтэн тор.
    /// </summary>
    internal static class SlabRebarFlow
    {
        private const string Title = "MGL ББ — Хучилтын арматур";
        /// <summary>Тест (gate ui:cmd=slabrebar;shot=…): цонхыг зураад хаана.</summary>
        internal static string ShotPath;
        public const string SystemFrame = "frame", SystemBraced = "braced", SystemCast = "cast";
        public const string FrameName = "Энгийн раман систем", BracedName = "Рам-холбоост систем", CastName = "Бүрэн цутгамал (ханан) систем";
        // B блок (бүрэн цутгамал, «AI суралц» 2026-11-21): дээд үе ханын дээгүүр Ø12 а=150 + алгаслын дунд Ø10 а=300, доод үе бүтэн тор Ø12 / Ø10 а=150.  Хэрэглэгч: «Сонголтыг нэмье,
        // гэхдээ рам-холбоост дээр хэрэггүй» — тусдаа систем; дээд үеийн горим нь «Энгийн раман»-тай ижил («support»), +8.00 хучилт дээр инженерийнхтэй тулгасан (доод 93 %, дээд 81 % уртаар).
        public const string CastHint = "Дамнуруугүй, цутгамал хана дээр тулсан хавтан (B блокийн хэв маяг): дээд үе зөвхөн ханын дээгүүр — нүүрнээс тал бүрд алгаслын 1/4 урт саваа; алгаслын дунд хөнгөн Ø10 а=300 (500 давхцалтай).  Доод үе: бүтэн тор.  Санал болгох утга: Ø12 а=150 (ердийн давхарт доод үе Ø10 а=150).";
        public static string NameOf(string system) { return system == SystemBraced ? BracedName : system == SystemCast ? CastName : FrameName; }
        public const string FrameHint = "Дээд үе: зөвхөн үндсэн дамнуруу, ханын дээгүүр — тулгуурын нүүрнээс тал бүрд алгаслын 1/4 урт саваа; алгаслын дунд хөнгөн Ø10 а=300 (500 давхцалтай).  Туслах дамнуруу (ТДН-…) тулгуурт тооцогдохгүй.  Доод үе: бүтэн тор.";
        public const string BracedHint = "Хоёр үед, хоёр чиглэлд тасралтгүй тор (GATEWAY A блокийн хэв маяг): саваа үндсэн тулгуураас дараагийн тулгуур хүртэл, зөрүүлэг тулгуурын тэнхлэг дээр (Ø ≤ 16: 800 мм); дээд үеийн саваа хоёр үзүүртээ доош хөлтэй; ташуу ирмэгт урт нь хувьсах олонлог.  Түвшний тоогоор тэмдэглэсэн хавтангууд (4.40 ба уналттай 4.10) нэг «Бүлэглэл»-тэй.";

        /// <summary>Системийн нэр / түлхүүр → дээд үеийн горим ("support" | "mesh").</summary>
        public static string TopMode(string system)
        {
            string s = (system ?? "").Trim().ToLowerInvariant();
            return s == SystemBraced || s == "mesh" || s == "frame_braced" || s.Contains("холбоо") ? "mesh" : "support";
        }

        sealed class Choice
        {
            public int BottomD = 12, TopD = 12;
            public double BottomStep = 200, TopStep = 200;
            public string System = SystemFrame;
            public bool Drawings = true;
            /// <summary>Нээлхийн хүчитгэл (B блок: Ø16, тал бүрд 3 ш, а=50, 700 гаргана, доод ба дээд үе) — хэрэглэгч 2026-11-22 «AI суралц».</summary>
            public bool Openings = false;
            public int OpenD = 16;
            /// <summary>Эмээл (B блок: Ø8, 600 × 600) — хэрэглэгч 2026-11-22 «AI суралц».</summary>
            public bool Chairs = false;

            static string PathOf() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "BbStudio", "slab-rebar.txt"); }

            public static Choice Load()
            {
                var c = new Choice();
                try
                {
                    string[] p = File.ReadAllText(PathOf()).Split('|');
                    c.BottomD = int.Parse(p[0]); c.BottomStep = double.Parse(p[1], CultureInfo.InvariantCulture);
                    c.TopD = int.Parse(p[2]); c.TopStep = double.Parse(p[3], CultureInfo.InvariantCulture);
                    c.System = p[4] == SystemBraced ? SystemBraced : p[4] == SystemCast ? SystemCast : SystemFrame; c.Drawings = p[5] == "1";
                    if (p.Length > 7) { c.Openings = p[6] == "1"; c.OpenD = int.Parse(p[7]); }
                    if (p.Length > 8) c.Chairs = p[8] == "1";
                }
                catch { }
                return c;
            }

            public void Save()
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(PathOf()));
                    File.WriteAllText(PathOf(), string.Join("|", BottomD, BottomStep.ToString(CultureInfo.InvariantCulture), TopD, TopStep.ToString(CultureInfo.InvariantCulture), System, Drawings ? "1" : "0", Openings ? "1" : "0", OpenD, Chairs ? "1" : "0"));
                }
                catch { }
            }
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<Floor> picked = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<Floor>().ToList();
            List<Floor> all = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>()
                .Where(f => BbGeom.Mark(f).Length > 0 || picked.Any(p => p.Id == f.Id)).OrderBy(f => BbGeom.Mark(f), StringComparer.Ordinal).ToList();
            if (all.Count == 0)
            {
                TaskDialog.Show(Title, "Тэмдэг (Mark)-тэй хучилт алга.  Хучилтад тэмдэг өгөх (жишээ нь «-0.75 /X4-X9/») эсвэл хучилтаа сонгоод дахин ажиллуулна уу.");
                return Result.Cancelled;
            }
            Choice ch = Choice.Load();
            var w = new Window { Title = Title, Width = 640, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize };
            var body = new StackPanel { Margin = new Thickness(14) };

            var list = new StackPanel();
            var boxes = new List<KeyValuePair<CheckBox, Floor>>();
            foreach (Floor f in all)
            {
                int reb = BbBeamRebarGen.RebarsOf(doc, f).Count();
                bool manual = BbBeamRebarGen.RebarsOf(doc, f).Any(r => !BbBeamRebarGen.IsOwn(r));
                double t = BbGeom.ToMm(f.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)?.AsDouble() ?? 0);
                var cb = new CheckBox
                {
                    Content = "«" + BbSlabRebarGen.Name(f) + "»   " + f.FloorType?.Name + ", " + Math.Round(t) + " мм" + (reb > 0 ? "   — арматур " + reb + (manual ? " (гараар тавьсан — алгасна)" : " (дахин үүсгэнэ)") : ""),
                    IsChecked = !manual && (picked.Count == 0 ? false : picked.Any(p => p.Id == f.Id)), IsEnabled = !manual, Margin = new Thickness(0, 2, 0, 2),
                };
                boxes.Add(new KeyValuePair<CheckBox, Floor>(cb, f));
                list.Children.Add(cb);
            }
            body.Children.Add(BbTheme.Card("Хучилт (тэмдэгтэй)", new ScrollViewer { Content = list, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }));

            // Бүтээцийн систем — дээд үеийн хэлбэрийг энэ тодорхойлно.
            var sys = new StackPanel();
            var rFrame = new RadioButton { Content = FrameName, FontWeight = FontWeights.SemiBold, IsChecked = ch.System != SystemBraced && ch.System != SystemCast, GroupName = "sys" };
            var rBraced = new RadioButton { Content = BracedName, FontWeight = FontWeights.SemiBold, IsChecked = ch.System == SystemBraced, GroupName = "sys", Margin = new Thickness(0, 8, 0, 0) };
            sys.Children.Add(rFrame);
            sys.Children.Add(new TextBlock { Text = FrameHint, TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Muted, Margin = new Thickness(20, 2, 0, 0) });
            sys.Children.Add(rBraced);
            sys.Children.Add(new TextBlock { Text = BracedHint, TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Muted, Margin = new Thickness(20, 2, 0, 0) });
            var rCast = new RadioButton { Content = CastName, FontWeight = FontWeights.SemiBold, IsChecked = ch.System == SystemCast, GroupName = "sys", Margin = new Thickness(0, 8, 0, 0) };
            sys.Children.Add(rCast);
            sys.Children.Add(new TextBlock { Text = CastHint, TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Muted, Margin = new Thickness(20, 2, 0, 0) });
            body.Children.Add(BbTheme.Card("Барилгын бүтээцийн систем", sys));

            var g = new Grid();
            for (int i = 0; i < 5; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0 ? new GridLength(110) : i % 2 == 1 ? new GridLength(90) : new GridLength(70) });
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition());
            Func<int, int, string, UIElement> lab = (r, c, s) => { var tb = new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 6, 3) }; Grid.SetRow(tb, r); Grid.SetColumn(tb, c); g.Children.Add(tb); return tb; };
            Func<int, int, string, TextBox> box = (r, c, s) => { var tb = new TextBox { Text = s, Margin = new Thickness(0, 3, 8, 3), Padding = new Thickness(3, 2, 3, 2) }; Grid.SetRow(tb, r); Grid.SetColumn(tb, c); g.Children.Add(tb); return tb; };
            lab(0, 0, "Доод үе"); lab(0, 1, "диаметр Ø, мм"); TextBox bD = box(0, 2, ch.BottomD.ToString()); lab(0, 3, "алхам а, мм"); TextBox bS = box(0, 4, ch.BottomStep.ToString(CultureInfo.InvariantCulture));
            lab(1, 0, "Дээд үе"); lab(1, 1, "диаметр Ø, мм"); TextBox tD = box(1, 2, ch.TopD.ToString()); lab(1, 3, "алхам а, мм"); TextBox tS = box(1, 4, ch.TopStep.ToString(CultureInfo.InvariantCulture));
            body.Children.Add(BbTheme.Card("Арматур (хоёр чиглэлд ижил)", g));
            // «Бүрэн цутгамал»-ыг ШИНЭЭР сонгоход B блокийн утгыг санал болгоно (хэрэглэгч дараа нь өөрчилж болно).
            rCast.Click += (s, e) => { bD.Text = "12"; bS.Text = "150"; tD.Text = "12"; tS.Text = "150"; };

            var draw = new CheckBox { Content = "Дараа нь арматурын зураг үүсгэх: доод үе, дээд үе (хэвний байгуулалт — «Хэвний зураг» товч)", IsChecked = ch.Drawings, Margin = new Thickness(2, 2, 0, 10) };
            var openRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 10) };
            var open = new CheckBox { Content = "Нээлхийн хүчитгэл (тал бүрд 3 саваа, а=50, 700 гаргана, хоёр үед), Ø", IsChecked = ch.Openings, VerticalAlignment = VerticalAlignment.Center };
            var openD = new TextBox { Text = ch.OpenD.ToString(), Width = 40, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(3, 2, 3, 2) };
            openRow.Children.Add(open); openRow.Children.Add(openD);
            body.Children.Add(draw);
            body.Children.Add(openRow);
            var chair = new CheckBox { Content = "Эмээл: дээд торыг тулах урвуу «П» Ø8, 600 × 600 тороор (хана, нүхнээс 150 зайдуу)", IsChecked = ch.Chairs, Margin = new Thickness(2, 0, 0, 10) };
            body.Children.Add(chair);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "Үүсгэх", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Болих", IsCancel = true };
            btns.Children.Add(ok); btns.Children.Add(cancel);
            BbTheme.Buttons(btns, "Үүсгэх");
            body.Children.Add(btns);
            w.Content = BbTheme.Frame(w, "Хучилтын арматур", "Тэмдэгтэй хучилтад доод, дээд үеийн арматур — бүтээцийн системээр", body);
            try { new System.Windows.Interop.WindowInteropHelper(w).Owner = uidoc.Application.MainWindowHandle; } catch { }

            bool go = false;
            ok.Click += (s, e) =>
            {
                int a, b2; double c, d;
                if (!int.TryParse(bD.Text.Trim(), out a) || !int.TryParse(tD.Text.Trim(), out b2) || !double.TryParse(bS.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out c) ||
                    !double.TryParse(tS.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d) || a < 0 || b2 < 0 || a > 40 || b2 > 40 || (a > 0 && (c < 50 || c > 600)) || (b2 > 0 && (d < 50 || d > 600)))
                { MessageBox.Show(w, "Диаметр 6…40 мм (0 = тэр үегүй), алхам 50…600 мм байна.", Title); return; }
                if (!boxes.Any(x => x.Key.IsChecked == true)) { MessageBox.Show(w, "Дор хаяж нэг хучилт сонгоно уу.", Title); return; }
                ch.BottomD = a; ch.TopD = b2; ch.BottomStep = c; ch.TopStep = d;
                ch.System = rBraced.IsChecked == true ? SystemBraced : rCast.IsChecked == true ? SystemCast : SystemFrame;
                ch.Drawings = draw.IsChecked == true;
                ch.Openings = open.IsChecked == true;
                ch.Chairs = chair.IsChecked == true;
                if (ch.Openings && (!int.TryParse(openD.Text.Trim(), out ch.OpenD) || ch.OpenD < 8 || ch.OpenD > 32)) { MessageBox.Show(w, "Нээлхийн хүчитгэлийн Ø 8…32 мм байна.", Title); return; }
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

            List<Floor> floors = boxes.Where(x => x.Key.IsChecked == true).Select(x => x.Value).ToList();
            var notes = new List<string>();
            var lines = new List<string>();
            int made = 0, failed = 0, kept = 0;
            foreach (Floor f in floors)
            {
                Floor x = f;
                lines.Add(TaskDrawFlow.Step(doc, "MGL ББ: хучилтын арматур " + BbSlabRebarGen.Name(f), BbSlabRebarGen.Name(f),
                    d => BbSlabRebarGen.GenerateAuto(d, x, ch.BottomD, ch.BottomStep, ch.TopD, ch.TopStep, false, TopMode(ch.System)), ref made, ref failed, ref kept, notes));
                if (ch.Openings)
                    lines.Add(TaskDrawFlow.Step(doc, "MGL ББ: нээлхийн хүчитгэл " + BbSlabRebarGen.Name(f), BbSlabRebarGen.Name(f) + " хүчитгэл",
                        d => BbSlabOpeningGen.Generate(d, x, new BbSlabOpeningPreset { D = ch.OpenD }, ch.BottomD), ref made, ref failed, ref kept, notes));
                if (ch.Chairs)
                    lines.Add(TaskDrawFlow.Step(doc, "MGL ББ: эмээл " + BbSlabRebarGen.Name(f), BbSlabRebarGen.Name(f) + " эмээл",
                        d => BbSlabChairGen.Generate(d, x, 8, 600, ch.BottomD, ch.TopD), ref made, ref failed, ref kept, notes));
            }
            int sheets = 0;
            if (ch.Drawings)
            {
                try
                {
                    List<GenerateFlow.Item> items = GenerateFlow.BuildItems(doc, floors.Cast<Element>().ToList(), GenerateFlow.GridDirection.Load());
                    BbStandard std = BbStore.LoadForProject(doc, out string src, out string optName);
                    GenerateFlow.Choices gc = GenerateFlow.Choices.Load();
                    var opt = new BbGenOptions { SectionMode = "auto", SlabParts = "rebar", Existing = "skip", HideForeignRebar = gc.HideForeignRebar, ForeignMarks = gc.ForeignMarks, NeighbourMiddle = gc.NeighbourMiddle, Datums = gc.Datums };
                    if (doc.IsWorkshared) { if (opt.ForeignMarks == "all") opt.ForeignMarks = "new"; opt.NeighbourMiddle = false; opt.Datums = false; }
                    GenerateFlow.GenRun gr = GenerateFlow.Execute(doc, items, std, opt, true, true, false);
                    sheets = gr.Sheets;
                    notes.AddRange(gr.Notes.Take(10));
                    if (gr.First != null && gr.First.IsValidObject) { try { uidoc.ActiveView = gr.First; } catch { } }
                }
                catch (Exception ex) { notes.Add("Ажлын зураг: " + ex.Message); }
            }
            // Цэвэр дууссан бол цонхгүй (хэрэглэгчийн дүрэм «BB quiet dialogs», 0.2.0.191) — алдаа эсвэл юу ч үүсээгүй үед л.
            if (failed > 0 || made + kept + sheets == 0)
            new TaskDialog(Title)
            {
                MainInstruction = NameOf(ch.System) + ": " + made + " арматурын олонлог үүсгэв" + (kept > 0 ? ", " + kept + " хэвээр" : "") + (sheets > 0 ? "; " + sheets + " хуудас" : "") + (failed > 0 ? "; алдаа " + failed : "") + ".",
                MainContent = string.Join(Environment.NewLine, lines.Concat(notes.Distinct().Take(12))),
            }.Show();
            return made + kept + sheets > 0 ? Result.Succeeded : Result.Cancelled;
        }
    }
}
