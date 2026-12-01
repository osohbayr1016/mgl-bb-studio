using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>2026-12-01 хэрэглэгч: «Дээд үеийн арматурыг 2 талд нь өөр диаметрээр өгдөг болго» — алгаслын эхлэл / төгсгөлийн тулгуурын дээд.</summary>
    public static class BeamTopSidesTests
    {
        static BbBeamInput OneSpan()
        {
            return new BbBeamInput
            {
                Length = 500 + 5900 + 500, B = 500, H = 600,
                Supports = new List<BbSupport> { new BbSupport(0, 500), new BbSupport(6400, 6900) },
            };
        }

        [Test]
        public static void EachEndGetsItsOwnTopBars()
        {
            var book = new BbRebarBook();
            var row = new BbRebarRow { Mark = "ДДН-2", Top = "6Ø28" };
            row.Spans.Add(new BbSpanRow { Index = 0, TopEnd = "4Ø25" });
            var errors = new List<string>();
            BbBeamPreset p = book.Preset(row, 500, errors, 0, 1, 600);
            Assert.True(errors.Count == 0, string.Join(" | ", errors));
            Assert.True(p.TopBySupport != null && !p.TopBySupport[0].HasValue && p.TopBySupport[1].Value.D == 25, "TopBySupport");
            p.SupportTop = true;
            BbBeamRebar r = BbBeamRebarPlan.Plan(OneSpan(), p);
            var tops = r.Bars.Where(b => b.Role == BbRunRole.Top).OrderBy(b => b.X0).ToList();
            Assert.Eq(2, tops.Count);
            Assert.Eq(28, tops[0].D);
            Assert.Eq(6, tops[0].N);
            Assert.Eq(25, tops[1].D);
            Assert.Eq(4, tops[1].N);
            // Дээд ирмэг нэг түвшинд (тэнхлэг d/2-оор ялгаатай).
            Assert.Near(tops[0].Z + 14, tops[1].Z + 12.5, 1e-6);
        }

        [Test]
        public static void RepeatedSectionPartStartsFromSharedRowThenIsFree()
        {
            var book = new BbRebarBook();
            BbRebarRow shared = book.Row("ДДН-2 (500×600)");
            shared.Top = "6Ø28"; shared.S1 = 100;
            shared.Spans.Add(new BbSpanRow { Index = 0, AddTop = "4Ø28" });
            BbRebarRow p3 = book.Row("ДДН-2 (500×600) 3" + BbRebarBook.PartSuffix);
            Assert.Eq("6Ø28", p3.Top);
            Assert.Eq("4Ø28", p3.Spans[0].AddTop);
            p3.Top = "5Ø25"; p3.S1 = 150; p3.Spans[0].AddTop = "";
            Assert.Eq("6Ø28", shared.Top);
            Assert.Near(100, shared.S1, 1e-9);
            Assert.Eq("4Ø28", shared.Spans[0].AddTop);
            Assert.True(ReferenceEquals(p3, book.Row("ДДН-2 (500×600) 3" + BbRebarBook.PartSuffix)), "дахин дуудахад нэг мөр");
        }

        [Test]
        public static void SpanRowJsonKeepsTopSides()
        {
            var s = new BbSpanRow { Index = 2, TopStart = "5Ø22", TopEnd = "3Ø20" };
            BbSpanRow t = BbSpanRow.FromJson(BbJson.Parse(BbJson.Write(s.ToJson())));
            Assert.Eq("5Ø22", t.TopStart);
            Assert.Eq("3Ø20", t.TopEnd);
            BbSpanRow e = BbSpanRow.FromJson(BbJson.Parse(BbJson.Write(new BbSpanRow { Index = 0 }.ToJson())));
            Assert.Eq("", e.TopStart);
        }
    }
}
