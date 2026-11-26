using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>2026-11-26: ЖИШЭЭ-1 ТДН-19 (L 7900, огтлолцол 2215–2515, 5375–5675) — зурвасгүй, хоорондох @200 захын завсар 180 / 180.</summary>
    public static class BeamAuxGapTests
    {
        static BbBeamInput Tdn19()
        {
            var b = new BbBeamInput { Length = 8900, B = 300, H = 500, Supports = new List<BbSupport> { new BbSupport(0, 500), new BbSupport(8400, 8900) } };
            b.LoadPoints.Add(new BbLoadPoint(500 + 2215, 500 + 2515, 500));
            b.LoadPoints.Add(new BbLoadPoint(500 + 5375, 500 + 5675, 500));
            return b;
        }

        static List<double> Stations(BbBeamRebar r) { return r.Stirrups.SelectMany(q => Enumerable.Range(0, q.Count).Select(j => q.X0 + j * q.Spacing - 500)).OrderBy(x => x).ToList(); }

        [Test]
        public static void CenteredGapOverS1MatchesEngineer()
        {
            BbBeamPreset p = BbBeamPreset.Company(300);
            p.AuxLoadPointBand = 0;
            BbBeamPreset.ApplyAux(p, BbFrameSystem.Moment);
            List<double> off = Stations(BbBeamRebarPlan.Plan(Tdn19(), p));
            p.CenteredGapOverS1 = true;
            List<double> on = Stations(BbBeamRebarPlan.Plan(Tdn19(), p));
            Assert.True(on.Any(x => Math.Abs(x - 2845) < 1) && on.Any(x => Math.Abs(x - 5045) < 1), "инженерийн 2845 / 5045: " + string.Join(",", on));
            Assert.False(on.Any(x => x > 2670 && x < 2840), "бүлгийн дараа 80-ийн завсаргүй");
            Assert.True(off.Any(x => Math.Abs(x - 2745) < 1), "анхдагч хэвээр: " + string.Join(",", off));
        }

        [Test]
        public static void GapEqualToS1IsAllowed()
        {
            // ТДН-29: бүлгийн гадна хомутын хооронд 2200 → 100 / 100 (13 ширхэг), 200 / 200 биш.
            var b = new BbBeamInput { Length = 8400, B = 300, H = 500, Supports = new List<BbSupport> { new BbSupport(0, 500), new BbSupport(7900, 8400) } };
            b.LoadPoints.Add(new BbLoadPoint(500 + 2150, 500 + 2450, 500));
            b.LoadPoints.Add(new BbLoadPoint(500 + 4950, 500 + 5250, 500));
            BbBeamPreset p = BbBeamPreset.Company(300);
            p.AuxLoadPointBand = 0; p.CenteredGapOverS1 = true;
            BbBeamPreset.ApplyAux(p, BbFrameSystem.Moment);
            List<double> on = Stations(BbBeamRebarPlan.Plan(b, p));
            Assert.True(on.Any(x => Math.Abs(x - 2700) < 1) && on.Any(x => Math.Abs(x - 4700) < 1), "2600 + 100 … 4800 − 100: " + string.Join(",", on));
        }
    }
}
