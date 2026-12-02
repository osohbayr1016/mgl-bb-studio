using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using MglBb.Core;
using MglBb.RevitSide;
using WBinding = System.Windows.Data.Binding;
using WCombo = System.Windows.Controls.ComboBox;

namespace MglBb.BeamRebar
{
    /// <summary>Хомутын хэлбэрийн сонголт (цонхонд): нэр ↔ <see cref="BbStirrupLayout"/>.</summary>
    internal static class LayoutNames
    {
        public static readonly string[][] Beam =
        {
            new[] { "", "(анхдагч)" },
            new[] { "Single", "▭ Нэг битүү (2 салаа)" },
            new[] { "Pair", "▭▭ Хоёр давхардсан (4 салаа, ЖИШЭЭ-1)" },
            new[] { "OuterInner", "▣ Гадна + дотоод битүү" },
            new[] { "OuterC", "▭| Гадна + босоо C" },
            new[] { "OuterS", "▭S Гадна + босоо S (дэгээ эсрэг)" },
            new[] { "OuterTri", "▭△ Гадна + гурвалжин" },
        };

        public static readonly string[][] Column =
        {
            new[] { "", "(анхдагч)" },
            new[] { "Outer", "□ Зөвхөн гадна" },
            new[] { "Pairs", "□▯ Хосын тэгш өнцөгт (ЖИШЭЭ-1)" },
            new[] { "CEvery", "□┼ Ширхэг бүрд C" },
            new[] { "CAlternate", "□+ Ээлжлэн C" },
            new[] { "OuterInner", "▣ Гадна + дотоод битүү" },
        };

        public static string Label(string[][] t, string key) { return (t.FirstOrDefault(x => x[0] == (key ?? "")) ?? t[0])[1]; }
        public static string Key(string[][] t, string label) { return (t.FirstOrDefault(x => x[1] == label) ?? t[0])[0]; }
    }

    /// <summary>Цонхны мөр (DataGrid-д холбогдоно).</summary>
    public sealed class BeamRebarRowVm
    {
        internal BbBeamGenItem Item;
        internal BbRebarRow Row;
        public bool On { get { return Row.Enabled; } set { Row.Enabled = value; } }
        public string Mark { get { return Item.Key; } }
        public string Size { get { return Item.Size; } }
        public string Spans { get { return BbBeamRebarPlan.SpanCount(Item.Input).ToString(); } }
        public string Cover
        {
            get
            {
                if (Item.CoverSide <= 0 && Item.CoverBottom <= 0 && Item.CoverTop <= 0) return "—";
                return Fmt(Item.CoverTop) + "/" + Fmt(Item.CoverBottom) + "/" + Fmt(Item.CoverSide);
            }
        }
        static string Fmt(double v) { return v > 0 ? v.ToString("0") : "—"; }
        public string Status
        {
            get
            {
                if (Item.Skip != null) return "алгасна: " + Item.Skip;
                var s = new List<string>();
                if (Item.Parts > 1) s.Add("хэсэг " + Item.Part + "/" + Item.Parts);
                if (Item.Own > 0) s.Add("өмнө үүсгэсэн " + Item.Own);
                if (Item.Foreign > 0) s.Add("гараар " + Item.Foreign);
                if (Item.Input.LoadPoints.Count > 0) s.Add("туслах " + Item.Input.LoadPoints.Count);
                int off = Row.Spans.Count(x => x.Off);
                if (off > 0) s.Add("унтраасан алгасал " + off);
                if (Differs != null && Differs(this)) s.Add("⚑ ижил огтлолын бүлгээс өөр");
                return string.Join(", ", s);
            }
        }
        /// <summary>Ижил огтлолтой мөрүүдийн дийлэнх тохиргооноос ялгаатай эсэх (ModPlus «настройки отличаются от группы»); цонх онооно.</summary>
        internal Func<BeamRebarRowVm, bool> Differs;
        /// <summary>Мөрийн тохиргооны гарын үсэг (алгаслын засваргүй) — бүлгийн дийлэнхтэй жиших.</summary>
        internal string Signature { get { return string.Join("|", Row.Top, Row.Bottom, Row.SpanTop, Row.AddTop, Row.AddBottom, Row.Side, Row.Layout, Row.StirrupD, Row.S1, Row.S2, Row.TopGaps, Row.BottomGaps, Row.SideGaps); } }
        /// <summary>Савааны зай тус бүр (ModPlus): «60 120 60», «3x100»; хоосон = жигд.</summary>
        public string TopGaps { get { return Row.TopGaps; } set { Row.TopGaps = value ?? ""; } }
        public string BottomGaps { get { return Row.BottomGaps; } set { Row.BottomGaps = value ?? ""; } }
        public string SideGaps { get { return Row.SideGaps; } set { Row.SideGaps = value ?? ""; } }
        public string Top { get { return Row.Top; } set { Row.Top = value ?? ""; } }
        public string Bottom { get { return Row.Bottom; } set { Row.Bottom = value ?? ""; } }
        public string SpanTop { get { return Row.SpanTop; } set { Row.SpanTop = value ?? ""; } }
        public string AddTop { get { return Row.AddTop; } set { Row.AddTop = value ?? ""; } }
        public string AddBottom { get { return Row.AddBottom; } set { Row.AddBottom = value ?? ""; } }
        public string Side { get { return Row.Side; } set { Row.Side = value ?? ""; } }
        public string Layout { get { return LayoutNames.Label(LayoutNames.Beam, Row.Layout); } set { Row.Layout = LayoutNames.Key(LayoutNames.Beam, value); } }
        public string StirrupD { get { return Row.StirrupD > 0 ? Row.StirrupD.ToString() : ""; } set { int v; Row.StirrupD = int.TryParse(value, out v) ? v : 0; } }
        public string S1 { get { return Row.S1 > 0 ? Row.S1.ToString("0") : ""; } set { Row.S1 = Num(value); } }
        public string S2 { get { return Row.S2 > 0 ? Row.S2.ToString("0") : ""; } set { Row.S2 = Num(value); } }
        public string Lira
        {
            get
            {
                if (Row.AsTop <= 0 && Row.AsBottom <= 0) return "";
                return "As " + (Row.AsTop / 100).ToString("0.0") + " / " + (Row.AsBottom / 100).ToString("0.0") + " см² → " + SuggestTop + " / " + SuggestBottom;
            }
        }
        internal string SuggestTop { get { return BbRebarBook.Suggest(Row.AsTop, InnerWidth, true, MaxN); } }
        internal string SuggestBottom { get { return BbRebarBook.Suggest(Row.AsBottom, InnerWidth, false, MaxN); } }
        int MaxN { get { return Item.Input.B < 450 ? 4 : 6; } }
        double InnerWidth { get { return Item.Input.B - 2 * ((Item.CoverSide > 0 ? Item.CoverSide : 32) + 8); } }

