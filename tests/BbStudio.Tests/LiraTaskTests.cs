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
