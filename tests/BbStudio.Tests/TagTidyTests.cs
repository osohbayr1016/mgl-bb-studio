using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class TagTidyTests
    {
        static BbTidyTag V(double c, double a, double b) { return new BbTidyTag { Vertical = true, C = c, A = a, B = b, W = 16, H = 4, Hx = 1.5, Hy = 2 }; }
        static BbTidyTag H(double c, double a, double b) { return new BbTidyTag { Vertical = false, C = c, A = a, B = b, W = 16, H = 4, Hx = 1.5, Hy = 2 }; }

        [Test]
        public static void VerticalLineTagSitsRightOfTheLineAwayFromTheShownBar()
        {
            // Босоо хэмжээсийн шугам x = 100, y 0..56; зурагдсан ширхэг яг дундуур (y = 28) өнгөрнө.
            var t = V(100, 0, 56);
            var obs = new List<BbTidySeg> { new BbTidySeg { X0 = 50, Y0 = 28, X1 = 200, Y1 = 28 } };
            Assert.Eq(0, BbTagTidy.Solve(new List<BbTidyTag> { t }, obs, 4, 5, 3.9));
            Assert.False(t.HasElbow, "босоо шугамд хугаралгүй шулуун хөтлөгч");
            Assert.Near(100 + 4 + 1.5, t.HeadU, 1e-9);
            Assert.True(System.Math.Abs(t.HeadV - 28) > 2.5, "шошго ширхэг дээр суухгүй");
            Assert.True(t.HeadV > 2 && t.HeadV < 54, "шугамын мужийн дотор");
        }

        [Test]
        public static void HorizontalLineLeaderRisesSquareThenBreaksToTheHead()
        {
            // Хэвтээ шугам y = 50, x 0..70 (хэрэглэгчийн 7-22: хугарал шугамын эхнээс ≈ 8 мм, толгой 3.9 мм баруун, 5 мм дээр).
            var t = H(50, 0, 70);
            Assert.Eq(0, BbTagTidy.Solve(new List<BbTidyTag> { t }, new List<BbTidySeg>(), 4, 5, 3.9));
            Assert.True(t.HasElbow);
            Assert.Near(t.HeadV, t.ElbowV, 1e-9);
            Assert.Near(3.9, t.HeadU - t.ElbowU, 1e-9);
            Assert.Near(55, t.HeadV, 1e-9);
            Assert.Near(8, t.ElbowU, 1.01);
        }

        [Test]
        public static void HorizontalTagGoesBelowWhenAboveIsBlocked()
        {
            var t = H(50, 0, 70);
            // Шугамын дээр бүх уртад нь өөр арматур (y = 55 ба 57.5).
            var obs = new List<BbTidySeg> { new BbTidySeg { X0 = -20, Y0 = 55, X1 = 120, Y1 = 55 }, new BbTidySeg { X0 = -20, Y0 = 57.5, X1 = 120, Y1 = 57.5 } };
            Assert.Eq(0, BbTagTidy.Solve(new List<BbTidyTag> { t }, obs, 4, 5, 3.9));
            Assert.True(t.HeadV < 50, "доор");
        }

        [Test]
        public static void TagsDoNotOverlapEachOther()
        {
            // Нэг шугам дээрх хоёр олонлог (ижил муж) — хоёр дахь шошго эхнийхтэй давхцахгүй өндөрт.
            var a = V(100, 0, 40);
            var b = V(100, 0, 40);
            Assert.Eq(0, BbTagTidy.Solve(new List<BbTidyTag> { a, b }, new List<BbTidySeg>
            {
                new BbTidySeg { X0 = 100, Y0 = 0, X1 = 100, Y1 = 40, Weight = 40, Owner = 0 },
                new BbTidySeg { X0 = 100, Y0 = 0, X1 = 100, Y1 = 40, Weight = 40, Owner = 1 },
            }, 4, 5, 3.9));
            Assert.True(System.Math.Abs(a.HeadV - b.HeadV) >= 4, "өөр өөр өндөрт");
        }

        [Test]
        public static void FrameSlabGoldenDefaults()
        {
            var ps = new BbPlateStandard();
            Assert.Eq(100, ps.FrameSlabScale);
            Assert.True(ps.SlabFrameRulesAllSystems, "рам-холбоост хучилтад ч");
            // Алтан дүрэм (хэрэглэгч 2026-11-19): хувьсах арматуртай хучилтын түүвэр — кодын өгөгдмөлөөр асаалттай, утгууд кодод хатуу.
            Assert.True(ps.SlabVariableSchedule, "хувьсах арматуртай хучилтын түүвэр");
            bool inCatalog = false; foreach (BbGoldenRule gr in BbGoldenRules.Load("", new BbStandard())) if (gr.Key == "plate.SlabVariableSchedule") inCatalog = true;
            Assert.True(inCatalog, "алтан дүрмийн каталогт");
            Assert.True(BbSlabVarSchedule.RebarSegmentMm == 268.0, "401 хэсгийн өндөр");
            Assert.True(BbSlabVarSchedule.RebarWidths["Арматурын урт"] == 29.0, "уртын баганын өргөн");
            Assert.True(BbSlabVarSchedule.DetailWidthMm == 34.2, "Bending Detail баганын өргөн");
            Assert.True(BbSlabVarSchedule.DetailProps["MultipleValuesIndicatorOption"] == "MinimumMaximum", "хувьсах хэрчим мин … макс");
            Assert.True(ps.FrameSlabWidenSheet);
            Assert.True(ps.FrameSlabMraTidy);
            Assert.True(ps.SlabSecDropDimsOnly);
            Assert.True(ps.SlabSecBreakLines);
            Assert.True(ps.SlabSecOnePerGridBay);
        }
    }
}