        internal static double Num(string s)
        {
            double v;
            return double.TryParse((s ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v > 0 ? v : 0;
        }
    }

    /// <summary>Алгаслын мөр (сонгосон дамнурууны).</summary>
    public sealed class SpanRowVm
    {
        internal BbSpanRow Row;
        internal double Len;
        public string No { get { return (Row.Index + 1).ToString(); } }
        public string Length { get { return Math.Round(Len).ToString("0"); } }
        public bool On { get { return !Row.Off; } set { Row.Off = !value; } }
        public string TopStart { get { return Row.TopStart; } set { Row.TopStart = (value ?? "").Trim(); } }
        public string TopEnd { get { return Row.TopEnd; } set { Row.TopEnd = (value ?? "").Trim(); } }
        public string AddTop { get { return Row.AddTop; } set { Row.AddTop = value ?? ""; } }
        public string AddTopEnd { get { return Row.AddTopEnd; } set { Row.AddTopEnd = value ?? ""; } }
        public string AddBottom { get { return Row.AddBottom; } set { Row.AddBottom = value ?? ""; } }
        public string S1 { get { return Row.S1 > 0 ? Row.S1.ToString("0") : ""; } set { Row.S1 = BeamRebarRowVm.Num(value); } }
        public string S2 { get { return Row.S2 > 0 ? Row.S2.ToString("0") : ""; } set { Row.S2 = BeamRebarRowVm.Num(value); } }
    }

    /// <summary>
    /// «Дамнурууны арматур» цонх (CADS / Naviate / Alpha BIM-ийн хялбар тал): дээр нь систем (рамын / энгийн каркас), бетон, ган, элементийн cover,
    /// гараар тавьсныг солих; марк бүрийн мөр (арматур, хомутын хэлбэр, хажуугийн арматур, алхам, LIRA санал); сонгосон мөрийн алгаслын хүснэгт
    /// (асаах / унтраах, нэмэлт, алхам); урьдчилсан фасад + огтлол.
    /// </summary>
    internal sealed class BeamRebarWindow : Window
    {
        private readonly BbRebarBook _book;
        private readonly List<BeamRebarRowVm> _rows;
        private readonly DataGrid _grid, _spans;
        private readonly TabControl _tabs;
        private readonly TextBlock _warn, _editorTitle;
        private readonly ColumnDefinition _gridCol;
        private readonly List<DataGridColumn> _codeCols;
        /// <summary>Сонгосон алгасал (0-ээс), огтлолын станц (NaN = анхдагч), туслахын огтлолцол; табын синхрон давталтаас хамгаална.</summary>
        int _selSpan, _selLp;
        double _secX = double.NaN;
        bool _sync;
        private readonly RadioButton _company;
        private readonly RadioButton _code;
        private readonly WCombo _concrete = new WCombo { Width = 80 }, _steel = new WCombo { Width = 80 };
        private readonly CheckBox _replace, _hostCover;
        private readonly RebarPreview _preview;

        public BeamRebarWindow(BbRebarBook book, List<BbBeamGenItem> items)
        {
            _book = book;
            _rows = items.Select(it => new BeamRebarRowVm { Item = it, Row = book.Row(it.Key) }).ToList();
            foreach (BeamRebarRowVm r in _rows) r.Differs = DiffersFromGroup;
            Title = BeamRebarFlow.Title;
            Width = 1320;
            Height = Math.Min(1000, SystemParameters.WorkArea.Height - 20);   // толгой мөр + картуудад дамнурууны хүснэгт багтах
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;

            var root = new DockPanel { Margin = new Thickness(14) };
            var opts = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(opts, Dock.Top);
            _company = new RadioButton
            {
                Content = "Раман холбоост систем", IsChecked = book.Company, Margin = new Thickness(0, 4, 14, 4), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "ЖИШЭЭ-1-ийн 80 дамнуруунаас сурсан: тулгуурын дээд ⅓l + 550, голд Ø12, 4 салаа хомут @100/@200, L төгсгөл, туслах дамнуруунд 3@50 + муруй.",
            };
            _code = new RadioButton
            {
                Content = "Энгийн рам", IsChecked = !book.Company, Margin = new Thickness(0, 4, 18, 4), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Раман хэв маягаас тусдаа: дээд арматур зөвхөн тулгуурын дээр (⅓l), голд Ø12 500 давхцалтай; доод алгасал бүрт, баганын алс нүүрээс 100; захын L хөл бүтэн өндрөөр (дээд нь баганад доош); хажуугийн Ø12 h ≥ 550; хомут @100 тулгуураас ¼l, гол @200.",
            };
            opts.Children.Add(_company);
            opts.Children.Add(_code);
            opts.Children.Add(Label("Бетон:"));
            foreach (string c in new[] { "B15", "B20", "B25", "B30", "B35", "B40", "B45", "B50" }) _concrete.Items.Add(c);
            _concrete.SelectedItem = _concrete.Items.Contains(book.Concrete) ? book.Concrete : "B25";
            opts.Children.Add(_concrete);
            opts.Children.Add(Label("  Ажлын арматур:"));
            foreach (string s in new[] { "A400", "A500" }) _steel.Items.Add(s);
            _steel.SelectedItem = book.Steel == BbSteel.A400 ? "A400" : "A500";
            opts.Children.Add(_steel);
            _hostCover = new CheckBox
            {
                Content = "Хамгаалах үе = элементийн Rebar Cover", IsChecked = book.UseHostCover, Margin = new Thickness(18, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Дамнурууны «Rebar Cover - Top / Bottom / Other» параметрээс.  Тодорхойгүй бол системийн анхдагч.  Нормоос бага бол нормын хэмжээ болгоно.",
            };
            _hostCover.Checked += (s, e) => { _book.UseHostCover = true; Preview(); };
            _hostCover.Unchecked += (s, e) => { _book.UseHostCover = false; Preview(); };
            opts.Children.Add(_hostCover);
            _replace = new CheckBox
            {
                Content = "Гараар тавьсан арматурыг устгаж солих", IsChecked = book.ReplaceForeign, Margin = new Thickness(18, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Тэмдэглээгүй бол гараар арматурласан дамнурууг алгасна.  Plugin-ий өмнө үүсгэсэн арматур үргэлж шинээр солигдоно.",
            };
            opts.Children.Add(_replace);
            opts.Children.Add(Label("  C хомутын дэгээ:"));
            var tieHook = new ComboBox
            {
                Width = 70, Margin = new Thickness(4, 2, 0, 2), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Бөөрний арматурыг барих C хомутын дэгээний өнцөг.  135° — нормын анхдагч; өндөр барилгад өөр шийдэл байж болно.  «Алтан дүрэм»-д баталсан бол тэр нь давуу.",
            };
            foreach (string s in new[] { "135°", "90°", "180°" }) tieHook.Items.Add(s);
            tieHook.SelectedItem = (book.TieHookDeg == 90 ? 90 : book.TieHookDeg == 180 ? 180 : 135) + "°";
            tieHook.SelectionChanged += (s, e) => { _book.TieHookDeg = int.Parse(((string)tieHook.SelectedItem).TrimEnd('°')); Preview(); };
            opts.Children.Add(tieHook);
            // Батлагдсан үеийн хэв маяг (2026-11-10): үе бүрийн тоо, дээд тасралтгүй үндсэн / монтаж — инженерийн жишээ файлаас хэмжсэн.
            BbBarLayoutStyle.Find(null);   // файлыг ачаална
            if (BbBarLayoutStyle.Approved.Count > 0)
            {
                opts.Children.Add(Label("  Хэв маяг:"));
                var barStyle = new ComboBox
                {
                    MinWidth = 120, Margin = new Thickness(4, 2, 0, 2), VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "Үндсэн арматурын бүтэц (батлагдсан): өргөн бүрт нэг үеийн тоо, нам дамнуруунд дээд тасралтгүй үндсэн, бусад үед монтаж.  " +
                              "Даалгавар / дэвтэрт бичсэн тоо давуу.  Төсөл бүрт хадгалагдана.",
                };
                foreach (string n in BbBarLayoutStyle.Approved.Keys.OrderBy(k => k == BbBarLayoutStyle.DefaultName ? 0 : 1).ThenBy(k => k, StringComparer.CurrentCulture)) barStyle.Items.Add(n);
                string cur = BbBarLayoutStyle.Find(book.BarStyle)?.Name;
                barStyle.SelectedItem = cur != null && barStyle.Items.Contains(cur) ? cur : barStyle.Items[0];
                barStyle.SelectionChanged += (s, e) => { _book.BarStyle = (string)barStyle.SelectedItem; Preview(); };
                opts.Children.Add(barStyle);
            }
            root.Children.Add(BbTheme.Card("Систем ба материал", opts, Dock.Top));

            if (book.Style != null && !book.Style.Empty)
            {
                var learn = new CheckBox
                {
                    Content = "Загварын гар арматураас сурсан хэв маяг: " + book.Style.Describe(), IsChecked = book.LearnStyle, Margin = new Thickness(0, 0, 0, 6),
                    ToolTip = "«Рамын холбоост систем»-д компанийн анхдагчийн оронд энэ төслийн гараар тавьсан арматурын хомут / C-хомут / хажуугийн Ø, bar type, " +
                        "хамгаалах үе (дээд нь чиглэлээр), муруй арматурын тоо, @150 шилжилтийг авна.  Мөрт бичсэн утга ба элементийн cover давуу.",
                };
                learn.Checked += (s, e) => { _book.LearnStyle = true; Preview(); };
                learn.Unchecked += (s, e) => { _book.LearnStyle = false; Preview(); };
                DockPanel.SetDock(learn, Dock.Top);
                root.Children.Add(learn);
            }

            var hint = new TextBlock
            {
                Text = "Зүүн талд марк сонгоод баруун талын табаар тоо (− / +), Ø, хомутын хэлбэрийг сонгоно — саарал = анхдагч (LIRA / даалгавар / сурсан хэв маяг).  " +
                    "Доорх схем дээр алгасал дээр дарвал тэр алгаслыг сонгож огтлолыг тэнд зурна.  Улаан мөр = анхааруулга.",
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 6),
            };
            // Тайлбар нь «Гарын авлага»-д ба схемийн tooltip-д (табын хэсэгт өндөр үлдээнэ).

            var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            var lira = new Button { Content = "LIRA CSV…", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0), ToolTip = "LIRA CSV ачаалах — As-ыг «LIRA санал»-д." };
            lira.Click += (s, e) => LoadLira();
            var apply = new Button { Content = "Санал бичих", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0), ToolTip = "Саналыг хоосон нүдэнд бичих (бичсэн утга хөндөгдөхгүй)." };
            apply.Click += (s, e) => ApplySuggestions();
            var copy = new Button
            {
                Content = "Ижилд хуулах", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Энэ мөрийг ижил огтлолтой бүгдэд хуулах: сонгосон мөрийн арматур, хомутын хэлбэр, алхмыг ижил b×h-тэй бусад мөрөнд (Naviate-ийн «settings» шиг).",
            };
            copy.Click += (s, e) => CopyToSameSize();
            var task = new Button
            {
                Content = "Даалгавар…", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Тооцооны даалгавар — «MGL Лира даалгавар»-ын үр дүн: инженерийн зурсан арматураар (тасралтгүй, алгаслын нэмэлт доод, тулгуурын нэмэлт дээд) ХООСОН нүдийг бөглөнө, " +
                          "LIRA-ийн As-ыг «LIRA санал»-д.  Revit ба LIRA-ийн загварыг баганын байрлалаар тааруулна.  Бичсэн утга хөндөгдөхгүй.",
            };
            task.Click += (s, e) => LoadTask();
            var album = new Button { Content = "Албом", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Г1.000-1Г албомын арматурчлалын дүрэм (анкерлах, давхцал, хомут, бөөр …)." };
            album.Click += (s, e) => MglBb.Album.AlbumWindow.Show(new System.Windows.Interop.WindowInteropHelper(this).Handle, "дамнуруу хомут анкер давхцал");
            var presetSave = new Button { Content = "Хэв хадгалах…", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Хэв маяг хадгалах: каркасын систем, бетон, ган, гар арматураас сурсан хэв маягийг файлд — өөр төсөлд (гар арматургүй) «Хэв ачаалах»-аар авна." };
            presetSave.Click += (s, e) => SavePreset();
            var presetLoad = new Button { Content = "Хэв ачаалах…", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Хэв маяг ачаалах: өмнөх төслийн хадгалсан хэв маяг.  Маркийн мөрүүд (бичсэн утга) хөндөгдөхгүй." };
            presetLoad.Click += (s, e) => LoadPreset();
            var toGroup = new Button { Content = "Бүлгийнхээр", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Сонгосон мөрийг ижил огтлолтой мөрүүдийн дийлэнх тохиргоогоор солино («⚑ ижил огтлолын бүлгээс өөр» тэмдэгтэй мөрөнд)." };
            toGroup.Click += (s, e) => ResetToGroup();
            var rules = new Button { Content = "Тохиргоо", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Сонгосон маркийн ажиллаж буй бүх дүрэм нэрээрээ, утгатай; 🔒 = таны баталсан алтан дүрэм." };
            rules.Click += (s, e) => ShowRules();
            var guide = new Button { Content = "Гарын авлага", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 4, 0), ToolTip = "Энэ цонхыг хэрхэн ашиглах (хөтчөөр нээнэ)." };
            guide.Click += (s, e) => BeamRebarGuide.Open();
            foreach (Button b in new[] { task, album, lira, apply, copy, toGroup, presetSave, presetLoad, rules, guide }) { DockPanel.SetDock(b, Dock.Left); buttons.Children.Add(b); }
            var right = MglBb.DimLines.DimLineWindow.Buttons("Үүсгэх", Go, 0);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Children.Add(right);
            BbTheme.Buttons(buttons, "Үүсгэх");
            root.Children.Add(buttons);

            // Схем (фасад + огтлол) — гол чиглүүлэгч: алгасал дээр дарвал сонгоно, огтлол тэнд.
            var prevPanel = new DockPanel();
            _warn = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), FontSize = 12 };
            DockPanel.SetDock(_warn, Dock.Bottom);
            prevPanel.Children.Add(_warn);
            _preview = new RebarPreview { Margin = new Thickness(0, 4, 0, 0), Height = 240, ToolTip = hint.Text };
            _preview.SpanClick += OnSpanClick;
            prevPanel.Children.Add(_preview);
            root.Children.Add(BbTheme.Card("Схем — алгасал дээр дарж сонгоно (фасад + огтлол)", prevPanel, Dock.Bottom, 0));

            _spans = Grid(110);
            _spans.Columns.Add(new DataGridCheckBoxColumn { Header = "Үүсгэх", Binding = new WBinding("On") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } });
            Col(_spans, "№", "No", true, 34);
            Col(_spans, "Цэвэр урт", "Length", true, 70);
            Col(_spans, "Эхлэл дээд", "TopStart", false, 80);
            Col(_spans, "Төгсгөл дээд", "TopEnd", false, 85);
            Col(_spans, "Эхлэл нэмэлт", "AddTop", false, 90);
            Col(_spans, "Төгсгөл нэмэлт", "AddTopEnd", false, 95);
            Col(_spans, "Нэмэлт доод", "AddBottom", false, 85);
            Col(_spans, "s1", "S1", false, 45);
            Col(_spans, "s2", "S2", false, 45);
            _spans.SelectionChanged += (s, e) => { if (_sync) return; var sv = _spans.SelectedItem as SpanRowVm; if (sv != null && sv.Row.Index != _selSpan) SelectSpan(sv.Row.Index, double.NaN); };

            _grid = Grid(0);
            _grid.ItemsSource = _rows;
            _grid.Columns.Add(new DataGridCheckBoxColumn { Header = "✓", Binding = new WBinding("On") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } });
            Col(_grid, "Марк", "Mark", true, _rows.Any(r => r.Item.DupSize) ? 195 : 120);   // «ДН-1-5 (550×700) 3-р хэсэг» бүтэн харагдана
            Col(_grid, "Огтлол", "Size", true, 75);
            Col(_grid, "Алгасал", "Spans", true, 55);
            int firstCode = _grid.Columns.Count;
            Col(_grid, "Cover д/д/х", "Cover", true, 85);
            Col(_grid, "Тулгуурын дээд", "Top", false, 105);
            Col(_grid, "Доод", "Bottom", false, 70);
            Col(_grid, "Голын дээд", "SpanTop", false, 80);
            Col(_grid, "Нэмэлт дээд", "AddTop", false, 85);
            Col(_grid, "Нэмэлт доод", "AddBottom", false, 85);
            _grid.Columns.Add(new DataGridComboBoxColumn
            {
                Header = "Хомутын хэлбэр", Width = new DataGridLength(230), ItemsSource = LayoutNames.Beam.Select(x => x[1]).ToList(),
                SelectedItemBinding = new WBinding("Layout") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            });
            Col(_grid, "Хомут Ø", "StirrupD", false, 60);
            Col(_grid, "s1", "S1", false, 45);
            Col(_grid, "s2", "S2", false, 45);
            Col(_grid, "Хажуугийн", "Side", false, 75);
            // ModPlus «Spaces between rods»: төвөөс төв (мм) — дээд / доод зүүнээс баруун (n − 1), хажуу дээрээс доош (эгнээ + 1); хоосон = жигд.
            Col(_grid, "Зай дээд", "TopGaps", false, 90);
            Col(_grid, "Зай доод", "BottomGaps", false, 90);
            Col(_grid, "Зай хажуу", "SideGaps", false, 90);
            _codeCols = _grid.Columns.Skip(firstCode).ToList();
            Col(_grid, "LIRA санал", "Lira", true, 160);
            Col(_grid, "Төлөв", "Status", true, 180);
            foreach (DataGridColumn c in _codeCols) c.Visibility = Visibility.Collapsed;
            var codeToggle = new CheckBox
            {
                Content = "Код (бүх багана)", Margin = new Thickness(0, 0, 0, 4),
                ToolTip = "Туршлагатай хэрэглэгчид: «6Ø25», «60 120 60» кодоор олон мөрийг шууд засах хүснэгт — табын сонголттой синхрон.",
            };
            codeToggle.Checked += (s, e) => { foreach (DataGridColumn c in _codeCols) c.Visibility = Visibility.Visible; _gridCol.Width = new GridLength(2, GridUnitType.Star); };
            codeToggle.Unchecked += (s, e) => { foreach (DataGridColumn c in _codeCols) c.Visibility = Visibility.Collapsed; _gridCol.Width = new GridLength(560); };
            var left = new DockPanel();
            DockPanel.SetDock(codeToggle, Dock.Top);
            left.Children.Add(codeToggle);
            left.Children.Add(_grid);

            _tabs = new TabControl { Margin = new Thickness(0) };
            foreach (string t in new[] { "Үндсэн арматур", "Хомут", "Алгасал", "Туслах дамнуруу" })
                _tabs.Items.Add(new TabItem { Header = t, Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8, 6, 8, 6) } });
            if (BeamRebarFlow.ShotTab > 0 && BeamRebarFlow.ShotTab < _tabs.Items.Count) _tabs.SelectedIndex = BeamRebarFlow.ShotTab;
            else _tabs.SelectedIndex = 0;

