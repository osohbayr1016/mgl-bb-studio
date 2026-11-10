using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class ColTagLayoutTests
    {
        [Test]
        public static void RowsGetOneTagEachLeftStackedAndSeparated()
        {
            // 600×600 багана (мм, цаас = 1): дээд эгнээ 4 ширхэг, дунд 2, доод 4 — ижил позиц; нэг хомут.
            var bars = new List<BbColBar>();
            long id = 1;
            foreach (double r in new[] { 50.0, 216, 383, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 550, Key = "pos|1" });
            foreach (double r in new[] { 50.0, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 300, Key = "pos|2" });
            foreach (double r in new[] { 50.0, 216, 383, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 50, Key = "pos|1" });
            var st = new List<BbColStirrup> { new BbColStirrup { Id = 99, R = 40, U = 300 } };
            List<BbColTag> tags = BbColTagLayout.Plan(bars, st, 1, 5.5);
            Assert.Eq(4, tags.Count);
            BbColTag top = tags.First(t => !t.Stirrup && t.Leaders.Any(l => l.EndU == 550));
            Assert.Eq(4, top.Leaders.Count);
            Assert.Near(554.2, top.HeadU, 1e-9);
            Assert.Near(50 - 1.7, top.Leaders[0].ElbowR, 1e-9);
            BbColTag bottom = tags.First(t => !t.Stirrup && t.Leaders.Any(l => l.EndU == 50));
            Assert.True(bottom.HeadU < 50);
            var hu = tags.Select(t => t.HeadU).OrderBy(x => x).ToList();
            for (int i = 1; i < hu.Count; i++) Assert.True(hu[i] - hu[i - 1] >= 5.5 - 1e-9);
        }

        [Test]
        public static void SamePositionMergesAcrossRows()
        {
            // Дээд ба доод эгнээ ижил позиц (pos|1) → бүс бүрд нэг шошго (4 хөл, өөрийн эгнээнд); дунд эгнээ (pos|2) зүүн талын ширхэгт л хөлтэй.
            var bars = new List<BbColBar>();
            long id = 1;
            foreach (double r in new[] { 50.0, 216, 383, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 550, Key = "pos|1" });
            foreach (double r in new[] { 50.0, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 320, Key = "pos|2" });
            foreach (double r in new[] { 50.0, 216, 383, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 50, Key = "pos|1" });
            List<BbColTag> tags = BbColTagLayout.Plan(bars, new List<BbColStirrup>(), 1, 5.5, false, true);
            Assert.Eq(3, tags.Count);
            Assert.Eq(2, tags.Count(t => t.Leaders.Count == 4));
            Assert.True(tags.Where(t => t.Leaders.Count == 4).All(t => t.Leaders.Select(l => l.EndU).Distinct().Count() == 1));
            BbColTag mid = tags.First(t => t.Leaders.Count == 1);
            Assert.Near(50, mid.Leaders[0].EndR, 1e-9);
            // Нэг бүсэд ижил позиц хоёр эгнээнд → олон ширхэгтэй эгнээ нь л шошготой.
            var two = new List<BbColBar>();
            foreach (double r in new[] { 50.0, 216, 383, 550 }) two.Add(new BbColBar { Id = id++, R = r, U = 550, Key = "pos|1" });
            foreach (double r in new[] { 50.0, 550 }) two.Add(new BbColBar { Id = id++, R = r, U = 480, Key = "pos|1" });
            foreach (double r in new[] { 50.0, 550 }) two.Add(new BbColBar { Id = id++, R = r, U = 50, Key = "pos|3" });
            List<BbColTag> tz = BbColTagLayout.Plan(two, new List<BbColStirrup>(), 1, 5.5, false, true);
            Assert.Eq(2, tz.Count);
            Assert.Eq(4, tz.First(t => t.Leaders[0].EndU > 300).Leaders.Count);
            // Ижил позицын 3 хомут → нэг шошго НЭГ хөлтэй; позицгүй хомут тусдаа.
            var st = new List<BbColStirrup>
            {
                new BbColStirrup { Id = 91, R = 40, U = 500, Key = "pos|8" }, new BbColStirrup { Id = 92, R = 40, U = 300, Key = "pos|8" },
                new BbColStirrup { Id = 93, R = 40, U = 100, Key = "pos|8" }, new BbColStirrup { Id = 94, R = 40, U = 200 },
            };
            List<BbColTag> sm = BbColTagLayout.Plan(new List<BbColBar>(), st, 1, 5.5, false, true);
            Assert.Eq(2, sm.Count);
            Assert.Eq(1, sm.Max(t => t.Leaders.Count));
            Assert.Eq(4, BbColTagLayout.Plan(new List<BbColBar>(), st, 1, 5.5).Count);
            // mergeRows = false → хуучин: эгнээ бүрт.
            Assert.Eq(3, BbColTagLayout.Plan(bars, new List<BbColStirrup>(), 1, 5.5).Count);
        }

        [Test]
        public static void BandsStackAboveBelowAndSidesOnOwnSide()
        {
            // 600×600 (цаас = 1).  Дээд эгнээ (зүүнээс): p1 p1 p2 | p2 p3 p1 — зүүн хагас: p1 (2 зэрэгцээ), p2; баруун хагас (захаас): p1, p3, p2.
            var bars = new List<BbColBar>();
            long id = 1;
            string[] topKeys = { "p1", "p1", "p2", "p2", "p3", "p1" };
            double[] rs = { 50, 150, 250, 350, 450, 550 };
            for (int i = 0; i < 6; i++) bars.Add(new BbColBar { Id = id++, R = rs[i], U = 550, Key = topKeys[i] });
            // Хажуу: зүүн тал дээрээс p5 p5 p6 p5 (доод бүсэд p5 ганцаараа); баруун тал p5 p7 p7 p8.
            double[] us = { 450, 350, 250, 150 };
            string[] lk = { "p5", "p5", "p6", "p5" }, rk = { "p5", "p7", "p7", "p8" };
            for (int i = 0; i < 4; i++)
            {
                bars.Add(new BbColBar { Id = id++, R = 50, U = us[i], Key = lk[i] });
                bars.Add(new BbColBar { Id = id++, R = 550, U = us[i], Key = rk[i] });
            }
            foreach (double r in rs) bars.Add(new BbColBar { Id = id++, R = r, U = 50, Key = "p9" });
            var stL = new List<BbColStirrup> { new BbColStirrup { Id = 99, R = 40, U = 300, Key = "s" } };
            var stR = new List<BbColStirrup> { new BbColStirrup { Id = 99, R = 560, U = 300, Key = "s" } };
            List<BbColTag> tags = BbColTagLayout.PlanBands(bars, stL, stR, 1, 0, 600, 0, 600, false, true, null, false, true);

            var above = tags.Where(t => t.HeadU > 600).ToList();
            var aL = above.Where(t => !t.Right).OrderBy(t => t.HeadU).ToList();
            var aR = above.Where(t => t.Right).OrderBy(t => t.HeadU).ToList();
            Assert.Eq(2, aL.Count);                     // p1 (2 хөл), p2
            Assert.Eq(2, aL[0].Leaders.Count);
            Assert.Near(606.5, aL[0].HeadU, 1e-9);
            Assert.Eq(3, aR.Count);                     // p1, p3, p2 — баруун захаас
            Assert.True(aR.All(t => t.Leaders.Count == 1));
            Assert.Near(550, aR[0].Leaders[0].EndR, 1e-9);
            // Ташуу хөл параллель, хавчихгүй: хугарал = ширхэг ∓ 0.7 × өндөр; овооны бичвэр хамгийн захын хугарлаас гадна.
            foreach (BbColTag t in aL) foreach (BbColTagLeader l in t.Leaders) Assert.Near(l.EndR - 0.7 * (t.HeadU - 550), l.ElbowR, 1e-9);
            Assert.True(aL.All(t => t.AlignR <= aL.Min(q => q.Leaders.Min(l => l.ElbowR)) - 1 + 1e-9 && t.AlignR == aL[0].AlignR));
            // Нэг овооны хөл огтлолцохгүй: дээд түвшний шошгоны ширхгүүд доод түвшнийхээс дотор талд.
            Assert.True(aL[1].Leaders.Min(l => l.EndR) > aL[0].Leaders.Max(l => l.EndR));
            // Доор: p9 зүүн хагаст 3, баруун хагаст 3 ширхэг — овоо бүрд нэг шошго.
            var below = tags.Where(t => t.HeadU < 0).ToList();
            Assert.Eq(2, below.Count);
            Assert.True(below.All(t => t.Leaders.Count == 3));

            // Хажуу (үндсэн тал = зүүн): дээд бүсэд p5 (2 зэрэгцээ эгнээ → нэг шошго, 2 хөл); доод бүсэд (доороос) p5, p6.
            var side = tags.Where(t => t.HeadU >= 0 && t.HeadU <= 600 && !t.Stirrup).ToList();
            var sl = side.Where(t => !t.Right).ToList();
            Assert.Eq(3, sl.Count);
            Assert.Eq(1, sl.Count(t => t.Leaders.Count == 2));
            Assert.Near(400, sl.First(t => t.Leaders.Count == 2).HeadU, 12);
            // Баруун тал: p5 зүүнд шошголсон ч энд МӨН шошготой; p7 (2 эгнээ бүс дамнасан → бүс бүрд нэг), p8.
            var sr = side.Where(t => t.Right).ToList();
            Assert.Eq(4, sr.Count);
            Assert.True(sr.All(t => t.Leaders.Count == 1 && double.IsNaN(t.AlignR)));
            // Хомут: ажлын арматурын шошго цөөнгүй (3 = 3) тул үндсэн (зүүн) талд.
            Assert.True(tags.Single(t => t.Stirrup).Right == false);
        }

        [Test]
        public static void EachPositionTaggedOnceInSection()
        {
            // Тэгш хэмтэй 600×600: дээд ба доод эгнээ p1 p2 p2 p1; хажуу хоёр талд p3 (2 эгнээ), p4 (1 эгнээ, зөвхөн зүүнд).
            var bars = new List<BbColBar>();
            long id = 1;
            double[] rs = { 50, 216, 383, 550 };
            string[] ks = { "p1", "p2", "p2", "p1" };
            foreach (double u in new[] { 550.0, 50 })
                for (int i = 0; i < 4; i++) bars.Add(new BbColBar { Id = id++, R = rs[i], U = u, Key = ks[i] });
            foreach (double u in new[] { 450.0, 380 })
            {
                bars.Add(new BbColBar { Id = id++, R = 50, U = u, Key = "p3" });
                bars.Add(new BbColBar { Id = id++, R = 550, U = u, Key = "p3" });
            }
            bars.Add(new BbColBar { Id = id++, R = 50, U = 200, Key = "p4" });
            List<BbColTag> tags = BbColTagLayout.PlanBands(bars, new List<BbColStirrup>(), new List<BbColStirrup>(), 1, 0, 600, 0, 600, false, true, null, true, true);
            // Позиц бүр яг нэг шошготой.
            var keyOf = bars.ToDictionary(b => b.Id, b => b.Key);
            var perKey = tags.GroupBy(t => keyOf[t.Leaders[0].Id]).ToDictionary(g => g.Key, g => g.Count());
            Assert.Eq(4, perKey.Count);
            Assert.True(perKey.Values.All(n => n == 1));
            // Шошго зөвхөн НЭГ позицын ширхгийг заана; p3 хамгийн олон зэрэгцээтэй (2 эгнээ) газартаа 2 хөлтэй.
            Assert.True(tags.All(t => t.Leaders.Select(l => keyOf[l.Id]).Distinct().Count() == 1));
            Assert.Eq(2, tags.Single(t => keyOf[t.Leaders[0].Id] == "p3").Leaders.Count);
            // Тэнцвэр: p1 ба p2 (тэнцүү 1 ширхэгтэй бүлгүүд) өөр өөр овоонд.
            BbColTag t1 = tags.Single(t => keyOf[t.Leaders[0].Id] == "p1"), t2 = tags.Single(t => keyOf[t.Leaders[0].Id] == "p2");
            Assert.True(t1.Right != t2.Right || (t1.HeadU > 600) != (t2.HeadU > 600));
        }

        [Test]
        public static void RowFanTagsAllSameBarsAndStacksDoNotShareALine()
        {
            // Дээд эгнээ: p1 p2 p3 p2 p1 (тэгш хэмтэй), доод эгнээ p4 ×5; хажуу зүүн: p5 p6 p5 (дээд бүс) — p5 нэг шошгонд 2 хөлтэй.
            var bars = new List<BbColBar>();
            long id = 1;
            double[] rs = { 50, 175, 300, 425, 550 };
            string[] ks = { "p1", "p2", "p3", "p2", "p1" };
            for (int i = 0; i < 5; i++) bars.Add(new BbColBar { Id = id++, R = rs[i], U = 550, Key = ks[i] });
            foreach (double u in new[] { 480.0, 420, 360 }) bars.Add(new BbColBar { Id = id++, R = 50, U = u, Key = u == 420 ? "p6" : "p5" });
            foreach (double r in rs) bars.Add(new BbColBar { Id = id++, R = r, U = 50, Key = "p4" });
            List<BbColTag> tags = BbColTagLayout.PlanBands(bars, new List<BbColStirrup>(), new List<BbColStirrup>(), 1, 0, 600, 0, 600, false, true);
            var keyOf = bars.ToDictionary(b => b.Id, b => b.Key);
            var above = tags.Where(t => t.HeadU > 600).ToList();
            // Позиц бүр эгнээндээ нэг шошго, бүх ижил ширхэг рүү хөлтэй.
            Assert.Eq(3, above.Count);
            Assert.Eq(2, above.Single(t => keyOf[t.Leaders[0].Id] == "p1").Leaders.Count);
            Assert.Eq(2, above.Single(t => keyOf[t.Leaders[0].Id] == "p2").Leaders.Count);
            // Хоёр овоо хоёулаа ашиглагдсан, аль ч хоёр шошго нэг өндөрт биш (хэвтээ хөл давхцахгүй).
            Assert.True(above.Any(t => t.Right) && above.Any(t => !t.Right));
            Assert.Eq(3, above.Select(t => System.Math.Round(t.HeadU, 6)).Distinct().Count());
            Assert.Eq(5, tags.Single(t => t.HeadU < 0).Leaders.Count);
            // Хажуу (зөвхөн зүүн талд ширхэгтэй): p5 дээд бүсдээ нэг шошго 2 хөлтэй, p6 тусдаа — хоёулаа зүүн талд.
            var side = tags.Where(t => t.HeadU >= 0 && t.HeadU <= 600).ToList();
            Assert.Eq(2, side.Count);
            Assert.Eq(2, side.Single(t => keyOf[t.Leaders[0].Id] == "p5").Leaders.Count);
            Assert.True(side.All(t => !t.Right));
            // Хоёр талд ижил дугаар (Б-1 «3-3»: ㉗, ⑨): бүсдээ НЭГ шошго, хоёр талын ширхэг рүү хөлтэй, үндсэн (энд зүүн) талд.
            var both = new List<BbColBar>(bars);
            long nid = 1000;
            foreach (double u in new[] { 480.0, 420, 360 }) both.Add(new BbColBar { Id = nid++, R = 550, U = u, Key = u == 420 ? "p6" : "p5" });
            foreach (BbColBar x in both) if (!keyOf.ContainsKey(x.Id)) keyOf[x.Id] = x.Key;
            List<BbColTag> t2 = BbColTagLayout.PlanBands(both, new List<BbColStirrup>(), new List<BbColStirrup>(), 1, 0, 600, 0, 600, false, true);
            var s2 = t2.Where(t => t.HeadU >= 0 && t.HeadU <= 600).ToList();
            Assert.Eq(2, s2.Count);
            BbColTag p5 = s2.Single(t => keyOf[t.Leaders[0].Id] == "p5");
            Assert.Eq(4, p5.Leaders.Count);
            Assert.True(p5.Leaders.Any(l => l.EndR < 300) && p5.Leaders.Any(l => l.EndR > 300));
            Assert.Eq(2, s2.Single(t => keyOf[t.Leaders[0].Id] == "p6").Leaders.Count);
            // Доод бүсэд мөн ижил дугаар байвал тэр бүсдээ ТУСДАА шошготой (дээд / доод бүс).
            var low = new List<BbColBar>(both);
            foreach (double r in new[] { 50.0, 550 }) low.Add(new BbColBar { Id = nid++, R = r, U = 160, Key = "p5" });
            foreach (BbColBar x in low) if (!keyOf.ContainsKey(x.Id)) keyOf[x.Id] = x.Key;
            List<BbColTag> t3 = BbColTagLayout.PlanBands(low, new List<BbColStirrup>(), new List<BbColStirrup>(), 1, 0, 600, 0, 600, false, true);
            Assert.Eq(2, t3.Count(t => t.HeadU >= 0 && t.HeadU <= 600 && keyOf[t.Leaders[0].Id] == "p5"));
        }

        [Test]
        public static void RunsKeepFirstContiguousGroupPerKey()
        {
            var list = new[] { "1", "1", "2", "1", "3", "3" }.Select((k, i) => new BbColBar { Id = i, R = i, U = 0, Key = k }).ToList();
            List<List<BbColBar>> runs = BbColTagLayout.Runs(list);
            Assert.Eq(3, runs.Count);
            Assert.Eq(2, runs[0].Count);
            Assert.Eq(1, runs[1].Count);
            Assert.Eq(2, runs[2].Count);
        }

        [Test]
        public static void TagsAvoidHorizontalGridLine()
        {
            // 5 хомут 10 мм алхамтай; тэнхлэг u = 30 → аль ч шошго ±3-т орохгүй, алхам ≥ 5.5 хэвээр.
            var st = new List<BbColStirrup>();
            for (int i = 0; i < 5; i++) st.Add(new BbColStirrup { Id = i + 1, R = 0, U = 50 - i * 10 });
            List<BbColTag> tags = BbColTagLayout.Plan(new List<BbColBar>(), st, 1, 5.5, false, false, new List<double> { 30 });
            Assert.True(tags.All(t => System.Math.Abs(t.HeadU - 30) >= 3 - 1e-9));
            var hu = tags.Select(t => t.HeadU).OrderBy(x => x).ToList();
            for (int i = 1; i < hu.Count; i++) Assert.True(hu[i] - hu[i - 1] >= 5.5 - 1e-9);
            Assert.Near(50, hu[hu.Count - 1], 1e-9);
        }

        [Test]
        public static void MraOnlyOnOuterStirrup()
        {
            // Хоёр бүс (0–3, 3–8) тус бүр гадна хомуттай (1, 2); дотор хомут 3 хоёр бүсийг дамнана; C-хомут 4 дээд бүсэд; 5 = гадна хомутгүй хэсэгт (9–10).
            var sets = new List<BbStirrupSpan>
            {
                new BbStirrupSpan { Id = 1, U0 = 0, U1 = 3, Size = 100 },
                new BbStirrupSpan { Id = 2, U0 = 3, U1 = 8, Size = 100 },
                new BbStirrupSpan { Id = 3, U0 = 0, U1 = 8, Size = 40 },
                new BbStirrupSpan { Id = 4, U0 = 3, U1 = 8, Size = 5 },
                new BbStirrupSpan { Id = 5, U0 = 9, U1 = 10, Size = 40 },
            };
            HashSet<long> drop = BbStirrupOuter.Drop(sets);
            Assert.True(drop.SetEquals(new long[] { 3, 4 }));
        }

        [Test]
        public static void StirrupTagsGoToOtherSideOnlyWhenTight()
        {
            // 100 өндөр огтлол, 8 эгнээ өөр позицтой + 4 хомут: 12 шошго × 5.5 = 66 → uMin = 60-д багтахгүй → хомут баруун талд.
            var bars = new List<BbColBar>();
            for (int i = 0; i < 8; i++) bars.Add(new BbColBar { Id = i + 1, R = 5, U = 100 - i * 6, Key = "pos|" + i });
            var stL = new List<BbColStirrup>();
            var stR = new List<BbColStirrup>();
            for (int i = 0; i < 4; i++) { stL.Add(new BbColStirrup { Id = 90 + i, R = 3, U = 80 - i * 10 }); stR.Add(new BbColStirrup { Id = 90 + i, R = 97, U = 80 - i * 10 }); }
            List<BbColTag> tight = BbColTagLayout.PlanSides(bars, stL, stR, 1, false, true, 60);
            Assert.Eq(12, tight.Count);
            Assert.True(tight.Where(t => !t.Stirrup).All(t => !t.Right));
            Assert.True(tight.Where(t => t.Stirrup).All(t => t.Right && t.Leaders[0].EndR == 97 && t.Leaders[0].ElbowR > 97));
            // Багтаж байвал (uMin бага) бүгд зүүн талд; overflow унтраалттай бол мөн.
            Assert.True(BbColTagLayout.PlanSides(bars, stL, stR, 1, false, true, 0).All(t => !t.Right));
            Assert.True(BbColTagLayout.PlanSides(bars, stL, stR, 1, false, false, 60).All(t => !t.Right));
            // Баруун тал сонгосон: ажлын арматур баруунд, хугарал ширхгийн баруун талд; хомут зүүнд.
            List<BbColTag> r = BbColTagLayout.PlanSides(bars, stR, stL, 1, true, true, 60);
            Assert.True(r.Where(t => !t.Stirrup).All(t => t.Right && t.Leaders[0].ElbowR > t.Leaders[0].EndR));
            Assert.True(r.Where(t => t.Stirrup).All(t => !t.Right && t.Leaders[0].EndR == 3));
        }
    }
}
