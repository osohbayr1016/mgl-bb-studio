using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using MglBb.Core;
using MglBb.Infra;

namespace MglBb.Golden
{
    /// <summary>
    /// «Барилга бүтээцийн зургийн алтан дүрэм» цэс: дүрэм бүрийн одоогийн (сурсан) утгыг харуулж, хэрэглэгч «Баталсан» тэмдэглэвэл тэр утга
    /// түгжигдэнэ — дараагийн сургалт хөндөхгүй.  Утгыг засаж бас батална.
    /// </summary>
    internal sealed class GoldenRulesWindow : Window
    {
        public sealed class Row
        {
            public bool Approved { get; set; }
            public string Group { get; set; }
            public string Title { get; set; }
            public string Value { get; set; }
            public string Learned { get; set; }
            public string Key { get; set; }
            public string ApprovedAt { get; set; }
            public string Group0 { get; set; }
        }

        readonly ObservableCollection<Row> _rows = new ObservableCollection<Row>();

        public static void Open(IntPtr owner)
        {
            var w = new GoldenRulesWindow();
            try { if (owner != IntPtr.Zero) new WindowInteropHelper(w).Owner = owner; } catch { }
            w.ShowDialog();
        }

        GoldenRulesWindow()
        {
            Title = "MGL ББ — Алтан дүрэм";
            Width = 1360; Height = 760; MinWidth = 700; MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            // Сурсан утга = алтан дүрэмгүйгээр ачаалсан стандарт.
            BbStandard learned;
            try { learned = BbCompanyRules.Apply(System.IO.File.Exists(BbStore.StandardPath) ? BbStandard.Load(BbStore.StandardPath) : new BbStandard()); }
            catch { learned = new BbStandard(); }
            foreach (BbGoldenRule r in BbGoldenRules.Load(BbStore.GoldenPath, learned))
                _rows.Add(new Row { Group0 = r.Group, Approved = r.Approved, Group = r.Group, Title = r.Title, Value = r.Value, Learned = BbGoldenRules.Get(learned, r.Key) ?? "", Key = r.Key, ApprovedAt = r.ApprovedAt });

            var grid = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                ItemsSource = _rows, SelectionMode = DataGridSelectionMode.Single,
            };
            var view = (ListCollectionView)CollectionViewSource.GetDefaultView(_rows);
            view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
            var gs = new GroupStyle();
            var hf = new FrameworkElementFactory(typeof(TextBlock));
            hf.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            hf.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            hf.SetValue(TextBlock.ForegroundProperty, BbTheme.AccentDark);
            hf.SetValue(TextBlock.MarginProperty, new Thickness(4, 8, 0, 2));
            gs.HeaderTemplate = new DataTemplate { VisualTree = hf };
            grid.GroupStyle.Add(gs);
            grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Баталсан", Binding = new Binding("Approved") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 80 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Дүрэм", Binding = new Binding("Title"), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = "Утга (засаж болно)", Binding = new Binding("Value"), Width = 230 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Сурсан утга", Binding = new Binding("Learned"), IsReadOnly = true, Width = 200 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Баталсан огноо", Binding = new Binding("ApprovedAt"), IsReadOnly = true, Width = 110 });
            BbTheme.Grid(grid);

            var note = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Foreground = BbTheme.Muted,
                Text = "Шалгаад зөв гэж үзсэн дүрмээ «Баталсан» болгоно уу.  Баталсан дүрмийг шинэ жишээнээс суралцахад ХӨНДӨХГҮЙ — «Ажлын зураг үүсгэх», " +
                       "«Стандартаар тэмдэглэх» үргэлж энэ утгыг хэрэглэнэ.  Батлаагүй мөр нь сурсан утгаараа явна.  bool утга: true / false.",
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var allLearned = new Button { Content = "Сурсан утгыг буцааж тавих", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
            allLearned.Click += (s, e) => { foreach (Row r in _rows.Where(x => !x.Approved)) r.Value = r.Learned; grid.Items.Refresh(); };
            var save = new Button { Content = "Хадгалах", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0) };
            save.Click += (s, e) => Save();
            var close = new Button { Content = "Хаах", Padding = new Thickness(14, 4, 14, 4) };
            close.Click += (s, e) => Close();
            buttons.Children.Add(allLearned); buttons.Children.Add(save); buttons.Children.Add(close);
            BbTheme.Buttons(buttons, "Хадгалах");

            // Жишээ зураг: сонгосон дүрмийн (эсвэл бүлгийн) зураг — GATEWAY A СУРАЛЦ-аас; «Зураг солих» өөрийнхийг нь.
            var img = new Image { Stretch = System.Windows.Media.Stretch.Uniform, Margin = new Thickness(0, 0, 0, 6) };
            var imgNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = BbTheme.Muted, FontSize = 11 };
            var setImg = new Button { Content = "Зураг солих…", Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            var side = new DockPanel { Width = 360, Margin = new Thickness(10, 0, 0, 0) };
            DockPanel.SetDock(imgNote, Dock.Bottom); DockPanel.SetDock(setImg, Dock.Bottom);
            side.Children.Add(setImg); side.Children.Add(imgNote); side.Children.Add(img);
            Action show = () =>
            {
                var row = grid.SelectedItem as Row;
                img.Source = null;
                if (row == null) { imgNote.Text = "Дүрмээ сонгоно уу."; return; }
                string path = BbGoldenRules.ImageFor(Paths.Root, new BbGoldenRule { Key = row.Key, Group = row.Group0 });
                if (path.Length == 0) { imgNote.Text = "«" + row.Group0 + "»-д жишээ зураг алга — «Зураг солих»-оор нэмнэ үү."; return; }
                try
                {
                    var bi = new System.Windows.Media.Imaging.BitmapImage();
                    bi.BeginInit(); bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.UriSource = new Uri(path); bi.EndInit();
                    img.Source = bi;
                    imgNote.Text = System.IO.Path.GetFileName(path) + " — " + (System.IO.Path.GetFileNameWithoutExtension(path) == row.Key ? "энэ дүрмийн зураг" : "«" + row.Group0 + "» бүлгийн жишээ (GATEWAY A СУРАЛЦ)");
                }
                catch (Exception ex) { imgNote.Text = "Зураг уншигдсангүй: " + ex.Message; }
            };
            grid.SelectionChanged += (s, e) => show();
            setImg.Click += (s, e) =>
            {
                if (!(grid.SelectedItem is Row row)) return;
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "«" + row.Title + "» дүрмийн жишээ зураг", Filter = "Зураг|*.png;*.jpg;*.jpeg" };
                if (dlg.ShowDialog(this) != true) return;
                try
                {
                    string dir = BbGoldenRules.ImageDir(Paths.Root);
                    System.IO.Directory.CreateDirectory(dir);
                    using (var src = System.IO.File.OpenRead(dlg.FileName))
                    {
                        var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(src, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(dec.Frames[0]);
                        using (var dst = System.IO.File.Create(System.IO.Path.Combine(dir, row.Key + ".png"))) enc.Save(dst);
                    }
                    show();
                }
                catch (Exception ex) { MessageBox.Show(this, "Зураг хадгалагдсангүй: " + ex.Message, Title); }
            };

            var dock = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(note, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom); DockPanel.SetDock(side, Dock.Right);
            dock.Children.Add(note); dock.Children.Add(buttons); dock.Children.Add(side); dock.Children.Add(grid);
            Content = BbTheme.Frame(this, "Барилга бүтээцийн зургийн алтан дүрэм", "Таны баталсан дүрмийг сургалт хөндөхгүй — дамнуруу, багана, хуудас, хучилт, хана", dock);
        }

        void Save()
        {
            var rules = new List<BbGoldenRule>();
            var probe = new BbStandard();
            foreach (Row r in _rows)
            {
                if (r.Approved && !BbGoldenRules.Set(probe, r.Key, r.Value))
                {
                    MessageBox.Show(this, "«" + r.Title + "»: утга «" + r.Value + "» буруу хэлбэртэй.", Title);
                    return;
                }
                if (r.Approved && string.IsNullOrEmpty(r.ApprovedAt)) r.ApprovedAt = DateTime.Now.ToString("yyyy-MM-dd");
                if (!r.Approved) r.ApprovedAt = "";
                rules.Add(new BbGoldenRule { Key = r.Key, Value = r.Value, Approved = r.Approved, ApprovedAt = r.ApprovedAt });
            }
            try
            {
                BbGoldenRules.Save(BbStore.GoldenPath, rules);
                MessageBox.Show(this, rules.Count(x => x.Approved) + " дүрэм баталгаажсан, хадгаллаа.  Цаашид сургалт эдгээрийг хөндөхгүй.", Title);
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, "Хадгалж чадсангүй: " + ex.Message, Title); }
        }
    }
}
