using System.IO;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class ElementSplitTests
    {
        [Test]
        public static void RoutesKeysToElements()
        {
            Assert.Eq(BbElements.Column, BbElements.RouteKey("column.ElevScale"));
            Assert.Eq(BbElements.Column, BbElements.RouteKey("rebarRule.ColSheetTidy"));
            Assert.Eq(BbElements.Beam, BbElements.RouteKey("beamAux.MraType"));
            Assert.Eq(BbElements.Beam, BbElements.RouteKey("beamRebar.Bent"));
            Assert.Eq(BbElements.Wall, BbElements.RouteKey("plate.WallMraType"));
            Assert.Eq(BbElements.Wall, BbElements.RouteKey("rebarRule.WallLapFromZero"));
            Assert.Eq(BbElements.Slab, BbElements.RouteKey("plate.SlabScale"));
            Assert.Eq(BbElements.Slab, BbElements.RouteKey("plate.FrameSlabScale"));
            Assert.Eq(BbElements.Slab, BbElements.RouteKey("rebarRule.PlateGroupOnButton"));
            Assert.Eq(BbElements.Wall, BbElements.RouteKey("sheet.WallSheetPrefix"));
            Assert.Eq(BbElements.Common, BbElements.RouteKey("sheet.TitleBlock"));
            Assert.Eq(BbElements.Common, BbElements.RouteKey("rebarRule.MinClear"));
        }

        [Test]
        public static void SplitMergeRoundTrip()
        {
            var std = new BbStandard();
            std.Plate.WallMraType = "X"; std.Sheet.SchedRightMm = 13; std.Column.ElevScale = 25;
            var json = std.ToJson();
            var parts = BbElements.Split(json);
            Assert.True(BbElements.Flatten(parts[BbElements.Wall]).ContainsKey("plate.WallMraType"));
            Assert.True(!BbElements.Flatten(parts[BbElements.Slab]).ContainsKey("plate.WallMraType"));
            var back = BbElements.Merge(parts);
            var a = BbElements.Flatten(json); var b = BbElements.Flatten(back);
            Assert.Eq(a.Count, b.Count);
            foreach (var kv in a) Assert.Eq(kv.Value, b[kv.Key]);
            var std2 = BbStandard.FromJson(back);
            Assert.Eq("X", std2.Plate.WallMraType);
            Assert.Eq(25, std2.Column.ElevScale);
        }

        [Test]
        public static void ReplaceOneElementKeepsOthers()
        {
            var a = new BbStandard(); a.Column.ElevScale = 25; a.Plate.WallMraType = "A";
            var b = new BbStandard(); b.Column.ElevScale = 50; b.Plate.WallMraType = "B";
            var mixed = BbStandard.FromJson(BbElements.ReplaceElement(a.ToJson(), b.ToJson(), BbElements.Wall));
            Assert.Eq(25, mixed.Column.ElevScale);
            Assert.Eq("B", mixed.Plate.WallMraType);
        }

        [Test]
        public static void DirWriteReadAndLog()
        {
            string dir = Path.Combine(Path.GetTempPath(), "mglbb-tests", "std-split");
            string log = Path.Combine(Path.GetTempPath(), "mglbb-tests", "std-changes");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            if (Directory.Exists(log)) Directory.Delete(log, true);
            var s1 = new BbStandard(); s1.Plate.WallMraType = "A";
            BbElements.WriteDir(dir, s1.ToJson(), s1.ToJson(), log, "t1");
            Assert.True(File.Exists(Path.Combine(dir, "wall.json")));
            var s2 = BbStandard.FromJson(BbElements.ReadDir(dir)); s2.Plate.WallMraType = "B";
            var written = BbElements.WriteDir(dir, s2.ToJson(), BbElements.ReadDir(dir), log, "t2");
            Assert.Eq(1, written.Count);
            Assert.Eq(BbElements.Wall, written[0]);
            Assert.True(File.ReadAllText(Path.Combine(log, "wall.log")).Contains("plate.WallMraType: A → B"));
            Assert.Eq("B", BbStandard.FromJson(BbElements.ReadDir(dir)).Plate.WallMraType);
        }

        [Test]
        public static void GoldenSavedPerElement()
        {
            string path = Path.Combine(Path.GetTempPath(), "mglbb-tests", "golden-split.json");
            string dir = BbGoldenRules.SplitDir(path);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            var rules = BbGoldenRules.Load(path + ".none", new BbStandard());
            rules.First(r => r.Key == "rebarRule.WallLapFromZero").Approved = true;
            rules.First(r => r.Key == "column.ElevScale").Approved = true;
            BbGoldenRules.Save(path, rules);
            Assert.True(File.ReadAllText(Path.Combine(dir, "wall.json")).Contains("WallLapFromZero"));
            Assert.True(!File.ReadAllText(Path.Combine(dir, "wall.json")).Contains("column.ElevScale"));
            Assert.Eq(2, BbGoldenRules.Load(path, new BbStandard()).Count(r => r.Approved));
        }

        [Test]
        public static void WallNumericRulesInCatalog()
        {
            var std = new BbStandard();
            var rules = BbGoldenRules.Load(Path.Combine(Path.GetTempPath(), "mglbb-tests", "none.json"), std);
            Assert.Eq("1400", rules.First(r => r.Key == "rebarRule.WallPierUMax").Value);
            Assert.Eq("1350", rules.First(r => r.Key == "plate.WallMraRowBelowTopMm").Value);
            Assert.Eq(BbElements.Wall, BbElements.RouteKey("rebarRule.WallPierUMax"));
            Assert.Eq(BbElements.Wall, BbElements.RouteKey("plate.WallMraHorizAlongFrac"));
            Assert.True(BbGoldenRules.Set(std, "plate.WallMraHorizAlongFrac", "0.5"));
            Assert.Near(0.5, std.Plate.WallMraHorizAlongFrac, 1e-9);
        }
    }
}
