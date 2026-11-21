using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>Хучилтын нээлхийн хүчитгэл (B блок: Ø16, тал бүрд 3 ш, а=50, булангаас 700 гаргана).</summary>
    public static class SlabOpeningTests
    {
        static List<double[]> Rect(double x0, double y0, double x1, double y1)
        {
            return new List<double[]> { new[] { x0, y0 }, new[] { x1, y0 }, new[] { x1, y1 }, new[] { x0, y1 } };
        }

        [Test]
        public static void FourSidesThreeBarsExtended700()
        {
            var sets = BbSlabOpeningPlan.Plan(Rect(0, 0, 8000, 6000), new List<List<double[]>> { Rect(3000, 2000, 3600, 2800) }, new BbSlabOpeningPreset());
            Assert.Eq(4, sets.Count);
            Assert.True(sets.All(s => s.Count == 3 && s.Step == 50), "3 ш а=50");
            // Хэвтээ тал 600 → урт 600 + 2 × 700 = 2000 (инженерийн түгээмэл урт); босоо тал 800 → 2200.
            Assert.Eq(2, sets.Count(s => s.AlongX && s.Length == 2000));
            Assert.Eq(2, sets.Count(s => !s.AlongX && s.Length == 2200));
            // Эхний саваа ирмэгээс 50, гадагш тархана.
            BbSlabOpeningSet low = sets.First(s => s.AlongX && s.NY < 0);
            Assert.Eq(1950.0, low.Y0); Assert.Eq(2300.0, low.X0); Assert.Eq(4300.0, low.X1);
        }

        [Test]
        public static void ClipsAtSlabEdgeAndNeighbourOpening()
        {
            // Нээлхий хучилтын зүүн ирмэгээс 300: хэвтээ саваа ирмэг дээр (cover 25) тасарна; зүүн талын босоо саваа 3 биш 3 (50, 100, 150 < 300) багтана.
            var sets = BbSlabOpeningPlan.Plan(Rect(0, 0, 8000, 6000), new List<List<double[]>> { Rect(300, 2000, 900, 2800) }, new BbSlabOpeningPreset());
            BbSlabOpeningSet h = sets.First(s => s.AlongX);
            Assert.Eq(25.0, h.X0); Assert.Eq(1600.0, h.X1);
            // Ирмэгээс 120-д: зүүн талд 2 саваа л багтана (50, 100), гурав дахь нь (150) хучилтын гадна.
            sets = BbSlabOpeningPlan.Plan(Rect(0, 0, 8000, 6000), new List<List<double[]>> { Rect(120, 2000, 720, 2800) }, new BbSlabOpeningPreset());
            Assert.Eq(2, sets.First(s => !s.AlongX && s.NX < 0).Count);
            // Хоёр нээлхий зэрэгцээ, 400 зайтай: хоорондын саваа нөгөө нээлхийд орохгүй.
            var two = new List<List<double[]>> { Rect(3000, 2000, 3600, 2800), Rect(4000, 2000, 4600, 2800) };
            sets = BbSlabOpeningPlan.Plan(Rect(0, 0, 8000, 6000), two, new BbSlabOpeningPreset());
            foreach (BbSlabOpeningSet s in sets.Where(s => s.AlongX))
                for (int k = 0; k < s.Count; k++)
                {
                    double y = s.Y0 + s.NY * k * s.Step;
                    Assert.True(!(y > 2000 && y < 2800) || s.X1 <= 4000 || s.X0 >= 3600, "нээлхий дайрсан");
                }
            // Жижиг нүх (хоолойн) хүчитгэхгүй.
            Assert.Eq(0, BbSlabOpeningPlan.Plan(Rect(0, 0, 8000, 6000), new List<List<double[]>> { Rect(1000, 1000, 1150, 1150) }, new BbSlabOpeningPreset()).Count);
        }

        [Test]
        public static void NotchAtWallFaceGetsThreeSides()
        {
            // B блок +8.00: хавтангийн ирмэг (хананы нүүр) x = 3000 дээр 225 x 600 ховил — гурван тал нь хавтанд, дөрөв дэх нь хананы нүүр.
            var loop = new List<double[]> { new[] { 0.0, 0 }, new[] { 3000.0, 0 }, new[] { 3000.0, 2000 }, new[] { 2775.0, 2000 }, new[] { 2775.0, 2600 }, new[] { 3000.0, 2600 }, new[] { 3000.0, 6000 }, new[] { 0.0, 6000 } };
            var notches = BbSlabOpeningPlan.Notches(loop);
            Assert.Eq(1, notches.Count);
            var sets = BbSlabOpeningPlan.Plan(loop, new List<List<double[]>>(), new BbSlabOpeningPreset(), null, notches[0]);
            Assert.Eq(3, sets.Count);
            Assert.True(sets.All(x => x.X0 >= 25 - 1e-6 && x.X1 <= 2975 + 1e-6), "хавтанд багтсан");
            Assert.Eq(1, sets.Count(x => !x.AlongX && x.X0 == 2725));
        }
    }
}
