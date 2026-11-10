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
