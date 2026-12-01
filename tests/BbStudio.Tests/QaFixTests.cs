using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>2026-12-01 хэрэглэгч: «Ажлын зургийг шалгаад засахыг нэн тэргүүнд сайжруулах» — «Зураг шалгах»-ын олдворыг шууд засах.</summary>
    public static class QaFixTests
    {
        static BbQaView V(long id, string name, double x0, double y0, double x1, double y1, bool sched = false)
        {
            return new BbQaView { Id = id, Name = name, X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, IsSchedule = sched, Kind = sched ? "schedule" : "section" };
        }

        static BbQaSheet A1(params BbQaView[] views)
        {
            var sh = new BbQaSheet { Id = 1, Number = "4-1", Name = "Б-1", W = 841, H = 594 };
            sh.Views.AddRange(views);
            return sh;
        }

        static int Layout(BbQaSheet sh) { return BbQa.Sheet(sh).Count(i => BbQaFix.Kind(i.Key) == BbQaFix.Layout); }

        [Test]
        public static void KindsOfFindings()
        {
            Assert.Eq(BbQaFix.Layout, BbQaFix.Kind("qa|off|4-1|A"));
            Assert.Eq(BbQaFix.Layout, BbQaFix.Kind("qa|vpover|4-1|A|B"));
            Assert.Eq(BbQaFix.Overlap, BbQaFix.Kind("overlap|A"));
            Assert.Eq(BbQaFix.Annot, BbQaFix.Kind("qa|nodim|4-1|A"));
            Assert.True(BbQaFix.Kind("qa|dupmark|Багана|Б-1|L1") == null, "dupmark is a model problem");
            Assert.True(BbQaFix.Kind("qa|outside|123") == null, "outside");
            Assert.True(BbQaFix.Label("qa|dupmark|x").Length == 0 && BbQaFix.WhyNot("qa|dupmark|x").Length > 0, "why not");
        }

        [Test]
        public static void ViewOffTheSheetComesBackInside()
        {
            BbQaSheet sh = A1(V(10, "A", 780, 300, 900, 500));
            Assert.Eq(1, Layout(sh));
            var no = new List<string>();
            List<BbQaMove> m = BbQaFix.Place(sh, null, no);
            Assert.Eq(1, m.Count);
            Assert.Eq(0, no.Count);
            Assert.True(m[0].DX < 0 && Math.Abs(m[0].DY) < 1e-6, "moves straight left: " + m[0].DX + "," + m[0].DY);
            Assert.Eq(0, Layout(sh));
        }

        [Test]
        public static void OverlappingPairMovesTheSmallerOne()
        {
            BbQaView big = V(1, "ДЭЛГЭЭС", 30, 100, 430, 560), small = V(2, "S1", 380, 300, 480, 400);
            BbQaSheet sh = A1(big, small);
            Assert.Eq(1, Layout(sh));
            List<BbQaMove> m = BbQaFix.Place(sh, null, new List<string>());
            Assert.Eq(1, m.Count);
            Assert.Eq(2L, m[0].ViewId);
            Assert.Near(30, big.X0, 1e-9);
            Assert.True(small.X0 >= big.X1 + BbQaFix.Gap - 1e-6, "right of the elevation with a gap");
            Assert.Eq(0, Layout(sh));
        }

        [Test]
        public static void DisplacedBigViewGoesBackAndNeighboursStay()
        {
            // GATEWAY C 4-2 (2026-12-01): дэлгээс байрнаасаа баруун тийш гулсаж гурван юмтай давхцсан — зөвхөн дэлгээс буцна.
            BbQaView elev = V(1, "ДЭЛГЭЭС", 380, 60, 520, 560);
            BbQaView s1 = V(2, "S1", 400, 420, 500, 520), s2 = V(3, "S2", 400, 250, 500, 350), t = V(4, "205", 400, 80, 520, 200, true);
            BbQaSheet sh = A1(elev, s1, s2, t);
            Assert.Eq(3, Layout(sh));
            List<BbQaMove> m = BbQaFix.Place(sh, null, new List<string>());
            Assert.Eq(1, m.Count);
            Assert.Eq(1L, m[0].ViewId);
            Assert.Near(400, s1.X0, 1e-9);
            Assert.Eq(0, Layout(sh));
        }

        [Test]
        public static void StampAndOtherViewsAreObstacles()
        {
            // Булангийн хүснэгт дээр суусан түүвэр: хүснэгтээс гарна, хажуугийн харагдацтай давхцахгүй.
            BbQaView sec = V(1, "S1", 500, 60, 660, 200), sch = V(2, "201", 700, 10, 830, 120, true);
            BbQaSheet sh = A1(sec, sch);
            Assert.True(Layout(sh) >= 1, "on the stamp");
            List<BbQaMove> m = BbQaFix.Place(sh, null, new List<string>());
            Assert.Eq(1, m.Count);
            Assert.True(m[0].IsSchedule, "the schedule moves");
            Assert.Eq(0, Layout(sh));
            Assert.True(sch.Y0 >= BbQa.Margin + BbQa.StampH - 0.5 || sch.X1 <= sh.W - BbQa.Margin - BbQa.StampW + 0.5, "clear of the stamp");
        }

        [Test]
        public static void TightSheetGetsASmallNudge()
        {
            // GATEWAY C 4-6 (2026-12-01): хоорондоо шүргэсэн түүврүүдийн нэг нь хүрээнээс баруун тийш 2 мм гарсан — 2 мм л зүүн тийш.
            BbQaView a = V(1, "201", 600, 300, 723, 400, true), b = V(2, "205", 720, 300, 843, 400, true);
            BbQaSheet sh = A1(a, b);
            Assert.Eq(1, Layout(sh));
            var no = new List<string>();
            List<BbQaMove> m = BbQaFix.Place(sh, null, no);
            Assert.Eq(0, no.Count);
            Assert.Eq(1, m.Count);
            Assert.Eq(2L, m[0].ViewId);
            Assert.True(m[0].Shift <= 3.0, "small nudge, got " + m[0].Shift);
            Assert.Eq(0, Layout(sh));
        }

        [Test]
        public static void ViewJustInsideTheBindingMarginMoves()
        {
            // GATEWAY B 5-12 (2026-12-01): X0 = 16.9 — 3 mm past the binding margin by a hair; the fix must really move it.
            BbQaView a = V(1, "S1", 16.9, 300, 116.9, 400);
            BbQaSheet sh = A1(a);
            Assert.Eq(1, Layout(sh));
            List<BbQaMove> m = BbQaFix.Place(sh, null, new List<string>());
            Assert.Eq(1, m.Count);
            Assert.Eq(0, Layout(sh));
        }

        [Test]
        public static void OnlyTheAskedViewsMove()
        {
            BbQaView a = V(1, "A", 780, 300, 900, 500), b = V(2, "B", -40, 100, 60, 200);
            BbQaSheet sh = A1(a, b);
            List<BbQaMove> m = BbQaFix.Place(sh, new HashSet<long> { 1 }, new List<string>());
            Assert.Eq(1, m.Count);
            Assert.Eq(1L, m[0].ViewId);
            Assert.Near(-40, b.X0, 1e-9);
        }

        [Test]
        public static void NoRoomIsReportedAndNothingMoves()
        {
            // Хуудсыг бүтнээр эзэлсэн том харагдац + гадна гарсан өөр нэг: зай алга.
            BbQaView big = V(1, "ТОМ", 20, 5, 836, 589), b = V(2, "S1", 800, 300, 950, 450);
            BbQaSheet sh = A1(big, b);
            var no = new List<string>();
            List<BbQaMove> m = BbQaFix.Place(sh, new HashSet<long> { 2 }, no);
            Assert.Eq(0, m.Count);
            Assert.Eq(1, no.Count);
            Assert.Near(800, b.X0, 1e-9);
        }

        [Test]
        public static void TwinDimensionTextsAreNotSeparated()
        {
            // Давхардсан хоёр хэмжээсийн «1500» яг нэг байрлалд — зөөхгүй; өөр утгатай давхцсан «50» × «200» зөөгдөнө.
            var boxes = new List<BbInkBox>
            {
                new BbInkBox("dim", "1500", 1, 10, 10, 18, 13, 1), new BbInkBox("dim", "1500", 2, 10.1, 10, 18.1, 13, 2),
                new BbInkBox("dim", "50", 3, 40, 10, 44, 13, 3), new BbInkBox("dim", "200", 4, 42, 10, 48, 13, 4),
            };
            HashSet<BbInkBox> twins = BbOverlap.Twins(boxes);
            Assert.Eq(2, twins.Count);
            Assert.True(twins.Contains(boxes[0]) && twins.Contains(boxes[1]), "the two 1500");
            List<BbInkMove> m = BbOverlap.PlanMoves(boxes, b => b.Kind == "dim" && !twins.Contains(b), 8, 0.6, 1.0);
            Assert.Eq(1, m.Count);
            Assert.True(m[0].Box.Id == 3 || m[0].Box.Id == 4, "one of the 50 / 200 pair");
            Assert.Near(10, boxes[0].U0, 1e-9);
            Assert.Near(10.1, boxes[1].U0, 1e-9);
        }

        [Test]
        public static void ShallowTouchIsNotAFixableClash()
        {
            // Эгнээ шошгонууд 0.8 мм шүргэсэн — засварын босго 1 мм-ээр зөөхгүй (шулуун хөтлөгч ташуу болохгүй).
            var boxes = new List<BbInkBox> { new BbInkBox("tag", "8", 1, 0, 0, 12, 3.5), new BbInkBox("tag", "6", 2, 0, 2.7, 12, 6.2) };
            Assert.Eq(1, BbOverlap.Find(boxes).Count);
            Assert.Eq(0, BbOverlap.PlanMoves(boxes, b => true, 10, 0.6, 1.0).Count);
        }

        [Test]
        public static void TagWithoutBarCountIsReportedButNotAutoFixed()
        {
            BbIssue i = BbQa.TagWithoutCount("MGL_Rebar tag", "(Арматурын дугаар) Тоо хэмжээ⌀Диаметр", 77, 12, "4-1", 3);
            Assert.True(i != null && i.Problem.Contains("12 шошго") && i.Problem.Contains("3 хуудсанд"), "problem text");
            Assert.Eq("tagcount", BbQaFix.Code(i.Key));
            Assert.True(BbQaFix.Kind(i.Key) == null && BbQaFix.WhyNot(i.Key).Contains("family"), "not auto-fixable, says why");
            Assert.True(BbQa.TagWithoutCount("f", "t", 1, 0, "", 0) == null, "no tags, no finding");
        }

        [Test]
        public static void SummaryCountsWhatIsLeft()
        {
            Assert.Eq("12 олдвороос 11 засагдсан, 1 үлдсэн.", BbQaFix.Summary(12, 1, 0));
            Assert.True(BbQaFix.Summary(3, 0, 2).Contains("3 олдвороос 3 засагдсан.") && BbQaFix.Summary(3, 0, 2).Contains("засагдахгүй 2"), "summary");
        }
    }
}
