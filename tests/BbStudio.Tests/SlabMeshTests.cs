using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>Рам-холбоост системийн хучилтын тор (GATEWAY A-ийн хэв маяг) — <see cref="BbSlabMeshPlan"/>.</summary>
    public static class SlabMeshTests
    {
        static BbSlabInput Poly(params double[] xy)
        {
            var p = new BbSlabInput();
            var l = new List<double[]>();
            for (int i = 0; i + 1 < xy.Length; i += 2) l.Add(new[] { xy[i], xy[i + 1] });
            p.Loops.Add(l);
            return p;
        }

        static BbSlabSupport Beam(double x0, double y0, double x1, double y1, double w = 400, bool main = true)
        {
            return new BbSlabSupport { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, W = w, Main = main };
        }

        [Test]
        public static void RectangleWithoutSupportsFourPlainSets()
        {
            BbSlabRebar r = BbSlabMeshPlan.Plan(Poly(0, 0, 6000, 0, 6000, 4000, 0, 4000), new List<BbSlabSupport>(), 800);
            Assert.Eq(4, r.Sets.Count);
            Assert.True(r.Sets.All(s => !s.Varying));
            BbSlabBarSet bx = r.Sets.Single(s => !s.Top && s.AlongX);
            Assert.Near(25, bx.A0, 1e-9);
            Assert.Near(5975, bx.A1, 1e-9);
            Assert.Eq(20, bx.Count);
            // Дээд үе хоёр үзүүртээ хөлтэй: 160 − 15 − 15 − 12 = 118 → 120.
            BbSlabBarSet tx = r.Sets.Single(s => s.Top && s.AlongX);
            Assert.Near(120, tx.Leg0, 1e-9);
            Assert.Near(120, tx.Leg1, 1e-9);
            Assert.True(r.Sets.Where(s => !s.Top).All(s => s.Leg0 == 0 && s.Leg1 == 0));
        }

        [Test]
        public static void LapsSitOnMainSupportsWhenBarsExceedStock()
        {
            // 18 м × 4 м, x = 9000 дээр хөндлөн үндсэн дамнуруу: X саваа 2 хэсэг, зөрүүлэг 800 дамнурууны тэнхлэгт төвлөрнө.
            var sup = new List<BbSlabSupport> { Beam(9000, -500, 9000, 4500) };
            BbSlabRebar r = BbSlabMeshPlan.Plan(Poly(0, 0, 18000, 0, 18000, 4000, 0, 4000), sup, 800);
            List<BbSlabBarSet> bx = r.Sets.Where(s => !s.Top && s.AlongX).OrderBy(s => s.A0).ToList();
            Assert.Eq(2, bx.Count);
            Assert.Near(9400, bx[0].A1, 1e-9);
            Assert.Near(8600, bx[1].A0, 1e-9);
            Assert.True(bx.All(s => s.A1 - s.A0 <= 11700));
        }

        [Test]
        public static void ParallelBeamAxisSplitsTheSets()
        {
            // y = 2000 дээр саваатай зэрэгцээ (X чигийн) үндсэн дамнуруу: ижил урттай зэргэлдээ олонлогууд дамнуруу дамжин нэг олонлог
            // (хэрэглэгчийн 2026-11-18-ны гар засвар: 80 саваатай нэг олонлог үндсэн дамнуруу дээгүүр).
            var sup = new List<BbSlabSupport> { Beam(-500, 2000, 6500, 2000, 300) };
            BbSlabRebar r = BbSlabMeshPlan.Plan(Poly(0, 0, 6000, 0, 6000, 4000, 0, 4000), sup, 800);
            Assert.Eq(1, r.Sets.Count(s => !s.Top && s.AlongX));
            Assert.Eq(1, r.Sets.Count(s => !s.Top && !s.AlongX));
            // Туслах дамнуруун дээгүүр олонлог тасрахгүй (хэрэглэгч 2026-11-18: «хэт олон арматур үүсч байна»).
            sup = new List<BbSlabSupport> { Beam(-500, 2000, 6500, 2000, 300, false) };
            r = BbSlabMeshPlan.Plan(Poly(0, 0, 6000, 0, 6000, 4000, 0, 4000), sup, 800);
            Assert.Eq(1, r.Sets.Count(s => !s.Top && s.AlongX));
        }

        [Test]
        public static void TinySetJoinsItsNeighbour()
        {
            // 6 × 4 м, баруун дээд буланд 300 × 500 мм ховил: дээд 2 мөр 300 мм богино.  Тусдаа 2 саваатай олонлог болохгүй — хажуугийн
            // (богино биш) олонлогт багтахгүй тул богино нь үлдэхгүй, харин урт олонлогийн саваа тэнд бетоноос гарах учир нэгдэхгүй;
            // эсрэгээр, ховил ЗҮҮН тийш 300 мм илүү гарсан (саваа уртсах) бол хажуугийн богино саваагаар орлуулна.
            BbSlabRebar r = BbSlabMeshPlan.Plan(Poly(0, 0, 6000, 0, 6000, 3500, 6300, 3500, 6300, 4000, 0, 4000), new List<BbSlabSupport>(), 800);
            List<BbSlabBarSet> bx = r.Sets.Where(s => !s.Top && s.AlongX).ToList();
            Assert.Eq(1, bx.Count);
            Assert.Eq(20, bx[0].Count);
            Assert.Near(5975, bx[0].A1, 1e-9);
        }

        [Test]
        public static void TopLapsSitAtMidBayNotOnTheBeam()
        {
            // 24 м × 4 м, x = 8000, 16000 дээр үндсэн дамнуруу, 4000 / 12000 / 20000 дээр туслах.  Доод үеийн зөрүүлэг дамнурууны тэнхлэгт,
            // дээд үеийнх зэргэлдээ хоёр дамнурууны дунд (2000, 6000, 10000 …) — аль ч дамнуруун дээр биш.
            var sup = new List<BbSlabSupport>
            {
                Beam(0, -500, 0, 4500), Beam(8000, -500, 8000, 4500), Beam(16000, -500, 16000, 4500), Beam(24000, -500, 24000, 4500),
                Beam(4000, -500, 4000, 4500, 300, false), Beam(12000, -500, 12000, 4500, 300, false), Beam(20000, -500, 20000, 4500, 300, false),
            };
            BbSlabRebar r = BbSlabMeshPlan.Plan(Poly(0, 0, 24000, 0, 24000, 4000, 0, 4000), sup, 800);
            List<BbSlabBarSet> tx = r.Sets.Where(s => s.Top && s.AlongX).OrderBy(s => s.A0).ToList();
            Assert.True(tx.Count >= 3);
            for (int i = 0; i + 1 < tx.Count; i++)
            {
                double c = (tx[i].A1 + tx[i + 1].A0) / 2;
                Assert.Near(800, tx[i].A1 - tx[i + 1].A0, 1e-9);
                Assert.Near(2000, c % 4000, 1e-9);
            }
            List<BbSlabBarSet> bx = r.Sets.Where(s => !s.Top && s.AlongX).OrderBy(s => s.A0).ToList();
            for (int i = 0; i + 1 < bx.Count; i++) Assert.Near(0, ((bx[i].A1 + bx[i + 1].A0) / 2) % 8000, 1e-9);
        }

        [Test]
        public static void ArcEdgeGivesOneVaryingSetWithPerBarEnds()
        {
            // Баруун ирмэг нум (x = 6000 + 800·sin): нумын хэрчмүүд гурав дахь утгаар тэмдэглэгдэнэ.  X саваа нэг хувьсах олонлог, үзүүр саваа бүрд өөр.
            var p = new BbSlabInput();
            var l = new List<double[]> { new[] { 0.0, 0 }, new[] { 6000.0, 0 } };
            for (int i = 0; i < 16; i++) { double y = 4000.0 * i / 16; l.Add(new[] { 6000 + 800 * Math.Sin(Math.PI * y / 4000), y, 1.0 }); }
            l.Add(new[] { 6000.0, 4000 }); l.Add(new[] { 0.0, 4000 });
            p.Loops.Add(l);
            BbSlabRebar r = BbSlabMeshPlan.Plan(p, new List<BbSlabSupport>(), 800);
            BbSlabBarSet bx = r.Sets.Single(s => !s.Top && s.AlongX);
            Assert.True(bx.Varying && bx.Vary1 && !bx.Vary0);
            Assert.True(bx.E1 != null && bx.E1.Length == bx.Count);
            Assert.True(bx.E1.Max() - bx.E1.Min() > 500);
            Assert.Near(bx.A1, bx.E1[0], 1e-9);
        }

        [Test]
        public static void SkewEdgeGivesOneVaryingSet()
        {
            // Баруун ирмэг ташуу: x = 6000 (y = 0) → 6800 (y = 4000).  X саваа нэг олонлог, төгсгөл нь саваа бүрд 200 × 800 / 4000 = 40 мм-ээр уртсана.
            BbSlabRebar r = BbSlabMeshPlan.Plan(Poly(0, 0, 6000, 0, 6800, 4000, 0, 4000), new List<BbSlabSupport>(), 800);
            BbSlabBarSet bx = r.Sets.Single(s => !s.Top && s.AlongX);
            Assert.True(bx.Varying);
            Assert.Near(0, bx.D0, 1e-6);
            Assert.Near(40, bx.D1, 1e-6);
            Assert.Eq(20, bx.Count);
            // Y саваа: ташуу ирмэгийн доорх 800 мм зурваст саваа бүр 1000 мм-ээр өөрчлөгдөнө — тусдаа хувьсах олонлог.
            Assert.True(r.Sets.Any(s => !s.Top && !s.AlongX && s.Varying));
            Assert.True(r.Sets.Any(s => !s.Top && !s.AlongX && !s.Varying));
        }

        [Test]
        public static void OpeningInterruptsBars()
        {
            BbSlabInput p = Poly(0, 0, 8000, 0, 8000, 6000, 0, 6000);
            p.Loops.Add(new List<double[]> { new[] { 3000.0, 2000 }, new[] { 5000.0, 2000 }, new[] { 5000.0, 4000 }, new[] { 3000.0, 4000 } });
            BbSlabRebar r = BbSlabMeshPlan.Plan(p, new List<BbSlabSupport>(), 800);
            // Нүхний өндөрт X саваа хоёр хэсэг (нүхний хоёр тал), бусад нь бүтэн.
            List<BbSlabBarSet> bx = r.Sets.Where(s => !s.Top && s.AlongX).ToList();
            Assert.True(bx.Any(s => Math.Abs(s.A1 - 2975) < 1));
            Assert.True(bx.Any(s => Math.Abs(s.A0 - 5025) < 1));
            Assert.True(bx.Any(s => Math.Abs(s.A0 - 25) < 1 && Math.Abs(s.A1 - 7975) < 1));
        }

        [Test]
        public static void EmbedMeasuresAlongTheBarThroughASkewBeam()
        {
            // 400 өргөн, 45° ташуу дамнуруу: тэнхлэгээс 30 мм наана байгаа ирмэгийн цэгээс X чигт цаад нүүр хүртэл 30 + 200 / sin45 ≈ 313.
            var sup = new List<BbSlabSupport> { Beam(0, 0, 10000, 10000, 400) };
            double e = BbSlabMeshPlan.Embed(sup, true, 5000 - 30, 5000, +1);
            Assert.Near(313, e, 3);
            Assert.Near(0, BbSlabMeshPlan.Embed(sup, true, 9000, 5000, +1), 1e-9);
        }

        /// <summary>Хэрэглэгч 2026-11-19: ташуу консолийн зурваст (захын хоёр зэрэгцээ ташуу дамнуруу) тор дамнурууны чигээр — бүсэд хувьсах олонлог үүсэхгүй.</summary>
        [Test]
        public static void SkewCantileverStripGetsARotatedZone()
        {
            // Ташуу зурвас: хоёр урт ирмэг (0,0)-(1000,10000) ба (3000,0)-(4000,10000), ирмэг бүрд дамнуруу.
            BbSlabInput p = Poly(0, 0, 3000, 0, 4000, 10000, 1000, 10000);
            var sup = new List<BbSlabSupport> { Beam(0, 0, 1000, 10000, 300), Beam(3000, 0, 4000, 10000, 300) };
            List<BbSlabSkewZone> zones = BbSlabSkew.Zones(p.Loops[0], sup);
            Assert.True(zones.Count == 1, "нэг бүс: " + zones.Count);
            BbSlabSkewZone z = zones[0];
            Assert.True(Math.Abs(z.AngleDeg + 5.71) < 0.05, "өнцөг " + z.AngleDeg);
            double[] back = z.ToWorld(z.ToLocal(1234, 5678)[0], z.ToLocal(1234, 5678)[1]);
            Assert.True(Math.Abs(back[0] - 1234) < 1e-6 && Math.Abs(back[1] - 5678) < 1e-6, "local ↔ дэлхий");
            // Local координатад урт ирмэгүүд local Y-тэй зэрэгцээ → дамнуруутай зэрэгцээ саваа бүгд ижил урттай биш ч хөндлөн саваа тогтмол урттай.
            var pz = new BbSlabInput { OuterAlongX = true };
            pz.Loops.Add(z.Local);
            var sz = sup.Select(s => { double[] a = z.ToLocal(s.X0, s.Y0), b = z.ToLocal(s.X1, s.Y1); return new BbSlabSupport { X0 = a[0], Y0 = a[1], X1 = b[0], Y1 = b[1], W = s.W, Main = s.Main }; }).ToList();
            BbSlabRebar zr = BbSlabMeshPlan.Plan(pz, sz, 800);
            var across = zr.Sets.Where(s => s.AlongX && !s.Top).ToList();
            Assert.True(across.Count > 0 && across.Sum(s => s.Count) >= 40, "хөндлөн саваа: " + across.Sum(s => s.Count));
            Assert.True(across.OrderByDescending(s => s.Count).First().Count >= 40 && !across.OrderByDescending(s => s.Count).First().Varying, "хөндлөн саваа нэг тогтмол олонлог");
            // Тэнхлэгийн чигийн тэгш өнцөгт: бүс үүсэхгүй.
            BbSlabInput q = Poly(0, 0, 3000, 0, 3000, 10000, 0, 10000);
            Assert.True(BbSlabSkew.Zones(q.Loops[0], new List<BbSlabSupport> { Beam(0, 0, 0, 10000, 300), Beam(3000, 0, 3000, 10000, 300) }).Count == 0, "тэгш хучилтад бүсгүй");
            // Дотор талын ташуу дамнуруу (захаар яваагүй) хос болохгүй.
            BbSlabInput w = Poly(-5000, 0, 9000, 0, 9000, 10000, -5000, 10000);
            Assert.True(BbSlabSkew.Zones(w.Loops[0], sup).Count == 0, "дотор талын ташуу дамнуруунд бүсгүй");
            // Хувьсах олонлогийг шаталсан болгох: 10 саваа, үзүүр саваа бүрд 100 мм шилжинэ → 150 мм-ийн хүлцлээр 2 саваатай 5 олонлог.
            var vs = new BbSlabBarSet { AlongX = true, A0 = 0, A1 = 5000, D1 = 100, Count = 10, Step = 200, Across0 = 0 };
            List<BbSlabBarSet> st = BbSlabSkew.Stepped(vs, 150);
            Assert.True(st.Count == 5 && st.All(s => s.Count == 2 && !s.Varying) && st[0].A1 == 5000 && st[4].A1 == 5800, "шаталсан: " + st.Count);
        }
    }
}
