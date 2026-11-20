using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class BreakGeneralTests
    {
        private static List<BbBreakSpot> Run(List<double[]> horiz, List<double[]> vert)
        {
            return BbBreakPlan.GeneralSpots(0, 10, 0, 20, horiz, vert, 0.1, 0.1, 0.01, 0.05, 0.02);
        }

        [Test]
        public static void ColumnElevationGetsTopBottomOnColumnAndSidesOnBeamPlusSlab()
        {
            // Crop 0..10 × 0..20.  Багана x 4..6, crop-оос дээш, доош гарна; дамнуруу y 15..17 + хучилт y 17..17.2 хоёр тийш гарна.
            var horiz = new List<double[]> { new double[] { -5, 15, 15, 17 }, new double[] { -5, 15, 17, 17.2 } };
            var vert = new List<double[]> { new double[] { 4, 6, -5, 25 } };
            List<BbBreakSpot> s = Run(horiz, vert);
            Assert.Eq(1, s.Count(x => x.Top), "дээд");
            Assert.Eq(1, s.Count(x => x.Bottom), "доод");
            BbBreakSpot left = s.Single(x => !x.Horizontal && !x.Right);
            Assert.Near(16.1, left.Y, 1e-9, "дамнуруу + хучилт = нэг break line");
            Assert.Near(1.1, left.Half, 1e-9);
            Assert.Eq(1, s.Count(x => !x.Horizontal && x.Right), "баруун");
            Assert.Near(5, s.Single(x => x.Top).X, 1e-9);
        }

        [Test]
        public static void WallBehindColumnDoesNotSwallowBeamBreaks()
        {
            // GATEWAY C Б-1 /-9.20 ÷ -4.50/: ард нь ЦХ-1 хана хоёр хажуу ирмэгийг бүтэн өндрөөр дайрна — дамнуруу + хучилтын break line тусдаа үлдэнэ.
            var horiz = new List<double[]> { new double[] { -5, 15, 15, 17 } };
            var vert = new List<double[]> { new double[] { -5, 15, -5, 25 }, new double[] { 4, 6, -5, 25 } };
            List<BbBreakSpot> s = Run(horiz, vert);
            BbBreakSpot left = s.Single(x => !x.Horizontal && !x.Right);
            Assert.Near(16, left.Y, 1e-9, "дамнурууны голд, ханын бүтэн өндөр биш");
            Assert.Near(1, left.Half, 1e-9);
        }

        [Test]
        public static void ElementAboveOrBelowCropGetsNoBreak()
        {
            // GATEWAY C Б-9 /13.50 ÷ 18.00/: crop-оос дээгүүр (y 20.2..20.4) ба доогуур гарсан дамнуруу — crop-ын гадна break line тавьж байв.
            var horiz = new List<double[]> { new double[] { -5, 15, 20.2, 20.4 }, new double[] { -5, 15, -0.5, -0.1 } };
            Assert.Eq(0, Run(horiz, new List<double[]>()).Count);
        }

        [Test]
        public static void ElementInsideCropGetsNoBreak()
        {
            var box = new List<double[]> { new double[] { 2, 8, 2, 18 } };
            Assert.Eq(0, Run(box, box).Count);
        }
    }
}
