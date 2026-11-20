using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class PartitionKeepTests
    {
        [Test]
        public static void KeepsStandardAndOwnMarkOnly()
        {
            var k = BbPartitionKeep.Keep(new[] { "ДАМНУРУУ ДН-1" }, new[] { "ДАМНУРУУ ДН-1", "ДН-1 гар", "ТУСЛАХ ДАМНУРУУ ТДН-4", "ДАМНУРУУ ДН-12", "", null }, "ДН-1");
            Assert.Eq(2, k.Count);
            Assert.True(k.Contains("ДАМНУРУУ ДН-1"), "standard");
            Assert.True(k.Contains("ДН-1 гар"), "own hand partition");
            Assert.True(!k.Contains("ТУСЛАХ ДАМНУРУУ ТДН-4"), "wrongly hosted foreign bar stays hidden");
            Assert.True(!k.Contains("ДАМНУРУУ ДН-12"), "whole-word mark");
        }

        [Test]
        public static void EmptyPartitionIsHidden()
        {
            var k = new HashSet<string>(BbPartitionKeep.Keep(new[] { "ЦУТГАМАЛ ХАНА ЦХ-1" }, null, "ЦХ-1"));
            Assert.True(!BbPartitionKeep.Shows("", k), "empty");
            Assert.True(!BbPartitionKeep.Shows(null, k), "null");
            Assert.True(BbPartitionKeep.Shows("ЦУТГАМАЛ ХАНА ЦХ-1", k), "own");
        }

        [Test]
        public static void StarterPartitionsRecognised()
        {
            Assert.True(BbPartitionKeep.IsStarter("ЦУТГАМАЛ ХАНЫН ГАРГАЛГАА ЦХГ-1"), "wall starter");
            Assert.True(BbPartitionKeep.IsStarter("БАГАНЫН ГАРГАЛГАА БГ-5 АРМАТУРЧЛАЛ"), "column starter");
            Assert.True(!BbPartitionKeep.IsStarter("ЦУТГАМАЛ ХАНА ЦХ-8"), "other wall");
            Assert.True(!BbPartitionKeep.IsStarter(""), "empty");
        }

        [Test]
        public static void FilterNameIsValidAndStable()
        {
            string a = BbPartitionKeep.FilterName(new[] { "ХУЧИЛТ 4.40 ДЭЭД ҮЕ", "ХУЧИЛТ 4.40 ДООД ҮЕ" });
            string b = BbPartitionKeep.FilterName(new[] { "ХУЧИЛТ 4.40 ДООД ҮЕ", "ХУЧИЛТ 4.40 ДЭЭД ҮЕ" });
            Assert.Eq(a, b);
            Assert.True(BbPartitionKeep.FilterName(new[] { "A|B[1]" }).IndexOfAny("|[]".ToCharArray()) < 0, "no bad chars");
            var many = new List<string>();
            for (int i = 0; i < 40; i++) many.Add("ДАМНУРУУ ДН-" + i);
            Assert.True(BbPartitionKeep.FilterName(many).Length <= 200, "length");
        }
    }
}
