using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace MglRebarTag
{
    /// <summary>
    /// «MGL ББ» табд «Арматурын шошго» самбар, нэг товч.  ББ Студи суусан бол таб нь аль хэдийн бий — зөвхөн самбар нэмэгдэнэ.
    /// OnStartup event бүртгэхгүй, юу ч уншихгүй.
    /// </summary>
    public sealed class App : IExternalApplication
    {
        public const string TabName = "MGL ББ";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                try { application.CreateRibbonTab(TabName); }
                catch (Autodesk.Revit.Exceptions.ArgumentException) { /* таб аль хэдийн бий (ББ Студи) */ }

                RibbonPanel panel = application.CreateRibbonPanel(TabName, "Арматурын шошго");
                var data = new PushButtonData("MglTagAlign", "Tag\nalign", Assembly.GetExecutingAssembly().Location, typeof(TagAlignCommand).FullName)
                {
                    ToolTip = "Олон leader-тэй шошгоны НЭГ leader-ийн хугарлын цэг (эсвэл төгсгөл)-ийг гараар засаад энэ товчийг дарж шошгоо сонгоно — " +
                              "бусад leader бүгд зассантай ижил болно.  Шошгыг урьдчилан сонгосон бол шууд ажиллана.  Давтагдана; Esc — дуусгах.  " +
                              "Зассан leader бусдаасаа тод ялгарахгүй бол (2 leader-тэй шошго г.м.) ЭХНИЙ — бичвэрт хамгийн ойр leader-ийг загвар болгоно.  " +
                              "Огтлолд цэг болж харагдах ширхэгт: төгсгөл хэвээр, хугарлууд нэг шугамд, зураасууд параллель.",
                    LargeImage = Glyph("A", 32),
                    Image = Glyph("A", 16),
                };
                panel.AddItem(data);
                // «Давхар шошго» (хэрэглэгч 2026-11-27): давхарласан / нэг ширхгийг давхар заасан арматурын шошгыг арилгана.
                var dd = new PushButtonData("MglTagDedupe", "Давхар\nшошго", Assembly.GetExecutingAssembly().Location, typeof(TagDedupeCommand).FullName)
                {
                    ToolTip = "Давхардсан арматурын шошгыг устгана: яг ижил байрлалд давхарласан ижил шошгыг нэгтгэж, нэг ширхгийг хоёр шошго заасан бол " +
                              "илүүг нь хасна.  Ижил дугаартай өөр ширхгийн шошгыг хөндөхгүй.  Хүрээ: сонгосон хуудас / харагдац, сонгоогүй бол идэвхтэй " +
                              "харагдац (хуудас бол бүх viewport).  Ctrl+Z нэг удаа.",
                    LargeImage = Glyph("D", 32),
                    Image = Glyph("D", 16),
                };
                panel.AddItem(dd);
            }
            catch (Exception ex)
            {
                // Ribbon үүсгэж чадсангүй — Revit-ийг саатуулахгүй.
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "RebarTag");
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, "startup-error.txt"), DateTime.Now.ToString("o") + " " + ex + Environment.NewLine);
                }
                catch { }
            }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application) { return Result.Succeeded; }

        /// <summary>ББ Студийн товчтой ижил загвар: бараан-хөх дөрвөлжин дээр нэг үсэг (файлгүй).</summary>
        private static BitmapSource Glyph(string text, int size)
        {
            try
            {
                var dv = new DrawingVisual();
                using (DrawingContext dc = dv.RenderOpen())
                {
                    double r = size * 0.18;
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1F, 0x38, 0x64)), null, new Rect(0.5, 0.5, size - 1, size - 1), r, r);
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x1E)), null, new Rect(size * 0.12, size * 0.80, size * 0.76, Math.Max(1, size * 0.07)));
                    var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size * 0.58, Brushes.White, 1.0);
                    dc.DrawText(ft, new Point((size - ft.Width) / 2, (size * 0.86 - ft.Height) / 2));
                }
                var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(dv);
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }
}
