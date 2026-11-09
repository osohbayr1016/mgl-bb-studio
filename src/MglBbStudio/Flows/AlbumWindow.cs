using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using MglBb.Core;

namespace MglBb.Album
{
    /// <summary>
    /// «Албомын дүрэм» цонх: Г1.000-1Г Дэвтэр 1-ээс суралцсан арматурчлалын дүрэм — хайлт, сэдэв, заалт, хуудас; «PDF нээх» тухайн хуудсыг нээнэ.
    /// Арматурын цонх, анхааруулгаас асуулт (текст) өгвөл холбогдох дүрмийг эхэнд нь сонгоно.  Хэрэглэгч 2026-11-09: «ажиллаж байх үед арматурлалын
    /// асуулт ирвэл хэрэглэгчид харуулах цонх».
    /// </summary>
    internal sealed class AlbumWindow : Window
    {
        static AlbumWindow _open;
        readonly TextBox _search = new TextBox { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(6, 4, 6, 4), FontSize = 13 };
        readonly ListBox _list = new ListBox { BorderThickness = new Thickness(0) };
        readonly TextBlock _detail = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 0, 0, 10) };
        readonly TextBlock _where = new TextBlock { Foreground = BbTheme.Muted, Margin = new Thickness(0, 0, 0, 10) };
        readonly TextBlock _ask = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.AccentDark, Margin = new Thickness(0, 0, 0, 8) };
        readonly List<BbAlbumRule> _rules;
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

            var left = new DockPanel { Width = 330, Margin = new Thickness(12, 12, 6, 12) };
            DockPanel.SetDock(_search, Dock.Top);
            _search.ToolTip = "Хайх: анкер, давхцал, хомут, бөөр, багана …";
            left.Children.Add(_search);
            left.Children.Add(_list);

            var right = new StackPanel { Margin = new Thickness(6, 12, 12, 12) };
            right.Children.Add(_ask);
            right.Children.Add(_detail);
            right.Children.Add(_where);
            right.Children.Add(_pdf);
            right.Children.Add(new TextBlock
            {
                Text = "«Сурсан стандарт» — танай жишээ зургаас сурч, «Ажлын зураг үүсгэх» хэрэглэдэг дүрэм.  ✔ — программ шууд хэрэглэдэг.  Бусад албомын заалт лавлах — инженер шийднэ.",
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

            _search.TextChanged += (s, e) => Fill(BbAlbumRules.Search(_search.Text, _rules), null);
            _list.SelectionChanged += (s, e) => ShowRule(_list.SelectedItem as ListBoxItem);
            _pdf.Click += (s, e) => { if ((_list.SelectedItem as ListBoxItem)?.Tag is BbAlbumRule r) OpenPdf(this, r.Page); };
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

        void Fill(IList<BbAlbumRule> rules, IList<BbAlbumRule> hits)
        {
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
            var r = it?.Tag as BbAlbumRule;
            _detail.Text = r?.Text ?? "";
            bool album = r != null && r.Page > 0;
            _where.Text = r == null ? "" : album ? r.Topic + " — заалт " + r.Clause + ", PDF-ийн " + r.Page + "-р хуудас" + (r.Applied ? " · программ хэрэглэдэг" : "")
                : "Эх сурвалж: " + r.Clause + ".  Өөрчлөх бол инженерийн жишээ зургаас «Стандарт сурах», эсвэл «Тохиргоо».";
            _pdf.Content = album ? "PDF нээх (х." + r.Page + ")" : "PDF нээх";
            _pdf.IsEnabled = album;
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
