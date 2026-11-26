using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>2026-11-26 (3-р шат): хувьсах өндөртэй дамнуруу (haunch) — MODERN LIFE B ДН-8: консол 800 → 500, доод нүүр налуу.</summary>
    public static class BeamHaunchTests
    {
        static BbBeamInput Cantilever(bool haunch)
        {
            var b = new BbBeamInput { Length = 3430, B = 400, H = 800, Supports = new List<BbSupport> { new BbSupport(2930, 3430) } };
            if (haunch) b.Soffit = new List<double[]> { new double[] { 0, 300 }, new double[] { 2930, 0 }, new double[] { 3430, 0 } };
            return b;
        }

        [Test]
        public static void SoffitInterpolatesAndSimplifies()
        {
            BbBeamInput b = Cantilever(true);
            Assert.Near(150, b.SoffitAt(1465), 1e-6);
            Assert.Near(300, b.SoffitAt(-10), 1e-6);
            Assert.Near(0, b.SoffitAt(3000), 1e-6);
            List<double[]> s = BbBeamRebarPlan.SimplifySoffit(new List<double[]> { new double[] { 0, 300 }, new double[] { 1465, 150.2 }, new double[] { 2930, 0 }, new double[] { 3430, 0 } });
            Assert.Eq(3, s.Count);
        }

        [Test]
        public static void BottomFollowsSoffitSidesTrimTopLegFits()
        {
            BbBeamPreset p = BbBeamPreset.Company(400);
            p.SideD = 12; p.SideMinH = 0; p.SideRows = 2;
            BbBeamRebar flat = BbBeamRebarPlan.Plan(Cantilever(false), p);
            BbBeamRebar h = BbBeamRebarPlan.Plan(Cantilever(true), p);
            BbBarRun bot = h.Bars.First(x => x.Role == BbRunRole.Bottom);
            Assert.True(bot.Path != null && bot.Path.Count >= 2, "доод арматур налууг дагана");
            double zFlat = flat.Bars.First(x => x.Role == BbRunRole.Bottom).Z;
            Assert.Near(zFlat + 300 * (1 - bot.X0 / 2930.0), bot.ZAt(bot.X0), 1.0);
            Assert.Near(zFlat, bot.ZAt(2930), 1e-6);
            // Хажуугийн доод эгнээ (доод нүүрт ойр) нимгэн үзүүрт тасарна.
            BbBarRun lowSide = h.Bars.Where(x => x.Role == BbRunRole.Side).OrderBy(x => x.Z).First();
            Assert.True(lowSide.X0 > flat.Bars.Where(x => x.Role == BbRunRole.Side).OrderBy(x => x.Z).First().X0 + 100, "хажуугийн доод эгнээ тасарна: " + lowSide.X0);
            // Дээд арматурын доош хөл доод нүүрт багтана.
            foreach (BbBarRun t in h.Bars.Where(x => x.Role == BbRunRole.Top))
                Assert.True(t.Z - t.HookStart >= 300 * (1 - t.X0 / 2930.0) + p.Cover - 1, "дээд хөл үзүүрт багтана: " + (t.Z - t.HookStart));
        }

        [Test]
        public static void FlatBeamUnchanged()
        {
            BbBeamPreset p = BbBeamPreset.Company(400);
            BbBeamRebar a = BbBeamRebarPlan.Plan(Cantilever(false), p);
            Assert.False(a.Bars.Any(x => x.Path != null), "хавтгайд зам алга");
        }
    }
}
