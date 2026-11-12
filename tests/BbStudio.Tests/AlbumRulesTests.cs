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

        static System.Collections.Generic.List<BbAlbumPage> _pages;

        /// <summary>Репогийн album-index.txt (плагинд нөөц болж ордог файл).</summary>
        static System.Collections.Generic.List<BbAlbumPage> Pages()
        {
            if (_pages != null) return _pages;
            string dir = System.AppContext.BaseDirectory;
            for (int i = 0; i < 10 && dir != null; i++, dir = System.IO.Path.GetDirectoryName(dir))
            {
                string f = System.IO.Path.Combine(dir, "src", "MglBbStudio", "Resources", "album-index.txt");
                if (System.IO.File.Exists(f)) return _pages = BbAlbumSearch.Parse(System.IO.File.ReadAllText(f));
            }
            throw new System.Exception("album-index.txt олдсонгүй");
        }

        static bool InTop(string q, int page, int n = 3)
        {
            return BbAlbumSearch.Find(q, Pages()).Take(n).Any(h => h.Page.Page == page);
        }

        [Test]
        public static void StemsDropMongolianSuffixes()
        {
            foreach (string w in new[] { "суурийн", "сууринд", "сууриас", "суурийг", "суурьт" }) Assert.Eq(BbAlbumSearch.Stem("суурь"), BbAlbumSearch.Stem(w));
            foreach (string w in new[] { "хавтангийн", "хавтанг", "хавтангийг" }) Assert.Eq(BbAlbumSearch.Stem("хавтан"), BbAlbumSearch.Stem(w));
            foreach (string w in new[] { "баганын", "баганад" }) Assert.Eq(BbAlbumSearch.Stem("багана"), BbAlbumSearch.Stem(w));
            foreach (string w in new[] { "ханын", "хананд", "ханыг" }) Assert.Eq(BbAlbumSearch.Stem("хана"), BbAlbumSearch.Stem(w));
            Assert.Eq(BbAlbumSearch.Stem("дамнуруу"), BbAlbumSearch.Stem("дамнурууны"));
            Assert.Eq(BbAlbumSearch.Stem("үе"), BbAlbumSearch.Stem("үеийн"));
            Assert.Eq(BbAlbumSearch.Stem("хөндлөн"), BbAlbumSearch.Stem("хондлон"));
            Assert.True(BbAlbumSearch.Stem("үед") != BbAlbumSearch.Stem("үе"));
        }

        [Test]
        public static void IndexCoversEveryMemberKind()
        {
            var pages = Pages();
            Assert.True(pages.Count >= 190);
            foreach (string sec in new[] { "Эдлэхүүн", "Шаардлага", "Суурь", "Багана", "Дамнуруу", "Хучилт", "Хана", "Шат" })
                Assert.True(pages.Count(p => p.Section.Contains(sec)) >= 5);
            Assert.True(pages.All(p => p.Passages.All(s => s.IndexOf('') < 0 && !s.Any(c => c >= 'ǋ' && c <= 'ȋ'))));
        }

        [Test]
        public static void QuestionFindsItsSheet()
        {
            // Хэрэглэгчийн жишээ (2026-11-12): нил хавтан суурийн дунд үеийн тор — х.78.
            var hits = BbAlbumSearch.Find("хавтан суурь дунд үе", Pages());
            Assert.Eq(78, hits[0].Page.Page);
            Assert.True(hits[0].Exact && hits[0].Snippets[0].Contains("дунд үеийн"));
            Assert.True(BbAlbumSearch.IsHit("суурийн", hits[0]) && !BbAlbumSearch.IsHit("арматуран", hits[0]));
            Assert.True(InTop("суурь багана гаргалгаа", 79));
            Assert.True(InTop("хучилт нүх", 125));
            Assert.True(InTop("дамнуруунд нүх гаргах", 116));
            Assert.True(InTop("шатны өгсөл ШӨ-3 арматурчлах", 160));
            Assert.True(InTop("зоорийн гадна хана", 146));
            Assert.True(InTop("багана муфтэн залгаас", 90, 4));
            Assert.True(InTop("капитель", 129));
            Assert.True(InTop("технологийн заадас хөрсний ус", 87));
            Assert.Eq(0, BbAlbumSearch.Find("", Pages()).Count);
            Assert.Eq(0, BbAlbumSearch.Find("qwzxv", Pages()).Count);
        }

        [Test]
        public static void EngineerWordingAndTyposStillMatch()
        {
            Assert.True(InTop("хучилтын анкер захын дамнуруу", 120));      // анкер = тээглүүр
            Assert.True(InTop("колонн давхцал", 90, 5));                    // колонн = багана, давхцал = зөрүүлгэн залгаас
            Assert.True(InTop("хавтан суур дунд уе", 78));                  // Ө Ү-гүй, залгаваргүй
            Assert.True(InTop("ханын хондлон арматур", 132, 6) || InTop("ханын хондлон арматур", 133, 6));
            Assert.True(InTop("цомролт", 37, 4));                           // цөмрөлт
            Assert.Eq(78, BbAlbumSearch.Find("х78", Pages())[0].Page.Page);
        }

        [Test]
        public static void RulesRankWithPages()
        {
            var all = BbAlbumRules.All.Select(BbAlbumSearch.FromRule).Concat(Pages()).ToList();
            var hits = BbAlbumSearch.Find("анкерлах урт", all);
            Assert.True(hits.Take(3).Any(h => h.Rule != null && h.Rule.Topic == "Анкерлах"));
            Assert.True(hits.Any(h => h.Rule == null));
        }
    }
}
