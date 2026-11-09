using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using MglBb.Core;
using MglBb.RevitSide;
using RvtId = Autodesk.Revit.DB.ElementId;

namespace MglBb.Colorize
{
    /// <summary>Урьдчилан харах хүснэгтийн нэг мөр = Revit-ийн нэг төрөл.  Код (<see cref="Hex"/>) засахад өнгөний дөрвөлжин шууд солигдоно.</summary>
    internal sealed class ColorPreviewRow : INotifyPropertyChanged
    {
        private string _hex = "";
        private bool _use;

        public RvtId TypeId, CategoryId;
        public string Category { get; set; }
        public string TypeName { get; set; }
        public string Size { get; set; }
        public int Count { get; set; }
        /// <summary>Өнгө хаанаас ирсэн: LIRA-ийн огтлол / Excel-ийн мөр («Rectangular Bar (40x75)»), автомат, эсвэл хоосон.</summary>
        public string Source { get; set; }
        /// <summary>Нэг өнгөний бүлгийн нэр (LIRA-ийн нэг огтлолд хэд хэдэн төрөл таарвал нэг filter).</summary>
        public string GroupKey = "";

        public bool Use { get { return _use; } set { if (_use == value) return; _use = value; Changed(nameof(Use)); Changed(nameof(Dim)); } }

        /// <summary>Хэрэглэгч хүснэгтэд кодыг сольсон — өөрийн нэрээр тусдаа filter.</summary>
        public bool Manual;

        /// <summary>Анхны өнгө (тааруулалт / палитр).</summary>
        public void Seed(string hex) { _hex = hex ?? ""; _use = _hex.Length > 0; }

        /// <summary>«#RRGGBB» (хэрэглэгч засна).  «R,G,B», «#»-гүй hex ч хүлээж авна; буруу бол өмнөхөөрөө.</summary>
        public string Hex
        {
            get { return _hex; }
            set
            {
                string v = (value ?? "").Trim();
                if (v.Length == 0) { _hex = ""; Use = false; }
                else if (BbColorTable.TryColor(v, out byte r, out byte g, out byte b))
                {
                    string norm = "#" + r.ToString("X2") + g.ToString("X2") + b.ToString("X2");
                    if (norm != _hex) { Manual = true; Source = "гараар" + (string.IsNullOrEmpty(Source) || Source.StartsWith("гараар", StringComparison.Ordinal) ? "" : " (" + Source + ")"); }
                    _hex = norm;
                    Use = true;
                }
                Changed(nameof(Hex)); Changed(nameof(Swatch)); Changed(nameof(Source));
            }
        }

        public Brush Swatch
        {
            get
            {
                if (!BbColorTable.TryColor(_hex, out byte r, out byte g, out byte b)) return Brushes.Transparent;
                var br = new SolidColorBrush(Color.FromRgb(r, g, b));
                br.Freeze();
                return br;
            }
        }

