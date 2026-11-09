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
    }
}
