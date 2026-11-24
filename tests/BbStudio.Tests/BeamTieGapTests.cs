using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>ModPlus-аас санаа (2026-11-24): S / гурвалжин хомут, савааны зай тус бүр — анхдагч өөрчлөгдөхгүй, сонгох / сурсан үед л.</summary>
    public static class BeamTieGapTests
    {
        static BbBeamInput Company2()
        {
            return new BbBeamInput
            {
                Length = 14500, B = 600, H = 700,
                Supports = new List<BbSupport> { new BbSupport(-600, 600), new BbSupport(6400, 7600), new BbSupport(13900, 15100) },
            };
        }

        [Test]
        public static void DefaultsUnchanged()
        {
            BbBeamRebar r = BbBeamRebarPlan.Plan(Company2(), BbBeamPreset.Company(600));
            Assert.Eq(2, r.StirrupShapes.Count(s => s.Closed));
            Assert.False(r.StirrupShapes.Any(s => s.Pts != null || s.Opposite), "анхдагчид S / гурвалжин алга");
            double[] y = r.Bars.First(b => b.Role == BbRunRole.Bottom).Y;
            for (int i = 2; i < y.Length; i++) Assert.Near(y[1] - y[0], y[i] - y[i - 1], 1e-6);
        }

        [Test]
        public static void OuterSHasOppositeHooksAtCPositions()
        {
            BbBeamPreset p = BbBeamPreset.Company(600);
            p.Layout = BbStirrupLayout.OuterS;
            BbBeamRebar r = BbBeamRebarPlan.Plan(Company2(), p);
            List<BbTieShape> open = r.StirrupShapes.Where(s => !s.Closed).ToList();
            Assert.Eq(2, open.Count);
            Assert.True(open.All(s => s.Opposite), "S");
            Assert.Near(151.5, open[0].X0, 1e-6);   // OuterC-тэй ижил байрлал
            Assert.Near(448.5, open[1].X0, 1e-6);
        }

        [Test]
        public static void OuterTriangleWrapsInnerBottomBarsAndTopMiddle()
        {
            BbBeamPreset p = BbBeamPreset.Company(600);
            p.Layout = BbStirrupLayout.OuterTri;
            BbBeamRebar r = BbBeamRebarPlan.Plan(Company2(), p);
            BbTieShape tri = r.StirrupShapes.Single(s => s.Pts != null);
            Assert.Eq(3, tri.Pts.Count);
            double[] yb = r.Bars.First(b => b.Role == BbRunRole.Bottom).Y.OrderBy(v => v).ToArray();
            int ds = r.StirrupD;
            // Суурь = 2 ба n−1-р ширхгийг гаднаас нь (Ø/2 + хомут/2), орой = төвд.
            Assert.Near(yb[1] - 12.5 - ds / 2.0, tri.Pts[0][0], 1e-6);
            Assert.Near(yb[yb.Length - 2] + 12.5 + ds / 2.0, tri.Pts[1][0], 1e-6);
            Assert.Near(300, tri.Pts[2][0], 1e-6);
            Assert.True(tri.Pts[2][1] > tri.Pts[0][1] + 500, "орой дээд талд");
            Assert.Eq(1, r.StirrupShapes.Count(s => s.Closed && s.Pts == null));   // гадна битүү
        }

        [Test]
        public static void ManualGapsMoveInnerBarsKeepCorners()
        {
            BbBeamPreset p = BbBeamPreset.Company(600);
            double[] even = BbBeamRebarPlan.Plan(Company2(), p).Bars.First(b => b.Role == BbRunRole.Bottom).Y.OrderBy(v => v).ToArray();
            Assert.Eq(6, even.Length);
            double span = even[5] - even[0];   // 495
            p.BottomGaps = new[] { 60.0, 125, 125, 125, 60 };
            BbBeamRebar r = BbBeamRebarPlan.Plan(Company2(), p);
            double[] y = r.Bars.First(b => b.Role == BbRunRole.Bottom).Y.OrderBy(v => v).ToArray();
            Assert.Near(even[0], y[0], 1e-6);
            Assert.Near(even[5], y[5], 1e-6);
            Assert.Near(60 * span / 495, y[1] - y[0], 1e-6);
            Assert.False(r.Warnings.Any(w => w.Contains("савааны зай")), "нийлбэр таарсан — анхааруулгагүй");
            // Тоо таарахгүй бол жигд + анхааруулга.
            p.BottomGaps = new[] { 100.0, 100 };
            r = BbBeamRebarPlan.Plan(Company2(), p);
            y = r.Bars.First(b => b.Role == BbRunRole.Bottom).Y.OrderBy(v => v).ToArray();
            Assert.Near(even[1], y[1], 1e-6);
            Assert.True(r.Warnings.Any(w => w.Contains("савааны зай")), "анхааруулга");
        }

        [Test]
        public static void GapSumMismatchScalesAndWarns()
        {
            double[] even = { 50, 150, 250, 350 };
            var r = new BbBeamRebar();
            double[] y = BbBeamRebarPlan.WithGaps(even, new[] { 50.0, 100, 50 }, null, "Доод", r);   // нийлбэр 200 ≠ 300
            Assert.Near(50, y[0], 1e-9);
            Assert.Near(125, y[1], 1e-9);
            Assert.Near(275, y[2], 1e-9);
            Assert.Near(350, y[3], 1e-9);
            Assert.True(r.Warnings.Count == 1, "нийлбэрийн анхааруулга");
            // Сурсан харьцаа — анхааруулгагүй.
            r = new BbBeamRebar();
            y = BbBeamRebarPlan.WithGaps(even, null, new Dictionary<int, double[]> { { 4, new[] { 0.25, 0.5, 0.25 } } }, "Доод", r);
            Assert.Near(125, y[1], 1e-9);
            Assert.Eq(0, r.Warnings.Count);
        }

        [Test]
        public static void SideGapsSetRows()
        {
            BbBeamPreset p = BbBeamPreset.Company(600);
            p.SideD = 12; p.SideMinH = 0;
            p.SideGaps = new[] { 200.0, 200, 200 };
            BbBeamRebar r = BbBeamRebarPlan.Plan(Company2(), p);
            Assert.Eq(2, r.TieZ.Length);
            double zTop = r.Bars.First(b => b.Role == BbRunRole.Top).Z, zBot = r.Bars.First(b => b.Role == BbRunRole.Bottom).Z;
            double k = (zTop - zBot) / 600;
            Assert.Near(zTop - 200 * k, r.TieZ[0], 0.11);
            Assert.Near(zTop - 400 * k, r.TieZ[1], 0.11);
        }

        [Test]
        public static void BookParsesGapsAndKeepsThem()
        {
            Assert.Eq(3, BbRebarRow.ParseGaps("3x100", out bool ok).Length);
            Assert.True(ok, "ok");
            Assert.Eq(null, BbRebarRow.ParseGaps("", out ok));
            BbRebarRow.ParseGaps("60 abc", out ok);
            Assert.False(ok, "буруу");
            var book = new BbRebarBook();
            BbRebarRow row = book.Row("ДН-1");
            row.BottomGaps = "60, 125 125 125;60";
            row.Layout = "OuterTri";
            var err = new List<string>();
            BbBeamPreset p = book.Preset(row, 600, err);
            Assert.Eq(0, err.Count);
            Assert.Eq(5, p.BottomGaps.Length);
            Assert.Eq(BbStirrupLayout.OuterTri, p.Layout);
            BbRebarRow r2 = BbRebarRow.FromJson(BbJson.Parse(BbJson.Write(row.ToJson())));
            Assert.Eq(row.BottomGaps, r2.BottomGaps);
            row.TopGaps = "x";
            book.Preset(row, 600, err);
            Assert.Eq(1, err.Count);
        }

        [Test]
        public static void StyleLearnsInnerTieAndUnevenGaps()
        {
            var smp = new BbRebarStyleSamples();
            for (int i = 0; i < 4; i++)
            {
                smp.Stirrup("c" + i, 600, 700, 0, 10, "Ø10", 30, 30, 30, 100);
                smp.InnerTieChain("S");
                smp.BarPositions(false, new[] { 50.0, 110, 235, 365, 490, 550 });   // 60 125 130 125 60
            }
            smp.InnerTieChain("");
            BbRebarStyle st = smp.Build();
            Assert.Eq("S", st.InnerTie);
            Assert.True(st.BotGapW.ContainsKey(6), "6 ширхгийн харьцаа");
            Assert.Near(60.0 / 500, st.BotGapW[6][0], 1e-6);
            BbRebarStyle back = BbRebarStyle.FromJson(BbJson.Parse(BbJson.Write(st.ToJson())));
            Assert.Eq("S", back.InnerTie);
            Assert.Near(st.BotGapW[6][2], back.BotGapW[6][2], 1e-4);
            BbBeamPreset p = BbBeamPreset.Company(600);
            back.Apply(p, 600, 700, 0);
            Assert.Eq(BbStirrupLayout.OuterS, p.Layout);
            Assert.True(p.BottomGapWeights != null && p.BottomGapWeights.ContainsKey(6), "preset-д");

            // Жигд зайтай инженер — сурахгүй (анхдагч).
            var even = new BbRebarStyleSamples();
            for (int i = 0; i < 4; i++) { even.Stirrup("c" + i, 600, 700, 0, 10, "Ø10", 30, 30, 30, 100); even.BarPositions(true, new[] { 50.0, 150, 250, 350 }); even.InnerTieChain(""); }
            BbRebarStyle e = even.Build();
            Assert.Eq(null, e.InnerTie);
            Assert.Eq(0, e.TopGapW.Count);
        }
    }
}
