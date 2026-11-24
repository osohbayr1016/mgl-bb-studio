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
            // Бүлэг 0: шалнаас 1200 (H 4000) → дээд давхрын 1250 (H 4500); бүлэг 1: 2400 → 2500.
            List<BbColumnBar> g0 = r.Bars.Where(b => b.Group == 0).ToList(), g1 = r.Bars.Where(b => b.Group == 1).ToList();
            Assert.Eq(28, g0.Count + g1.Count);
            Assert.True(g0.All(b => Math.Abs(b.Path[0][2] - 1200) < 1e-6 && Math.Abs(b.Path[1][2] - 5250) < 1e-6));
            Assert.True(g1.All(b => Math.Abs(b.Path[0][2] - 2400) < 1e-6 && Math.Abs(b.Path[1][2] - 6500) < 1e-6));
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
            Assert.Near(3200, BbColumnPresets.StaggerZ(8800), 1e-9);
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
    }
}
