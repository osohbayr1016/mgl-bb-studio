using MglBb.Core;

namespace MglBb.Tests
{
    public static class TitleBlockFlagsTests
    {
        [Test]
        public static void SheetNamesMapToTitleBlockFlag()
        {
            Assert.Eq(BbTitleBlockFlags.Frame, BbTitleBlockFlags.ForSheetName("БАГАНА Б-1 АРМАТУРЧЛАЛ /-9.20 ÷ 4.50/"));
            Assert.Eq(BbTitleBlockFlags.Frame, BbTitleBlockFlags.ForSheetName("ДАМНУРУУ ДН-1-1"));
            Assert.Eq(BbTitleBlockFlags.Wall, BbTitleBlockFlags.ForSheetName("ЦУТГАМАЛ ХАНА ЦХ-1 АРМАТУРЧЛАЛ"));
            Assert.Eq(BbTitleBlockFlags.Slab, BbTitleBlockFlags.ForSheetName("4.40 ТҮВШНИЙ ХУЧИЛТЫН АРМАТУРЧЛАЛ"));
            Assert.Eq(BbTitleBlockFlags.Foundation, BbTitleBlockFlags.ForSheetName("БАГАНЫН ГАРГАЛГАА БГ-1"));
            Assert.Eq(BbTitleBlockFlags.Foundation, BbTitleBlockFlags.ForSheetName("ЦУТГАМАЛ ХАНЫН ГАРГАЛГАА ЦХГ-1"));
            Assert.True(BbTitleBlockFlags.ForSheetName("ЕРӨНХИЙ ТАЙЛБАР") == null, "unknown");
        }

        [Test]
        public static void ValuesCheckOneTitleBlockAndNotes()
        {
            var v = BbTitleBlockFlags.Values(BbTitleBlockFlags.Wall);
            Assert.Eq(1, v[BbTitleBlockFlags.Wall]);
            Assert.Eq(0, v[BbTitleBlockFlags.Frame]);
            Assert.Eq(0, v[BbTitleBlockFlags.Slab]);
            Assert.Eq(0, v[BbTitleBlockFlags.Foundation]);
            Assert.Eq(1, v[BbTitleBlockFlags.Notes]);
            Assert.Eq(BbTitleBlockFlags.Frame, BbTitleBlockFlags.ForKind(BbMemberKind.Column));
            Assert.Eq(BbTitleBlockFlags.Wall, BbTitleBlockFlags.ForKind(BbMemberKind.Wall));
        }
    }
}
