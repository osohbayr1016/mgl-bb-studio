using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>
    /// 2026-11-26: тулгуурын дээд арматурын урт огтлол / маркаар сурна — ЖИШЭЭ-1-д ДДН ⅓l + 550, ДН-4 / ТДН ⅓l-т дуусч голынх гадагш давхцана,
    /// ДН-15 бүх давхарт 2000.
    /// </summary>
    public static class BeamSupportTopTests
    {
        static BbRebarStyleSamples Samples()
        {
            var smp = new BbRebarStyleSamples();
            smp.Main("c1", 25, "", false);   // гинж бүртгэнэ (хоосон бол Build хоосон)
            return smp;
        }

        static double Up50(double v) { return Math.Ceiling(v / 50 - 1e-9) * 50; }

        [Test]
        public static void SizeRuleInsideVsOutside()
        {
            BbRebarStyleSamples smp = Samples();
            foreach (double l in new[] { 6800.0, 7250, 7300, 7350 })
            {
                smp.SupportTopSized("600x800", "ДН-4", l, 7000, Up50(l / 3), 550);         // ⅓l, голынх гадагш
                smp.SupportTopSized("500x802", "ДДН-1", l, 7000, Up50(l / 3 + 550), 550);  // ⅓l + 550
            }
            BbRebarStyle s = smp.Build();
            BbSupTopRule a = s.SupportTopBySize["600x800"], b = s.SupportTopBySize["500x802"];
            Assert.True(a.Inside && Math.Abs(a.Frac - 1.0 / 3) < 1e-9 && a.Lap == 550, "600x800: " + a.Describe());
            Assert.True(!b.Inside && b.Lap == 550, "500x802: " + b.Describe());
            Assert.Near(0, a.Err, 1e-6);
        }

        [Test]
        public static void MarkFixedLengthWinsOverSize()
        {
            BbRebarStyleSamples smp = Samples();
            foreach (double l in new[] { 5800.0, 6300, 5750, 5800 }) smp.SupportTopSized("600x700", "ДН-15", l, 6000, 2000, 550);
            foreach (double l in new[] { 6300.0, 6900, 7400 }) smp.SupportTopSized("600x700", "ДН-17", l, 6000, Up50(l / 3 + 550), 550);
            BbRebarStyle s = smp.Build();
            Assert.True(s.SupportTopByMark.TryGetValue("ДН-15", out BbSupTopRule r) && r.Fixed == 2000, "ДН-15 тогтмол 2000");
            Assert.False(s.SupportTopByMark.TryGetValue("ДН-17", out BbSupTopRule r17) && r17.Fixed > 0, "ДН-17 томьёогоор");
            BbBeamPreset p = BbBeamPreset.Company(600);
            s.ApplySupportTopSize(p, 600, 700, false, "ДН-15");
            Assert.Near(2000, p.SupportTopFixed, 1e-9);
            Assert.True(p.SpanTopLapInside, "тогтмол урт — голынх гадагш");
        }

        static BbBeamInput TwoSpans(double l1, double l2)
        {
            return new BbBeamInput
            {
                Length = 500 + l1 + 500 + l2 + 500, B = 600, H = 700,
                Supports = new List<BbSupport> { new BbSupport(0, 500), new BbSupport(500 + l1, 1000 + l1), new BbSupport(1000 + l1 + l2, 1500 + l1 + l2) },
            };
        }

        [Test]
        public static void FixedLengthPlansSupportAndSpanTop()
        {
            BbBeamPreset p = BbBeamPreset.Company(600);
            p.SupportTopFixed = 2000; p.SpanTopLapInside = true; p.SpanTopLap = 550;
            BbBeamRebar r = BbBeamRebarPlan.Plan(TwoSpans(6000, 6000), p);
            BbBarRun mid = r.Bars.First(b => b.Role == BbRunRole.Top && b.X0 > 1000);
            Assert.Near(6500 - 2000, mid.X0, 1e-6);
            Assert.Near(7000 + 2000, mid.X1, 1e-6);
            BbBarRun st = r.Bars.Where(b => b.Role == BbRunRole.SpanTop).OrderBy(b => b.X0).First();
            Assert.Near(500 + 2000 - 550, st.X0, 1e-6);
            Assert.Near(6500 - 2000 + 550, st.X1, 1e-6);
        }

        [Test]
        public static void MaxSpanUsesLongerNeighbour()
        {
            BbBeamPreset p = BbBeamPreset.Company(600);
            p.SpanTopLapInside = true; p.SupportTopFrac = 1.0 / 3; p.SupportTopMaxSpan = true; p.SupportTopStep = 50; p.SupportTopRound = 1;
            BbBeamRebar r = BbBeamRebarPlan.Plan(TwoSpans(6000, 4500), p);
            BbBarRun mid = r.Bars.First(b => b.Role == BbRunRole.Top && b.X0 > 1000);
            Assert.Near(7000 + 2000, mid.X1, 1e-6);   // 4500-ийн ⅓ = 1500 биш — 6000-ийнх
            p.SupportTopMaxSpan = false;
            mid = BbBeamRebarPlan.Plan(TwoSpans(6000, 4500), p).Bars.First(b => b.Role == BbRunRole.Top && b.X0 > 1000);
            Assert.Near(7000 + 1500, mid.X1, 1e-6);
        }

        [Test]
        public static void AuxRuleTurnsContinuousTopIntoSupportTop()
        {
            BbRebarStyleSamples smp = Samples();
            foreach (double l in new[] { 6450.0, 7175, 7950, 7450 }) smp.SupportTopSized("a300x500", "ТДН-31", l, 7000, Math.Ceiling(l / 3 / 100 - 1e-9) * 100, 500);
            BbRebarStyle s = smp.Build();
            BbBeamPreset p = BbBeamPreset.Company(300);
            p.SupportTop = false;   // үеийн хэв маягийн тасралтгүй дээд
            Assert.False(s.ApplySupportTopSize(p, 300, 500, false), "үндсэн 300x500-д дүрэм алга");
            Assert.True(s.ApplySupportTopSize(p, 300, 500, true), "ТДН-д дүрэм бий");
            Assert.True(p.SupportTop && p.SpanTop.Any && p.SpanTopLap == 500, "ТДН тулгуурын дээд + голын дээд");
        }

        [Test]
        public static void RulesRoundTripJson()
        {
            BbRebarStyleSamples smp = Samples();
            foreach (double l in new[] { 5800.0, 6300, 5750 }) smp.SupportTopSized("600x700", "ДН-15", l, 6000, 2000, 550);
            foreach (double l in new[] { 6800.0, 7250, 7300 }) smp.SupportTopSized("600x800", "ДН-4", l, 7000, Up50(l / 3), 550);
            BbRebarStyle s = smp.Build();
            string json = BbJson.Write(s.ToJson());
            BbRebarStyle t = BbRebarStyle.FromJson(BbJson.Parse(json));
            Assert.Eq(s.SupportTopBySize.Count, t.SupportTopBySize.Count);
            Assert.Eq(s.SupportTopByMark.Count, t.SupportTopByMark.Count);
            Assert.Near(2000, t.SupportTopByMark["ДН-15"].Fixed, 1e-9);
            Assert.True(t.SupportTopBySize["600x800"].Inside, "inside хадгалагдана");
        }

        [Test]
        public static void TopRoundModes()
        {
            Assert.Near(2400, BbBeamRebarPlan.RoundBy(2417, 50, 2), 1e-9);
            Assert.Near(2450, BbBeamRebarPlan.RoundBy(2417, 50, 1), 1e-9);
            Assert.Near(2400, BbBeamRebarPlan.RoundBy(2417, 100, 0), 1e-9);
            BbBeamPreset p = BbBeamPreset.Company(600);
            Assert.Near(BbBeamRebarPlan.EndRound(2417, p), BbBeamRebarPlan.TopRound(2417, p), 1e-9);   // сураагүй бол хуучнаараа
        }
    }
}
