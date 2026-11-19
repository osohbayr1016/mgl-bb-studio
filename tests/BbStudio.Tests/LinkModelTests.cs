using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>«Link-ээс загвар» — link-ийн төрлийг хэрэглэгчийн файлын төрөлд тааруулах (<see cref="BbLinkModelPlan"/>).</summary>
    public static class LinkModelTests
    {
        static BbTypeSize T(string name, double b = 0, double h = 0, double t = 0, string fam = "", bool rc = false, double d = 0)
        { return new BbTypeSize { Name = name, B = b, H = h, Thick = t, Family = fam, Concrete = rc, D = d }; }

        [Test]
        public static void ParseSizeLatinCyrillicAndRound()
        {
            Assert.True(BbLinkModelPlan.ParseSize("Б-1 400х600", out double b, out double h, out double d));
            Assert.Near(400, b, 0.1); Assert.Near(600, h, 0.1);
            Assert.True(BbLinkModelPlan.ParseSize("C30 500 x 500mm", out b, out h, out d));
            Assert.Near(500, h, 0.1);
            Assert.True(BbLinkModelPlan.ParseSize("Дугуй Ø450", out b, out h, out d));
            Assert.Near(450, d, 0.1);
            Assert.True(!BbLinkModelPlan.ParseSize("Generic - 200mm", out b, out h, out d), "a single number is not a section");
            Assert.True(!BbLinkModelPlan.ParseSize("Wood500", out b, out h, out d), "d inside a word is not a diameter");
        }

        [Test]
        public static void MatchByNameThenSizePrefersConcrete()
        {
            var host = new List<BbTypeSize> { T("Тоосго 250", t: 250), T("ТБ хана 250", t: 250, rc: true), T("ТБ хана 200", t: 200, rc: true) };
            Assert.Eq(2, BbLinkModelPlan.Match(BbLinkKind.Wall, T("тб ХАНА 200", t: 200), host), "same name wins");
            Assert.Eq(1, BbLinkModelPlan.Match(BbLinkKind.Wall, T("Basic Wall 250", t: 250), host), "same thickness, concrete first");
            Assert.Eq(-1, BbLinkModelPlan.Match(BbLinkKind.Wall, T("Exterior 300", t: 300), host));
            var cols = new List<BbTypeSize> { T("400x400", 400, 400, fam: "M_Concrete-Rectangular-Column", rc: true), T("500x500", 500, 500, fam: "M_Concrete-Rectangular-Column", rc: true) };
            Assert.Eq(1, BbLinkModelPlan.Match(BbLinkKind.Column, T("Б-2", 500, 500), cols));
            Assert.Eq(-1, BbLinkModelPlan.Match(BbLinkKind.Beam, T("300x500", 500, 300), cols), "a rotated section is not the same type");
        }

        [Test]
        public static void DonorAndSizedName()
        {
            var host = new List<BbTypeSize> { T("Б 400x400", 400, 400, fam: "ББ Багана", rc: true), T("Дугуй Ø400", d: 400, fam: "ББ Дугуй", rc: true) };
            var want = T("Column 600x600", 600, 600);
            int i = BbLinkModelPlan.Donor(BbLinkKind.Column, want, host);
            Assert.Eq(0, i);
            Assert.Eq("Б 600x600", BbLinkModelPlan.SizedName(BbLinkKind.Column, host[i].Name, host[i], want));
            Assert.Eq(1, BbLinkModelPlan.Donor(BbLinkKind.Column, T("R", d: 550), host), "round needs a round donor");
            Assert.Eq("Дугуй Ø550", BbLinkModelPlan.SizedName(BbLinkKind.Column, "Дугуй Ø400", host[1], T("R", d: 550)));
            Assert.Eq("ТБ хана 250", BbLinkModelPlan.SizedName(BbLinkKind.Wall, "ТБ хана 200", T("", t: 200), T("", t: 250)));
            Assert.Eq("Хавтан 180 (2)", BbLinkModelPlan.SizedName(BbLinkKind.Floor, "Хавтан", T("", t: 0), T("", t: 180), new HashSet<string> { "Хавтан 180" }));
        }

        [Test]
        public static void LevelPickNearOrBelow()
        {
            var lv = new List<double> { 0, 3300, 6600 };
            Assert.Eq(1, BbLinkModelPlan.PickLevel(lv, 3350));
            Assert.Eq(1, BbLinkModelPlan.PickLevel(lv, 4500), "far from any level: the one below");
            Assert.Eq(0, BbLinkModelPlan.PickLevel(lv, -2000), "below the lowest: the lowest");
            Assert.Eq(-1, BbLinkModelPlan.PickLevel(new List<double>(), 0));
        }

        [Test]
        public static void LevelsAndGridsMatch()
        {
            var lv = new List<double> { 0, 3300, 6650 };
            Assert.Eq(2, BbLinkModelPlan.SameLevel(lv, 6600), "50 mm off (BB slab top above BA) is the same storey");
            Assert.Eq(-1, BbLinkModelPlan.SameLevel(lv, 9900), "new storey");
            Assert.Eq("1", BbLinkModelPlan.UniqueName("1", new HashSet<string> { "A" }));
            Assert.Eq("A (link 2)", BbLinkModelPlan.UniqueName("A", new HashSet<string> { "A", "A (link)" }));
            Assert.True(BbLinkModelPlan.SameSegment(new double[] { 0, 0, 10000, 0 }, new double[] { 10000, 2, 0, -1 }), "reversed grid is the same");
            Assert.True(!BbLinkModelPlan.SameSegment(new double[] { 0, 0, 10000, 0 }, new double[] { 0, 0, 12000, 0 }));
            Assert.True(BbLinkModelPlan.Collinear(new double[] { 0, 0, 10000, 0 }, new double[] { -2000, 1, 12000, 1 }), "longer grid on the same line");
            Assert.True(!BbLinkModelPlan.Collinear(new double[] { 0, 0, 10000, 0 }, new double[] { 0, 600, 10000, 600 }));
        }

        [Test]
        public static void SameBoxAndOpeningClip()
        {
            Assert.True(BbLinkModelPlan.SameBox(new double[] { 0, 0, 0, 500, 500, 3000 }, new double[] { 10, -5, 0, 505, 490, 3020 }));
            Assert.True(!BbLinkModelPlan.SameBox(new double[] { 0, 0, 0, 500, 500, 3000 }, new double[] { 0, 0, 0, 500, 500, 3300 }));
            Assert.True(BbLinkModelPlan.ClipOpening(-100, 900, 5000, out double a, out double b));
            Assert.Near(0, a, 0.1); Assert.Near(900, b, 0.1);
            Assert.True(!BbLinkModelPlan.ClipOpening(4990, 5100, 5000, out a, out b));
            Assert.True(BbLinkModelPlan.HasConcreteWord("ТБ хана 200") && BbLinkModelPlan.HasConcreteWord("Concrete-Rectangular") && !BbLinkModelPlan.HasConcreteWord("Тоосгон хана"));
        }
    }
}
