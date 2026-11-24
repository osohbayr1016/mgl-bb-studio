using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>Хувьсах олонлогийг тогтмол урттай хэсгүүдэд хуваах — <see cref="BbRebarStagger"/>.</summary>
    public static class RebarStaggerTests
    {
        // 10 саваа, төгсгөл нь саваа бүрд 40 мм-ээр уртсана (ташуу ирмэг), эхлэл тогтмол.
        static double[] S10 => Enumerable.Repeat(0.0, 10).ToArray();
        static double[] E10 => Enumerable.Range(0, 10).Select(i => 5000.0 + 40 * i).ToArray();

        [Test]
        public static void MaxDifferenceGroupsWithinTolerance()
        {
            var segs = BbRebarStagger.Segments(S10, E10, new BbStaggerOptions { MaxDiff = 120, AtEnd = true });
            // зөрүү ≤ 120: 0..120 (4 саваа) → 160..280 → 320..360: 4 + 4 + 2.
            Assert.Eq(3, segs.Count);
            Assert.Eq(4, segs[0].Count);
            Assert.Eq(4, segs[1].Count);
            Assert.Eq(2, segs[2].Count);
            // Хэсгийн урт = хамгийн богино саваа.
            Assert.Near(5000, segs[0].E, 1e-9);
            Assert.Near(5160, segs[1].E, 1e-9);
            Assert.Near(5320, segs[2].E, 1e-9);
            Assert.True(segs.All(g => g.S == 0));
        }

        [Test]
        public static void FromLastPutsRemainderAtStart()
        {
            var segs = BbRebarStagger.Segments(S10, E10, new BbStaggerOptions { MaxDiff = 120, AtEnd = true, FromLast = true });
            Assert.Eq(3, segs.Count);
            Assert.Eq(2, segs[0].Count);
            Assert.Eq(0, segs[0].First);
            Assert.Eq(4, segs[2].Count);
            Assert.Eq(6, segs[2].First);
        }

        [Test]
        public static void NumberSplitsEvenly()
        {
            var segs = BbRebarStagger.Segments(S10, E10, new BbStaggerOptions { ByNumber = true, Number = 3 });
            Assert.Eq(3, segs.Count);
            Assert.Eq(4, segs[0].Count);
            Assert.Eq(3, segs[1].Count);
            Assert.Eq(3, segs[2].Count);
            Assert.Eq(10, segs.Sum(g => g.Count));
        }

        [Test]
        public static void ExcludedBarBreaksSegment()
        {
            double[] s = S10.ToArray(), e = E10.ToArray();
            s[2] = double.NaN;
            var segs = BbRebarStagger.Segments(s, e, new BbStaggerOptions { MaxDiff = 1000 });
            Assert.Eq(2, segs.Count);
            Assert.Eq(2, segs[0].Count);
            Assert.Eq(3, segs[1].First);
            Assert.Eq(7, segs[1].Count);
        }

        [Test]
        public static void BothEndsVaryingEqualizedToInner()
        {
            double[] s = Enumerable.Range(0, 4).Select(i => 30.0 * i).ToArray(), e = Enumerable.Range(0, 4).Select(i => 6000.0 - 20 * i).ToArray();
            var segs = BbRebarStagger.Segments(s, e, new BbStaggerOptions { MaxDiff = 100 });
            Assert.Eq(1, segs.Count);
            Assert.Near(90, segs[0].S, 1e-9);
            Assert.Near(5940, segs[0].E, 1e-9);
            double[] loss = BbRebarStagger.Loss(s, e, segs);
            Assert.Near(90 + 60, loss[1], 1e-9);
        }

        [Test]
        public static void AtStartAndAtEndTakeSegmentBar()
        {
            var a = BbRebarStagger.Segments(S10, E10, new BbStaggerOptions { MaxDiff = 120, Shortest = false });
            Assert.Near(5000, a[0].E, 1e-9);
            var b = BbRebarStagger.Segments(S10, E10, new BbStaggerOptions { MaxDiff = 120, Shortest = false, AtEnd = true });
            Assert.Near(5120, b[0].E, 1e-9);
            Assert.Near(120, BbRebarStagger.Loss(S10, E10, b)[2], 1e-9);
            // FromLast + AtStart: хэсэглэл сүүлээс — хэсгийн «эхний» саваа нь индексээр хамгийн их.
            var c = BbRebarStagger.Segments(S10, E10, new BbStaggerOptions { MaxDiff = 120, Shortest = false, FromLast = true });
            Assert.Near(5360, c[c.Count - 1].E, 1e-9);
        }
    }
}
