using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>
    /// Далд багана (Г / Т / + хэлбэр) — B блокийн («AI суралц» 2026-11-21) инженерийн загвараас хэмжсэн утгуудтай тулгана:
    /// ДБ-6 (+ 900×900, гар 300), ДБ-1 (Г 600×600, гар 300), ДБ-12 (Т).
    /// </summary>
    public static class HiddenColumnTests
    {
        static List<double[]> Poly(params double[] v)
        {
            var r = new List<double[]>();
            for (int i = 0; i + 1 < v.Length; i += 2) r.Add(new[] { v[i], v[i + 1] });
            return r;
        }

        static readonly List<double[]> Plus = Poly(-450, -150, -450, 150, -150, 150, -150, 450, 150, 450, 150, 150, 450, 150, 450, -150, 150, -150, 150, -450, -150, -450, -150, -150);
        static readonly List<double[]> Ell = Poly(-450, -150, -450, 150, 150, 150, 150, -450, -150, -450, -150, -150);
        static readonly List<double[]> Tee = Poly(-450, -175, -450, 175, 450, 175, 450, -175, 175, -175, 175, -425, -175, -425, -175, -175);

        [Test]
        public static void SplitsIntoArms()
        {
            Assert.Eq(2, BbHiddenColPlan.Arms(Plus).Count);
            List<BbHcRect> l = BbHiddenColPlan.Arms(Ell);
            Assert.Eq(2, l.Count);
            Assert.True(l.Any(r => r.X0 == -450 && r.X1 == 150 && r.Y0 == -150 && r.Y1 == 150), "L хэвтээ гар");
            Assert.True(l.Any(r => r.X0 == -150 && r.X1 == 150 && r.Y0 == -450 && r.Y1 == 150), "L босоо гар");
            Assert.Eq(2, BbHiddenColPlan.Arms(Tee).Count);
            Assert.Eq(1, BbHiddenColPlan.Arms(Poly(0, 0, 400, 0, 400, 400, 0, 400)).Count);
            // Ташуу талтай огтлол — задлахгүй.
            Assert.Eq(0, BbHiddenColPlan.Arms(Poly(0, 0, 400, 0, 500, 400, 0, 400)).Count);
        }

        [Test]
        public static void PlusSectionMatchesEngineer()
        {
            var c = new BbHiddenColInput { Outline = Plus, Height = 4200, ContinuesAbove = true, HasBelow = true };
            BbHiddenColRebar r = BbHiddenColPlan.Plan(c, new BbHiddenColPreset());
            Assert.Eq(0, r.Warnings.Count);
            // Хомут: гар бүрд нэг, тэнхлэг нүүрнээс 25 (инженер: ±125 × ±425).
            Assert.Eq(2, r.Hoops.Count);
            Assert.True(r.Hoops.Any(h => h.X0 == -425 && h.X1 == 425 && h.Y0 == -125 && h.Y1 == 125), "хэвтээ хомут");
            // Том саваа: 4 гарын үзүүрт 2, голын 4 булан = 12 (инженер: Ø22 (±408, ±108), (±108, ±408), (±108, ±108)).
            List<BbHcBar> corner = r.Bars.Where(b => b.Corner).ToList();
            Assert.Eq(12, corner.Count);
            Assert.True(corner.All(b => b.D == 22), "булан Ø22");
            Assert.True(corner.Any(b => b.X == -409 && b.Y == 109), "үзүүрийн саваа");
            Assert.True(corner.Any(b => b.X == 109 && b.Y == 109), "голын булан");
            // Завсрын саваа: гар бүрийн тал бүрд 1 (300 мм завсарт) = 8, Ø18; хос бүрд C хомут.
            List<BbHcBar> mid = r.Bars.Where(b => !b.Corner).ToList();
            Assert.Eq(8, mid.Count);
            Assert.True(mid.All(b => b.D == 18), "завсар Ø18");
            // Завсрын саваа гарын үзүүр ба голын булангийн яг дунд (тэгш хэмтэй).
            Assert.True(mid.All(b => System.Math.Abs(System.Math.Max(System.Math.Abs(b.X), System.Math.Abs(b.Y)) - 259) < 1), "завсар 259: " + string.Join(" ", mid.Select(b => b.X + "," + b.Y)));
            Assert.Eq(4, r.Pins.Count);
        }

        [Test]
        public static void TieZonesMatchEngineer()
        {
            var p = new BbHiddenColPreset();
            // 4200 давхар: 13 ш а=100 (z = 60 … 1260), 7 ш а=200 (1410 … 2610), 13 ш а=100 (2760 … 3960).
            BbHiddenColRebar r = BbHiddenColPlan.Plan(new BbHiddenColInput { Outline = Plus, Height = 4200, ContinuesAbove = true, HasBelow = true }, p);
            Assert.Eq(3, r.Zones.Count);
            Assert.Eq(13, r.Zones[0].Count); Assert.Eq(60.0, r.Zones[0].Z0);
            Assert.Eq(7, r.Zones[1].Count); Assert.Eq(1410.0, r.Zones[1].Z0); Assert.Eq(200.0, r.Zones[1].Spacing);
            Assert.Eq(13, r.Zones[2].Count); Assert.Eq(2760.0, r.Zones[2].Z0);
            // C хомут: а=400, 10 ш (360 … 3960).
            Assert.Eq(10, r.PinZone.Count); Assert.Eq(360.0, r.PinZone.Z0);
            // 3300 давхар: 10 + 5 + 10.
            r = BbHiddenColPlan.Plan(new BbHiddenColInput { Outline = Ell, Height = 3300, ContinuesAbove = true, HasBelow = true }, p);
            Assert.Eq(10, r.Zones[0].Count); Assert.Eq(5, r.Zones[1].Count); Assert.Eq(10, r.Zones[2].Count);
            // 3900 давхар: 12, 4700: 14 (H / 3.5).
            Assert.Eq(12, BbHiddenColPlan.Plan(new BbHiddenColInput { Outline = Ell, Height = 3900, ContinuesAbove = true, HasBelow = true }, p).Zones[0].Count);
            Assert.Eq(14, BbHiddenColPlan.Plan(new BbHiddenColInput { Outline = Ell, Height = 4700, ContinuesAbove = true, HasBelow = true }, p).Zones[0].Count);
        }

        [Test]
        public static void BarsLapUpwardsWithJoggle()
        {
            var p = new BbHiddenColPreset { LapMid = 1000, LapCorner = 1200 };
            BbHiddenColRebar r = BbHiddenColPlan.Plan(new BbHiddenColInput { Outline = Ell, Height = 4200, ContinuesAbove = true, HasBelow = true }, p);
            // Г хэлбэр: том саваа 8 (инженер: Ø22 × 8).
            Assert.Eq(8, r.Bars.Count(b => b.Corner));
            BbHcBar mid = r.Bars.First(b => !b.Corner), cor = r.Bars.First(b => b.Corner);
            // Завсрын саваа шалнаас, дээд шалнаас 1000 гарна (инженер: z 0 … 5200); булангийнх 1000-аас, 2200 гарна (1000 … 6400).
            Assert.Eq(0.0, mid.Path[0][2]); Assert.Eq(5200.0, mid.Path[mid.Path.Count - 1][2]);
            Assert.Eq(1000.0, cor.Path[0][2]); Assert.Eq(6400.0, cor.Path[cor.Path.Count - 1][2]);
            // Гарах хэсэг дотогш шилжинэ (Ø + 7), тахир нь дээд шалны доор 500.
            Assert.Eq(4, mid.Path.Count);
            Assert.Eq(3700.0, mid.Path[1][2]); Assert.Eq(4200.0, mid.Path[2][2]);
            double shift = System.Math.Abs(mid.Path[2][0] - mid.Path[1][0]) + System.Math.Abs(mid.Path[2][1] - mid.Path[1][1]);
            Assert.Eq(25.0, shift);
            // Дээд давхаргүй бол шулуун, оройноос 30 доор.
            r = BbHiddenColPlan.Plan(new BbHiddenColInput { Outline = Ell, Height = 3300, ContinuesAbove = false, HasBelow = true }, p);
            Assert.True(r.Bars.All(b => b.Path.Count == 2 && b.Path[1][2] == 3270), "орой");
        }

        [Test]
        public static void TeeAndBarsStayInsideConcrete()
        {
            foreach (List<double[]> o in new[] { Plus, Ell, Tee })
            {
                BbHiddenColRebar r = BbHiddenColPlan.Plan(new BbHiddenColInput { Outline = o, Height = 3300, ContinuesAbove = true, HasBelow = true }, new BbHiddenColPreset());
                Assert.True(r.Bars.Count >= 8, "саваа");
                List<BbHcRect> arms = BbHiddenColPlan.Arms(o);
                foreach (BbHcBar b in r.Bars)
                    foreach (double[] q in b.Path)
                        Assert.True(arms.Any(a => a.Contains(q[0], q[1], 25)), "саваа бетон дотор " + q[0] + "," + q[1]);
                // Хоёр саваа давхцахгүй.
                for (int i = 0; i < r.Bars.Count; i++)
                    for (int j = i + 1; j < r.Bars.Count; j++)
                        Assert.True(System.Math.Abs(r.Bars[i].X - r.Bars[j].X) + System.Math.Abs(r.Bars[i].Y - r.Bars[j].Y) > 40, "давхцал");
            }
        }

        [Test]
        public static void StarterInRaftGetsFootAndTies()
        {
            // B блок ДБГ: 1000 өндөр, доор нь 1500 хавтан суурь → хөл суурийн ёроол + 130 (1370 доош), гадагш 250; хомут Ø10-100 суурь дотор.
            var c = new BbHiddenColInput { Outline = Ell, Height = 1000, ContinuesAbove = true, HasBelow = false, FootDepth = 1370 };
            BbHiddenColRebar r = BbHiddenColPlan.Plan(c, new BbHiddenColPreset());
            BbHcBar b = r.Bars.First();
            Assert.Eq(-1370.0, b.Path[0][2]); Assert.Eq(-1370.0, b.Path[1][2]);
            Assert.Eq(250.0, System.Math.Abs(b.Path[0][0] - b.Path[1][0]) + System.Math.Abs(b.Path[0][1] - b.Path[1][1]));
            Assert.True(System.Math.Abs(b.Path[0][0]) + System.Math.Abs(b.Path[0][1]) > System.Math.Abs(b.Path[1][0]) + System.Math.Abs(b.Path[1][1]), "хөл гадагш");
            BbHcZone raft = r.Zones[0];
            Assert.Eq(100.0, raft.Spacing);
            Assert.True(raft.Z0 < -1200 && raft.Z0 + (raft.Count - 1) * raft.Spacing <= -40, "суурь дотор хомут " + raft.Z0 + " × " + raft.Count);
        }
    }
}
