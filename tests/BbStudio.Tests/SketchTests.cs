using System.Collections.Generic;
using System.Linq;
using MglBb.Core.Sketch;

namespace MglBb.Tests
{
    /// <summary>«Гар даалгавар» (хэрэглэгч 2026-11-26): өнгөт үзгийн босоо зураасыг Revit-ийн дүүргэлт, тэнхлэг, хүрээнээс ялгах.</summary>
    public static class SketchTests
    {
        const int White = unchecked((int)0xFFFFFFFF);

        static BbRaster Page(int w, int h) { var px = new int[w * h]; for (int i = 0; i < px.Length; i++) px[i] = White; return new BbRaster(w, h, px); }

        static void Rect(BbRaster r, int x0, int y0, int x1, int y1, int argb)
        {
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) r.Px[y * r.W + x] = argb;
        }

        /// <summary>Гар зураас бага зэрэг дайвалзана (x ±1).</summary>
        static void Pen(BbRaster r, int x, int y0, int y1, int w, int argb)
        {
            for (int y = y0; y <= y1; y++) { int dx = (y / 23) % 2; for (int k = 0; k < w; k++) r.Px[y * r.W + x + dx + k] = argb; }
        }

        [Test]
        public static void PenStrokeKeptFillGridAndFrameDropped()
        {
            BbRaster r = Page(400, 600);
            int red = unchecked((int)0xFFE3262B), green = unchecked((int)0xFF24B23A), fillGreen = unchecked((int)0xFF6FD66F), cyan = unchecked((int)0xFF13A8C9);
            Rect(r, 100, 50, 108, 550, fillGreen);                                   // баганын ногоон дүүргэлт (9 px)
            Pen(r, 116, 60, 400, 4, green);                                         // ногоон үзэг баганын хажууд
            for (int y = 20; y < 550; y += 50) Rect(r, 200, y, 201, y + 35, red);    // улаан тэнхлэг (тасархай, 2 px)
            Pen(r, 220, 300, 540, 4, red);                                          // улаан үзэг
            Rect(r, 30, 10, 31, 590, cyan);                                          // харагдацын хүрээ
            List<BbPen> pens = BbSketch.Pens(r, 100);
            BbPen pg = pens.FirstOrDefault(p => System.Math.Abs(p.H - 128) < 15), pr = pens.FirstOrDefault(p => p.H > 345 || p.H < 10);
            Assert.True(pg != null && pr != null, "pens found: " + string.Join(", ", pens));
            pg.Text = "20Ø25"; pr.Text = "28Ø28";
            List<BbStroke> st = BbSketch.VerticalStrokes(r, new[] { pg, pr }, 40);
            Assert.Eq(2, st.Count);
            Assert.True(st.Any(s => s.Pen == 0 && System.Math.Abs(s.X - 118) < 3 && s.Y0 <= 62 && s.Y1 >= 398), "green pen");
            Assert.True(st.Any(s => s.Pen == 1 && System.Math.Abs(s.X - 222) < 3), "red pen, grid dropped");
        }

        [Test]
        public static void PickedColourIsDominantNotAverage()
        {
            // Ногоон үзэг цэнхэр үзэгтэй шүргэлцсэн газар дарахад: дундаж (хөх ногоон) биш, ногоон.
            BbRaster r = Page(40, 40);
            int green = unchecked((int)0xFF24B23A), cyan = unchecked((int)0xFF13A8C9);
            Rect(r, 14, 10, 19, 30, green);
            Rect(r, 20, 10, 22, 30, cyan);
            BbPen p = BbSketch.PenAt(r, 19, 20);
            Assert.True(p != null && System.Math.Abs(p.H - 128) < 10, "green, got " + p);
        }

        [Test]
        public static void ParseBarsAndSnap()
        {
            Assert.Eq("16Ø25+16Ø12", BbSketch.ParseBars("16ф25 + (16Ø12 зэлт нэмэлт)"));
            Assert.Eq("24Ø28", BbSketch.ParseBars("24d28"));
            Assert.Eq("", BbSketch.ParseBars("24Ø80"));
            var lv = new List<double> { 0, 4400, 8900, 13400 };
            Assert.Eq(4400.0, BbSketchAssign.SnapLevel(4900, lv));
            Assert.Eq(6600.0, BbSketchAssign.SnapLevel(6600, lv));
        }

        [Test]
        public static void LaterStartingLineWinsOverlap()
        {
            var t = new List<BbSketchTarget>
            {
                new BbSketchTarget { Id = 1, U = 0, Z0 = 0, Z1 = 4000 },
                new BbSketchTarget { Id = 2, U = 0, Z0 = 4000, Z1 = 8000 },
                new BbSketchTarget { Id = 3, U = 0, Z0 = 8000, Z1 = 12000 },
            };
            var lines = new[]
            {
                new BbSketchAssign.Line { U = 900, Z0 = 0, Z1 = 12000, Bars = "24Ø25" },    // доороос дээш үргэлжилсэн
                new BbSketchAssign.Line { U = 900, Z0 = 8000, Z1 = 12000, Bars = "20Ø25" }, // дээр эхэлсэн — давуу
            };
            BbSketchAssign.Assign(t, lines, 2000);
            Assert.Eq("24Ø25", t[0].Bars);
            Assert.Eq("24Ø25", t[1].Bars);
            Assert.Eq("20Ø25", t[2].Bars);
            Assert.True(t[2].Note.Length > 0, "overlap noted");
        }

        [Test]
        public static void StoreRoundTrip()
        {
            var s = new BbSketchStore();
            var p = new BbSketchPage { File = @"C:\a.pdf", Page = 3, Axis = "BY1", G1 = "X3'", G2 = "X6'", L1 = "Давхар 1", L2 = "Давхар 16", X1 = 497, X2 = 777, Y1 = 1313, Y2 = 543 };
            p.Pens.Add(new BbPen { H = 268, S = 0.9, V = 0.8, Text = "16Ø25" });
            s.Put(p);
            s.SetResult(p, new[] { new BbSketchTarget { Id = 42, Bars = "16Ø25" } });
            BbSketchStore b = BbSketchStore.FromJson(MglBb.Core.BbJson.Parse(MglBb.Core.BbJson.Write(s.ToJson())));
            Assert.True(b.Page(@"c:\A.pdf", 3).Calibrated, "calibrated");
            Assert.Eq("16Ø25", b.Bars[42]);
            Assert.Eq("16Ø25", b.Pages[0].Pens[0].Text);
        }
    }
}
