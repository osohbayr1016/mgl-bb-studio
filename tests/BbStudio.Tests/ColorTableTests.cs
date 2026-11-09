using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class ColorTableTests
    {
        // MglLiraSections-ийн бодит гаралтын хэлбэр (C BLOCK_SE, LIRA 10.12; Konsol-3, LIRA 10.8).
        private const string Lira =
            "Индекс\tНэр\tТөрөл\tПараметр\tӨнгө\tСаваа\tХавтан\tБусад\tЭх\n" +
            "6\t\tRectangular Bar (60x60)\t\t#FF0000\t70\t0\t0\tLIRA cblock.fep\n" +
            "12\t\tRectangular Bar (60x60)\t\t#1E90FF\t0\t0\t0\tLIRA cblock.fep\n" +
            "26\t\tRectangular Bar (40x75)\t\t#00BFFF\t1560\t0\t0\tLIRA cblock.fep\n" +
            "0\t\tPlate (60)\tH=60cm\t#00FFFF\t0\t21\t0\tLIRA konsol.fep\n" +
            "3\tДН-1 тусгай\tRectangular Bar (30x50)\t\t#8A2BE2\t4\t0\t0\tLIRA x.fep\n";

        [Test]
        public static void LiraOutputReadsColorsSizesInMm()
        {
            List<BbColorRow> rows = BbColorTable.ParseText(Lira);
            Assert.Eq(5, rows.Count);
            Assert.Eq("Rectangular Bar (40x75)", rows[2].Key);
            Assert.Eq("#00BFFF", rows[2].Hex);
            Assert.Eq(1560, rows[2].Count);
            Assert.True(BbColorTable.SameSize(new double[] { 400, 750 }, rows[2].SizeMm, false));
            Assert.True(BbColorTable.SameSize(new double[] { 600 }, rows[3].SizeMm, false));     // H=60cm
            Assert.Eq("ДН-1 тусгай", rows[4].Key);                                               // нэртэй бол нэр
            Assert.True(BbColorTable.SameSize(new double[] { 300, 500 }, rows[4].SizeMm, false)); // хэмжээ төрлөөс
        }

        [Test]
        public static void MatchByNameThenSizePrefersMostUsedDuplicate()
        {
            List<BbColorRow> rows = BbColorTable.ParseText(Lira);
            var targets = new List<BbColorTarget>
            {
                new BbColorTarget { Name = "M_Concrete-Rectangular Beam : 400 x 750mm", SizeMm = new double[] { 400, 750 } },
                new BbColorTarget { Name = "Багана : 600x600", SizeMm = new double[] { 600, 600 } },
                new BbColorTarget { Name = "Basic Wall : Хана 600", SizeMm = new double[] { 600 } },
                new BbColorTarget { Name = "Дамнуруу : ДН-1 тусгай", SizeMm = new double[] { 999, 999 } },
                new BbColorTarget { Name = "Багана : 750x400", SizeMm = new double[] { 750, 400 } },
                new BbColorTarget { Name = "Unknown : 123", SizeMm = new double[] { 123, 456 } },
            };
            Dictionary<int, int> m = BbColorTable.Match(targets, rows);
            Assert.Eq(2, m[0]);
            Assert.Eq(0, m[1]);      // 60x60 хоёр мөр — 70 элементтэй (улаан)
            Assert.Eq(3, m[2]);      // хавтан 600 мм
            Assert.Eq(4, m[3]);      // нэрээр (хэмжээ таарахгүй ч)
            Assert.Eq(2, m[4]);      // эргүүлсэн 750x400 ↔ 40x75
            Assert.True(!m.ContainsKey(5));
        }

        [Test]
        public static void ExcelStyleTableWithHexRgbAndSemicolons()
        {
            string csv = "Нэр;Өнгө\nДамнуруу : 400x600;#00ff00\nБагана : 500x500;255,128,0\n";
            List<BbColorRow> rows = BbColorTable.ParseText(csv);
            Assert.Eq(2, rows.Count);
            Assert.Eq("#00FF00", rows[0].Hex);
            Assert.Eq("#FF8000", rows[1].Hex);
            Assert.True(BbColorTable.SameSize(new double[] { 400, 600 }, rows[0].SizeMm, false));   // нэгжгүй — мм
            string rgb = "Name,R,G,B\nA,10,20,30\n";
            Assert.Eq("#0A141E", BbColorTable.ParseText(rgb)[0].Hex);
        }

        [Test]
        public static void ColorFormats()
        {
            Assert.True(BbColorTable.TryColor("rgb(1, 2, 3)", out byte r, out byte g, out byte b) && r == 1 && g == 2 && b == 3);
            Assert.True(BbColorTable.TryColor("FF00FF00", out r, out g, out b) && r == 0 && g == 255 && b == 0);
            Assert.True(!BbColorTable.TryColor("300,1,1", out r, out g, out b));
            Assert.True(!BbColorTable.TryColor("", out r, out g, out b));
        }

        [Test]
        public static void SizeUnits()
        {
            Assert.True(BbColorTable.SameSize(new double[] { 300, 600 }, BbColorTable.SizeMm("Брус 30X60", 10), false));
            Assert.True(BbColorTable.SameSize(new double[] { 300, 600 }, BbColorTable.SizeMm("b=300 h=600 mm"), false));
            Assert.True(BbColorTable.SameSize(new double[] { 250 }, BbColorTable.SizeMm("t=0.25 m"), false));
            Assert.Eq(0, BbColorTable.SizeMm("Basic Wall").Length);
        }

        [Test]
        public static void PaletteIsDistinct()
        {
            List<byte[]> p = BbColorTable.Palette(30);
            Assert.Eq(30, p.Select(c => c[0] + "," + c[1] + "," + c[2]).Distinct().Count());
        }
    }
}
