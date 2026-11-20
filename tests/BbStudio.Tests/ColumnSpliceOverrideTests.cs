using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>
    /// Баганын «дээш гарах урт»-ын хэрэглэгчийн засвар (2026-11-20): бичвэр = «БУЛАНГИЙН / ЗАВСРЫН» савааны гарах урт; залгаасын бүлэгт буулгахдаа
    /// булангийн саваа аль бүлэгт байгааг (алтан дүрэм ColCornerSpliceHigh) харна.
    /// </summary>
    public static class ColumnSpliceOverrideTests
    {
        [Test]
        public static void FirstValueIsCornerSecondIsInner()
        {
            Assert.True(BbColumnRow.ParseSplice("2500 / 1250", true, out double c, out double i), "two");
            Assert.Eq(2500.0, c); Assert.Eq(1250.0, i);
            // Булангийнх намхан байж болно — хэрэглэгчийн сонголт.
            Assert.True(BbColumnRow.ParseSplice("1000/2300", true, out c, out i), "corner low");
            Assert.Eq(1000.0, c); Assert.Eq(2300.0, i);
            // Хоёр бүлэг нэг огтлолд залгагдахгүй: зөрүү 400-аас бага бол буруу.
            Assert.True(!BbColumnRow.ParseSplice("1250 / 1500", true, out c, out i), "gap");
            Assert.True(!BbColumnRow.ParseSplice("", true, out c, out i), "empty");
            Assert.True(!BbColumnRow.ParseSplice("abc", true, out c, out i), "text");
        }

        [Test]
        public static void SingleValueFollowsTheCornerRule()
        {
            // Нэг тоо = намхан бүлэг, өндөр нь 2×.  Булан өндөр бүлэгт (алтан дүрэм) → булангийн 2500, завсрын 1250.
            Assert.True(BbColumnRow.ParseSplice("1250", true, out double c, out double i), "high");
            Assert.Eq(2500.0, c); Assert.Eq(1250.0, i);
            Assert.True(BbColumnRow.ParseSplice("1250", false, out c, out i), "low");
            Assert.Eq(1250.0, c); Assert.Eq(2500.0, i);
        }

        [Test]
        public static void MapsToSpliceGroupsByCornerRule()
        {
            // Булангийн саваа бүлэг 1-д (ColCornerSpliceHigh): {бүлэг 0, бүлэг 1} = {завсрын, булангийн}.
            double[] g = BbColumnRow.ToGroups(2500, 1250, true);
            Assert.Eq(1250.0, g[0]); Assert.Eq(2500.0, g[1]);
            g = BbColumnRow.ToGroups(2500, 1250, false);
            Assert.Eq(2500.0, g[0]); Assert.Eq(1250.0, g[1]);
            Assert.Eq("2500 / 1250", BbColumnRow.SpliceText(1250, 2500, true));
            Assert.Eq("1250 / 2500", BbColumnRow.SpliceText(1250, 2500, false));
            // RingGroups-тай тохирно: булангийн индекс (0) нь cornerHigh үед бүлэг 1.
            bool was = BbRebarRules.Current.ColCornerSpliceHigh;
            try
            {
                BbRebarRules.Current.ColCornerSpliceHigh = true;
                Assert.Eq(1, BbColumnRebarPlan.RingGroups(4, 4, true)[0]);
            }
            finally { BbRebarRules.Current.ColCornerSpliceHigh = was; }
        }

        [Test]
        public static void OverrideIsPerLevelAndSurvivesJson()
        {
            var r = new BbColumnRow { Mark = "Б-1" };
            r.SpliceByLevel["Давхар 2"] = "2300 / 1000";
            Assert.True(r.TrySplice("Давхар 2", true, out double g0, out double g1), "set");
            Assert.Eq(1000.0, g0); Assert.Eq(2300.0, g1);
            Assert.True(!r.TrySplice("Давхар 3", true, out g0, out g1), "other level");
            BbColumnRow back = BbColumnRow.FromJson(BbJson.Parse(BbJson.Write(r.ToJson())));
            Assert.True(back.TrySplice("Давхар 2", true, out g0, out g1), "json");
            Assert.Eq(2300.0, g1);
            r.SpliceByLevel["Давхар 4"] = "900";
            Assert.True(r.TryLap("Давхар 4", out double lap), "lap");
            Assert.Eq(900.0, lap);
        }
    }
}
