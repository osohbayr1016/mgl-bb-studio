using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>Архитектурын шат → SFR-Шат марш (<see cref="BbStairPlan"/>).</summary>
    public static class StairPlanTests
    {
        static List<double[]> P(params double[] xy)
        {
            var l = new List<double[]>();
            for (int i = 0; i + 1 < xy.Length; i += 2) l.Add(new[] { xy[i], xy[i + 1] });
            return l;
        }

        /// <summary>U шат (БА V6, #1641849): тавцан 2650 × 1200, марш 1200 — сунгалт тавцангийн зах хүртэл, баруун тийш 1450.</summary>
        [Test]
        public static void UStairLandingCoveredByFirstFlight()
        {
            var r1 = new BbStairRunIn { Key = "r1", Sx = -48442, Sy = 26946, Dx = 1, Dy = 0, PathLen = 2750, Width = 1200, Tread = 250, Risers = 12, BaseZ = -8700, TopZ = -6684 };
            var r2 = new BbStairRunIn { Key = "r2", Sx = -45692, Sy = 25496, Dx = -1, Dy = 0, PathLen = 3000, Width = 1200, Tread = 250, Risers = 13, BaseZ = -6684, TopZ = -4500 };
            var l1 = new BbStairLandingIn { Key = "L1", TopZ = -6684, Poly = P(-45692, 24896, -44492, 24896, -44492, 27546, -45692, 27546) };
            var l2 = new BbStairLandingIn { Key = "L2", TopZ = -4500, Poly = P(-50642, 24896, -48692, 24896, -48692, 27546, -50642, 27546) };
            List<BbStairFlight> f = BbStairPlan.Plan(new[] { r1, r2 }, new[] { l1, l2 });
            Assert.Eq("L1", f[0].LandingKey);
            Assert.True(f[0].LandingCovered);
            Assert.Near(3950, f[0].Length, 1);
            Assert.Near(0, f[0].Left, 1);
            Assert.Near(1450, f[0].Right, 1);
            Assert.Eq("L2", f[1].LandingKey);
            Assert.Near(4950, f[1].Length, 1);
            Assert.Near(1450, f[1].Right, 1, "r2 travels -X, so +Y side is its right");
        }

        /// <summary>Тавцангүй (давхрын хавтан руу гарах) марш = өгсөлтийн тоо × гүн.</summary>
        [Test]
        public static void FlightWithoutLandingIsRisersTimesTread()
        {
            var r = new BbStairRunIn { Key = "r", Sx = 0, Sy = 0, Dx = 0, Dy = 1, PathLen = 2800, Width = 1200, Tread = 280, Risers = 11, BaseZ = 0, TopZ = 1650 };
            BbStairFlight f = BbStairPlan.Plan(new[] { r }, new BbStairLandingIn[0]).Single();
            Assert.Near(3080, f.Length, 0.5);
            Assert.True(f.LandingKey == null);
            Assert.Near(3080, f.Ey, 0.5);
        }

        /// <summary>
        /// Хазгай марш + хазгай тавцан (GATEWAY C): маршийн зурваст багтах хүртэл сунгаж, үлдсэнийг БА-ын хэлбэрээр хавтан
        /// (0.2.0.171-ийн «бүтэн хучих» нь хоосон зай үлдээж байсан — хэрэглэгч 0.2.0.170-ийнхийг сонгосон).
        /// </summary>
        [Test]
        public static void SkewLandingIsPartial()
        {
            double l1 = System.Math.Sqrt(727.0 * 727 + 4177.0 * 4177);
            var r = new BbStairRunIn { Key = "r1", Sx = 69623, Sy = -34939, Dx = 727 / l1, Dy = -4177 / l1, PathLen = 2800, Width = 1316, Tread = 280, Risers = 11, BaseZ = 25250, TopZ = 26900 };
            var l = new BbStairLandingIn { Key = "L1", TopZ = 26900, Poly = P(69455, -37811, 70751, -37585, 70998, -37585, 70998, -39032, 69161, -39032, 69161, -37832) };
            BbStairFlight f = BbStairPlan.Plan(new[] { r }, new[] { l }).Single();
            Assert.Eq("L1", f.LandingKey);
            Assert.False(f.LandingCovered);
            Assert.True(f.Length > 3900 && f.Length < 4240, "length " + f.Length);
        }

        /// <summary>Тэгш өнцөгтөөс хэт өөр (гурвалжин) тавцан — илүүдэл их тул хучихгүй, хавтангаар нөхнө.</summary>
        [Test]
        public static void TriangularLandingFallsBackToFloor()
        {
            var r = new BbStairRunIn { Key = "r", Sx = 0, Sy = 0, Dx = 1, Dy = 0, PathLen = 2750, Width = 1200, Tread = 250, Risers = 12, BaseZ = 0, TopZ = 2016 };
            var l = new BbStairLandingIn { Key = "L", TopZ = 2016, Poly = P(2750, -600, 4750, -600, 2750, 1400) };
            BbStairFlight f = BbStairPlan.Plan(new[] { r }, new[] { l }).Single();
            Assert.Eq("L", f.LandingKey);
            Assert.False(f.LandingCovered);
        }

        /// <summary>GATEWAY C БА: сүүлийн гишгүүрийн доогуур 329 мм орж эхэлдэг давхрын тавцан маршид хамаарахгүй — БА-ын хэлбэрээр бүтэн хавтан (0.2.0.170).</summary>
        [Test]
        public static void LandingStartingUnderLastTreadStaysAFloor()
        {
            var r = new BbStairRunIn { Key = "r3", Sx = 67857, Sy = -37772, Dx = 0, Dy = 1, PathLen = 3080, Width = 1200, Tread = 280, Risers = 12, BaseZ = 2500, TopZ = 4500 };
            var l = new BbStairLandingIn { Key = "L3", TopZ = 4500, Poly = P(67257, -35021, 70049, -35021, 70049, -33482, 67257, -33482) };
            BbStairFlight f = BbStairPlan.Plan(new[] { r }, new[] { l }).Single();
            Assert.True(f.LandingKey == null);
            Assert.Near(3360, f.Length, 1);
        }

        /// <summary>Өндөр нь таарахгүй тавцан хамаарахгүй.</summary>
        [Test]
        public static void LandingAtOtherHeightIgnored()
        {
            var r = new BbStairRunIn { Key = "r", Sx = 0, Sy = 0, Dx = 1, Dy = 0, PathLen = 2750, Width = 1200, Tread = 250, Risers = 12, BaseZ = 0, TopZ = 2016 };
            var l = new BbStairLandingIn { Key = "L", TopZ = 2200, Poly = P(2750, -600, 4000, -600, 4000, 600, 2750, 600) };
            BbStairFlight f = BbStairPlan.Plan(new[] { r }, new[] { l }).Single();
            Assert.True(f.LandingKey == null);
        }
    }
}
