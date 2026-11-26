using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>«Багана дугаарлах» (хэрэглэгч 2026-11-26): ижил огтлол + арматуртай мөр = нэг марк, дугаар тэнхлэгийн өсөх эрэмбээр.</summary>
    public static class ColumnMarksTests
    {
        static BbColumnMarks.Stack S(string gh, string gv, params string[] storeys)
        {
            var s = new BbColumnMarks.Stack { Key = gh + gv };
            BbColumnMarks.SetGrids(s, gh, gv);
            double z = 0;
            foreach (string q in storeys)
            {
                string[] p = q.Split(' ');
                string[] bh = p[1].Split('x');
                s.Storeys.Add(new BbColumnMarks.Storey { Level = p[0], Z0 = z, B = double.Parse(bh[0]), H = double.Parse(bh[1]), Bars = p.Length > 2 ? p[2] : "" });
                z += 3000;
            }
            return s;
        }

        [Test]
        public static void SameDesignSharesMarkOrderedByGrids()
        {
            var stacks = new[]
            {
                S("CY2", "CX1", "1 600x600 24Ø25", "2 600x600 16Ø25"),
                S("CY1", "CX2", "1 600x600 6×8Ø25", "2 600x600 16Ø25"),   // 6×8 = 24
                S("CY1", "CX1", "1 600x600 24Ø25", "2 600x600 20Ø25"),
                S("CY1", "CX10", "1 600x600 24Ø25", "2 600x600 16Ø25"),
            };
            var g = BbColumnMarks.Number(stacks, "Б-", true);
            Assert.Eq(2, g.Count);
            Assert.Eq("Б-1", g[0].Mark);
            Assert.Eq("CY1CX1", g[0].Stacks[0].Key);
            Assert.Eq("Б-2", g[1].Mark);
            Assert.Eq("CY1CX2,CY1CX10,CY2CX1", string.Join(",", g[1].Stacks.Select(s => s.Key)));
        }

        [Test]
        public static void SectionOnlyIgnoresBars()
        {
            var stacks = new[] { S("A", "1", "1 500x500 12Ø20"), S("A", "2", "1 500x500 16Ø25"), S("A", "3", "1 500x600 12Ø20") };
            Assert.Eq(2, BbColumnMarks.Number(stacks, "Б-", false).Count);
            Assert.Eq(3, BbColumnMarks.Number(stacks, "Б-", true).Count);
            Assert.Eq("24Ø25+4Ø20", BbColumnMarks.NormBars("4 Ø20 + 6x8Ø25"));
        }
    }
}
