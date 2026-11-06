using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class FailurePolicyTests
    {
        private static readonly BbFailureElement OwnAnno = new BbFailureElement(true, true);
        private static readonly BbFailureElement ForeignAnno = new BbFailureElement(true, false);
        private static readonly BbFailureElement Rebar = new BbFailureElement(false, false);

        private static List<BbFailureElement> L(params BbFailureElement[] e) { return new List<BbFailureElement>(e); }

        [Test]
        public static void ProtectResolvesOwnDimensionEvenWhenDeleting()
        {
            Assert.True(!BbFailurePolicy.MustRollBack(BbFailureMode.Protect, L(OwnAnno), L(), true));
        }

        [Test]
        public static void ProtectNeverTouchesForeignAnnotation()
        {
            Assert.True(BbFailurePolicy.MustRollBack(BbFailureMode.Protect, L(ForeignAnno), L(), true));
            Assert.True(BbFailurePolicy.MustRollBack(BbFailureMode.Protect, L(ForeignAnno), L(), false));
            Assert.True(BbFailurePolicy.MustRollBack(BbFailureMode.Protect, L(OwnAnno, ForeignAnno), L(), true));
            Assert.True(BbFailurePolicy.MustRollBack(BbFailureMode.Protect, L(OwnAnno), L(ForeignAnno), false));
        }

        [Test]
        public static void ProtectRollsBackDeletingExistingRebarOrUnknown()
        {
            Assert.True(BbFailurePolicy.MustRollBack(BbFailureMode.Protect, L(Rebar), L(), true));
            Assert.True(BbFailurePolicy.MustRollBack(BbFailureMode.Protect, L(), L(), true));
        }

        [Test]
        public static void ProtectAllowsNonDeletingResolutionOnOtherElements()
        {
            Assert.True(!BbFailurePolicy.MustRollBack(BbFailureMode.Protect, L(Rebar), L(), false));
            Assert.True(!BbFailurePolicy.MustRollBack(BbFailureMode.Protect, L(), L(), false));
        }

        [Test]
        public static void KeepAnnotationsRollsBackAnyAnnotationButResolvesRebar()
        {
            Assert.True(BbFailurePolicy.MustRollBack(BbFailureMode.KeepAnnotations, L(OwnAnno), L(), false));
            Assert.True(BbFailurePolicy.MustRollBack(BbFailureMode.KeepAnnotations, L(Rebar), L(ForeignAnno), true));
            Assert.True(!BbFailurePolicy.MustRollBack(BbFailureMode.KeepAnnotations, L(Rebar), L(), true));
        }

        [Test]
        public static void LegacyNeverRollsBack()
        {
            Assert.True(!BbFailurePolicy.MustRollBack(BbFailureMode.Legacy, L(ForeignAnno), L(ForeignAnno), true));
        }
    }
}
