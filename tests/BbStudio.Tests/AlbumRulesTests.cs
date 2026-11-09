using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class AlbumRulesTests
    {
        [Test]
        public static void WarningsFindTheirClause()
        {
            Assert.Eq("3.4.8", BbAlbumRules.Match("h > 700: хажуугийн конструктив арматур ≤ 400 алхамтай заавал").First().Clause.Split(',')[0]);
            Assert.True(BbAlbumRules.Match("Дээд 6Ø25 нэг эгнээнд багтахгүй.").Any(r => r.Topic == "Зай"));
            Assert.True(BbAlbumRules.Cite("Хамгаалах үе 15 мм нормоос бага.").Contains("Албом 2.1"));
            Assert.Eq(0, BbAlbumRules.Match("юу ч биш").Count);
        }

        [Test]
        public static void SearchByWords()
        {
            Assert.True(BbAlbumRules.Search("анкер").Count >= 2);
            Assert.True(BbAlbumRules.Search("багана хомут").All(r => (r.Topic + r.Text).ToLowerInvariant().Contains("хомут")));
        }

        [Test]
        public static void GuideExplainsLearnedStandard()
        {
            var std = new BbStandard();
            std.Sheet.SchedFromBottom = true; std.Sheet.SchedRightMm = 15;
            var g = BbStandardGuide.Rules(std);
            Assert.True(g.Any(r => r.Text.Contains("нүүрээс эхний хомут")));
            Assert.True(g.Any(r => r.Text.Contains("баруун доод") && r.Text.Contains("15 мм")));
            Assert.True(BbAlbumRules.Search("түүвэр", g).Count >= 1);
            Assert.True(BbAlbumRules.Match("түүврийн байрлал", 3, g.Concat(BbAlbumRules.All)).First().Topic.StartsWith(BbStandardGuide.Topic));
        }
    }
}
