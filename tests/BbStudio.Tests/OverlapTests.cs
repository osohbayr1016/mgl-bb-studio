using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class OverlapTests
    {
        [Test]
        public static void OverlappingTextsAreFound()
        {
            var b = new List<BbInkBox>
            {
                new BbInkBox("bubble", "Y5", 1, 0, 0, 8, 8),
                new BbInkBox("dim", "100x20", 2, 5, 2, 20, 4.5),   // бөмбөлөг рүү 3 мм орсон
                new BbInkBox("tag", "⑭ 43⌀12 -150", 3, 40, 0, 60, 3),
            };
            var c = BbOverlap.Find(b);
            Assert.Eq(1, c.Count);
            Assert.True((c[0].A.Id == 1 && c[0].B.Id == 2) || (c[0].A.Id == 2 && c[0].B.Id == 1));
            Assert.True(c[0].Depth > 2.4 && c[0].Depth < 2.6, "гүн = жижиг тал 2.5");
        }

        [Test]
        public static void TouchingAndSameOwnerAreIgnored()
        {
            var b = new List<BbInkBox>
            {
                new BbInkBox("dim", "3600", 1, 0, 0, 10, 3),
                new BbInkBox("dim", "6300", 2, 10.2, 0, 20, 3),          // 0.2 мм шүргэлт — тоолохгүй
                new BbInkBox("dim", "50", 3, 2, 0, 6, 3, owner: 1),      // нэг хэмжээсийн сегмент
            };
            Assert.Eq(0, BbOverlap.Find(b).Count);
        }

        [Test]
        public static void TextWidthGrowsWithLength()
        {
            double a = BbOverlap.TextWidth("150", 2.5), b = BbOverlap.TextWidth("150x24=3600", 2.5);
            Assert.True(a > 3 && a < 6, "«150» ≈ 4.5 мм");
            Assert.True(b > 3 * a - 2, "урт бичвэр урт");
            Assert.Eq(0.0, BbOverlap.TextWidth("", 2.5));
        }
    }
}
