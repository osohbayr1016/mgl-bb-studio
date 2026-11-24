using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class LiraTaskTests
    {
        private static BbLiraBeamHit H(double x0, double x1, string bot, string top, double asB = 0, double asT = 0)
        {
            BbBarSpecs.TryParse(bot, out BbBarSpec b);
            BbBarSpecs.TryParse(top, out BbBarSpec t);
            return new BbLiraBeamHit { X0 = x0, X1 = x1, Bottom = b, Top = t, AsBottom = asB, AsTop = asT };
        }

        [Test]
        public static void BeamFillContinuousPlusSpanAndSupportAdds()
        {
            // 2 алгасал (тулгуур 0–400, 6000–6400, 12000–12400); доод «Бусад» 2Ø25, 1-р алгаслын голд 6Ø25; дээд «Бусад» 2Ø25, дунд тулгуурт 8Ø25.
            var hits = new List<BbLiraBeamHit>();
            for (double x = 0; x < 12400; x += 1000)
            {
                bool midSpan1 = x >= 2000 && x < 4000, midSupport = x >= 5000 && x < 7000;
                hits.Add(H(x, x + 1000, midSpan1 ? "6Ø25" : "2Ø25", midSupport ? "8Ø25" : "2Ø25", midSpan1 ? 25 : 8, midSupport ? 36 : 6));
            }
            var sup = new List<double[]> { new double[] { 0, 400 }, new double[] { 6000, 6400 }, new double[] { 12000, 12400 } };
            BbLiraBeamFill f = BbLiraTask.FillBeam(hits, sup, 12400, new BbBarSpec(2, 25), new BbBarSpec(2, 25));
            Assert.True(f.FromTask);
            Assert.Eq("2Ø25", f.Bottom);
            Assert.Eq("2Ø25", f.Top);
            Assert.Eq("4Ø25", f.AddBottom[0]);
            Assert.True(!f.AddBottom.ContainsKey(1));
            Assert.Eq("6Ø25", f.AddTopAtSupport[1]);
            Assert.True(!f.AddTopAtSupport.ContainsKey(0) && !f.AddTopAtSupport.ContainsKey(2));
            Assert.Eq(2500.0, f.AsBottomMm2);
            Assert.Eq(3600.0, f.AsTopMm2);
        }

        [Test]
        public static void BeamFillAsOnlyWhenNoTask()
        {
            var hits = new List<BbLiraBeamHit> { H(0, 3000, "", "", 12.5, 20), H(3000, 6000, "", "", 10, 30) };
            BbLiraBeamFill f = BbLiraTask.FillBeam(hits, new List<double[]> { new double[] { 0, 0 }, new double[] { 6000, 6000 } }, 6000, default(BbBarSpec), default(BbBarSpec));
            Assert.True(!f.FromTask);
            Assert.Eq("", f.Bottom);
            Assert.Eq(1250.0, f.AsBottomMm2);
            Assert.Eq(3000.0, f.AsTopMm2);
        }

        [Test]
        public static void AsOnlyGivesSpanAndSupportAddsOverMain()
        {
            // Даалгаваргүй 2 алгасал: 1-р алгаслын голд As доод 25 см², дунд тулгуурт дээд 36 см²; үндсэн 4Ø20 (12.57 см²), w = 400 − 2·(32 + 8).
            var hits = new List<BbLiraBeamHit>();
            for (double x = 0; x < 12400; x += 1000)
            {
                bool midSpan1 = x >= 2000 && x < 4000, midSupport = x >= 5000 && x < 7000;
                hits.Add(H(x, x + 1000, "", "", midSpan1 ? 25 : 8, midSupport ? 36 : 6));
            }
            var sup = new List<double[]> { new double[] { 0, 400 }, new double[] { 6000, 6400 }, new double[] { 12000, 12400 } };
            BbLiraBeamFill f = BbLiraTask.FillBeam(hits, sup, 12400, default(BbBarSpec), default(BbBarSpec));
            Assert.True(!f.FromTask);
            Assert.Near(2500, f.AsBottomBySpan[0], 1e-6);
            Assert.Near(3600, f.AsTopBySupport[1], 1e-6);
            BbLiraTask.AddFromAs(f, new BbBarSpec(4, 20), new BbBarSpec(4, 20), 400 - 2 * 40);
            // 25 − 12.57 = 12.43 → 4Ø20 (12.57); 36 − 12.57 = 23.43 → 4Ø20 хүрэлцэхгүй → Ø16…32-оос ≤ 4: 4Ø28 (24.63).
            Assert.Eq("4Ø20", f.AddBottom[0]);
            Assert.True(!f.AddBottom.ContainsKey(1), "2-р алгасалд 8 см² < үндсэн");
            Assert.Eq("4Ø28", f.AddTopAtSupport[1]);
            Assert.True(!f.AddTopAtSupport.ContainsKey(0) && !f.AddTopAtSupport.ContainsKey(2));
            // Нэг эгнээнд багтахгүй их шаардлага (GATEWAY C ДДН-2: 92 см², үндсэн 6Ø25 = 29.45) — алгасахгүй: 63 см² → тоо ≤ 2·6 хамгийн жижиг Ø = 11Ø28 (67.7).
            var g = new BbLiraBeamFill();
            g.AsTopBySupport[1] = 9210;
            BbLiraTask.AddFromAs(g, new BbBarSpec(6, 25), new BbBarSpec(6, 25), 500 - 2 * 40);
            Assert.Eq("11Ø28", g.AddTopAtSupport[1]);
            Assert.True(g.Warnings.Count == 1 && g.Warnings[0].Contains("багтахгүй"), string.Join("; ", g.Warnings));
            Assert.True(f.Warnings.Count == 0, "багтах нэмэлтэд анхааруулгагүй: " + string.Join("; ", f.Warnings));
            // Төлөвлөгөө ч анхааруулна (2-р эгнээнд 11Ø28 багтахгүй).
            var beam = new BbBeamInput { Length = 12600, B = 500, H = 600, Supports = new List<BbSupport> { new BbSupport(0, 600), new BbSupport(6000, 6600), new BbSupport(12000, 12600) } };
            BbBeamPreset p = BbBeamPreset.Company(500);
            p.AddTopBySupport = new BbBarSpec?[] { null, new BbBarSpec(11, 28), null };
            BbBeamRebar r = BbBeamRebarPlan.Plan(beam, p);
            Assert.True(r.Warnings.Any(x => x.Contains("11Ø28") && x.Contains("багтахгүй")), string.Join("; ", r.Warnings));
        }

        [Test]
        public static void SupportTopAsIsTakenAtTheFace()
        {
            // Дунд тулгуур (багана 6000…6400, зангилаа 6200): LIRA-ийн элемент 5200…6200 — огтлол 5200, 5450, 5700, 5950, 6200: 10, 18, 26, 30, 50 (зангилаа).
            // 6000 нүүр: 30 + (50 − 30)·0.2 = 34 см² (зангилааны 50 биш); элемент бүхэлдээ баганын дотор бол тооцохгүй.
            var hits = new List<BbLiraBeamHit>
            {
                new BbLiraBeamHit { X0 = 5200, X1 = 6200, AsTop = 50, SecTop = new double[] { 10, 18, 26, 30, 50 } },
                new BbLiraBeamHit { X0 = 6200, X1 = 7200, AsTop = 48, SecTop = new double[] { 48, 28, 20, 14, 8 } },   // 6400 нүүр: 48 + (28 − 48)·0.8 = 32
                new BbLiraBeamHit { X0 = 6050, X1 = 6350, AsTop = 60, SecTop = new double[] { 60, 60 } },            // баганын дотор
            };
            var sup = new List<double[]> { new double[] { 0, 400 }, new double[] { 6000, 6400 }, new double[] { 12000, 12400 } };
            BbLiraBeamFill f = BbLiraTask.FillBeam(hits, sup, 12400, default(BbBarSpec), default(BbBarSpec));
            Assert.Near(3400, f.AsTopBySupport[1], 1e-6);
            Assert.Near(3400, f.AsTopMm2, 1e-6);
            // Огтлолын утгагүй (хуучин) — элементийн их нь.
            Assert.Near(50, new BbLiraBeamHit { X0 = 5200, X1 = 6200, AsTop = 50 }.TopOutside(6000, 6400), 1e-9);
        }

        [Test]
        public static void AddDifferentDiameterAndColumnSplit()
        {
            Assert.Eq("3Ø28", BbLiraTask.Add(new BbBarSpec(4, 28), new BbBarSpec(2, 25)));   // 24.6 − 9.8 = 14.8 см²; 2Ø28 = 12.3 хүрэлцэхгүй
            Assert.Eq("", BbLiraTask.Add(new BbBarSpec(2, 25), new BbBarSpec(2, 25)));
            Assert.Eq("4×4Ø25", BbLiraTask.ColumnBars(new BbBarSpec(12, 25), 600, 600));
            Assert.Eq("5×7Ø25", BbLiraTask.ColumnBars(new BbBarSpec(20, 25), 500, 700));
            Assert.Eq("2×2Ø20", BbLiraTask.ColumnBars(new BbBarSpec(4, 20), 400, 400));
        }

        [Test]
        public static void ColumnFromAsUsesStandardCountsAndFitsBook()
        {
            Assert.Eq("12Ø25", BbLiraTask.ColumnFromAs(55).ToString());     // 12Ø25 = 58.9 см²
            Assert.Eq("8Ø22", BbLiraTask.ColumnFromAs(30).ToString());      // 8Ø22 = 30.4 см² — хамгийн бага хүрэлцэх
            Assert.True(!BbLiraTask.ColumnFromAs(400).Any);                 // 40Ø32 = 321.7 см²-аас их
            Assert.Eq("", BbLiraTask.ColumnBars(new BbBarSpec(58, 25), 900, 1200));   // тал 13 / 18 — дэвтэрт багтахгүй
        }

        [Test]
        public static void TranslationFindsShiftAmongNoise()
        {
            var lira = new List<double[]>();
            for (int i = 0; i < 4; i++) for (int j = 0; j < 3; j++) lira.Add(new double[] { i * 6.0, j * 7.5 });
            var revit = lira.Select(p => new[] { p[0] + 31.62, p[1] - 4.18 }).ToList();
            revit.Add(new double[] { 100, 100 });        // Revit-д илүү багана
            double[] d = BbLiraTask.Translation(revit, lira, out int matched);
            Assert.True(Math.Abs(d[0] - 31.62) < 0.01 && Math.Abs(d[1] + 4.18) < 0.01);
            Assert.Eq(12, matched);
            Assert.True(Math.Abs(BbLiraTask.Mode(new[] { 0.6, 0.61, 0.59, 3.0 }) - 0.6) < 0.02);
        }

        /// <summary>Бодит «MGL Лира даалгавар»-ын C BLOCK (энэ компьютерт байвал): snap ба project уншигдаж, тэмдгүүд саваанд олдоно.</summary>
        [Test]
        public static void RealCBlockTaskIfPresent()
        {
            string dir = Path.Combine(BbLiraTask.Root, "261014_C BLOCK_SE");
            if (!File.Exists(Path.Combine(dir, "model.snap")) || !File.Exists(Path.Combine(dir, "project.json"))) return;
            BbLiraTask t = BbLiraTask.Load(dir);
            Assert.True(t.Columns.Count() > 100 && t.Beams.Count() > 1000);
            Assert.True(t.HasTask);
            int bottom = t.Beams.Count(b => b.Cz > -4.8 && b.Cz < -4.2 && t.BeamSpec(b, 0).Any);
            Assert.True(bottom > 50);
            LiraSheet y4 = t.Sheets.First(s => s.Title == "Y4 тэнхлэг");
            LiraAxis a = t.Axes.First(x => x.Name == "Y4");
            LiraMark m = y4.Marks.First(q => q.Shape == 1);
            bool horizontal = Math.Abs(a.Y2 - a.Y1) < 0.01;
            double u = m.Xs[0];
            BbBarSpec s1 = t.ColumnSpec(horizontal ? u : a.X1, horizontal ? a.Y1 : u, m.Ys[0], m.Ys[1]);
            Assert.True(s1.Any);
            Assert.Eq(y4.Spec(m.SpecId).N, s1.N);
        }
    }
}