            var main = new System.Windows.Controls.Grid();
            _gridCol = new ColumnDefinition { Width = new GridLength(560) };
            main.ColumnDefinitions.Add(_gridCol);
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var leftCard = BbTheme.Card("Дамнуруунууд (марк / огтлол бүрээр)", left, null, 0);
            System.Windows.Controls.Grid.SetColumn(leftCard, 0);
            main.Children.Add(leftCard);
            var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent };
            System.Windows.Controls.Grid.SetColumn(splitter, 1);
            main.Children.Add(splitter);
            _editorTitle = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
            var rightPanel = new DockPanel();
            DockPanel.SetDock(_editorTitle, Dock.Top);
            rightPanel.Children.Add(_editorTitle);
            rightPanel.Children.Add(_tabs);
            var rightCard = BbTheme.Card(null, rightPanel, null, 0);
            System.Windows.Controls.Grid.SetColumn(rightCard, 2);
            main.Children.Add(rightCard);
            main.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(main);
            Content = BbTheme.Frame(this, "Дамнурууны арматур", "Марк сонгоод табаар засна, схем дээр алгасал сонгоно, «Үүсгэх».", root);

            _grid.SelectionChanged += (s, e) => { if (_sync) return; _selSpan = 0; _secX = double.NaN; _selLp = 0; FillSpans(); BuildEditor(); Preview(); };
            _grid.CellEditEnding += (s, e) => Later(() => { RefreshEditor(); Preview(); });
            _spans.CellEditEnding += (s, e) => Later(() => { RefreshEditor(); Preview(); });
            _spans.CurrentCellChanged += (s, e) => Later(Preview);
            _company.Checked += (s, e) => { _book.Company = true; BuildEditor(); Preview(); };
            _code.Checked += (s, e) => { _book.Company = false; BuildEditor(); Preview(); };
            Loaded += (s, e) =>
            {
                if (_rows.Count > 0) _grid.SelectedIndex = 0;
                // Туслах дамнурууны табын зураг (gate): туслахтай эхний мөр.
                if (BeamRebarFlow.ShotTab == 3) { var lpRow = _rows.FirstOrDefault(r => r.Item.Input.LoadPoints.Count > 0); if (lpRow != null) _grid.SelectedItem = lpRow; }
                FillSpans(); BuildEditor(); Preview();
                if (BeamRebarFlow.ShotAct) SelfTest();
            };
        }

        /// <summary>Gate-ийн автомат шалгалт: табын удирдлагуудыг програмаар «дарж» мөрөнд бичигдэхийг шалгана (хулгана биш, ижил зам).</summary>
        void SelfTest()
        {
            Action<Button> click = b => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Func<DependencyObject, IEnumerable<DependencyObject>> walk = null;
            walk = d => { var res = new List<DependencyObject> { d }; if (d is Panel pn) foreach (UIElement c in pn.Children) res.AddRange(walk(c)); else if (d is ContentControl cc && cc.Content is DependencyObject co) res.AddRange(walk(co)); else if (d is Decorator dc && dc.Child != null) res.AddRange(walk(dc.Child)); return res; };
            // 1) «Үндсэн арматур»: тулгуурын дээд «+».
            BarPicker top = walk(TabBody(0)).OfType<BarPicker>().FirstOrDefault();
            if (top != null) click(top.Children.OfType<Button>().First(b => (string)b.Content == "+"));
            // 2) «Хомут»: 2-р хавтан (▭ нэг битүү).
            Border tile = walk(TabBody(1)).OfType<StirrupTiles>().SelectMany(t => t.Children.OfType<Border>()).Skip(1).FirstOrDefault();
            tile?.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            // 3) Схем дээр 2-р алгасал → «Алгасал» таб, s1 «+».
            BeamRebarRowVm r = Cur;
            List<BbSupport> sp = r != null ? BbBeamRebarPlan.InteriorSpans(r.Item.Input) : new List<BbSupport>();
            if (sp.Count > 1) OnSpanClick(1, sp[1].Mid);
            NumStepper s1 = walk(TabBody(2)).OfType<NumStepper>().FirstOrDefault();
            if (s1 != null) click(s1.Children.OfType<Button>().First(b => (string)b.Content == "+"));
            // 4) «Туслах дамнуруу»: тал бүрийн тоо «+».
            NumStepper lpn = walk(TabBody(3)).OfType<NumStepper>().FirstOrDefault();
            if (lpn != null) click(lpn.Children.OfType<Button>().First(b => (string)b.Content == "+"));
        }

        void Later(Action a) { Dispatcher.BeginInvoke(a, System.Windows.Threading.DispatcherPriority.Background); }

        static DataGrid Grid(double height)
        {
            var g = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, RowHeight = 24, SelectionMode = DataGridSelectionMode.Single,
            };
            if (height > 0) g.Height = height;
            BbTheme.Grid(g);
            return g;
        }

        static void Col(DataGrid g, string header, string path, bool ro, double w)
        {
            g.Columns.Add(new DataGridTextColumn
            {
                Header = header, IsReadOnly = ro, Width = new DataGridLength(w),
                Binding = new WBinding(path) { Mode = ro ? BindingMode.OneWay : BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            });
        }

        static TextBlock Label(string t) { return new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }; }

        void FillSpans()
        {
            var r = _grid.SelectedItem as BeamRebarRowVm;
            if (r == null) { _spans.ItemsSource = null; return; }
            List<BbSupport> spans = BbBeamRebarPlan.InteriorSpans(r.Item.Input);
            var list = new List<SpanRowVm>();
            for (int i = 0; i < spans.Count; i++)
                list.Add(new SpanRowVm { Row = r.Row.Span(i), Len = spans[i].Hi - spans[i].Lo });
            _sync = true;
            try
            {
                _spans.ItemsSource = list;
                _spans.SelectedIndex = _selSpan >= 0 && _selSpan < list.Count ? _selSpan : -1;
            }
            finally { _sync = false; }
        }

        BeamRebarRowVm Cur { get { return _grid.SelectedItem as BeamRebarRowVm; } }

        /// <summary>Сонгосон мөрийн бодит preset (анхдагч + сурсан + алтан дүрэм + мөр) — табын саарал утга.</summary>
        BbBeamPreset Eff(BeamRebarRowVm r)
        {
            try { return BbBeamRebarGen.PresetFor(_book, r.Item, null, 0, BbBeamRebarPlan.SpanCount(r.Item.Input)); }
            catch { return null; }
        }

        BbBeamRebar _plan;
        BbBeamRebar Plan(BeamRebarRowVm r)
        {
            try { return BbBeamRebarPlan.Plan(r.Item.Input, Eff(r)); } catch { return null; }
        }

        /// <summary>Табаар засвар хийсэн: хүснэгт, алгаслын хүснэгт, зураг шинэчлэгдэнэ (сонголт хөдлөхгүй).</summary>
        void Edited()
        {
            _sync = true;
            try
            {
                _grid.CommitEdit(DataGridEditingUnit.Row, true);
                _spans.CommitEdit(DataGridEditingUnit.Row, true);
                object sel = _grid.SelectedItem;
                _grid.Items.Refresh();
                if (sel != null && _grid.SelectedItem != sel) _grid.SelectedItem = sel;
                FillSpans();
            }
            finally { _sync = false; }
            Preview();
        }

        void OnSpanClick(int span, double x)
        {
            BeamRebarRowVm r = Cur;
            if (r == null) return;
            // Туслахын огтлолцол дээр дарвал тэр огтлолцлыг сонгоно.
            List<BbLoadPoint> lps = r.Item.Input.LoadPoints;
            for (int i = 0; i < lps.Count; i++)
                if (x >= lps[i].Lo - 150 && x <= lps[i].Hi + 150) { _selLp = i; if (_tabs.SelectedIndex == 3) BuildTab(3, r); }
            SelectSpan(span >= 0 ? span : _selSpan, x);
        }

        void SelectSpan(int span, double x)
        {
            BeamRebarRowVm r = Cur;
            if (r == null) return;
            _selSpan = span;
            _secX = x;
            FillSpans();
            BuildTab(2, r);
            Preview();
        }

        void BuildEditor()
        {
            BeamRebarRowVm r = Cur;
            _editorTitle.Text = r == null ? "Марк сонгоно уу" : r.Mark + "   " + r.Size + "   алгасал " + r.Spans + (r.Item.Input.LoadPoints.Count > 0 ? "   туслах " + r.Item.Input.LoadPoints.Count : "");
            for (int i = 0; i < _tabs.Items.Count; i++) BuildTab(i, r);
        }

        void RefreshEditor() { BuildEditor(); }

        ScrollViewer TabBody(int i) { return (ScrollViewer)((TabItem)_tabs.Items[i]).Content; }

        static TextBlock Head(string t) { return new TextBlock { Text = t, FontWeight = FontWeights.SemiBold, Foreground = BbTheme.AccentDark, Margin = new Thickness(0, 8, 0, 3) }; }
        static TextBlock Note(string t) { return new TextBlock { Text = t, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 4) }; }

        BarPicker Bar(StackPanel sp, string label, Func<string> get, Action<string> set, Func<BbBarSpec?> eff, string tip = null)
        {
            var b = new BarPicker(label, get, set, eff, tip);
            b.Changed += Edited;
            sp.Children.Add(b);
            return b;
        }

        NumStepper Num(StackPanel sp, string label, string unit, Func<double> get, Action<double> set, Func<double> eff, double step, double min, double max, string tip = null)
        {
            var n = new NumStepper(label, unit, get, set, eff, step, min, max, tip);
            n.Changed += Edited;
            sp.Children.Add(n);
            return n;
        }

        void BuildTab(int i, BeamRebarRowVm r)
        {
            var sp = new StackPanel();
            TabBody(i).Content = sp;
            if (r == null) return;
            if (r.Item.Skip != null) { sp.Children.Add(Note(r.Mark + ": " + r.Item.Skip)); return; }
            BbBeamPreset p = Eff(r);
            if (p == null) return;
            BbRebarRow row = r.Row;
            switch (i)
            {
                case 0:
                    {
                        sp.Children.Add(Head("Дээд"));
                        Bar(sp, "Тулгуурын дээд", () => row.Top, v => row.Top = v, () => p.Top, "Тулгуур дээрх (рамын системд тасралтгүй) дээд ажлын арматур.");
                        Bar(sp, "Голын дээд (монтаж)", () => row.SpanTop, v => row.SpanTop = v, () => p.SpanTop, "Алгаслын голын дээд — тулгуурын дээдтэй давхцана.");
                        Bar(sp, "Нэмэлт дээд (тулгуурт)", () => row.AddTop, v => row.AddTop = v, () => p.AddTop, "Бүх тулгуурын нэмэлт дээд; тулгуур тус бүрийг «Алгасал» табаар.");
                        sp.Children.Add(Head("Доод"));
                        Bar(sp, "Доод", () => row.Bottom, v => row.Bottom = v, () => p.Bottom);
                        Bar(sp, "Нэмэлт доод (алгасалд)", () => row.AddBottom, v => row.AddBottom = v, () => p.AddBottom, "Бүх алгаслын нэмэлт доод; алгасал тус бүрийг «Алгасал» табаар.");
                        sp.Children.Add(Head("Хажуугийн (бөөр)"));
                        var side = Bar(sp, "Тал бүрд эгнээ × Ø", () => row.Side, v => row.Side = v, () => p.SideRows > 0 && p.SideD > 0 ? new BbBarSpec(p.SideRows, p.SideD) : (BbBarSpec?)null,
                            "Тоо = тал бүрийн эгнээ (2 = хоёр талд 2-оор).  Анхдагч — өндрөөр автомат.");
                        sp.Children.Add(Head("Савааны зай (заавал биш)"));
                        sp.Children.Add(Note("Төвөөс төв, мм: дээд / доод — зүүнээс баруун (n − 1 тоо), хажуу — дээрээс доош.  Жишээ: «60 120 60» эсвэл «3x100».  Хоосон = жигд."));
                        sp.Children.Add(GapBox("Дээд", () => row.TopGaps, v => row.TopGaps = v));
                        sp.Children.Add(GapBox("Доод", () => row.BottomGaps, v => row.BottomGaps = v));
                        sp.Children.Add(GapBox("Хажуу", () => row.SideGaps, v => row.SideGaps = v));
                        if (r.Lira.Length > 0) { sp.Children.Add(Head("LIRA")); sp.Children.Add(Note(r.Lira)); }
                        break;
                    }
                case 1:
                    {
                        BbBeamRebar pl = Plan(r);
                        sp.Children.Add(Head("Хомутын хэлбэр — зураг дээр дарна"));
                        var tiles = new StirrupTiles(() => row.Layout, v => row.Layout = v);
                        tiles.Changed += Edited;
                        sp.Children.Add(tiles);
                        sp.Children.Add(Note("«?» = анхдагч: " + (p.Layout != BbStirrupLayout.Auto ? LayoutNames.Label(LayoutNames.Beam, p.Layout.ToString()) : p.Legs == 4 ? "▭▭ 4 салаа" : "▭ 2 салаа") + ".  Огтлолын зураг доорх схемийн баруун талд."));
                        sp.Children.Add(Head("Диаметр ба алхам"));
                        Num(sp, "Хомут Ø", "мм", () => row.StirrupD, v => row.StirrupD = (int)v, () => pl != null ? pl.StirrupD : p.StirrupD, 2, 6, 16, "Ø6 / 8 / 10 / 12 / 14 / 16.");
                        Num(sp, "s1 — тулгуурын бүс", "мм", () => row.S1, v => row.S1 = v, () => pl != null ? pl.S1 : p.S1, 25, 50, 400, "Норм: ≤ 0.5·h0, ≤ 300.");
                        Num(sp, "s2 — алгаслын гол", "мм", () => row.S2, v => row.S2 = v, () => pl != null ? pl.S2 : p.S2, 25, 50, 500, "Норм: ≤ 0.75·h0, ≤ 500.");
                        sp.Children.Add(Note("Алгасал тус бүрийн алхмыг «Алгасал» табаар."));
                        break;
                    }
                case 2:
                    {
                        List<BbSupport> spans = BbBeamRebarPlan.InteriorSpans(r.Item.Input);
                        if (spans.Count == 0) { sp.Children.Add(Note("Тулгуур хоорондын алгасал алга (консол).")); break; }
                        if (_selSpan < 0 || _selSpan >= spans.Count) _selSpan = 0;
                        var pick = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
                        pick.Children.Add(new TextBlock { Text = "Алгасал:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                        for (int k = 0; k < spans.Count; k++)
                        {
                            int kk = k;
                            bool off = row.Span(k).Off;
                            var b = new Button
                            {
                                Content = (k + 1) + (off ? " ✕" : ""), MinWidth = 34, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 2, 6, 2),
                                Background = k == _selSpan ? BbTheme.Accent : Brushes.White, Foreground = k == _selSpan ? Brushes.White : Brushes.Black,
                                ToolTip = "Цэвэр урт " + Math.Round(spans[k].Hi - spans[k].Lo) + (off ? " — үүсгэхгүй" : ""),
                            };
                            b.Click += (s, e) => SelectSpan(kk, double.NaN);
                            pick.Children.Add(b);
                        }
                        sp.Children.Add(pick);
                        BbSpanRow sr = row.Span(_selSpan);
                        int k0 = _selSpan;
                        var on = new CheckBox { Content = "Энэ алгаслыг үүсгэх", IsChecked = !sr.Off, Margin = new Thickness(0, 2, 0, 4) };
                        on.Checked += (s, e) => { sr.Off = false; Edited(); BuildTab(2, r); };
                        on.Unchecked += (s, e) => { sr.Off = true; Edited(); BuildTab(2, r); };
                        sp.Children.Add(on);
                        sp.Children.Add(Note("Цэвэр урт " + Math.Round(spans[k0].Hi - spans[k0].Lo) + " мм.  Саарал = мөрийн утга (эсвэл анхдагч)."));
                        Func<int, BbBarSpec?> topAt = j => p.TopBySupport != null && j < p.TopBySupport.Length && p.TopBySupport[j].HasValue ? p.TopBySupport[j] : p.Top;
                        Func<int, BbBarSpec?> addAt = j => p.AddTopBySupport != null && j < p.AddTopBySupport.Length && p.AddTopBySupport[j].HasValue ? p.AddTopBySupport[j] : p.AddTop;
                        sp.Children.Add(Head("Тулгуурын дээд (хоёр талд өөр байж болно)"));
                        Bar(sp, "Эхлэлийн тулгуурын дээд", () => sr.TopStart, v => sr.TopStart = v, () => topAt(k0));
                        Bar(sp, "Төгсгөлийн тулгуурын дээд", () => sr.TopEnd, v => sr.TopEnd = v, () => topAt(k0 + 1));
                        Bar(sp, "Эхлэлийн нэмэлт дээд", () => sr.AddTop, v => sr.AddTop = v, () => addAt(k0));
                        Bar(sp, "Төгсгөлийн нэмэлт дээд", () => sr.AddTopEnd, v => sr.AddTopEnd = v, () => addAt(k0 + 1));
                        sp.Children.Add(Head("Доод ба хомут"));
                        Bar(sp, "Нэмэлт доод", () => sr.AddBottom, v => sr.AddBottom = v,
                            () => p.AddBottomBySpan != null && k0 < p.AddBottomBySpan.Length && p.AddBottomBySpan[k0].HasValue ? p.AddBottomBySpan[k0] : p.AddBottom);
                        BbBeamRebar pl = Plan(r);
                        Num(sp, "s1 — энэ алгасал", "мм", () => sr.S1, v => sr.S1 = v, () => row.S1 > 0 ? row.S1 : pl != null ? pl.S1 : 0, 25, 50, 400);
                        Num(sp, "s2 — энэ алгасал", "мм", () => sr.S2, v => sr.S2 = v, () => row.S2 > 0 ? row.S2 : pl != null ? pl.S2 : 0, 25, 50, 500);
                        sp.Children.Add(Head("Бүх алгасал (код)"));
                        if (_spans.Parent is Panel old) old.Children.Remove(_spans);
                        sp.Children.Add(_spans);
                        break;
                    }
                case 3:
                    {
                        List<BbLoadPoint> lps = r.Item.Input.LoadPoints;
                        if (lps.Count == 0) { sp.Children.Add(Note("Энэ дамнуруунд тулсан туслах дамнуруу олдсонгүй.")); break; }
                        if (_selLp < 0 || _selLp >= lps.Count) _selLp = 0;
                        var pick = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
                        pick.Children.Add(new TextBlock { Text = "Огтлолцол:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                        for (int k = 0; k < lps.Count; k++)
                        {
                            int kk = k;
                            BbLoadPointRow lr0 = row.LoadPoint(lps[k].Mid, Math.Max(150, (lps[k].Hi - lps[k].Lo) / 2));
                            var b = new Button
                            {
                                Content = (k + 1) + (lr0 != null && !lr0.Empty ? (lr0.Off ? " ✕" : " ✎") : ""), MinWidth = 34, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 2, 6, 2),
                                Background = k == _selLp ? BbTheme.Accent : Brushes.White, Foreground = k == _selLp ? Brushes.White : Brushes.Black,
                                ToolTip = "x = " + Math.Round(lps[k].Mid) + ", өргөн " + Math.Round(lps[k].Hi - lps[k].Lo) + (lr0 != null && !lr0.Empty ? " — засвартай" : ""),
                            };
                            b.Click += (s, e) => { _selLp = kk; _secX = lps[kk].Mid; BuildTab(3, r); Preview(); };
                            pick.Children.Add(b);
                        }
                        sp.Children.Add(pick);
                        BbLoadPoint lp = lps[_selLp];
                        BbLoadPointRow lr = row.LoadPoint(lp.Mid, Math.Max(150, (lp.Hi - lp.Lo) / 2), true);
                        sp.Children.Add(Note("x = " + Math.Round(lp.Mid) + " мм (хэсгийн эхлэлээс), туслахын өргөн " + Math.Round(lp.Hi - lp.Lo) + ", ёроол дээд нүүрээс " + Math.Round(lp.SoffitDepth) + " мм.  ✎ = засвартай, ✕ = унтраасан."));
                        var on = new CheckBox { Content = "Энэ огтлолцолд нэмэлт хомут ба муруй арматур тавих", IsChecked = !lr.Off, Margin = new Thickness(0, 2, 0, 4) };
                        on.Checked += (s, e) => { lr.Off = false; Edited(); BuildTab(3, r); };
                        on.Unchecked += (s, e) => { lr.Off = true; Edited(); BuildTab(3, r); };
                        sp.Children.Add(on);
                        bool golden = GoldenLocked("LoadPointStirrups") || GoldenLocked("LoadPointPitch") || GoldenLocked("Bent") || GoldenLocked("BentTop");
                        if (golden) sp.Children.Add(Note("🔒 Анхдагч утга нь таны баталсан алтан дүрэм (" + p.LoadPointStirrups + "@" + p.LoadPointPitch + (p.Bent.Any ? ", " + p.Bent : "") +
                            ").  Энд өөрчилбөл зөвхөн ЭНЭ огтлолцолд хэрэгжинэ, алтан дүрэм хэвээр."));
                        sp.Children.Add(Head("Нэмэлт (өлгөх) хомут — туслахын хоёр талд"));
                        Num(sp, "Тал бүрд тоо", "ш", () => lr.Stirrups, v => lr.Stirrups = (int)v, () => p.LoadPointStirrups, 1, 1, 12);
                        Num(sp, "Алхам", "мм", () => lr.Pitch, v => lr.Pitch = v, () => p.LoadPointPitch, 10, 30, 200);
                        sp.Children.Add(Head("Муруй (эмээлний) арматур"));
                        int defD = p.Bent.D > 0 ? p.Bent.D : 16;
                        Bar(sp, "Тоо × Ø", () => lr.BentN < 0 ? "" : lr.BentN == 0 ? "0" : lr.BentN + "Ø" + (lr.BentD > 0 ? lr.BentD : defD),
                            v =>
                            {
                                if (string.IsNullOrWhiteSpace(v)) { lr.BentN = -1; lr.BentD = 0; return; }
                                if (BbBarSpecs.TryParse(v, out BbBarSpec bs)) { lr.BentN = bs.Any ? bs.N : 0; lr.BentD = bs.Any ? bs.D : 0; }
                            }, () => p.Bent, "0 = муруйгүй.");
                        Num(sp, "L3 — дээд хэвтээ", "мм", () => lr.BentTop, v => lr.BentTop = v, () => p.BentTop, 50, 200, 2000);
                        BbBarSpec eb = lp.Bent(p);
                        sp.Children.Add(BentPicture.Make(p.BentFlatExtra, lp.BentTop(p), lp.Off ? 0 : eb.N, eb.D));
                        var all = new Button { Content = "Бүх огтлолцолд хуулах", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                            ToolTip = "Энэ огтлолцлын засварыг энэ маркийн бусад бүх огтлолцолд (Alpha BIM «SET ALL»)." };
                        all.Click += (s, e) =>
                        {
                            foreach (BbLoadPoint q in lps)
                            {
                                BbLoadPointRow t = row.LoadPoint(q.Mid, Math.Max(150, (q.Hi - q.Lo) / 2), true);
                                if (ReferenceEquals(t, lr)) continue;
                                t.Off = lr.Off; t.Stirrups = lr.Stirrups; t.Pitch = lr.Pitch; t.BentN = lr.BentN; t.BentD = lr.BentD; t.BentTop = lr.BentTop;
                            }
                            Edited(); BuildTab(3, r);
                        };
                        sp.Children.Add(all);
                        break;
                    }
            }
        }

        UIElement GapBox(string label, Func<string> get, Action<string> set)
        {
            var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = false };
            var lb = new TextBlock { Text = label, Width = 175, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(lb, Dock.Left);
            d.Children.Add(lb);
            var tb = new TextBox { Width = 200, Text = get() ?? "" };
            tb.LostFocus += (s, e) =>
            {
                string v = (tb.Text ?? "").Trim();
                BbRebarRow.ParseGaps(v, out bool ok);
                tb.Background = ok ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0xE0));
                if (!ok || v == (get() ?? "")) return;
                set(v);
                Edited();
            };
            DockPanel.SetDock(tb, Dock.Left);
            d.Children.Add(tb);
            return d;
        }

        static Dictionary<string, string> _golden;
        static bool GoldenLocked(string field)
        {
            if (_golden == null)
            {
                try
                {
                    _golden = BbGoldenRules.Load(MglBb.Infra.BbStore.GoldenPath, new BbStandard())
                        .Where(x => x.Approved && x.Key.StartsWith("beamRebar.", StringComparison.Ordinal))
                        .GroupBy(x => x.Key.Substring("beamRebar.".Length)).ToDictionary(g => g.Key, g => g.Last().Value);
                }
                catch { _golden = new Dictionary<string, string>(); }
            }
            return _golden.ContainsKey(field);
        }

        void ShowRules()
        {
            BeamRebarRowVm r = Cur;
            if (r == null) { MessageBox.Show(this, "Эхлээд мөр сонгоно уу.", Title); return; }
            BbBeamPreset p = Eff(r);
            if (p != null) BeamRulesWindow.Show(this, p, r.Mark);
        }

        void Preview()
        {
            var r = _grid.SelectedItem as BeamRebarRowVm;
            _warn.Text = "";
            if (r == null) { _preview.Clear("Мөр сонговол фасад ба огтлол энд харагдана."); return; }
            if (r.Item.Skip != null) { _preview.Clear(r.Mark + ": " + r.Item.Skip); return; }
            try
            {
                int n = BbBeamRebarPlan.SpanCount(r.Item.Input);
                var errors = new List<string>();
                BbBeamPreset p = BbBeamRebarGen.PresetFor(_book, r.Item, errors, 0, n);
                _preview.SelectedSpan = _selSpan;
                _preview.SectionX = _secX;
                _preview.ShowBeam(r.Item.Input, p, r.Mark,
                    Enumerable.Range(0, n).Select(i => !(r.Row.Spans.FirstOrDefault(s => s.Index == i)?.Off ?? false)).ToArray());
                // Шууд шалгалт (улаан): мөрийн уншигдаагүй бичвэр, LIRA As-аас бага, төлөвлөгөөний анхааруулга (норм, багтахгүй, анкер).
                var w = new List<string>(errors);
                double topA = p.Top.Area + p.AddTop.Area, botA = p.Bottom.Area + p.AddBottom.Area;
                if (r.Row.AsTop > 0 && topA + 1e-6 < r.Row.AsTop) w.Add("Тулгуурын дээд " + (topA / 100).ToString("0.0") + " см² < LIRA As " + (r.Row.AsTop / 100).ToString("0.0") + " см².");
                if (r.Row.AsBottom > 0 && botA + 1e-6 < r.Row.AsBottom) w.Add("Доод " + (botA / 100).ToString("0.0") + " см² < LIRA As " + (r.Row.AsBottom / 100).ToString("0.0") + " см².");
                w.AddRange(_preview.LastWarnings);
                _warn.Text = w.Count == 0 ? "" : "⚠ " + string.Join("   ⚠ ", w.Distinct().Take(6)) + (w.Distinct().Count() > 6 ? "   … (+" + (w.Distinct().Count() - 6) + ")" : "");
            }
            catch (Exception ex) { _preview.Clear("Зураг: " + ex.Message); }
        }

        /// <summary>Ижил огтлолтой (≥ 3 мөр) бүлгийн дийлэнх тохиргоо; тэнцүү бол null.</summary>
        BeamRebarRowVm GroupMajority(BeamRebarRowVm r)
        {
            var same = _rows.Where(x => x.Size == r.Size).ToList();
            if (same.Count < 3) return null;
            var g = same.GroupBy(x => x.Signature).OrderByDescending(q => q.Count()).ToList();
            if (g.Count > 1 && g[0].Count() == g[1].Count()) return null;
            return g[0].First();
        }

        bool DiffersFromGroup(BeamRebarRowVm r)
        {
            BeamRebarRowVm m = GroupMajority(r);
            return m != null && m.Signature != r.Signature;
        }

        /// <summary>Сонгосон мөрийг ижил огтлолын бүлгийн дийлэнх тохиргоогоор (ModPlus «Replace with reinforcement settings of the group»).</summary>
        void ResetToGroup()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            var r = _grid.SelectedItem as BeamRebarRowVm;
            if (r == null) { MessageBox.Show(this, "Эхлээд мөр сонгоно уу.", Title); return; }
            BeamRebarRowVm m = GroupMajority(r);
            if (m == null) { MessageBox.Show(this, r.Size + " огтлолд дийлэнх тохиргоо алга (≥ 3 мөр, тэнцүү биш байх ёстой).", Title); return; }
            r.Row.Top = m.Row.Top; r.Row.Bottom = m.Row.Bottom; r.Row.SpanTop = m.Row.SpanTop; r.Row.AddTop = m.Row.AddTop; r.Row.AddBottom = m.Row.AddBottom;
            r.Row.Layout = m.Row.Layout; r.Row.Side = m.Row.Side; r.Row.StirrupD = m.Row.StirrupD; r.Row.S1 = m.Row.S1; r.Row.S2 = m.Row.S2;
            r.Row.TopGaps = m.Row.TopGaps; r.Row.BottomGaps = m.Row.BottomGaps; r.Row.SideGaps = m.Row.SideGaps;
            _grid.Items.Refresh();
            Preview();
        }

        void CopyToSameSize()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            var src = _grid.SelectedItem as BeamRebarRowVm;
            if (src == null) { MessageBox.Show(this, "Эхлээд мөр сонгоно уу.", Title); return; }
            int n = 0;
            foreach (BeamRebarRowVm r in _rows.Where(x => x != src && x.Size == src.Size))
            {
                r.Row.Top = src.Row.Top; r.Row.Bottom = src.Row.Bottom; r.Row.SpanTop = src.Row.SpanTop; r.Row.AddTop = src.Row.AddTop; r.Row.AddBottom = src.Row.AddBottom;
                r.Row.Layout = src.Row.Layout; r.Row.Side = src.Row.Side; r.Row.StirrupD = src.Row.StirrupD; r.Row.S1 = src.Row.S1; r.Row.S2 = src.Row.S2;
                r.Row.TopGaps = src.Row.TopGaps; r.Row.BottomGaps = src.Row.BottomGaps; r.Row.SideGaps = src.Row.SideGaps;
                n++;
            }
            _grid.Items.Refresh();
            MessageBox.Show(this, src.Size + " огтлолтой " + n + " мөрөнд хууллаа (алгаслын засварыг хуулахгүй).", Title);
        }

        /// <summary>Хэв маягийн файлын хавтас: %APPDATA%\MGL\BbStudio\presets.</summary>
        static string PresetDir()
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "BbStudio", "presets");
            Directory.CreateDirectory(d);
            return d;
        }

        void SavePreset()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { InitialDirectory = PresetDir(), Filter = "BB хэв маяг (*.json)|*.json", FileName = "хэв маяг.json", Title = "Арматурчлалын хэв маяг хадгалах" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                string name = Path.GetFileNameWithoutExtension(dlg.FileName);
                File.WriteAllText(dlg.FileName, BbJson.Write(_book.PresetJson(name)), new UTF8Encoding(false));
                MessageBox.Show(this, "«" + name + "» хадгаллаа." + (_book.Style == null || _book.Style.Empty ? "  (Сурсан хэв маяг алга — зөвхөн тохиргоо.)" : ""), Title);
            }
            catch (Exception ex) { MessageBox.Show(this, "Хадгалж чадсангүй: " + ex.Message, Title); }
        }

        void LoadPreset()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { InitialDirectory = PresetDir(), Filter = "BB хэв маяг (*.json)|*.json", Title = "Арматурчлалын хэв маяг ачаалах" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                if (!_book.ApplyPreset(BbJson.Parse(File.ReadAllText(dlg.FileName, Encoding.UTF8)), out string name))
                { MessageBox.Show(this, "Энэ файл BB-ийн хэв маяг биш.", Title); return; }
                Preview();
                MessageBox.Show(this, "«" + name + "» ачааллаа: " + (_book.Style != null ? _book.Style.Describe() : "тохиргоо") +
                                Environment.NewLine + "Цонхыг дахин нээхэд тохиргооны сонголтууд шинэчлэгдэнэ.", Title);
            }
            catch (Exception ex) { MessageBox.Show(this, "Ачаалж чадсангүй: " + ex.Message, Title); }
        }

        void LoadLira()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "CSV / текст (*.csv;*.txt)|*.csv;*.txt|Бүх файл|*.*", Title = "LIRA-ийн шаардлагатай арматур (марк; As дээд; As доод, см²)" };
            if (dlg.ShowDialog(this) != true) return;
            var errors = new List<string>();
            Dictionary<string, double[]> m;
            try { m = BbRebarBook.ParseLiraCsv(File.ReadAllText(dlg.FileName, Encoding.UTF8), errors); }
            catch (Exception ex) { MessageBox.Show(this, "Уншиж чадсангүй: " + ex.Message, Title); return; }
            int hit = 0;
            foreach (BeamRebarRowVm r in _rows)
            {
                double[] v;
                if (!m.TryGetValue(r.Mark, out v) && !m.TryGetValue(r.Item.Mark, out v)) continue;
                r.Row.AsTop = v[0];
                r.Row.AsBottom = v[1];
                hit++;
            }
            _grid.Items.Refresh();
            MessageBox.Show(this, m.Count + " марк уншлаа, " + hit + " нь энэ жагсаалтад таарлаа." + (errors.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, errors.Take(10)) : ""), Title);
        }

        void LoadTask()
        {
            BbLiraTask t = LiraTaskFill.Pick(this, out string err);
            if (t == null) { if (err != null) MessageBox.Show(this, "Уншиж чадсангүй: " + err, Title); return; }
            string msg;
            try
            {
                Autodesk.Revit.DB.Document doc = _rows.Count > 0 ? _rows[0].Item.Members[0].Document : null;
                if (doc == null) return;
                msg = LiraTaskFill.FillBeams(doc, t, _rows.Select(r => new KeyValuePair<BbBeamGenItem, BbRebarRow>(r.Item, r.Row)).ToList(), _book);
            }
            catch (Exception ex) { MessageBox.Show(this, "Тооцооны даалгавар: " + ex.Message, Title); return; }
            _grid.Items.Refresh();
            FillSpans();
            Preview();
            MessageBox.Show(this, msg, Title);
        }

        void ApplySuggestions()
        {
            int n = 0;
            foreach (BeamRebarRowVm r in _rows)
            {
                if (string.IsNullOrWhiteSpace(r.Top) && r.SuggestTop != "") { r.Top = r.SuggestTop; n++; }
                if (string.IsNullOrWhiteSpace(r.Bottom) && r.SuggestBottom != "") { r.Bottom = r.SuggestBottom; n++; }
            }
            _grid.Items.Refresh();
            MessageBox.Show(this, n + " нүдэнд LIRA-ийн санал бичлээ.", Title);
        }

        void Go()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            _spans.CommitEdit(DataGridEditingUnit.Row, true);
            _book.Company = _company.IsChecked == true;
            _book.Concrete = _concrete.SelectedItem as string ?? "B25";
            _book.Steel = (_steel.SelectedItem as string) == "A400" ? BbSteel.A400 : BbSteel.A500;
            _book.ReplaceForeign = _replace.IsChecked == true;
            _book.UseHostCover = _hostCover.IsChecked == true;
            var errors = new List<string>();
            foreach (BeamRebarRowVm r in _rows.Where(x => x.On))
                BbBeamRebarGen.PresetFor(_book, r.Item, errors, 0, BbBeamRebarPlan.SpanCount(r.Item.Input));
            if (errors.Count > 0)
            {
                MessageBox.Show(this, string.Join(Environment.NewLine, errors.Distinct().Take(15)), Title);
                return;
            }
            if (!_rows.Any(x => x.On)) { MessageBox.Show(this, "Нэг ч мөр сонгоогүй байна.", Title); return; }
            DialogResult = true;
        }
    }
}
