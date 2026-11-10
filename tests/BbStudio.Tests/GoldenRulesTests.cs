using System.IO;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class GoldenRulesTests
    {
        [Test]
        public static void ApprovedRuleSurvivesLearning()
        {
            string path = Path.Combine(Path.GetTempPath(), "mglbb-tests", "golden.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var std = new BbStandard();
            std.Beam.ElevGapGrid = true; std.Sheet.SchedRightMm = 11;
            var rules = BbGoldenRules.Load(path + ".none", std);
            BbGoldenRule g = rules.First(r => r.Key == "beam.ElevGapGrid");
            Assert.Eq("true", g.Value);
            g.Approved = true;
            BbGoldenRule s = rules.First(r => r.Key == "sheet.SchedRightMm");
            s.Approved = true; s.Value = "15";
            BbGoldenRules.Save(path, rules);

            // Шинэ жишээнээс суралцсан стандарт эсрэг утгатай — алтан дүрэм дарна.
            var learned = new BbStandard();
            learned.Beam.ElevGapGrid = false; learned.Sheet.SchedRightMm = 4; learned.Beam.ElevScale = 30;
            Assert.Eq(2, BbGoldenRules.ApplyFile(learned, path));
            Assert.True(learned.Beam.ElevGapGrid);
            Assert.Near(15, learned.Sheet.SchedRightMm, 1e-9);
            Assert.Eq(30, learned.Beam.ElevScale);   // батлаагүй — сурсан хэвээр
        }

        [Test]
        public static void SaddleBarRuleOverridesPreset()
        {
            string path = Path.Combine(Path.GetTempPath(), "mglbb-tests", "golden-bent.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var rules = BbGoldenRules.Load(path + ".none", new BbStandard());
            BbGoldenRule bent = rules.First(r => r.Key == "beamRebar.Bent");
            Assert.Eq("4Ø16", bent.Value);              // компанийн анхдагч
            bent.Approved = true; bent.Value = "6Ø18";
            BbGoldenRule ang = rules.First(r => r.Key == "beamRebar.BentAngle");
            ang.Approved = true; ang.Value = "60";
            BbGoldenRules.Save(path, rules);
            BbBeamPreset p = BbBeamPreset.Company(400);
            Assert.Eq(2, BbGoldenRules.ApplyPresetFile(p, path));
            Assert.Eq("6Ø18", p.Bent.ToString());
            Assert.Near(60, p.BentAngle, 1e-9);
            Assert.True(BbGoldenRules.Set(new BbStandard(), "beamRebar.Bent", "0"));
            Assert.False(BbGoldenRules.Set(new BbStandard(), "beamRebar.Bent", "abc"));
            // C-хомутын дэгээ — хэрэглэгч шийднэ.
            Assert.Eq("135", rules.First(r => r.Key == "beamRebar.TieHookDeg").Value);
            Assert.True(BbGoldenRules.Set(new BbStandard(), "beamRebar.TieHookDeg", "90"));
        }
    }
}
