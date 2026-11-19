using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class LiraCheckTests
    {
        private static double[] Add(double[] p, double[] s) { return new[] { p[0] + s[0], p[1] + s[1], p[2] + s[2] }; }

        /// <summary>LIRA-ийн рамыг «Revit»-д шилжүүлж (Revit-ийн эх өөр) огтлолын төвийн тэнхлэгээр дуурайна.</summary>
        private static List<RvMember> Revit(BbLiraModel m, BbLiraModel.Plan p, double[] shift)
        {
            var rv = new List<RvMember>();
            long id = 100;
            foreach (LiraMember x in p.Members)
            {
                LiraSection s = m.Sections[x.Section];
                bool col = x.Kind == LiraMemberKind.Column;
                rv.Add(new RvMember
                {
                    Id = id++, Kind = x.Kind, Name = s.Label, A = Add(x.A, shift), B = Add(x.B, shift),
                    // Багана: Side = X, Up = Y; дамнуруу X чиглэлд: Side = Y, Up = Z.
                    Side = col ? new double[] { 1, 0, 0 } : new double[] { 0, 1, 0 }, Up = col ? new double[] { 0, 1, 0 } : new double[] { 0, 0, 1 },
                    W = s.B, H = s.H, Area = s.B * s.H,
                });
            }
            return rv;
        }

        [Test]
        public static void FindsShiftSizeRotationMissingAndExtra()
        {
            BbLiraModel m = BbLiraModel.Parse(LiraModelTests.Frame());
            BbLiraModel.Plan p = m.Build();
            double[] shift = { 25000, -4000, 150 };
            List<RvMember> rv = Revit(m, p, shift);
            // Санаатай алдаа.
            RvMember beam = rv.First(x => x.Kind == LiraMemberKind.Beam);
            beam.H = 600;                                                        // 300×500 → 300×600
            RvMember col = rv.First(x => x.Kind == LiraMemberKind.Column);
            col.W = 900; col.H = 1200;                                           // 1200×900 багана 90° эргэсэн
            RvMember gone = rv.Where(x => x.Kind == LiraMemberKind.Beam).Last();
            rv.Remove(gone);                                                     // Revit-д алга
            rv.Add(new RvMember { Id = 999, Kind = LiraMemberKind.Beam, Name = "илүү", A = new double[] { 25000, -4000 + 2000, 3150 }, B = new double[] { 31000, -2000, 3150 },
                Side = new double[] { 0, 1, 0 }, Up = new double[] { 0, 0, 1 }, W = 300, H = 500 });                          // LIRA-д алга (y = 2 м)
            // Хучилт: 3 м-ийн давхарт зузаан 200 (LIRA 160), 6 м-т зөв; хана 300.
            var floors = new List<RvFloor>();
            foreach (LiraPanel pn in p.Panels.Where(x => x.Kind == LiraPanelKind.Floor))
            {
                var f = new RvFloor { Id = 500 + floors.Count, Name = "LIRA 160", Thick = pn.Loops[0][0][2] < 4000 ? 200 : 160 };
                double z = pn.Loops[0][0][2] + shift[2];
                f.ZBot = z - f.Thick / 2; f.ZTop = z + f.Thick / 2;
                foreach (var loop in pn.Loops) f.Loops.Add(loop.Select(q => new[] { q[0] + shift[0], q[1] + shift[1] }).ToList());
                floors.Add(f);
            }
            var walls = p.Panels.Where(x => x.Kind == LiraPanelKind.Wall).Select((pn, i) => new RvWall
            {
                Id = 700 + i, Name = "LIRA 300", Thick = 300, A = new[] { 12000 + shift[0], 0 + shift[1] }, B = new[] { 12000 + shift[0], 4000 + shift[1] },
                ZBot = pn.Loops[0].Min(q => q[2]) + shift[2], ZTop = pn.Loops[0].Max(q => q[2]) + shift[2],
            }).ToList();

            BbLiraCheck.Result r = BbLiraCheck.Check(m, p, rv, floors, walls, new BbLiraCheck.Options());
            Assert.Near(25000, r.Dx, 0.5, r.AlignNote);
            Assert.Near(-4000, r.Dy, 0.5);
            Assert.Near(150, r.Dz, 0.5);
            Assert.Eq(1, r.Count(LiraCheckStatus.Size) - 1, string.Join("\n", r.Rows.Where(x => x.Status == LiraCheckStatus.Size).Select(x => x.Kind + " " + x.Note)));  // дамнуруу + 3 м-ийн хучилт
            LiraCheckRow bad = r.Rows.First(x => x.RevitId == beam.Id);
            Assert.Eq(LiraCheckStatus.Size, bad.Status);
            Assert.Eq(LiraCheckStatus.Rotated, r.Rows.First(x => x.RevitId == col.Id).Status);
            Assert.Eq(1, r.Count(LiraCheckStatus.NoRevit));
            Assert.Eq("Дамнуруу", r.Rows.First(x => x.Status == LiraCheckStatus.NoRevit).Kind);
            Assert.Eq(1, r.Count(LiraCheckStatus.NoLira));
            Assert.Eq(999L, r.Rows.First(x => x.Status == LiraCheckStatus.NoLira).RevitId);
            LiraCheckRow fl = r.Rows.First(x => x.Kind == "Хучилт" && x.Status == LiraCheckStatus.Size);
            Assert.True(fl.Note.Contains("200") && fl.Note.Contains("160"), fl.Note);
            Assert.Eq(2, r.Rows.Count(x => x.Kind == "Хана" && x.Status == LiraCheckStatus.Ok));
        }

        [Test]
        public static void SteelSameOuterSizeButThinnerPlatesIsAreaMismatch()
        {
            const string text = "S\t0\t\tⅠ 60 x 30\t#008B8B\t\tEST_Steel_I_CompositeStrips\t0.3\t0.6\t0\t\tbf=0.3;tf=0.02;hw=0.56;tw=0.016\t\t0.15\t0.3\t0.02096\n" +
                "N\t0\t0\t0\t0\nN\t1\t6\t0\t0\nB\t0\t0\t0\t1\t0,1,0\t0,0,1\tETG_BAR/ETFE_BAR\n";
            BbLiraModel m = BbLiraModel.Parse(text);
            BbLiraModel.Plan p = m.Build();
            var rv = new List<RvMember> { new RvMember { Id = 1, Kind = LiraMemberKind.Beam, A = new double[] { 0, 0, 0 }, B = new double[] { 6000, 0, 0 },
                Side = new double[] { 0, 1, 0 }, Up = new double[] { 0, 0, 1 }, W = 300, H = 600, Area = 15000 } };
            BbLiraCheck.Result r = BbLiraCheck.Check(m, p, rv, new List<RvFloor>(), new List<RvWall>(), new BbLiraCheck.Options { AutoAlign = false });
            Assert.Eq(LiraCheckStatus.Area, r.Rows.Single().Status, r.Rows.Single().Note);
            rv[0].Area = 20900;
            r = BbLiraCheck.Check(m, p, rv, new List<RvFloor>(), new List<RvWall>(), new BbLiraCheck.Options { AutoAlign = false });
            Assert.Eq(LiraCheckStatus.Ok, r.Rows.Single().Status);
        }
    }
}
