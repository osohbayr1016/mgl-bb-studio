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
            // Дээд ба доод эгнээ ижил позиц (pos|1), дунд эгнээ өөр → 2 шошго; pos|1-ийн шошго 8 хөлтэй, толгой дундаж өндөрт ойр.
            var bars = new List<BbColBar>();
            long id = 1;
            foreach (double r in new[] { 50.0, 216, 383, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 550, Key = "pos|1" });
            foreach (double r in new[] { 50.0, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 320, Key = "pos|2" });
            foreach (double r in new[] { 50.0, 216, 383, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 50, Key = "pos|1" });
            List<BbColTag> tags = BbColTagLayout.Plan(bars, new List<BbColStirrup>(), 1, 5.5, false, true);
            Assert.Eq(2, tags.Count);
            BbColTag one = tags.First(t => t.Leaders.Count == 8);
            Assert.Near(300, one.HeadU, 12);
            Assert.True(System.Math.Abs(tags[0].HeadU - tags[1].HeadU) >= 5.5 - 1e-9);
            // Ижил позицын 3 хомут → нэг шошго 3 хөлтэй; позицгүй хомут тусдаа.
            var st = new List<BbColStirrup>
            {
                new BbColStirrup { Id = 91, R = 40, U = 500, Key = "pos|8" }, new BbColStirrup { Id = 92, R = 40, U = 300, Key = "pos|8" },
                new BbColStirrup { Id = 93, R = 40, U = 100, Key = "pos|8" }, new BbColStirrup { Id = 94, R = 40, U = 200 },
            };
            List<BbColTag> sm = BbColTagLayout.Plan(new List<BbColBar>(), st, 1, 5.5, false, true);
            Assert.Eq(2, sm.Count);
            Assert.Eq(3, sm.Max(t => t.Leaders.Count));
            Assert.Eq(4, BbColTagLayout.Plan(new List<BbColBar>(), st, 1, 5.5).Count);
            // mergeRows = false → хуучин: эгнээ бүрт.
            Assert.Eq(3, BbColTagLayout.Plan(bars, new List<BbColStirrup>(), 1, 5.5).Count);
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
