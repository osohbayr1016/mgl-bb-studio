using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class ColumnRebarTests
    {
        static BbColumnInput Mid() { return new BbColumnInput { B = 500, H = 500, Height = 3300, Joint = 600, ContinuesAbove = true }; }

        [Test]
        public static void PerimeterBarsLapAbove()
        {
            BbColumnRebar r = BbColumnRebarPlan.Plan(Mid(), new BbColumnPreset { Nb = 4, Nh = 4, D = 20 });
            Assert.Eq(12, r.Bars.Count);
            Assert.Eq(4, r.Bars.Count(b => b.Corner));
            Assert.Eq(6, r.TieD);
            Assert.Near(41, r.Bars.Min(b => b.X), 1e-9);
            Assert.Near(459, r.Bars.Max(b => b.Y), 1e-9);
            Assert.Near(1110, r.Lap, 1e-9);
            Assert.Near(3300 + 1110, r.BarZ1, 1e-9);
            Assert.Near(0, r.TopHook, 1e-9);
            Assert.Eq(0, r.Warnings.Count, string.Join("; ", r.Warnings));
        }

        [Test]
        public static void TieZonesDenseAtLapAndTop()
        {
            BbColumnRebar r = BbColumnRebarPlan.Plan(Mid(), new BbColumnPreset { Nb = 4, Nh = 4, D = 20 });
            Assert.Near(300, r.S, 1e-9);
            Assert.Near(200, r.SDense, 1e-9);
            // 50-аас 7 @200 (…1250, давхцал 1110-ийг хамарна), гол 4 @280 (1530…2370), 2650-аас 4 @200 (…3250).
            Assert.Eq(3, r.Ties.Count);
            Assert.Near(50, r.Ties[0].Z0, 1e-9);
            Assert.Near(1250, r.Ties[0].Z1, 1e-9);
            Assert.Near(1530, r.Ties[1].Z0, 1e-9);
            Assert.Eq(4, r.Ties[1].Count);
            Assert.Near(2650, r.Ties[2].Z0, 1e-9);
            Assert.Near(3250, r.Ties[2].Z1, 1e-9);
            // Гадна битүү + 2 + 2 C-хомут.
            Assert.Eq(5, r.Shapes.Count);
            Assert.True(r.Shapes[0].Closed);
        }

        [Test]
        public static void TopStoreyHooksIntoJoint()
        {
            BbColumnInput c = Mid();
            c.ContinuesAbove = false;
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, new BbColumnPreset { Nb = 3, Nh = 3, D = 20 });
            Assert.Near(3259, r.BarZ1, 1e-9);
            Assert.Near(270, r.TopHook, 1e-9);   // lan (албом 41d) 820 − шулуун (600 − 41) 559 = 261 → 270
            Assert.Eq(12, r.Bars.Count);   // алтан дүрэм: 3×3 → 4×4 (тэнхлэг хоорондын зай ≤ 200)

            c.ContinuesAbove = true;
            c.AboveB = 400;
            Assert.True(BbColumnRebarPlan.Plan(c, new BbColumnPreset()).Warnings.Any(w => w.Contains("dowel")));
        }

        [Test]
        public static void ZonesShortColumnIsAllDense()
        {
            List<BbTieSet> z = BbColumnRebarPlan.Zones(50, 950, 600, 500, 100, 300);
            Assert.Eq(1, z.Count);
            Assert.True(z[0].Spacing <= 100 + 1e-9);
            List<BbTieSet> u = BbColumnRebarPlan.Zones(50, 2050, 0, 0, 100, 300);
            Assert.Eq(1, u.Count);
            Assert.True(u[0].Spacing <= 300 + 1e-9);
        }

        static BbColumnInput Company1100()
        {
            return new BbColumnInput { B = 1100, H = 1100, Height = 4000, Joint = 700, ContinuesAbove = true, AboveHeight = 4500 };
        }

        [Test]
        public static void OddSideStrictlyAlternatesWithCornersHigh()
        {
            // 5×5 (тал бүрт 5 = сондгой): булан өндөр, хөрш бүр өөр бүлэгт.
            var c = new BbColumnInput { B = 700, H = 700, Height = 3600, Joint = 750, ContinuesAbove = true, AboveHeight = 3600 };
            var p = BbColumnPresets.Company(700, 700);
            p.Nb = 5; p.Nh = 5;
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.True(r.Bars.Where(b => b.Corner).All(b => b.Group == 1));
            var ring = r.Bars.Concat(r.Bars.Take(1)).ToList();
            Assert.True(ring.Zip(ring.Skip(1), (a, b) => a.Group != b.Group).All(x => x));
        }

        [Test]
        public static void FiveBarSideMidTieEnclosesThreeBars()
        {
            var c = new BbColumnInput { B = 600, H = 600, Height = 3600, Joint = 750, ContinuesAbove = true, AboveHeight = 3600 };
            var p = BbColumnPresets.Company(600, 600);
            p.Nb = 5; p.Nh = 5;
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            // Гадна + 2 дотоод битүү (X, Y чиглэлд), C-хомутгүй; дотоод нь тэгш хэмтэй, 2 ба 4 дэх савааг багтаасан.
            Assert.Eq(3, r.Shapes.Count);
            Assert.True(r.Shapes.All(s => s.Closed));
            var xs = r.Bars.Select(b => b.X).Distinct().OrderBy(v => v).ToList();
            BbTieShape ix = r.Shapes.First(s => s.X0 > p.Cover + 1);
            Assert.True(ix.X0 < xs[1] && ix.X1 > xs[3] && ix.X0 > xs[0] && ix.X1 < xs[4]);
            Assert.Near(600, ix.X0 + ix.X1, 1e-6);
        }

        [Test]
        public static void CompanyCouplersStaggerTwoGroups()
        {
            BbColumnRebar r = BbColumnRebarPlan.Plan(Company1100(), BbColumnPresets.Company(1100, 1100));
            // ЖИШЭЭ-1 Б-5-1: 1100 → тал бүр 8, нийт 28, Ø28, нүүрээс 60.
            Assert.Eq(28, r.Bars.Count);
            Assert.Eq(28, r.D);
            Assert.Near(60, r.Bars.Min(b => b.X), 1e-9);
            Assert.Near(0, r.Lap, 1e-9);
            // Бүлэг 0: шалнаас 1000 (H 4000) → дээд давхрын 1250 (H 4500); бүлэг 1: 2000 → 2500 (алтан дүрэм ColSpliceSet 2026-11-26; өмнө ЖИШЭЭ-1-ээр 1200 / 2400).
            List<BbColumnBar> g0 = r.Bars.Where(b => b.Group == 0).ToList(), g1 = r.Bars.Where(b => b.Group == 1).ToList();
            Assert.Eq(28, g0.Count + g1.Count);
            Assert.True(g0.All(b => Math.Abs(b.Path[0][2] - 1000) < 1e-6 && Math.Abs(b.Path[1][2] - 5250) < 1e-6));
            Assert.True(g1.All(b => Math.Abs(b.Path[0][2] - 2000) < 1e-6 && Math.Abs(b.Path[1][2] - 6500) < 1e-6));
            // Хэрэглэгч 2026-11-11: булангийн (захын) ширхэг ӨНДӨР бүлэгт; тэндээс ээлжилнэ — тал бүрт (8 = тэгш) дунд нэг хос л ижил бүлэгт.
            Assert.True(r.Bars.Where(b => b.Corner).All(b => b.Group == 1));
            Assert.Eq(4, r.Bars.Count(b => b.Corner));
            var ring = r.Bars.Concat(r.Bars.Take(1)).ToList();
            Assert.Eq(4, ring.Zip(ring.Skip(1), (a, b) => a.Group == b.Group).Count(x => x));
            // Хомут Ø10 @100 бүх өндөрт: 70 … 3770 (оройгоос 230).
            Assert.Eq(10, r.TieD);
            Assert.Eq(1, r.Ties.Count);
            Assert.Near(70, r.Ties[0].Z0, 1e-9);
            Assert.Near(3770, r.Ties[0].Z1, 1e-9);
            Assert.Near(100, r.Ties[0].Spacing, 1e-9);
            // 8 ширхэгт: гадна + 2 + 2 хосын тэгш өнцөгт (ЖИШЭЭ-1: 5 олонлог), C-гүй.
            Assert.Eq(5, r.Shapes.Count);
            Assert.True(r.Shapes.All(s => s.Closed));
        }

        [Test]
        public static void CompanyInnerTiesByBarCount()
        {
            BbColumnPreset p = BbColumnPresets.Company(1100, 1100);
            p.Nb = p.Nh = 7;
            BbColumnRebar r7 = BbColumnRebarPlan.Plan(Company1100(), p);
            Assert.Eq(5, r7.Shapes.Count(s => s.Closed));
            Assert.Eq(2, r7.Shapes.Count(s => !s.Closed));   // голын саваа C
            p.Nb = p.Nh = 12;
            Assert.Eq(7, BbColumnRebarPlan.Plan(Company1100(), p).Shapes.Count);
            // Хосын тэгш өнцөгт хөрш хоёр савааг тэврэнэ (гадна ирмэг = саваа ± (d/2 + хомут)).
            p.Nb = p.Nh = 8;
            BbColumnRebar r8 = BbColumnRebarPlan.Plan(Company1100(), p);
            BbTieShape inner = r8.Shapes[1];
            double pitch = 980.0 / 7;
            Assert.Near(60 + pitch - 14 - 10, inner.X0, 1e-6);
            Assert.Near(60 + 2 * pitch + 14 + 10, inner.X1, 1e-6);
        }

        [Test]
        public static void CompanyCrankStopAndEmbed()
        {
            BbColumnPreset p = BbColumnPresets.Company(1100, 1100);
            // Дээд давхар 1000, төвөөрөө (тал бүр 50) → тахир: 3200-аас (оройгоос 800) налуу, оройд 50 дотогш.
            BbColumnInput c = Company1100();
            c.AboveB = c.AboveH = 1000;
            c.AboveX0 = c.AboveY0 = 50;
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            BbColumnBar corner = r.Bars[0];
            Assert.Eq(3, corner.Path.Count);
            Assert.Near(3200, corner.Path[1][2], 1e-9);
            Assert.Near(110, corner.Path[2][0], 1e-9);
            Assert.Near(4000, corner.Path[2][2], 1e-9);

            // Дээд давхар 800 → L: оройгоос 50 доош, 290 дотогш; анхааруулга.
            c.AboveB = c.AboveH = 800;
            c.AboveX0 = c.AboveY0 = 150;
            r = BbColumnRebarPlan.Plan(c, p);
            Assert.Near(3950, r.Bars[0].Path[1][2], 1e-9);
            Assert.Near(60 + 290, r.Bars[0].Path[2][0], 1e-9);
            Assert.True(r.Warnings.Any(w => w.Contains("dowel")));

            // Доод багана огцом өөр → шинэ саваа доош 66d (Ø28 → 1848).
            c = Company1100();
            c.Below = BbBelow.Different;
            Assert.Near(-1848, BbColumnRebarPlan.Plan(c, p).Bars[0].Path[0][2], 1e-9);
            Assert.Near(1500, BbColumnPresets.StaggerZ(5100), 1e-9);
            // Алтан дүрэм ColSpliceSet (2026-11-26): 2000/1000, 2500/1250, 3000/1500 л.
            Assert.Near(1000, BbColumnPresets.StaggerZ(3600), 1e-9);
            Assert.Near(1250, BbColumnPresets.StaggerZ(4500), 1e-9);
            Assert.Near(1500, BbColumnPresets.StaggerZ(8800), 1e-9);
            Assert.Near(1000, BbColumnPresets.StaggerZ(3600, new Dictionary<int, double> { { 3600, 1200 } }), 1e-9);
            BbColumnStock.Chain(new[] { 4500.0, 4500, 3600 }, new[] { 1250.0, 1250, 1000 }, out double[][] ss, out double[][] ee, out int chg);
            Assert.Near(1250, ee[0][0], 1e-9); Assert.Near(2500, ee[0][1], 1e-9); Assert.Near(1000, ee[1][0], 1e-9); Assert.True(chg == 0);
            BbRebarRules.Current.ColSpliceSet = false;
            try
            {
                Assert.Near(1200, BbColumnPresets.StaggerZ(3600), 1e-9);
                Assert.Near(3200, BbColumnPresets.StaggerZ(8800), 1e-9);
            }
            finally { BbRebarRules.Current.ColSpliceSet = true; }
        }

        [Test]
        public static void TransitionMatchesBarByBar()
        {
            // ЖИШЭЭ-1 Б-5: 1100 → 1000 (төвөөрөө), тор ижил 8×8 → бүх саваа тахийж дээд давхрын залгаас хүртэл үргэлжилнэ.
            BbColumnPreset p = BbColumnPresets.Company(1100, 1100);
            BbColumnInput c = Company1100();
            c.AboveB = c.AboveH = 1000; c.AboveX0 = c.AboveY0 = 50;
            c.AboveNb = c.AboveNh = 8; c.AboveCc = 60;
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.Eq(28, r.Bars.Count);
            Assert.True(r.Bars.All(b => b.Path.Count == 4 && Math.Abs(b.Path[1][2] - 3200) < 1e-6 && Math.Abs(b.Path[2][2] - 4000) < 1e-6));
            BbColumnBar corner = r.Bars[0];
            Assert.Near(110, corner.Path[3][0], 1e-9);
            Assert.Near(4000 + 2500, corner.Path[3][2], 1e-9);   // булан өндөр бүлэгт: 2 × 1250
            Assert.True(r.Bars.Any(b => Math.Abs(b.Path[3][2] - 5250) < 1e-6));
            // Дээд тор 7×7 → тал бүрээс нэг (нийт 4) саваа оройд зогсоно, 24 нь үргэлжилнэ.
            c.AboveNb = c.AboveNh = 7;
            r = BbColumnRebarPlan.Plan(c, p);
            Assert.Eq(4, r.Bars.Count(b => b.Path.Max(q => q[2]) < 4000));
            Assert.Eq(24, r.Bars.Count(b => b.Path.Max(q => q[2]) > 5000));
            // Дээд баганын тал: доод 8×8-аас 24 нь залгаасаас эхэлнэ, доош суулгах саваагүй.
            BbColumnPreset pu = BbColumnPresets.Company(1000, 1000);
            pu.Nb = pu.Nh = 7;
            var cu = new BbColumnInput { B = 1000, H = 1000, Height = 4500, Joint = 700, ContinuesAbove = true, AboveHeight = 4500, Below = BbBelow.Cranked,
                BelowNb = 8, BelowNh = 8, BelowCc = 60, BelowB = 1100, BelowH = 1100, BelowX0 = -50, BelowY0 = -50 };
            BbColumnRebar ru = BbColumnRebarPlan.Plan(cu, pu);
            Assert.Eq(24, ru.Bars.Count);
            Assert.True(ru.Bars.All(b => b.Path[0][2] > 1000));
            // Доод тор цөөн (6×6) → дээд баганын 4 шинэ саваа доош 66d суулгана.
            cu.BelowNb = cu.BelowNh = 6;
            ru = BbColumnRebarPlan.Plan(cu, pu);
            Assert.Eq(4, ru.Bars.Count(b => b.Path[0][2] < 0));
            Assert.True(ru.Bars.Where(b => b.Corner).All(b => b.Path[0][2] > 1000));
            // Нэг талдаа 100 шилжсэн (нүүр зэрэгцсэн) 1000 → 900: зөрүү ≤ 800/6 тул бүгд тахийж үргэлжилнэ; 300 шилжвэл таарахгүй саваа зогсоно.
            BbColumnPreset p10 = BbColumnPresets.Company(1000, 1000);
            var c10 = new BbColumnInput { B = 1000, H = 1000, Height = 4500, Joint = 700, ContinuesAbove = true, AboveHeight = 4500,
                AboveB = 900, AboveH = 1000, AboveNb = p10.Nb, AboveNh = p10.Nh, AboveCc = 60 };
            Assert.True(BbColumnRebarPlan.Plan(c10, p10).Bars.All(b => b.Path.Max(q => q[2]) > 5000));
            c10.AboveB = 700;
            Assert.True(BbColumnRebarPlan.Plan(c10, p10).Bars.Any(b => b.Path.Max(q => q[2]) < 4500));
        }

        [Test]
        public static void TieLayoutChoices()
        {
            BbColumnPreset p = BbColumnPresets.Company(1100, 1100);   // 8×8
            p.TieLayout = BbColumnTieLayout.Outer;
            Assert.Eq(1, BbColumnRebarPlan.Plan(Company1100(), p).Shapes.Count);
            p.TieLayout = BbColumnTieLayout.CEvery;
            BbColumnRebar ce = BbColumnRebarPlan.Plan(Company1100(), p);
            Assert.Eq(1 + 6 + 6, ce.Shapes.Count);
            Assert.Eq(12, ce.Shapes.Count(s => !s.Closed));
            p.TieLayout = BbColumnTieLayout.OuterInner;
            BbColumnRebar oi = BbColumnRebarPlan.Plan(Company1100(), p);
            Assert.Eq(2, oi.Shapes.Count);
            double pitch = 980.0 / 7;
            Assert.Near(60 + pitch - 14 - 10, oi.Shapes[1].X0, 1e-6);
            p.TieLayout = BbColumnTieLayout.Pairs;
            Assert.Eq(5, BbColumnRebarPlan.Plan(Company1100(), p).Shapes.Count);
        }

        [Test]
        public static void ColumnCodeIsEnforced()
        {
            var p = new BbColumnPreset { Nb = 3, Nh = 3, D = 20, Cover = 10, S = 600, Lap = 300 };
            BbColumnRebar r = BbColumnRebarPlan.Plan(Mid(), p);
            Assert.Near(300, r.S, 1e-9);                  // 15·20 = 300
            Assert.Near(1110, r.Lap, 1e-9);               // max(300, норм 1110)
            Assert.Near(20 + 6 + 10, r.Bars.Min(b => b.X), 1e-9);   // хамгаалах 20 болсон
            Assert.Near(10, p.Cover, 1e-9, "дуудагчийн preset өөрчлөгдөхгүй");
            Assert.True(r.Warnings.Count(w => w.Contains("болгов") || w.Contains("нормынхыг")) >= 3);
        }

        [Test]
        public static void ColumnBarPitchAtMost400()
        {
            var c = new BbColumnInput { B = 1200, H = 600, Height = 3600, Joint = 600, ContinuesAbove = true };
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, new BbColumnPreset { Nb = 2, Nh = 2, D = 25 });
            double maxX = r.Bars.Select(b => b.X).Distinct().OrderBy(x => x).Zip(r.Bars.Select(b => b.X).Distinct().OrderBy(x => x).Skip(1), (a, b) => b - a).Max();
            Assert.True(maxX <= 200 + 1e-6, "алхам " + maxX + " (алтан дүрэм ≤ 200)");
            Assert.True(r.Warnings.Any(w => w.Contains("> 200")));
        }

        [Test]
        public static void WarnsWhenBarsDoNotFit()
        {
            var c = new BbColumnInput { B = 300, H = 300, Height = 3000, Joint = 500 };
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, new BbColumnPreset { Nb = 6, Nh = 6, D = 28 });
            Assert.True(r.Warnings.Any(w => w.Contains("багтахгүй")));
        }

        [Test]
        public static void GoldenMinRatioIndependentOfLira()
        {
            // LIRA / даалгавар 2×2Ø16 (μ ≈ 0.22 %) — алтан дүрэм μ ≥ 1 % тул арматур нэмэгдэнэ (багасахгүй); тэнхлэг хоорондын зай ≤ 200.
            var c = new BbColumnInput { B = 600, H = 600, Height = 3600, Joint = 600, ContinuesAbove = true };
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, new BbColumnPreset { Nb = 2, Nh = 2, D = 16 });
            double mu = r.Bars.Count * BbRebarCode.Area(r.D) / (600.0 * 600.0);
            Assert.True(mu >= 0.01 - 1e-9, "μ = " + mu);
            Assert.True(r.Warnings.Any(w => w.Contains("алтан дүрэм") && w.Contains("μ")));
            // LIRA их бол хөндөхгүй.
            BbColumnRebar big = BbColumnRebarPlan.Plan(c, new BbColumnPreset { Nb = 6, Nh = 6, D = 28 });
            Assert.Eq(20, big.Bars.Count);
            Assert.Eq(28, big.D);
            // Алтан дүрмийн түлхүүр (rebarRule.*) — батлагдсан утга хэрэглэгдэнэ.
            var rules = new List<BbGoldenRule> { new BbGoldenRule { Key = "rebarRule.ColumnMinRatio", Value = "0.02", Approved = true } };
            double old = BbRebarRules.Current.ColumnMinRatio;
            try
            {
                Assert.Eq(1, BbGoldenRules.Apply(new BbStandard(), rules));
                Assert.Near(0.02, BbRebarCode.GoldenMinColumnRatio, 1e-12);
            }
            finally { BbRebarRules.Current.ColumnMinRatio = old; }
        }

        /// <summary>
        /// Энгийн рамын багана (MODERN LIFE C Б-1-1 500×500, 2026-11-24): тал бүрд 4, нүүрээс 40, муфтгүй; булангийн бүлэг давхцлын уртаар дээш
        /// эхэлж 2 × давхцлаар дээш гарна; хомут — доод / дээд нягт бүс @100 (H 4500 → 1400), гол @200.  Раман систем — компанийн (муфттай).
        /// </summary>
        [Test]
        public static void SimpleFrameColumnStaggersLapsAndZonesTies()
        {
            var book = new BbRebarBook { System = BbFrameSystem.Simple };
            BbColumnPreset p = book.ColumnPreset(null, 500, 500);
            Assert.True(!p.Couplers && p.LapStagger);
            Assert.Eq(4, p.Nb);
            var c = new BbColumnInput { B = 500, H = 500, Height = 4500, Joint = 500, Below = BbBelow.Same, ContinuesAbove = true, AboveHeight = 4500 };
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.True(r.Lap > 0);
            var corner = r.Bars.First(b => b.Corner);
            var mid = r.Bars.First(b => !b.Corner);
            Assert.Near(r.Lap, corner.Path[0][2], 1);                         // булан — шалнаас давхцлаар дээш
            Assert.Near(4500 + 2 * r.Lap, corner.Path[corner.Path.Count - 1][2], 1);
            Assert.Near(0, mid.Path[0][2], 1);
            Assert.Near(4500 + r.Lap, mid.Path[mid.Path.Count - 1][2], 1);
            Assert.Near(40, r.Bars.Min(b => b.X), 1);
            Assert.Eq(3, r.Ties.Count);
            Assert.Near(100, r.Ties[0].Spacing, 1);
            Assert.Near(1400, (r.Ties[0].Count - 1) * r.Ties[0].Spacing, 1);
            Assert.True(r.Ties[1].Spacing > 150, "голын алхам ≈ 200: " + r.Ties[1].Spacing);
            Assert.True(book.System == BbFrameSystem.Simple && new BbRebarBook { System = BbFrameSystem.Moment }.ColumnPreset(null, 500, 500).Couplers);
        }

        /// <summary>
        /// Энгийн рам — багана шилжихэд раманы адил (хэрэглэгч 2026-11-24): саваа саваагаар тааруулж, 1:6 налуугаар (≤ 133) доод баганын дээд
        /// 800-д тахийлгана, дээд давхарт давхцлаар (ээлжилсэн) үргэлжилнэ; таараагүй нь оройд хөлтэй.
        /// </summary>
        [Test]
        public static void SimpleFrameColumnCranksIntoSmallerColumnAbove()
        {
            var book = new BbRebarBook { System = BbFrameSystem.Simple };
            BbColumnPreset p = book.ColumnPreset(null, 500, 500);
            var c = new BbColumnInput
            {
                B = 500, H = 500, Height = 4500, Joint = 500, Below = BbBelow.Same, ContinuesAbove = true, AboveHeight = 4500,
                AboveB = 400, AboveH = 400, AboveX0 = 50, AboveY0 = 50, AboveNb = 3, AboveNh = 3, AboveCc = 40,
            };
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            var cranked = r.Bars.Where(b => b.Path.Count >= 4 && Math.Abs(b.Path[b.Path.Count - 1][0] - b.Path[0][0]) + Math.Abs(b.Path[b.Path.Count - 1][1] - b.Path[0][1]) > 1).ToList();
            Assert.True(cranked.Count >= 4, "тахир саваа: " + cranked.Count);
            foreach (var b in cranked)
            {
                Assert.Near(4500 - p.CrankLen, b.Path[1][2], 1);
                double top = b.Path[b.Path.Count - 1][2];
                Assert.True(Math.Abs(top - (4500 + r.Lap)) < 1 || Math.Abs(top - (4500 + 2 * r.Lap)) < 1, "дээд давхарт давхцлаар: " + top);
            }
            Assert.True(r.Bars.Any(b => b.Path.Count == 3 && Math.Abs(b.Path[1][2] - b.Path[2][2]) < 1), "таараагүй саваа оройд хөлтэй");
        }
            [Test]
        public static void CopiedExtraBarFollowsNeighbours()
        {
            // Хэрэглэгч 2026-11-24: харагдаж байгаа савааг хуулж огтлолын дотор нэмнэ.
            BbColumnInput c = Mid();
            c.Extra = new List<double[]> { new double[] { 250, 250, 20, 41, 41 } };
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, new BbColumnPreset { Nb = 4, Nh = 4, D = 20 });
            Assert.Eq(13, r.Bars.Count);
            BbColumnBar e = r.Bars.Single(b => b.Extra);
            Assert.Eq(20, e.D);
            Assert.Near(250, e.X, 1e-9);
            // Доод давхарт нэмсэн саваа алга → доош суулгана (анкерлах урт), дээд давхарт алга → оройд шулуун зогсоно.
            Assert.True(e.Path[0][2] < -500, "доош суулгана");
            Assert.True(e.Path[1][2] < 3300 && e.Path[1][2] > 3200, "оройд зогсоно");
            // Хөрш давхарт ижил байрлалд нэмсэн бол залгаасаар үргэлжилнэ.
            c.ExtraBelow = new List<double[]> { new double[] { 250, 250, 20, 41, 41 } };
            c.ExtraAbove = new List<double[]> { new double[] { 252, 249, 20, 41, 41 } };
            e = BbColumnRebarPlan.Plan(c, new BbColumnPreset { Nb = 4, Nh = 4, D = 20 }).Bars.Single(b => b.Extra);
            Assert.Near(0, e.Path[0][2], 1e-9);
            Assert.Near(3300 + 1110, e.Path[1][2], 1e-9);
            // Хэт ойр бол анхааруулна.
            c.Extra = new List<double[]> { new double[] { 60, 41, 20, 41, 41 } };
            Assert.True(BbColumnRebarPlan.Plan(c, new BbColumnPreset { Nb = 4, Nh = 4, D = 20 }).Warnings.Any(w => w.Contains("хэт ойр")));
        }

        [Test]
        public static void ExtraTextRoundTripAndSnap()
        {
            List<double[]> l = BbColumnExtra.Parse("250,250,20,41,41;100.4,300,16");
            Assert.Eq(2, l.Count);
            Assert.Near(100.4, l[1][3], 1e-9);
            Assert.Eq("250,250,20,41,41;100,300,16,100,300", BbColumnExtra.Format(l));
            var bars = new List<double[]> { new double[] { 41, 41, 20 }, new double[] { 180, 41, 20 } };
            // Саваа x = 180-д 25 мм дотор → тэнхлэгт наалдана; 5 мм-ээр.
            Assert.True(BbColumnExtra.Snap(196, 252, 20, bars, 500, 500, 41, 25, out double sx, out double sy));
            Assert.Near(180, sx, 1e-9);
            Assert.Near(250, sy, 1e-9);
            // Хомутын гадна → хавчина; бусадтай давхцвал false.
            Assert.True(BbColumnExtra.Snap(5, 300, 20, bars, 500, 500, 41, 25, out sx, out sy));
            Assert.Near(41, sx, 1e-9);
            Assert.False(BbColumnExtra.Snap(170, 60, 20, bars, 500, 500, 41, 25, out sx, out sy));
            // Хэрэглэгч 2026-11-25: зай тооцохгүй (minClear 0) — булангийн саваанд ойр дарахад хоёр тэнхлэгээр тэр саваан дээр наалдаж татгалзагддаг
            // байв; одоо давхцалгүй цэгт тавигдана.
            Assert.True(BbColumnExtra.Snap(62, 64, 20, bars, 500, 500, 41, 0, out sx, out sy));
            Assert.True(bars.All(q => Math.Sqrt(Math.Pow(q[0] - sx, 2) + Math.Pow(q[1] - sy, 2)) >= (q[2] + 20) / 2.0 - 1e-6), sx + "," + sy);
            // Яг саваан дээр (биет давхцал) — татгалзана.
            Assert.False(BbColumnExtra.Snap(43, 43, 20, bars, 500, 500, 41, 0, out sx, out sy));
        }

        [Test]
        public static void MissingStartersAreCopiedFromNearest()
        {
            BbColumnInput c = Mid();
            c.Below = BbBelow.Foundation;
            // Муфтэн: саваа гаргалгааны ОРОЙГООС (давхцалтайд оройгоос давхцлаар доош — StartersLapInLapMode).
            BbColumnPreset p = new BbColumnPreset { Nb = 4, Nh = 4, D = 20, FillStarters = true, Couplers = true };
            BbColumnRebar r0 = BbColumnRebarPlan.Plan(c, p);
            // 12 савааны 10-д гаргалгаа (2 дутуу).
            c.Starters = r0.Bars.Take(10).Select(b => new[] { b.X, b.Y, 900.0, 20, 1000 + b.X }).ToList();
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.Eq(2, r.AddStarters.Count);
            Assert.True(r.Bars.All(b => Math.Abs(b.Path[0][2] - 900) < 1e-9), "бүх саваа гаргалгааны оройгоос");
            Assert.False(r.Warnings.Any(w => w.StartsWith(BbColumnRebarPlan.StarterMismatch)), string.Join("; ", r.Warnings));
            p.FillStarters = false;
            r = BbColumnRebarPlan.Plan(c, p);
            Assert.Eq(0, r.AddStarters.Count);
            Assert.True(r.Warnings.Any(w => w.StartsWith(BbColumnRebarPlan.StarterMismatch)));
        }

        [Test]
        public static void TotalBarCountTextMakesGrid()
        {
            // PDF-ийн «8ф16», «28Ø28» — нийт тоо.
            Assert.True(BbColumnRow.TryParse("8ф16", 400, 400, out int nb, out int nh, out int d));
            Assert.Eq(3, nb); Assert.Eq(3, nh); Assert.Eq(16, d);
            Assert.True(BbColumnRow.TryParse("28Ø28", 1000, 1000, out nb, out nh, out d));
            Assert.Eq(8, nb); Assert.Eq(8, nh);
            Assert.True(BbColumnRow.TryParse("4×5Ø20", 400, 600, out nb, out nh, out d));
            Assert.Eq(4, nb); Assert.Eq(5, nh);
            Assert.False(BbColumnRow.TryParse("7Ø16", 400, 400, out nb, out nh, out d));
        }

        [Test]
        public static void LearnedLapUsedInLapModeOnly()
        {
            // MODERN LIFE C: инженер Ø18-д 1400 (норм ≈ 1000).
            var smp = new BbColumnStyleSamples();
            smp.Lap("a", 18, 1400); smp.Lap("b", 18, 1400); smp.Lap("c", 18, 1450);
            BbColumnStyle st = smp.Build();
            Assert.Near(1400, st.LapFor(18), 1e-9);
            Assert.Near(1600, st.LapFor(20), 1e-9);   // 1400·20/18 = 1556 → 1600
            BbColumnPreset s = BbColumnPresets.Simple(500, 500);
            st.Apply(s);
            Assert.Near(st.LapFor(s.D), s.Lap, 1e-9);
            BbColumnPreset m = BbColumnPresets.Company(900, 900);
            st.Apply(m);
            Assert.Near(0, m.Lap, 1e-9);
            Assert.Near(1400, BbColumnStyle.FromJson(BbJson.Parse(BbJson.Write(st.ToJson()))).LapFor(18), 1e-9);
        }

        static BbColumnInput RoundMid(double dia = 600) { return new BbColumnInput { B = dia, H = dia, Height = 3300, Joint = 600, ContinuesAbove = true, Round = true, AboveRound = true }; }

        [Test]
        public static void RoundColumnBarsOnCircleWithHoop()
        {
            // Компанийн: саваа нүүрээс 60, Ø25, хөвч ≤ 150 → 10 ширхэг; нэг цагираг хомут, булан алга.
            BbColumnPreset p = BbColumnPresets.Company(600, 600);
            BbColumnPresets.ForRound(p, 600, 150);
            Assert.Eq(10, p.Nb);
            BbColumnRebar r = BbColumnRebarPlan.Plan(RoundMid(), p);
            Assert.Eq(10, r.Bars.Count);
            Assert.True(r.Bars.All(b => Math.Abs(Math.Sqrt(Math.Pow(b.X - 300, 2) + Math.Pow(b.Y - 300, 2)) - 240) < 1e-6), "тойрог R = 300 − 60");
            Assert.Eq(0, r.Bars.Count(b => b.Corner));
            Assert.Eq(1, r.Shapes.Count);
            Assert.True(r.Shapes[0].Circle && !r.Shapes[0].Spiral);
            Assert.Near(270, r.Shapes[0].R, 1e-9);
            Assert.Eq(5, r.Bars.Count(b => b.Group == 1));                          // муфт: ээлжилсэн хоёр бүлэг
            Assert.False(r.Warnings.Any(w => w.Contains("багтахгүй") || w.Contains("μ")), string.Join("; ", r.Warnings));

            p.TieLayout = BbColumnTieLayout.Spiral;
            BbColumnRebar s = BbColumnRebarPlan.Plan(RoundMid(), p);
            Assert.True(s.Shapes.Count == 1 && s.Shapes[0].Spiral);
        }

        [Test]
        public static void RoundColumnGoldenRulesAddBars()
        {
            // 6Ø16 Ø800-д: хөвч > 200 ба μ < 1 % → ширхэг нэмнэ (зөвхөн нэмэгдэнэ).
            var p = new BbColumnPreset { Nb = 6, Nh = 0, D = 16 };
            BbColumnRebar r = BbColumnRebarPlan.Plan(RoundMid(800), p);
            double R = 400 - r.Cc;
            Assert.True(2 * R * Math.Sin(Math.PI / r.Bars.Count) <= 200 + 1e-6, "хөвч ≤ 200");
            Assert.True(r.Bars.Sum(b => BbRebarCode.Area(r.D)) / (Math.PI * 800 * 800 / 4) >= 0.01 - 1e-9, "μ ≥ 1 %");
            Assert.True(r.Warnings.Any(w => w.Contains("алтан дүрэм")));
        }

        [Test]
        public static void RoundColumnCranksIntoSmallerRoundAbove()
        {
            BbColumnPreset p = BbColumnPresets.Company(600, 600);
            BbColumnPresets.ForRound(p, 600, 150);
            BbColumnInput c = RoundMid();
            c.AboveB = c.AboveH = 550; c.AboveX0 = c.AboveY0 = 25;             // радиус 25-аар бага → тахир (≤ 50)
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            foreach (BbColumnBar b in r.Bars)
            {
                double[] up = b.Path[b.Path.Count - 1];
                Assert.Near(215, Math.Sqrt(Math.Pow(up[0] - 300, 2) + Math.Pow(up[1] - 300, 2)), 1e-6);
                Assert.True(b.Path.Count == 4, "тахир: доод, тахирын эхлэл, дээд нүүр, дээд залгаас");
            }
            c.AboveB = c.AboveH = 400; c.AboveX0 = c.AboveY0 = 100;            // 100 бага → оройд зогсож дотогш хөлтэй
            r = BbColumnRebarPlan.Plan(c, p);
            Assert.True(r.TopHook > 0);
            BbColumnBar b0 = r.Bars[0];
            double[] a = b0.Path[1], h = b0.Path[2];
            double ra = Math.Sqrt(Math.Pow(a[0] - 300, 2) + Math.Pow(a[1] - 300, 2)), rh = Math.Sqrt(Math.Pow(h[0] - 300, 2) + Math.Pow(h[1] - 300, 2));
            Assert.True(rh < ra, "хөл төв рүү");
        }

        [Test]
        public static void RoundColumnPresetFromBook()
        {
            var book = new BbRebarBook();
            BbColumnPreset d = book.ColumnPreset(null, 600, 600, null, null, true);
            Assert.True(d.Nb >= BbColumnPresets.RoundMin && d.Nh == 0);
            BbColumnRow row = book.Col("БД-1");
            row.Bars = "9Ø22";
            BbColumnPreset p = book.ColumnPreset(row, 600, 600, null, null, true);
            Assert.Eq(9, p.Nb); Assert.Eq(22, p.D);
            Assert.Eq(9, BbColumnRebarPlan.Plan(RoundMid(), p).Bars.Count);
            row.Bars = "3×3Ø22";
            Assert.Eq(8, book.ColumnPreset(row, 600, 600, null, null, true).Nb);
        }

        [Test]
        public static void DiamondTieHoldsMiddleBars()
        {
            var c = new BbColumnInput { B = 450, H = 450, Height = 3300, Joint = 600, ContinuesAbove = true };
            var p = new BbColumnPreset { Nb = 3, Nh = 3, D = 20, TieLayout = BbColumnTieLayout.Diamond };
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.Eq(8, r.Bars.Count);
            Assert.Eq(2, r.Shapes.Count);
            BbTieShape d = r.Shapes[1];
            Assert.True(d.Closed && d.Pts != null && d.Pts.Count == 4);
            // Доод орой: дунд саваа (225, 41) − (20 + 6)/2 / sin 45°.
            Assert.Near(225, d.Pts[0][0], 1e-9);
            Assert.Near(41 - 13 * Math.Sqrt(2), d.Pts[0][1], 1e-6);
            Assert.Near(450 - 41 + 13 * Math.Sqrt(2), d.Pts[1][0], 1e-6);

            // 5×5: ромбо + дунд биш завсрын 2 + 2 C.
            c.B = c.H = 700;
            p.Nb = p.Nh = 5;
            r = BbColumnRebarPlan.Plan(c, p);
            Assert.Eq(2 + 4, r.Shapes.Count);
            // Тэгш тоо (4×4) — дунд саваагүй → ээлжилсэн C, анхааруулна.
            c.B = c.H = 500;
            p.Nb = p.Nh = 4;
            r = BbColumnRebarPlan.Plan(c, p);
            Assert.True(r.Shapes.All(s => s.Pts == null));
            Assert.True(r.Warnings.Any(w => w.Contains("Ромбо")));
        }

        [Test]
        public static void StartersLapInLapMode()
        {
            // Давхцалтай горимд саваа гаргалгааны оройгоос ДАВХЦЛЫН уртаар доош эхэлнэ (өмнө нь оройгоос — давхцалгүй).
            BbColumnInput c = Mid();
            c.Below = BbBelow.Foundation;
            var p = new BbColumnPreset { Nb = 4, Nh = 4, D = 20 };
            BbColumnRebar r0 = BbColumnRebarPlan.Plan(c, p);
            c.Starters = r0.Bars.Select(b => new[] { b.X, b.Y, 1500.0, 20, 0 }).ToList();
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.True(r.Bars.All(b => Math.Abs(b.Path[0][2] - (1500 - r.Lap)) < 1e-9), "1500 − " + r.Lap);
            c.Starters = r0.Bars.Select(b => new[] { b.X, b.Y, 600.0, 20, 0 }).ToList();
            r = BbColumnRebarPlan.Plan(c, p);
            Assert.True(r.Bars.All(b => Math.Abs(b.Path[0][2]) < 1e-9));
            Assert.True(r.Warnings.Any(w => w.Contains("богино")));
        }

        [Test]
        public static void NewStartersIntoFoundation()
        {
            BbColumnInput c = Mid();
            c.Below = BbBelow.Foundation;
            c.FoundDepth = 800;
            c.FoundBox = new double[] { -1000, -1000, 1500, 1500 };
            var p = new BbColumnPreset { Nb = 4, Nh = 4, D = 20, MakeStarters = true };
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.Eq(r.Bars.Count, r.NewStarters.Count);
            BbColumnBar s0 = r.NewStarters[0];
            Assert.Near(-800 + BbColumnRebarPlan.StarterBottom, s0.Path[0][2], 1e-9);
            Assert.Near(r.Bars[0].Path[0][2] + r.Lap, s0.Path[2][2], 1e-9);      // давхцалтай: эхлэл + давхцал
            double foot = Math.Abs(s0.Path[0][0] - s0.Path[1][0]) + Math.Abs(s0.Path[0][1] - s0.Path[1][1]);
            Assert.Near(250, foot, 1e-9);                                          // max(12d = 240, 820 − 718) → 250
            Assert.True(s0.Path[0][0] < s0.Path[1][0] || s0.Path[0][1] < s0.Path[1][1], "булангийн (41, 41) хөл гадагш");
            // Захын багана: суурь баганын ирмэгтэй ижил → хөл дотогш.
            c.FoundBox = new double[] { 0, 0, 500, 500 };
            r = BbColumnRebarPlan.Plan(c, p);
            s0 = r.NewStarters[0];
            Assert.True(s0.Path[0][0] > s0.Path[1][0] || s0.Path[0][1] > s0.Path[1][1], "хөл дотогш");
            // Гаргалгаа байгаа бол үүсгэхгүй.
            c.Starters = new List<double[]> { new[] { 41.0, 41, 1500, 20, 0 } };
            Assert.Eq(0, BbColumnRebarPlan.Plan(c, p).NewStarters.Count);
            // Муфтэн: орой = баганын савааны эхлэл.
            c.Starters = null;
            p.Couplers = true;
            r = BbColumnRebarPlan.Plan(c, p);
            Assert.True(r.NewStarters.Select((s, i) => Math.Abs(s.Path[2][2] - r.Bars[i].Path[0][2]) < 1e-9).All(x => x));
        }

        [Test]
        public static void SchemeRoundTripAndApply()
        {
            var row = new BbColumnRow { Mark = "Б-1", Bars = "4×7Ø28", TieLayout = "Diamond", TieD = 10, S = 100, SDense = 100 };
            BbColumnScheme s = BbColumnScheme.From(row, "GATEWAY Б-1", 1000, 1000, false, "100,500,28,60,500");
            BbColumnScheme back = BbColumnScheme.Read(s.Write(), out string err);
            Assert.True(back != null, err);
            Assert.Eq("4×7Ø28", back.Bars); Assert.Eq("Diamond", back.TieLayout); Assert.Eq(10, back.TieD);
            var other = new BbColumnRow { Mark = "Б-7" };
            Assert.Eq(1, back.Apply(other, "Давхар 1", 1000, 1000, false));
            Assert.Eq("4×7Ø28", other.Bars); Assert.Near(100, other.S, 1e-9);
            Assert.True(other.ExtraByLevel.ContainsKey("Давхар 1"));
            var small = new BbColumnRow { Mark = "Б-9" };
            Assert.Eq(0, back.Apply(small, "Давхар 1", 600, 600, false));          // өөр огтлол — нэмсэн савааг тавихгүй
            Assert.Eq("Diamond", small.TieLayout);
            Assert.False(small.ExtraByLevel.ContainsKey("Давхар 1"));
            Assert.True(BbColumnScheme.Read("{\"kind\":\"other\"}", out err) == null && err != null);
        }

        [Test]
        public static void RequirementFromTaskAndLiraAs()
        {
            var row = new BbColumnRow { Mark = "Б-1" };
            Assert.Near(0, row.Requirement("Давхар 1", out string src), 1e-9);
            row.ByLevel["Давхар 1"] = "12Ø25";
            Assert.Near(12 * BbRebarCode.Area(25), row.Requirement("Давхар 1", out src), 1e-6);
            Assert.True(src.Contains("даалгавар"));
            row.AsByLevel["Давхар 1"] = 70;                          // LIRA 70 см² > 58.9 — их нь
            Assert.Near(7000, row.Requirement("Давхар 1", out src), 1e-6);
            Assert.True(src.Contains("LIRA"));
            Assert.Near(16 * BbRebarCode.Area(20), BbColumnRow.BarsArea("5×5Ø20"), 1e-6);
            BbColumnRow back = BbColumnRow.FromJson(BbJson.Parse(BbJson.Write(row.ToJson())));
            Assert.Near(70, back.AsByLevel["Давхар 1"], 1e-9);
        }

        [Test]
        public static void PlanWarnsWhenBelowRequirement()
        {
            BbColumnInput c = Mid();
            var p = new BbColumnPreset { Nb = 4, Nh = 4, D = 20 };
            c.RequiredAs = 12 * BbRebarCode.Area(25);
            c.RequiredSrc = "даалгавар 12Ø25";
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.True(r.AreaProvided < c.RequiredAs);
            Assert.True(r.Warnings.Any(w => w.StartsWith(BbColumnRebarPlan.AsShort) && w.Contains("12Ø25")), string.Join("; ", r.Warnings));
            p.D = 25;
            Assert.False(BbColumnRebarPlan.Plan(c, p).Warnings.Any(w => w.StartsWith(BbColumnRebarPlan.AsShort)));
        }

        [Test]
        public static void CornerBarsAndSeismicAndWeight()
        {
            var book = new BbRebarBook();
            BbColumnRow row = book.Col("Б-1");
            row.Bars = "4×4Ø25+4Ø32";
            BbColumnPreset p = book.ColumnPreset(row, 600, 600);
            Assert.Eq(25, p.D); Assert.Eq(32, p.CornerD);
            BbColumnRebar r = BbColumnRebarPlan.Plan(new BbColumnInput { B = 600, H = 600, Height = 3300, Joint = 600, ContinuesAbove = true }, p);
            Assert.Eq(4, r.Bars.Count(b => b.Corner && b.D == 32));
            Assert.Eq(8, r.Bars.Count(b => !b.Corner && (b.D == 0 || b.D == 25)));
            Assert.Near(8 * BbRebarCode.Area(25) + 4 * BbRebarCode.Area(32), BbColumnRow.BarsArea("4×4Ø25+4Ø32"), 1e-6);
            Assert.Near(r.AreaProvided, BbColumnRow.BarsArea("4×4Ø25+4Ø32"), 1e-6);

            // Сейсм: нягт бүсийн алхам 250 > min(b0/2, 175, 8·20 = 160) → анхааруулна; @100 бол үгүй.
            var s = new BbColumnPreset { Nb = 4, Nh = 4, D = 20, TieD = 8, S = 250, SDense = 250, Seismic = true };
            BbColumnInput c = Mid();
            Assert.True(BbColumnRebarPlan.Plan(c, s).Warnings.Any(w => w.StartsWith(BbColumnRebarPlan.SeismicTag) && w.Contains("алхам")));
            s.SDense = 100;
            Assert.False(BbColumnRebarPlan.Plan(c, s).Warnings.Any(w => w.StartsWith(BbColumnRebarPlan.SeismicTag) && w.Contains("алхам")));

            // Жин: 12 саваа × урт × 0.00617·20² + хомут > 0; хорогдол 0…100 %.
            BbColumnRebar q = BbColumnRebarPlan.Plan(Mid(), new BbColumnPreset { Nb = 4, Nh = 4, D = 20 });
            BbColumnRebarPlan.Quantity(q, out double mk, out double tk, out double w);
            double expect = q.Bars.Sum(b => BbColumnRebarPlan.PathLength(b.Path)) / 1000 * 0.00617 * 400;
            Assert.Near(expect, mk, 1e-6);
            Assert.True(tk > 0 && w >= 0 && w < 100, tk + " " + w);
        }

        [Test]
        public static void TaskStartersCountAndDiameter()
        {
            // GATEWAY B BY1/X3': гаргалгаа 52Ø28, B2 давхар 44Ø28 (1200×1200, муфтэн).
            var c = new BbColumnInput { B = 1200, H = 1200, Height = 4500, Joint = 700, ContinuesAbove = true, Below = BbBelow.Foundation, FoundDepth = 1500,
                FoundBox = new double[] { -2000, -2000, 3200, 3200 }, TaskStarterN = 52, TaskStarterD = 28 };
            BbColumnPreset p = BbColumnPresets.Company(1200, 1200);
            p.Nb = 12; p.Nh = 12; p.D = 28;                                   // 44 саваа
            p.MakeStarters = true;
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.Eq(44, r.Bars.Count);
            Assert.Eq(52, r.NewStarters.Count);
            Assert.True(r.NewStarters.All(s => s.D == 28));
            // 44 нь баганын саваатай хосолно (тэнхлэгт), 8 илүү нь l_an-аар зогсоно.
            int onBar = r.NewStarters.Count(s => r.Bars.Any(b => Math.Abs(b.X - s.X) < 1e-6 && Math.Abs(b.Y - s.Y) < 1e-6));
            Assert.Eq(44, onBar);
            Assert.True(r.Warnings.Any(w => w.StartsWith("Даалгаврын гаргалгаа 52Ø28") && w.Contains("илүү 8")), string.Join(" | ", r.Warnings));
            // Ижил бол хуучин дүрэм (савааны тоогоор).
            c.TaskStarterN = 44;
            Assert.Eq(44, BbColumnRebarPlan.Plan(c, p).NewStarters.Count);
            // Загварт гаргалгаа байгаа ба даалгавраас өөр — анхааруулна.
            c.TaskStarterN = 52;
            c.Starters = r.Bars.Take(44).Select(b => new[] { b.X, b.Y, 1200.0, 28, 0 }).ToList();
            Assert.True(BbColumnRebarPlan.Plan(c, p).Warnings.Any(w => w.StartsWith(BbColumnRebarPlan.StarterMismatch) && w.Contains("52Ø28")));
        }

        [Test]
        public static void TopAnchorPylonAndCapacity()
        {
            BbColumnInput c = Mid();
            c.ContinuesAbove = false;
            var p = new BbColumnPreset { Nb = 4, Nh = 4, D = 20 };
            BbColumnRebar a = BbColumnRebarPlan.Plan(c, p);
            BbColumnBar b0 = a.Bars.First(b => b.Corner && b.X < 100 && b.Y < 100);
            Assert.True(b0.Path[2][0] > b0.Path[1][0] || b0.Path[2][1] > b0.Path[1][1], "дотогш");
            p.TopAnchor = BbColumnTopAnchor.Outward;
            BbColumnBar o0 = BbColumnRebarPlan.Plan(c, p).Bars.First(b => b.Corner && b.X < 100 && b.Y < 100);
            Assert.True(o0.Path[2][0] < o0.Path[1][0] || o0.Path[2][1] < o0.Path[1][1], "гадагш");
            p.TopAnchor = BbColumnTopAnchor.Straight;
            BbColumnRebar s = BbColumnRebarPlan.Plan(c, p);
            Assert.True(s.Bars.All(b => b.Path.Count == 2) && s.TopHook == 0);
            Assert.True(s.Warnings.Any(w => w.StartsWith("Орой шулуун")));                 // 600 зангилаа < l_an 820

            var py = new BbColumnInput { B = 2000, H = 400, Height = 3300, Joint = 600, ContinuesAbove = true };
            Assert.True(BbColumnRebarPlan.Plan(py, new BbColumnPreset { Nb = 10, Nh = 3, D = 20 }).Warnings.Any(w => w.StartsWith("Пилон")));

            // Даац: B25 (14.5), A500 (400): 500×500, 12Ø20.
            double n = BbColumnRebarPlan.AxialCapacity(c, a, "B25", BbSteel.A500);
            Assert.Near((14.5 * (250000 - a.AreaProvided) + 400 * a.AreaProvided) / 1000, n, 1e-6);
        }

        [Test]
        public static void DenseZoneLengthFromBook()
        {
            var book = new BbRebarBook { Company = false };
            BbColumnRow row = book.Col("Б-1");
            BbColumnInput c = Mid();
            row.DenseLen = 900;
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, book.ColumnPreset(row, 500, 500));
            Assert.True(r.Ties.Count == 3, "доод / дунд / дээд");
            Assert.True(r.Ties[2].Z1 - r.Ties[2].Z0 >= 900 - 1, "дээд нягт ≥ 900");
            row.DenseLen = -1;
            Assert.Eq(1, BbColumnRebarPlan.Plan(c, book.ColumnPreset(row, 500, 500)).Ties.Count);
            Assert.Near(-1, BbColumnRow.FromJson(BbJson.Parse(BbJson.Write(row.ToJson()))).DenseLen, 1e-9);
        }

        [Test]
        public static void CustomTiesFromPickedBars()
        {
            // 500×500, 4×4Ø20 (саваа нүүрээс 41): тал бүрийн завсрын хоёр, 3 + тэгш өнцөгт + C.
            BbColumnInput c = Mid();
            var p = new BbColumnPreset { Nb = 4, Nh = 4, D = 20, TieLayout = BbColumnTieLayout.Outer };
            BbColumnRebar r0 = BbColumnRebarPlan.Plan(c, p);
            double m1 = r0.Bars.Where(b => Math.Abs(b.Y - 41) < 1).Select(b => b.X).OrderBy(x => x).ElementAt(1);   // 180
            double m2 = r0.Bars.Where(b => Math.Abs(b.Y - 41) < 1).Select(b => b.X).OrderBy(x => x).ElementAt(2);   // 320
            string text = BbColumnTies.Format(new List<double[][]>
            {
                new[] { new[] { m1 + 3, 41.0 }, new[] { m2, 41.0 }, new[] { m2, 459.0 }, new[] { m1, 459.0 } },        // тэгш өнцөгт (≤ 40 мм наалдана)
                new[] { new[] { 41.0, m1 }, new[] { 459.0, m1 } },                                                          // C
                new[] { new[] { 41.0, 41.0 }, new[] { m2, 41.0 }, new[] { 41.0, m2 } },                                     // гурвалжин
            });
            c.CustomTies = BbColumnTies.Parse(text);
            Assert.Eq(3, c.CustomTies.Count);
            BbColumnRebar r = BbColumnRebarPlan.Plan(c, p);
            Assert.Eq(1 + 3, r.Shapes.Count);
            BbTieShape rect = r.Shapes[1], cs = r.Shapes[2], tri = r.Shapes[3];
            Assert.True(rect.Closed && rect.Pts == null, "rect " + rect.Closed + " " + (rect.Pts?.Count ?? -1));
            Assert.Near(m1 - 13 - 3, rect.X0, 1e-6);                 // гадна ирмэг: төв − (20 + 6)/2 − 6/2
            Assert.Near(459 + 13 + 3, rect.Y1, 1e-6);
            Assert.False(cs.Closed);
            Assert.Near(41 - 13, cs.X0, 1e-6);                       // C: савааг гаднаас тэврэх
            Assert.Near(459 + 13, cs.X1, 1e-6);
            Assert.True(tri.Closed && tri.Pts != null && tri.Pts.Count == 3, "tri " + tri.Closed + " " + (tri.Pts?.Count ?? -1));
            // Тор өөрчлөгдөж саваа олдохгүй бол анхааруулна.
            c.CustomTies = new List<double[][]> { new[] { new[] { 250.0, 250 }, new[] { 260.0, 260 } } };
            Assert.True(BbColumnRebarPlan.Plan(c, p).Warnings.Any(w => w.Contains("олдсонгүй")), string.Join(" | ", BbColumnRebarPlan.Plan(c, p).Warnings));
        }
    }
}
