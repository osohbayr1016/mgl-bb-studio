using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace MglBb.Infra
{
    /// <summary>
    /// Ажлын зургийн ЯВЦЫН цонх — modeless (Revit-ийн цонхонд эзэмшүүлсэн, Revit-ийг түгжихгүй).  Revit-ийн API дуудахгүй: товч нь зөвхөн
    /// хүсэлт (<see cref="StopRequested"/>, <see cref="OpenFirst"/>, <see cref="OpenExcel"/>) өгнө — гүйцэтгэгч ExternalEvent-ээр биелүүлнэ.
    /// </summary>
    internal sealed class BbProgressWindow
    {
        private readonly Window _w;
        private readonly ProgressBar _bar = new ProgressBar { Height = 16, Margin = new Thickness(0, 6, 0, 4) };
        private readonly TextBlock _current = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        private readonly TextBlock _hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8) };
        private readonly ListBox _log = new ListBox { Height = 240, Margin = new Thickness(0, 6, 0, 0) };
        private readonly Button _stop, _first, _excel, _close, _go;
        private bool _done, _hasTargets;

        public bool StopRequested { get; private set; }
        public bool IsOpen { get; private set; }
        /// <summary>Очих хуудастай мөр байгаа эсэх («Хуудас руу очих» идэвхтэй).</summary>
        public bool HasTargets { get { return _hasTargets; } }

        /// <summary>«Эхний зургийг нээх» — гүйцэтгэгч ExternalEvent-ээр нээнэ.</summary>
        public event EventHandler OpenFirst;
        public event EventHandler OpenExcel;
        /// <summary>
        /// «Хуудас руу очих» (хэрэглэгч 2026-11-27): сонгосон мөрийн гишүүний хуудас (сонгоогүй бол хамгийн сүүлд дууссан гишүүнийх) — гүйцэтгэгч
        /// ExternalEvent-ээр нээнэ.  Ажил явж байх үед ч, дууссаны дараа ч идэвхтэй; дамнуруу, багана, хана, хучилт, хэвний зураг бүгд энэ цонхоор.
        /// </summary>
        public event Action<long> GoTo;

        public BbProgressWindow(string title, int total, string source)
        {
            _w = new Window
            {
                Title = title,
                Width = 560,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.CanMinimize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13,
            };
            var root = new DockPanel { Margin = new Thickness(16) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            _first = Btn("Эхний зургийг нээх", false);
            _excel = Btn("«Асуудал – Шийдэл» нээх", false);
            // «Албомын дүрэм» товч энэ цонхноос хасагдсан (хэрэглэгч 2026-11-27) — албомын хайлт ribbon-ий өөрийн товчоор.
            _go = Btn("Хуудас руу очих", false);
            _go.ToolTip = "Сонгосон мөрийн гишүүний хуудсыг нээнэ; мөр сонгоогүй бол хамгийн сүүлд дууссан гишүүнийхийг.";
            _go.Visibility = Visibility.Collapsed;
            // Ажил дууссаны дараа дарвал хуудас руу очоод цонх хаагдана (нэг товшилт); явцын үед цонх үлдэнэ.
            // Мөр дээр давхар товшвол тэр гишүүний хуудас руу.
            _log.MouseDoubleClick += (s, e) => { if (_log.SelectedItem is TextBlock tb && tb.Tag is long t && t > 0) GoTo?.Invoke(t); };
            _go.Click += (s, e) => { long id = Target(); if (id <= 0) return; GoTo?.Invoke(id); if (_done) { try { _w.Close(); } catch { } } };
            _stop = Btn("Зогсоох", true);
            _close = Btn("Хаах", true);
            _first.Visibility = Visibility.Collapsed;
            _excel.Visibility = Visibility.Collapsed;
            _stop.Click += (s, e) => RequestStop();
            _first.Click += (s, e) => OpenFirst?.Invoke(this, EventArgs.Empty);
            _excel.Click += (s, e) => OpenExcel?.Invoke(this, EventArgs.Empty);
            _close.Click += (s, e) => _w.Close();
            foreach (Button b in new[] { _go, _first, _excel, _stop, _close }) buttons.Children.Add(b);
            root.Children.Add(buttons);

            var body = new StackPanel();
            _hint.Text = "Гишүүн бүрийн хооронд Revit чөлөөлөгдөнө — загвар дээр үргэлжлүүлэн ажиллаж болно (харагдац нээх, элемент засах …).  " +
                         "Гишүүн бүр өөрийн Ctrl+Z-тэй.  " + (source ?? "");
            body.Children.Add(_hint);
            body.Children.Add(_current);
            _bar.Maximum = Math.Max(1, total);
            body.Children.Add(_bar);
            body.Children.Add(_log);
            root.Children.Add(body);
            _w.Content = root;
            _w.Closing += (s, e) => { if (!_done) RequestStop(); IsOpen = false; };
        }

        private static Button Btn(string text, bool enabled)
        {
            return new Button { Content = text, MinWidth = 90, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = enabled };
        }

        private void RequestStop()
        {
            if (_done || StopRequested) return;
            StopRequested = true;
            _stop.IsEnabled = false;
            _current.Text = "Зогсооход бэлэн — одоогийн гишүүн дуусмагц зогсоно…";
        }

        public void Show(IntPtr owner)
        {
            try { if (owner != IntPtr.Zero) new WindowInteropHelper(_w).Owner = owner; } catch { }
            IsOpen = true;
            _w.Show();
        }

        /// <param name="index">0-ээс — одоо эхэлж буй гишүүн.</param>
        public void Working(int index, int total, string text)
        {
            if (!StopRequested) _current.Text = (index + 1) + " / " + total + " — " + text + " …";
            _bar.Value = index;
        }

        /// <param name="target">Энэ мөрийн гишүүний хуудас (эсвэл харагдац)-ын ElementId; байхгүй бол −1.</param>
        public void Line(string text, long target = -1)
        {
            text = MglBb.Core.BbAlbumRules.Cite(text);
            _log.Items.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = _w.Width - 70, Tag = target });
            _log.ScrollIntoView(_log.Items[_log.Items.Count - 1]);
            if (target > 0 && !_hasTargets)
            {
                _hasTargets = true;
                _go.Visibility = Visibility.Visible;
                _go.IsEnabled = true;
            }
        }

        /// <summary>Сонгосон мөрийн хуудас; тэр мөр хуудасгүй / сонгоогүй бол хамгийн сүүлд хуудастай дууссан мөрийнх; байхгүй бол −1.</summary>
        private long Target()
        {
            if (_log.SelectedItem is TextBlock sel && sel.Tag is long st && st > 0) return st;
            for (int i = _log.Items.Count - 1; i >= 0; i--)
                if (_log.Items[i] is TextBlock tb && tb.Tag is long t && t > 0) return t;
            return -1;
        }

        public void Say(string text) { try { if (IsOpen && !string.IsNullOrEmpty(text)) _current.Text = text; } catch { } }

        /// <summary>Дараагийн цонх (ажлын зураг) гарахад урдаас нь зайлуулна — жагсаалт хадгалагдана.</summary>
        public void Minimize() { try { if (IsOpen) _w.WindowState = WindowState.Minimized; } catch { } }

        /// <summary>Асуудалгүй дууссан үед цонхыг шууд хаана (хэрэглэгч 2026-11-20: «алдаа гараагүй бол … харуулах хэрэггүй»).</summary>
        public void CloseQuiet()
        {
            _done = true;
            try { if (IsOpen) _w.Close(); } catch { }
        }

        public void Complete(string instruction, IEnumerable<string> lines, bool canOpenFirst, bool hasExcel)
        {
            _done = true;
            _bar.Value = _bar.Maximum;
            _current.Text = instruction;
            Line("────────");
            foreach (string l in lines) if (!string.IsNullOrEmpty(l)) Line(l);
            _stop.Visibility = Visibility.Collapsed;
            // «Хуудас руу очих» байгаа үед «Эхний зургийг нээх» давхардах тул нуугдана.
            canOpenFirst = canOpenFirst && !_hasTargets;
            _first.Visibility = canOpenFirst ? Visibility.Visible : Visibility.Collapsed;
            _first.IsEnabled = canOpenFirst;
            _excel.Visibility = hasExcel ? Visibility.Visible : Visibility.Collapsed;
            _excel.IsEnabled = hasExcel;
            if (_hasTargets) _go.IsDefault = true; else _close.IsDefault = true;
            try { if (_w.WindowState == WindowState.Minimized) _w.WindowState = WindowState.Normal; _w.Activate(); } catch { }
        }
    }
}
