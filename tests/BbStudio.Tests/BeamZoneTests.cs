using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>2026-11-26 ЖИШЭЭ-1-ийн хомутын хэмжилтээс: нягт бүс дээд арматурын төгсгөл хүртэл, ТДН-ийн огтлолцлын зурвас.</summary>
    public static class BeamZoneTests
    {
        static List<double> Stations(BbBeamRebar r, int span) =>
            r.Stirrups.Where(s => s.Span == span).SelectMany(s => Enumerable.Range(0, s.Count).Select(k => s.X0 + k * s.Spacing)).OrderBy(x => x).ToList();

        static BbBeamInput Ddn1()
        {
            // Нэг алгасал 7900 (нүүр 0 ба 7900), туслах 2375-2625 ба 5275-5525.
            return new BbBeamInput
            {
                Length = 8900, B = 500, H = 800,
                Supports = new List<BbSupport> { new BbSupport(-500, 500), new BbSupport(8400, 9400) },
                LoadPoints = new List<BbLoadPoint> { new BbLoadPoint { Lo = 500 + 2375, Hi = 500 + 2625, SoffitDepth = 500 }, new BbLoadPoint { Lo = 500 + 5275, Hi = 500 + 5525, SoffitDepth = 500 } },
            };
        }

        [Test]
        public static void AuxLoadPointBandOnlyForAux()
        {
            // ТДН-ийн зурвас (сурсан) — ApplyAux-аар зөвхөн ТДН-д; үндсэн дамнуруунд LoadPointBand хэвээр.
            BbBeamPreset main = BbBeamPreset.Company(500); main.LoadPointBand = 700; main.AuxLoadPointBand = 0;
            BbBeamPreset aux = BbBeamPreset.Company(500); aux.LoadPointBand = 700; aux.AuxLoadPointBand = 0;
            BbBeamPreset.ApplyAux(aux, BbFrameSystem.Moment);
            Assert.Near(700, main.LoadPointBand, 1e-9);
            Assert.Near(0, aux.LoadPointBand, 1e-9);
            List<double> a = Stations(BbBeamRebarPlan.Plan(Ddn1(), aux), 0), m = Stations(BbBeamRebarPlan.Plan(Ddn1(), main), 0);
            Assert.True(a.Count < m.Count, "зурвасгүй ТДН-д хомут цөөн: " + a.Count + " / " + m.Count);
        }

        [Test]
        public static void DenseZoneFollowsSupportTopBars()
        {
            // ДДН-16 маяг: 500×700, нэг алгасал 6400; дээд арматур нүүрээс 2750 → нягт бүс 2750 хүртэл, голд 4@200, завсар 150.
            var beam = new BbBeamInput { Length = 7400, B = 500, H = 700, Supports = new List<BbSupport> { new BbSupport(-500, 500), new BbSupport(6900, 7900) } };
            BbBeamPreset p = BbBeamPreset.Company(500);
            p.AverageTransition = false;
            p.ZoneFrac = 1.0 / 3;
            BbBeamRebar r0 = BbBeamRebarPlan.Plan(beam, p);
            double? top = BbBeamRebarPlan.SupportTopEnd(r0, r0.Spans[0], true);
            Assert.True(top.HasValue, "тулгуурын дээд арматур");
            p.ZoneToSupportTop = true;
            BbBeamRebar r1 = BbBeamRebarPlan.Plan(beam, p);
            BbStirrupSet first = r1.Stirrups.Where(s => s.Span == 0).OrderBy(s => s.X0).First();
            Assert.Near(Math.Round((top.Value - 50) / 100, MidpointRounding.AwayFromZero) * 100 + 50, first.X1 - 500, 1e-6);
            Assert.False(Stations(r0, 0).SequenceEqual(Stations(r1, 0)) && Math.Abs(top.Value - 6400 / 3.0) > 100, "асаахад өөрчлөгдөнө");
        }
    }
}