        /// <summary>Тавихгүй мөр саарал.</summary>
        public Brush Dim { get { return _use ? Brushes.Black : Brushes.Gray; } }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(string n) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n)); }
    }

    /// <summary>«Өнгөөр ялгах»-ын урьдчилан харах хүснэгт (Excel маягийн DataGrid) ба мөрөөс өнгөний бүлэг.</summary>
    internal static class ColorPreview
    {
        /// <summary>Төрөл бүрт мөр: хүснэгттэй (LIRA / Excel) бол тааруулсан өнгө, эс бөгөөс автомат палитр.</summary>
        public static List<ColorPreviewRow> Rows(List<BbColorType> types, List<BbColorRow> table, bool bySize)
        {
            var res = new List<ColorPreviewRow>();
            Dictionary<int, int> m = table == null ? null : BbColorTable.Match(types.Select(t => t.Target).ToList(), table, bySize);
            List<byte[]> pal = table == null ? BbColorTable.Palette(types.Count) : null;
            for (int i = 0; i < types.Count; i++)
            {
                BbColorType t = types[i];
                var row = new ColorPreviewRow
                {
                    TypeId = t.TypeId, CategoryId = t.CategoryId, Category = t.Category, TypeName = t.Target.Name,
                    Size = BbColorize.Mm(t.Target.SizeMm), Count = t.Target.Count,
                };
                if (pal != null)
                {
                    row.Source = "автомат";
                    row.GroupKey = t.Target.Name;
                    row.Seed("#" + pal[i][0].ToString("X2") + pal[i][1].ToString("X2") + pal[i][2].ToString("X2"));
                }
                else if (m.TryGetValue(i, out int r))
                {
                    BbColorRow src = table[r];
                    row.Source = src.Key + (src.SizeMm.Length > 0 && src.Key.IndexOf(BbColorize.Mm(src.SizeMm), StringComparison.Ordinal) < 0 ? "  [" + BbColorize.Mm(src.SizeMm) + " мм]" : "");
                    row.GroupKey = src.Key;
                    row.Seed(src.Hex);
                }
                else row.Source = null;
                res.Add(row);
            }
            // Өнгөтэй нь эхэнд, дараа нь ангилал, нэрээр.
            return res.OrderBy(x => x.Use ? 0 : 1).ThenBy(x => x.Category, StringComparer.CurrentCulture).ThenBy(x => x.TypeName, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>
        /// Тавих мөрүүдийг filter бүлэг болгоно: нэг эх (LIRA-ийн огтлол) ба нэг өнгөтэй төрлүүд нэг filter («MGL Өнгө · Rectangular Bar (40x75)»); гараар өнгө сольсон
        /// төрөл өөрийн нэрээр.
        /// </summary>
        public static List<BbColorGroup> Groups(IEnumerable<ColorPreviewRow> rows)
        {
            var res = new List<BbColorGroup>();
            var byKey = new Dictionary<string, BbColorGroup>(StringComparer.Ordinal);
            foreach (ColorPreviewRow r in rows.Where(x => x.Use && x.Hex.Length > 0))
            {
                bool manual = r.Manual || string.IsNullOrEmpty(r.GroupKey);
                string label = manual ? r.TypeName : r.GroupKey;
                string key = label + "|" + r.Hex;
                if (!byKey.TryGetValue(key, out BbColorGroup g))
                {
                    BbColorTable.TryColor(r.Hex, out byte cr, out byte cg, out byte cb);
                    g = new BbColorGroup { Label = label, R = cr, G = cg, B = cb };
                    byKey[key] = g;
                    res.Add(g);
                }
                g.Types.Add(r.TypeId);
                g.Categories.Add(r.CategoryId);
                g.Count += r.Count;
            }
            return res;
        }

        /// <summary>Excel маягийн хүснэгт: ✓ · Өнгө (дөрвөлжин) · Код (засагдана) · Ангилал · Revit-ийн төрөл · Хэмжээ · Тоо · Өнгөний эх.  Багана дээр дарж эрэмбэлнэ.</summary>
        public static DataGrid Grid(IList<ColorPreviewRow> rows, double height)
        {
            var g = new DataGrid
            {
                ItemsSource = rows,
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserReorderColumns = false,
                CanUserResizeRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.All,
                HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0xD9, 0xD9)),
                VerticalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0xD9, 0xD9)),
                AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(0xF7, 0xF9, 0xFC)),
                RowHeight = 24,
                Height = height,
                SelectionMode = DataGridSelectionMode.Extended,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                Margin = new Thickness(0, 4, 0, 4),
                FontSize = 12.5,
            };
            var headerStyle = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
            headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xF5))));
            headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 4, 6, 4)));
            headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0xC8, 0xD0, 0xDA))));
            headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
            g.ColumnHeaderStyle = headerStyle;
            var rowStyle = new Style(typeof(DataGridRow));
            rowStyle.Setters.Add(new Setter(Control.ForegroundProperty, new Binding(nameof(ColorPreviewRow.Dim))));
            g.RowStyle = rowStyle;

            g.Columns.Add(new DataGridCheckBoxColumn
            {
                Header = "✓", Width = 34, SortMemberPath = nameof(ColorPreviewRow.Use),
                Binding = new Binding(nameof(ColorPreviewRow.Use)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            });
            var swatch = new FrameworkElementFactory(typeof(Border));
            swatch.SetBinding(Border.BackgroundProperty, new Binding(nameof(ColorPreviewRow.Swatch)));
            swatch.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)));
            swatch.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            swatch.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 3, 4, 3));
            swatch.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            g.Columns.Add(new DataGridTemplateColumn { Header = "Өнгө", Width = 58, CellTemplate = new DataTemplate { VisualTree = swatch }, SortMemberPath = nameof(ColorPreviewRow.Hex) });
            var mono = new Style(typeof(TextBlock));
            mono.Setters.Add(new Setter(TextBlock.FontFamilyProperty, new FontFamily("Consolas")));
            mono.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            mono.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(4, 0, 4, 0)));
            g.Columns.Add(new DataGridTextColumn
            {
                Header = "Код", Width = 82, ElementStyle = mono,
                Binding = new Binding(nameof(ColorPreviewRow.Hex)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            });
            var cell = new Style(typeof(TextBlock));
            cell.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            cell.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(4, 0, 4, 0)));
            cell.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            var right = new Style(typeof(TextBlock), cell);
            right.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            g.Columns.Add(Text("Ангилал", nameof(ColorPreviewRow.Category), 120, cell));
            g.Columns.Add(Text("Revit-ийн төрөл", nameof(ColorPreviewRow.TypeName), 2.2, cell));
            g.Columns.Add(Text("Хэмжээ, мм", nameof(ColorPreviewRow.Size), 86, right));
            g.Columns.Add(Text("Тоо", nameof(ColorPreviewRow.Count), 50, right));
            g.Columns.Add(Text("Өнгөний эх (LIRA / Excel)", nameof(ColorPreviewRow.Source), 1.6, cell));
            return g;
        }

        private static DataGridTextColumn Text(string header, string path, double width, Style style)
        {
            return new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path) { Mode = BindingMode.OneWay },
                IsReadOnly = true,
                ElementStyle = style,
                Width = width > 5 ? new DataGridLength(width) : new DataGridLength(width, DataGridLengthUnitType.Star),
            };
        }
    }
}
