using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class SlabRebarTests
    {
        static BbSlabInput Rect(double w, double h)
        {
            var p = new BbSlabInput();
            p.Loops.Add(new List<double[]> { new[] { 0.0, 0 }, new[] { w, 0 }, new[] { w, h }, new[] { 0.0, h } });
            return p;
        }

        [Test]
        public static void SmallSlabFourSetsNoLaps()
        {
            BbSlabRebar r = BbSlabRebarPlan.Plan(Rect(6000, 4000));
            Assert.Eq(4, r.Sets.Count);
            // Богино тал (Y) дагуух саваа гадна давхаргад: доод z = 15 + 6.
            BbSlabBarSet by = r.Sets.Single(s => !s.Top && !s.AlongX), bx = r.Sets.Single(s => !s.Top && s.AlongX);
            Assert.Near(21, by.Z, 1e-9);
            Assert.Near(33, bx.Z, 1e-9);
            // Тулгуургүй ирмэг: хажуугийн хамгаалалтын үе 25.
            Assert.Near(25, bx.A0, 1e-9);
            Assert.Near(5975, bx.A1, 1e-9);
            // 200 алхам, ирмэгээс ≥ 50: 4000 → 20 ширхэг, голлуулсан.
            Assert.Eq(20, bx.Count);
            Assert.Near(100, bx.Across0, 1e-9);
            Assert.True(r.Sets.All(s => s.Leg0 == 0 && s.Leg1 == 0));
        }

        [Test]
        public static void SupportedEdgeExtendsAndTopBarsGetLegs()
        {
            BbSlabInput p = Rect(6000, 4000);
            p.EdgeSupport = (x, y, dx, dy) => dx < 0 ? 400 : 0;     // зүүн ирмэгийн цаана 400 өргөн дамнуруу
            BbSlabRebar r = BbSlabRebarPlan.Plan(p);
            BbSlabBarSet bx = r.Sets.Single(s => !s.Top && s.AlongX), tx = r.Sets.Single(s => s.Top && s.AlongX);
            Assert.Near(-360, bx.A0, 1e-9);
            Assert.Near(0, bx.Leg0, 1e-9);
            Assert.Near(-360, tx.A0, 1e-9);
            Assert.Near(240, tx.Leg0, 1e-9);
            Assert.Near(0, tx.Leg1, 1e-9);
        }

        [Test]
        public static void LongRunSplitsWithStaggeredLaps()
        {
            BbSlabRebar r = BbSlabRebarPlan.Plan(Rect(30000, 4000));
            List<BbSlabBarSet> a = r.Sets.Where(s => !s.Top && s.AlongX && Math.Abs(s.Across0 - 100) < 1e-6).OrderBy(s => s.A0).ToList();
            List<BbSlabBarSet> b = r.Sets.Where(s => !s.Top && s.AlongX && Math.Abs(s.Across0 - 300) < 1e-6).OrderBy(s => s.A0).ToList();
            Assert.True(a.Count >= 3 && b.Count >= 3);
            foreach (List<BbSlabBarSet> fam in new[] { a, b })
            {
                Assert.Near(25, fam[0].A0, 1e-6);
                Assert.Near(29975, fam[fam.Count - 1].A1, 1e-6);
                Assert.True(fam.All(s => s.A1 - s.A0 <= 11700 + 1e-6), "савааны урт ≤ 11.7 м");
                Assert.True(fam.All(s => Math.Abs(s.Step - 400) < 1e-9), "А / Б бүл 2 алхмаар");
                for (int i = 0; i + 1 < fam.Count; i++) Assert.Near(600, fam[i].A1 - fam[i + 1].A0, 1e-6, "давхцал 50d");
            }
            Assert.Eq(20, a[0].Count + b[0].Count);
            // Давхцлууд нэг огтлолд таарахгүй.
            foreach (BbSlabBarSet x in a.Skip(1))
                Assert.True(b.Skip(1).All(y => Math.Abs(x.A0 - y.A0) >= 900), "давхцал шилжсэн");
        }

        [Test]
        public static void LShapeSplitsIntoBands()
        {
            var p = new BbSlabInput();
            p.Loops.Add(new List<double[]> { new[] { 0.0, 0 }, new[] { 8000.0, 0 }, new[] { 8000.0, 6000 }, new[] { 4000.0, 6000 }, new[] { 4000.0, 3000 }, new[] { 0.0, 3000 } });
            BbSlabRebar r = BbSlabRebarPlan.Plan(p);
            List<BbSlabBarSet> bx = r.Sets.Where(s => !s.Top && s.AlongX).OrderBy(s => s.Across0).ToList();
            Assert.Eq(2, bx.Count);
            Assert.Near(25, bx[0].A0, 1e-9);        // доод зурвас: бүтэн өргөн
            Assert.Near(4025, bx[1].A0, 1e-9);      // дээд зурвас: 4000-аас
            Assert.Near(7975, bx[1].A1, 1e-9);
        }

        [Test]
        public static void PiecesNeverLeaveUselessStub()
        {
            foreach (double L in new[] { 11800.0, 12350, 22900, 23500, 34000, 50460 })
                foreach (bool rev in new[] { false, true })
                {
                    List<double[]> c = BbSlabRebarPlan.Pieces(L, 11700, 600, 11700, 11700, rev);
                    Assert.Near(0, c[0][0], 1e-6);
                    Assert.Near(L, c[c.Count - 1][1], 1e-6);
                    Assert.True(c.All(q => q[1] - q[0] <= 11700 + 1e-6 && q[1] - q[0] >= 1500), "L=" + L + " rev=" + rev + ": " + string.Join(" ", c.Select(q => q[0] + ".." + q[1])));
                    for (int i = 0; i + 1 < c.Count; i++) Assert.Near(600, c[i][1] - c[i + 1][0], 1e-6);
                }
        }
    }
}
