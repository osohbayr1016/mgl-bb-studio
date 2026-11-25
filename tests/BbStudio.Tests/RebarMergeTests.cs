using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>Жижиг олонлогуудыг нэгтгэх — <see cref="BbRebarMerge"/>.</summary>
    public static class RebarMergeTests
    {
        /// <summary>c0-оос step алхамтай n саваа; lo, hi нь саваа бүрд dLo / dHi-гаар өөрчлөгдөнө.</summary>
        static BbMergeSet S(double c0, int n, double lo, double hi, double dLo = 0, double dHi = 0, string key = "k", double step = 200)
        {
            return new BbMergeSet
            {
                Key = key,
                C = Enumerable.Range(0, n).Select(i => c0 + i * step).ToArray(),
                Lo = Enumerable.Range(0, n).Select(i => lo + i * dLo).ToArray(),
                Hi = Enumerable.Range(0, n).Select(i => hi + i * dHi).ToArray(),
            };
        }

        [Test]
        public static void SinglesJoinNeighbourConstant()
        {
            // 10 саваа (5000 урт), дараа нь 1 ба 3 ширхэгтэй олонлог, урт нь 40 мм-ээр уртсана.
            var sets = new List<BbMergeSet> { S(0, 10, 0, 5000), S(2000, 1, 0, 5040), S(2200, 3, 0, 5080, 0, 40) };
            var g = BbRebarMerge.Plan(sets, new BbMergeOptions());
            Assert.Eq(1, g.Count);
            Assert.Eq(14, g[0].Count);
            Assert.True(!g[0].Varying);
            Assert.Near(5000, g[0].Hi, 1e-9);
            Assert.Near(160, g[0].Shorten, 1e-9);
        }

        [Test]
        public static void ConstantRespectsMaxDiff()
        {
            var sets = new List<BbMergeSet> { S(0, 5, 0, 5000), S(1000, 2, 0, 5600) };
            Assert.Eq(0, BbRebarMerge.Plan(sets, new BbMergeOptions { MaxDiff = 300 }).Count);
            Assert.Eq(1, BbRebarMerge.Plan(sets, new BbMergeOptions { MaxDiff = 700 }).Count);
        }

        [Test]
        public static void VariableKeepsSkewEnd()
        {
            // Ташуу ирмэг: hi саваа бүрд 35 мм — гурван олонлог нэг хувьсах олонлог.
            var sets = new List<BbMergeSet> { S(0, 4, 0, 5000, 0, 35), S(800, 1, 0, 5140), S(1000, 3, 0, 5175, 0, 35) };
            var g = BbRebarMerge.Plan(sets, new BbMergeOptions { Variable = true });
            Assert.Eq(1, g.Count);
            Assert.True(g[0].Varying);
            Assert.Eq(8, g[0].Count);
            // Хугарсан / нум ирмэг: free-form тул хувьсахаар нэгтгэнэ; тогтмолоор (зөрүү 600 > 300) нэгтгэхгүй.
            var bent = new List<BbMergeSet> { S(0, 4, 0, 5000, 0, 35), S(800, 3, 0, 5600, 0, 35) };
            Assert.Eq(1, BbRebarMerge.Plan(bent, new BbMergeOptions { Variable = true }).Count);
            Assert.Eq(0, BbRebarMerge.Plan(bent, new BbMergeOptions()).Count);
        }

        [Test]
        public static void NoMergeAcrossGapOrKeyOrSpan()
        {
            // Алхам таарахгүй (400), өөр түлхүүр, өөр алгасал (давхцалгүй).
            Assert.Eq(0, BbRebarMerge.Plan(new List<BbMergeSet> { S(0, 5, 0, 5000), S(1200, 1, 0, 5000) }, new BbMergeOptions()).Count);
            Assert.Eq(0, BbRebarMerge.Plan(new List<BbMergeSet> { S(0, 5, 0, 5000), S(1000, 1, 0, 5000, key: "x") }, new BbMergeOptions()).Count);
            Assert.Eq(0, BbRebarMerge.Plan(new List<BbMergeSet> { S(0, 5, 0, 5000), S(1000, 1, 6000, 11000) }, new BbMergeOptions()).Count);
        }

        [Test]
        public static void BigSetsOnlyWithMergeAll()
        {
            var sets = new List<BbMergeSet> { S(0, 5, 0, 5000), S(1000, 6, 0, 5000) };
            Assert.Eq(0, BbRebarMerge.Plan(sets, new BbMergeOptions()).Count);
            Assert.Eq(1, BbRebarMerge.Plan(sets, new BbMergeOptions { MergeAll = true }).Count);
        }
    }
}
