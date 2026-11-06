using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class RebarDiffTests
    {
        private static BbBarPrint S(long id, string key, params double[] pts) { return new BbBarPrint { Id = id, Key = key, Points = pts }; }

        [Test]
        public static void SameWithinToleranceOnly()
        {
            Assert.True(BbRebarDiff.Same(S(1, "k", 0, 0, 0, 1000, 0, 0), S(2, "k", 0.4, 0, 0, 1000.6, 0, 0)));
            Assert.True(!BbRebarDiff.Same(S(1, "k", 0, 0, 0, 1000, 0, 0), S(2, "k", 0, 0, 0, 1002, 0, 0)));
        }

        [Test]
        public static void DifferentKeyOrShapeIsChanged()
        {
            Assert.True(!BbRebarDiff.Same(S(1, "Ø20", 0, 0, 0), S(2, "Ø25", 0, 0, 0)));
            Assert.True(!BbRebarDiff.Same(S(1, "k", 0, 0, 0), S(2, "k", 0, 0, 0, 1, 1, 1)));
            Assert.True(!BbRebarDiff.Same(S(1, "k"), S(2, "k")));   // цэг уншигдаагүй бол ижил гэж таамаглахгүй
        }

        [Test]
        public static void MatchPairsEachNewBarOnce()
        {
            // Яг ижил хоёр хуучин ба нэг шинэ: нэг хуучин л үлдэнэ, нөгөө нь солигдоно.
            var oldBars = new List<BbBarPrint> { S(1, "k", 0, 0, 0), S(2, "k", 0, 0, 0), S(3, "k", 500, 0, 0) };
            var newBars = new List<BbBarPrint> { S(10, "k", 0, 0, 0), S(11, "k", 900, 0, 0) };
            Dictionary<long, long> m = BbRebarDiff.Match(oldBars, newBars);
            Assert.Eq(1, m.Count);
            Assert.Eq(10L, m[1]);
            Assert.True(!m.ContainsKey(2) && !m.ContainsKey(3));
        }

        [Test]
        public static void MatchUnchangedSetKeepsAll()
        {
            var oldBars = new List<BbBarPrint> { S(1, "a", 0, 0, 0), S(2, "b", 0, 0, 0) };
            var newBars = new List<BbBarPrint> { S(11, "b", 0.2, 0, 0), S(10, "a", 0, 0.2, 0) };
            Dictionary<long, long> m = BbRebarDiff.Match(oldBars, newBars);
            Assert.Eq(2, m.Count);
            Assert.Eq(10L, m[1]);
            Assert.Eq(11L, m[2]);
        }
    }
}
