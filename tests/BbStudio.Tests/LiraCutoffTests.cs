using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>2026-11-26 (2-р шат): нэмэлт арматурын уртыг LIRA-ийн огтлол бүрийн As-аар (онолын тасрах цэг + анкерлах).</summary>
    public static class LiraCutoffTests
    {
        // Хоёр алгасал: тулгуур 0..400, 6400..6800, 12800..13200 (алгасал 6000).  Дээд As нь дунд тулгуурын нүүрт 20 см², нүүрээс 1500 мм-т 8 см² хүртэл
        // шугамаар буурна; доод As нь алгаслын голд 15 см², нүүрээс 1000-д 6 см².
        static List<BbLiraBeamHit> Hits()
        {
            Func<double, double, double, double, double[]> lin = (a0, v0, a1, v1) => Enumerable.Range(0, 11).Select(i => v0 + (v1 - v0) * i / 10.0).ToArray();
            return new List<BbLiraBeamHit>
            {
                // Алгасал 1 (400..6400): 5 хэсэг 1200 мм; доод нь голд их, дээд нь баруун нүүр рүү өснө.
                new BbLiraBeamHit { X0 = 400, X1 = 3400, SecBottom = lin(400, 6, 3400, 15), SecTop = lin(400, 4, 3400, 4), AsBottom = 15, AsTop = 4 },
                new BbLiraBeamHit { X0 = 3400, X1 = 4900, SecBottom = lin(3400, 15, 4900, 6), SecTop = lin(3400, 4, 4900, 8), AsBottom = 15, AsTop = 8 },
                new BbLiraBeamHit { X0 = 4900, X1 = 6400, SecBottom = lin(4900, 6, 6400, 2), SecTop = lin(4900, 8, 6400, 20), AsBottom = 6, AsTop = 20 },
                new BbLiraBeamHit { X0 = 6800, X1 = 8300, SecBottom = lin(6800, 2, 8300, 6), SecTop = lin(6800, 20, 8300, 8), AsBottom = 6, AsTop = 20 },
            };
        }

        [Test]
        public static void TopExtentFromSectionsPlusAnchorage()
        {
            var f = new BbLiraBeamFill();
            f.AsTopBySupport[1] = 2000;   // мм²
            f.AsBottomBySpan[0] = 1500;
            var sup = new List<double[]> { new double[] { 0, 400 }, new double[] { 6400, 6800 }, new double[] { 12800, 13200 } };
            // Үндсэн дээд 4Ø20 = 1257 мм² → 12.57 см²: нүүрээс (20 − 12.57) / 12 × 1500 ≈ 929 мм-т тасарна; + анкерлах 820 → 1749 → 1750.
            BbLiraTask.AddFromAs(f, new BbBarSpec(4, 20), new BbBarSpec(4, 20), 300, Hits(), sup, d => 820);
            Assert.True(f.AddTopAtSupport.ContainsKey(1), "нэмэлт дээд");
            double[] e = f.AddTopExt[1];
            Assert.Near(1750, e[0], 1e-6);
            Assert.Near(1750, e[1], 1e-6);
            // Доод: 12.57 см²-аас их нь 400 + (12.57 − 6) / 9 × 3000 ≈ 2590 … 3400 + (15 − 12.57) / 9 × 1500 ≈ 3805; ±820 → тасрах зай нүүрээс 50-аар доош.
            double[] c = f.AddBottomCut[0];
            Assert.True(c[0] >= 1300 && c[0] <= 1400, "зүүн тасрах " + c[0]);
            Assert.True(c[1] >= 1750 && c[1] <= 1800, "баруун тасрах " + c[1]);
        }

        [Test]
        public static void FarSupportPeakAndSupportBottomPeakIgnored()
        {
            // Нэг алгасал 400..6400: дээд нь хоёр захад 30, голд 2; доод нь захуудад 25 (сейсмийн), голд 18.  Үндсэн 4Ø20 = 12.57 см².
            double[] top = { 30, 20, 10, 4, 2, 2, 2, 4, 10, 20, 30 }, bot = { 25, 14, 10, 15, 18, 18, 18, 15, 10, 14, 25 };
            var hits = new List<BbLiraBeamHit> { new BbLiraBeamHit { X0 = 400, X1 = 6400, SecTop = top, SecBottom = bot, AsTop = 30, AsBottom = 25 } };
            var sup = new List<double[]> { new double[] { 0, 400 }, new double[] { 6400, 6800 } };
            var f = new BbLiraBeamFill();
            f.AsTopBySupport[0] = 3000; f.AsBottomBySpan[0] = 1800;
            BbLiraTask.AddFromAs(f, new BbBarSpec(4, 20), new BbBarSpec(4, 20), 300, hits, sup, d => 500);
            // Дээд: 20 → 10 хооронд (600 … 1200) 12.57 = 600 + (20 − 12.57)/10 × 600 ≈ 1046 мм-т тасарна → + 500 = 1546 → 1550 (эсрэг тулгуур хүртэл биш).
            Assert.Near(1550, f.AddTopExt[0][1], 1e-6);
            // Доод: голын 18 > 12.57 нь 600 · 2 + (15 − 12.57) … — тулгуурын 25-аас үл хамааран алгаслын голд; тасрах зай > 0.
            double[] c = f.AddBottomCut[0];
            Assert.True(c[0] > 500 && c[1] > 500, "доод нэмэлт тулгуур хүртэл биш: " + c[0] + "/" + c[1]);
        }

        [Test]
        public static void PlanUsesLiraLengths()
        {
            var beam = new BbBeamInput { Length = 13200, B = 300, H = 600, Supports = new List<BbSupport> { new BbSupport(0, 400), new BbSupport(6400, 6800), new BbSupport(12800, 13200) } };
            BbBeamPreset p = BbBeamPreset.Company(300);
            p.AddTopBySupport = new BbBarSpec?[] { null, new BbBarSpec(2, 20), null };
            p.AddBottomBySpan = new BbBarSpec?[] { new BbBarSpec(2, 20), null };
            BbBeamRebar r0 = BbBeamRebarPlan.Plan(beam, p);
            p.AddTopExtBySupport = new[] { null, new double[] { 1750, 1750 }, null };
            p.AddBottomCutBySpan = new[] { new double[] { 1350, 1800 }, null };
            BbBeamRebar r1 = BbBeamRebarPlan.Plan(beam, p);
            BbBarRun t0 = r0.Bars.First(b => b.Role == BbRunRole.AddTop), t1 = r1.Bars.First(b => b.Role == BbRunRole.AddTop);
            Assert.Near(6400 - 1750, t1.X0, 1e-6);
            Assert.Near(6800 + 1750, t1.X1, 1e-6);
            // Дүрмээр 0.25·l = 1500; As-аар 1750 — онолын цэг + анкерлах нь дүрмээс урт (дүрэм хүрэлцэхгүй байсан).
            Assert.Near(6400 - 1500, t0.X0, 1e-6);
            BbBarRun b1 = r1.Bars.First(b => b.Role == BbRunRole.AddBottom);
            Assert.Near(400 + 1350, b1.X0, 1e-6);
            Assert.Near(6400 - 1800, b1.X1, 1e-6);
        }

        [Test]
        public static void SpanRowKeepsLengths()
        {
            var s = new BbSpanRow { Index = 1, AddTop = "2Ø20", TopExtL = 1750, TopExtR = 1600, BotCutL = 0 };
            BbSpanRow b = BbSpanRow.FromJson(BbJson.Parse(BbJson.Write(s.ToJson())));
            Assert.Near(1750, b.TopExtL, 1e-9);
            Assert.Near(1600, b.TopExtR, 1e-9);
            Assert.Near(0, b.BotCutL, 1e-9);
            Assert.Near(-1, b.BotCutR, 1e-9);
            Assert.Near(-1, new BbSpanRow().TopExtL, 1e-9);
            Assert.False(new BbSpanRow().ToJson().ContainsKey("len"), "урт байхгүй бол бичихгүй");
        }
    }
}
