using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class BarLayoutTests
    {
        // 400×600, хамгаалах үе + хомут ≈ 45 → Ø20-ийн тэнхлэг нүүрээс 55.
        private static BbLongBar Bar(double x0, double x1, double y, double v, int d = 20, double leg0 = 0, double leg1 = 0)
        {
            return new BbLongBar { X0 = x0, X1 = x1, Y = y, V = v, D = d, LegAt0 = leg0, LegAt1 = leg1 };
        }

        [Test]
        public static void TwoLayersCountedSeparately()
        {
            var bars = new List<BbLongBar>
            {
                Bar(0, 6000, 55, 55), Bar(0, 6000, 55, 200), Bar(0, 6000, 55, 345),          // үе 1: 3Ø20
                Bar(1000, 5000, 55 + 45, 55), Bar(1000, 5000, 55 + 45, 345),                // үе 2: 2Ø20 (цэвэр зай 25)
                Bar(0, 6000, 545, 55, 16), Bar(0, 6000, 545, 345, 16),                      // дээд 2Ø16
            };
            BbFaceLayers bot = BbBarLayout.Cut(bars, 3000, 600, false);
            Assert.Eq("3Ø20 + 2Ø20", bot.ToString());
            Assert.Eq(2, bot.Layers);
            Assert.Eq(5, bot.Total);
            Assert.Eq("2Ø16", BbBarLayout.Cut(bars, 3000, 600, true).ToString());
            // Нэмэлт доод дуусаагүй хэсэгт — нэг үе.
            Assert.Eq("3Ø20", BbBarLayout.Cut(bars, 500, 600, false).ToString());
        }

        [Test]
        public static void SpliceAtSamePositionCountsOnce()
        {
            // Залгаас: хоёр саваа ижил V-д (20 мм зөрүүтэй) давхцсан хэсэгт — нэг байрлал.
            var bars = new List<BbLongBar> { Bar(0, 4000, 55, 55), Bar(3400, 8000, 55, 70), Bar(0, 8000, 55, 345) };
            Assert.Eq("2Ø20", BbBarLayout.Cut(bars, 3700, 600, false).ToString());
        }

        [Test]
        public static void StationsAndFrameAnchorage()
        {
            // Хоёр алгасалтай: тулгуур 0…500, 5500…6000, 11000…11500.
            var sup = new List<BbSupport> { new BbSupport(0, 500), new BbSupport(5500, 6000), new BbSupport(11000, 11500) };
            Assert.Eq(2, BbBarLayout.MidStations(sup).Count);
            Assert.Eq(4, BbBarLayout.FaceStations(sup, 11500).Count);
            var bars = new List<BbLongBar>
            {
                // Дээд тасралтгүй, хоёр захад баганад орж 400 мм доош (рам).
                Bar(60, 11440, 545, 55, 20, 400, 400), Bar(60, 11440, 545, 345, 20, 400, 400),
                // Дунд тулгуурын нэмэлт дээд — дайран гарна.
                Bar(4000, 7500, 545, 200),
                Bar(60, 11440, 55, 55), Bar(60, 11440, 55, 345),
            };
            BbChainLayout c = BbBarLayout.Measure("ДН-1", 400, 600, 11500, sup, bars);
            Assert.Eq(2, c.Spans);
            Assert.Eq(4, c.EndTopAnchored);   // 2 саваа × 2 зах
            Assert.Eq(0, c.EndTopStopped);
            Assert.Eq(3, c.InnerTopThrough);
            Assert.Eq("3Ø20", c.TopSup[1].ToString());   // дунд тулгуурын зүүн нүүр
            Assert.Eq("2Ø20", c.TopMid[0].ToString());
            // Энгийн каркас: дээд саваа тулгуурын нүүрэнд дуусна, хөлгүй.
            BbChainLayout s = BbBarLayout.Measure("ДН-2", 400, 600, 11500, sup, new List<BbLongBar> { Bar(480, 5520, 545, 55), Bar(5980, 11020, 545, 55) });
            Assert.Eq(0, s.EndTopAnchored);
            Assert.Eq(2, s.EndTopStopped);
        }
    }
}
