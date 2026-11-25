using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>«Хуудас дагах» түлхүүр: багана, дам нуруу, хана, хучилт (түвшин), зураасгүй тэмдэг — бүх төрөлд (хэрэглэгч 2026-11-25).</summary>
    public static class SheetKeysTests
    {
        static readonly string[] Levels = { "1-Р ДАВХАР", "2-Р ДАВХАР", "3-Р ДАВХАР", "ДЭЭВЭР" };

        [Test]
        public static void ColumnBeamWallMarks()
        {
            var k = SheetKeys.Detect(new[] { "БАГАНЫН ГАРГАЛГАА БГ-1 АРМАТУРЧЛАЛ", "БГ-1 S 1", "101. АРМАТУР БГ-1 / М1:50" }, Levels);
            Assert.Eq("БГ", k.Prefix);
            Assert.Eq("БГ-12", k.KeyOf("101. АРМАТУР БГ-12 / М1:50"));
            Assert.Eq(k.RoleOf("БГ-1 S 1"), k.RoleOf("БГ-7 S 1"));

            var b = SheetKeys.Detect(new[] { "ДН-1-2 ӨРГӨЛТ", "ДН-1-2 1-1", "ДН-1-2 ТҮҮВЭР", "Б-3 ДАМ НУРУУ" }, Levels);
            Assert.Eq("ДН", b.Prefix);
            Assert.Eq("ДН-1-10", b.KeyOf("ДН-1-10 1-1"));
            Assert.True(b.Compare("ДН-1-2", "ДН-1-10") < 0, "natural");

            var w = SheetKeys.Detect(new[] { "ХАНА ЦХ-3 ӨРГӨЛТ", "ЦХ-3 ОГТЛОЛ 1-1" }, Levels);
            Assert.Eq("ЦХ", w.Prefix);
            Assert.Eq("ХАНА ЦХ-# ӨРГӨЛТ", w.Pattern("ХАНА ЦХ-15 ӨРГӨЛТ"));
            Assert.Eq(b.RoleOf("ДН-1-2 S 1"), b.RoleOf("ДН-13 S1"));
        }

        [Test]
        public static void TightMarksSkipDiameterAndScale()
        {
            var k = SheetKeys.Detect(new[] { "COLUMN C1 ELEVATION", "C1 SECTION Ø12 М1:20" }, null);
            Assert.True(k != null && !k.Hyphen, "tight");
            Assert.Eq("C", k.Prefix);
            Assert.Eq("C14", k.KeyOf("COLUMN C14 ELEVATION"));
            Assert.Eq(null, SheetKeys.Detect(new[] { "Ø12 М1:50" }, null));
        }

        [Test]
        public static void SlabPlansByLevel()
        {
            var k = SheetKeys.Detect(new[] { "2-Р ДАВХАР ХУЧИЛТЫН ДООД АРМАТУР", "2-Р ДАВХАР ХУЧИЛТЫН ДЭЭД АРМАТУР", "ХУЧИЛТЫН ТҮҮВЭР 2-р давхар" }, Levels);
            Assert.True(k != null && k.IsWords, "words");
            Assert.Eq("3-Р ДАВХАР", k.KeyOf("3-р давхар хучилтын доод арматур"));
            Assert.Eq(k.RoleOf("2-Р ДАВХАР ХУЧИЛТЫН ДООД АРМАТУР"), k.RoleOf("ДЭЭВЭР ХУЧИЛТЫН ДООД АРМАТУР"));
            Assert.True(k.Compare("3-Р ДАВХАР", "ДЭЭВЭР") < 0 && k.Compare("ДЭЭВЭР", "1-Р ДАВХАР") > 0, "by elevation");
            Assert.Eq("ХУЧИЛТ 3-Р ДАВХАР, ДЭЭВЭР", k.Rename("ХУЧИЛТ 1-Р ДАВХАР, 2-Р ДАВХАР", new[] { "1-Р ДАВХАР", "2-Р ДАВХАР" }, new[] { "3-Р ДАВХАР", "ДЭЭВЭР" }));
        }

        [Test]
        public static void SlabPlansByElevation()
        {
            var k = SheetKeys.Detect(new[] { "+4.50 ТҮВШИНИЙ ХУЧИЛТЫН ДООД ҮЕ АРМАТУРЧЛАЛ", "2$401.ББ.ХУЧИЛТ.АРМАТУР /-0.00-+4.50 dood deed/" }, new[] { "1 давхар", "2 давхар" });
            Assert.True(k != null && k.Kind == SheetKeys.KeyKind.Elev, "elev");
            Assert.Eq("+9.00", k.KeyOf("+9.00 ТҮВШИНИЙ ХУЧИЛТЫН ДООД ҮЕ АРМАТУРЧЛАЛ"));
            Assert.Eq("-0.00", k.KeyOf("-0.00 ТҮВШИНИЙ ХУЧИЛТЫН ДООД ҮЕ АРМАТУРЧЛАЛ"));
            Assert.Eq(null, k.KeyOf("101. ББ.СУУРЬ.АРМАТУР"));
            Assert.Eq(k.RoleOf("+4.50 ТҮВШИНИЙ ХУЧИЛТЫН ДООД ҮЕ АРМАТУРЧЛАЛ"), k.RoleOf("+12.900 ТҮВШИНИЙ ХУЧИЛТЫН ДООД ҮЕ АРМАТУРЧЛАЛ"));
            Assert.True(k.Compare("-0.00", "+4.50") < 0 && k.Compare("+12.90", "+9.00") > 0, "numeric");
            Assert.Eq("+9.00 ТҮВШНИЙ ХУЧИЛТ", k.Rename("+4.50 ТҮВШНИЙ ХУЧИЛТ", new[] { "+4.50" }, new[] { "+9.00" }));
        }

        [Test]
        public static void RenameSheetLists()
        {
            var k = SheetKeys.ForPrefix("БГ");
            Assert.Eq("ГАРГАЛГАА БГ-9, БГ-10 АРМАТУРЧЛАЛ", k.Rename("ГАРГАЛГАА БГ-1, БГ-2 АРМАТУРЧЛАЛ", new[] { "БГ-1", "БГ-2" }, new List<string> { "БГ-9", "БГ-10" }));
            Assert.Eq("ДАМ НУРУУ БГ-3", k.Rename("ДАМ НУРУУ", new[] { "БГ-1" }, new[] { "БГ-3" }));
        }
    }
}
