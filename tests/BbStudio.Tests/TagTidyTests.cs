using System;
using System.Collections.Generic;
using System.Linq;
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

        [Test]
        public static void RebarRatioFlagsOutliersAgainstCategoryAndMark()
        {
            // Ø12, 100 м = 88.8 кг (7850 · π · 0.012² / 4 · 100).
            Assert.Near(88.78, BbRebarRatio.Kg(12, 100), 0.05, "жин");
            var rows = new List<BbRatioRow>
            {
                new BbRatioRow { Id = 1, Category = "Багана", Mark = "Б-1", VolumeM3 = 2, SteelKg = 400 },
                new BbRatioRow { Id = 2, Category = "Багана", Mark = "Б-1", VolumeM3 = 2, SteelKg = 400 },
                new BbRatioRow { Id = 3, Category = "Багана", Mark = "Б-1", VolumeM3 = 2, SteelKg = 600 },
                new BbRatioRow { Id = 4, Category = "Багана", Mark = "Б-2", VolumeM3 = 2, SteelKg = 1000 },
                new BbRatioRow { Id = 5, Category = "Багана", Mark = "Б-3", VolumeM3 = 2, SteelKg = 0 },
                new BbRatioRow { Id = 6, Category = "Хучилт", Mark = "4.40", VolumeM3 = 10, SteelKg = 900 },
            };
            List<BbRatioGroup> cats = BbRebarRatio.Analyse(rows);
            Assert.True(cats.Count == 2, "2 ангилал");
            BbRatioGroup col = cats.First(c => c.Key == "Багана");
            Assert.Near(250, col.Median, 1e-6, "баганын медиан кг/м³ (200, 200, 300, 500)");
            Assert.True(col.NoRebar == 1 && rows[4].Flag == "арматургүй", "арматургүй: " + rows[4].Flag);
            Assert.True(rows[3].Flag.Contains("2.0× их"), "Б-2 медианаас их: " + rows[3].Flag);
            Assert.True(rows[2].Flag.Contains("«Б-1» дунджаас +29 %"), "Б-1 доторх зөрүү: " + rows[2].Flag);
            Assert.True(rows[0].Flag.Length == 0 && rows[5].Flag.Length == 0, "хэвийн элемент тэмдэглэгдэхгүй");
        }

        [Test]
        public static void RebarRatioSummaryFollowsTheUserTemplate()
        {
            // Б-1: гурван ширхэг (3 тэнхлэгийн огтлолцол × 2 давхар); зөвхөн нэг ширхгийг арматурласан → тоо 3, нэгж = тэр ширхэг.
            Func<long, double, double, double, string, BbRatioRow> C = (id, x, v, kg, sheet) =>
            {
                var r = new BbRatioRow { Id = id, Category = "Багана", Mark = "Б-1", VolumeM3 = v, SteelKg = kg, X = x, Y = 0, Sheet = sheet };
                if (kg > 0) r.SteelCounts.Add(new[] { kg, 0.0 });
                return r;
            };
            var rows = new List<BbRatioRow> { C(1, 0, 2, 300, "4-1"), C(2, 0, 2, 100, ""), C(3, 6000, 2, 0, ""), C(4, 6000, 2, 0, ""), C(5, 12000, 2, 0, ""), C(6, 12000, 2, 0, "") };
            var slab = new BbRatioRow { Id = 7, Category = "Хучилт", Mark = "17.90÷64.70", VolumeM3 = 35, SteelKg = 5000, Sheet = "7-35" };
            slab.SteelCounts.Add(new[] { 5000.0, 14 });
            rows.Add(slab);
            rows.Add(new BbRatioRow { Id = 8, Category = "Хучилт", Mark = "17.90÷64.70", VolumeM3 = 35, SteelKg = 0 });
            rows.Add(new BbRatioRow { Id = 9, Category = "Дамнуруу", Mark = "ДН-1", VolumeM3 = 3, SteelKg = 0 });
            List<BbRebarRatio.SummaryRow> sum = BbRebarRatio.Summary(rows);
            Assert.True(sum.Count == 2, "арматуртай тэмдэг л: " + sum.Count);
            Assert.True(sum[0].Name == "БАГАНА Б-1" && sum[0].Sheet == "4-1" && sum[0].Count == 3 && !sum[0].UserCount, "Б-1: 3 ширхэг, хуудас 4-1");
            Assert.Near(4, sum[0].UnitM3, 1e-6, "нэгж бетон = арматуртай ширхгийн бүх давхар");
            Assert.Near(400, sum[0].UnitKg, 1e-6, "нэгж жин = тэр ширхгийн арматур");
            Assert.Near(1200, sum[0].SteelKg, 1e-6, "нийт = нэгж × 3");
            Assert.True(sum[1].Count == 14 && sum[1].UserCount, "хучилт: хэрэглэгчийн тоо 14");
            Assert.Near(35 * 14, sum[1].VolumeM3, 1e-6, "хучилтын нийт бетон = нэгж × 14");
            Assert.Near(70000, sum[1].SteelKg, 1e-6, "хучилтын нийт ган = 5000 × 14");
            BbXlsx.Sheet sh = BbRebarRatio.SummarySheet(sum, "ЦУТГАМАЛ ТӨМӨР БЕТОН ЭЛЕМЕНТИЙН НЭГДСЭН ТҮҮВЭР");
            Assert.True(sh.Header.Count == 8 && sh.Header2[6] == "Нэгж жин /кг/" && sh.Rows.Count == 3, "толгой, мөр: " + sh.Rows.Count);
            // Хавтан суурь: хоёр хэсэг (доод үе 1 ширхэг, гаргалгаа ×5) → мөрийн доор задаргаа, нийтэд давхардахгүй.
            var raft = new BbRatioRow { Id = 20, Category = "Суурь", Mark = "Хавтан суурь", VolumeM3 = 100, SteelKg = 1200 };
            raft.SteelCounts.Add(new[] { 1000.0, 1 }); raft.SteelCounts.Add(new[] { 200.0, 5 });
            raft.Parts["ХАВТАН СУУРЬ ДООД ҮЕ"] = new List<double[]> { new[] { 1000.0, 1 } };
            raft.Parts["БАГАНЫН ГАРГАЛГАА БГ-1"] = new List<double[]> { new[] { 200.0, 5 } };
            List<BbRebarRatio.SummaryRow> rs = BbRebarRatio.Summary(new List<BbRatioRow> { raft });
            Assert.True(rs.Count == 3 && !rs[0].IsPart && rs[1].IsPart && rs[2].IsPart, "хавтан + 2 хэсэг: " + rs.Count);
            Assert.Near(2000, rs[0].SteelKg, 1e-6, "нийт = 1000 + 200 × 5");
            BbRebarRatio.SummaryRow bg = rs.First(r => r.Name.StartsWith("БАГАНЫН"));
            Assert.True(bg.Count == 5, "гаргалгаа 5 ширхэг");
            Assert.Near(1000, bg.SteelKg, 1e-6, "гаргалгаа нийт 200 × 5");
            BbXlsx.Sheet rsh = BbRebarRatio.SummarySheet(rs, "Т");
            Assert.True(rsh.Rows.Last()[7] == "2000.00", "нийт мөрөнд хэсгүүд давхардахгүй: " + rsh.Rows.Last()[7]);
            Assert.True(sh.Rows[2][2] == "НИЙТ" && sh.Rows[2][7] == "71200.00", "нийт: " + sh.Rows[2][7]);
        }

        [Test]
        public static void RebarRatioPerLevelFillsRepeatedStoreys()
        {
            var rows = new List<BbRatioRow>
            {
                new BbRatioRow { Id = 1, Category = "Багана", Mark = "Б-7", Type = "800", Level = "Давхар 5", LevelZ = 18000, VolumeM3 = 2, SteelKg = 400 },
                new BbRatioRow { Id = 2, Category = "Багана", Mark = "Б-7", Type = "800", Level = "Давхар 6", LevelZ = 21600, VolumeM3 = 2, SteelKg = 0 },
                new BbRatioRow { Id = 3, Category = "Багана", Mark = "Б-7", Type = "800", Level = "Давхар 6", LevelZ = 21600, VolumeM3 = 1, SteelKg = 0 },
                new BbRatioRow { Id = 4, Category = "Дамнуруу", Mark = "ДН-1", Type = "400x700", Level = "Давхар 6", LevelZ = 21600, VolumeM3 = 3, SteelKg = 0 },
            };
            List<BbRebarRatio.LevelRow> lr = BbRebarRatio.PerLevel(rows);
            Assert.True(lr.Count == 3 && lr[0].Level == "Давхар 5", "давхраар эрэмбэ: " + lr.Count);
            BbRebarRatio.LevelRow b6 = lr.First(r => r.Level == "Давхар 6" && r.Category == "Багана");
            Assert.True(b6.Count == 2, "давхар 6-д Б-7 хоёр элемент");
            Assert.Near(600, b6.SteelKg, 1e-6, "давтагдах давхар: 200 кг/м³ × 3 м³");
            Assert.True(b6.Note.Contains("Давхар 5-тай адил"), "тайлбар: " + b6.Note);
            Assert.Near(0, lr.First(r => r.Category == "Дамнуруу").SteelKg, 1e-9, "арматургүй тэмдэг — бетон л");
            rows[0].AreaM2 = 100; rows[1].AreaM2 = 0;
            rows.Add(new BbRatioRow { Id = 5, Category = "Хучилт", Mark = "5.00", Level = "Давхар 6", LevelZ = 21600, VolumeM3 = 20, SteelKg = 2000, AreaM2 = 125 });
            List<BbRebarRatio.StoreyRow> st = BbRebarRatio.Storeys(rows);
            Assert.True(st.Count == 2 && st[0].Level == "Давхар 5" && st[1].Level == "Давхар 6", "давхар бүр нэг мөр");
            Assert.Near(4, st[0].KgPerM2, 1e-6, "давхар 5: 400 кг / 100 м²");
            Assert.Near(2600 / 125.0, st[1].KgPerM2, 1e-6, "давхар 6: (600 + 2000) / 125 м²");
            Assert.True(st[1].Note.Contains("2 элемент"), "нөхсөн элементийн тайлбар: " + st[1].Note);
            rows.Add(new BbRatioRow { Id = 6, Category = "Хучилт", Mark = "Шал", Level = "Давхар 6", LevelZ = 21600, VolumeM3 = 5, RawAreaM2 = 50, AreaNote = "бэлтгэл / шалны бетон (B15-аас доош)" });
            Assert.Near(0, BbRebarRatio.AreaUsed(rows, rows[5], out string why), 1e-9, "шал талбайд орохгүй");
            Assert.True(why.Contains("B15"), "шалтгаан: " + why);
            BbXlsx.Sheet det = BbRebarRatio.StoreyDetailSheet(rows, "ЗАДАРГАА");
            Assert.True(det.Rows.Count == 6 + 2 && det.Rows.Any(r => r[1] == "6" && r[7].Contains("B15")), "задаргаа: элемент + давхрын нийт: " + det.Rows.Count);
            st = BbRebarRatio.Storeys(rows);
            BbXlsx.Sheet sh = BbRebarRatio.StoreySheet(st, "ДАВХАР БҮРИЙН ТҮҮВЭР");
            Assert.True(sh.Rows.Count == 3 && sh.Rows[2][1] == "НИЙТ", "2 давхар + нийт: " + sh.Rows.Count);
        }
    }
}
