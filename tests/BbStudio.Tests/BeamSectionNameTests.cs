using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>2026-12-01 «Огтлол нэмэх»: шинэ огтлолын нэр хуудасны огтлолуудын дугаарлалтыг үргэлжлүүлнэ.</summary>
    public static class BeamSectionNameTests
    {
        [Test]
        public static void ContinuesTheEngineersNumbering()
        {
            Assert.Eq("ДН-1 S 4", BbNames.NextInSequence(new List<string> { "ДН-1 S 1", "ДН-1 S 2", "ДН-1 S 3" }));
            Assert.Eq("ТДН-1 S4", BbNames.NextInSequence(new List<string> { "ТДН-1 S1", "ТДН-1 S3", "ТДН-1 S2" }));
            // Өөр угтвартай нэг нь (гараар нэрлэсэн) дийлэнхийг өөрчлөхгүй.
            Assert.Eq("ДН-12 S 5", BbNames.NextInSequence(new List<string> { "ДН-12 S 1", "ДН-12 S 4", "Огтлол 9" }));
        }

        [Test]
        public static void NoNumberedNamesGivesNull()
        {
            Assert.True(BbNames.NextInSequence(new List<string>()) == null, "хоосон");
            Assert.True(BbNames.NextInSequence(new List<string> { "Огтлол", "A-A" }) == null, "тоогүй");
        }
    }
}

