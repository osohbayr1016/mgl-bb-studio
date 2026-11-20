using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>Баганын «дээш гарах урт»-ын хэрэглэгчийн засвар (2026-11-20): бичвэр задлах, давхраар хадгалах, JSON-д явах.</summary>
    public static class ColumnSpliceOverrideTests
    {
        [Test]
        public static void ParsesTwoGroupsOrDoublesTheFirst()
        {
            Assert.True(BbColumnRow.ParseSplice("1250 / 2500", out double a, out double b), "two");
            Assert.Eq(1250.0, a); Assert.Eq(2500.0, b);
            Assert.True(BbColumnRow.ParseSplice("1100", out a, out b), "one");
            Assert.Eq(1100.0, a); Assert.Eq(2200.0, b);
            // 2-р бүлэг 1-рээс их биш бол 2× гэж авна.
            Assert.True(BbColumnRow.ParseSplice("1500/1000", out a, out b), "bad second");
            Assert.Eq(3000.0, b);
            Assert.True(!BbColumnRow.ParseSplice("", out a, out b), "empty");
            Assert.True(!BbColumnRow.ParseSplice("abc", out a, out b), "text");
        }

        [Test]
        public static void OverrideIsPerLevelAndSurvivesJson()
        {
            var r = new BbColumnRow { Mark = "Б-1" };
            r.SpliceByLevel["Давхар 2"] = "1000 / 2300";
            Assert.True(r.TrySplice("Давхар 2", out double a, out double b), "set");
            Assert.Eq(1000.0, a); Assert.Eq(2300.0, b);
            Assert.True(!r.TrySplice("Давхар 3", out a, out b), "other level");
            BbColumnRow back = BbColumnRow.FromJson(BbJson.Parse(BbJson.Write(r.ToJson())));
            Assert.True(back.TrySplice("Давхар 2", out a, out b), "json");
            Assert.Eq(2300.0, b);
        }
    }
}
