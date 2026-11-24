using System;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>«Нүхний арматур» (2026-11-24, Naviate Opening Reinforcement шиг): тохиргооны хадгалалт, диагоналийн байрлал, тайралт, нээлхийн түлхүүр.</summary>
    public static class WallOpeningTests
    {
        [Test]
        public static void SettingsRoundTrip()
        {
            var s = new BbWallOpeningSettings { Name = "12 200", ConsD = 12, ConsL = 600, ConsShape = "C", HookStart = 135, HookEnd = 90, ConsStep = 200, MainD = 10, MainL1 = 40, MainL2 = 35, MainCount = 2, MainStep = 100, DiagOn = true, DiagD = 16, DiagL1 = 40, DiagL2 = 40, DiagCount = 1 };
            s.Sides[2] = false;
            BbWallOpeningSettings r = BbWallOpeningSettings.Parse(s.Serialize());
            Assert.Eq("12 200", r.Name);
            Assert.Eq(s.Serialize(), r.Serialize());
            Assert.True(!r.Sides[2] && r.Sides[0], "sides");
            Assert.Eq("C", r.ConsShape); Assert.Eq(135, r.HookStart); Assert.Eq(35.0, r.MainL2);
            // Gate-ийн мөрөнд «;»-ийн оронд «~».
            BbWallOpeningSettings g = BbWallOpeningSettings.Parse(s.Serialize(false).Replace(';', '~'));
            Assert.Eq(s.Serialize(false), g.Serialize(false));
            Assert.True(s.Validate() == null, "valid");
            s.Sides = new[] { false, false, false, false };
            Assert.True(s.Validate() != null, "no side");
        }

        [Test]
        public static void AutoDiameters()
        {
            var s = new BbWallOpeningSettings();
            Assert.Eq(18, s.MainDia(16)); Assert.Eq(20, s.MainDia(18)); Assert.Eq(25, s.DiagDia(22));
            Assert.Eq(16, s.ConsDia(18)); Assert.Eq(12, s.ConsDia(12));
            s.MainD = 14; Assert.Eq(14, s.MainDia(16));
        }

        [Test]
        public static void DiagonalStaysOutsideTheOpening()
        {
            double[] rc = { 1000, 2000, 500, 1700 };
            for (int corner = 0; corner < 4; corner++)
            {
                double[] ln = BbWallOpeningSettings.DiagLine(rc, corner, 60, 640, 640);
                double len = Math.Sqrt(Math.Pow(ln[2] - ln[0], 2) + Math.Pow(ln[3] - ln[1], 2));
                Assert.True(Math.Abs(len - 1280) < 0.01, "len " + corner);
                Assert.True(Math.Abs(Math.Abs(ln[2] - ln[0]) - Math.Abs(ln[3] - ln[1])) < 0.01, "45° " + corner);
                Assert.True(BbWallOpeningSettings.Clip(ln, rc[0], rc[1], rc[2], rc[3]) == null, "outside " + corner);
            }
            // Зүүн дээд булан: баруун-дээш чиглэлтэй (булангийн огтлох шугам).
            double[] tl = BbWallOpeningSettings.DiagLine(rc, 0, 60, 640, 640);
            Assert.True(tl[2] > tl[0] && tl[3] > tl[1], "TL dir");
        }

        [Test]
        public static void ClipToWall()
        {
            double[] c = BbWallOpeningSettings.Clip(new double[] { -100, 0, 900, 1000 }, 0, 5000, 0, 3000);
            Assert.Eq(0.0, Math.Round(c[0], 6)); Assert.Eq(100.0, Math.Round(c[1], 6));
            Assert.True(BbWallOpeningSettings.Clip(new double[] { -500, -500, -100, -100 }, 0, 5000, 0, 3000) == null, "outside");
        }

        [Test]
        public static void MandalaWallStyleIsOptInAndRoundTrips()
        {
            // Мандала онцлогууд анхдагч унтраалттай (загвар бүрт, «Бүрэн цутгамал»-д ч) — option-оор асаана.
            var std = new BbStandard();
            Assert.True(!std.Plate.WallFarFaceDashed && !std.Plate.WallBarEndMarks && !std.Plate.WallSpacingChains, "default off");
            var o = new BbOption { Name = "m", WallMandala = true };
            BbOption back = BbOption.FromJson(o.ToJson());
            Assert.True(back.WallMandala == true, "round trip");
            back.ApplyTo(std);
            Assert.True(std.Plate.WallFarFaceDashed && std.Plate.WallBarEndMarks && std.Plate.WallSpacingChains, "applied");
            Assert.True(BbOption.FromJson(new BbOption { Name = "n" }.ToJson()).WallMandala == null, "unset stays null");
        }

        [Test]
        public static void OpeningKey()
        {
            double[] rc = { 1234.4, 2238, 0, 2104 };
            double[] k = BbWallOpeningSettings.ParseKey(BbWallOpeningSettings.Key(rc));
            Assert.True(BbWallOpeningSettings.Same(rc, k, 10), "same");
            Assert.True(!BbWallOpeningSettings.Same(rc, new double[] { 1234, 2238, 0, 2300 }), "differs");
            Assert.True(BbWallOpeningSettings.ParseKey("x_1") == null, "bad");
        }
    }
}
