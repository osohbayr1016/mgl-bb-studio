using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>2026-12-01 «Alpha BIM шиг хялбар»: шаталсан залгаас ба туслах дамнурууны огтлолцол бүрийн засвар.</summary>
    public static class BeamEasyUiTests
    {
        /// <summary>Багана (0…500) дээрээс эхэлж 4000-д өөр өндөртэй хэсэгтэй тулгуургүй залгагдана.</summary>
        static BbBeamInput Stepped(double stepTop, double stepBot)
        {
            return new BbBeamInput
            {
                Length = 4000, B = 400, H = 600, JoinEnd = true, StepTopEnd = stepTop, StepBotEnd = stepBot,
                Supports = new List<BbSupport> { new BbSupport(0, 500) },
            };
        }

        static BbBeamPreset Plain() { return new BbBeamPreset { Top = new BbBarSpec(4, 20), Bottom = new BbBarSpec(4, 20) }; }

        [Test]
        public static void FlatJoinRunsStraightIntoNeighbour()
        {
            BbBeamRebar r = BbBeamRebarPlan.Plan(Stepped(0, 0), Plain());
            BbBarRun top = r.Bars.Where(b => b.Role == BbRunRole.Top).OrderBy(b => b.X1).Last();
            BbBarRun bot = r.Bars.Where(b => b.Role == BbRunRole.Bottom).OrderBy(b => b.X1).Last();
            Assert.True(top.X1 > 4000 + 100 && top.HookEnd < 1e-6, "дээд хөрш рүү шулуун: " + top.X1);
            Assert.True(bot.X1 > 4000 + 100 && bot.HookEnd < 1e-6, "доод хөрш рүү шулуун: " + bot.X1);
            Assert.True(!r.Warnings.Any(w => w.Contains("Шаталсан")), "шатгүй");
        }

        [Test]
        public static void LowerNeighbourTopStopsTopBarsWithHook()
        {
            BbBeamRebar r = BbBeamRebarPlan.Plan(Stepped(-200, 0), Plain());
            BbBarRun top = r.Bars.Where(b => b.Role == BbRunRole.Top).OrderBy(b => b.X1).Last();
            BbBarRun bot = r.Bars.Where(b => b.Role == BbRunRole.Bottom).OrderBy(b => b.X1).Last();
            Assert.True(top.X1 < 4000 && top.X1 > 3900, "дээд энэ хэсэгт зогсоно: " + top.X1);
            Assert.True(top.HookEnd > 300, "дээд хөлтэй: " + top.HookEnd);
            Assert.True(bot.X1 > 4100, "доод хөрш рүү шулуун хэвээр");
            Assert.True(r.Warnings.Any(w => w.Contains("Шаталсан")), "анхааруулга");
        }

        [Test]
        public static void HigherNeighbourSoffitStopsBottomBarsWithHook()
        {
            BbBeamRebar r = BbBeamRebarPlan.Plan(Stepped(0, 150), Plain());
            BbBarRun top = r.Bars.Where(b => b.Role == BbRunRole.Top).OrderBy(b => b.X1).Last();
            BbBarRun bot = r.Bars.Where(b => b.Role == BbRunRole.Bottom).OrderBy(b => b.X1).Last();
            Assert.True(bot.X1 < 4000 && bot.HookEnd > 300, "доод энэ хэсэгт хөлтэй: " + bot.X1 + " / " + bot.HookEnd);
            Assert.True(top.X1 > 4100, "дээд хөрш рүү шулуун хэвээр");
        }

        [Test]
        public static void SmallStepWithinHalfCoverStaysStraight()
        {
            // MODERN LIFE C СДН-1: налуу хэсэг залгаасанд хөршөөс ≈ 10 мм зөрүүтэй — шулуун хэвээр (хөршид хамгаалах үе хангалттай).
            BbBeamRebar r = BbBeamRebarPlan.Plan(Stepped(-12, 12), Plain());
            Assert.True(r.Bars.Where(b => b.Role == BbRunRole.Top).Max(b => b.X1) > 4100, "дээд шулуун");
            Assert.True(r.Bars.Where(b => b.Role == BbRunRole.Bottom).Max(b => b.X1) > 4100, "доод шулуун");
            Assert.True(!r.Warnings.Any(w => w.Contains("Шаталсан")), "анхааруулгагүй");
        }

        [Test]
        public static void SplitBySpansKeepsStepAndRules()
        {
            var beam = new BbBeamInput
            {
                Length = 10000, B = 400, H = 600, JoinEnd = true, StepTopEnd = -200,
                Supports = new List<BbSupport> { new BbSupport(0, 500), new BbSupport(5000, 5500) },
            };
            beam.LoadPoints.Add(new BbLoadPoint(7000, 7300, 500) { Rule = new BbLoadPointRule { Stirrups = 5 } });
            var parts = BbBeamRebarPlan.SplitBySpans(beam, new[] { false, true });
            Assert.Eq(1, parts.Count);
            Assert.Near(-200, parts[0].Item2.StepTopEnd, 1e-9);
            Assert.Eq(5, parts[0].Item2.LoadPoints[0].Rule.Stirrups);
        }

        static BbBeamInput WithLoadPoint(BbLoadPointRule rule)
        {
            var beam = new BbBeamInput
            {
                Length = 6900, B = 400, H = 600,
                Supports = new List<BbSupport> { new BbSupport(0, 500), new BbSupport(6400, 6900) },
            };
            beam.LoadPoints.Add(new BbLoadPoint(3300, 3600, 450) { Rule = rule });
            return beam;
        }

        [Test]
        public static void LoadPointRuleChangesHangerStirrupsAndBentBar()
        {
            BbBeamPreset p = BbBeamPreset.Company(400);
            // Анхдагч: 3@50 (2 ширхэг @50 нягт бүлэг тал бүрд) + 4Ø16 муруй.
            BbBeamRebar d = BbBeamRebarPlan.Plan(WithLoadPoint(null), p);
            Assert.True(d.Stirrups.Any(s => Math.Abs(s.Spacing - 50) < 1e-6), "анхдагч @50");
            Assert.Eq(1, d.Bent.Count);
            Assert.Eq(16, d.Bent[0].D);
            // Засвар: 5@60, 2Ø20 муруй, L3 = 600.
            BbBeamRebar e = BbBeamRebarPlan.Plan(WithLoadPoint(new BbLoadPointRule { Stirrups = 5, Pitch = 60, BentN = 2, BentD = 20, BentTop = 600 }), p);
            Assert.True(e.Stirrups.Any(s => Math.Abs(s.Spacing - 60) < 1e-6 && s.Count >= 4), "5@60: " + string.Join(",", e.Stirrups.Select(s => s.Count + "@" + s.Spacing)));
            Assert.True(!e.Stirrups.Any(s => Math.Abs(s.Spacing - 50) < 1e-6 && s.Count > 1), "@50 бүлэг үлдэхгүй");
            Assert.Eq(1, e.Bent.Count);
            Assert.Eq(20, e.Bent[0].D);
            Assert.Eq(2, e.Bent[0].Y.Length);
            Assert.True(e.Bent[0].TopLen > d.Bent[0].TopLen, "L3 урт");
            // Муруйгүй (0), огтлолцлыг унтраасан.
            Assert.Eq(0, BbBeamRebarPlan.Plan(WithLoadPoint(new BbLoadPointRule { BentN = 0 }), p).Bent.Count);
            BbBeamRebar off = BbBeamRebarPlan.Plan(WithLoadPoint(new BbLoadPointRule { Off = true }), p);
            Assert.Eq(0, off.Bent.Count);
            BbBeamInput none = WithLoadPoint(null);
            none.LoadPoints.Clear();
            Func<BbBeamRebar, string> sig = q => string.Join(",", q.Stirrups.Select(s => Math.Round(s.X0) + ":" + s.Count + "@" + s.Spacing));
            Assert.Eq(sig(BbBeamRebarPlan.Plan(none, p)), sig(off));   // унтраасан огтлолцол = туслахгүйтэй адил
        }

        [Test]
        public static void BookKeepsLoadPointRulesAndMatchesByPosition()
        {
            var row = new BbRebarRow { Mark = "ДН-3" };
            BbLoadPointRow lr = row.LoadPoint(3450, create: true);
            lr.Stirrups = 4; lr.BentN = 2; lr.BentD = 18;
            row.LoadPoint(9000, create: true);   // хоосон — хадгалахгүй
            BbRebarRow back = BbRebarRow.FromJson(BbJson.Parse(BbJson.Write(row.ToJson())));
            Assert.Eq(1, back.LoadPoints.Count);
            Assert.Eq(4, back.LoadPoints[0].Stirrups);
            Assert.Eq(18, back.LoadPoints[0].BentD);
            BbBeamInput beam = WithLoadPoint(null);
            back.ApplyLoadPoints(beam);
            Assert.True(beam.LoadPoints[0].Rule != null && beam.LoadPoints[0].Rule.Stirrups == 4, "байрлалаар таарна");
            // Засвар арилбал анхдагч руу буцна.
            back.LoadPoints.Clear();
            back.ApplyLoadPoints(beam);
            Assert.True(beam.LoadPoints[0].Rule == null, "анхдагч");
        }
    }
}
