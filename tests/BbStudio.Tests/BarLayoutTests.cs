using System;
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

        private static BbFaceLayers F(params int[] nd)
        {
            var f = new BbFaceLayers();
            for (int i = 0; i + 1 < nd.Length; i += 2) { f.Count.Add(nd[i]); f.D.Add(nd[i + 1]); }
            return f;
        }

        private static BbChainLayout Chain(double b, double h, BbFaceLayers topMid, BbFaceLayers topSup, BbFaceLayers botMid)
        {
            var c = new BbChainLayout { B = b, H = h, Spans = 1 };
            c.TopMid.Add(topMid); c.TopSup.Add(topSup); c.TopSup.Add(topSup); c.BotMid.Add(botMid);
            return c;
        }

        [Test]
        public static void StyleLearnsCountPerWidthNotDiameter()
        {
            var chains = new List<BbChainLayout>
            {
                // b=400: 4 үе бүрт, дээд тасралтгүй монтаж Ø12.
                Chain(400, 700, F(4, 12), F(4, 28), F(4, 25)), Chain(400, 700, F(4, 12), F(4, 25), F(4, 22)), Chain(400, 700, F(4, 12), F(4, 28, 2, 28), F(4, 25)),
                // b=600: 6, тулгуурт ихэвчлэн 2-р үе +2.
                Chain(600, 800, F(6, 12), F(6, 28, 2, 28), F(6, 28)), Chain(600, 800, F(6, 12), F(6, 25, 2, 25), F(6, 25, 2, 25)), Chain(600, 800, F(6, 12), F(6, 28), F(6, 28)),
                // b=600 нам (h 500): дээд тасралтгүй үндсэн Ø28.
                Chain(600, 500, F(6, 28), F(6, 28), F(6, 25)), Chain(600, 500, F(6, 28), F(6, 28), F(6, 25)), Chain(600, 500, F(6, 25), F(6, 28), F(6, 25)),
                // ганц гинж — хасна.
                Chain(300, 500, F(2, 12), F(3, 20), F(3, 20)),
            };
            BbBarLayoutStyle st = BbBarLayoutStyle.Learn("ЖИШЭЭ-1", chains);
            Assert.Eq(3, st.Rows.Count);
            BbBarLayoutRow r400 = st.For(400, 700);
            Assert.Eq(4, r400.PerLayer);
            Assert.False(r400.TopContMain);
            BbBarLayoutRow r600 = st.For(610, 800);
            Assert.Eq(6, r600.PerLayer);
            Assert.Eq(2, r600.TopSecondN);
            Assert.True(r600.TopSecondShare > 0.6);
            Assert.True(st.For(600, 500).TopContMain, "нам дамнуруу — дээд тасралтгүй үндсэн");
            Assert.True(st.For(300, 500) == null || st.For(300, 500).B != 300, "ганц гинжээс сурахгүй");
            // JSON буцаалт.
            BbBarLayoutStyle back = BbBarLayoutStyle.FromJson(BbJson.Parse(BbJson.Write(st.ToJson())));
            Assert.Eq(st.Rows.Count, back.Rows.Count);
            Assert.Eq(6, back.For(600, 800).PerLayer);
        }

        [Test]
        public static void ApprovedStyleSetsPresetCountsAndContinuity()
        {
            var j1 = new BbBarLayoutStyle { Name = "ЖИШЭЭ-1" };
            j1.Rows.Add(new BbBarLayoutRow { B = 400, Low = false, PerLayer = 4, TopContMain = true, TopContD = 28 });
            j1.Rows.Add(new BbBarLayoutRow { B = 600, Low = false, PerLayer = 6, TopContMain = false, TopContD = 12 });
            var ga = new BbBarLayoutStyle { Name = "GATEWAY A" };
            ga.Rows.Add(new BbBarLayoutRow { B = 400, Low = false, PerLayer = 4, TopContMain = false, TopContD = 12 });
            ga.Rows.Add(new BbBarLayoutRow { B = 600, Low = true, PerLayer = 6, TopContMain = true, TopContD = 28 });
            Action old = BbBarLayoutStyle.Loader;
            BbBarLayoutStyle.Loader = null;
            BbBarLayoutStyle.Approved.Clear();
            BbBarLayoutStyle.Approved[j1.Name] = j1;
            BbBarLayoutStyle.Approved[ga.Name] = ga;
            try
            {
                var book = new BbRebarBook { BarStyle = "ЖИШЭЭ-1" };
                BbBeamPreset p = book.Preset(new BbRebarRow { Mark = "ДН-1" }, 400, null, 700);
                Assert.Eq(4, p.Top.N);
                Assert.False(p.SupportTop, "ЖИШЭЭ-1 b=400: дээд тасралтгүй үндсэн");
                Assert.Eq(4, p.MaxPerLayer);
                book.BarStyle = "";   // анхдагч GATEWAY A
                Assert.True(book.Preset(new BbRebarRow { Mark = "ДН-1" }, 400, null, 700).SupportTop, "GATEWAY A b=400: монтаж");
                Assert.False(book.Preset(new BbRebarRow { Mark = "ДН-2" }, 600, null, 500).SupportTop, "нам дамнуруу: тасралтгүй үндсэн");
                // Бичсэн утга давуу.
                Assert.Eq(8, book.Preset(new BbRebarRow { Mark = "ДН-3", Top = "8Ø25" }, 600, null, 500).Top.N);
                // Батлагдсан JSON буцаалт.
                object j = BbJson.Parse(BbJson.Write(BbBarLayoutStyle.ApprovedJson("2026-11-10")));
                BbBarLayoutStyle.LoadApproved(j);
                Assert.Eq(2, BbBarLayoutStyle.Approved.Count);
            }
            finally { BbBarLayoutStyle.Approved.Clear(); BbBarLayoutStyle.Loader = old; }
        }
    }
}
