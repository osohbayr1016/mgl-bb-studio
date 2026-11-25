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
        public static void MovableTagIsShiftedClear()
        {
            var b = new List<BbInkBox>
            {
                new BbInkBox("dim", "1575", 1, 0, 0, 10, 3),
                new BbInkBox("tag", "⑭", 2, 8, 1, 14, 4),            // 2 мм баруун ирмэг рүү орсон
            };
            var mv = BbOverlap.PlanMoves(b, x => x.Kind == "tag");
            Assert.Eq(1, mv.Count);
            Assert.Eq(2L, mv[0].Box.Id);
            Assert.True(mv[0].DU > 2.5 && mv[0].DU < 2.7, "баруун тийш 2 + 0.6 мм: " + mv[0].DU);
            Assert.Eq(0, BbOverlap.Find(b).Count);
        }

        [Test]
        public static void FixedBoxesAndFarMovesAreLeft()
        {
            var b = new List<BbInkBox>
            {
                new BbInkBox("dim", "1575", 1, 0, 0, 10, 3),
                new BbInkBox("dim", "875", 2, 5, 1, 12, 4),
            };
            Assert.Eq(0, BbOverlap.PlanMoves(b, x => x.Kind == "tag").Count);   // хэмжээс зөөгдөхгүй
            var big = new List<BbInkBox>
            {
                new BbInkBox("text", "ТАЙЛБАР", 1, 0, 0, 40, 30),
                new BbInkBox("tag", "⑭", 2, 15, 12, 20, 15),          // гарах зай > 6 мм
            };
            Assert.Eq(0, BbOverlap.PlanMoves(big, x => x.Kind == "tag").Count);
        }

        [Test]
        public static void MoveAvoidsNewClashAndKeepsRow()
        {
            // ⑬ ⑭ нэг эгнээнд (V0 = 0); ⑭ нь «-150»-ийг дарсан, дээр нь хэмжээс — зүүн/баруун/дээш хаалттай → доош (эгнээнээс гарна) эсвэл хоёр саадыг давна.
            var b = new List<BbInkBox>
            {
                new BbInkBox("tag", "⑬", 1, 0, 0, 5, 3),
                new BbInkBox("tag", "⑭", 2, 6, 0, 11, 3),
                new BbInkBox("text", "-150", 3, 9, 0.5, 13, 2.5),
                new BbInkBox("dim", "3600", 4, 5, 3.2, 14, 6),
            };
            var mv = BbOverlap.PlanMoves(b, x => x.Kind == "tag");
            Assert.True(mv.Count >= 1);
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
