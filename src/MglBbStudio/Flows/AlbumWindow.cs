using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MglBb.Core;

namespace MglBb.Album
{
    /// <summary>
    /// «Албомын дүрэм» цонх: Г1.000-1Г Дэвтэр 1-ээс суралцсан арматурчлалын дүрэм — хайлт, сэдэв, заалт, хуудас; «PDF нээх» тухайн хуудсыг нээнэ.
    /// Хайлт = албомын БҮХ хуудасны бүрэн текст (Core/BbAlbumSearch, Resources/album-index.txt): «хавтан суурь дунд үе» гэхэд холбогдох хуудас,
    /// таарсан өгүүлбэрийг шууд заана (хэрэглэгч 2026-11-12) — суурь, багана, дамнуруу, хучилт, хана, шат, эдлэхүүн бүгд.
    /// Арматурын цонх, анхааруулгаас асуулт (текст) өгвөл холбогдох дүрмийг эхэнд нь сонгоно.  Хэрэглэгч 2026-11-09: «ажиллаж байх үед арматурлалын
    /// асуулт ирвэл хэрэглэгчид харуулах цонх».
    /// </summary>
    internal sealed class AlbumWindow : Window
    {
        static AlbumWindow _open;
        readonly TextBox _search = new TextBox { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(6, 4, 6, 4), FontSize = 13 };
        readonly ListBox _list = new ListBox { BorderThickness = new Thickness(0) };
        readonly TextBlock _detail = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 0, 0, 10) };
        readonly TextBlock _where = new TextBlock { Foreground = BbTheme.Muted, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
        readonly TextBlock _count = new TextBlock { Foreground = BbTheme.Muted, FontSize = 11, Margin = new Thickness(2, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
        readonly TextBlock _ask = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.AccentDark, Margin = new Thickness(0, 0, 0, 8) };
        readonly List<BbAlbumRule> _rules;
        /// <summary>Хайлтын нэгжүүд: дүрмүүд + албомын хуудсууд.</summary>
        readonly List<BbAlbumPage> _units;
        static List<BbAlbumPage> _pages;

        /// <summary>Албомын хуудсуудын индекс (плагинд нөөц болж орсон album-index.txt), нэг удаа уншина.</summary>
        static List<BbAlbumPage> Pages()
        {
            if (_pages != null) return _pages;
            try
            {
                using (Stream st = typeof(AlbumWindow).Assembly.GetManifestResourceStream("MglBb.album-index.txt"))
                using (var rd = new StreamReader(st, System.Text.Encoding.UTF8))
                    _pages = BbAlbumSearch.Parse(rd.ReadToEnd());
            }
            catch { _pages = new List<BbAlbumPage>(); }
            return _pages;
        }
        readonly Button _pdf = new Button { Content = "PDF нээх", Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };

        /// <summary>Нээх (нээлттэй бол урд гаргаад асуултаар шинэчилнэ).  <paramref name="question"/> — анхааруулга / асуултын текст (null = бүгд).</summary>
        public static void Show(IntPtr owner, string question = null)
        {
            if (_open == null || !_open.IsLoaded)
            {
                _open = new AlbumWindow();
                try { if (owner != IntPtr.Zero) new WindowInteropHelper(_open).Owner = owner; } catch { }
                _open.Closed += (s, e) => _open = null;
                _open.Show();
            }
            _open.Ask(question);
            try { if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal; _open.Activate(); } catch { }
        }

        AlbumWindow()
        {
            Title = "MGL ББ — Албомын дүрэм ба заавар";
            Width = 900; Height = 620; MinWidth = 640; MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            // Албомын дүрэм + СУРСАН стандартын заавар (хэрэглэгч 2026-11-09).
            _rules = BbAlbumRules.All.ToList();
            try { _rules.InsertRange(0, BbStandardGuide.Rules(MglBb.Infra.BbStore.LoadStandard(out string _))); } catch { }
            _units = _rules.Select(BbAlbumSearch.FromRule).Concat(Pages()).ToList();

            var left = new DockPanel { Width = 330, Margin = new Thickness(12, 12, 6, 12) };
            DockPanel.SetDock(_search, Dock.Top);
            _search.ToolTip = "Албомоос хайх — жишээ нь: хавтан суурь дунд үе · хучилт нүх · шатны өгсөл · зоорийн хана · багана муфт · х78 (хуудас).  Enter — PDF-ийн хуудсыг нээнэ.";
            left.Children.Add(_search);
            DockPanel.SetDock(_count, Dock.Top);
            left.Children.Add(_count);
            left.Children.Add(_list);

            var right = new StackPanel { Margin = new Thickness(6, 12, 12, 12) };
            right.Children.Add(_ask);
            right.Children.Add(_detail);
            right.Children.Add(_where);
            right.Children.Add(_pdf);
            right.Children.Add(new TextBlock
            {
                Text = "Хайлт албомын бүх хуудсыг (суурь, багана, дамнуруу, хучилт, хана, шат, эдлэхүүн) хамарна; залгавар, ө/о ү/у, ижил утгат үгийг (анкер = тээглүүр, давхцал = зөрүүлгэн залгаас) ойлгоно.  «Сурсан стандарт» — танай жишээ зургаас сурч, «Ажлын зураг үүсгэх» хэрэглэдэг дүрэм.  ✔ — программ шууд хэрэглэдэг.  Бусад албомын заалт лавлах — инженер шийднэ.",
                Foreground = BbTheme.Muted, FontSize = 11, Margin = new Thickness(0, 16, 0, 0), TextWrapping = TextWrapping.Wrap,
            });

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var lb = BbTheme.Card(null, left);
            Grid.SetColumn(lb, 0);
            var rb = BbTheme.Card(null, new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Grid.SetColumn(rb, 1);
            grid.Children.Add(lb);
            grid.Children.Add(rb);
            Content = BbTheme.Frame(this, "Албомын дүрэм", BbAlbumRules.Title, grid);
            BbTheme.Button(_pdf, true);

            _search.TextChanged += (s, e) => Search();
            _search.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; }
                else if (e.Key == Key.Down && _list.Items.Count > 0) { _list.SelectedIndex = Math.Min(_list.SelectedIndex + 1, _list.Items.Count - 1); _list.ScrollIntoView(_list.SelectedItem); e.Handled = true; }
                else if (e.Key == Key.Up && _list.Items.Count > 0) { _list.SelectedIndex = Math.Max(_list.SelectedIndex - 1, 0); _list.ScrollIntoView(_list.SelectedItem); e.Handled = true; }
            };
            _list.SelectionChanged += (s, e) => ShowRule(_list.SelectedItem as ListBoxItem);
            _list.MouseDoubleClick += (s, e) => OpenSelected();
            _pdf.Click += (s, e) => OpenSelected();
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            Loaded += (s, e) => _search.Focus();
        }

        void Ask(string question)
        {
            if (string.IsNullOrWhiteSpace(question))
            {
                _ask.Text = "";
                Fill(_rules, null);
                return;
            }
            List<BbAlbumRule> hit = BbAlbumRules.Match(question, 5, _rules);
            _ask.Text = "Асуулт: " + question + (hit.Count == 0 ? "\nАлбомоос шууд таарах заалт олдсонгүй — хайлтаар үзнэ үү." : "");
            Fill(hit.Count > 0 ? hit.Concat(_rules.Except(hit)).ToList() : _rules, hit);
        }

        int SelectedPage()
        {
            object tag = (_list.SelectedItem as ListBoxItem)?.Tag;
            return tag is BbAlbumHit h ? h.Page.Page : tag is BbAlbumRule r ? r.Page : 0;
        }

        void OpenSelected()
        {
            int page = SelectedPage();
            if (page > 0) OpenPdf(this, page);
        }

        /// <summary>Хайлтын хайрцаг: хоосон бол бүх дүрэм, эс бөгөөс дүрэм + албомын хуудсууд хамаарлаар эрэмбэлэгдэнэ.</summary>
        void Search()
        {
            string q = _search.Text;
            if (string.IsNullOrWhiteSpace(q)) { Fill(_rules, null); return; }
            List<BbAlbumHit> hits = BbAlbumSearch.Find(q, _units);
            _list.Items.Clear();
            foreach (BbAlbumHit h in hits)
            {
                BbAlbumRule r = h.Rule;
                var sp = new StackPanel { Margin = new Thickness(2, 4, 2, 4) };
                string head = r != null ? (r.Applied ? "✔ " : "") + r.Topic + " · " + r.Clause : "х." + h.Page.Page + " · " + h.Page.Section;
                sp.Children.Add(new TextBlock { Text = head, FontWeight = FontWeights.SemiBold, Foreground = h.Exact ? BbTheme.AccentDark : BbTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis });
                if (r == null && h.Page.Title.Length > 0)
                    sp.Children.Add(new TextBlock { Text = FirstTitle(h), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
                var snip = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Foreground = BbTheme.Muted, FontSize = 11 };
                Mark(snip, h.Snippets.FirstOrDefault(x => r != null || h.Page.Title.IndexOf(x, StringComparison.Ordinal) < 0) ?? h.Snippets.FirstOrDefault() ?? "", h, 160);
                sp.Children.Add(snip);
                _list.Items.Add(new ListBoxItem { Content = sp, Tag = h, Background = h.Exact ? BbTheme.AccentSoft : Brushes.Transparent });
            }
            int pages = hits.Count(h => h.Rule == null);
            _count.Text = hits.Count == 0 ? "Олдсонгүй — өөр үгээр, эсвэл цөөн үгээр хайж үзнэ үү."
                : (hits.Count - pages > 0 ? (hits.Count - pages) + " дүрэм, " : "") + pages + " хуудас · хамгийн тохирох нь эхэнд";
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            else ShowRule(null);
        }

        /// <summary>Асуултын үг хамгийн олон орсон гарчиг (байхгүй бол эхний гарчиг).</summary>
        static string FirstTitle(BbAlbumHit h)
        {
            string[] t = h.Page.Title.Split(new[] { " | " }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0) return "";
            return t.OrderByDescending(x => BbAlbumSearch.Words(x).Count(w => BbAlbumSearch.IsHit(w, h))).First();
        }

        /// <summary>Текстийг таарсан үгсийг нь тодруулж бичнэ; max > 0 бол эхний таарсан үгийн орчмоор тайрна.</summary>
        static void Mark(TextBlock tb, string text, BbAlbumHit h, int max = 0)
        {
            tb.Inlines.Clear();
            Add(tb.Inlines, text, h, max);
        }

        static void Add(InlineCollection inl, string text, BbAlbumHit h, int max = 0)
        {
            if (string.IsNullOrEmpty(text)) return;
            var spans = new List<KeyValuePair<int, int>>();
            int st = -1;
            for (int i = 0; i <= text.Length; i++)
            {
                bool w = i < text.Length && char.IsLetterOrDigit(text[i]);
                if (w && st < 0) st = i;
                else if (!w && st >= 0)
                {
                    if (BbAlbumSearch.IsHit(text.Substring(st, i - st), h)) spans.Add(new KeyValuePair<int, int>(st, i));
                    st = -1;
                }
            }
            int from = 0, to = text.Length;
            if (max > 0 && text.Length > max)
            {
                from = spans.Count > 0 ? Math.Max(0, spans[0].Key - max / 4) : 0;
                while (from > 0 && char.IsLetterOrDigit(text[from - 1])) from--;
                to = Math.Min(text.Length, from + max);
            }
            if (from > 0) inl.Add(new Run("… "));
            int pos = from;
            foreach (var sp in spans)
            {
                if (sp.Key < pos || sp.Value > to) continue;
                if (sp.Key > pos) inl.Add(new Run(text.Substring(pos, sp.Key - pos)));
                inl.Add(new Run(text.Substring(sp.Key, sp.Value - sp.Key)) { FontWeight = FontWeights.Bold, Foreground = BbTheme.AccentDark });
                pos = sp.Value;
            }
            if (pos < to) inl.Add(new Run(text.Substring(pos, to - pos)));
            if (to < text.Length) inl.Add(new Run(" …"));
        }

        void Fill(IList<BbAlbumRule> rules, IList<BbAlbumRule> hits)
        {
            _count.Text = hits == null ? rules.Count + " дүрэм · албомын бүх хуудаснаас хайхын тулд дээр бичнэ үү" : "";
            _list.Items.Clear();
            foreach (BbAlbumRule r in rules)
            {
                bool hot = hits != null && hits.Contains(r);
                var sp = new StackPanel { Margin = new Thickness(2, 4, 2, 4) };
                sp.Children.Add(new TextBlock { Text = (r.Applied ? "✔ " : "") + r.Topic + " · " + r.Clause, FontWeight = FontWeights.SemiBold, Foreground = hot ? BbTheme.AccentDark : BbTheme.Text });
                sp.Children.Add(new TextBlock { Text = r.Text, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = BbTheme.Muted, FontSize = 11 });
                _list.Items.Add(new ListBoxItem { Content = sp, Tag = r, Background = hot ? BbTheme.AccentSoft : Brushes.Transparent });
            }
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            else ShowRule(null);
        }

        void ShowRule(ListBoxItem it)
        {
            if (it?.Tag is BbAlbumHit h)
            {
                if (h.Rule == null) { ShowPage(h); return; }
                ShowRule(new ListBoxItem { Tag = h.Rule });
                Mark(_detail, h.Rule.Text, h);
                return;
            }
            var r = it?.Tag as BbAlbumRule;
            _detail.Text = r?.Text ?? "";
            bool album = r != null && r.Page > 0;
            _where.Text = r == null ? "" : album ? r.Topic + " — заалт " + r.Clause + ", PDF-ийн " + r.Page + "-р хуудас" + (r.Applied ? " · программ хэрэглэдэг" : "")
                : "Эх сурвалж: " + r.Clause + ".  Өөрчлөх бол инженерийн жишээ зургаас «Стандарт сурах», эсвэл «Тохиргоо».";
            _pdf.Content = album ? "PDF нээх (х." + r.Page + ")" : "PDF нээх";
            _pdf.IsEnabled = album;
        }

        /// <summary>Албомын хуудас: гарчиг, таарсан хэсгүүд (үг нь тодорсон), хуудсыг нээх товч.</summary>
        void ShowPage(BbAlbumHit h)
        {
            BbAlbumPage pg = h.Page;
            _detail.Inlines.Clear();
            string[] titles = pg.Title.Split(new[] { " | " }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string t in titles.Take(4))
            {
                var b = new Span { FontWeight = FontWeights.SemiBold };
                Add(b.Inlines, t, h);
                _detail.Inlines.Add(b);
                _detail.Inlines.Add(new LineBreak());
            }
            if (titles.Length > 0) _detail.Inlines.Add(new LineBreak());
            List<string> body = h.Snippets.Where(x => pg.Title.IndexOf(x, StringComparison.Ordinal) < 0).ToList();
            if (body.Count == 0) body = pg.Passages.Where(x => x.Length > 40).Take(4).ToList();
            foreach (string sn in body)
            {
                _detail.Inlines.Add(new Run("•  ") { Foreground = BbTheme.Muted });
                Add(_detail.Inlines, sn, h, 900);
                _detail.Inlines.Add(new LineBreak());
                _detail.Inlines.Add(new LineBreak());
            }
            _where.Text = pg.Section + (pg.Code.Length > 0 ? " · " + pg.Code : "") + " — PDF-ийн " + pg.Page + "-р хуудас.  Зураг, хүснэгтийг «PDF нээх»-ээр үзнэ (Enter / хоёр товшилт).";
            _pdf.Content = "PDF нээх (х." + pg.Page + ")";
            _pdf.IsEnabled = true;
        }

        static string PdfPath(Window owner)
        {
            string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "BbStudio", "album-pdf.txt");
            try { if (File.Exists(cfg)) { string p = File.ReadAllText(cfg).Trim(); if (File.Exists(p)) return p; } } catch { }
            if (File.Exists(BbAlbumRules.DefaultPdf)) return BbAlbumRules.DefaultPdf;
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Албомын PDF (Г1.000-1Г Дэвтэр 1)", Filter = "PDF|*.pdf" };
            if (dlg.ShowDialog(owner) != true) return null;
            try { Directory.CreateDirectory(Path.GetDirectoryName(cfg)); File.WriteAllText(cfg, dlg.FileName); } catch { }
            return dlg.FileName;
        }

        /// <summary>Хуудсаар нээх: Edge (#page=N), бүтэхгүй бол үндсэн PDF уншигч (эхний хуудсаас).</summary>
        static void OpenPdf(Window owner, int page)
        {
            string p = PdfPath(owner);
            if (p == null) return;
            string url = new Uri(p).AbsoluteUri + "#page=" + page;
            try { Process.Start(new ProcessStartInfo("msedge", "\"" + url + "\"") { UseShellExecute = true }); return; } catch { }
            try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(owner, "PDF нээгдсэнгүй: " + ex.Message, "Албомын дүрэм"); }
        }
    }
}
