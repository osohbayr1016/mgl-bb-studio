using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>Хучилтын нүхний хүрээлэх хүчитгэл — <see cref="BbSlabOpeningFrame"/>.</summary>
    public static class SlabOpeningFrameTests
    {
        static List<double[]> Rect(double x0, double y0, double x1, double y1) => new List<double[]> { new[] { x0, y0 }, new[] { x1, y0 }, new[] { x1, y1 }, new[] { x0, y1 } };

        [Test]
        public static void RectOpeningGetsStraightAndUBars()
        {
            var outer = Rect(0, 0, 10000, 8000);
            var hole = Rect(4000, 3000, 5200, 4700);
            var s = new BbOpeningFrameSettings();
            var bars = BbSlabOpeningFrame.Plan(outer, new List<List<double[]>> { hole }, BbSlabHole.Of(hole), s);
            // Шулуун: 2 чиг × 2 тал × 2 үе = 8; П: 2 чиг × 2 нүүр = 4.
            Assert.Eq(8, bars.Count(b => !b.U));
            Assert.Eq(4, bars.Count(b => b.U));
            BbOpeningBar bx = bars.First(b => !b.U && b.AlongX && !b.Top && b.C < 3000);
            Assert.Near(2950, bx.C, 1e-9);
            Assert.Near(3500, bx.A0, 1e-9);
            Assert.Near(5700, bx.A1, 1e-9);
            // П (хөл X-ийн дагуу) зүүн нүүрэнд: нүүр 4000 − 25, хөл 400 → 3575; 3050…4650 @200 → 9 ш.
            BbOpeningBar ux = bars.First(b => b.U && b.AlongX && b.A0 < 4000);
            Assert.Near(3975, ux.A0, 1e-9);
            Assert.Near(3575, ux.A1, 1e-9);
            Assert.Eq(9, ux.Count);
        }

        [Test]
        public static void BarsClippedAtSlabEdge()
        {
            var outer = Rect(0, 0, 10000, 8000);
            var hole = Rect(200, 3000, 1400, 4000);
            var bars = BbSlabOpeningFrame.Plan(outer, new List<List<double[]>> { hole }, BbSlabHole.Of(hole), new BbOpeningFrameSettings());
            Assert.True(bars.Where(b => !b.U && b.AlongX).All(b => b.A0 >= 25 - 1e-9));
        }

        [Test]
        public static void ShiftAvoidsMainBars()
        {
            var outer = Rect(0, 0, 10000, 8000);
            var hole = Rect(4000, 3000, 5200, 4700);
            var s = new BbOpeningFrameSettings { BothLayers = false };
            s.UX.Create = s.UY.Create = false;
            // Үндсэн X саваа y = 2950 дээр — хүчитгэл 2950 − (12+12)/2 − 10 = 2928 руу.
            var bars = BbSlabOpeningFrame.Plan(outer, new List<List<double[]>> { hole }, BbSlabHole.Of(hole), s, (ax, top) => ax ? new List<double> { 2950.0 } : new List<double>(), top => 12);
            Assert.Near(2928, bars.First(b => b.AlongX && b.C < 3000).C, 1e-9);
        }

        [Test]
        public static void RoundOpeningNoUBars()
        {
            var outer = Rect(0, 0, 10000, 8000);
            var circle = Enumerable.Range(0, 24).Select(i => new[] { 5000 + 700 * System.Math.Cos(i * System.Math.PI / 12), 4000 + 700 * System.Math.Sin(i * System.Math.PI / 12) }).ToList();
            var h = BbSlabHole.Of(circle, round: true);
            Assert.Eq("D1400", h.Name);
            var bars = BbSlabOpeningFrame.Plan(outer, new List<List<double[]>> { circle }, h, new BbOpeningFrameSettings());
            Assert.True(bars.Count > 0 && bars.All(b => !b.U));
        }

        [Test]
        public static void SettingsRoundTrip()
        {
            var s = new BbOpeningFrameSettings { BothLayers = false };
            s.SX.D = 16; s.SY.Rows = 2; s.UX.Leg = 650; s.UY.Create = false;
            var t = BbOpeningFrameSettings.Load(s.Save());
            Assert.Eq(16, t.SX.D);
            Assert.Eq(2, t.SY.Rows);
            Assert.Near(650, t.UX.Leg, 1e-9);
            Assert.True(!t.UY.Create && !t.BothLayers);
            Assert.Near(500, BbOpeningFrameSettings.AnchorFor(12), 1e-9);
        }
    }
}
