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
            // 600×600 (цаас = 1): дээд эгнээ pos1 (зүүн 2), pos2 (баруун 2); доод эгнээ pos1 (4); хажуу: зүүн pos3, баруун pos4 (өөр) ба
            // нэг эгнээнд хоёр талд pos5 (ижил) → үндсэн (зүүн) талд л.  Нэг хомут.
            var bars = new List<BbColBar>();
            long id = 1;
            foreach (double r in new[] { 50.0, 216 }) bars.Add(new BbColBar { Id = id++, R = r, U = 550, Key = "p1" });
            foreach (double r in new[] { 383.0, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 550, Key = "p2" });
            bars.Add(new BbColBar { Id = id++, R = 50, U = 400, Key = "p3" });
            bars.Add(new BbColBar { Id = id++, R = 550, U = 400, Key = "p4" });
            bars.Add(new BbColBar { Id = id++, R = 50, U = 200, Key = "p5" });
            bars.Add(new BbColBar { Id = id++, R = 550, U = 200, Key = "p5" });
            foreach (double r in new[] { 50.0, 216, 383, 550 }) bars.Add(new BbColBar { Id = id++, R = r, U = 50, Key = "p1" });
            var stL = new List<BbColStirrup> { new BbColStirrup { Id = 99, R = 40, U = 300, Key = "s" } };
            var stR = new List<BbColStirrup> { new BbColStirrup { Id = 99, R = 560, U = 300, Key = "s" } };
            List<BbColTag> tags = BbColTagLayout.PlanBands(bars, stL, stR, 1, 0, 600, 0, 600, false, true);
            // Дээр: p1 зүүн овоо (тэгшлэх ирмэг 0), p2 баруун овоо (600); доор: p1 зүүн овоо (дундаж 300 → зүүн).
            var above = tags.Where(t => t.HeadU > 600).ToList();
            Assert.Eq(2, above.Count);
            Assert.True(above.Any(t => !t.Right && t.AlignR == 0 && t.Leaders.Count == 2) && above.Any(t => t.Right && t.AlignR == 600 && t.Leaders.Count == 2));
            Assert.Near(606.5, above[0].HeadU, 1e-9);
            var below = tags.Where(t => t.HeadU < 0).ToList();
            Assert.Eq(1, below.Count);
            Assert.Eq(4, below[0].Leaders.Count);
            // Зүүн овооны хөлийн хугарал ширхгийн зүүн талд, огтлолын дотор.
            Assert.True(above.First(t => !t.Right).Leaders.All(l => l.ElbowR < l.EndR && l.ElbowR >= 1));
            // Хажуу: p3 зүүнд, p4 баруунд, p5 зөвхөн зүүнд (нэг хөл); хомут зүүнд.
            var side = tags.Where(t => t.HeadU >= 0 && t.HeadU <= 600).ToList();
            Assert.Eq(4, side.Count);
            Assert.Eq(1, side.Count(t => t.Right));
            Assert.True(side.Where(t => !t.Stirrup).All(t => t.Leaders.Count == 1 && double.IsNaN(t.AlignR)));
            Assert.True(side.Single(t => t.Stirrup).Right == false);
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
